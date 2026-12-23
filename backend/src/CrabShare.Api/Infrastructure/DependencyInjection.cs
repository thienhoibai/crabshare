using CrabShare.Api.Common.Auditing;
using CrabShare.Api.Infrastructure.Detection;
using CrabShare.Api.Infrastructure.Email;
using CrabShare.Api.Infrastructure.Ekyc;
using CrabShare.Api.Infrastructure.Payments;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Signing;
using CrabShare.Api.Infrastructure.Storage;
using CrabShare.Api.Features.Alerts;
using CrabShare.Api.Features.Evidence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CrabShare.Api.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        var conn = config.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(conn))
            throw new InvalidOperationException("Thiếu ConnectionStrings:Default. Xem backend/README.md.");

        services.AddDbContext<AppDbContext>(o => o.UseSqlServer(conn, sql => sql.EnableRetryOnFailure(3)));
        services.AddSingleton(TimeProvider.System);
        services.AddOptions<CaptureRequestOptions>().Bind(config.GetSection(CaptureRequestOptions.Section))
            .Validate(o => o.IntervalMinutes is >= 1 and <= 60 && o.UtcOffsetHours is >= -12 and <= 14
                && o.DailyRequestHour is >= 0 and <= 23 && o.ResponseWindowMinutes is >= 1 and <= 1440
                && o.AlertAckWithinHours is >= 1 and <= 720, "Invalid capture request configuration").ValidateOnStart();
        services.AddHostedService<CaptureRequestWorker>();
        services.AddOptions<EvidenceOptions>().Bind(config.GetSection("Evidence"))
            .Validate(o => o.SimilarityDistance is >= 0 and <= 16 && o.StaleCaptureHours is >= 1 and <= 720, "Invalid Evidence configuration")
            .ValidateOnStart();
        services.Configure<AlertThresholds>(config.GetSection("Alerts:Thresholds"));
        services.AddOptions<AlertJobOptions>().Bind(config.GetSection("Alerts:Jobs"))
            .Validate(o => o.IntervalMinutes is >= 1 and <= 1440 && o.UtcOffsetHours is >= -12 and <= 14
                && o.DailyLogDueHour is >= 0 and <= 23 && o.AckWithinHours is >= 1 and <= 720, "Invalid Alerts:Jobs configuration")
            .ValidateOnStart();
        services.AddHostedService<AlertJobWorker>();

        services.Configure<StorageOptions>(config.GetSection("Storage"));
        services.AddSingleton<LocalFileStorage>();
        var storageProvider = config["Storage:Provider"] ?? "Local";
        if (storageProvider.Equals("Cloudinary", StringComparison.OrdinalIgnoreCase))
        {
            var cloudinary = CloudinaryStorageOptions.Read(config);
            services.AddSingleton(cloudinary);
            services.AddHttpClient("CloudinaryStorage", client => client.Timeout = TimeSpan.FromSeconds(60))
                .RemoveAllLoggers()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) });
            services.AddSingleton<IFileStorage>(sp => new CloudinaryFileStorage(cloudinary,
                sp.GetRequiredService<LocalFileStorage>(), sp.GetRequiredService<IHttpClientFactory>().CreateClient("CloudinaryStorage"),
                sp.GetRequiredService<TimeProvider>()));
        }
        else if (storageProvider.Equals("Local", StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IFileStorage>(sp => sp.GetRequiredService<LocalFileStorage>());
        else throw new InvalidOperationException("Storage:Provider phải là Local hoặc Cloudinary.");
        services.AddScoped<GradeAiImageStorage>();

        // Nhật ký kiểm toán dùng chung (TH-02) + job kiểm tra chuỗi băm mỗi 6 giờ
        services.AddScoped<IAuditLog, AuditLogService>();
        services.AddHostedService<AuditChainCheckJob>();

        // Dịch vụ bên ngoài: hiện dùng bản giả lập (Fake*) để dev và demo.
        // Khi có tài khoản sandbox thật, viết class mới cài cùng interface rồi đổi dòng đăng ký ở đây.
        // Cổng thanh toán: mặc định bản giả lập trong API (xác nhận ngay). Payments:Provider = MockBank thì nối ngân hàng giả lập
        // chạy riêng bên ngoài (backend/tools/CrabShare.MockBank): tiền vào và kết quả lệnh chi báo về qua webhook.
        var paymentProvider = config["Payments:Provider"] is { Length: > 0 } configured ? configured.Trim() : Features.Payments.PaymentOptions.FakeProvider;
        if (paymentProvider.Equals(Features.Payments.PaymentOptions.MockBankProvider, StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(config["Payments:MockBank:BaseUrl"], UriKind.Absolute, out var bankUrl) || bankUrl.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("Payments:Provider = MockBank cần Payments:MockBank:BaseUrl là địa chỉ http(s) của ngân hàng giả lập.");
            if (string.IsNullOrWhiteSpace(config["Payments:WebhookSecret"]))
                throw new InvalidOperationException("Payments:Provider = MockBank cần Payments:WebhookSecret để ký lệnh gửi sang ngân hàng giả lập.");
            var bankTimeout = TimeSpan.FromSeconds(Math.Clamp(config.GetValue("Payments:MockBank:TimeoutSeconds", 8), 1, 60));
            services.AddHttpClient(MockBankPaymentGateway.HttpClientName, client =>
            {
                client.BaseAddress = bankUrl;
                client.Timeout = bankTimeout;
            }).RemoveAllLoggers();
            services.AddSingleton<MockBankPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<MockBankPaymentGateway>());
            services.AddHostedService<MockBankAccountSyncJob>();
        }
        else if (paymentProvider.Equals(Features.Payments.PaymentOptions.FakeProvider, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        else throw new InvalidOperationException("Payments:Provider phải là Fake hoặc MockBank.");
        // Ký số và eKYC giả lập (chưa có tài khoản tích hợp của nhà cung cấp): Signing:Provider = TestCa | Fake, Ekyc:Provider = Fake | QrCccd
        var signingProvider = config[$"{SigningOptions.Section}:Provider"] ?? SigningOptions.TestCaProvider;
        if (signingProvider.Equals(SigningOptions.TestCaProvider, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IDigitalSigningService, TestCaSigningService>();
        else if (signingProvider.Equals(SigningOptions.FakeProvider, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IDigitalSigningService, FakeSigningService>();
        else throw new InvalidOperationException("Signing:Provider phải là TestCa hoặc Fake.");
        var ekycProvider = config[$"{EkycOptions.Section}:Provider"] ?? EkycOptions.FakeProvider;
        if (ekycProvider.Equals(EkycOptions.QrCccdProvider, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IEkycProvider, QrCccdEkycProvider>();
        else if (ekycProvider.Equals(EkycOptions.FakeProvider, StringComparison.OrdinalIgnoreCase))
            services.AddSingleton<IEkycProvider, FakeEkycProvider>();
        else throw new InvalidOperationException("Ekyc:Provider phải là Fake hoặc QrCccd.");
        services.AddSingleton<IBankNameMatcher, FakeBankNameMatcher>();
        services.Configure<CrabDetectionOptions>(config.GetSection(CrabDetectionOptions.Section));
        services.AddSingleton<ICrabDetector>(sp =>
        {
            var opts = sp.GetRequiredService<IOptions<CrabDetectionOptions>>().Value;
            if (!opts.Enabled) return new NoopCrabDetector();

            var env = sp.GetRequiredService<IHostEnvironment>();
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var specs = opts.Models.Count > 0
                ? opts.Models
                : !string.IsNullOrWhiteSpace(opts.ModelPath)
                    ? [new CrabDetectionModelOptions { ModelPath = opts.ModelPath, ModelVersion = opts.ModelVersion, ConfidenceThreshold = opts.ConfidenceThreshold }]
                    : [];

            var loaded = new List<(OnnxCrabDetector Detector, float Weight)>();
            foreach (var spec in specs)
            {
                var path = spec.ModelPath?.Trim();
                if (string.IsNullOrEmpty(path)) continue;

                var resolved = Path.IsPathRooted(path) ? path : Path.Combine(env.ContentRootPath, path);
                if (!File.Exists(resolved))
                {
                    var fallback = Path.Combine(AppContext.BaseDirectory, path);
                    if (File.Exists(fallback)) resolved = fallback;
                }
                if (!File.Exists(resolved))
                {
                    loggerFactory.CreateLogger("CrabShare.Detection")
                        .LogWarning("Detection model '{ModelPath}' was not found; skipping.", path);
                    continue;
                }

                var modelVersion = string.IsNullOrWhiteSpace(spec.ModelVersion)
                    ? (specs.Count == 1 ? opts.ModelVersion : Path.GetFileNameWithoutExtension(resolved))
                    : spec.ModelVersion;
                var threshold = spec.ConfidenceThreshold ?? opts.ConfidenceThreshold;
                var detector = new OnnxCrabDetector(resolved, threshold, modelVersion, loggerFactory.CreateLogger<OnnxCrabDetector>());
                loaded.Add((detector, spec.Weight > 0f ? spec.Weight : 1.0f));
            }

            if (loaded.Count == 0) return new NoopCrabDetector();
            if (loaded.Count == 1) return loaded[0].Detector;

            var version = string.IsNullOrWhiteSpace(opts.ModelVersion)
                ? string.Join("+", loaded.Select(m => m.Detector.ModelVersion))
                : opts.ModelVersion.Trim();
            if (version.Length > 50) version = version[..50];

            return new EnsembleCrabDetector(loaded, opts.CombineStrategy, opts.ConfidenceThreshold, version,
                loggerFactory.CreateLogger<EnsembleCrabDetector>());
        });
        services.Configure<EmailOptions>(config.GetSection(EmailOptions.Section));
        services.AddSingleton<SmtpEmailSender>();
        services.AddSingleton<EmailQueue>(); // gửi nền: người dùng không phải chờ SMTP
        services.AddSingleton<IEmailSender>(sp => sp.GetRequiredService<EmailQueue>());
        services.AddHostedService(sp => sp.GetRequiredService<EmailQueue>());

        return services;
    }
}
