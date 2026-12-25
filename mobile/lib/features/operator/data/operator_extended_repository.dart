import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../shared/survival.dart';
import '../../account/data/payout_repository.dart';
import '../../investor/data/device_repository.dart';
import '../../investor/data/settlement_repository.dart';
import '../batches/ras_batch_model.dart';
import 'operator_extended_models.dart';
import 'operator_repository.dart';

/// Kho lưu trữ API mở rộng cho toàn bộ các tính năng Cổng Hộ nuôi đã đồng bộ từ Web.
abstract interface class OperatorExtendedRepository {
  // Hồ sơ, Đối tác, Thành viên, Bên liên quan
  Future<OperatorProfile?> myProfile();
  Future<OperatorProfile> createProfile({
    String partyType = 'Household',
    required String legalName,
    required String taxCode,
    String? businessRegNo,
    required String farmAddress,
    double? farmLatitude,
    double? farmLongitude,
  });
  Future<OperatorProfile> updateProfile({
    String partyType = 'Household',
    required String legalName,
    required String taxCode,
    String? businessRegNo,
    required String farmAddress,
    double? farmLatitude,
    double? farmLongitude,
  });
  Future<int> uploadFarmPhoto(Uint8List bytes, String fileName);
  Future<void> deleteFarmPhoto(int photoId);
  Future<OperatorProfile> submitProfile();
  Future<OperatorProfile> appealSuspension(String reason);

  Future<List<DirectoryParty>> partyDirectory({required String roleType, String search = ''});
  Future<DirectoryParty> recordExternalParty({
    required String legalName,
    required String partyType,
    String? registrationNo,
    String? representative,
    required String phone,
    required String roleType,
  });
  Future<List<OperatorMemberItem>> members();
  Future<List<RelatedPartyItem>> relatedParties();
  Future<RelatedPartyItem> addRelatedParty({
    required String fullName,
    required String relation,
    required String idNumber,
    String? linkedPartyCode,
  });
  Future<void> deleteRelatedParty(int id);

  // Hộp nuôi của trại
  Future<Paged<FarmBoxItem>> farmBoxes({int page = 1, int pageSize = 100, String status = '', String search = '', String batchCode = ''});
  Future<BoxLayoutModel> boxLayout({String? batchCode});
  Future<({int created, int total, String layoutVersion})> wizardBoxes(Map<String, dynamic> body);
  Future<void> renameRack({required String rowCode, required int rackNo, String? rackName, String? expectedLayoutVersion});
  Future<FarmBoxItem> createBox({required String slotCode, String? rowCode, int? rackNo, int? tierNo, int? columnNo});
  Future<({int created, String from, String to})> createBoxRange({required int from, required int to, int width = 4});
  Future<FarmBoxItem> updateBoxStatus(String slotCode, String status);

  // Nguồn cua & Phiếu nhận hàng
  Future<List<ProcurementOrderItem>> procurementOrders(String batchCode);
  Future<SourcingConfirmPreviewModel> sourcingPreview(String batchCode);
  Future<ProcurementOrderItem> confirmProcurementOrder(
    String batchCode, {
    required int termsVersion,
    String? scheduledSlotCode,
    int? siteId,
    String? idempotencyKey,
  });
  Future<ScheduleSlotsResult> scheduleSlots(String poNo, {String? date});
  Future<ProcurementOrderItem> scheduleOrder(
    String poNo, {
    required String scheduledDate,
    required String scheduledSlotCode,
    int? siteId,
    int? expectedScheduleVersion,
    String? reasonCode,
    String? reason,
    String? delayReason,
    String? idempotencyKey,
  });
  Future<ProcurementOrderItem> retryAssignPoQc(String poNo);
  Future<ProcurementOrderItem> cancelPendingReschedule(String poNo);
  Future<int> requestProcurementCase(
    String poNo, {
    required String kind,
    required String reason,
    required int version,
    int? supplierId,
    int? pricePerKg,
    String? validUntil,
    int? evidenceId,
    bool acceptOverrun = false,
    bool extend = false,
    String? idempotencyKey,
  });
  Future<int> supplementProcurementCase(
    String poNo, {
    required String action,
    required String reason,
    required int version,
    int? evidenceId,
    String? idempotencyKey,
  });
  Future<List<Json>> myRestrictions();
  Future<ProcurementOrderItem> reportScheduleIncident(
    String poNo, {
    required String incidentKind,
    required String reason,
  });
  Future<BatchSupplierPayablesModel> supplierPayablesSummary(String batchCode);
  Future<SupplierAccountModel> supplierAccount(String batchCode);
  Future<SupplierAccountModel> saveSupplierAccount(String batchCode, PayoutInput input);
  Future<ProcurementOrderItem> createProcurementOrder(
    String batchCode, {
    required int supplierPartyId,
    required String orderedOn,
    required String agreedSpec,
    required int quantity,
    required int unitPrice,
    int? creditDays,
    String? agreementRef,
    String? priceVarianceReason,
    int? minWeightG,
    int? maxWeightG,
  });
  Future<ProcurementOrderItem> closeProcurementOrder(String poNo, {String? reason});
  Future<List<GoodsReceiptItem>> goodsReceipts(String batchCode);
  Future<GoodsReceiptItem> goodsReceipt(String receiptNo);
  Future<GoodsReceiptItem> createGoodsReceipt(
    String poNo, {
    String? lotCode,
    required String originRegion,
    required String harvestedOn,
    required String declaredSpecies,
    required int declaredCount,
    double? declaredWeightKg,
    int? siteId,
    String? handoverRef,
    String? note,
    String inspectionMode = 'OnSite',
    bool cancelExistingOnSiteSchedule = false,
    String? idempotencyKey,
  });
  Future<RemoteIntakeQuotaItem> remoteIntakeQuota(String batchCode);
  Future<({double weightG, String? weightReadingToken, String? stationCode})> operatorCaptureWeight(String receiptNo);
  Future<void> recordRemoteIntake(String receiptNo, Map<String, dynamic> body);
  Future<GoodsReceiptItem> submitRemoteReceipt(
    String receiptNo, {
    int? confirmedDeliveredCount,
    String? shortDeliveryReason,
    int? expectedSubmissionVersion,
  });
  Future<GoodsReceiptItem> cancelReceipt(String receiptNo, {String? reason});

