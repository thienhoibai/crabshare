import '../../../core/api/json.dart';
import '../../../shared/survival.dart';
import '../../customer/data/customer_models.dart';

/// Hồ sơ hộ nuôi: GET /api/operators/me, POST /api/operators, PUT /api/operators/me.
class OperatorProfile {
  const OperatorProfile({
    required this.operatorId,
    required this.legalName,
    required this.taxCode,
    required this.businessRegNo,
    required this.farmAddress,
    required this.status,
    required this.memberRole,
    required this.canEdit,
    required this.canSubmit,
    this.suspensionReason,
    this.appealReason,
    this.appealedAt,
    this.partyType = 'Household',
    this.farmLatitude,
    this.farmLongitude,
    this.farmPhotoIds = const [],
  });

  final int operatorId;
  final String legalName;
  final String taxCode;
  final String businessRegNo;
  final String farmAddress;
  final String status;
  final String memberRole;
  final bool canEdit;
  final bool canSubmit;
  final String? suspensionReason;
  final String? appealReason;
  final DateTime? appealedAt;
  final String partyType;
  final double? farmLatitude;
  final double? farmLongitude;
  final List<int> farmPhotoIds;

  bool get isSuspended => status == 'Suspended';
  bool get isApproved => status == 'Approved';
  bool get isOwner => memberRole == 'Owner';

  factory OperatorProfile.fromJson(Json j) => OperatorProfile(
    operatorId: intOf(j, 'operatorId'),
    legalName: str(j, 'legalName'),
    taxCode: str(j, 'taxCode'),
    businessRegNo: str(j, 'businessRegNo'),
    farmAddress: str(j, 'farmAddress'),
    status: str(j, 'status'),
    memberRole: str(j, 'memberRole', 'Owner'),
    canEdit: boolOf(j, 'canEdit'),
    canSubmit: boolOf(j, 'canSubmit'),
    suspensionReason: strOrNull(j, 'suspensionReason'),
    appealReason: strOrNull(j, 'appealReason'),
    appealedAt: dateOrNull(j, 'appealedAt'),
    partyType: str(j, 'partyType', 'Household'),
    farmLatitude: doubleOrNull(j, 'farmLatitude'),
    farmLongitude: doubleOrNull(j, 'farmLongitude'),
    farmPhotoIds: [
      for (final p in asJsonList(j['farmPhotos']))
        if (intOrNull(p, 'photoId') != null) intOf(p, 'photoId'),
    ],
  );
}

/// Đối tác đã xác minh trong danh bạ (Supplier / OfftakeBuyer).
class DirectoryParty {
  const DirectoryParty({
    required this.partyId,
    required this.partyCode,
    required this.legalName,
    required this.partyType,
    this.phone,
    this.verificationStatus = 'Verified',
  });

  final int partyId;
  final String partyCode;
  final String legalName;
  final String partyType;
  final String? phone;
  final String verificationStatus;

  factory DirectoryParty.fromJson(Json j) => DirectoryParty(
    partyId: intOf(j, 'partyId'),
    partyCode: str(j, 'partyCode'),
    legalName: str(j, 'legalName'),
    partyType: str(j, 'partyType'),
    phone: strOrNull(j, 'phone'),
    verificationStatus: str(j, 'verificationStatus', 'Verified'),
  );
}

class OperatorMemberItem {
  const OperatorMemberItem({
    required this.userId,
    required this.fullName,
    required this.email,
    required this.memberRole,
    required this.joinedAt,
  });

  final int userId;
  final String fullName;
  final String email;
  final String memberRole;
  final DateTime? joinedAt;

  factory OperatorMemberItem.fromJson(Json j) => OperatorMemberItem(
    userId: intOf(j, 'userId'),
    fullName: str(j, 'fullName'),
    email: str(j, 'email'),
    memberRole: str(j, 'memberRole', 'Staff'),
    joinedAt: dateOrNull(j, 'joinedAt'),
  );
}

class RelatedPartyItem {
  const RelatedPartyItem({
    required this.relatedPartyId,
    required this.fullName,
    required this.relation,
    required this.idNumberLast4,
    this.linkedPartyCode,
  });

  final int relatedPartyId;
  final String fullName;
  final String relation;
  final String idNumberLast4;
  final String? linkedPartyCode;

  factory RelatedPartyItem.fromJson(Json j) => RelatedPartyItem(
    relatedPartyId: intOf(j, 'relatedPartyId'),
    fullName: str(j, 'fullName'),
    relation: str(j, 'relation'),
    idNumberLast4: str(j, 'idNumberLast4'),
    linkedPartyCode: strOrNull(j, 'linkedPartyCode'),
  );
}

/// Hộp nuôi của trại: GET /api/boxes.
class FarmBoxItem {
  const FarmBoxItem({
    required this.slotCode,
    required this.status,
    this.rowCode,
    this.rackNo,
    this.tierNo,
    this.columnNo,
    this.batchCode,
    this.latestEvidenceId,
    this.latestEvidenceAt,
    this.latestEvidenceStatus,
  });

  final String slotCode;
  final String status;
  final String? rowCode;
  final int? rackNo;
  final int? tierNo;
  final int? columnNo;
  final String? batchCode;
  final int? latestEvidenceId;
  final DateTime? latestEvidenceAt;
  final String? latestEvidenceStatus;

  String get placeLabel {
    final parts = <String>[
      if (rackNo != null) 'Dàn $rackNo',
      if (tierNo != null) 'tầng $tierNo',
      if (columnNo != null) 'cột $columnNo',
      if (rowCode != null && rowCode!.isNotEmpty) 'dãy $rowCode',
    ];
    return parts.join(' · ');
  }

  factory FarmBoxItem.fromJson(Json j) {
    final ev = j['latestEvidence'] as Json?;
    return FarmBoxItem(
      slotCode: str(j, 'slotCode'),
      status: str(j, 'status'),
      rowCode: strOrNull(j, 'rowCode'),
      rackNo: intOrNull(j, 'rackNo'),
      tierNo: intOrNull(j, 'tierNo'),
      columnNo: intOrNull(j, 'columnNo'),
      batchCode: strOrNull(j, 'batchCode'),
      latestEvidenceId: ev == null ? null : intOrNull(ev, 'id'),
      latestEvidenceAt: ev == null ? null : dateOrNull(ev, 'receivedAt'),
      latestEvidenceStatus: ev == null ? null : strOrNull(ev, 'reviewStatus'),
    );
  }
}

/// Đơn mua nguồn & Phiếu nhận hàng (Sourcing).
class ProcurementOrderItem {
  const ProcurementOrderItem({
    required this.poNo,
    required this.supplierName,
    required this.orderedOn,
    required this.agreedSpec,
    required this.quantity,
    required this.unitPrice,
    required this.receivedCount,
    required this.status,
    this.creditDays,
    this.agreementRef,
    this.plannedUnitPrice,
    this.priceVarianceReason,
    this.minWeightG,
    this.maxWeightG,
    this.isShortClosed = false,
    this.sourcingTermsVersion = 1,
    this.pendingCount = 0,
    this.shortageCount = 0,
    this.shortageStartedAt,
    this.replacementDueAt,
    this.shortageIncidentStatus,
    this.shortageIncidentNote,
    this.scheduledDate,
    this.scheduledSlotCode,
    this.scheduledSlotLabel,
    this.scheduleVersion = 0,
    this.scheduleStatus,
    this.schedulePurpose,
    this.scheduledQcResponseStatus,
    this.scheduleSiteName,
    this.scheduleSiteAddress,
    this.scheduleIncidentNote,
    this.scheduleIncidentAt,
    this.pendingScheduleDate,
    this.pendingScheduleSlotCode,
    this.pendingScheduleSlotLabel,
    this.pendingScheduleStatus,
    this.pendingScheduleExpiresAt,
    this.pendingScheduleReason,
    this.operatorRescheduleCount = 0,
    this.scheduleArrivedAt,
    this.lateDeliveryDueAt,
    this.availableToReceiveCount = 0,
    this.lastOriginRegion,
    this.creationSource,
    this.scheduleConfirmedAt,
    this.scheduleResponseDueAt,
    this.scheduleAttemptNo,
    this.scheduleMaxAutoAttempts,
    this.scheduleWaitingReason,
    this.scheduleWaitingDetail,
    this.scheduleRoundKey,
    this.priceValidUntil,
    this.canReconfirmPrice = false,
    this.effectiveReplacementDueAt,
    this.isReplacementOverdue = false,
    this.acceptedCount = 0,
    this.pendingQcCount = 0,
    this.remainingToDeliverCount = 0,
    this.isInitialDeliveryDateExpired = false,
    this.originalExpectedDeliveryDate,
    this.checkInAvailableFrom,
    this.scheduleExpiresAt,
    this.caseVersion = 0,
    this.initialDeliveryDueAt,
    this.extensionLimitAt,
    this.extensionUsed = false,
    this.supplierChangeUsed = false,
    this.procurementCaseStatus,
    this.procurementRequest,
    this.waitingFor,
    this.blockedReasons = const [],
  });

