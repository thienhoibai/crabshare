using System.Runtime.CompilerServices;

namespace CrabShare.Api.Tests;

internal static class TestBackgroundJobs
{
    // Các API test không được chạy lịch nền trên CSDL dev. Job được gọi trực tiếp trên LocalDB test riêng.
    [ModuleInitializer]
    internal static void DisableAutomaticJobs()
    {
        Environment.SetEnvironmentVariable("Alerts__Jobs__Enabled", "false");
        Environment.SetEnvironmentVariable("Evidence__CaptureRequests__Enabled", "false");
        Environment.SetEnvironmentVariable("Email__Enabled", "false");
    }

    // NH-07: job trả tồn chạy mỗi phút; test gọi ReservationExpiryService trực tiếp nên tắt lịch nền.
    [ModuleInitializer]
    internal static void DisableReservationExpiryJob() => Environment.SetEnvironmentVariable("Orders__ExpiryJob__Enabled", "false");

    // NH-10: job hoàn tất đơn chạy mỗi phút; test gọi OrderCompletionService trực tiếp nên tắt lịch nền.
    [ModuleInitializer]
    internal static void DisableOrderCompletionJob() => Environment.SetEnvironmentVariable("Orders__CompletionJob__Enabled", "false");

    // TH-07: job chốt vốn chạy mỗi phút; test gọi FundingCloseService trực tiếp nên tắt lịch nền.
    [ModuleInitializer]
    internal static void DisableFundingCloseJob() => Environment.SetEnvironmentVariable("Funding__CloseJob__Enabled", "false");

    // BR v1.5: các job mới; test gọi service trực tiếp.
    [ModuleInitializer]
    internal static void DisableBr15Jobs()
    {
        Environment.SetEnvironmentVariable("Sales__HoldExpiryJob__Enabled", "false");
        Environment.SetEnvironmentVariable("Devices__OfflineJob__Enabled", "false");
        Environment.SetEnvironmentVariable("Grading__AssignmentJob__Enabled", "false");
        Environment.SetEnvironmentVariable("Delivery__Jobs__Enabled", "false");
        Environment.SetEnvironmentVariable("Settlement__Jobs__Enabled", "false");
        Environment.SetEnvironmentVariable("Sourcing__QcResponseTimeoutJob__Enabled", "false");
    }
}
