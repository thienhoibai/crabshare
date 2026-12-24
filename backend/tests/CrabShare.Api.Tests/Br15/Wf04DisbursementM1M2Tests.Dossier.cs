using CrabShare.Api.Features.Payments;
using CrabShare.Api.Features.Settlement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Quyết định 1A và 2A: hồ sơ mốc giữa vụ chốt theo lần gửi; quyết toán chờ mốc này xử lý xong (M03–M12).</summary>
public sealed partial class Wf04DisbursementM1M2Tests
{
    private async Task<long> RequestM2Async(BatchCtx ctx, object? body = null)
    {
        using var client = ctx.Farmer.Client(f);
        var response = body is null
            ? await client.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)
            : await Br15Fixture.PostJson(client, $"/api/batches/{ctx.Code}/tranches/2/request", body);
        return (await Br15Fixture.Body(response)).GetProperty("trancheId").GetInt64();
    }

    private async Task<HttpResponseMessage> ReleaseAsync(long trancheId)
    {
        using var admin = f.Admin();
        return await admin.PostAsync($"/api/admin/tranches/{trancheId}/release", null);
    }

    /// <summary>Ảnh ô vuông ngẫu nhiên: ảnh sọc của <c>UniqueJpeg</c> dễ bị coi là giống nhau khi cả lớp đã gửi nhiều ảnh, và ảnh bị cờ thì không được tính.</summary>
    private static byte[] UnlikeAnyOtherJpeg()
    {
        var random = new Random(Interlocked.Increment(ref _imgSeq) * 7919);
        using var bitmap = new SkiaSharp.SKBitmap(64, 48);
        using (var canvas = new SkiaSharp.SKCanvas(bitmap))
        {
            using var paint = new SkiaSharp.SKPaint();
            for (var x = 0; x < 64; x += 8)
                for (var y = 0; y < 48; y += 8)
                {
                    var shade = (byte)random.Next(256);
                    paint.Color = new SkiaSharp.SKColor(shade, shade, shade);
                    canvas.DrawRect(x, y, 8, 8, paint);
                }
        }
        using var image = SkiaSharp.SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    /// <summary>Mọi con cua đã bán và rời hộp.</summary>
    private async Task SellEveryCrabAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        await db.BoxAssignments.Where(a => a.BatchId == ctx.BatchId && a.LeftAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, now).SetProperty(a => a.LeaveReason, "Harvested"));
        await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId).ExecuteUpdateAsync(u => u.SetProperty(c => c.InventoryStatus, "Sold"));
    }

    private async Task SetBatchStatusAsync(BatchCtx ctx, string status)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        await db.Batches.Where(b => b.BatchId == ctx.BatchId).ExecuteUpdateAsync(u => u
            .SetProperty(b => b.Status, status).SetProperty(b => b.AwaitingSettlementAt, status == "AwaitingSettlement" ? now : (DateTimeOffset?)null));
    }

    private async Task<string> BatchStatusAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        return await db.Batches.Where(b => b.BatchId == ctx.BatchId).Select(b => b.Status).SingleAsync();
    }

    private async Task<bool?> MidCycleConditionAsync(BatchCtx ctx)
    {
        using var admin = f.Admin();
        var readiness = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{ctx.Code}/settlement-readiness"));
        return readiness.GetProperty("conditions").EnumerateArray()
            .Where(c => c.GetProperty("code").GetString() == "midcycle_settled")
            .Select(c => (bool?)c.GetProperty("met").GetBoolean()).SingleOrDefault();
    }

    private async Task AdvanceReadinessAsync()
    {
        await using var scope = f.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SettlementReadinessService>().AdvanceAsync(CancellationToken.None);
    }

    private async Task<HttpResponseMessage> CalculateSettlementAsync(BatchCtx ctx)
    {
        using var admin = f.Admin();
        return await Br15Fixture.PostJson(admin, $"/api/admin/batches/{ctx.Code}/settlements", new { });
    }

    /// <summary>Cua đã kết luận thất thoát ở buổi QC thu hoạch không còn là cua sống trong hồ sơ mốc.</summary>
    [Fact]
    public async Task ACrabWrittenOffAsLostIsNotCountedAliveInTheDossier()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        int total;
        await using (var db = f.OpenDb())
        {
            total = await db.CrabUnits.CountAsync(c => c.BatchId == ctx.BatchId);
            var lost = await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId).OrderBy(c => c.CrabCode).FirstAsync();
            lost.InventoryStatus = "Lost";
            await db.BoxAssignments.Where(a => a.CrabUnitId == lost.CrabUnitId && a.LeftAt == null)
                .ExecuteUpdateAsync(u => u.SetProperty(a => a.LeftAt, f.Clock.GetUtcNow()).SetProperty(a => a.LeaveReason, "Lost"));
            await db.SaveChangesAsync();
        }

        var trancheId = await RequestM2Async(ctx);

        await using var check = f.OpenDb();
        var dossier = await check.TrancheDossiers.AsNoTracking().SingleAsync(d => d.PaymentRecordId == trancheId);
        Assert.Equal(total - 1, MidCycleSnapshot.Parse(dossier.SnapshotJson).AliveCrabs);
    }

    [Fact]
    public async Task M05_LateApprovalReadsTheSubmittedDossier_NoNewLogsOrPhotosNeeded()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await using (var db = f.OpenDb())
        {
            // Nợ vựa quá hạn lúc duyệt vẫn chặn M2 (GN08); ở đây chỉ xét nhật ký và ảnh.
            var due = TodayVn().AddDays(60);
            await db.SupplierPayables.Where(p => p.BatchId == ctx.BatchId).ExecuteUpdateAsync(u => u.SetProperty(p => p.EffectiveDueDate, due));
        }
        var trancheId = await RequestM2Async(ctx);

        // 18 ngày sau: không còn nhật ký, ảnh lúc gửi đã quá 7 ngày, cua đã rời hộp để bán.
        f.Clock.Advance(TimeSpan.FromDays(18));
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "Selling");

        await Br15Fixture.Body(await ReleaseAsync(trancheId));
    }

    [Fact]
    public async Task M06_ASubmittedPhotoRejectedLaterBlocksApprovalUntilAReplacementOfThatPhoto()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        f.Clock.Advance(TimeSpan.FromDays(9));
        var slot = await SlotIdAsync(ctx, "0001");
        long submitted;
        await using (var db = f.OpenDb())
        {
            submitted = await db.Evidences.Where(e => e.BatchId == ctx.BatchId && e.SlotId == slot && e.EvidenceKind == "CaptureResponse")
                .Select(e => e.EvidenceRecordId).SingleAsync();
            await db.Evidences.Where(e => e.EvidenceRecordId == submitted).ExecuteUpdateAsync(u => u.SetProperty(e => e.ReviewStatus, "Rejected"));
        }

        var blocked = await ReleaseAsync(trancheId);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(blocked));
        Assert.Contains("0001", await blocked.Content.ReadAsStringAsync());

        // Ảnh chụp muộn không gắn với ảnh bị bác thì không thay được ảnh của kỳ gốc.
        (await UploadBoxPhotoAsync(ctx, "0001", UniqueJpeg())).EnsureSuccessStatusCode();
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await ReleaseAsync(trancheId)));

        var replacement = await Br15Fixture.Body(await UploadBoxPhotoAsync(ctx, "0001", UnlikeAnyOtherJpeg(), replaces: submitted));
        Assert.Equal("Accepted", replacement.GetProperty("reviewStatus").GetString());
        await Br15Fixture.Body(await ReleaseAsync(trancheId));
    }

    [Fact]
    public async Task M07_ResubmittingAfterAnExplanationRequestKeepsTheOriginalWindow()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{trancheId}/need-explanation", new { reason = "Giải thích lượng thức ăn" }));
        f.Clock.Advance(TimeSpan.FromDays(2));

        await RequestM2Async(ctx, new { explanationNote = "Cua ăn ít do đổi nước" });

        await using var db = f.OpenDb();
        var versions = await db.TrancheDossiers.AsNoTracking().Where(d => d.PaymentRecordId == trancheId).OrderBy(d => d.VersionNo).ToListAsync();
        Assert.Equal([1, 2], versions.Select(d => d.VersionNo));
        Assert.Equal(versions[0].FirstSubmittedAt, versions[1].FirstSubmittedAt);
        Assert.Equal(versions[0].SubmittedAt, versions[1].FirstSubmittedAt);
        Assert.True(versions[1].SubmittedAt > versions[0].SubmittedAt);
    }

    [Fact]
    public async Task M05_ARequestSentBeforeTheDossierExistedIsRebuiltFromItsOriginalRequestTime()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        var requestedAt = f.Clock.GetUtcNow();
        await using (var db = f.OpenDb())
            await db.TrancheDossiers.Where(d => d.PaymentRecordId == trancheId).ExecuteDeleteAsync();
        f.Clock.Advance(TimeSpan.FromDays(10));

        await Br15Fixture.Body(await ReleaseAsync(trancheId));

        await using var check = f.OpenDb();
        var rebuilt = await check.TrancheDossiers.AsNoTracking().SingleAsync(d => d.PaymentRecordId == trancheId);
        Assert.Equal("Reconstructed", rebuilt.Source);
        Assert.InRange(rebuilt.FirstSubmittedAt, requestedAt.AddSeconds(-1), requestedAt.AddSeconds(1));
    }

    [Fact]
    public async Task M12_FirstSubmissionAfterEveryCrabLeftItsBoxGoesToAdminReconciliation()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "Selling");

        var m2 = await M2Async(ctx);

        Assert.False(m2.GetProperty("canRequest").GetBoolean());
        Assert.Equal("tranche.dossier_reconciliation", m2.GetProperty("blockerCode").GetString());
        Assert.Equal("Admin", m2.GetProperty("blockerOwner").GetString());
    }

    [Fact]
    public async Task M04_APhotoStampedAfterTheSubmissionMomentDoesNotCount()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await RemoveMidCyclePhotoAsync(ctx, "0001");
        await CreatePhotoAsync(ctx.BatchId, "0001", ctx.Farmer.OperatorId, "CaptureResponse", f.Clock.GetUtcNow().AddHours(1));

        await AssertM2BlockedAsync(ctx, "tranche.missing_box_photos", "0001");
    }

    [Fact]
    public async Task M03_AMissingJournalDayIsNamed()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        DateOnly gap;
        await using (var db = f.OpenDb())
        {
            var first = await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId).MinAsync(l => l.LogDate);
            gap = first.AddDays(2);
            await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId && l.LogDate == gap).ExecuteDeleteAsync();
        }

        await AssertM2BlockedAsync(ctx, "tranche.missing_logs", $"{gap:dd/MM}");
    }

    [Fact]
    public async Task M08_SellingGoesOnButSettlementWaitsForTheMidCyclePayout()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "Selling");

        await AdvanceReadinessAsync();
        Assert.Equal("Selling", await BatchStatusAsync(ctx));
        Assert.False(await MidCycleConditionAsync(ctx));

        await SetBatchStatusAsync(ctx, "AwaitingSettlement");
        Assert.Equal("settlement.midcycle_unresolved", await Br15Fixture.ErrorCode(await CalculateSettlementAsync(ctx)));
    }

    [Fact]
    public async Task M10_AReleasedButUnconfirmedMidCyclePayoutStillBlocksSettlement()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        var released = await Br15Fixture.Body(await ReleaseAsync(trancheId));
        var instructionId = released.GetProperty("instructionId").GetInt64();
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "AwaitingSettlement");

        foreach (var status in new[] { "Created", "Sent", "Failed" })
        {
            await SetInstructionStatusAsync(instructionId, status);
            Assert.Equal("settlement.midcycle_unresolved", await Br15Fixture.ErrorCode(await CalculateSettlementAsync(ctx)));
        }

        await SetInstructionStatusAsync(instructionId, "Succeeded", writeOutTxn: true);
        Assert.True(await MidCycleConditionAsync(ctx));
        (await CalculateSettlementAsync(ctx)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task M12_ARequestLeftBehindInAwaitingSettlementCanStillBeDecided()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var trancheId = await RequestM2Async(ctx);
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "AwaitingSettlement");

        await Br15Fixture.Body(await ReleaseAsync(trancheId));
    }
}
