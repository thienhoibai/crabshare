using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Delivery;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Settlement;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>
/// G6: phân bổ cua đã duyệt cho đợt giao sớm nhất, chuyến giao cân hai lần, nghiệm thu, cọc trừ trên cả đơn, phần còn lại, hoá đơn,
/// mất cọc và bán lại, khiếu nại, đơn có hoá đơn, đơn hàng cuối, QR đơn, dòng doanh thu (BR-160 – BR-185, BR-234).
/// Lô T không lưu nuôi: cua nhận xong đo bằng cân tay và thước kẹp rồi Nhân viên kiểm phẩm duyệt.
/// </summary>
[Trait("Category", "Database")]
public sealed partial class DeliveryTests(Br15Fixture f) : IClassFixture<Br15Fixture>
{
    // Cua thịt (bảng 3.2, 3.3): 320 g là size L; C = khối lượng ÷ CL³.
    private static readonly (decimal W, decimal Cl) LSpecial = (320m, 7.5m); // C = 0,7585 → FAT-L-G1
    private static readonly (decimal W, decimal Cl) LGrade1 = (320m, 7.95m); // C = 0,6369 → FAT-L-G1
    private static readonly (decimal W, decimal Cl) MGrade1 = (250m, 7.3m);  // C = 0,6427 → FAT-M-G1
    private static readonly (decimal W, decimal Cl) Below = (320m, 8.2m);    // C = 0,5804 → dưới chuẩn

    private sealed record Setup(Br15Scenario.BatchHandle Batch, Br15Scenario.Customer Customer, string OrderNo, HttpClient Farmer, HttpClient Buyer);