  final String poNo;
  final String supplierName;
  final DateTime? orderedOn;
  final String agreedSpec;
  final int quantity;
  final int unitPrice;
  final int receivedCount;
  final String status;
  final int? creditDays;
  final String? agreementRef;
  final int? plannedUnitPrice;
  final String? priceVarianceReason;
  final int? minWeightG;
  final int? maxWeightG;
  final bool isShortClosed;
  final int sourcingTermsVersion;
  final int pendingCount;
  final int shortageCount;
  final DateTime? shortageStartedAt;
  final DateTime? replacementDueAt;
  final String? shortageIncidentStatus;
  final String? shortageIncidentNote;
  final String? scheduledDate;
  final String? scheduledSlotCode;
  final String? scheduledSlotLabel;
  final int scheduleVersion;
  final String? scheduleStatus;
  final String? schedulePurpose;
  final String? scheduledQcResponseStatus;
  final String? scheduleSiteName;
  final String? scheduleSiteAddress;
  final String? scheduleIncidentNote;
  final DateTime? scheduleIncidentAt;
  final String? pendingScheduleDate;
  final String? pendingScheduleSlotCode;
  final String? pendingScheduleSlotLabel;
  final String? pendingScheduleStatus;
  final DateTime? pendingScheduleExpiresAt;
  final String? pendingScheduleReason;
  final int operatorRescheduleCount;
  final DateTime? scheduleArrivedAt;
  final DateTime? lateDeliveryDueAt;
  final int availableToReceiveCount;
  final String? lastOriginRegion;
  final String? creationSource;
  final DateTime? scheduleConfirmedAt;
  final DateTime? scheduleResponseDueAt;
  final int? scheduleAttemptNo;
  final int? scheduleMaxAutoAttempts;
  final String? scheduleWaitingReason;
  final String? scheduleWaitingDetail;
  final String? scheduleRoundKey;
  final String? priceValidUntil;
  final bool canReconfirmPrice;
  final DateTime? effectiveReplacementDueAt;
  final bool isReplacementOverdue;
  final int acceptedCount;
  final int pendingQcCount;
  final int remainingToDeliverCount;
  final bool isInitialDeliveryDateExpired;
  final String? originalExpectedDeliveryDate;
  final DateTime? checkInAvailableFrom;
  final DateTime? scheduleExpiresAt;
  final int caseVersion;
  final DateTime? initialDeliveryDueAt;
  final DateTime? extensionLimitAt;
  final bool extensionUsed;
  final bool supplierChangeUsed;
  final String? procurementCaseStatus;
  final String? procurementRequest;
  final String? waitingFor;
  final List<String> blockedReasons;

  int get totalAmount => quantity * unitPrice;
  bool get isV2 => sourcingTermsVersion == 2;
  bool get canReceive => (status == 'Ordered' || status == 'PartiallyReceived') && !isShortClosed;

  factory ProcurementOrderItem.fromJson(Json j) => ProcurementOrderItem(
    poNo: str(j, 'poNo'),
    supplierName: str(j, 'supplierName'),
    orderedOn: dateOrNull(j, 'orderedOn'),
    agreedSpec: str(j, 'agreedSpec'),
    quantity: intOf(j, 'quantity'),
    unitPrice: intOf(j, 'unitPrice'),
    receivedCount: intOf(j, 'receivedCount'),
    status: str(j, 'status'),
    creditDays: intOrNull(j, 'creditDays'),
    agreementRef: strOrNull(j, 'agreementRef'),
    plannedUnitPrice: intOrNull(j, 'plannedUnitPrice'),
    priceVarianceReason: strOrNull(j, 'priceVarianceReason'),
    minWeightG: intOrNull(j, 'minWeightG'),
    maxWeightG: intOrNull(j, 'maxWeightG'),
    isShortClosed: boolOf(j, 'isShortClosed'),
    sourcingTermsVersion: intOf(j, 'sourcingTermsVersion', 1),
    pendingCount: intOf(j, 'pendingCount'),
    shortageCount: intOf(j, 'shortageCount'),
    shortageStartedAt: dateOrNull(j, 'shortageStartedAt'),
    replacementDueAt: dateOrNull(j, 'replacementDueAt'),
    shortageIncidentStatus: strOrNull(j, 'shortageIncidentStatus'),
    shortageIncidentNote: strOrNull(j, 'shortageIncidentNote'),
    scheduledDate: strOrNull(j, 'scheduledDate'),
    scheduledSlotCode: strOrNull(j, 'scheduledSlotCode'),
    scheduledSlotLabel: strOrNull(j, 'scheduledSlotLabel'),
    scheduleVersion: intOf(j, 'scheduleVersion'),
    scheduleStatus: strOrNull(j, 'scheduleStatus'),
    schedulePurpose: strOrNull(j, 'schedulePurpose'),
    scheduledQcResponseStatus: strOrNull(j, 'scheduledQcResponseStatus'),
    scheduleSiteName: strOrNull(j, 'scheduleSiteName'),
    scheduleSiteAddress: strOrNull(j, 'scheduleSiteAddress'),
    scheduleIncidentNote: strOrNull(j, 'scheduleIncidentNote'),
    scheduleIncidentAt: dateOrNull(j, 'scheduleIncidentAt'),
    pendingScheduleDate: strOrNull(j, 'pendingScheduleDate'),
    pendingScheduleSlotCode: strOrNull(j, 'pendingScheduleSlotCode'),
    pendingScheduleSlotLabel: strOrNull(j, 'pendingScheduleSlotLabel'),
    pendingScheduleStatus: strOrNull(j, 'pendingScheduleStatus'),
    pendingScheduleExpiresAt: dateOrNull(j, 'pendingScheduleExpiresAt'),
    pendingScheduleReason: strOrNull(j, 'pendingScheduleReason'),
    operatorRescheduleCount: intOf(j, 'operatorRescheduleCount', 0),
    scheduleArrivedAt: dateOrNull(j, 'scheduleArrivedAt'),
    lateDeliveryDueAt: dateOrNull(j, 'lateDeliveryDueAt'),
    availableToReceiveCount: intOf(j, 'availableToReceiveCount'),
    lastOriginRegion: strOrNull(j, 'lastOriginRegion'),
    creationSource: strOrNull(j, 'creationSource'),
    scheduleConfirmedAt: dateOrNull(j, 'scheduleConfirmedAt'),
    scheduleResponseDueAt: dateOrNull(j, 'scheduleResponseDueAt'),
    scheduleAttemptNo: intOrNull(j, 'scheduleAttemptNo'),
    scheduleMaxAutoAttempts: intOrNull(j, 'scheduleMaxAutoAttempts'),
    scheduleWaitingReason: strOrNull(j, 'scheduleWaitingReason'),
    scheduleWaitingDetail: strOrNull(j, 'scheduleWaitingDetail'),
    scheduleRoundKey: strOrNull(j, 'scheduleRoundKey'),
    priceValidUntil: strOrNull(j, 'priceValidUntil'),
    canReconfirmPrice: boolOf(j, 'canReconfirmPrice'),
    effectiveReplacementDueAt: dateOrNull(j, 'effectiveReplacementDueAt'),
    isReplacementOverdue: boolOf(j, 'isReplacementOverdue'),
    acceptedCount: intOf(j, 'acceptedCount'),
    pendingQcCount: intOf(j, 'pendingQcCount'),
    remainingToDeliverCount: intOf(j, 'remainingToDeliverCount'),
    isInitialDeliveryDateExpired: boolOf(j, 'isInitialDeliveryDateExpired'),
    originalExpectedDeliveryDate: strOrNull(j, 'originalExpectedDeliveryDate'),
    checkInAvailableFrom: dateOrNull(j, 'checkInAvailableFrom'),
    scheduleExpiresAt: dateOrNull(j, 'scheduleExpiresAt'),
    caseVersion: intOf(j, 'caseVersion'),
    initialDeliveryDueAt: dateOrNull(j, 'initialDeliveryDueAt'),
    extensionLimitAt: dateOrNull(j, 'extensionLimitAt'),
    extensionUsed: boolOf(j, 'extensionUsed'),
    supplierChangeUsed: boolOf(j, 'supplierChangeUsed'),
    procurementCaseStatus: strOrNull(j, 'procurementCaseStatus'),
    procurementRequest: strOrNull(j, 'procurementRequest'),
    waitingFor: strOrNull(j, 'waitingFor'),
    blockedReasons: [for (final s in (j['blockedReasons'] as List?) ?? const []) s.toString()],
  );
}

class GoodsReceiptItem {
  const GoodsReceiptItem({
    required this.receiptNo,
    required this.poNo,
    required this.lotCode,
    required this.originRegion,
    required this.harvestedOn,
    required this.declaredSpecies,
    required this.declaredCount,
    this.declaredWeightKg,
    required this.acceptedCount,
    required this.rejectedCount,
    required this.acceptedWeightG,
    this.acceptedWeightExactG = 0,
    required this.status,
    this.qcUserId,
    this.receivedAt,
    this.completedAt,
    this.inspectionMode = 'OnSite',
    this.remoteSubmittedAt,
    this.remoteReviewDueAt,
    this.remoteReviewNote,
    this.supplierName,
    this.originNeedsReview = false,
    this.handoverRef,
    this.payableNo,
    this.replacementDeliveredCount = 0,
    this.uninspectedCount = 0,
    this.remoteFlagReason,
    this.remoteFlagAt,
    this.remoteSubmissionVersion = 0,
    this.remoteListLockedAt,
    this.remoteFlagSiteVisitAssignmentId,
    this.shortDeliveryConfirmedCount,
    this.shortDeliveryReason,
  });

  final String receiptNo;
  final String poNo;
  final String lotCode;
  final String originRegion;
  final DateTime? harvestedOn;
  final String declaredSpecies;
  final int declaredCount;
  final double? declaredWeightKg;
  final int acceptedCount;
  final int rejectedCount;
  final double acceptedWeightG;
  final double acceptedWeightExactG;
  final String status;
  final int? qcUserId;
  final DateTime? receivedAt;
  final DateTime? completedAt;
  final String inspectionMode;
  final DateTime? remoteSubmittedAt;
  final DateTime? remoteReviewDueAt;
  final String? remoteReviewNote;
  final String? supplierName;
  final bool originNeedsReview;
  final String? handoverRef;
  final String? payableNo;
  final int replacementDeliveredCount;
  final int uninspectedCount;
  final String? remoteFlagReason;
  final DateTime? remoteFlagAt;
  final int remoteSubmissionVersion;
  final DateTime? remoteListLockedAt;
  final int? remoteFlagSiteVisitAssignmentId;
  final int? shortDeliveryConfirmedCount;
  final String? shortDeliveryReason;

  bool get isRemote => inspectionMode == 'Remote';
  int get checkedCount => acceptedCount + rejectedCount;

