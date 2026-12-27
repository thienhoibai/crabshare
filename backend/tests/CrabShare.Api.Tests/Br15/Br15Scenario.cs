using System.Net.Http.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Funding;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Các bước dựng sẵn dùng chung cho test BR v1.5: bên thu mua, Lô P đang gọi vốn, vốn đã xác nhận, khách có địa chỉ giao.</summary>
public static class Br15Scenario
{
    /// <summary>Đợt lưu nuôi dựng sẵn coi như đã nuôi đủ số ngày và đến hạn hôm nay, để bắt đầu thu hoạch không bị chặn vì sớm.</summary>
    public const int HoldingDaysElapsed = 35;

    public const long CostPerCrab = 500_001;

    /// <summary>Ghi thẳng phiếu nhận đã kiểm xong và các con cua vừa nhận cho Lô kiểm thử (giá mua 250.000 đ/kg).</summary>
    public static async Task<IReadOnlyList<string>> ReceiveAsync(AppDbContext db, long batchId, long farmerUserId, int count, string inventoryStatus = "Received")
    {
        var now = DateTimeOffset.UtcNow;
        var supplier = new Party { LegalName = $"Vựa {Guid.NewGuid():N}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
        db.Parties.Add(supplier);
        await db.SaveChangesAsync();
        var po = new ProcurementOrder
        {
            PoNo = $"PO{Guid.NewGuid():N}"[..12], BatchId = batchId, SupplierPartyId = supplier.PartyId, OrderedOn = DateOnly.FromDateTime(now.UtcDateTime),
            AgreedSpec = "Cua thịt", Quantity = count, UnitPrice = 250_000, Status = "Received", CreatedBy = farmerUserId, CreatedAt = now, UpdatedAt = now,
        };
        db.ProcurementOrders.Add(po);
        await db.SaveChangesAsync();
        var lot = new SupplyLot
        {
            LotCode = $"LN{Guid.NewGuid():N}"[..12], ProcurementOrderId = po.SupplyRecordId, BatchId = batchId, OriginRegion = "Năm Căn, Cà Mau",
            HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime), DeclaredSpecies = "Scylla paramamosain", DeclaredCount = count, DeclaredWeightKg = count * 0.3m, CreatedAt = now,
        };
        db.SupplyLots.Add(lot);
        await db.SaveChangesAsync();
        var receipt = new GoodsReceipt
        {
            ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = lot.SupplyRecordId, BatchId = batchId, ReceivedAt = now, ReceivedBy = farmerUserId,
            AcceptedCount = count, AcceptedWeightG = count * 300, Status = "Completed", CompletedAt = now, CreatedAt = now,
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync();
        var codes = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var crab = new CrabUnit
            {
                CrabCode = $"CU{Guid.NewGuid():N}"[..12].ToUpperInvariant(), BatchId = batchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 300, InventoryStatus = inventoryStatus, ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.CrabUnits.Add(crab);
            codes.Add(crab.CrabCode);
        }
        await db.SaveChangesAsync();
        return codes;
    }

    public static async Task<long> OfftakeBuyerAsync(Br15Fixture f)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var party = new Party
        {
            LegalName = $"Nhà hàng thu mua {f.Next()}", PartyType = "Company", VerificationStatus = "Verified", VerifiedAt = now,
            RegisteredAt = now, CreatedAt = now, UpdatedAt = now,
        };
        party.Roles.Add(new PartnerRole { RoleType = "OfftakeBuyer", Status = "Active", ValidFrom = now, CreatedAt = now, UpdatedAt = now });
        db.Parties.Add(party);
        await db.SaveChangesAsync();
        return party.PartyId;
    }

