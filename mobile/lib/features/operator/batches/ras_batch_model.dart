/// Quy tắc tạo Lô P (RAS) dùng chung cho form mobile, chép từ web
/// (`rasBatchModel.ts`, `costPlanLogic.ts`, `BatchOffersEditor.tsx`, `vnPhone.ts`) để hai bên báo lỗi giống nhau.
library;

import '../../../core/api/json.dart';
import '../../../core/format/money.dart';
import '../data/operator_extended_models.dart';

// ---------- Cỡ cua đầu vào ----------

class InputWeightBracket {
  const InputWeightBracket(this.id, this.minG, this.maxG, this.midpointG);
  final String id;
  final int minG;
  final int maxG;
  final int midpointG;

  String get label => '$minG – ${maxG}g';
}

const _adultBrackets = [
  InputWeightBracket('150-200', 150, 200, 175),
  InputWeightBracket('200-250', 200, 250, 225),
  InputWeightBracket('250-300', 250, 300, 275),
  InputWeightBracket('300-350', 300, 350, 325),
];

const _legacyBracketMap = {
  '250-350': '250-300',
  '350-450': '300-350',
};

const _youngFemaleBrackets = [
  InputWeightBracket('100-125', 100, 125, 113),
  InputWeightBracket('125-150', 125, 150, 138),
  InputWeightBracket('150-200', 150, 200, 175),
  InputWeightBracket('200-250', 200, 250, 225),
];

List<InputWeightBracket> inputBracketsFor(String crabType) =>
    crabType == 'YoungFemaleCrab' ? _youngFemaleBrackets : _adultBrackets;

String defaultBracketId(String crabType) => crabType == 'YoungFemaleCrab' ? '125-150' : '200-250';

InputWeightBracket bracketById(String? id, String crabType) {
  final normalizedId = id == null ? null : (_legacyBracketMap[id] ?? id);
  final list = inputBracketsFor(crabType);
  final fallback = defaultBracketId(crabType);
  return list.where((b) => b.id == normalizedId).firstOrNull ?? list.firstWhere((b) => b.id == fallback);
}

InputWeightBracket nearestBracket(int? weightG, String crabType) {
  final list = inputBracketsFor(crabType);
  if (weightG == null || weightG <= 0) return bracketById(null, crabType);
  var best = list.first;
  for (final b in list.skip(1)) {
    if ((b.midpointG - weightG).abs() < (best.midpointG - weightG).abs()) best = b;
  }
  return best;
}

// ---------- Loại cua và số ngày nuôi (khớp BatchService) ----------

class CrabArchetype {
  const CrabArchetype(this.value, this.label, this.sub, this.defaultDays, this.minDays, this.maxDays);
  final String value;
  final String label;
  final String sub;
  final int defaultDays;
  final int minDays;
  final int maxDays;
}

const crabArchetypes = [
  CrabArchetype('FatteningMudCrab', 'Cua thịt', 'Vỗ béo cua Y, cua ốp', 25, 15, 45),
  CrabArchetype('RoeCrab', 'Cua gạch', 'Nuôi đầy gạch son', 22, 12, 35),
  CrabArchetype('YoungFemaleCrab', 'Cua cốm', 'Canh cua hai da', 18, 12, 35),
];

const _legacyOilRoe = CrabArchetype('OilRoeCrab', 'Cua gạch dầu', 'Nuôi cua gạch dầu', 22, 12, 35);

CrabArchetype crabArchetype(String crabType) =>
    crabArchetypes.where((a) => a.value == crabType).firstOrNull ??
    (crabType == 'OilRoeCrab' ? _legacyOilRoe : crabArchetypes.first);

// ---------- Vốn tối thiểu ----------

const minViableRatioPct = 80;

/// Số con tối thiểu để mở Lô P (80% sản lượng, làm tròn lên), khớp BatchService.ApplyCostTotals.
int minViableCrabsFor(int plannedQuantity) =>
    plannedQuantity <= 0 ? 0 : (plannedQuantity * minViableRatioPct + 99) ~/ 100;

// ---------- Định mức chi phí (GET /api/batches/cost-norms) ----------

