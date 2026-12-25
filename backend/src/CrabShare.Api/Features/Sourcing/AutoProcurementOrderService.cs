using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Features.Batches;
using CrabShare.Api.Features.Parties;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using CrabShare.Api.Common.Parameters;
using CrabShare.Api.Features.Quality;

namespace CrabShare.Api.Features.Sourcing;

/// <summary>
/// Tự động sinh đúng một đơn mua nguồn nội bộ ở trạng thái <c>AwaitingSchedule</c> ngay khi Lô P (V2)
/// chốt vốn thành công trong cùng giao dịch của <see cref="Features.Funding.FundingCloseService"/>.
/// Không giữ lịch QC, không tạo phiếu nhận, không phát sinh công nợ hay thông báo lúc chốt vốn.
/// </summary>
public sealed class AutoProcurementOrderService(AppDbContext db, IAuditLog audit, PartyDirectory parties, PlatformParameters parameters)
{
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task<ProcurementOrder?> EnsureAutoProcurementOrderInTxAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (batch.BatchMode != "P" || !batch.IsSingleSupplierV2() || batch.Status != "Sourcing")
            return null;
        if (batch.FundedQuantity is not { } funded || funded <= 0)
            return null;

        var existing = await db.ProcurementOrders
            .FirstOrDefaultAsync(p => p.BatchId == batch.BatchId && p.SourcingTermsVersion == 2, ct);
        if (existing is not null)
        {
            if (existing.BatchId != batch.BatchId)
                throw new BusinessRuleException("sourcing.po_batch_mismatch", "Đơn mua nguồn hiện có không khớp với Lô đang chốt.");
            if (existing.Status != "Cancelled")
                await parties.AddParticipantAsync(batch.BatchId, existing.SupplierPartyId, ParticipantRoles.Supplier, ct);
            return existing;
        }

        var lockedCost = await db.StandardCostVersions
            .Include(v => v.StandardCostItems)
            .SingleOrDefaultAsync(v => v.BatchId == batch.BatchId && v.Status == "Locked", ct)
            ?? throw new BusinessRuleException("sourcing.locked_cost_missing", "Lô chưa có kế hoạch chi phí đã khoá.");

        var seedItem = lockedCost.StandardCostItems.SingleOrDefault(i => i.Category == "Seed")
            ?? throw new BusinessRuleException("sourcing.locked_seed_missing", "Không tìm thấy dòng cua đầu vào đã khoá.");

        var unitPrice = (long)decimal.Round(lockedCost.SupplierPricePerKg ?? seedItem.UnitPrice, 0, MidpointRounding.AwayFromZero);
        var minG = lockedCost.InputMinWeightG ?? batch.InputMinWeightG;
        var maxG = lockedCost.InputMaxWeightG ?? batch.InputMaxWeightG;
        var repWindow = lockedCost.SupplierReplacementWindowHours ?? batch.SupplierReplacementWindowHours ?? 24;
        var creditDays = lockedCost.SupplierCreditDays ?? batch.SupplierCreditDays ?? 7;

        if (batch.SupplierPartyId is not { } supplierId || unitPrice <= 0 || minG is not > 0 || maxG is not > 0 || creditDays <= 0 || repWindow <= 0)
        {
            throw new BusinessRuleException(
                "sourcing.locked_terms_incomplete",
                "Điều khoản nguồn cua đã khoá chưa đầy đủ để tự tạo đơn mua nguồn.");
        }

        var orderedOn = DateOnly.FromDateTime(now.ToOffset(VietnamOffset).DateTime);
        var po = new ProcurementOrder
        {
            PoNo = Codes.New("PO", 10),
            BatchId = batch.BatchId,
            SupplierPartyId = supplierId,
            OrderedOn = orderedOn,
            AgreedSpec = $"{batch.CrabType} · {minG}–{maxG} g/con",
            Quantity = funded,
            UnitPrice = unitPrice,
            ExpectedDeliveryDate = batch.ExpectedReceiptDate,
            CreditDays = creditDays,
            AgreementRef = null,
            PaymentTerms = batch.UsesUnifiedPayablePolicy()
                ? batch.PaysSupplierDirectly()
                    ? "CrabShare trả thẳng trong 24 giờ sau khi QC nhận xong cua cả lô"
                    : $"Mua chịu {creditDays} ngày sau khi hoàn tất nghiệm thu đầu vào cả lô"
                : $"Mua chịu {creditDays} ngày sau nghiệm thu từng phiếu",
            PayablePolicyVersion = batch.UsesUnifiedPayablePolicy() ? (byte)2 : (byte)1,
            DueDateStatus = batch.UsesUnifiedPayablePolicy() ? "Provisional" : null,
            PlannedUnitPrice = unitPrice,
            MinWeightG = minG,
            MaxWeightG = maxG,
            SourcingTermsVersion = 2,
            TermsVersionNo = batch.SupplierTermsVersion,
            ReplacementWindowHours = repWindow,
            ShortageIncidentStatus = "None",
            CreationSource = "FundingClose",
            ScheduleVersion = 0,
            ScheduleStatus = null,
            Status = "AwaitingSchedule",
            CreatedBy = null,
            CreatedAt = now,
            UpdatedAt = now,
        };

