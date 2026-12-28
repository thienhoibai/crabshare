using CrabShare.Api.Common.Errors;
using CrabShare.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CrabShare.Api.Common.Parameters;

/// <summary>Khoá tham số nền tảng (BR-217). Giá trị lưu trong bảng platform_parameter, mỗi lần đổi là một dòng mới có ngày hiệu lực.</summary>
public static class ParamKeys
{
    public const string PlatformFeeRatePct = "PlatformFeeRatePct";
    public const string MinContributionVnd = "MinContributionVnd";
    public const string ContributionHoldMinutes = "ContributionHoldMinutes";
    public const string OrderHoldMinutes = "OrderHoldMinutes";
    public const string WholesaleHoldMinutes = "WholesaleHoldMinutes";
    public const string WholesaleReceiveOpenHour = "WholesaleReceiveOpenHour";
    public const string WholesaleReceiveCloseHour = "WholesaleReceiveCloseHour";
    public const string WholesaleReceiveMinuteStep = "WholesaleReceiveMinuteStep";
    public const string DepositRatePct = "DepositRatePct";
    public const string MinOrderCrabs = "MinOrderCrabs";
    public const string MinPreorderRatioPct = "MinPreorderRatioPct";
    public const string MaxOfftakePct = "MaxOfftakePct";
    public const string ReturnWindowHours = "ReturnWindowHours";
    public const string BalancePaymentHours = "BalancePaymentHours";
    public const string ClaimResponseHours = "ClaimResponseHours";
    public const string AcceptanceConfirmHours = "AcceptanceConfirmHours";
    public const string SettlementFeedbackDays = "SettlementFeedbackDays";
    public const string EvidenceRiskThreshold = "EvidenceRiskThreshold";
    public const string CaptureRequestHours = "CaptureRequestHours";
    public const string DeviceOfflineMinutes = "DeviceOfflineMinutes";
    public const string MassMortalityPct = "MassMortalityPct";
    public const string MassMortalityWindowHours = "MassMortalityWindowHours";
    public const string AiConfidenceThreshold = "AiConfidenceThreshold";
    public const string CalibrationPeriodDays = "CalibrationPeriodDays";
    public const string RemoteIntakeMaxPerReceipt = "RemoteIntakeMaxPerReceipt";
    public const string RemoteIntakeMinOnSitePct = "RemoteIntakeMinOnSitePct";
    public const string RemoteIntakeMaxBatchPct = "RemoteIntakeMaxBatchPct";
    public const string RemoteIntakeSlaHours = "RemoteIntakeSlaHours";
    public const string ReceiptStuckAlertHours = "ReceiptStuckAlertHours";
    public const string FeedPctMinPerDay = "FeedPctMinPerDay";
    public const string FeedPctDefaultPerDay = "FeedPctDefaultPerDay";
    public const string FeedPctMaxPerDay = "FeedPctMaxPerDay";
    public const string FeedPctHardCapPerDay = "FeedPctHardCapPerDay";
    public const string FeedUnitPriceRefVnd = "FeedUnitPriceRefVnd";
    public const string FeedUnitPriceHardMaxVnd = "FeedUnitPriceHardMaxVnd";
    public const string UtilitiesRateDefaultVnd = "UtilitiesRateDefaultVnd";
    public const string UtilitiesRateHardMaxVnd = "UtilitiesRateHardMaxVnd";
    public const string CostDeviationYellowPct = "CostDeviationYellowPct";
    public const string CostDeviationRedPct = "CostDeviationRedPct";
    public const string SaleDays = "SaleDays";
    public const string InvestorSaleDays = "InvestorSaleDays";
    public const string SupplierPayableReminderDays = "SupplierPayableReminderDays";
    public const string SupplierReplacementWindowHours = "SupplierReplacementWindowHours";
    public const string SupplierCreditDays = "SupplierCreditDays";
    public const string HarvestEarlyToleranceDays = "HarvestEarlyToleranceDays";
    public const string HarvestOverdueEscalateDays = "HarvestOverdueEscalateDays";
    public const string QcScheduleResponseOver24hMinutes = "QcScheduleResponseOver24hMinutes";
    public const string QcScheduleResponse6To24hMinutes = "QcScheduleResponse6To24hMinutes";
    public const string QcScheduleResponse2To6hMinutes = "QcScheduleResponse2To6hMinutes";
    public const string QcScheduleAdminUrgentResponseMinutes = "QcScheduleAdminUrgentResponseMinutes";
    public const string ProcurementScheduleHours = "ProcurementScheduleHours";
    public const string ProcurementDeliveryDays = "ProcurementDeliveryDays";
    public const string ProcurementExtensionDays = "ProcurementExtensionDays";
    public const string ProcurementAdminRemindHours = "ProcurementAdminRemindHours";
    public const string ProcurementAdminReviewHours = "ProcurementAdminReviewHours";
    public const string ProcurementAdminFallbackHours = "ProcurementAdminFallbackHours";
    public const string ProcurementDryRunMode = "ProcurementDryRunMode";
    public const string ProcurementAutoReconcileEnabled = "ProcurementAutoReconcileEnabled";
    public const string QcScheduleAutoAssignMaxAttempts = "QcScheduleAutoAssignMaxAttempts";
    public const string QcScheduleBusinessStartHourVn = "QcScheduleBusinessStartHourVn";
    public const string QcScheduleBusinessEndHourVn = "QcScheduleBusinessEndHourVn";
    public const string QcOnSiteRegionFilterEnabled = "QcOnSiteRegionFilterEnabled";
    public const string HarvestCheckInRadiusM = "HarvestCheckInRadiusM";
    public const string HarvestCheckInEarlyMinutes = "HarvestCheckInEarlyMinutes";
    public const string HarvestLocationMaxAgeSeconds = "HarvestLocationMaxAgeSeconds";
    public const string HarvestLocationMaxAccuracyM = "HarvestLocationMaxAccuracyM";
    public const string MidCycleVisitAutoAssignEnabled = "MidCycleVisitAutoAssignEnabled";
    public const string DispatchWeightTolerancePct = "DispatchWeightTolerancePct";
    public const string TransportLossAlertPct = "TransportLossAlertPct";
    public const string LiquidationMinTurnoutPct = "LiquidationMinTurnoutPct";
    public const string Grade2DiscountMinPct = "Grade2DiscountMinPct";
    public const string Grade2DiscountMaxPct = "Grade2DiscountMaxPct";
    public const string Grade2DiscountDefaultPct = "Grade2DiscountDefaultPct";
    public const string LiquidationExtensionHours = "LiquidationExtensionHours";
    public const string SurvivalVotePct1 = "SurvivalVotePct1";
    public const string SurvivalVotePct2 = "SurvivalVotePct2";
    public const string SurvivalVotePct3 = "SurvivalVotePct3";
    public const string SurplusAdminReviewHours = "SurplusAdminReviewHours";
    public const string ShortageReplyHours = "ShortageReplyHours";
    public const string WholesaleMaxReceiveHours = "WholesaleMaxReceiveHours";
    public const string DispatchMaxEarlyHours = "DispatchMaxEarlyHours";
    public const string WholesaleMaxDeliveries = "WholesaleMaxDeliveries";
    public const string HandoverPaymentMinutes = "HandoverPaymentMinutes";
    public const string DeliveryLateGraceMinutes = "DeliveryLateGraceMinutes";
    public const string LateRescheduleExtraHours = "LateRescheduleExtraHours";
    public const string CrabReturnConfirmHours = "CrabReturnConfirmHours";
    public const string MaxInvestorsPerBatch = "MaxInvestorsPerBatch";
    public const string MaxInvestorPct = "MaxInvestorPct";
    public const string WholesaleLastPackCrabs = "WholesaleLastPackCrabs";
    public const string SurplusVoteHours = "SurplusVoteHours";
    public const string SurplusDiscountPct = "SurplusDiscountPct";
    public const string SurplusDiscountDays = "SurplusDiscountDays";
    public const string SurplusDiscountMinCrabs = "SurplusDiscountMinCrabs";
    public const string DistributionProposeHours = "DistributionProposeHours";
    public const string DistributionRescheduleHours = "DistributionRescheduleHours";
    public const string DistributionReceiveHours = "DistributionReceiveHours";

