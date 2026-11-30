using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace CrabShare.Api.Infrastructure.Detection;

public sealed class CrabDetectionModelOptions
{
    public string ModelPath { get; set; } = "";
    public float? ConfidenceThreshold { get; set; }
    public string ModelVersion { get; set; } = "";
    public float Weight { get; set; } = 1.0f;
}

public sealed class CrabDetectionOptions
{
    public const string Section = "Detection";
    public bool Enabled { get; set; } = true;
    public string ModelPath { get; set; } = "";
    public float ConfidenceThreshold { get; set; } = 0.45f;
    public string ModelVersion { get; set; } = "crab-detector-v1";
    public string CombineStrategy { get; set; } = "Average";
    public List<CrabDetectionModelOptions> Models { get; set; } = [];
}

/// <summary>
/// Nhận diện cua trong ảnh hộp nuôi bằng mô hình YOLO (.onnx) qua ONNX Runtime (TSK-13, BR-119).
/// </summary>
public sealed class OnnxCrabDetector : ICrabDetector, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;

    internal int InputHeight { get; }
    internal int InputWidth { get; }
    internal float Threshold { get; }
    internal string ModelVersion { get; }

    public OnnxCrabDetector(string resolvedModelPath, IOptions<CrabDetectionOptions> options, ILogger<OnnxCrabDetector> logger)
        : this(resolvedModelPath, options.Value.ConfidenceThreshold, options.Value.ModelVersion, logger)
    {
    }

    public OnnxCrabDetector(string resolvedModelPath, float confidenceThreshold, string? modelVersion, ILogger<OnnxCrabDetector> logger)
    {
        Threshold = Math.Clamp(confidenceThreshold, 0.05f, 0.99f);
        var trimmedVersion = string.IsNullOrWhiteSpace(modelVersion) ? "crab-detector-v1" : modelVersion.Trim();
        ModelVersion = trimmedVersion.Length > 50 ? trimmedVersion[..50] : trimmedVersion;

        using var sessionOptions = new Microsoft.ML.OnnxRuntime.SessionOptions();
        _session = new InferenceSession(resolvedModelPath, sessionOptions);

        var inputMeta = _session.InputMetadata.First();
        _inputName = inputMeta.Key;
        var dims = inputMeta.Value.Dimensions;
        InputHeight = dims.Length >= 4 && dims[2] > 0 ? dims[2] : 640;
        InputWidth = dims.Length >= 4 && dims[3] > 0 ? dims[3] : 640;

        var outputMeta = _session.OutputMetadata.First();
        logger.LogInformation(
            "Loaded ONNX crab detector {ModelVersion} from {Path} (input {InputName}: [{Dims}], output {OutputName}: [{OutDims}], threshold={Threshold})",
            ModelVersion, resolvedModelPath, _inputName, string.Join(',', dims), outputMeta.Key, string.Join(',', outputMeta.Value.Dimensions), Threshold);
    }

    public Task<CrabDetectionResult> DetectAsync(Stream image, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var decoded = DecodeBitmap(image);
        ct.ThrowIfCancellationRequested();
        var maxScore = DetectMaxScore(decoded, ct);

        return Task.FromResult(ToResult(maxScore, Threshold, ModelVersion));
    }

    internal static CrabDetectionResult ToResult(float maxScore, float threshold, string modelVersion)
    {
        if (maxScore >= threshold)
        {
            var conf = Math.Clamp(Math.Round((decimal)maxScore, 4), 0.0001m, 1m);
            return new CrabDetectionResult(true, conf, modelVersion);
        }

        var missingConf = Math.Clamp(Math.Round((decimal)(1f - maxScore), 4), 0.0001m, 1m);
        return new CrabDetectionResult(false, missingConf, modelVersion);
    }

    internal float DetectMaxScore(SKBitmap decoded, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var tensor = PreprocessBitmap(decoded, InputWidth, InputHeight);
        ct.ThrowIfCancellationRequested();
        return RunInference(tensor);
    }

    internal float RunInference(DenseTensor<float> tensor)
    {
        var inputs = new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };
        using var results = _session.Run(inputs);
        var output = results.First().AsTensor<float>();
        return ExtractMaxConfidence(output);
    }

    internal static SKBitmap DecodeBitmap(Stream stream)
    {
        if (stream.CanSeek) stream.Position = 0;
        using var skData = SKData.Create(stream) ?? throw new InvalidOperationException("Không đọc được luồng ảnh.");
        return SKBitmap.Decode(skData) ?? throw new InvalidOperationException("Không giải mã được ảnh.");
    }

    internal static DenseTensor<float> PreprocessBitmap(SKBitmap decoded, int targetW, int targetH)
    {
        var scale = Math.Min((float)targetW / decoded.Width, (float)targetH / decoded.Height);
        var newW = Math.Max(1, (int)Math.Round(decoded.Width * scale));
        var newH = Math.Max(1, (int)Math.Round(decoded.Height * scale));
        var padX = (targetW - newW) / 2f;
        var padY = (targetH - newH) / 2f;

        using var resized = decoded.Resize(new SKImageInfo(newW, newH, SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear))
            ?? throw new InvalidOperationException("Không thay đổi kích thước ảnh được.");

        using var canvasBitmap = new SKBitmap(new SKImageInfo(targetW, targetH, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var canvas = new SKCanvas(canvasBitmap))
        using (var resizedImage = SKImage.FromBitmap(resized))
        {
            canvas.Clear(new SKColor(114, 114, 114));
            canvas.DrawImage(resizedImage, padX, padY, new SKSamplingOptions(SKFilterMode.Linear));
            canvas.Flush();
        }

        var tensor = new DenseTensor<float>([1, 3, targetH, targetW]);
        var dest = tensor.Buffer.Span;
        var planeSize = targetW * targetH;
        var pixels = canvasBitmap.GetPixelSpan();

        for (var i = 0; i < planeSize; i++)
        {
            var offset = i * 4;
            dest[i] = pixels[offset] * (1f / 255f);
            dest[planeSize + i] = pixels[offset + 1] * (1f / 255f);
            dest[2 * planeSize + i] = pixels[offset + 2] * (1f / 255f);
        }

        return tensor;
    }

    internal static float ExtractMaxConfidence(Tensor<float> output)
    {
        var dims = output.Dimensions;
        if (dims.Length != 3 || dims[0] < 1)
            throw new InvalidOperationException($"Unsupported ONNX output shape [{string.Join(',', dims.ToArray())}].");

        var d1 = dims[1];
        var d2 = dims[2];
        var maxScore = 0f;

        if (d1 < d2 && d1 >= 5)
        {
            // Layout [1, 4+C, N], e.g. [1, 5, 8400] from Ultralytics YOLO11n export
            for (var col = 0; col < d2; col++)
            {
                var w = output[0, 2, col];
                var h = output[0, 3, col];
                if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0f || h <= 0f) continue;
                for (var cls = 4; cls < d1; cls++)
                {
                    var score = output[0, cls, col];
                    if (float.IsFinite(score) && score > maxScore) maxScore = score;
                }
            }
        }
        else if (d2 == 6)
        {
            // Post-NMS layout [1, N, 6]: [x1, y1, x2, y2, score, classId]
            for (var row = 0; row < d1; row++)
            {
                var w = output[0, row, 2] - output[0, row, 0];
                var h = output[0, row, 3] - output[0, row, 1];
                if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0f || h <= 0f) continue;
                var score = output[0, row, 4];
                if (float.IsFinite(score) && score > maxScore) maxScore = score;
            }
        }
        else if (d2 >= 5)
        {
            // Layout [1, N, 4+C]
            for (var row = 0; row < d1; row++)
            {
                var w = output[0, row, 2];
                var h = output[0, row, 3];
                if (!float.IsFinite(w) || !float.IsFinite(h) || w <= 0f || h <= 0f) continue;
                for (var cls = 4; cls < d2; cls++)
                {
                    var score = output[0, row, cls];
                    if (float.IsFinite(score) && score > maxScore) maxScore = score;
                }
            }
        }

        return Math.Clamp(maxScore, 0f, 1f);
    }

    public void Dispose() => _session.Dispose();
}