  // Thiết bị, Nước, Ngưỡng, Camera & GradeAI Station
  Future<List<OperatorDeviceItem>> devices();
  Future<ProductionThresholdState> thresholds(String batchCode);
  Future<void> saveThresholds(
    String batchCode, {
    required int expectedVersionNo,
    required double phMin,
    required double phMax,
    required double waterTempMinC,
    required double waterTempMaxC,
    required double salinityMinPpt,
    required double salinityMaxPpt,
  });
  Future<void> sendDeviceCommand(String deviceCode, {required String commandType, String? boxCode, String? reason});
  Future<void> recordCalibration(String deviceCode, {required String kind, DateTime? performedAt, double? errorG, String? note});
  Future<List<DeviceImage>> deviceImages(String batchCode, {String slotCode = ''});
  Future<List<WaterReadingPoint>> waterReadings(String batchCode, {required DateTime from});

  Future<StationRuntimeReport> stationState(String deviceCode);
  Future<StationWorkState> stationWork(String deviceCode);
  Future<void> setStationWork(String deviceCode, {String? expectedId, String? mode, String? reference});
  Future<OperatorDeviceItem> updateDeviceSchedule(String deviceCode, {required bool enabled, required List<String> times});
  Future<BatchDetailModel> createGradingTestBatch();
  /// Gắn số cho cua của Lô và trả mã Lô dùng trên trạm. [prefix] null thì máy chủ cấp mã cho Lô.
  Future<String> assignGradeAiLabels(String batchCode, {String? prefix, required List<({String crabCode, int crabNumber})> labels});
  Future<void> openGradeAiSession({
    String? crabCode,
    required String batchCode,
    required String gradeAiPrefix,
    required int crabNumber,
    required String stationCode,
  });
  Future<StationCommandStatus?> startStatus(String deviceCode, String sessionNo);
  Future<StationCommandStatus> triggerStationStart(String deviceCode, String sessionNo);
  Future<StationCommandStatus?> wifiStatus(String deviceCode);
  Future<StationCommandStatus> saveStationWifi(String deviceCode, {required String ssid, required String password});

  // Đơn đặt trước, Báo giá giao xa, Khiếu nại, Bán trực tiếp
  Future<Paged<OperatorPreorderItem>> preorders({String batchCode = '', int page = 1, int pageSize = 50});
  Future<List<DeliveryQuoteRequestItem>> deliveryQuotes();
  Future<DeliveryQuoteRequestItem> decideDeliveryQuote(
    int quoteId, {
    required bool accept,
    required String terms,
    List<({int seq, int deliveryFee})>? fees,
  });
  Future<List<OperatorClaimItem>> claims();
  Future<OperatorClaimItem> claimDetail(String claimNo);
  Future<OperatorClaimItem> respondClaim(String claimNo, {required bool accept, required String response, double? refundKg});

  Future<List<SellableCrabItem>> sellableCrabs(String batchCode);
  Future<List<DirectSaleItem>> directSales(String batchCode);
  Future<DirectSaleItem> directSaleDetail(String orderNo);
  Future<DirectSaleItem> createInvoicedSale(
    String batchCode, {
    required String saleReason,
    required String buyerName,
    String? buyerPhone,
    required List<String> crabCodes,
    required double kg,
    required int pricePerKg,
    String? sourceOrderNo,
  });
  Future<DirectSaleItem> createFinalOrder(String batchCode, {required double kg, required int pricePerKg});
  Future<DirectSaleItem> cancelDirectSale(String orderNo, {required String reason});

  // Giải ngân, Hợp đồng, Quyết toán, Chi phí, Biểu quyết, Thăm trại
  Future<List<MilestoneTrancheItem>> tranches();
  Future<MilestoneTrancheItem> requestTranche(String batchCode, int trancheNo, {String? explanationNote});
  Future<List<OperatorContractSummary>> contracts();
  Future<List<OperatorSettlementSummary>> settlements();
  Future<SettlementStatement> settlementDetail(int id);
  Future<BatchMoneySummary> moneySummary(String batchCode);
  Future<int> recordActualCost(
    String batchCode, {
    required int costItemId,
    required int amount,
    required String incurredOn,
    required String documentRef,
    String? note,
  });
  Future<List<OperatorDecisionItem>> decisions(String batchCode);
  Future<OperatorDecisionItem> proposeDecision(
    String batchCode, {
    required String kind,
    required String proposal,
    required int votingHours,
    int? incidentAlertId,
    int? incidentEvidenceId,
    String? idempotencyKey,
  });
  Future<SurvivalStatus> survivalStatus(String batchCode);
  Future<List<SiteVisitItem>> siteVisits(String batchCode);
  Future<List<SettlementConditionItem>> settlementReadiness(String batchCode);

  // Soạn Lô P
  Future<Map<String, double>> publicParameters();
  Future<List<SpecOption>> specs(String crabType);
  Future<BatchDetailModel> batchDetail(String batchCode);
  Future<BatchDetailModel> createBatch(Map<String, dynamic> body);
  Future<BatchDetailModel> updateBatch(String batchCode, Map<String, dynamic> body);
  Future<BatchDetailModel> saveCostPlan(String batchCode, Map<String, dynamic> body);
  Future<BatchDetailModel> uploadSupplierAgreementProof(
    String batchCode, {
    required Uint8List bytes,
    required String fileName,
    String? priceValidUntil,
    String? note,
  });
  Future<BatchDetailModel> submitBatch(
    String batchCode, {
    int? termsVersion,
    bool? supplierTermsConfirmed,
    String? contractReadVersion,
  });
  Future<BatchDetailModel> cancelBatch(String batchCode, String reason);
  Future<ContractPreviewContent> contractPreviewContent(String batchCode);
  Future<CostNormConfig> costNorms();
}

