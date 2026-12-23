// Handwritten additions for V008; database-first generated files remain untouched.
namespace CrabShare.Api.Infrastructure.Persistence.Entities;

public partial class Batch
{
    public string? RejectionReason { get; set; }
    /// <summary>V108: JSON các phần Admin chỉ ra là sai; trống khi Lô không bị trả về.</summary>
    public string? ReviewIssuesJson { get; set; }
}
public partial class StandardCostVersion
{
    public ICollection<StandardCostTranchePlan> TranchePlans { get; set; } = new List<StandardCostTranchePlan>();
}
public sealed class StandardCostTranchePlan : CostRecord
{
    public long CostVersionId { get; set; }
    public byte TrancheNo { get; set; }
    public DateOnly? PlannedDate { get; set; }
    public string? AnchorCode { get; set; }
    public short? OffsetDays { get; set; }
    public string UnlockCondition { get; set; } = "";
    // V019: mốc giải ngân theo tỷ lệ (BR-145, BR-146)
    public string? MilestoneKind { get; set; }
    public string? MilestoneName { get; set; }
    public decimal? Pct { get; set; }
    // V091: vai trò thụ hưởng và chế độ chi trả của quy tắc giải ngân.
    public string? BeneficiaryRole { get; set; }
    public string? PayoutMode { get; set; }
    public StandardCostVersion CostVersion { get; set; } = null!;
}
