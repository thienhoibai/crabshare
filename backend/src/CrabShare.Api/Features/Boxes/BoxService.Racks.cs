using System.Text.RegularExpressions;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Boxes;

/// <summary>
/// Sơ đồ hộp chia trang theo kệ. Đơn vị của trang là cả một kệ nên không kệ nào bị cắt đôi; hộp chưa xếp kệ gom thành
/// từng nhóm <see cref="LooseGroupSize"/> hộp, đứng sau các kệ. Thông tin cua và ảnh chỉ nạp cho hộp của trang đang xem.
/// </summary>
public sealed partial class BoxService
{
    private const int LooseGroupSize = 50;

    private sealed record OpenCrab(long SlotId, long BatchId, string BatchCode, string CrabCode, string Condition, decimal? WeightG, string InventoryStatus, DateTimeOffset AssignedAt);
    private sealed record OpenAllocation(long SlotId, long BatchId, string BatchCode, DateTimeOffset AllocatedAt);
    private sealed record BoxState(string Phase, string? BatchCode, OpenCrab? Crab, string? DeadCrabCode);
    private sealed record RackGroup(string? RowCode, short RackNo, bool IsLoose, IReadOnlyList<PhysicalSlot> Slots);

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitRuns();

    /// <summary>Khoá sắp xếp theo cách người đọc số: A2 trước A10, hộp 9 trước hộp 10.</summary>
    private static string NaturalKey(string? text)
        => text is null ? "~" : DigitRuns().Replace(text, m => m.Value.TrimStart('0').PadLeft(30, '0')).ToUpperInvariant();

    private static bool IsPlaced(PhysicalSlot s) => !string.IsNullOrEmpty(s.RowCode) && s.RackNo > 0 && s.TierNo > 0 && s.ColumnNo > 0;

    private static List<RackGroup> GroupRacks(IEnumerable<PhysicalSlot> slots)
    {
        var byPlace = slots.ToLookup(IsPlaced);
        var racks = byPlace[true]
            .GroupBy(s => (Row: s.RowCode!, Rack: s.RackNo!.Value))
            .OrderBy(g => NaturalKey(g.Key.Row), StringComparer.Ordinal).ThenBy(g => g.Key.Row, StringComparer.Ordinal).ThenBy(g => g.Key.Rack)
            .Select(g => new RackGroup(g.Key.Row, g.Key.Rack, false, g.OrderBy(s => s.TierNo).ThenBy(s => s.ColumnNo).ThenBy(s => s.SlotId).ToList()));
        var loose = byPlace[false]
            .OrderBy(s => NaturalKey(PublicSlotCode(s.SlotCode)), StringComparer.Ordinal).ThenBy(s => s.SlotId)
            .Chunk(LooseGroupSize)
            .Select((group, i) => new RackGroup(null, (short)(i + 1), true, group));
        return [.. racks, .. loose];
    }

    /// <summary>Lọc theo Lô: giữ trọn kệ có hộp của Lô (để biết ô nào đã có hộp); hộp lẻ thì chỉ lấy hộp của Lô.</summary>
    private static List<RackGroup> GroupRacks(IReadOnlyList<PhysicalSlot> slots, IReadOnlyDictionary<long, BoxState>? states, string? batchCode)
        => batchCode is null || states is null
            ? GroupRacks(slots)
            : GroupRacks(slots.Where(s => IsPlaced(s) || states[s.SlotId].BatchCode == batchCode))
                .Where(r => r.Slots.Any(s => states[s.SlotId].BatchCode == batchCode)).ToList();

    private Task<List<PhysicalSlot>> FarmSlotsAsync(long operatorId, CancellationToken ct)
        => db.PhysicalSlots.AsNoTracking().Where(s => s.OperatorId == operatorId).ToListAsync(ct);

