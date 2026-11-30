using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SkiaSharp;

namespace CrabShare.Api.Infrastructure.Detection;

public sealed class CrabDetectionOptions
{
    public const string Section = "Detection";
    public string ModelPath { get; set; } = "";
    public float ConfidenceThreshold { get; set; } = 0.45f;
    public string ModelVersion { get; set; } = "crab-detector-v1";
}

/// <summary>
/// Nhận diện cua trong ảnh hộp nuôi bằng mô hình YOLO (.onnx) qua ONNX Runtime (TSK-13, BR-119).
/// </summary>
public sealed class OnnxCrabDetector : ICrabDetector, IDisposable
{
    private readonly InferenceSession _session;
    private readonly string _inputName;
    private readonly int _inputHeight;
    private readonly int _inputWidth;
    private readonly float _threshold;
    private readonly string _modelVersion;

    public OnnxCrabDetector(string resolvedModelPath, IOptions<CrabDetectionOptions> options, ILogger<OnnxCrabDetector> logger)
    {
        var cfg = options.Value;
        _threshold = Math.Clamp(cfg.ConfidenceThreshold, 0.05f, 0.99f);
        _modelVersion = string.IsNullOrWhiteSpace(cfg.ModelVersion) ? "crab-detector-v1" : cfg.ModelVersion.Trim();

        using var sessionOptions = new Microsoft.ML.OnnxRuntime.SessionOptions();
        _session = new InferenceSession(resolvedModelPath, sessionOptions);

        var inputMeta = _session.InputMetadata.First();
        _inputName = inputMeta.Key;
        var dims = inputMeta.Value.Dimensions;
        _inputHeight = dims.Length >= 4 && dims[2] > 0 ? dims[2] : 640;
        _inputWidth = dims.Length >= 4 && dims[3] > 0 ? dims[3] : 640;

        var outputMeta = _session.OutputMetadata.First();
        logger.LogInformation(
            "Loaded ONNX crab detector {ModelVersion} from {Path} (input {InputName}: [{Dims}], output {OutputName}: [{OutDims}], threshold={Threshold})",
            _modelVersion, resolvedModelPath, _inputName, string.Join(',', dims), outputMeta.Key, string.Join(',', outputMeta.Value.Dimensions), _threshold);
    }

    public Task<CrabDetectionResult> DetectAsync(Stream image, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var tensor = Preprocess(image, _inputWidth, _inputHeight);
        ct.ThrowIfCancellationRequested();

        var inputs = new[] { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };
        using var results = _session.Run(inputs);
        var output = results.First().AsTensor<float>();
        var maxScore = ExtractMaxConfidence(output);

        if (maxScore >= _threshold)
        {
            var conf = Math.Clamp(Math.Round((decimal)maxScore, 4), 0.0001m, 1m);
            return Task.FromResult(new CrabDetectionResult(true, conf, _modelVersion));
        }

        var missingConf = Math.Clamp(Math.Round((decimal)(1f - maxScore), 4), 0.0001m, 1m);
        return Task.FromResult(new CrabDetectionResult(false, missingConf, _modelVersion));
    }

    private static DenseTensor<float> Preprocess(Stream stream, int targetW, int targetH)
    {
        if (stream.CanSeek) stream.Position = 0;
        using var skData = SKData.Create(stream) ?? throw new InvalidOperationException("Không đọc được luồng ảnh.");
        using var decoded = SKBitmap.Decode(skData) ?? throw new InvalidOperationException("Không giải mã được ảnh.");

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
            canvas.DrawImage(resizedImage, padX, padY);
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
