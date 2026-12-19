import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../operator/data/operator_extended_models.dart';
import '../../operator/measure/measure_models.dart';
import '../../operator/measure/measure_repository.dart';
import '../../operator/measure/work_common.dart';

/// Cân phân hạng tại trại: điểm danh, dùng trạm của trại. Máy chủ chỉ cho người được phân của đúng Lô và đã điểm danh.
abstract interface class WeighRepository {
  Future<void> checkIn(String batchCode);
  Future<List<Station>> stations(String batchCode);
  Future<StationRuntimeReport> runtime(String batchCode, String stationCode);
  Future<StationWorkState> work(String batchCode, String stationCode);

  /// Giữ trạm cho Lô này, hoặc trả trạm khi [hold] là false. [expectedId] là việc đang thấy trên trạm.
  Future<void> setWork(String batchCode, String stationCode, {required String? expectedId, required bool hold});

  /// Mở lượt ở trạm và gắn mã cua [prefix]-[number] để trạm nhận ra con cua.
  Future<MeasureSession> openAtStation(
    String batchCode,
    String stationCode, {
    required String crabCode,
    required String prefix,
    required int number,
  });
  Future<StationCommandStatus> start(String batchCode, String stationCode, String sessionNo);
}

class ApiWeighRepository implements WeighRepository {
  ApiWeighRepository(this.dio);
  final Dio dio;

  static String _batch(String code) => '/api/qc/batches/${Uri.encodeComponent(code)}';
  static String _station(String batch, String station) => '${_batch(batch)}/devices/${Uri.encodeComponent(station)}';

  @override
  Future<void> checkIn(String batchCode) => dio.postJson('${_batch(batchCode)}/grading/check-in');

  @override
  Future<List<Station>> stations(String batchCode) async => [
    for (final j in await dio.getList('${_batch(batchCode)}/devices')) Station.fromJson(j),
  ];

  @override
  Future<StationRuntimeReport> runtime(String batchCode, String stationCode) async =>
      StationRuntimeReport.fromJson(await dio.getJson('${_station(batchCode, stationCode)}/station-state'));

  @override
  Future<StationWorkState> work(String batchCode, String stationCode) async =>
      StationWorkState.fromJson(await dio.getJson('${_station(batchCode, stationCode)}/work'));

  @override
  Future<void> setWork(String batchCode, String stationCode, {required String? expectedId, required bool hold}) async {
    await dio.putJson(
      '${_station(batchCode, stationCode)}/work',
      data: {'expectedId': expectedId, 'mode': hold ? 'Grading' : null, 'reference': hold ? batchCode : null},
    );
  }

  @override
  Future<MeasureSession> openAtStation(
    String batchCode,
    String stationCode, {
    required String crabCode,
    required String prefix,
    required int number,
  }) async => MeasureSession.fromJson(
    await dio.postJson(
      '/api/measurement-sessions',
      data: {
        'crabCode': crabCode,
        'batchCode': batchCode,
        'gradeAiPrefix': prefix,
        'crabNumber': number,
        'stationCode': stationCode,
        'procedure': 'Station',
      },
    ),
  );

  @override
  Future<StationCommandStatus> start(String batchCode, String stationCode, String sessionNo) async =>
      StationCommandStatus.fromJson(
        await dio.postJson('${_station(batchCode, stationCode)}/measurement-sessions/${Uri.encodeComponent(sessionNo)}/start'),
      );
}

final weighRepositoryProvider = Provider<WeighRepository>((ref) => ApiWeighRepository(ref.watch(dioProvider)));

typedef WeighKey = ({String batchCode, String status, String crabType});

/// Cua còn chờ cân, kết quả và trạm của trại, cho người đã điểm danh.
final weighBoardProvider = FutureProvider.autoDispose.family<MeasureBoard, WeighKey>((ref, key) async {
  final measure = ref.watch(measureRepositoryProvider);
  final code = key.batchCode;
  // Lô đang thu hoạch là Lô có lưu nuôi; Lô không lưu nuôi cân khi đang mua nguồn hoặc đang bán.
  final batch = WorkBatch(
    code: code,
    title: '',
    status: key.status,
    mode: '',
    crabType: key.crabType,
    hasHolding: key.status == 'Harvesting',
  );
  final (summary, decisions, crabs, stations, sessions) = await (
    measure.summary(code),
    measure.decisions(code),
    measure.waitingCrabs(code, batch.waitingCrabStatus),
    ref.watch(weighRepositoryProvider).stations(code),
    measure.batchSessions(code, pageSize: 100),
  ).wait;
  return MeasureBoard(
    batch: batch,
    summary: summary,
    decisions: decisions,
    crabs: crabs,
    stations: stations,
    sessions: sessions.items,
  );
}, retry: (_, _) => null);

/// Mã dán của một con: giữ mã đã có, còn lại lấy số trống nhỏ nhất theo thứ tự mã cua, giống màn cân trên web.
({String prefix, int number}) stationTagOf(WaitingCrab crab, List<WaitingCrab> crabs, String batchCode) {
  final prefix = (crabs.map((c) => c.gradeAiPrefix).nonNulls.firstOrNull ?? batchCode).trim().toUpperCase();
  int? numberOf(WaitingCrab c) {
    final tag = c.gradeAiTag?.toUpperCase();
    return tag != null && tag.startsWith('$prefix-') ? int.tryParse(tag.substring(prefix.length + 1)) : null;
  }

  final taken = crabs.map(numberOf).nonNulls.toSet();
  final sorted = [...crabs]..sort((a, b) => a.crabCode.compareTo(b.crabCode));
  var next = 1;
  for (final c in sorted) {
    var number = numberOf(c);
    if (number == null) {
      while (taken.contains(next)) {
        next++;
      }
      number = next;
      taken.add(number);
    }
    if (c.crabCode == crab.crabCode) return (prefix: prefix, number: number);
  }
  throw ArgumentError('Cua ${crab.crabCode} không nằm trong danh sách chờ cân.');
}