/// Mọi mức do Quản trị đặt. Không có giá trị dự phòng ghi cứng: thiếu số nào thì coi như chưa tải được.
class CostNormConfig {
  const CostNormConfig({
    required this.feedPctDefaultPerDay,
    required this.feedUnitPriceHardMaxVnd,
    required this.utilitiesRateDefaultVnd,
    required this.utilitiesRateHardMaxVnd,
    required this.deviationYellowPct,
    required this.saleDays,
    required this.investorSaleDays,
  });

  final double feedPctDefaultPerDay;
  final int feedUnitPriceHardMaxVnd;
  final int utilitiesRateDefaultVnd;
  final int utilitiesRateHardMaxVnd;
  final double deviationYellowPct;

  /// Số ngày bán của mỗi lô.
  final int saleDays;

  /// Số ngày bán đầu mà vốn góp trả thức ăn và điện nước; từ ngày kế tiếp người nuôi tự trả.
  final int investorSaleDays;

  factory CostNormConfig.fromJson(Json j) {
    T need<T>(T? value, String key) => value ?? (throw FormatException('Thiếu $key trong định mức chi phí'));
    return CostNormConfig(
      feedPctDefaultPerDay: need(doubleOrNull(j, 'feedPctDefaultPerDay'), 'feedPctDefaultPerDay'),
      feedUnitPriceHardMaxVnd: need(intOrNull(j, 'feedUnitPriceHardMaxVnd'), 'feedUnitPriceHardMaxVnd'),
      utilitiesRateDefaultVnd: need(intOrNull(j, 'utilitiesRateDefaultVnd'), 'utilitiesRateDefaultVnd'),
      utilitiesRateHardMaxVnd: need(intOrNull(j, 'utilitiesRateHardMaxVnd'), 'utilitiesRateHardMaxVnd'),
      deviationYellowPct: need(doubleOrNull(j, 'deviationYellowPct'), 'deviationYellowPct'),
      saleDays: need(intOrNull(j, 'saleDays'), 'saleDays'),
      investorSaleDays: need(intOrNull(j, 'investorSaleDays'), 'investorSaleDays'),
    );
  }
}

// ---------- Chi phí cả vụ: 3 dòng như web ----------

const minSeedPerCrab = 10000;
const maxSeedPerCrab = 1000000;
const minExpenseAmount = 1000;
const minCostBasisLength = 8;

/// Khớp CostPlanRequest.SeedWeightTolerancePct: chỉ để chặn gõ nhầm, không phải mức gợi ý.
const minSeedTolerancePct = 0.1;
const maxSeedTolerancePct = 50;

/// Số ngày của đợt giảm giá sau hạn bán, do nhà đầu tư biểu quyết.
const discountRoundDays = 7;

class CostDraft {
  CostDraft({
    required this.bracketId,
    this.seedPricePerKg,
    this.seedTolerancePct,
    this.feedPricePerKg,
    this.utilitiesAmount,
    this.utilitiesBasis = '',
  });

  String bracketId;
  int? seedPricePerKg;

  /// Sai số khối lượng cua (±%) do người nuôi tự nhập, ghi vào hợp đồng. Máy không gợi ý.
  double? seedTolerancePct;

  /// Giá dự kiến của 1 kg thức ăn tươi. Số kg và tiền do máy tính.
  int? feedPricePerKg;
  int? utilitiesAmount;
  String utilitiesBasis;
}

/// Số lượng (tối đa 3 chữ số thập phân) × đơn giá, làm tròn ra xa số 0 như BatchService.Amount.
int roundAmount(double quantity, int unitPrice) {
  if (quantity <= 0 || unitPrice <= 0) return 0;
  final milliQty = (quantity * 1000).round();
  return (milliQty * unitPrice + 500) ~/ 1000;
}