    public static readonly IReadOnlySet<string> IntegerOnlyKeys = new HashSet<string>(StringComparer.Ordinal)
    {
        SupplierReplacementWindowHours,
        SupplierCreditDays,
        RemoteIntakeSlaHours,
        SupplierPayableReminderDays,
        ReceiptStuckAlertHours,
        RemoteIntakeMaxPerReceipt,
        QcScheduleResponseOver24hMinutes,
        QcScheduleResponse6To24hMinutes,
        QcScheduleResponse2To6hMinutes,
        QcScheduleAdminUrgentResponseMinutes,
        ProcurementScheduleHours,
        ProcurementDeliveryDays,
        ProcurementExtensionDays,
        ProcurementAdminRemindHours,
        ProcurementAdminReviewHours,
        ProcurementAdminFallbackHours,
        ProcurementDryRunMode,
        ProcurementAutoReconcileEnabled,
        QcScheduleAutoAssignMaxAttempts,
        QcScheduleBusinessStartHourVn,
        QcScheduleBusinessEndHourVn,
        QcOnSiteRegionFilterEnabled,
        HarvestCheckInRadiusM,
        HarvestCheckInEarlyMinutes,
        HarvestLocationMaxAgeSeconds,
        HarvestLocationMaxAccuracyM,
        MidCycleVisitAutoAssignEnabled,
        FeedUnitPriceHardMaxVnd,
        WholesaleHoldMinutes,
        WholesaleReceiveOpenHour,
        WholesaleReceiveCloseHour,
        WholesaleReceiveMinuteStep,
        SaleDays,
        InvestorSaleDays,
        LiquidationExtensionHours,
        SurvivalVotePct1,
        SurvivalVotePct2,
        SurvivalVotePct3,
        SurplusAdminReviewHours,
        ShortageReplyHours,
        WholesaleMaxReceiveHours,
        DispatchMaxEarlyHours,
        WholesaleMaxDeliveries,
        HandoverPaymentMinutes,
        DeliveryLateGraceMinutes,
        LateRescheduleExtraHours,
        CrabReturnConfirmHours,
        MaxInvestorsPerBatch,
        WholesaleLastPackCrabs,
        SurplusVoteHours,
        SurplusDiscountPct,
        SurplusDiscountDays,
        SurplusDiscountMinCrabs,
        DistributionProposeHours,
        DistributionRescheduleHours,
        DistributionReceiveHours,
    };

