using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using CrabShare.MockBank;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Đồng hồ của ngân hàng giả trong test: tự đẩy thời gian thay vì chờ thật.</summary>
public sealed class BankClock : TimeProvider
{
    private DateTimeOffset offset = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => offset;
    public void Advance(double seconds) => offset = offset.AddSeconds(seconds);
}

/// <summary>
/// CrabShare (CSDL LocalDB riêng) nối với ngân hàng giả lập THẬT chạy cạnh nó trong bộ nhớ: hai ứng dụng riêng, sổ riêng, chỉ nói chuyện
/// qua HTTP có chữ ký. Vòng chạy nền của ngân hàng tắt; test đẩy đồng hồ rồi gọi từng lượt để kết quả không phụ thuộc thời gian thật.
/// </summary>
public class MockBankFixture : Br15Fixture, IAsyncLifetime
{
    /// <summary>
    /// Bật để ngân hàng giả tự "chuyển khoản" cho từng mã thu tiền (cách diễn không có VNPAY). Mặc định của hệ thống là tắt:
    /// tiền vào Lô đi qua Cổng thanh toán VNPAY, ngân hàng giả chỉ lo tiền ra.
    /// </summary>
    protected virtual bool RegisterPaymentIntents => true;

    /// <summary>Cấu hình thêm của fixture con.</summary>
    protected virtual void ConfigureMore(IWebHostBuilder builder) { }

    public const string Secret = "e2e-secret-shared-by-crabshare-and-the-mock-bank";

    public WebApplication Bank { get; private set; } = null!;
    public BankClock Clock { get; } = new();
    public BankLedger Ledger => Bank.Services.GetRequiredService<BankLedger>();

    async Task IAsyncLifetime.InitializeAsync()
    {
        Bank = MockBankApp.Build([], builder =>
        {
            builder.WebHost.UseTestServer();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Bank:CrabShareBaseUrl"] = "http://crabshare.test",
                ["Bank:WebhookSecret"] = Secret,
                ["Bank:OperatorKey"] = "",
                ["Bank:DataFile"] = "",
                ["Bank:AutoPay"] = "true",
                ["Bank:AutoPayDelaySeconds"] = "5",
                ["Bank:AutoPayout"] = "true",
                ["Bank:AutoPayoutDelaySeconds"] = "3",
                ["Bank:BackgroundLoop"] = "false",
            });
            builder.Services.AddSingleton<TimeProvider>(Clock);
            // Ngân hàng báo về CrabShare qua đúng đường HTTP của API đang chạy trong bộ nhớ
            builder.Services.AddHttpClient(BankDispatcher.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => Factory.Server.CreateHandler());
        });
        await Bank.StartAsync();
        await InitializeAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        await Bank.DisposeAsync();
    }

    protected override void Configure(IWebHostBuilder builder)
    {
        ConfigureBank(builder);
        ConfigureMore(builder);
    }

    private void ConfigureBank(IWebHostBuilder builder) => builder
        .UseSetting("Payments:MockBank:RegisterPaymentIntents", RegisterPaymentIntents ? "true" : "false")
        .UseSetting("Payments:Provider", PaymentOptions.MockBankProvider)
        .UseSetting("Payments:MockBank:BaseUrl", "http://mockbank.test")
        .UseSetting("Payments:MockBank:SyncAccounts", "false") // test gọi job báo số dư trực tiếp
        .UseSetting("Payments:WebhookSecret", Secret)
        .ConfigureTestServices(services => services.AddHttpClient(MockBankPaymentGateway.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => Bank.GetTestServer().CreateHandler()));

    /// <summary>Đẩy đồng hồ ngân hàng rồi cho nó chạy một lượt: tự chuyển khoản, tự chi, gửi webhook về CrabShare.</summary>
    public async Task<int> RunBankAsync(double advanceSeconds = 0)
    {
        Clock.Advance(advanceSeconds);
        return await Bank.Services.GetRequiredService<BankDispatcher>().RunOnceAsync(CancellationToken.None);
    }

    public async Task<JsonElement> BankStateAsync()
        => JsonDocument.Parse(await Bank.GetTestClient().GetStringAsync("/api/bank/state")).RootElement.Clone();
}

