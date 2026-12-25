using System.Globalization;
using System.Text.Json.Serialization;
using CrabShare.Api.Common;
using CrabShare.Api.Common.Auth;
using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure;
using CrabShare.Api.Infrastructure.Persistence;
using CrabShare.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Localization;
using Scalar.AspNetCore;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;

var builder = WebApplication.CreateBuilder(args);

// Explicit local preview using the same fictitious suppliers as the development seeder.
if (builder.Environment.IsDevelopment() && builder.Configuration.GetValue<bool>("Seed:PublishDemoFarms")
    && !builder.Configuration.GetSection("PublicFarmProfiles:Profiles").Exists())
{
    builder.Configuration.AddInMemoryCollection(DemoFarmsSeeder.PublicProfileSettings());
    var profiles = builder.Configuration.GetSection("PublicFarmProfiles:Profiles");
    profiles["0:PublicName"] = "Trại cua hộp Long Bình";
    profiles["0:Commune"] = "Long Bình";
    profiles["0:Province"] = "Thành phố Hồ Chí Minh";
    profiles["0:OwnerPhotoUrl"] = "";
    profiles["0:ConfirmedAddress"] = "Điểm xuất mẫu gần đường Nguyễn Xiển, Phường Long Bình, Thành phố Hồ Chí Minh";
    for (var i = 0; i <= DemoFarmsSeeder.Farms.Count; i++)
    {
        profiles[$"{i}:PublishRegisteredLocation"] = "true";
        if (i > 0) profiles[$"{i}:ConfirmedAddress"] = DemoFarmsSeeder.Farms[i - 1].Address;
    }
}

// 1. Hạ tầng: CSDL, lưu file, các dịch vụ bên ngoài (thanh toán, ký số, eKYC, nhận diện cua)
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddAppSecurity(builder.Configuration, builder.Environment);

// 2. Đăng nhập JWT và phân quyền theo vai trò
builder.Services.AddAppAuth(builder.Configuration);

// 3. Controller (Features/<Module>/<Module>Controller.cs) — tự tìm, không cần đăng ký.
//    Enum nhận và trả dạng chữ ("Investor"); DTO sai DataAnnotations → [ApiController] tự trả 400 với câu báo tiếng Việt (Common/Errors/ValidationMessages).
builder.Services.AddControllers()
    .AddVietnameseValidation()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter())); // để /scalar cũng hiện enum dạng chữ

// 4. Service của từng tính năng — tính năng mới thì đăng ký trong Common/FeatureRegistry.cs
builder.Services.AddFeatureServices();

// 5. Lỗi trả về theo chuẩn ProblemDetails; lỗi nào cũng có code và câu báo tiếng Việt (Common/Errors/ProblemDefaults)
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = ProblemDefaults.Fill);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// 6. Tài liệu API (OpenAPI) — xem tại /swagger
builder.Services.AddOpenApi(o => o.AddDocumentTransformer<BearerSecuritySchemeTransformer>());

// 7. Cho phép web (Vite khi dev, Vercel khi deploy) và app Flutter chạy trên trình duyệt gọi API.
//    Cors:Origins là địa chỉ cố định; Cors:OriginPatterns là mẫu có dấu * cho các bản Preview của Vercel.
var allowOrigin = CorsOrigins.Matcher(
    builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [],
    builder.Configuration.GetSection("Cors:OriginPatterns").Get<string[]>() ?? []);
builder.Services.AddCors(o => o.AddPolicy("frontends", p => p
    .SetIsOriginAllowed(allowOrigin)
    .AllowAnyHeader()
    .AllowAnyMethod()));

var app = builder.Build();

app.UseExceptionHandler();
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture),
    SupportedCultures = [CultureInfo.InvariantCulture],
    SupportedUICultures = [CultureInfo.InvariantCulture],
});
app.UseAppSecurity();
app.UseStatusCodePages();
app.UseCors("frontends");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("../openapi/v1.json", "CrabShare API v1"));

if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference(o => o.WithTitle("CrabShare API"));
    if (builder.Configuration.GetValue<bool>("Security:UpgradeLegacyPayouts") || builder.Configuration.GetValue<bool>("Seed:Enabled"))
        await new PayoutProtectionUpgrade(app.Services.GetRequiredService<IServiceScopeFactory>()).StartAsync(CancellationToken.None);
    await DevDataSeeder.SeedAsync(app.Services);
}

// Bổ sung dữ liệu demo lên một môi trường đã có tài khoản (thao tác của người quản hạ tầng, xem docs/deploy.md):
// đặt Seed__DemoTopUp=true, khởi động lại, đợi tới khi có Lô rồi gỡ cấu hình. Chạy nền để không chặn lúc khởi động;
// seeder tự ghi log khi xong hoặc khi lỗi và không để lại dữ liệu dở dang.
if (builder.Configuration.GetValue<bool>("Seed:DemoTopUp"))
    _ = Task.Run(() => DevDataSeeder.SeedAsync(app.Services, topUp: true));

// Thêm các trại mẫu ở Cà Mau và miền Bắc (mỗi trại một lô đang nuôi) lên một môi trường đã có dữ liệu demo: đặt Seed__DemoFarms=true,
// khởi động lại, đợi log báo xong rồi gỡ cấu hình. Trại đã có thì bỏ qua nên chạy lại không thêm gì (docs/deploy.md).
if (builder.Configuration.GetValue<bool>("Seed:DemoFarms"))
    _ = Task.Run(() => DemoFarmsSeeder.SeedAsync(app.Services));

// Thêm tài khoản mẫu cho từng vai trò (admin2, staff2, investor7, customer2...) để nhiều người tập demo cùng lúc: đặt Seed__DemoAccounts=true,
// khởi động lại, đợi log báo xong rồi gỡ cấu hình. Email đã có thì bỏ qua nên chạy lại không thêm gì (docs/deploy.md).
if (builder.Configuration.GetValue<bool>("Seed:DemoAccounts"))
    _ = Task.Run(() => DemoAccountsSeeder.SeedAsync(app.Services));

// Bộ demo sạch cho buổi bảo vệ: investor12 và operator12 (trại Cần Giờ, một Lô đang gọi vốn CS-2612-CG01): đặt Seed__Demo12=true,
// khởi động lại, đợi log "Seed:Demo12 xong" rồi gỡ cấu hình. Đã có thì bỏ qua nên chạy lại không thêm gì.
if (builder.Configuration.GetValue<bool>("Seed:Demo12"))
    _ = Task.Run(() => Demo12Seeder.SeedAsync(app.Services));

app.MapControllers();

app.Run();

// Cho phép project test dùng WebApplicationFactory<Program>
public partial class Program;