final operatorExtendedRepositoryProvider = Provider<OperatorExtendedRepository>(
  (ref) => ApiOperatorExtendedRepository(ref.watch(dioProvider)),
);

class ApiOperatorExtendedRepository implements OperatorExtendedRepository {
  ApiOperatorExtendedRepository(this.dio);
  final Dio dio;

  static String _b(String code) => '/api/batches/${Uri.encodeComponent(code)}';
  static String _d(String code) => '/api/devices/${Uri.encodeComponent(code)}';
  static String _opD(String code) => '/api/operators/me/devices/${Uri.encodeComponent(code)}';

  @override
  Future<OperatorProfile?> myProfile() async {
    try {
      return OperatorProfile.fromJson(await dio.getJson('/api/operators/me'));
    } on DioException catch (e) {
      if (e.response?.statusCode == 404) return null;
      rethrow;
    }
  }

  @override
  Future<OperatorProfile> createProfile({
    String partyType = 'Household',
    required String legalName,
    required String taxCode,
    String? businessRegNo,
    required String farmAddress,
    double? farmLatitude,
    double? farmLongitude,
  }) async => OperatorProfile.fromJson(
    await dio.postJson(
      '/api/operators',
      data: {
        'partyType': partyType,
        'legalName': legalName,
        'taxCode': taxCode,
        'businessRegNo': partyType == 'Company' ? taxCode : businessRegNo,
        'farmAddress': farmAddress,
        'farmLatitude': ?farmLatitude,
        'farmLongitude': ?farmLongitude,
      },
    ),
  );

  @override
  Future<OperatorProfile> updateProfile({
    String partyType = 'Household',
    required String legalName,
    required String taxCode,
    String? businessRegNo,
    required String farmAddress,
    double? farmLatitude,
    double? farmLongitude,
  }) async => OperatorProfile.fromJson(
    await dio.putJson(
      '/api/operators/me',
      data: {
        'partyType': partyType,
        'legalName': legalName,
        'taxCode': taxCode,
        'businessRegNo': partyType == 'Company' ? taxCode : businessRegNo,
        'farmAddress': farmAddress,
        'farmLatitude': ?farmLatitude,
        'farmLongitude': ?farmLongitude,
      },
    ),
  );

  @override
  Future<int> uploadFarmPhoto(Uint8List bytes, String fileName) async {
    final form = FormData.fromMap({
      'file': MultipartFile.fromBytes(bytes, filename: fileName),
    });
    final res = await dio.post<Map<String, dynamic>>(
      '/api/operators/me/farm-photos',
      data: form,
      options: Options(sendTimeout: const Duration(seconds: 60)),
    );
    return intOf(res.data!, 'photoId');
  }

  @override
  Future<void> deleteFarmPhoto(int photoId) async {
    await dio.delete<void>('/api/operators/me/farm-photos/$photoId');
  }

  @override
  Future<OperatorProfile> submitProfile() async => OperatorProfile.fromJson(await dio.postJson('/api/operators/me/submit'));

  @override
  Future<OperatorProfile> appealSuspension(String reason) async =>
      OperatorProfile.fromJson(await dio.postJson('/api/operators/me/appeal', data: {'reason': reason}));

  @override
  Future<List<DirectoryParty>> partyDirectory({required String roleType, String search = ''}) async => [
    for (final j in await dio.getList('/api/parties/directory', query: {'roleType': roleType, if (search.isNotEmpty) 'search': search}))
      DirectoryParty.fromJson(j),
  ];

  @override
  Future<DirectoryParty> recordExternalParty({
    required String legalName,
    required String partyType,
    String? registrationNo,
    String? representative,
    required String phone,
    required String roleType,
  }) async => DirectoryParty.fromJson(
    await dio.postJson(
      '/api/parties/external',
      data: {
        'legalName': legalName,
        'partyType': partyType,
        'registrationNo': ?registrationNo,
        'representative': ?representative,
        'phone': phone,
        'roleType': roleType,
      },
    ),
  );

  @override
  Future<List<OperatorMemberItem>> members() async => [
    for (final j in await dio.getList('/api/operators/me/members')) OperatorMemberItem.fromJson(j),
  ];

  @override
  Future<List<RelatedPartyItem>> relatedParties() async => [
    for (final j in await dio.getList('/api/me/related-parties')) RelatedPartyItem.fromJson(j),
  ];

  @override
  Future<RelatedPartyItem> addRelatedParty({
    required String fullName,
    required String relation,
    required String idNumber,
    String? linkedPartyCode,
  }) async => RelatedPartyItem.fromJson(
    await dio.postJson(
      '/api/me/related-parties',
      data: {'fullName': fullName, 'relation': relation, 'idNumber': idNumber, 'linkedPartyCode': ?linkedPartyCode},
    ),
  );

  @override
  Future<void> deleteRelatedParty(int id) async => dio.delete<void>('/api/me/related-parties/$id');

  @override
  Future<Paged<FarmBoxItem>> farmBoxes({int page = 1, int pageSize = 100, String status = '', String search = '', String batchCode = ''}) async {
    final j = await dio.getJson(
      '/api/boxes',
      query: {
        'page': page,
        'pageSize': pageSize,
        if (status.isNotEmpty) 'status': status,
        if (search.isNotEmpty) 'search': search,
        if (batchCode.isNotEmpty) 'batchCode': batchCode,
      },
    );
    return Paged.fromJson(j, FarmBoxItem.fromJson);
  }

  @override
  Future<BoxLayoutModel> boxLayout({String? batchCode}) async => BoxLayoutModel.fromJson(
    await dio.getJson('/api/boxes/layout', query: {if (batchCode != null && batchCode.isNotEmpty) 'batchCode': batchCode}),
  );

  @override
  Future<({int created, int total, String layoutVersion})> wizardBoxes(Map<String, dynamic> body) async {
    final j = await dio.postJson('/api/boxes/wizard', data: body);
    return (created: intOf(j, 'created'), total: intOf(j, 'total'), layoutVersion: str(j, 'layoutVersion'));
  }

