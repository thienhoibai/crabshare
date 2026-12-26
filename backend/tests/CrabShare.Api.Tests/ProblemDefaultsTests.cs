using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CrabShare.Api.Common.Errors;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CrabShare.Api.Tests;

/// <summary>Lỗi do hệ thống tự trả (không qua AppException) cũng phải có code và câu báo tiếng Việt.</summary>
public class ProblemDefaultsTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    // CSDL trỏ vào một cổng không có ai nghe, để thử lúc mất kết nối.
    private HttpClient Client() => factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false")
        .UseSetting("ConnectionStrings:Default", "Server=127.0.0.1,1;Database=none;User Id=x;Password=x;TrustServerCertificate=True;Connect Timeout=1;ConnectRetryCount=0")).CreateClient();

    private static async Task Expect(HttpResponseMessage response, HttpStatusCode status, string code, string detail)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.Equal(detail, body.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Missing_login_unknown_path_and_wrong_method_are_explained()
    {
        using var client = Client();

        await Expect(await client.GetAsync("/api/me/party"), HttpStatusCode.Unauthorized, "auth.required", "Bạn cần đăng nhập để tiếp tục.");
        await Expect(await client.GetAsync("/api/khong-co"), HttpStatusCode.NotFound, "request.not_found",
            "Không tìm thấy nội dung này. Có thể đã bị xoá hoặc đường dẫn đã đổi.");
        await Expect(await client.DeleteAsync("/api/auth/login"), HttpStatusCode.MethodNotAllowed, "request.method_not_allowed", "Thao tác này không được hỗ trợ.");
        await Expect(await client.PostAsync("/api/auth/login", new StringContent("x", Encoding.UTF8, "text/plain")),
            HttpStatusCode.UnsupportedMediaType, "request.unsupported_type", "Định dạng dữ liệu gửi lên không được hỗ trợ.");
    }

    [Fact]
    public async Task A_lost_database_is_reported_as_busy()
    {
        var response = await Client().PostAsJsonAsync("/api/auth/login", new { email = "a@b.vn", password = "12345678" });

        await Expect(response, HttpStatusCode.ServiceUnavailable, "db.unavailable", "Hệ thống đang bận. Thử lại sau ít phút.");
        Assert.NotNull(response.Headers.RetryAfter);
    }

    [Theory]
    [InlineData("The INSERT statement conflicted with the CHECK constraint \"ck_batch_capital_range\". The conflict occurred in database \"CrabShare\", table \"dbo.batch\".",
        "Dữ liệu chưa hợp lệ. Kiểm tra lại thông tin vừa nhập.")]
    [InlineData("The DELETE statement conflicted with the REFERENCE constraint \"fk_box_batch\". The conflict occurred in database \"CrabShare\", table \"dbo.box\".",
        "Dữ liệu này đang được dùng ở nơi khác nên chưa xoá được.")]
    [InlineData("The INSERT statement conflicted with the FOREIGN KEY constraint \"fk_box_batch\". The conflict occurred in database \"CrabShare\", table \"dbo.batch\".",
        "Thông tin liên quan không còn tồn tại. Tải lại trang rồi thử lại.")]
    public void A_broken_constraint_never_shows_its_name(string sqlMessage, string expected)
        => Assert.Equal(expected, GlobalExceptionHandler.ConstraintMessage(sqlMessage));

    [Theory]
    [InlineData(1205, 13, true)]
    [InlineData(-2, 11, true)]
    [InlineData(10061, 20, true)]
    [InlineData(208, 16, false)]
    public void Deadlocks_timeouts_and_lost_connections_are_temporary(int number, byte severity, bool expected)
        => Assert.Equal(expected, GlobalExceptionHandler.IsUnavailable(number, severity));
}