/// <summary>
/// Kịch bản đầu cuối "ngân hàng giả chuyển tiền, tiền vào Lô, giải ngân theo từng mốc" trên đúng luồng Business Rule v1.5:
/// duyệt Lô thì ngân hàng mở tài khoản (BR-053); nhà đầu tư lấy mã chuyển khoản thì ngân hàng tự chuyển và báo có (BR-062, BR-067);
/// Admin duyệt mốc và gửi lệnh chi thì ngân hàng tự chi và báo kết quả (BR-144, BR-207); lệnh bị từ chối thì gửi lại (BR-208);
/// ba số của nhà đầu tư đổi theo giao dịch đã đối soát (BR-232). Sổ của ngân hàng và sổ của CrabShare khớp nhau tới từng đồng.
/// </summary>
[Trait("Category", "Database")]
public sealed class MockBankEndToEndTests(MockBankFixture f) : IClassFixture<MockBankFixture>
{
    private const long Target = 200 * Br15Scenario.CostPerCrab; // 100.000.200 đ

    private async Task<(long UserId, HttpClient Client)> InvestorAsync(string name)
    {
        var userId = await f.CreateUserAsync(name, Roles.Investor);
        var client = f.Client(userId, Roles.Investor, Roles.Customer);
        var disclosure = await Br15Fixture.Body(await client.GetAsync("/api/risk-disclosures/active"));
        await Br15Fixture.Body(await client.PostAsJsonAsync("/api/risk-acknowledgements",
            new { riskDisclosureId = disclosure.GetProperty("riskDisclosureId").GetInt64(), scrolledToEnd = true }));
        return (userId, client);
    }

    /// <summary>Giữ chỗ theo phần trăm vốn mục tiêu rồi lấy mã chuyển khoản; trả về mã đối chiếu, số tiền và mã yêu cầu.</summary>
    private async Task<(string Reference, long Amount, long PaymentRequestId, long ContributionId)> ReserveAsync(HttpClient investor, string batchCode, decimal pct)
    {
        var reserved = await Br15Fixture.Body(await investor.PostAsJsonAsync($"/api/batches/{batchCode}/contributions", new { pct }));
        var contributionId = reserved.GetProperty("contributionId").GetInt64();
        // BR-072: khoản góp chỉ xác nhận khi đủ tiền và đủ chữ ký, nên lập sẵn hợp đồng đủ hai chữ ký
        await using (var db = f.OpenDb())
            await SignedContractSeed.AddFullySignedAsync(db, contributionId);
        var payment = await Br15Fixture.Body(await investor.PostAsync($"/api/contributions/{contributionId}/payment-requests", null));
        Assert.Equal("Pending", payment.GetProperty("status").GetString());
        return (payment.GetProperty("referenceCode").GetString()!, payment.GetProperty("amount").GetInt64(),
            payment.GetProperty("paymentRequestId").GetInt64(), contributionId);
    }