  @override
  Future<void> renameRack({required String rowCode, required int rackNo, String? rackName, String? expectedLayoutVersion}) async {
    await dio.patch<dynamic>(
      '/api/boxes/racks/rename',
      data: {'rowCode': rowCode, 'rackNo': rackNo, 'rackName': ?rackName, 'expectedLayoutVersion': ?expectedLayoutVersion},
    );
  }

  @override
  Future<FarmBoxItem> createBox({required String slotCode, String? rowCode, int? rackNo, int? tierNo, int? columnNo}) async => FarmBoxItem.fromJson(
    await dio.postJson(
      '/api/boxes',
      data: {'slotCode': slotCode, 'rowCode': ?rowCode, 'rackNo': ?rackNo, 'tierNo': ?tierNo, 'columnNo': ?columnNo},
    ),
  );

  @override
  Future<({int created, String from, String to})> createBoxRange({required int from, required int to, int width = 4}) async {
    final j = await dio.postJson('/api/boxes/range', data: {'from': from, 'to': to, 'width': width});
    return (created: intOf(j, 'created'), from: str(j, 'from'), to: str(j, 'to'));
  }

  @override
  Future<FarmBoxItem> updateBoxStatus(String slotCode, String status) async {
    final res = await dio.patch<dynamic>('/api/boxes/${Uri.encodeComponent(slotCode)}', data: {'status': status});
    return FarmBoxItem.fromJson(asJson(res.data));
  }

  @override
  Future<List<ProcurementOrderItem>> procurementOrders(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/procurement-orders')) ProcurementOrderItem.fromJson(j),
  ];

  @override
  Future<SourcingConfirmPreviewModel> sourcingPreview(String batchCode) async =>
      SourcingConfirmPreviewModel.fromJson(await dio.getJson('${_b(batchCode)}/sourcing-preview'));

  @override
  Future<ProcurementOrderItem> confirmProcurementOrder(
    String batchCode, {
    required int termsVersion,
    String? scheduledSlotCode,
    int? siteId,
    String? idempotencyKey,
  }) async {
    final res = await dio.post<dynamic>(
      '${_b(batchCode)}/procurement-orders/confirm',
      data: {
        'termsVersion': termsVersion,
        'scheduledSlotCode': ?scheduledSlotCode,
        'siteId': ?siteId,
        'idempotencyKey': ?idempotencyKey,
      },
      options: idempotencyKey == null ? null : Options(headers: {'Idempotency-Key': idempotencyKey}),
    );
    return ProcurementOrderItem.fromJson(asJson(res.data));
  }

  @override
  Future<ScheduleSlotsResult> scheduleSlots(String poNo, {String? date}) async => ScheduleSlotsResult.fromJson(
    await dio.getJson('/api/procurement-orders/${Uri.encodeComponent(poNo)}/schedule-slots', query: {'date': date}),
  );

  @override
  Future<ProcurementOrderItem> scheduleOrder(
    String poNo, {
    required String scheduledDate,
    required String scheduledSlotCode,
    int? siteId,
    int? expectedScheduleVersion,
    String? reasonCode,
    String? reason,
    String? delayReason,
    String? idempotencyKey,
  }) async {
    final res = await dio.post<dynamic>(
      '/api/procurement-orders/${Uri.encodeComponent(poNo)}/schedule',
      data: {
        'scheduledDate': scheduledDate,
        'scheduledSlotCode': scheduledSlotCode,
        'siteId': ?siteId,
        'expectedScheduleVersion': ?expectedScheduleVersion,
        'reasonCode': ?reasonCode,
        'reason': ?reason,
        'delayReason': ?delayReason,
        'idempotencyKey': ?idempotencyKey,
      },
      options: idempotencyKey == null ? null : Options(headers: {'Idempotency-Key': idempotencyKey}),
    );
    return ProcurementOrderItem.fromJson(asJson(res.data));
  }

  @override
  Future<ProcurementOrderItem> retryAssignPoQc(String poNo) async => ProcurementOrderItem.fromJson(
    await dio.postJson('/api/procurement-orders/${Uri.encodeComponent(poNo)}/schedule/retry-assign'),
  );

  @override
  Future<int> requestProcurementCase(
    String poNo, {
    required String kind,
    required String reason,
    required int version,
    int? supplierId,
    int? pricePerKg,
    String? validUntil,
    int? evidenceId,
    bool acceptOverrun = false,
    bool extend = false,
    String? idempotencyKey,
  }) async {
    final res = await dio.post<dynamic>(
      '/api/procurement-orders/${Uri.encodeComponent(poNo)}/cases',
      data: {
        'kind': kind,
        'reason': reason,
        'version': version,
        'supplierId': ?supplierId,
        'pricePerKg': ?pricePerKg,
        'validUntil': ?validUntil,
        'evidenceId': ?evidenceId,
        'acceptOverrun': acceptOverrun,
        'extend': extend,
        'idempotencyKey': ?idempotencyKey,
      },
      options: idempotencyKey == null ? null : Options(headers: {'Idempotency-Key': idempotencyKey}),
    );
    return (res.data as num).toInt();
  }

  @override
  Future<int> supplementProcurementCase(
    String poNo, {
    required String action,
    required String reason,
    required int version,
    int? evidenceId,
    String? idempotencyKey,
  }) async {
    final res = await dio.post<dynamic>(
      '/api/procurement-orders/${Uri.encodeComponent(poNo)}/cases/supplement',
      data: {
        'action': action,
        'reason': reason,
        'version': version,
        'evidenceId': ?evidenceId,
        'idempotencyKey': ?idempotencyKey,
      },
      options: idempotencyKey == null ? null : Options(headers: {'Idempotency-Key': idempotencyKey}),
    );
    return (res.data as num).toInt();
  }

  @override
  Future<List<Json>> myRestrictions() async => await dio.getList('/api/operators/me/restrictions');

