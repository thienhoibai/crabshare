using System.Net;
using System.Text.Json;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Tests.Br15;

/// <summary>WF-03 lỗi 04: khoảng cân tính từ số gram theo bộ quy tắc khoá cho Lô; muốn đổi khoảng thì phải cân lại.</summary>
public sealed partial class GradingTests
{
    /// <summary>Một con đã duyệt đạt: 320 g, CL 7,8 cm (khoảng 300–&lt;350 g = L; C = 0,674).</summary>
    private async Task<(Br15Scenario.CrabSet Set, string No, HttpClient Qc)> ApprovedL320Async()
    {
        var (set, farmer, weigher, weigherId) = await HarvestingAsync(2);
        var no = (await DecisionOfAsync(farmer, await MeasureManuallyAsync(weigher, set.CrabCodes[0], 320m, 7.8m))).GetProperty("decisionNo").GetString()!;
        var qc = Qc(weigherId);
        var approved = await Br15Fixture.Body(await Br15Fixture.PostJson(qc, $"/api/grade-decisions/{no}/approve", new { }));
        Assert.Equal("L", approved.GetProperty("finalSize").GetString());
        return (set, no, qc);
    }

    private static Task<HttpResponseMessage> ReviseAsync(HttpClient qc, string no, params (string Name, string Value)[] fields)
        => qc.PostAsync($"/api/grade-decisions/{no}/revise", PhotoForm([.. fields, ("Reason", "Kiểm lại con này")]));

    private async Task<List<GradeDecision>> VersionsAsync(long batchId)
    {
        await using var db = f.OpenDb();
        return await db.GradeDecisions.AsNoTracking().Where(d => d.BatchId == batchId).OrderBy(d => d.VersionNo).ToListAsync();
    }

    [Theory]
    [InlineData("M")]
    [InlineData("XL")]
    public async Task Revising_cannot_move_the_weight_band_without_weighing_again(string size)
    {
        var (set, no, qc) = await ApprovedL320Async();

        await AssertRejected(await ReviseAsync(qc, no, ("FinalSize", size), ("FinalGrade", "BELOW")),
            HttpStatusCode.UnprocessableEntity, "grading.size_from_weight");

        var only = Assert.Single(await VersionsAsync(set.Batch.BatchId));
        Assert.Equal(("L", "G1", true), (only.FinalSize, only.FinalGrade, only.IsCurrent));
    }

    [Fact]
    public async Task Revising_the_quality_keeps_the_band_computed_from_the_grams()
    {
        var (_, no, qc) = await ApprovedL320Async();

        var revised = await Br15Fixture.Body(await ReviseAsync(qc, no, ("FinalGrade", "BELOW")));

        Assert.Equal(2, revised.GetProperty("versionNo").GetInt32());
        Assert.Equal("L", revised.GetProperty("finalSize").GetString());
        Assert.Equal("BELOW", revised.GetProperty("finalGrade").GetString());
        Assert.Equal(320m, revised.GetProperty("weightG").GetDecimal());
    }

    [Fact]
    public async Task Weighing_again_creates_a_new_version_in_the_band_of_the_new_weight()
    {
        var (set, no, qc) = await ApprovedL320Async();

        var revised = await Br15Fixture.Body(await ReviseAsync(qc, no, ("WeightG", "360"), ("FinalGrade", "G1")));

        Assert.Equal("XL", revised.GetProperty("finalSize").GetString());
        Assert.Equal("FAT-XL-G1", revised.GetProperty("specCode").GetString());
        Assert.Equal(360m, revised.GetProperty("weightG").GetDecimal());
        Assert.Equal(7.8m, revised.GetProperty("carapaceLengthCm").GetDecimal());
        var versions = await VersionsAsync(set.Batch.BatchId);
        Assert.Equal((320m, "L", false), (versions[0].WeightG, versions[0].FinalSize, versions[0].IsCurrent));
        Assert.Equal((360m, "XL", true), (versions[1].WeightG, versions[1].FinalSize, versions[1].IsCurrent));
        Assert.Equal(versions[0].GradeDecisionId, versions[1].SupersedesDecisionId);
        // Số cân mới thành một bản đo của lượt cũ, không ghi đè số trước.
        await using var db = f.OpenDb();
        var weights = await db.MeasurementValues.AsNoTracking()
            .Where(v => v.MeasurementSessionId == versions[1].MeasurementSessionId && v.Metric == "WeightG")
            .OrderBy(v => v.RecordedAt).Select(v => v.Value).ToListAsync();
        Assert.Equal([320m, 360m], weights);
    }

