import 'package:intl/intl.dart';

import '../../../core/api/json.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/vietqr_sheet.dart';

export 'delivery_models.dart';

final _decimal = NumberFormat.decimalPattern('vi_VN');

/// 5.2 → "5,2 kg"; null → "—".
String formatKg(num? kg) => kg == null ? '—' : '${_decimal.format(kg)} kg';

/// "30 con · 9,4 kg".
String crabsAndKg(int crabs, num? kg) => '$crabs con · ${formatKg(kg)}';

/// 12/11 08:30 theo giờ máy.
String formatDayTime(DateTime value) =>
    DateFormat('dd/MM HH:mm').format(value.toLocal());

/// Yêu cầu chuyển khoản còn chờ: tiền cọc của đơn hoặc phần còn lại của một chuyến giao.
class PaymentStart {
  const PaymentStart({
    required this.referenceCode,
    required this.amount,
    required this.status,
    this.paymentRequestId = 0,
    this.expiresAt,
    this.qrContent,
    this.accountNo = '',
    this.providerName,
  });

  final int paymentRequestId;
  final String referenceCode;
  final int amount;
  final String status;
  final DateTime? expiresAt;
  final String? qrContent;
  final String accountNo;
  final String? providerName;

  PaymentRequestInfo toPaymentRequestInfo(String batchCode) =>
      PaymentRequestInfo(
        paymentRequestId: paymentRequestId,
        purpose: 'PreOrder',
        status: status.isEmpty ? 'Pending' : status,
        batchCode: batchCode,
        referenceCode: referenceCode,
        amount: amount,
        qrContent: qrContent,
        expiresAt:
            expiresAt ?? DateTime.now().add(const Duration(minutes: 15)),
        accountNo: accountNo,
        providerName: providerName,
      );

  factory PaymentStart.fromJson(Json j) => PaymentStart(
    paymentRequestId: intOf(j, 'paymentRequestId'),
    referenceCode: str(j, 'referenceCode'),
    amount: intOf(j, 'amount'),
    status: str(j, 'status', 'Pending'),
    expiresAt: dateOrNull(j, 'expiresAt'),
    qrContent: strOrNull(j, 'qrContent'),
    accountNo: str(j, 'batchAccountNo', str(j, 'accountNo')),
    providerName: strOrNull(j, 'providerName'),
  );
}

class PreorderLine {
  const PreorderLine({
    required this.specCode,
    required this.specName,
    required this.mode,
    required this.qtyCrabs,
    required this.qtyKg,
    required this.convertedCrabs,
    required this.pricePerKg,
    required this.estimatedValue,
  });
  final String specCode;
  final String specName;
  final String mode;
  final int? qtyCrabs;
  final double? qtyKg;
  final int convertedCrabs;
  final int pricePerKg;
  final int estimatedValue;

  /// Số lượng theo đúng đơn vị khách đã đặt.
  String get quantity =>
      mode == 'ByKg' ? formatKg(qtyKg) : '${qtyCrabs ?? 0} con';

  factory PreorderLine.fromJson(Json j) => PreorderLine(
    specCode: str(j, 'specCode'),
    specName: str(j, 'specName'),
    mode: str(j, 'mode', 'ByCount'),
    qtyCrabs: intOrNull(j, 'qtyCrabs'),
    qtyKg: doubleOrNull(j, 'qtyKg'),
    convertedCrabs: intOf(j, 'convertedCrabs'),
    pricePerKg: intOf(j, 'pricePerKg'),
    estimatedValue: intOf(j, 'estimatedValue'),
  );
}

class TrancheLine {
  const TrancheLine({
    required this.specCode,
    required this.qtyCrabs,
    required this.qtyKg,
  });
  final String specCode;
  final int? qtyCrabs;
  final double? qtyKg;

  String get quantity =>
      qtyKg != null ? formatKg(qtyKg) : '${qtyCrabs ?? 0} con';

  factory TrancheLine.fromJson(Json j) => TrancheLine(
    specCode: str(j, 'specCode'),
    qtyCrabs: intOrNull(j, 'qtyCrabs'),
    qtyKg: doubleOrNull(j, 'qtyKg'),
  );
}