    public static object Terms(long buyerId, int planned = 200, string crabType = "FatteningMudCrab", long floor = 300_000, bool holding = true) => new
    {
        title = "Lô cua thịt thử nghiệm", crabType, plannedQuantity = planned, hasHolding = holding, holdingDays = holding ? 35 : (int?)null,
        expectedAvgWeightG = 420, expectedGrade = "Cấp 1", saleDays = 14, deliveryRadiusKm = 100,
        expectedReceiptDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(40)),
        minViableCapital = 30_000_000, minViableBasis = "Chi phí cố định 30 triệu", minPreorderRatioPct = 30m,
        survivalThresholdPct = 85m, baseRemunerationPct = 10m,
        remunerationTiers = new[]
        {
            new { survivalFromPct = 0m, survivalToPct = 85m, ratePct = 5m },
            new { survivalFromPct = 85m, survivalToPct = 100m, ratePct = 10m },
        },
        floorPricePerKg = floor, offtakeBuyerPartyId = buyerId, settlementBasis = "StandardCost",
        offers = new[]
        {
            new { specCode = "FAT-L-G1", pricePerKg = 450_000L, conversionWeightG = 450, offeredQuantity = Math.Min(120, planned) },
            new { specCode = "FAT-M-G1", pricePerKg = 380_000L, conversionWeightG = 350, offeredQuantity = Math.Min(80, planned) },
        },
    };

    /// <summary>Tổng 100.000.001 đ cho 200 con: Chi phí chuẩn mỗi con 500.001 đ.</summary>
    public static object CostPlan() => new
    {
        items = new object[]
        {
            new { category = "Seed", description = "Cua giống 200 con", quantity = 200m, unit = "con", unitPrice = 250_000L },
            new { category = "Feed", description = "Thức ăn", quantity = 1m, unit = "gói", unitPrice = 20_000_001L, basis = "Khoán thức ăn tươi trọn vụ theo hợp đồng cung ứng" },
            new { category = "Utilities", description = "Điện nước", quantity = 1m, unit = "gói", unitPrice = 10_000_000L, basis = "Khoán điện bơm, lọc sinh học và xử lý nước RAS trọn vụ" },
            new { category = "Labour", description = "Nhân công", quantity = 1m, unit = "gói", unitPrice = 10_000_000L },
            new { category = "MortalityReserve", description = "Dự phòng hao hụt", quantity = 1m, unit = "gói", unitPrice = 10_000_000L },
        },
    };

    public sealed record BatchHandle(string Code, long BatchId, Br15Fixture.Farmer Farmer, long BuyerPartyId);

    /// <summary>Lô P đã duyệt, đang gọi vốn; tỷ lệ đặt trước tối thiểu có thể hạ về 0 cho test không có đơn.
    /// <paramref name="legacyFunding"/> đưa Lô về quy tắc góp vốn cũ (không giới hạn mỗi người, mức thấp nhất 1 triệu) mà các test nền đang dựa vào.</summary>
    public static async Task<BatchHandle> FundingBatchAsync(Br15Fixture f, bool zeroPreorderRatio = false, int slots = 250, bool legacyFunding = true)
    {
        var farmer = await f.CreateFarmerAsync(slots);
        var buyer = await OfftakeBuyerAsync(f);
        using var client = farmer.Client(f);
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(client, "/api/batches", Terms(buyer)));
        var code = created.GetProperty("batchCode").GetString()!;
        // Fixture dùng chung cho bộ test nền BR v1.5 (có MortalityReserve / Restock của lô lịch sử).
        await using (var dbLegacy = f.OpenDb())
            await dbLegacy.Batches.Where(b => b.BatchCode == code)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.SourcingPolicy, "Legacy"));
        await Br15Fixture.Body(await client.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        await Br15Fixture.Body(await client.PostAsync($"/api/batches/{code}/submit", null));
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new
        {
            fundingOpenAt = DateTimeOffset.UtcNow.AddMinutes(-1), fundingDeadline = DateTimeOffset.UtcNow.AddDays(10),
        }));
        await using var db = f.OpenDb();
        if (legacyFunding)
            await db.Batches.Where(b => b.BatchCode == code).ExecuteUpdateAsync(s => s
                .SetProperty(b => b.FundingPolicyVersion, (int?)null)
                .SetProperty(b => b.MaxInvestorContribution, (decimal?)null)
                .SetProperty(b => b.MinContribution, 1_000_000m));
        var batch = await db.Batches.SingleAsync(b => b.BatchCode == code);
        if (zeroPreorderRatio)
        {
            // Tỷ lệ đặt trước tối thiểu là của từng Lô (BR-077): hạ của chính Lô này về 0.
            batch.MinPreorderRatioPct = 0;
            await db.SaveChangesAsync();
        }
        return new BatchHandle(code, batch.BatchId, farmer, buyer);
    }

    /// <summary>Lô T đã duyệt, đang nhận đặt trước.</summary>
    public static async Task<BatchHandle> TBatchAsync(Br15Fixture f, bool holding = true)
    {
        var farmer = await f.CreateFarmerAsync();
        var buyer = await OfftakeBuyerAsync(f);
        using var admin = f.Admin();
        var created = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, "/api/admin/batches", new
        {
            batchMode = "T", operatorId = farmer.OperatorId, terms = Terms(buyer, holding: holding),
        }));
        var code = created.GetProperty("batchCode").GetString()!;
        await Br15Fixture.Body(await admin.PutAsJsonAsync($"/api/batches/{code}/cost-plan", CostPlan(), Br15Fixture.Json));
        await Br15Fixture.Body(await admin.PostAsync($"/api/batches/{code}/submit", null));
        await Br15Fixture.Body(await admin.PostAsJsonAsync($"/api/admin/batches/{code}/approve", new { preorderDeadline = DateTimeOffset.UtcNow.AddDays(10) }));
        await using var db = f.OpenDb();
        return new BatchHandle(code, await db.Batches.Where(b => b.BatchCode == code).Select(b => b.BatchId).SingleAsync(), farmer, buyer);
    }

    /// <summary>Nhà đầu tư góp được vào Lô mới: đã xác minh, có số CCCD, đã xác nhận bản công bố rủi ro.</summary>
    public static async Task<(long UserId, HttpClient Client)> FundingInvestorAsync(Br15Fixture f)
    {
        var userId = await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        await f.GiveIdNumberAsync(userId);
        var client = f.Client(userId, Roles.Investor, Roles.Customer);
        var rd = await Br15Fixture.Body(await client.GetAsync("/api/risk-disclosures/active"));
        await Br15Fixture.Body(await client.PostAsJsonAsync("/api/risk-acknowledgements",
            new { riskDisclosureId = rd.GetProperty("riskDisclosureId").GetInt64(), scrolledToEnd = true }));
        return (userId, client);
    }

    /// <summary>Lập hợp đồng của khoản góp rồi ký phần nhà đầu tư. Trả về mã hợp đồng.</summary>
    public static async Task<long> SignAsInvestorAsync(HttpClient investor, long contributionId)
    {
        var contract = await Br15Fixture.Body(await investor.PostAsync($"/api/contributions/{contributionId}/contract", null));
        var contractId = contract.GetProperty("contractId").GetInt64();
        await Br15Fixture.Body(await investor.PostAsync($"/api/contracts/{contractId}/sign", null));
        return contractId;
    }

    /// <summary>Xin mã chuyển khoản của khoản góp, trả về mã đối chiếu.</summary>
    public static async Task<string> PaymentReferenceAsync(HttpClient investor, long contributionId)
        => (await Br15Fixture.Body(await investor.PostAsync($"/api/contributions/{contributionId}/payment-requests", null)))
            .GetProperty("referenceCode").GetString()!;

    /// <summary>Khoản góp đã xác nhận ghi thẳng vào CSDL (bỏ qua VietQR và ký số).</summary>
    public static async Task<long> ConfirmedContributionAsync(Br15Fixture f, long batchId, long amount, long? investorId = null)
    {
        var investor = investorId ?? await f.CreateUserAsync("Nhà đầu tư", Roles.Investor);
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var contribution = new Contribution
        {
            BatchId = batchId, InvestorId = investor, Amount = amount, Status = "Confirmed", ReservedAt = now, ExpiresAt = now,
            ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
        };
        db.Contributions.Add(contribution);
        await db.SaveChangesAsync();
        // Tiền góp vào tài khoản của Lô như giao dịch đã đối soát (BR-232: số dư dẫn xuất từ giao dịch tiền).
        if (await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => (long?)a.BatchRecordId).SingleOrDefaultAsync() is { } account)
        {
            db.ProviderTransactions.Add(new ProviderTransaction
            {
                ProviderTxnId = $"TEST-{Guid.NewGuid():N}", BatchAccountId = account, Direction = "In", Amount = amount,
                ReferenceCode = $"GV{contribution.ContributionId}", MatchStatus = "Matched", OccurredAt = now, ReceivedAt = now,
            });
            await db.SaveChangesAsync();
        }
        return investor;
    }

    /// <summary>Chốt gọi vốn ngay (đặt hạn về quá khứ rồi chạy FundingCloseService).</summary>
    public static async Task<string?> CloseFundingAsync(Br15Fixture f, long batchId)
    {
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == batchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.FundingDeadline, DateTimeOffset.UtcNow.AddSeconds(-1)));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var outcome = await scope.ServiceProvider.GetRequiredService<FundingCloseService>().CloseBatchAsync(batchId, CancellationToken.None);
        return outcome?.Outcome;
    }

    public sealed record Customer(long UserId, long PartyId, long SiteId)
    {
        /// <summary>
        /// Người đặt trước. Lô gọi vốn chỉ nhận nhà đầu tư của Lô, nên mặc định gửi đơn đầu tiên thì người này được ghi một phần góp vốn
        /// tách từ khoản đã có (tổng vốn của Lô không đổi). <paramref name="investor"/> = false để thử người chưa góp.
        /// </summary>
        public HttpClient Client(Br15Fixture f, bool investor = true)
        {
            if (!investor) return f.Client(UserId, Roles.Customer);
            var client = f.Factory.CreateDefaultClient(new InvestFirst(f, UserId));
            client.DefaultRequestHeaders.Add("X-Test-User", UserId.ToString());
            client.DefaultRequestHeaders.Add("X-Test-Roles", Roles.Customer);
            return client;
        }
    }

    private sealed class InvestFirst(Br15Fixture f, long userId) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath == "/api/preorders")
            {
                using var body = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                await InvestAsync(f, body.RootElement.GetProperty("batchCode").GetString()!, userId);
            }
            return await base.SendAsync(request, ct);
        }
    }

    /// <summary>Ghi 1 đồng góp vốn đã xác nhận cho người dùng, trừ vào khoản lớn nhất của Lô để tổng không đổi.</summary>
    public static async Task InvestAsync(Br15Fixture f, string batchCode, long userId)
    {
        await using var db = f.OpenDb();
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchCode == batchCode);
        if (batch.BatchMode != "P" || await db.Contributions.AnyAsync(c => c.BatchId == batch.BatchId && c.InvestorId == userId)) return;
        var now = DateTimeOffset.UtcNow;
        if (!await db.Investors.AnyAsync(i => i.UserId == userId))
            db.Investors.Add(new Investor { UserId = userId, InvestorKind = "Individual", VerificationStatus = "Verified", VerifiedAt = now, CreatedAt = now });
        await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed" && c.Amount > 1).OrderByDescending(c => c.Amount).Take(1)
            .ExecuteUpdateAsync(x => x.SetProperty(c => c.Amount, c => c.Amount - 1));
        db.Contributions.Add(new Contribution
        {
            BatchId = batch.BatchId, InvestorId = userId, Amount = 1, Status = "Confirmed", ReservedAt = now, ExpiresAt = now,
            ConfirmedAt = now, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>Khách B2B mặc định có điểm nhận tại Cà Mau trong bán kính 100 km.</summary>
    public static async Task<Customer> CustomerAsync(Br15Fixture f, decimal latitude = 9.1769m, decimal longitude = 105.1509m)
    {
        var userId = await f.CreateUserAsync("Khách sỉ", Roles.Customer);
        var partyId = await f.PartyIdOfUserAsync(userId);
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var site = new PartySite
        {
            PartyId = partyId, SiteCode = $"DC-{f.Next()}", SiteType = "DeliveryAddress", Name = "Nhà hàng Hải Sản", AddressLine = "Điểm nhận thử",
            DeliveryPinConfirmed = true, Province = "Cà Mau", Latitude = latitude, Longitude = longitude, ContactName = "Anh Bếp Trưởng", ContactPhone = "0909000111",
            IsDefault = true, Status = "Active", CreatedAt = now, UpdatedAt = now,
        };
        db.PartySites.Add(site);
        await db.SaveChangesAsync();
        return new Customer(userId, partyId, site.PartyRecordId);
    }

    public sealed record CrabSet(BatchHandle Batch, IReadOnlyList<string> CrabCodes, long SupplierPartyId);

    /// <summary>
    /// Nhân viên kiểm phẩm được phân cân phân hạng Lô, đã nhận lịch và điểm danh tại trại hôm nay. Ghi thẳng vào CSDL cho các bộ test
    /// không kiểm luồng lịch thu hoạch (luồng đó kiểm ở HarvestQc*Tests).
    /// </summary>
    public static async Task<HttpClient> WeigherAsync(Br15Fixture f, string batchCode)
        => f.Client(await ArriveInspectorAsync(f, batchCode), Roles.QcInspector);

    /// <summary>Dựng kế hoạch buổi (không giới hạn khung giờ) và người kiểm đã có mặt, để Lô bắt đầu thu hoạch được.</summary>
    public static async Task<long> ArriveInspectorAsync(Br15Fixture f, string batchCode)
    {
        await using var db = f.OpenDb();
        // Cùng đồng hồ với API để "điểm danh hôm nay" đúng cả khi bộ test thay đồng hồ.
        var now = f.Factory.Services.GetRequiredService<TimeProvider>().GetUtcNow();
        var batch = await db.Batches.AsNoTracking().SingleAsync(b => b.BatchCode == batchCode);
        var assignment = await db.QcAssignments.SingleOrDefaultAsync(a => a.BatchId == batch.BatchId && a.AssignmentKind == "GradingSession" && a.Status == "Assigned");
        if (assignment is null)
        {
            assignment = new QcAssignment
            {
                AssignmentKind = "GradingSession", BatchId = batch.BatchId, TargetType = "Batch", TargetId = batch.BatchId,
                QcUserId = await f.CreateUserAsync("Kiểm phẩm cân", Roles.QcInspector), AssignedAt = now, Status = "Assigned",
            };
            db.QcAssignments.Add(assignment);
        }
        assignment.ResponseStatus = "Accepted";
        assignment.RespondedAt ??= now;
        assignment.ArrivedAt = now;
        assignment.ArrivalMethod = "Direct";
        if (batch.HasHolding && !await db.HarvestVisits.AnyAsync(v => v.BatchId == batch.BatchId))
            db.HarvestVisits.Add(new HarvestVisit
            {
                BatchId = batch.BatchId, ScheduledDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime),
                StartedAt = batch.Status is "Harvesting" or "Liquidating" ? now : null, CreatedAt = now, UpdatedAt = now,
            });
        await db.SaveChangesAsync();
        return assignment.QcUserId;
    }

    /// <summary>
    /// Lô P đã mở với 200 con được cấp vốn, trại có <paramref name="slots"/> hộp; ghi thẳng <paramref name="count"/> con đã nhận
    /// (bỏ qua bước kiểm đầu vào), và nếu <paramref name="boxed"/> thì xếp mỗi con vào hộp 0001, 0002… và Lô chuyển InProduction.
    /// </summary>
    public static async Task<CrabSet> CrabsAsync(Br15Fixture f, int count, bool boxed = true, int slots = 250)
    {
        var batch = await FundingBatchAsync(f, zeroPreorderRatio: true, slots: slots);
        await ConfirmedContributionAsync(f, batch.BatchId, 200 * CostPerCrab);
        if (await CloseFundingAsync(f, batch.BatchId) != "CapitalClosed") throw new InvalidOperationException("Lô không mở được.");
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
        await db.SaveChangesAsync();
        var codes = new List<string>();
        var slotRows = await db.PhysicalSlots.Where(s => s.OperatorId == batch.Farmer.OperatorId).OrderBy(s => s.SlotCode).ToListAsync();
        for (var i = 0; i < count; i++)
        {
            var crab = new CrabUnit
            {
                CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(), BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 400, InventoryStatus = boxed ? "Holding" : "Received",
                ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.CrabUnits.Add(crab);
            await db.SaveChangesAsync();
            codes.Add(crab.CrabCode);
            if (boxed)
            {
                var slot = slotRows[i];
                db.SlotAllocations.Add(new SlotAllocation { BatchId = batch.BatchId, SlotId = slot.SlotId, AllocatedAt = now, CreatedAt = now });
                slot.Status = "Occupied";
                db.BoxAssignments.Add(new BoxAssignment
                {
                    CrabUnitId = crab.CrabUnitId, BatchId = batch.BatchId, SlotId = slot.SlotId, AssignedAt = now, Reason = "Stock", ActorId = batch.Farmer.UserId, CreatedAt = now,
                });
            }
        }
        if (boxed)
        {
            db.HoldingOperations.Add(new HoldingOperation
            {
                HoldingCode = $"HO{Guid.NewGuid():N}"[..12], BatchId = batch.BatchId, Method = "Hộp RAS", StockedAt = now.AddDays(-HoldingDaysElapsed),
                ExpectedEndDate = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).DateTime), ResponsibleUserId = batch.Farmer.UserId, Status = "Active", CreatedAt = now,
            });
            await db.Batches.Where(b => b.BatchId == batch.BatchId)
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, "InProduction").SetProperty(b => b.StockedAt, now));
        }
        await db.SaveChangesAsync();
        return new CrabSet(batch, codes, supplier.PartyId);
    }

    /// <summary>JPEG nhỏ hợp lệ để gửi như ảnh thiết bị.</summary>
    public static byte[] Jpeg(string text = "CrabShare")
    {
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap)) canvas.Clear(new SkiaSharp.SKColor((byte)(text.Length * 7 % 255), 120, 160));
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 80);
        return data.ToArray();
    }

    /// <summary>Chuyển khoản giả lập đúng mã đối chiếu (đi qua webhook như tiền thật); để trống <paramref name="amount"/> thì chuyển đúng số tiền yêu cầu.
    /// Trả về kết quả khớp giao dịch (Matched, LatePayment…).</summary>
    public static async Task<string> PayAsync(Br15Fixture f, string referenceCode, long? amount = null)
    {
        using var client = f.Admin();
        return (await Br15Fixture.Body(await client.PostAsJsonAsync("/api/dev/payments/simulate", new { referenceCode, amount })))
            .GetProperty("outcome").GetString()!;
    }

    /// <summary>Tiền về tài khoản của Lô với nội dung tuỳ ý, đi qua webhook như tiền thật. Nội dung không có mã thì giao dịch chờ đối soát (Unmatched).</summary>
    public static async Task<WebhookResult> TransferAsync(Br15Fixture f, long batchId, long amount, string content, string? txnId = null)
    {
        await using var db = f.OpenDb();
        var account = await db.BatchAccounts.Where(a => a.BatchId == batchId).Select(a => a.ProviderAccountNo).SingleAsync();
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PaymentWebhookService>().ProcessAsync(
            new ProviderPaymentNotification(txnId ?? $"BANK-{Guid.NewGuid():N}", account, amount, content, DateTimeOffset.UtcNow), CancellationToken.None);
    }
}
