namespace CrabShare.Api.Common.Auth;

/// <summary>
/// Tên vai trò — trùng với giá trị CHECK của cột app_user_role.role_code.
/// </summary>
public static class Roles
{
    public const string Investor = "Investor";
    public const string Customer = "Customer";
    public const string OperatorMember = "OperatorMember";
    public const string PlatformAdmin = "PlatformAdmin";

    /// <summary>Nhân viên kiểm phẩm thuộc pool của nền tảng, do Admin bật quyền (BR-017).</summary>
    public const string QcInspector = "QcInspector";

    public static readonly string[] All = [Investor, Customer, OperatorMember, PlatformAdmin, QcInspector];
}

/// <summary>Tên policy dùng trên controller hoặc action: [Authorize(Policy = Policies.Admin)]</summary>
public static class Policies
{
    public const string Admin = "Admin";
    public const string Operator = "Operator";
    public const string Investor = "Investor";
    public const string Customer = "Customer";
    public const string Qc = "Qc";
}
