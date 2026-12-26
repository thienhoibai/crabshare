using CrabShare.Api.Features.Batches;
using System.Globalization;
using CrabShare.Api.Features.Notifications;
using CrabShare.Api.Features.Quality;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure.Email;

public interface IWorkflowEmailNotifier
{
    Task NotifyBatchFundingClosedAsync(long batchId, string batchCode, long operatorId, bool opened, decimal totalCapital,
        int fundedQuantity, string? cancelReason, CancellationToken ct);

    Task NotifyDisbursementToInvestorsAsync(long batchId, string batchCode, decimal amount, string reference, CancellationToken ct);

    Task NotifySettlementProposedAsync(long settlementId, long batchId, string batchCode, long operatorId, decimal revenue, decimal revenuePool,
        DateTimeOffset? feedbackDeadline, CancellationToken ct);

    Task NotifyBatchReviewedAsync(long operatorId, string batchCode, string decision, string? newStatus, string? reason, CancellationToken ct);

    Task NotifyOperatorReviewedAsync(long operatorId, string legalName, string action, int? approvedCapacity, string? reason, CancellationToken ct);

    Task NotifyPreorderDepositedToOperatorAsync(long orderId, string batchCode, long amount, string referenceCode, CancellationToken ct);

    Task NotifyEvidenceReviewedAsync(long evidenceId, long operatorId, string batchCode, string reviewStatus, string note, CancellationToken ct);

    Task NotifyIncomingInspectionCompletedAsync(long operatorId, string batchCode, string receiptNo, int acceptedCount, int rejectedCount,
        long acceptedWeightG, CancellationToken ct);