    /// <summary>Khoảng % thức ăn gợi ý mỗi ngày: nuôi hộp RAS (2–5%) và sổ tay ao/lồng FAO, ĐH Cần Thơ (5–10%).</summary>
    public const decimal FeedPctSourceMin = 2m;
    public const decimal FeedPctSourceMax = 10m;

    /// <summary>Mỗi khoá kèm khoảng giá trị hợp lệ, để Admin không nhập nhầm đơn vị.</summary>
    public static readonly IReadOnlyDictionary<string, (decimal Min, decimal Max, string Label)> Known = new Dictionary<string, (decimal, decimal, string)>
    {
        [PlatformFeeRatePct] = (0, 20, "Tỷ lệ phí nền tảng (% doanh thu thực thu, lô P)"),
        [MinContributionVnd] = (1, 10_000_000_000, "Mức góp tối thiểu (đồng)"),
        [ContributionHoldMinutes] = (1, 1440, "Thời gian giữ chỗ góp vốn (phút)"),
        [OrderHoldMinutes] = (1, 1440, "Thời gian giữ đơn chờ cọc (phút)"),
        [WholesaleHoldMinutes] = (1, 1440, "Thời gian giữ cua chờ khách mua sỉ chuyển cọc (phút)"),
        [WholesaleReceiveOpenHour] = (0, 23, "Giờ bắt đầu nhận hàng của khách mua sỉ (giờ Việt Nam)"),
        [WholesaleReceiveCloseHour] = (1, 24, "Giờ kết thúc nhận hàng của khách mua sỉ (giờ Việt Nam)"),
        [WholesaleReceiveMinuteStep] = (1, 60, "Bước phút khi chọn giờ nhận hàng của khách mua sỉ"),
        [DepositRatePct] = (1, 100, "Tỷ lệ cọc (%)"),
        [MinOrderCrabs] = (1, 100_000, "Số con quy đổi tối thiểu mỗi đơn"),
        [MinPreorderRatioPct] = (0, 100, "Tỷ lệ đặt trước tối thiểu để mở Lô (%)"),
        [MaxOfftakePct] = (1, 50, "Tổng bao tiêu tối đa của Lô gọi vốn (% số con có vốn, áp cả cho từng khoảng cân, trần cứng 50%)"),
        [ReturnWindowHours] = (1, 720, "Hạn đổi trả (giờ)"),
        [BalancePaymentHours] = (1, 720, "Hạn trả phần còn lại (giờ)"),
        [ClaimResponseHours] = (1, 720, "Hạn người nuôi xử lý khiếu nại (giờ)"),
        [AcceptanceConfirmHours] = (1, 168, "Hạn trả lời số cân nhận hàng (khách hoặc trại), quá hạn tính là đồng ý (giờ)"),
        [SettlementFeedbackDays] = (1, 60, "Hạn phản hồi quyết toán (ngày)"),
        [EvidenceRiskThreshold] = (1, 100, "Ngưỡng điểm rủi ro bằng chứng"),
        [CaptureRequestHours] = (1, 72, "Hạn trả lời yêu cầu chụp (giờ)"),
        [DeviceOfflineMinutes] = (1, 10_080, "Thời gian mất kết nối của thiết bị (phút)"),
        [MassMortalityPct] = (1, 100, "Ngưỡng chết hàng loạt (% số hộp)"),
        [MassMortalityWindowHours] = (1, 168, "Khung giờ tính chết hàng loạt"),
        [AiConfidenceThreshold] = (0, 1, "Ngưỡng tin cậy của AI đo mai"),
        [CalibrationPeriodDays] = (1, 365, "Kỳ hiệu chuẩn thiết bị (ngày)"),
        [RemoteIntakeMaxPerReceipt] = (1, 500, "Số con tối đa mỗi phiếu kiểm đầu vào từ xa"),
        [RemoteIntakeMinOnSitePct] = (0, 100, "Tỷ lệ tối thiểu kiểm trực tiếp OnSite trước khi mở kiểm từ xa (%)"),
        [RemoteIntakeMaxBatchPct] = (0, 100, "Trần cộng dồn kiểm đầu vào từ xa của Lô (% số con cấp vốn)"),
        [RemoteIntakeSlaHours] = (1, 168, "Hạn QC duyệt phiếu kiểm đầu vào từ xa (giờ)"),
        [ReceiptStuckAlertHours] = (1, 168, "Thời gian cảnh báo phiếu kiểm đầu vào bị treo (giờ)"),
        [FeedPctMinPerDay] = (0.5m, 10m, "Tỷ lệ thức ăn tối thiểu chuẩn (% khối lượng đàn/ngày)"),
        [FeedPctDefaultPerDay] = (FeedPctSourceMin, FeedPctSourceMax, "Mức thức ăn máy dùng để tự tính số kg (% khối lượng đàn/ngày)"),
        [FeedPctMaxPerDay] = (2m, 15m, "Tỷ lệ thức ăn tối đa chuẩn (% khối lượng đàn/ngày)"),
        [FeedPctHardCapPerDay] = (5m, 20m, "Trần sinh học chặn cứng thức ăn (% khối lượng đàn/ngày)"),
        [FeedUnitPriceRefVnd] = (5_000m, 200_000m, "Giá thức ăn dùng để so sánh Lô cũ nhập tổng tiền (đ/kg)"),
        [FeedUnitPriceHardMaxVnd] = (20_000m, 500_000m, "Giá tối đa của 1 kg thức ăn tươi (đ/kg)"),
        [UtilitiesRateDefaultVnd] = (100m, 20_000m, "Định mức điện, nước RAS mặc định (đ/hộp/ngày)"),
        [UtilitiesRateHardMaxVnd] = (500m, 50_000m, "Trần điện, nước RAS chặn cứng (đ/hộp/ngày)"),
        [CostDeviationYellowPct] = (5m, 100m, "Ngưỡng vàng lệch định mức giá thức ăn & điện nước (%)"),
        [CostDeviationRedPct] = (10m, 200m, "Ngưỡng đỏ (rủi ro cao) vượt định mức giá thức ăn & điện nước (%)"),
        [SaleDays] = (1m, 60m, "Số ngày bán sau thu hoạch của mỗi Lô gọi vốn (ngày)"),
        [InvestorSaleDays] = (0m, 60m, "Số ngày bán đầu tiên mà vốn góp trả tiền thức ăn và điện nước (ngày)"),
        [SupplierPayableReminderDays] = (0m, 30m, "Số ngày trước hạn để nhắc công nợ nhà cung cấp (ngày)"),
        [SupplierReplacementWindowHours] = (1m, 168m, "Thời gian tối đa để vựa giao bù đủ phần còn thiếu (giờ)"),
        [SupplierCreditDays] = (1m, 365m, "Thời hạn trả công nợ nhà cung cấp mặc định sau khi hoàn tất nghiệm thu đầu vào (ngày)"),
        [HarvestEarlyToleranceDays] = (0, 30, "Thu hoạch sớm hơn ngày đến hạn quá số ngày này thì phải nêu lý do và chụp ảnh (ngày)"),
        [HarvestOverdueEscalateDays] = (0, 30, "Quá hạn thu hoạch hơn số ngày này thì báo Admin, nhà đầu tư và khách đặt trước (ngày)"),
        [QcScheduleResponseOver24hMinutes] = (5, 720, "Hạn QC trả lời lịch kiểm khi còn > 24 giờ trước giờ hẹn (phút làm việc)"),
        [QcScheduleResponse6To24hMinutes] = (5, 720, "Hạn QC trả lời lịch kiểm khi còn 6–24 giờ trước giờ hẹn (phút làm việc)"),
        [QcScheduleResponse2To6hMinutes] = (5, 360, "Hạn QC trả lời lịch kiểm khi còn 2–6 giờ trước giờ hẹn (phút làm việc)"),
        [QcScheduleAdminUrgentResponseMinutes] = (1, 120, "Hạn QC trả lời phân công khẩn của Admin (phút thực)"),
        [ProcurementScheduleHours] = (1, 168, "Thời hạn tối đa chọn lịch giao cua lần đầu sau chốt vốn (giờ)"),
        [ProcurementDeliveryDays] = (1, 30, "Thời hạn giao cua lần đầu tính từ lúc chốt vốn (ngày thực)"),
        [ProcurementExtensionDays] = (1, 14, "Thời gian gia hạn tối đa một lần cho giao cua lần đầu (ngày thực)"),
        [ProcurementAdminRemindHours] = (1, 72, "Mốc nhắc Admin xử lý hồ sơ mua nguồn (giờ)"),
        [ProcurementAdminReviewHours] = (2, 168, "Mốc quá SLA và chuyển cấp hồ sơ mua nguồn (giờ)"),
        [ProcurementAdminFallbackHours] = (4, 336, "Mốc xét dự phòng sau hạn giao lần đầu khi chưa giao hàng (giờ)"),
        [ProcurementDryRunMode] = (0, 1, "Chế độ chỉ báo cáo của job mua nguồn (0 = Tắt, 1 = Bật)"),
        [ProcurementAutoReconcileEnabled] = (0, 1, "Cho phép chuyển hồ sơ sạch quá mốc dự phòng vào đối soát tự động (0 = Tắt, 1 = Bật)"),
        [QcScheduleAutoAssignMaxAttempts] = (1, 10, "Số lượt phân QC tự động tối đa mỗi đợt giao và khung giờ"),
        [QcScheduleBusinessStartHourVn] = (0, 23, "Giờ bắt đầu tính đồng hồ phản hồi QC theo giờ VN (0–23)"),
        [QcScheduleBusinessEndHourVn] = (1, 24, "Giờ kết thúc tính đồng hồ phản hồi QC theo giờ VN (1–24)"),
        [QcOnSiteRegionFilterEnabled] = (0, 1, "Bật lọc QC kiểm thực địa theo tỉnh/thành (0 = Tắt, 1 = Bật)"),
        [HarvestCheckInRadiusM] = (20, 2000, "Bán kính quanh điểm hẹn để tự xác nhận người kiểm đã tới trại (m)"),
        [HarvestCheckInEarlyMinutes] = (0, 180, "Cho điểm danh sớm hơn giờ hẹn thu hoạch (phút)"),
        [HarvestLocationMaxAgeSeconds] = (30, 900, "Mẫu vị trí cũ hơn số giây này thì không tin được"),
        [HarvestLocationMaxAccuracyM] = (10, 1000, "Sai số vị trí lớn hơn mức này thì không tự xác nhận (m)"),
        [MidCycleVisitAutoAssignEnabled] = (0, 1, "Tự động phân QC thăm trại giữa vụ (0 = Tắt, 1 = Bật)"),
        [DispatchWeightTolerancePct] = (1, 50, "Mức lệch cho phép giữa kg xuất và tổng cân lúc phân hạng của các con đã phân bổ (%)"),
        [TransportLossAlertPct] = (1, 30, "Ngưỡng hao hụt vận chuyển: cân lần hai hụt quá mức này so với cân lần một thì phải ghi lý do và báo Quản trị (%)"),
        [LiquidationMinTurnoutPct] = (0, 100, "Thanh lý sớm: hết hạn mà vốn đã bỏ phiếu dưới mức này thì gia hạn một lần (% vốn có quyền)"),
        [Grade2DiscountMinPct] = (0, 90, "Tỷ lệ giảm giá cua loại 2 thấp nhất (% giá cua Đạt)"),
        [Grade2DiscountMaxPct] = (0, 90, "Tỷ lệ giảm giá cua loại 2 cao nhất (% giá cua Đạt)"),
        [Grade2DiscountDefaultPct] = (0, 90, "Tỷ lệ giảm giá cua loại 2 mặc định (% giá cua Đạt)"),
        [LiquidationExtensionHours] = (1, 168, "Thanh lý sớm: thời gian gia hạn biểu quyết (giờ)"),
        [SurvivalVotePct1] = (1, 99, "Tỷ lệ sống lũy kế tự mở biểu quyết thanh lý sớm, mốc thứ nhất (%)"),
        [SurvivalVotePct2] = (1, 99, "Tỷ lệ sống lũy kế tự mở biểu quyết thanh lý sớm, mốc thứ hai (%)"),
        [SurvivalVotePct3] = (1, 99, "Tỷ lệ sống lũy kế tự mở biểu quyết thanh lý sớm, mốc cuối (%)"),
        [SurplusAdminReviewHours] = (1, 168, "Hạn Admin xử lý hồ sơ phần dư khi biểu quyết bị bác hoặc không có phiếu (giờ)"),
        [ShortageReplyHours] = (1, 168, "Hạn nhà đầu tư bao tiêu phản hồi thiếu size sau QC (giờ)"),
        [WholesaleMaxReceiveHours] = (1, 168, "Hạn nhận hàng tối đa kể từ lúc tạo đơn sỉ gốc (giờ)"),
        [DispatchMaxEarlyHours] = (1, 168, "Xuất hàng sớm nhất bao nhiêu giờ trước giờ khách hẹn nhận"),
        [WholesaleMaxDeliveries] = (1, 2, "Số đợt giao tối đa của một đơn mua sỉ"),
        [HandoverPaymentMinutes] = (5, 240, "Thời gian khách trả phần còn lại tại điểm hẹn (phút)"),
        [DeliveryLateGraceMinutes] = (15, 1440, "Quá giờ hẹn bao nhiêu phút mà trại chưa tới thì khách được huỷ đợt và nhận lại đủ cọc"),
        [LateRescheduleExtraHours] = (1, 72, "Đơn sỉ: trại dời lịch quá hạn nhận tối đa một lần, thêm nhiều nhất bao nhiêu giờ so với giờ đang hẹn"),
        [CrabReturnConfirmHours] = (1, 168, "Hạn trại xác nhận từng con cua khách không nhận đã về trại, quá hạn thì báo Quản trị viên (giờ)"),
        [MaxInvestorsPerBatch] = (2, 100, "Số người góp tối đa mỗi Lô"),
        [MaxInvestorPct] = (10, 50, "Mức góp tối đa mỗi người (% vốn mục tiêu)"),
        [WholesaleLastPackCrabs] = (1, 100_000, "Lô còn từ bao nhiêu con trở xuống thì bán nguyên gói cuối"),
        [SurplusVoteHours] = (1, 168, "Biểu quyết cua còn lại mở trước hạn bán bao nhiêu giờ (giờ)"),
        [SurplusDiscountPct] = (1, 90, "Đợt giảm giá cua còn lại: giảm bao nhiêu % trên giá đang bán"),
        [SurplusDiscountDays] = (1, 30, "Đợt giảm giá cua còn lại kéo dài bao nhiêu ngày"),
        [SurplusDiscountMinCrabs] = (1, 100_000, "Đợt giảm giá: mỗi đơn mua ít nhất bao nhiêu con"),
        [DistributionProposeHours] = (1, 168, "Chia cua: hạn người nuôi hẹn giờ giao kể từ lúc chia (giờ)"),
        [DistributionRescheduleHours] = (1, 168, "Chia cua: hạn nhà đầu tư đổi giờ một lần kể từ lúc người nuôi hẹn (giờ)"),
        [DistributionReceiveHours] = (1, 168, "Chia cua: nhà đầu tư không bấm Đã nhận trong bao nhiêu giờ sau khi trại giao thì tính là đã nhận"),
    };

