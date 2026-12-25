import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/capture/captured_photo.dart';
import '../../../core/capture/location_reader.dart';
import 'qc_models.dart';

/// Sự cố của một buổi thu hoạch: người kiểm chưa đến, hộp trống, bàn giao…
class HarvestIncident {
  const HarvestIncident({
    required this.id,
    required this.kind,
    required this.kindLabel,
    required this.status,
    this.crabCode,
    this.slotCode,
    this.note,
    this.explanationChoice,
    this.resolutionNote,
  });
  final int id;
  final String kind;
  final String kindLabel;
  final String status;
  final String? crabCode;
  final String? slotCode;
  final String? note;
  final String? explanationChoice;
  final String? resolutionNote;

  bool get isOpen => status == 'Open' || status == 'AwaitingDeathRecord';

  /// Người nuôi báo cua chết trong buổi kiểm: người kiểm kết luận, không phải Quản trị viên.
  bool get isDeathReport => kind == 'DeathReport';

  factory HarvestIncident.fromJson(Json j) => HarvestIncident(
    id: intOf(j, 'id'),
    kind: str(j, 'kind'),
    kindLabel: str(j, 'kindLabel'),
    status: str(j, 'status'),
    crabCode: strOrNull(j, 'crabCode'),
    slotCode: strOrNull(j, 'slotCode'),
    note: strOrNull(j, 'note'),
    explanationChoice: strOrNull(j, 'explanationChoice'),
    resolutionNote: strOrNull(j, 'resolutionNote'),
  );
}

/// Buổi kiểm thu hoạch của Lô lưu nuôi (GET /api/batches/{code}/harvest-visit). Quyền thao tác do máy chủ trả sẵn,
/// ứng dụng chỉ hiện đúng nút. [applies] sai: Lô không lưu nuôi, giữ cách điểm danh cũ.
class HarvestVisit {
  const HarvestVisit({
    required this.batchCode,
    this.applies = false,
    this.scheduledDate,
    this.slotLabel,
    this.siteName,
    this.scheduleVersion = 0,
    this.assignmentId,
    this.qcName,
    this.responseStatus,
    this.responseDueAt,
    this.arrivedAt,
    this.arrivedToday = false,
    this.verificationPending = false,
    this.harvestStartedAt,
    this.paused = false,
    this.pauseReason,
    this.pauseNote,
    this.waitUntil,
    this.canRespond = false,
    this.canCheckIn = false,
    this.checkInOpensAt,
    this.endsAt,
    this.canStartHarvest = false,
    this.startBlockedReason,
    this.canMeasure = false,
    this.canDecide = false,
    this.canPause = false,
    this.canResume = false,
    this.canReportQcMissing = false,
    this.canReportInterruption = false,
    this.canRequestReschedule = false,
    this.canReportMissingCrab = false,
    this.canReportSiteIssue = false,
    this.decided = 0,
    this.total = 0,
    this.notMeasured = 0,
    this.awaitingReview = 0,
    this.verifying = 0,
    this.incidents = const [],
  });

  final String batchCode;
  final bool applies;
  final String? scheduledDate;
  final String? slotLabel;
  final String? siteName;
  final int scheduleVersion;
  final int? assignmentId;
  final String? qcName;
  final String? responseStatus;
  final DateTime? responseDueAt;
  final DateTime? arrivedAt;
  final bool arrivedToday;
  final bool verificationPending;
  final DateTime? harvestStartedAt;
  final bool paused;
  final String? pauseReason;
  final String? pauseNote;
  final DateTime? waitUntil;
  final bool canRespond;
  final bool canCheckIn;
  final DateTime? checkInOpensAt;

  /// Hết khung giờ hẹn; rỗng với buổi điều phối khẩn.
  final DateTime? endsAt;
  final bool canStartHarvest;
  final String? startBlockedReason;
  final bool canMeasure;
  final bool canDecide;
  final bool canPause;
  final bool canResume;
  final bool canReportQcMissing;
  final bool canReportInterruption;
  final bool canRequestReschedule;
  final bool canReportMissingCrab;
  final bool canReportSiteIssue;
  final int decided;
  final int total;
  final int notMeasured;
  final int awaitingReview;
  final int verifying;
  final List<HarvestIncident> incidents;

