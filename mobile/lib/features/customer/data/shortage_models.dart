/// Mô hình phản hồi thiếu size sau QC (Việc 3A) và quyền mở bán của Lô (WF-02 / WF-04).
class ShortageResponseItem {
  const ShortageResponseItem({
    required this.shortageId,
    required this.batchCode,
    required this.orderNo,
    required this.trancheId,
    required this.trancheSeq,
    required this.lineId,
    required this.specCode,
    required this.specName,
    required this.version,
    required this.orderedCrabs,
    required this.allocatedCrabs,
    required this.missingCrabs,
    required this.estimatedRefundAccept,
    required this.estimatedRefundCancel,
    required this.status,
    required this.issuedAt,
    required this.expiresAt,
    this.respondedAt,
    this.note,
    required this.refundAmount,
    this.refundInstructionId,
  });

  final int shortageId;
  final String batchCode;
  final String orderNo;
  final int trancheId;
  final int trancheSeq;
  final int lineId;
  final String specCode;
  final String specName;
  final int version;
  final int orderedCrabs;
  final int allocatedCrabs;
  final int missingCrabs;
  final int estimatedRefundAccept;
  final int estimatedRefundCancel;
  final String status;
  final DateTime issuedAt;
  final DateTime expiresAt;
  final DateTime? respondedAt;
  final String? note;
  final int refundAmount;
  final int? refundInstructionId;

  bool get isPending => status == 'Pending';
  bool isExpiredAt(DateTime now) => !now.isBefore(expiresAt);

  factory ShortageResponseItem.fromJson(Map<String, dynamic> j) => ShortageResponseItem(
        shortageId: (j['shortageId'] as num).toInt(),
        batchCode: j['batchCode'] as String? ?? '',
        orderNo: j['orderNo'] as String? ?? '',
        trancheId: (j['trancheId'] as num).toInt(),
        trancheSeq: (j['trancheSeq'] as num?)?.toInt() ?? 1,
        lineId: (j['lineId'] as num).toInt(),
        specCode: j['specCode'] as String? ?? '',
        specName: j['specName'] as String? ?? '',
        version: (j['version'] as num?)?.toInt() ?? 1,
        orderedCrabs: (j['orderedCrabs'] as num?)?.toInt() ?? 0,
        allocatedCrabs: (j['allocatedCrabs'] as num?)?.toInt() ?? 0,
        missingCrabs: (j['missingCrabs'] as num?)?.toInt() ?? 0,
        estimatedRefundAccept: (j['estimatedRefundAccept'] as num?)?.toInt() ?? 0,
        estimatedRefundCancel: (j['estimatedRefundCancel'] as num?)?.toInt() ?? 0,
        status: j['status'] as String? ?? 'Pending',
        issuedAt: DateTime.parse(j['issuedAt'] as String),
        expiresAt: DateTime.parse(j['expiresAt'] as String),
        respondedAt: j['respondedAt'] == null ? null : DateTime.parse(j['respondedAt'] as String),
        note: j['note'] as String?,
        refundAmount: (j['refundAmount'] as num?)?.toInt() ?? 0,
        refundInstructionId: (j['refundInstructionId'] as num?)?.toInt(),
      );
}

class SellingPermissionSummary {
  const SellingPermissionSummary({
    required this.canOfftake,
    required this.canWholesale,
    required this.canDirectOffPlatformSale,
    this.salesCloseAt,
    this.blockedReason,
  });

  final bool canOfftake;
  final bool canWholesale;
  final bool canDirectOffPlatformSale;
  final DateTime? salesCloseAt;
  final String? blockedReason;

  factory SellingPermissionSummary.fromJson(Map<String, dynamic> j) => SellingPermissionSummary(
        canOfftake: j['canOfftake'] as bool? ?? false,
        canWholesale: j['canWholesale'] as bool? ?? false,
        canDirectOffPlatformSale: j['canDirectOffPlatformSale'] as bool? ?? false,
        salesCloseAt: j['salesCloseAt'] == null ? null : DateTime.parse(j['salesCloseAt'] as String),
        blockedReason: j['blockedReason'] as String?,
      );
}

class WholesaleWindowInfo {
  const WholesaleWindowInfo({this.salesCloseAt, this.maxReceiveAt});
  final DateTime? salesCloseAt;
  final DateTime? maxReceiveAt;

  bool isReceiveAllowed(DateTime receiveAt) => maxReceiveAt == null || !receiveAt.isAfter(maxReceiveAt!);
  bool isOpenAt(DateTime now) => salesCloseAt == null || now.isBefore(salesCloseAt!);

  factory WholesaleWindowInfo.fromJson(Map<String, dynamic> j) => WholesaleWindowInfo(
        salesCloseAt: j['salesCloseAt'] == null ? null : DateTime.parse(j['salesCloseAt'] as String),
        maxReceiveAt: j['maxReceiveAt'] == null ? null : DateTime.parse(j['maxReceiveAt'] as String),
      );
}
