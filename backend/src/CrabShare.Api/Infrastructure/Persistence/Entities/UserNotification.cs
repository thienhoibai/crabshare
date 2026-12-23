namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>Một thông báo trên web của một người dùng (user_record, record_type = 'Notification').</summary>
public partial class UserNotification : UserRecord
{
    public long UserId { get; set; }
    public string? Category { get; set; }
    public string Title { get; set; } = null!;
    public string Body { get; set; } = null!;
    /// <summary>Đường dẫn trong web, luôn bắt đầu bằng "/".</summary>
    public string? Link { get; set; }
    public string? Tone { get; set; }
    /// <summary>Khoá của sự kiện: cùng người và cùng khoá thì chỉ báo một lần.</summary>
    public string? DedupeKey { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}