/// Đọc lại 3 dòng đã lưu. Lô cũ tính cua theo con thì quy về đ/kg theo cỡ gần nhất.
CostDraft initialCostDraft(BatchDetailModel? b, String crabType) {
  final items = b?.costPlan?.items ?? const <CostPlanItemModel>[];
  final planned = b?.plannedQuantity ?? 0;
  final seed = items.where((i) => i.category == 'Seed').firstOrNull;
  var bracketId = defaultBracketId(crabType);
  int? seedPricePerKg;
  if (seed != null) {
    final basis = seed.basis ?? '';
    final g = RegExp(r'~(\d+)\s*g', caseSensitive: false).firstMatch(basis)?.group(1) ??
        RegExp(r'(\d+)\s*g/con', caseSensitive: false).firstMatch(basis)?.group(1);
    final parsedG = g == null ? null : int.tryParse(g);
    if (seed.unit.trim().toLowerCase() == 'kg') {
      final avg = parsedG ?? (planned > 0 && seed.quantity > 0 ? (seed.quantity * 1000 / planned).round() : null);
      bracketId = nearestBracket(avg, crabType).id;
      seedPricePerKg = seed.unitPrice > 0 ? seed.unitPrice : null;
    } else {
      final bracket = nearestBracket(parsedG ?? (crabType == 'YoungFemaleCrab' ? 138 : 225), crabType);
      bracketId = bracket.id;
      seedPricePerKg = seed.unitPrice > 0 ? (seed.unitPrice * 1000 / bracket.midpointG).round() : null;
    }
  }
  int? sum(String category) {
    final total = items.where((i) => i.category == category).fold<int>(0, (s, i) => s + i.amount);
    return total > 0 ? total : null;
  }

  String basisOf(String category) =>
      items
          .where((i) => i.category == category)
          .map((i) => i.basis?.trim() ?? '')
          .where((s) => s.isNotEmpty && !s.startsWith('Tự tính ') && !s.startsWith('Định mức ') && !s.startsWith('Khoán '))
          .firstOrNull ??
      '';

  // Lô cũ chỉ lưu tổng tiền thức ăn thì không suy ra được giá 1 kg: để trống cho người nuôi nhập.
  final feed = items.where((i) => i.category == 'Feed' && i.unit.trim().toLowerCase() == 'kg').firstOrNull;

  return CostDraft(
    bracketId: bracketId,
    seedPricePerKg: seedPricePerKg,
    seedTolerancePct: b?.costPlan?.seedWeightTolerancePct,
    feedPricePerKg: feed != null && feed.unitPrice > 0 ? feed.unitPrice : null,
    utilitiesAmount: sum('Utilities'),
    utilitiesBasis: basisOf('Utilities'),
  );
}

class ExpenseCheck {
  const ExpenseCheck({this.error, this.note, this.basisError, this.requiresBasis = false, this.reference = 0});
  final String? error;
  final String? note;
  final String? basisError;
  final bool requiresBasis;
  final int reference;
}

/// Kiểm một khoản theo vụ như CostNormEvaluator: % lệch làm tròn 1 chữ số (về số chẵn).
/// Chỉ bắt buộc giải trình khi cao hơn ngưỡng trên; thấp hơn chỉ cảnh báo nhẹ để kiểm tra gõ nhầm.
ExpenseCheck _assess(int amount, int reference, int cap, String basis, CostNormConfig? norms) {
  final error = amount <= 0
      ? 'Nhập số tiền từ ${formatCount(minExpenseAmount)} đ trở lên.'
      : amount < minExpenseAmount
      ? 'Nhập tối thiểu ${formatCount(minExpenseAmount)} đ.'
      : cap > 0 && amount > cap
      ? 'Tối đa ${formatCount(cap)} đ cho cả vụ.'
      : null;
  if (error != null || reference <= 0 || norms == null) {
    return ExpenseCheck(error: error, reference: reference);
  }
  final delta = (amount - reference).abs() * 1000;
  final whole = delta ~/ reference;
  final remainder = (delta % reference) * 2;
  final rounded = whole + ((remainder > reference || (remainder == reference && whole.isOdd)) ? 1 : 0);
  final pct = (amount - reference).sign * rounded / 10;
  final isHigh = pct > norms.deviationYellowPct;
  final isLow = pct < -50;
  final note = isHigh
      ? 'Cao hơn mức tham chiếu ${formatCount(reference)} đ (+${formatPct(pct)}%).'
      : isLow
      ? 'Thấp hơn mức tham chiếu ${formatCount(reference)} đ — kiểm tra lại để tránh thiếu tiền điện, nước giữa vụ.'
      : null;
  final basisError = isHigh && basis.trim().length < minCostBasisLength
      ? 'Ghi lý do với ít nhất $minCostBasisLength ký tự.'
      : null;
  return ExpenseCheck(note: note, basisError: basisError, requiresBasis: isHigh, reference: reference);
}

