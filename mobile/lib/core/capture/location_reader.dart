import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:geolocator/geolocator.dart';

/// Một lần đọc vị trí của máy, gửi kèm lúc điểm danh. Máy chủ tự so với điểm hẹn và quyết định đạt hay không.
class LocationSample {
  const LocationSample({required this.latitude, required this.longitude, required this.accuracyM, required this.sampledAt});
  final double latitude;
  final double longitude;
  final double accuracyM;
  final DateTime sampledAt;
}

/// Đọc vị trí đúng một lần khi người dùng bấm, không theo dõi liên tục. Test thay bằng bản giả qua [locationReaderProvider].
abstract interface class LocationReader {
  /// null khi GPS tắt, chưa cấp quyền hoặc không đọc được; máy chủ khi đó trả lý do để người dùng biết.
  Future<LocationSample?> read();
}

class DeviceLocationReader implements LocationReader {
  @override
  Future<LocationSample?> read() async {
    try {
      if (!await Geolocator.isLocationServiceEnabled()) return null;
      var permission = await Geolocator.checkPermission();
      if (permission == LocationPermission.denied) permission = await Geolocator.requestPermission();
      if (permission == LocationPermission.denied || permission == LocationPermission.deniedForever) return null;
      final p = await Geolocator.getCurrentPosition(
        locationSettings: const LocationSettings(accuracy: LocationAccuracy.high, timeLimit: Duration(seconds: 15)),
      );
      return LocationSample(
        latitude: double.parse(p.latitude.toStringAsFixed(6)),
        longitude: double.parse(p.longitude.toStringAsFixed(6)),
        accuracyM: p.accuracy.roundToDouble(),
        sampledAt: p.timestamp.toUtc(),
      );
    } catch (_) {
      return null;
    }
  }
}

final locationReaderProvider = Provider<LocationReader>((ref) => DeviceLocationReader());
