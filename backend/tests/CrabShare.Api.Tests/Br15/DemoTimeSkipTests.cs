using System.Text.Json;
using CrabShare.Api.Common.Auth;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Nút demo "Có mặt ngay": kiểm phẩm điểm danh trước ca và trại lập được phiếu nhận ngay.</summary>
[Trait("Category", "Database")]
public sealed class DemoTimeSkipTests(SingleSupplierV2Fixture f) : IClassFixture<SingleSupplierV2Fixture>
{
    [Fact]
    public async Task Demo_check_in_opens_intake_before_the_slot_while_the_normal_check_in_still_waits()
    {
        await f.CreateUserAsync("QC Demo", Roles.QcInspector);
        f.Clock.SetUtcNow(new DateTimeOffset(2026, 12, 14, 14, 0, 0, TimeSpan.Zero));
        var (farmer, code, _, _, tv) = await SingleSupplierV2ScheduleTests.OpenV2BatchNoQcAsync(f);
        using var client = farmer.Client(f);
        var po = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/batches/{code}/procurement-orders/confirm", new
        {
            termsVersion = tv, scheduledSlotCode = "S10_12", idempotencyKey = $"demo-{Guid.NewGuid():N}",
        }));
        var poNo = po.GetProperty("poNo").GetString()!;
        long assignId, qcId;
        await using (var db = f.OpenDb())
        {
            var poId = await db.ProcurementOrders.Where(p => p.PoNo == poNo).Select(p => p.SupplyRecordId).SingleAsync();
            var a = await db.QcAssignments.AsNoTracking().SingleAsync(x => x.TargetType == "ProcurementOrder" && x.TargetId == poId && x.Status == "Assigned");
            (assignId, qcId) = (a.QcRecordId, a.QcUserId);
        }
        using var qc = f.Client(qcId, Roles.QcInspector);
        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/respond", new { decision = "Accept", scheduleVersion = po.GetProperty("scheduleVersion").GetInt32() }));

        Assert.Equal("sourcing.checkin_too_early", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(qc, $"/api/qc/assignments/{assignId}/check-in", new { })));
        var receipt = new { originRegion = "Cà Mau", harvestedOn = new DateOnly(2026, 12, 14), declaredCount = 40 };
        Assert.Equal("sourcing.receipt_before_schedule", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", receipt)));

        await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/dev/qc/assignments/{assignId}/check-in-now", new { }));
        var opened = await Br15Fixture.Body(await Br15Fixture.PostJson(client, $"/api/procurement-orders/{poNo}/receipts", receipt));
        Assert.Equal(JsonValueKind.String, opened.GetProperty("receiptNo").ValueKind);
    }
}