/// Tiền thức ăn máy tính từ giá 1 kg.
class FeedPlan {
  const FeedPlan({
    required this.kg,
    required this.pctPerDay,
    required this.days,
    required this.amount,
    required this.perCrabPerDay,
    this.error,
  });
  final double kg;
  final double pctPerDay;
  final int days;
  final int amount;
  final int perCrabPerDay;
  final String? error;
}

/// Khoản người nuôi tự trả sau các ngày bán đầu, tính theo cả đàn vì chưa biết bán được bao nhiêu.
class OperatorOwnCost {
  const OperatorOwnCost({
    required this.fromDay,
    required this.days,
    required this.feed,
    required this.utilities,
    required this.total,
    required this.withDiscountRound,
  });
  final int fromDay;
  final int days;
  final int feed;
  final int utilities;
  final int total;
  final int withDiscountRound;
}

String? _seedToleranceError(double? pct) {
  if (pct == null) return 'Nhập sai số khối lượng cua.';
  if (pct < minSeedTolerancePct || pct > maxSeedTolerancePct || (pct * 10 - (pct * 10).round()).abs() > 1e-9) {
    return 'Nhập từ ${formatPct(minSeedTolerancePct)}% đến $maxSeedTolerancePct%, tối đa một chữ số lẻ.';
  }
  return null;
}

/// Giá tối đa lấy từ cấu hình của Quản trị, không ghi cứng ở đây.
String? _feedPriceError(int price, int amount, CostNormConfig? norms) {
  if (norms == null) return 'Chưa tải được mức giá thức ăn cho phép. Đóng trang này rồi mở lại.';
  if (price <= 0) return 'Nhập giá một kg thức ăn.';
  if (price > norms.feedUnitPriceHardMaxVnd) {
    return 'Giá ${formatCount(price)} đ/kg cao hơn mức tối đa ${formatCount(norms.feedUnitPriceHardMaxVnd)} đ/kg. '
        'Kiểm tra xem có gõ dư số 0 không.';
  }
  if (amount > 0 && amount < minExpenseAmount) {
    return 'Giá ${formatCount(price)} đ/kg quá thấp. Kiểm tra xem có gõ thiếu số 0 không.';
  }
  return null;
}

int _toThousand(double amount) => (amount / 1000).round() * 1000;

class CostMetrics {
  const CostMetrics({
    required this.bracket,
    required this.totalSeedKg,
    required this.seedAmount,
    required this.seedError,
    required this.seedToleranceError,
    required this.feed,
    required this.utilities,
    required this.operatorOwnCost,
    required this.rawTotal,
    required this.costPerCrab,
    required this.targetCapital,
    required this.minViableCrabs,
    required this.minViableCapital,
    required this.errors,
  });

  final InputWeightBracket bracket;
  final double totalSeedKg;
  final int seedAmount;
  final String? seedError;
  final String? seedToleranceError;
  final FeedPlan feed;
  final ExpenseCheck utilities;
  final OperatorOwnCost? operatorOwnCost;
  final int rawTotal;
  final int costPerCrab;
  final int targetCapital;
  final int minViableCrabs;
  final int minViableCapital;
  final List<String> errors;
}

