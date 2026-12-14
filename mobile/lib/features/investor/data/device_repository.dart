import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';

/// Ảnh hộp do camera của trại tự gửi. Đây là ảnh theo dõi, không phải bằng chứng đã thẩm định.
class DeviceImage {
  const DeviceImage({
    required this.id,
    required this.slotCode,
    required this.capturedAt,
    this.crabDetected,
  });
  final int id;
  final String slotCode;
  final DateTime capturedAt;
  final bool? crabDetected;

  String get filePath => '/api/device-images/$id/file';

  factory DeviceImage.fromJson(Json j) => DeviceImage(
    id: intOf(j, 'deviceImageId'),
    slotCode: str(j, 'slotCode'),
    capturedAt: dateOf(j, 'capturedAt'),
    crabDetected: j['crabDetected'] as bool?,
  );
}

class WaterReadingPoint {
  const WaterReadingPoint({
    required this.measuredAt,
    this.temperatureC,
    this.salinityPpt,
    this.ph,
    this.quality,
  });

  final DateTime measuredAt;
  final double? temperatureC;
  final double? salinityPpt;
  final double? ph;
  final String? quality;

  factory WaterReadingPoint.fromJson(Json j) => WaterReadingPoint(
    measuredAt: dateOf(j, 'measuredAt'),
    temperatureC: doubleOrNull(j, 'temperatureC'),
    salinityPpt: doubleOrNull(j, 'salinityPpt'),
    ph: doubleOrNull(j, 'ph'),
    quality: strOrNull(j, 'quality'),
  );
}

abstract interface class DeviceRepository {
  Future<List<DeviceImage>> latestBoxImages(String batchCode);
  Future<List<DeviceImage>> boxImageHistory(
    String batchCode,
    String slotCode,
  ) => throw UnimplementedError();
  Future<List<WaterReadingPoint>> waterReadings(
    String batchCode, {
    int days = 7,
  }) => throw UnimplementedError();
}

class ApiDeviceRepository implements DeviceRepository {
  ApiDeviceRepository(this._dio);
  final Dio _dio;

  @override
  Future<List<DeviceImage>> latestBoxImages(String batchCode) async {
    final rows = await _dio.getList(
      '/api/batches/${Uri.encodeComponent(batchCode)}/device-images',
    );
    final latest = <String, DeviceImage>{};
    for (final row in rows) {
      final image = DeviceImage.fromJson(row);
      latest.putIfAbsent(image.slotCode, () => image);
    }
    return latest.values.toList()
      ..sort((a, b) => a.slotCode.compareTo(b.slotCode));
  }

  @override
  Future<List<DeviceImage>> boxImageHistory(
    String batchCode,
    String slotCode,
  ) async {
    final rows = await _dio.getList(
      '/api/batches/${Uri.encodeComponent(batchCode)}/device-images',
      query: {'slotCode': slotCode},
    );
    return [for (final r in rows) DeviceImage.fromJson(r)];
  }

  @override
  Future<List<WaterReadingPoint>> waterReadings(
    String batchCode, {
    int days = 7,
  }) async {
    final from = days > 7
        ? DateTime.now()
              .subtract(Duration(days: days))
              .toUtc()
              .toIso8601String()
        : null;
    final rows = await _dio.getList(
      '/api/batches/${Uri.encodeComponent(batchCode)}/water-readings',
      query: {'from': ?from},
    );
    return [for (final r in rows) WaterReadingPoint.fromJson(r)];
  }
}

final deviceRepositoryProvider = Provider<DeviceRepository>(
  (ref) => ApiDeviceRepository(ref.watch(dioProvider)),
);

final boxImagesProvider = FutureProvider.autoDispose.family<List<DeviceImage>, String>((
  ref,
  code,
) {
  ref.watch(sessionProvider.select((s) => s.user?.userId));
  return ref.watch(deviceRepositoryProvider).latestBoxImages(code);
}, retry: (_, _) => null);

final boxImageHistoryProvider = FutureProvider.autoDispose
    .family<List<DeviceImage>, ({String code, String slotCode})>((ref, args) {
      ref.watch(sessionProvider.select((s) => s.user?.userId));
      return ref
          .watch(deviceRepositoryProvider)
          .boxImageHistory(args.code, args.slotCode);
    }, retry: (_, _) => null);

final waterReadingsProvider = FutureProvider.autoDispose
    .family<List<WaterReadingPoint>, ({String code, int days})>((ref, args) {
      ref.watch(sessionProvider.select((s) => s.user?.userId));
      return ref
          .watch(deviceRepositoryProvider)
          .waterReadings(args.code, days: args.days);
    }, retry: (_, _) => null);
