import 'package:dio/dio.dart';
import 'package:intl/intl.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/capture/captured_photo.dart';

/// Loại việc của Nhân viên kiểm phẩm, trùng với QcAssignmentKinds ở backend.
abstract final class QcKinds {
  static const incoming = 'IncomingInspection';
  static const grading = 'GradingSession';
  static const second = 'SecondReview';
  static const visit = 'SiteVisit';

  /// Các loại việc có màn làm việc trong ứng dụng, theo thứ tự hiển thị.
  static const work = [incoming, grading, second, visit];
}

/// Một việc đang chờ của tôi (GET /api/qc/tasks).
class QcTask {
  const QcTask({
    required this.assignmentId,
    required this.kind,
    required this.batchCode,
    required this.targetType,
    required this.targetId,
    required this.assignedAt,
    this.poNo,
    this.receiptNo,
    this.scheduledDate,
    this.scheduledSlotCode,
    this.scheduledSlotLabel,
    this.scheduleVersion,
    this.schedulePurpose,
    this.responseStatus,
    this.expectedCount,
    this.supplierName,
    this.inspectionMode,
    this.arrivedAt,
    this.previousScheduledDate,
    this.previousScheduledSlotLabel,
    this.rescheduleReason,
    this.expiresAt,
    this.responseDueAt,
    this.attemptNo,
    this.maxAutoAttempts,
    this.checkInAvailableFrom,
    this.scheduleExpiresAt,
    this.requiredBoxCodes = const [],
    this.recheckBoxCodes = const [],
    this.siteName,
    this.siteAddress,
    this.slotStartsAt,
    this.slotEndsAt,
    this.canRespond = false,
    this.canDecline = false,
    this.canWithdraw = false,
    this.canSubmitReport = true,
    this.lateReasonRequired = false,
    this.blockedReason,
    this.eligibleLiveBoxCount,
  });
  final int assignmentId;
  final String kind;
  final String batchCode;
  final String targetType;
  final int targetId;
  final DateTime assignedAt;
  final String? poNo;
  final String? receiptNo;
  final String? scheduledDate;
  final String? scheduledSlotCode;
  final String? scheduledSlotLabel;
  final int? scheduleVersion;
  final String? schedulePurpose;
  final String? responseStatus;
  final int? expectedCount;
  final String? supplierName;
  final String? inspectionMode;
  final DateTime? arrivedAt;
  final String? previousScheduledDate;
  final String? previousScheduledSlotLabel;
  final String? rescheduleReason;
  final DateTime? expiresAt;
  final DateTime? responseDueAt;
  final int? attemptNo;
  final int? maxAutoAttempts;
  final DateTime? checkInAvailableFrom;
  final DateTime? scheduleExpiresAt;

  /// Hộp hệ thống giao kiểm khi thăm trại giữa vụ; trống với việc tự chọn hộp.
  final List<String> requiredBoxCodes;

  /// Phần của [requiredBoxCodes] phải kiểm lại vì lần trước không thấy cua.
  final List<String> recheckBoxCodes;

  /// Nơi đến của việc; máy chủ chỉ gửi khi việc gắn với một trại hay trạm.
  final String? siteName;
  final String? siteAddress;

  /// Khung giờ hẹn thăm trại. Trống với lần thăm giao tay trước khi có lịch hẹn.
  final DateTime? slotStartsAt;
  final DateTime? slotEndsAt;

  /// Việc máy chủ đang cho làm với lần thăm trại: trả lời lời mời, từ chối, báo bận, lập biên bản.
  final bool canRespond;
  final bool canDecline;
  final bool canWithdraw;
  final bool canSubmitReport;

  /// Đã qua khung hẹn nên biên bản phải kèm lý do nộp muộn.
  final bool lateReasonRequired;

  /// Vì sao chưa lập được biên bản hoặc không trả lời được nữa.
  final String? blockedReason;

  /// Số hộp đang nuôi cua sống đủ điều kiện bốc mẫu thăm trại.
  final int? eligibleLiveBoxCount;

  /// Lần thăm trại đã có ngày và khung; việc cũ giao tay không có.
  bool get isScheduledVisit => kind == QcKinds.visit && (scheduledDate ?? '').isNotEmpty && slotStartsAt != null;
  bool get isRescheduleProposal => targetType == 'ProcurementOrderReschedule';
  bool get isPoSchedule => targetType == 'ProcurementOrder' || targetType == 'ProcurementOrderReschedule';