class OrderTranche {
  const OrderTranche({
    this.trancheId = 0,
    required this.seq,
    required this.dueDate,
    required this.status,
    required this.lines,
    this.deliveryFee,
    this.promisedAt,
    this.proposedAt,
    this.scheduleReason,
    this.scheduleVersion,
    this.scheduleRefund,
  });
  final int trancheId;
  final int seq;
  final DateTime? dueDate;
  final String status;
  final List<TrancheLine> lines;
  final int? deliveryFee;
  final DateTime? promisedAt;
  final DateTime? proposedAt;
  final String? scheduleReason;
  final String? scheduleVersion;
  final int? scheduleRefund;

  bool get hasPendingSchedule =>
      proposedAt != null &&
      scheduleVersion != null &&
      scheduleVersion!.isNotEmpty;

  factory OrderTranche.fromJson(Json j) => OrderTranche(
    trancheId: intOf(j, 'trancheId'),
    seq: intOf(j, 'seq'),
    dueDate: dateOrNull(j, 'dueDate'),
    status: str(j, 'status'),
    deliveryFee: intOrNull(j, 'deliveryFee'),
    promisedAt: dateOrNull(j, 'promisedAt'),
    proposedAt: dateOrNull(j, 'proposedAt'),
    scheduleReason: strOrNull(j, 'scheduleReason'),
    scheduleVersion: strOrNull(j, 'scheduleVersion'),
    scheduleRefund: intOrNull(j, 'scheduleRefund'),
    lines: [for (final l in asJsonList(j['lines'])) TrancheLine.fromJson(l)],
  );
}

class Preorder {
  const Preorder({
    required this.orderNo,
    required this.batchCode,
    this.batchTitle,
    required this.status,
    required this.estimatedValue,
    required this.depositAmount,
    required this.convertedCrabs,
    required this.placedAt,
    required this.holdExpiresAt,
    required this.deliveryAddress,
    required this.deliveryDistanceKm,
    required this.lines,
    required this.tranches,
    required this.deposit,
    required this.cancelReason,
    this.outsideRadius = false,
    this.deliveryTerms,
    this.deliveryFeeTotal,
    this.qualityWaiverAccepted = false,
    this.isPrepaidResale = false,
    this.cancellationClosesAt,
    this.cancellationDepositLoss,
    this.resalePaymentStatus,
  });
  final String orderNo;
  final String batchCode;
  final String? batchTitle;
  final String status;
  final int estimatedValue;
  final int depositAmount;
  final int convertedCrabs;
  final DateTime? placedAt;
  final DateTime? holdExpiresAt;
  final String deliveryAddress;
  final double? deliveryDistanceKm;
  final List<PreorderLine> lines;
  final List<OrderTranche> tranches;
  final PaymentStart? deposit;
  final String? cancelReason;
  final bool outsideRadius;
  final String? deliveryTerms;
  final int? deliveryFeeTotal;
  final bool qualityWaiverAccepted;
  final bool isPrepaidResale;
  final DateTime? cancellationClosesAt;
  final int? cancellationDepositLoss;
  final String? resalePaymentStatus;

  static const _open = {
    'PendingDeposit',
    'Deposited',
    'Confirmed',
    'Delivering',
    'Delivered',
    'CancelRequested',
  };
  static const _delivery = {'Confirmed', 'Delivering', 'Delivered'};
  static const _cancellable = {'PendingDeposit', 'Deposited', 'Confirmed'};

  bool get isOpen => _open.contains(status);
  bool get hasDeliveries => _delivery.contains(status);
  bool get isCancellable => _cancellable.contains(status);
  bool get isDelivered => status == 'Delivered' || status == 'Completed';
  bool get canResplit =>
      isCancellable &&
      !outsideRadius &&
      tranches.every((t) => t.status == 'Planned');

  String? get depositState => switch (status) {
    'PendingDeposit' => 'Pending',
    'Deposited' || 'CancelRequested' || 'Confirmed' || 'Delivering' => 'Held',
    'Delivered' || 'Completed' => 'Applied',
    'Forfeited' => 'Forfeited',
    'Refunded' => 'Refunded',
    _ => null,
  };

