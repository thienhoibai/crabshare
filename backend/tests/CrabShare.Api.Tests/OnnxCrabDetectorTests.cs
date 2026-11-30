using CrabShare.Api.Infrastructure.Detection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkiaSharp;
using Xunit.Abstractions;

namespace CrabShare.Api.Tests;

public class OnnxCrabDetectorTests(ITestOutputHelper output)
{
    private static string? FindModelPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "backend", "src", "CrabShare.Api", "storage", "models", "crab-detector-v1.onnx");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        return null;
    }

    [Fact]
    public async Task Empty_blue_box_image_runs_cleanly_and_reports_no_crab()
    {
        var modelPath = FindModelPath();
        if (modelPath is null) return; // CI environments without *.onnx skip gracefully

        using var detector = new OnnxCrabDetector(
            modelPath,
            Options.Create(new CrabDetectionOptions { ModelPath = modelPath, ConfidenceThreshold = 0.45f, ModelVersion = "crab-detector-v1" }),
            NullLogger<OnnxCrabDetector>.Instance);

        using var bmp = new SKBitmap(640, 480);
        using (var canvas = new SKCanvas(bmp))
            canvas.Clear(new SKColor(18, 65, 118));
        using var data = bmp.Encode(SKEncodedImageFormat.Jpeg, 90);
        await using var stream = data.AsStream();

        var result = await detector.DetectAsync(stream, CancellationToken.None);
        output.WriteLine($"Synthetic empty blue box -> CrabDetected={result.CrabDetected}, Confidence={result.Confidence}, Model={result.ModelVersion}");
        Assert.Equal("crab-detector-v1", result.ModelVersion);
        Assert.False(result.CrabDetected);
        Assert.InRange(result.Confidence!.Value, 0.0001m, 1m);
    }
}
