import 'dart:math';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/capture/captured_photo.dart';
import 'qc_models.dart';
import 'qc_repository.dart';

/// Phiếu nhận hàng của một lô nguồn, kèm số con đã kiểm.
class GoodsReceipt {
  const GoodsReceipt({
    required this.receiptNo,
    required this.poNo,
    required this.lotCode,
    required this.originRegion,
    required this.declaredCount,
    this.declaredWeightKg,
    required this.receivedAt,
    required this.status,
    required this.acceptedCount,
    required this.rejectedCount,
    this.harvestedOn,
    this.qcUserId,
    this.inspectionMode = 'OnSite',
    this.remoteSubmittedAt,
    this.remoteReviewDueAt,
    this.remoteReviewNote,
    this.supplierName,
    this.originNeedsReview = false,
    this.replacementDeliveredCount = 0,
    this.uninspectedCount = 0,
    this.remoteFlagReason,
    this.remoteListLockedAt,
    this.remoteSubmissionVersion = 0,
    this.shortDeliveryConfirmedCount,
    this.shortDeliveryReason,
  });
  final String receiptNo;
  final String poNo;
  final String lotCode;
  final String originRegion;
  final DateTime? harvestedOn;
  final int declaredCount;
  final double? declaredWeightKg;
  final DateTime receivedAt;
  final String status;
  final int acceptedCount;
  final int rejectedCount;
  final int? qcUserId;
  final String inspectionMode;
  final DateTime? remoteSubmittedAt;
  final DateTime? remoteReviewDueAt;
  final String? remoteReviewNote;
  final String? supplierName;
  final bool originNeedsReview;
  final int replacementDeliveredCount;
  final int uninspectedCount;
  final String? remoteFlagReason;
  final DateTime? remoteListLockedAt;
  final int remoteSubmissionVersion;
  final int? shortDeliveryConfirmedCount;
  final String? shortDeliveryReason;

  bool get isRemote => inspectionMode == 'Remote';
  int get inspected => acceptedCount + rejectedCount;
  int get left => max(declaredCount - inspected, 0);
  bool get isOpen => status == 'Inspecting';

  /// Phiếu sau khi ghi thêm một con, để màn hình cập nhật ngay mà không phải tải lại.
  GoodsReceipt counted({required bool accepted, bool completed = false}) => GoodsReceipt(
    receiptNo: receiptNo,
    poNo: poNo,
    lotCode: lotCode,
    originRegion: originRegion,
    harvestedOn: harvestedOn,
    declaredCount: declaredCount,
    declaredWeightKg: declaredWeightKg,
    receivedAt: receivedAt,
    status: completed ? 'Completed' : status,
    acceptedCount: acceptedCount + (accepted ? 1 : 0),
    rejectedCount: rejectedCount + (accepted ? 0 : 1),
    qcUserId: qcUserId,
    inspectionMode: inspectionMode,
    remoteSubmittedAt: remoteSubmittedAt,
    remoteReviewDueAt: remoteReviewDueAt,
    remoteReviewNote: remoteReviewNote,
    supplierName: supplierName,
    originNeedsReview: originNeedsReview,
    replacementDeliveredCount: replacementDeliveredCount,
    uninspectedCount: max(0, uninspectedCount - 1),
    remoteFlagReason: remoteFlagReason,
    remoteListLockedAt: remoteListLockedAt,
    remoteSubmissionVersion: remoteSubmissionVersion,
    shortDeliveryConfirmedCount: shortDeliveryConfirmedCount,
    shortDeliveryReason: shortDeliveryReason,
  );