    /// <summary>Đơn trong test hẹn nhận sau nhiều ngày nhưng xuất ngay, nên nới số giờ được xuất sớm; test riêng đặt lại 12 giờ.</summary>
    private async Task SetMaxEarlyHoursAsync(decimal hours)
    {
        // Bảng tham số chỉ cho thêm giá trị mới: lần đặt sau có ngày hiệu lực muộn hơn lần trước.
        await using var db = f.OpenDb();
        var last = await db.PlatformParameters.Where(p => p.ParamKey == ParamKeys.DispatchMaxEarlyHours).OrderByDescending(p => p.EffectiveFrom)
            .Select(p => new { p.EffectiveFrom, p.Value }).FirstAsync();
        if (last.Value == hours) return;
        db.PlatformParameters.Add(new PlatformParameter { ParamKey = ParamKeys.DispatchMaxEarlyHours, Value = hours, EffectiveFrom = last.EffectiveFrom.AddSeconds(1), Note = "Test", CreatedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
    }

    /// <summary>Lô P không lưu nuôi, một nhà đầu tư đặt bao tiêu trong lúc gọi vốn, đã cọc rồi chốt vốn chuyển Sourcing (đơn Confirmed).</summary>
    private Task<Setup> OrderAsync(params (string Spec, int Crabs)[] lines) => OrderAsync(null, lines);

    /// <param name="buyerCapitalPct">Phần vốn người đặt bao tiêu góp vào Lô; mặc định 1 đồng.</param>
    private async Task<Setup> OrderAsync(int? buyerCapitalPct, params (string Spec, int Crabs)[] lines)
    {
        await SetMaxEarlyHoursAsync(100_000);
        await f.CreateUserAsync("Kiểm phẩm", Roles.QcInspector);
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 200 * Br15Scenario.CostPerCrab);
        var customer = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.InvestAsync(f, batch.Code, customer.UserId);
        var buyer = customer.Client(f);
        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = customer.SiteId,
            lines = lines.Select(l => new { specCode = l.Spec, mode = "ByCount", qtyCrabs = l.Crabs }).ToArray(),
        }));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        await using (var dbOpen = f.OpenDb())
        {
            var nowOpen = DateTimeOffset.UtcNow;
            await dbOpen.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Sourcing").SetProperty(b => b.FundedQuantity, 200).SetProperty(b => b.CapitalClosedAt, nowOpen));
            await dbOpen.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(u => u
                .SetProperty(o => o.Status, "Confirmed").SetProperty(o => o.ConfirmedAt, nowOpen));
        }
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            await db.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.HasHolding, false)
                .SetProperty(b => b.Status, "Sourcing")
                .SetProperty(b => b.FundedQuantity, 200)
                .SetProperty(b => b.CapitalClosedAt, now)
                .SetProperty(b => b.UpdatedAt, now));
            await db.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(u => u
                .SetProperty(o => o.Status, "Confirmed")
                .SetProperty(o => o.ConfirmedAt, now)
                .SetProperty(o => o.UpdatedAt, now));
            if (buyerCapitalPct is { } pct)
            {
                var total = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed").SumAsync(c => c.Amount);
                var mine = Math.Floor(total * pct / 100);
                await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.InvestorId == customer.UserId).ExecuteUpdateAsync(u => u.SetProperty(c => c.Amount, mine));
                await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.InvestorId != customer.UserId && c.Status == "Confirmed").ExecuteUpdateAsync(u => u.SetProperty(c => c.Amount, total - mine));
            }
            // Chuyển contribution sang CapitalShare để hỗ trợ biểu quyết / quyết toán nếu test cần.
            var contribs = await db.Contributions.Where(c => c.BatchId == batch.BatchId && c.Status == "Confirmed")
                .GroupBy(c => c.InvestorId).Select(g => new { InvestorId = g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync();
            foreach (var c in contribs)
                if (!await db.CapitalShares.AnyAsync(cs => cs.BatchId == batch.BatchId && cs.InvestorId == c.InvestorId))
                    db.CapitalShares.Add(new CapitalShare { BatchId = batch.BatchId, InvestorId = c.InvestorId, ConfirmedAmount = c.Amount, SnapshottedAt = now, CreatedAt = now });
            await db.SaveChangesAsync();
        }
        return new Setup(batch, customer, orderNo, batch.Farmer.Client(f), buyer);
    }

    /// <summary>Ghi thẳng một phiếu nhận đã kiểm xong với các con cua vừa nhận (bỏ qua kiểm đầu vào của G3).</summary>
    private async Task<IReadOnlyList<string>> ReceiveAsync(Br15Scenario.BatchHandle batch, int count)
    {
        await using var db = f.OpenDb();
        var now = DateTimeOffset.UtcNow;
        var supplier = new Party { LegalName = $"Vựa {f.Next()}", PartyType = "Household", VerificationStatus = "Verified", VerifiedAt = now, RegisteredAt = now, CreatedAt = now, UpdatedAt = now };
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
            HarvestedOn = DateOnly.FromDateTime(now.UtcDateTime.AddDays(-1)), DeclaredSpecies = "Scylla paramamosain", DeclaredCount = count, DeclaredWeightKg = count * 0.3m, CreatedAt = now,
        };
        db.SupplyLots.Add(lot);
        await db.SaveChangesAsync();
        var receipt = new GoodsReceipt
        {
            ReceiptNo = $"GR{Guid.NewGuid():N}"[..12], SupplyLotId = lot.SupplyRecordId, BatchId = batch.BatchId, ReceivedAt = now, ReceivedBy = batch.Farmer.UserId,
            AcceptedCount = count, AcceptedWeightG = count * 300, Status = "Completed", CompletedAt = now, CreatedAt = now,
        };
        db.GoodsReceipts.Add(receipt);
        await db.SaveChangesAsync();
        var codes = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var crab = new CrabUnit
            {
                CrabCode = $"CU{Guid.NewGuid():N}"[..10].ToUpperInvariant(), BatchId = batch.BatchId, SupplyLotId = lot.SupplyRecordId, GoodsReceiptId = receipt.SupplyRecordId,
                Species = "Scylla paramamosain", Sex = "Male", Maturity = "Mature", ReceivedWeightG = 300, InventoryStatus = "Received", ReceivedAt = now, CreatedAt = now, UpdatedAt = now,
            };
            db.CrabUnits.Add(crab);
            await db.SaveChangesAsync();
            codes.Add(crab.CrabCode);
        }
        return codes;
    }

    /// <summary>Đo tay (cân và thước kẹp) rồi Nhân viên kiểm phẩm được phân duyệt; trả mã quyết định.</summary>
    private async Task<string> GradeAsync(Setup s, string crabCode, (decimal W, decimal Cl) m)
    {
        using var weigher = await Br15Scenario.WeigherAsync(f, s.Batch.Code);
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode, procedure = "Manual" }));
        var no = session.GetProperty("sessionNo").GetString()!;
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{no}/values", new { weightG = m.W, carapaceLengthCm = m.Cl }));
        var decision = measured.GetProperty("decision").GetProperty("decisionNo").GetString()!;
        using var qc = f.Client(await QcAsync(s.Batch.BatchId), Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{decision}/approve", new { }));
        return decision;
    }

    private async Task<long> QcAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.QcAssignments.Where(a => a.BatchId == batchId && a.AssignmentKind == "GradingSession")
            .OrderByDescending(a => a.QcRecordId).Select(a => a.QcUserId).FirstAsync();
    }

    private static object Lines(JsonElement tranche, params (decimal Kg, int? Crabs)[] values)
        => tranche.GetProperty("lines").EnumerateArray().Select((l, i) => new
        {
            lineId = l.GetProperty("lineId").GetInt64(),
            dispatchedCrabs = values[i].Crabs ?? l.GetProperty("allocatedCrabs").GetInt32(),
            dispatchedKg = values[i].Kg,
        }).ToArray();

    private async Task<JsonElement> TrancheAsync(Setup s)
        => (await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/batches/{s.Batch.Code}/delivery-tranches"))).EnumerateArray()
            .Single(t => t.GetProperty("orderNo").GetString() == s.OrderNo && t.GetProperty("seq").GetInt32() == 1);

    private async Task SplitForDeliveryAsync(Setup s, int first, bool cancelRest = true)
    {
        var order = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"));
        var date = order.GetProperty("tranches")[0].GetProperty("dueDate").GetDateTime();
        var split = await Br15Fixture.Body(await s.Buyer.PutAsJsonAsync($"/api/preorders/{s.OrderNo}/tranches", new {
            tranches = new[] { (1,first), (2,10-first) }.Select(t => new { seq = t.Item1,
                dueDate = DateOnly.FromDateTime(date.AddDays(t.Item1 - 1)),
                lines = new[] { new { specCode = "FAT-L-G1", qtyCrabs = t.Item2 } } })
        }));
        if (!cancelRest) return;
        var rest = split.GetProperty("tranches")[1].GetProperty("trancheId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{rest}/cancel", new { reason = "Điều chỉnh đợt sau" }));
    }

    [Fact]
    public async Task Buyer_cancellation_uses_the_earliest_scheduled_departure_and_discloses_deposit_loss()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var path = $"/api/preorders/{s.OrderNo}";
        await SplitForDeliveryAsync(s, 5, cancelRest: false);
        var order = await Br15Fixture.Body(await s.Buyer.GetAsync(path));
        Assert.False(order.TryGetProperty("cancellationClosesAt", out var initial) && initial.ValueKind != JsonValueKind.Null);
        var deposit = order.GetProperty("depositAmount").GetInt64();
        Assert.True(deposit > 0);
        Assert.Equal(deposit, order.GetProperty("cancellationDepositLoss").GetInt64());
        foreach (var crab in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, crab, LSpecial);
        var now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var departures = new[] { now.AddHours(16), now.AddHours(12) };
        var trips = new List<string>();
        foreach (var tranche in order.GetProperty("tranches").EnumerateArray())
        {
            var trip = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer,
                $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
                new { scheduledAt = departures[trips.Count] }));
            trips.Add(trip.GetProperty("shipmentNo").GetString()!);
        }
        var locked = await Br15Fixture.Body(await s.Buyer.GetAsync(path));
        Assert.Equal(now, locked.GetProperty("cancellationClosesAt").GetDateTimeOffset());
        Assert.Equal("preorder.cancellation_closed", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(s.Buyer, path + "/cancel", new { reason = "Đổi kế hoạch" })));
        await using var db = f.OpenDb();
        var orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo && o.Status == "Confirmed").Select(o => o.OrderId).SingleAsync();
        Assert.Equal(2, await db.Shipments.CountAsync(sh => sh.OrderId == orderId && sh.Status == "Scheduled"));
        Assert.False(await db.RevenueLines.AnyAsync(r => r.OrderId == orderId && r.SourceType == "ForfeitedDeposit"));
        // Chuyến gần nhất bị huỷ: hạn phải tính lại theo chuyến còn hoạt động.
        await db.Shipments.Where(sh => sh.ShipmentNo == trips[1]).ExecuteUpdateAsync(u => u.SetProperty(sh => sh.Status, "Cancelled"));
        var available = await Br15Fixture.Body(await s.Buyer.GetAsync(path));
        Assert.Equal(departures[0].AddHours(-12), available.GetProperty("cancellationClosesAt").GetDateTimeOffset());
        var cancelled = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, path + "/cancel", new { reason = "Đổi kế hoạch" }));
        Assert.Equal("Forfeited", cancelled.GetProperty("status").GetString());
        Assert.Equal(deposit, cancelled.GetProperty("cancellationDepositLoss").GetInt64());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Prepaid_resale_delayed_notification_respects_expiry_and_the_next_buyer(bool paidInTime, bool rebooked)
    {
        var old = await OrderAsync(("FAT-L-G1", 10));
        foreach (var crab in await ReceiveAsync(old.Batch, 10)) await GradeAsync(old, crab, LSpecial);
        await Br15Fixture.Body(await Br15Fixture.PostJson(old.Buyer, $"/api/preorders/{old.OrderNo}/cancel", new { reason = "Nhà hàng bỏ cọc" }));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f);
        await using var db = f.OpenDb();
        var harvested = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-7));
        await db.Batches.Where(b => b.BatchId == old.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.ExpectedReceiptDate, harvested));
        var url = "/api/customer/resales";
        var pack = (await Br15Fixture.Body(await buyer.GetAsync(url))).EnumerateArray().Single(p => p.GetProperty("code").GetString() == old.OrderNo);
        var total = pack.GetProperty("total").GetInt64();
        var packages = new[] { new { trancheId = pack.GetProperty("trancheId").GetInt64(),
            receiveAt = (DateTimeOffset?)null } };
        async Task<string> Buy(HttpClient client, long siteId)
        {
            var result = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"{url}/{old.OrderNo}",
                new { siteId, expectedTotal = total, acceptFreshnessRisk = true, packages }));
            return result.GetProperty("orderNo").GetString()!;
        }

        var orderNo = await Buy(buyer, customer.SiteId);
        var original = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderNo == orderNo);
        var payment = await db.PaymentRequests.AsNoTracking().SingleAsync(p => p.OrderId == original.OrderId);
        var account = await db.BatchAccounts.AsNoTracking().SingleAsync(a => a.BatchRecordId == payment.BatchAccountId);
        var expiredAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await db.SalesOrders.Where(o => o.OrderId == original.OrderId).ExecuteUpdateAsync(u => u.SetProperty(o => o.HoldExpiresAt, expiredAt));
        await db.PaymentRequests.Where(p => p.PaymentRecordId == payment.PaymentRecordId).ExecuteUpdateAsync(u => u.SetProperty(p => p.ExpiresAt, expiredAt));
        var available = (await Br15Fixture.Body(await buyer.GetAsync(url))).EnumerateArray();
        Assert.Contains(available, p => p.GetProperty("code").GetString() == old.OrderNo);
        string? secondOrder = null;
        if (rebooked)
        {
            var next = await Br15Scenario.CustomerAsync(f);
            using var nextBuyer = next.Client(f);
            secondOrder = await Buy(nextBuyer, next.SiteId);
        }

        var notice = new ProviderPaymentNotification(Guid.NewGuid().ToString("N"), account.ProviderAccountNo, total,
            payment.ReferenceCode, expiredAt.AddSeconds(paidInTime ? -1 : 1));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var webhook = scope.ServiceProvider.GetRequiredService<PaymentWebhookService>();
        var confirmed = paidInTime && !rebooked;
        Assert.Equal(confirmed ? WebhookResult.Matched : WebhookResult.LatePayment, (await webhook.ProcessAsync(notice, default)).Outcome);
        Assert.Equal(WebhookResult.Duplicate, (await webhook.ProcessAsync(notice, default)).Outcome);
        Assert.Equal(confirmed ? "Confirmed" : "Cancelled", await db.SalesOrders.Where(o => o.OrderId == original.OrderId).Select(o => o.Status).SingleAsync());
        Assert.Equal(confirmed ? 10 : 0, await db.InventoryAllocations.CountAsync(a => a.OrderId == original.OrderId && a.ReleasedAt == null));
        var refunds = await db.PaymentInstructions.Where(i => i.OrderId == original.OrderId && i.InstructionType == "Refund").ToListAsync();
        if (confirmed)
        {
            Assert.Empty(refunds);
            var promised = await db.DeliveryTranches.Where(t => t.OrderId == original.OrderId).Select(t => t.PromisedAt).SingleAsync();
            var paidAt = await db.SalesOrders.Where(o => o.OrderId == original.OrderId).Select(o => o.PaidAt).SingleAsync();
            Assert.Equal(paidAt!.Value.AddHours(3), promised);
        }
        else Assert.Equal(total, Assert.Single(refunds).Amount);
        if (secondOrder != null)
        {
            var second = await db.SalesOrders.SingleAsync(o => o.OrderNo == secondOrder);
            Assert.Equal("PendingPayment", second.Status);
            Assert.Equal(10, await db.InventoryAllocations.CountAsync(a => a.OrderId == second.OrderId && a.ReleasedAt == null));
        }
    }

    [Fact]
    public async Task Prepaid_resale_preserves_each_pack_and_uses_the_buyer_receipt_review()
    {
        var old = await OrderAsync(("FAT-L-G1", 10));
        await SplitForDeliveryAsync(old, 5, cancelRest: false);
        foreach (var crab in await ReceiveAsync(old.Batch, 10)) await GradeAsync(old, crab, LSpecial);
        await Br15Fixture.Body(await Br15Fixture.PostJson(old.Buyer, $"/api/preorders/{old.OrderNo}/cancel", new { reason = "Nhà hàng bỏ cọc" }));
        var customer = await Br15Scenario.CustomerAsync(f);
        using var buyer = customer.Client(f);
        var packs = (await Br15Fixture.Body(await buyer.GetAsync("/api/customer/resales"))).EnumerateArray()
            .Where(p => p.GetProperty("code").GetString() == old.OrderNo).ToList();
        Assert.Equal(2, packs.Count);
        Assert.All(packs, p => Assert.Equal(5, p.GetProperty("count").GetInt32()));
        // Bán lại đúng giá đã chốt của đơn cũ (450.000 đ/kg), không giảm.
        Assert.All(packs, p => Assert.Equal((long)(p.GetProperty("kg").GetDecimal() * 450_000m), p.GetProperty("total").GetInt64()));
        var total = packs.Sum(p => p.GetProperty("total").GetInt64());
        var buy = new { siteId = customer.SiteId, acceptFreshnessRisk = true, expectedTotal = total,
            packages = packs.Select((p, i) => new { trancheId = p.GetProperty("trancheId").GetInt64(), receiveAt = new DateTimeOffset(p.GetProperty("earliestDispatchDate").GetDateTime().AddDays(1 + i), TimeSpan.Zero) }) };
        var url = $"/api/customer/resales/{old.OrderNo}";
        var purchased = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, url, buy));
        Assert.Equal(HttpStatusCode.Conflict, (await Br15Fixture.PostJson(buyer, url, buy)).StatusCode);
        var no = purchased.GetProperty("orderNo").GetString()!;
        var mine = (await Br15Fixture.Body(await buyer.GetAsync("/api/customer/resales/mine")))[0];
        await Br15Scenario.PayAsync(f, mine.GetProperty("payment").GetProperty("referenceCode").GetString()!);
        var order = await Br15Fixture.Body(await buyer.GetAsync($"/api/preorders/{no}"));
        Assert.True(order.GetProperty("isPrepaidResale").GetBoolean());
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        var tranche = await TrancheAsync(old with { OrderNo = no });
        var trip = await Br15Fixture.Body(await Br15Fixture.PostJson(old.Farmer,
            $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments", new { scheduledAt = DateTimeOffset.UtcNow.AddHours(1) }));
        var path = $"/api/shipments/{trip.GetProperty("shipmentNo").GetString()}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(old.Farmer, path + "/dispatch", new { lines = Lines(tranche, (1.60m, 5)) }));
        Assert.Equal("resale.change_of_mind", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(buyer, path + "/acceptance/refuse", new { reason = "Đổi ý" })));
        var receipt = new { receipt = new { lines = new[] { new { lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64(),
            receivedCrabs = 5, receivedKg = 1.59m, acceptedCrabs = 5, acceptedKg = 1.59m } } }, refuseTranche = false };
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, path + "/buyer-receipt", receipt));
        var review = submitted.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");
        Assert.Equal("Pending", review.GetProperty("status").GetString());
        var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(old.Farmer, path + "/buyer-receipt/reply", new { agree = true, submittedAt = review.GetProperty("submittedAt").GetDateTimeOffset() }));
        Assert.Equal(0, accepted.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());
        await using var db = f.OpenDb();
        var id = await db.SalesOrders.Where(o => o.OrderNo == no).Select(o => o.OrderId).SingleAsync();
        Assert.Equal(total, await db.RevenueLines.Where(r => r.OrderId == id).SumAsync(r => r.Amount));
        Assert.False(await db.PaymentRequests.AnyAsync(r => r.OrderId == id && r.Purpose == "PreOrderBalance"));

        await using var scope = f.Factory.Services.CreateAsyncScope();
        var calculator = scope.ServiceProvider.GetRequiredService<SettlementService>();
        var batch = await db.Batches.SingleAsync(b => b.BatchId == old.Batch.BatchId);
        async Task<long> InvoicedRevenue() => (await calculator.FiguresAsync(batch, default)).RevenueByType["InvoicedSale"];

        using var form = new MultipartFormDataContent
        {
            { new StringContent(trip.GetProperty("shipmentNo").GetString()!), "ShipmentNo" },
            { new StringContent("FAT-L-G1"), "SpecCode" },
            { new StringContent("Complaint"), "ClaimType" },
            { new StringContent("WrongSize"), "IssueType" },
            { new StringContent("0.20"), "AffectedKg" },
            { new StringContent("Sai cỡ khi nhận gói mua lại"), "Description" },
        };
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("resale-return"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "claim.jpg");
        var claim = await Br15Fixture.Body(await buyer.PostAsync($"/api/preorders/{no}/claims", form));
        var claimPath = $"/api/claims/{claim.GetProperty("claimNo").GetString()}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(old.Farmer, claimPath + "/respond", new { accept = true, response = "Đồng ý hoàn 0,20 kg" }));
        var reply = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, claimPath + "/customer-reply", new { agree = true }));
        var refund = reply.GetProperty("refundAmount").GetInt64();
        Assert.Equal(90_000L, refund); // 0,20 kg × 450.000 đ/kg
        // Cọc bị mất của đơn cũ vẫn là một khoản doanh thu riêng, cộng thêm vào tiền bán lại.
        var deposit = await db.SalesOrders.Where(o => o.OrderNo == old.OrderNo).Select(o => o.DepositAmount).SingleAsync();
        Assert.Equal((long)deposit!.Value, (await calculator.FiguresAsync(batch, default)).RevenueByType["ForfeitedDeposit"]);
        Assert.Equal(total, await InvoicedRevenue()); // còn chờ ngân hàng
        using var admin = f.Admin();
        var instruction = await db.PaymentInstructions.AsNoTracking().SingleAsync(i => i.OrderId == id && i.RefundsResaleGoods);
        var send = $"/api/admin/payment-instructions/{instruction.PaymentRecordId}/send";
        Assert.Equal("Succeeded", (await Br15Fixture.Body(await admin.PostAsync(send, null))).GetProperty("status").GetString());
        Assert.Equal(total - refund, await InvoicedRevenue());
        Assert.Equal("payment.instruction_already_sent", await Br15Fixture.ErrorCode(await admin.PostAsync(send, null)));
        Assert.Equal(total - refund, await InvoicedRevenue());
        // Một khoản tiền chuyển thừa được hoàn vào cùng đơn không thuộc tiền hàng đã ghi doanh thu.
        db.PaymentInstructions.Add(new PaymentInstruction
        {
            BatchAccountId = instruction.BatchAccountId, OrderId = id, InstructionType = "Refund", Amount = 1,
            Status = "Succeeded", BeneficiaryNote = "Hoàn khoản chuyển thừa", CompletedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        Assert.Equal(total - refund, await InvoicedRevenue());
    }

    [Fact]
    public async Task No_saleable_stock_closes_grading_but_settlement_waits_for_the_cancelled_tranche_and_refund()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var path = $"/api/batches/{s.Batch.Code}";
        var crabs = await ReceiveAsync(s.Batch, 2);
        foreach (var crab in crabs)
        {
            using var weigher = await Br15Scenario.WeigherAsync(f, s.Batch.Code);
            var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions",
                new { crabCode = crab, procedure = "Manual" }));
            var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher,
                $"/api/measurement-sessions/{session.GetProperty("sessionNo").GetString()}/values", new { weightG = 500, carapaceLengthCm = 9 }));
            using var qc = f.Client(await QcAsync(s.Batch.BatchId), Roles.QcInspector);
            using var form = new MultipartFormDataContent { { new StringContent("Weak"), "LiveStatus" },
                { new StringContent("Fail"), "FoodSafety" }, { new StringContent("Cua yếu nặng"), "Reason" } };
            var photo = new ByteArrayContent(Br15Scenario.Jpeg(crab));
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(photo, "Photo", "qc.jpg");
            await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/reject", form));
            var grading = await Br15Fixture.Body(await s.Farmer.GetAsync(path + "/grading"));
            Assert.Equal(crab == crabs[0] ? "Sourcing" : "ClosingNoStock", grading.GetProperty("batchStatus").GetString());
        }
        var trancheId = (await TrancheAsync(s)).GetProperty("trancheId").GetInt64();
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var readiness = scope.ServiceProvider.GetRequiredService<SettlementReadinessService>();
        await using var db = f.OpenDb();
        async Task<string> Status() => await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).Select(b => b.Status).SingleAsync();
        // Simulate an older batch left stuck after its last rejection.
        await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Sourcing"));
        await readiness.AdvanceAsync(default);
        Assert.Equal("ClosingNoStock", await Status());
        Assert.Equal("preorder.farm_shortage", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer,
            $"/api/preorders/{s.OrderNo}/cancel", new { reason = "Trại hết cua" })));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{trancheId}/cancel", new { reason = "Cả lô bị loại khi kiểm phẩm" }));
        var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == s.OrderNo);
        var refund = await db.PaymentInstructions.SingleAsync(i => i.OrderId == order.OrderId && i.InstructionType == "Refund");
        Assert.Equal(order.DepositAmount, refund.Amount);
        Assert.Equal("Created", refund.Status);
        var refundView = $"/api/preorders/{s.OrderNo}/deliveries";
        var waiting = await Br15Fixture.Body(await s.Buyer.GetAsync(refundView));
        Assert.Equal(refund.Amount, waiting.GetProperty("refundPending").GetDecimal());
        await readiness.AdvanceAsync(default);
        Assert.Equal("ClosingNoStock", await Status());
        using var admin = f.Admin();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{refund.PaymentRecordId}/send", null));
        await readiness.AdvanceAsync(default);
        Assert.Equal("AwaitingSettlement", await Status());
        var paid = await Br15Fixture.Body(await s.Buyer.GetAsync(refundView));
        Assert.Equal(refund.Amount, paid.GetProperty("refundPaid").GetDecimal());
        Assert.Equal(0, paid.GetProperty("refundPending").GetInt64());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Dispatch_respects_the_confirmed_receiving_time(bool overdue)
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var tranche = await TrancheAsync(s);
        var id = tranche.GetProperty("trancheId").GetInt64();
        var now = DateTimeOffset.UtcNow;
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{id}/shipments",
            new { scheduledAt = now.AddMinutes(5) }));
        var url = $"/api/shipments/{shipment.GetProperty("shipmentNo").GetString()}/dispatch";
        var body = new { lines = Lines(tranche, (3.2m, null)) };
        await using var db = f.OpenDb();
        var deadline = now.AddHours(overdue ? -10 : 14);
        await db.DeliveryTranches.Where(t => t.DeliveryRecordId == id).ExecuteUpdateAsync(u => u.SetProperty(t => t.PromisedAt, deadline));
        if (overdue)
        {
            Assert.Equal("delivery.appointment_overdue", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, body)));
            var schedule = $"/api/delivery-tranches/{id}/schedule";
            Assert.Equal("schedule.time", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, schedule,
                new { proposedAt = now.AddHours(1), reason = "Báo quá sát giờ" })));
            (await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = now.AddHours(4), reason = "Chờ nhà hàng đổi giờ" })).EnsureSuccessStatusCode();
            Assert.Equal("delivery.schedule_pending", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, body)));
            var version = await db.DeliveryTranches.Where(t => t.DeliveryRecordId == id).Select(t => t.ScheduleVersion).SingleAsync();
            (await Br15Fixture.PostJson(s.Buyer, schedule + "/reply", new { version, accept = true })).EnsureSuccessStatusCode();
        }
        var dispatched = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url, body));
        Assert.Equal("Dispatched", dispatched.GetProperty("status").GetString());
    }

    /// <summary>Khách hẹn 6 ngày nữa mới nhận: không lập giờ xuất hay xuất hàng hôm nay được, trừ khi khách đồng ý nhận sớm.</summary>
    [Fact]
    public async Task Dispatch_is_blocked_until_twelve_hours_before_the_appointment_unless_the_buyer_agrees_to_an_earlier_time()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        await SetMaxEarlyHoursAsync(12);
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var id = (await TrancheAsync(s)).GetProperty("trancheId").GetInt64();
        var appointment = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(6).ToUnixTimeSeconds());
        await using var db = f.OpenDb();
        await db.DeliveryTranches.Where(t => t.DeliveryRecordId == id).ExecuteUpdateAsync(u => u.SetProperty(t => t.PromisedAt, appointment));
        var tranche = await TrancheAsync(s);
        Assert.Equal(appointment.AddHours(-12), tranche.GetProperty("earliestDispatchAt").GetDateTimeOffset());

        var plan = $"/api/delivery-tranches/{id}/shipments";
        Assert.Equal("delivery.too_early", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, plan, new { scheduledAt = DateTimeOffset.UtcNow.AddHours(1) })));
        Assert.Equal("delivery.too_early", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, plan, new { scheduledAt = appointment.AddHours(-13) })));
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, plan, new { scheduledAt = appointment.AddHours(-12) }));
        var dispatch = $"/api/shipments/{shipment.GetProperty("shipmentNo").GetString()}/dispatch";
        var body = new { lines = Lines(tranche, (3.2m, null)) };
        Assert.Equal("delivery.too_early", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, dispatch, body)));

        // Trại xin giao sau 5 giờ nữa: khách chưa trả lời thì vẫn chưa xuất được, đồng ý rồi mới xuất.
        var schedule = $"/api/delivery-tranches/{id}/schedule";
        (await Br15Fixture.PostJson(s.Farmer, schedule, new { proposedAt = DateTimeOffset.UtcNow.AddHours(5), reason = "Cua đã đủ" })).EnsureSuccessStatusCode();
        Assert.Equal("delivery.schedule_pending", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, dispatch, body)));
        var version = await db.DeliveryTranches.Where(t => t.DeliveryRecordId == id).Select(t => t.ScheduleVersion).SingleAsync();
        (await Br15Fixture.PostJson(s.Buyer, schedule + "/reply", new { version, accept = true })).EnsureSuccessStatusCode();
        var sent = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, dispatch, body));
        Assert.Equal("Dispatched", sent.GetProperty("status").GetString());
    }

    /// <summary>Kg xuất phải nằm trong ±10% tổng cân lúc phân hạng của các con đã phân bổ (10 con × 320 g = 3,2 kg → 2,88–3,52 kg).</summary>
    [Fact]
    public async Task Dispatch_weight_must_stay_within_tolerance_of_graded_weight()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        var range = shipment.GetProperty("lines")[0].GetProperty("dispatchWeight");
        Assert.Equal(3.2m, range.GetProperty("gradedKg").GetDecimal());
        Assert.Equal(2.88m, range.GetProperty("minKg").GetDecimal());
        Assert.Equal(3.52m, range.GetProperty("maxKg").GetDecimal());
        var url = $"/api/shipments/{shipment.GetProperty("shipmentNo").GetString()}/dispatch";
        foreach (var kg in new[] { 20m, 3.53m, 2.87m })
            Assert.Equal("delivery.dispatch_weight_out_of_range", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url, new { lines = Lines(tranche, (kg, null)) })));
        var dispatched = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url, new { lines = Lines(tranche, (3.52m, null)) }));
        Assert.Equal("Dispatched", dispatched.GetProperty("status").GetString());
        Assert.True(!dispatched.GetProperty("lines")[0].TryGetProperty("dispatchWeight", out var after) || after.ValueKind == JsonValueKind.Null);
    }

    /// <summary>Cân lần hai hụt quá ngưỡng 5% (3,2 kg → 3,0 kg = 6,3%): không chặn, nhưng phải ghi lý do và hệ thống báo Quản trị.</summary>
    [Fact]
    public async Task Transport_loss_over_threshold_needs_a_reason_and_raises_an_alert()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        Assert.Equal(5m, shipment.GetProperty("transportLossAlertPct").GetDecimal());
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(tranche, (3.2m, null)) }));
        var lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64();
        object Receipt(string? reason) => new { lines = new[] { new { lineId, receivedCrabs = 10, receivedKg = 3.0m, acceptedCrabs = 10, acceptedKg = 3.0m } }, discrepancyReason = reason };

        // Xe chưa tới điểm hẹn thì chưa lập biên bản được; bấm lại không đổi giờ đã ghi.
        Assert.Equal("delivery.not_arrived", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", Receipt("Sớm"))));
        Assert.False((await Br15Fixture.PostJson(s.Buyer, $"/api/shipments/{no}/arrive", new { })).IsSuccessStatusCode);
        var arrived = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/arrive", new { }));
        var again = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/arrive", new { }));
        Assert.Equal("Dispatched", arrived.GetProperty("status").GetString());
        Assert.Equal(arrived.GetProperty("arrivedAt").GetDateTimeOffset(), again.GetProperty("arrivedAt").GetDateTimeOffset());
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.Title.Contains("đã tới điểm hẹn") && n.Link!.Contains(shipment.GetProperty("orderNo").GetString()!)));

        Assert.Equal("delivery.transport_loss_reason_required",
            await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", Receipt(null))));
        await using (var db = f.OpenDb())
            Assert.False(await db.Alerts.AnyAsync(a => a.BatchId == s.Batch.BatchId && a.AlertType == "TransportLoss"));

        var recorded = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", Receipt("Xe kẹt 3 giờ, cua mất nước")));
        Assert.Equal(3.0m, recorded.GetProperty("acceptance").GetProperty("acceptedKg").GetDecimal());
        await using (var db = f.OpenDb())
        {
            var alert = await db.Alerts.SingleAsync(a => a.BatchId == s.Batch.BatchId && a.AlertType == "TransportLoss");
            Assert.Equal("High", alert.Severity);
            Assert.Contains("hụt 6,3%", alert.Message);
            Assert.Contains("Xe kẹt 3 giờ", alert.Message);
        }
    }

    /// <summary>
    /// Trại tự giao: chỉ bên mua nhập số cân. Trại đồng ý thì chốt ngay và sang bước trả tiền; khách trả hàng do lỗi trại mà trại đồng ý,
    /// hoặc trại không chấp nhận số cân rồi mang cua về, thì hoàn đủ cọc.
    /// </summary>
    [Theory]
    [InlineData("Agree")]
    [InlineData("RecheckThenAgree")]
    [InlineData("FarmFault")]
    [InlineData("FarmCancels")]
    public async Task Buyer_enters_the_second_weighing_and_the_farm_answers_on_the_spot(string path)
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        var url = $"/api/shipments/{shipment.GetProperty("shipmentNo").GetString()}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url + "/dispatch", new { lines = Lines(tranche, (3.2m, null)) }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url + "/arrive", new { }));
        var lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64();
        async Task<DateTimeOffset> SubmitAsync(decimal kg)
        {
            var body = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, url + "/buyer-receipt",
                new { receipt = new { lines = new[] { new { lineId, receivedCrabs = 10, receivedKg = kg, acceptedCrabs = 10, acceptedKg = kg } } } }));
            return body.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt").GetProperty("submittedAt").GetDateTimeOffset();
        }
        Task<HttpResponseMessage> ReplyAsync(object body) => Br15Fixture.PostJson(s.Farmer, url + "/buyer-receipt/reply", body);
        await using var db = f.OpenDb();
        var order = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderNo == s.OrderNo);
        Task<bool> ArrivalUnreadAsync() => db.UserNotifications.AnyAsync(n => n.UserId == order.CustomerId && n.ReadAt == null && n.Title.Contains(s.OrderNo) && n.Title.Contains("đã tới điểm hẹn"));
        Assert.True(await ArrivalUnreadAsync());

        if (path is "Agree" or "RecheckThenAgree")
        {
            var at = await SubmitAsync(path == "Agree" ? 3.18m : 2.18m);
            if (path == "RecheckThenAgree")
            {
                Assert.Equal("delivery.reply_note", await Br15Fixture.ErrorCode(await ReplyAsync(new { agree = false, submittedAt = at })));
                var disputed = await Br15Fixture.Body(await ReplyAsync(new { agree = false, note = "Gõ nhầm 2,18 kg, cân ra 3,18 kg", submittedAt = at }));
                Assert.Equal("Dispatched", disputed.GetProperty("status").GetString());
                at = await SubmitAsync(3.18m);
            }
            Assert.False(await ArrivalUnreadAsync()); // khách đã nhập số cân thì tin "xe đã tới" coi như xong
            var done = await Br15Fixture.Body(await ReplyAsync(new { agree = true, submittedAt = at }));
            Assert.Equal("Dispatched", done.GetProperty("status").GetString()); // chưa trả tiền thì trại chưa giao cua
            var acceptance = done.GetProperty("acceptance");
            Assert.Equal("Confirmed", acceptance.GetProperty("status").GetString());
            Assert.False(acceptance.GetProperty("autoConfirmed").GetBoolean());
            Assert.Equal(1_431_000, acceptance.GetProperty("goodsValue").GetInt64()); // 3,18 kg × 450.000 đ
            Assert.Equal(1_431_000 - (long)order.DepositAmount, acceptance.GetProperty("balanceDue").GetInt64());
            Assert.Equal(acceptance.GetProperty("balanceDue").GetInt64(), done.GetProperty("balance").GetProperty("amount").GetInt64());
            Assert.True(await db.UserNotifications.AnyAsync(n => n.UserId == order.CustomerId && n.Title.Contains("Trại đã đồng ý số cân") && n.Link!.Contains(s.OrderNo)));
            return;
        }

        if (path == "FarmFault")
        {
            object Refuse(string? reason) => new { refuseTranche = true, receipt = new { discrepancyReason = reason,
                lines = new[] { new { lineId, receivedCrabs = 10, receivedKg = 3.18m, acceptedCrabs = 0, acceptedKg = 0m } } } };
            Assert.Equal("delivery.reason_required", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, url + "/buyer-receipt", Refuse(null))));
            var sent = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, url + "/buyer-receipt", Refuse("Giao sai loại: đặt cua chắc thịt, nhận cua óp")));
            // Đang có biên bản trả hàng thì không đi đường "từ chối, mất cọc" được nữa.
            Assert.Equal("delivery.has_review", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, url + "/acceptance/refuse", new { reason = "Đổi ý" })));
            var at = sent.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt").GetProperty("submittedAt").GetDateTimeOffset();
            await Br15Fixture.Body(await ReplyAsync(new { agree = true, submittedAt = at }));
        }
        else
        {
            var at = await SubmitAsync(2.5m);
            Assert.Equal("delivery.reply_note", await Br15Fixture.ErrorCode(await ReplyAsync(new { agree = false, cancel = true, submittedAt = at })));
            await Br15Fixture.Body(await ReplyAsync(new { agree = false, cancel = true, note = "Hai bên không thống nhất số cân, trại mang cua về", submittedAt = at }));
        }

        var closed = await Br15Fixture.Body(await s.Farmer.GetAsync(url));
        Assert.Equal("Refused", closed.GetProperty("status").GetString());
        Assert.Equal(10, closed.GetProperty("unresolvedCrabCodes").GetArrayLength()); // trại đối soát 10 con mang về rồi mới bán lại được
        var after = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderNo == s.OrderNo);
        Assert.Equal("Refunded", after.Status);
        Assert.Equal(order.DepositAmount, await db.PaymentInstructions.Where(p => p.OrderId == order.OrderId && p.InstructionType == "Refund").SumAsync(p => p.Amount));
        Assert.False(await db.RevenueLines.AnyAsync(r => r.OrderId == order.OrderId && r.SourceType == "ForfeitedDeposit"));
    }

    [Theory]
    [InlineData("Weight")]
    [InlineData("ReturnAccepted")]
    [InlineData("ReturnDenied")]
    public async Task Farm_silent_for_12_hours_agrees_to_the_weight_while_a_full_return_goes_to_the_admin(string path)
    {
        var returnsAll = path != "Weight";
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var code in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, code, LSpecial);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddMinutes(5) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        var url = $"/api/shipments/{no}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url + "/dispatch", new { lines = Lines(tranche, (3.2m, null)) }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, url + "/arrive", new { }));
        var lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, url + "/buyer-receipt", new
        {
            refuseTranche = returnsAll,
            receipt = new { discrepancyReason = returnsAll ? "Cua chết" : null, lines = new[] { new { lineId, receivedCrabs = 10, receivedKg = 3.18m,
                acceptedCrabs = returnsAll ? 0 : 10, acceptedKg = returnsAll ? 0m : 3.18m } } },
        }));
        await using var db = f.OpenDb();
        async Task<JsonElement> AfterAsync(double hours)
        {
            await db.ShipmentAgreements.Where(r => r.Stage == "Receipt" && db.Shipments.Any(x => x.DeliveryRecordId == r.ShipmentId && x.ShipmentNo == no))
                .ExecuteUpdateAsync(u => u.SetProperty(r => r.SubmittedAt, DateTimeOffset.UtcNow.AddHours(-hours)));
            await using var scope = f.Factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().RunAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Notifications.WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), CancellationToken.None);
            return await Br15Fixture.Body(await s.Farmer.GetAsync(url));
        }
        static JsonElement Receipt(JsonElement body) => body.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");

        var waiting = await AfterAsync(11.9);
        Assert.Equal("Dispatched", waiting.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, Receipt(waiting).GetProperty("replyDueAt").ValueKind);

        var late = await AfterAsync(12.1);
        var order = await db.SalesOrders.AsNoTracking().SingleAsync(o => o.OrderNo == s.OrderNo);
        if (returnsAll)
        {
            Assert.Equal("Dispatched", late.GetProperty("status").GetString());
            Assert.Equal("Escalated", Receipt(late).GetProperty("status").GetString());
            // Đã chuyển Quản trị viên thì trại không trả lời thay được nữa.
            Assert.Equal("delivery.stale_review", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, url + "/buyer-receipt/reply",
                new { agree = true, submittedAt = Receipt(late).GetProperty("submittedAt").GetDateTimeOffset() })));
            using var admin = f.Admin();
            var decide = $"/api/admin/shipments/{no}/return-decision";
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(s.Farmer, decide, new { accept = false, decision = "Trại không sai" })).StatusCode);
            var row = (await Br15Fixture.Body(await admin.GetAsync("/api/admin/shipment-returns"))).EnumerateArray().Single(x => x.GetProperty("shipmentNo").GetString() == no);
            Assert.Equal("Cua chết", row.GetProperty("reason").GetString());
            Assert.Equal(10, row.GetProperty("crabs").GetInt32());
            var decided = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, decide, new { accept = path == "ReturnAccepted", decision = "Đã gọi hai bên và xem lại" }));
            Assert.True(Receipt(decided).GetProperty("repliedByAdmin").GetBoolean());
            Assert.Equal("delivery.return_not_escalated", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, decide, new { accept = true, decision = "Đổi ý" })));
            Assert.Equal(2, await db.UserNotifications.CountAsync(n => n.Title!.StartsWith($"Đơn {s.OrderNo}: ") && n.Body!.Contains("Đã gọi hai bên")));
            if (path == "ReturnAccepted")
            {
                Assert.Equal("Refused", decided.GetProperty("status").GetString());
                Assert.Equal(order.DepositAmount, await db.PaymentInstructions.Where(p => p.OrderId == order.OrderId && p.InstructionType == "Refund").SumAsync(p => p.Amount));
                return;
            }
            // Không được trả hàng: gửi lại yêu cầu trả bị chặn, bỏ hàng thì mất cọc.
            Assert.Equal("Dispatched", decided.GetProperty("status").GetString());
            Assert.Equal("delivery.return_denied", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Buyer, url + "/buyer-receipt", new
            {
                refuseTranche = true, receipt = new { discrepancyReason = "Cua chết", lines = new[] { new { lineId, receivedCrabs = 10, receivedKg = 3.18m, acceptedCrabs = 0, acceptedKg = 0m } } },
            })));
            await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, url + "/acceptance/refuse", new { reason = "Không nhận nữa" }));
            Assert.Equal("Forfeited", await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).Select(o => o.Status).SingleAsync());
            return;
        }
        // Hệ thống chốt thay trại: khách vẫn phải trả đủ mới nhận cua, hạn trả tính bằng giờ vì hai bên không còn đứng cạnh nhau.
        Assert.Equal("Dispatched", late.GetProperty("status").GetString());
        Assert.InRange(late.GetProperty("acceptance").GetProperty("balanceDueAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddHours(23), DateTimeOffset.UtcNow.AddHours(25));
        Assert.True(Receipt(late).GetProperty("autoReplied").GetBoolean());
        Assert.Equal(1_431_000 - (long)order.DepositAmount, late.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());
        Assert.Equal(1, await db.UserNotifications.CountAsync(n => n.UserId == order.CustomerId && n.Title == $"Số cân của đơn {s.OrderNo} đã được chốt"));
        var farm = await db.UserNotifications.AsNoTracking().Where(n => n.UserId != order.CustomerId && n.Link == $"/operator/deliveries/{no}").ToListAsync();
        Assert.Contains(farm, n => n.Title!.StartsWith("Quá hạn trả lời") && n.ReadAt == null);
        Assert.Contains(farm, n => n.Title!.StartsWith("Khách gửi số cân") && n.ReadAt != null);
    }

    /// <summary>Lập chuyến, xuất (cân lần một) và ghi cân lần hai với kg nhận bằng kg chấp nhận.</summary>
    private async Task<string> ShipAsync(Setup s, params decimal[] kgs)
    {
        await SetMaxEarlyHoursAsync(100_000);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2), transportCondition = "Thùng xốp, đá khô, 18–22 °C" }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        tranche = await TrancheAsync(s);
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch",
            new { lines = Lines(tranche, kgs.Select(k => (k, (int?)null)).ToArray()) }));
        var receipt = tranche.GetProperty("lines").EnumerateArray().Select((l, i) => new
        {
            lineId = l.GetProperty("lineId").GetInt64(), receivedCrabs = l.GetProperty("allocatedCrabs").GetInt32(), receivedKg = kgs[i] - (kgs[i] > 0 ? 0.01m : 0),
            acceptedCrabs = l.GetProperty("allocatedCrabs").GetInt32(), acceptedKg = kgs[i] - (kgs[i] > 0 ? 0.01m : 0),
        }).ToArray();
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/arrive", new { }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", new { lines = receipt }));
        return no;
    }

    [Fact]
    public async Task Approved_crabs_fill_the_order_then_two_weighings_acceptance_deposit_balance_invoice_trace_and_revenue()
    {
        var s = await OrderAsync(("FAT-L-G1", 6), ("FAT-M-G1", 4));
        // Cọc = 20 % × (6 × 0,45 kg × 450.000 + 4 × 0,35 kg × 380.000) = 20 % × 1.747.000 = 349.400 đ.
        var codes = await ReceiveAsync(s.Batch, 11);
        for (var i = 0; i < 6; i++) await GradeAsync(s, codes[i], LSpecial);
        for (var i = 6; i < 9; i++) await GradeAsync(s, codes[i], MGrade1);
        await GradeAsync(s, codes[9], LGrade1); // không có dòng L Cấp 1 nên ở lại tồn
        await GradeAsync(s, codes[10], Below);  // dưới chuẩn, không phân bổ cho đơn đặt trước

        var tranche = await TrancheAsync(s);
        Assert.Equal(new[] { 6, 3 }, tranche.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("allocatedCrabs").GetInt32()));
        Assert.Equal("Planned", tranche.GetProperty("status").GetString()); // còn thiếu 1 con M Cấp 1
        await using (var db = f.OpenDb())
        {
            Assert.Equal("Selling", await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).Select(b => b.Status).SingleAsync());
            var statuses = await db.CrabUnits.Where(c => c.BatchId == s.Batch.BatchId).GroupBy(c => c.InventoryStatus).ToDictionaryAsync(g => g.Key, g => g.Count());
            Assert.Equal(9, statuses["Allocated"]);
            Assert.Equal(2, statuses["Graded"]);
        }

        // Cân lần một: số con xuất phải bằng số con đã phân bổ.
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        var traceCode = shipment.GetProperty("traceCode").GetString()!;
        Assert.StartsWith("QR", traceCode);
        var wrong = await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(tranche, (1.95m, 5), (0.76m, null)) });
        Assert.Equal("delivery.shortage_response_pending", await Br15Fixture.ErrorCode(wrong));
        var shortages = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}/shortages"));
        var sh = shortages[0];
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/shortages/{sh.GetProperty("shortageId").GetInt64()}/respond",
            new { action = "AcceptPartial", version = sh.GetProperty("version").GetInt32(), idempotencyKey = "accept-m-g1-3" }));
        tranche = await TrancheAsync(s);
        var wrongCount = await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(tranche, (1.95m, 5), (0.76m, null)) });
        Assert.Equal("delivery.dispatch_count", await Br15Fixture.ErrorCode(wrongCount));
        var dispatched = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch",
            new { lines = Lines(tranche, (1.95m, null), (0.76m, null)) }));
        Assert.Equal("Dispatched", dispatched.GetProperty("status").GetString());
        Assert.Equal("Delivering", (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}/deliveries"))).GetProperty("status").GetString());

        // Cân lần hai: hao hụt vận chuyển chỉ ghi lại; tiền hàng theo kg nghiệm thu.
        var lineIds = tranche.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("lineId").GetInt64()).ToArray();
        var receipt = new { lines = new[]
        {
            new { lineId = lineIds[0], receivedCrabs = 6, receivedKg = 1.93m, acceptedCrabs = 6, acceptedKg = 1.93m, grossKg = 2.03m, tareKg = 0.10m },
            new { lineId = lineIds[1], receivedCrabs = 3, receivedKg = 0.75m, acceptedCrabs = 3, acceptedKg = 0.75m, grossKg = 0.85m, tareKg = 0.10m },
        }};
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/arrive", new { }));
        var overweight = new { lines = new[]
        {
            new { lineId = lineIds[0], receivedCrabs = 6, receivedKg = 9m, acceptedCrabs = 6, acceptedKg = 9m, grossKg = 12m, tareKg = 3m },
            receipt.lines[1]
        }};
        Assert.Equal("delivery.received_weight_exceeds_dispatch", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(s.Buyer, $"/api/shipments/{no}/buyer-receipt", new { receipt = overweight })));
        Assert.Equal("delivery.received_weight_exceeds_dispatch", await Br15Fixture.ErrorCode(
            await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", overweight)));
        var report = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}/weight-report"));
        Assert.Equal(9, report.GetProperty("crabs").GetArrayLength());
        using (var file = new MemoryStream(await s.Buyer.GetByteArrayAsync($"/api/shipments/{no}/weight-report/excel")))
        using (var workbook = new ClosedXML.Excel.XLWorkbook(file))
            Assert.Equal(9, workbook.Worksheet("Cân phân hạng").LastRowUsed()!.RowNumber() - 2);
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/shipments/{no}/buyer-receipt", new { receipt }));
        var review = submitted.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");
        Assert.Equal("Pending", review.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await s.Buyer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Farmer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null)).StatusCode);
        // Khách đã nhập số cân nên trại đồng ý là chốt luôn, khách không phải xác nhận lần nữa.
        var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/buyer-receipt/reply",
            new { agree = true, submittedAt = review.GetProperty("submittedAt").GetDateTimeOffset() }));
        Assert.Equal("Dispatched", accepted.GetProperty("status").GetString());
        // 1,93 × 450.000 + 0,75 × 380.000 = 868.500 + 285.000 = 1.153.500 đ; trừ cọc còn lại 322.800 (sau khi 3A hoàn 26.600 cho 1 con M-G1 thiếu) → còn 830.700 đ.
        var acceptance = accepted.GetProperty("acceptance");
        Assert.Equal(1_153_500, acceptance.GetProperty("goodsValue").GetInt64());
        Assert.Equal(322_800, acceptance.GetProperty("depositApplied").GetInt64());
        Assert.Equal(830_700, acceptance.GetProperty("balanceDue").GetInt64());
        Assert.Equal(0.02m, accepted.GetProperty("lines")[0].GetProperty("transportLossKg").GetDecimal());
        var balance = accepted.GetProperty("balance");
        Assert.Equal(830_700, balance.GetProperty("amount").GetInt64());
        await Br15Scenario.PayAsync(f, balance.GetProperty("referenceCode").GetString()!);

        var deliveries = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}/deliveries"));
        Assert.Equal("Delivered", deliveries.GetProperty("status").GetString());
        var invoice = Assert.Single(deliveries.GetProperty("invoices").EnumerateArray());
        Assert.Equal(1_153_500, invoice.GetProperty("amount").GetInt64());

        // QR đơn: ai có mã đều xem được Lô, trại, lô nguồn, quy cách; không lộ thông tin khách (BR-163).
        using var anonymous = f.Factory.CreateClient();
        var traceResponse = await anonymous.GetAsync($"/api/trace/orders/{traceCode}");
        var raw = await traceResponse.Content.ReadAsStringAsync();
        var trace = JsonDocument.Parse(raw).RootElement;
        Assert.Equal(s.Batch.Code, trace.GetProperty("batchCode").GetString());
        Assert.Equal("Năm Căn, Cà Mau", trace.GetProperty("sourceLots")[0].GetProperty("originRegion").GetString());
        Assert.Equal(new[] { ("FAT-L-G1", 6), ("FAT-M-G1", 3) },
            trace.GetProperty("lines").EnumerateArray().Select(l => (l.GetProperty("specCode").GetString()!, l.GetProperty("crabs").GetInt32())));
        Assert.DoesNotContain("Anh Bếp Trưởng", raw);
        Assert.DoesNotContain("Điểm nhận thử", raw);

        // Hết hạn đổi trả, không khiếu nại: đơn hoàn tất, tiền hàng thành dòng doanh thu (BR-175, BR-184).
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).ExecuteUpdateAsync(u => u.SetProperty(o => o.ReturnWindowEndsAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().CompleteOrdersAsync(CancellationToken.None);
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == s.OrderNo);
            Assert.Equal("Completed", order.Status);
            Assert.Equal(1_153_500, await db.RevenueLines.Where(r => r.OrderId == order.OrderId && r.SourceType == "PreOrderDelivered").Select(r => r.Amount).SingleAsync());
            Assert.Equal(9, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Delivered"));
        }
        Assert.Equal(HttpStatusCode.OK, (await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/rating", new { stars = 5, comment = "Cua chắc thịt" })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Br15Fixture.PostJson(s.Buyer, $"/api/preorders/{s.OrderNo}/rating", new { stars = 4 })).StatusCode);
    }

    [Fact]
    public async Task Farm_delay_requires_the_buyer_and_refunds_only_the_cancelled_tranche()
    {
        var setup = await OrderAsync(("FAT-L-G1",10));
        await SplitForDeliveryAsync(setup, 4, cancelRest: false);
        var orderUrl = $"/api/preorders/{setup.OrderNo}";
        var order = await Br15Fixture.Body(await setup.Buyer.GetAsync(orderUrl));
        var tranche = order.GetProperty("tranches")[0];
        var id = tranche.GetProperty("trancheId").GetInt64();
        var url = $"/api/delivery-tranches/{id}/schedule";
        var promised = tranche.GetProperty("promisedAt").GetDateTimeOffset();
        Assert.Equal("schedule.not_ready", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(setup.Farmer, url,
            new { proposedAt = promised.AddHours(-1), reason = "Xin giao sớm" })));
        var change = new { proposedAt = promised.AddDays(2), reason = "Cua chưa đạt đúng quy cách trước hạn" };
        Assert.True((await Br15Fixture.PostJson(setup.Farmer, url, change)).IsSuccessStatusCode);
        var pending = (await Br15Fixture.Body(await setup.Buyer.GetAsync(orderUrl))).GetProperty("tranches")[0];
        Assert.Equal(promised,pending.GetProperty("promisedAt").GetDateTimeOffset());
        var reply = new { version = pending.GetProperty("scheduleVersion").GetGuid(), accept = false };
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(setup.Farmer, url + "/reply", reply)).StatusCode);
        Assert.True((await Br15Fixture.PostJson(setup.Buyer, url + "/reply", reply)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Br15Fixture.PostJson(setup.Buyer, url + "/reply", reply)).StatusCode);
        var after = (await Br15Fixture.Body(await setup.Buyer.GetAsync(orderUrl))).GetProperty("tranches");
        Assert.Equal("Cancelled",after[0].GetProperty("status").GetString());
        Assert.Equal(order.GetProperty("depositAmount").GetInt64() * 4 / 10,after[0].GetProperty("scheduleRefund").GetInt64());
        Assert.Equal("Planned",after[1].GetProperty("status").GetString());
        var alternatives = await Br15Fixture.Body(await setup.Buyer.GetAsync($"{orderUrl}/tranches/{id}/replacements"));
        Assert.Equal(JsonValueKind.Array, alternatives.ValueKind);
    }

    [Fact]
    public async Task Deposit_above_goods_is_refunded_and_accepted_claim_refunds_by_kg_and_counts_against_the_inspector()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        await SplitForDeliveryAsync(s, 1);
        // Cọc = 20 % × 10 × 0,45 × 450.000 = 405.000 đ; chỉ có 1 con đạt quy cách.
        var codes = await ReceiveAsync(s.Batch, 1);
        await GradeAsync(s, codes[0], LSpecial);
        var no = await ShipAsync(s, 0.33m); // nghiệm thu 0,32 kg → 144.000 đ
        var accepted = await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null));
        Assert.Equal(144_000, accepted.GetProperty("acceptance").GetProperty("goodsValue").GetInt64());
        Assert.Equal(0, accepted.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());

        // Đợt duy nhất đã xong: phần cọc chưa trừ vào hàng 261.000 đ được hoàn (BR-160, BR-167).
        long orderId;
        await using (var db = f.OpenDb())
        {
            orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).Select(o => o.OrderId).SingleAsync();
            Assert.Equal(new[] { 261_000m }, await db.PaymentInstructions.Where(p => p.OrderId == orderId && p.InstructionType == "Refund").Select(p => p.Amount).ToListAsync());
        }

        // Khiếu nại phải có ảnh chụp trong app, trong hạn đổi trả (BR-172).
        MultipartFormDataContent ClaimForm(bool withPhoto)
        {
            var form = new MultipartFormDataContent
            {
                { new StringContent(no), "ShipmentNo" }, { new StringContent("FAT-L-G1"), "SpecCode" }, { new StringContent("Return"), "ClaimType" },
                { new StringContent("Dead"), "IssueType" }, { new StringContent("1"), "AffectedCrabs" }, { new StringContent("Cua chết khi mở thùng"), "Description" },
            };
            if (withPhoto)
            {
                var photo = new ByteArrayContent(Br15Scenario.Jpeg("dead"));
                photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
                form.Add(photo, "Photo", "dead.jpg");
            }
            return form;
        }
        using var admin = f.Admin();
        var qc = await QcAsync(s.Batch.BatchId);
        var poolBefore = await Br15Fixture.Body(await admin.GetAsync("/api/admin/qc-inspectors"));
        var priorClaims = poolBefore.EnumerateArray().Single(q => q.GetProperty("userId").GetInt64() == qc).GetProperty("acceptedClaimCount").GetInt32();
        var noPhoto = await s.Buyer.PostAsync($"/api/preorders/{s.OrderNo}/claims", ClaimForm(false));
        Assert.Equal(HttpStatusCode.BadRequest, noPhoto.StatusCode);
        var claim = await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/preorders/{s.OrderNo}/claims", ClaimForm(true)));
        var claimNo = claim.GetProperty("claimNo").GetString()!;
        Assert.Equal("Open", claim.GetProperty("status").GetString());
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/claims/{claimNo}/respond", new { accept = true, response = "Đồng ý hoàn tiền con chết" }));
        var done = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/claims/{claimNo}/customer-reply", new { agree = true }));
        Assert.Equal("Accepted", done.GetProperty("status").GetString());
        Assert.Equal(144_000, done.GetProperty("refundAmount").GetInt64()); // 1 con = 0,32 kg × 450.000

        await using (var db = f.OpenDb())
            Assert.Contains(144_000m, await db.PaymentInstructions.Where(p => p.OrderId == orderId && p.InstructionType == "Refund").Select(p => p.Amount).ToListAsync());
        var pool = await Br15Fixture.Body(await admin.GetAsync("/api/admin/qc-inspectors"));
        Assert.Equal(priorClaims + 1, pool.EnumerateArray().Single(q => q.GetProperty("userId").GetInt64() == qc).GetProperty("acceptedClaimCount").GetInt32());
    }

    [Fact]
    public async Task Refusal_forfeits_the_deposit_once_and_crabs_are_resold_on_an_invoiced_sale_but_rejected_crabs_never()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        await SplitForDeliveryAsync(s, 2);
        var codes = await ReceiveAsync(s.Batch, 4);
        await GradeAsync(s, codes[0], LSpecial);
        await GradeAsync(s, codes[1], LSpecial);
        await GradeAsync(s, codes[2], Below);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddMinutes(30) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(await TrancheAsync(s), (0.65m, null)) }));
        var refused = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/shipments/{no}/acceptance/refuse", new { reason = "Nhà hàng đóng cửa đột xuất" }));
        Assert.Equal("Refused", refused.GetProperty("status").GetString());

        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == s.OrderNo);
            Assert.Equal("Forfeited", order.Status);
            Assert.Equal(405_000, await db.RevenueLines.Where(r => r.OrderId == order.OrderId && r.SourceType == "ForfeitedDeposit").Select(r => r.Amount).SingleAsync());
            Assert.Equal(2, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded" && !c.CrabCode.Equals(codes[2])));
        }

        // Hoàn tất QC cho con thứ 4 (loại bỏ do chết khi cân) để Lô chuyển sang Selling trước khi lập đơn bán ngoài.
        using var weigher = await Br15Scenario.WeigherAsync(f, s.Batch.Code);
        var session = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, "/api/measurement-sessions", new { crabCode = codes[3], procedure = "Manual" }));
        var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(weigher, $"/api/measurement-sessions/{session.GetProperty("sessionNo").GetString()}/values",
            new { weightG = 320m, carapaceLengthCm = 7.5m }));
        using (var qc = f.Client(await QcAsync(s.Batch.BatchId), Roles.QcInspector))
        {
            var reject = new MultipartFormDataContent { { new StringContent("Dead"), "LiveStatus" }, { new StringContent("Fail"), "FoodSafety" }, { new StringContent("Chết khi cân"), "Reason" } };
            var photo = new ByteArrayContent(Br15Scenario.Jpeg("x"));
            photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            reject.Add(photo, "Photo", "x.jpg");
            await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/reject", reject));
        }

        // Cua đạt chuẩn không bán dưới chuẩn; cua dưới chuẩn thì được.
        var notLow = await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "LowGrade", buyerName = "Vựa Bà Tư", crabCodes = new[] { codes[0] }, kg = 0.32m, pricePerKg = 200_000 });
        Assert.Equal("sale.not_substandard", await Br15Fixture.ErrorCode(notLow));
        // Cua loại 2: máy tự tính giá = 450.000 (khoảng cân L) trừ 15 %; trại gõ giá khác hay khai thiếu kg đều không có tác dụng.
        var sellable = await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/batches/{s.Batch.Code}/sellable-crabs"));
        Assert.Equal(382_500, sellable.EnumerateArray().Single(c => c.GetProperty("crabCode").GetString() == codes[2]).GetProperty("fixedPricePerKg").GetInt64());
        var low = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "LowGrade", buyerName = "Vựa Bà Tư", crabCodes = new[] { codes[2] }, kg = 0.1m, pricePerKg = 200_000 }));
        Assert.Equal(122_400, low.GetProperty("totalAmount").GetInt64());

        // Bán lại do mất cọc: chỉ cua của đơn mất cọc.
        var resale = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales", new
        {
            saleReason = "ForfeitResale", buyerName = "Nhà hàng Biển Xanh", crabCodes = new[] { codes[0], codes[1] }, kg = 0.64m, pricePerKg = 300_000, sourceOrderNo = s.OrderNo,
        }));
        Assert.Equal("PendingPayment", resale.GetProperty("status").GetString());
        Assert.Equal(192_000, resale.GetProperty("totalAmount").GetInt64());
        Assert.NotNull(resale.GetProperty("invoiceNo").GetString());
        await Br15Scenario.PayAsync(f, resale.GetProperty("payment").GetProperty("referenceCode").GetString()!);
        var paid = await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/direct-sales/{resale.GetProperty("orderNo").GetString()}"));
        Assert.Equal("Completed", paid.GetProperty("status").GetString());

        // Cua bị loại bỏ không bán ở bất kỳ giá nào (BR-156).
        var rejectedSale = await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "LowGrade", buyerName = "Ai đó", crabCodes = new[] { codes[3] }, kg = 0.3m, pricePerKg = 10_000 });
        Assert.Equal("sale.rejected_crab", await Br15Fixture.ErrorCode(rejectedSale));

        await using (var db = f.OpenDb())
        {
            var lines = await db.RevenueLines.Where(r => r.BatchId == s.Batch.BatchId).GroupBy(r => r.SourceType).ToDictionaryAsync(g => g.Key, g => g.Sum(r => r.Amount));
            Assert.Equal(405_000, lines["ForfeitedDeposit"]);
            Assert.Equal(192_000, lines["InvoicedSale"]);
            Assert.Equal(2, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Sold"));
            await Assert.ThrowsAnyAsync<Exception>(() => db.RevenueLines.Where(r => r.BatchId == s.Batch.BatchId).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task Wholesale_buyer_orders_the_surplus_at_the_locked_price_pays_the_deposit_and_receives_it()
    {
        var s = await OrderAsync(("FAT-M-G1", 10));
        await using (var db = f.OpenDb()) // Lô không có bên cam kết thu mua thì cua dư mới tự lên trang bán
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.OfftakeBuyerPartyId, (long?)null));
        var codes = await ReceiveAsync(s.Batch, 14);
        for (var i = 0; i < 13; i++) await GradeAsync(s, codes[i], i < 12 ? LGrade1 : Below);
        async Task<JsonElement?> LotAsync(HttpClient client)
            => (await Br15Fixture.Body(await client.GetAsync("/api/wholesale"))).EnumerateArray().Where(l => l.GetProperty("batchCode").GetString() == s.Batch.Code)
                .Select(l => (JsonElement?)l).SingleOrDefault();
        var restaurant = await Br15Scenario.CustomerAsync(f);
        using var buyer = restaurant.Client(f);
        Assert.Null(await LotAsync(buyer)); // còn 1 con chưa phân hạng
        await GradeAsync(s, codes[13], Below);

        // 12 con Đạt và 2 con loại 2, giá theo Lô: 450.000 đ/kg, loại 2 giảm 15 %.
        var lot = Assert.NotNull(await LotAsync(buyer));
        Assert.Equal(14, lot.GetProperty("available").GetInt32());
        Assert.Equal(new[] { ("FAT-L-G1", 12, 450_000L), ("FAT-L-BELOW", 2, 382_500L) }, lot.GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("specCode").GetString()!, i.GetProperty("available").GetInt32(), i.GetProperty("pricePerKg").GetInt64())));

        // Mai 10:00 giờ Việt Nam: luôn trong 48 giờ kể từ lúc đặt và đủ xa giờ giữ cọc cộng 3 giờ báo trước, kể cả khi test chạy sau nửa đêm.
        var receiveAt = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(1).AddHours(10), TimeSpan.FromHours(7));
        Task<HttpResponseMessage> Order(HttpClient client, long siteId, int good, int below, DateTimeOffset? at = null) => Br15Fixture.PostJson(client, "/api/wholesale/orders", new
        {
            batchCode = s.Batch.Code, deliverySiteId = siteId, receiveAt = at ?? receiveAt,
            lines = new[] { (Code: "FAT-L-G1", Crabs: good), (Code: "FAT-L-BELOW", Crabs: below) }.Where(l => l.Crabs > 0).Select(l => new { specCode = l.Code, crabs = l.Crabs }).ToArray(),
        });
        Assert.Equal("wholesale.quantity", await Br15Fixture.ErrorCode(await Order(buyer, restaurant.SiteId, 5, 0)));  // dưới mức tối thiểu
        Assert.Equal("wholesale.quantity", await Br15Fixture.ErrorCode(await Order(buyer, restaurant.SiteId, 10, 0))); // còn từ 30 con trở xuống: gói cuối, bán nguyên gói
        Assert.Equal("wholesale.exceeds_stock", await Br15Fixture.ErrorCode(await Order(buyer, restaurant.SiteId, 13, 0)));
        Assert.Equal("wholesale.receive_time", await Br15Fixture.ErrorCode(await Order(buyer, restaurant.SiteId, 12, 2, DateTimeOffset.UtcNow.AddHours(4))));

        // Admin hạ mức thành gói cuối xuống 10: khách lấy 10 con được, 4 con còn lại thành gói cuối cho khách sau.
        async Task LastPackAsync(int crabs)
        {
            await using var db = f.OpenDb();
            await db.Database.ExecuteSqlAsync($"INSERT INTO dbo.platform_parameter (param_key, value, effective_from, note) VALUES ('WholesaleLastPackCrabs', {crabs}, SYSDATETIMEOFFSET(), N'test')");
        }
        Assert.Equal(30, lot.GetProperty("lastPackCrabs").GetInt32());
        await LastPackAsync(10);
        try
        {
            Assert.Equal(10, Assert.NotNull(await LotAsync(buyer)).GetProperty("lastPackCrabs").GetInt32());
            var part = (await Br15Fixture.Body(await Order(buyer, restaurant.SiteId, 10, 0))).GetProperty("orderNo").GetString();
            Assert.Equal(4, Assert.NotNull(await LotAsync(buyer)).GetProperty("available").GetInt32());
            var other = await Br15Scenario.CustomerAsync(f);
            using var otherBuyer = other.Client(f);
            Assert.Equal("wholesale.quantity", await Br15Fixture.ErrorCode(await Order(otherBuyer, other.SiteId, 2, 0)));
            var pack = (await Br15Fixture.Body(await Order(otherBuyer, other.SiteId, 2, 2))).GetProperty("orderNo").GetString();
            Assert.Null(await LotAsync(buyer));
            await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/preorders/{part}/cancel", new { reason = "Đổi ý" }));
            await Br15Fixture.Body(await Br15Fixture.PostJson(otherBuyer, $"/api/preorders/{pack}/cancel", new { reason = "Đổi ý" }));
        }
        finally { await LastPackAsync(30); }

        // Đặt hết 14 con: cua được giữ ngay nên không còn trên trang bán; người nuôi không lập đơn tay thay được.
        var first = await Br15Fixture.Body(await Order(buyer, restaurant.SiteId, 12, 2));
        Assert.Equal("PendingDeposit", first.GetProperty("status").GetString());
        Assert.True(first.GetProperty("isWholesale").GetBoolean());
        Assert.Equal(1_972_800, first.GetProperty("estimatedValue").GetInt64());
        Assert.Equal(394_560, first.GetProperty("depositAmount").GetInt64());
        Assert.Null(await LotAsync(buyer));

        // Huỷ khi chưa cọc, rồi đặt lại và để quá hạn giữ: cả hai lần cua đều quay lại trang bán.
        await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/preorders/{first.GetProperty("orderNo").GetString()}/cancel", new { reason = "Đổi ý" }));
        Assert.Equal(14, Assert.NotNull(await LotAsync(buyer)).GetProperty("available").GetInt32());
        var second = (await Br15Fixture.Body(await Order(buyer, restaurant.SiteId, 12, 2))).GetProperty("orderNo").GetString();
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == second).ExecuteUpdateAsync(u => u.SetProperty(o => o.HoldExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Sales.PreorderHoldExpiryService>().ExpireAsync(CancellationToken.None);
        Assert.Equal(14, Assert.NotNull(await LotAsync(buyer)).GetProperty("available").GetInt32());
        Assert.Equal("sale.sales_window_open", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Vựa", crabCodes = new[] { codes[0] }, kg = 0.32m, pricePerKg = 500_000 })));

        // Có cọc thì đơn đi tiếp luồng giao hàng và nghiệm thu như đơn bao tiêu.
        var order = await Br15Fixture.Body(await Order(buyer, restaurant.SiteId, 12, 2));
        var bought = s with { OrderNo = order.GetProperty("orderNo").GetString()!, Buyer = buyer };
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var tranche = await TrancheAsync(bought);
        Assert.Equal("Allocated", tranche.GetProperty("status").GetString());
        Assert.Equal(new[] { ("FAT-L-G1", 12), ("FAT-L-BELOW", 2) }, tranche.GetProperty("lines").EnumerateArray()
            .Select(l => (l.GetProperty("specCode").GetString()!, l.GetProperty("allocatedCrabs").GetInt32())));
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(4) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(tranche, (3.84m, null), (0.64m, null)) }));
        var ids = tranche.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("lineId").GetInt64()).ToArray();
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/shipments/{no}/buyer-receipt", new { receipt = new { lines = new[]
        {
            new { lineId = ids[0], receivedCrabs = 12, receivedKg = 3.84m, acceptedCrabs = 12, acceptedKg = 3.84m, grossKg = 3.94m, tareKg = 0.10m },
            new { lineId = ids[1], receivedCrabs = 2, receivedKg = 0.64m, acceptedCrabs = 2, acceptedKg = 0.64m, grossKg = 0.74m, tareKg = 0.10m },
        } } }));
        var review = submitted.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");
        var accepted = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/buyer-receipt/reply",
            new { agree = true, submittedAt = review.GetProperty("submittedAt").GetDateTimeOffset() }));
        Assert.Equal(1_972_800, accepted.GetProperty("acceptance").GetProperty("goodsValue").GetInt64());
        Assert.Equal(1_578_240, accepted.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());
        using var anonymous = f.Factory.CreateClient();
        var trace = await Br15Fixture.Body(await anonymous.GetAsync($"/api/trace/orders/{shipment.GetProperty("traceCode").GetString()}"));
        Assert.Equal(new[] { ("FAT-L-BELOW", 2), ("FAT-L-G1", 12) }, trace.GetProperty("lines").EnumerateArray()
            .Select(l => (l.GetProperty("specCode").GetString()!, l.GetProperty("crabs").GetInt32())));
    }

    [Fact]
    public async Task Offtake_order_split_in_two_deliveries_takes_only_its_own_share_of_the_deposit()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        await SplitForDeliveryAsync(s, 4, cancelRest: false);
        foreach (var crab in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, crab, LGrade1);
        var deposit = (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"))).GetProperty("depositAmount").GetInt64();
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(4) }));
        Assert.Equal(SalesLedger.Money(deposit * 0.4m), shipment.GetProperty("depositShare").GetInt64()); // số khách thấy trước khi gửi số cân
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(tranche, (1.28m, null)) }));
        var lineId = tranche.GetProperty("lines").EnumerateArray().Single().GetProperty("lineId").GetInt64();
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/shipments/{no}/buyer-receipt", new { receipt = new { lines = new[]
        {
            new { lineId, receivedCrabs = 4, receivedKg = 1.28m, acceptedCrabs = 4, acceptedKg = 1.28m, grossKg = 1.38m, tareKg = 0.10m },
        } } }));
        var review = submitted.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");
        var accepted = (await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/buyer-receipt/reply",
            new { agree = true, submittedAt = review.GetProperty("submittedAt").GetDateTimeOffset() }))).GetProperty("acceptance");
        Assert.Equal(SalesLedger.Money(deposit * 0.4m), accepted.GetProperty("depositApplied").GetInt64());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // nhận số cân đợt 2 nhưng không trả tiền
    public async Task Wholesale_order_split_in_two_deliveries_keeps_deposit_for_the_second_one(bool unpaidAtHandover)
    {
        var s = await OrderAsync(("FAT-M-G1", 10));
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.OfftakeBuyerPartyId, (long?)null));
        var codes = await ReceiveAsync(s.Batch, 24);
        for (var i = 0; i < 24; i++) await GradeAsync(s, codes[i], i < 20 ? LGrade1 : Below);
        var restaurant = await Br15Scenario.CustomerAsync(f);
        using var buyer = restaurant.Client(f);
        var first = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date.AddDays(1).AddHours(10), TimeSpan.FromHours(7));
        Task<HttpResponseMessage> Order(params (DateTimeOffset At, int Good, int Below)[] parts) => Br15Fixture.PostJson(buyer, "/api/wholesale/orders", new
        {
            batchCode = s.Batch.Code, deliverySiteId = restaurant.SiteId, receiveAt = parts[0].At,
            lines = new[] { new { specCode = "FAT-L-G1", crabs = 20 }, new { specCode = "FAT-L-BELOW", crabs = 4 } },
            deliveries = parts.Select(p => new
            {
                receiveAt = p.At,
                lines = new[] { (Code: "FAT-L-G1", Crabs: p.Good), (Code: "FAT-L-BELOW", Crabs: p.Below) }.Where(l => l.Crabs > 0).Select(l => new { specCode = l.Code, crabs = l.Crabs }),
            }),
        });
        Assert.Equal("wholesale.deliveries", await Br15Fixture.ErrorCode(await Order((first, 16, 0), (first.AddHours(4), 4, 4)))); // đợt 2 chỉ 8 con
        Assert.Equal("wholesale.deliveries", await Br15Fixture.ErrorCode(await Order((first, 12, 0), (first, 8, 4))));             // trùng giờ nhận
        Assert.Equal("wholesale.deliveries", await Br15Fixture.ErrorCode(await Order((first, 12, 0), (first.AddHours(4), 8, 3)))); // thiếu 1 con
        Assert.Equal("wholesale.receive_too_late", await Br15Fixture.ErrorCode(await Order((first, 12, 0), (first.AddDays(2), 8, 4))));

        // Gửi đợt muộn trước: hệ thống vẫn xếp đợt nhận sớm là đợt 1.
        var order = await Br15Fixture.Body(await Order((first.AddHours(4), 8, 4), (first, 12, 0)));
        var orderNo = order.GetProperty("orderNo").GetString()!;
        Assert.Equal(new[] { (1, 12), (2, 12) }, order.GetProperty("tranches").EnumerateArray()
            .Select(t => (t.GetProperty("seq").GetInt32(), t.GetProperty("lines").EnumerateArray().Sum(l => l.GetProperty("qtyCrabs").GetInt32()))));
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        var deposit = order.GetProperty("depositAmount").GetInt64();
        await using (var db = f.OpenDb())
        {
            var id = await db.SalesOrders.Where(o => o.OrderNo == orderNo).Select(o => o.OrderId).SingleAsync();
            Assert.Equal(new[] { 12, 12 }, await db.InventoryAllocations.Where(a => a.OrderId == id && a.ReleasedAt == null).GroupBy(a => a.TrancheId).Select(g => g.Count()).ToArrayAsync());
        }

        // Nhận đợt 1: chỉ trừ phần cọc của đợt 1.
        var list = (await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/batches/{s.Batch.Code}/delivery-tranches"))).EnumerateArray()
            .Where(t => t.GetProperty("orderNo").GetString() == orderNo).OrderBy(t => t.GetProperty("seq").GetInt32()).ToList();
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{list[0].GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(4) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(list[0], (3.84m, null)) }));
        var lineId = list[0].GetProperty("lines").EnumerateArray().Single().GetProperty("lineId").GetInt64();
        var submitted = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/shipments/{no}/buyer-receipt", new { receipt = new { lines = new[]
        {
            new { lineId, receivedCrabs = 12, receivedKg = 3.84m, acceptedCrabs = 12, acceptedKg = 3.84m, grossKg = 3.94m, tareKg = 0.10m },
        } } }));
        var review = submitted.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt");
        var received = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/buyer-receipt/reply",
            new { agree = true, submittedAt = review.GetProperty("submittedAt").GetDateTimeOffset() }));
        var accepted = received.GetProperty("acceptance");
        var goods = accepted.GetProperty("goodsValue").GetInt64();
        var applied = accepted.GetProperty("depositApplied").GetInt64();
        Assert.Equal(1_728_000, goods);          // 3,84 kg × 450.000 đ
        Assert.Equal(345_600, applied);          // 20 % của riêng đợt 1
        Assert.Equal(goods - applied, accepted.GetProperty("balanceDue").GetInt64());
        Assert.True(deposit > applied);

        // Khách đổi ý ở đợt 2: mất đúng phần cọc còn lại, đợt 1 đã nhận không đổi.
        await Br15Scenario.PayAsync(f, received.GetProperty("balance").GetProperty("referenceCode").GetString()!);
        var second = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{list[1].GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(4) }));
        var no2 = second.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no2}/dispatch", new { lines = Lines(list[1], (2.56m, null), (1.28m, null)) }));
        if (unpaidAtHandover)
        {
            var ids2 = list[1].GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("lineId").GetInt64()).ToArray();
            var sent2 = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/shipments/{no2}/buyer-receipt", new { receipt = new { lines = new[]
            {
                new { lineId = ids2[0], receivedCrabs = 8, receivedKg = 2.56m, acceptedCrabs = 8, acceptedKg = 2.56m },
                new { lineId = ids2[1], receivedCrabs = 4, receivedKg = 1.28m, acceptedCrabs = 4, acceptedKg = 1.28m },
            } } }));
            var agreed2 = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no2}/buyer-receipt/reply",
                new { agree = true, submittedAt = sent2.GetProperty("reviews").EnumerateArray().Single(r => r.GetProperty("stage").GetString() == "Receipt").GetProperty("submittedAt").GetDateTimeOffset() }));
            Assert.Equal(deposit - applied, agreed2.GetProperty("acceptance").GetProperty("depositApplied").GetInt64());
            await SetBalanceDueAsync(no2, DateTimeOffset.UtcNow.AddMinutes(-1));
            await Br15Fixture.Body(await s.Farmer.PostAsync($"/api/shipments/{no2}/handover/take-back", null));
        }
        else await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/shipments/{no2}/acceptance/refuse", new { reason = "Đổi ý, không lấy đợt 2" }));
        await using (var db = f.OpenDb())
        {
            var revenue = await db.RevenueLines.Where(r => r.BatchId == s.Batch.BatchId).GroupBy(r => r.SourceType).ToDictionaryAsync(g => g.Key, g => g.Sum(r => r.Amount));
            Assert.Equal(deposit - applied, revenue["ForfeitedDeposit"]);
            Assert.Equal(goods, revenue["PreOrderDelivered"]);
        }
    }

    [Theory]
    [InlineData(45, 10, 30, true)] // khách mua bao nhiêu cũng được từ mức tối thiểu
    [InlineData(31, 25, 30, true)] // để lại 6 con lẻ vẫn mua được
    [InlineData(31, 10, 30, true)]
    [InlineData(30, 10, 30, false)] // đúng mức là gói cuối: bán nguyên gói
    [InlineData(30, 30, 30, true)]
    [InlineData(29, 10, 30, false)]
    [InlineData(45, 9, 30, false)]
    [InlineData(45, 46, 30, false)]
    [InlineData(19, 10, 10, true)] // Admin đặt mức 10
    [InlineData(9, 5, 10, false)]
    [InlineData(9, 9, 10, true)]
    [InlineData(9, 5, 1, false)] // ít hơn mức tối thiểu mỗi đơn thì luôn là gói cuối
    public void Wholesale_buyer_picks_any_quantity_until_only_the_last_pack_is_left(int available, int crabs, int lastPack, bool allowed)
        => Assert.Equal(allowed, Wholesale.QuantityProblem(crabs, available, 10, lastPack) is null);

    [Fact]
    public async Task Final_order_waits_for_the_sale_window_respects_the_floor_and_a_declined_one_opens_surplus_sale()
    {
        var s = await OrderAsync(("FAT-M-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 3);
        foreach (var c in codes) await GradeAsync(s, c, LGrade1); // không có dòng size L: cả 3 con còn lại chưa bán
        var early = await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/final-order", new { kg = 0.96m, pricePerKg = 320_000 });
        Assert.Equal("sale.window_open", await Br15Fixture.ErrorCode(early));
        await using (var db = f.OpenDb())
            await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.SellingStartedAt, DateTimeOffset.UtcNow.AddDays(-20)));
        var low = await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/final-order", new { kg = 0.96m, pricePerKg = 250_000 });
        Assert.Equal("sale.below_floor", await Br15Fixture.ErrorCode(low));
        var surplusEarly = await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Vựa", crabCodes = new[] { codes[0] }, kg = 0.32m, pricePerKg = 300_000 });
        Assert.Equal("sale.surplus_not_allowed", await Br15Fixture.ErrorCode(surplusEarly));

        var final = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/final-order", new { kg = 0.96m, pricePerKg = 320_000 }));
        Assert.Equal("FinalOrder", final.GetProperty("orderType").GetString());
        Assert.Equal(3, final.GetProperty("crabs").GetInt32());
        Assert.Equal(307_200, final.GetProperty("totalAmount").GetInt64());
        Assert.Equal(HttpStatusCode.Conflict, (await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/final-order", new { kg = 1m, pricePerKg = 320_000 })).StatusCode);

        // Bên cam kết không mua: huỷ đơn hàng cuối; lô P cần biểu quyết bán phần dư (BR-182, BR-211) trước khi bán ngoài.
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/direct-sales/{final.GetProperty("orderNo").GetString()}/cancel", new { reason = "Bên cam kết không mua" }));
        Assert.Equal("sale.surplus_needs_vote", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Vựa Năm Căn", crabCodes = codes.ToArray(), kg = 0.96m, pricePerKg = 280_000 })));
        var dec = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/decisions",
            new { kind = "SurplusSale", proposal = "Đề nghị bán phần dư sau khi bên cam kết từ chối đơn cuối.", votingHours = 24 }));
        await using (var dbVote = f.OpenDb())
        {
            var decId = await dbVote.CollectiveDecisions.Where(d => d.DecisionNo == dec.GetProperty("decisionNo").GetString()).Select(d => d.BatchRecordId).SingleAsync();
            await dbVote.CollectiveDecisions.Where(d => d.BatchRecordId == decId).ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, "Passed").SetProperty(d => d.DecidedAt, DateTimeOffset.UtcNow));
        }
        var surplus = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/batches/{s.Batch.Code}/invoiced-sales",
            new { saleReason = "Surplus", buyerName = "Vựa Năm Căn", crabCodes = codes.ToArray(), kg = 0.96m, pricePerKg = 280_000 }));
        Assert.Equal(268_800, surplus.GetProperty("totalAmount").GetInt64());
    }

    [Fact]
    public async Task Revising_an_allocated_crab_releases_it_and_refills_the_line_from_stock()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 12);
        for (var i = 0; i < 12; i++) await GradeAsync(s, codes[i], LSpecial); // 10 con phân bổ, 2 con dư trong tồn
        await using (var db = f.OpenDb())
            Assert.Equal(2, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded"));
        var decision = (await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/crab-units/{codes[0]}/grade-decisions")))[0].GetProperty("decisionNo").GetString()!;
        var reviser = await f.CreateUserAsync("Kiểm phẩm sửa hạng", Roles.QcInspector);
        using var qc = f.Client(reviser, Roles.QcInspector);
        var form = new MultipartFormDataContent { { new StringContent("L"), "FinalSize" }, { new StringContent("BELOW"), "FinalGrade" }, { new StringContent("Ấn mai thấy lún, chưa chắc thịt"), "Reason" } };
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("crack"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "crack.jpg");
        await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{decision}/revise", form));

        await using (var db = f.OpenDb())
        {
            var revised = await db.CrabUnits.SingleAsync(c => c.CrabCode == codes[0]);
            Assert.Equal("Graded", revised.InventoryStatus); // chưa đạt nên không còn vào được dòng đặt trước
            var released = await db.InventoryAllocations.SingleAsync(a => a.CrabUnitId == revised.CrabUnitId);
            Assert.Equal("Released", released.Status);
            Assert.StartsWith("Đổi hạng", released.ReleaseReason);
            Assert.Equal(10, await db.InventoryAllocations.CountAsync(a => a.BatchId == s.Batch.BatchId && a.ReleasedAt == null));
            Assert.Equal(1, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded" && c.CrabCode != codes[0]));
        }
    }

    [Fact]
    public async Task Dead_allocated_crab_leaves_the_order_and_is_replaced_until_stock_runs_out()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 11);
        foreach (var code in codes) await GradeAsync(s, code, LSpecial); // 10 con phân bổ, 1 con dư trong tồn
        string[] allocated;
        string spare;
        await using (var db = f.OpenDb())
        {
            allocated = await db.CrabUnits.Where(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Allocated").Select(c => c.CrabCode).ToArrayAsync();
            spare = await db.CrabUnits.Where(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded").Select(c => c.CrabCode).SingleAsync();
        }
        Assert.Equal(10, allocated.Length);

        await DieAsync(s, allocated[0]);
        await using (var db = f.OpenDb())
        {
            var released = await db.InventoryAllocations.SingleAsync(a => a.CrabUnitId == db.CrabUnits.Single(c => c.CrabCode == allocated[0]).CrabUnitId);
            Assert.Equal("Released", released.Status);
            Assert.StartsWith("Cua chết trước khi giao", released.ReleaseReason);
            Assert.Equal("Dead", (await db.CrabUnits.SingleAsync(c => c.CrabCode == allocated[0])).InventoryStatus);
            Assert.Equal("Allocated", (await db.CrabUnits.SingleAsync(c => c.CrabCode == spare)).InventoryStatus);
            Assert.Equal(10, await db.InventoryAllocations.CountAsync(a => a.BatchId == s.Batch.BatchId && a.ReleasedAt == null));
            Assert.Equal("Allocated", await db.DeliveryTranches.Where(t => t.DeliveryRecordId == released.TrancheId).Select(t => t.Status).SingleAsync());
        }

        await DieAsync(s, allocated[1]); // hết cua thay: đợt giao quay về thiếu hàng
        await using (var db = f.OpenDb())
        {
            var active = await db.InventoryAllocations.Where(a => a.BatchId == s.Batch.BatchId && a.ReleasedAt == null).ToListAsync();
            Assert.Equal(9, active.Count);
            Assert.Equal("Planned", await db.DeliveryTranches.Where(t => t.DeliveryRecordId == active[0].TrancheId).Select(t => t.Status).SingleAsync());
        }
    }

    private async Task DieAsync(Setup s, string crabCode)
    {
        long evidenceId;
        await using (var db = f.OpenDb())
        {
            var now = DateTimeOffset.UtcNow;
            var photo = new Evidence
            {
                BatchId = s.Batch.BatchId, MediaType = "Photo", FileUri = $"test/{Guid.NewGuid():N}.jpg", Sha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"),
                CapturedAt = now, ReceivedAt = now, Source = "InAppCapture", ReviewStatus = "Accepted", CreatedAt = now,
            };
            db.Evidences.Add(photo);
            await db.SaveChangesAsync();
            evidenceId = photo.EvidenceRecordId;
        }
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/crab-units/{crabCode}/events", new { eventType = "Died", evidenceId, note = "Chết trước giờ giao" }));
    }

    [Theory]
    [InlineData("Dead")]
    [InlineData("Weak")]
    [InlineData("Late")]
    [InlineData("WrongWeight")]
    public async Task Long_distance_order_has_no_delivery_fee_and_waives_only_weak_claims(string issue)
    {
        await f.CreateUserAsync("Kiểm phẩm", Roles.QcInspector);
        var batch = await Br15Scenario.FundingBatchAsync(f, zeroPreorderRatio: true);
        await Br15Scenario.ConfirmedContributionAsync(f, batch.BatchId, 200 * Br15Scenario.CostPerCrab);
        await using (var dbSetup = f.OpenDb())
            await dbSetup.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.DeliveryRadiusKm, 100m).SetProperty(b => b.HasHolding, false));
        var customer = await Br15Scenario.CustomerAsync(f);
        await Br15Scenario.InvestAsync(f, batch.Code, customer.UserId);
        using var buyer = customer.Client(f);
        using var farmer = batch.Farmer.Client(f);

        // Điểm nhận cách trại khoảng 85 km: trong bán kính 100 km nhưng xa hơn 50 km.
        var farSite = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/me/sites", new
        {
            siteType = "DeliveryAddress",
            name = "Vựa Hòa Bình", contactPhone = "0909000222",
            addressLine = "Chợ Hòa Bình, Cà Mau", deliveryPinConfirmed = true,
            latitude = 9.282m,
            longitude = 105.625m,
        }));
        var farSiteId = farSite.GetProperty("siteId").GetInt64();
        var linesReq = new[] { new { specCode = "FAT-L-G1", mode = "ByCount", qtyCrabs = 10 } };
        var noCommitment = await Br15Fixture.PostJson(buyer, "/api/preorders", new { batchCode = batch.Code, deliverySiteId = farSiteId, lines = linesReq });
        Assert.Equal("preorder.freshness_risk_not_accepted", await Br15Fixture.ErrorCode(noCommitment));

        var order = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, "/api/preorders", new
        {
            batchCode = batch.Code, deliverySiteId = farSiteId, lines = linesReq, acceptFreshnessRisk = true,
        }));
        Assert.True(order.GetProperty("outsideRadius").GetBoolean());
        Assert.StartsWith("Cam kết giao xa", order.GetProperty("deliveryTerms").GetString());
        Assert.Equal(JsonValueKind.Null, order.GetProperty("deliveryFeeTotal").ValueKind);
        var orderNo = order.GetProperty("orderNo").GetString()!;
        await Br15Scenario.PayAsync(f, order.GetProperty("deposit").GetProperty("referenceCode").GetString()!);
        await using (var dbOpen = f.OpenDb())
        {
            var nowOpen = DateTimeOffset.UtcNow;
            await dbOpen.Batches.Where(b => b.BatchId == batch.BatchId).ExecuteUpdateAsync(u => u
                .SetProperty(b => b.Status, "Sourcing").SetProperty(b => b.FundedQuantity, 200).SetProperty(b => b.CapitalClosedAt, nowOpen));
            await dbOpen.SalesOrders.Where(o => o.OrderNo == orderNo).ExecuteUpdateAsync(u => u
                .SetProperty(o => o.Status, "Confirmed").SetProperty(o => o.ConfirmedAt, nowOpen));
        }

        var s = new Setup(batch, customer, orderNo, farmer, buyer);
        var codes = await ReceiveAsync(batch, 10);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        var summary = await TrancheAsync(s);
        Assert.Equal(100m, summary.GetProperty("currentDeliveryRadiusKm").GetDecimal());
        Assert.True(summary.GetProperty("outsideRadius").GetBoolean());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("deliveryFee").ValueKind);
        var shipmentNo = await ShipAsync(s, 3.21m);

        var confirmed = await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/shipments/{shipmentNo}/acceptance/confirm", new { }));
        var acceptance = confirmed.GetProperty("acceptance");
        // Tiền hàng = 3,200 kg * 450,000 = 1,440,000; không có phụ phí giao.
        Assert.Equal(1_440_000L, acceptance.GetProperty("goodsValue").GetInt64());
        Assert.Equal(1_440_000L - acceptance.GetProperty("depositApplied").GetInt64(), acceptance.GetProperty("balanceDue").GetInt64());
        await Br15Scenario.PayAsync(f, confirmed.GetProperty("balance").GetProperty("referenceCode").GetString()!);

        using var form = new MultipartFormDataContent
        {
            { new StringContent(shipmentNo), "ShipmentNo" },
            { new StringContent("FAT-L-G1"), "SpecCode" },
            { new StringContent("Complaint"), "ClaimType" },
            { new StringContent(issue), "IssueType" },
            { new StringContent("0.2"), "AffectedKg" },
            { new StringContent("Có vấn đề khi nhận"), "Description" },
        };
        var img = new ByteArrayContent(Br15Scenario.Jpeg("claim"));
        img.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(img, "Photo", "claim.jpg");
        var claimResponse = await buyer.PostAsync($"/api/preorders/{orderNo}/claims", form);
        if (issue == "Weak")
        {
            // Khách đã cam kết chấp nhận cua có thể yếu khi giao xa.
            Assert.Equal("claim.weak_waived_long_distance", await Br15Fixture.ErrorCode(claimResponse));
            return;
        }
        var claimRes = await Br15Fixture.Body(claimResponse);
        Assert.Equal("Open", claimRes.GetProperty("status").GetString());
        var claimNo = claimRes.GetProperty("claimNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(farmer, $"/api/claims/{claimNo}/respond", new { accept = true, response = "Đồng ý bù 0,2 kg" }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(buyer, $"/api/claims/{claimNo}/customer-reply", new { agree = true }));

        // Khách đã trả đủ mới nhận cua, nên 90.000 đ khiếu nại được hoàn lại; hết hạn đổi trả -> doanh thu Lô = 1,440,000 - 90,000 = 1,350,000
        await using (var db = f.OpenDb())
            Assert.Equal(90_000m, await db.PaymentInstructions.Where(p => p.InstructionType == "Refund" && db.SalesOrders.Any(o => o.OrderId == p.OrderId && o.OrderNo == orderNo)).Select(p => p.Amount).SingleAsync());
        await using (var db = f.OpenDb())
            await db.SalesOrders.Where(o => o.OrderNo == orderNo)
                .ExecuteUpdateAsync(u => u.SetProperty(o => o.ReturnWindowEndsAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().RunAsync(CancellationToken.None);

        await using (var db = f.OpenDb())
        {
            var rev = await db.RevenueLines.SingleAsync(r => r.BatchId == batch.BatchId && r.SourceType == "PreOrderDelivered");
            Assert.Equal(1_350_000m, rev.Amount);
        }
    }
    [Fact]
    public async Task Unconfirmed_acceptance_is_auto_confirmed_and_returned_or_lost_crabs_are_reconciled_before_settlement()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        await SplitForDeliveryAsync(s, 3);
        var codes = await ReceiveAsync(s.Batch, 3);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        var tranche = await TrancheAsync(s);
        var shipment = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2) }));
        var no = shipment.GetProperty("shipmentNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/dispatch", new { lines = Lines(await TrancheAsync(s), (0.97m, null)) }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/arrive", new { }));
        // Nhà hàng nhận 2 con (1 con thiếu), trả lại 1 con yếu, chấp nhận 1 con.
        var lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/shipments/{no}/receipt", new
        {
            lines = new[] { new { lineId, receivedCrabs = 2, receivedKg = 0.64m, acceptedCrabs = 1, acceptedKg = 0.32m } },
            rejectedCrabCodes = new[] { codes[1] }, missingCrabCodes = new[] { codes[2] }, discrepancyReason = "Thiếu 1 con, 1 con yếu",
        }));
        var resolveUrl = $"/api/shipments/{no}/excluded-crabs/resolve";
        Assert.Equal("delivery.excluded_not_closed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, resolveUrl,
            new { crabs = new[] { new { crabCode = codes[1], outcome = "Returned" } } })));

        // Nhà hàng không bấm xác nhận: quá hạn thì việc định kỳ xác nhận theo biên bản đang chờ.
        await using (var db = f.OpenDb())
            await db.DeliveryAcceptances.Where(a => db.Shipments.Any(x => x.DeliveryRecordId == a.ShipmentId && x.ShipmentNo == no))
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.OperatorRecordedAt, DateTimeOffset.UtcNow.AddHours(-13)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().RunAsync(CancellationToken.None);
        var accepted = await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/shipments/{no}"));
        Assert.Equal("Accepted", accepted.GetProperty("status").GetString());
        Assert.Equal(144_000, accepted.GetProperty("acceptance").GetProperty("goodsValue").GetInt64());
        Assert.Equal(new[] { codes[1], codes[2] }.Order(), accepted.GetProperty("unresolvedCrabCodes").EnumerateArray().Select(c => c.GetString()!));
        await using (var db = f.OpenDb())
        {
            var acceptance = await db.DeliveryAcceptances.SingleAsync(a => db.Shipments.Any(x => x.DeliveryRecordId == a.ShipmentId && x.ShipmentNo == no));
            Assert.Null(acceptance.CustomerConfirmedBy);
            Assert.Equal(2, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Shipped"));
        }

        // Đối soát: con bị trả về lại trại còn sống, con thiếu ghi hao hụt vận chuyển (bắt buộc ghi lý do).
        Assert.Equal("delivery.loss_reason", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, resolveUrl,
            new { crabs = new[] { new { crabCode = codes[2], outcome = "Lost", note = (string?)null } } })));
        Assert.Equal("delivery.excluded_unknown", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(s.Farmer, resolveUrl,
            new { crabs = new[] { new { crabCode = codes[0], outcome = "Returned", note = (string?)null } } })));
        Assert.Equal(HttpStatusCode.Forbidden, (await Br15Fixture.PostJson(s.Buyer, resolveUrl,
            new { crabs = new[] { new { crabCode = codes[1], outcome = "Returned", note = (string?)null } } })).StatusCode);
        var resolved = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, resolveUrl, new
        {
            crabs = new[] { new { crabCode = codes[1], outcome = "Returned", note = (string?)"Cua còn sống, về bể" },
                            new { crabCode = codes[2], outcome = "Lost", note = (string?)"Rơi khỏi thùng khi bốc dỡ" } },
        }));
        Assert.Empty(resolved.GetProperty("unresolvedCrabCodes").EnumerateArray());
        await using (var db = f.OpenDb())
        {
            var statuses = await db.CrabUnits.Where(c => c.BatchId == s.Batch.BatchId).ToDictionaryAsync(c => c.CrabCode, c => c.InventoryStatus);
            Assert.Equal("Delivered", statuses[codes[0]]);
            Assert.Equal("Graded", statuses[codes[1]]);
            Assert.Equal("Dead", statuses[codes[2]]);
        }
    }

    [Fact]
    public async Task Claim_on_an_unpaid_tranche_reduces_the_balance_and_overdue_debt_keeps_delivered_crabs_and_invoice()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 10);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        var no = await ShipAsync(s, 3.21m); // nghiệm thu 3,20 kg × 450.000 = 1.440.000 đ; cọc 405.000 đ → còn 1.035.000 đ
        var accepted = await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null));
        await HandedOverBeforePaymentAsync(no);
        Assert.Equal(1_035_000, accepted.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());
        var oldReference = accepted.GetProperty("balance").GetProperty("referenceCode").GetString()!;

        // Khiếu nại 1 con chết khi khách chưa trả phần còn lại: 144.000 đ trừ vào khoản phải trả, không hoàn tiền mặt.
        var form = new MultipartFormDataContent
        {
            { new StringContent(no), "ShipmentNo" }, { new StringContent("FAT-L-G1"), "SpecCode" }, { new StringContent("Return"), "ClaimType" },
            { new StringContent("Dead"), "IssueType" }, { new StringContent("1"), "AffectedCrabs" }, { new StringContent("Cua chết khi mở thùng"), "Description" },
        };
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("dead"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "dead.jpg");
        var claimNo = (await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/preorders/{s.OrderNo}/claims", form))).GetProperty("claimNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/claims/{claimNo}/respond", new { accept = true, response = "Đồng ý" }));
        var done = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/claims/{claimNo}/customer-reply", new { agree = true }));
        Assert.Equal(144_000, done.GetProperty("refundAmount").GetInt64());
        var after = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"));
        Assert.Equal(891_000, after.GetProperty("acceptance").GetProperty("balanceDue").GetInt64());
        Assert.Equal(891_000, after.GetProperty("balance").GetProperty("amount").GetInt64());
        Assert.NotEqual(oldReference, after.GetProperty("balance").GetProperty("referenceCode").GetString());
        long orderId;
        await using (var db = f.OpenDb())
        {
            orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).Select(o => o.OrderId).SingleAsync();
            Assert.False(await db.PaymentInstructions.AnyAsync(p => p.OrderId == orderId && p.InstructionType == "Refund"));
            Assert.Equal("Cancelled", await db.PaymentRequests.Where(r => r.ReferenceCode == oldReference).Select(r => r.Status).SingleAsync());
            // Quá hạn trả phần còn lại.
            await db.DeliveryAcceptances.Where(a => a.OrderId == orderId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.BalanceDueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().ForfeitOverdueBalancesAsync(CancellationToken.None));

        // Cua đã ở nhà hàng: không quay về tồn; hoá đơn giữ nguyên; khoản nợ còn trên biên bản; doanh thu chỉ tính phần đã thu.
        await using (var db = f.OpenDb())
        {
            Assert.Equal("Forfeited", await db.SalesOrders.Where(o => o.OrderId == orderId).Select(o => o.Status).SingleAsync());
            Assert.Equal(10, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Delivered"));
            Assert.Equal("Active", await db.Invoices.Where(i => i.OrderId == orderId).Select(i => i.Status).SingleAsync());
            var acceptance = await db.DeliveryAcceptances.SingleAsync(a => a.OrderId == orderId);
            Assert.Equal("Confirmed", acceptance.Status);
            Assert.Equal(891_000m, acceptance.BalanceDue);
            Assert.Null(acceptance.BalancePaidAt);
            var revenue = await db.RevenueLines.Where(r => r.OrderId == orderId).ToDictionaryAsync(r => r.SourceType, r => r.Amount);
            Assert.Equal(405_000m, revenue["PreOrderDelivered"]); // 1.440.000 − 891.000 nợ − 144.000 khiếu nại = cọc đã thu
            Assert.False(revenue.ContainsKey("ForfeitedDeposit"));
        }
    }
    [Fact]
    public async Task Forfeited_debt_keeps_the_unpaid_delivery_fee_out_of_payouts_and_a_later_claim_refund_reduces_revenue()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 10);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        var no = await ShipAsync(s, 3.21m); // nghiệm thu 3,20 kg × 450.000 = 1.440.000 đ; cọc 405.000 đ
        long orderId;
        await using (var db = f.OpenDb())
        {
            orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).Select(o => o.OrderId).SingleAsync();
            await db.DeliveryTranches.Where(t => t.OrderId == orderId).ExecuteUpdateAsync(u => u.SetProperty(t => t.DeliveryFee, 50_000m));
        }
        var accepted = await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null));
        await HandedOverBeforePaymentAsync(no);
        Assert.Equal(1_085_000, accepted.GetProperty("acceptance").GetProperty("balanceDue").GetInt64()); // + phụ phí giao xa 50.000 đ
        await using (var db = f.OpenDb())
            await db.DeliveryAcceptances.Where(a => a.OrderId == orderId)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.BalanceDueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().ForfeitOverdueBalancesAsync(CancellationToken.None));

        // Khoản nợ 1.085.000 đ gồm cả phụ phí 50.000 đ chưa thu: phí đó không vào doanh thu Lô và không trả cho người nuôi.
        await using (var db = f.OpenDb())
        {
            Assert.Equal(50_000m, await db.DeliveryAcceptances.Where(a => a.OrderId == orderId).Select(a => a.UncollectedDeliveryFee).SingleAsync());
            Assert.Equal(405_000m, await db.RevenueLines.Where(r => r.OrderId == orderId && r.SourceType == "PreOrderDelivered").Select(r => r.Amount).SingleAsync());
        }
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<SettlementPayoutService>().CollectedDeliveryFeesAsync(s.Batch.BatchId, CancellationToken.None));

        // Sau khi mất cọc, nhà hàng khiếu nại cả 10 con trong hạn đổi trả: 1.440.000 đ bù vào 1.035.000 đ tiền hàng còn nợ, hoàn 405.000 đ.
        var form = new MultipartFormDataContent
        {
            { new StringContent(no), "ShipmentNo" }, { new StringContent("FAT-L-G1"), "SpecCode" }, { new StringContent("Return"), "ClaimType" },
            { new StringContent("Dead"), "IssueType" }, { new StringContent("10"), "AffectedCrabs" }, { new StringContent("Cả thùng cua chết khi mở"), "Description" },
        };
        var photo = new ByteArrayContent(Br15Scenario.Jpeg("dead-all"));
        photo.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(photo, "Photo", "dead.jpg");
        var claimNo = (await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/preorders/{s.OrderNo}/claims", form))).GetProperty("claimNo").GetString()!;
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/claims/{claimNo}/respond", new { accept = true, response = "Đồng ý" }));
        var done = await Br15Fixture.Body(await Br15Fixture.PostJson(s.Buyer, $"/api/claims/{claimNo}/customer-reply", new { agree = true }));
        Assert.Equal(1_440_000, done.GetProperty("refundAmount").GetInt64());
        await using (var db = f.OpenDb())
        {
            Assert.Equal(50_000m, await db.DeliveryAcceptances.Where(a => a.OrderId == orderId).Select(a => a.BalanceDue).SingleAsync());
            var refund = await db.PaymentInstructions.SingleAsync(p => p.OrderId == orderId && p.InstructionType == "Refund");
            Assert.Equal(405_000m, refund.Amount);
            Assert.True(refund.RefundsResaleGoods);
            await db.PaymentInstructions.Where(p => p.PaymentRecordId == refund.PaymentRecordId)
                .ExecuteUpdateAsync(u => u.SetProperty(p => p.Status, "Succeeded"));
        }

        // Doanh thu Lô = 405.000 đ đã ghi − 405.000 đ đã hoàn = 0, khớp với tiền thực còn trong tài khoản của đơn (cọc vào, hoàn ra).
        await using (var scope = f.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
            var batch = await db.Batches.SingleAsync(b => b.BatchId == s.Batch.BatchId);
            var figures = await scope.ServiceProvider.GetRequiredService<SettlementService>().FiguresAsync(batch, CancellationToken.None);
            Assert.Equal(0, figures.Revenue);
            Assert.Equal(0, figures.RevenueByType["PreOrderDelivered"]);
        }
    }

    /// <summary>Đơn chốt số cân trước 23/12/2026: cua đã giao ngay lúc chốt, khách có 24 giờ để trả nên quá hạn thì thành nợ.</summary>
    private async Task HandedOverBeforePaymentAsync(string shipmentNo)
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CrabShare.Api.Infrastructure.Persistence.AppDbContext>();
        await db.InTransactionAsync(async () =>
        {
            var acceptance = await db.DeliveryAcceptances.SingleAsync(a => db.Shipments.Any(x => x.DeliveryRecordId == a.ShipmentId && x.ShipmentNo == shipmentNo));
            var order = await db.SalesOrders.SingleAsync(o => o.OrderId == acceptance.OrderId);
            var status = order.Status;
            await scope.ServiceProvider.GetRequiredService<SalesLedger>().HandOverAsync(order, acceptance, DateTimeOffset.UtcNow, CancellationToken.None);
            acceptance.BalancePaidAt = null;
            order.Status = status;
            order.DeliveredAt = order.ReturnWindowEndsAt = null;
            await db.SaveChangesAsync();
            await db.DeliveryTranches.Where(t => t.DeliveryRecordId == acceptance.TrancheId).ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, "Accepted"));
        }, CancellationToken.None);
    }

    private async Task SetBalanceDueAsync(string shipmentNo, DateTimeOffset dueAt)
    {
        await using var db = f.OpenDb();
        await db.DeliveryAcceptances.Where(a => db.Shipments.Any(x => x.DeliveryRecordId == a.ShipmentId && x.ShipmentNo == shipmentNo))
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.BalanceDueAt, dueAt));
    }

    [Fact]
    public async Task Crabs_are_handed_over_only_when_the_balance_arrives_and_the_farm_may_wait_longer()
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        foreach (var c in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, c, LSpecial);
        var no = await ShipAsync(s, 3.21m); // 3,20 kg × 450.000 = 1.440.000 đ; cọc 405.000 đ → còn 1.035.000 đ
        var url = $"/api/shipments/{no}";
        var confirmed = await Br15Fixture.Body(await s.Buyer.PostAsync($"{url}/acceptance/confirm", null));
        var reference = confirmed.GetProperty("balance").GetProperty("referenceCode").GetString()!;
        Assert.Equal("Dispatched", confirmed.GetProperty("status").GetString());
        Assert.InRange(confirmed.GetProperty("acceptance").GetProperty("balanceDueAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(28), DateTimeOffset.UtcNow.AddMinutes(31));
        await using (var db = f.OpenDb())
        {
            Assert.Equal(10, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Shipped"));
            Assert.False(await db.Invoices.AnyAsync(i => i.BatchId == s.Batch.BatchId));
        }

        // Còn hạn trả thì chưa mang cua về được; quá hạn thì chờ thêm, mã cũ dùng tiếp.
        Assert.Equal("delivery.payment_not_due", await Br15Fixture.ErrorCode(await s.Farmer.PostAsync($"{url}/handover/take-back", null)));
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Buyer.PostAsync($"{url}/handover/wait", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await s.Buyer.PostAsync($"{url}/handover/take-back", null)).StatusCode);
        await SetBalanceDueAsync(no, DateTimeOffset.UtcNow.AddMinutes(-1));
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().ForfeitOverdueBalancesAsync(CancellationToken.None));
        await NoticesAsync(s.Batch.Farmer.UserId, s.OrderNo);
        var waited = await Br15Fixture.Body(await s.Farmer.PostAsync($"{url}/handover/wait", null));
        Assert.True(waited.GetProperty("acceptance").GetProperty("balanceDueAt").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(28));
        Assert.Equal(reference, waited.GetProperty("balance").GetProperty("referenceCode").GetString());

        // Khách trả trễ vài phút khi trại còn đứng chờ: tiền được nhận, không bị hoàn.
        await SetBalanceDueAsync(no, DateTimeOffset.UtcNow.AddMinutes(-3));
        await Br15Scenario.PayAsync(f, reference);
        var done = await Br15Fixture.Body(await s.Farmer.GetAsync(url));
        Assert.Equal("Accepted", done.GetProperty("status").GetString());
        Assert.Equal("delivery.not_awaiting_payment", await Br15Fixture.ErrorCode(await s.Farmer.PostAsync($"{url}/handover/take-back", null)));
        await NoticesAsync(s.Batch.Farmer.UserId, s.OrderNo);
        await using (var db = f.OpenDb())
        {
            var order = await db.SalesOrders.SingleAsync(o => o.OrderNo == s.OrderNo);
            Assert.Equal("Delivered", order.Status);
            Assert.NotNull(order.ReturnWindowEndsAt);
            Assert.Equal(10, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Delivered"));
            Assert.Equal(1_440_000m, await db.Invoices.Where(i => i.OrderId == order.OrderId).Select(i => i.Amount).SingleAsync());
            Assert.False(await db.PaymentInstructions.AnyAsync(p => p.OrderId == order.OrderId && p.InstructionType == "Refund"));
            var farm = await db.UserNotifications.Where(n => n.UserId == s.Batch.Farmer.UserId && n.Title!.Contains(s.OrderNo)).Select(n => n.Title!).ToListAsync();
            Assert.Single(farm, t => t.StartsWith("Khách chưa trả tiền"));
            Assert.Single(farm, t => t.StartsWith("Đã nhận đủ tiền"));
        }
    }

    /// <summary>Khách không trả tiền tại điểm hẹn: trại mang cua về hoặc bỏ quên quá 12 giờ thì khách chỉ mất cọc, không thành nợ.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unpaid_crabs_go_back_to_the_farm_and_the_buyer_loses_only_the_deposit(bool forgotten)
    {
        var s = await OrderAsync(("FAT-L-G1", 10));
        var codes = await ReceiveAsync(s.Batch, 10);
        foreach (var c in codes) await GradeAsync(s, c, LSpecial);
        await SetMaxEarlyHoursAsync(100_000);
        var tranche = await TrancheAsync(s);
        var no = (await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"/api/delivery-tranches/{tranche.GetProperty("trancheId").GetInt64()}/shipments",
            new { scheduledAt = DateTimeOffset.UtcNow.AddHours(2) }))).GetProperty("shipmentNo").GetString()!;
        var url = $"/api/shipments/{no}";
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"{url}/dispatch", new { lines = Lines(tranche, (3.21m, null)) }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"{url}/arrive", new { }));
        await Br15Fixture.Body(await Br15Fixture.PostJson(s.Farmer, $"{url}/receipt", new
        {
            lines = new[] { new { lineId = tranche.GetProperty("lines")[0].GetProperty("lineId").GetInt64(), receivedCrabs = 10, receivedKg = 3.20m, acceptedCrabs = 9, acceptedKg = 2.88m } },
            rejectedCrabCodes = new[] { codes[0] }, discrepancyReason = "1 con chết",
        }));
        var reference = (await Br15Fixture.Body(await s.Buyer.PostAsync($"{url}/acceptance/confirm", null))).GetProperty("balance").GetProperty("referenceCode").GetString()!;
        await SetBalanceDueAsync(no, DateTimeOffset.UtcNow.AddHours(forgotten ? -13 : 0).AddMinutes(-1));
        if (forgotten)
        {
            await using var scope = f.Factory.Services.CreateAsyncScope();
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().ForfeitOverdueBalancesAsync(CancellationToken.None));
        }
        else await Br15Fixture.Body(await s.Farmer.PostAsync($"{url}/handover/take-back", null));

        var closed = await Br15Fixture.Body(await s.Farmer.GetAsync(url));
        Assert.Equal("Refused", closed.GetProperty("status").GetString());
        Assert.Equal(new[] { codes[0] }, closed.GetProperty("unresolvedCrabCodes").EnumerateArray().Select(c => c.GetString()!)); // con chết chờ đối soát, không tự về tồn bán
        var order = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"));
        Assert.Equal("Forfeited", order.GetProperty("status").GetString());
        Assert.Null(Value(order, "unpaidDebt"));
        // Chuyển khoản sau khi trại đã mang cua về: tiền được hoàn, đơn không mở lại.
        await Br15Scenario.PayAsync(f, reference);
        await using var db = f.OpenDb();
        var orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo && o.Status == "Forfeited").Select(o => o.OrderId).SingleAsync();
        Assert.Equal(9, await db.CrabUnits.CountAsync(c => c.BatchId == s.Batch.BatchId && c.InventoryStatus == "Graded"));
        Assert.False(await db.Invoices.AnyAsync(i => i.OrderId == orderId));
        var revenue = await db.RevenueLines.Where(r => r.OrderId == orderId).ToDictionaryAsync(r => r.SourceType, r => r.Amount);
        Assert.Equal(405_000m, Assert.Single(revenue).Value);
        Assert.True(revenue.ContainsKey("ForfeitedDeposit"));
        Assert.Equal(891_000m, await db.PaymentInstructions.Where(p => p.OrderId == orderId && p.InstructionType == "Refund").Select(p => p.Amount).SingleAsync()); // 2,88 kg × 450.000 − 405.000
    }

    /// <summary>Khách nhận 10 con (1.440.000 đ + phụ phí 50.000 đ, cọc 405.000 đ) rồi quá hạn trả 1.085.000 đ: đơn mất cọc, Lô bán xong chờ quyết toán.</summary>
    private async Task<(Setup S, string No, long OrderId, string OldCode)> OverdueDebtAsync(int? buyerCapitalPct = null)
    {
        var s = await OrderAsync(buyerCapitalPct, ("FAT-L-G1", 10));
        foreach (var c in await ReceiveAsync(s.Batch, 10)) await GradeAsync(s, c, LSpecial);
        var no = await ShipAsync(s, 3.21m);
        await using var db = f.OpenDb();
        var orderId = await db.SalesOrders.Where(o => o.OrderNo == s.OrderNo).Select(o => o.OrderId).SingleAsync();
        await db.DeliveryTranches.Where(t => t.OrderId == orderId).ExecuteUpdateAsync(u => u.SetProperty(t => t.DeliveryFee, 50_000m));
        var accepted = await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/shipments/{no}/acceptance/confirm", null));
        await HandedOverBeforePaymentAsync(no);
        // Còn hạn trả thì chưa phải nợ quá hạn: khách trả bằng mã đang có.
        Assert.Equal("delivery.no_debt", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync($"/api/shipments/{no}/debt-payment", null)));
        await db.DeliveryAcceptances.Where(a => a.OrderId == orderId).ExecuteUpdateAsync(u => u.SetProperty(a => a.BalanceDueAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await using var scope = f.Factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<DeliveryJobService>().ForfeitOverdueBalancesAsync(CancellationToken.None));
        await db.Shipments.Where(x => x.OrderId == orderId).ExecuteUpdateAsync(u => u.SetProperty(x => x.ReturnWindowEndsAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        await db.Batches.Where(b => b.BatchId == s.Batch.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.Status, "Selling"));
        await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(CancellationToken.None);
        return (s, no, orderId, accepted.GetProperty("balance").GetProperty("referenceCode").GetString()!);
    }

    private static JsonElement? Value(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v : null;

    private async Task<List<string>> NoticesAsync(long userId, string orderNo)
    {
        await using (var scope = f.Factory.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CrabShare.Api.Features.Notifications.WorkflowNotices>().SweepAsync(TimeSpan.FromHours(1), CancellationToken.None);
        await using var db = f.OpenDb();
        return await db.UserNotifications.Where(n => n.UserId == userId && n.Title!.StartsWith($"Đơn {orderNo}: ")).OrderBy(n => n.UserRecordId).Select(n => n.Title!).ToListAsync();
    }

    [Fact]
    public async Task Buyer_pays_an_overdue_debt_with_a_new_code_and_the_batch_settles_with_that_money()
    {
        var (s, no, orderId, oldCode) = await OverdueDebtAsync();
        var debtUrl = $"/api/shipments/{no}/debt-payment";
        var readinessUrl = $"/api/batches/{s.Batch.Code}/settlement-readiness";

        // Người mua, trại và Admin đều thấy còn nợ bao nhiêu; nhà đầu tư của Lô thì không.
        var trip = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"));
        Assert.True(Value(trip.GetProperty("acceptance"), "debtPayable")!.Value.GetBoolean());
        Assert.Equal("Cancelled", trip.GetProperty("balance").GetProperty("status").GetString());
        Assert.Equal(1_085_000, (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"))).GetProperty("unpaidDebt").GetInt64());
        var debts = (await Br15Fixture.Body(await s.Farmer.GetAsync(readinessUrl))).GetProperty("unpaidDebts");
        Assert.Equal((1, 1_085_000, true), (debts.GetProperty("orders").GetInt32(), debts.GetProperty("amount").GetInt64(), debts.GetProperty("payable").GetBoolean()));
        using (var investor = f.Client(s.Customer.UserId, Roles.Investor))
            Assert.Null(Value(await Br15Fixture.Body(await investor.GetAsync(readinessUrl)), "unpaidDebts"));
        Assert.Contains($"Đơn {s.OrderNo}: bạn còn nợ 1.085.000 đ", await NoticesAsync(s.Customer.UserId, s.OrderNo));
        Assert.Contains($"Đơn {s.OrderNo}: người mua còn nợ 1.085.000 đ", await NoticesAsync(s.Batch.Farmer.UserId, s.OrderNo));

        Assert.Equal(HttpStatusCode.Forbidden, (await s.Farmer.PostAsync(debtUrl, null)).StatusCode);
        var code = (await Br15Fixture.Body(await s.Buyer.PostAsync(debtUrl, null))).GetProperty("balance");
        Assert.Equal(("Pending", 1_085_000), (code.GetProperty("status").GetString(), code.GetProperty("amount").GetInt64()));
        var reference = code.GetProperty("referenceCode").GetString()!;
        Assert.NotEqual(oldCode, reference);
        // Bấm lại thì dùng đúng mã đang chờ, không sinh thêm mã.
        Assert.Equal(reference, (await Br15Fixture.Body(await s.Buyer.PostAsync(debtUrl, null))).GetProperty("balance").GetProperty("referenceCode").GetString());

        // Admin tính bảng nháp lúc chưa thu được nợ, sau đó khách trả.
        using var admin = f.Admin();
        var calculate = $"/api/admin/batches/{s.Batch.Code}/settlements";
        var draft = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        var id = draft.GetProperty("settlementId").GetInt64();
        Assert.Equal(405_000, draft.GetProperty("actualRevenue").GetInt64());
        await Br15Scenario.PayAsync(f, reference);
        trip = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"));
        Assert.NotNull(Value(trip.GetProperty("acceptance"), "balancePaidAt"));
        Assert.Null(Value(trip.GetProperty("acceptance"), "debtPayable"));
        var order = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}"));
        Assert.Equal("Forfeited", order.GetProperty("status").GetString());
        Assert.Null(Value(order, "unpaidDebt"));
        Assert.Null(Value(await Br15Fixture.Body(await s.Farmer.GetAsync(readinessUrl)), "unpaidDebts"));
        Assert.Contains($"Đơn {s.OrderNo}: người mua đã trả nợ 1.085.000 đ", await NoticesAsync(s.Batch.Farmer.UserId, s.OrderNo));
        Assert.Equal("delivery.no_debt", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(debtUrl, null)));
        await using (var db = f.OpenDb())
        {
            Assert.Equal("Completed", await db.DeliveryTranches.Where(t => t.OrderId == orderId).Select(t => t.Status).SingleAsync());
            Assert.False(await db.PaymentInstructions.AnyAsync(p => p.OrderId == orderId && p.InstructionType == "Refund"));
        }

        // Bảng nháp đã cũ nên phải tính lại. Doanh thu = 405.000 đ cọc + 1.035.000 đ tiền hàng; phụ phí 50.000 đ trả người nuôi.
        var publish = $"/api/admin/settlements/{id}/propose";
        Assert.Equal("settlement.revenue_changed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, publish, new { feedbackDays = 7 })));
        var recalculated = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        Assert.Equal(1_440_000, recalculated.GetProperty("actualRevenue").GetInt64());
        Assert.Equal(50_000, recalculated.GetProperty("breakdown").GetProperty("collectedDeliveryFees").GetInt64());
        var sources = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/settlements/{id}/sources"))).GetProperty("revenue").EnumerateArray().ToList();
        Assert.Equal(1_440_000, sources.Sum(r => r.GetProperty("amount").GetInt64()));
        Assert.Equal(1_035_000, Assert.Single(sources, r => r.GetProperty("debtCollected").GetBoolean()).GetProperty("amount").GetInt64());
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, publish, new { feedbackDays = 7 }));
        await Br15Fixture.Body(await admin.PostAsync($"/api/dev/settlements/{id}/end-feedback-window", null));
        // Duyệt được nghĩa là số dư tài khoản Lô khớp tổng cần chi tới từng đồng.
        Assert.Equal("Approved", (await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null))).GetProperty("status").GetString());
    }

    /// <summary>
    /// Lô lỗ gần hết vốn. Người nợ góp 99% thì tiền chia đủ trả cả 1.085.000 đ; góp 50% thì trừ hết tiền chia, phần thiếu vẫn là nợ.
    /// </summary>
    [Theory]
    [InlineData(99, true)]
    [InlineData(50, false)]
    public async Task Unpaid_debt_of_an_investor_is_taken_from_their_payout(int capitalPct, bool coversAll)
    {
        var (s, no, _, _) = await OverdueDebtAsync(capitalPct);
        var investorId = s.Customer.UserId;
        using var admin = f.Admin();
        var calculate = $"/api/admin/batches/{s.Batch.Code}/settlements";
        var draft = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        var id = draft.GetProperty("settlementId").GetInt64();
        JsonElement Line(JsonElement e) => e.GetProperty("lines").EnumerateArray().Single(l => l.GetProperty("investorId").GetInt64() == investorId);
        var offset = Line(draft).GetProperty("debtOffset").GetInt64();
        var net = Line(draft).GetProperty("netPayout").GetInt64();
        Assert.Equal(net, Line(draft).GetProperty("capitalReturn").GetInt64() + Line(draft).GetProperty("profitShare").GetInt64() - offset);
        Assert.True(Line(draft).GetProperty("profitShare").GetInt64() < 0);
        if (coversAll) { Assert.Equal(1_085_000, offset); Assert.True(net > 0); }
        else { Assert.InRange(offset, 1, 1_084_999); Assert.Equal(0, net); }
        // Tiền hàng được bù trước, phụ phí giao xa 50.000 đ bù sau; phần tiền hàng là doanh thu Lô.
        var goods = Math.Min(offset, 1_035_000);
        Assert.Equal(405_000 + goods, draft.GetProperty("actualRevenue").GetInt64());
        Assert.Equal(405_000 + goods, draft.GetProperty("breakdown").GetProperty("preOrderRevenue").GetInt64());
        Assert.Equal(offset - goods, draft.GetProperty("breakdown").GetProperty("collectedDeliveryFees").GetInt64());
        async Task SourcesAsync()
        {
            var rows = (await Br15Fixture.Body(await admin.GetAsync($"/api/admin/settlements/{id}/sources"))).GetProperty("revenue").EnumerateArray().ToList();
            Assert.Equal(405_000 + goods, rows.Sum(r => r.GetProperty("amount").GetInt64()));
            Assert.Equal(goods, Assert.Single(rows, r => r.GetProperty("debtOffset").GetBoolean()).GetProperty("amount").GetInt64());
        }
        await SourcesAsync();
        // Bảng nháp chưa công bố thì người mua chưa thấy số trừ, vẫn trả được.
        Assert.Null(Value((await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"))).GetProperty("acceptance"), "debtOffset"));

        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{id}/propose", new { feedbackDays = 7 }));
        var trip = (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"))).GetProperty("acceptance");
        Assert.Equal(offset, Value(trip, "debtOffset")!.Value.GetInt64());
        await Br15Fixture.Body(await admin.PostAsync($"/api/dev/settlements/{id}/end-feedback-window", null));
        // Duyệt được nghĩa là số dư tài khoản Lô khớp tổng cần chi tới từng đồng.
        var approved = await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null));
        Assert.Equal("Approved", approved.GetProperty("status").GetString());
        Assert.Equal(405_000 + goods, approved.GetProperty("breakdown").GetProperty("preOrderRevenue").GetInt64());
        Assert.Equal(offset - goods, approved.GetProperty("breakdown").GetProperty("collectedDeliveryFees").GetInt64());
        await SourcesAsync();

        trip = (await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"))).GetProperty("acceptance");
        Assert.Equal(offset, Value(trip, "debtOffset")!.Value.GetInt64());
        Assert.Equal(1_085_000 - offset, trip.GetProperty("balanceDue").GetInt64());
        Assert.Equal(coversAll, Value(trip, "balancePaidAt") is not null);
        var left = Value(await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/preorders/{s.OrderNo}")), "unpaidDebt");
        Assert.Equal(coversAll ? null : 1_085_000 - offset, left?.GetInt64());
        // Bị trừ hết thì không có lệnh chi nào cho người đó.
        Assert.Equal(coversAll, Value(Line(approved), "payoutStatus") is not null);
    }

    [Fact]
    public async Task Debt_paid_after_the_draft_forces_a_recalculation_without_the_deduction()
    {
        var (s, no, _, _) = await OverdueDebtAsync(99);
        var reference = (await Br15Fixture.Body(await s.Buyer.PostAsync($"/api/shipments/{no}/debt-payment", null))).GetProperty("balance").GetProperty("referenceCode").GetString()!;
        using var admin = f.Admin();
        var calculate = $"/api/admin/batches/{s.Batch.Code}/settlements";
        var draft = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        Assert.Equal(1_440_000, draft.GetProperty("actualRevenue").GetInt64());
        await Br15Scenario.PayAsync(f, reference);
        // Doanh thu trước và sau khi trả bằng nhau, nhưng bảng cũ vẫn đang trừ nên phải tính lại.
        var publish = $"/api/admin/settlements/{draft.GetProperty("settlementId").GetInt64()}/propose";
        Assert.Equal("settlement.revenue_changed", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, publish, new { feedbackDays = 7 })));
        var again = await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        Assert.Equal(1_440_000, again.GetProperty("actualRevenue").GetInt64());
        Assert.All(again.GetProperty("lines").EnumerateArray(), l => Assert.Equal(0, l.GetProperty("debtOffset").GetInt64()));
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, publish, new { feedbackDays = 7 }));
    }

    [Fact]
    public async Task Publishing_the_settlement_stops_debt_payments_and_later_money_is_refunded()
    {
        var (s, no, orderId, _) = await OverdueDebtAsync();
        var debtUrl = $"/api/shipments/{no}/debt-payment";
        var reference = (await Br15Fixture.Body(await s.Buyer.PostAsync(debtUrl, null))).GetProperty("balance").GetProperty("referenceCode").GetString()!;
        using var admin = f.Admin();
        var calculate = $"/api/admin/batches/{s.Batch.Code}/settlements";
        var id = (await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }))).GetProperty("settlementId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{id}/propose", new { feedbackDays = 7 }));

        var closed = await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"));
        Assert.False(Value(closed.GetProperty("acceptance"), "debtPayable")!.Value.GetBoolean());
        Assert.Equal("Cancelled", closed.GetProperty("balance").GetProperty("status").GetString());
        Assert.Equal("delivery.debt_closed", await Br15Fixture.ErrorCode(await s.Buyer.PostAsync(debtUrl, null)));
        var debts = (await Br15Fixture.Body(await s.Farmer.GetAsync($"/api/batches/{s.Batch.Code}/settlement-readiness"))).GetProperty("unpaidDebts");
        Assert.False(debts.GetProperty("payable").GetBoolean());

        await Br15Scenario.PayAsync(f, reference);
        await using (var db = f.OpenDb())
        {
            Assert.Null(await db.DeliveryAcceptances.Where(a => a.OrderId == orderId).Select(a => a.BalancePaidAt).SingleAsync());
            Assert.Equal(1_085_000m, await db.PaymentInstructions.Where(p => p.OrderId == orderId && p.InstructionType == "Refund").Select(p => p.Amount).SingleAsync());
        }

        // Tính lại thì bảng về nháp, khách lại trả được.
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, calculate, new { }));
        Assert.True(Value((await Br15Fixture.Body(await s.Buyer.GetAsync($"/api/shipments/{no}"))).GetProperty("acceptance"), "debtPayable")!.Value.GetBoolean());
    }
}
