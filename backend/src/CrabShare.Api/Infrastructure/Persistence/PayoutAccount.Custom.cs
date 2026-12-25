namespace CrabShare.Api.Infrastructure.Persistence.Entities;

public partial class PayoutAccount
{
    public string? AccountNoDigest { get; set; }

    /// <summary>Đối tác nhận tiền (nhà cung cấp cua); người nuôi khai, Admin xác minh. Đúng một trong ba chủ sở hữu có giá trị.</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column("owner_party_id")]
    public long? OwnerPartyId { get; set; }

    /// <summary>Ghi chú của Admin khi xác minh hoặc từ chối tài khoản nhà cung cấp.</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column("review_note"), System.ComponentModel.DataAnnotations.MaxLength(300)]
    public string? ReviewNote { get; set; }
}