  factory GoodsReceipt.fromJson(Json j) => GoodsReceipt(
    receiptNo: str(j, 'receiptNo'),
    poNo: str(j, 'poNo'),
    lotCode: str(j, 'lotCode'),
    originRegion: str(j, 'originRegion'),
    harvestedOn: dateOrNull(j, 'harvestedOn'),
    declaredCount: intOf(j, 'declaredCount'),
    declaredWeightKg: doubleOrNull(j, 'declaredWeightKg'),
    receivedAt: dateOf(j, 'receivedAt'),
    status: str(j, 'status'),
    acceptedCount: intOf(j, 'acceptedCount'),
    rejectedCount: intOf(j, 'rejectedCount'),
    qcUserId: intOrNull(j, 'qcUserId'),
    inspectionMode: str(j, 'inspectionMode', 'OnSite'),
    remoteSubmittedAt: dateOrNull(j, 'remoteSubmittedAt'),
    remoteReviewDueAt: dateOrNull(j, 'remoteReviewDueAt'),
    remoteReviewNote: strOrNull(j, 'remoteReviewNote'),
    supplierName: strOrNull(j, 'supplierName'),
    originNeedsReview: boolOf(j, 'originNeedsReview'),
    replacementDeliveredCount: intOf(j, 'replacementDeliveredCount'),
    uninspectedCount: intOf(j, 'uninspectedCount'),
    remoteFlagReason: strOrNull(j, 'remoteFlagReason'),
    remoteListLockedAt: dateOrNull(j, 'remoteListLockedAt'),
    remoteSubmissionVersion: intOf(j, 'remoteSubmissionVersion'),
    shortDeliveryConfirmedCount: intOrNull(j, 'shortDeliveryConfirmedCount'),
    shortDeliveryReason: strOrNull(j, 'shortDeliveryReason'),
  );
}

/// Kết quả kiểm một con gửi lên máy chủ; kết luận đạt hay loại do máy chủ tính.
class InspectionInput {
  const InspectionInput({
    required this.species,
    required this.sex,
    required this.maturity,
    required this.speciesOk,
    required this.alive,
    required this.healthy,
    required this.twoClaws,
    required this.foodSafe,
    required this.weightG,
    this.tareWeightG,
    this.replacesInspectionId,
    this.weightReadingToken,
    this.intakeEvidenceId,
    this.externalScaleReason,
    this.note,
  });
  final String species;
  final String sex;
  final String maturity;
  final bool speciesOk;
  final bool alive;
  final bool healthy;
  final bool twoClaws;
  final bool foodSafe;
  final double weightG;
  final double? tareWeightG;
  final int? replacesInspectionId;
  final String? weightReadingToken;
  final int? intakeEvidenceId;
  final String? externalScaleReason;
  final String? note;

  Json toJson() => {
    'species': species,
    'sex': sex,
    'maturity': maturity,
    'speciesOk': speciesOk,
    'alive': alive,
    'healthy': healthy,
    'twoClaws': twoClaws,
    'foodSafe': foodSafe,
    'weightG': weightG,
    'tareWeightG': ?tareWeightG,
    'replacesInspectionId': ?replacesInspectionId,
    'weightReadingToken': ?weightReadingToken,
    'intakeEvidenceId': ?intakeEvidenceId,
    'externalScaleReason': ?externalScaleReason,
    'note': note,
  };
}

class InspectionResult {
  const InspectionResult({
    this.inspectionId,
    required this.inspectionNo,
    required this.conclusion,
    required this.weightG,
    this.rejectReason,
    this.crabCode,
    this.receiptCompleted = false,
    this.hasGradeAiWeight = false,
  });
  final int? inspectionId;
  final String inspectionNo;
  final String conclusion;
  final String? rejectReason;
  final String? crabCode;
  final double weightG;
  final bool receiptCompleted;
  final bool hasGradeAiWeight;
  bool get accepted => conclusion == 'Accepted';

  factory InspectionResult.fromJson(Json j) => InspectionResult(
    inspectionId: intOrNull(j, 'inspectionId'),
    inspectionNo: str(j, 'inspectionNo'),
    conclusion: str(j, 'conclusion'),
    rejectReason: strOrNull(j, 'rejectReason'),
    crabCode: strOrNull(j, 'crabCode'),
    weightG: doubleOf(j, 'weightG'),
    receiptCompleted: boolOf(j, 'receiptCompleted'),
    hasGradeAiWeight: boolOf(j, 'hasGradeAiWeight'),
  );
}

/// Giới tính và độ trưởng thành thường gặp theo loại cua của Lô. strict: khác đi thì con cua bị loại.
({String sex, String maturity, bool strict}) expectedFor(String? crabType) => switch (crabType) {
  'RoeCrab' || 'OilRoeCrab' => (sex: 'Female', maturity: 'Mature', strict: true),
  'YoungFemaleCrab' => (sex: 'Female', maturity: 'Immature', strict: true),
  _ => (sex: 'Male', maturity: 'Mature', strict: false),
};