  @override
  Future<ProcurementOrderItem> cancelPendingReschedule(String poNo) async => ProcurementOrderItem.fromJson(
    await dio.postJson('/api/procurement-orders/${Uri.encodeComponent(poNo)}/schedule/cancel-pending'),
  );

  @override
  Future<ProcurementOrderItem> reportScheduleIncident(
    String poNo, {
    required String incidentKind,
    required String reason,
  }) async => ProcurementOrderItem.fromJson(
    await dio.postJson(
      '/api/procurement-orders/${Uri.encodeComponent(poNo)}/schedule-incident',
      data: {
        'incidentKind': incidentKind,
        'reason': reason,
      },
    ),
  );

  @override
  Future<BatchSupplierPayablesModel> supplierPayablesSummary(String batchCode) async =>
      BatchSupplierPayablesModel.fromJson(await dio.getJson('${_b(batchCode)}/supplier-payables'));

  @override
  Future<SupplierAccountModel> supplierAccount(String batchCode) async =>
      SupplierAccountModel.fromJson(await dio.getJson('${_b(batchCode)}/supplier-account'));

  @override
  Future<SupplierAccountModel> saveSupplierAccount(String batchCode, PayoutInput input) async =>
      SupplierAccountModel.fromJson(await dio.putJson('${_b(batchCode)}/supplier-account', data: input.toJson()));

  @override
  Future<ProcurementOrderItem> createProcurementOrder(
    String batchCode, {
    required int supplierPartyId,
    required String orderedOn,
    required String agreedSpec,
    required int quantity,
    required int unitPrice,
    int? creditDays,
    String? agreementRef,
    String? priceVarianceReason,
    int? minWeightG,
    int? maxWeightG,
  }) async => ProcurementOrderItem.fromJson(
    await dio.postJson(
      '${_b(batchCode)}/procurement-orders',
      data: {
        'supplierPartyId': supplierPartyId,
        'orderedOn': orderedOn,
        'agreedSpec': agreedSpec,
        'quantity': quantity,
        'unitPrice': unitPrice,
        'creditDays': ?creditDays,
        'agreementRef': ?agreementRef,
        'priceVarianceReason': ?priceVarianceReason,
        'minWeightG': ?minWeightG,
        'maxWeightG': ?maxWeightG,
      },
    ),
  );

  @override
  Future<ProcurementOrderItem> closeProcurementOrder(String poNo, {String? reason}) async =>
      ProcurementOrderItem.fromJson(
        await dio.postJson(
          '/api/procurement-orders/${Uri.encodeComponent(poNo)}/close',
          data: {'reason': ?reason},
        ),
      );

  @override
  Future<List<GoodsReceiptItem>> goodsReceipts(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/goods-receipts')) GoodsReceiptItem.fromJson(j),
  ];

  @override
  Future<GoodsReceiptItem> goodsReceipt(String receiptNo) async =>
      GoodsReceiptItem.fromJson(await dio.getJson('/api/goods-receipts/${Uri.encodeComponent(receiptNo)}'));

  @override
  Future<GoodsReceiptItem> createGoodsReceipt(
    String poNo, {
    String? lotCode,
    required String originRegion,
    required String harvestedOn,
    required String declaredSpecies,
    required int declaredCount,
    double? declaredWeightKg,
    int? siteId,
    String? handoverRef,
    String? note,
    String inspectionMode = 'OnSite',
    bool cancelExistingOnSiteSchedule = false,
    String? idempotencyKey,
  }) async {
    final res = await dio.post<dynamic>(
      '/api/procurement-orders/${Uri.encodeComponent(poNo)}/receipts',
      data: {
        'lotCode': ?lotCode,
        'originRegion': originRegion,
        'harvestedOn': harvestedOn,
        'declaredSpecies': declaredSpecies,
        'declaredCount': declaredCount,
        'declaredWeightKg': ?declaredWeightKg,
        'siteId': ?siteId,
        'handoverRef': ?handoverRef,
        'note': ?note,
        'inspectionMode': inspectionMode,
        if (cancelExistingOnSiteSchedule) 'cancelExistingOnSiteSchedule': true,
        'idempotencyKey': ?idempotencyKey,
      },
      options: idempotencyKey == null ? null : Options(headers: {'Idempotency-Key': idempotencyKey}),
    );
    return GoodsReceiptItem.fromJson(asJson(res.data));
  }

  @override
  Future<RemoteIntakeQuotaItem> remoteIntakeQuota(String batchCode) async =>
      RemoteIntakeQuotaItem.fromJson(await dio.getJson('${_b(batchCode)}/remote-intake-quota'));

  @override
  Future<({double weightG, String? weightReadingToken, String? stationCode})> operatorCaptureWeight(String receiptNo) async {
    final j = await dio.postJson('/api/goods-receipts/${Uri.encodeComponent(receiptNo)}/operator-capture-weight');
    return (
      weightG: doubleOf(j, 'weightG'),
      weightReadingToken: strOrNull(j, 'weightReadingToken'),
      stationCode: strOrNull(j, 'stationCode'),
    );
  }

  @override
  Future<void> recordRemoteIntake(String receiptNo, Map<String, dynamic> body) async {
    await dio.postJson('/api/goods-receipts/${Uri.encodeComponent(receiptNo)}/remote-intake', data: body);
  }

  @override
  Future<GoodsReceiptItem> submitRemoteReceipt(
    String receiptNo, {
    int? confirmedDeliveredCount,
    String? shortDeliveryReason,
    int? expectedSubmissionVersion,
  }) async {
    final hasBody =
        confirmedDeliveredCount != null ||
        (shortDeliveryReason != null && shortDeliveryReason.trim().isNotEmpty) ||
        expectedSubmissionVersion != null;
    return GoodsReceiptItem.fromJson(
      await dio.postJson(
        '/api/goods-receipts/${Uri.encodeComponent(receiptNo)}/submit-remote',
        data: hasBody
            ? {
                'confirmedDeliveredCount': ?confirmedDeliveredCount,
                if (shortDeliveryReason != null && shortDeliveryReason.trim().isNotEmpty)
                  'shortDeliveryReason': shortDeliveryReason.trim(),
                'expectedSubmissionVersion': ?expectedSubmissionVersion,
              }
            : null,
      ),
    );
  }