CostMetrics computeCostMetrics(
  CostDraft draft,
  String crabType,
  int plannedQuantity,
  int? holdingDays,
  CostNormConfig? norms,
) {
  final qty = plannedQuantity;
  final bracket = bracketById(draft.bracketId, crabType);
  final price = draft.seedPricePerKg ?? 0;
  final totalSeedKg = qty * bracket.midpointG / 1000;
  final seedAmount = roundAmount(totalSeedKg, price);
  final perCrab = qty > 0 ? seedAmount ~/ qty : roundAmount(bracket.midpointG / 1000, price);
  final seedError = price <= 0
      ? 'Nhập giá mua cua đầu vào.'
      : perCrab < minSeedPerCrab
      ? 'Nhập từ ${formatCount((minSeedPerCrab * 1000 / bracket.midpointG).ceil())} đ/kg cho cỡ này.'
      : perCrab > maxSeedPerCrab
      ? 'Nhập tối đa ${formatCount((maxSeedPerCrab * 1000 / bracket.midpointG).floor())} đ/kg cho cỡ này.'
      : null;

  // Vốn góp trả thức ăn và điện nước cho số ngày nuôi cộng các ngày bán đầu (khớp CostNormEvaluator.FundedDays).
  final investorSaleDays = norms?.investorSaleDays ?? 0;
  final fundedDays = norms != null && holdingDays != null && holdingDays > 0 ? holdingDays + investorSaleDays : 0;
  final boxDays = qty * fundedDays;
  final effectiveFeedDays = norms != null && holdingDays != null ? holdingDays + investorSaleDays * 0.5 : 0.0;
  final feedPct = norms?.feedPctDefaultPerDay ?? 0;
  final feedPrice = draft.feedPricePerKg ?? 0;
  final feedGramDays = qty * effectiveFeedDays * bracket.midpointG;
  final feedKg = feedGramDays > 0 ? ((feedGramDays * feedPct / 10000).round() / 10).clamp(1, double.infinity).toDouble() : 0.0;
  final feedAmount = roundAmount(feedKg, feedPrice);
  final feed = FeedPlan(
    kg: feedKg,
    pctPerDay: feedPct,
    days: fundedDays,
    amount: feedAmount,
    perCrabPerDay: qty > 0 && effectiveFeedDays > 0 ? (feedAmount / (qty * effectiveFeedDays)).round() : 0,
    error: _feedPriceError(feedPrice, feedAmount, norms),
  );
  final utilitiesAmount = draft.utilitiesAmount ?? 0;
  final utilities = _assess(utilitiesAmount, boxDays * (norms?.utilitiesRateDefaultVnd ?? 0),
      boxDays * (norms?.utilitiesRateHardMaxVnd ?? 0), draft.utilitiesBasis, norms);
  final toleranceError = _seedToleranceError(draft.seedTolerancePct);
  final errors = [seedError, toleranceError, feed.error, utilities.error, utilities.basisError].whereType<String>().toList();
  final ownDays = norms == null ? 0 : norms.saleDays - investorSaleDays;
  OperatorOwnCost? own;
  if (fundedDays > 0 && effectiveFeedDays > 0 && ownDays > 0 && feed.error == null && utilities.error == null) {
    final feedPerDay = feedAmount / effectiveFeedDays;
    final utilPerDay = utilitiesAmount / fundedDays;
    final perDay = feedPerDay + utilPerDay;
    own = OperatorOwnCost(
      fromDay: investorSaleDays + 1,
      days: ownDays,
      feed: _toThousand(feedPerDay * ownDays),
      utilities: _toThousand(utilPerDay * ownDays),
      total: _toThousand(perDay * ownDays),
      withDiscountRound: _toThousand(perDay * (ownDays + discountRoundDays)),
    );
  }
  final rawTotal = seedAmount + feedAmount + utilitiesAmount;
  final costPerCrab = qty > 0 && errors.isEmpty ? (rawTotal / qty).ceil() : 0;
  final minViableCrabs = minViableCrabsFor(qty);
  return CostMetrics(
    bracket: bracket,
    totalSeedKg: totalSeedKg,
    seedAmount: seedAmount,
    seedError: seedError,
    seedToleranceError: toleranceError,
    feed: feed,
    utilities: utilities,
    operatorOwnCost: own,
    rawTotal: rawTotal,
    costPerCrab: costPerCrab,
    targetCapital: costPerCrab * qty,
    minViableCrabs: minViableCrabs,
    minViableCapital: costPerCrab * minViableCrabs,
    errors: errors,
  );
}

