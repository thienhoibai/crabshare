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
  /** Câu báo riêng khi nhập ngoài khoảng, dùng khi khoảng đó có nguồn tài liệu. */
  outOfRange?: (value: string) => string
}

export const PARAMETER_GROUPS = ['Góp vốn', 'Đặt trước', 'Mua nguồn & Công nợ', 'Định mức chi phí', 'Thu hoạch', 'Khiếu nại', 'Cảnh báo', 'Thiết bị']

export const PARAMETER_META: Record<string, ParameterMeta> = {
  PlatformFeeRatePct: { group: 'Góp vốn', name: 'Phí nền tảng', unit: '%', min: 0, max: 20, help: 'Tính trên doanh thu thực thu của Lô P.' }, // BR-188
  MinContributionVnd: { group: 'Góp vốn', name: 'Mức góp tối thiểu', unit: 'đ', min: 1, max: 10_000_000_000, help: 'Số tiền nhỏ nhất của một khoản góp.' }, // BR-059
  ContributionHoldMinutes: { group: 'Góp vốn', name: 'Giữ chỗ góp vốn', unit: 'phút', min: 1, max: 1440, help: 'Thời gian chờ nhà đầu tư chuyển khoản.' }, // BR-060
  MaxInvestorsPerBatch: { group: 'Góp vốn', name: 'Số người góp tối đa mỗi Lô', unit: 'người', min: 2, max: 100, integer: true, help: 'Quyết định mức góp thấp nhất của Lô. Lô đã duyệt giữ mức cũ.' },
  MaxInvestorPct: { group: 'Góp vốn', name: 'Mức góp tối đa mỗi người (% vốn mục tiêu)', unit: '%', min: 10, max: 50, help: 'Cũng không quá một nửa vốn tối thiểu mở Lô. Lô đã duyệt giữ mức cũ.' },
  MinPreorderRatioPct: { group: 'Góp vốn', name: 'Tỷ lệ đặt trước tối thiểu để mở Lô', unit: '%', min: 0, max: 100, help: 'Số con đã đặt cọc trên số con được cấp vốn.' }, // BR-077
  OrderHoldMinutes: { group: 'Đặt trước', name: 'Giữ đơn chờ cọc', unit: 'phút', min: 1, max: 1440, help: 'Thời gian chờ khách đặt cọc.' }, // BR-090
  WholesaleHoldMinutes: { group: 'Đặt trước', name: 'Giữ cua chờ cọc khi mua sỉ', unit: 'phút', min: 1, max: 1440, help: 'Quá thời gian này mà chưa cọc, đơn tự huỷ và cua được bán lại.' },
  WholesaleReceiveOpenHour: { group: 'Đặt trước', name: 'Giờ bắt đầu nhận hàng khi mua sỉ', unit: 'giờ', min: 0, max: 23, help: 'Khách mua sỉ chỉ chọn được giờ nhận từ mốc này (giờ Việt Nam).' },
  WholesaleReceiveCloseHour: { group: 'Đặt trước', name: 'Giờ kết thúc nhận hàng khi mua sỉ', unit: 'giờ', min: 1, max: 24, help: 'Mốc cuối chỉ nhận đúng giờ tròn, ví dụ 20 giờ là nhận đến 20:00.' },
  WholesaleReceiveMinuteStep: { group: 'Đặt trước', name: 'Bước phút giờ nhận khi mua sỉ', unit: 'phút', min: 1, max: 60, help: 'Ví dụ 30 thì khách chỉ chọn phút 00 hoặc 30.' },
  DepositRatePct: { group: 'Đặt trước', name: 'Tỷ lệ cọc', unit: '%', min: 1, max: 100, help: 'Tính trên giá trị đơn đặt trước.' }, // BR-092
  MinOrderCrabs: { group: 'Đặt trước', name: 'Số con tối thiểu mỗi đơn', unit: 'con', min: 1, max: 100_000, help: 'Tính theo số con quy đổi.' }, // BR-087
  MaxOfftakePct: { group: 'Đặt trước', name: 'Bao tiêu tối đa của Lô', unit: '%', min: 1, max: 50, help: 'Tính trên số con có vốn, áp cả cho từng khoảng cân (tối đa 50%). Phần còn lại bù cho cua chết và lệch khoảng cân.' },
  ShortageReplyHours: { group: 'Đặt trước', name: 'Hạn NĐT phản hồi thiếu cua đúng khoảng cân', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Thời gian chờ NĐT chọn nhận phần có hoặc huỷ dòng bị thiếu sau QC (mặc định 24 giờ).' },
  DispatchMaxEarlyHours: { group: 'Đặt trước', name: 'Xuất hàng sớm nhất trước giờ hẹn', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Trại chỉ xuất được hàng trong số giờ này trước giờ khách hẹn nhận. Muốn sớm hơn phải đề nghị đổi lịch và khách đồng ý (mặc định 12 giờ).' },
  HandoverPaymentMinutes: { group: 'Đặt trước', name: 'Thời gian trả tiền khi nhận hàng', unit: 'phút', min: 5, max: 240, integer: true, help: 'Tính từ lúc trại đồng ý số cân. Khách trả đủ thì trại mới giao cua. Quá hạn, trại chọn chờ thêm hoặc mang cua về.' },
  DeliveryLateGraceMinutes: { group: 'Đặt trước', name: 'Tính trại trễ hẹn sau', unit: 'phút', min: 15, max: 1440, integer: true, help: 'Quá giờ hẹn chừng này mà trại chưa tới thì khách được huỷ đợt và nhận lại đủ cọc.' },
  LateRescheduleExtraHours: { group: 'Đặt trước', name: 'Dời lịch đơn sỉ quá hạn nhận', unit: 'giờ', min: 1, max: 72, integer: true, help: 'Trại không kịp thì được dời quá hạn nhận một lần, thêm nhiều nhất số giờ này so với giờ đang hẹn. Khách phải đồng ý.' },
  CrabReturnConfirmHours: { group: 'Đặt trước', name: 'Hạn xác nhận cua về trại', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Cua khách không nhận phải được trại xác nhận từng con. Quá hạn thì báo Quản trị viên.' },
  WholesaleMaxDeliveries: { group: 'Đặt trước', name: 'Số đợt giao tối đa khi mua sỉ', unit: 'đợt', min: 1, max: 2, integer: true, help: 'Khách chia đợt ngay lúc đặt, mỗi đợt đủ số con tối thiểu của một đơn. Đặt 1 thì mọi đơn chỉ giao một đợt.' },
  WholesaleLastPackCrabs: { group: 'Đặt trước', name: 'Mức thành gói cuối khi mua sỉ', unit: 'con', min: 1, max: 100_000, integer: true, help: 'Lô còn từ số con này trở xuống thì khách mua nguyên gói. Áp dụng ngay cho Lô đang bán.' },
  WholesaleMaxReceiveHours: { group: 'Đặt trước', name: 'Hạn tối đa nhận hàng sỉ', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Giờ nhận hàng sỉ không vượt quá mốc này tính từ lúc đặt đơn (mặc định 48 giờ).' },
  SurplusAdminReviewHours: { group: 'Góp vốn', name: 'Hạn Admin xử lý hồ sơ phần dư', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Khi biểu quyết bán phần dư không thông qua, Admin có thời gian này để xử lý trước khi leo thang (mặc định 24 giờ).' },
  BalancePaymentHours: { group: 'Đặt trước', name: 'Hạn trả phần còn lại', unit: 'giờ', min: 1, max: 720, help: 'Dùng cho đơn cũ còn nợ và khi hệ thống tự chốt số cân vì một bên không trả lời.' }, // BR-168
  ReturnWindowHours: { group: 'Khiếu nại', name: 'Hạn đổi trả', unit: 'giờ', min: 1, max: 720, help: 'Tính từ lúc giao hàng.' }, // BR-172
  ClaimResponseHours: { group: 'Khiếu nại', name: 'Hạn người nuôi xử lý khiếu nại', unit: 'giờ', min: 1, max: 720, help: 'Tính từ lúc khách gửi khiếu nại.' }, // BR-172
  SettlementFeedbackDays: { group: 'Khiếu nại', name: 'Hạn góp ý quyết toán', unit: 'ngày', min: 1, max: 60, help: 'Tính từ lúc công bố bảng quyết toán.' }, // BR-202
  LiquidationMinTurnoutPct: { group: 'Góp vốn', name: 'Vốn bỏ phiếu tối thiểu khi thanh lý sớm', unit: '%', min: 0, max: 100, help: 'Hết hạn mà vốn đã bỏ phiếu thấp hơn mức này thì gia hạn một lần và nhắc người chưa bỏ phiếu. Sau đó chốt theo phiếu đã có.' },
  SurvivalVotePct1: { group: 'Góp vốn', name: 'Mốc tỷ lệ sống thứ nhất', unit: '%', min: 1, max: 99, integer: true, help: 'Tỷ lệ sống từ mốc này trở xuống thì hệ thống tự mở biểu quyết thanh lý sớm. Lô đã duyệt giữ mốc cũ.' },
  SurvivalVotePct2: { group: 'Góp vốn', name: 'Mốc tỷ lệ sống thứ hai', unit: '%', min: 1, max: 99, integer: true, help: 'Phải nhỏ hơn mốc thứ nhất. Lô đã duyệt giữ mốc cũ.' },
  SurvivalVotePct3: { group: 'Góp vốn', name: 'Mốc tỷ lệ sống thứ ba', unit: '%', min: 1, max: 99, integer: true, help: 'Phải nhỏ hơn mốc thứ hai. Sau mốc này không còn phiếu tự động. Lô đã duyệt giữ mốc cũ.' },
  LiquidationExtensionHours: { group: 'Góp vốn', name: 'Gia hạn biểu quyết thanh lý sớm', unit: 'giờ', min: 1, max: 168, integer: true, help: 'Chỉ gia hạn một lần cho mỗi cuộc biểu quyết.' },
  Grade2DiscountMinPct: { group: 'Đặt trước', name: 'Giảm giá cua loại 2, thấp nhất', unit: '% giá cua Đạt', min: 0, max: 90, help: 'Người nuôi chọn mức giảm khi tạo Lô, không được thấp hơn số này. Chỉ áp cho Lô gửi duyệt sau khi đổi.' },
  Grade2DiscountMaxPct: { group: 'Đặt trước', name: 'Giảm giá cua loại 2, cao nhất', unit: '% giá cua Đạt', min: 0, max: 90, help: 'Người nuôi chọn mức giảm khi tạo Lô, không được cao hơn số này. Chỉ áp cho Lô gửi duyệt sau khi đổi.' },
  Grade2DiscountDefaultPct: { group: 'Đặt trước', name: 'Giảm giá cua loại 2, điền sẵn', unit: '% giá cua Đạt', min: 0, max: 90, help: 'Mức điền sẵn khi tạo Lô.' },
  EvidenceRiskThreshold: { group: 'Cảnh báo', name: 'Ngưỡng điểm rủi ro bằng chứng', unit: 'điểm', min: 1, max: 100, help: 'Dùng khi thẩm định bằng chứng.' }, // BR-138
  CaptureRequestHours: { group: 'Cảnh báo', name: 'Hạn trả lời yêu cầu chụp', unit: 'giờ', min: 1, max: 72, help: 'Tính từ lúc có yêu cầu chụp.' }, // BR-134
  MassMortalityPct: { group: 'Cảnh báo', name: 'Ngưỡng chết hàng loạt', unit: '% số hộp', min: 1, max: 100, help: 'Tỷ lệ hộp có cua chết trong khung giờ.' }, // BR-122
  MassMortalityWindowHours: { group: 'Cảnh báo', name: 'Khung giờ tính chết hàng loạt', unit: 'giờ', min: 1, max: 168, help: 'Khoảng thời gian gần nhất dùng để đếm.' }, // BR-122
  DeviceOfflineMinutes: { group: 'Thiết bị', name: 'Thời gian coi là mất kết nối', unit: 'phút', min: 1, max: 10_080, help: 'Thiết bị không gửi dữ liệu quá thời gian này.' }, // BR-118, BR-231
  CalibrationPeriodDays: { group: 'Thiết bị', name: 'Kỳ hiệu chuẩn thiết bị', unit: 'ngày', min: 1, max: 365, help: 'Thiết bị đo phải hiệu chuẩn lại trong kỳ này.' }, // BR-225, BR-229
  AiConfidenceThreshold: { group: 'Thiết bị', name: 'Ngưỡng tin cậy của AI đo mai', unit: '', min: 0, max: 1, help: 'Từ 0 đến 1. Thấp hơn ngưỡng thì đo tay.' }, // BR-153, BR-226
  FeedPctMinPerDay: { group: 'Định mức chi phí', name: 'Khẩu phần thức ăn tối thiểu chuẩn', unit: '%', min: 0.5, max: 10, help: 'Tỷ lệ thức ăn tối thiểu (% khối lượng đàn/ngày); thấp hơn mức này cần giải trình.' },
  FeedPctDefaultPerDay: { group: 'Định mức chi phí', name: 'Mức thức ăn gợi ý mỗi ngày', unit: '%', min: 2, max: 10, help: 'Máy gợi ý số kg thức ăn theo mức này khi người nuôi tạo lô. Đặt từ 2 đến 10% (nuôi hộp RAS thường 2–5%, ao/lồng FAO & ĐH Cần Thơ 5–10%).', outOfRange: (v) => `Mức ${v}% nằm ngoài khoảng 2–10% theo tài liệu nuôi cua RAS và FAO/Đại học Cần Thơ.` },
  FeedPctMaxPerDay: { group: 'Định mức chi phí', name: 'Khẩu phần thức ăn tối đa chuẩn', unit: '%', min: 2, max: 15, help: 'Mức trần chuẩn (% khối lượng đàn/ngày); vượt mức này phải nhập căn cứ giải trình.' },
  FeedPctHardCapPerDay: { group: 'Định mức chi phí', name: 'Trần sinh học chặn cứng thức ăn', unit: '%', min: 5, max: 20, help: 'Ngưỡng chặn cứng (% khối lượng đàn/ngày); vượt mức này hệ thống từ chối lưu.' },
  FeedUnitPriceRefVnd: { group: 'Định mức chi phí', name: 'Giá thức ăn để so sánh lô cũ', unit: 'đ', min: 5_000, max: 200_000, help: 'Chỉ dùng cho lô cũ nhập tổng tiền thức ăn. Lô mới so với giá giữa của các lô đã duyệt.' },
  FeedUnitPriceHardMaxVnd: { group: 'Định mức chi phí', name: 'Giá tối đa của 1 kg thức ăn tươi', unit: 'đ', min: 20_000, max: 500_000, integer: true, help: 'Người nuôi nhập giá cao hơn mức này thì không lưu được. Lô đã mở gọi vốn giữ mức cũ.' },
  UtilitiesRateDefaultVnd: { group: 'Định mức chi phí', name: 'Định mức điện, nước RAS mặc định', unit: 'đ', min: 100, max: 20_000, help: 'Chi phí điện nước RAS chuẩn (đ/hộp/ngày) dùng tự tính và làm mốc đối chiếu.' },
  UtilitiesRateHardMaxVnd: { group: 'Định mức chi phí', name: 'Trần điện, nước RAS chặn cứng', unit: 'đ', min: 500, max: 50_000, help: 'Chi phí điện nước tối đa (đ/hộp/ngày); vượt mức này hệ thống từ chối lưu.' },
  CostDeviationYellowPct: { group: 'Định mức chi phí', name: 'Ngưỡng vàng lệch định mức giá thức ăn & điện nước', unit: '%', min: 5, max: 100, help: 'Giá thức ăn lệch quá mức này so với giá giữa của các lô đã duyệt thì nhắc Quản trị. Điện, nước vượt quá mức này so với định mức thì người nuôi phải ghi lý do.' },
  CostDeviationRedPct: { group: 'Định mức chi phí', name: 'Ngưỡng đỏ (rủi ro cao) vượt định mức giá thức ăn & điện nước', unit: '%', min: 10, max: 200, help: 'Điện, nước vượt quá mức này so với định mức thì gắn cờ Đỏ để Quản trị kiểm tra kỹ trước khi duyệt Lô.' },
  SaleDays: { group: 'Định mức chi phí', name: 'Số ngày bán của mỗi lô gọi vốn', unit: 'ngày', min: 1, max: 60, integer: true, help: 'Tính từ lúc lô bắt đầu bán sau thu hoạch. Người nuôi không chọn được. Áp dụng cho lô tạo hoặc sửa sau ngày hiệu lực.' },
  InvestorSaleDays: { group: 'Định mức chi phí', name: 'Số ngày bán đầu do vốn góp trả', unit: 'ngày', min: 0, max: 60, integer: true, help: 'Vốn góp trả thức ăn và điện, nước trong các ngày bán này. Từ ngày kế tiếp người nuôi tự trả.' },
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
  HarvestCheckInRadiusM: { group: 'Thu hoạch', name: 'Bán kính điểm danh tại trại', unit: 'm', min: 20, max: 2000, integer: true, help: 'Người kiểm trong bán kính này quanh điểm hẹn thì hệ thống tự xác nhận (mặc định 200 m). Không áp dụng cho thăm trại.' },
  HarvestCheckInEarlyMinutes: { group: 'Thu hoạch', name: 'Cho điểm danh sớm', unit: 'phút', min: 0, max: 180, integer: true, help: 'Mở điểm danh trước giờ hẹn số phút này, chỉ trong ngày hẹn (mặc định 30).' },
  HarvestLocationMaxAgeSeconds: { group: 'Thu hoạch', name: 'Tuổi tối đa của mẫu vị trí', unit: 'giây', min: 30, max: 900, integer: true, help: 'Mẫu vị trí cũ hơn mức này phải lấy lại (mặc định 120).' },
  HarvestLocationMaxAccuracyM: { group: 'Thu hoạch', name: 'Sai số vị trí tối đa', unit: 'm', min: 10, max: 1000, integer: true, help: 'Sai số lớn hơn mức này thì phải thử lại hoặc nhờ Admin xác minh (mặc định 100).' },
  QcOnSiteRegionFilterEnabled: { group: 'Mua nguồn & Công nợ', name: 'Bật lọc QC kiểm thực địa theo tỉnh/thành', unit: '', min: 0, max: 1, integer: true, help: '1 = chỉ phân QC cùng tỉnh/thành đã duyệt; 0 = tắt lọc theo địa bàn.' },
  MidCycleVisitAutoAssignEnabled: { group: 'Cảnh báo', name: 'Tự động phân QC thăm trại giữa vụ', unit: '', min: 0, max: 1, integer: true, help: '1 = hệ thống tự mời QC từ 48 giờ trước mốc giữa vụ; 0 = chỉ cảnh báo, Admin tự bố trí. Bật khi QC đã dùng bản ứng dụng có nút nhận lịch.' },
}

/** Giá trị kèm đơn vị: 1.000.000 đ, 30 phút, 2 %, 0,8. */
export function formatParameter(key: string, value: number): string {
  const unit = PARAMETER_META[key]?.unit ?? ''
  if (unit === 'đ') return formatVnd(value)
  return unit ? `${formatNumber(value)} ${unit}` : formatNumber(value)
}