    private async Task PayoutAccountAsync(long operatorId)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var partyId = await db.Operators.Where(o => o.OperatorId == operatorId).Select(o => o.PartyId).SingleAsync();
        var legalName = await db.Parties.Where(p => p.PartyId == partyId).Select(p => p.LegalName).SingleAsync();
        var existing = await db.PayoutAccounts.SingleOrDefaultAsync(p => p.OwnerOperatorId == operatorId && p.Status == "Active");
        if (existing is not null)
        {
            existing.AccountHolderName = legalName;
            existing.NameMatchStatus = "Matched";
            existing.UpdatedAt = now;
        }
        else
        {
            db.PayoutAccounts.Add(new PayoutAccount
            {
                OwnerOperatorId = operatorId, BankCode = "VCB", AccountNo = $"{f.Next():D10}", AccountHolderName = legalName,
                NameMatchStatus = "Matched", Status = "Active", CreatedAt = now, UpdatedAt = now,
            });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Ghi thẳng phiếu nhận hàng đã kiểm xong, đủ số con được cấp vốn, mỗi con một hộp kèm ảnh thả cua (điều kiện của mốc nhận cua).</summary>
    private async Task ReceiveAndStockAsync(Br15Scenario.BatchHandle batch, int count)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var supplier = new Party
        {
            LegalName = $"Vựa cua {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        supplier.Roles.Add(new PartnerRole { RoleType = "Supplier", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(supplier);
        await db.SaveChangesAsync();
        var po = new ProcurementOrder
        {
            PoNo = $"PO{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, SupplierPartyId = supplier.PartyId, OrderedOn = DateOnly.FromDateTime(now.UtcDateTime),
            AgreedSpec = "Cua thịt", Quantity = count, UnitPrice = 250_000, Status = "Received", CreatedBy = batch.Farmer.UserId, CreatedAt = now, UpdatedAt = now,
        };
        db.ProcurementOrders.Add(po);
        await db.SaveChangesAsync();
        var lot = new SupplyLot
        {
            LotCode = $"LN{Guid.NewGuid():N}"[..12], ProcurementOrderId = po.SupplyRecordId, BatchId = batch.BatchId, OriginRegion = "Năm Căn, Cà Mau",
            HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)), DeclaredSpecies = "Scylla paramamosain", DeclaredCount = count,
            DeclaredWeightKg = count * 0.4m, CreatedAt = now,
        };
        db.SupplyLots.Add(lot);
        await db.SaveChangesAsync();
        var receipt = new GoodsReceipt
        {
            ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, ReceivedAt = now, ReceivedBy = batch.Farmer.UserId,
            AcceptedCount = count, AcceptedWeightG = count * 400, Status = "Completed", CompletedAt = now, CreatedAt = now,
        };
        db.GoodsReceipts.Add(receipt);
        var stockPhoto = new Evidence
        {
            BatchId = batch.BatchId, MediaType = "Photo", FileUri = "test/tha-cua.jpg", Sha256 = new string('d', 64), CapturedAt = now, ReceivedAt = now,
            Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
        };
        db.Evidences.Add(stockPhoto);
        await db.SaveChangesAsync();

