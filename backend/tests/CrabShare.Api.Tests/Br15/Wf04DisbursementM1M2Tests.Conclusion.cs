using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Features.Payments;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CrabShare.Api.Tests.Br15;

/// <summary>Mốc giữa vụ bị vướng thì Admin kết luận: đủ căn cứ trở về đường duyệt chi chuẩn, không đạt thì dừng hẳn. Không có nhánh tự duyệt.</summary>
public sealed partial class Wf04DisbursementM1M2Tests
{
    private const string Grounds = "Đã đối chiếu ảnh gốc trong máy với biên bản thăm trại";

    private async Task<HttpResponseMessage> ConcludeAsync(long trancheId, bool accepted, byte[]? file = null, string reason = Grounds)
    {
        using var admin = f.Admin();
        using var form = new MultipartFormDataContent
        {
            { new StringContent(accepted ? "true" : "false"), "Accepted" },
            { new StringContent(reason), "Reason" },
        };
        if (file is not null)
        {
            var part = new ByteArrayContent(file);
            part.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
            form.Add(part, "File", "chung-cu.jpg");
        }
        return await admin.PostAsync($"/api/admin/tranches/{trancheId}/conclude", form);
    }

    private async Task DecideM2Async(long trancheId, string action, string reason)
    {
        using var admin = f.Admin();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{trancheId}/{action}", new { reason }));
    }

    /// <summary>Dòng mốc 2 của Lô ở màn Duyệt giải ngân; <paramref name="status"/> trống là hàng đợi mặc định.</summary>
    private async Task<JsonElement?> AdminM2Async(BatchCtx ctx, string? status = null)
    {
        using var admin = f.Admin();
        var page = await Br15Fixture.Body(await admin.GetAsync($"/api/admin/tranches?q={ctx.Code}&status={status}"));
        return page.GetProperty("items").EnumerateArray().Where(t => t.GetProperty("trancheNo").GetInt32() == 2).Select(t => (JsonElement?)t.Clone()).SingleOrDefault();
    }

    private async Task<DisbursementTranche> MilestoneAsync(BatchCtx ctx, int no = 2)
    {
        await using var db = f.OpenDb();
        return await db.DisbursementTranches.AsNoTracking().SingleAsync(t => t.BatchId == ctx.BatchId && t.TrancheNo == no);
    }

    private async Task<TrancheDossier> LastDossierAsync(long trancheId)
    {
        await using var db = f.OpenDb();
        return await db.TrancheDossiers.AsNoTracking().Where(d => d.PaymentRecordId == trancheId).OrderByDescending(d => d.VersionNo).FirstAsync();
    }

    private async Task<long> DossierPhotoAsync(long trancheId, string slot)
        => MidCycleSnapshot.Parse((await LastDossierAsync(trancheId)).SnapshotJson).Boxes.Single(b => b.SlotCode == slot).Photos[0].Id;

    /// <summary>Dời hạn trả vựa để ca chạy qua nhiều ngày không vướng công nợ quá hạn.</summary>
    private async Task DeferPayablesAsync(BatchCtx ctx, int days = 90)
    {
        await using var db = f.OpenDb();
        var due = TodayVn().AddDays(days);
        await db.SupplierPayables.Where(p => p.BatchId == ctx.BatchId).ExecuteUpdateAsync(u => u.SetProperty(p => p.EffectiveDueDate, due));
    }

    /// <summary>Người thẩm định bác một ảnh hệ thống xếp "Theo dõi": ảnh chụp trước lúc gửi nhiều giờ thì chưa được nhận hẳn.</summary>
    private async Task RejectPhotoAsync(long evidenceId)
    {
        await using (var db = f.OpenDb())
            await db.Evidences.Where(e => e.EvidenceRecordId == evidenceId).ExecuteUpdateAsync(u => u.SetProperty(e => e.ReviewStatus, "Watch"));
        await ReviewAsync(evidenceId, "Fail");
    }

