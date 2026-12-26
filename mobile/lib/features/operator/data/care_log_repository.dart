import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import 'alert_repository.dart';
import 'operator_repository.dart';

/// Nhật ký chăm sóc: mỗi Lô một bản ghi tay mỗi ngày gồm thức ăn, pH, nhiệt độ nước, độ mặn.
class DailyLog {
  const DailyLog({
    required this.id,
    required this.batchCode,
    required this.logDate,
    this.ph,
    this.waterTempC,
    this.salinityPpt,
    this.feedKg,
    this.note,
    this.source = 'Manual',
    this.flag = 'Ok',
  });

  final int id;
  final String batchCode;
  final DateTime logDate;
  final double? ph;
  final double? waterTempC;
  final double? salinityPpt;
  final double? feedKg;
  final String? note;

  /// Manual, FarmApi hoặc Device.
  final String source;

  /// Ok, OutOfRange hoặc Inconsistent.
  final String flag;

  factory DailyLog.fromJson(Json j) => DailyLog(
    id: intOf(j, 'id'),
    batchCode: str(j, 'batchCode'),
    logDate: dateOf(j, 'logDate'),
    ph: doubleOrNull(j, 'ph'),
    waterTempC: doubleOrNull(j, 'waterTempC'),
    salinityPpt: doubleOrNull(j, 'salinityPpt'),
    feedKg: doubleOrNull(j, 'feedKg'),
    note: strOrNull(j, 'note'),
    source: str(j, 'source', 'Manual'),
    flag: str(j, 'plausibilityFlag', 'Ok'),
  );
}

/// Lô đang lưu nuôi kèm tình trạng nhật ký hôm nay: GET /api/operators/me/production-batches.
class CareBatch {
  const CareBatch({
    required this.code,
    required this.title,
    required this.status,
    this.dayOfCycle,
    this.cycleDays = 0,
    this.loggedToday = false,
    this.canRecord,
    this.latestLog,
  });

  final String code;
  final String title;
  final String status;
  final int? dayOfCycle;
  final int cycleDays;
  final bool loggedToday;
  final bool? canRecord;
  final DailyLog? latestLog;

  /// Máy chủ quyết định qua `canRecord`; tương thích JSON cũ không có trường này.
  bool get recordable =>
      canRecord ??
      (status == 'InProduction' ||
          status == 'Harvesting' ||
          status == 'Selling' ||
          status == 'Liquidating');

  factory CareBatch.fromJson(Json j) {
    final latest = asJsonOrNull(j['latestLog']);
    return CareBatch(
      code: str(j, 'batchCode'),
      title: str(j, 'title'),
      status: str(j, 'status'),
      dayOfCycle: intOrNull(j, 'dayOfCycle'),
      cycleDays: intOf(j, 'cycleDays'),
      loggedToday: boolOf(j, 'loggedToday'),
      canRecord: j.containsKey('canRecord') ? boolOf(j, 'canRecord') : null,
      latestLog: latest == null ? null : DailyLog.fromJson(latest),
    );
  }
}

/// Dữ liệu một chỉ số nước từ GET /api/batches/{code}/production-logs/preview.
class WaterMetricPreview {
  const WaterMetricPreview({
    this.value,
    this.locked = false,
    this.readingId,
    this.measuredAt,
    this.deviceCode,
    this.deviceSource,
    this.quality,
    this.missingReason,
  });

  final double? value;
  final bool locked;
  final int? readingId;
  final DateTime? measuredAt;
  final String? deviceCode;
  final String? deviceSource;
  final String? quality;
  final String? missingReason;

  factory WaterMetricPreview.fromJson(Json j) => WaterMetricPreview(
    value: doubleOrNull(j, 'value'),
    locked: boolOf(j, 'locked'),
    readingId: intOrNull(j, 'readingId'),
    measuredAt: dateOrNull(j, 'measuredAt'),
    deviceCode: strOrNull(j, 'deviceCode'),
    deviceSource: strOrNull(j, 'deviceSource'),
    quality: strOrNull(j, 'quality'),
    missingReason: strOrNull(j, 'missingReason'),
  );
}

