using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Common.Paging;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace CrabShare.Api.Features.Boxes;

public sealed partial class BoxService(AppDbContext db, ICurrentUser me, TimeProvider clock)
{
    // Selling/Liquidating: cua đã phân hạng vẫn nằm trong hộp tới khi rời trại (quyết định 4A).
    private static readonly string[] ActiveHoldingStatuses = ["Sourcing", "Stocked", "InProduction", "Harvesting", "Selling", "Liquidating"];

    [GeneratedRegex(@"^[A-Za-z0-9 _-]{1,30}$")]
    private static partial Regex ValidSlotCodeRegex();

    public static bool IsUnnumbered(string slotCode) => slotCode.StartsWith('~');
    public static string? PublicSlotCode(string slotCode) => IsUnnumbered(slotCode) ? null : slotCode;

    private static string UnnumberedCode(long slotId, string? rowCode, short? rackNo, short? tierNo, short? columnNo)
    {
        if (!string.IsNullOrWhiteSpace(rowCode) && rackNo is > 0 && tierNo is > 0 && columnNo is > 0)
        {
            var candidate = $"~{rowCode.Trim()}-{rackNo.Value:D2}-{tierNo.Value:D2}-{columnNo.Value:D2}";
            if (candidate.Length <= 30) return candidate;
        }
        return $"~id-{slotId}";
    }

