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
  InputWeightBracket('250-350', 250, 350, 300),
  InputWeightBracket('350-450', 350, 450, 400),
];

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
  final list = inputBracketsFor(crabType);
  final fallback = defaultBracketId(crabType);
  return list.where((b) => b.id == id).firstOrNull ?? list.firstWhere((b) => b.id == fallback);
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

class CostNormConfig {
  const CostNormConfig({
    this.feedPctMinPerDay = 3,
    this.feedPctDefaultPerDay = 5,
    this.feedPctMaxPerDay = 8,
    this.feedPctHardCapPerDay = 10,
    this.feedUnitPriceRefVnd = 35000,
    this.feedUnitPriceHardMaxVnd = 120000,
    this.utilitiesRateDefaultVnd = 1000,
    this.utilitiesRateHardMaxVnd = 5000,
    this.deviationYellowPct = 20,
    this.deviationRedPct = 40,
  });

  final double feedPctMinPerDay;
  final double feedPctDefaultPerDay;
  final double feedPctMaxPerDay;
  final double feedPctHardCapPerDay;
  final int feedUnitPriceRefVnd;
  final int feedUnitPriceHardMaxVnd;
  final int utilitiesRateDefaultVnd;
  final int utilitiesRateHardMaxVnd;
  final double deviationYellowPct;
  final double deviationRedPct;

  factory CostNormConfig.fromJson(Json j) {
    const d = CostNormConfig();
    return CostNormConfig(
      feedPctMinPerDay: doubleOrNull(j, 'feedPctMinPerDay') ?? d.feedPctMinPerDay,
      feedPctDefaultPerDay: doubleOrNull(j, 'feedPctDefaultPerDay') ?? d.feedPctDefaultPerDay,
      feedPctMaxPerDay: doubleOrNull(j, 'feedPctMaxPerDay') ?? d.feedPctMaxPerDay,
      feedPctHardCapPerDay: doubleOrNull(j, 'feedPctHardCapPerDay') ?? d.feedPctHardCapPerDay,
      feedUnitPriceRefVnd: intOrNull(j, 'feedUnitPriceRefVnd') ?? d.feedUnitPriceRefVnd,
      feedUnitPriceHardMaxVnd: intOrNull(j, 'feedUnitPriceHardMaxVnd') ?? d.feedUnitPriceHardMaxVnd,
      utilitiesRateDefaultVnd: intOrNull(j, 'utilitiesRateDefaultVnd') ?? d.utilitiesRateDefaultVnd,
      utilitiesRateHardMaxVnd: intOrNull(j, 'utilitiesRateHardMaxVnd') ?? d.utilitiesRateHardMaxVnd,
      deviationYellowPct: doubleOrNull(j, 'deviationYellowPct') ?? d.deviationYellowPct,
      deviationRedPct: doubleOrNull(j, 'deviationRedPct') ?? d.deviationRedPct,
    );
  }
}

// ---------- Chi phí cả vụ: 3 dòng như web ----------

const minSeedPerCrab = 10000;
const maxSeedPerCrab = 1000000;
const minExpenseAmount = 1000;
const minCostBasisLength = 8;

class CostDraft {
  CostDraft({
    required this.bracketId,
    this.seedPricePerKg,
    this.feedAmount,
    this.feedBasis = '',
    this.utilitiesAmount,
    this.utilitiesBasis = '',
  });

  String bracketId;
  int? seedPricePerKg;
  int? feedAmount;
  String feedBasis;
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

  return CostDraft(
    bracketId: bracketId,
    seedPricePerKg: seedPricePerKg,
    feedAmount: sum('Feed'),
    feedBasis: basisOf('Feed'),
    utilitiesAmount: sum('Utilities'),
    utilitiesBasis: basisOf('Utilities'),
  );
}

class ExpenseCheck {
  const ExpenseCheck({this.error, this.note, this.basisError});
  final String? error;
  final String? note;
  final String? basisError;
}