/// Một việc kiểm đầu vào kèm phiếu nhận của nó (null khi chưa tra được).
class ReceiptTask {
  const ReceiptTask(this.task, this.receipt);
  final QcTask task;
  final GoodsReceipt? receipt;
}

/// Việc kiểm đầu vào chỉ mang id của phiếu (hoặc receiptNo ở V2). Tra số phiếu qua danh sách phiếu của Lô:
/// ưu tiên khớp receiptNo, nếu chưa có thì khớp phiếu đang mở được phân cho tôi theo thứ tự.
List<ReceiptTask> matchReceipts(Iterable<QcTask> tasksOfBatch, List<GoodsReceipt> receipts, int? me) {
  final grTasks = [for (final t in tasksOfBatch) if (!t.isPoSchedule) t];
  final mine = [for (final r in receipts) if (r.isOpen && r.qcUserId == me) r];
  final sorted = [...grTasks]..sort((a, b) => a.targetId.compareTo(b.targetId));
  var fallbackIdx = 0;
  return [
    for (final t in sorted)
      ReceiptTask(
        t,
        (t.receiptNo != null && t.receiptNo!.isNotEmpty)
            ? receipts.where((r) => r.receiptNo == t.receiptNo).firstOrNull
            : (fallbackIdx < mine.length ? mine[fallbackIdx++] : null),
      ),
  ];
}

abstract interface class IncomingRepository {
  Future<List<GoodsReceipt>> receiptsOfBatch(String batchCode);
  Future<GoodsReceipt> receipt(String receiptNo);
  Future<InspectionResult> inspect(String receiptNo, InspectionInput input);
  Future<GoodsReceipt> complete(String receiptNo, {int? adjustedDeliveredCount, String? discrepancyReason});
  Future<List<CrabUnit>> crabsOfBatch(String batchCode);
  Future<({double weightG, String weightReadingToken, String? stationCode})> captureWeight(String receiptNo);
  Future<int> uploadScaleEvidence(String receiptNo, CapturedPhoto photo);
  Future<List<GoodsReceipt>> remotePending();
  Future<GoodsReceipt> reviewRemote(String receiptNo, {required String decision, String? note});
}

class ApiIncomingRepository implements IncomingRepository {
  ApiIncomingRepository(this.dio);
  final Dio dio;

  static String _receipt(String receiptNo) => '/api/goods-receipts/${Uri.encodeComponent(receiptNo)}';
  static String _batch(String batchCode) => '/api/batches/${Uri.encodeComponent(batchCode)}';

  @override
  Future<List<GoodsReceipt>> receiptsOfBatch(String batchCode) async =>
      [for (final j in await dio.getList('${_batch(batchCode)}/goods-receipts')) GoodsReceipt.fromJson(j)];

  @override
  Future<GoodsReceipt> receipt(String receiptNo) async => GoodsReceipt.fromJson(await dio.getJson(_receipt(receiptNo)));

  @override
  Future<InspectionResult> inspect(String receiptNo, InspectionInput input) async =>
      InspectionResult.fromJson(await dio.postJson('${_receipt(receiptNo)}/inspections', data: input.toJson()));

  @override
  Future<GoodsReceipt> complete(String receiptNo, {int? adjustedDeliveredCount, String? discrepancyReason}) async =>
      GoodsReceipt.fromJson(
        await dio.postJson(
          '${_receipt(receiptNo)}/complete',
          data: (adjustedDeliveredCount == null && discrepancyReason == null)
              ? null
              : {'adjustedDeliveredCount': ?adjustedDeliveredCount, 'discrepancyReason': ?discrepancyReason},
        ),
      );

  @override
  Future<List<CrabUnit>> crabsOfBatch(String batchCode) async =>
      [for (final j in await dio.getList('${_batch(batchCode)}/crab-units')) CrabUnit.fromJson(j)];

  @override
  Future<({double weightG, String weightReadingToken, String? stationCode})> captureWeight(String receiptNo) async {
    final j = await dio.postJson('${_receipt(receiptNo)}/capture-weight');
    return (
      weightG: doubleOf(j, 'weightG'),
      weightReadingToken: str(j, 'weightReadingToken'),
      stationCode: strOrNull(j, 'stationCode'),
    );
  }