    /// <summary>Lô đang lọc, null là không lọc. Lô không thuộc trại thì báo không tìm thấy.</summary>
    private async Task<(long Id, string Code)?> FilterBatchAsync(long operatorId, string? batchCode, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(batchCode)) return null;
        var trimmed = batchCode.Trim();
        var batch = await db.Batches.AsNoTracking()
            .Where(b => b.OperatorId == operatorId && b.BatchCode == trimmed)
            .Select(b => new { b.BatchId, b.BatchCode })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
        return (batch.BatchId, batch.BatchCode);
    }

    /// <summary>Trạng thái nuôi của từng hộp: con cua đang ở, Lô đang giữ hộp, cua chết chờ thả bù, đã thu hoạch.</summary>
    private async Task<IReadOnlyDictionary<long, BoxState>> StatesAsync(long operatorId, IReadOnlyList<PhysicalSlot> slots, long? filterBatchId, CancellationToken ct)
    {
        if (slots.Count == 0) return new Dictionary<long, BoxState>();
        var slotIds = slots.Select(s => s.SlotId).ToList();

        var allocations = (await db.SlotAllocations.AsNoTracking()
                .Where(a => EF.Parameter(slotIds).Contains(a.SlotId) && a.ReleasedAt == null && ActiveHoldingStatuses.Contains(a.Batch.Status))
                .Select(a => new OpenAllocation(a.SlotId, a.BatchId, a.Batch.BatchCode, a.AllocatedAt))
                .ToListAsync(ct))
            .GroupBy(a => a.SlotId)
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.AllocatedAt)!);

        var openCrabs = await (
            from a in db.BoxAssignments.AsNoTracking()
            join c in db.CrabUnits on a.CrabUnitId equals c.CrabUnitId
            join b in db.Batches on a.BatchId equals b.BatchId
            where EF.Parameter(slotIds).Contains(a.SlotId) && a.LeftAt == null
            select new OpenCrab(a.SlotId, a.BatchId, b.BatchCode, c.CrabCode, c.Condition, c.ReceivedWeightG, c.InventoryStatus, a.AssignedAt)
        ).ToDictionaryAsync(x => x.SlotId, ct);

        // Cua chết và hộp đã thu hoạch chỉ tính trong Lô đang lọc, hoặc trong các Lô đang hoạt động khi không lọc.
        var targetBatches = await db.Batches.AsNoTracking()
            .Where(b => b.OperatorId == operatorId && (filterBatchId == null ? ActiveHoldingStatuses.Contains(b.Status) : b.BatchId == filterBatchId))
            .Select(b => new { b.BatchId, b.BatchCode })
            .ToDictionaryAsync(b => b.BatchId, b => b.BatchCode, ct);
        var targetBatchIds = targetBatches.Keys.ToList();

        // Con đã chết mà chưa có con thả bù thuộc về hộp cuối cùng nó từng ở.
        var deadBySlot = (await (
                from c in db.CrabUnits.AsNoTracking()
                join a in db.BoxAssignments on c.CrabUnitId equals a.CrabUnitId
                where targetBatchIds.Contains(c.BatchId) && c.InventoryStatus == "Dead"
                      && !db.CrabUnits.Any(r => r.ReplacesCrabUnitId == c.CrabUnitId)
                      && !db.BoxAssignments.Any(later => later.CrabUnitId == c.CrabUnitId && later.AssignedAt > a.AssignedAt)
                      && EF.Parameter(slotIds).Contains(a.SlotId)
                select new { a.SlotId, c.CrabCode, c.BatchId, a.AssignedAt }).ToListAsync(ct))
            .GroupBy(d => d.SlotId)
            .ToDictionary(g => g.Key, g => g.MaxBy(d => d.AssignedAt)!);

        var closedBySlot = (await db.BoxAssignments.AsNoTracking()
                .Where(a => EF.Parameter(slotIds).Contains(a.SlotId) && a.LeftAt != null && targetBatchIds.Contains(a.BatchId))
                .Select(a => new { a.SlotId, a.LeaveReason, a.AssignedAt, a.BatchId })
                .ToListAsync(ct))
            .GroupBy(a => a.SlotId)
            .ToDictionary(g => g.Key, g => g.MaxBy(a => a.AssignedAt)!);

        return slots.ToDictionary(s => s.SlotId, s =>
        {
            var alloc = allocations.GetValueOrDefault(s.SlotId);
            var crab = openCrabs.GetValueOrDefault(s.SlotId);
            var dead = deadBySlot.GetValueOrDefault(s.SlotId);
            var closed = closedBySlot.GetValueOrDefault(s.SlotId);
            string phase;
            if (s.Status == "Maintenance") phase = "Maintenance";
            else if (crab is not null) phase = crab.InventoryStatus is "Graded" or "Allocated" ? crab.InventoryStatus : "Growing";
            else if (dead is not null) phase = "Dead";
            else if (closed?.LeaveReason == "Harvested" && (alloc is null || alloc.BatchId == closed.BatchId)) phase = "Harvested";
            else if (s.Status == "Occupied") phase = "Growing";
            else phase = IsUnnumbered(s.SlotCode) ? "Unnumbered" : "Empty";
            return new BoxState(phase, crab?.BatchCode ?? alloc?.BatchCode ?? (dead is null ? null : targetBatches[dead.BatchId]), crab, dead?.CrabCode);
        });
    }

    /// <summary>
    /// Ảnh mới nhất của mỗi hộp trong đợt nuôi hiện tại. CSDL tự chọn một ảnh cho mỗi hộp: camera dàn gửi nhiều ảnh mỗi ngày,
    /// nạp cả lịch sử ảnh rồi mới chọn thì càng nuôi lâu trang càng chậm.
    /// </summary>
    private async Task<IReadOnlyDictionary<long, BoxEvidenceResponse>> LatestPhotosAsync(IEnumerable<long> slots, CancellationToken ct)
    {
        var slotIds = slots.ToList();
        if (slotIds.Count == 0) return new Dictionary<long, BoxEvidenceResponse>();
        var rows = await db.SlotAllocations.AsNoTracking()
            .Where(a => EF.Parameter(slotIds).Contains(a.SlotId) && a.ReleasedAt == null && ActiveHoldingStatuses.Contains(a.Batch.Status))
            .Select(a => new
            {
                a.SlotId,
                Photo = db.Evidences.Where(e => e.SlotId == a.SlotId && e.BatchId == a.BatchId && e.ReceivedAt >= a.AllocatedAt
                        && e.MediaType == "Photo" && (e.Source == "InAppCapture" || e.Source == "FarmApi"))
                    .OrderByDescending(e => e.ReceivedAt).ThenByDescending(e => e.EvidenceRecordId)
                    .Select(e => new BoxEvidenceResponse(e.EvidenceRecordId, e.ReceivedAt, e.ReviewStatus)).FirstOrDefault(),
            })
            .ToListAsync(ct);
        return rows.Where(r => r.Photo is not null).ToDictionary(r => r.SlotId, r => r.Photo!);
    }

    private static BoxLayoutItemResponse ToItem(PhysicalSlot s, BoxState state, BoxEvidenceResponse? photo) => new(
        s.SlotId, PublicSlotCode(s.SlotCode), s.Status, state.Phase, s.RowCode, s.RackNo, s.TierNo, s.ColumnNo, state.BatchCode,
        state.Crab?.CrabCode, state.Crab?.Condition, state.Crab?.WeightG, state.Crab?.AssignedAt, state.DeadCrabCode, photo, s.RackName);

    private static BoxLayoutStats StatsOf(IReadOnlyCollection<PhysicalSlot> slots, IReadOnlyDictionary<long, BoxState> states) => new(
        Total: slots.Count,
        Numbered: slots.Count(s => !IsUnnumbered(s.SlotCode)),
        Unnumbered: slots.Count(s => IsUnnumbered(s.SlotCode)),
        Occupied: slots.Count(s => s.Status == "Occupied"),
        Available: slots.Count(s => s.Status == "Available"),
        Maintenance: slots.Count(s => s.Status == "Maintenance"),
        DeadWaitingRestock: slots.Count(s => states[s.SlotId].Phase == "Dead"),
        Harvested: slots.Count(s => states[s.SlotId].Phase == "Harvested"));

    /// <summary>Hộp còn nhận được cua của Lô. Cùng luật với lúc nhận hàng (SourcingService.RequireBoxCapacityAsync).</summary>
    private static bool IsUsableFor(PhysicalSlot s, BoxState state, string? batchCode)
        => !IsUnnumbered(s.SlotCode) && s.Status != "Maintenance" && state.Crab is null && (state.BatchCode is null || state.BatchCode == batchCode);

    /// <summary>Mục lục kệ của trại: đủ để vẽ các ô chọn kệ, số liệu đầu trang và tính trang, không kèm từng hộp.</summary>
    public async Task<BoxRackIndexResponse> RackIndexAsync(BoxRackIndexQuery query, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var capacity = await db.Operators.AsNoTracking().Where(o => o.OperatorId == member.OperatorId).Select(o => o.ApprovedSlotCapacity).SingleAsync(ct);
        var batch = await FilterBatchAsync(member.OperatorId, query.BatchCode, ct);
        var usableFor = query.UsableFor?.Trim();
        var slots = await FarmSlotsAsync(member.OperatorId, ct);
        var states = await StatesAsync(member.OperatorId, slots, batch?.Id, ct);
        bool InView(PhysicalSlot s) => batch is null || states[s.SlotId].BatchCode == batch.Value.Code;
        bool IsUsable(PhysicalSlot s) => IsUsableFor(s, states[s.SlotId], usableFor);

        var racks = GroupRacks(slots, states, batch?.Code).Select(r =>
        {
            var shown = r.Slots.Where(InView).ToList();
            return new BoxRackSummary(r.RowCode, r.RackNo, r.IsLoose,
                r.Slots.Select(s => s.RackName?.Trim()).FirstOrDefault(n => !string.IsNullOrEmpty(n)),
                r.IsLoose ? 0 : r.Slots.Max(s => s.TierNo!.Value), r.IsLoose ? 0 : r.Slots.Max(s => s.ColumnNo!.Value),
                shown.Count, shown.Count(s => !IsUnnumbered(s.SlotCode)), shown.Count(s => s.Status == "Occupied"), shown.Count(IsUsable),
                shown.GroupBy(s => states[s.SlotId].Phase).ToDictionary(g => g.Key, g => g.Count()));
        }).ToList();
        var inView = slots.Where(InView).ToList();
        return new BoxRackIndexResponse(capacity, ComputeLayoutVersion(slots), SuggestNextNumericSlot(slots), slots.Count(IsUsable), StatsOf(inView, states), racks);
    }

    /// <summary>Một trang sơ đồ, đếm theo kệ. Thứ tự kệ giống <see cref="RackIndexAsync"/> nên web tính được kệ nằm ở trang nào.</summary>
    public async Task<PagedResult<BoxRackResponse>> RackPageAsync(BoxRackPageQuery query, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var batch = await FilterBatchAsync(member.OperatorId, query.BatchCode, ct);
        var slots = await FarmSlotsAsync(member.OperatorId, ct);
        var usableFor = string.IsNullOrWhiteSpace(query.UsableFor) ? null : query.UsableFor.Trim();
        // Chỉ khi lọc theo Lô, trạng thái hoặc hộp trống mới cần trạng thái của cả trại; không thì chỉ tính cho các kệ của trang.
        var filtering = batch is not null || query.Phase is not null || usableFor is not null;
        var states = filtering ? await StatesAsync(member.OperatorId, slots, batch?.Id, ct) : null;
        bool Matches(PhysicalSlot s) => (batch is null || states![s.SlotId].BatchCode == batch.Value.Code) && (query.Phase is null || states![s.SlotId].Phase == query.Phase);

        var racks = GroupRacks(slots, states, batch?.Code)
            .Where(r => query.RowCode is null || r.RowCode == query.RowCode)
            .Where(r => !query.Loose || r.IsLoose)
            .Where(r => query.RackNo is null || r.RackNo == query.RackNo)
            .Where(r => !filtering || r.Slots.Any(Matches))
            .Where(r => usableFor is null || r.Slots.Any(s => IsUsableFor(s, states![s.SlotId], usableFor)))
            .ToList();
        var page = racks.Skip((int)Math.Min((long)(query.Page - 1) * query.PageSize, int.MaxValue)).Take(query.PageSize).ToList();
        var shown = page.SelectMany(r => r.Slots).ToList();
        states ??= await StatesAsync(member.OperatorId, shown, null, ct);
        var photos = await LatestPhotosAsync(shown.Select(s => s.SlotId), ct);
        return new PagedResult<BoxRackResponse>(
            page.Select(r => new BoxRackResponse(r.RowCode, r.RackNo, r.IsLoose,
                r.Slots.Select(s => ToItem(s, states[s.SlotId], photos.GetValueOrDefault(s.SlotId))).ToList())).ToList(),
            query.Page, query.PageSize, racks.Count);
    }

    /// <summary>Tìm hộp theo số trong cả trại: đúng số trước, chứa số sau; ưu tiên hộp thuộc trạng thái đang lọc.</summary>
    public async Task<BoxFindResponse> FindAsync(BoxFindQuery query, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var batch = await FilterBatchAsync(member.OperatorId, query.BatchCode, ct);
        var term = query.Code.Trim();
        var slots = await FarmSlotsAsync(member.OperatorId, ct);
        var states = await StatesAsync(member.OperatorId, slots, batch?.Id, ct);
        var hits = GroupRacks(slots, states, batch?.Code)
            .SelectMany(r => r.Slots.Select(s => (Rack: r, Slot: s, Code: PublicSlotCode(s.SlotCode))))
            .Where(x => x.Code is not null && x.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                && (batch is null || states[x.Slot.SlotId].BatchCode == batch.Value.Code))
            .OrderBy(x => query.Phase is null || states[x.Slot.SlotId].Phase == query.Phase ? 0 : 1)
            .ThenBy(x => x.Code!.Equals(term, StringComparison.OrdinalIgnoreCase) ? 0 : 1);
        return new BoxFindResponse(hits.Select(x => ToLocation(x.Rack, x.Slot, states[x.Slot.SlotId])).FirstOrDefault());
    }

    /// <summary>Hộp trống đã đánh số, chưa thuộc Lô nào, đứng ngay sau hộp đang chọn; hết trại thì quay lại từ đầu. Dùng khi thả cua liên tục.</summary>
    public async Task<BoxFindResponse> NextFreeAsync(long slotId, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var slots = await FarmSlotsAsync(member.OperatorId, ct);
        var ordered = GroupRacks(slots).SelectMany(r => r.Slots.Select(s => (Rack: r, Slot: s))).ToList();
        var at = ordered.FindIndex(x => x.Slot.SlotId == slotId);
        if (at < 0) throw new NotFoundException("box.not_found", "Không tìm thấy hộp này trong trại.");
        var states = await StatesAsync(member.OperatorId, slots, null, ct);
        return new BoxFindResponse(ordered.Skip(at + 1).Concat(ordered.Take(at))
            .Where(x => x.Slot.Status == "Available" && !IsUnnumbered(x.Slot.SlotCode) && states[x.Slot.SlotId].BatchCode is null)
            .Select(x => ToLocation(x.Rack, x.Slot, states[x.Slot.SlotId])).FirstOrDefault());
    }

    private static BoxLocationResponse ToLocation(RackGroup rack, PhysicalSlot slot, BoxState state)
        => new(slot.SlotId, slot.SlotCode, state.Phase, rack.RowCode, rack.RackNo, rack.IsLoose);

    /// <summary>Mọi số hộp đã dùng trong trại, chỉ là chuỗi số, để báo trùng ngay lúc gõ. Máy chủ vẫn kiểm tra lại khi lưu.</summary>
    public async Task<IReadOnlyList<string>> CodesAsync(CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        return await db.PhysicalSlots.AsNoTracking().Where(s => s.OperatorId == member.OperatorId && !s.SlotCode.StartsWith("~"))
            .OrderBy(s => s.SlotCode).Select(s => s.SlotCode).ToListAsync(ct);
    }
}
