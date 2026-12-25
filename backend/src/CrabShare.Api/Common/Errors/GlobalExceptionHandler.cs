using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Common.Errors;

/// <summary>
/// Đổi mọi exception thành ProblemDetails (RFC 9457) để web và mobile đọc lỗi cùng một kiểu:
/// { status, title, detail, code }.
/// Lỗi ràng buộc của SQL Server (UNIQUE, CHECK, FK, THROW trong trigger) cũng được đổi thành 409/422,
/// vì nhiều quy tắc nghiệp vụ đã được khoá ngay trong CSDL. Lời báo cho người dùng không bao giờ chép nguyên
/// thông báo của SQL Server: thông báo đó lộ tên bảng, tên chỉ mục và cả giá trị bị trùng.
/// </summary>
public sealed partial class GlobalExceptionHandler(IProblemDetailsService problems, ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception ex, CancellationToken ct)
    {
        var (status, code, detail) = ex switch
        {
            AppException app => (app.StatusCode, app.Code, app.Message),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "db.concurrency", "Dữ liệu vừa được người khác thay đổi. Tải lại trang rồi thử lại."),
            BadHttpRequestException bad => Default(bad.StatusCode),
            _ when SqlCause(ex) is { } sql => MapSql(sql),
            _ => Default(StatusCodes.Status500InternalServerError),
        };

        if (status >= 500) logger.LogError(ex, "Unhandled exception");

        http.Response.StatusCode = status;
        if (status == 429) http.Response.Headers.RetryAfter = "900";
        if (status == 503) http.Response.Headers.RetryAfter = "30";
        var context = new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = ex,
            ProblemDetails =
            {
                Status = status,
                Title = code,
                Detail = detail,
                Extensions = { ["code"] = code },
            },
        };
        if (ex is AppException { Details: { } details }) context.ProblemDetails.Extensions["details"] = details;
        return await problems.TryWriteAsync(context);
    }

    private static (int, string, string) Default(int status)
    {
        var (code, detail) = ProblemDefaults.For(status);
        return (status, code, detail);
    }

    // EF bọc lỗi SQL trong DbUpdateException, và trong RetryLimitExceededException khi đã thử lại đủ số lần.
    private static SqlException? SqlCause(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
            if (ex is SqlException sql) return sql;
        return null;
    }

    private (int, string, string) MapSql(SqlException sql)
    {
        if (IsUnavailable(sql.Number, sql.Class))
            return (StatusCodes.Status503ServiceUnavailable, "db.unavailable", ProblemDefaults.For(StatusCodes.Status503ServiceUnavailable).Detail);
        switch (sql.Number)
        {
            case 2627 or 2601:
                // Chỉ ghi tên chỉ mục vào log; giá trị bị trùng (số điện thoại, số đăng ký…) không ghi lại.
                logger.LogWarning("Trùng dữ liệu ở ràng buộc duy nhất {Index}", UniqueIndexName(sql.Message) ?? "(không rõ)");
                return (StatusCodes.Status409Conflict, "db.unique", DuplicateMessage(sql.Message));
            case 547:
                logger.LogWarning("Vi phạm ràng buộc {Constraint}", ConstraintName(sql.Message) ?? "(không rõ)");
                return (StatusCodes.Status422UnprocessableEntity, "db.constraint", ConstraintMessage(sql.Message));
            case 2628 or 8152:
                return (StatusCodes.Status422UnprocessableEntity, "db.too_long", "Nội dung nhập vào quá dài. Rút ngắn rồi thử lại.");
            case >= 50000:
                return (StatusCodes.Status422UnprocessableEntity, "db.rule", sql.Message); // THROW 5000x trong trigger
            default:
                return (StatusCodes.Status500InternalServerError, "db.error", ProblemDefaults.For(StatusCodes.Status500InternalServerError).Detail);
        }
    }

    /// <summary>Lỗi tạm thời của SQL Server: khoá chéo, hết giờ chờ, hết tài nguyên, mất kết nối (mức từ 20 trở lên). Thử lại sau có thể được.</summary>
    public static bool IsUnavailable(int number, byte severity)
        => severity >= 20 || number is 1205 or -2 or 258 or 4060 or 40197 or 40501 or 40613 or 49918 or 49919 or 49920;

    /// <summary>Câu báo khi vi phạm CHECK hoặc khoá ngoại, không lộ tên ràng buộc.</summary>
    public static string ConstraintMessage(string sqlMessage)
        => sqlMessage.Contains("REFERENCE constraint", StringComparison.OrdinalIgnoreCase) ? "Dữ liệu này đang được dùng ở nơi khác nên chưa xoá được."
            : sqlMessage.Contains("FOREIGN KEY constraint", StringComparison.OrdinalIgnoreCase) ? "Thông tin liên quan không còn tồn tại. Tải lại trang rồi thử lại."
            : "Dữ liệu chưa hợp lệ. Kiểm tra lại thông tin vừa nhập.";

    /// <summary>Lời báo trùng dữ liệu cho những chỉ mục duy nhất mà người dùng có thể chạm tới; còn lại dùng câu chung.</summary>
    private static readonly Dictionary<string, string> DuplicateMessages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ux_app_user_phone"] = "Số điện thoại này đã được dùng cho một tài khoản khác.",
        ["ux_party_registration_no"] = "Mã số thuế hoặc số đăng ký này đã có trong hệ thống.",
        ["ux_party_site_code"] = "Mã địa điểm này đã được dùng.",
        ["ux_payout_account_digest"] = "Tài khoản ngân hàng này đã được khai cho một chủ tài khoản khác.",
        ["ux_payout_active_user"] = "Bạn đã có một tài khoản nhận tiền đang dùng.",
        ["ux_payout_active_operator"] = "Hộ nuôi đã có một tài khoản nhận tiền đang dùng.",
    };

    /// <summary>Đổi thông báo lỗi trùng khoá của SQL Server thành câu cho người dùng, không lộ tên bảng hay giá trị bị trùng.</summary>
    public static string DuplicateMessage(string sqlMessage)
        => UniqueIndexName(sqlMessage) is { } name && DuplicateMessages.TryGetValue(name, out var text)
            ? text
            : "Thông tin này đã có trong hệ thống. Hãy kiểm tra lại dữ liệu vừa nhập.";

    // "... with unique index 'ux_app_user_phone'." hoặc "Violation of UNIQUE KEY constraint 'ux_party_site_code'."
    private static string? UniqueIndexName(string message)
    {
        var match = UniqueName().Match(message);
        return match.Success ? match.Groups[1].Value : null;
    }

    // Lấy tên ràng buộc (ví dụ ck_batch_capital_range) trong thông báo lỗi của SQL Server
    private static string? ConstraintName(string message)
    {
        var start = message.IndexOf('"');
        var end = start >= 0 ? message.IndexOf('"', start + 1) : -1;
        return start >= 0 && end > start ? message[(start + 1)..end] : null;
    }

    [GeneratedRegex("(?:unique index|constraint) '([^']+)'", RegexOptions.IgnoreCase)]
    private static partial Regex UniqueName();
}
