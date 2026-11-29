using System.Globalization;
using System.Net;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Email;

public interface IWorkflowEmailNotifier
{
    Task NotifyBatchFundingClosedAsync(long batchId, string batchCode, long operatorId, bool opened, decimal totalCapital,
        int fundedQuantity, string? cancelReason, CancellationToken ct);

    Task NotifyDisbursementToInvestorsAsync(long batchId, string batchCode, decimal amount, string reference, CancellationToken ct);

    Task NotifySettlementProposedAsync(long settlementId, long batchId, string batchCode, long operatorId, decimal revenuePool,
        DateTimeOffset? feedbackDeadline, CancellationToken ct);

    Task NotifyBatchReviewedAsync(long operatorId, string batchCode, string decision, string? newStatus, string? reason, CancellationToken ct);

    Task NotifyOperatorReviewedAsync(long operatorId, string legalName, string action, int? approvedCapacity, string? reason, CancellationToken ct);

    Task NotifyPreorderDepositedToOperatorAsync(long orderId, string batchCode, long amount, string referenceCode, CancellationToken ct);

    Task NotifyEvidenceReviewedAsync(long evidenceId, long operatorId, string batchCode, string reviewStatus, string note, CancellationToken ct);

    Task NotifyIncomingInspectionCompletedAsync(long operatorId, string batchCode, string receiptNo, int acceptedCount, int rejectedCount,
        long acceptedWeightG, CancellationToken ct);

    Task NotifyBatchStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct);

    Task NotifyQcAssignedAsync(long qcUserId, string assignmentKind, string batchCode, string targetSummary, string? detail, CancellationToken ct);

    Task NotifyShipmentDispatchedAsync(long customerId, string orderNo, string shipmentNo, string batchCode, int totalCrabs,
        decimal totalKg, CancellationToken ct);

    Task NotifyReceiptRecordedForAcceptanceAsync(long customerId, string orderNo, string shipmentNo, string batchCode, int acceptedCrabs,
        decimal acceptedKg, CancellationToken ct);

    Task NotifyClaimUpdatedAsync(long customerId, long? operatorId, string claimNo, string orderNo, string stage, bool accepted,
        decimal? refundAmount, string note, CancellationToken ct);
}