    private async Task PaySupplierAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        var now = f.Clock.GetUtcNow();
        foreach (var p in await db.SupplierPayables.Where(p => p.BatchId == ctx.BatchId).ToListAsync())
            db.SupplierPayments.Add(new SupplierPayment
            {
                PaymentNo = $"TT{Guid.NewGuid():N}"[..20], ParentSupplyRecordId = p.SupplyRecordId, BatchId = ctx.BatchId, SupplierPartyId = p.SupplierPartyId, AmountVnd = p.PrincipalAmountVnd,
                PaidAt = now, PaymentReference = $"REF{Guid.NewGuid():N}"[..20], IdempotencyKey = $"{Guid.NewGuid():N}", ReviewStatus = "Verified", SubmittedBy = ctx.Farmer.UserId,
                ReviewedBy = f.AdminId, ReviewedAt = now,
            });
        await db.SaveChangesAsync();
    }

    /// <summary>Mọi cua đã bán và rời hộp, Lô đang bán: ảnh hộp chụp từ lúc này là ảnh hộp trống.</summary>
    private async Task SellOutAsync(BatchCtx ctx)
    {
        f.Clock.Advance(TimeSpan.FromDays(1));
        await SellEveryCrabAsync(ctx);
        await SetBatchStatusAsync(ctx, "Selling");
    }

    /// <summary>Người kiểm loại từng con qua API cho tới khi Lô không còn con nào đạt.</summary>
    private async Task RejectEveryCrabAsync(BatchCtx ctx)
    {
        using var qc = await Br15Scenario.WeigherAsync(f, ctx.Code);
        List<string> crabs;
        await using (var db = f.OpenDb())
            crabs = await db.CrabUnits.Where(c => c.BatchId == ctx.BatchId && c.InventoryStatus == "Holding").OrderBy(c => c.CrabUnitId).Select(c => c.CrabCode).ToListAsync();
        foreach (var crab in crabs)
        {
            var no = (await Br15Fixture.Body(await Br15Fixture.PostJson(qc, "/api/measurement-sessions", new { crabCode = crab, procedure = "Manual" }))).GetProperty("sessionNo").GetString();
            var measured = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/measurement-sessions/{no}/values", new { weightG = 410m, carapaceLengthCm = 8.3m }));
            using var form = new MultipartFormDataContent
            {
                { new StringContent("Alive"), "LiveStatus" }, { new StringContent("Fail"), "FoodSafety" }, { new StringContent("Có dấu hiệu nhiễm bệnh"), "Reason" },
            };
            var photo = new ByteArrayContent(UnlikeAnyOtherJpeg());
            photo.Headers.ContentType = MediaTypeHeaderValue.Parse("image/jpeg");
            form.Add(photo, "Photo", "loai.jpg");
            await Br15Fixture.Body(await qc.PostAsync($"/api/grade-decisions/{measured.GetProperty("decision").GetProperty("decisionNo").GetString()}/reject", form));
        }
        Assert.Equal("ClosingNoStock", await BatchStatusAsync(ctx));
    }

    private async Task<PayoutWebhookResult> BankSaysAsync(long instructionId, string status, string? txnId = null)
    {
        PaymentInstruction instruction;
        string account;
        await using (var db = f.OpenDb())
        {
            instruction = await db.PaymentInstructions.AsNoTracking().SingleAsync(i => i.PaymentRecordId == instructionId);
            account = await db.BatchAccounts.Where(a => a.BatchRecordId == instruction.BatchAccountId).Select(a => a.ProviderAccountNo).SingleAsync();
        }
        await using var scope = f.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PayoutSendService>().ConfirmFromBankAsync(new PayoutResultNotification(
            txnId ?? $"BANK-{Guid.NewGuid():N}", $"CHI{instructionId:D8}", account, (long)instruction.Amount, status, null, f.Clock.GetUtcNow(), null), CancellationToken.None);
    }

    private async Task<string> InstructionStatusAsync(long instructionId)
    {
        await using var db = f.OpenDb();
        return await db.PaymentInstructions.Where(i => i.PaymentRecordId == instructionId).Select(i => i.Status).SingleAsync();
    }

    private async Task<string?> MidCycleReasonAsync(BatchCtx ctx)
    {
        using var admin = f.Admin();
        var readiness = await Br15Fixture.Body(await admin.GetAsync($"/api/batches/{ctx.Code}/settlement-readiness"));
        var condition = readiness.GetProperty("conditions").EnumerateArray().Single(c => c.GetProperty("code").GetString() == "midcycle_settled");
        return condition.GetProperty("met").GetBoolean() ? null : condition.GetProperty("description").GetString();
    }

    /// <summary>Tính, công bố, hết hạn góp ý rồi duyệt: đi trọn để chắc tổng cần chi khớp số dư tài khoản Lô.</summary>
    private async Task<JsonElement> SettleAsync(BatchCtx ctx)
    {
        using var admin = f.Admin();
        var table = await Br15Fixture.Body(await CalculateSettlementAsync(ctx));
        var id = table.GetProperty("settlementId").GetInt64();
        await Br15Fixture.Body(await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{id}/propose", new { feedbackDays = 7 }));
        f.Clock.Advance(TimeSpan.FromDays(8));
        return await Br15Fixture.Body(await admin.PostAsync($"/api/admin/settlements/{id}/approve", null));
    }

    private static long Undisbursed(JsonElement settlement) => settlement.GetProperty("breakdown").GetProperty("undisbursedCost").GetInt64();

    private async Task<long> PaidToFarmerAtSettlementAsync(BatchCtx ctx)
    {
        await using var db = f.OpenDb();
        return (long)(await db.PaymentInstructions.Where(i => i.BatchAccount.BatchId == ctx.BatchId && i.InstructionType == "Payout" && i.SettlementLineId == null)
            .SumAsync(i => (decimal?)i.Amount) ?? 0);
    }

    // ==================== KẾT LUẬN ====================

    [Fact]
    public async Task Conclude_AStoppedPayoutWithEnoughGroundsReturnsToTheNormalApproval()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var id = await RequestM2Async(ctx);
        var submitted = await LastDossierAsync(id);
        var requestedAt = (await MilestoneAsync(ctx)).RequestedAt;
        f.Clock.Advance(TimeSpan.FromHours(5));
        await DecideM2Async(id, "block", "Nghi ảnh dựng lại, cần đối chiếu");
        Assert.Equal("tranche.not_requested", await Br15Fixture.ErrorCode(await ReleaseAsync(id)));
        Assert.Equal(JsonValueKind.Object, (await AdminM2Async(ctx, "Blocked"))!.Value.GetProperty("conclusion").ValueKind);
        f.Clock.Advance(TimeSpan.FromHours(5));

        var row = await Br15Fixture.Body(await ConcludeAsync(id, accepted: true));

        // Kết luận chỉ đưa về hàng chờ duyệt, chưa lập lệnh chi; giờ gửi và hồ sơ gốc giữ nguyên.
        Assert.Equal("Requested", row.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("instructionId").ValueKind);
        var tranche = await MilestoneAsync(ctx);
        Assert.Equal(requestedAt, tranche.RequestedAt);
        var kept = await LastDossierAsync(id);
        Assert.Equal(submitted.FirstSubmittedAt, kept.FirstSubmittedAt);
        Assert.Equal(MidCycleSnapshot.Parse(submitted.SnapshotJson).Boxes.Select(b => b.Photos[0].Id), MidCycleSnapshot.Parse(kept.SnapshotJson).Boxes.Select(b => b.Photos[0].Id));

        await Br15Fixture.Body(await ReleaseAsync(id));
    }

    [Fact]
    public async Task Conclude_StoppedForGoodCannotBeReopenedAndSettlementGivesTheMoneyBackToTheLot()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var id = await RequestM2Async(ctx);
        await DecideM2Async(id, "block", "Ảnh hộp dựng lại, nghi khai khống");
        await SellOutAsync(ctx);
        Assert.Contains("Admin", await MidCycleReasonAsync(ctx));

        var row = await Br15Fixture.Body(await ConcludeAsync(id, accepted: false, reason: "Không chứng minh được phần chi giữa vụ"));

        Assert.Equal("Stopped", row.GetProperty("status").GetString());
        using (var admin = f.Admin())
        {
            Assert.Equal("tranche.not_requested", await Br15Fixture.ErrorCode(await ReleaseAsync(id)));
            foreach (var action in new[] { "need-explanation", "block" })
                Assert.Equal("tranche.invalid_transition", await Br15Fixture.ErrorCode(await Br15Fixture.PostJson(admin, $"/api/admin/tranches/{id}/{action}", new { reason = "Thử mở lại mốc" })));
        }
        Assert.Equal("tranche.not_concludable", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg())));
        using (var farmer = ctx.Farmer.Client(f))
            Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await farmer.PostAsync($"/api/batches/{ctx.Code}/tranches/2/request", null)));

        Assert.Null(await MidCycleReasonAsync(ctx));
        await SetBatchStatusAsync(ctx, "AwaitingSettlement");
        var settlement = await SettleAsync(ctx);
        var m1 = (long)(await MilestoneAsync(ctx, 1)).PlannedAmount;
        var capital = m1 + (long)(await MilestoneAsync(ctx)).PlannedAmount;
        Assert.Equal((m1, 0L, capital - m1), (settlement.GetProperty("lockedStandardCost").GetInt64(), Undisbursed(settlement), settlement.GetProperty("totalNetPayout").GetInt64()));
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    [Fact]
    public async Task Conclude_AnUnansweredExplanationWaitsForItsDeadlineThenGoesToAdmin()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        await DecideM2Async(id, "need-explanation", "Bổ sung ảnh đối chiếu hộp 0001");
        f.Clock.Advance(TimeSpan.FromHours(71));
        Assert.Equal("tranche.not_concludable", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: true)));

        f.Clock.Advance(TimeSpan.FromHours(2));
        using (var farmer = ctx.Farmer.Client(f))
            Assert.Equal("tranche.explanation_expired", await Br15Fixture.ErrorCode(
                await Br15Fixture.PostJson(farmer, $"/api/batches/{ctx.Code}/tranches/2/request", new { explanationNote = "Trả lời muộn" })));
        // Quá hạn thì chờ Admin, hệ thống không tự duyệt và cũng không tự dừng.
        Assert.Equal("NeedsExplanation", (await MilestoneAsync(ctx)).Status);

        Assert.Equal("Requested", (await Br15Fixture.Body(await ConcludeAsync(id, accepted: true))).GetProperty("status").GetString());
        await Br15Fixture.Body(await ReleaseAsync(id));
    }

    [Fact]
    public async Task Conclude_APhotoRejectedAfterTheCrabLeftNeedsProofFromAdmin()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        var photo = await DossierPhotoAsync(id, "0001");
        await SellOutAsync(ctx);
        await RejectPhotoAsync(photo);
        var row = (await AdminM2Async(ctx))!.Value;
        Assert.Contains("0001", Assert.Single(row.GetProperty("conclusion").GetProperty("issues").EnumerateArray()).GetString());

        Assert.Equal("tranche.conclusion_evidence_required", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: true)));
        Assert.Equal("Requested", (await MilestoneAsync(ctx)).Status);
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg()));

        // Kết luận chỉ gỡ đúng ảnh đã xét: ảnh khác bị bác sau đó vẫn chặn duyệt.
        await RejectPhotoAsync(await DossierPhotoAsync(id, "0002"));
        var refused = await ReleaseAsync(id);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(refused));
        Assert.Contains("0002", (await AdminM2Async(ctx))!.Value.GetProperty("conclusion").GetProperty("issues")[0].GetString());
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg()));
        await Br15Fixture.Body(await ReleaseAsync(id));
    }

    /// <summary>Ảnh thay phải chụp khi con cua còn trong hộp; ảnh hộp trống chụp sau khi xuất cua không gỡ được hồ sơ.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReplacementPhotoCountsOnlyWhileTheCrabWasStillInTheBox(bool afterTheCrabLeft)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        var photo = await DossierPhotoAsync(id, "0001");
        await RejectPhotoAsync(photo);
        f.Clock.Advance(TimeSpan.FromHours(3));
        var insideTheBox = f.Clock.GetUtcNow();
        await SellOutAsync(ctx);
        var replacement = await CreatePhotoAsync(ctx.BatchId, "0001", ctx.Farmer.OperatorId, "CaptureResponse", afterTheCrabLeft ? f.Clock.GetUtcNow() : insideTheBox);
        await using (var db = f.OpenDb())
            await db.Evidences.Where(e => e.EvidenceRecordId == replacement).ExecuteUpdateAsync(u => u.SetProperty(e => e.ParentEvidenceId, photo));

        var release = await ReleaseAsync(id);

        if (afterTheCrabLeft) Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(release));
        else await Br15Fixture.Body(release);
    }

    [Fact]
    public async Task Conclude_AMilestoneNeverSubmittedIsJudgedAsOfTheStartOfHarvest()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        DateOnly gap;
        await using (var db = f.OpenDb()) gap = (await db.ProductionLogs.Where(l => l.BatchId == ctx.BatchId).MinAsync(l => l.LogDate)).AddDays(2);
        await RemoveLogsAsync(ctx, gap);
        Assert.Null(await AdminM2Async(ctx));
        await StartHarvestAsync(ctx);
        var harvestAt = f.Clock.GetUtcNow();
        await SellOutAsync(ctx);
        await CreatePhotoAsync(ctx.BatchId, "0001", ctx.Farmer.OperatorId, "CaptureResponse");
        f.Clock.Advance(TimeSpan.FromDays(9));

        // Hộ nuôi không tự gửi được nữa, nên mốc này nằm sẵn trong hàng đợi của Admin kèm đúng chỗ vướng.
        var row = (await AdminM2Async(ctx))!.Value;
        Assert.Equal("Planned", row.GetProperty("status").GetString());
        Assert.Contains($"{gap:dd/MM}", Assert.Single(row.GetProperty("conclusion").GetProperty("issues").EnumerateArray()).GetString());
        var id = row.GetProperty("trancheId").GetInt64();
        Assert.Equal("tranche.conclusion_evidence_required", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: true)));

        await Br15Fixture.Body(await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg()));

        var dossier = await LastDossierAsync(id);
        var snapshot = MidCycleSnapshot.Parse(dossier.SnapshotJson);
        Assert.Equal("Reconstructed", dossier.Source);
        Assert.InRange(harvestAt - dossier.FirstSubmittedAt, TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.Equal(10, snapshot.Boxes.Count);
        Assert.All(snapshot.Boxes.SelectMany(b => b.Photos), p => Assert.True(p.CapturedAt <= dossier.FirstSubmittedAt));
        Assert.Equal(DateOnly.FromDateTime(snapshot.MidAt!.Value.ToOffset(Vn).DateTime).AddDays(-1), snapshot.JournalTo);
        Assert.Equal(f.Clock.GetUtcNow(), (await MilestoneAsync(ctx)).RequestedAt!.Value, TimeSpan.FromSeconds(1));
        await Br15Fixture.Body(await ReleaseAsync(id));
    }

    /// <summary>Kết luận chỉ thay cho nhật ký và ảnh hộp. Công nợ, biên bản thăm giữa vụ (BR-233) và ảnh đang chờ thẩm định vẫn phải đạt như thường.</summary>
    [Theory]
    [InlineData("payable", "công nợ")]
    [InlineData("visit", "biên bản thăm trại")]
    [InlineData("flagged", "gắn cờ")]
    public async Task Conclude_NeverWaivesTheOtherConditions(string missing, string said)
    {
        var ctx = await PrepareM2ReadyBatchAsync(siteVisit: missing != "visit");
        await DeferPayablesAsync(ctx);
        long id;
        if (missing == "visit") id = (await MilestoneAsync(ctx)).PaymentRecordId;
        else
        {
            id = await RequestM2Async(ctx);
            await DecideM2Async(id, "block", "Tạm dừng để đối chiếu");
        }
        if (missing == "payable") await DeferPayablesAsync(ctx, days: -1);
        if (missing == "flagged")
        {
            var other = await CreatePhotoAsync(ctx.BatchId, "0003", ctx.Farmer.OperatorId, "CaptureResponse");
            await using var db = f.OpenDb();
            await db.Evidences.Where(e => e.EvidenceRecordId == other).ExecuteUpdateAsync(u => u.SetProperty(e => e.ReviewStatus, "Flagged"));
        }
        if (missing == "visit") await StartHarvestAsync(ctx);
        var before = (await MilestoneAsync(ctx)).Status;

        var refused = await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg());

        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(refused));
        Assert.Equal(before, (await MilestoneAsync(ctx)).Status);
        var row = (await AdminM2Async(ctx, before))!.Value;
        Assert.Contains(said, row.GetProperty("conclusion").GetProperty("cannotAccept").GetString(), StringComparison.OrdinalIgnoreCase);
        // Dừng hẳn thì luôn kết luận được, để Lô không kẹt.
        Assert.Equal("Stopped", (await Br15Fixture.Body(await ConcludeAsync(id, accepted: false))).GetProperty("status").GetString());
    }

    /// <summary>Lô trả thẳng nhà cung cấp (V117): kết luận không bỏ qua tiền cua chưa trả, và mốc dừng hẳn vẫn ở lại cho Lô khi quyết toán.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Conclude_OnALotThatPaysItsSupplierDirectlyTheSupplierComesFirst(bool accepted)
    {
        ResetClock();
        var ctx = await PrepareM2ReadyBatchAsync(opened: await OpenDirectBatchAsync());
        await StartHarvestAsync(ctx);
        await SellOutAsync(ctx);

        var row = (await AdminM2Async(ctx))!.Value;
        var id = row.GetProperty("trancheId").GetInt64();
        Assert.Contains("cho nhà cung cấp", row.GetProperty("conclusion").GetProperty("cannotAccept").GetString());
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: true, UnlikeAnyOtherJpeg())));

        using var admin = f.Admin();
        var poNo = (await SupplierPayoutAsync(ctx)).GetProperty("poNo").GetString();
        await Br15Fixture.Body(await admin.PostAsync($"/api/admin/supplier-payouts/{poNo}/pay", null));
        await Br15Fixture.Body(await ConcludeAsync(id, accepted, UnlikeAnyOtherJpeg()));
        if (accepted)
        {
            var instruction = (await Br15Fixture.Body(await ReleaseAsync(id))).GetProperty("instructionId").GetInt64();
            await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{instruction}/send", null));
        }

        // Vốn 2.000.000 đ: tiền cua 1.000.000 đ đi thẳng tới nhà cung cấp, hộ nuôi nhận hai đợt vận hành 500.000 đ.
        await SetBatchStatusAsync(ctx, "AwaitingSettlement");
        var settlement = await SettleAsync(ctx);
        var cost = accepted ? 2_000_000L : 1_500_000L;
        Assert.Equal((cost, 0L, 2_000_000L - cost), (settlement.GetProperty("lockedStandardCost").GetInt64(), Undisbursed(settlement), settlement.GetProperty("totalNetPayout").GetInt64()));
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    [Fact]
    public async Task Conclude_IsOnlyForAStuckMidCycleMilestoneAndOnlyOnce()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var m1 = (await MilestoneAsync(ctx, 1)).PaymentRecordId;
        var m2 = (await MilestoneAsync(ctx)).PaymentRecordId;
        async Task<string> Refused(long id) => await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: false));

        Assert.Equal("tranche.not_concludable", await Refused(m1));
        // Lô còn nuôi thì hộ nuôi tự gửi; đã gửi và hồ sơ sạch thì Admin duyệt theo đường chuẩn.
        Assert.Equal("tranche.not_concludable", await Refused(m2));
        await RequestM2Async(ctx);
        Assert.Equal("tranche.not_concludable", await Refused(m2));
        Assert.Equal(JsonValueKind.Null, (await AdminM2Async(ctx))!.Value.GetProperty("conclusion").ValueKind);
        await DecideM2Async(m2, "block", "Tạm dừng để đối chiếu");
        using (var farmer = ctx.Farmer.Client(f))
            Assert.Equal(HttpStatusCode.Forbidden, (await farmer.PostAsync($"/api/admin/tranches/{m2}/conclude", new MultipartFormDataContent { { new StringContent("true"), "Accepted" }, { new StringContent(Grounds), "Reason" } })).StatusCode);

        var answers = await Task.WhenAll(ConcludeAsync(m2, accepted: false), ConcludeAsync(m2, accepted: true));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity], answers.Select(a => a.StatusCode).Order());
        await using var db = f.OpenDb();
        Assert.Equal(1, await db.AuditLogs.CountAsync(a => a.EntityType == "disbursement_tranche" && a.EntityId == m2 && a.ActionType == "conclude"));
    }

    /// <summary>Đã duyệt mà lệnh chưa đi thì ảnh thả dùng ở mốc 1 bị bác: lệnh bị giữ lại, Admin gỡ được mà không sinh lệnh thứ hai.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Conclude_AnApprovedPayoutHeldByARejectedStockingPhotoIsNotADeadEnd(bool accepted)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        var instruction = (await Br15Fixture.Body(await ReleaseAsync(id))).GetProperty("instructionId").GetInt64();
        Assert.Equal("tranche.not_concludable", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: false)));
        long stocking;
        await using (var db = f.OpenDb())
            stocking = await db.BoxAssignments.Where(a => a.BatchId == ctx.BatchId && a.Reason == "Stock" && a.EvidenceId != null).Select(a => a.EvidenceId!.Value).FirstAsync();
        await RejectPhotoAsync(stocking);
        using var admin = f.Admin();
        Task<HttpResponseMessage> SendAsync() => admin.PostAsync($"/api/admin/payment-instructions/{instruction}/send", null);
        Assert.Equal("payment.m1_evidence_rejected", await Br15Fixture.ErrorCode(await SendAsync()));
        Assert.Contains("mốc 1", Assert.Single((await AdminM2Async(ctx, "Released"))!.Value.GetProperty("conclusion").GetProperty("issues").EnumerateArray()).GetString());

        await Br15Fixture.Body(await ConcludeAsync(id, accepted, UnlikeAnyOtherJpeg()));

        Assert.Equal(accepted ? ("Released", "Created") : ("Stopped", "Cancelled"), ((await MilestoneAsync(ctx)).Status, await InstructionStatusAsync(instruction)));
        if (accepted) await Br15Fixture.Body(await SendAsync());
        else Assert.Equal("payment.instruction_already_sent", await Br15Fixture.ErrorCode(await SendAsync()));
        Assert.Equal(accepted ? "Succeeded" : "Cancelled", await InstructionStatusAsync(instruction));
        await using (var db = f.OpenDb())
            Assert.Equal(1, await db.PaymentInstructions.CountAsync(i => i.TrancheId == id));
    }

    [Fact]
    public async Task TheFarmerCanStillExplainWhileThePhotoProblemCannotBeFixed()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        var photo = await DossierPhotoAsync(id, "0001");
        await SellOutAsync(ctx);
        await RejectPhotoAsync(photo);
        await DecideM2Async(id, "need-explanation", "Ảnh hộp 0001 bị bác, giải trình giúp");
        f.Clock.Advance(TimeSpan.FromHours(4));
        var asked = await M2Async(ctx);
        Assert.True(asked.GetProperty("canRequest").GetBoolean());
        Assert.Contains("0001", asked.GetProperty("blockedReason").GetString());
        var proof = await CreatePhotoAsync(ctx.BatchId, "INTAKE", ctx.Farmer.OperatorId, "CaptureResponse");

        await RequestM2Async(ctx, new { explanationNote = "Cua hộp 0001 đã giao ngày hôm trước, gửi kèm ảnh gốc trong máy", explanationEvidenceId = proof });

        // Giải trình không tự gỡ được ảnh bị bác: Admin phải kết luận, và bằng chứng hộ nuôi gửi kèm là căn cứ.
        Assert.Equal("Requested", (await MilestoneAsync(ctx)).Status);
        Assert.Equal("tranche.not_eligible", await Br15Fixture.ErrorCode(await ReleaseAsync(id)));
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: true));
        await Br15Fixture.Body(await ReleaseAsync(id));
    }

    [Fact]
    public async Task TheHistoryShowsWhoDecidedWhyAndTheProof()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        await RejectPhotoAsync(await DossierPhotoAsync(id, "0001"));
        await DecideM2Async(id, "block", "Ảnh hộp 0001 bị bác");
        var proof = UnlikeAnyOtherJpeg();
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: true, proof));

        var steps = (await AdminM2Async(ctx))!.Value.GetProperty("history").EnumerateArray().ToList();
        Assert.Equal(["request", "block", "conclude"], steps.Select(s => s.GetProperty("action").GetString()));
        Assert.Equal([null, "Ảnh hộp 0001 bị bác", Grounds], steps.Select(s => s.GetProperty("reason").GetString()));
        Assert.All(steps, s => Assert.False(string.IsNullOrWhiteSpace(s.GetProperty("byName").GetString())));
        var url = steps[2].GetProperty("fileUrl").GetString()!;
        using (var admin = f.Admin())
        {
            var file = await admin.GetAsync(url);
            Assert.Equal((HttpStatusCode.OK, "image/jpeg"), (file.StatusCode, file.Content.Headers.ContentType?.MediaType));
            Assert.Equal(proof, await file.Content.ReadAsByteArrayAsync());
        }

        // Hộ nuôi đọc được lý do nhưng không thấy tên người duyệt, không mở được tệp chứng cứ nội bộ.
        var seen = (await M2Async(ctx)).GetProperty("history").EnumerateArray().ToList();
        Assert.Equal([null, "Ảnh hộp 0001 bị bác", Grounds], seen.Select(s => s.GetProperty("reason").GetString()));
        Assert.All(seen, s => Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (s.GetProperty("byName").ValueKind, s.GetProperty("fileUrl").ValueKind)));
        using var farmer = ctx.Farmer.Client(f);
        Assert.Equal(HttpStatusCode.Forbidden, (await farmer.GetAsync(url)).StatusCode);
        // Chứng cứ của Admin không thành bằng chứng của Lô, vì bằng chứng đã nhận hiện cho nhà đầu tư.
        await using var db = f.OpenDb();
        Assert.False(await db.Evidences.AnyAsync(e => e.BatchId == ctx.BatchId && e.Sha256 == Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(proof))));
    }

    // ==================== HẾT CUA KHÔNG ĐỒNG NGHĨA MỐC 2 ĐÃ XONG ====================

    [Fact]
    public async Task EveryCrabRejected_ASubmittedMilestoneIsStillJudgedAndPaid()
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        await StartHarvestAsync(ctx);
        await RejectEveryCrabAsync(ctx);
        await PaySupplierAsync(ctx);
        await AdvanceReadinessAsync();
        Assert.Equal("ClosingNoStock", await BatchStatusAsync(ctx));
        Assert.Contains("chờ Admin duyệt", await MidCycleReasonAsync(ctx));

        var instruction = (await Br15Fixture.Body(await ReleaseAsync(id))).GetProperty("instructionId").GetInt64();
        using (var admin = f.Admin()) await Br15Fixture.Body(await admin.PostAsync($"/api/admin/payment-instructions/{instruction}/send", null));

        await AdvanceReadinessAsync();
        Assert.Equal("AwaitingSettlement", await BatchStatusAsync(ctx));
        var settlement = await SettleAsync(ctx);
        Assert.Equal(0, Undisbursed(settlement));
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryCrabRejected_AMilestoneNeverApprovedDoesNotReturnThroughSettlement(bool blocked)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = blocked ? await RequestM2Async(ctx) : (await MilestoneAsync(ctx)).PaymentRecordId;
        if (blocked) await DecideM2Async(id, "block", "Ảnh hộp dựng lại, nghi khai khống");
        await StartHarvestAsync(ctx);
        await RejectEveryCrabAsync(ctx);
        await PaySupplierAsync(ctx);

        await AdvanceReadinessAsync();
        Assert.Equal("ClosingNoStock", await BatchStatusAsync(ctx));
        Assert.NotNull(await MidCycleReasonAsync(ctx));
        Assert.Equal(id, (await AdminM2Async(ctx))!.Value.GetProperty("trancheId").GetInt64());

        await Br15Fixture.Body(await ConcludeAsync(id, accepted: false));
        await AdvanceReadinessAsync();
        Assert.Equal("AwaitingSettlement", await BatchStatusAsync(ctx));
        var settlement = await SettleAsync(ctx);
        Assert.Equal((0L, (long)(await MilestoneAsync(ctx)).PlannedAmount), (Undisbursed(settlement), settlement.GetProperty("totalNetPayout").GetInt64()));
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    // ==================== LỆNH CHI MỐC 2 SAU KHI LÔ DỪNG ====================

    /// <summary>Lô chết hết hoặc thanh lý sớm khi lệnh mốc 2 đang ở ngân hàng, rồi ngân hàng báo thất bại.</summary>
    private async Task<(BatchCtx Ctx, long Tranche, long Instruction)> FailedAfterTheLotStoppedAsync(string way)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        await DeferPayablesAsync(ctx);
        var id = await RequestM2Async(ctx);
        var instruction = (await Br15Fixture.Body(await ReleaseAsync(id))).GetProperty("instructionId").GetInt64();
        await SetInstructionStatusAsync(instruction, "Sent");
        if (way == "AllDead")
        {
            await RecordDeathsAsync(ctx, 10, TimeSpan.Zero);
            Assert.Equal("ClosingNoStock", await BatchStatusAsync(ctx));
            await PaySupplierAsync(ctx);
        }
        else
        {
            await SellEveryCrabAsync(ctx);
            await SetBatchStatusAsync(ctx, "Liquidating");
            await PaySupplierAsync(ctx);
            await using var db = f.OpenDb();
            await db.Batches.Where(b => b.BatchId == ctx.BatchId).ExecuteUpdateAsync(u => u.SetProperty(b => b.LiquidationStartedAt, f.Clock.GetUtcNow()));
        }
        // Chưa biết tiền đi đâu thì chờ ngân hàng, chưa ai kết luận được.
        Assert.Contains("ngân hàng", await MidCycleReasonAsync(ctx));
        Assert.Equal("tranche.not_concludable", await Br15Fixture.ErrorCode(await ConcludeAsync(id, accepted: false)));
        Assert.Equal(PayoutWebhookResult.Rejected, (await BankSaysAsync(instruction, PayoutResultNotification.Failed)).Outcome);
        return (ctx, id, instruction);
    }

    [Theory]
    [InlineData("AllDead", "payment.batch_stopped")]
    [InlineData("Liquidated", "payment.batch_liquidating")]
    public async Task APayoutThatFailedAfterTheLotStoppedWaitsForAdminAndIsNeverSentAgain(string way, string refusal)
    {
        var (ctx, id, instruction) = await FailedAfterTheLotStoppedAsync(way);
        using var admin = f.Admin();

        Assert.Equal(refusal, await Br15Fixture.ErrorCode(await admin.PostAsync($"/api/admin/payment-instructions/{instruction}/send", null)));
        await AdvanceReadinessAsync();
        Assert.NotEqual("AwaitingSettlement", await BatchStatusAsync(ctx));
        Assert.Contains("Admin", await MidCycleReasonAsync(ctx));
        var row = (await AdminM2Async(ctx))!.Value;
        Assert.Equal("Released", row.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(row.GetProperty("conclusion").GetProperty("cannotAccept").GetString()));

        await Br15Fixture.Body(await ConcludeAsync(id, accepted: false, reason: "Ngân hàng xác nhận chưa chuyển, Lô đã dừng nuôi"));

        Assert.Equal(("Stopped", "Cancelled"), ((await MilestoneAsync(ctx)).Status, await InstructionStatusAsync(instruction)));
        await AdvanceReadinessAsync();
        Assert.Equal("AwaitingSettlement", await BatchStatusAsync(ctx));
        await SettleAsync(ctx);
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    [Fact]
    public async Task ALateSuccessAfterAdminCancelledThePayoutIsCountedExactlyOnce()
    {
        var (ctx, id, instruction) = await FailedAfterTheLotStoppedAsync("AllDead");
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: false, reason: "Ngân hàng báo thất bại, Lô đã dừng nuôi"));

        var first = await BankSaysAsync(instruction, PayoutResultNotification.Succeeded, "LATE-1-" + instruction);
        var again = await BankSaysAsync(instruction, PayoutResultNotification.Succeeded, "LATE-1-" + instruction);
        var other = await BankSaysAsync(instruction, PayoutResultNotification.Succeeded, "LATE-2-" + instruction);

        Assert.Equal((PayoutWebhookResult.Confirmed, PayoutWebhookResult.Duplicate, PayoutWebhookResult.Ignored), (first.Outcome, again.Outcome, other.Outcome));
        Assert.Equal("Succeeded", await InstructionStatusAsync(instruction));
        var m1 = (long)(await MilestoneAsync(ctx, 1)).PlannedAmount;
        var m2 = (long)(await MilestoneAsync(ctx)).PlannedAmount;
        await using (var db = f.OpenDb())
            Assert.Equal(m2, (long)await db.ProviderTransactions.Where(t => t.InstructionId == instruction && t.Direction == "Out").SumAsync(t => t.Amount));
        await AdvanceReadinessAsync();
        var settlement = await SettleAsync(ctx);
        Assert.Equal((m1 + m2, 0L), (settlement.GetProperty("breakdown").GetProperty("disbursedTotal").GetInt64(), Undisbursed(settlement)));
        Assert.Equal(0, await PaidToFarmerAtSettlementAsync(ctx));
    }

    /// <summary>Bảng nháp tính trước khi mốc 2 bị dừng còn ghi khoản đó là "chưa giải ngân": phải tính lại mới công bố và duyệt được.</summary>
    [Theory]
    [InlineData("propose")]
    [InlineData("approve")]
    public async Task ATableThatStillOwesTheStoppedMilestoneMustBeRecalculated(string step)
    {
        var ctx = await PrepareM2ReadyBatchAsync();
        var id = await RequestM2Async(ctx);
        await DecideM2Async(id, "block", "Ảnh hộp dựng lại, nghi khai khống");
        await SellOutAsync(ctx);
        await SetBatchStatusAsync(ctx, "AwaitingSettlement");
        await Br15Fixture.Body(await ConcludeAsync(id, accepted: false));
        var settlementId = (await Br15Fixture.Body(await CalculateSettlementAsync(ctx))).GetProperty("settlementId").GetInt64();
        var m2 = (await MilestoneAsync(ctx)).PlannedAmount;
        // Dựng lại đúng bảng của cách tính cũ: tổng cần chi vẫn khớp số dư, chỉ khác là mốc 2 về tay hộ nuôi thay vì nhà đầu tư.
        await using (var db = f.OpenDb())
        {
            await db.Settlements.Where(s => s.SettlementRecordId == settlementId).ExecuteUpdateAsync(u => u
                .SetProperty(s => s.LockedStandardCost, s => s.LockedStandardCost + m2).SetProperty(s => s.UndisbursedCost, m2).SetProperty(s => s.RevenuePool, s => s.RevenuePool - m2)
                .SetProperty(s => s.Status, step == "propose" ? "Draft" : "Proposed").SetProperty(s => s.FeedbackDeadline, f.Clock.GetUtcNow().AddMinutes(-1)));
            Assert.Equal(1, await db.SettlementLines.Where(l => l.SettlementId == settlementId).ExecuteUpdateAsync(u => u
                .SetProperty(l => l.ProfitShare, l => l.ProfitShare - m2).SetProperty(l => l.NetPayout, l => l.NetPayout - m2)));
        }
        using var admin = f.Admin();

        var refused = await Br15Fixture.PostJson(admin, $"/api/admin/settlements/{settlementId}/{step}", new { feedbackDays = 7 });

        Assert.Equal("settlement.midcycle_changed", await Br15Fixture.ErrorCode(refused));
        Assert.Equal(0, Undisbursed(await Br15Fixture.Body(await CalculateSettlementAsync(ctx))));
    }
}