  List<HarvestIncident> get openIncidents => [for (final i in incidents) if (i.isOpen) i];

  /// Mã các con đang chờ kết luận hộp trống hoặc cua chết: không cân, không duyệt.
  Set<String> get underCheck => {
    for (final i in openIncidents)
      if ((i.kind == 'MissingCrab' || i.isDeathReport) && i.crabCode != null) i.crabCode!,
  };

  factory HarvestVisit.fromJson(Json j) {
    final progress = (j['progress'] as Json?) ?? const {};
    return HarvestVisit(
      batchCode: str(j, 'batchCode'),
      applies: boolOf(j, 'applies'),
      scheduledDate: strOrNull(j, 'scheduledDate'),
      slotLabel: strOrNull(j, 'slotLabel'),
      siteName: strOrNull(j, 'siteName'),
      scheduleVersion: intOf(j, 'scheduleVersion'),
      assignmentId: intOrNull(j, 'assignmentId'),
      qcName: strOrNull(j, 'qcName'),
      responseStatus: strOrNull(j, 'responseStatus'),
      responseDueAt: dateOrNull(j, 'responseDueAt'),
      arrivedAt: dateOrNull(j, 'arrivedAt'),
      arrivedToday: boolOf(j, 'arrivedToday'),
      verificationPending: boolOf(j, 'verificationPending'),
      harvestStartedAt: dateOrNull(j, 'harvestStartedAt'),
      paused: boolOf(j, 'paused'),
      pauseReason: strOrNull(j, 'pauseReason'),
      pauseNote: strOrNull(j, 'pauseNote'),
      waitUntil: dateOrNull(j, 'waitUntil'),
      canRespond: boolOf(j, 'canRespond'),
      canCheckIn: boolOf(j, 'canCheckIn'),
      checkInOpensAt: dateOrNull(j, 'checkInOpensAt'),
      endsAt: dateOrNull(j, 'endsAt'),
      canStartHarvest: boolOf(j, 'canStartHarvest'),
      startBlockedReason: strOrNull(j, 'startBlockedReason'),
      canMeasure: boolOf(j, 'canMeasure'),
      canDecide: boolOf(j, 'canDecide'),
      canPause: boolOf(j, 'canPause'),
      canResume: boolOf(j, 'canResume'),
      canReportQcMissing: boolOf(j, 'canReportQcMissing'),
      canReportInterruption: boolOf(j, 'canReportInterruption'),
      canRequestReschedule: boolOf(j, 'canRequestReschedule'),
      canReportMissingCrab: boolOf(j, 'canReportMissingCrab'),
      canReportSiteIssue: boolOf(j, 'canReportSiteIssue'),
      decided: intOf(progress, 'decided'),
      total: intOf(progress, 'total'),
      notMeasured: intOf(progress, 'notMeasured'),
      awaitingReview: intOf(progress, 'awaitingReview'),
      verifying: intOf(progress, 'verifying'),
      incidents: [for (final i in (j['incidents'] as List?) ?? const []) HarvestIncident.fromJson(i as Json)],
    );
  }
}

/// Lý do tạm dừng, trùng với backend.
const harvestPauseReasons = [
  ('Break', 'Nghỉ ngắn'),
  ('Station', 'Sự cố trạm'),
  ('PowerCut', 'Mất điện'),
  ('Handover', 'Cần bàn giao'),
  ('Other', 'Khác'),
];

/// Tình hình người nuôi chọn khi giải trình hộp trống.
const harvestExplanations = [
  ('Found', 'Đã tìm thấy'),
  ('MovedNotSynced', 'Có di chuyển chưa đồng bộ'),
  ('NotFound', 'Chưa tìm thấy'),
  ('Other', 'Khác'),
];

abstract interface class HarvestRepository {
  Future<HarvestVisit> visit(String batchCode);

  /// [action] là Accept, Decline hoặc Return. Gửi kèm phiên bản lịch đang thấy để không trả lời nhầm lịch đã đổi.
  Future<void> respond(HarvestVisit visit, {required String action, String? reason});