  factory GoodsReceiptItem.fromJson(Json j) => GoodsReceiptItem(
    receiptNo: str(j, 'receiptNo'),
    poNo: str(j, 'poNo'),
    lotCode: str(j, 'lotCode'),
    originRegion: str(j, 'originRegion'),
    harvestedOn: dateOrNull(j, 'harvestedOn'),
    declaredSpecies: str(j, 'declaredSpecies'),
    declaredCount: intOf(j, 'declaredCount'),
    declaredWeightKg: doubleOrNull(j, 'declaredWeightKg'),
    acceptedCount: intOf(j, 'acceptedCount'),
    rejectedCount: intOf(j, 'rejectedCount'),
    acceptedWeightG: doubleOf(j, 'acceptedWeightG'),
    acceptedWeightExactG: doubleOf(j, 'acceptedWeightExactG'),
    status: str(j, 'status'),
    qcUserId: intOrNull(j, 'qcUserId'),
    receivedAt: dateOrNull(j, 'receivedAt'),
    completedAt: dateOrNull(j, 'completedAt'),
    inspectionMode: str(j, 'inspectionMode', 'OnSite'),
    remoteSubmittedAt: dateOrNull(j, 'remoteSubmittedAt'),
    remoteReviewDueAt: dateOrNull(j, 'remoteReviewDueAt'),
    remoteReviewNote: strOrNull(j, 'remoteReviewNote'),
    supplierName: strOrNull(j, 'supplierName'),
    originNeedsReview: boolOf(j, 'originNeedsReview'),
    handoverRef: strOrNull(j, 'handoverRef'),
    payableNo: strOrNull(j, 'payableNo'),
    replacementDeliveredCount: intOf(j, 'replacementDeliveredCount'),
    uninspectedCount: intOf(j, 'uninspectedCount'),
    remoteFlagReason: strOrNull(j, 'remoteFlagReason'),
    remoteFlagAt: dateOrNull(j, 'remoteFlagAt'),
    remoteSubmissionVersion: intOf(j, 'remoteSubmissionVersion'),
    remoteListLockedAt: dateOrNull(j, 'remoteListLockedAt'),
    remoteFlagSiteVisitAssignmentId: intOrNull(j, 'remoteFlagSiteVisitAssignmentId'),
    shortDeliveryConfirmedCount: intOrNull(j, 'shortDeliveryConfirmedCount'),
    shortDeliveryReason: strOrNull(j, 'shortDeliveryReason'),
  );
}

class RemoteIntakeQuotaItem {
  const RemoteIntakeQuotaItem({
    required this.eligible,
    this.blockedReason,
    required this.fundedQuantity,
    required this.minOnSiteRequired,
    required this.onSiteAccepted,
    required this.minOnSitePct,
    required this.maxPerReceipt,
    required this.batchRemoteCap,
    required this.remoteUsed,
    required this.remoteRemaining,
    required this.slaHours,
  });

  final bool eligible;
  final String? blockedReason;
  final int fundedQuantity;
  final int minOnSiteRequired;
  final int onSiteAccepted;
  final double minOnSitePct;
  final int maxPerReceipt;
  final int batchRemoteCap;
  final int remoteUsed;
  final int remoteRemaining;
  final int slaHours;

  factory RemoteIntakeQuotaItem.fromJson(Json j) => RemoteIntakeQuotaItem(
    eligible: boolOf(j, 'eligible'),
    blockedReason: strOrNull(j, 'blockedReason'),
    fundedQuantity: intOf(j, 'fundedQuantity'),
    minOnSiteRequired: intOf(j, 'minOnSiteRequired'),
    onSiteAccepted: intOf(j, 'onSiteAccepted'),
    minOnSitePct: doubleOf(j, 'minOnSitePct'),
    maxPerReceipt: intOf(j, 'maxPerReceipt'),
    batchRemoteCap: intOf(j, 'batchRemoteCap'),
    remoteUsed: intOf(j, 'remoteUsed'),
    remoteRemaining: intOf(j, 'remoteRemaining'),
    slaHours: intOf(j, 'slaHours', 12),
  );
}

/// Thiết bị trại & Ngưỡng chỉ số nước.
class OperatorDeviceItem {
  const OperatorDeviceItem({
    required this.deviceCode,
    required this.deviceType,
    required this.scopeType,
    required this.scope,
    required this.status,
    required this.source,
    required this.calibrationDue,
    required this.calibrationPeriodDays,
    this.queueLength = 0,
    this.lastSeenAt,
    this.lastCalibratedAt,
    this.autoScanEnabled = false,
    this.autoScanTimes = const [],
  });

  final String deviceCode;
  final String deviceType;
  final String scopeType;
  final String scope;
  final String status;
  final String source;
  final bool calibrationDue;
  final int calibrationPeriodDays;
  final int queueLength;
  final DateTime? lastSeenAt;
  final DateTime? lastCalibratedAt;
  final bool autoScanEnabled;
  final List<String> autoScanTimes;

  bool get isActive => status == 'Active';
  bool get isRailCamera => deviceType == 'RailCamera';

  factory OperatorDeviceItem.fromJson(Json j) => OperatorDeviceItem(
    deviceCode: str(j, 'deviceCode'),
    deviceType: str(j, 'deviceType'),
    scopeType: str(j, 'scopeType'),
    scope: str(j, 'scope'),
    status: str(j, 'status'),
    source: str(j, 'source', 'Hardware'),
    calibrationDue: boolOf(j, 'calibrationDue'),
    calibrationPeriodDays: intOf(j, 'calibrationPeriodDays', 30),
    queueLength: intOf(j, 'queueLength'),
    lastSeenAt: dateOrNull(j, 'lastSeenAt'),
    lastCalibratedAt: dateOrNull(j, 'lastCalibratedAt'),
    autoScanEnabled: boolOf(j, 'autoScanEnabled'),
    autoScanTimes: [
      for (final t in (j['autoScanTimes'] as List?) ?? const []) t.toString(),
    ],
  );
}

class ProductionThresholdState {
  const ProductionThresholdState({
    required this.canConfigure,
    required this.versionNo,
    this.phMin,
    this.phMax,
    this.waterTempMinC,
    this.waterTempMaxC,
    this.salinityMinPpt,
    this.salinityMaxPpt,
    this.createdAt,
  });

  final bool canConfigure;
  final int versionNo;
  final double? phMin;
  final double? phMax;
  final double? waterTempMinC;
  final double? waterTempMaxC;
  final double? salinityMinPpt;
  final double? salinityMaxPpt;
  final DateTime? createdAt;

  factory ProductionThresholdState.fromJson(Json j) {
    final c = j['current'] as Json?;
    return ProductionThresholdState(
      canConfigure: boolOf(j, 'canConfigure'),
      versionNo: c == null ? 0 : intOf(c, 'versionNo'),
      phMin: c == null ? null : doubleOrNull(c, 'phMin'),
      phMax: c == null ? null : doubleOrNull(c, 'phMax'),
      waterTempMinC: c == null ? null : doubleOrNull(c, 'waterTempMinC'),
      waterTempMaxC: c == null ? null : doubleOrNull(c, 'waterTempMaxC'),
      salinityMinPpt: c == null ? null : doubleOrNull(c, 'salinityMinPpt'),
      salinityMaxPpt: c == null ? null : doubleOrNull(c, 'salinityMaxPpt'),
      createdAt: c == null ? null : dateOrNull(c, 'createdAt'),
    );
  }
}

/// Runtime của trạm cân GradeAI: GET /api/operators/me/devices/{code}/station-state.
class StationRuntimeReport {
  const StationRuntimeReport({
    required this.fresh,
    this.receivedAt,
    required this.hardwareOnline,
    required this.busy,
    required this.calibrationValid,
    this.doorClosed,
    this.buttonPressed,
    this.crabTag,
    this.sessionNo,
    this.phase = '',
    this.note,
    this.rgb,
    this.blinking = false,
    this.whiteOn = false,
    this.redOn = false,
    this.weightG,
    this.instantG,
    this.rawSpreadG,
    this.filteredSpreadG,
    this.sampleCount,
    this.scaleStable,
    this.tofMm,
    this.cameraStatus,
    this.step,
    this.completed = const [],
    this.sensorError,
    this.webStartReady = false,
    this.wifiConfigReady = false,
    this.connectionType,
    this.networkIp,
    this.networkSsid,
    this.roeSign,
    this.workId,
  });

  final bool fresh;
  final DateTime? receivedAt;
  final bool hardwareOnline;
  final bool busy;
  final bool calibrationValid;
  final bool? doorClosed;
  final bool? buttonPressed;
  final String? crabTag;
  final String? sessionNo;
  final String phase;
  final String? note;
  final String? rgb;
  final bool blinking;
  final bool whiteOn;
  final bool redOn;
  final double? weightG;
  final double? instantG;
  final double? rawSpreadG;
  final double? filteredSpreadG;
  final int? sampleCount;
  final bool? scaleStable;
  final double? tofMm;
  final String? cameraStatus;
  final String? step;
  final List<String> completed;
  final String? sensorError;
  final bool webStartReady;
  final bool wifiConfigReady;
  final String? connectionType;
  final String? networkIp;
  final String? networkSsid;
  final bool? roeSign;
  final String? workId;

  bool get isReadyOnline => fresh && hardwareOnline;

  factory StationRuntimeReport.fromJson(Json j) {
    final s = (j['state'] as Json?) ?? const <String, dynamic>{};
    return StationRuntimeReport(
      fresh: boolOf(j, 'fresh'),
      receivedAt: dateOrNull(j, 'receivedAt'),
      hardwareOnline: boolOf(s, 'hardwareOnline'),
      busy: boolOf(s, 'busy'),
      calibrationValid: boolOf(s, 'calibrationValid'),
      doorClosed: s['doorClosed'] as bool?,
      buttonPressed: s['buttonPressed'] as bool?,
      crabTag: strOrNull(s, 'crabTag'),
      sessionNo: strOrNull(s, 'sessionNo'),
      phase: str(s, 'phase'),
      note: strOrNull(s, 'note'),
      rgb: strOrNull(s, 'rgb'),
      blinking: boolOf(s, 'blinking'),
      whiteOn: boolOf(s, 'whiteOn'),
      redOn: boolOf(s, 'redOn'),
      weightG: doubleOrNull(s, 'weightG'),
      instantG: doubleOrNull(s, 'instantG'),
      rawSpreadG: doubleOrNull(s, 'rawSpreadG'),
      filteredSpreadG: doubleOrNull(s, 'filteredSpreadG'),
      sampleCount: intOrNull(s, 'sampleCount'),
      scaleStable: s['scaleStable'] as bool?,
      tofMm: doubleOrNull(s, 'tofMm'),
      cameraStatus: strOrNull(s, 'cameraStatus'),
      step: strOrNull(s, 'step'),
      completed: [for (final c in (s['completed'] as List?) ?? const []) c.toString()],
      sensorError: strOrNull(s, 'sensorError'),
      webStartReady: boolOf(s, 'webStartReady'),
      wifiConfigReady: boolOf(s, 'wifiConfigReady'),
      connectionType: strOrNull(s, 'connectionType'),
      networkIp: strOrNull(s, 'networkIp'),
      networkSsid: strOrNull(s, 'networkSsid'),
      roeSign: s['roeSign'] as bool?,
      workId: strOrNull(s, 'workId'),
    );
  }
}