/// <summary>
/// Kết hợp nhiều mô hình ONNX trên cùng một ảnh (chia sẻ bước decode và tiền xử lý theo kích thước input).
/// </summary>
public sealed class EnsembleCrabDetector : ICrabDetector, IDisposable
{
    private readonly IReadOnlyList<(OnnxCrabDetector Detector, float Weight)> _models;
    private readonly string _strategy;
    private readonly float _threshold;
    private readonly string _modelVersion;
    private readonly ILogger<EnsembleCrabDetector> _logger;

    public EnsembleCrabDetector(
        IReadOnlyList<(OnnxCrabDetector Detector, float Weight)> models,
        string? combineStrategy,
        float ensembleThreshold,
        string? modelVersion,
        ILogger<EnsembleCrabDetector> logger)
    {
        if (models.Count == 0)
            throw new ArgumentException("At least one ONNX model is required.", nameof(models));

        _models = models;
        _strategy = string.IsNullOrWhiteSpace(combineStrategy) ? "Average" : combineStrategy.Trim();
        _threshold = Math.Clamp(ensembleThreshold, 0.05f, 0.99f);
        var trimmedVersion = string.IsNullOrWhiteSpace(modelVersion)
            ? string.Join("+", models.Select(m => m.Detector.ModelVersion))
            : modelVersion.Trim();
        _modelVersion = trimmedVersion.Length > 50 ? trimmedVersion[..50] : trimmedVersion;
        _logger = logger;

        _logger.LogInformation(
            "Initialized EnsembleCrabDetector {ModelVersion} with {Count} models [{Models}] (strategy={Strategy}, threshold={Threshold})",
            _modelVersion,
            _models.Count,
            string.Join(", ", _models.Select(m => $"{m.Detector.ModelVersion}(w={m.Weight:0.##})")),
            _strategy,
            _threshold);
    }