  /// Trả true khi đã được tính là có mặt, false khi mới gửi Admin xác minh.
  Future<bool> checkIn(HarvestVisit visit, {LocationSample? location, bool requestVerification = false, String? note});
  Future<void> pause(String batchCode, String reason, String? note);
  Future<void> resume(String batchCode);
  Future<void> report(String batchCode, String kind, {String? note});
  Future<void> reportMissingCrab(
    String batchCode, {
    required String crabCode,
    required String slotCode,
    String? note,
    required CapturedPhoto photo,
  });
  Future<void> explain(int incidentId, {required String choice, String? note, CapturedPhoto? photo});

  /// Kết luận báo cáo cua chết của người nuôi. Không xác nhận thì [note] ghi điều đã thấy ở hộp.
  Future<void> judgeDeath(int incidentId, {required bool confirmed, String? note});
}

class ApiHarvestRepository implements HarvestRepository {
  ApiHarvestRepository(this.dio);
  final Dio dio;

  static String _batch(String code) => '/api/batches/${Uri.encodeComponent(code)}';
  static String _grading(String code) => '/api/qc/batches/${Uri.encodeComponent(code)}/grading';

  @override
  Future<HarvestVisit> visit(String batchCode) async => HarvestVisit.fromJson(await dio.getJson('${_batch(batchCode)}/harvest-visit'));

  @override
  Future<void> respond(HarvestVisit visit, {required String action, String? reason}) async {
    await dio.postJson(
      '/api/qc/harvest-assignments/${visit.assignmentId}/respond',
      data: {'action': action, 'reason': reason, 'scheduleVersion': visit.scheduleVersion},
    );
  }

  @override
  Future<bool> checkIn(HarvestVisit visit, {LocationSample? location, bool requestVerification = false, String? note}) async {
    final result = await dio.postJson(
      '${_grading(visit.batchCode)}/check-in',
      data: {
        'assignmentId': visit.assignmentId,
        'scheduleVersion': visit.scheduleVersion,
        if (location != null) ...{
          'latitude': location.latitude,
          'longitude': location.longitude,
          'accuracyM': location.accuracyM.round(),
          'sampledAt': location.sampledAt.toUtc().toIso8601String(),
        },
        'requestVerification': requestVerification,
        'note': note,
      },
    );
    return result['status'] == 'CheckedIn';
  }

  @override
  Future<void> pause(String batchCode, String reason, String? note) async {
    await dio.postJson('${_grading(batchCode)}/pause', data: {'reason': reason, 'note': note});
  }

  @override
  Future<void> resume(String batchCode) async {
    await dio.postJson('${_grading(batchCode)}/resume');
  }

  @override
  Future<void> report(String batchCode, String kind, {String? note}) async {
    await dio.postJson('${_batch(batchCode)}/harvest-incidents', data: {'kind': kind, 'note': note});
  }

  @override
  Future<void> reportMissingCrab(
    String batchCode, {
    required String crabCode,
    required String slotCode,
    String? note,
    required CapturedPhoto photo,
  }) async {
    await dio.postJson(
      '/api/qc/batches/${Uri.encodeComponent(batchCode)}/harvest-incidents/missing-crab',
      data: FormData.fromMap({'crabCode': crabCode, 'slotCode': slotCode, 'note': ?note, 'photo': photoPart(photo)}),
    );
  }

  @override
  Future<void> explain(int incidentId, {required String choice, String? note, CapturedPhoto? photo}) async {
    await dio.postJson(
      '/api/harvest-incidents/$incidentId/explanation',
      data: FormData.fromMap({'choice': choice, 'note': ?note, if (photo != null) 'photo': photoPart(photo)}),
    );
  }

  @override
  Future<void> judgeDeath(int incidentId, {required bool confirmed, String? note}) async {
    await dio.postJson('/api/qc/harvest-incidents/$incidentId/death', data: {'confirmed': confirmed, 'note': note});
  }
}

final harvestRepositoryProvider = Provider<HarvestRepository>((ref) => ApiHarvestRepository(ref.watch(dioProvider)));

final harvestVisitProvider = FutureProvider.autoDispose.family<HarvestVisit, String>(
  (ref, code) => ref.watch(harvestRepositoryProvider).visit(code),
  retry: (_, _) => null,
);
