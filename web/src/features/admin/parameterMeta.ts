/* Đơn vị, khoảng giá trị và một câu giải thích ngắn cho từng khoá tham số nền tảng (BR-217).
   Khoảng giá trị và tên khoá chép từ backend: Common/Parameters/PlatformParameters.cs (ParamKeys.Known).
   Số quy tắc ghi ở chú thích cuối dòng, không hiện trên màn hình. */
import { formatVnd } from '../../shared/ui/console'
import { formatNumber } from './adminPartA'

export interface ParameterMeta {
  group: string
  name: string
  unit: string
  min: number
  max: number
  integer?: boolean
  help: string
}

export const PARAMETER_GROUPS = ['Góp vốn', 'Đặt trước', 'Mua nguồn & Công nợ', 'Định mức chi phí', 'Khiếu nại', 'Cảnh báo', 'Thiết bị']

export const PARAMETER_META: Record<string, ParameterMeta> = {
  PlatformFeeRatePct: { group: 'Góp vốn', name: 'Phí nền tảng', unit: '%', min: 0, max: 20, help: 'Tính trên doanh thu thực thu của Lô P.' }, // BR-188
  MinContributionVnd: { group: 'Góp vốn', name: 'Mức góp tối thiểu', unit: 'đ', min: 1, max: 10_000_000_000, help: 'Số tiền nhỏ nhất của một khoản góp.' }, // BR-059
  ContributionHoldMinutes: { group: 'Góp vốn', name: 'Giữ chỗ góp vốn', unit: 'phút', min: 1, max: 1440, help: 'Thời gian chờ nhà đầu tư chuyển khoản.' }, // BR-060
  MinPreorderRatioPct: { group: 'Góp vốn', name: 'Tỷ lệ đặt trước tối thiểu để mở Lô', unit: '%', min: 0, max: 100, help: 'Số con đã đặt cọc trên số con được cấp vốn.' }, // BR-077
  OrderHoldMinutes: { group: 'Đặt trước', name: 'Giữ đơn chờ cọc', unit: 'phút', min: 1, max: 1440, help: 'Thời gian chờ khách đặt cọc.' }, // BR-090
  DepositRatePct: { group: 'Đặt trước', name: 'Tỷ lệ cọc', unit: '%', min: 1, max: 100, help: 'Tính trên giá trị đơn đặt trước.' }, // BR-092
  MinOrderCrabs: { group: 'Đặt trước', name: 'Số con tối thiểu mỗi đơn', unit: 'con', min: 1, max: 100_000, help: 'Tính theo số con quy đổi.' }, // BR-087
  MaxOfftakePct: { group: 'Đặt trước', name: 'Bao tiêu tối đa của Lô', unit: '%', min: 1, max: 100, help: 'Tính trên số con có vốn, áp cả cho từng khoảng cân. Phần còn lại bù cho cua chết và lệch khoảng cân.' },
  BalancePaymentHours: { group: 'Đặt trước', name: 'Hạn trả phần còn lại', unit: 'giờ', min: 1, max: 720, help: 'Tính từ lúc nghiệm thu.' }, // BR-168
  ReturnWindowHours: { group: 'Khiếu nại', name: 'Hạn đổi trả', unit: 'giờ', min: 1, max: 720, help: 'Tính từ lúc giao hàng.' }, // BR-172
  ClaimResponseHours: { group: 'Khiếu nại', name: 'Hạn người nuôi xử lý khiếu nại', unit: 'giờ', min: 1, max: 720, help: 'Tính từ lúc khách gửi khiếu nại.' }, // BR-172
  SettlementFeedbackDays: { group: 'Khiếu nại', name: 'Hạn góp ý quyết toán', unit: 'ngày', min: 1, max: 60, help: 'Tính từ lúc công bố bảng quyết toán.' }, // BR-202
  EvidenceRiskThreshold: { group: 'Cảnh báo', name: 'Ngưỡng điểm rủi ro bằng chứng', unit: 'điểm', min: 1, max: 100, help: 'Dùng khi thẩm định bằng chứng.' }, // BR-138
  CaptureRequestHours: { group: 'Cảnh báo', name: 'Hạn trả lời yêu cầu chụp', unit: 'giờ', min: 1, max: 72, help: 'Tính từ lúc có yêu cầu chụp.' }, // BR-134
  MassMortalityPct: { group: 'Cảnh báo', name: 'Ngưỡng chết hàng loạt', unit: '% số hộp', min: 1, max: 100, help: 'Tỷ lệ hộp có cua chết trong khung giờ.' }, // BR-122
  MassMortalityWindowHours: { group: 'Cảnh báo', name: 'Khung giờ tính chết hàng loạt', unit: 'giờ', min: 1, max: 168, help: 'Khoảng thời gian gần nhất dùng để đếm.' }, // BR-122
  DeviceOfflineMinutes: { group: 'Thiết bị', name: 'Thời gian coi là mất kết nối', unit: 'phút', min: 1, max: 10_080, help: 'Thiết bị không gửi dữ liệu quá thời gian này.' }, // BR-118, BR-231
  CalibrationPeriodDays: { group: 'Thiết bị', name: 'Kỳ hiệu chuẩn thiết bị', unit: 'ngày', min: 1, max: 365, help: 'Thiết bị đo phải hiệu chuẩn lại trong kỳ này.' }, // BR-225, BR-229
  AiConfidenceThreshold: { group: 'Thiết bị', name: 'Ngưỡng tin cậy của AI đo mai', unit: '', min: 0, max: 1, help: 'Từ 0 đến 1. Thấp hơn ngưỡng thì đo tay.' }, // BR-153, BR-226
  FeedPctMinPerDay: { group: 'Định mức chi phí', name: 'Khẩu phần thức ăn tối thiểu chuẩn', unit: '%', min: 0.5, max: 10, help: 'Tỷ lệ thức ăn tối thiểu (% khối lượng đàn/ngày); thấp hơn mức này cần giải trình.' },
  FeedPctDefaultPerDay: { group: 'Định mức chi phí', name: 'Khẩu phần thức ăn tự tính mặc định', unit: '%', min: 1, max: 10, help: 'Tỷ lệ % khối lượng đàn/ngày dùng để tự tính lượng thức ăn cả vụ.' },
  FeedPctMaxPerDay: { group: 'Định mức chi phí', name: 'Khẩu phần thức ăn tối đa chuẩn', unit: '%', min: 2, max: 15, help: 'Mức trần chuẩn (% khối lượng đàn/ngày); vượt mức này phải nhập căn cứ giải trình.' },
  FeedPctHardCapPerDay: { group: 'Định mức chi phí', name: 'Trần sinh học chặn cứng thức ăn', unit: '%', min: 5, max: 20, help: 'Ngưỡng chặn cứng (% khối lượng đàn/ngày); vượt mức này hệ thống từ chối lưu.' },
  FeedUnitPriceRefVnd: { group: 'Định mức chi phí', name: 'Đơn giá thức ăn tham chiếu', unit: 'đ', min: 5_000, max: 200_000, help: 'Đơn giá tham chiếu (đ/kg) dùng tự tính và so sánh độ lệch giá thức ăn.' },
  FeedUnitPriceHardMaxVnd: { group: 'Định mức chi phí', name: 'Trần đơn giá thức ăn chặn cứng', unit: 'đ', min: 20_000, max: 500_000, help: 'Mức giá tối đa cho phép (đ/kg); vượt mức này hệ thống từ chối lưu.' },
  UtilitiesRateDefaultVnd: { group: 'Định mức chi phí', name: 'Định mức điện, nước RAS mặc định', unit: 'đ', min: 100, max: 20_000, help: 'Chi phí điện nước RAS chuẩn (đ/hộp/ngày) dùng tự tính và làm mốc đối chiếu.' },
  UtilitiesRateHardMaxVnd: { group: 'Định mức chi phí', name: 'Trần điện, nước RAS chặn cứng', unit: 'đ', min: 500, max: 50_000, help: 'Chi phí điện nước tối đa (đ/hộp/ngày); vượt mức này hệ thống từ chối lưu.' },
  CostDeviationYellowPct: { group: 'Định mức chi phí', name: 'Ngưỡng vàng lệch định mức giá thức ăn & điện nước', unit: '%', min: 5, max: 100, help: 'Vượt quá % này so với đơn giá thức ăn tham chiếu hoặc định mức điện, nước RAS sẽ gắn cờ Vàng và bắt buộc nhập căn cứ giải trình.' },
  CostDeviationRedPct: { group: 'Định mức chi phí', name: 'Ngưỡng đỏ (rủi ro cao) vượt định mức giá thức ăn & điện nước', unit: '%', min: 10, max: 200, help: 'Vượt quá % này so với đơn giá thức ăn tham chiếu hoặc định mức điện, nước RAS sẽ gắn cờ Đỏ để Quản trị kiểm tra kỹ trước khi duyệt Lô.' },
  SupplierReplacementWindowHours: { group: 'Mua nguồn & Công nợ', name: 'Thời hạn vựa giao bù khi thiếu cua đạt', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Thời gian tối đa để vựa giao bù phần còn thiếu sau lần nghiệm thu thiếu đầu tiên (đơn vị giờ nguyên).' },
  SupplierCreditDays: { group: 'Mua nguồn & Công nợ', name: 'Hạn thanh toán công nợ vựa mặc định', unit: 'ngày', min: 1, max: 365, integer: true, help: 'Số ngày cho phép thanh toán công nợ vựa sau mỗi phiếu nghiệm thu hoàn tất (đơn vị ngày nguyên).' },
  SupplierPayableReminderDays: { group: 'Mua nguồn & Công nợ', name: 'Nhắc công nợ vựa trước hạn', unit: 'ngày', min: 0, max: 30, integer: true, help: 'Số ngày trước hạn để gắn cờ sắp đến hạn công nợ nhà cung cấp.' },
  RemoteIntakeSlaHours: { group: 'Mua nguồn & Công nợ', name: 'Hạn QC duyệt phiếu kiểm đầu vào từ xa', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Thời hạn QC duyệt phiếu tự kiểm từ xa của người nuôi.' },
  QcScheduleResponseOver24hMinutes: { group: 'Mua nguồn & Công nợ', name: 'Hạn QC trả lời (> 24 giờ)', unit: 'phút', min: 5, max: 720, integer: true, help: 'Thời gian QC trả lời lịch kiểm khi còn trên 24 giờ trước giờ hẹn (phút làm việc).' },
  QcScheduleResponse6To24hMinutes: { group: 'Mua nguồn & Công nợ', name: 'Hạn QC trả lời (6–24 giờ)', unit: 'phút', min: 5, max: 720, integer: true, help: 'Thời gian QC trả lời lịch kiểm khi còn từ 6 đến đúng 24 giờ trước giờ hẹn (phút làm việc).' },
  QcScheduleResponse2To6hMinutes: { group: 'Mua nguồn & Công nợ', name: 'Hạn QC trả lời (2–6 giờ)', unit: 'phút', min: 5, max: 360, integer: true, help: 'Thời gian QC trả lời lịch kiểm khi còn từ 2 đến dưới 6 giờ trước giờ hẹn (phút làm việc).' },
  QcScheduleAdminUrgentResponseMinutes: { group: 'Mua nguồn & Công nợ', name: 'Hạn QC trả lời phân công khẩn Admin', unit: 'phút', min: 1, max: 120, integer: true, help: 'Thời gian thực (phút) QC phải xác nhận khi Admin bố trí khẩn.' },
  QcScheduleAutoAssignMaxAttempts: { group: 'Mua nguồn & Công nợ', name: 'Số lượt phân QC tự động tối đa', unit: 'lượt', min: 1, max: 10, integer: true, help: 'Số lượt tự phân QC tối đa cho cùng đợt giao và khung giờ (bao gồm lượt đầu).' },
  QcScheduleBusinessStartHourVn: { group: 'Mua nguồn & Công nợ', name: 'Giờ bắt đầu đồng hồ phản hồi QC (VN)', unit: 'giờ', min: 0, max: 23, integer: true, help: 'Giờ bắt đầu tính thời gian làm việc theo UTC+7 (mặc định 6 giờ).' },
  QcScheduleBusinessEndHourVn: { group: 'Mua nguồn & Công nợ', name: 'Giờ kết thúc đồng hồ phản hồi QC (VN)', unit: 'giờ', min: 1, max: 24, integer: true, help: 'Giờ kết thúc tính thời gian làm việc theo UTC+7 (mặc định 18 giờ).' },
  QcOnSiteRegionFilterEnabled: { group: 'Mua nguồn & Công nợ', name: 'Bật lọc QC kiểm thực địa theo tỉnh/thành', unit: '', min: 0, max: 1, integer: true, help: '1 = chỉ phân QC cùng tỉnh/thành đã duyệt; 0 = tắt lọc theo địa bàn.' },
}

/** Giá trị kèm đơn vị: 1.000.000 đ, 30 phút, 2 %, 0,8. */
export function formatParameter(key: string, value: number): string {
  const unit = PARAMETER_META[key]?.unit ?? ''
  if (unit === 'đ') return formatVnd(value)
  return unit ? `${formatNumber(value)} ${unit}` : formatNumber(value)
}