/// <summary>
/// Gửi email thông báo cho các sự kiện nghiệp vụ chính trên toàn nền tảng CrabShare.
/// Mọi lời gọi phải đặt SAU KHI transaction DB đã commit và lỗi SMTP không bao giờ làm hỏng nghiệp vụ chính.
/// </summary>
public sealed class WorkflowEmailNotifier(
    AppDbContext db,
    IEmailSender email,
    IOptions<EmailOptions> options,
    ILogger<WorkflowEmailNotifier> log) : IWorkflowEmailNotifier
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task NotifyBatchFundingClosedAsync(long batchId, string batchCode, long operatorId, bool opened, decimal totalCapital,
        int fundedQuantity, string? cancelReason, CancellationToken ct)
    {
        try
        {
            var money = FormatVnd(totalCapital);
            var owner = await OwnerEmailAsync(operatorId, ct);
            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: !opened, ct);

            if (opened)
            {
                if (owner is not null)
                {
                    await SendSafeAsync(owner,
                        $"[CrabShare] Lô {batchCode} đã chốt vốn thành công",
                        $"Lô {batchCode} chốt gọi vốn thành công và chuyển sang giai đoạn mua nguồn",
                        $"Tổng vốn giữ lại: {money} · Sản lượng được cấp vốn: {fundedQuantity:N0} con. Hộ nuôi có thể bắt đầu tạo đơn mua nguồn.",
                        "Quản lý Lô trên Web", $"{BaseUrl()}/operator/batches", ct);
                }

                await SendManySafeAsync(investors,
                    $"[CrabShare] Lô {batchCode} đã góp vốn thành công",
                    $"Lô {batchCode} đã chốt vốn thành công và chính thức triển khai",
                    $"Tổng vốn chốt của Lô: {money} ({fundedQuantity:N0} con). Bạn có thể theo dõi tiến độ nuôi và các đợt giải ngân trong danh mục đầu tư.",
                    "Xem danh mục đầu tư", $"{BaseUrl()}/investor/portfolio", ct);
            }
            else
            {
                var reasonText = string.IsNullOrWhiteSpace(cancelReason) ? "Không đạt điều kiện mở Lô" : cancelReason;
                if (owner is not null)
                {
                    await SendSafeAsync(owner,
                        $"[CrabShare] Lô {batchCode} đã bị huỷ do chưa đạt vốn/đặt trước",
                        $"Lô {batchCode} không đủ điều kiện mở Lô",
                        $"Lý do: {reasonText}. Toàn bộ khoản vốn đã xác nhận của nhà đầu tư đã được lập lệnh hoàn 100%.",
                        "Xem danh sách Lô", $"{BaseUrl()}/operator/batches", ct);
                }

                await SendManySafeAsync(investors,
                    $"[CrabShare] Lô {batchCode} huỷ gọi vốn — đã lập lệnh hoàn tiền",
                    $"Lô {batchCode} không đạt điều kiện mở Lô và sẽ hoàn 100% vốn góp",
                    $"Lý do: {reasonText}. Hệ thống đã tạo lệnh hoàn tiền về tài khoản của bạn; bạn sẽ nhận được email xác nhận khi lệnh chi hoàn tất.",
                    "Theo dõi hoàn tiền", $"{BaseUrl()}/investor/portfolio", ct);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email chốt/huỷ Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifyDisbursementToInvestorsAsync(long batchId, string batchCode, decimal amount, string reference, CancellationToken ct)
    {
        try
        {
            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: false, ct);
            if (investors.Count == 0) return;

            var money = FormatVnd(amount);
            await SendManySafeAsync(investors,
                $"[CrabShare] Minh bạch dòng tiền: Lô {batchCode} vừa giải ngân {money}",
                $"Đợt giải ngân {money} cho hộ nuôi Lô {batchCode} đã chuyển thành công",
                $"Hệ thống đã chuyển {money} (mã lệnh chi {reference}) về tài khoản hộ nuôi theo đúng mốc giải ngân đã duyệt.",
                "Xem tiến độ Lô", $"{BaseUrl()}/investor/portfolio", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email thông báo giải ngân tới nhà đầu tư Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifySettlementProposedAsync(long settlementId, long batchId, string batchCode, long operatorId, decimal revenuePool,
        DateTimeOffset? feedbackDeadline, CancellationToken ct)
    {
        try
        {
            var money = FormatVnd(revenuePool);
            var deadlineText = feedbackDeadline is { } dl ? FormatVnTime(dl) : "theo thời hạn công bố";
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is not null)
            {
                await SendSafeAsync(owner,
                    $"[CrabShare] Đã công bố bảng quyết toán Lô {batchCode} (#{settlementId})",
                    $"Bảng quyết toán Lô {batchCode} đã được công bố",
                    $"Tổng doanh thu ghi nhận: {money}. Nhà đầu tư có thể góp ý tới {deadlineText}.",
                    "Xem sao kê quyết toán", $"{BaseUrl()}/operator/batches", ct);
            }

            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: false, ct);
            await SendManySafeAsync(investors,
                $"[CrabShare] Mời xem & góp ý quyết toán Lô {batchCode}",
                $"Bảng quyết toán Lô {batchCode} đã mở để nhà đầu tư kiểm tra",
                $"Tổng doanh thu Lô: {money}. Vui lòng kiểm tra dòng chi trả dự kiến của bạn và gửi góp ý (nếu có) trước {deadlineText}.",
                "Xem quyết toán của tôi", $"{BaseUrl()}/investor/portfolio", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email công bố quyết toán #{SettlementId} Lô {BatchCode}", settlementId, batchCode);
        }
    }

    public async Task NotifyBatchReviewedAsync(long operatorId, string batchCode, string decision, string? newStatus, string? reason, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            var (subject, heading, detail) = decision switch
            {
                "approve" => (
                    $"[CrabShare] Lô {batchCode} đã được Admin duyệt",
                    $"Lô {batchCode} đã được phê duyệt",
                    $"Trạng thái mới của Lô: {newStatus ?? "Đã duyệt"}. Bạn có thể theo dõi lịch gọi vốn / đặt trước và triển khai các bước tiếp theo."),
                "reject" => (
                    $"[CrabShare] Lô {batchCode} bị từ chối duyệt",
                    $"Lô {batchCode} không được phê duyệt",
                    $"Lý do từ chối: {reason ?? "Chưa ghi rõ"}. Lô bị từ chối không mở lại được; vui lòng tạo Lô mới nếu cần."),
                "request_revision" => (
                    $"[CrabShare] Lô {batchCode} cần chỉnh sửa theo yêu cầu Admin",
                    $"Lô {batchCode} được yêu cầu chỉnh sửa lại thông tin",
                    $"Ghi chú từ Admin: {reason ?? "Chưa ghi rõ"}. Vui lòng cập nhật lại Lô và gửi duyệt lại."),
                _ => (
                    $"[CrabShare] Cập nhật xét duyệt Lô {batchCode}",
                    $"Trạng thái xét duyệt Lô {batchCode}: {newStatus ?? decision}",
                    $"Ghi chú: {reason ?? "Không có"}."),
            };

            await SendSafeAsync(owner, subject, heading, detail, "Mở quản lý Lô", $"{BaseUrl()}/operator/batches", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email duyệt Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifyOperatorReviewedAsync(long operatorId, string legalName, string action, int? approvedCapacity, string? reason, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            var (subject, heading, detail) = action switch
            {
                "approve" => (
                    $"[CrabShare] Hồ sơ hộ nuôi \"{legalName}\" đã được duyệt",
                    $"Hộ nuôi \"{legalName}\" đã được kích hoạt",
                    $"Sức chứa được duyệt: {approvedCapacity ?? 0:N0} hộp nuôi. Bạn đã có thể tạo và gửi duyệt Lô nuôi mới."),
                "reject" => (
                    $"[CrabShare] Hồ sơ hộ nuôi \"{legalName}\" bị từ chối",
                    $"Hồ sơ hộ nuôi \"{legalName}\" chưa đạt yêu cầu",
                    $"Lý do: {reason ?? "Chưa ghi rõ"}."),
                "suspend" => (
                    $"[CrabShare] Hộ nuôi \"{legalName}\" bị tạm đình chỉ hoạt động",
                    $"Tài khoản hộ nuôi \"{legalName}\" đã tạm đình chỉ",
                    $"Lý do: {reason ?? "Chưa ghi rõ"}. Vui lòng liên hệ Admin hoặc gửi giải trình nếu cần."),
                "reinstate" => (
                    $"[CrabShare] Hộ nuôi \"{legalName}\" đã được khôi phục hoạt động",
                    $"Tài khoản hộ nuôi \"{legalName}\" đã được mở lại",
                    $"Ghi chú: {reason ?? "Đã khôi phục quyền vận hành"}."),
                _ => (
                    $"[CrabShare] Cập nhật hồ sơ hộ nuôi \"{legalName}\"",
                    $"Cập nhật trạng thái hộ nuôi ({action})",
                    $"Ghi chú: {reason ?? "Không có"}."),
            };

            await SendSafeAsync(owner, subject, heading, detail, "Xem hồ sơ hộ nuôi", $"{BaseUrl()}/operator/batches", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email duyệt hộ nuôi #{OperatorId}", operatorId);
        }
    }

    public async Task NotifyPreorderDepositedToOperatorAsync(long orderId, string batchCode, long amount, string referenceCode, CancellationToken ct)
    {
        try
        {
            var orderInfo = await db.SalesOrders.AsNoTracking()
                .Where(o => o.OrderId == orderId)
                .Select(o => new { o.OrderNo, o.Batch.OperatorId, o.RecipientName })
                .SingleOrDefaultAsync(ct);
            if (orderInfo is null) return;

            var owner = await OwnerEmailAsync(orderInfo.OperatorId, ct);
            if (owner is null) return;

            var money = FormatVnd(amount);
            await SendSafeAsync(owner,
                $"[CrabShare] Đơn đặt mua trước mới {orderInfo.OrderNo} đã cọc {money} — Lô {batchCode}",
                $"Lô {batchCode} vừa nhận đơn đặt mua trước mới ({orderInfo.OrderNo})",
                $"Khách nhận: {orderInfo.RecipientName} · Tiền cọc đã khớp: {money} (mã {referenceCode}). Vui lòng chuẩn bị kế hoạch thu hoạch & giao hàng theo lịch.",
                "Xem đơn hàng Lô", $"{BaseUrl()}/operator/batches", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email báo đơn đặt trước mới #{OrderId}", orderId);
        }
    }

    public async Task NotifyEvidenceReviewedAsync(long evidenceId, long operatorId, string batchCode, string reviewStatus, string note, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            var statusLabel = reviewStatus == "Rejected" ? "Không đạt (Rejected)" : "Cần bổ sung / giải trình (Flagged)";
            await SendSafeAsync(owner,
                $"[CrabShare] Bằng chứng #{evidenceId} Lô {batchCode} — {statusLabel}",
                $"Bằng chứng #{evidenceId} của Lô {batchCode} cần xử lý",
                $"Kết quả thẩm định: {statusLabel}. Ghi chú từ kiểm định viên: {note}.",
                "Xem & giải trình bằng chứng", $"{BaseUrl()}/operator/batches", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email kết quả thẩm định bằng chứng #{EvidenceId}", evidenceId);
        }
    }

    public async Task NotifyIncomingInspectionCompletedAsync(long operatorId, string batchCode, string receiptNo, int acceptedCount, int rejectedCount,
        long acceptedWeightG, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            await SendSafeAsync(owner,
                $"[CrabShare] Hoàn tất kiểm đầu vào {receiptNo} — Lô {batchCode}",
                $"QC đã hoàn tất kiểm đầu vào phiếu {receiptNo} (Lô {batchCode})",
                $"Kết quả: {acceptedCount:N0} con đạt ({acceptedWeightG:N0} g) · {rejectedCount:N0} con không đạt. Bạn có thể xếp cua vào hộp nuôi.",
                "Quản lý hộp nuôi", $"{BaseUrl()}/operator/boxes", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email hoàn tất kiểm đầu vào {ReceiptNo}", receiptNo);
        }
    }

    public async Task NotifyBatchStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            await SendSafeAsync(owner,
                $"[CrabShare] Lô {batchCode} đã hoàn tất phân hạng và mở bán (Selling)",
                $"Lô {batchCode} đã chuyển sang trạng thái Mở bán (Selling)",
                "Toàn bộ cua đủ điều kiện đã được QC chốt hạng. Bạn có thể lập chuyến giao cho các đơn đặt trước.",
                "Quản lý giao hàng", $"{BaseUrl()}/operator/batches", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email Lô {BatchCode} chuyển Selling", batchCode);
        }
    }

    public async Task NotifyQcAssignedAsync(long qcUserId, string assignmentKind, string batchCode, string targetSummary, string? detail, CancellationToken ct)
    {
        try
        {
            var qcUser = await UserEmailAsync(qcUserId, ct);
            if (qcUser is null) return;

            var kindVi = assignmentKind switch
            {
                "IncomingInspection" => "Kiểm đầu vào",
                "GradingSession" => "Phân hạng cảm quan",
                "SecondReview" => "Kiểm lại lần 2 (QcHold)",
                "SiteVisit" => "Thăm trại giữa vụ",
                _ => assignmentKind,
            };
            var extra = string.IsNullOrWhiteSpace(detail) ? "" : $" Ghi chú: {detail}.";
            await SendSafeAsync(qcUser,
                $"[CrabShare] Phân công QC mới ({kindVi}) — Lô {batchCode}",
                $"Bạn vừa được phân công nhiệm vụ {kindVi} cho Lô {batchCode}",
                $"Đối tượng: {targetSummary}.{extra}",
                "Mở việc cần kiểm", $"{BaseUrl()}/qc/tasks", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email phân công QC {Kind} cho user #{QcUserId}", assignmentKind, qcUserId);
        }
    }

    public async Task NotifyShipmentDispatchedAsync(long customerId, string orderNo, string shipmentNo, string batchCode, int totalCrabs,
        decimal totalKg, CancellationToken ct)
    {
        try
        {
            var customer = await UserEmailAsync(customerId, ct);
            if (customer is null) return;

            await SendSafeAsync(customer,
                $"[CrabShare] Chuyến giao {shipmentNo} (Đơn {orderNo}) đã xuất kho",
                $"Đơn hàng {orderNo} của bạn đang trên đường giao",
                $"Chuyến giao {shipmentNo} từ Lô {batchCode} đã xuất kho với {totalCrabs:N0} con ({totalKg:0.###} kg cân xuất). Vui lòng chú ý điện thoại nhận hàng.",
                "Theo dõi đơn hàng", $"{BaseUrl()}/orders", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email xuất kho chuyến {ShipmentNo}", shipmentNo);
        }
    }

    public async Task NotifyReceiptRecordedForAcceptanceAsync(long customerId, string orderNo, string shipmentNo, string batchCode, int acceptedCrabs,
        decimal acceptedKg, CancellationToken ct)
    {
        try
        {
            var customer = await UserEmailAsync(customerId, ct);
            if (customer is null) return;

            await SendSafeAsync(customer,
                $"[CrabShare] Mời xác nhận biên bản nghiệm thu {shipmentNo} — Đơn {orderNo}",
                $"Vui lòng xác nhận biên bản nghiệm thu chuyến giao {shipmentNo}",
                $"Đơn hàng {orderNo} (Lô {batchCode}) đã được ghi nhận bàn giao: {acceptedCrabs:N0} con chấp nhận ({acceptedKg:0.###} kg). Hãy kiểm tra và bấm xác nhận nghiệm thu trên CrabShare.",
                "Xác nhận nghiệm thu", $"{BaseUrl()}/orders", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email mời nghiệm thu chuyến {ShipmentNo}", shipmentNo);
        }
    }

    public async Task NotifyClaimUpdatedAsync(long customerId, long? operatorId, string claimNo, string orderNo, string stage, bool accepted,
        decimal? refundAmount, string note, CancellationToken ct)
    {
        try
        {
            var customer = await UserEmailAsync(customerId, ct);
            if (stage == "operator_responded")
            {
                if (customer is null) return;
                var outcomeText = accepted
                    ? $"Hộ nuôi đồng ý phương án xử lý{(refundAmount is { } kg ? $" (mức hoàn dự kiến theo {kg:0.###} kg)" : "")}"
                    : "Hộ nuôi từ chối yêu cầu hoàn tiền";
                await SendSafeAsync(customer,
                    $"[CrabShare] Phản hồi khiếu nại {claimNo} — Đơn {orderNo}",
                    $"Hộ nuôi đã phản hồi khiếu nại {claimNo}",
                    $"{outcomeText}. Phản hồi: {note}. Vui lòng vào xác nhận đồng ý hoặc chuyển Admin giải quyết.",
                    "Xem khiếu nại", $"{BaseUrl()}/orders", ct);
                return;
            }

            if (stage == "admin_decided")
            {
                var decisionVi = accepted
                    ? $"Chấp nhận khiếu nại{(refundAmount is > 0 ? $" · số tiền hoàn: {FormatVnd(refundAmount.Value)}" : "")}"
                    : "Từ chối khiếu nại";
                if (customer is not null)
                {
                    await SendSafeAsync(customer,
                        $"[CrabShare] Kết quả xử lý khiếu nại {claimNo} — Đơn {orderNo}",
                        $"Admin đã ra quyết định cuối cho khiếu nại {claimNo}",
                        $"Kết quả: {decisionVi}. Lý do: {note}.",
                        "Xem chi tiết đơn hàng", $"{BaseUrl()}/orders", ct);
                }

                if (operatorId is { } opId && await OwnerEmailAsync(opId, ct) is { } owner)
                {
                    await SendSafeAsync(owner,
                        $"[CrabShare] Quyết định Admin cho khiếu nại {claimNo} — Đơn {orderNo}",
                        $"Admin đã chốt khiếu nại {claimNo} của đơn {orderNo}",
                        $"Kết quả: {decisionVi}. Ghi chú: {note}.",
                        "Xem đơn hàng", $"{BaseUrl()}/operator/batches", ct);
                }
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email cập nhật khiếu nại {ClaimNo}", claimNo);
        }
    }

    private sealed record Recipient(string Email, string FullName);

    private Task<Recipient?> OwnerEmailAsync(long operatorId, CancellationToken ct) =>
        db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == operatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId)
            .Select(m => new Recipient(m.User.Email, m.User.FullName))
            .FirstOrDefaultAsync(ct);

    private Task<Recipient?> UserEmailAsync(long userId, CancellationToken ct) =>
        db.AppUsers.AsNoTracking()
            .Where(u => u.UserId == userId && u.Status == "Active")
            .Select(u => new Recipient(u.Email, u.FullName))
            .SingleOrDefaultAsync(ct);

    private async Task<List<Recipient>> BatchInvestorEmailsAsync(long batchId, bool useConfirmedContributions, CancellationToken ct)
    {
        var raw = useConfirmedContributions
            ? await db.Contributions.AsNoTracking()
                .Where(c => c.BatchId == batchId && (c.Status == "Confirmed" || c.Status == "Refunded") && c.Investor.User.Status == "Active")
                .Select(c => new Recipient(c.Investor.User.Email, c.Investor.User.FullName))
                .ToListAsync(ct)
            : await db.CapitalShares.AsNoTracking()
                .Where(s => s.BatchId == batchId && s.Investor.User.Status == "Active")
                .Select(s => new Recipient(s.Investor.User.Email, s.Investor.User.FullName))
                .ToListAsync(ct);

        return raw
            .Where(r => !string.IsNullOrWhiteSpace(r.Email))
            .GroupBy(r => r.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private async Task SendManySafeAsync(IEnumerable<Recipient> recipients, string subject, string heading, string detail,
        string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        foreach (var recipient in recipients)
            await SendSafeAsync(recipient, subject, heading, detail, ctaLabel, ctaUrl, ct);
    }

    private async Task SendSafeAsync(Recipient recipient, string subject, string heading, string detail,
        string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        try
        {
            await SendTemplateAsync(recipient.Email, recipient.FullName, subject, heading, detail, ctaLabel, ctaUrl, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email '{Subject}' tới {To}", subject, recipient.Email);
        }
    }

    private string BaseUrl() => (options.Value.WebBaseUrl ?? "https://crabshare.vercel.app").TrimEnd('/');
    private static string FormatVnd(decimal amount) => $"{amount.ToString("N0", Vi)} đ";
    private static string FormatVnTime(DateTimeOffset at) => at.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", Vi) + " (UTC+7)";

    private Task SendTemplateAsync(string to, string fullName, string subject, string heading, string detail,
        string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        var text = $"Xin chào {fullName},\n\n{heading}\n{detail}\n\n{ctaLabel}: {ctaUrl}\n\n— Hệ thống CrabShare";
        var html =
            $"""
            <div style="font-family:Arial,sans-serif;max-width:560px;margin:0 auto;padding:20px;color:#1b1915;border:1px solid #e6e0d4;border-radius:12px">
              <p style="margin:0 0 8px;font-size:13px;color:#6b655a">CrabShare · Thông báo vận hành</p>
              <h2 style="margin:0 0 12px;font-size:18px">{WebUtility.HtmlEncode(heading)}</h2>
              <p style="margin:0 0 8px">Xin chào <b>{WebUtility.HtmlEncode(fullName)}</b>,</p>
              <p style="margin:0 0 16px;line-height:1.5">{WebUtility.HtmlEncode(detail)}</p>
              <p style="margin:0 0 16px">
                <a href="{WebUtility.HtmlEncode(ctaUrl)}" style="display:inline-block;padding:10px 16px;background:#1b1915;color:#fff;text-decoration:none;border-radius:8px;font-weight:600">{WebUtility.HtmlEncode(ctaLabel)}</a>
              </p>
              <p style="margin:0;font-size:12px;color:#6b655a">Đây là email tự động từ hệ thống CrabShare. Vui lòng không trả lời trực tiếp email này.</p>
            </div>
            """;
        return email.SendAsync(new EmailMessage(to, subject, html, text), ct);
    }
}