  OrderTranche? get nextTranche {
    final pending = [
      for (final t in tranches)
        if (const {'Planned', 'Allocated', 'Dispatched', 'Accepted'}
            .contains(t.status))
          t,
    ]..sort((a, b) => a.seq.compareTo(b.seq));
    return pending.isEmpty ? null : pending.first;
  }

  String specName(String specCode) {
    for (final l in lines) {
      if (l.specCode == specCode) return l.specName;
    }
    return specCode;
  }

  factory Preorder.fromJson(Json j) => Preorder(
    orderNo: str(j, 'orderNo'),
    batchCode: str(j, 'batchCode'),
    batchTitle: strOrNull(j, 'batchTitle'),
    status: str(j, 'status'),
    estimatedValue: intOf(j, 'estimatedValue'),
    depositAmount: intOf(j, 'depositAmount'),
    convertedCrabs: intOf(j, 'convertedCrabs'),
    placedAt: dateOrNull(j, 'placedAt'),
    holdExpiresAt: dateOrNull(j, 'holdExpiresAt'),
    deliveryAddress: str(j, 'deliveryAddress'),
    deliveryDistanceKm: doubleOrNull(j, 'deliveryDistanceKm'),
    lines: [for (final l in asJsonList(j['lines'])) PreorderLine.fromJson(l)],
    tranches: [
      for (final t in asJsonList(j['tranches'])) OrderTranche.fromJson(t),
    ],
    deposit: asJsonOrNull(j['deposit']) == null
        ? null
        : PaymentStart.fromJson(asJson(j['deposit'])),
    cancelReason: strOrNull(j, 'cancelReason'),
    outsideRadius: boolOf(j, 'outsideRadius'),
    deliveryTerms: strOrNull(j, 'deliveryTerms'),
    deliveryFeeTotal: intOrNull(j, 'deliveryFeeTotal'),
    qualityWaiverAccepted: boolOf(j, 'qualityWaiverAccepted'),
    isPrepaidResale: boolOf(j, 'isPrepaidResale'),
    cancellationClosesAt: dateOrNull(j, 'cancellationClosesAt'),
    cancellationDepositLoss: intOrNull(j, 'cancellationDepositLoss'),
    resalePaymentStatus: strOrNull(j, 'resalePaymentStatus'),
  );
}

class OpenBatch {
  const OpenBatch({
    required this.batchCode,
    required this.title,
    required this.crabType,
    required this.status,
    required this.prices,
    required this.sellableCrabs,
    required this.depositedPreorderCrabs,
    required this.preorderDeadline,
  });
  final String batchCode;
  final String title;
  final String crabType;
  final String status;
  final List<int> prices;
  final int sellableCrabs;
  final int depositedPreorderCrabs;
  final DateTime? preorderDeadline;

  static const _ended = {
    'Closed',
    'Cancelled',
    'Settlement',
    'Settling',
    'AwaitingSettlement',
    'Liquidating',
  };

  bool takesPreorders([DateTime? now]) =>
      prices.isNotEmpty &&
      !_ended.contains(status) &&
      (preorderDeadline == null ||
          preorderDeadline!.isAfter(now ?? DateTime.now()));

  int get remainingCrabs => sellableCrabs > depositedPreorderCrabs
      ? sellableCrabs - depositedPreorderCrabs
      : 0;

  String? get priceRange {
    if (prices.isEmpty) return null;
    final min = prices.reduce((a, b) => a < b ? a : b);
    final max = prices.reduce((a, b) => a > b ? a : b);
    return min == max
        ? '${formatVnd(min)} / kg'
        : '${formatVnd(min)} – ${formatVnd(max)} / kg';
  }