    [Fact]
    public async Task Weighing_again_below_the_c_index_mark_cannot_keep_the_pass_grade()
    {
        var (set, no, qc) = await ApprovedL320Async();

        await AssertRejected(await ReviseAsync(qc, no, ("WeightG", "250"), ("CarapaceLengthCm", "8"), ("FinalGrade", "G1")),
            HttpStatusCode.UnprocessableEntity, "grading.upgrade_not_allowed");
        Assert.Single(await VersionsAsync(set.Batch.BatchId));

        var revised = await Br15Fixture.Body(await ReviseAsync(qc, no, ("WeightG", "250"), ("CarapaceLengthCm", "8"), ("FinalGrade", "BELOW")));
        Assert.Equal("M", revised.GetProperty("finalSize").GetString());
        Assert.Equal(0.4883m, revised.GetProperty("cIndex").GetDecimal());
    }

    [Fact]
    public async Task Weighing_again_uses_the_rule_set_of_the_decision_even_after_it_is_retired()
    {
        var (set, no, qc) = await ApprovedL320Async();
        // Bộ riêng của Lô này: L kéo tới <500 g. Bộ đang áp dụng chung không đổi để không ảnh hưởng ca khác.
        await using (var db = f.OpenDb())
        {
            var current = await db.GradeDecisions.SingleAsync(d => d.DecisionNo == no);
            var source = await db.GradeRuleSets.AsNoTracking().Include(s => s.Rules).SingleAsync(s => s.GradingRuleId == current.RuleSetId);
            var now = DateTimeOffset.UtcNow;
            var retired = new GradeRuleSet
            {
                StandardId = source.StandardId, CrabType = source.CrabType, VersionNo = source.VersionNo + 100, EffectiveFrom = now,
                NearThresholdPct = source.NearThresholdPct, Status = "Draft", CreatedAt = now,
                Rules = source.Rules.Select(r => new GradeRule
                {
                    RuleKind = r.RuleKind, Metric = r.Metric, Unit = r.Unit, ResultLabel = r.ResultLabel, Boundary = r.Boundary,
                    SortOrder = r.SortOrder, Note = r.Note,
                    LowerBound = r.RuleKind == "Size" && r.ResultLabel is "XL" ? 500 : r.RuleKind == "Size" && r.ResultLabel is "XXL" ? 600 : r.LowerBound,
                    UpperBound = r.RuleKind == "Size" && r.ResultLabel is "L" ? 500 : r.RuleKind == "Size" && r.ResultLabel is "XL" ? 600 : r.UpperBound,
                }).ToList(),
            };
            db.GradeRuleSets.Add(retired);
            await db.SaveChangesAsync();
            // Quy tắc chỉ sửa được khi còn nháp, nên tạo nháp rồi mới cho ngừng áp dụng.
            await db.GradeRuleSets.Where(s => s.GradingRuleId == retired.GradingRuleId).ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, "Retired").SetProperty(s => s.ApprovedBy, source.ApprovedBy).SetProperty(s => s.ApprovedAt, now));
            current.RuleSetId = retired.GradingRuleId;
            await db.SaveChangesAsync();
        }

        var revised = await Br15Fixture.Body(await ReviseAsync(qc, no, ("WeightG", "360"), ("FinalGrade", "G1")));

        Assert.Equal("L", revised.GetProperty("finalSize").GetString());
        Assert.Equal(2, (await VersionsAsync(set.Batch.BatchId)).Count);
    }
}
