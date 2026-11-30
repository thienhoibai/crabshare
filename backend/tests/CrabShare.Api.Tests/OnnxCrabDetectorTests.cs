using CrabShare.Api.Infrastructure.Detection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Xunit.Abstractions;

namespace CrabShare.Api.Tests;

public class OnnxCrabDetectorTests(ITestOutputHelper output)
{
    private static string? FindModelPath(string fileName = "crab-detector-v1.onnx")
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "backend", "src", "CrabShare.Api", "storage", "models", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    private static byte[] EncodeEmptyBlueBoxJpeg()
    {
        using var bmp = new SKBitmap(640, 480);
        using (var canvas = new SKCanvas(bmp))
            canvas.Clear(new SKColor(18, 65, 118));
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 90);
        return data.ToArray();
    }

    [Fact]
    public void CombineScores_supports_average_any_all_and_truncates_version()
    {
        var avgPos = EnsembleCrabDetector.CombineScores([(0.80f, 0.45f, 1f), (0.30f, 0.45f, 1f)], "Average", 0.45f, "crab-detector-v1+v2");
        Assert.True(avgPos.CrabDetected);
        Assert.Equal(0.55m, avgPos.Confidence);
        Assert.Equal("crab-detector-v1+v2", avgPos.ModelVersion);

        var weightedNeg = EnsembleCrabDetector.CombineScores([(0.90f, 0.45f, 1f), (0.10f, 0.45f, 3f)], "Average", 0.45f, "v1+v2");
        Assert.False(weightedNeg.CrabDetected);
        Assert.Equal(0.7m, weightedNeg.Confidence);

        var anyPos = EnsembleCrabDetector.CombineScores([(0.20f, 0.45f, 1f), (0.62f, 0.45f, 1f)], "Any", 0.45f, "v1+v2");
        Assert.True(anyPos.CrabDetected);
        Assert.Equal(0.62m, anyPos.Confidence);

        var allNeg = EnsembleCrabDetector.CombineScores([(0.85f, 0.45f, 1f), (0.35f, 0.45f, 1f)], "All", 0.45f, new string('x', 60));
        Assert.False(allNeg.CrabDetected);
        Assert.Equal(0.65m, allNeg.Confidence);
        Assert.Equal(50, allNeg.ModelVersion.Length);
    }

    [Fact]
    public async Task Empty_blue_box_image_runs_cleanly_and_reports_no_crab()
    {
        var modelPath = FindModelPath("crab-detector-v1.onnx");
        if (modelPath is null) return; // CI environments without *.onnx skip gracefully

        using var detector = new OnnxCrabDetector(
            modelPath,
            Options.Create(new CrabDetectionOptions { ModelPath = modelPath, ConfidenceThreshold = 0.45f, ModelVersion = "crab-detector-v1" }),
            NullLogger<OnnxCrabDetector>.Instance);

        await using var stream = new MemoryStream(EncodeEmptyBlueBoxJpeg());
        var result = await detector.DetectAsync(stream, CancellationToken.None);
        output.WriteLine($"Synthetic empty blue box -> CrabDetected={result.CrabDetected}, Confidence={result.Confidence}, Model={result.ModelVersion}");
        Assert.Equal("crab-detector-v1", result.ModelVersion);
        Assert.False(result.CrabDetected);
        Assert.InRange(result.Confidence!.Value, 0.0001m, 1m);
    }

    [Fact]
    public async Task Ensemble_runs_both_v1_and_v2_on_empty_blue_box()
    {
        var v1Path = FindModelPath("crab-detector-v1.onnx");
        var v2Path = FindModelPath("crab-detector-v2.onnx");
        if (v1Path is null || v2Path is null) return; // CI environments without *.onnx skip gracefully

        var d1 = new OnnxCrabDetector(v1Path, 0.45f, "v1", NullLogger<OnnxCrabDetector>.Instance);
        var d2 = new OnnxCrabDetector(v2Path, 0.45f, "v2", NullLogger<OnnxCrabDetector>.Instance);
        using var ensemble = new EnsembleCrabDetector(
            [(d1, 1.0f), (d2, 1.0f)],
            "Average",
            0.45f,
            "crab-detector-v1+v2",
            NullLogger<EnsembleCrabDetector>.Instance);

        await using var stream = new MemoryStream(EncodeEmptyBlueBoxJpeg());
        var result = await ensemble.DetectAsync(stream, CancellationToken.None);
        output.WriteLine($"Ensemble empty blue box -> CrabDetected={result.CrabDetected}, Confidence={result.Confidence}, Model={result.ModelVersion}");
        Assert.Equal("crab-detector-v1+v2", result.ModelVersion);
        Assert.False(result.CrabDetected);
        Assert.InRange(result.Confidence!.Value, 0.0001m, 1m);
    }
}
