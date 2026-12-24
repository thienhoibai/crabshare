using CrabShare.Api.Infrastructure.Persistence.Entities;

namespace CrabShare.Api.Features.Grading;

/// <summary>Đánh giá hoàn tất dùng chung cho các đường không đi qua duyệt hoặc loại: kết luận hộp trống và ghi chết con đang xác minh.</summary>
public sealed partial class GradingService
{
    /// <summary>Gọi trong giao dịch đã khoá kiểm toán. Trả true khi Lô vừa chuyển sang mở bán.</summary>
    public async Task<bool> EvaluateCompletionAsync(Batch batch, DateTimeOffset now, CancellationToken ct)
    {
        if (batch.Status == "Liquidating")
        {
            await TryFinalizeLiquidatingQcAsync(batch, now, ct);
            return false;
        }
        if (await noStock.TryCloseAsync(batch, now, ct)) return false;
        return await TryStartSellingAsync(batch, now, ct);
    }

    public Task NotifyStartedSellingAsync(long operatorId, string batchCode, CancellationToken ct)
        => emailNotifier?.NotifyBatchStartedSellingAsync(operatorId, batchCode, ct) ?? Task.CompletedTask;
}