  factory QcTask.fromJson(Json j) => QcTask(
    siteName: strOrNull(asJsonOrNull(j['location']) ?? const {}, 'siteName'),
    siteAddress: strOrNull(asJsonOrNull(j['location']) ?? const {}, 'address'),
    slotStartsAt: dateOrNull(j, 'slotStartsAt'),
    slotEndsAt: dateOrNull(j, 'slotEndsAt'),
    canRespond: boolOf(j, 'canRespond'),
    canDecline: boolOf(j, 'canDecline'),
    canWithdraw: boolOf(j, 'canWithdraw'),
    canSubmitReport: boolOf(j, 'canSubmit', true),
    lateReasonRequired: boolOf(j, 'lateReasonRequired'),
    blockedReason: strOrNull(j, 'blockedReason'),
    eligibleLiveBoxCount: intOrNull(j, 'eligibleLiveBoxCount'),
    assignmentId: intOf(j, 'assignmentId'),
    kind: str(j, 'kind'),
    batchCode: str(j, 'batchCode'),
    targetType: str(j, 'targetType'),
    targetId: intOf(j, 'targetId'),
    assignedAt: dateOf(j, 'assignedAt'),
    poNo: strOrNull(j, 'poNo'),
    receiptNo: strOrNull(j, 'receiptNo'),
    scheduledDate: strOrNull(j, 'scheduledDate'),
    scheduledSlotCode: strOrNull(j, 'scheduledSlotCode'),
    scheduledSlotLabel: strOrNull(j, 'scheduledSlotLabel'),
    scheduleVersion: intOrNull(j, 'scheduleVersion'),
    schedulePurpose: strOrNull(j, 'schedulePurpose'),
    responseStatus: strOrNull(j, 'responseStatus'),
    expectedCount: intOrNull(j, 'expectedCount'),
    supplierName: strOrNull(j, 'supplierName'),
    inspectionMode: strOrNull(j, 'inspectionMode'),
    arrivedAt: dateOrNull(j, 'arrivedAt'),
    previousScheduledDate: strOrNull(j, 'previousScheduledDate'),
    previousScheduledSlotLabel: strOrNull(j, 'previousScheduledSlotLabel'),
    rescheduleReason: strOrNull(j, 'rescheduleReason'),
    expiresAt: dateOrNull(j, 'expiresAt'),
    responseDueAt: dateOrNull(j, 'responseDueAt'),
    attemptNo: intOrNull(j, 'attemptNo'),
    maxAutoAttempts: intOrNull(j, 'maxAutoAttempts'),
    checkInAvailableFrom: dateOrNull(j, 'checkInAvailableFrom'),
    scheduleExpiresAt: dateOrNull(j, 'scheduleExpiresAt'),
    requiredBoxCodes: [for (final c in (j['requiredBoxCodes'] as List?) ?? const []) c.toString()],
    recheckBoxCodes: [for (final c in (j['recheckBoxCodes'] as List?) ?? const []) c.toString()],
  );
}

List<QcTask> newestFirst(Iterable<QcTask> tasks) => [...tasks]..sort((a, b) => b.assignedAt.compareTo(a.assignedAt));

/// Thông tin chung của Lô (bản công khai của GET /api/batches/{code}).
class BatchHead {
  const BatchHead({
    required this.batchCode,
    required this.title,
    required this.crabType,
    required this.status,
    this.executorName,
    this.inputMinWeightG,
    this.inputMaxWeightG,
    this.sourcingTermsVersion = 1,
  });
  final String batchCode;
  final String title;
  final String crabType;
  final String status;
  final String? executorName;
  final int? inputMinWeightG;
  final int? inputMaxWeightG;
  final int sourcingTermsVersion;

  factory BatchHead.fromJson(Json j) {
    final terms = j['supplierTerms'];
    final termsMap = terms is Map<String, dynamic> ? terms : null;
    return BatchHead(
      batchCode: str(j, 'batchCode'),
      title: str(j, 'title'),
      crabType: str(j, 'crabType'),
      status: str(j, 'status'),
      executorName: (strOrNull(j, 'executorName') ?? '').isEmpty ? null : str(j, 'executorName'),
      inputMinWeightG: termsMap == null ? null : intOrNull(termsMap, 'inputMinWeightG'),
      inputMaxWeightG: termsMap == null ? null : intOrNull(termsMap, 'inputMaxWeightG'),
      sourcingTermsVersion: termsMap == null ? 1 : intOf(termsMap, 'sourcingTermsVersion', 1),
    );
  }
}

/// Một con cua đã nhận: mã cua nội bộ, lô nguồn, hộp đang ở.
class CrabUnit {
  const CrabUnit({
    required this.crabCode,
    required this.lotCode,
    required this.originRegion,
    required this.sex,
    required this.maturity,
    required this.receivedWeightG,
    required this.receivedAt,
    this.currentSlotCode,
  });
  final String crabCode;
  final String lotCode;
  final String originRegion;
  final String sex;
  final String maturity;
  final double receivedWeightG;
  final DateTime receivedAt;
  final String? currentSlotCode;

  factory CrabUnit.fromJson(Json j) => CrabUnit(
    crabCode: str(j, 'crabCode'),
    lotCode: str(j, 'lotCode'),
    originRegion: str(j, 'originRegion'),
    sex: str(j, 'sex'),
    maturity: str(j, 'maturity'),
    receivedWeightG: doubleOf(j, 'receivedWeightG'),
    receivedAt: dateOf(j, 'receivedAt'),
    currentSlotCode: strOrNull(j, 'currentSlotCode'),
  );
}

/// Số có dấu phẩy thập phân kiểu Việt Nam: 412,3. Chưa có số thì trả "—".
String formatNum(num? value, [int digits = 2]) {
  if (value == null) return '—';
  return (NumberFormat.decimalPattern('vi_VN')..maximumFractionDigits = digits).format(value);
}

/// Đọc số người dùng gõ, nhận cả dấu phẩy lẫn dấu chấm thập phân.
double? parseDecimal(String text) => double.tryParse(text.trim().replaceAll(',', '.'));

/// Câu báo lỗi của máy chủ, bỏ số quy tắc trong ngoặc ở cuối câu.
String qcErrorMessage(Object error) =>
    apiErrorMessage(error).replaceAll(RegExp(r'\s*\(BR-\d+(?:,\s*BR-\d+)*\)'), '');

/// Ảnh chụp trong ứng dụng thành một phần multipart.
MultipartFile photoPart(CapturedPhoto photo) {
  final type = photo.contentType;
  return MultipartFile.fromBytes(
    photo.bytes,
    filename: 'photo.${type == 'image/jpeg' ? 'jpg' : type.split('/').last}',
    contentType: DioMediaType.parse(type),
  );
}
