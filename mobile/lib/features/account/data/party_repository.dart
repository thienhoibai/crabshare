import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';

class PartyInfo {
  const PartyInfo({
    required this.partyId,
    required this.legalName,
    required this.partyType,
    required this.verificationStatus,
    this.registrationNo,
    this.representative,
    this.phone,
    this.rejectReason,
    this.legalDossierVerified = false,
    this.customerType,
  });

  final int partyId;
  final String legalName;
  final String partyType; // Individual | Household | Company
  final String verificationStatus; // Unverified | Pending | Verified | Rejected
  final String? registrationNo;
  final String? representative;
  final String? phone;
  final String? rejectReason;
  final bool legalDossierVerified;
  final String? customerType;

  bool get isOrganization => partyType != 'Individual';

  factory PartyInfo.fromJson(Json j) => PartyInfo(
    partyId: intOf(j, 'partyId'),
    legalName: str(j, 'legalName'),
    partyType: str(j, 'partyType', 'Individual'),
    verificationStatus: str(j, 'verificationStatus', 'Unverified'),
    registrationNo: strOrNull(j, 'registrationNo'),
    representative: strOrNull(j, 'representative'),
    phone: strOrNull(j, 'phone'),
    rejectReason: strOrNull(j, 'rejectReason'),
    legalDossierVerified: boolOf(j, 'legalDossierVerified'),
    customerType: strOrNull(j, 'customerType'),
  );
}

class PartyDocumentInfo {
  const PartyDocumentInfo({
    required this.documentId,
    required this.docType,
    required this.contentType,
    required this.uploadedAt,
    this.note,
  });

  final int documentId;
  final String docType;
  final String contentType;
  final DateTime uploadedAt;
  final String? note;

  factory PartyDocumentInfo.fromJson(Json j) => PartyDocumentInfo(
    documentId: intOf(j, 'documentId'),
    docType: str(j, 'docType'),
    contentType: str(j, 'contentType'),
    uploadedAt: dateOf(j, 'uploadedAt'),
    note: strOrNull(j, 'note'),
  );
}

class PartyRepository {
  PartyRepository(this._dio);
  final Dio _dio;

  Future<PartyInfo> fetch() async =>
      PartyInfo.fromJson(await _dio.getJson('/api/me/party'));

  Future<PartyInfo> update({
    required String legalName,
    required String partyType,
    String? registrationNo,
    String? representative,
    String? phone,
    String? customerType,
    bool completeCustomerProfile = false,
  }) async {
    final res = await _dio.putJson(
      '/api/me/party',
      data: {
        'legalName': legalName.trim(),
        'partyType': partyType,
        'registrationNo': (registrationNo?.trim().isEmpty ?? true)
            ? null
            : registrationNo!.trim(),
        'representative': partyType != 'Individual'
            ? ((representative?.trim().isEmpty ?? true)
                  ? null
                  : representative!.trim())
            : null,
        'phone': (phone?.trim().isEmpty ?? true) ? null : phone!.trim(),
        if (customerType != null && customerType.isNotEmpty)
          'customerType': customerType,
        if (completeCustomerProfile) 'completeCustomerProfile': true,
      },
    );
    return PartyInfo.fromJson(res);
  }

  Future<List<PartyDocumentInfo>> documents() async => [
    for (final d in await _dio.getList('/api/me/party/documents'))
      PartyDocumentInfo.fromJson(d),
  ];

  Future<PartyDocumentInfo> uploadDocument({
    required String docType,
    required Uint8List bytes,
    required String fileName,
    String note = '',
  }) async {
    final form = FormData.fromMap({
      'DocType': docType,
      'Note': note.trim(),
      'File': MultipartFile.fromBytes(bytes, filename: fileName),
    });
    final res = await _dio.post<Map<String, dynamic>>(
      '/api/me/party/documents',
      data: form,
      options: Options(
        sendTimeout: const Duration(seconds: 60),
        receiveTimeout: const Duration(seconds: 60),
      ),
    );
    return PartyDocumentInfo.fromJson(res.data!);
  }

  Future<void> deleteDocument(int documentId) async {
    await _dio.delete<void>('/api/me/party/documents/$documentId');
  }
}

final partyRepositoryProvider = Provider(
  (ref) => PartyRepository(ref.watch(dioProvider)),
);

final myPartyProvider = FutureProvider.autoDispose<PartyInfo>((ref) {
  ref.watch(sessionProvider.select((s) => s.token));
  return ref.watch(partyRepositoryProvider).fetch();
}, retry: (_, _) => null);

final myPartyDocumentsProvider = FutureProvider.autoDispose<List<PartyDocumentInfo>>((
  ref,
) {
  ref.watch(sessionProvider.select((s) => s.token));
  return ref.watch(partyRepositoryProvider).documents();
}, retry: (_, _) => null);