  @override
  Future<GoodsReceiptItem> cancelReceipt(String receiptNo, {String? reason}) async =>
      GoodsReceiptItem.fromJson(await dio.postJson('/api/goods-receipts/${Uri.encodeComponent(receiptNo)}/cancel', data: {'reason': ?reason}));

  @override
  Future<List<OperatorDeviceItem>> devices() async => [
    for (final j in await dio.getList('/api/operators/me/devices')) OperatorDeviceItem.fromJson(j),
  ];

  @override
  Future<ProductionThresholdState> thresholds(String batchCode) async =>
      ProductionThresholdState.fromJson(await dio.getJson('${_b(batchCode)}/production-thresholds'));

  @override
  Future<void> saveThresholds(
    String batchCode, {
    required int expectedVersionNo,
    required double phMin,
    required double phMax,
    required double waterTempMinC,
    required double waterTempMaxC,
    required double salinityMinPpt,
    required double salinityMaxPpt,
  }) async {
    await dio.putJson(
      '${_b(batchCode)}/production-thresholds',
      data: {
        'expectedVersionNo': expectedVersionNo,
        'phMin': phMin,
        'phMax': phMax,
        'waterTempMinC': waterTempMinC,
        'waterTempMaxC': waterTempMaxC,
        'salinityMinPpt': salinityMinPpt,
        'salinityMaxPpt': salinityMaxPpt,
      },
    );
  }

  @override
  Future<void> sendDeviceCommand(String deviceCode, {required String commandType, String? boxCode, String? reason}) async =>
      dio.postJson('${_d(deviceCode)}/commands', data: {'commandType': commandType, 'boxCode': ?boxCode, 'reason': ?reason});

  @override
  Future<void> recordCalibration(String deviceCode, {required String kind, DateTime? performedAt, double? errorG, String? note}) async => dio.postJson(
    '${_d(deviceCode)}/calibrations',
    data: {'kind': kind, 'performedAt': ?performedAt?.toUtc().toIso8601String(), 'errorG': ?errorG, 'note': ?note},
  );

  @override
  Future<List<DeviceImage>> deviceImages(String batchCode, {String slotCode = ''}) async => [
    for (final j in await dio.getList('${_b(batchCode)}/device-images', query: {if (slotCode.isNotEmpty) 'slotCode': slotCode}))
      DeviceImage.fromJson(j),
  ];

  @override
  Future<List<WaterReadingPoint>> waterReadings(String batchCode, {required DateTime from}) async => [
    for (final j in await dio.getList('${_b(batchCode)}/water-readings', query: {'from': from.toUtc().toIso8601String()}))
      WaterReadingPoint.fromJson(j),
  ];

  @override
  Future<StationRuntimeReport> stationState(String deviceCode) async =>
      StationRuntimeReport.fromJson(await dio.getJson('${_opD(deviceCode)}/station-state'));

  @override
  Future<StationWorkState> stationWork(String deviceCode) async =>
      StationWorkState.fromJson(await dio.getJson('${_opD(deviceCode)}/work'));

  @override
  Future<void> setStationWork(String deviceCode, {String? expectedId, String? mode, String? reference}) async {
    await dio.putJson(
      '${_opD(deviceCode)}/work',
      data: {'expectedId': expectedId, 'mode': mode, 'reference': reference},
    );
  }

  @override
  Future<OperatorDeviceItem> updateDeviceSchedule(String deviceCode, {required bool enabled, required List<String> times}) async =>
      OperatorDeviceItem.fromJson(await dio.putJson('${_d(deviceCode)}/schedule', data: {'enabled': enabled, 'times': times}));

  @override
  Future<BatchDetailModel> createGradingTestBatch() async =>
      BatchDetailModel.fromJson(await dio.postJson('/api/operators/me/grading-test-batch'));

  @override
  Future<String> assignGradeAiLabels(String batchCode, {String? prefix, required List<({String crabCode, int crabNumber})> labels}) async {
    final res = await dio.postJson(
      '${_b(batchCode)}/gradeai-labels',
      data: {
        'prefix': ?prefix,
        'labels': [for (final l in labels) {'crabCode': l.crabCode, 'crabNumber': l.crabNumber}],
      },
    );
    return str(res, 'prefix');
  }

  @override
  Future<void> openGradeAiSession({
    String? crabCode,
    required String batchCode,
    required String gradeAiPrefix,
    required int crabNumber,
    required String stationCode,
  }) async {
    await dio.postJson(
      '/api/measurement-sessions',
      data: {
        'crabCode': ?crabCode,
        'batchCode': batchCode,
        'gradeAiPrefix': gradeAiPrefix,
        'crabNumber': crabNumber,
        'stationCode': stationCode,
        'procedure': 'Station',
      },
    );
  }

  @override
  Future<StationCommandStatus?> startStatus(String deviceCode, String sessionNo) async {
    try {
      final res = await dio.get<dynamic>('${_opD(deviceCode)}/measurement-sessions/${Uri.encodeComponent(sessionNo)}/start');
      if (res.data == null) return null;
      return StationCommandStatus.fromJson(asJson(res.data));
    } on DioException catch (e) {
      if (e.response?.statusCode == 404) return null;
      rethrow;
    }
  }

  @override
  Future<StationCommandStatus> triggerStationStart(String deviceCode, String sessionNo) async =>
      StationCommandStatus.fromJson(await dio.postJson('${_opD(deviceCode)}/measurement-sessions/${Uri.encodeComponent(sessionNo)}/start'));

  @override
  Future<StationCommandStatus?> wifiStatus(String deviceCode) async {
    try {
      final res = await dio.get<dynamic>('${_opD(deviceCode)}/wifi');
      if (res.data == null) return null;
      return StationCommandStatus.fromJson(asJson(res.data));
    } on DioException catch (e) {
      if (e.response?.statusCode == 404) return null;
      rethrow;
    }
  }