    private static string ComputeLayoutVersion(IReadOnlyList<PhysicalSlot> slots)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offset;
        foreach (var s in slots.OrderBy(x => x.SlotId))
        {
            void Mix(string? text)
            {
                if (text is null) { hash ^= 0xff; hash *= prime; return; }
                foreach (var ch in text) { hash ^= ch; hash *= prime; }
                hash ^= 0xfe; hash *= prime;
            }
            void MixNum(long v)
            {
                hash ^= (ulong)v;
                hash *= prime;
            }
            MixNum(s.SlotId);
            Mix(s.SlotCode);
            Mix(s.Status);
            Mix(s.RowCode);
            MixNum(s.RackNo ?? -1);
            Mix(s.RackName);
            MixNum(s.TierNo ?? -1);
            MixNum(s.ColumnNo ?? -1);
        }
        return $"{slots.Count}:{hash:x16}";
    }

    private static int SuggestNextNumericSlot(IReadOnlyList<PhysicalSlot> slots, string? prefix = null)
    {
        var p = prefix?.Trim() ?? "";
        var max = 0;
        foreach (var s in slots)
        {
            var code = PublicSlotCode(s.SlotCode);
            if (code is null) continue;
            if (!string.IsNullOrEmpty(p))
            {
                if (!code.StartsWith(p, StringComparison.OrdinalIgnoreCase)) continue;
                code = code[p.Length..];
            }
            if (code.Length > 0 && code.All(char.IsAsciiDigit) && int.TryParse(code, CultureInfo.InvariantCulture, out var n) && n > max)
                max = n;
        }
        return max + 1;
    }

    private async Task<OperatorMember> MemberAsync(bool write, CancellationToken ct)
    {
        var userId = me.UserId;
        var member = await db.OperatorMembers.AsNoTracking().Include(m => m.User)
            .SingleOrDefaultAsync(m => m.UserId == userId, ct);
        if (member is null || member.User.Status != "Active" || member.MemberRole is not ("Owner" or "Staff") ||
            !await db.AppUserRoles.AnyAsync(r => r.UserId == userId && r.RoleCode == Roles.OperatorMember, ct) ||
            (me.OperatorId is { } claimed && claimed != member.OperatorId))
            throw new ForbiddenException("box.access_denied", "Bạn không có quyền truy cập hộ nuôi này.");
        if (write && member.MemberRole != "Owner")
            throw new ForbiddenException("box.owner_required", "Chỉ chủ hộ nuôi được quản lý hộp.");
        return member;
    }

    public async Task<PagedResult<BoxResponse>> ListAsync(BoxListQuery query, PageQuery paging, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var boxes = db.PhysicalSlots.AsNoTracking()
            .Where(b => b.OperatorId == member.OperatorId && !b.SlotCode.StartsWith("~"));
        if (!string.IsNullOrEmpty(query.Status))
            boxes = boxes.Where(b => b.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.BatchCode))
        {
            var batchCode = query.BatchCode.Trim();
            boxes = boxes.Where(b => db.SlotAllocations.Any(a => a.SlotId == b.SlotId && a.ReleasedAt == null && a.Batch.BatchCode == batchCode
                && (a.Batch.Status == "InProduction" || a.Batch.Status == "Stocked" || a.Batch.Status == "Harvesting")));
        }
        foreach (var (word, _) in PagingExtensions.Words(query.Search))
        {
            // Gõ "15" là tìm hộp số 15, không phải mọi hộp của Lô có mã chứa 15.
            boxes = word.All(char.IsAsciiDigit) ? boxes.Where(b => b.SlotCode.Contains(word))
                : boxes.Where(b => b.SlotCode.Contains(word) || db.SlotAllocations.Any(a => a.SlotId == b.SlotId && a.ReleasedAt == null
                    && (a.Batch.BatchCode.Contains(word) || EF.Functions.Collate(a.Batch.Title, PagingExtensions.NoAccent).Contains(word))));
        }
        var assigned = boxes.Select(b => new
        {
            Slot = b,
            Allocation = db.SlotAllocations.Where(a => a.SlotId == b.SlotId && a.ReleasedAt == null
                && (a.Batch.Status == "InProduction" || a.Batch.Status == "Stocked" || a.Batch.Status == "Harvesting"))
                .OrderByDescending(a => a.AllocatedAt)
                .Select(a => new { a.BatchId, a.Batch.BatchCode, a.AllocatedAt }).FirstOrDefault(),
        });
        return await assigned.OrderBy(b => b.Slot.SlotCode).Select(b => new BoxResponse(b.Slot.SlotCode, b.Slot.Status,
            b.Slot.RowCode, b.Slot.RackNo, b.Slot.TierNo, b.Slot.ColumnNo,
            b.Allocation == null ? null : b.Allocation.BatchCode,
            b.Allocation == null ? null : db.Evidences.Where(e => e.SlotId == b.Slot.SlotId
                && e.BatchId == b.Allocation.BatchId && e.ReceivedAt >= b.Allocation.AllocatedAt
                && e.MediaType == "Photo" && (e.Source == "InAppCapture" || e.Source == "FarmApi"))
                .OrderByDescending(e => e.ReceivedAt).ThenByDescending(e => e.EvidenceRecordId)
                .Select(e => new BoxEvidenceResponse(e.EvidenceRecordId, e.ReceivedAt, e.ReviewStatus)).FirstOrDefault())).ToPagedAsync(paging, ct);
    }

    public async Task<BoxLayoutResponse> LayoutAsync(string? batchCode, CancellationToken ct)
    {
        var member = await MemberAsync(false, ct);
        var approvedCapacity = await db.Operators.AsNoTracking()
            .Where(o => o.OperatorId == member.OperatorId)
            .Select(o => o.ApprovedSlotCapacity)
            .SingleAsync(ct);

        long? filterBatchId = null;
        if (!string.IsNullOrWhiteSpace(batchCode))
        {
            var trimmed = batchCode.Trim();
            var batch = await db.Batches.AsNoTracking()
                .Where(b => b.OperatorId == member.OperatorId && b.BatchCode == trimmed)
                .Select(b => new { b.BatchId })
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException("batch.not_found", "Không tìm thấy Lô.");
            filterBatchId = batch.BatchId;
        }

        var slots = await db.PhysicalSlots.AsNoTracking()
            .Where(s => s.OperatorId == member.OperatorId)
            .ToListAsync(ct);

        var version = ComputeLayoutVersion(slots);
        if (slots.Count == 0)
            return new BoxLayoutResponse(approvedCapacity, version, new BoxLayoutStats(0, 0, 0, 0, 0, 0, 0, 0), []);

        var slotIds = slots.Select(s => s.SlotId).ToList();

        var allocations = await db.SlotAllocations.AsNoTracking()
            .Where(a => slotIds.Contains(a.SlotId) && a.ReleasedAt == null
                && ActiveHoldingStatuses.Contains(a.Batch.Status))
            .Select(a => new { a.SlotId, a.BatchId, a.Batch.BatchCode, a.AllocatedAt })
            .ToListAsync(ct);
        var allocMap = allocations
            .GroupBy(a => a.SlotId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.AllocatedAt).First());

        var openCrabs = await db.BoxAssignments.AsNoTracking()
            .Where(a => slotIds.Contains(a.SlotId) && a.LeftAt == null)
            .Join(db.CrabUnits, a => a.CrabUnitId, c => c.CrabUnitId, (a, c) => new
            {
                a.SlotId,
                a.BatchId,
                c.CrabUnitId,
                c.CrabCode,
                c.Condition,
                c.ReceivedWeightG,
                c.InventoryStatus,
                a.AssignedAt,
            })
            .Join(db.Batches, x => x.BatchId, b => b.BatchId, (x, b) => new
            {
                x.SlotId,
                x.BatchId,
                b.BatchCode,
                x.CrabUnitId,
                x.CrabCode,
                x.Condition,
                x.ReceivedWeightG,
                x.InventoryStatus,
                x.AssignedAt,
            })
            .ToDictionaryAsync(x => x.SlotId, ct);
        var pendingChecks = await HarvestQcGate.UnderVerification(db).AsNoTracking()
            .Where(i => db.Batches.Any(b => b.BatchId == i.BatchId && b.OperatorId == member.OperatorId))
            .ToDictionaryAsync(i => i.CrabUnitId!.Value, i => i.Kind, ct);

        var farmBatches = await db.Batches.AsNoTracking()
            .Where(b => b.OperatorId == member.OperatorId)
            .Select(b => new { b.BatchId, b.BatchCode, b.Status })
            .ToDictionaryAsync(b => b.BatchId, ct);
        var activeBatchIds = farmBatches.Values
            .Where(b => ActiveHoldingStatuses.Contains(b.Status))
            .Select(b => b.BatchId)
            .ToHashSet();

        // Cua đã chết chưa thả bù (thuộc Lô đang chọn hoặc các Lô đang hoạt động).
        var deadTargetBatchIds = filterBatchId is { } fb ? new HashSet<long> { fb } : activeBatchIds;
        var deadCrabIds = deadTargetBatchIds.Count == 0
            ? []
            : await db.CrabUnits.AsNoTracking()
                .Where(c => deadTargetBatchIds.Contains(c.BatchId)
                    && c.InventoryStatus == "Dead"
                    && !db.CrabUnits.Any(r => r.ReplacesCrabUnitId == c.CrabUnitId))
                .Select(c => new { c.CrabUnitId, c.CrabCode, c.BatchId })
                .ToListAsync(ct);

        var deadBySlot = new Dictionary<long, (string CrabCode, long BatchId, string BatchCode)>();
        if (deadCrabIds.Count > 0)
        {
            var deadIds = deadCrabIds.Select(d => d.CrabUnitId).ToList();
            var deadMeta = deadCrabIds.ToDictionary(d => d.CrabUnitId);
            var deadAssignments = await db.BoxAssignments.AsNoTracking()
                .Where(a => deadIds.Contains(a.CrabUnitId))
                .Select(a => new { a.CrabUnitId, a.SlotId, a.AssignedAt })
                .ToListAsync(ct);
            foreach (var g in deadAssignments.GroupBy(a => a.CrabUnitId))
            {
                var latest = g.OrderByDescending(x => x.AssignedAt).First();
                var meta = deadMeta[g.Key];
                deadBySlot[latest.SlotId] = (meta.CrabCode, meta.BatchId, farmBatches[meta.BatchId].BatchCode);
            }
        }

        // Hộp đã thu hoạch trong Lô đang chọn hoặc Lô đang hoạt động.
        var closedTargetBatchIds = filterBatchId is { } fb2 ? new HashSet<long> { fb2 } : activeBatchIds;
        var latestClosed = closedTargetBatchIds.Count == 0
            ? new Dictionary<long, (long SlotId, string? LeaveReason, DateTimeOffset AssignedAt, long BatchId)>()
            : (await db.BoxAssignments.AsNoTracking()
                .Where(a => slotIds.Contains(a.SlotId) && a.LeftAt != null && closedTargetBatchIds.Contains(a.BatchId))
                .Select(a => new { a.SlotId, a.LeaveReason, a.AssignedAt, a.BatchId })
                .ToListAsync(ct))
                .GroupBy(a => a.SlotId)
                .ToDictionary(
                    g => g.Key,
                    g =>
                    {
                        var x = g.OrderByDescending(i => i.AssignedAt).First();
                        return (x.SlotId, x.LeaveReason, x.AssignedAt, x.BatchId);
                    });

        // Ảnh mới nhất theo slot và allocation đang mở.
        var evidenceRows = await db.Evidences.AsNoTracking()
            .Where(e => e.SlotId != null && slotIds.Contains(e.SlotId.Value)
                && e.MediaType == "Photo" && (e.Source == "InAppCapture" || e.Source == "FarmApi"))
            .Select(e => new { SlotId = e.SlotId!.Value, e.BatchId, e.EvidenceRecordId, e.ReceivedAt, e.ReviewStatus })
            .ToListAsync(ct);
        var evidenceMap = new Dictionary<long, BoxEvidenceResponse>();
        foreach (var g in evidenceRows.GroupBy(e => e.SlotId))
        {
            if (!allocMap.TryGetValue(g.Key, out var alloc)) continue;
            var latest = g.Where(e => e.BatchId == alloc.BatchId && e.ReceivedAt >= alloc.AllocatedAt)
                .OrderByDescending(e => e.ReceivedAt)
                .ThenByDescending(e => e.EvidenceRecordId)
                .FirstOrDefault();
            if (latest is not null)
                evidenceMap[g.Key] = new BoxEvidenceResponse(latest.EvidenceRecordId, latest.ReceivedAt, latest.ReviewStatus);
        }

        var items = slots
            .OrderBy(s => s.RowCode ?? "~", StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.RackNo ?? short.MaxValue)
            .ThenBy(s => s.TierNo ?? short.MaxValue)
            .ThenBy(s => s.ColumnNo ?? short.MaxValue)
            .ThenBy(s => s.SlotCode, StringComparer.OrdinalIgnoreCase)
            .Select(s =>
            {
                var publicCode = PublicSlotCode(s.SlotCode);
                allocMap.TryGetValue(s.SlotId, out var alloc);
                openCrabs.TryGetValue(s.SlotId, out var crab);
                var hasDead = deadBySlot.TryGetValue(s.SlotId, out var dead);

                string phase;
                if (s.Status == "Maintenance")
                    phase = "Maintenance";
                else if (crab is not null)
                    phase = crab.InventoryStatus is "Graded" or "Allocated" ? "Graded" : "Growing";
                else if (hasDead)
                    phase = "Dead";
                else if (latestClosed.TryGetValue(s.SlotId, out var closed) && closed.LeaveReason == "Harvested" && (alloc is null || alloc.BatchId == closed.BatchId))
                    phase = "Harvested";
                else if (s.Status == "Occupied")
                    phase = "Growing";
                else if (publicCode is null)
                    phase = "Unnumbered";
                else
                    phase = "Empty";

                var itemBatchCode = crab?.BatchCode ?? alloc?.BatchCode ?? (hasDead ? dead.BatchCode : null);
                return new BoxLayoutItemResponse(
                    s.SlotId,
                    publicCode,
                    s.Status,
                    phase,
                    s.RowCode,
                    s.RackNo,
                    s.TierNo,
                    s.ColumnNo,
                    itemBatchCode,
                    crab?.CrabCode,
                    crab?.Condition,
                    crab?.ReceivedWeightG,
                    crab?.AssignedAt,
                    hasDead ? dead.CrabCode : null,
                    evidenceMap.GetValueOrDefault(s.SlotId),
                    s.RackName,
                    crab is null ? null : pendingChecks.GetValueOrDefault(crab.CrabUnitId));
            })
            .ToList();

        var stats = new BoxLayoutStats(
            Total: items.Count,
            Numbered: items.Count(i => i.SlotCode is not null),
            Unnumbered: items.Count(i => i.SlotCode is null),
            Occupied: items.Count(i => i.Status == "Occupied"),
            Available: items.Count(i => i.Status == "Available"),
            Maintenance: items.Count(i => i.Status == "Maintenance"),
            DeadWaitingRestock: items.Count(i => i.Phase == "Dead"),
            Harvested: items.Count(i => i.Phase == "Harvested"));

        return new BoxLayoutResponse(approvedCapacity, version, stats, items);
    }

    // Khóa hộ nuôi trước khi đếm sức chứa để hai yêu cầu tạo hộp không cùng vượt hạn mức.
    private Task<T> WriteAsync<T>(Func<Operator, Task<T>> action, CancellationToken ct)
        => db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var member = await MemberAsync(true, ct);
            var farm = await db.Operators.FromSqlInterpolated($"SELECT * FROM dbo.operator WITH (UPDLOCK, HOLDLOCK) WHERE operator_id = {member.OperatorId}")
                .AsNoTracking().SingleAsync(ct);
            if (farm.Status != "Approved")
                throw new BusinessRuleException("box.operator_not_approved", "Hộ nuôi cần được duyệt trước khi quản lý hộp.");
            var result = await action(farm);
            await transaction.CommitAsync(ct);
            return result;
        });

    private async Task EnsureCapacityAsync(Operator farm, long added, CancellationToken ct)
    {
        var count = await db.PhysicalSlots.CountAsync(b => b.OperatorId == farm.OperatorId, ct);
        if (count + added > farm.ApprovedSlotCapacity)
            throw new BusinessRuleException("box.over_capacity", "Tổng số hộp vượt sức chứa đã được duyệt.");
    }

    private async Task EnsureRacksNotLockedByRailCameraAsync(long operatorId, IEnumerable<short> rackNos, CancellationToken ct)
    {
        var rackCodes = rackNos.Where(r => r > 0).Distinct().Select(r => $"R{r:D2}").ToList();
        if (rackCodes.Count == 0) return;
        var locked = await db.Devices.AsNoTracking()
            .Where(d => d.OperatorId == operatorId && d.DeviceType == "RailCamera" && d.Status != "Removed" &&
                        d.ScopeRackCode != null && rackCodes.Contains(d.ScopeRackCode))
            .Select(d => new { d.DeviceCode, d.ScopeRackCode })
            .FirstOrDefaultAsync(ct);
        if (locked is not null)
            throw new BusinessRuleException("box.rack_locked_by_rail_camera",
                $"Dàn {locked.ScopeRackCode} đang gắn camera chạy dàn {locked.DeviceCode} nên không thể sửa số tầng, số cột hoặc thêm/xoá hộp. Vui lòng liên hệ Admin gỡ camera trước nếu cần thay đổi kết cấu dàn.");
    }

    private async Task EnsureNoBoundRailCameraAsync(long operatorId, CancellationToken ct)
    {
        var locked = await db.Devices.AsNoTracking()
            .Where(d => d.OperatorId == operatorId && d.DeviceType == "RailCamera" && d.Status != "Removed")
            .Select(d => new { d.DeviceCode, d.ScopeRackCode })
            .FirstOrDefaultAsync(ct);
        if (locked is not null)
            throw new BusinessRuleException("box.rack_locked_by_rail_camera",
                $"Dàn {locked.ScopeRackCode} đang gắn camera chạy dàn {locked.DeviceCode} nên không thể thay thế toàn bộ sơ đồ hộp. Vui lòng liên hệ Admin gỡ camera trước.");
    }

    private static void CheckConcurrency(string? expectedVersion, IReadOnlyList<PhysicalSlot> slots, int? suggestedStart = null)
    {
        if (string.IsNullOrWhiteSpace(expectedVersion)) return;
        var current = ComputeLayoutVersion(slots);
        if (!string.Equals(expectedVersion.Trim(), current, StringComparison.Ordinal))
        {
            var hint = suggestedStart is { } next ? $" Gợi ý bắt đầu từ số {next}." : "";
            throw new ConflictException("box.concurrency_conflict", $"Dữ liệu sơ đồ hộp đã thay đổi bởi thao tác khác. Vui lòng tải lại trang.{hint}");
        }
    }

    private async Task<HashSet<long>> SlotsWithHistoryAsync(long operatorId, IReadOnlyCollection<long> slotIds, CancellationToken ct)
    {
        var used = new HashSet<long>();
        if (slotIds.Count == 0) return used;
        foreach (var id in await db.SlotAllocations.Where(a => slotIds.Contains(a.SlotId)).Select(a => a.SlotId).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.InventoryEvents.Where(e => e.SlotId != null && slotIds.Contains(e.SlotId.Value)).Select(e => e.SlotId!.Value).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.BoxAssignments.Where(a => slotIds.Contains(a.SlotId)).Select(a => a.SlotId).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.Evidences.Where(e => e.SlotId != null && slotIds.Contains(e.SlotId.Value)).Select(e => e.SlotId!.Value).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.CaptureRequests.Where(c => slotIds.Contains(c.SlotId)).Select(c => c.SlotId).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.Devices.Where(d => d.OperatorId == operatorId && d.ScopeSlotId != null && slotIds.Contains(d.ScopeSlotId.Value)).Select(d => d.ScopeSlotId!.Value).Distinct().ToListAsync(ct)) used.Add(id);
        foreach (var id in await db.DeviceImages.Where(i => slotIds.Contains(i.SlotId)).Select(i => i.SlotId).Distinct().ToListAsync(ct)) used.Add(id);
        return used;
    }

    public Task<WizardBoxesResponse> WizardAsync(WizardBoxesRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var existing = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, existing, SuggestNextNumericSlot(existing, request.AutoNumber?.Prefix));

            if (existing.Count > 0 && request.Mode == "Create")
                throw new ConflictException("box.layout_exists", "Trại đã có hộp nuôi. Vui lòng chọn Thêm kệ mới hoặc Thay thế sơ đồ.");

            if (request.Mode == "Replace" && existing.Count > 0)
            {
                var existingIds = existing.Select(s => s.SlotId).ToList();
                var openAllocIds = await db.SlotAllocations
                    .Where(a => existingIds.Contains(a.SlotId) && a.ReleasedAt == null)
                    .Select(a => a.SlotId)
                    .ToListAsync(ct);
                var openCrabIds = await db.BoxAssignments
                    .Where(a => existingIds.Contains(a.SlotId) && a.LeftAt == null)
                    .Select(a => a.SlotId)
                    .ToListAsync(ct);
                var busySet = new HashSet<long>(openAllocIds);
                foreach (var id in openCrabIds) busySet.Add(id);
                var occupied = existing.Where(s => s.Status == "Occupied" || busySet.Contains(s.SlotId)).ToList();
                if (occupied.Count > 0)
                {
                    var sample = string.Join(", ", occupied.Take(10).Select(s => PublicSlotCode(s.SlotCode) ?? $"{s.RowCode}{s.RackNo}-T{s.TierNo}-C{s.ColumnNo}"));
                    throw new BusinessRuleException("box.occupied_cannot_replace", $"Không thể thay thế kệ khi có hộp đang nuôi cua hoặc thuộc Lô đang mở: {sample}.");
                }
                var historyIds = await SlotsWithHistoryAsync(farm.OperatorId, existingIds, ct);
                if (historyIds.Count > 0)
                    throw new BusinessRuleException("box.history_cannot_replace", "Một số hộp đã có lịch sử nuôi hoặc gắn thiết bị nên không thể xoá toàn bộ. Hãy chọn Thêm kệ mới.");

                await EnsureNoBoundRailCameraAsync(farm.OperatorId, ct);

                await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ExecuteDeleteAsync(ct);
                existing.Clear();
            }

            var plannedCells = GenerateWizardCells(request);
            await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, plannedCells.Select(c => c.RackNo), ct);
            if (existing.Count + plannedCells.Count > farm.ApprovedSlotCapacity)
                throw new BusinessRuleException("box.over_capacity", "Tổng số hộp vượt sức chứa đã được duyệt.");

            var existingCoords = new HashSet<(string Row, short Rack, short Tier, short Col)>(
                existing.Where(s => s.RowCode != null && s.RackNo != null && s.TierNo != null && s.ColumnNo != null)
                    .Select(s => (s.RowCode!.ToUpperInvariant(), s.RackNo!.Value, s.TierNo!.Value, s.ColumnNo!.Value)));
            var existingCodes = new HashSet<string>(existing.Select(s => s.SlotCode), StringComparer.OrdinalIgnoreCase);

            var duplicateCodes = new List<string>();
            foreach (var cell in plannedCells)
            {
                if (!existingCoords.Add((cell.RowCode.ToUpperInvariant(), cell.RackNo, cell.TierNo, cell.ColumnNo)))
                    throw new ConflictException("box.coordinate_taken", $"Vị trí Dãy {cell.RowCode} · Kệ {cell.RackNo} · Tầng {cell.TierNo} · Cột {cell.ColumnNo} đã tồn tại.");
                if (!existingCodes.Add(cell.SlotCode))
                    duplicateCodes.Add(cell.SlotCode);
            }
            if (duplicateCodes.Count > 0)
            {
                var sample = string.Join(", ", duplicateCodes.Take(10));
                var extra = duplicateCodes.Count > 10 ? $" và {duplicateCodes.Count - 10} số khác" : "";
                var suggested = SuggestNextNumericSlot(existing, request.AutoNumber?.Prefix);
                throw new ConflictException("box.duplicate", $"Số hộp bị trùng: {sample}{extra}. Gợi ý bắt đầu từ số {suggested}.");
            }

            await BulkInsertSlotsAsync(farm.OperatorId, plannedCells, clock.GetUtcNow(), ct);

            var updatedSlots = await db.PhysicalSlots.AsNoTracking().Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            return new WizardBoxesResponse(plannedCells.Count, updatedSlots.Count, ComputeLayoutVersion(updatedSlots));
        }, ct);

    private async Task BulkInsertSlotsAsync(long operatorId, IReadOnlyList<PlannedCell> cells, DateTimeOffset now, CancellationToken ct)
    {
        if (cells.Count == 0) return;
        using var table = new DataTable();
        table.Columns.Add("operator_id", typeof(long));
        table.Columns.Add("slot_code", typeof(string));
        table.Columns.Add("row_code", typeof(string));
        table.Columns.Add("rack_no", typeof(short));
        table.Columns.Add("rack_name", typeof(string));
        table.Columns.Add("tier_no", typeof(short));
        table.Columns.Add("column_no", typeof(short));
        table.Columns.Add("status", typeof(string));
        table.Columns.Add("created_at", typeof(DateTimeOffset));
        table.Columns.Add("updated_at", typeof(DateTimeOffset));

        foreach (var cell in cells)
        {
            table.Rows.Add(
                operatorId,
                cell.SlotCode,
                cell.RowCode,
                cell.RackNo,
                string.IsNullOrWhiteSpace(cell.RackName) ? DBNull.Value : cell.RackName.Trim(),
                cell.TierNo,
                cell.ColumnNo,
                "Available",
                now,
                now);
        }

        using var bulk = new SqlBulkCopy((SqlConnection)db.Database.GetDbConnection(), SqlBulkCopyOptions.CheckConstraints,
            (SqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
        {
            DestinationTableName = "dbo.physical_slot"
        };
        foreach (DataColumn column in table.Columns)
            bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
        await bulk.WriteToServerAsync(table, ct);
    }

    private sealed record PlannedCell(string RowCode, short RackNo, short TierNo, short ColumnNo, string SlotCode, string? RackName = null);

    private static List<PlannedCell> GenerateWizardCells(WizardBoxesRequest request)
    {
        var result = new List<PlannedCell>();
        var auto = request.AutoNumber;
        var counter = auto?.StartFrom ?? 1;

        string FormatNumber(int num, string prefix)
        {
            var digits = auto!.Width <= 1
                ? num.ToString(CultureInfo.InvariantCulture)
                : num.ToString($"D{auto.Width}", CultureInfo.InvariantCulture);
            var code = $"{prefix}{digits}";
            if (code.Length > 30)
                throw new BusinessRuleException("box.code_too_long", $"Mã hộp {code} vượt quá 30 ký tự.");
            return code;
        }

        string PrefixFor(string rowCode, short? rackNo)
        {
            if (auto is null) return "";
            var custom = auto.Prefix?.Trim() ?? "";
            return auto.Scope switch
            {
                "Row" => string.IsNullOrEmpty(custom) ? $"{rowCode}-" : $"{custom}{rowCode}-",
                "Rack" => string.IsNullOrEmpty(custom) ? $"{rowCode}{rackNo}-" : $"{custom}{rowCode}{rackNo}-",
                _ => custom,
            };
        }

        foreach (var row in request.Rows)
        {
            var rowCode = row.RowCode.Trim();
            var rackName = string.IsNullOrWhiteSpace(row.RackName) ? null : row.RackName.Trim();
            if (auto?.Scope == "Row") counter = auto.StartFrom;

            var racks = Enumerable.Range(row.StartRackNo, row.RackCount).Select(r => (short)r).ToList();
            var orderedRacks = auto?.Horizontal == "RightToLeft" ? racks.AsEnumerable().Reverse().ToList() : racks;
            var tiers = Enumerable.Range(1, row.TiersPerRack).Select(t => (short)t).ToList();
            var orderedTiers = auto?.Vertical == "BottomToTop" ? tiers : tiers.AsEnumerable().Reverse().ToList();
            var cols = Enumerable.Range(1, row.ColumnsPerTier).Select(c => (short)c).ToList();
            var orderedCols = auto?.Horizontal == "RightToLeft" ? cols.AsEnumerable().Reverse().ToList() : cols;

            if (auto is null)
            {
                foreach (var rackNo in racks)
                foreach (var tierNo in tiers)
                foreach (var colNo in cols)
                    result.Add(new PlannedCell(rowCode, rackNo, tierNo, colNo, UnnumberedCode(0, rowCode, rackNo, tierNo, colNo), rackName));
                continue;
            }

            if (auto.Scope == "Rack")
            {
                foreach (var rackNo in orderedRacks)
                {
                    counter = auto.StartFrom;
                    var prefix = PrefixFor(rowCode, rackNo);
                    if (auto.Order == "ColFirst")
                    {
                        foreach (var colNo in orderedCols)
                        foreach (var tierNo in orderedTiers)
                            result.Add(new PlannedCell(rowCode, rackNo, tierNo, colNo, FormatNumber(counter++, prefix), rackName));
                    }
                    else
                    {
                        foreach (var tierNo in orderedTiers)
                        foreach (var colNo in orderedCols)
                            result.Add(new PlannedCell(rowCode, rackNo, tierNo, colNo, FormatNumber(counter++, prefix), rackName));
                    }
                }
            }
            else
            {
                var prefix = PrefixFor(rowCode, null);
                if (auto.Order == "ColFirst")
                {
                    foreach (var rackNo in orderedRacks)
                    foreach (var colNo in orderedCols)
                    foreach (var tierNo in orderedTiers)
                        result.Add(new PlannedCell(rowCode, rackNo, tierNo, colNo, FormatNumber(counter++, prefix), rackName));
                }
                else
                {
                    // Ngang thông suốt cả dãy (giống kệ thật ngoài trại: hết hàng trên các kệ rồi xuống tầng dưới).
                    foreach (var tierNo in orderedTiers)
                    foreach (var rackNo in orderedRacks)
                    foreach (var colNo in orderedCols)
                        result.Add(new PlannedCell(rowCode, rackNo, tierNo, colNo, FormatNumber(counter++, prefix), rackName));
                }
            }
        }
        return result;
    }

    public Task<BulkUpdateBoxesResponse> RenameRackAsync(RenameRackRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var allSlots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, allSlots);

            var rowCode = request.RowCode.Trim();
            var targets = allSlots
                .Where(s => string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase) && s.RackNo == request.RackNo)
                .ToList();
            if (targets.Count == 0)
                throw new NotFoundException("box.rack_not_found", $"Không tìm thấy kệ {rowCode}{request.RackNo}.");

            var cleanName = string.IsNullOrWhiteSpace(request.RackName) ? null : request.RackName.Trim();
            var now = clock.GetUtcNow();
            var targetIds = targets.Select(t => t.SlotId).ToList();
            await db.PhysicalSlots
                .Where(s => s.OperatorId == farm.OperatorId && targetIds.Contains(s.SlotId))
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.RackName, cleanName).SetProperty(s => s.UpdatedAt, now), ct);

            foreach (var t in targets) t.RackName = cleanName;
            return new BulkUpdateBoxesResponse(targets.Count, ComputeLayoutVersion(allSlots));
        }, ct);

    public Task<WizardBoxesResponse> ResizeRackAsync(ResizeRackRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var allSlots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, allSlots);

            var rowCode = request.RowCode.Trim();
            var rackSlots = allSlots
                .Where(s => string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase) && s.RackNo == request.RackNo)
                .ToList();
            if (rackSlots.Count == 0)
                throw new NotFoundException("box.rack_not_found", $"Không tìm thấy kệ {rowCode}{request.RackNo}.");

            await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, [request.RackNo], ct);

            var rackIds = rackSlots.Select(s => s.SlotId).ToList();
            var openAllocSet = (await db.SlotAllocations
                .Where(a => rackIds.Contains(a.SlotId) && a.ReleasedAt == null)
                .Select(a => a.SlotId).ToListAsync(ct)).ToHashSet();
            var openCrabSet = (await db.BoxAssignments
                .Where(a => rackIds.Contains(a.SlotId) && a.LeftAt == null)
                .Select(a => a.SlotId).ToListAsync(ct)).ToHashSet();

            var occupied = rackSlots
                .Where(s => s.Status == "Occupied" || openAllocSet.Contains(s.SlotId) || openCrabSet.Contains(s.SlotId))
                .ToList();
            if (occupied.Count > 0)
            {
                var names = string.Join(", ", occupied.Take(10).Select(s => PublicSlotCode(s.SlotCode) ?? $"T{s.TierNo}·C{s.ColumnNo}"));
                throw new BusinessRuleException("box.rack_occupied_cannot_resize", $"Không thể sửa kích thước kệ vì đang có hộp nuôi cua hoặc thuộc Lô đang mở: {names}.");
            }

            var toRemove = rackSlots
                .Where(s => (s.TierNo ?? 0) > request.TiersPerRack || (s.ColumnNo ?? 0) > request.ColumnsPerTier)
                .ToList();
            if (toRemove.Count > 0)
            {
                var removeIds = toRemove.Select(s => s.SlotId).ToList();
                var history = await SlotsWithHistoryAsync(farm.OperatorId, removeIds, ct);
                if (history.Count > 0)
                {
                    var names = string.Join(", ", toRemove.Where(s => history.Contains(s.SlotId)).Take(10).Select(s => PublicSlotCode(s.SlotCode) ?? s.SlotCode));
                    throw new BusinessRuleException("box.has_history", $"Không thể thu nhỏ vì ô {names} đã có lịch sử nuôi hoặc gắn thiết bị.");
                }
                await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId && removeIds.Contains(s.SlotId)).ExecuteDeleteAsync(ct);
            }

            var remainingSlots = allSlots.Where(s => !toRemove.Any(r => r.SlotId == s.SlotId)).ToList();
            var keptRackCoords = remainingSlots
                .Where(s => string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase) && s.RackNo == request.RackNo && s.TierNo != null && s.ColumnNo != null)
                .Select(s => (s.TierNo!.Value, s.ColumnNo!.Value))
                .ToHashSet();

            var effectiveName = request.RackName is not null
                ? (string.IsNullOrWhiteSpace(request.RackName) ? null : request.RackName.Trim())
                : rackSlots.Select(s => s.RackName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

            var auto = request.AutoNumber ?? new WizardAutoNumberRequest
            {
                StartFrom = SuggestNextNumericSlot(remainingSlots),
                Width = 1,
                Scope = "Farm",
                Order = "RowFirst",
                Horizontal = "LeftToRight",
                Vertical = "TopToBottom",
            };

            var fullGrid = GenerateWizardCells(new WizardBoxesRequest
            {
                Mode = "Append",
                Rows = [new WizardRowRequest
                {
                    RowCode = rowCode,
                    RackCount = 1,
                    StartRackNo = request.RackNo,
                    TiersPerRack = request.TiersPerRack,
                    ColumnsPerTier = request.ColumnsPerTier,
                    RackName = effectiveName,
                }],
                AutoNumber = auto,
            });
            var addedCoords = fullGrid.Where(c => !keptRackCoords.Contains((c.TierNo, c.ColumnNo))).ToList();
            // Đánh số nối tiếp liên tục chỉ cho các ô mới mở rộng (không tạo khoảng trống số).
            var nextCounter = auto.StartFrom;
            var customPrefix = auto.Prefix?.Trim() ?? "";
            var toAdd = addedCoords.Select(c =>
            {
                var digits = auto.Width <= 1
                    ? nextCounter.ToString(CultureInfo.InvariantCulture)
                    : nextCounter.ToString($"D{auto.Width}", CultureInfo.InvariantCulture);
                nextCounter++;
                var code = $"{customPrefix}{digits}";
                if (code.Length > 30)
                    throw new BusinessRuleException("box.code_too_long", $"Mã hộp {code} vượt quá 30 ký tự.");
                return c with { SlotCode = code };
            }).ToList();
            if (remainingSlots.Count + toAdd.Count > farm.ApprovedSlotCapacity)
                throw new BusinessRuleException("box.over_capacity", "Tổng số hộp vượt sức chứa đã được duyệt.");

            var existingCodes = new HashSet<string>(remainingSlots.Select(s => s.SlotCode), StringComparer.OrdinalIgnoreCase);
            var dups = toAdd.Where(c => !existingCodes.Add(c.SlotCode)).Select(c => c.SlotCode).ToList();
            if (dups.Count > 0)
            {
                var sample = string.Join(", ", dups.Take(10));
                var suggested = SuggestNextNumericSlot(remainingSlots, auto.Prefix);
                throw new ConflictException("box.duplicate", $"Số hộp bị trùng khi mở rộng kệ: {sample}. Gợi ý bắt đầu từ số {suggested}.");
            }

            var now = clock.GetUtcNow();
            if (request.RackName is not null)
            {
                var keptIds = remainingSlots
                    .Where(s => string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase) && s.RackNo == request.RackNo)
                    .Select(s => s.SlotId).ToList();
                if (keptIds.Count > 0)
                    await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId && keptIds.Contains(s.SlotId))
                        .ExecuteUpdateAsync(u => u.SetProperty(s => s.RackName, effectiveName).SetProperty(s => s.UpdatedAt, now), ct);
            }

            await BulkInsertSlotsAsync(farm.OperatorId, toAdd, now, ct);

            var updatedSlots = await db.PhysicalSlots.AsNoTracking().Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            return new WizardBoxesResponse(toAdd.Count, updatedSlots.Count, ComputeLayoutVersion(updatedSlots));
        }, ct);

    /// <summary>Kệ dựng trước khi có giới hạn vẫn dùng hết khung cũ, nhưng không kệ nào được nới quá giới hạn.</summary>
    private static void EnsureRackNotGrownPastLimit(short? tier, short? column, IReadOnlyList<PhysicalSlot> rack)
    {
        if ((tier > BoxLimits.MaxTiers && !rack.Any(s => s.TierNo >= tier)) || (column > BoxLimits.MaxColumns && !rack.Any(s => s.ColumnNo >= column)))
            throw new BusinessRuleException("box.rack_too_large",
                $"Mỗi kệ tối đa {BoxLimits.MaxTiers} tầng, mỗi tầng {BoxLimits.MaxColumns} hộp. Hãy đặt hộp sang kệ khác.");
    }

    public Task<BulkUpdateBoxesResponse> AssignPositionAsync(long slotId, AssignBoxPositionRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var allSlots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, allSlots);

            var target = allSlots.SingleOrDefault(s => s.SlotId == slotId)
                ?? throw new NotFoundException("box.not_found", $"Không tìm thấy hộp #{slotId} trong trại.");

            await EnsureRacksNotLockedByRailCameraAsync(
                farm.OperatorId,
                target.RackNo is { } oldRack ? [oldRack, request.RackNo] : [request.RackNo],
                ct);

            var rowCode = request.RowCode.Trim();
            var taken = allSlots.FirstOrDefault(s =>
                s.SlotId != slotId &&
                string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase) &&
                s.RackNo == request.RackNo &&
                s.TierNo == request.TierNo &&
                s.ColumnNo == request.ColumnNo);
            if (taken is not null)
                throw new ConflictException("box.coordinate_taken", $"Vị trí Kệ {request.RackNo} · Tầng {request.TierNo} · Cột {request.ColumnNo} đã có hộp {PublicSlotCode(taken.SlotCode) ?? "trống"}.");

            var rack = allSlots.Where(s => s.SlotId != slotId && s.RackNo == request.RackNo &&
                string.Equals(s.RowCode, rowCode, StringComparison.OrdinalIgnoreCase)).ToList();
            EnsureRackNotGrownPastLimit(request.TierNo, request.ColumnNo, rack);
            var inheritedName = rack.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.RackName))?.RackName;

            var now = clock.GetUtcNow();
            await db.PhysicalSlots
                .Where(s => s.OperatorId == farm.OperatorId && s.SlotId == slotId)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(s => s.RowCode, rowCode)
                    .SetProperty(s => s.RackNo, request.RackNo)
                    .SetProperty(s => s.RackName, inheritedName)
                    .SetProperty(s => s.TierNo, request.TierNo)
                    .SetProperty(s => s.ColumnNo, request.ColumnNo)
                    .SetProperty(s => s.UpdatedAt, now), ct);

            target.RowCode = rowCode;
            target.RackNo = request.RackNo;
            target.RackName = inheritedName;
            target.TierNo = request.TierNo;
            target.ColumnNo = request.ColumnNo;
            return new BulkUpdateBoxesResponse(1, ComputeLayoutVersion(allSlots));
        }, ct);

    public Task<BulkUpdateBoxesResponse> BulkUpdateAsync(BulkUpdateBoxesRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var allSlots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, allSlots);

            var byId = allSlots.ToDictionary(s => s.SlotId);
            foreach (var patch in request.Updates)
            {
                if (!byId.ContainsKey(patch.SlotId))
                    throw new NotFoundException("box.not_found", $"Không tìm thấy ô #{patch.SlotId} trong trại.");
            }

            var targetIds = request.Updates.Select(u => u.SlotId).ToList();
            var openAllocSet = (await db.SlotAllocations
                .Where(a => targetIds.Contains(a.SlotId) && a.ReleasedAt == null)
                .Select(a => a.SlotId)
                .ToListAsync(ct)).ToHashSet();
            var openCrabSet = (await db.BoxAssignments
                .Where(a => targetIds.Contains(a.SlotId) && a.LeftAt == null)
                .Select(a => a.SlotId)
                .ToListAsync(ct)).ToHashSet();

            var finalCodes = allSlots.ToDictionary(s => s.SlotId, s => s.SlotCode);
            var changedCodeSlots = new List<PhysicalSlot>();
            var clearedRackNos = new List<short>();
            var updatedSlots = new List<PhysicalSlot>();
            var now = clock.GetUtcNow();

            foreach (var patch in request.Updates)
            {
                var slot = byId[patch.SlotId];
                var inUse = slot.Status == "Occupied" || openAllocSet.Contains(slot.SlotId) || openCrabSet.Contains(slot.SlotId);

                if (patch.Status is { } nextStatus && nextStatus != slot.Status)
                {
                    if (inUse)
                        throw new BusinessRuleException("box.in_use", $"Hộp {PublicSlotCode(slot.SlotCode) ?? slot.SlotCode} đang nuôi cua hoặc thuộc Lô đang mở, không thể đổi trạng thái.");
                    slot.Status = nextStatus;
                }

                if (patch.UpdateSlotCode)
                {
                    var trimmed = patch.SlotCode?.Trim();
                    string nextCode;
                    if (string.IsNullOrEmpty(trimmed))
                    {
                        if (inUse)
                            throw new BusinessRuleException("box.in_use", $"Hộp {PublicSlotCode(slot.SlotCode) ?? slot.SlotCode} đang có cua hoặc thuộc Lô đang mở, không thể xoá số hộp.");
                        if (slot.RackNo is { } rNo) clearedRackNos.Add(rNo);
                        nextCode = UnnumberedCode(slot.SlotId, slot.RowCode, slot.RackNo, slot.TierNo, slot.ColumnNo);
                    }
                    else
                    {
                        if (!ValidSlotCodeRegex().IsMatch(trimmed))
                            throw new BusinessRuleException("box.invalid_code", $"Số hộp '{trimmed}' chỉ được dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).");
                        nextCode = trimmed;
                    }

                    if (!string.Equals(slot.SlotCode, nextCode, StringComparison.Ordinal))
                    {
                        if (inUse && !request.ConfirmOccupiedRename)
                            throw new BusinessRuleException("box.occupied_rename_confirm",
                                $"Hộp {PublicSlotCode(slot.SlotCode) ?? slot.SlotCode} đang có cua. Vui lòng xác nhận rõ trước khi đổi số hộp.");
                        finalCodes[slot.SlotId] = nextCode;
                        changedCodeSlots.Add(slot);
                    }
                }

                slot.UpdatedAt = now;
                updatedSlots.Add(slot);
            }

            if (clearedRackNos.Count > 0)
                await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, clearedRackNos, ct);

            // Kiểm tra trùng số hộp trên toàn trại sau khi áp dụng mọi thay đổi.
            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var code in finalCodes.Values)
            {
                if (!seenCodes.Add(code))
                    throw new ConflictException("box.duplicate", $"Số hộp {code} bị trùng trong cùng trại.");
            }

            // Pha 1: đổi tạm các ô có thay đổi mã để tránh xung đột ux_slot_code khi hoán đổi/dịch dãy số.
            if (changedCodeSlots.Count > 0)
            {
                foreach (var slot in changedCodeSlots)
                    slot.SlotCode = $"~tmp-{slot.SlotId}";
                await db.SaveChangesAsync(ct);

                foreach (var slot in changedCodeSlots)
                    slot.SlotCode = finalCodes[slot.SlotId];
            }

            await db.SaveChangesAsync(ct);
            return new BulkUpdateBoxesResponse(updatedSlots.Count, ComputeLayoutVersion(allSlots));
        }, ct);

    public Task<RemoveBoxesResponse> RemoveAsync(RemoveBoxesRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            var allSlots = await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId).ToListAsync(ct);
            CheckConcurrency(request.ExpectedLayoutVersion, allSlots);

            var targetIds = request.SlotIds.Distinct().ToList();
            var byId = allSlots.ToDictionary(s => s.SlotId);
            var targets = new List<PhysicalSlot>(targetIds.Count);
            foreach (var id in targetIds)
            {
                if (!byId.TryGetValue(id, out var slot))
                    throw new NotFoundException("box.not_found", $"Không tìm thấy ô #{id} trong trại.");
                targets.Add(slot);
            }

            var targetRackNos = targets.Where(s => s.RackNo.HasValue).Select(s => s.RackNo!.Value).ToList();
            if (targetRackNos.Count > 0)
                await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, targetRackNos, ct);

            var openAllocSet = (await db.SlotAllocations
                .Where(a => targetIds.Contains(a.SlotId) && a.ReleasedAt == null)
                .Select(a => a.SlotId)
                .ToListAsync(ct)).ToHashSet();
            var openCrabSet = (await db.BoxAssignments
                .Where(a => targetIds.Contains(a.SlotId) && a.LeftAt == null)
                .Select(a => a.SlotId)
                .ToListAsync(ct)).ToHashSet();

            var busy = targets.Where(s => s.Status == "Occupied" || openAllocSet.Contains(s.SlotId) || openCrabSet.Contains(s.SlotId)).ToList();
            if (busy.Count > 0)
            {
                var names = string.Join(", ", busy.Take(10).Select(s => PublicSlotCode(s.SlotCode) ?? $"{s.RowCode}{s.RackNo}-T{s.TierNo}-C{s.ColumnNo}"));
                throw new BusinessRuleException("box.in_use", $"Không thể xoá vì giàn/ô đang có Lô cua vận hành: {names}.");
            }

            var history = await SlotsWithHistoryAsync(farm.OperatorId, targetIds, ct);
            if (history.Count > 0)
            {
                var names = string.Join(", ", targets.Where(s => history.Contains(s.SlotId)).Take(10).Select(s => PublicSlotCode(s.SlotCode) ?? s.SlotCode));
                throw new BusinessRuleException("box.has_history", $"Ô {names} đã có lịch sử nuôi hoặc gắn thiết bị nên không thể xoá vĩnh viễn; hãy chuyển sang Bảo trì.");
            }

            await db.PhysicalSlots.Where(s => s.OperatorId == farm.OperatorId && targetIds.Contains(s.SlotId)).ExecuteDeleteAsync(ct);
            var remaining = allSlots.Where(s => !targetIds.Contains(s.SlotId)).ToList();
            return new RemoveBoxesResponse(targets.Count, ComputeLayoutVersion(remaining));
        }, ct);

    public Task<BoxRangeResponse> CreateRangeAsync(BoxRangeRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            if (request.RackNo is { } lockedRack)
                await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, [lockedRack], ct);
            var count = (long)request.To - request.From + 1;
            await EnsureCapacityAsync(farm, count, ct);
            var existing = await db.PhysicalSlots.Where(b => b.OperatorId == farm.OperatorId).Select(b => b.SlotCode).ToListAsync(ct);
            var codes = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            var now = clock.GetUtcNow();
            var rowCode = string.IsNullOrWhiteSpace(request.RowCode) ? (object)DBNull.Value : request.RowCode.Trim();
            var rackNo = request.RackNo is { } rack ? (object)rack : DBNull.Value;
            using var table = new DataTable();
            table.Columns.Add("operator_id", typeof(long));
            table.Columns.Add("slot_code", typeof(string));
            table.Columns.Add("row_code", typeof(string));
            table.Columns.Add("rack_no", typeof(short));
            table.Columns.Add("tier_no", typeof(short));
            table.Columns.Add("column_no", typeof(short));
            table.Columns.Add("status", typeof(string));
            table.Columns.Add("created_at", typeof(DateTimeOffset));
            table.Columns.Add("updated_at", typeof(DateTimeOffset));
            string Code(long value) => value.ToString($"D{request.Width}", CultureInfo.InvariantCulture);
            for (long value = request.From; value <= request.To; value++)
            {
                var code = Code(value);
                if (!codes.Add(code))
                    throw new ConflictException("box.duplicate", $"Hộp {code} đã tồn tại.");
                var index = value - request.From;
                object tierNo = request.ColumnsPerTier is { } cols && cols > 0 ? (short)Math.Min(short.MaxValue, index / cols + 1) : DBNull.Value;
                object colNo = request.ColumnsPerTier is { } cols2 && cols2 > 0 ? (short)(index % cols2 + 1) : DBNull.Value;
                table.Rows.Add(farm.OperatorId, code, rowCode, rackNo, tierNo, colNo, "Available", now, now);
            }
            // Gửi cả bảng một lần để tạo nhiều hộp nhanh; DB vẫn kiểm tra các ràng buộc dữ liệu.
            using var bulk = new SqlBulkCopy((SqlConnection)db.Database.GetDbConnection(), SqlBulkCopyOptions.CheckConstraints,
                (SqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction())
            {
                DestinationTableName = "dbo.physical_slot"
            };
            foreach (DataColumn column in table.Columns)
                bulk.ColumnMappings.Add(column.ColumnName, column.ColumnName);
            await bulk.WriteToServerAsync(table, ct);
            return new BoxRangeResponse((int)count, Code(request.From), Code(request.To));
        }, ct);

    public Task<BoxResponse> CreateAsync(CreateBoxRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            if (request.RackNo is { } lockedRack)
                await EnsureRacksNotLockedByRailCameraAsync(farm.OperatorId, [lockedRack], ct);
            var code = request.SlotCode.Trim();
            var rowCode = string.IsNullOrWhiteSpace(request.RowCode) ? null : request.RowCode.Trim();
            if (await db.PhysicalSlots.AnyAsync(b => b.OperatorId == farm.OperatorId && b.SlotCode == code, ct))
                throw new ConflictException("box.duplicate", "Số hộp đã tồn tại.");
            if (rowCode is not null && request.RackNo is { } r && request.TierNo is { } t && request.ColumnNo is { } c &&
                await db.PhysicalSlots.AnyAsync(b => b.OperatorId == farm.OperatorId && b.RowCode == rowCode && b.RackNo == r && b.TierNo == t && b.ColumnNo == c, ct))
                throw new ConflictException("box.coordinate_taken", "Vị trí dãy/kệ/tầng/cột này đã có hộp.");
            EnsureRackNotGrownPastLimit(request.TierNo, request.ColumnNo, await db.PhysicalSlots.AsNoTracking()
                .Where(b => b.OperatorId == farm.OperatorId && b.RowCode == rowCode && b.RackNo == request.RackNo).ToListAsync(ct));
            await EnsureCapacityAsync(farm, 1, ct);
            var now = clock.GetUtcNow();
            // Nội suy SQL này được EF chuyển thành tham số; không ghép trực tiếp dữ liệu người dùng vào lệnh.
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO dbo.physical_slot (operator_id, slot_code, row_code, rack_no, tier_no, column_no, status, created_at, updated_at) VALUES ({farm.OperatorId}, {code}, {rowCode}, {request.RackNo}, {request.TierNo}, {request.ColumnNo}, 'Available', {now}, {now})", ct);
            return new BoxResponse(code, "Available", rowCode, request.RackNo, request.TierNo, request.ColumnNo);
        }, ct);

    public Task<BoxResponse> UpdateAsync(string slotCode, UpdateBoxRequest request, CancellationToken ct)
        => WriteAsync(async farm =>
        {
            if (slotCode.StartsWith('~'))
                throw new NotFoundException("box.not_found", "Không tìm thấy hộp nuôi.");
            var box = await db.PhysicalSlots.AsNoTracking().SingleOrDefaultAsync(b => b.OperatorId == farm.OperatorId && b.SlotCode == slotCode, ct)
                ?? throw new NotFoundException("box.not_found", "Không tìm thấy hộp nuôi.");
            var changed = await db.PhysicalSlots.Where(b => b.SlotId == box.SlotId &&
                    (b.Status == "Available" || b.Status == "Maintenance") &&
                    !db.SlotAllocations.Any(a => a.SlotId == b.SlotId && a.ReleasedAt == null))
                .ExecuteUpdateAsync(s => s.SetProperty(b => b.Status, request.Status).SetProperty(b => b.UpdatedAt, clock.GetUtcNow()), ct);
            if (changed == 0)
                throw new BusinessRuleException("box.in_use", "Hộp đang nuôi không thể đổi trạng thái bảo trì.");
            return new BoxResponse(box.SlotCode, request.Status, box.RowCode, box.RackNo, box.TierNo, box.ColumnNo);
        }, ct);
}