    /// <summary>Giá trị mặc định cho điều khoản nguồn cung ứng và đồng hồ phản hồi QC V2.</summary>
    public static readonly IReadOnlyDictionary<string, decimal> SourcingDefaults = new Dictionary<string, decimal>
    {
        [SupplierReplacementWindowHours] = 24m,
        [SupplierCreditDays] = 7m,
        [SupplierPayableReminderDays] = 2m,
        [RemoteIntakeSlaHours] = 24m,
        [QcScheduleResponseOver24hMinutes] = 120m,
        [QcScheduleResponse6To24hMinutes] = 60m,
        [QcScheduleResponse2To6hMinutes] = 30m,
        [QcScheduleAdminUrgentResponseMinutes] = 15m,
        [ProcurementScheduleHours] = 48m,
        [ProcurementDeliveryDays] = 7m,
        [ProcurementExtensionDays] = 3m,
        [ProcurementAdminRemindHours] = 12m,
        [ProcurementAdminReviewHours] = 24m,
        [ProcurementAdminFallbackHours] = 48m,
        [ProcurementDryRunMode] = 0m,
        [ProcurementAutoReconcileEnabled] = 0m,
        [QcScheduleAutoAssignMaxAttempts] = 3m,
        [QcScheduleBusinessStartHourVn] = 6m,
        [QcScheduleBusinessEndHourVn] = 18m,
        [QcOnSiteRegionFilterEnabled] = 0m,
        [HarvestCheckInRadiusM] = 200m,
        [HarvestCheckInEarlyMinutes] = 30m,
        [HarvestLocationMaxAgeSeconds] = 120m,
        [HarvestLocationMaxAccuracyM] = 100m,
        [MidCycleVisitAutoAssignEnabled] = 0m,
    };

