using System;
using System.Collections.Generic;

namespace CrabShare.Api.Infrastructure.Persistence.Entities;

/// <summary>
/// Phần chia của từng nhà đầu tư; tổng khớp Revenue Pool tới từng đồng
/// </summary>
public partial class SettlementLine : SettlementRecord
{
    public long SettlementId { get; set; }

    public long BatchId { get; set; }

    public long InvestorId { get; set; }

    public decimal CapitalReturn { get; set; }

    /// <summary>
    /// Âm khi lô lỗ; lỗ không vượt vốn góp
    /// </summary>
    public decimal ProfitShare { get; set; }

    public decimal TaxWithheld { get; set; }

    public decimal NetPayout { get; set; }

    /// <summary>
    /// Tiền cua người này còn nợ ở chính lô, trừ thẳng vào phần được chia
    /// </summary>
    [System.ComponentModel.DataAnnotations.Schema.Column("debt_offset", TypeName = "decimal(18, 0)")]
    public decimal? DebtOffset { get; set; }

    /// <summary>Bù tiền chia cua: dương là được cộng (nhận thiếu cua), âm là bị trừ (nhận vượt).</summary>
    [System.ComponentModel.DataAnnotations.Schema.Column("distribution_adjustment", TypeName = "decimal(18, 0)")]
    public decimal? DistributionAdjustment { get; set; }

    public decimal InKindQtyKg { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public virtual Batch Batch { get; set; } = null!;

    public virtual CapitalShare CapitalShare { get; set; } = null!;

    public virtual Investor Investor { get; set; } = null!;

    public virtual ICollection<PaymentInstruction> PaymentInstructions { get; set; } = new List<PaymentInstruction>();

    public virtual Settlement Settlement { get; set; } = null!;
}