        if (batch.ProcScheduleHours is { } hours && batch.ProcDeliveryDays is { } days && batch.ProcExtensionDays is { } extra)
        {
            var start = InitialProcurement.TruncateToMs(batch.SourcingStartedAt ?? now);
            var d7 = start.AddHours(days * 24);
            var d10 = start.AddHours((days + extra) * 24);
            po.OriginalInitialDeliveryDueAt = d7;
            po.InitialDeliveryDueAt = d7;
            po.ExtensionLimitAt = d10;

            var maxAllowedDate = DateOnly.FromDateTime(d7.ToOffset(VietnamOffset).DateTime);
            var hasSlotWithinD7 = po.ExpectedDeliveryDate is { } expDate &&
                                  QcScheduleSlots.All.Any(s => !QcScheduleSlots.ExceedsDeadline(expDate, s.Code, d7));
            if (po.ExpectedDeliveryDate is { } origDate && (!hasSlotWithinD7 || origDate > maxAllowedDate))
            {
                var hasPreorders = await db.SalesOrders.AsNoTracking()
                    .AnyAsync(o => o.BatchId == batch.BatchId && o.OrderType == "PreOrder" && o.Status != "Cancelled" && o.Status != "Refunded", ct);
                if (!hasPreorders)
                {
                    var leadDays = Math.Min(Math.Max((int)batch.SourcingLeadDays, 1), Math.Max(1, days - 1));
                    var aligned = orderedOn.AddDays(leadDays);
                    if (aligned > maxAllowedDate) aligned = maxAllowedDate;
                    if (batch.SupplierPriceValidUntil is { } vu && vu >= orderedOn && aligned > vu) aligned = vu;
                    if (aligned >= orderedOn && QcScheduleSlots.All.Any(s => !QcScheduleSlots.ExceedsDeadline(aligned, s.Code, d7)))
                    {
                        po.OriginalExpectedDeliveryDate ??= origDate;
                        po.ExpectedDeliveryDate = aligned;
                        batch.ExpectedReceiptDate = aligned;
                    }
                }
            }

            var settings = await QcResponsePolicy.ReadSettingsAsync(parameters, ct);
            po.ScheduleDueAt = InitialProcurement.ScheduleDeadline(start, hours, po.ExpectedDeliveryDate, d7, settings);
            if (po.ScheduleDueAt is null)
            {
                var reviewHours = batch.ProcAdminReviewHours ?? 24;
                po.ProcurementCaseStatus = "ScheduleAssistance";
                po.ProcurementCaseAt = now;
                po.ProcurementReviewDueAt = now.AddHours(reviewHours);
                po.ProcurementBlockedReason = "Không còn ca nhận/QC khả thi trong hạn giao lần đầu theo ngày dự kiến.";
            }
        }
        db.ProcurementOrders.Add(po);
        await parties.AddParticipantAsync(batch.BatchId, supplierId, ParticipantRoles.Supplier, ct);
        await db.SaveChangesAsync(ct);

        db.ProcurementTermsHistories.Add(new ProcurementTermsHistory
        {
            PoId = po.SupplyRecordId,
            BatchId = batch.BatchId,
            TermsVersionNo = po.TermsVersionNo ?? 1,
            SupplierPartyId = po.SupplierPartyId,
            UnitPrice = po.UnitPrice,
            CreditDays = creditDays,
            ReplacementWindowHours = repWindow,
            MinWeightG = minG,
            MaxWeightG = maxG,
            PriceValidUntil = batch.SupplierPriceValidUntil,
            AgreementDocId = batch.SupplierAgreementDocId,
            Reason = "Điều khoản gốc tự động khởi tạo khi chốt vốn",
            EffectiveAt = now,
            IsActive = true,
        });
        await db.SaveChangesAsync(ct);

        await audit.WriteAsync(
            "procurement_order",
            po.SupplyRecordId,
            "auto_create_v2",
            null,
            new
            {
                po.PoNo,
                batch.BatchCode,
                po.SupplierPartyId,
                po.Quantity,
                po.UnitPrice,
                po.CreditDays,
                po.ReplacementWindowHours,
                po.MinWeightG,
                po.MaxWeightG,
                po.TermsVersionNo,
                po.ExpectedDeliveryDate,
                po.Status,
                po.CreationSource,
            },
            now,
            ct);

        return po;
    }
}