/// Thân PUT /cost-plan: đúng 3 dòng như web (cua đầu vào và thức ăn theo kg, điện nước theo vụ).
/// Máy chủ tự tính lại số kg thức ăn; gửi kèm để số liệu hai bên khớp nhau.
Map<String, dynamic> costDraftToRequest(CostDraft draft, String crabType, int plannedQuantity, double feedKg) {
  final bracket = bracketById(draft.bracketId, crabType);
  String? basis(String s) => s.trim().isEmpty ? null : s.trim();
  return {
    'items': [
      {
        'category': 'Seed',
        'description': 'Cua đầu vào',
        'quantity': plannedQuantity * bracket.midpointG / 1000,
        'unit': 'kg',
        'unitPrice': draft.seedPricePerKg ?? 0,
        'costBearer': 'Batch',
        'basis': 'Khoảng ${bracket.label}/con (~${bracket.midpointG}g) × $plannedQuantity con',
      },
      {
        'category': 'Feed',
        'description': 'Thức ăn cả vụ',
        'quantity': feedKg,
        'unit': 'kg',
        'unitPrice': draft.feedPricePerKg ?? 0,
        'basis': null,
        'costBearer': 'Batch',
      },
      {
        'category': 'Utilities',
        'description': 'Chi phí vận hành RAS (điện, nước)',
        'quantity': 1,
        'unit': 'vụ',
        'unitPrice': draft.utilitiesAmount ?? 0,
        'basis': basis(draft.utilitiesBasis),
        'costBearer': 'Batch',
      },
    ],
    'milestones': null,
    'seedWeightTolerancePct': draft.seedTolerancePct,
  };
}

// ---------- Giá bán theo cỡ ----------

enum OutputSizeStatus { plausible, warnBorderlineLow, warnHighJump, blockedSmaller }

class OutputSizeAssessment {
  const OutputSizeAssessment(this.status, [this.message]);
  final OutputSizeStatus status;
  final String? message;
  bool get blocked => status == OutputSizeStatus.blockedSmaller;
}

/// Cua sau nuôi không xuống ký: chặn cỡ bán nhỏ hơn cỡ đầu vào, cảnh báo cỡ sát đáy hoặc nhảy quá 1,5 lần.
OutputSizeAssessment assessOutputSize(SpecOption spec, InputWeightBracket bracket) {
  if (spec.sizeCode == 'OUT') return const OutputSizeAssessment(OutputSizeStatus.plausible);
  final from = spec.weightFromG;
  final to = spec.weightToG;
  final inclusiveUpper = spec.weightBoundary == 'UpperInclusive' || spec.weightBoundary == 'BothInclusive';
  if (to != null && (inclusiveUpper ? to < bracket.minG : to <= bracket.minG)) {
    return OutputSizeAssessment(OutputSizeStatus.blockedSmaller,
        'Nhỏ hơn cỡ cua đầu vào (${bracket.label}). Cua sau nuôi không giảm ký về cỡ ${spec.sizeCode}.');
  }
  if (from != null && from > bracket.maxG * 1.5) {
    return OutputSizeAssessment(OutputSizeStatus.warnHighJump,
        'Cua đầu vào ${bracket.label} khó đạt từ ${from.round()} g trong một vụ ngắn.');
  }
  return const OutputSizeAssessment(OutputSizeStatus.plausible);
}

String weightRangeLabel(SpecOption s) {
  final from = s.weightFromG;
  if (from == null) return '';
  final to = s.weightToG;
  final b = s.weightBoundary;
  final lower = b == 'UpperInclusive' || b == 'BothExclusive' ? 'Trên ' : 'Từ ';
  final upper = b == 'UpperInclusive' || b == 'BothInclusive' ? 'đến' : 'đến dưới';
  return '$lower${from.round()}${to == null ? '' : ' $upper ${to.round()}'} g';
}

class OfferRow {
  const OfferRow({required this.spec, required this.size, required this.candidates, this.price, this.error, required this.compatibility});
  final SpecOption spec;
  final String size;
  final List<SpecOption> candidates;
  final int? price;
  final String? error;
  final OutputSizeAssessment compatibility;
}

