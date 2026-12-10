import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';

class PartySite {
  const PartySite({
    required this.siteId,
    required this.siteType,
    required this.name,
    required this.addressLine,
    this.province,
    this.latitude,
    this.longitude,
    this.contactName,
    this.contactPhone,
    this.isDefault = false,
    this.deliveryPinConfirmed = false,
  });

  final int siteId;
  final String siteType; // DeliveryAddress | Farm | Station | Warehouse
  final String name;
  final String addressLine;
  final String? province;
  final double? latitude;
  final double? longitude;
  final String? contactName;
  final String? contactPhone;
  final bool isDefault;
  final bool deliveryPinConfirmed;

  factory PartySite.fromJson(Json j) => PartySite(
    siteId: intOf(j, 'siteId'),
    siteType: str(j, 'siteType', 'DeliveryAddress'),
    name: str(j, 'name'),
    addressLine: str(j, 'addressLine'),
    province: strOrNull(j, 'province'),
    latitude: doubleOrNull(j, 'latitude'),
    longitude: doubleOrNull(j, 'longitude'),
    contactName: strOrNull(j, 'contactName'),
    contactPhone: strOrNull(j, 'contactPhone'),
    isDefault: boolOf(j, 'isDefault'),
    deliveryPinConfirmed: boolOf(j, 'deliveryPinConfirmed'),
  );
}

class SitesRepository {
  SitesRepository(this._dio);
  final Dio _dio;

  Future<List<PartySite>> list({String? siteType}) async => [
    for (final s in await _dio.getList(
      '/api/me/sites',
      query: {'siteType': ?siteType},
    ))
      PartySite.fromJson(s),
  ];

  Future<PartySite> create({
    String siteType = 'DeliveryAddress',
    required String name,
    required String addressLine,
    String? province,
    double? latitude,
    double? longitude,
    String? contactName,
    String? contactPhone,
    bool isDefault = false,
    bool deliveryPinConfirmed = false,
  }) async {
    final res = await _dio.postJson(
      '/api/me/sites',
      data: {
        'siteType': siteType,
        'name': name.trim(),
        'addressLine': addressLine.trim(),
        'province': province?.trim().isEmpty == true ? null : province?.trim(),
        'latitude': latitude,
        'longitude': longitude,
        'contactName': contactName?.trim().isEmpty == true
            ? null
            : contactName?.trim(),
        'contactPhone': contactPhone?.trim().isEmpty == true
            ? null
            : contactPhone?.trim(),
        'isDefault': isDefault,
        if (deliveryPinConfirmed) 'deliveryPinConfirmed': true,
      },
    );
    return PartySite.fromJson(res);
  }

  Future<PartySite> update(
    int siteId, {
    String siteType = 'DeliveryAddress',
    required String name,
    required String addressLine,
    String? province,
    double? latitude,
    double? longitude,
    String? contactName,
    String? contactPhone,
    bool isDefault = false,
    bool deliveryPinConfirmed = false,
  }) async {
    final res = await _dio.putJson(
      '/api/me/sites/$siteId',
      data: {
        'siteType': siteType,
        'name': name.trim(),
        'addressLine': addressLine.trim(),
        'province': province?.trim().isEmpty == true ? null : province?.trim(),
        'latitude': latitude,
        'longitude': longitude,
        'contactName': contactName?.trim().isEmpty == true
            ? null
            : contactName?.trim(),
        'contactPhone': contactPhone?.trim().isEmpty == true
            ? null
            : contactPhone?.trim(),
        'isDefault': isDefault,
        if (deliveryPinConfirmed) 'deliveryPinConfirmed': true,
      },
    );
    return PartySite.fromJson(res);
  }

  Future<void> remove(int siteId) async {
    await _dio.delete<void>('/api/me/sites/$siteId');
  }
}

final sitesRepositoryProvider = Provider(
  (ref) => SitesRepository(ref.watch(dioProvider)),
);

final mySitesProvider = FutureProvider.autoDispose.family<List<PartySite>, String?>((
  ref,
  siteType,
) {
  ref.watch(sessionProvider.select((s) => s.token));
  return ref.watch(sitesRepositoryProvider).list(siteType: siteType);
}, retry: (_, _) => null);