  factory OpenBatch.fromJson(Json j) => OpenBatch(
    batchCode: str(j, 'batchCode'),
    title: str(j, 'title'),
    crabType: str(j, 'crabType'),
    status: str(j, 'status'),
    prices: [for (final o in asJsonList(j['offers'])) intOf(o, 'pricePerKg')],
    sellableCrabs: intOf(j, 'sellableCrabs'),
    depositedPreorderCrabs: intOf(j, 'depositedPreorderCrabs'),
    preorderDeadline: dateOrNull(j, 'preorderDeadline'),
  );
}

class PreorderSpecAvailability {
  const PreorderSpecAvailability({
    required this.specCode,
    required this.specName,
    required this.pricePerKg,
    required this.conversionWeightG,
    required this.remaining,
  });

  final String specCode;
  final String specName;
  final int pricePerKg;
  final int conversionWeightG;
  final int remaining;

  factory PreorderSpecAvailability.fromJson(Json j) => PreorderSpecAvailability(
    specCode: str(j, 'specCode'),
    specName: str(j, 'specName'),
    pricePerKg: intOf(j, 'pricePerKg'),
    conversionWeightG: intOf(j, 'conversionWeightG', 350),
    remaining: intOf(j, 'remaining'),
  );
}

class PreorderBatchAvailability {
  const PreorderBatchAvailability({
    required this.batchCode,
    required this.depositRatePct,
    required this.minOrderCrabs,
    required this.remainingCrabs,
    required this.specs,
    this.batchTitle,
    this.crabType,
    this.expectedReceiptDate,
    this.deliveryRadiusKm,
    this.preorderBlockedReason,
  });

  final String batchCode;
  final String? batchTitle;
  final String? crabType;
  final int depositRatePct;
  final int minOrderCrabs;
  final int remainingCrabs;
  final DateTime? expectedReceiptDate;
  final double? deliveryRadiusKm;
  final String? preorderBlockedReason;
  final List<PreorderSpecAvailability> specs;

  factory PreorderBatchAvailability.fromJson(Json j) =>
      PreorderBatchAvailability(
        batchCode: str(j, 'batchCode'),
        batchTitle: strOrNull(j, 'title'),
        crabType: strOrNull(j, 'crabType'),
        depositRatePct: intOf(j, 'depositRatePct', 30),
        minOrderCrabs: intOf(j, 'minOrderCrabs', 10),
        remainingCrabs: intOf(j, 'remainingCrabs'),
        expectedReceiptDate: dateOrNull(j, 'expectedReceiptDate'),
        deliveryRadiusKm: doubleOrNull(j, 'deliveryRadiusKm'),
        preorderBlockedReason: strOrNull(j, 'preorderBlockedReason'),
        specs: [
          for (final s in asJsonList(j['specs']))
            PreorderSpecAvailability.fromJson(s),
        ],
      );
}

class DeliveryAreaInfo {
  const DeliveryAreaInfo({
    required this.outsideRadius,
    this.distanceKm,
    this.deliveryRadiusKm,
    this.hasCoordinates = true,
    this.longDistance = false,
    this.exceedsDeliveryLimit = false,
    this.dispatchSiteName,
    this.dispatchAddress,
    this.commitment,
    this.exactDistanceKm,
  });

  final bool outsideRadius;
  final double? distanceKm;
  final double? deliveryRadiusKm;
  final bool hasCoordinates;
  final bool longDistance;
  final bool exceedsDeliveryLimit;
  final String? dispatchSiteName;
  final String? dispatchAddress;
  final String? commitment;
  final double? exactDistanceKm;

  factory DeliveryAreaInfo.fromJson(Json j) => DeliveryAreaInfo(
    outsideRadius: boolOf(j, 'outsideRadius'),
    distanceKm: doubleOrNull(j, 'distanceKm'),
    deliveryRadiusKm: doubleOrNull(j, 'deliveryRadiusKm'),
    hasCoordinates: boolOf(j, 'hasCoordinates', true),
    longDistance: boolOf(j, 'longDistance'),
    exceedsDeliveryLimit: boolOf(j, 'exceedsDeliveryLimit'),
    dispatchSiteName: strOrNull(j, 'dispatchSiteName'),
    dispatchAddress: strOrNull(j, 'dispatchAddress'),
    commitment: strOrNull(j, 'commitment'),
    exactDistanceKm: doubleOrNull(j, 'exactDistanceKm'),
  );
}