class OfferPrep {
  const OfferPrep({required this.rows, required this.offers, this.error, required this.outdated, required this.codes, required this.firstEligibleIdx});
  final List<OfferRow> rows;
  final List<Map<String, dynamic>> offers;
  final String? error;
  final bool outdated;
  final Set<String> codes;
  final int firstEligibleIdx;
  bool get invalid => error != null || rows.any((r) => r.error != null);
}

/// Một dòng giá cho mỗi cỡ M, L, XL (và OUT nếu Lô cũ đã có), giá cỡ lớn không thấp hơn cỡ nhỏ.
OfferPrep prepareOffers(List<SpecOption> specs, Map<String, int> drafts, InputWeightBracket bracket) {
  final rows = <OfferRow>[];
  final offers = <Map<String, dynamic>>[];
  final codes = <String>{};
  (String, int)? previous;
  for (final size in const ['M', 'L', 'XL', 'OUT']) {
    final candidates = specs.where((s) => s.sizeCode == size).toList();
    final saved = candidates.where((s) => drafts.containsKey(s.specCode)).firstOrNull;
    final spec = saved ??
        candidates.where((s) => s.gradeCode == 'G1').firstOrNull ??
        candidates.where((s) => s.gradeCode == 'SPECIAL').firstOrNull;
    if (spec == null || (size == 'OUT' && saved == null)) continue;
    final compatibility = assessOutputSize(spec, bracket);
    final blocked = compatibility.blocked;
    final price = drafts[spec.specCode];
    String? error;
    if (price != null) {
      if (blocked) {
        error = 'Cỡ $size nhỏ hơn cỡ cua đầu vào (${bracket.label}). Xoá giá cỡ này hoặc chọn lại cỡ đầu vào.';
      } else if (price < 50000 || price > 5000000) {
        error = 'Nhập từ 50.000 đến 5.000.000 đ/kg.';
      } else if (size != 'OUT' && previous != null && price < previous.$2) {
        error = 'Giá cỡ $size phải bằng hoặc cao hơn cỡ ${previous.$1} (${formatVnd(previous.$2)}/kg).';
      }
      if (error == null && !blocked) previous = (size, price);
    }
    for (final c in candidates) {
      codes.add(c.specCode);
      final p = drafts[c.specCode];
      if (p != null && !blocked) offers.add({'specCode': c.specCode, 'pricePerKg': p});
    }
    rows.add(OfferRow(spec: spec, size: size, candidates: candidates, price: price, error: error, compatibility: compatibility));
  }
  final outdated = specs.isNotEmpty && drafts.keys.any((c) => !codes.contains(c));
  final hasEligible = rows.any((r) => r.size != 'OUT' && !r.compatibility.blocked && r.price != null);
  final firstEligible = rows.indexWhere((r) => r.size != 'OUT' && !r.compatibility.blocked);
  return OfferPrep(
    rows: rows,
    offers: offers,
    error: outdated
        ? 'Có cỡ đã ngừng bán. Xoá giá cũ để tiếp tục.'
        : !hasEligible
        ? 'Nhập giá cho ít nhất một cỡ cua phù hợp.'
        : null,
    outdated: outdated,
    codes: codes,
    firstEligibleIdx: firstEligible < 0 ? 0 : firstEligible,
  );
}

// ---------- Chia tiền lời (khớp BatchService.BuildTiers) ----------

const minSurvivalPct = 75.0;
const maxSurvivalPct = 95.0;
const defaultSurvivalPct = 85.0;
const minRemunerationPct = 10.0;
const maxRemunerationPct = 30.0;
const defaultRemunerationPct = 20.0;
const survivalHardFloorPct = 70.0;

class ShareTier {
  const ShareTier(this.label, this.operatorPct, this.investorPct);
  final String label;
  final double operatorPct;
  final double investorPct;
}