    Task NotifyBatchStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct);

    /// <summary>Lịch thu hoạch: thu hoạch sớm, đến hạn, quá hạn, chạm số ngày tối đa, gia hạn. Mỗi bên nhận nội dung riêng.</summary>
    Task NotifyHarvestScheduleAsync(HarvestNotice notice, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Biểu quyết thanh lý sớm vừa mở, hoặc vừa được gia hạn và cần nhắc người chưa bỏ phiếu.</summary>
    Task NotifyLiquidationVoteAsync(string batchCode, string proposal, DateTimeOffset closesAt, bool reminder, IReadOnlyCollection<long> userIds,
        CancellationToken ct) => Task.CompletedTask;

    /// <summary>Kết quả biểu quyết thanh lý sớm gửi cho những người được biểu quyết.</summary>
    Task NotifyLiquidationResultAsync(string batchCode, string result, IReadOnlyCollection<long> userIds, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Lô không còn cua sống: báo nhà đầu tư việc nuôi đã dừng, phiếu (nếu có) đã huỷ và Lô đang đối soát.</summary>
    Task NotifyStockDepletedAsync(string batchCode, IReadOnlyCollection<long> userIds, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Một bên vừa ký hợp đồng góp vốn: báo bên kia (còn chờ chữ ký của họ, hoặc hợp đồng đã đủ chữ ký).</summary>
    Task NotifyContractSignedAsync(long contractId, string signerRole, bool fullySigned, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Tiền của nhà đầu tư đã về từ lâu mà người nuôi vẫn chưa ký: nhắc họ ký trước <paramref name="dueAt"/>.</summary>
    Task NotifyOperatorSignatureDueAsync(long contractId, DateTimeOffset dueAt, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Tiền đã về mà bản ký tay bị Admin trả lại hoặc bị nhà đầu tư rút: mời người nuôi ký trước <paramref name="signBefore"/>;
    /// null là đã quá 24 giờ và nhà đầu tư có thể rút lại tiền.</summary>
    Task NotifyScanReturnedToOperatorAsync(long contractId, bool byAdmin, DateTimeOffset? signBefore, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Hợp đồng chưa đủ chữ ký sau 24 giờ kể từ khi tiền về: báo nhà đầu tư được chọn chờ tiếp hoặc rút lại.
    /// <paramref name="scanPending"/>: bản ký tay đang chờ Admin đối chiếu, không phải người nuôi chưa ký.</summary>
    Task NotifyOperatorSignatureOverdueAsync(long contractId, bool scanPending, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Khoản góp đã trả tiền hết hiệu lực trước khi được xác nhận, không phải do nhà đầu tư tự rút: báo họ vì sao và
    /// <paramref name="refunded"/> được hoàn đủ. Lô đã mở, đã huỷ hay chưa chốt được thì đọc từ Lô lúc gửi.</summary>
    Task NotifyContributionLapsedAsync(long contributionId, decimal refunded, CancellationToken ct) => Task.CompletedTask;

    Task NotifyQcAssignedAsync(long qcUserId, string assignmentKind, string batchCode, string targetSummary, string? detail, CancellationToken ct);

    /// <summary>Gửi một email lịch QC và chờ kết quả, không qua hàng đợi chung. Trả null khi đã gửi (hoặc người nhận không còn hoạt động), ngược lại trả lý do để thử lại.</summary>
    Task<string?> TrySendQcNoticeAsync(long userId, string title, string body, string path, bool urgent, CancellationToken ct);

    Task RemindScheduleAsync(long operatorId, string orderNo, int seq, DateTimeOffset due, CancellationToken ct) => Task.CompletedTask;

    Task NotifyShipmentPlannedAsync(long customerId, string orderNo, int seq, DateTimeOffset due, CancellationToken ct) => Task.CompletedTask;
    Task NotifyScheduleAsync(long customerId, string orderNo, int seq, DateTimeOffset proposed, CancellationToken ct) => Task.CompletedTask;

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
public enum HarvestNoticeKind { EarlyHarvest, DueToday, Overdue, OverdueEscalated, MaxReached, ExtensionRequested, ExtensionApproved, ExtensionRejected }

/// <summary>Một thông báo lịch thu hoạch. <c>Days</c>: số ngày sớm, số ngày quá hạn hoặc số ngày gia hạn; <c>Date</c>: ngày đến hạn (mới).</summary>
public sealed record HarvestNotice(long BatchId, string BatchCode, long OperatorId, HarvestNoticeKind Kind, int Days, DateOnly Date, string? Reason,
    bool ToOperator, bool ToAdmins, bool ToInvestors, bool ToBuyers);

public sealed class WorkflowEmailNotifier(
    AppDbContext db,
    IEmailSender email,
    IOptions<EmailOptions> options,
    ILogger<WorkflowEmailNotifier> log,
    InboxWriter? inbox = null) : IWorkflowEmailNotifier
{
    private readonly Dictionary<string, string> masked = [];

    /// <summary>Email ghi mã rút gọn; nhớ lại mã đủ để thông báo trên web hiện nguyên mã.</summary>
    private string Mask(string? code)
    {
        var shown = EmailTemplateRenderer.MaskCode(code);
        if (shown.Length > 0) masked[shown] = code!.Trim();
        return shown;
    }

    private string Unmask(string text) => masked.Aggregate(text, (t, m) => t.Replace(m.Key, m.Value));

    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public async Task NotifyBatchFundingClosedAsync(long batchId, string batchCode, long operatorId, bool opened, decimal totalCapital,
        int fundedQuantity, string? cancelReason, CancellationToken ct)
    {
        try
        {
            var money = FormatVnd(totalCapital);
            var code = batchCode;
            var owner = await OwnerEmailAsync(operatorId, ct);
            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: !opened, ct);

            if (opened)
            {
                if (owner is not null)
                {
                    await SendSafeAsync(owner, "Gọi vốn & Triển khai", EmailTone.Success, "Chốt vốn thành công",
                        $"[CrabShare] Lô {code} đã chốt vốn thành công",
                        $"Lô {code} chốt gọi vốn thành công và chuyển sang thu mua nguồn",
                        $"Tổng vốn giữ lại: {money} · Sản lượng được cấp vốn: {fundedQuantity:N0} con. Hộ nuôi có thể bắt đầu tạo đơn mua nguồn.",
                        "Quản lý Lô trên Web", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}", ct);
                }

                await SendManySafeAsync(investors, "Danh mục đầu tư", EmailTone.Success, "Góp vốn thành công",
                    $"[CrabShare] Lô {code} đã góp vốn thành công",
                    $"Lô {code} đã chốt vốn thành công và chính thức triển khai",
                    $"Tổng vốn chốt của Lô: {money} ({fundedQuantity:N0} con). Bạn có thể theo dõi tiến độ nuôi và các đợt giải ngân trong danh mục đầu tư.",
                    "Xem danh mục đầu tư", $"{BaseUrl()}/investor/portfolio/{Uri.EscapeDataString(batchCode)}", ct);
            }
            else
            {
                var reasonText = string.IsNullOrWhiteSpace(cancelReason) ? "Không đạt điều kiện mở Lô" : cancelReason;
                if (owner is not null)
                {
                    await SendSafeAsync(owner, "Gọi vốn & Triển khai", EmailTone.Danger, "Lô đã huỷ",
                        $"[CrabShare] Lô {code} đã bị huỷ do chưa đạt vốn/đặt trước",
                        $"Lô {code} không đủ điều kiện mở Lô",
                        $"Lý do: {reasonText}. Toàn bộ khoản vốn đã xác nhận của nhà đầu tư được hệ thống tự hoàn 100%.",
                        "Xem danh sách Lô", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}", ct);
                }

                await SendManySafeAsync(investors, "Danh mục đầu tư", EmailTone.Warning, "Huỷ Lô · Hoàn 100% vốn",
                    $"[CrabShare] Lô {code} huỷ gọi vốn và đang hoàn tiền",
                    $"Lô {code} không đạt điều kiện mở Lô và sẽ hoàn 100% vốn góp",
                    $"Lý do: {reasonText}. Hệ thống tự hoàn tiền về tài khoản của bạn; bạn sẽ nhận được email xác nhận khi tiền đã chuyển.",
                    "Theo dõi hoàn tiền", $"{BaseUrl()}/investor/portfolio/{Uri.EscapeDataString(batchCode)}", ct);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email chốt/huỷ Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifyLiquidationVoteAsync(string batchCode, string proposal, DateTimeOffset closesAt, bool reminder,
        IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        try
        {
            var code = batchCode;
            var deadline = closesAt.ToOffset(VietnamOffset).ToString("HH:mm dd/MM/yyyy", Vi);
            var recipients = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId) && u.Status == "Active")
                .Select(u => new Recipient(u.UserId, u.Email, u.FullName)).ToListAsync(ct);
            await SendManySafeAsync(recipients, "Biểu quyết", EmailTone.Warning, reminder ? "Gia hạn lần cuối" : "Cần bạn bỏ phiếu",
                reminder ? $"[CrabShare] Nhắc bỏ phiếu Lô {code}" : $"[CrabShare] Mời biểu quyết Lô {code}",
                reminder ? $"Biểu quyết Lô {code} được gia hạn đến {deadline}" : $"Lô {code} mở biểu quyết đến {deadline}",
                $"Đề xuất: {proposal.TrimEnd('.')}. Không bỏ phiếu nghĩa là bạn chấp nhận kết quả của những người đã bỏ phiếu. Phiếu tính theo vốn góp.",
                "Bỏ phiếu", $"{BaseUrl()}/investor/decisions", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi gửi email biểu quyết Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifyLiquidationResultAsync(string batchCode, string result, IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        try
        {
            var code = batchCode;
            var recipients = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId) && u.Status == "Active")
                .Select(u => new Recipient(u.UserId, u.Email, u.FullName)).ToListAsync(ct);
            await SendManySafeAsync(recipients, "Biểu quyết", EmailTone.Warning, "Đã có kết quả",
                $"[CrabShare] Kết quả biểu quyết thanh lý sớm Lô {code}", $"Lô {code} đã chốt biểu quyết thanh lý sớm",
                result, "Xem kết quả", $"{BaseUrl()}/investor/decisions", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi gửi email kết quả biểu quyết Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifyStockDepletedAsync(string batchCode, IReadOnlyCollection<long> userIds, CancellationToken ct)
    {
        try
        {
            var code = batchCode;
            var recipients = await db.AppUsers.AsNoTracking().Where(u => userIds.Contains(u.UserId) && u.Status == "Active")
                .Select(u => new Recipient(u.UserId, u.Email, u.FullName)).ToListAsync(ct);
            await SendManySafeAsync(recipients, "Lô nuôi", EmailTone.Warning, "Không còn cua sống",
                $"[CrabShare] Lô {code} không còn cua sống", $"Lô {code} đã dừng nuôi",
                "Toàn bộ cua của Lô đã chết. Việc nuôi và các đợt giải ngân chưa chi đã dừng, phiếu biểu quyết đang mở (nếu có) đã huỷ. Lô đang được đối soát trước khi quyết toán.",
                "Xem danh mục đầu tư", $"{BaseUrl()}/investor/decisions", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi gửi email Lô {BatchCode} không còn cua sống", batchCode);
        }
    }

    public async Task NotifyDisbursementToInvestorsAsync(long batchId, string batchCode, decimal amount, string reference, CancellationToken ct)
    {
        try
        {
            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: false, ct);
            if (investors.Count == 0) return;

            var money = FormatVnd(amount);
            var code = batchCode;
            var refDisplay = Mask(reference);
            await SendManySafeAsync(investors, "Minh bạch dòng tiền", EmailTone.Success, "Giải ngân thành công",
                $"[CrabShare] Minh bạch dòng tiền: Lô {code} vừa giải ngân {money}",
                $"Đợt giải ngân {money} cho hộ nuôi Lô {code} đã chuyển thành công",
                $"Hệ thống đã chuyển {money} (mã lệnh chi {refDisplay}) về tài khoản hộ nuôi theo đúng mốc giải ngân đã duyệt.",
                "Xem tiến độ Lô", $"{BaseUrl()}/investor/portfolio/{Uri.EscapeDataString(batchCode)}", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email thông báo giải ngân tới nhà đầu tư Lô {BatchCode}", batchCode);
        }
    }

    public async Task NotifySettlementProposedAsync(long settlementId, long batchId, string batchCode, long operatorId, decimal revenue, decimal revenuePool,
        DateTimeOffset? feedbackDeadline, CancellationToken ct)
    {
        try
        {
            var money = $"Doanh thu Lô {FormatVnd(revenue)}, còn lại sau phí và chi phí {FormatVnd(revenuePool)}.";
            var code = batchCode;
            var deadlineText = feedbackDeadline is { } dl ? FormatVnTime(dl) : "theo thời hạn công bố";
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is not null)
            {
                await SendSafeAsync(owner, "Quyết toán Lô", EmailTone.Brand, "Đã công bố quyết toán",
                    $"[CrabShare] Đã công bố bảng quyết toán Lô {code} (#{settlementId})",
                    $"Bảng quyết toán Lô {code} đã được công bố",
                    $"{money} Nhà đầu tư có thể góp ý tới {deadlineText}.",
                    "Xem sao kê quyết toán", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}", ct);
            }

            var investors = await BatchInvestorEmailsAsync(batchId, useConfirmedContributions: false, ct);
            await SendManySafeAsync(investors, "Quyết toán Lô", EmailTone.Brand, "Mở cửa sổ góp ý",
                $"[CrabShare] Mời xem & góp ý quyết toán Lô {code}",
                $"Bảng quyết toán Lô {code} đã mở để nhà đầu tư kiểm tra",
                $"{money} Vui lòng kiểm tra dòng chi trả dự kiến của bạn và gửi góp ý (nếu có) trước {deadlineText}.",
                "Xem quyết toán của tôi", $"{BaseUrl()}/investor/settlements/{settlementId}", ct);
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

            var code = batchCode;
            var statusVi = EmailTemplateRenderer.TranslateStatus(newStatus);
            var (tone, badge, subject, heading, detail) = decision switch
            {
                "approve" => (
                    EmailTone.Success, string.IsNullOrEmpty(statusVi) ? "Đã duyệt Lô" : $"Đã duyệt · {statusVi}",
                    $"[CrabShare] Lô {code} đã được Admin duyệt",
                    $"Lô {code} đã được phê duyệt",
                    $"Trạng thái mới của Lô: {statusVi}. Bạn có thể theo dõi lịch gọi vốn / đặt trước và triển khai các bước tiếp theo."),
                "reject" => (
                    EmailTone.Danger, "Từ chối duyệt",
                    $"[CrabShare] Lô {code} bị từ chối duyệt",
                    $"Lô {code} không được phê duyệt",
                    $"Lý do từ chối: {reason ?? "Chưa ghi rõ"}. Lô bị từ chối không mở lại được; vui lòng tạo Lô mới nếu cần."),
                "request_revision" => (
                    EmailTone.Warning, "Yêu cầu chỉnh sửa",
                    $"[CrabShare] Lô {code} cần chỉnh sửa theo yêu cầu Admin",
                    $"Lô {code} được yêu cầu chỉnh sửa lại thông tin",
                    $"Ghi chú từ Admin: {reason ?? "Chưa ghi rõ"}. Vui lòng cập nhật lại Lô và gửi duyệt lại."),
                _ => (
                    EmailTone.Brand, string.IsNullOrEmpty(statusVi) ? "Cập nhật Lô" : statusVi,
                    $"[CrabShare] Cập nhật xét duyệt Lô {code}",
                    $"Trạng thái xét duyệt Lô {code}: {statusVi}",
                    $"Ghi chú: {reason ?? "Không có"}."),
            };

            await SendSafeAsync(owner, "Xét duyệt Lô nuôi", tone, badge, subject, heading, detail, "Mở quản lý Lô", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}", ct);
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

            var (tone, badge, subject, heading, detail) = action switch
            {
                "approve" => (
                    EmailTone.Success, "Đã kích hoạt hộ nuôi",
                    $"[CrabShare] Hồ sơ hộ nuôi \"{legalName}\" đã được duyệt",
                    $"Hộ nuôi \"{legalName}\" đã được kích hoạt",
                    $"Sức chứa được duyệt: {approvedCapacity ?? 0:N0} hộp nuôi. Bạn đã có thể tạo và gửi duyệt Lô nuôi mới."),
                "reject" => (
                    EmailTone.Danger, "Từ chối hồ sơ",
                    $"[CrabShare] Hồ sơ hộ nuôi \"{legalName}\" bị từ chối",
                    $"Hồ sơ hộ nuôi \"{legalName}\" chưa đạt yêu cầu",
                    $"Lý do: {reason ?? "Chưa ghi rõ"}."),
                "suspend" => (
                    EmailTone.Danger, "Tạm đình chỉ",
                    $"[CrabShare] Hộ nuôi \"{legalName}\" bị tạm đình chỉ hoạt động",
                    $"Tài khoản hộ nuôi \"{legalName}\" đã tạm đình chỉ",
                    $"Lý do: {reason ?? "Chưa ghi rõ"}. Vui lòng liên hệ Admin hoặc gửi giải trình nếu cần."),
                "reinstate" => (
                    EmailTone.Success, "Đã khôi phục",
                    $"[CrabShare] Hộ nuôi \"{legalName}\" đã được khôi phục hoạt động",
                    $"Tài khoản hộ nuôi \"{legalName}\" đã được mở lại",
                    $"Ghi chú: {reason ?? "Đã khôi phục quyền vận hành"}."),
                _ => (
                    EmailTone.Brand, "Cập nhật hồ sơ",
                    $"[CrabShare] Cập nhật hồ sơ hộ nuôi \"{legalName}\"",
                    $"Cập nhật trạng thái hộ nuôi ({action})",
                    $"Ghi chú: {reason ?? "Không có"}."),
            };

            await SendSafeAsync(owner, "Hồ sơ hộ nuôi", tone, badge, subject, heading, detail, "Xem hồ sơ hộ nuôi", $"{BaseUrl()}/operator/register", ct);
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
            var code = batchCode;
            var orderDisplay = Mask(orderInfo.OrderNo);
            var refDisplay = Mask(referenceCode);
            await SendSafeAsync(owner, "Đơn đặt mua trước", EmailTone.Success, "Đã nhận tiền cọc",
                $"[CrabShare] Đơn đặt mua trước mới {orderDisplay} đã cọc {money} — Lô {code}",
                $"Lô {code} vừa nhận đơn đặt mua trước mới ({orderDisplay})",
                $"Khách nhận: {orderInfo.RecipientName} · Tiền cọc đã khớp: {money} (mã {refDisplay}). Vui lòng chuẩn bị kế hoạch thu hoạch & giao hàng theo lịch.",
                "Xem đơn hàng Lô", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}/deliveries", ct);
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

            var code = batchCode;
            var (tone, statusLabel) = reviewStatus == "Rejected"
                ? (EmailTone.Danger, "Không đạt (Rejected)")
                : (EmailTone.Warning, "Cần bổ sung / giải trình (Flagged)");
            await SendSafeAsync(owner, "Thẩm định bằng chứng", tone, statusLabel,
                $"[CrabShare] Bằng chứng #{evidenceId} Lô {code} — {statusLabel}",
                $"Bằng chứng #{evidenceId} của Lô {code} cần xử lý",
                $"Kết quả thẩm định: {statusLabel}. Ghi chú từ kiểm định viên: {note}.",
                "Xem & giải trình bằng chứng", $"{BaseUrl()}/operator/evidence/{evidenceId}", ct);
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

            var code = batchCode;
            var receiptDisplay = Mask(receiptNo);
            await SendSafeAsync(owner, "Kiểm đầu vào QC", EmailTone.Success, "Hoàn tất kiểm đầu vào",
                $"[CrabShare] Hoàn tất kiểm đầu vào {receiptDisplay} — Lô {code}",
                $"QC đã hoàn tất kiểm đầu vào phiếu {receiptDisplay} (Lô {code})",
                $"Kết quả: {acceptedCount:N0} con đạt ({acceptedWeightG:N0} g) · {rejectedCount:N0} con không đạt. Bạn có thể xếp cua vào hộp nuôi.",
                "Quản lý hộp nuôi", $"{BaseUrl()}/operator/boxes", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email hoàn tất kiểm đầu vào {ReceiptNo}", receiptNo);
        }
    }

    public async Task NotifyContractSignedAsync(long contractId, string signerRole, bool fullySigned, CancellationToken ct)
    {
        try
        {
            var c = await ContractInfoAsync(contractId, ct);
            if (c is null) return;

            var code = c.BatchCode;
            var money = FormatVnd(c.Amount);
            if (signerRole == "Investor")
            {
                var owner = await OwnerEmailAsync(c.OperatorId, ct);
                if (owner is null) return;
                var link = $"{BaseUrl()}/operator/contract?id={contractId}";
                if (fullySigned)
                    await SendSafeAsync(owner, "Hợp đồng góp vốn", EmailTone.Success, "Đủ chữ ký",
                        $"[CrabShare] Nhà đầu tư {c.InvestorName} đã ký hợp đồng góp vốn Lô {code}",
                        $"Nhà đầu tư {c.InvestorName} đã ký hợp đồng góp {money}",
                        $"Hợp đồng {c.ContractNo} của Lô {code} đã đủ chữ ký hai Bên.",
                        "Xem hợp đồng", link, ct);
                else
                    await SendSafeAsync(owner, "Hợp đồng góp vốn", EmailTone.Brand, "Chờ bạn ký",
                        $"[CrabShare] Nhà đầu tư {c.InvestorName} đã ký, chờ bạn ký hợp đồng Lô {code}",
                        $"Nhà đầu tư {c.InvestorName} đã ký, chỉ còn chữ ký của bạn",
                        $"Hợp đồng {c.ContractNo} góp {money} cho Lô {code}. Mở hợp đồng, xem lại rồi bấm Ký số.",
                        "Ký hợp đồng", link, ct);
            }
            else
            {
                var investor = await UserEmailAsync(c.InvestorId, ct);
                if (investor is null) return;
                var link = $"{BaseUrl()}/investor/contracts?id={contractId}";
                if (fullySigned)
                    await SendSafeAsync(investor, "Hợp đồng góp vốn", EmailTone.Success, "Đủ chữ ký",
                        $"[CrabShare] Hợp đồng góp vốn Lô {code} đã đủ chữ ký",
                        "Người nuôi đã ký, hợp đồng đủ chữ ký hai Bên",
                        $"Hợp đồng {c.ContractNo} góp {money} cho Lô {code}. Khoản góp được xác nhận khi đủ tiền và chữ ký.",
                        "Xem hợp đồng", link, ct);
                else
                    await SendSafeAsync(investor, "Hợp đồng góp vốn", EmailTone.Brand, "Chờ bạn ký",
                        $"[CrabShare] Người nuôi đã ký hợp đồng Lô {code}, mời bạn ký",
                        "Người nuôi đã ký, chỉ còn chữ ký của bạn",
                        $"Hợp đồng {c.ContractNo} góp {money} cho Lô {code}. Mở hợp đồng, xem lại rồi bấm Xác nhận ký.",
                        "Ký hợp đồng", link, ct);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email ký hợp đồng {ContractId}", contractId);
        }
    }

    public async Task NotifyOperatorSignatureDueAsync(long contractId, DateTimeOffset dueAt, CancellationToken ct)
    {
        try
        {
            var c = await ContractInfoAsync(contractId, ct);
            if (c is null) return;
            var owner = await OwnerEmailAsync(c.OperatorId, ct);
            if (owner is null) return;

            var lot = $"Lô {c.BatchCode}";
            var money = FormatVnd(c.Amount);
            var due = FormatVnTime(dueAt);
            // Quá hạn thì nhà đầu tư rút lại được, hoặc khoản góp tự hoàn nếu đó là hạn gọi vốn: câu này đúng cho cả hai
            await SendSafeAsync(owner, "Hợp đồng góp vốn", EmailTone.Warning, "Nhắc ký",
                $"[CrabShare] Nhắc bạn ký hợp đồng {lot} trước {due}",
                $"Nhà đầu tư {c.InvestorName} đã chuyển {money}, hợp đồng vẫn chờ bạn ký",
                $"Hợp đồng {c.ContractNo} góp {money} cho {lot}. Mở hợp đồng, xem lại rồi bấm Ký số trước {due}. " +
                "Quá hạn mà bạn chưa ký, khoản góp có thể được hoàn lại cho nhà đầu tư.",
                "Ký hợp đồng", $"{BaseUrl()}/operator/contract?id={contractId}", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email nhắc người nuôi ký hợp đồng {ContractId}", contractId);
        }
    }

    public async Task NotifyScanReturnedToOperatorAsync(long contractId, bool byAdmin, DateTimeOffset? signBefore, CancellationToken ct)
    {
        try
        {
            var c = await ContractInfoAsync(contractId, ct);
            if (c is null) return;
            var owner = await OwnerEmailAsync(c.OperatorId, ct);
            if (owner is null) return;

            var lot = $"Lô {c.BatchCode}";
            var what = byAdmin ? "Admin đã trả lại bản ký tay" : $"Nhà đầu tư {c.InvestorName} đã rút bản ký tay";
            await SendSafeAsync(owner, "Hợp đồng góp vốn", EmailTone.Warning, "Chờ bạn ký",
                $"[CrabShare] {what}, chờ bạn ký hợp đồng {lot}",
                $"{what}, hợp đồng chờ bạn ký",
                $"Hợp đồng {c.ContractNo} góp {FormatVnd(c.Amount)} cho {lot} đã có tiền, chỉ còn chữ ký của bạn. " + (signBefore is { } due
                    ? $"Mở hợp đồng, xem lại rồi bấm Ký số trước {FormatVnTime(due)}."
                    : "Đã quá 24 giờ từ khi tiền về, nhà đầu tư có thể rút lại tiền. Mở hợp đồng, xem lại rồi bấm Ký số sớm."),
                "Ký hợp đồng", $"{BaseUrl()}/operator/contract?id={contractId}", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email mời người nuôi ký sau khi bản ký tay bị trả lại, hợp đồng {ContractId}", contractId);
        }
    }

    public async Task NotifyOperatorSignatureOverdueAsync(long contractId, bool scanPending, CancellationToken ct)
    {
        try
        {
            var c = await ContractInfoAsync(contractId, ct);
            if (c is null) return;
            var investor = await UserEmailAsync(c.InvestorId, ct);
            if (investor is null) return;

            var lot = $"Lô {c.BatchCode}";
            var money = FormatVnd(c.Amount);
            // Nút rút lại nằm ở trang góp vốn của Lô
            const string label = "Xem và rút lại";
            var link = $"{BaseUrl()}/investor/contribute/{Uri.EscapeDataString(c.BatchCode)}";
            if (scanPending)
                await SendSafeAsync(investor, "Hợp đồng góp vốn", EmailTone.Warning, "Chờ Admin đối chiếu",
                    $"[CrabShare] Bản ký tay hợp đồng {lot} vẫn chờ Admin đối chiếu",
                    "Bản ký tay của hợp đồng vẫn chờ Admin đối chiếu",
                    $"Bạn đã chuyển {money} cho {lot} từ hơn 24 giờ trước, bản ký tay của hợp đồng {c.ContractNo} chưa được đối chiếu xong. " +
                    "Bạn có thể tiếp tục chờ, hoặc rút lại và được hoàn đủ 100% số tiền đã chuyển.",
                    label, link, ct);
            else
                await SendSafeAsync(investor, "Hợp đồng góp vốn", EmailTone.Warning, "Người nuôi chưa ký",
                    $"[CrabShare] Người nuôi chưa ký hợp đồng {lot} sau 24 giờ",
                    "Người nuôi chưa ký hợp đồng sau 24 giờ",
                    $"Bạn đã ký hợp đồng {c.ContractNo} và chuyển {money} cho {lot}. " +
                    "Bạn có thể tiếp tục chờ người nuôi ký, hoặc rút lại và được hoàn đủ 100% số tiền đã chuyển.",
                    label, link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email báo nhà đầu tư hợp đồng {ContractId} quá hạn ký", contractId);
        }
    }

    public async Task NotifyContributionLapsedAsync(long contributionId, decimal refunded, CancellationToken ct)
    {
        try
        {
            var c = await db.Contributions.AsNoTracking().Where(x => x.ContributionId == contributionId)
                .Select(x => new
                {
                    x.InvestorId, x.Batch.BatchCode, x.Batch.Status, x.Batch.CapitalClosedAt,
                    SignFirst = x.Batch.FundingPolicyVersion != null,
                })
                .SingleOrDefaultAsync(ct);
            if (c is null) return;
            var investor = await UserEmailAsync(c.InvestorId, ct);
            if (investor is null) return;

            var money = FormatVnd(refunded);
            var lot = $"Lô {c.BatchCode}";
            const string unsigned = "khi hợp đồng của bạn chưa đủ chữ ký hai Bên, nên khoản góp không còn hiệu lực";
            // Lô huỷ thì CancelledBatchRefundService tự gửi lệnh hoàn; Lô đã mở thì Admin gửi. Chưa chốt được Lô thì chưa biết ai gửi, nên không nói.
            var detail = c.Status == "Cancelled"
                ? $"{lot} đã bị huỷ, nên khoản góp của bạn không còn hiệu lực. Bạn được hoàn đủ {money}. Hệ thống tự hoàn tiền về tài khoản của bạn"
                : c.CapitalClosedAt is not null
                    ? $"{lot} đã chốt vốn {unsigned}. Bạn được hoàn đủ {money}. Admin sẽ gửi tiền hoàn về tài khoản của bạn"
                    : $"{lot} đã hết hạn gọi vốn {unsigned}. Bạn được hoàn đủ {money} về tài khoản của bạn";
            // Trang góp vốn của Lô cũ không ghi khoản đang được hoàn
            var link = c.SignFirst ? $"/investor/contribute/{Uri.EscapeDataString(c.BatchCode)}" : "/investor/contracts";
            await SendSafeAsync(investor, "Danh mục đầu tư", EmailTone.Warning, "Hoàn 100% tiền góp",
                $"[CrabShare] Khoản góp {money} vào {lot} được hoàn đủ",
                $"Khoản góp {money} được hoàn đủ",
                $"{detail}; bạn sẽ nhận được email xác nhận khi tiền đã chuyển.",
                c.SignFirst ? "Xem khoản góp" : "Xem hợp đồng", BaseUrl() + link, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi báo nhà đầu tư khoản góp #{ContributionId} hết hiệu lực và được hoàn", contributionId);
        }
    }

    private sealed record ContractInfo(string ContractNo, string BatchCode, long OperatorId, decimal Amount, long InvestorId, string InvestorName);

    private Task<ContractInfo?> ContractInfoAsync(long contractId, CancellationToken ct) =>
        db.InvestmentContracts.AsNoTracking()
            .Where(x => x.ContractRecordId == contractId)
            .Select(x => new ContractInfo(
                x.ContractNo, x.Contribution.Batch.BatchCode, x.Contribution.Batch.OperatorId, x.Contribution.Amount, x.Contribution.InvestorId,
                x.Contribution.Investor.InvestorKind == "Organization" && x.Contribution.Investor.OrganizationName != null
                    ? x.Contribution.Investor.OrganizationName : x.Contribution.Investor.User.FullName))
            .SingleOrDefaultAsync(ct);

    public async Task NotifyBatchStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct)
    {
        try
        {
            var owner = await OwnerEmailAsync(operatorId, ct);
            if (owner is null) return;

            var code = batchCode;
            await SendSafeAsync(owner, "Phân hạng & Mở bán", EmailTone.Success, "Đang mở bán (Selling)",
                $"[CrabShare] Lô {code} đã hoàn tất phân hạng và mở bán (Selling)",
                $"Lô {code} đã chuyển sang trạng thái Mở bán (Selling)",
                "Toàn bộ cua đủ điều kiện đã được QC chốt hạng. Bạn có thể lập chuyến giao cho các đơn đặt trước.",
                "Quản lý giao hàng", $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(batchCode)}", ct);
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

            var code = batchCode;
            var (tone, kindVi) = assignmentKind switch
            {
                "IncomingInspection" => (EmailTone.Brand, "Kiểm đầu vào"),
                "GradingSession" => (EmailTone.Brand, "Phân hạng cảm quan"),
                "SecondReview" => (EmailTone.Warning, "Kiểm lại lần 2 (QcHold)"),
                "SiteVisit" => (EmailTone.Brand, "Thăm trại giữa vụ"),
                _ => (EmailTone.Brand, assignmentKind),
            };
            var extra = string.IsNullOrWhiteSpace(detail) ? "" : $" Ghi chú: {detail}.";
            var lines = new List<string> { $"Đối tượng: {targetSummary}.{extra}" };

            var batchId = await db.Batches.AsNoTracking().Where(b => b.BatchCode == batchCode)
                .Select(b => (long?)b.BatchId).SingleOrDefaultAsync(ct);
            if (batchId is { } bid)
            {
                var assigned = await db.QcAssignments.AsNoTracking()
                    .Where(a => a.BatchId == bid && a.QcUserId == qcUserId && a.AssignmentKind == assignmentKind && a.Status == "Assigned")
                    .OrderByDescending(a => a.AssignedAt)
                    .Select(a => new { a.TargetType, a.TargetId })
                    .FirstOrDefaultAsync(ct);
                var loc = await QcAssignmentService.ResolveLocationAsync(db, bid, assignmentKind,
                    assigned?.TargetType ?? "Batch", assigned?.TargetId ?? bid, ct);
                if (loc is not null)
                {
                    var place = string.Join(" — ", new[] { loc.SiteName, loc.Address }.Where(x => !string.IsNullOrWhiteSpace(x)));
                    if (!string.IsNullOrWhiteSpace(place)) lines.Add($"Địa điểm: {place}");

                    var contact = (string.IsNullOrWhiteSpace(loc.ContactName), string.IsNullOrWhiteSpace(loc.ContactPhone)) switch
                    {
                        (false, false) => $"{loc.ContactName} ({loc.ContactPhone})",
                        (false, true) => loc.ContactName!,
                        (true, false) => loc.ContactPhone!,
                        _ => "",
                    };
                    if (!string.IsNullOrWhiteSpace(contact)) lines.Add($"Liên hệ: {contact}");

                    if (loc.Latitude is { } lat && loc.Longitude is { } lng)
                        lines.Add($"Chỉ đường: https://www.google.com/maps/search/?api=1&query={lat.ToString(CultureInfo.InvariantCulture)},{lng.ToString(CultureInfo.InvariantCulture)}");
                }
            }
            if (assignmentKind == QcAssignmentKinds.SiteVisit)
                lines.Add("Lưu ý: Gọi xác nhận khi đã tới gần trại để đảm bảo kiểm tra đột xuất (xác thực GPS trong bán kính 2 km).");

            var ctaPath = assignmentKind switch
            {
                "IncomingInspection" => "/qc/incoming",
                "GradingSession" or "SecondReview" => $"/qc/grading/{Uri.EscapeDataString(batchCode)}",
                "SiteVisit" => "/qc/site-visits",
                _ => "/qc",
            };

            await SendSafeAsync(qcUser, "Nhiệm vụ kiểm phẩm QC", tone, $"Phân công · {kindVi}",
                $"[CrabShare] Phân công QC mới ({kindVi}) — Lô {code}",
                $"Bạn vừa được phân công nhiệm vụ {kindVi} cho Lô {code}",
                string.Join("\n", lines),
                "Mở việc cần kiểm", $"{BaseUrl()}{ctaPath}", ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email phân công QC {Kind} cho user #{QcUserId}", assignmentKind, qcUserId);
        }
    }

    public async Task<string?> TrySendQcNoticeAsync(long userId, string title, string body, string path, bool urgent, CancellationToken ct)
    {
        try
        {
            if (await UserEmailAsync(userId, ct) is not { } recipient) return null;
            var named = await LotNames.ForAsync(db, [title, body], ct);
            (title, body) = (named(title), named(body));
            var (html, text) = EmailTemplateRenderer.Render("Lịch thăm trại", urgent ? EmailTone.Warning : EmailTone.Brand, "Lịch QC",
                recipient.FullName, title, body, "Mở CrabShare", BaseUrl() + path);
            await email.SendNowAsync(new EmailMessage(recipient.Email, $"[CrabShare] {title}", html, text), ct);
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            return $"{ex.GetType().Name}: {ex.Message}";
        }
    }

    public async Task RemindScheduleAsync(long operatorId, string orderNo, int seq, DateTimeOffset due, CancellationToken ct)
    {
        var recipient = await OwnerEmailAsync(operatorId, ct);
        if (recipient == null) return;
        await SendSafeAsync(recipient, "Lịch giao hàng", EmailTone.Warning, "Kiểm tra lịch giao",
            $"[CrabShare] Kiểm tra lịch đợt {seq}", $"Đơn {orderNo} tới hạn giao trong 48 giờ",
            $"Đơn {orderNo} hẹn {due.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}. Nếu có nguy cơ trễ, hãy báo người mua.",
            "Xem đợt giao", $"{BaseUrl()}/operator/deliveries", ct);
    }

    public async Task NotifyShipmentPlannedAsync(long customerId, string orderNo, int seq, DateTimeOffset due, CancellationToken ct)
    {
        var recipient = await UserEmailAsync(customerId, ct);
        if (recipient == null) return;
        await SendSafeAsync(recipient, "Lịch giao hàng", EmailTone.Brand, "Đã lập chuyến",
            $"[CrabShare] Lịch giao đợt {seq}", $"Trại đã lập chuyến giao đơn {orderNo}",
            $"Bạn hẹn nhận lúc {due.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy} (giờ Việt Nam).",
            "Xem đơn", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
    }

    public async Task NotifyScheduleAsync(long customerId, string orderNo, int seq, DateTimeOffset proposed, CancellationToken ct)
    {
        var recipient = await UserEmailAsync(customerId, ct);
        if (recipient == null) return;
        var time = proposed.ToOffset(TimeSpan.FromHours(7));
        await SendSafeAsync(recipient, "Lịch giao hàng", EmailTone.Brand, "Đề nghị đổi lịch",
            $"[CrabShare] Đề nghị đổi lịch đợt {seq}", "Trại đề nghị giờ giao mới",
            $"Giờ đề nghị {time:HH:mm dd/MM/yyyy} (giờ Việt Nam). Mở đơn để xem lý do và trả lời.",
            "Xem lịch giao", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
    }

    public async Task NotifyShipmentDispatchedAsync(long customerId, string orderNo, string shipmentNo, string batchCode, int totalCrabs,
        decimal totalKg, CancellationToken ct)
    {
        try
        {
            var customer = await UserEmailAsync(customerId, ct);
            if (customer is null) return;

            var code = batchCode;
            var orderDisplay = Mask(orderNo);
            var shipDisplay = Mask(shipmentNo);
            await SendSafeAsync(customer, "Vận chuyển đơn hàng", EmailTone.Brand, "Đã xuất kho giao hàng",
                $"[CrabShare] Chuyến giao {shipDisplay} (Đơn {orderDisplay}) đã xuất kho",
                $"Đơn hàng {orderDisplay} của bạn đang trên đường giao",
                $"Chuyến giao {shipDisplay} từ Lô {code} đã xuất kho với {totalCrabs:N0} con ({FormatKg(totalKg)} cân xuất). Vui lòng chú ý điện thoại nhận hàng.",
                "Theo dõi đơn hàng", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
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

            var code = batchCode;
            var orderDisplay = Mask(orderNo);
            var shipDisplay = Mask(shipmentNo);
            await SendSafeAsync(customer, "Nghiệm thu đơn hàng", EmailTone.Warning, "Chờ xác nhận nghiệm thu",
                $"[CrabShare] Mời xác nhận biên bản nghiệm thu {shipDisplay} — Đơn {orderDisplay}",
                $"Vui lòng xác nhận biên bản nghiệm thu chuyến giao {shipDisplay}",
                $"Đơn hàng {orderDisplay} (Lô {code}) đã được ghi nhận bàn giao: {acceptedCrabs:N0} con chấp nhận ({FormatKg(acceptedKg)}). Hãy kiểm tra và bấm xác nhận nghiệm thu trên CrabShare.",
                "Xác nhận nghiệm thu", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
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
            var claimDisplay = Mask(claimNo);
            var orderDisplay = Mask(orderNo);

            if (stage == "operator_responded")
            {
                if (customer is null) return;
                var outcomeText = accepted
                    ? $"Hộ nuôi đồng ý phương án xử lý{(refundAmount is { } kg ? $" (mức hoàn dự kiến theo {FormatKg(kg)})" : "")}"
                    : "Hộ nuôi từ chối yêu cầu hoàn tiền";
                await SendSafeAsync(customer, "Xử lý khiếu nại", accepted ? EmailTone.Success : EmailTone.Warning,
                    accepted ? "Hộ nuôi đồng ý" : "Hộ nuôi phản hồi",
                    $"[CrabShare] Phản hồi khiếu nại {claimDisplay} — Đơn {orderDisplay}",
                    $"Hộ nuôi đã phản hồi khiếu nại {claimDisplay}",
                    $"{outcomeText}. Phản hồi: {note}. Vui lòng vào xác nhận đồng ý hoặc chuyển Admin giải quyết.",
                    "Xem khiếu nại", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
                return;
            }

            if (stage == "admin_decided")
            {
                var tone = accepted ? EmailTone.Success : EmailTone.Danger;
                var badge = accepted ? "Chấp nhận hoàn tiền" : "Từ chối khiếu nại";
                var decisionVi = accepted
                    ? $"Chấp nhận khiếu nại{(refundAmount is > 0 ? $" · số tiền hoàn: {FormatVnd(refundAmount.Value)}" : "")}"
                    : "Từ chối khiếu nại";
                if (customer is not null)
                {
                    await SendSafeAsync(customer, "Kết quả khiếu nại", tone, badge,
                        $"[CrabShare] Kết quả xử lý khiếu nại {claimDisplay} — Đơn {orderDisplay}",
                        $"Admin đã ra quyết định cuối cho khiếu nại {claimDisplay}",
                        $"Kết quả: {decisionVi}. Lý do: {note}.",
                        "Xem chi tiết đơn hàng", $"{BaseUrl()}/customer/orders/{orderNo}", ct);
                }

                if (operatorId is { } opId && await OwnerEmailAsync(opId, ct) is { } owner)
                {
                    await SendSafeAsync(owner, "Kết quả khiếu nại", tone, badge,
                        $"[CrabShare] Quyết định Admin cho khiếu nại {claimDisplay} — Đơn {orderDisplay}",
                        $"Admin đã chốt khiếu nại {claimDisplay} của đơn {orderDisplay}",
                        $"Kết quả: {decisionVi}. Ghi chú: {note}.",
                        "Xem đơn hàng", $"{BaseUrl()}/operator/claims", ct);
                }
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email cập nhật khiếu nại {ClaimNo}", claimNo);
        }
    }

    public async Task NotifyHarvestScheduleAsync(HarvestNotice n, CancellationToken ct)
    {
        try
        {
            var code = n.BatchCode;
            var date = n.Date.ToString("dd/MM/yyyy", Vi);
            var reason = string.IsNullOrWhiteSpace(n.Reason) ? "" : $" Lý do: {n.Reason}.";
            var batchUrl = $"{BaseUrl()}/operator/batches/{Uri.EscapeDataString(n.BatchCode)}";

            if (n.ToOperator && await OwnerEmailAsync(n.OperatorId, ct) is { } owner)
            {
                var buyer = n.Kind == HarvestNoticeKind.OverdueEscalated ? await OfftakeBuyerAsync(n.BatchId, ct) : null;
                var call = buyer is null ? "" : $" Hãy gọi báo bên cam kết thu mua {buyer} về ngày có hàng mới.";
                var (tone, badge, subject, heading, detail) = n.Kind switch
                {
                    HarvestNoticeKind.DueToday => (EmailTone.Brand, "Đến hạn thu hoạch", $"[CrabShare] Lô {code} đến hạn thu hoạch hôm nay",
                        $"Lô {code} đến hạn thu hoạch ngày {date}", "Bắt đầu thu hoạch trong hôm nay, hoặc xin gia hạn nếu cua chưa đạt cỡ."),
                    HarvestNoticeKind.Overdue => (EmailTone.Warning, "Quá hạn thu hoạch", $"[CrabShare] Lô {code} quá hạn thu hoạch {n.Days} ngày",
                        $"Lô {code} đã quá hạn thu hoạch {n.Days} ngày", $"Ngày đến hạn là {date}. Bắt đầu thu hoạch hoặc xin gia hạn."),
                    HarvestNoticeKind.OverdueEscalated => (EmailTone.Danger, "Đã báo Admin và nhà đầu tư", $"[CrabShare] Lô {code} quá hạn {n.Days} ngày, đã báo Admin",
                        $"Lô {code} quá hạn thu hoạch {n.Days} ngày", $"Admin, nhà đầu tư và khách đặt trước đã được báo.{call}"),
                    HarvestNoticeKind.MaxReached => (EmailTone.Danger, "Chạm số ngày nuôi tối đa", $"[CrabShare] Lô {code} phải thu hoạch ngay",
                        $"Lô {code} đã nuôi {n.Days} ngày, chạm mức tối đa", "Bắt đầu thu hoạch ngay. Admin đã nhận cảnh báo khẩn."),
                    HarvestNoticeKind.ExtensionApproved => (EmailTone.Success, "Gia hạn được duyệt", $"[CrabShare] Lô {code} được gia hạn {n.Days} ngày",
                        $"Lô {code} được gia hạn đến {date}", "Khách đặt trước và nhà đầu tư đã được báo ngày mới." + reason.Replace("Lý do", "Ghi chú của Admin")),
                    HarvestNoticeKind.ExtensionRejected => (EmailTone.Warning, "Gia hạn bị từ chối", $"[CrabShare] Đề nghị gia hạn Lô {code} bị từ chối",
                        $"Lô {code} vẫn đến hạn ngày {date}", "Admin không duyệt gia hạn." + reason.Replace("Lý do", "Lý do từ chối")),
                    _ => (EmailTone.Brand, "Lịch thu hoạch", $"[CrabShare] Lịch thu hoạch Lô {code}", $"Lô {code}", reason.Trim()),
                };
                await SendSafeAsync(owner, "Lịch thu hoạch", tone, badge, subject, heading, detail, "Mở Lô", batchUrl, ct);
            }

            if (n.ToAdmins)
            {
                var (subject, heading, detail, url) = n.Kind switch
                {
                    HarvestNoticeKind.EarlyHarvest => ($"[CrabShare] Lô {code} thu hoạch sớm {n.Days} ngày", $"Lô {code} bắt đầu thu hoạch sớm {n.Days} ngày",
                        $"Ngày dự kiến là {date}.{reason} Người nuôi đã chụp ảnh bằng chứng.", $"{BaseUrl()}/admin/batches"),
                    HarvestNoticeKind.OverdueEscalated => ($"[CrabShare] Lô {code} quá hạn thu hoạch {n.Days} ngày", $"Lô {code} quá hạn thu hoạch {n.Days} ngày",
                        $"Ngày đến hạn là {date}, người nuôi chưa thu hoạch và chưa được gia hạn.", $"{BaseUrl()}/admin/alerts"),
                    HarvestNoticeKind.MaxReached => ($"[CrabShare] Lô {code} chạm số ngày nuôi tối đa", $"Lô {code} đã nuôi {n.Days} ngày",
                        "Đã chạm số ngày nuôi tối đa của loại cua. Yêu cầu người nuôi bắt đầu thu hoạch ngay.", $"{BaseUrl()}/admin/alerts"),
                    HarvestNoticeKind.ExtensionRequested => ($"[CrabShare] Lô {code} xin gia hạn {n.Days} ngày", $"Lô {code} xin gia hạn đến {date}",
                        $"Người nuôi xin thêm {n.Days} ngày.{reason} Duyệt hoặc từ chối trong mục Gia hạn lưu nuôi.", $"{BaseUrl()}/admin/holding-extensions"),
                    _ => ($"[CrabShare] Lịch thu hoạch Lô {code}", $"Lô {code}", reason.Trim(), $"{BaseUrl()}/admin/batches"),
                };
                await SendManySafeAsync(await AdminEmailsAsync(ct), "Lịch thu hoạch", EmailTone.Warning, "Cần theo dõi", subject, heading, detail, "Mở quản trị", url, ct);
            }

            if (n.ToInvestors)
            {
                var (tone, subject, heading, detail) = n.Kind switch
                {
                    HarvestNoticeKind.EarlyHarvest => (EmailTone.Brand, $"[CrabShare] Lô {code} bắt đầu thu hoạch", $"Lô {code} bắt đầu thu hoạch sớm {n.Days} ngày",
                        $"Ngày dự kiến là {date}.{reason}"),
                    HarvestNoticeKind.OverdueEscalated => (EmailTone.Warning, $"[CrabShare] Lô {code} chậm thu hoạch {n.Days} ngày", $"Lô {code} chậm thu hoạch {n.Days} ngày",
                        $"Ngày đến hạn là {date}. Admin đang theo dõi và yêu cầu người nuôi xử lý."),
                    HarvestNoticeKind.MaxReached => (EmailTone.Warning, $"[CrabShare] Lô {code} chạm số ngày nuôi tối đa", $"Lô {code} đã nuôi {n.Days} ngày",
                        "Admin đã yêu cầu người nuôi bắt đầu thu hoạch ngay."),
                    HarvestNoticeKind.ExtensionApproved => (EmailTone.Brand, $"[CrabShare] Lô {code} được gia hạn lưu nuôi", $"Lô {code} gia hạn {n.Days} ngày, đến {date}",
                        "Admin đã duyệt đề nghị gia hạn của người nuôi."),
                    _ => (EmailTone.Brand, $"[CrabShare] Lịch thu hoạch Lô {code}", $"Lô {code}", reason.Trim()),
                };
                await SendManySafeAsync(await BatchInvestorEmailsAsync(n.BatchId, useConfirmedContributions: false, ct), "Lịch thu hoạch", tone,
                    "Cập nhật Lô", subject, heading, detail, "Xem Lô", $"{BaseUrl()}/investor/portfolio/{Uri.EscapeDataString(n.BatchCode)}", ct);
            }

            if (n.ToBuyers)
            {
                var (subject, heading, detail) = n.Kind switch
                {
                    HarvestNoticeKind.EarlyHarvest => ($"[CrabShare] Hàng của Lô {code} có thể sẵn sớm hơn", $"Lô {code} thu hoạch sớm {n.Days} ngày",
                        "Đơn đặt trước của bạn có thể được giao sớm hơn dự kiến. Cua thu hoạch sớm có thể nhỏ hơn cỡ dự kiến; trại sẽ báo lịch giao cụ thể."),
                    HarvestNoticeKind.OverdueEscalated => ($"[CrabShare] Hàng của Lô {code} giao trễ", $"Lô {code} chậm thu hoạch {n.Days} ngày",
                        "Đơn đặt trước của bạn dự kiến giao trễ hơn kế hoạch. Trại sẽ báo lịch giao mới."),
                    HarvestNoticeKind.ExtensionApproved => ($"[CrabShare] Hàng của Lô {code} dời ngày", $"Lô {code} thu hoạch từ ngày {date}",
                        $"Lô được gia hạn nuôi thêm {n.Days} ngày, ngày giao đơn đặt trước của bạn lùi theo."),
                    _ => ($"[CrabShare] Cập nhật Lô {code}", $"Lô {code}", reason.Trim()),
                };
                await SendManySafeAsync(await PreorderCustomerEmailsAsync(n.BatchId, ct), "Đơn đặt trước", EmailTone.Warning, "Đổi lịch hàng",
                    subject, heading, detail, "Xem đơn hàng", $"{BaseUrl()}/customer", ct);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Lỗi chuẩn bị email lịch thu hoạch Lô {BatchCode}", n.BatchCode);
        }
    }

    private async Task<List<Recipient>> AdminEmailsAsync(CancellationToken ct) =>
        (await db.AppUserRoles.AsNoTracking().Where(r => r.RoleCode == "PlatformAdmin" && r.User.Status == "Active")
            .Select(r => new Recipient(r.User.UserId, r.User.Email, r.User.FullName)).ToListAsync(ct))
        .GroupBy(r => r.Email.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

    private async Task<List<Recipient>> PreorderCustomerEmailsAsync(long batchId, CancellationToken ct) =>
        (await db.SalesOrders.AsNoTracking()
            .Where(o => o.BatchId == batchId && o.OrderType == "PreOrder" && (o.Status == "Deposited" || o.Status == "Confirmed" || o.Status == "Delivering")
                && o.Customer.Status == "Active")
            .Select(o => new Recipient(o.Customer.UserId, o.Customer.Email, o.Customer.FullName)).ToListAsync(ct))
        .GroupBy(r => r.Email.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();

    /// <summary>Bên cam kết thu mua không có tài khoản: trả tên và số điện thoại để người nuôi gọi báo.</summary>
    private async Task<string?> OfftakeBuyerAsync(long batchId, CancellationToken ct)
    {
        var partyId = await db.Batches.AsNoTracking().Where(b => b.BatchId == batchId).Select(b => b.OfftakeBuyerPartyId).SingleOrDefaultAsync(ct);
        if (partyId is null) return null;
        var party = await db.Parties.AsNoTracking().Where(p => p.PartyId == partyId).Select(p => new { p.LegalName, p.Phone }).SingleOrDefaultAsync(ct);
        return party is null ? null : party.Phone is null ? party.LegalName : $"{party.LegalName} ({party.Phone})";
    }

    private sealed record Recipient(long UserId, string Email, string FullName);

    private Task<Recipient?> OwnerEmailAsync(long operatorId, CancellationToken ct) =>
        db.OperatorMembers.AsNoTracking()
            .Where(m => m.OperatorId == operatorId && m.MemberRole == "Owner" && m.User.Status == "Active")
            .OrderBy(m => m.UserId)
            .Select(m => new Recipient(m.User.UserId, m.User.Email, m.User.FullName))
            .FirstOrDefaultAsync(ct);

    private Task<Recipient?> UserEmailAsync(long userId, CancellationToken ct) =>
        db.AppUsers.AsNoTracking()
            .Where(u => u.UserId == userId && u.Status == "Active")
            .Select(u => new Recipient(u.UserId, u.Email, u.FullName))
            .SingleOrDefaultAsync(ct);

    private async Task<List<Recipient>> BatchInvestorEmailsAsync(long batchId, bool useConfirmedContributions, CancellationToken ct)
    {
        var raw = useConfirmedContributions
            ? await db.Contributions.AsNoTracking()
                .Where(c => c.BatchId == batchId && (c.Status == "Confirmed" || c.Status == "Refunded") && c.Investor.User.Status == "Active")
                .Select(c => new Recipient(c.Investor.UserId, c.Investor.User.Email, c.Investor.User.FullName))
                .ToListAsync(ct)
            : await db.CapitalShares.AsNoTracking()
                .Where(s => s.BatchId == batchId && s.Investor.User.Status == "Active")
                .Select(s => new Recipient(s.Investor.UserId, s.Investor.User.Email, s.Investor.User.FullName))
                .ToListAsync(ct);

        return raw
            .Where(r => !string.IsNullOrWhiteSpace(r.Email))
            .GroupBy(r => r.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private async Task SendManySafeAsync(IReadOnlyList<Recipient> recipients, string category, EmailTone tone, string statusBadge,
        string subject, string heading, string detail, string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        if (inbox is not null)
            await inbox.PushAsync(recipients.Select(r => r.UserId), new InboxMessage(category, Unmask(heading), Unmask(detail), ctaUrl[BaseUrl().Length..], tone), ct);
        // Tin lưu trong hộp thư giữ mã Lô (đổi sang tên lúc đọc); email gửi đi thì ghi tên luôn.
        var named = await LotNames.ForAsync(db, [subject, heading, detail], ct);
        (subject, heading, detail) = (named(subject), named(heading), named(detail));
        foreach (var recipient in recipients)
            await MailAsync(recipient, category, tone, statusBadge, subject, heading, detail, ctaLabel, ctaUrl, ct);
    }

    private Task SendSafeAsync(Recipient recipient, string category, EmailTone tone, string statusBadge,
        string subject, string heading, string detail, string ctaLabel, string ctaUrl, CancellationToken ct)
        => SendManySafeAsync([recipient], category, tone, statusBadge, subject, heading, detail, ctaLabel, ctaUrl, ct);

    private async Task MailAsync(Recipient recipient, string category, EmailTone tone, string statusBadge,
        string subject, string heading, string detail, string ctaLabel, string ctaUrl, CancellationToken ct)
    {
        try
        {
            var (html, text) = EmailTemplateRenderer.Render(category, tone, statusBadge, recipient.FullName, heading, detail, ctaLabel, ctaUrl);
            await email.SendAsync(new EmailMessage(recipient.Email, subject, html, text), ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Không gửi được email '{Subject}' tới {To}", subject, recipient.Email);
        }
    }

    private string BaseUrl() => (options.Value.WebBaseUrl ?? "https://crabshare.vercel.app").TrimEnd('/');

    /// <summary>Số kg kiểu Việt Nam: 3,117 kg. Dấu chấm sẽ bị đọc thành hàng nghìn.</summary>
    private static string FormatKg(decimal kg) => $"{kg.ToString("0.###", Vi)} kg";

    private static string FormatVnd(decimal amount) => $"{amount.ToString("N0", Vi)} đ";
    private static string FormatVnTime(DateTimeOffset at) => at.ToOffset(VietnamOffset).ToString("dd/MM/yyyy HH:mm", Vi) + " (UTC+7)";
}
