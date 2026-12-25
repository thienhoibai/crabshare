import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/capture/captured_photo.dart';
import 'qc_models.dart';

/// Biên bản thăm trại giữa vụ đã lập.
class SiteVisitReport {
  const SiteVisitReport({
    required this.reportNo,
    required this.batchCode,
    required this.visitedAt,
    required this.boxCodes,
    required this.crabsSeen,
    required this.findings,
    this.distanceToFarmM,
    this.visitPurpose,
    this.visitOutcome,
  });
  final String reportNo;
  final String batchCode;
  final DateTime visitedAt;
  final int? distanceToFarmM;
  final List<String> boxCodes;
  final int crabsSeen;
  final String findings;
  final String? visitPurpose;
  final String? visitOutcome;

  factory SiteVisitReport.fromJson(Json j) => SiteVisitReport(
    reportNo: str(j, 'reportNo'),
    batchCode: str(j, 'batchCode'),
    visitedAt: dateOf(j, 'visitedAt'),
    distanceToFarmM: intOrNull(j, 'distanceToFarmM'),
    boxCodes: [for (final c in (j['boxCodes'] as List?) ?? const []) c.toString()],
    crabsSeen: intOf(j, 'crabsSeen'),
    findings: str(j, 'findings'),
    visitPurpose: strOrNull(j, 'visitPurpose'),
    visitOutcome: strOrNull(j, 'visitOutcome'),
  );
}

/// Một hộp của Lô và con cua đang ở trong hộp (nếu có).
class VisitBox {
  const VisitBox({required this.slotCode, this.crabCode});
  final String slotCode;
  final String? crabCode;
  bool get occupied => crabCode != null;
  factory VisitBox.fromJson(Json j) => VisitBox(slotCode: str(j, 'slotCode'), crabCode: strOrNull(j, 'crabCode'));
}

/// Số cua đang nuôi theo sổ và số ngày nuôi, để đối chiếu khi thăm trại.
class BatchProgress {
  const BatchProgress({required this.crabsAlive, this.daysRaised});
  final int crabsAlive;
  final int? daysRaised;
  factory BatchProgress.fromJson(Json j) => BatchProgress(crabsAlive: intOf(j, 'crabsAlive'), daysRaised: intOrNull(j, 'daysRaised'));
}

/// Dữ liệu của một biên bản trước khi gửi. Vị trí lấy từ ảnh chụp tại trại.
class SiteVisitInput {
  const SiteVisitInput({
    required this.photo,
    required this.boxCodes,
    required this.crabsSeen,
    required this.findings,
    this.missingBoxCodes = const [],
    this.lateReason,
  });
  final CapturedPhoto photo;
  final List<String> boxCodes;
  final int crabsSeen;
  final String findings;

  /// Hộp mở ra không thấy cua; lần thăm sau phải kiểm lại.
  final List<String> missingBoxCodes;

  /// Bắt buộc khi gửi sau khung hẹn.
  final String? lateReason;

  /// Máy chủ nhận chuỗi mã hộp cách nhau bằng dấu phẩy, dài 4 đến 4000 ký tự.
  String get boxCodesText => boxCodes.join(',');
}

/// Câu trả lời cho lịch thăm trại (SiteVisitDecisionRequest ở backend).
abstract final class VisitDecisions {
  static const accept = 'Accept';
  static const decline = 'Decline';

  /// Báo bận sau khi đã nhận lịch.
  static const withdraw = 'Withdraw';

  /// Phạm vi từ chối: chỉ khung này, hoặc cả lần thăm.
  static const scopeSlot = 'Slot';
  static const scopeVisit = 'Visit';
}

abstract interface class SiteVisitRepository {
  Future<void> respond(int assignmentId, {required String decision, int? scheduleVersion, String? reason, String? declineScope});
  Future<List<VisitBox>> boxes(String batchCode);
  Future<BatchProgress> progress(String batchCode);
  Future<List<SiteVisitReport>> reports(String batchCode);
  Future<SiteVisitReport> submit(int assignmentId, SiteVisitInput input);
}

class ApiSiteVisitRepository implements SiteVisitRepository {
  ApiSiteVisitRepository(this.dio);
  final Dio dio;

  static String _batch(String code) => '/api/batches/${Uri.encodeComponent(code)}';

  @override
  Future<void> respond(int assignmentId, {required String decision, int? scheduleVersion, String? reason, String? declineScope}) async {
    await dio.postJson(
      '/api/qc/site-visits/$assignmentId/response',
      data: {
        'decision': decision,
        'scheduleVersion': scheduleVersion,
        if ((reason ?? '').trim().isNotEmpty) 'reason': reason!.trim(),
        'declineScope': ?declineScope,
      },
    );
  }

  @override
  Future<List<VisitBox>> boxes(String batchCode) async => [for (final j in await dio.getList('${_batch(batchCode)}/boxes')) VisitBox.fromJson(j)];

  @override
  Future<BatchProgress> progress(String batchCode) async => BatchProgress.fromJson(await dio.getJson('${_batch(batchCode)}/progress'));

  @override
  Future<List<SiteVisitReport>> reports(String batchCode) async =>
      [for (final j in await dio.getList('${_batch(batchCode)}/site-visits')) SiteVisitReport.fromJson(j)];

  /// Tên trường trùng với SiteVisitReportRequest ở backend.
  @override
  Future<SiteVisitReport> submit(int assignmentId, SiteVisitInput input) async => SiteVisitReport.fromJson(
    await dio.postJson(
      '/api/qc/site-visits/$assignmentId/report',
      data: FormData.fromMap({
        'Latitude': input.photo.latitude.toStringAsFixed(6),
        'Longitude': input.photo.longitude.toStringAsFixed(6),
        'BoxCodes': input.boxCodesText,
        'CrabsSeen': '${input.crabsSeen}',
        if (input.missingBoxCodes.isNotEmpty) 'MissingBoxCodes': input.missingBoxCodes.join(','),
        'Findings': input.findings,
        if ((input.lateReason ?? '').trim().isNotEmpty) 'LateReason': input.lateReason!.trim(),
        'Photo': photoPart(input.photo),
      }),
    ),
  );
}

final siteVisitRepositoryProvider = Provider<SiteVisitRepository>((ref) => ApiSiteVisitRepository(ref.watch(dioProvider)));

final visitBoxesProvider = FutureProvider.autoDispose.family<List<VisitBox>, String>(
  (ref, batchCode) => ref.watch(siteVisitRepositoryProvider).boxes(batchCode),
  retry: (_, _) => null,
);

final batchProgressProvider = FutureProvider.autoDispose.family<BatchProgress, String>(
  (ref, batchCode) => ref.watch(siteVisitRepositoryProvider).progress(batchCode),
  retry: (_, _) => null,
);

/// Biên bản trước của Lô, mới nhất trước.
final pastVisitsProvider = FutureProvider.autoDispose.family<List<SiteVisitReport>, String>(
  (ref, batchCode) async => (await ref.watch(siteVisitRepositoryProvider).reports(batchCode)).reversed.toList(),
  retry: (_, _) => null,
);
