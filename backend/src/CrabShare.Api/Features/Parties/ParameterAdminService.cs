using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Parties;

/// <summary>Admin xem và đặt tham số nền tảng (BR-217). Mỗi lần đặt là một giá trị mới có ngày hiệu lực; giá trị cũ giữ nguyên (BR-218).</summary>
public sealed class ParameterAdminService(AppDbContext db, ICurrentUser me, TimeProvider clock, IAuditLog audit, PlatformParameters parameters)
{
    /// <summary>Giá trị đang hiệu lực của mọi khoá, kèm các giá trị đã hẹn ngày trong tương lai.</summary>
    public async Task<IReadOnlyList<ParameterValueResponse>> ListAsync(bool includeHistory, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rows = await db.PlatformParameters.AsNoTracking().OrderBy(p => p.ParamKey).ThenByDescending(p => p.EffectiveFrom).ToListAsync(ct);
        var result = new List<ParameterValueResponse>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in rows.GroupBy(r => r.ParamKey))
        {
            seen.Add(group.Key);
            var label = ParamKeys.Known.TryGetValue(group.Key, out var k) ? k.Label : group.Key;
            var current = group.FirstOrDefault(r => r.EffectiveFrom <= now);
            foreach (var row in group)
            {
                if (!includeHistory && row != current && row.EffectiveFrom <= now) continue;
                result.Add(new ParameterValueResponse(row.ParamKey, label, row.Value, row.EffectiveFrom, row.Note));
            }
        }
        var defaultEffective = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(7));
        foreach (var (key, val) in ParamKeys.CostNormDefaults.Concat(ParamKeys.SourcingDefaults))
        {
            if (seen.Contains(key)) continue;
            seen.Add(key);
            var label = ParamKeys.Known.TryGetValue(key, out var k) ? k.Label : key;
            result.Add(new ParameterValueResponse(key, label, val, defaultEffective, "Giá trị mặc định hệ thống"));
        }
        return result;
    }

    public Task<ParameterValueResponse> SetAsync(ParameterChangeRequest req, CancellationToken ct)
        => db.InTransactionAsync(async () =>
        {
            if (!ParamKeys.Known.TryGetValue(req.Key, out var known))
                throw new BusinessRuleException("parameter.unknown_key", "Không có tham số này.");
            if (req.Key == ParamKeys.FeedPctDefaultPerDay && (req.Value < known.Min || req.Value > known.Max))
                throw new BusinessRuleException("parameter.out_of_range",
                    $"Mức {req.Value:0.##}% nằm ngoài khoảng {known.Min:0.##}–{known.Max:0.##}% theo tài liệu nuôi cua RAS và FAO/Đại học Cần Thơ.");
            if (req.Value < known.Min || req.Value > known.Max)
                throw new BusinessRuleException("parameter.out_of_range", $"Giá trị phải từ {known.Min} tới {known.Max}.");
            if (ParamKeys.IntegerOnlyKeys.Contains(req.Key) && decimal.Truncate(req.Value) != req.Value)
                throw new BusinessRuleException("parameter.integer_required", "Tham số này chỉ nhận số nguyên dương.");
            var now = clock.GetUtcNow();
            if (req.EffectiveFrom < now.AddMinutes(-1))
                throw new BusinessRuleException("parameter.past_effective", "Ngày hiệu lực không được ở quá khứ (BR-218).");
            await ValidateCostNormOrderAsync(req, ct);
            await ValidateSurvivalThresholdOrderAsync(req, ct);
            await audit.LockAsync(ct);
            var before = await parameters.GetOrNullAsync(req.Key, req.EffectiveFrom, ct);
            var row = new PlatformParameter
            {
                ParamKey = req.Key, Value = req.Value, EffectiveFrom = req.EffectiveFrom, Note = req.Note?.Trim(),
                CreatedBy = me.UserId, CreatedAt = now,
            };
            db.PlatformParameters.Add(row);
            await db.SaveChangesAsync(ct);
            await audit.WriteAsync("platform_parameter", row.ParameterId, "set", new { req.Key, Value = before },
                new { req.Key, req.Value, req.EffectiveFrom }, ct);
            return new ParameterValueResponse(row.ParamKey, known.Label, row.Value, row.EffectiveFrom, row.Note);
        }, ct);

    /// <summary>Các tham số web và mobile cần để hiển thị (thời gian giữ đơn, tỷ lệ cọc, số con tối thiểu, hạn đổi trả).</summary>
    public async Task<IReadOnlyDictionary<string, decimal>> PublicAsync(CancellationToken ct)
    {
        var all = await parameters.SnapshotAsync(null, ct);
        string[] shown = [ParamKeys.PlatformFeeRatePct, ParamKeys.MinContributionVnd, ParamKeys.MaxInvestorsPerBatch, ParamKeys.MaxInvestorPct,
            ParamKeys.ContributionHoldMinutes, ParamKeys.OrderHoldMinutes,
            ParamKeys.DepositRatePct, ParamKeys.MinOrderCrabs, ParamKeys.ReturnWindowHours, ParamKeys.BalancePaymentHours,
            ParamKeys.SupplierReplacementWindowHours, ParamKeys.SupplierCreditDays,
            ParamKeys.Grade2DiscountMinPct, ParamKeys.Grade2DiscountMaxPct, ParamKeys.Grade2DiscountDefaultPct];
        var result = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var k in shown)
        {
            if (all.TryGetValue(k, out var val)) result[k] = val;
            else if (ParamKeys.SourcingDefaults.TryGetValue(k, out var def)) result[k] = def;
        }
        return result;
    }

    private async Task ValidateCostNormOrderAsync(ParameterChangeRequest req, CancellationToken ct)
    {
        if (ParamKeys.CostNormDefaults.ContainsKey(req.Key))
        {
            var snap = await parameters.SnapshotAsync(req.EffectiveFrom, ct);
            var values = new Dictionary<string, decimal>(ParamKeys.CostNormDefaults, StringComparer.Ordinal);
            foreach (var (k, v) in snap) values[k] = v;
            values[req.Key] = req.Value;
            ValidateCostNormOrder(values);
            return;
        }

        if (req.Key is ParamKeys.QcScheduleBusinessStartHourVn or ParamKeys.QcScheduleBusinessEndHourVn
            or ParamKeys.QcScheduleResponseOver24hMinutes or ParamKeys.QcScheduleResponse6To24hMinutes
            or ParamKeys.QcScheduleResponse2To6hMinutes)
        {
            var snap = await parameters.SnapshotAsync(req.EffectiveFrom, ct);
            var values = new Dictionary<string, decimal>(ParamKeys.SourcingDefaults, StringComparer.Ordinal);
            foreach (var (k, v) in snap) values[k] = v;
            values[req.Key] = req.Value;
            if (values[ParamKeys.QcScheduleBusinessStartHourVn] >= values[ParamKeys.QcScheduleBusinessEndHourVn])
                throw new BusinessRuleException("parameter.invalid_order", "Giờ bắt đầu làm việc phải nhỏ hơn giờ kết thúc làm việc.");
            if (values[ParamKeys.QcScheduleResponse2To6hMinutes] > values[ParamKeys.QcScheduleResponse6To24hMinutes]
                || values[ParamKeys.QcScheduleResponse6To24hMinutes] > values[ParamKeys.QcScheduleResponseOver24hMinutes])
                throw new BusinessRuleException("parameter.invalid_order", "Thời gian phản hồi theo nhóm độ gấp phải đảm bảo: 2–6h ≤ 6–24h ≤ trên 24h.");
        }
    }

    /// <summary>Ba mốc tỷ lệ sống phải giảm dần, cả tại ngày hiệu lực của thay đổi lẫn mọi ngày đã hẹn thay đổi sau đó.</summary>
    private async Task ValidateSurvivalThresholdOrderAsync(ParameterChangeRequest req, CancellationToken ct)
    {
        string[] keys = [ParamKeys.SurvivalVotePct1, ParamKeys.SurvivalVotePct2, ParamKeys.SurvivalVotePct3];
        if (!keys.Contains(req.Key)) return;

        var later = await db.PlatformParameters.AsNoTracking()
            .Where(p => keys.Contains(p.ParamKey) && p.EffectiveFrom > req.EffectiveFrom)
            .Select(p => p.EffectiveFrom).Distinct().ToListAsync(ct);
        foreach (var at in later.Prepend(req.EffectiveFrom))
        {
            var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
            var snapshot = await parameters.SnapshotAsync(at, ct);
            foreach (var key in keys) values[key] = snapshot[key];
            // Giá trị mới giữ hiệu lực tới lần thay đổi kế tiếp của chính khoá đó.
            var overridden = await db.PlatformParameters.AsNoTracking()
                .AnyAsync(p => p.ParamKey == req.Key && p.EffectiveFrom > req.EffectiveFrom && p.EffectiveFrom <= at, ct);
            if (!overridden) values[req.Key] = req.Value;
            if (!(values[keys[0]] > values[keys[1]] && values[keys[1]] > values[keys[2]]))
                throw new BusinessRuleException("parameter.invalid_order",
                    $"Ba mốc tỷ lệ sống phải giảm dần (mốc 1 > mốc 2 > mốc 3), kể cả tại thời điểm {at.ToOffset(TimeSpan.FromHours(7)):dd/MM/yyyy HH:mm}.");
        }
    }

    /// <summary>Bảo đảm các ngưỡng định mức chi phí không nghịch đảo nhau (Vàng &lt; Đỏ, Tối thiểu ≤ Mặc định ≤ Tối đa &lt; Trần).</summary>
    public static void ValidateCostNormOrder(IReadOnlyDictionary<string, decimal> values)
    {
        decimal Get(string k) => values.TryGetValue(k, out var v) ? v : ParamKeys.CostNormDefaults[k];

        if (Get(ParamKeys.CostDeviationYellowPct) >= Get(ParamKeys.CostDeviationRedPct))
            throw new BusinessRuleException("parameter.invalid_order",
                "Ngưỡng cảnh báo vàng phải nhỏ hơn ngưỡng rủi ro cao (đỏ).");

        var fMin = Get(ParamKeys.FeedPctMinPerDay);
        var fDef = Get(ParamKeys.FeedPctDefaultPerDay);
        var fMax = Get(ParamKeys.FeedPctMaxPerDay);
        var fCap = Get(ParamKeys.FeedPctHardCapPerDay);
        if (!(fMin <= fDef && fDef <= fMax && fMax < fCap))
            throw new BusinessRuleException("parameter.invalid_order",
                "Thứ tự khẩu phần thức ăn phải đảm bảo: Tối thiểu ≤ Mặc định ≤ Tối đa chuẩn < Trần chặn cứng.");

        if (Get(ParamKeys.InvestorSaleDays) > Get(ParamKeys.SaleDays))
            throw new BusinessRuleException("parameter.invalid_order",
                "Số ngày bán do vốn góp trả không được nhiều hơn số ngày bán của Lô.");

        if (Get(ParamKeys.UtilitiesRateDefaultVnd) >= Get(ParamKeys.UtilitiesRateHardMaxVnd))
            throw new BusinessRuleException("parameter.invalid_order",
                "Định mức điện, nước RAS mặc định phải nhỏ hơn trần điện, nước chặn cứng.");
    }
}
