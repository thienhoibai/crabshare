using CrabShare.Api.Common.Errors;

namespace CrabShare.Api.Features.Devices;

/// <summary>Giới hạn số lần thử mã ghép nối sai theo từng hộ nuôi để tránh dò mã.</summary>
public sealed class PairingAttemptLimiter(TimeProvider clock)
{
    private sealed record Window(DateTimeOffset End, int Count);

    private readonly Dictionary<long, Window> _windows = [];
    private readonly object _gate = new();
    private const int MaxFailures = 10;

    public void EnsureAllowed(long operatorId)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in _windows.Where(p => p.Value.End <= now).Select(p => p.Key).ToArray())
                _windows.Remove(expired);
            if (_windows.TryGetValue(operatorId, out var window) && window.Count >= MaxFailures)
                throw new AppException(429, "device.pairing_rate_limited", "Bạn đã nhập sai mã ghép nối quá nhiều lần. Vui lòng thử lại sau 15 phút.");
        }
    }

    public void RecordFailure(long operatorId)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            foreach (var expired in _windows.Where(p => p.Value.End <= now).Select(p => p.Key).ToArray())
                _windows.Remove(expired);
            _windows.TryGetValue(operatorId, out var window);
            if (window is null && _windows.Count >= 10_000) return;
            _windows[operatorId] = new(window?.End ?? now.AddMinutes(15), (window?.Count ?? 0) + 1);
        }
    }

    public void Reset(long operatorId)
    {
        lock (_gate) _windows.Remove(operatorId);
    }
}
