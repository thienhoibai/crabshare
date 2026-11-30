using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<DeliveryQuoteEmail> DeliveryQuoteEmails => Set<DeliveryQuoteEmail>();
}

[Table("preorder_delivery_quote_email", Schema = "dbo")]
[Index(nameof(QuoteId), nameof(EventType), nameof(RecipientUserId), IsUnique = true)]
public sealed class DeliveryQuoteEmail
{
    [Key, Column("email_id")] public long EmailId { get; set; }
    [Column("quote_id")] public long QuoteId { get; set; }
    [Column("event_type"), MaxLength(20)] public string EventType { get; set; } = "";
    [Column("recipient_user_id")] public long RecipientUserId { get; set; }
    [Column("recipient_email"), MaxLength(256)] public string RecipientEmail { get; set; } = "";
    [Column("subject"), MaxLength(250)] public string Subject { get; set; } = "";
    [Column("html_body")] public string HtmlBody { get; set; } = "";
    [Column("text_body")] public string TextBody { get; set; } = "";
    [Column("status"), MaxLength(12)] public string Status { get; set; } = "Pending";
    [Column("attempts")] public int Attempts { get; set; }
    [Column("next_attempt_at")] public DateTimeOffset NextAttemptAt { get; set; }
    [Column("lease_until")] public DateTimeOffset? LeaseUntil { get; set; }
    [Column("lease_token")] public Guid? LeaseToken { get; set; }
    [Column("last_error"), MaxLength(120)] public string? LastError { get; set; }
    [Column("created_at")] public DateTimeOffset CreatedAt { get; set; }
    [Column("sent_at")] public DateTimeOffset? SentAt { get; set; }
}