/// Dữ liệu xem trước form nhật ký chăm sóc từ server.
class CareLogPreview {
  const CareLogPreview({
    required this.batchCode,
    required this.logDate,
    required this.canRecord,
    required this.alreadyLogged,
    this.existingLog,
    this.plannedFeedKg,
    this.feedPhase,
    this.feedPlanNote,
    required this.ph,
    required this.waterTempC,
    required this.salinityPpt,
  });

  final String batchCode;
  final DateTime logDate;
  final bool canRecord;
  final bool alreadyLogged;
  final DailyLog? existingLog;
  final double? plannedFeedKg;
  final String? feedPhase;
  final String? feedPlanNote;
  final WaterMetricPreview ph;
  final WaterMetricPreview waterTempC;
  final WaterMetricPreview salinityPpt;

  bool get hasPlan => plannedFeedKg != null;

  factory CareLogPreview.fromJson(Json j) {
    final existing = asJsonOrNull(j['existingLog']);
    return CareLogPreview(
      batchCode: str(j, 'batchCode'),
      logDate: dateOf(j, 'logDate'),
      canRecord: boolOf(j, 'canRecord'),
      alreadyLogged: boolOf(j, 'alreadyLogged'),
      existingLog: existing == null ? null : DailyLog.fromJson(existing),
      plannedFeedKg: doubleOrNull(j, 'plannedFeedKg'),
      feedPhase: strOrNull(j, 'feedPhase'),
      feedPlanNote: strOrNull(j, 'feedPlanNote'),
      ph: WaterMetricPreview.fromJson(asJsonOrNull(j['ph']) ?? const {}),
      waterTempC: WaterMetricPreview.fromJson(asJsonOrNull(j['waterTempC']) ?? const {}),
      salinityPpt: WaterMetricPreview.fromJson(asJsonOrNull(j['salinityPpt']) ?? const {}),
    );
  }
}

/// Dữ liệu gửi lên POST /api/batches/{code}/production-logs.
/// Chỉ số nước đã có từ cảm biến hợp lệ sẽ khóa (không gửi giá trị, chỉ gửi *ReadingId để kiểm đồng bộ).
class DailyLogInput {
  const DailyLogInput({
    required this.batchCode,
    this.feedMode = 'Actual',
    this.feedKg,
    this.ph,
    this.waterTempC,
    this.salinityPpt,
    this.phReadingId,
    this.waterTempReadingId,
    this.salinityReadingId,
    this.note,
    this.logDate,
  });

  final String batchCode;
  final String feedMode;
  final double? feedKg;
  final double? ph;
  final double? waterTempC;
  final double? salinityPpt;
  final int? phReadingId;
  final int? waterTempReadingId;
  final int? salinityReadingId;
  final String? note;
  final String? logDate;

  Json toJson() => {
    'feedMode': feedMode,
    if (feedKg != null) 'feedKg': feedKg,
    if (ph != null) 'ph': ph,
    if (waterTempC != null) 'waterTempC': waterTempC,
    if (salinityPpt != null) 'salinityPpt': salinityPpt,
    if (phReadingId != null) 'phReadingId': phReadingId,
    if (waterTempReadingId != null) 'waterTempReadingId': waterTempReadingId,
    if (salinityReadingId != null) 'salinityReadingId': salinityReadingId,
    'note': note,
    if (logDate != null) 'logDate': logDate,
  };
}

/// Số đo gần nhất của cảm biến nước, dùng để điền sẵn ba chỉ số nước.
class WaterReading {
  const WaterReading({required this.measuredAt, this.temperatureC, this.salinityPpt, this.ph});
  final DateTime measuredAt;
  final double? temperatureC;
  final double? salinityPpt;
  final double? ph;

  factory WaterReading.fromJson(Json j) => WaterReading(
    measuredAt: dateOf(j, 'measuredAt'),
    temperatureC: doubleOrNull(j, 'temperatureC'),
    salinityPpt: doubleOrNull(j, 'salinityPpt'),
    ph: doubleOrNull(j, 'ph'),
  );
}

