using CrabShare.Api.Infrastructure.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

public partial class AppDbContext
{
    public DbSet<Party> Parties => Set<Party>();
    public DbSet<PartnerRole> PartnerRoles => Set<PartnerRole>();
    public DbSet<PartySite> PartySites => Set<PartySite>();
    public DbSet<RelatedParty> RelatedParties => Set<RelatedParty>();
    public DbSet<BatchParticipant> BatchParticipants => Set<BatchParticipant>();
    public DbSet<PlatformParameter> PlatformParameters => Set<PlatformParameter>();
    public DbSet<PartyDocument> PartyDocuments => Set<PartyDocument>();
    public DbSet<OperatorFarmPhoto> OperatorFarmPhotos => Set<OperatorFarmPhoto>();

    private static void ConfigureParties(ModelBuilder model)
    {
        model.Entity<Party>().ToTable("party");
        // evidence_record gộp ảnh bằng chứng, kết quả nhận diện, lượt duyệt và yêu cầu chụp (V049).
        var evidenceRecord = model.Entity<EvidenceRecord>();
        evidenceRecord.Property<string>("record_type").HasMaxLength(30).IsUnicode(false);
        evidenceRecord.HasDiscriminator<string>("record_type")
            .HasValue<Evidence>("Evidence").HasValue<EvidenceDetection>("Detection").HasValue<EvidenceReview>("Review").HasValue<CaptureRequest>("CaptureRequest");
        // contract_record gộp hợp đồng góp vốn, mẫu, chữ ký, công bố và xác nhận rủi ro, cam kết bao tiêu (V048).
        var contractRecord = model.Entity<ContractRecord>();
        contractRecord.Property<string>("record_type").HasMaxLength(30).IsUnicode(false);
        contractRecord.HasDiscriminator<string>("record_type")
            .HasValue<InvestmentContract>("Contract").HasValue<ContractTemplate>("Template").HasValue<ContractSignature>("Signature")
            .HasValue<RiskDisclosure>("RiskDisclosure").HasValue<RiskAcknowledgement>("RiskAcknowledgement").HasValue<OfftakeCommitment>("Offtake");
        // user_record gộp vai trò, địa chỉ, eKYC và tài khoản nhận tiền của người dùng (V045).
        var userRecord = model.Entity<UserRecord>();
        userRecord.Property<string>("record_type").HasMaxLength(30).IsUnicode(false);
        userRecord.HasDiscriminator<string>("record_type")
            .HasValue<AppUserRole>("Role").HasValue<CustomerAddress>("Address").HasValue<KycCheck>("KycCheck")
            .HasValue<KycHandoff>("KycHandoff").HasValue<PayoutAccount>("PayoutAccount").HasValue<UserNotification>("Notification");
        model.Entity<UserNotification>(e =>
        {
            e.HasIndex(n => new { n.UserId, n.UserRecordId }, "ix_notification_user");
            e.Property(n => n.UserId).HasColumnName("user_id");
            e.Property(n => n.Category).HasMaxLength(60).HasColumnName("notice_category");
            e.Property(n => n.Title).HasMaxLength(250).HasColumnName("notice_title");
            e.Property(n => n.Body).HasMaxLength(1500).HasColumnName("notice_body");
            e.Property(n => n.Link).HasMaxLength(300).IsUnicode(false).HasColumnName("notice_link");
            e.Property(n => n.Tone).HasMaxLength(12).IsUnicode(false).HasColumnName("notice_tone");
            e.Property(n => n.DedupeKey).HasMaxLength(150).IsUnicode(false).HasColumnName("dedupe_key");
            e.Property(n => n.CreatedAt).HasPrecision(3).HasColumnName("created_at");
            e.Property(n => n.ReadAt).HasPrecision(3).HasColumnName("read_at");
        });
        // party_record gộp giấy tờ, ảnh cơ sở nuôi (V060), vai trò, cơ sở và người liên quan của đối tác (V044).
        var partyRecord = model.Entity<PartyRecord>();
        partyRecord.Property<string>("record_type").HasMaxLength(30).IsUnicode(false);
        partyRecord.HasDiscriminator<string>("record_type")
            .HasValue<PartyDocument>("Document").HasValue<OperatorFarmPhoto>("FarmPhoto")
            .HasValue<PartnerRole>("Role").HasValue<PartySite>("Site").HasValue<RelatedParty>("RelatedParty");
        model.Entity<Party>().HasMany(p => p.Roles).WithOne(r => r.Party).HasForeignKey(r => r.PartyId);
        model.Entity<Party>().HasMany(p => p.Sites).WithOne().HasForeignKey(s => s.PartyId);
        // Bảng có trigger chặn sửa/xoá: EF không được dùng OUTPUT khi chèn.
        model.Entity<PlatformParameter>().ToTable("platform_parameter", t => t.UseSqlOutputClause(false));
    }
}