/// Kiểm một khoản theo vụ như CostNormEvaluator: % lệch làm tròn 1 chữ số (về số chẵn).
ExpenseCheck _assess(int amount, int reference, int cap, String basis, CostNormConfig norms) {
  final error = amount <= 0
      ? 'Nhập số tiền từ ${formatCount(minExpenseAmount)} đ trở lên.'
      : amount < minExpenseAmount
      ? 'Nhập tối thiểu ${formatCount(minExpenseAmount)} đ.'
      : cap > 0 && amount > cap
      ? 'Tối đa ${formatCount(cap)} đ cho cả vụ.'
      : null;
  if (error != null || reference <= 0) return ExpenseCheck(error: error);
  final delta = (amount - reference).abs() * 1000;
  final whole = delta ~/ reference;
  final remainder = (delta % reference) * 2;
  final rounded = whole + ((remainder > reference || (remainder == reference && whole.isOdd)) ? 1 : 0);
  final pct = (amount - reference).sign * rounded / 10;
  final flagged = pct > norms.deviationYellowPct || pct < -50;
  final note = flagged ? 'Mức này ${pct > 0 ? 'cao' : 'thấp'} hơn mức tham chiếu ${formatCount(reference)} đ.' : null;
  final basisError = flagged && basis.trim().length < minCostBasisLength
      ? 'Ghi lý do với ít nhất $minCostBasisLength ký tự.'
      : null;
  return ExpenseCheck(note: note, basisError: basisError);
}

class CostMetrics {
  const CostMetrics({
    required this.bracket,
    required this.totalSeedKg,
    required this.seedAmount,
    required this.seedError,
    required this.feed,
    required this.utilities,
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
  final ExpenseCheck feed;
  final ExpenseCheck utilities;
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
  int? holdingDays, [
  CostNormConfig norms = const CostNormConfig(),
]) {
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

  final boxDays = qty * (holdingDays ?? 0);
  final gramDays = boxDays * bracket.midpointG;
  final refKg = gramDays > 0 ? (((gramDays * norms.feedPctDefaultPerDay / 10000).round() / 10)).clamp(1, double.infinity).toDouble() : 0.0;
  final maxKg = gramDays > 0 ? (gramDays * norms.feedPctHardCapPerDay / 100000).clamp(1, double.infinity).toDouble() : 0.0;
  final feedAmount = draft.feedAmount ?? 0;
  final utilitiesAmount = draft.utilitiesAmount ?? 0;
  final feed = _assess(feedAmount, roundAmount(refKg, norms.feedUnitPriceRefVnd),
      (maxKg * norms.feedUnitPriceHardMaxVnd).round(), draft.feedBasis, norms);
  final utilities = _assess(utilitiesAmount, boxDays * norms.utilitiesRateDefaultVnd,
      boxDays * norms.utilitiesRateHardMaxVnd, draft.utilitiesBasis, norms);
  final errors = [seedError, feed.error, feed.basisError, utilities.error, utilities.basisError].whereType<String>().toList();
  final rawTotal = seedAmount + feedAmount + utilitiesAmount;
  final costPerCrab = qty > 0 && errors.isEmpty ? (rawTotal / qty).ceil() : 0;
  final minViableCrabs = minViableCrabsFor(qty);
  return CostMetrics(
    bracket: bracket,
    totalSeedKg: totalSeedKg,
    seedAmount: seedAmount,
    seedError: seedError,
    feed: feed,
    utilities: utilities,
    rawTotal: rawTotal,
    costPerCrab: costPerCrab,
    targetCapital: costPerCrab * qty,
    minViableCrabs: minViableCrabs,
    minViableCapital: costPerCrab * minViableCrabs,
    errors: errors,
  );
}

/// Thân PUT /cost-plan: đúng 3 dòng như web (cua đầu vào theo kg, thức ăn và điện nước theo vụ).
Map<String, dynamic> costDraftToRequest(CostDraft draft, String crabType, int plannedQuantity) {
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
        'quantity': 1,
        'unit': 'vụ',
        'unitPrice': draft.feedAmount ?? 0,
        'basis': basis(draft.feedBasis),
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
  if (to != null && to <= bracket.midpointG) {
    return OutputSizeAssessment(OutputSizeStatus.warnBorderlineLow,
        'Cua đầu vào ${bracket.label} sau nuôi thường vượt cỡ ${spec.sizeCode}; nên nhập thêm cỡ lớn hơn.');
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

final _vnMobile = RegExp(r'^0(?:3[2-9]|5[2689]|7[06-9]|8[1-9]|9[0-4689])\d{7}$');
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