        var crabs = Enumerable.Range(0, count).Select(_ => new CrabUnit
        {
            CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(), BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
            Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 400, InventoryStatus = "Holding",
            ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
        }).ToList();
        db.CrabUnits.AddRange(crabs);
        await db.SaveChangesAsync();
        var slots = await db.PhysicalSlots.Where(s => s.OperatorId == batch.Farmer.OperatorId).OrderBy(s => s.SlotCode).Take(count).ToListAsync();
        for (var i = 0; i < count; i++)
        {
            db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slots[i].SlotId, AllocatedAt = now, CreatedAt = now });
            slots[i].Status = "Occupied";
            db.BoxAssignments.Add(new BoxAssignment
            {
                CrabUnitId = crabs[i].CrabUnitId, BatchId = batch.BatchId, SlotId = slots[i].SlotId, AssignedAt = now, Reason = "Stock",
                ActorId = batch.Farmer.UserId, EvidenceId = stockPhoto.EvidenceRecordId, CreatedAt = now,
            });
        }
        db.HoldingOperations.Add(new HoldingOperation
        {
            HoldingCode = $"HO{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, Method = "Hộp RAS", StockedAt = now.AddDays(-Br15Scenario.HoldingDaysElapsed),
            ExpectedEndDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime), ResponsibleUserId = batch.Farmer.UserId, Status = "Active", CreatedAt = now,
        });
        await db.SaveChangesAsync();
        await db.Batches.Where(b => b.BatchId == batch.BatchId)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "InProduction").SetProperty(b => b.StockedAt, now));
    }

    /// <summary>Bằng chứng của mốc giữa vụ: ảnh thiết bị cho mọi hộp đang nuôi và biên bản thăm trại do Nhân viên kiểm phẩm lập tại trại.</summary>
    private async Task MidCycleEvidenceAsync(Br15Scenario.BatchHandle batch)
    {
        using var admin = f.Admin();
        var camera = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/devices",
            new { deviceCode = $"RC-{f.Next()}", deviceType = "RailCamera", operatorId = batch.Farmer.OperatorId, rackCode = "R01" }));
        await using (var db = f.OpenDb())
        {
            var deviceId = await db.Devices.Where(d => d.DeviceCode == camera.GetProperty("device").GetProperty("deviceCode").GetString()).Select(d => d.DeviceId).SingleAsync();
            var now = DateTimeOffset.UtcNow;
            foreach (var slot in await db.BoxAssignments.Where(x => x.BatchId == batch.BatchId && x.LeftAt == null).Select(x => x.SlotId).ToListAsync())
                db.DeviceImages.Add(new DeviceImage
                {
                    DeviceId = deviceId, BatchId = batch.BatchId, SlotId = slot, MessageId = Guid.NewGuid(), CapturedAt = now, ReceivedAt = now, FileUri = "devices/test.jpg",
                    Sha256 = new string('a', 64), CrabDetected = true, CreatedAt = now,
                });
            await db.SaveChangesAsync();
        }
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/batches/{batch.Code}/site-visits", null));
        long assignmentId, qcUserId;
        await using (var db = f.OpenDb())
        {
            var assignment = await db.QcAssignments.Where(x => x.BatchId == batch.BatchId && x.AssignmentKind == "SiteVisit").SingleAsync();
            (assignmentId, qcUserId) = (assignment.QcRecordId, assignment.QcUserId);
        }
        using var qc = f.Client(qcUserId, Roles.QcInspector);
        var visitTask = (await Br15Fixture.Body(await qc.GetAsync("/api/qc/tasks"))).EnumerateArray().Single(t => t.GetProperty("assignmentId").GetInt64() == assignmentId);
        var boxes = visitTask.GetProperty("requiredBoxCodes").EnumerateArray().Select(x => x.GetString()!).ToArray();
        Assert.Equal(40, boxes.Length); // 20% của 200 hộp đang nuôi
        var form = new MultipartFormDataContent
        {
            { new StringContent("8.7601"), "Latitude" }, { new StringContent("105.0502"), "Longitude" },
            { new StringContent(string.Join(',', boxes)), "BoxCodes" }, { new StringContent(boxes.Length.ToString()), "CrabsSeen" },
            { new StringContent("Các hộp đủ nước, cua khoẻ, nhật ký khớp"), "Findings" },
        };
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("visit"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "visit.jpg");
        await Br15Fixture.Body(await qc.PostAsync($"/api/qc/site-visits/{assignmentId}/report", form));
    }

    /// <summary>Người nuôi xin mốc, Admin duyệt rồi gửi lệnh chi sang ngân hàng; trả về mã lệnh chi, số tiền và trạng thái ngay sau khi gửi.</summary>
    private async Task<(long InstructionId, long Amount, string StatusAfterSend)> RequestReleaseSendAsync(Br15Scenario.BatchHandle batch, int trancheNo)
    {
        using var farmer = batch.Farmer.Client(f);
        using var admin = f.Admin();
        var requested = await Br15Fixture.Body(await farmer.PostAsync($"/api/batches/{batch.Code}/tranches/{trancheNo}/request", null));
        Assert.Equal("Requested", requested.GetProperty("status").GetString());
        var released = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/tranches/{requested.GetProperty("trancheId").GetInt64()}/release", null));
        Assert.Equal("Created", released.GetProperty("instructionStatus").GetString());
        var instructionId = released.GetProperty("instructionId").GetInt64();
        var sent = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{instructionId}/send", null));
        return (instructionId, sent.GetProperty("amount").GetInt64(), sent.GetProperty("status").GetString()!);
    }

    private async Task<string> InstructionStatusAsync(long instructionId)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).Select(i => i.Status).SingleAsync();
    }

    private async Task<JsonElement> MoneyAsync(HttpClient investor, string batchCode)
        => await Br15Fixture.Body(await investor.GetAsync($"/api/batches/{batchCode}/money-summary"));

    [Fact]
    public async Task Bank_opens_the_lot_account_money_arrives_and_each_milestone_is_paid_out_through_the_bank()
    {
        await f.CreateUserAsync("Kiểm phẩm thăm trại", Roles.QcInspector);

        // ---------- 1. Duyệt Lô: ngân hàng mở tài khoản của Lô ----------
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        string accountNo;
        long accountId;
        await using (var db = f.OpenDb())
        {
            var account = await db.BatchAccounts.SingleAsync(a => a.BatchId == batch.BatchId);
            (accountNo, accountId) = (account.ProviderAccountNo, account.BatchRecordId);
            Assert.Equal("Open", account.Status);
            Assert.Equal(BankLedger.ProviderName, account.ProviderName);
            Assert.True(await db.AuditLogs.AnyAsync(a => a.EntityType == "batch_account" && a.EntityId == accountId && a.ActionType == "create"));
        }
        Assert.StartsWith("MB", accountNo);
        var bankAccount = f.Ledger.FindAccount(accountNo);
        Assert.NotNull(bankAccount);
        Assert.Equal(batch.Code, bankAccount.BatchCode);
        Assert.False(bankAccount.Adopted);
        Assert.Equal(0, f.Ledger.BalanceOf(accountNo));

        // ---------- 2. Góp vốn: ngân hàng tự chuyển khoản sau 5 giây rồi báo có ----------
        var (investorA, clientA) = await InvestorAsync("Nhà đầu tư A");
        var (_, clientB) = await InvestorAsync("Nhà đầu tư B");
        var a = await ReserveAsync(clientA, batch.Code, 60m);
        var b = await ReserveAsync(clientB, batch.Code, 40m);
        Assert.Equal(Target, a.Amount + b.Amount);
        // Màn hình thanh toán hỏi lại 3 giây một lần: không sinh mã thu tiền thứ hai ở ngân hàng
        await Br15Fixture.Body(await clientA.GetAsync($"/api/payment-requests/{a.PaymentRequestId}"));
        Assert.Equal(2, (await f.BankStateAsync()).GetProperty("intents").EnumerateArray().Count(i => i.GetProperty("accountNo").GetString() == accountNo));

        await f.RunBankAsync(4);
        Assert.Equal("Pending", (await Br15Fixture.Body(await clientA.GetAsync($"/api/payment-requests/{a.PaymentRequestId}"))).GetProperty("status").GetString());
        await f.RunBankAsync(1.5);

        Assert.Equal("Paid", (await Br15Fixture.Body(await clientA.GetAsync($"/api/payment-requests/{a.PaymentRequestId}"))).GetProperty("status").GetString());
        await using (var db = f.OpenDb())
        {
            Assert.Equal(["Confirmed", "Confirmed"], await db.Contributions.Where(c => c.BatchId == batch.BatchId).Select(c => c.Status).ToListAsync());
            var incoming = await db.ProviderTransactions.Where(t => t.BatchAccountId == accountId && t.Direction == "In").ToListAsync();
            Assert.Equal(2, incoming.Count);
            Assert.All(incoming, t => { Assert.StartsWith("MBI-", t.ProviderTxnId); Assert.Equal("Matched", t.MatchStatus); });
            Assert.Equal(Target, (long)incoming.Sum(t => t.Amount));
            Assert.True(await db.AuditLogs.AnyAsync(x => x.EntityType == "provider_transaction" && x.ActionType == "receive" && x.EntityId == incoming[0].PaymentRecordId));
        }
        Assert.Equal(Target, f.Ledger.BalanceOf(accountNo));

        // Ngân hàng phát lại đúng lần báo có đó: CrabShare trả Duplicate, không ghi giao dịch thứ ba
        var deliveries = (await f.BankStateAsync()).GetProperty("deliveries").EnumerateArray().Where(x => x.GetProperty("body").GetString()!.Contains(accountNo)).ToList();
        Assert.Equal(2, deliveries.Count);
        Assert.All(deliveries, d => Assert.Equal("Delivered", d.GetProperty("status").GetString()));
        var replay = await f.Bank.GetTestClient().PostAsync($"/api/bank/deliveries/{deliveries[0].GetProperty("id").GetInt64()}/replay", JsonContent.Create(new { }));
        var replayed = JsonDocument.Parse(await replay.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(200, replayed.GetProperty("lastStatusCode").GetInt32());
        Assert.Contains("Duplicate", replayed.GetProperty("lastResponse").GetString());
        await using (var db = f.OpenDb())
            Assert.Equal(2, await db.ProviderTransactions.CountAsync(t => t.BatchAccountId == accountId));

        // ---------- 3. Chốt vốn, nhận cua, thả vào hộp ----------
        Assert.Equal("CapitalClosed", await Br15Scenario.CloseFundingAsync(f, batch.BatchId));
        await ReceiveAndStockAsync(batch, 200);
        await PayoutAccountAsync(batch.Farmer.OperatorId);
        var before = await MoneyAsync(clientA, batch.Code);
        Assert.Equal(Target, before.GetProperty("batch").GetProperty("contributed").GetInt64());
        Assert.Equal(0, before.GetProperty("batch").GetProperty("disbursed").GetInt64());
        Assert.Equal(Target, before.GetProperty("batch").GetProperty("heldInAccount").GetInt64());

        // ---------- 4. Mốc 1 (nhận cua): gửi lệnh chi, ngân hàng tự chi sau 3 giây rồi báo kết quả ----------
        var first = await RequestReleaseSendAsync(batch, 1);
        Assert.Equal("Sent", first.StatusAfterSend);
        await using (var db = f.OpenDb())
            Assert.False(await db.ProviderTransactions.AnyAsync(t => t.InstructionId == first.InstructionId)); // chưa có tiền ra khi ngân hàng chưa báo
        Assert.Equal(0, (await MoneyAsync(clientA, batch.Code)).GetProperty("batch").GetProperty("disbursed").GetInt64());
        using (var admin = f.Admin())
            Assert.Equal("payment.instruction_already_sent",
                await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/payment-instructions/{first.InstructionId}/send", null)));

        await f.RunBankAsync(2);
        Assert.Equal("Sent", await InstructionStatusAsync(first.InstructionId));
        await f.RunBankAsync(1.5);

        Assert.Equal("Succeeded", await InstructionStatusAsync(first.InstructionId));
        await using (var db = f.OpenDb())
        {
            var outgoing = await db.ProviderTransactions.SingleAsync(t => t.InstructionId == first.InstructionId);
            Assert.Equal("Out", outgoing.Direction);
            Assert.StartsWith("MBO-", outgoing.ProviderTxnId);
            Assert.Equal(first.Amount, (long)outgoing.Amount);
            foreach (var action in new[] { "send", "provider_confirm" })
                Assert.True(await db.AuditLogs.AnyAsync(x => x.EntityType == "payment_instruction" && x.EntityId == first.InstructionId && x.ActionType == action), action);
        }
        var afterFirst = await MoneyAsync(clientA, batch.Code);
        Assert.Equal(first.Amount, afterFirst.GetProperty("batch").GetProperty("disbursed").GetInt64());
        Assert.Equal(Target - first.Amount, afterFirst.GetProperty("batch").GetProperty("heldInAccount").GetInt64());
        Assert.Equal(Target - first.Amount, f.Ledger.BalanceOf(accountNo));

        // ---------- 5. Mốc 2 (giữa vụ): ngân hàng từ chối lần đầu, Admin gửi lại, lần hai thành công ----------
        await MidCycleEvidenceAsync(batch);
        f.Ledger.UpdateSettings(null, null, null, null, rejectNextPayout: true);
        var second = await RequestReleaseSendAsync(batch, 2);
        Assert.Equal("Sent", second.StatusAfterSend);
        await f.RunBankAsync(3);
        Assert.Equal("Failed", await InstructionStatusAsync(second.InstructionId));
        Assert.Equal(Target - first.Amount, f.Ledger.BalanceOf(accountNo)); // bị từ chối: không đồng nào rời tài khoản
        await using (var db = f.OpenDb())
        {
            Assert.False(await db.ProviderTransactions.AnyAsync(t => t.InstructionId == second.InstructionId));
            Assert.True(await db.AuditLogs.AnyAsync(x => x.EntityType == "payment_instruction" && x.EntityId == second.InstructionId && x.ActionType == "provider_reject"));
        }

        using (var admin = f.Admin())
        {
            var resent = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{second.InstructionId}/send", null));
            Assert.Equal("Sent", resent.GetProperty("status").GetString());
        }
        await f.RunBankAsync(3);
        await f.RunBankAsync(60); // không còn gì để báo lại

        Assert.Equal("Succeeded", await InstructionStatusAsync(second.InstructionId));
        await using (var db = f.OpenDb())
        {
            Assert.Equal(1, await db.ProviderTransactions.CountAsync(t => t.InstructionId == second.InstructionId));
            Assert.Equal(1, await db.PaymentInstructions.CountAsync(i => i.TrancheId != null && i.Tranche!.TrancheNo == 2 && i.BatchAccountId == accountId)); // không phát lệnh mới cho cùng một khoản
        }

        // ---------- 6. Ba số của nhà đầu tư và sổ hai bên khớp nhau ----------
        var disbursed = first.Amount + second.Amount;
        var money = await MoneyAsync(clientA, batch.Code);
        Assert.Equal(Target, money.GetProperty("batch").GetProperty("contributed").GetInt64());
        Assert.Equal(disbursed, money.GetProperty("batch").GetProperty("disbursed").GetInt64());
        Assert.Equal(Target - disbursed, money.GetProperty("batch").GetProperty("heldInAccount").GetInt64());
        Assert.Equal(a.Amount, money.GetProperty("mine").GetProperty("contributed").GetInt64());
        Assert.Equal(Target - disbursed, f.Ledger.BalanceOf(accountNo));

        var state = await f.BankStateAsync();
        var bankRow = state.GetProperty("accounts").EnumerateArray().Single(x => x.GetProperty("accountNo").GetString() == accountNo);
        Assert.Equal(Target, bankRow.GetProperty("moneyIn").GetInt64());
        Assert.Equal(disbursed, bankRow.GetProperty("moneyOut").GetInt64());
        // Mọi lần báo về CrabShare của Lô này đều đã được nhận (kể cả lần phát lại và lần báo từ chối)
        Assert.All(state.GetProperty("deliveries").EnumerateArray(), d => Assert.Equal("Delivered", d.GetProperty("status").GetString()));
        _ = investorA;
    }

    [Fact]
    public async Task The_demo_simulate_button_goes_through_the_bank_so_both_ledgers_agree()
    {
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        var (_, investor) = await InvestorAsync("Nhà đầu tư bấm nút giả lập");
        var reserved = await ReserveAsync(investor, batch.Code, 10m);
        string accountNo;
        await using (var db = f.OpenDb())
            accountNo = await db.BatchAccounts.Where(x => x.BatchId == batch.BatchId).Select(x => x.ProviderAccountNo).SingleAsync();

        // Nút "Giả lập đã chuyển khoản" trên web gọi /api/dev/payments/simulate: API nhờ ngân hàng chuyển ngay rồi nhận báo có qua webhook
        await Br15Scenario.PayAsync(f, reserved.Reference);

        Assert.Equal("Paid", (await Br15Fixture.Body(await investor.GetAsync($"/api/payment-requests/{reserved.PaymentRequestId}"))).GetProperty("status").GetString());
        Assert.Equal(reserved.Amount, f.Ledger.BalanceOf(accountNo));
        // Tới giờ tự chuyển, ngân hàng không chuyển lần nữa: không có giao dịch trả trùng, không có lệnh hoàn
        await f.RunBankAsync(30);
        await using (var db = f.OpenDb())
        {
            var account = await db.BatchAccounts.Where(x => x.BatchId == batch.BatchId).Select(x => x.BatchRecordId).SingleAsync();
            var transaction = await db.ProviderTransactions.SingleAsync(t => t.BatchAccountId == account);
            Assert.StartsWith("MBI-", transaction.ProviderTxnId);
            Assert.Equal("Confirmed", await db.Contributions.Where(c => c.ContributionId == reserved.ContributionId).Select(c => c.Status).SingleAsync());
            Assert.False(await db.PaymentInstructions.AnyAsync(i => i.BatchAccountId == account && i.InstructionType == "Refund"));
        }
        Assert.Equal(reserved.Amount, f.Ledger.BalanceOf(accountNo));
    }

    [Fact]
    public async Task Lots_that_existed_before_the_bank_are_reported_to_it_with_their_reconciled_balance()
    {
        // Một Lô có sẵn từ thời cổng giả lập trong API (tài khoản SBX…) với 5 triệu vào và 2 triệu ra đã ghi trong CrabShare
        var farmer = await f.CreateFarmerAsync(slots: 1);
        string accountNo;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var code = $"OLD-{Guid.NewGuid():N}"[..16];
            var old = new Batch
            {
                BatchCode = code, OperatorId = farmer.OperatorId, CrabType = "FatteningMudCrab", Title = "Lô có từ trước",
                SeedQuantity = 100, ExpectedOutputKg = 40, CycleDays = 90, RestockCutoffDays = 15,
                MinViableCapital = 5_000_000, TargetCapital = 10_000_000, MaxCapital = 10_000_000, MinContribution = 1_000_000,
                OperatorSharePct = 7, FrozenStockCapMonths = 4, OfftakePreorderCapPct = 60, OfftakeDepositPct = 15,
                Status = "Funding", FundingOpenAt = now.AddDays(-1), FundingDeadline = now.AddDays(10), CreatedAt = now, UpdatedAt = now,
                BatchAccount = new BatchAccount { ProviderName = "Sandbox", ProviderAccountNo = "SBX" + code.Replace("-", ""), Status = "Open", OpenedAt = now, CreatedAt = now, UpdatedAt = now },
            };
            db.Batches.Add(old);
            await db.SaveChangesAsync();
            accountNo = old.BatchAccount.ProviderAccountNo;
            foreach (var (direction, amount) in new[] { ("In", 5_000_000m), ("Out", 2_000_000m) })
                db.ProviderTransactions.Add(new ProviderTransaction
                {
                    ProviderTxnId = $"SEED-{Guid.NewGuid():N}", BatchAccountId = old.BatchAccount.BatchRecordId, Direction = direction, Amount = amount,
                    MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
                });
            await db.SaveChangesAsync();
        }
        Assert.Null(f.Ledger.FindAccount(accountNo));

        var job = ActivatorUtilities.CreateInstance<MockBankAccountSyncJob>(f.Factory.Services);
        Assert.True(await job.RunOnceAsync(CancellationToken.None));
        Assert.True(await job.RunOnceAsync(CancellationToken.None)); // chạy lại không cộng dồn

        var adopted = f.Ledger.FindAccount(accountNo);
        Assert.NotNull(adopted);
        Assert.True(adopted.Adopted);
        Assert.Equal(3_000_000, f.Ledger.BalanceOf(accountNo));
    }
}
