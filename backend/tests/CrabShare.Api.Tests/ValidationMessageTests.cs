using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CrabShare.Api.Common.Errors;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CrabShare.Api.Tests;

/// <summary>Validate tự động phải báo bằng tiếng Việt, đúng ô, và không lộ câu của .NET. Không cần CSDL.</summary>
public partial class ValidationMessageTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    private HttpClient Client() => factory.WithWebHostBuilder(b => b.UseSetting("Seed:Enabled", "false")).CreateClient();

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation.invalid", body.GetProperty("code").GetString());
        Assert.Equal("Kiểm tra lại thông tin vừa nhập.", body.GetProperty("detail").GetString());
        return body;
    }

    private static string[] Errors(JsonElement body, string key)
        => body.GetProperty("errors").GetProperty(key).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");

    [Fact]
    public async Task Missing_fields_get_one_vietnamese_sentence_each()
    {
        var body = await Body(await Client().PostAsync("/api/auth/register", Json("{}")));

        Assert.Equal(["Email không được để trống."], Errors(body, "Email"));
        Assert.Equal(["Mật khẩu không được để trống."], Errors(body, "Password"));
        Assert.Equal(["Họ và tên không được để trống."], Errors(body, "FullName"));
        Assert.Equal(["Số điện thoại không được để trống."], Errors(body, "Phone"));
    }

    [Fact]
    public async Task Wrong_values_say_what_is_expected()
    {
        var body = await Body(await Client().PostAsync("/api/auth/register",
            Json("""{"email":"abc","password":"123","fullName":"A","phone":"0767201075"}""")));

        Assert.Equal(["Email không đúng định dạng."], Errors(body, "Email"));
        Assert.Equal(["Mật khẩu cần ít nhất 8 ký tự."], Errors(body, "Password"));
    }

    [Fact]
    public async Task A_wrong_json_type_names_the_field_and_hides_dotnet_details()
    {
        var response = await Client().PostAsync("/api/auth/register", Json("""{"email":"a@b.vn","password":123,"fullName":"A","phone":"0767201075"}"""));
        var text = await response.Content.ReadAsStringAsync();
        var body = await Body(response);

        Assert.Equal(["Mật khẩu không đúng định dạng."], Errors(body, "password"));
        Assert.Single(body.GetProperty("errors").EnumerateObject());
        Assert.DoesNotContain("System.", text);
        Assert.DoesNotContain("LineNumber", text);
    }

    [Theory]
    [InlineData("{bad")]
    [InlineData("")]
    public async Task An_unreadable_body_gives_one_general_sentence(string sent)
    {
        var body = await Body(await Client().PostAsync("/api/auth/login", Json(sent)));

        Assert.Equal(["Dữ liệu gửi lên không đọc được. Tải lại trang rồi thử lại."], Errors(body, ""));
        Assert.Single(body.GetProperty("errors").EnumerateObject());
    }

    /// <summary>Mọi request trong Features: không câu nào còn là câu mặc định tiếng Anh của .NET.</summary>
    [Fact]
    public void Every_request_rule_speaks_vietnamese()
    {
        var english = (
            from type in typeof(Program).Assembly.GetTypes()
            where type.Namespace?.StartsWith("CrabShare.Api.Features", StringComparison.Ordinal) == true
                  || type.Namespace?.StartsWith("CrabShare.Api.Common", StringComparison.Ordinal) == true
            from property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            from rule in property.GetCustomAttributes<ValidationAttribute>()
            let text = ValidationMessages.Localize(rule, property.PropertyType).FormatErrorMessage(FieldLabels.Of(property.Name))
            where EnglishDefault().IsMatch(text) || text.Contains('{')
            select $"{type.Name}.{property.Name}: {text}").ToList();

        Assert.Empty(english);
    }

    [GeneratedRegex(@"\b(field|must|is required|is invalid|not valid|maximum|minimum|does not)\b", RegexOptions.IgnoreCase)]
    private static partial Regex EnglishDefault();

    private sealed class Sample
    {
        [Range(1, int.MaxValue)] public int Count { get; set; }
        [Range(typeof(decimal), "0.1", "1500")] public decimal WeightG { get; set; } = 1;
        [StringLength(300, MinimumLength = 5)] public string Reason { get; set; } = "Đủ dài";
        [StringLength(10, ErrorMessage = "Câu riêng của ô này.")] public string? Note { get; set; }
    }

    [Theory]
    [InlineData(0, 1, "Đủ dài", null, "Thông tin này phải từ 1 trở lên.")]
    [InlineData(1, 2000, "Đủ dài", null, "Khối lượng phải từ 0,1 đến 1.500.")]
    [InlineData(1, 1, "abc", null, "Lý do cần từ 5 đến 300 ký tự.")]
    [InlineData(1, 1, "Đủ dài", "một câu dài hơn mười", "Câu riêng của ô này.")]
    public void A_request_built_in_a_service_uses_the_same_sentences(int count, int weight, string reason, string? note, string expected)
        => Assert.Equal([expected], ValidationMessages.Check(new Sample { Count = count, WeightG = weight, Reason = reason, Note = note }));

    [Fact]
    public void A_valid_request_has_no_problems()
        => Assert.Empty(ValidationMessages.Check(new Sample { Count = 1 }));
}