class StationWorkState {
  const StationWorkState({
    this.busy = false,
    this.id,
    this.mode,
    this.reference,
  });

  final bool busy;
  final String? id;
  final String? mode;
  final String? reference;

  factory StationWorkState.fromJson(Json j) => StationWorkState(
    busy: boolOf(j, 'busy'),
    id: strOrNull(j, 'id'),
    mode: strOrNull(j, 'mode'),
    reference: strOrNull(j, 'reference'),
  );
}

class BoxLayoutItemModel {
  const BoxLayoutItemModel({
    required this.slotId,
    this.slotCode,
    required this.status,
    required this.phase,
    this.rowCode,
    this.rackNo,
    this.tierNo,
    this.columnNo,
    this.batchCode,
    this.crabCode,
    this.deadCrabCode,
    this.rackName,
  });

  final int slotId;
  final String? slotCode;
  final String status;
  final String phase;
  final String? rowCode;
  final int? rackNo;
  final int? tierNo;
  final int? columnNo;
  final String? batchCode;
  final String? crabCode;
  final String? deadCrabCode;
  final String? rackName;

  factory BoxLayoutItemModel.fromJson(Json j) => BoxLayoutItemModel(
    slotId: intOf(j, 'slotId'),
    slotCode: strOrNull(j, 'slotCode'),
    status: str(j, 'status'),
    phase: str(j, 'phase'),
    rowCode: strOrNull(j, 'rowCode'),
    rackNo: intOrNull(j, 'rackNo'),
    tierNo: intOrNull(j, 'tierNo'),
    columnNo: intOrNull(j, 'columnNo'),
    batchCode: strOrNull(j, 'batchCode'),
    crabCode: strOrNull(j, 'crabCode'),
    deadCrabCode: strOrNull(j, 'deadCrabCode'),
    rackName: strOrNull(j, 'rackName'),
  );
}

class BoxLayoutStatsModel {
  const BoxLayoutStatsModel({
    required this.total,
    required this.occupied,
    required this.available,
    required this.maintenance,
    required this.deadWaitingRestock,
    required this.harvested,
  });

  final int total;
  final int occupied;
  final int available;
  final int maintenance;
  final int deadWaitingRestock;
  final int harvested;

  factory BoxLayoutStatsModel.fromJson(Json j) => BoxLayoutStatsModel(
    total: intOf(j, 'total'),
    occupied: intOf(j, 'occupied'),
    available: intOf(j, 'available'),
    maintenance: intOf(j, 'maintenance'),
    deadWaitingRestock: intOf(j, 'deadWaitingRestock'),
    harvested: intOf(j, 'harvested'),
  );
}

class BoxLayoutModel {
  const BoxLayoutModel({
    required this.approvedSlotCapacity,
    required this.layoutVersion,
    required this.stats,
    required this.items,
  });

  final int approvedSlotCapacity;
  final String layoutVersion;
  final BoxLayoutStatsModel stats;
  final List<BoxLayoutItemModel> items;

  factory BoxLayoutModel.fromJson(Json j) => BoxLayoutModel(
    approvedSlotCapacity: intOf(j, 'approvedSlotCapacity'),
    layoutVersion: str(j, 'layoutVersion'),
    stats: BoxLayoutStatsModel.fromJson(asJson(j['stats'])),
    items: [
      for (final i in asJsonList(j['items'])) BoxLayoutItemModel.fromJson(i),
    ],
  );
}

class ContractPreviewContent {
  const ContractPreviewContent({
    required this.batchCode,
    required this.contractNo,
    required this.templateVersion,
    required this.operatorName,
    required this.investorPlaceholder,
    required this.legalNotice,
    required this.templateMarkdown,
    required this.values,
  });

  final String batchCode;
  final String contractNo;
  final String templateVersion;
  final String operatorName;
  final String investorPlaceholder;
  final String legalNotice;
  final String templateMarkdown;
  final Map<String, String> values;

  factory ContractPreviewContent.fromJson(Json j) {
    final rawValues = asJsonOrNull(j['values']) ?? const <String, dynamic>{};
    return ContractPreviewContent(
      batchCode: str(j, 'batchCode'),
      contractNo: str(j, 'contractNo'),
      templateVersion: str(j, 'templateVersion'),
      operatorName: str(j, 'operatorName'),
      investorPlaceholder: str(j, 'investorPlaceholder'),
      legalNotice: str(j, 'legalNotice'),
      templateMarkdown: str(j, 'templateMarkdown'),
      values: {for (final e in rawValues.entries) e.key: e.value.toString()},
    );
  }
}

class StationCommandStatus {
  const StationCommandStatus({required this.id, required this.status, this.message});
  final int id;
  final String status;
  final String? message;

  bool get waiting => status == 'Pending' || status == 'Claimed';

  factory StationCommandStatus.fromJson(Json j) =>
      StationCommandStatus(id: intOf(j, 'id'), status: str(j, 'status'), message: strOrNull(j, 'message'));
}

/// Đặt trước, Báo giá giao xa, Khiếu nại, Bán trực tiếp.
class OperatorPreorderItem {
  const OperatorPreorderItem({
    required this.orderNo,
    required this.batchCode,
    required this.customerName,
    required this.convertedCrabs,
    required this.estimatedValue,
    required this.depositPaid,
    required this.status,
    this.placedAt,
  });

  final String orderNo;
  final String batchCode;
  final String customerName;
  final int convertedCrabs;
  final int estimatedValue;
  final int depositPaid;
  final String status;
  final DateTime? placedAt;

  bool get isHolding => const {'Deposited', 'Confirmed', 'Delivering'}.contains(status);

  factory OperatorPreorderItem.fromJson(Json j) => OperatorPreorderItem(
    orderNo: str(j, 'orderNo'),
    batchCode: str(j, 'batchCode'),
    customerName: str(j, 'customerName', str(j, 'recipientName')),
    convertedCrabs: intOf(j, 'convertedCrabs'),
    estimatedValue: intOf(j, 'estimatedValue'),
    depositPaid: intOf(j, 'depositPaid'),
    status: str(j, 'status'),
    placedAt: dateOrNull(j, 'placedAt'),
  );
}

class QuoteTrancheStub {
  const QuoteTrancheStub({required this.seq, this.dueDate});
  final int seq;
  final DateTime? dueDate;
}

class DeliveryQuoteRequestItem {
  const DeliveryQuoteRequestItem({
    required this.quoteId,
    required this.batchCode,
    required this.deliveryAddress,
    required this.distanceKm,
    required this.status,
    required this.tranches,
    this.totalDeliveryFee,
  });

  final int quoteId;
  final String batchCode;
  final String deliveryAddress;
  final double distanceKm;
  final String status;
  final List<QuoteTrancheStub> tranches;
  final int? totalDeliveryFee;

  factory DeliveryQuoteRequestItem.fromJson(Json j) {
    final raw = asJsonList(j['tranches']);
    return DeliveryQuoteRequestItem(
      quoteId: intOf(j, 'quoteId'),
      batchCode: str(j, 'batchCode'),
      deliveryAddress: str(j, 'deliveryAddress'),
      distanceKm: doubleOf(j, 'distanceKm'),
      status: str(j, 'status'),
      totalDeliveryFee: intOrNull(j, 'totalDeliveryFee'),
      tranches: [
        for (var i = 0; i < raw.length; i++)
          QuoteTrancheStub(seq: intOrNull(raw[i], 'seq') ?? (i + 1), dueDate: dateOrNull(raw[i], 'dueDate')),
      ],
    );
  }
}

class OperatorClaimItem {
  const OperatorClaimItem({
    required this.claimNo,
    required this.orderNo,
    required this.shipmentNo,
    required this.claimType,
    required this.issueType,
    required this.specCode,
    required this.description,
    required this.status,
    this.affectedCrabs,
    this.affectedKg,
    this.refundKg,
    this.refundAmount,
    this.responseDueAt,
    this.operatorResponse,
    this.customerAgreed,
    this.adminDecision,
  });

  final String claimNo;
  final String orderNo;
  final String shipmentNo;
  final String claimType;
  final String issueType;
  final String specCode;
  final String description;
  final String status;
  final int? affectedCrabs;
  final double? affectedKg;
  final double? refundKg;
  final int? refundAmount;
  final DateTime? responseDueAt;
  final String? operatorResponse;
  final bool? customerAgreed;
  final String? adminDecision;

  bool get isOpen => status == 'Open';

  factory OperatorClaimItem.fromJson(Json j) => OperatorClaimItem(
    claimNo: str(j, 'claimNo'),
    orderNo: str(j, 'orderNo'),
    shipmentNo: str(j, 'shipmentNo'),
    claimType: str(j, 'claimType'),
    issueType: str(j, 'issueType'),
    specCode: str(j, 'specCode'),
    description: str(j, 'description'),
    status: str(j, 'status'),
    affectedCrabs: intOrNull(j, 'affectedCrabs'),
    affectedKg: doubleOrNull(j, 'affectedKg'),
    refundKg: doubleOrNull(j, 'refundKg'),
    refundAmount: intOrNull(j, 'refundAmount'),
    responseDueAt: dateOrNull(j, 'responseDueAt'),
    operatorResponse: strOrNull(j, 'operatorResponse'),
    customerAgreed: j['customerAgreed'] as bool?,
    adminDecision: strOrNull(j, 'adminDecision'),
  );
}

class SellableCrabItem {
  const SellableCrabItem({
    required this.crabCode,
    required this.finalSize,
    required this.finalGrade,
    required this.isSubstandard,
    this.weightG,
  });