    /// <summary>Giá trị mặc định cho các tham số định mức chi phí khi CSDL chưa có bản ghi.</summary>
    public static readonly IReadOnlyDictionary<string, decimal> CostNormDefaults = new Dictionary<string, decimal>
    {
        [FeedPctMinPerDay] = 2m,
        [FeedPctDefaultPerDay] = 4.5m,
        [FeedPctMaxPerDay] = 8m,
        [FeedPctHardCapPerDay] = 15m,
        [FeedUnitPriceRefVnd] = 35_000m,
        [FeedUnitPriceHardMaxVnd] = 70_000m,
        [UtilitiesRateDefaultVnd] = 350m,
        [UtilitiesRateHardMaxVnd] = 5_000m,
        [CostDeviationYellowPct] = 20m,
        [CostDeviationRedPct] = 40m,
        [SaleDays] = 14m,
        [InvestorSaleDays] = 7m,
    };
}

/// <summary>Đọc tham số nền tảng theo ngày hiệu lực (BR-217, BR-218). Lô đang chạy đọc theo thời điểm Lô mở gọi vốn.</summary>
public sealed class PlatformParameters(AppDbContext db, TimeProvider clock)
{
    public async Task<decimal?> GetOrNullAsync(string key, DateTimeOffset? at = null, CancellationToken ct = default)
    {
        var moment = at ?? clock.GetUtcNow();
        return await db.PlatformParameters.AsNoTracking()
            .Where(p => p.ParamKey == key && p.EffectiveFrom <= moment)
            .OrderByDescending(p => p.EffectiveFrom).Select(p => (decimal?)p.Value).FirstOrDefaultAsync(ct);
    }

