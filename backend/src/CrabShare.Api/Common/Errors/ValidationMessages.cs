using System.Collections;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;

namespace CrabShare.Api.Common.Errors;

/// <summary>
/// Câu báo tiếng Việt cho validate tự động. DTO chỉ cần ghi <c>[Required, StringLength(300)]</c>; muốn câu riêng thì đặt
/// <c>ErrorMessage</c>, câu đó được giữ nguyên. Mỗi ô trả về một câu trong <c>errors</c>, kèm <c>code = "validation.invalid"</c>.
/// </summary>
public static class ValidationMessages
{
    public const string Code = "validation.invalid";
    public const string Summary = "Kiểm tra lại thông tin vừa nhập.";
    public const string Unreadable = "Dữ liệu gửi lên không đọc được. Tải lại trang rồi thử lại.";
    public const string FileTooLarge = "Tệp gửi lên vượt quá dung lượng cho phép. Chọn tệp nhỏ hơn rồi thử lại.";
    public const string UploadBroken = "Tệp gửi lên bị gián đoạn. Kiểm tra mạng rồi thử lại.";

    private static readonly NumberFormatInfo VnNumber = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public static IMvcBuilder AddVietnameseValidation(this IMvcBuilder mvc)
    {
        mvc.AddMvcOptions(o =>
        {
            o.ModelMetadataDetailsProviders.Add(new Metadata());
            var text = o.ModelBindingMessageProvider;
            text.SetAttemptedValueIsInvalidAccessor((_, name) => $"{name} không đúng định dạng.");
            text.SetUnknownValueIsInvalidAccessor(name => $"{name} không đúng định dạng.");
            text.SetValueIsInvalidAccessor(_ => "Thông tin này không đúng định dạng.");
            text.SetValueMustNotBeNullAccessor(_ => "Thông tin này không được để trống.");
            text.SetValueMustBeANumberAccessor(name => $"{name} phải là số.");
            text.SetMissingBindRequiredValueAccessor(name => $"{FieldLabels.Of(name)} không được để trống.");
            text.SetMissingKeyOrValueAccessor(() => "Thông tin này không được để trống.");
            text.SetMissingRequestBodyRequiredValueAccessor(() => Unreadable);
            text.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => "Thông tin này không đúng định dạng.");
            text.SetNonPropertyUnknownValueIsInvalidAccessor(() => "Thông tin này không đúng định dạng.");
            text.SetNonPropertyValueMustBeANumberAccessor(() => "Thông tin này phải là số.");
        });
        return mvc.ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = Respond);
    }

    /// <summary>Kiểm tra một request dựng trong service theo đúng các quy tắc và câu báo của API.</summary>
    public static IReadOnlyList<string> Check(object request)
    {
        var problems = new List<string>();
        foreach (var property in request.GetType().GetProperties().Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
        {
            var context = new ValidationContext(request) { MemberName = property.Name, DisplayName = FieldLabels.Of(property.Name) };
            var broken = property.GetCustomAttributes<ValidationAttribute>().OrderByDescending(rule => rule is RequiredAttribute)
                .Select(rule => Localize(rule, property.PropertyType).GetValidationResult(property.GetValue(request), context))
                .FirstOrDefault(result => result != ValidationResult.Success);
            if (broken?.ErrorMessage is { } text) problems.Add(text);
        }
        if (problems.Count == 0 && request is IValidatableObject self)
            problems.AddRange(self.Validate(new ValidationContext(request)).Select(r => r.ErrorMessage).OfType<string>());
        return problems;
    }

    /// <summary>Đặt câu tiếng Việt cho một quy tắc còn dùng câu mặc định của .NET.</summary>
    public static ValidationAttribute Localize(ValidationAttribute rule, Type valueType)
    {
        if (HasDefaultText(rule) && For(rule, valueType) is { } text) rule.ErrorMessage = text;
        return rule;
    }

    // Các quy tắc này trả sẵn câu tiếng Anh trong ErrorMessage dù DTO không đặt gì.
    private static readonly HashSet<string?> DotnetTexts =
    [
        new EmailAddressAttribute().ErrorMessage, new PhoneAttribute().ErrorMessage, new UrlAttribute().ErrorMessage,
        new AllowedValuesAttribute().ErrorMessage, new DeniedValuesAttribute().ErrorMessage, new Base64StringAttribute().ErrorMessage,
    ];

    private static bool HasDefaultText(ValidationAttribute rule)
        => rule.ErrorMessageResourceName is null && (rule.ErrorMessage is null || DotnetTexts.Contains(rule.ErrorMessage));

    /// <summary>Câu báo theo loại quy tắc; {0} là tên ô. Trả null với quy tắc tự viết câu báo của mình.</summary>
    private static string? For(ValidationAttribute rule, Type valueType)
    {
        var isList = valueType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(valueType);
        var unit = isList ? "mục" : "ký tự";
        return rule switch
        {
            RequiredAttribute => typeof(IFormFile).IsAssignableFrom(valueType) ? "{0} chưa được chọn." : "{0} không được để trống.",
            StringLengthAttribute { MinimumLength: > 0 } s when s.MinimumLength == s.MaximumLength => $"{{0}} cần đúng {Number(s.MaximumLength)} ký tự.",
            StringLengthAttribute { MinimumLength: > 0 } s => $"{{0}} cần từ {Number(s.MinimumLength)} đến {Number(s.MaximumLength)} ký tự.",
            StringLengthAttribute s => $"{{0}} tối đa {Number(s.MaximumLength)} ký tự.",
            MaxLengthAttribute m => $"{{0}} tối đa {Number(m.Length)} {unit}.",
            MinLengthAttribute m => $"{{0}} cần ít nhất {Number(m.Length)} {unit}.",
            LengthAttribute l => $"{{0}} cần từ {Number(l.MinimumLength)} đến {Number(l.MaximumLength)} {unit}.",
            RangeAttribute r => Range(r),
            EmailAddressAttribute or PhoneAttribute or UrlAttribute => "{0} không đúng định dạng.",
            RegularExpressionAttribute or AllowedValuesAttribute or DeniedValuesAttribute or CompareAttribute or DataTypeAttribute or Base64StringAttribute
                => "{0} không hợp lệ.",
            _ => null,
        };
    }

    private static string Range(RangeAttribute rule)
    {
        if (Limit(rule.Minimum) is not { } min || Limit(rule.Maximum) is not { } max) return "{0} không hợp lệ.";
        // Giới hạn trên bằng giá trị lớn nhất của kiểu số nghĩa là không có giới hạn trên.
        if (max is int.MaxValue or >= long.MaxValue) return min == 0 ? "{0} không được âm." : $"{{0}} phải từ {Number(min)} trở lên.";
        return $"{{0}} phải từ {Number(min)} đến {Number(max)}.";
    }

    private static decimal? Limit(object value)
    {
        try { return Convert.ToDecimal(value, CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { return null; }
    }

    private static string Number(decimal value) => value.ToString("#,0.######", VnNumber);

    private static BadRequestObjectResult Respond(ActionContext context)
    {
        var body = context.ActionDescriptor.Parameters.Where(p => p.BindingInfo?.BindingSource == BindingSource.Body)
            .Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (key, entry) in context.ModelState)
        {
            if (entry.Errors.Count == 0) continue;
            var text = entry.Errors[0].ErrorMessage;
            if (key.Length == 0 && text.Contains("request form", StringComparison.OrdinalIgnoreCase))
            {
                // Không đọc được form thì mọi ô đều "thiếu"; chỉ báo nguyên nhân thật.
                errors = new() { [""] = [IsTooLarge(text) ? FileTooLarge : UploadBroken] };
                break;
            }
            // Body không đọc được thì tham số của action cũng bị báo thiếu ("req"), người dùng không có ô nào tên như vậy.
            if (body.Contains(key)) continue;
            // Khoá "$.password" là vị trí lỗi trong JSON; câu gốc nêu kiểu .NET và số dòng nên không chép lại.
            if (!key.StartsWith('$')) errors.TryAdd(key, [text]);
            else if (key.TrimStart('$', '.') is { Length: > 0 } path) errors.TryAdd(path, [$"{FieldLabels.Of(path)} không đúng định dạng."]);
            else errors.TryAdd("", [Unreadable]);
        }
        if (errors.Count == 0) errors[""] = [Unreadable];

        var problem = context.HttpContext.RequestServices.GetRequiredService<ProblemDetailsFactory>()
            .CreateValidationProblemDetails(context.HttpContext, context.ModelState, StatusCodes.Status400BadRequest, title: Code, detail: Summary);
        problem.Errors = errors;
        problem.Extensions["code"] = Code;
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }

    private static bool IsTooLarge(string text)
        => text.Contains("too large", StringComparison.OrdinalIgnoreCase) || text.Contains("limit", StringComparison.OrdinalIgnoreCase);

    /// <summary>Gắn câu báo và tên ô tiếng Việt vào mọi thuộc tính của request.</summary>
    private sealed class Metadata : IValidationMetadataProvider, IDisplayMetadataProvider
    {
        public void CreateValidationMetadata(ValidationMetadataProviderContext context)
        {
            foreach (var rule in context.ValidationMetadata.ValidatorMetadata.OfType<ValidationAttribute>())
                Localize(rule, context.Key.ModelType);
        }

        public void CreateDisplayMetadata(DisplayMetadataProviderContext context)
        {
            if (context.Key.MetadataKind != ModelMetadataKind.Type)
                context.DisplayMetadata.DisplayName ??= () => FieldLabels.Of(context.Key.Name);
        }
    }
}