  final String crabCode;
  final String finalSize;
  final String finalGrade;
  final bool isSubstandard;
  final double? weightG;

  factory SellableCrabItem.fromJson(Json j) => SellableCrabItem(
    crabCode: str(j, 'crabCode'),
    finalSize: str(j, 'finalSize'),
    finalGrade: str(j, 'finalGrade'),
    isSubstandard: boolOf(j, 'isSubstandard'),
    weightG: doubleOrNull(j, 'weightG'),
  );
}

class DirectSaleItem {
  const DirectSaleItem({
    required this.orderNo,
    required this.orderType,
    this.saleReason,
    required this.buyerName,
    required this.crabs,
    required this.kg,
    required this.pricePerKg,
    required this.totalAmount,
    required this.status,
    this.invoiceNo,
    this.placedAt,
    this.payment,
  });

  final String orderNo;
  final String orderType;
  final String? saleReason;
  final String buyerName;
  final int crabs;
  final double kg;
  final int pricePerKg;
  final int totalAmount;
  final String status;
  final String? invoiceNo;
  final DateTime? placedAt;
  final PaymentStart? payment;

  bool get isPendingPayment => status == 'PendingPayment';
  bool get isFinalOrder => orderType == 'FinalOrder';

  factory DirectSaleItem.fromJson(Json j) => DirectSaleItem(
    orderNo: str(j, 'orderNo'),
    orderType: str(j, 'orderType'),
    saleReason: strOrNull(j, 'saleReason'),
    buyerName: str(j, 'buyerName'),
    crabs: intOf(j, 'crabs'),
    kg: doubleOf(j, 'kg'),
    pricePerKg: intOf(j, 'pricePerKg'),
    totalAmount: intOf(j, 'totalAmount'),
    status: str(j, 'status'),
    invoiceNo: strOrNull(j, 'invoiceNo'),
    placedAt: dateOrNull(j, 'placedAt'),
    payment: j['payment'] is Json ? PaymentStart.fromJson(asJson(j['payment'])) : null,
  );
}

/// Tài chính, Giải ngân, Hợp đồng, Quyết toán, Biểu quyết, Thăm trại.
class MilestoneTrancheItem {
  const MilestoneTrancheItem({
    required this.trancheId,
    required this.batchCode,
    required this.batchTitle,
    required this.trancheNo,
    required this.plannedAmount,
    required this.status,
    required this.canRequest,
    this.unlockCondition,
    this.blockedReason,
    this.releasedAt,
    this.explanationDeadline,
    this.milestoneKind,
    this.milestoneName,
    this.stockedAt,
    this.midCycleEligibleAt,
    this.blockerCode,
    this.blockerOwner,
    this.overduePayableVnd,
    this.explanationExpired,
    this.m1InstructionStatus,
    this.paysSupplierDirectly = false,
    this.directOperatorAmount = 0,
  });

  final int trancheId;
  final String batchCode;
  final String batchTitle;
  final int trancheNo;
  final int plannedAmount;
  final String status;
  final bool canRequest;
  final String? unlockCondition;
  final String? blockedReason;
  final DateTime? releasedAt;
  final DateTime? explanationDeadline;
  final String? milestoneKind;
  final String? milestoneName;
  final DateTime? stockedAt;
  final DateTime? midCycleEligibleAt;
  final String? blockerCode;
  final String? blockerOwner;
  final int? overduePayableVnd;
  final bool? explanationExpired;
  final String? m1InstructionStatus;

  /// Lô trả tiền cua thẳng cho nhà cung cấp: phần về hộ nuôi nhỏ hơn plannedAmount ở đợt 1.
  final bool paysSupplierDirectly;
  final int directOperatorAmount;

  /// Số tiền về tài khoản hộ nuôi.
  int get operatorAmount => paysSupplierDirectly ? directOperatorAmount : plannedAmount;

  String get displayName => paysSupplierDirectly && milestoneKind == 'Receipt'
      ? 'Đợt 1 · Thức ăn, điện nước đầu vụ'
      : (milestoneName ?? '').isNotEmpty
      ? milestoneName!
      : 'Mốc $trancheNo';

  bool get needsAction => canRequest || status == 'NeedsExplanation';

  factory MilestoneTrancheItem.fromJson(Json j) => MilestoneTrancheItem(
    trancheId: intOf(j, 'trancheId'),
    batchCode: str(j, 'batchCode'),
    batchTitle: str(j, 'batchTitle'),
    trancheNo: intOf(j, 'trancheNo'),
    plannedAmount: intOf(j, 'plannedAmount'),
    status: str(j, 'status'),
    canRequest: boolOf(j, 'canRequest'),
    unlockCondition: strOrNull(j, 'unlockCondition'),
    blockedReason: strOrNull(j, 'blockedReason'),
    releasedAt: dateOrNull(j, 'releasedAt'),
    explanationDeadline: dateOrNull(j, 'explanationDeadline'),
    milestoneKind: strOrNull(j, 'milestoneKind'),
    milestoneName: strOrNull(j, 'milestoneName'),
    stockedAt: dateOrNull(j, 'stockedAt'),
    midCycleEligibleAt: dateOrNull(j, 'midCycleEligibleAt'),
    blockerCode: strOrNull(j, 'blockerCode'),
    blockerOwner: strOrNull(j, 'blockerOwner'),
    overduePayableVnd: j['overduePayableVnd'] is num ? (j['overduePayableVnd'] as num).toInt() : null,
    explanationExpired: j['explanationExpired'] is bool ? j['explanationExpired'] as bool : null,
    m1InstructionStatus: strOrNull(j, 'm1InstructionStatus'),
    paysSupplierDirectly: boolOf(j, 'paysSupplierDirectly'),
    directOperatorAmount: intOf(j, 'operatorAmount'),
  );
}

class OperatorContractSummary {
  const OperatorContractSummary({
    required this.contractId,
    required this.contractNo,
    required this.batchCode,
    required this.investorName,
    required this.amount,
    required this.status,
    this.signingMethod = '',
    this.group,
    this.nextSigner,
    this.awaitingPayment = false,
  });

  final int contractId;
  final String contractNo;
  final String batchCode;
  final String investorName;
  final int amount;
  final String status;
  final String signingMethod;

  /// Nhóm do máy chủ chia: AwaitingMe (người nuôi ký được ngay), AwaitingOther, Done.
  /// null (không thuộc nhóm nào) thì người nuôi không có việc gì.
  final String? group;
  final String? nextSigner;

  /// Lô ký trước trả sau: nhà đầu tư đã ký, tiền chưa về nên người nuôi chưa ký được.
  final bool awaitingPayment;

  /// Lô ký trước trả sau và nhà đầu tư chưa ký. Ở Lô cũ, bản chưa ai ký không ghi người ký tiếp theo.
  bool get awaitingInvestor => status == 'Draft' && nextSigner == 'Investor';

  /// Người nuôi ký được ngay.
  bool get waitsForMe => group == 'AwaitingMe';

  /// Bản ký tay đang chờ Admin đối chiếu.
  bool get scanPending => signingMethod == 'OfflineUpload' && status != 'FullySigned' && status != 'Void';

  factory OperatorContractSummary.fromJson(Json j) => OperatorContractSummary(
    contractId: intOf(j, 'contractId'),
    contractNo: str(j, 'contractNo'),
    batchCode: str(j, 'batchCode'),
    investorName: str(j, 'investorName'),
    amount: intOf(j, 'amount'),
    status: str(j, 'status'),
    signingMethod: str(j, 'signingMethod'),
    group: strOrNull(j, 'group'),
    nextSigner: strOrNull(j, 'nextSigner'),
    awaitingPayment: boolOf(j, 'awaitingPayment'),
  );
}

class OperatorSettlementSummary {
  const OperatorSettlementSummary({
    required this.settlementId,
    required this.batchCode,
    required this.batchTitle,
    required this.revenuePool,
    required this.status,
    this.openFeedback = 0,
    this.feedbackOpen = false,
    this.feedbackDeadline,
  });

  final int settlementId;
  final String batchCode;
  final String batchTitle;
  final int revenuePool;
  final String status;
  final int openFeedback;
  final bool feedbackOpen;
  final DateTime? feedbackDeadline;

  factory OperatorSettlementSummary.fromJson(Json j) => OperatorSettlementSummary(
    settlementId: intOf(j, 'settlementId'),
    batchCode: str(j, 'batchCode'),
    batchTitle: str(j, 'batchTitle'),
    revenuePool: intOf(j, 'revenuePool'),
    status: str(j, 'status'),
    openFeedback: intOf(j, 'openFeedback'),
    feedbackOpen: boolOf(j, 'feedbackOpen'),
    feedbackDeadline: dateOrNull(j, 'feedbackDeadline'),
  );
}

class BatchMoneySummary {
  const BatchMoneySummary({
    required this.contributed,
    required this.disbursed,
    required this.heldInAccount,
  });

  final int contributed;
  final int disbursed;
  final int heldInAccount;

  factory BatchMoneySummary.fromJson(Json j) {
    final b = (j['batch'] as Json?) ?? j;
    return BatchMoneySummary(
      contributed: intOf(b, 'contributed'),
      disbursed: intOf(b, 'disbursed'),
      heldInAccount: intOf(b, 'heldInAccount'),
    );
  }
}

class OperatorDecisionItem {
  const OperatorDecisionItem({
    required this.decisionNo,
    required this.kind,
    required this.proposal,
    required this.status,
    required this.eligibleCapital,
    required this.yesCapital,
    required this.noCapital,
    required this.yesPct,
    required this.noPct,
    this.closesAt,
    this.decidedAt,
    this.source,
    this.triggerThresholdPct,
    this.closeReason,
    this.survival,
  });

  final String? source, closeReason;
  final int? triggerThresholdPct;
  final SurvivalVote? survival;
  final String decisionNo;
  final String kind;
  final String proposal;
  final String status;
  final int eligibleCapital;
  final int yesCapital;
  final int noCapital;
  final double yesPct;
  final double noPct;
  final DateTime? closesAt;
  final DateTime? decidedAt;

