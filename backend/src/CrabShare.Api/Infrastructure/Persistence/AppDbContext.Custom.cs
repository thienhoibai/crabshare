using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Infrastructure.Persistence;

/// <summary>
/// Phần cấu hình viết tay của AppDbContext.
/// AppDbContext.cs và thư mục Entities/ ban đầu sinh tự động từ CSDL (database-first). Từ V036 (gộp bảng theo cột record_type)
/// hai chỗ đó được sửa tay và không chạy scaffold lại nữa. Cấu hình thêm (query filter, converter...) đặt ở file này hoặc các file AppDbContext.&lt;Nhóm&gt;.cs.
/// Cách sinh lại: xem database/README.md, mục "Đổi lược đồ".
/// </summary>
public partial class AppDbContext
{
    public DbSet<Entities.TrancheDossier> TrancheDossiers => Set<Entities.TrancheDossier>();

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder)
    {
        ConfigureBatchReview(modelBuilder);
        ConfigureOrderShipping(modelBuilder);
        ConfigurePayoutProtection(modelBuilder);
        ConfigureProduction(modelBuilder);
        ConfigureSlotEvents(modelBuilder);
        ConfigureBr15(modelBuilder); // các bảng theo BR v1.5, xem AppDbContext.Br15.cs
        ConfigureCapitalPlan(modelBuilder); // chính sách giải ngân & kế hoạch thu mua đa đợt (V091)
        // Ví dụ: modelBuilder.Entity<Entities.Batch>().HasQueryFilter(b => b.Status != "Cancelled");

        // Hai người đổi giá cùng lúc: lần lưu sau bị từ chối thay vì ghi "giá cũ" sai vào lịch sử giá

        // Scaffold hiểu nhầm index unique có filter thành quan hệ 1:1.
        // Một khách có nhiều địa chỉ; chỉ địa chỉ mặc định mới unique.
        var addresses = modelBuilder.Entity<Entities.CustomerAddress>();
        var scaffoldedRelation = addresses.Metadata.FindNavigation(nameof(Entities.CustomerAddress.Customer))!.ForeignKey;
        addresses.Metadata.RemoveForeignKey(scaffoldedRelation);
        modelBuilder.Entity<Entities.Customer>().Ignore(c => c.CustomerAddress);
        addresses.HasOne(a => a.Customer).WithMany()
            .HasForeignKey(a => a.CustomerId).HasConstraintName("fk_customer_address_customer_id");

        // Chỉ phiên bản Locked là unique theo batch_id; một lô có nhiều phiên bản chi phí.
        var costs = modelBuilder.Entity<Entities.StandardCostVersion>();
        var costRelation = costs.Metadata.FindNavigation(nameof(Entities.StandardCostVersion.Batch))!.ForeignKey;
        costs.Metadata.RemoveForeignKey(costRelation);
        modelBuilder.Entity<Entities.Batch>().Ignore(b => b.StandardCostVersion);
        costs.HasOne(c => c.Batch).WithMany().HasForeignKey(c => c.BatchId)
            .HasConstraintName("fk_standard_cost_version_batch_id");

        // ux_slot_active is unique only for open allocations; released allocations remain history.
        var allocations = modelBuilder.Entity<Entities.SlotAllocation>();
        var slotRelation = allocations.Metadata.FindNavigation(nameof(Entities.SlotAllocation.Slot))!.ForeignKey;
        allocations.Metadata.RemoveForeignKey(slotRelation);
        modelBuilder.Entity<Entities.PhysicalSlot>().Ignore(s => s.SlotAllocation);
        allocations.HasOne(a => a.Slot).WithMany().HasForeignKey(a => a.SlotId)
            .OnDelete(DeleteBehavior.ClientSetNull).HasConstraintName("fk_slot_allocation_slot_id");
    }
}