/// Ba bậc từ cao xuống thấp: đủ ngưỡng nhận đủ công, từ 70% tới dưới ngưỡng nhận nửa công, dưới 70% không nhận.
List<ShareTier> shareTiers(double survivalPct, double remunerationPct) {
  final t = survivalPct.clamp(minSurvivalPct, maxSurvivalPct);
  final r = remunerationPct.clamp(minRemunerationPct, maxRemunerationPct);
  final hundredths = (r * 100).round();
  final halfR = (hundredths % 4 == 1 ? hundredths ~/ 2 : (hundredths / 2).round()) / 100;
  String pct(double v) => formatPct(v);
  return [
    ShareTier('Từ ${pct(t)}%', r, ((100 - r) * 100).round() / 100),
    ShareTier('${pct(survivalHardFloorPct)}% đến dưới ${pct(t)}%', halfR, ((100 - halfR) * 100).round() / 100),
    ShareTier('Dưới ${pct(survivalHardFloorPct)}%', 0, 100),
  ];
}

String formatPct(double v) {
  final s = v.toStringAsFixed(2).replaceFirst(RegExp(r'\.?0+$'), '');
  return s.replaceAll('.', ',');
}

// ---------- Giao hàng ----------

const minDeliveryKm = 50;
const maxDeliveryKm = 300;
const defaultDeliveryKm = 100;

String? radiusError(int? km) => km == null
    ? 'Nhập bán kính giao hàng.'
    : km < minDeliveryKm || km > maxDeliveryKm
    ? 'Bán kính giao phải từ $minDeliveryKm đến $maxDeliveryKm km'
    : null;

// ---------- Nhà cung cấp cua đầu vào (khớp PhoneNumbers.TryNormalizeVietnam) ----------

final _vnMobile = RegExp(r'^0(?:3[2-9]|5[25689]|7[06-9]|8[1-9]|9[0-46-9])\d{7}$');
final _vnLandline = RegExp(r'^02\d{8,9}$');
final _phoneChars = RegExp(r'^[0-9+\s.()\-]+$');

/// Đưa số Việt Nam về dạng bắt đầu bằng 0; trả null nếu không hợp lệ.
String? normalizeSupplierPhone(String raw) {
  final typed = raw.trim();
  if (typed.isEmpty || !_phoneChars.hasMatch(typed) || typed.indexOf('+', 1) >= 0) return null;
  final digits = typed.replaceAll(RegExp(r'\D'), '');
  final national = typed.startsWith('+') && digits.startsWith('84')
      ? '0${digits.substring(2)}'
      : digits.startsWith('84') && (digits.length == 11 || digits.length == 12)
      ? '0${digits.substring(2)}'
      : digits.startsWith('0')
      ? digits
      : null;
  if (national == null || (!_vnMobile.hasMatch(national) && !_vnLandline.hasMatch(national))) return null;
  return national;
}

String formatSupplierPhone(String raw) {
  final n = normalizeSupplierPhone(raw);
  if (n == null) return raw.trim();
  if (n.length == 10 && !n.startsWith('02') || n.length == 11) {
    return '${n.substring(0, 4)} ${n.substring(4, 7)} ${n.substring(7)}';
  }
  return '${n.substring(0, 3)} ${n.substring(3, 6)} ${n.substring(6)}';
}

String? validateSupplierPhone(String raw) {
  if (raw.trim().isEmpty) return 'Nhập số điện thoại nhà cung cấp.';
  if (normalizeSupplierPhone(raw) == null) {
    return 'Nhập số điện thoại Việt Nam hợp lệ (di động đầu 03, 05, 07, 08, 09 hoặc máy bàn đầu 02).';
  }
  return null;
}

String normalizeSupplierName(String raw) => raw.trim().replaceAll(RegExp(r'\s+'), ' ');

String? validateSupplierName(String raw) {
  final name = normalizeSupplierName(raw);
  if (name.isEmpty) return 'Nhập tên nơi cung cấp cua.';
  if (name.length < 2) return 'Tên nhà cung cấp cần ít nhất 2 ký tự.';
  if (name.length > 200) return 'Tên nhà cung cấp tối đa 200 ký tự.';
  if (!RegExp(r'\p{L}', unicode: true).hasMatch(name)) {
    return 'Tên nhà cung cấp phải có chữ cái, không chỉ gồm số hoặc ký tự đặc biệt.';
  }
  return null;
}