  factory OperatorDecisionItem.fromJson(Json j) => OperatorDecisionItem(
    decisionNo: str(j, 'decisionNo'),
    kind: str(j, 'kind'),
    proposal: str(j, 'proposal'),
    status: str(j, 'status'),
    eligibleCapital: intOf(j, 'eligibleCapital'),
    yesCapital: intOf(j, 'yesCapital'),
    noCapital: intOf(j, 'noCapital'),
    yesPct: doubleOf(j, 'yesPct'),
    noPct: doubleOf(j, 'noPct'),
    closesAt: dateOrNull(j, 'closesAt'),
    decidedAt: dateOrNull(j, 'decidedAt'),
    source: strOrNull(j, 'source'),
    triggerThresholdPct: intOrNull(j, 'triggerThresholdPct'),
    closeReason: strOrNull(j, 'closeReason'),
    survival: SurvivalVote.fromJson(j['survival']),
  );
}

class SettlementConditionItem {
  const SettlementConditionItem({required this.description, required this.met, required this.pending});
  final String description;
  final bool met;
  final int pending;

  factory SettlementConditionItem.fromJson(Json j) => SettlementConditionItem(
    description: str(j, 'description'),
    met: boolOf(j, 'met'),
    pending: intOf(j, 'pending'),
  );
}

class SiteVisitItem {
  const SiteVisitItem({
    required this.reportNo,
    required this.visitedAt,
    required this.boxCodes,
    required this.crabsSeen,
    required this.findings,
    this.distanceToFarmM,
  });

  final String reportNo;
  final DateTime? visitedAt;
  final List<String> boxCodes;
  final int crabsSeen;
  final String findings;
  final double? distanceToFarmM;

  factory SiteVisitItem.fromJson(Json j) => SiteVisitItem(
    reportNo: str(j, 'reportNo'),
    visitedAt: dateOrNull(j, 'visitedAt'),
    boxCodes: [for (final x in (j['boxCodes'] as List?) ?? const []) x.toString()],
    crabsSeen: intOf(j, 'crabsSeen'),
    findings: str(j, 'findings'),
    distanceToFarmM: doubleOrNull(j, 'distanceToFarmM'),
  );
}

/// Chi tiết Lô P để soạn/sửa (Wizard 4 bước).
class SpecOption {
  const SpecOption({
    required this.specCode,
    required this.name,
    this.sizeCode,
    this.gradeCode,
    this.refMinPricePerKg,
    this.refMaxPricePerKg,
    this.refMapePct,
    this.weightFromG,
    this.weightToG,
    this.weightBoundary,
    this.conversionWeightG,
  });
  final String specCode;
  final String name;
  final String? sizeCode;
  final String? gradeCode;
  final int? refMinPricePerKg;
  final int? refMaxPricePerKg;
  final double? refMapePct;
  final double? weightFromG;
  final double? weightToG;
  final String? weightBoundary;
  final int? conversionWeightG;

  factory SpecOption.fromJson(Json j) => SpecOption(
    specCode: str(j, 'specCode'),
    name: str(j, 'name'),
    sizeCode: strOrNull(j, 'sizeCode'),
    gradeCode: strOrNull(j, 'gradeCode'),
    refMinPricePerKg: intOrNull(j, 'refMinPricePerKg'),
    refMaxPricePerKg: intOrNull(j, 'refMaxPricePerKg'),
    refMapePct: doubleOrNull(j, 'refMapePct'),
    weightFromG: doubleOrNull(j, 'weightFromG'),
    weightToG: doubleOrNull(j, 'weightToG'),
    weightBoundary: strOrNull(j, 'weightBoundary'),
    conversionWeightG: intOrNull(j, 'conversionWeightG'),
  );
}

class CostPlanItemModel {
  const CostPlanItemModel({
    required this.costItemId,
    required this.category,
    required this.description,
    required this.quantity,
    required this.unit,
    required this.unitPrice,
    required this.amount,
    required this.actualAmount,
    required this.costBearer,
    this.basis,
  });

  final int costItemId;
  final String category;
  final String description;
  final double quantity;
  final String unit;
  final int unitPrice;
  final int amount;
  final int actualAmount;
  final String costBearer;
  final String? basis;

  factory CostPlanItemModel.fromJson(Json j) => CostPlanItemModel(
    costItemId: intOf(j, 'costItemId'),
    category: str(j, 'category', 'Other'),
    description: str(j, 'description'),
    quantity: doubleOf(j, 'quantity'),
    unit: str(j, 'unit'),
    unitPrice: intOf(j, 'unitPrice'),
    amount: intOf(j, 'amount'),
    actualAmount: intOf(j, 'actualAmount'),
    costBearer: str(j, 'costBearer', 'Batch'),
    basis: strOrNull(j, 'basis'),
  );
}

class CostMilestoneModel {
  const CostMilestoneModel({
    required this.no,
    required this.kind,
    required this.name,
    required this.pct,
    required this.plannedAmount,
    required this.unlockCondition,
  });

  final int no;
  final String kind;
  final String name;
  final double pct;
  final int plannedAmount;
  final String unlockCondition;

  factory CostMilestoneModel.fromJson(Json j) => CostMilestoneModel(
    no: intOf(j, 'no'),
    kind: str(j, 'kind', 'Custom'),
    name: str(j, 'name'),
    pct: doubleOf(j, 'pct'),
    plannedAmount: intOf(j, 'plannedAmount'),
    unlockCondition: str(j, 'unlockCondition'),
  );
}

class BatchCostPlanModel {
  const BatchCostPlanModel({
    required this.versionNo,
    required this.status,
    required this.total,
    required this.costPerCrab,
    required this.lockedTotal,
    required this.items,
    required this.milestones,
    this.lockedAt,
    this.seedWeightTolerancePct,
  });

  final int versionNo;
  final String status;
  final int total;
  final int costPerCrab;
  final int lockedTotal;
  final List<CostPlanItemModel> items;
  final List<CostMilestoneModel> milestones;
  final DateTime? lockedAt;

  /// Sai số khối lượng cua (±%) người nuôi đã khai; lô cũ không có.
  final double? seedWeightTolerancePct;

  factory BatchCostPlanModel.fromJson(Json j) => BatchCostPlanModel(
    versionNo: intOf(j, 'versionNo', 1),
    status: str(j, 'status', 'Draft'),
    total: intOf(j, 'total'),
    costPerCrab: intOf(j, 'costPerCrab'),
    lockedTotal: intOf(j, 'lockedTotal'),
    lockedAt: dateOrNull(j, 'lockedAt'),
    seedWeightTolerancePct: doubleOrNull(j, 'seedWeightTolerancePct'),
    items: [for (final i in asJsonList(j['items'])) CostPlanItemModel.fromJson(i)],
    milestones: [for (final m in asJsonList(j['milestones'])) CostMilestoneModel.fromJson(m)],
  );
}

class BatchOfferDraftItem {
  const BatchOfferDraftItem({
    required this.specCode,
    required this.pricePerKg,
    required this.conversionWeightG,
    required this.offeredQuantity,
  });
  final String specCode;
  final int pricePerKg;
  final int conversionWeightG;
  final int offeredQuantity;

  factory BatchOfferDraftItem.fromJson(Json j) => BatchOfferDraftItem(
    specCode: str(j, 'specCode'),
    pricePerKg: intOf(j, 'pricePerKg'),
    conversionWeightG: intOf(j, 'conversionWeightG'),
    offeredQuantity: intOf(j, 'offeredQuantity'),
  );
}

class RemunerationTierModel {
  const RemunerationTierModel({required this.survivalFromPct, required this.survivalToPct, required this.ratePct});
  final double survivalFromPct;
  final double survivalToPct;
  final double ratePct;

  factory RemunerationTierModel.fromJson(Json j) => RemunerationTierModel(
    survivalFromPct: doubleOf(j, 'survivalFromPct'),
    survivalToPct: doubleOf(j, 'survivalToPct'),
    ratePct: doubleOf(j, 'ratePct'),
  );
}

class BatchDetailModel {
  const BatchDetailModel({
    required this.batchCode,
    required this.title,
    required this.status,
    required this.batchMode,
    required this.crabType,
    required this.plannedQuantity,
    required this.hasHolding,
    this.fundedQuantity,
    this.holdingDays,
    this.restockCutoffDays = 15,
    this.expectedAvgWeightG = 300,
    this.expectedGrade,
    this.saleDays = 14,
    this.deliveryRadiusKm = 50,
    this.dispatchSiteId,
    this.expectedReceiptDate = '',
    this.minViableCapital = 0,
    this.minViableBasis = '',
    this.targetCapital = 0,
    this.survivalThresholdPct = 85,
    this.baseRemunerationPct,
    this.floorPricePerKg,
    this.offtakeBuyerPartyId,
    this.offtakeBuyerName,
    this.settlementBasis = 'StandardCost',
    this.canEdit = false,
    this.canSubmit = false,
    this.canCancel = false,
    this.rejectionReason,
    this.offers = const [],
    this.remunerationTiers = const [],
    this.costPlan,
    this.minPreorderRatioPct,
    this.sourcingLeadDays = 3,
    this.plannedSupplier,
    this.sourcingPolicy = 'Legacy',
    this.sourcingTermsVersion = 1,
    this.supplierTerms,
    this.allowRestock = true,
    this.seedPayoutMode,
  });

  /// Nơi bán cua đầu vào người nuôi khai khi tạo Lô (tên, số điện thoại).
  final DirectoryParty? plannedSupplier;
  final String batchCode;
  final String title;
  final String status;
  final String batchMode;
  final String crabType;
  final int plannedQuantity;
  final bool hasHolding;
  final int? fundedQuantity;
  final int? holdingDays;
  final int restockCutoffDays;
  final int expectedAvgWeightG;
  final String? expectedGrade;
  final int saleDays;
  final double deliveryRadiusKm;
  final int? dispatchSiteId;
  final String expectedReceiptDate;
  final int minViableCapital;
  final String minViableBasis;
  final int targetCapital;
  final double? survivalThresholdPct;
  final double? baseRemunerationPct;
  final int? floorPricePerKg;
  final int? offtakeBuyerPartyId;
  final String? offtakeBuyerName;
  final String settlementBasis;
  final bool canEdit;
  final bool canSubmit;
  final bool canCancel;
  final String? rejectionReason;
  final List<BatchOfferDraftItem> offers;
  final List<RemunerationTierModel> remunerationTiers;
  final BatchCostPlanModel? costPlan;
  final double? minPreorderRatioPct;
  final int sourcingLeadDays;
  final String sourcingPolicy;
  final int sourcingTermsVersion;
  final SupplierTermsSummaryModel? supplierTerms;
  final bool allowRestock;

