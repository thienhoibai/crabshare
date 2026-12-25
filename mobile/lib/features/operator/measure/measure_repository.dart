import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';
import 'measure_models.dart';
import 'work_common.dart';

/// Cân phân hạng: bắt đầu thu hoạch, mở lượt đo bằng mã cua, theo dõi kết quả, nhập số đo tay.
/// Người nuôi bắt đầu thu hoạch và xem; Nhân viên kiểm phẩm được phân mở lượt, cân và duyệt hạng.
abstract interface class MeasureRepository {
  Future<WorkBatch> batch(String batchCode);
  Future<GradingSummary> summary(String batchCode);
  Future<List<GradeDecision>> decisions(String batchCode);

  /// Cua còn chờ đo: [inventoryStatus] là Holding (đang ở hộp) hoặc Received (chưa xếp hộp).
  Future<List<WaitingCrab>> waitingCrabs(String batchCode, String inventoryStatus);

  /// Mọi cua của Lô kể cả con đã phân hạng, để biết số nào đã gắn cho trạm.
  Future<List<WaitingCrab>> crabsOf(String batchCode);
  Future<List<Station>> stations();
  Future<void> startHarvest(String batchCode);

  /// Mở lượt đo trước khi đặt cua lên trạm. [stationCode] null thì đo tay bằng cân và thước kẹp.
  Future<MeasureSession> openSession({required String crabCode, String? stationCode});
  Future<SessionDetail> session(String sessionNo);
  Future<void> cancelSession(String sessionNo);
  Future<SessionDetail> recordValues(String sessionNo, ManualValues values);

  /// Chạy lại xử lý lượt đo đã nhận bản tin của trạm mà chưa có số đo.
  Future<SessionDetail> reprocess(String sessionNo);

  /// Lịch sử lượt đo của một Lô (bao gồm các lượt đang Open/Received để khôi phục phiên).
  Future<Paged<MeasureSession>> batchSessions(String batchCode, {int page = 1, int pageSize = 20, String search = '', String status = ''});

  /// Mở lượt cân lại cho một lượt đo đã hoàn tất trên trạm.
  Future<MeasureSession> remeasure(String sessionNo, {required String stationCode});
}

/// Máy chủ chỉ lọc được một trạng thái tồn; lô lưu nuôi thanh lý sớm còn hai loại nên đọc từng loại rồi ghép.
Future<List<WaitingCrab>> waitingCrabsOf(MeasureRepository repo, WorkBatch batch) async => [
  for (final list in await Future.wait([for (final status in batch.waitingCrabStatuses) repo.waitingCrabs(batch.code, status)]))
    ...list,
];

final measureRepositoryProvider = Provider<MeasureRepository>((ref) => ApiMeasureRepository(ref.watch(dioProvider)));

class ApiMeasureRepository implements MeasureRepository {
  ApiMeasureRepository(this.dio);
  final Dio dio;

  static String _batch(String code) => '/api/batches/${Uri.encodeComponent(code)}';
  static String _session(String no) => '/api/measurement-sessions/${Uri.encodeComponent(no)}';

  @override
  Future<WorkBatch> batch(String batchCode) async =>
      WorkBatch.fromJson(await dio.getJson('/api/operators/me/batches/${Uri.encodeComponent(batchCode)}'));

  @override
  Future<GradingSummary> summary(String batchCode) async =>
      GradingSummary.fromJson(await dio.getJson('${_batch(batchCode)}/grading'));

  @override
  Future<List<GradeDecision>> decisions(String batchCode) async => [
    for (final j in await dio.getList('${_batch(batchCode)}/grade-decisions')) GradeDecision.fromJson(j),
  ];

  @override
  Future<List<WaitingCrab>> waitingCrabs(String batchCode, String inventoryStatus) async => [
    for (final j in await dio.getList('${_batch(batchCode)}/crab-units', query: {'status': inventoryStatus}))
      WaitingCrab.fromJson(j),
  ];

  @override
  Future<List<WaitingCrab>> crabsOf(String batchCode) async => [
    for (final j in await dio.getList('${_batch(batchCode)}/crab-units')) WaitingCrab.fromJson(j),
  ];