abstract interface class CareLogRepository {
  Future<List<CareBatch>> batches();

  /// Các bản đã ghi của hộ nuôi, mới nhất đứng trước.
  Future<Paged<DailyLog>> logs({int page = 1, int pageSize = 30});
  Future<CareLogPreview> preview(String batchCode, {String? logDate});
  Future<DailyLog> submit(DailyLogInput input);

  /// Số đo cảm biến mới nhất trong bảy ngày qua; null khi Lô chưa có cảm biến gửi số.
  Future<WaterReading?> latestWater(String batchCode);
}

class ApiCareLogRepository implements CareLogRepository {
  ApiCareLogRepository(this.dio);
  final Dio dio;

  static String _batch(String code) => '/api/batches/${Uri.encodeComponent(code)}';

  @override
  Future<List<CareBatch>> batches() async {
    final page = await dio.getJson('/api/operators/me/production-batches', query: {'page': 1, 'pageSize': 100});
    return [for (final b in asJsonList(page['items'])) CareBatch.fromJson(b)];
  }

  @override
  Future<Paged<DailyLog>> logs({int page = 1, int pageSize = 30}) async =>
      Paged.fromJson(await dio.getJson('/api/operators/me/production-logs', query: {'page': page, 'pageSize': pageSize}), DailyLog.fromJson);

  @override
  Future<CareLogPreview> preview(String batchCode, {String? logDate}) async => CareLogPreview.fromJson(
    await dio.getJson('${_batch(batchCode)}/production-logs/preview', query: logDate == null ? null : {'logDate': logDate}),
  );

  @override
  Future<DailyLog> submit(DailyLogInput input) async =>
      DailyLog.fromJson(await dio.postJson('${_batch(input.batchCode)}/production-logs', data: input.toJson()));

  @override
  Future<WaterReading?> latestWater(String batchCode) async {
    final readings = await dio.getList('${_batch(batchCode)}/water-readings');
    return readings.isEmpty ? null : WaterReading.fromJson(readings.last);
  }
}

final careLogRepositoryProvider = Provider<CareLogRepository>((ref) => ApiCareLogRepository(ref.watch(dioProvider)));

final careBatchesProvider = FutureProvider.autoDispose<List<CareBatch>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(careLogRepositoryProvider).batches();
}, retry: (_, _) => null);

final careLogsProvider = FutureProvider.autoDispose<Paged<DailyLog>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(careLogRepositoryProvider).logs();
}, retry: (_, _) => null);

final careLogPreviewProvider = FutureProvider.autoDispose.family<CareLogPreview, String>((ref, code) {
  ref.watch(farmAccountProvider);
  return ref.watch(careLogRepositoryProvider).preview(code);
}, retry: (_, _) => null);

/// Số đo cảm biến gần nhất của một Lô. Lỗi tải không chặn việc ghi nhật ký: coi như chưa có số để điền sẵn.
final latestWaterProvider = FutureProvider.autoDispose.family<WaterReading?, String>((ref, code) async {
  ref.watch(farmAccountProvider);
  try {
    return await ref.watch(careLogRepositoryProvider).latestWater(code);
  } catch (_) {
    return null;
  }
}, retry: (_, _) => null);

/// Ghi nhật ký rồi tải lại các danh sách chịu ảnh hưởng, kể cả khi form đã đóng.
final careLogActionsProvider = Provider<CareLogActions>(CareLogActions.new);

class CareLogActions {
  CareLogActions(this._ref);
  final Ref _ref;

  Future<DailyLog> submit(DailyLogInput input) async {
    final log = await _ref.read(careLogRepositoryProvider).submit(input);
    if (_ref.mounted) {
      _ref.invalidate(careBatchesProvider);
      _ref.invalidate(careLogsProvider);
      _ref.invalidate(operatorDashboardProvider);
      _ref.invalidate(alertsProvider);
    }
    return log;
  }
}