  final String? seedPayoutMode;

  bool get isSingleSupplierV2 => sourcingTermsVersion == 2;

  /// CrabShare trả tiền cua thẳng cho nhà cung cấp; Lô cũ hoàn tiền qua hộ nuôi.
  bool get paysSupplierDirectly => seedPayoutMode == 'DirectToSupplier';

  factory BatchDetailModel.fromJson(Json j) {
    final site = j['dispatchSite'] as Json?;
    final buyer = j['offtakeBuyer'] as Json?;
    return BatchDetailModel(
      batchCode: str(j, 'batchCode'),
      title: str(j, 'title'),
      status: str(j, 'status'),
      batchMode: str(j, 'batchMode', 'P'),
      crabType: str(j, 'crabType', 'FatteningMudCrab'),
      plannedQuantity: intOf(j, 'plannedQuantity'),
      hasHolding: boolOf(j, 'hasHolding', true),
      fundedQuantity: intOrNull(j, 'fundedQuantity'),
      holdingDays: intOrNull(j, 'holdingDays'),
      restockCutoffDays: intOf(j, 'restockCutoffDays', 15),
      expectedAvgWeightG: intOf(j, 'expectedAvgWeightG', 300),
      expectedGrade: strOrNull(j, 'expectedGrade'),
      saleDays: intOf(j, 'saleDays', 14),
      deliveryRadiusKm: doubleOf(j, 'deliveryRadiusKm', 50),
      dispatchSiteId: site == null ? null : intOrNull(site, 'siteId'),
      expectedReceiptDate: str(j, 'expectedReceiptDate'),
      minViableCapital: intOf(j, 'minViableCapital'),
      minViableBasis: str(j, 'minViableBasis'),
      targetCapital: intOf(j, 'targetCapital'),
      survivalThresholdPct: doubleOrNull(j, 'survivalThresholdPct'),
      baseRemunerationPct: doubleOrNull(j, 'baseRemunerationPct'),
      floorPricePerKg: intOrNull(j, 'floorPricePerKg'),
      offtakeBuyerPartyId: buyer == null ? null : intOrNull(buyer, 'partyId'),
      offtakeBuyerName: buyer == null ? null : strOrNull(buyer, 'legalName'),
      settlementBasis: str(j, 'settlementBasis', 'StandardCost'),
      canEdit: boolOf(j, 'canEdit'),
      canSubmit: boolOf(j, 'canSubmit'),
      canCancel: boolOf(j, 'canCancel'),
      rejectionReason: strOrNull(j, 'rejectionReason'),
      offers: [for (final o in asJsonList(j['offers'])) BatchOfferDraftItem.fromJson(o)],
      remunerationTiers: [for (final t in asJsonList(j['remunerationTiers'])) RemunerationTierModel.fromJson(t)],
      costPlan: j['costPlan'] is Json ? BatchCostPlanModel.fromJson(asJson(j['costPlan'])) : null,
      minPreorderRatioPct: doubleOrNull(j, 'minPreorderRatioPct'),
      sourcingLeadDays: intOf(j, 'sourcingLeadDays', 3),
      plannedSupplier: j['plannedSupplier'] is Json
          ? DirectoryParty.fromJson({'partyType': 'Supplier', ...asJson(j['plannedSupplier'])})
          : null,
      sourcingPolicy: str(j, 'sourcingPolicy', 'Legacy'),
      sourcingTermsVersion: intOf(j, 'sourcingTermsVersion', 1),
      supplierTerms: j['supplierTerms'] is Json ? SupplierTermsSummaryModel.fromJson(asJson(j['supplierTerms'])) : null,
      allowRestock: boolOf(j, 'allowRestock', true),
      seedPayoutMode: strOrNull(j, 'seedPayoutMode'),
    );
  }
}

class SupplierTermsSummaryModel {
  const SupplierTermsSummaryModel({
    required this.termsVersion,
    this.supplierPartyId,
    this.supplierName,
    this.supplierVerificationStatus,
    this.supplierRoleActive = false,
    this.inputWeightBracketId,
    this.inputMinWeightG,
    this.inputMaxWeightG,
    this.inputRepresentativeWeightG,
    this.pricePerKgVnd,
    this.plannedSeedBudgetVnd,
    this.replacementWindowHours,
    this.creditDays,
    this.priceValidUntil,
    this.agreementDocId,
    this.agreementStatus,
    this.agreementNote,
  });

  final int termsVersion;
  final int? supplierPartyId;
  final String? supplierName;
  final String? supplierVerificationStatus;
  final bool supplierRoleActive;
  final String? inputWeightBracketId;
  final int? inputMinWeightG;
  final int? inputMaxWeightG;
  final int? inputRepresentativeWeightG;
  final int? pricePerKgVnd;
  final int? plannedSeedBudgetVnd;
  final int? replacementWindowHours;
  final int? creditDays;
  final String? priceValidUntil;
  final int? agreementDocId;
  final String? agreementStatus;
  final String? agreementNote;

  factory SupplierTermsSummaryModel.fromJson(Json j) => SupplierTermsSummaryModel(
    termsVersion: intOf(j, 'termsVersion', 1),
    supplierPartyId: intOrNull(j, 'supplierPartyId'),
    supplierName: strOrNull(j, 'supplierName'),
    supplierVerificationStatus: strOrNull(j, 'supplierVerificationStatus'),
    supplierRoleActive: boolOf(j, 'supplierRoleActive'),
    inputWeightBracketId: strOrNull(j, 'inputWeightBracketId'),
    inputMinWeightG: intOrNull(j, 'inputMinWeightG'),
    inputMaxWeightG: intOrNull(j, 'inputMaxWeightG'),
    inputRepresentativeWeightG: intOrNull(j, 'inputRepresentativeWeightG'),
    pricePerKgVnd: intOrNull(j, 'pricePerKgVnd'),
    plannedSeedBudgetVnd: intOrNull(j, 'plannedSeedBudgetVnd'),
    replacementWindowHours: intOrNull(j, 'replacementWindowHours'),
    creditDays: intOrNull(j, 'creditDays'),
    priceValidUntil: strOrNull(j, 'priceValidUntil'),
    agreementDocId: intOrNull(j, 'agreementDocId'),
    agreementStatus: strOrNull(j, 'agreementStatus'),
    agreementNote: strOrNull(j, 'agreementNote'),
  );
}

class QcScheduleSlotOption {
  const QcScheduleSlotOption({
    required this.slotCode,
    required this.label,
    required this.available,
    this.unavailableReason,
  });

  final String slotCode;
  final String label;
  final bool available;
  final String? unavailableReason;

  factory QcScheduleSlotOption.fromJson(Json j) => QcScheduleSlotOption(
    slotCode: str(j, 'slotCode'),
    label: str(j, 'label'),
    available: boolOf(j, 'available'),
    unavailableReason: strOrNull(j, 'unavailableReason'),
  );
}

class ScheduleSlotsResult {
  const ScheduleSlotsResult({
    this.date,
    this.slots = const [],
    this.recommendedSlotCode,
    this.replacementDueAt,
    this.priceValidUntil,
  });

  final String? date;
  final List<QcScheduleSlotOption> slots;
  final String? recommendedSlotCode;
  final DateTime? replacementDueAt;
  final String? priceValidUntil;

  factory ScheduleSlotsResult.fromJson(Json j) => ScheduleSlotsResult(
    date: strOrNull(j, 'date'),
    slots: [for (final s in asJsonList(j['slots'])) QcScheduleSlotOption.fromJson(s)],
    recommendedSlotCode: strOrNull(j, 'recommendedSlotCode'),
    replacementDueAt: dateOrNull(j, 'replacementDueAt'),
    priceValidUntil: strOrNull(j, 'priceValidUntil'),
  );
}

class SourcingConfirmPreviewModel {
  const SourcingConfirmPreviewModel({
    required this.termsVersion,
    required this.sourcingTermsVersion,
    this.supplierPartyId,
    this.supplierName,
    this.supplierVerificationStatus,
    required this.fundedQuantity,
    this.inputWeightBracketId,
    this.minWeightG,
    this.maxWeightG,
    this.representativeWeightG,
    this.seedWeightTolerancePct,
    required this.pricePerKgVnd,
    required this.estimatedWeightKg,
    required this.seedBudgetVnd,
    required this.replacementWindowHours,
    required this.creditDays,
    this.expectedDeliveryDate,
    this.priceValidUntil,
    required this.canConfirm,
    this.blockedReason,
    this.existingPoNo,
    this.receivingSiteId,
    this.receivingSiteName,
    this.receivingSiteAddress,
    this.availableSlots = const [],
    this.recommendedSlotCode,
    this.canConfirmDeliverySchedule = false,
    this.canReconfirmPrice = false,
    this.existingPoStatus,
    this.scheduleVersion = 0,
    this.scheduleStatus,
    this.waitingReason,
    this.waitingDetail,
    this.responseDueAt,
    this.attemptNo,
    this.maxAutoAttempts,
    this.regionFilterEnabled = false,
    this.siteProvinceCode,
    this.siteProvinceName,
    this.canRecoverExpiredSchedule = false,
    this.scheduleRecoveryRequiresAdmin = false,
    this.originalExpectedDeliveryDate,
    this.scheduleOverdue = false,
    this.initialDeliveryDueAt,
    this.scheduleDueAt,
    this.extensionLimitAt,
    this.serverNow,
    this.extensionUsed = false,
    this.supplierChangeUsed = false,
    this.procurementCaseStatus,
    this.waitingFor,
    this.blockedReasons = const [],
    this.caseVersion = 0,
    this.isInitialDeliveryDateExpired = false,
  });