  @override
  Future<int> uploadScaleEvidence(String receiptNo, CapturedPhoto photo) async {
    final j = await dio.postJson(
      '${_receipt(receiptNo)}/scale-evidence',
      data: FormData.fromMap({'file': photoPart(photo)}),
    );
    return intOf(j, 'evidenceId');
  }

  @override
  Future<List<GoodsReceipt>> remotePending() async =>
      [for (final j in await dio.getList('/api/goods-receipts/remote-pending')) GoodsReceipt.fromJson(j)];

  @override
  Future<GoodsReceipt> reviewRemote(String receiptNo, {required String decision, String? note}) async =>
      GoodsReceipt.fromJson(
        await dio.postJson(
          '${_receipt(receiptNo)}/remote-review',
          data: {'decision': decision, if (note != null && note.trim().isNotEmpty) 'note': note.trim()},
        ),
      );
}

final remotePendingReceiptsProvider = FutureProvider.autoDispose<List<GoodsReceipt>>(
  (ref) {
    if (ref.watch(myUserIdProvider) == null) return const [];
    return ref.watch(incomingRepositoryProvider).remotePending();
  },
  retry: (_, _) => null,
);

final incomingRepositoryProvider = Provider<IncomingRepository>((ref) => ApiIncomingRepository(ref.watch(dioProvider)));

final batchReceiptsProvider = FutureProvider.autoDispose.family<List<GoodsReceipt>, String>(
  (ref, batchCode) => ref.watch(incomingRepositoryProvider).receiptsOfBatch(batchCode),
  retry: (_, _) => null,
);

/// Mã Lô của một phiếu khi màn hình được mở không kèm mã Lô: tìm qua các việc kiểm đầu vào của tôi.
final receiptBatchCodeProvider = FutureProvider.autoDispose.family<String?, String>((ref, receiptNo) async {
  final tasks = await ref.watch(qcTasksProvider.future);
  for (final code in {for (final t in tasks) if (t.kind == QcKinds.incoming) t.batchCode}) {
    final receipts = await ref.watch(batchReceiptsProvider(code).future);
    if (receipts.any((r) => r.receiptNo == receiptNo)) return code;
  }
  return null;
}, retry: (_, _) => null);

/// Cua đã đạt của một lô nguồn, mới nhất trước. Khoá: (mã Lô, mã lô nguồn).
final acceptedCrabsProvider = FutureProvider.autoDispose.family<List<CrabUnit>, (String, String)>((ref, key) async {
  final crabs = await ref.watch(incomingRepositoryProvider).crabsOfBatch(key.$1);
  return [for (final c in crabs) if (c.lotCode == key.$2) c]..sort((a, b) => b.receivedAt.compareTo(a.receivedAt));
}, retry: (_, _) => null);

/// Một phiếu nhận đang mở trên màn hình: ghi từng con và hoàn tất phiếu.
class ReceiptController extends AsyncNotifier<GoodsReceipt> {
  ReceiptController(this.receiptNo);
  final String receiptNo;

  @override
  Future<GoodsReceipt> build() => ref.watch(incomingRepositoryProvider).receipt(receiptNo);

  Future<InspectionResult> inspect(InspectionInput input) async {
    final result = await ref.read(incomingRepositoryProvider).inspect(receiptNo, input);
    final current = state.value;
    if (ref.mounted && current != null) {
      state = AsyncData(current.counted(accepted: result.accepted, completed: result.receiptCompleted));
    }
    return result;
  }

  Future<GoodsReceipt> complete({int? adjustedDeliveredCount, String? discrepancyReason}) async {
    final done = await ref.read(incomingRepositoryProvider).complete(
      receiptNo,
      adjustedDeliveredCount: adjustedDeliveredCount,
      discrepancyReason: discrepancyReason,
    );
    if (ref.mounted) state = AsyncData(done);
    return done;
  }
}

final receiptProvider = AsyncNotifierProvider.autoDispose.family<ReceiptController, GoodsReceipt, String>(
  ReceiptController.new,
  retry: (_, _) => null,
);