    public async Task<decimal> GetOrDefaultAsync(string key, decimal fallback, DateTimeOffset? at = null, CancellationToken ct = default)
        => await GetOrNullAsync(key, at, ct) ?? fallback;

    public async Task<decimal> GetAsync(string key, DateTimeOffset? at = null, CancellationToken ct = default)
        => await GetOrNullAsync(key, at, ct)
           ?? throw new BusinessRuleException("parameter.missing", $"Chưa cấu hình tham số {key}.");

    public async Task<int> GetIntAsync(string key, DateTimeOffset? at = null, CancellationToken ct = default)
        => (int)decimal.Truncate(await GetAsync(key, at, ct));

    public async Task<long> GetVndAsync(string key, DateTimeOffset? at = null, CancellationToken ct = default)
        => (long)decimal.Truncate(await GetAsync(key, at, ct));

    /// <summary>Mọi giá trị của một khoá, mới nhất trước; dùng khi phải tra nhiều thời điểm cùng lúc.</summary>
    public async Task<IReadOnlyList<(DateTimeOffset From, decimal Value)>> HistoryAsync(string key, CancellationToken ct = default)
        => (await db.PlatformParameters.AsNoTracking().Where(p => p.ParamKey == key)
                .OrderByDescending(p => p.EffectiveFrom).Select(p => new { p.EffectiveFrom, p.Value }).ToListAsync(ct))
            .Select(p => (p.EffectiveFrom, p.Value)).ToList();

    /// <summary>Giá trị có hiệu lực tại một thời điểm, tra trong lịch sử đã nạp bằng <see cref="HistoryAsync"/>.</summary>
    public static decimal? ValueAt(IReadOnlyList<(DateTimeOffset From, decimal Value)> history, DateTimeOffset at)
        => history.Where(h => h.From <= at).Select(h => (decimal?)h.Value).FirstOrDefault();

    /// <summary>Mọi khoá có hiệu lực tại một thời điểm.</summary>
    public async Task<IReadOnlyDictionary<string, decimal>> SnapshotAsync(DateTimeOffset? at = null, CancellationToken ct = default)
    {
        var moment = at ?? clock.GetUtcNow();
        var rows = await db.PlatformParameters.AsNoTracking().Where(p => p.EffectiveFrom <= moment)
            .Select(p => new { p.ParamKey, p.EffectiveFrom, p.Value }).ToListAsync(ct);
        return rows.GroupBy(r => r.ParamKey)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.EffectiveFrom).First().Value);
    }
}