  final int termsVersion;
  final int sourcingTermsVersion;
  final int? supplierPartyId;
  final String? supplierName;
  final String? supplierVerificationStatus;
  final int fundedQuantity;
  final String? inputWeightBracketId;
  final int? minWeightG;
  final int? maxWeightG;
  final int? representativeWeightG;
  final double? seedWeightTolerancePct;
  final int pricePerKgVnd;
  final double estimatedWeightKg;
  final int seedBudgetVnd;
  final int replacementWindowHours;
  final int creditDays;
  final String? expectedDeliveryDate;
  final String? priceValidUntil;
  final bool canConfirm;
  final String? blockedReason;
  final String? existingPoNo;
  final int? receivingSiteId;
  final String? receivingSiteName;
  final String? receivingSiteAddress;
  final List<QcScheduleSlotOption> availableSlots;
  final String? recommendedSlotCode;
  final bool canConfirmDeliverySchedule;
  final bool canReconfirmPrice;
  final String? existingPoStatus;
  final int scheduleVersion;
  final String? scheduleStatus;
  final String? waitingReason;
  final String? waitingDetail;
  final DateTime? responseDueAt;
  final int? attemptNo;
  final int? maxAutoAttempts;
  final bool regionFilterEnabled;
  final String? siteProvinceCode;
  final String? siteProvinceName;
  final bool canRecoverExpiredSchedule;
  final bool scheduleRecoveryRequiresAdmin;
  final String? originalExpectedDeliveryDate;
  final bool scheduleOverdue;
  final DateTime? initialDeliveryDueAt;
  final DateTime? scheduleDueAt;
  final DateTime? extensionLimitAt;
  final DateTime? serverNow;
  final bool extensionUsed;
  final bool supplierChangeUsed;
  final String? procurementCaseStatus;
  final String? waitingFor;
  final List<String> blockedReasons;
  final int caseVersion;
  final bool isInitialDeliveryDateExpired;

  factory SourcingConfirmPreviewModel.fromJson(Json j) => SourcingConfirmPreviewModel(
    termsVersion: intOf(j, 'termsVersion', 1),
    sourcingTermsVersion: intOf(j, 'sourcingTermsVersion', 2),
    supplierPartyId: intOrNull(j, 'supplierPartyId'),
    supplierName: strOrNull(j, 'supplierName'),
    supplierVerificationStatus: strOrNull(j, 'supplierVerificationStatus'),
    fundedQuantity: intOf(j, 'fundedQuantity'),
    inputWeightBracketId: strOrNull(j, 'inputWeightBracketId'),
    minWeightG: intOrNull(j, 'minWeightG'),
    maxWeightG: intOrNull(j, 'maxWeightG'),
    representativeWeightG: intOrNull(j, 'representativeWeightG'),
    seedWeightTolerancePct: doubleOrNull(j, 'seedWeightTolerancePct'),
    pricePerKgVnd: intOf(j, 'pricePerKgVnd'),
    estimatedWeightKg: doubleOf(j, 'estimatedWeightKg'),
    seedBudgetVnd: intOf(j, 'seedBudgetVnd'),
    replacementWindowHours: intOf(j, 'replacementWindowHours', 24),
    creditDays: intOf(j, 'creditDays', 7),
    expectedDeliveryDate: strOrNull(j, 'expectedDeliveryDate'),
    priceValidUntil: strOrNull(j, 'priceValidUntil'),
    canConfirm: boolOf(j, 'canConfirm'),
    blockedReason: strOrNull(j, 'blockedReason'),
    existingPoNo: strOrNull(j, 'existingPoNo'),
    receivingSiteId: intOrNull(j, 'receivingSiteId'),
    receivingSiteName: strOrNull(j, 'receivingSiteName'),
    receivingSiteAddress: strOrNull(j, 'receivingSiteAddress'),
    availableSlots: [for (final s in asJsonList(j['availableSlots'])) QcScheduleSlotOption.fromJson(s)],
    recommendedSlotCode: strOrNull(j, 'recommendedSlotCode'),
    canConfirmDeliverySchedule: boolOf(j, 'canConfirmDeliverySchedule'),
    canReconfirmPrice: boolOf(j, 'canReconfirmPrice'),
    existingPoStatus: strOrNull(j, 'existingPoStatus'),
    scheduleVersion: intOf(j, 'scheduleVersion', 0),
    scheduleStatus: strOrNull(j, 'scheduleStatus'),
    waitingReason: strOrNull(j, 'waitingReason'),
    waitingDetail: strOrNull(j, 'waitingDetail'),
    responseDueAt: dateOrNull(j, 'responseDueAt'),
    initialDeliveryDueAt: dateOrNull(j, 'initialDeliveryDueAt'),
    scheduleDueAt: dateOrNull(j, 'scheduleDueAt'),
    extensionLimitAt: dateOrNull(j, 'extensionLimitAt'),
    serverNow: dateOrNull(j, 'serverNow'),
    extensionUsed: boolOf(j, 'extensionUsed'),
    supplierChangeUsed: boolOf(j, 'supplierChangeUsed'),
    procurementCaseStatus: strOrNull(j, 'procurementCaseStatus'),
    waitingFor: strOrNull(j, 'waitingFor'),
    blockedReasons: [for (final s in (j['blockedReasons'] as List?) ?? const []) s.toString()],
    caseVersion: intOf(j, 'caseVersion'),
    scheduleOverdue: boolOf(j, 'scheduleOverdue'),
    attemptNo: intOrNull(j, 'attemptNo'),
    maxAutoAttempts: intOrNull(j, 'maxAutoAttempts'),
    regionFilterEnabled: boolOf(j, 'regionFilterEnabled'),
    siteProvinceCode: strOrNull(j, 'siteProvinceCode'),
    siteProvinceName: strOrNull(j, 'siteProvinceName'),
    canRecoverExpiredSchedule: boolOf(j, 'canRecoverExpiredSchedule'),
    scheduleRecoveryRequiresAdmin: boolOf(j, 'scheduleRecoveryRequiresAdmin'),
    originalExpectedDeliveryDate: strOrNull(j, 'originalExpectedDeliveryDate'),
    isInitialDeliveryDateExpired: boolOf(j, 'isInitialDeliveryDateExpired'),
  );
}

class BatchSupplierPayablesModel {
  const BatchSupplierPayablesModel({
    this.sourcingTermsVersion = 1,
    this.payablePolicyVersion = 1,
    this.seedBudgetVnd = 0,
    this.netPayableVnd = 0,
    this.operatorOverageVnd = 0,
    this.underBudgetVnd = 0,
    this.isProvisional = false,
    this.dueDateStatus,
    this.commonEffectiveDueDate,
    this.totalPrincipalVnd = 0,
    this.totalVerifiedPaidVnd = 0,
    this.totalPendingPaidVnd = 0,
    this.totalRemainingVnd = 0,
    this.totalReportableRemainingVnd = 0,
    this.overdueCount = 0,
    this.canReportPayment = false,
    this.blockedReason,
    this.paysSupplierDirectly = false,
    this.platformPayVnd = 0,
  });

  final bool paysSupplierDirectly;

  /// Phần tiền cua CrabShare còn phải trả thẳng nhà cung cấp.
  final int platformPayVnd;
  final int sourcingTermsVersion;
  final int payablePolicyVersion;
  final int seedBudgetVnd;
  final int netPayableVnd;
  final int operatorOverageVnd;
  final int underBudgetVnd;
  final bool isProvisional;
  final String? dueDateStatus;
  final String? commonEffectiveDueDate;
  final int totalPrincipalVnd;
  final int totalVerifiedPaidVnd;
  final int totalPendingPaidVnd;
  final int totalRemainingVnd;
  final int totalReportableRemainingVnd;
  final int overdueCount;
  final bool canReportPayment;
  final String? blockedReason;

  factory BatchSupplierPayablesModel.fromJson(Json j) => BatchSupplierPayablesModel(
    sourcingTermsVersion: intOf(j, 'sourcingTermsVersion', 1),
    payablePolicyVersion: intOf(j, 'payablePolicyVersion', 1),
    seedBudgetVnd: intOf(j, 'seedBudgetVnd'),
    netPayableVnd: intOf(j, 'netPayableVnd'),
    operatorOverageVnd: intOf(j, 'operatorOverageVnd'),
    underBudgetVnd: intOf(j, 'underBudgetVnd'),
    isProvisional: boolOf(j, 'isProvisional'),
    dueDateStatus: strOrNull(j, 'dueDateStatus'),
    commonEffectiveDueDate: strOrNull(j, 'commonEffectiveDueDate'),
    totalPrincipalVnd: intOf(j, 'totalPrincipalVnd'),
    totalVerifiedPaidVnd: intOf(j, 'totalVerifiedPaidVnd'),
    totalPendingPaidVnd: intOf(j, 'totalPendingPaidVnd'),
    totalRemainingVnd: intOf(j, 'totalRemainingVnd'),
    totalReportableRemainingVnd: intOf(j, 'totalReportableRemainingVnd'),
    overdueCount: intOf(j, 'overdueCount'),
    canReportPayment: boolOf(j, 'canReportPayment'),
    blockedReason: strOrNull(j, 'blockedReason'),
    paysSupplierDirectly: boolOf(j, 'paysSupplierDirectly'),
    platformPayVnd: intOf(j, 'platformPayVnd'),
  );
}

/// Tài khoản nhận tiền của nhà cung cấp cua: bản đang dùng và bản vừa khai.
class SupplierAccountModel {
  const SupplierAccountModel({required this.supplierName, this.verified = false, this.line, this.state, this.reviewNote});

  final String supplierName;
  final bool verified;

  /// Ngân hàng và bốn số cuối.
  final String? line;

  /// Pending, Verified, Rejected; null khi chưa khai.
  final String? state;
  final String? reviewNote;

  bool get ready => verified || state == 'Pending';

  factory SupplierAccountModel.fromJson(Json j) {
    final verified = j['verified'] is Json ? asJson(j['verified']) : null;
    final proposed = j['proposed'] is Json ? asJson(j['proposed']) : null;
    final shown = proposed ?? verified;
    return SupplierAccountModel(
      supplierName: str(j, 'supplierName'),
      verified: verified != null,
      line: shown == null ? null : '${str(shown, 'bankCode')} · ${str(shown, 'accountNo')}',
      state: shown == null ? null : str(shown, 'state'),
      reviewNote: shown == null ? null : strOrNull(shown, 'reviewNote'),
    );
  }
}