  @override
  Future<List<Station>> stations() async => [
    for (final j in await dio.getList('/api/operators/me/devices'))
      if (j['deviceType'] == 'Station' && j['status'] != 'Removed') Station.fromJson(j),
  ];

  @override
  Future<void> startHarvest(String batchCode) => dio.postJson('${_batch(batchCode)}/start-harvest');

  @override
  Future<MeasureSession> openSession({required String crabCode, String? stationCode}) async => MeasureSession.fromJson(
    await dio.postJson(
      '/api/measurement-sessions',
      data: {'crabCode': crabCode, 'procedure': stationCode == null ? 'Manual' : 'Station', 'stationCode': stationCode},
    ),
  );

  @override
  Future<SessionDetail> session(String sessionNo) async =>
      SessionDetail.fromJson(await dio.getJson('${_session(sessionNo)}/measurements'));

  @override
  Future<void> cancelSession(String sessionNo) => dio.postJson('${_session(sessionNo)}/cancel');

  @override
  Future<SessionDetail> recordValues(String sessionNo, ManualValues values) async =>
      SessionDetail.fromJson(await dio.postJson('${_session(sessionNo)}/values', data: values.toJson()));

  @override
  Future<SessionDetail> reprocess(String sessionNo) async =>
      SessionDetail.fromJson(await dio.postJson('${_session(sessionNo)}/process'));

  @override
  Future<Paged<MeasureSession>> batchSessions(
    String batchCode, {
    int page = 1,
    int pageSize = 20,
    String search = '',
    String status = '',
  }) async => Paged.fromJson(
    await dio.getJson(
      '${_batch(batchCode)}/measurement-sessions',
      query: {
        'page': page,
        'pageSize': pageSize,
        if (search.isNotEmpty) 'search': search,
        if (status.isNotEmpty) 'status': status,
      },
    ),
    MeasureSession.fromJson,
  );

  @override
  Future<MeasureSession> remeasure(String sessionNo, {required String stationCode}) async => MeasureSession.fromJson(
    await dio.postJson('${_session(sessionNo)}/remeasure', data: {'stationCode': stationCode}),
  );
}

/// Lượt đo đang xem của một Lô: mã lượt đo và hộp của con cua (nếu mở từ danh sách chọn cua).
typedef ActiveSession = ({String sessionNo, String? slotCode});

/// Giữ lượt đo đang xem của từng Lô trong suốt phiên chạy app. Máy chủ không có API tìm lượt đo đang mở của trạm,
/// nên rời màn đo cua rồi quay lại vẫn phải thấy lượt đang mở để đo tiếp hoặc huỷ.
class ActiveSessions extends Notifier<Map<String, ActiveSession>> {
  @override
  Map<String, ActiveSession> build() {
    ref.watch(sessionProvider.select((s) => s.user?.userId));
    return const {};
  }

  void show(String batchCode, String sessionNo, {String? slotCode}) =>
      state = {...state, batchCode: (sessionNo: sessionNo, slotCode: slotCode)};

  void close(String batchCode) => state = {...state}..remove(batchCode);
}

final activeSessionsProvider = NotifierProvider<ActiveSessions, Map<String, ActiveSession>>(ActiveSessions.new);

/// Dữ liệu của màn thu hoạch cho một Lô; chỉ lô thử trạm mới cần danh sách cua và trạm để người nuôi tự cân. Làm mới bằng `ref.invalidate(measureBoardProvider(code))`.
final measureBoardProvider = FutureProvider.autoDispose.family<MeasureBoard, String>((ref, batchCode) async {
  final repo = ref.watch(measureRepositoryProvider);
  final batch = await repo.batch(batchCode);
  final (summary, decisions, crabs, stations, sessionsPage) = await (
    repo.summary(batchCode),
    repo.decisions(batchCode),
    batch.isTest ? waitingCrabsOf(repo, batch) : Future.value(const <WaitingCrab>[]),
    batch.isTest ? repo.stations() : Future.value(const <Station>[]),
    repo.batchSessions(batchCode, page: 1, pageSize: 20).catchError((_) => const Paged<MeasureSession>(items: [], total: 0)),
  ).wait;
  return MeasureBoard(
    batch: batch,
    summary: summary,
    decisions: decisions,
    crabs: crabs,
    stations: stations,
    sessions: sessionsPage.items,
  );
}, retry: (_, _) => null);