    internal string ModelVersion => _modelVersion;

    public Task<CrabDetectionResult> DetectAsync(Stream image, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var decoded = OnnxCrabDetector.DecodeBitmap(image);
        ct.ThrowIfCancellationRequested();

        var tensorCache = new Dictionary<(int Width, int Height), DenseTensor<float>>();
        var scores = new List<(float Score, float Threshold, float Weight)>(_models.Count);

        foreach (var (detector, weight) in _models)
        {
            ct.ThrowIfCancellationRequested();
            var key = (detector.InputWidth, detector.InputHeight);
            if (!tensorCache.TryGetValue(key, out var tensor))
            {
                tensor = OnnxCrabDetector.PreprocessBitmap(decoded, detector.InputWidth, detector.InputHeight);
                tensorCache[key] = tensor;
            }
            var score = detector.RunInference(tensor);
            scores.Add((score, detector.Threshold, weight));
            _logger.LogDebug("Ensemble model {Model} scored {Score:0.4f} (threshold={Threshold:0.2f}, weight={Weight:0.##})",
                detector.ModelVersion, score, detector.Threshold, weight);
        }

        return Task.FromResult(CombineScores(scores, _strategy, _threshold, _modelVersion));
    }

    internal static CrabDetectionResult CombineScores(
        IReadOnlyList<(float Score, float Threshold, float Weight)> scores,
        string? strategy,
        float ensembleThreshold,
        string modelVersion)
    {
        if (scores.Count == 0)
            return new CrabDetectionResult(null, null, modelVersion);

        var clampedThreshold = Math.Clamp(ensembleThreshold, 0.05f, 0.99f);
        var trimmedVersion = string.IsNullOrWhiteSpace(modelVersion) ? "ensemble" : modelVersion.Trim();
        if (trimmedVersion.Length > 50) trimmedVersion = trimmedVersion[..50];

        var mode = (strategy ?? "Average").Trim();
        if (mode.Equals("Any", StringComparison.OrdinalIgnoreCase) || mode.Equals("Max", StringComparison.OrdinalIgnoreCase))
        {
            var detected = scores.Any(s => s.Score >= s.Threshold);
            var maxScore = scores.Max(s => s.Score);
            var conf = Math.Clamp(Math.Round((decimal)(detected ? maxScore : 1f - maxScore), 4), 0.0001m, 1m);
            return new CrabDetectionResult(detected, conf, trimmedVersion);
        }

        if (mode.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            var detected = scores.All(s => s.Score >= s.Threshold);
            var minScore = scores.Min(s => s.Score);
            var conf = Math.Clamp(Math.Round((decimal)(detected ? minScore : 1f - minScore), 4), 0.0001m, 1m);
            return new CrabDetectionResult(detected, conf, trimmedVersion);
        }

        var totalWeight = 0f;
        var weightedSum = 0f;
        foreach (var (score, _, weight) in scores)
        {
            var w = weight > 0f && float.IsFinite(weight) ? weight : 1f;
            weightedSum += score * w;
            totalWeight += w;
        }
        var avg = totalWeight > 0f ? weightedSum / totalWeight : scores[0].Score;
        return OnnxCrabDetector.ToResult(avg, clampedThreshold, trimmedVersion);
    }

    public void Dispose()
    {
        foreach (var (detector, _) in _models)
            detector.Dispose();
    }
}