  @override
  Future<StationCommandStatus> saveStationWifi(String deviceCode, {required String ssid, required String password}) async =>
      StationCommandStatus.fromJson(await dio.postJson('${_opD(deviceCode)}/wifi', data: {'ssid': ssid, 'password': password}));

  @override
  Future<Paged<OperatorPreorderItem>> preorders({String batchCode = '', int page = 1, int pageSize = 50}) async {
    final j = await dio.getJson(
      '/api/operators/me/preorders',
      query: {if (batchCode.isNotEmpty) 'batchCode': batchCode, 'page': page, 'pageSize': pageSize},
    );
    return Paged.fromJson(j, OperatorPreorderItem.fromJson);
  }

  @override
  Future<List<DeliveryQuoteRequestItem>> deliveryQuotes() async => [
    for (final j in await dio.getList('/api/operators/me/preorder-delivery-quotes')) DeliveryQuoteRequestItem.fromJson(j),
  ];

  @override
  Future<DeliveryQuoteRequestItem> decideDeliveryQuote(
    int quoteId, {
    required bool accept,
    required String terms,
    List<({int seq, int deliveryFee})>? fees,
  }) async => DeliveryQuoteRequestItem.fromJson(
    await dio.postJson(
      '/api/operators/me/preorder-delivery-quotes/$quoteId/decision',
      data: {
        'accept': accept,
        'terms': terms,
        if (fees != null) 'fees': [for (final f in fees) {'seq': f.seq, 'deliveryFee': f.deliveryFee}],
      },
    ),
  );

  @override
  Future<List<OperatorClaimItem>> claims() async => [
    for (final j in await dio.getList('/api/operators/me/claims')) OperatorClaimItem.fromJson(j),
  ];

  @override
  Future<OperatorClaimItem> claimDetail(String claimNo) async =>
      OperatorClaimItem.fromJson(await dio.getJson('/api/claims/${Uri.encodeComponent(claimNo)}'));

  @override
  Future<OperatorClaimItem> respondClaim(String claimNo, {required bool accept, required String response, double? refundKg}) async =>
      OperatorClaimItem.fromJson(
        await dio.postJson(
          '/api/claims/${Uri.encodeComponent(claimNo)}/respond',
          data: {'accept': accept, 'response': response, 'refundKg': ?refundKg},
        ),
      );

  @override
  Future<List<SellableCrabItem>> sellableCrabs(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/sellable-crabs')) SellableCrabItem.fromJson(j),
  ];

  @override
  Future<List<DirectSaleItem>> directSales(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/direct-sales')) DirectSaleItem.fromJson(j),
  ];

  @override
  Future<DirectSaleItem> directSaleDetail(String orderNo) async =>
      DirectSaleItem.fromJson(await dio.getJson('/api/direct-sales/${Uri.encodeComponent(orderNo)}'));

  @override
  Future<DirectSaleItem> createInvoicedSale(
    String batchCode, {
    required String saleReason,
    required String buyerName,
    String? buyerPhone,
    required List<String> crabCodes,
    required double kg,
    required int pricePerKg,
    String? sourceOrderNo,
  }) async => DirectSaleItem.fromJson(
    await dio.postJson(
      '${_b(batchCode)}/invoiced-sales',
      data: {
        'saleReason': saleReason,
        'buyerName': buyerName,
        'buyerPhone': ?buyerPhone,
        'crabCodes': crabCodes,
        'kg': kg,
        'pricePerKg': pricePerKg,
        'sourceOrderNo': ?sourceOrderNo,
      },
    ),
  );

  @override
  Future<DirectSaleItem> createFinalOrder(String batchCode, {required double kg, required int pricePerKg}) async => DirectSaleItem.fromJson(
    await dio.postJson('${_b(batchCode)}/final-order', data: {'kg': kg, 'pricePerKg': pricePerKg}),
  );

  @override
  Future<DirectSaleItem> cancelDirectSale(String orderNo, {required String reason}) async => DirectSaleItem.fromJson(
    await dio.postJson('/api/direct-sales/${Uri.encodeComponent(orderNo)}/cancel', data: {'reason': reason}),
  );

  @override
  Future<List<MilestoneTrancheItem>> tranches() async => [
    for (final j in await dio.getList('/api/operator/tranches')) MilestoneTrancheItem.fromJson(j),
  ];

  @override
  Future<MilestoneTrancheItem> requestTranche(String batchCode, int trancheNo, {String? explanationNote}) async =>
      MilestoneTrancheItem.fromJson(
        await dio.postJson(
          '${_b(batchCode)}/tranches/$trancheNo/request',
          data: explanationNote != null && explanationNote.trim().isNotEmpty
              ? {'explanationNote': explanationNote.trim()}
              : null,
        ),
      );

  @override
  Future<List<OperatorContractSummary>> contracts() async => [
    for (final j in await dio.getList('/api/operator/contracts')) OperatorContractSummary.fromJson(j),
  ];

  @override
  Future<List<OperatorSettlementSummary>> settlements() async => [
    for (final j in await dio.getList('/api/operator/settlements')) OperatorSettlementSummary.fromJson(j),
  ];

  @override
  Future<SettlementStatement> settlementDetail(int id) async =>
      SettlementStatement.fromJson(await dio.getJson('/api/settlements/$id'));

  @override
  Future<BatchMoneySummary> moneySummary(String batchCode) async =>
      BatchMoneySummary.fromJson(await dio.getJson('${_b(batchCode)}/money-summary'));

  @override
  Future<int> recordActualCost(
    String batchCode, {
    required int costItemId,
    required int amount,
    required String incurredOn,
    required String documentRef,
    String? note,
  }) async {
    final j = await dio.postJson(
      '${_b(batchCode)}/actual-costs',
      data: {'costItemId': costItemId, 'amount': amount, 'incurredOn': incurredOn, 'documentRef': documentRef, 'note': ?note},
    );
    return intOf(j, 'costActualId');
  }

  @override
  Future<List<OperatorDecisionItem>> decisions(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/decisions')) OperatorDecisionItem.fromJson(j),
  ];

