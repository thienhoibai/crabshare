using System.Text.RegularExpressions;

namespace CrabShare.Api.Common.Errors;

/// <summary>
/// Bổ sung code và câu báo tiếng Việt cho những lỗi không đi qua AppException: 401, 403 của phân quyền, 404 sai đường dẫn,
/// 405, 413, 415… Lỗi đã có code và detail thì giữ nguyên.
/// </summary>
public static partial class ProblemDefaults
{
    public static (string Code, string Detail) For(int status) => status switch
    {
        400 => ("request.invalid", "Yêu cầu chưa hợp lệ. Kiểm tra lại thông tin rồi thử lại."),
        401 => ("auth.required", "Bạn cần đăng nhập để tiếp tục."),
        403 => ("auth.forbidden", "Bạn không có quyền thực hiện việc này."),
        404 => ("request.not_found", "Không tìm thấy nội dung này. Có thể đã bị xoá hoặc đường dẫn đã đổi."),
        405 => ("request.method_not_allowed", "Thao tác này không được hỗ trợ."),
        408 => ("request.timeout", "Gửi dữ liệu quá lâu. Kiểm tra mạng rồi thử lại."),
        409 => ("request.conflict", "Dữ liệu vừa thay đổi. Tải lại trang rồi thử lại."),
        413 => ("request.too_large", ValidationMessages.FileTooLarge),
        415 => ("request.unsupported_type", "Định dạng dữ liệu gửi lên không được hỗ trợ."),
        429 => ("request.rate_limited", "Bạn thao tác quá nhanh. Đợi một lát rồi thử lại."),
        503 => ("server_unavailable", "Hệ thống đang bận. Thử lại sau ít phút."),
        >= 500 => ("server_error", "Hệ thống gặp lỗi. Thử lại sau ít phút."),
        _ => ("request.failed", "Chưa thực hiện được yêu cầu này. Thử lại sau."),
    };

    public static void Fill(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        var (code, detail) = For(problem.Status ?? context.HttpContext.Response.StatusCode);
        if (string.IsNullOrWhiteSpace(problem.Detail)) problem.Detail = detail;
        if (!problem.Extensions.ContainsKey("code"))
            problem.Extensions["code"] = problem.Title is { } title && CodeShape().IsMatch(title) ? title : code;
    }

    // Lỗi trả thẳng bằng Results.Problem đặt mã ở title: "auth.rate_limited".
    [GeneratedRegex(@"^[a-z0-9_]+(\.[a-z0-9_]+)+$")]
    private static partial Regex CodeShape();
}
