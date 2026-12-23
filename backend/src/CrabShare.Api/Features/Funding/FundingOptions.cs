namespace CrabShare.Api.Features.Funding;

/// <summary>appsettings "Funding" (TL-17).</summary>
public sealed class FundingOptions
{
    /// <summary>Thời gian giữ chỗ một khoản góp trước khi tự hết hạn.</summary>
    public int ReservationMinutes { get; set; } = 30;

    /// <summary>
    /// Số lượt giữ chỗ không chuyển tiền (để hết hạn hoặc tự huỷ) một nhà đầu tư được có ở một Lô trong
    /// <see cref="UnpaidReservationWindowHours"/> giờ. Đủ số lượt này thì phải chờ, để không ai giữ chỗ liên tục chặn người khác góp.
    /// </summary>
    public int MaxUnpaidReservations { get; set; } = 2;

    /// <summary>Khoảng thời gian (giờ) tính số lượt giữ chỗ không chuyển tiền.</summary>
    public int UnpaidReservationWindowHours { get; set; } = 24;
}