  @override
  Future<SurvivalStatus> survivalStatus(String batchCode) async =>
      SurvivalStatus.fromJson(await dio.getJson('${_b(batchCode)}/survival-status'));

  @override
  Future<OperatorDecisionItem> proposeDecision(
    String batchCode, {
    required String kind,
    required String proposal,
    required int votingHours,
    int? incidentAlertId,
    int? incidentEvidenceId,
    String? idempotencyKey,
  }) async =>
      OperatorDecisionItem.fromJson(
        await dio.postJson('${_b(batchCode)}/decisions', data: {
          'kind': kind,
          'proposal': proposal,
          'votingHours': votingHours,
          'incidentAlertId': ?incidentAlertId,
          'incidentEvidenceId': ?incidentEvidenceId,
          'idempotencyKey': ?idempotencyKey,
        }),
      );

  @override
  Future<List<SiteVisitItem>> siteVisits(String batchCode) async => [
    for (final j in await dio.getList('${_b(batchCode)}/site-visits')) SiteVisitItem.fromJson(j),
  ];

  @override
  Future<List<SettlementConditionItem>> settlementReadiness(String batchCode) async {
    final j = await dio.getJson('${_b(batchCode)}/settlement-readiness');
    return [for (final c in asJsonList(j['conditions'])) SettlementConditionItem.fromJson(c)];
  }

  @override
  Future<List<SpecOption>> specs(String crabType) async => [
    for (final j in await dio.getList('/api/specs', query: {'crabType': crabType})) SpecOption.fromJson(j),
  ];

  @override
  Future<BatchDetailModel> batchDetail(String batchCode) async =>
      BatchDetailModel.fromJson(await dio.getJson('/api/operators/me/batches/${Uri.encodeComponent(batchCode)}'));

  @override
  Future<BatchDetailModel> createBatch(Map<String, dynamic> body) async =>
      BatchDetailModel.fromJson(await dio.postJson('/api/batches', data: body));

  @override
  Future<BatchDetailModel> updateBatch(String batchCode, Map<String, dynamic> body) async =>
      BatchDetailModel.fromJson(await dio.putJson(_b(batchCode), data: body));

  @override
  Future<BatchDetailModel> saveCostPlan(String batchCode, Map<String, dynamic> body) async =>
      BatchDetailModel.fromJson(await dio.putJson('${_b(batchCode)}/cost-plan', data: body));

  @override
  Future<Map<String, double>> publicParameters() async {
    final j = await dio.getJson('/api/parameters');
    return {
      for (final e in j.entries)
        if (e.value is num) e.key: (e.value as num).toDouble(),
    };
  }

  @override
  Future<BatchDetailModel> uploadSupplierAgreementProof(
    String batchCode, {
    required Uint8List bytes,
    required String fileName,
    String? priceValidUntil,
    String? note,
  }) async {
    final form = FormData.fromMap({
      'file': MultipartFile.fromBytes(bytes, filename: fileName),
      'priceValidUntil': ?priceValidUntil,
      'note': ?note,
    });
    final res = await dio.post<Map<String, dynamic>>(
      '${_b(batchCode)}/supplier-agreement-proof',
      data: form,
      options: Options(sendTimeout: const Duration(seconds: 60)),
    );
    return BatchDetailModel.fromJson(asJson(res.data));
  }

  @override
  Future<BatchDetailModel> submitBatch(
    String batchCode, {
    int? termsVersion,
    bool? supplierTermsConfirmed,
    String? contractReadVersion,
  }) async => BatchDetailModel.fromJson(
    await dio.postJson(
      '${_b(batchCode)}/submit',
      data: termsVersion != null || supplierTermsConfirmed != null
          ? {
              'termsVersion': ?termsVersion,
              'supplierTermsConfirmed': ?supplierTermsConfirmed,
              'contractReadVersion': ?contractReadVersion,
            }
          : null,
    ),
  );

  @override
  Future<BatchDetailModel> cancelBatch(String batchCode, String reason) async =>
      BatchDetailModel.fromJson(await dio.postJson('${_b(batchCode)}/cancel', data: {'reason': reason}));

  @override
  Future<ContractPreviewContent> contractPreviewContent(String batchCode) async =>
      ContractPreviewContent.fromJson(await dio.getJson('/api/batches/${Uri.encodeComponent(batchCode)}/contract-preview/content'));

  @override
  Future<CostNormConfig> costNorms() async => CostNormConfig.fromJson(await dio.getJson('/api/batches/cost-norms'));
}

final operatorProfileProvider = FutureProvider.autoDispose<OperatorProfile?>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).myProfile();
}, retry: (_, _) => null);

final supplierAccountProvider = FutureProvider.autoDispose.family<SupplierAccountModel, String>((ref, batchCode) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).supplierAccount(batchCode);
}, retry: (_, _) => null);

final operatorDevicesProvider = FutureProvider.autoDispose<List<OperatorDeviceItem>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).devices();
}, retry: (_, _) => null);

final operatorTranchesProvider = FutureProvider.autoDispose<List<MilestoneTrancheItem>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).tranches();
}, retry: (_, _) => null);

final operatorContractsProvider = FutureProvider.autoDispose<List<OperatorContractSummary>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).contracts();
}, retry: (_, _) => null);

final operatorSettlementsProvider = FutureProvider.autoDispose<List<OperatorSettlementSummary>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).settlements();
}, retry: (_, _) => null);

final operatorClaimsProvider = FutureProvider.autoDispose<List<OperatorClaimItem>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).claims();
}, retry: (_, _) => null);

final operatorQuotesProvider = FutureProvider.autoDispose<List<DeliveryQuoteRequestItem>>((ref) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).deliveryQuotes();
}, retry: (_, _) => null);

final operatorBatchDetailProvider = FutureProvider.autoDispose.family<BatchDetailModel, String>((ref, code) {
  ref.watch(farmAccountProvider);
  return ref.watch(operatorExtendedRepositoryProvider).batchDetail(code);
}, retry: (_, _) => null);