/// Gói cua mất cọc bán lại giảm 20% (`GET /api/customer/resales`).
class ResalePack {
  const ResalePack({
    required this.code,
    required this.trancheId,
    required this.seq,
    required this.batchCode,
    required this.title,
    required this.count,
    required this.kg,
    required this.original,
    required this.total,
    this.earliestDispatchDate,
  });

  final String code;
  final int trancheId;
  final int seq;
  final String batchCode;
  final String title;
  final int count;
  final double kg;
  final int original;
  final int total;
  final DateTime? earliestDispatchDate;

  factory ResalePack.fromJson(Json j) => ResalePack(
    code: str(j, 'code'),
    trancheId: intOf(j, 'trancheId'),
    seq: intOf(j, 'seq'),
    batchCode: str(j, 'batchCode'),
    title: str(j, 'title'),
    count: intOf(j, 'count'),
    kg: doubleOf(j, 'kg'),
    original: intOf(j, 'original'),
    total: intOf(j, 'total'),
    earliestDispatchDate: dateOrNull(j, 'earliestDispatchDate'),
  );
}

/// Đơn mua lại cua mất cọc của khách (`GET /api/customer/resales/mine`).
class ResaleReceipt {
  const ResaleReceipt({
    required this.orderNo,
    required this.status,
    required this.total,
    required this.address,
    required this.pendingRefund,
    required this.paidRefund,
    required this.hasTranches,
    this.payment,
    this.sourceCode,
  });

  final String orderNo;
  final String status;
  final int total;
  final String address;
  final int pendingRefund;
  final int paidRefund;
  final bool hasTranches;
  final PaymentStart? payment;
  final String? sourceCode;

  factory ResaleReceipt.fromJson(Json j) => ResaleReceipt(
    orderNo: str(j, 'orderNo'),
    status: str(j, 'status'),
    total: intOf(j, 'total'),
    address: str(j, 'address'),
    pendingRefund: intOf(j, 'pendingRefund'),
    paidRefund: intOf(j, 'paidRefund'),
    hasTranches: boolOf(j, 'hasTranches'),
    payment: asJsonOrNull(j['payment']) == null
        ? null
        : PaymentStart.fromJson(asJson(j['payment'])),
    sourceCode: strOrNull(j, 'sourceCode'),
  );
}

class DeliveryQuoteFee {
  const DeliveryQuoteFee({required this.seq, required this.deliveryFee});
  final int seq;
  final int deliveryFee;

  factory DeliveryQuoteFee.fromJson(Json j) => DeliveryQuoteFee(
    seq: intOf(j, 'seq'),
    deliveryFee: intOf(j, 'deliveryFee'),
  );
}

class DeliveryQuoteInfo {
  const DeliveryQuoteInfo({
    required this.quoteId,
    required this.status,
    required this.deliveryAddress,
    this.terms,
    this.totalDeliveryFee,
    this.expiresAt,
    this.fees = const [],
    this.lines = const [],
    this.tranches = const [],
  });

  final int quoteId;
  final String status; // Requested | Offered | Declined | Expired | Accepted
  final String deliveryAddress;
  final String? terms;
  final int? totalDeliveryFee;
  final DateTime? expiresAt;
  final List<DeliveryQuoteFee> fees;
  final List<Json> lines;
  final List<Json> tranches;

  factory DeliveryQuoteInfo.fromJson(Json j) => DeliveryQuoteInfo(
    quoteId: intOf(j, 'quoteId'),
    status: str(j, 'status'),
    deliveryAddress: str(j, 'deliveryAddress'),
    terms: strOrNull(j, 'terms'),
    totalDeliveryFee: intOrNull(j, 'totalDeliveryFee'),
    expiresAt: dateOrNull(j, 'expiresAt'),
    fees: [for (final f in asJsonList(j['fees'])) DeliveryQuoteFee.fromJson(f)],
    lines: asJsonList(j['lines']),
    tranches: asJsonList(j['tranches']),
  );
}
