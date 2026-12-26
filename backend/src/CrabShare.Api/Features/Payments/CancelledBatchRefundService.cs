using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Features.Payments;

/// <summary>
/// BR-079: Lô không mở (thiếu vốn, người nuôi huỷ) thì hệ thống tự gửi mọi lệnh hoàn vốn góp và cọc, Admin không phải phát lệnh.
/// Chỉ gửi lệnh còn Created. Lệnh bị từ chối vì một lý do rõ ràng thì chuyển Failed kèm lý do trong nhật ký để Admin kiểm tra rồi gửi lại
/// ở trang lệnh chi. Lỗi ngoài dự kiến (mất kết nối, không lưu được) thì ghi log và để nguyên Created cho lượt sau, vì ngân hàng có thể đã
/// nhận lệnh. Gửi lại không chi hai lần: mã tham chiếu CHI + số lệnh không đổi và là khoá chống gửi trùng ở ngân hàng.
/// </summary>
public sealed class CancelledBatchRefundService(AppDbContext db, IServiceScopeFactory scopes, ILogger<CancelledBatchRefundService> log)
{
    public async Task<CancelledBatchRefundResult> RunAsync(CancellationToken ct)
    {
        var due = await db.PaymentInstructions.AsNoTracking()
            .Where(i => i.InstructionType == "Refund"
                        && i.Status == "Created"
                        && i.BatchAccount.Batch.Status == "Cancelled"
                        && !db.ProcurementOrders.Any(p => p.BatchId == i.BatchAccount.BatchId &&
                            (p.ProcurementCaseStatus == "Reconciliation" || p.ProcurementCaseStatus == "ManualReview")))
            .OrderBy(i => i.PaymentRecordId).Select(i => i.PaymentRecordId).ToListAsync(ct);
        int sent = 0, failed = 0;
        foreach (var id in due)
        {
            try
            {
                if (await SendOrMarkFailedAsync(id, ct) is not { } accepted) continue;
                if (accepted) sent++; else failed++;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Lỗi khi tự gửi lệnh hoàn {InstructionId}, lượt sau gửi lại nếu lệnh còn Created", id);
            }
        }
        return new CancelledBatchRefundResult(sent, failed);
    }

    /// <summary>true: lệnh đã gửi; false: lệnh chuyển Failed; null: Admin vừa xử lý lệnh này.</summary>
    private async Task<bool?> SendOrMarkFailedAsync(long id, CancellationToken ct)
    {
        try
        {
            // Mỗi lệnh một phạm vi riêng: lệnh lỗi không để lại thay đổi dở dang cho lệnh sau.
            await using var scope = scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<PayoutSendService>().SendAsync(id, ct);
            return result.Status != "Failed";
        }
        catch (AppException e)
        {
            log.LogWarning("Không tự gửi được lệnh hoàn {InstructionId}: {Error}", id, e.Message);
            return await MarkFailedAsync(id, e.Message, ct) ? false : null;
        }
    }

    private async Task<bool> MarkFailedAsync(long id, string error, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLog>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        return await context.InTransactionAsync(async () =>
        {
            await audit.LockAsync(ct);
            var instruction = await context.PaymentInstructions.SingleAsync(i => i.PaymentRecordId == id, ct);
            if (instruction.Status != "Created") return false; // Admin vừa gửi lệnh này.
            var now = AuditChain.Timestamp(clock.GetUtcNow());
            instruction.Status = "Failed";
            instruction.UpdatedAt = now;
            await context.SaveChangesAsync(ct);
            await audit.WriteAsync("payment_instruction", id, "auto_refund_failed", new { status = "Created" },
                new { instruction.Status, amount = (long)instruction.Amount, error }, now, ct);
            return true;
        }, ct);
    }
}

public sealed record CancelledBatchRefundResult(int Sent, int Failed);
