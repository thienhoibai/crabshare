import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:image_picker/image_picker.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/lifecycle_stepper.dart';
import '../../account/data/sites_repository.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_repository.dart';

/// Tính chi phí chuẩn mỗi con làm tròn lên (`ceil(totalCost / plannedQty)`), khớp công thức Web/Backend RAS.
int calcStandardCostPerCrab(int totalCost, int plannedQty) {
  if (totalCost <= 0 || plannedQty <= 0) return 0;
  return (totalCost / plannedQty).ceil();
}

class _OfferDraft {
  _OfferDraft({this.pricePerKg, this.conversionWeightG, this.offeredQuantity});
  int? pricePerKg;
  int? conversionWeightG;
  int? offeredQuantity;
}

class _ExtraCostDraft {
  _ExtraCostDraft({
    required this.category,
    required this.description,
    required this.unit,
    this.quantity = 1,
    this.unitPrice = 0,
    this.costBearer = 'Batch',
  });
  String category;
  String description;
  double quantity;
  String unit;
  int unitPrice;
  String costBearer;

  int get amount => (quantity * unitPrice).round();
}

/// Wizard 3 bước RAS Poka-Yoke tạo / sửa Lô P (`/o/batches/new` và `/o/batches/:code/edit`):
/// 1. Kế hoạch & Chi phí -> 2. Giá bán & Chia lãi -> 3. Hợp đồng & Gửi duyệt.
class BatchFormPage extends ConsumerStatefulWidget {
  const BatchFormPage({super.key, this.batchCode});
  final String? batchCode;

  @override
  ConsumerState<BatchFormPage> createState() => _BatchFormPageState();
}

class _BatchFormPageState extends ConsumerState<BatchFormPage> {
  static const _steps = [
    '1. Kế hoạch & Chi phí',
    '2. Giá bán & Chia lãi',
    '3. Hợp đồng & Duyệt',
  ];
  static const _crabTypes = [
    'FatteningMudCrab',
    'RoeCrab',
    'YoungFemaleCrab',
    'OilRoeCrab',
  ];
  static const _extraCategories = [
    'Utilities',
    'Labour',
    'Depreciation',
    'Other',
  ];

  int _step = 0;
  bool _loadingInit = false;
  bool _saving = false;
  bool _loadingPreview = false;
  bool _confirmedPreview = false;
  BatchDetailModel? _batch;
  ContractPreviewContent? _preview;

  // Step 1: Kế hoạch RAS & Chi phí 3 dòng chuẩn
  final _title = TextEditingController();
  String _crabType = 'FatteningMudCrab';
  final _plannedQty = TextEditingController(text: '200');
  final _avgWeight = TextEditingController(text: '350');
  bool _hasHolding = true;
  final _holdingDays = TextEditingController(text: '30');
  final _restockCutoff = TextEditingController(text: '15');

  static const _inputWeightBrackets = [
    ('150-200', '150–200 g', 175),
    ('200-250', '200–250 g', 225),
    ('250-350', '250–350 g', 300),
    ('350-450', '350–450 g', 400),
  ];

  final _seedUnitPrice = TextEditingController(text: '320000');
  final _feedTotal = TextEditingController();
  final _reservePct = TextEditingController(text: '10');
  final _agreementNote = TextEditingController();
  final List<_ExtraCostDraft> _extraCosts = [];
  String _bracketId = '200-250';
  int? _supplierPartyId;
  Uint8List? _proofBytes;
  String? _proofName;
  int _replacementHours = 24;
  int _creditDays = 7;

  // Step 2: Giá bán, Offtake, Chia lãi & Vùng giao
  final _radiusKm = TextEditingController(text: '120');
  final _expectedGrade = TextEditingController();
  int? _dispatchSiteId;
  String _settlementBasis = 'StandardCost';
  List<SpecOption> _specs = const [];
  final Map<String, _OfferDraft> _offers = {};
  final _floorPrice = TextEditingController();
  int? _offtakeBuyerId;
  final _minPreorderRatioPct = TextEditingController(text: '30');
  final _survivalThreshold = TextEditingController(text: '85');
  final _baseRemuneration = TextEditingController(text: '20');

  List<DirectoryParty> _buyers = const [];
  List<DirectoryParty> _suppliers = const [];
  List<PartySite> _sites = const [];

  @override
  void initState() {
    super.initState();
    _initData();
  }

  @override
  void dispose() {
    _title.dispose();
    _plannedQty.dispose();
    _avgWeight.dispose();
    _holdingDays.dispose();
    _restockCutoff.dispose();
    _seedUnitPrice.dispose();
    _feedTotal.dispose();
    _reservePct.dispose();
    _agreementNote.dispose();
    _radiusKm.dispose();
    _expectedGrade.dispose();
    _floorPrice.dispose();
    _minPreorderRatioPct.dispose();
    _survivalThreshold.dispose();
    _baseRemuneration.dispose();
    super.dispose();
  }

  (int minDays, int maxDays, int defaultDays) _holdingRange(String type) =>
      type == 'FatteningMudCrab' ? (15, 45, 30) : (12, 35, 22);

  (String id, String label, int repG) get _selectedBracket =>
      _inputWeightBrackets.firstWhere((b) => b.$1 == _bracketId, orElse: () => _inputWeightBrackets[1]);
  bool get _isSingleSupplierV2 => _batch == null ? true : _batch!.isSingleSupplierV2;
  bool get _isCreditA1 => _batch == null ? true : (_batch!.sourcingPolicy == 'CreditA1' || _isSingleSupplierV2);
  int get _qty => int.tryParse(_plannedQty.text.trim()) ?? 0;
  double get _seedKg => (_qty * _selectedBracket.$3) / 1000.0;
  int get _seedPrice => int.tryParse(_seedUnitPrice.text.trim()) ?? 0;
  int get _seedTotal => _isSingleSupplierV2 ? (_seedKg * _seedPrice).round() : _qty * _seedPrice;
  int get _feedAmount => int.tryParse(_feedTotal.text.trim()) ?? 0;
  double get _reserveRate =>
      double.tryParse(_reservePct.text.trim().replaceAll(',', '.')) ?? 10;
  int get _extraBatchTotal => _extraCosts
      .where((c) => c.costBearer == 'Batch')
      .fold<int>(0, (s, c) => s + c.amount);
  int get _baseBatchCost => _seedTotal + _feedAmount + _extraBatchTotal;
  int get _reserveAmount => _isCreditA1 ? 0 : ((_baseBatchCost * _reserveRate) / 100).round();
  int get _batchCostTotal => _baseBatchCost + _reserveAmount;
  int get _costPerCrab => calcStandardCostPerCrab(_batchCostTotal, _qty);
  int get _targetCapital => _costPerCrab * _qty;
  int get _minCapPct => 80;
  int get _minViableCapital => ((_targetCapital * _minCapPct) / 100).round();

  Future<void> _initData() async {
    setState(() => _loadingInit = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (buyers, suppliers, params, sites, existing) = await (
        repo.partyDirectory(roleType: 'OfftakeBuyer').catchError((_) => const <DirectoryParty>[]),
        repo.partyDirectory(roleType: 'Supplier').catchError((_) => const <DirectoryParty>[]),
        repo.publicParameters().catchError((_) => const <String, double>{}),
        ref.read(mySitesProvider(null).future).catchError((_) => const <PartySite>[]),
        widget.batchCode != null
            ? repo.batchDetail(widget.batchCode!)
            : Future<BatchDetailModel?>.value(null),
      ).wait;

      final crabType = existing?.crabType ?? _crabType;
      final specs = await repo.specs(crabType).catchError((_) => const <SpecOption>[]);

      if (!mounted) return;
      setState(() {
        _buyers = buyers;
        _suppliers = suppliers;
        _replacementHours = params['SupplierReplacementWindowHours']?.round() ?? _replacementHours;
        _creditDays = params['SupplierCreditDays']?.round() ?? _creditDays;
        _sites = [
          for (final s in sites)
            if (s.siteType == 'Farm' || s.siteType == 'Warehouse') s,
        ];
        _specs = specs;
        if (existing != null) {
          _applyBatch(existing);
        } else {
          if (_buyers.isNotEmpty) _offtakeBuyerId = _buyers.first.partyId;
          final defDays = _holdingRange(_crabType).$3;
          _holdingDays.text = '$defDays';
        }
        _loadingInit = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => _loadingInit = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  void _applyBatch(BatchDetailModel b) {
    _batch = b;
    _title.text = b.title;
    _crabType = _crabTypes.contains(b.crabType) ? b.crabType : _crabTypes.first;
    _plannedQty.text = '${b.plannedQuantity}';
    _avgWeight.text = '${b.expectedAvgWeightG}';
    _hasHolding = b.hasHolding;
    _holdingDays.text = '${b.holdingDays ?? _holdingRange(_crabType).$3}';
    _restockCutoff.text = '${b.restockCutoffDays}';
    _radiusKm.text = b.deliveryRadiusKm.toStringAsFixed(0);
    _expectedGrade.text = b.expectedGrade ?? '';
    _dispatchSiteId = b.dispatchSiteId;
    _settlementBasis = b.settlementBasis;
    _supplierPartyId = b.supplierTerms?.supplierPartyId;
    if (b.supplierTerms?.inputWeightBracketId != null &&
        _inputWeightBrackets.any((e) => e.$1 == b.supplierTerms!.inputWeightBracketId)) {
      _bracketId = b.supplierTerms!.inputWeightBracketId!;
    }
    _agreementNote.text = b.supplierTerms?.agreementNote ?? '';
    _replacementHours = b.supplierTerms?.replacementWindowHours ?? _replacementHours;
    _creditDays = b.supplierTerms?.creditDays ?? _creditDays;

    _offers.clear();
    for (final o in b.offers) {
      _offers[o.specCode] = _OfferDraft(
        pricePerKg: o.pricePerKg,
        conversionWeightG: o.conversionWeightG,
        offeredQuantity: o.offeredQuantity,
      );
    }
    _floorPrice.text = b.floorPricePerKg != null ? '${b.floorPricePerKg}' : '';
    _offtakeBuyerId = b.offtakeBuyerPartyId ?? _buyers.firstOrNull?.partyId;
    _minPreorderRatioPct.text =
        (b.minPreorderRatioPct ?? 30).toStringAsFixed(0);
    _survivalThreshold.text =
        (b.survivalThresholdPct ?? 85).toStringAsFixed(0);
    _baseRemuneration.text =
        (b.baseRemunerationPct ?? 20).toStringAsFixed(0);

    if (b.costPlan != null && b.costPlan!.items.isNotEmpty) {
      _extraCosts.clear();
      var baseWithoutReserve = 0;
      var reserveAmt = 0;
      for (final item in b.costPlan!.items) {
        if (item.category == 'Seed') {
          if (_isSingleSupplierV2 && item.unit.toLowerCase() != 'kg') {
            _seedUnitPrice.text = '${((item.unitPrice * 1000) / _selectedBracket.$3).round()}';
          } else {
            _seedUnitPrice.text = '${item.unitPrice}';
          }
          baseWithoutReserve += item.amount;
        } else if (item.category == 'Feed') {
          _feedTotal.text = '${item.amount}';
          baseWithoutReserve += item.amount;
        } else if (item.category == 'MortalityReserve') {
          reserveAmt = item.amount;
        } else {
          _extraCosts.add(
            _ExtraCostDraft(
              category: _extraCategories.contains(item.category)
                  ? item.category
                  : 'Other',
              description: item.description,
              quantity: item.quantity,
              unit: item.unit,
              unitPrice: item.unitPrice,
              costBearer: item.costBearer,
            ),
          );
          if (item.costBearer == 'Batch') baseWithoutReserve += item.amount;
        }
      }
      if (baseWithoutReserve > 0 && reserveAmt > 0) {
        final pct = ((reserveAmt / baseWithoutReserve) * 100).round().clamp(
          5,
          30,
        );
        _reservePct.text = '$pct';
      }
    }
  }

  Future<void> _reloadSpecs(String crabType) async {
    final range = _holdingRange(crabType);
    setState(() {
      _crabType = crabType;
      _holdingDays.text = '${range.$3}';
      _offers.clear();
    });
    try {
      final list = await ref
          .read(operatorExtendedRepositoryProvider)
          .specs(crabType);
      if (mounted) setState(() => _specs = list);
    } catch (_) {}
  }

  String? _validateStep1() {
    if (_title.text.trim().isEmpty) return 'Nhập tên Lô.';
    if (_qty <= 0 || _qty > 100000) return 'Số con dự kiến phải từ 1 đến 100.000.';
    final avg = int.tryParse(_avgWeight.text.trim()) ?? 0;
    if (avg < 50) return 'Khối lượng trung bình tối thiểu 50 g/con.';
    if (_hasHolding) {
      final (minD, maxD, _) = _holdingRange(_crabType);
      final days = int.tryParse(_holdingDays.text.trim()) ?? 0;
      if (days < minD || days > maxD) {
        return 'Số ngày nuôi của ${statusLabel('crabType', _crabType)} phải từ $minD đến $maxD ngày.';
      }
    }
    if (_seedPrice <= 0) {
      return _isSingleSupplierV2
          ? 'Nhập đơn giá cua đầu vào (> 0 đ/kg).'
          : 'Nhập đơn giá cua giống (> 0 đ/con).';
    }
    if (_isSingleSupplierV2 && _supplierPartyId == null) {
      return 'Chọn nhà cung cấp cua đầu vào.';
    }
    if (_feedAmount <= 0) return 'Nhập tiền thức ăn cả vụ.';
    if (_extraCosts.any((item) => item.unitPrice <= 0)) {
      return 'Nhập số tiền cho từng khoản chi hoặc xóa khoản không dùng.';
    }
    if (!_isCreditA1 && (_reserveRate < 5 || _reserveRate > 30)) {
      return 'Dự phòng hao hụt phải từ 5% đến 30%.';
    }
    if (_batchCostTotal <= 0) {
      return 'Tổng chi phí chuẩn phải > 0 đ.';
    }
    return null;
  }

  String? _validateStep2() {
    if (_offers.isEmpty) return 'Chọn ít nhất một quy cách chào bán.';
    for (final e in _offers.entries) {
      final o = e.value;
      if ((o.pricePerKg ?? 0) <= 0 ||
          (o.conversionWeightG ?? 0) < 50 ||
          (o.offeredQuantity ?? 0) <= 0) {
        return 'Điền đủ giá/kg, gram/con (>=50g) và số lượng cho mọi quy cách đã chọn.';
      }
    }
    // Kiểm tra thứ tự giá cơ bản theo BR-043: G1 không vượt SPECIAL cùng size, BELOW không vượt G1
    final bySize = <String, Map<String, int>>{};
    for (final s in _specs) {
      final draft = _offers[s.specCode];
      if (draft == null || draft.pricePerKg == null) continue;
      final sizeKey = s.sizeCode ?? s.specCode;
      final gradeKey = s.gradeCode ?? 'G1';
      bySize.putIfAbsent(sizeKey, () => {})[gradeKey] = draft.pricePerKg!;
    }
    for (final e in bySize.entries) {
      final grades = e.value;
      if (grades.containsKey('SPECIAL') &&
          grades.containsKey('G1') &&
          grades['G1']! > grades['SPECIAL']!) {
        return 'Cỡ ${e.key}: giá Hạng 1 (${formatVnd(grades['G1']!)}) không được cao hơn Đặc biệt (${formatVnd(grades['SPECIAL']!)}).';
      }
      if (grades.containsKey('G1') &&
          grades.containsKey('BELOW') &&
          grades['BELOW']! > grades['G1']!) {
        return 'Cỡ ${e.key}: giá Dưới chuẩn (${formatVnd(grades['BELOW']!)}) không được cao hơn Hạng 1 (${formatVnd(grades['G1']!)}).';
      }
    }

    final minOffer = _offers.values
        .map((o) => o.pricePerKg!)
        .reduce((a, b) => a < b ? a : b);
    final floor = int.tryParse(_floorPrice.text.trim()) ?? 0;
    if (floor <= 0) return 'Nhập giá sàn đơn hàng cuối.';
    if (floor > minOffer) {
      return 'Giá sàn không cao hơn giá chào thấp nhất (${formatVnd(minOffer)}).';
    }
    if (_offtakeBuyerId == null) return 'Chọn bên cam kết thu mua.';
    final radius =
        double.tryParse(_radiusKm.text.trim().replaceAll(',', '.')) ?? 0;
    if (radius < 50 || radius > 300) {
      return 'Bán kính giao hàng phải từ 50 đến 300 km.';
    }
    final minPreorder = double.tryParse(
      _minPreorderRatioPct.text.trim().replaceAll(',', '.'),
    );
    if (minPreorder == null || minPreorder < 0 || minPreorder > 100) {
      return 'Tỷ lệ đặt trước tối thiểu phải từ 0% đến 100%.';
    }
    final survival = double.tryParse(
      _survivalThreshold.text.trim().replaceAll(',', '.'),
    );
    if (survival == null || survival < 60 || survival > 95) {
      return 'Ngưỡng tỷ lệ sống phải từ 60% đến 95%.';
    }
    final remun = double.tryParse(
      _baseRemuneration.text.trim().replaceAll(',', '.'),
    );
    if (remun == null || remun < 5 || remun > 40) {
      return 'Tỷ lệ thù lao chia lãi phải từ 5% đến 40%.';
    }
    return null;
  }

  Future<void> _saveAllAndGoPreview() async {
    final err1 = _validateStep1();
    if (err1 != null) {
      setState(() => _step = 0);
      showAppToast(context, err1, error: true);
      return;
    }
    final err2 = _validateStep2();
    if (err2 != null) {
      showAppToast(context, err2, error: true);
      return;
    }

    setState(() => _saving = true);
    final batchBody = <String, dynamic>{
      'title': _title.text.trim(),
      'crabType': _crabType,
      'plannedQuantity': _qty,
      'hasHolding': _hasHolding,
      'holdingDays':
          _hasHolding ? int.tryParse(_holdingDays.text.trim()) : null,
      'restockCutoffDays':
          _hasHolding ? int.tryParse(_restockCutoff.text.trim()) : null,
      'expectedAvgWeightG': int.parse(_avgWeight.text.trim()),
      'expectedGrade': _expectedGrade.text.trim().isEmpty
          ? null
          : _expectedGrade.text.trim(),
      'deliveryRadiusKm':
          double.tryParse(_radiusKm.text.trim().replaceAll(',', '.')) ?? 120,
      'dispatchSiteId': _dispatchSiteId,
      'expectedReceiptDate': null,
      'minPreorderRatioPct': double.parse(
        _minPreorderRatioPct.text.trim().replaceAll(',', '.'),
      ),
      'survivalThresholdPct': double.parse(
        _survivalThreshold.text.trim().replaceAll(',', '.'),
      ),
      'baseRemunerationPct': double.parse(
        _baseRemuneration.text.trim().replaceAll(',', '.'),
      ),
      'remunerationTiers': const [],
      'floorPricePerKg': int.parse(_floorPrice.text.trim()),
      'offtakeBuyerPartyId': _offtakeBuyerId,
      'settlementBasis': _settlementBasis,
      if (_isSingleSupplierV2) ...{
        'supplierPartyId': _supplierPartyId,
        'inputWeightBracketId': _bracketId,
        'supplierAgreementNote': _agreementNote.text.trim().isEmpty ? null : _agreementNote.text.trim(),
      },
      'offers': [
        for (final e in _offers.entries)
          {
            'specCode': e.key,
            'pricePerKg': e.value.pricePerKg!,
            'conversionWeightG': e.value.conversionWeightG!,
            'offeredQuantity': e.value.offeredQuantity!,
          },
      ],
    };

    final costBody = <String, dynamic>{
      'items': [
        {
          'category': 'Seed',
          'description': _isSingleSupplierV2 ? 'Cua đầu vào' : 'Cua giống / đầu vào chuẩn RAS',
          'quantity': _isSingleSupplierV2 ? _seedKg : _qty,
          'unit': _isSingleSupplierV2 ? 'kg' : 'con',
          'unitPrice': _seedPrice,
          'basis': _isSingleSupplierV2
              ? 'Khoảng ${_selectedBracket.$2}/con (~${_selectedBracket.$3}g) × $_qty con'
              : '$_qty con × ${formatVnd(_seedPrice)}/con',
          'costBearer': 'Batch',
        },
        if (_feedAmount > 0)
          {
            'category': 'Feed',
            'description': 'Thức ăn & khoáng nuôi trọn chu kỳ',
            'quantity': 1,
            'unit': 'vụ',
            'unitPrice': _feedAmount,
            'basis': 'Khoán chi phí thức ăn chu kỳ',
            'costBearer': 'Batch',
          },
        for (final ex in _extraCosts)
          {
            'category': ex.category,
            'description': ex.description.trim(),
            'quantity': ex.quantity,
            'unit': ex.unit.trim(),
            'unitPrice': ex.unitPrice,
            'basis': null,
            'costBearer': ex.costBearer,
          },
        if (!_isCreditA1)
          {
            'category': 'MortalityReserve',
            'description': 'Dự phòng hao hụt (${_reserveRate.toStringAsFixed(0)}%)',
            'quantity': 1,
            'unit': 'gói',
            'unitPrice': _reserveAmount,
            'basis': '${_reserveRate.toStringAsFixed(0)}% trên tổng chi phí',
            'costBearer': 'Batch',
          },
      ],
      'milestones': null,
      if (_isSingleSupplierV2) 'inputWeightBracketId': _bracketId,
    };

    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final saved = _batch == null
          ? await repo.createBatch(batchBody)
          : await repo.updateBatch(_batch!.batchCode, batchBody);
      var latest = await repo.saveCostPlan(saved.batchCode, costBody);
      if (_proofBytes != null && _proofName != null) {
        latest = await repo.uploadSupplierAgreementProof(
          saved.batchCode,
          bytes: _proofBytes!,
          fileName: _proofName!,
          note: _agreementNote.text.trim().isEmpty ? null : _agreementNote.text.trim(),
        );
      }
      ref.invalidate(operatorBatchesProvider);
      if (!mounted) return;
      setState(() {
        _batch = latest;
        _proofBytes = null;
        _proofName = null;
        _saving = false;
        _confirmedPreview = false;
        _step = 2;
      });
      await _loadContractPreview(latest.batchCode);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _loadContractPreview(String batchCode) async {
    setState(() => _loadingPreview = true);
    try {
      final preview = await ref
          .read(operatorExtendedRepositoryProvider)
          .contractPreviewContent(batchCode);
      if (mounted) {
        setState(() {
          _preview = preview;
          _loadingPreview = false;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _loadingPreview = false);
    }
  }

  Future<void> _submitForApproval() async {
    final batch = _batch;
    if (batch == null) return;
    final ok = await showConfirmSheet(
      context,
      title: 'Gửi Lô ${batch.batchCode} để duyệt',
      message: 'Sau khi gửi duyệt, Lô tạm khoá chỉnh sửa cho tới khi Admin xem xét.',
      confirmLabel: 'Xác nhận gửi duyệt',
    );
    if (ok == null || !mounted) return;
    setState(() => _saving = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      await repo.submitBatch(
        batch.batchCode,
        termsVersion: batch.isSingleSupplierV2 ? batch.supplierTerms?.termsVersion : null,
        supplierTermsConfirmed: batch.isSingleSupplierV2 ? _confirmedPreview : null,
      );
      ref.invalidate(operatorBatchesProvider);
      if (mounted) {
        showAppToast(context, 'Đã gửi Lô cho Admin duyệt.');
        context.go(Routes.operatorBatch(batch.batchCode));
      }
    } on DioException catch (e) {
      if (!mounted) return;
      if (e.response?.statusCode == 409) {
        final refreshed = await ref.read(operatorExtendedRepositoryProvider).batchDetail(batch.batchCode);
        if (mounted) {
          setState(() {
            _batch = refreshed;
            _confirmedPreview = false;
            _saving = false;
          });
          showAppToast(context, 'Điều khoản đã thay đổi — vui lòng kiểm tra lại và xác nhận gửi duyệt.', error: true);
        }
        return;
      }
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _cancelDraftBatch() async {
    final batch = _batch;
    if (batch == null) return;
    final reasonCtrl = TextEditingController();
    var busy = false;
    final cancelled = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(
              20,
              12,
              20,
              20 + MediaQuery.of(ctx).viewInsets.bottom,
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Huỷ Lô ${batch.batchCode}',
                  style: Theme.of(ctx).textTheme.titleLarge,
                ),
                const SizedBox(height: 10),
                TextField(
                  controller: reasonCtrl,
                  maxLines: 3,
                  maxLength: 300,
                  decoration: const InputDecoration(labelText: 'Lý do huỷ'),
                  onChanged: (_) => setModal(() {}),
                ),
                const SizedBox(height: 12),
                FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: AppColors.danger),
                  onPressed: busy || reasonCtrl.text.trim().isEmpty
                      ? null
                      : () async {
                          setModal(() => busy = true);
                          try {
                            await ref
                                .read(operatorExtendedRepositoryProvider)
                                .cancelBatch(
                                  batch.batchCode,
                                  reasonCtrl.text.trim(),
                                );
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() => busy = false);
                            if (mounted) {
                              showAppToast(
                                context,
                                apiErrorMessage(e),
                                error: true,
                              );
                            }
                          }
                        },
                  child: Text(busy ? 'Đang huỷ…' : 'Xác nhận huỷ Lô'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    reasonCtrl.dispose();
    if (cancelled == true && mounted) {
      ref.invalidate(operatorBatchesProvider);
      showAppToast(context, 'Đã huỷ Lô.');
      context.go(Routes.operatorBatches);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final profile = ref.watch(operatorProfileProvider).value;
    final blocked =
        widget.batchCode == null &&
        profile != null &&
        (!profile.isApproved || !profile.isOwner);
    final (minHold, maxHold, _) = _holdingRange(_crabType);

    return Scaffold(
      body: SafeArea(
        child: _loadingInit
            ? const Padding(
                padding: EdgeInsets.all(20),
                child: LoadingSkeleton(rows: 4),
              )
            : ListView(
                padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
                children: [
                  SubPageHeader(
                    title: _batch != null
                        ? 'Sửa ${_batch!.batchCode}'
                        : 'Tạo Lô P (RAS)',
                    trailing: _batch != null
                        ? StatusPill(kind: 'batch', value: _batch!.status)
                        : null,
                  ),
                  const SizedBox(height: 12),
                  WizardStepsBar(steps: _steps, currentStep: _step),
                  const SizedBox(height: 14),
                  if (blocked) ...[
                    AppCard(
                      color: palette.danger.withValues(alpha: 0.08),
                      child: const Text(
                        'Hồ sơ hộ nuôi chưa được duyệt nên chưa tạo được Lô mới.',
                      ),
                    ),
                    const SizedBox(height: 12),
                  ],
                  if (_batch?.rejectionReason != null &&
                      _batch!.rejectionReason!.isNotEmpty) ...[
                    AppCard(
                      color: palette.danger.withValues(alpha: 0.08),
                      child: Text(
                        'Admin yêu cầu sửa: ${_batch!.rejectionReason}',
                      ),
                    ),
                    const SizedBox(height: 12),
                  ],
                  if (_step == 0) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Thông số nuôi RAS',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 10),
                          TextField(
                            controller: _title,
                            maxLength: 200,
                            decoration: const InputDecoration(
                              labelText: 'Tên Lô',
                              hintText: 'Cua thịt hộp Năm Căn — đợt tháng 12',
                            ),
                          ),
                          const SizedBox(height: 8),
                          DropdownButtonFormField<String>(
                            initialValue: _crabType,
                            decoration: const InputDecoration(
                              labelText: 'Loại cua nuôi',
                            ),
                            items: [
                              for (final c in _crabTypes)
                                DropdownMenuItem(
                                  value: c,
                                  child: Text(statusLabel('crabType', c)),
                                ),
                            ],
                            onChanged: (v) {
                              if (v != null && v != _crabType) _reloadSpecs(v);
                            },
                          ),
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: TextField(
                                  controller: _plannedQty,
                                  keyboardType: TextInputType.number,
                                  inputFormatters: [
                                    FilteringTextInputFormatter.digitsOnly,
                                  ],
                                  decoration: const InputDecoration(
                                    labelText: 'Sản lượng (con)',
                                    suffixText: 'con',
                                  ),
                                  onChanged: (_) => setState(() {}),
                                ),
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: TextField(
                                  controller: _avgWeight,
                                  keyboardType: TextInputType.number,
                                  inputFormatters: [
                                    FilteringTextInputFormatter.digitsOnly,
                                  ],
                                  decoration: const InputDecoration(
                                    labelText: 'KL TB dự kiến',
                                    suffixText: 'g',
                                  ),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 8),
                          SwitchListTile(
                            contentPadding: EdgeInsets.zero,
                            value: _hasHolding,
                            onChanged: (v) => setState(() => _hasHolding = v),
                            title: const Text('Có lưu nuôi trong hộp RAS'),
                            subtitle: const Text(
                              'Tắt nếu mua về kiểm phẩm rồi xuất giao ngay',
                            ),
                          ),
                          if (_hasHolding)
                            Row(
                              children: [
                                Expanded(
                                  child: TextField(
                                    controller: _holdingDays,
                                    keyboardType: TextInputType.number,
                                    inputFormatters: [
                                      FilteringTextInputFormatter.digitsOnly,
                                    ],
                                    decoration: InputDecoration(
                                      labelText:
                                          'Số ngày nuôi ($minHold–$maxHold)',
                                      suffixText: 'ngày',
                                    ),
                                  ),
                                ),
                                const SizedBox(width: 10),
                                Expanded(
                                  child: TextField(
                                    controller: _restockCutoff,
                                    keyboardType: TextInputType.number,
                                    inputFormatters: [
                                      FilteringTextInputFormatter.digitsOnly,
                                    ],
                                    decoration: const InputDecoration(
                                      labelText: 'Hạn thả bù',
                                      suffixText: 'ngày',
                                    ),
                                  ),
                                ),
                              ],
                            ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Chi phí cả vụ',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          if (_isSingleSupplierV2) ...[
                            const SizedBox(height: 10),
                            Text('Cỡ cua đầu vào (g/con)', style: Theme.of(context).textTheme.bodySmall),
                            const SizedBox(height: 6),
                            Wrap(
                              spacing: 8,
                              runSpacing: 8,
                              children: [
                                for (final b in _inputWeightBrackets)
                                  ChoiceChip(
                                    label: Text(b.$2),
                                    selected: _bracketId == b.$1,
                                    onSelected: (_) => setState(() => _bracketId = b.$1),
                                  ),
                              ],
                            ),
                          ],
                          const SizedBox(height: 10),
                          TextField(
                            controller: _seedUnitPrice,
                            keyboardType: TextInputType.number,
                            inputFormatters: [
                              FilteringTextInputFormatter.digitsOnly,
                            ],
                            decoration: InputDecoration(
                              labelText: _isSingleSupplierV2
                                  ? 'Đơn giá cua đầu vào (đ/kg)'
                                  : 'Đơn giá cua đầu vào (đ/con)',
                              helperText: _isSingleSupplierV2
                                  ? 'Tổng tiền mua cua (~${_seedKg.toStringAsFixed(1)} kg): ${formatVnd(_seedTotal)}'
                                  : 'Tổng tiền giống: ${formatVnd(_seedTotal)}',
                              suffixText: _isSingleSupplierV2 ? 'đ/kg' : 'đ',
                            ),
                            onChanged: (_) => setState(() {}),
                          ),
                          if (_isSingleSupplierV2) ...[
                            const SizedBox(height: 10),
                            DropdownButtonFormField<int>(
                              initialValue: _suppliers.any((s) => s.partyId == _supplierPartyId) ? _supplierPartyId : null,
                              decoration: const InputDecoration(labelText: 'Nhà cung cấp duy nhất'),
                              items: [
                                for (final s in _suppliers)
                                  DropdownMenuItem(
                                    value: s.partyId,
                                    child: Text(
                                      s.verificationStatus == 'Verified'
                                          ? s.legalName
                                          : '${s.legalName} (chờ Admin xác minh)',
                                    ),
                                  ),
                              ],
                              onChanged: (v) => setState(() => _supplierPartyId = v),
                            ),
                            const SizedBox(height: 8),
                            OutlinedButton.icon(
                              onPressed: () async {
                                final file = await ImagePicker().pickImage(
                                  source: ImageSource.gallery,
                                  maxWidth: 2000,
                                  imageQuality: 88,
                                );
                                if (file == null) return;
                                final bytes = await file.readAsBytes();
                                if (!mounted) return;
                                setState(() {
                                  _proofBytes = bytes;
                                  _proofName = file.name;
                                });
                              },
                              icon: const Icon(Icons.upload_file_rounded, size: 18),
                              label: Text(
                                _proofName != null
                                    ? 'Đã chọn chứng từ: $_proofName'
                                    : (_batch?.supplierTerms?.agreementDocId != null
                                        ? 'Đã có chứng từ thoả thuận (chọn ảnh khác)'
                                        : 'Tải ảnh chứng từ thoả thuận vựa'),
                              ),
                            ),
                            const SizedBox(height: 8),
                            TextField(
                              controller: _agreementNote,
                              maxLength: 300,
                              decoration: const InputDecoration(labelText: 'Ghi chú thoả thuận với vựa (tuỳ chọn)'),
                            ),
                            Text(
                              'Giao bù trong $_replacementHours giờ · Hạn công nợ $_creditDays ngày · Vượt ngân sách đầu vào do hộ nuôi tự bù.',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                flex: 2,
                                child: TextField(
                                  controller: _feedTotal,
                                  keyboardType: TextInputType.number,
                                  inputFormatters: [
                                    FilteringTextInputFormatter.digitsOnly,
                                  ],
                                  decoration: const InputDecoration(
                                    labelText: 'Thức ăn cả vụ',
                                    suffixText: 'đ',
                                  ),
                                  onChanged: (_) => setState(() {}),
                                ),
                              ),
                              if (!_isCreditA1) ...[
                                const SizedBox(width: 10),
                                Expanded(
                                  child: TextField(
                                    controller: _reservePct,
                                    keyboardType: TextInputType.number,
                                    inputFormatters: [
                                      FilteringTextInputFormatter.digitsOnly,
                                    ],
                                    decoration: const InputDecoration(
                                      labelText: 'Dự phòng (5–30)',
                                      suffixText: '%',
                                    ),
                                    onChanged: (_) => setState(() {}),
                                  ),
                                ),
                              ],
                            ],
                          ),
                          const SizedBox(height: 12),
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: palette.surfaceMuted,
                              borderRadius: BorderRadius.circular(14),
                            ),
                            child: KeyValueList(
                              rows: [
                                if (!_isCreditA1)
                                  (
                                    'Dự phòng hao hụt',
                                    formatVnd(_reserveAmount),
                                  ),
                                (
                                  'Chi phí chuẩn / con',
                                  formatVnd(_costPerCrab),
                                ),
                                (
                                  'Vốn mục tiêu',
                                  formatVnd(_targetCapital),
                                ),
                                (
                                  'Vốn tối thiểu ($_minCapPct%)',
                                  formatVnd(_minViableCapital),
                                ),
                              ],
                            ),
                          ),
                          const SizedBox(height: 8),
                          OutlinedButton.icon(
                            onPressed: () => setState(() {
                              _extraCosts.add(
                                _ExtraCostDraft(
                                  category: 'Utilities',
                                  description: 'Điện nước / Vi sinh',
                                  unit: 'vụ',
                                  quantity: 1,
                                ),
                              );
                            }),
                            icon: const Icon(Icons.add_rounded, size: 18),
                            label: const Text('Thêm khoản chi khác'),
                          ),
                          for (var i = 0; i < _extraCosts.length; i++) ...[
                            const SizedBox(height: 8),
                            Row(
                              key: ObjectKey(_extraCosts[i]),
                              children: [
                                Expanded(
                                  flex: 2,
                                  child: TextFormField(
                                    initialValue: _extraCosts[i].description,
                                    decoration: const InputDecoration(
                                      labelText: 'Tên khoản chi',
                                    ),
                                    onChanged: (v) =>
                                        _extraCosts[i].description = v,
                                  ),
                                ),
                                const SizedBox(width: 8),
                                Expanded(
                                  child: TextFormField(
                                    initialValue: _extraCosts[i].unitPrice > 0
                                        ? '${_extraCosts[i].unitPrice}'
                                        : '',
                                    keyboardType: TextInputType.number,
                                    decoration: const InputDecoration(
                                      labelText: 'Số tiền (đ)',
                                    ),
                                    onChanged: (v) => setState(
                                      () => _extraCosts[i].unitPrice =
                                          int.tryParse(v.trim()) ?? 0,
                                    ),
                                  ),
                                ),
                                IconButton(
                                  onPressed: () =>
                                      setState(() => _extraCosts.removeAt(i)),
                                  icon: Icon(
                                    Icons.delete_outline_rounded,
                                    color: palette.danger,
                                  ),
                                ),
                              ],
                            ),
                          ],
                        ],
                      ),
                    ),
                    const SizedBox(height: 14),
                    BrandPillButton(
                      label: 'Tiếp tục: Giá bán & Chia lãi',
                      icon: Icons.arrow_forward_rounded,
                      onPressed: () {
                        final err = _validateStep1();
                        if (err != null) {
                          showAppToast(context, err, error: true);
                          return;
                        }
                        setState(() => _step = 1);
                      },
                    ),
                  ] else if (_step == 1) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Bảng chào giá theo quy cách',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 6),
                          for (final s in _specs) ...[
                            CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: _offers.containsKey(s.specCode),
                              title: Text(
                                s.name,
                                style: const TextStyle(
                                  fontWeight: FontWeight.w600,
                                ),
                              ),
                              subtitle: s.refMinPricePerKg != null &&
                                      s.refMaxPricePerKg != null
                                  ? Text(
                                      'Tham khảo: ${formatVnd(s.refMinPricePerKg!)} – ${formatVnd(s.refMaxPricePerKg!)}/kg'
                                      '${s.refMapePct != null ? ' (sai số ~${s.refMapePct!.toStringAsFixed(0)}%)' : ''}',
                                      style: Theme.of(
                                        context,
                                      ).textTheme.bodySmall,
                                    )
                                  : null,
                              onChanged: (on) {
                                setState(() {
                                  if (on == true) {
                                    final avgRef = (s.refMinPricePerKg != null &&
                                            s.refMaxPricePerKg != null)
                                        ? ((s.refMinPricePerKg! +
                                                    s.refMaxPricePerKg!) /
                                                2)
                                            .round()
                                        : null;
                                    _offers[s.specCode] = _OfferDraft(
                                      pricePerKg: avgRef,
                                      conversionWeightG:
                                          int.tryParse(_avgWeight.text.trim()) ??
                                          350,
                                      offeredQuantity: _qty,
                                    );
                                  } else {
                                    _offers.remove(s.specCode);
                                  }
                                });
                              },
                            ),
                            if (_offers.containsKey(s.specCode))
                              Padding(
                                padding: const EdgeInsets.only(bottom: 10),
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Row(
                                      children: [
                                        Expanded(
                                          flex: 2,
                                          child: TextFormField(
                                            key: ValueKey(
                                              'price-${s.specCode}-${_offers[s.specCode]!.pricePerKg}',
                                            ),
                                            initialValue: _offers[s.specCode]!
                                                    .pricePerKg
                                                    ?.toString() ??
                                                '',
                                            keyboardType: TextInputType.number,
                                            decoration: const InputDecoration(
                                              labelText: 'Giá bán/kg (đ)',
                                            ),
                                            onChanged: (v) => _offers[s
                                                    .specCode]!
                                                .pricePerKg = int.tryParse(
                                              v.trim(),
                                            ),
                                          ),
                                        ),
                                        const SizedBox(width: 6),
                                        Expanded(
                                          child: TextFormField(
                                            initialValue: _offers[s.specCode]!
                                                    .conversionWeightG
                                                    ?.toString() ??
                                                '',
                                            keyboardType: TextInputType.number,
                                            decoration: const InputDecoration(
                                              labelText: 'g/con',
                                            ),
                                            onChanged: (v) => _offers[s
                                                    .specCode]!
                                                .conversionWeightG = int.tryParse(
                                              v.trim(),
                                            ),
                                          ),
                                        ),
                                        const SizedBox(width: 6),
                                        Expanded(
                                          child: TextFormField(
                                            initialValue: _offers[s.specCode]!
                                                    .offeredQuantity
                                                    ?.toString() ??
                                                '',
                                            keyboardType: TextInputType.number,
                                            decoration: const InputDecoration(
                                              labelText: 'Số con',
                                            ),
                                            onChanged: (v) => _offers[s
                                                    .specCode]!
                                                .offeredQuantity = int.tryParse(
                                              v.trim(),
                                            ),
                                          ),
                                        ),
                                      ],
                                    ),
                                    if (s.refMinPricePerKg != null &&
                                        s.refMaxPricePerKg != null)
                                      Align(
                                        alignment: Alignment.centerRight,
                                        child: TextButton(
                                          onPressed: () => setState(() {
                                            _offers[s.specCode]!.pricePerKg =
                                                ((s.refMinPricePerKg! +
                                                            s
                                                                .refMaxPricePerKg!) /
                                                        2)
                                                    .round();
                                          }),
                                          child: const Text(
                                            'Điền nhanh giá tham khảo',
                                          ),
                                        ),
                                      ),
                                  ],
                                ),
                              ),
                          ],
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Bao tiêu & Chia lãi',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 10),
                          DropdownButtonFormField<int>(
                            initialValue: _offtakeBuyerId,
                            decoration: const InputDecoration(
                              labelText: 'Bên cam kết thu mua',
                            ),
                            items: [
                              for (final b in _buyers)
                                DropdownMenuItem(
                                  value: b.partyId,
                                  child: Text(b.legalName),
                                ),
                            ],
                            onChanged: (v) =>
                                setState(() => _offtakeBuyerId = v),
                          ),
                          const SizedBox(height: 10),
                          TextField(
                            controller: _floorPrice,
                            keyboardType: TextInputType.number,
                            decoration: const InputDecoration(
                              labelText: 'Giá sàn đơn hàng cuối (đ/kg)',
                              suffixText: 'đ',
                            ),
                          ),
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: TextField(
                                  controller: _radiusKm,
                                  keyboardType: TextInputType.number,
                                  decoration: const InputDecoration(
                                    labelText: 'Bán kính giao (50–300)',
                                    suffixText: 'km',
                                  ),
                                ),
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: TextField(
                                  controller: _minPreorderRatioPct,
                                  keyboardType: TextInputType.number,
                                  decoration: const InputDecoration(
                                    labelText: 'Tỷ lệ cọc mở Lô',
                                    suffixText: '%',
                                  ),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: TextField(
                                  controller: _survivalThreshold,
                                  keyboardType: TextInputType.number,
                                  decoration: const InputDecoration(
                                    labelText: 'Tỷ lệ sống (60–95)',
                                    suffixText: '%',
                                  ),
                                ),
                              ),
                              const SizedBox(width: 10),
                              Expanded(
                                child: TextField(
                                  controller: _baseRemuneration,
                                  keyboardType: TextInputType.number,
                                  decoration: const InputDecoration(
                                    labelText: 'Chia lãi Hộ nuôi (5–40)',
                                    suffixText: '%',
                                  ),
                                ),
                              ),
                            ],
                          ),
                          const SizedBox(height: 8),
                          MoreSection(
                            label: 'Tuỳ chọn xuất hàng & Quyết toán',
                            children: [
                              TextField(
                                controller: _expectedGrade,
                                decoration: const InputDecoration(
                                  labelText: 'Hạng dự kiến',
                                ),
                              ),
                              if (_sites.isNotEmpty) ...[
                                const SizedBox(height: 8),
                                DropdownButtonFormField<int?>(
                                  initialValue: _dispatchSiteId,
                                  decoration: const InputDecoration(
                                    labelText: 'Điểm xuất hàng',
                                  ),
                                  items: [
                                    const DropdownMenuItem<int?>(
                                      value: null,
                                      child: Text('Trại mặc định'),
                                    ),
                                    for (final s in _sites)
                                      DropdownMenuItem<int?>(
                                        value: s.siteId,
                                        child: Text(s.name),
                                      ),
                                  ],
                                  onChanged: (v) =>
                                      setState(() => _dispatchSiteId = v),
                                ),
                              ],
                              const SizedBox(height: 8),
                              DropdownButtonFormField<String>(
                                initialValue: _settlementBasis,
                                decoration: const InputDecoration(
                                  labelText: 'Cơ sở quyết toán',
                                ),
                                items: const [
                                  DropdownMenuItem(
                                    value: 'StandardCost',
                                    child: Text('Theo Chi phí chuẩn'),
                                  ),
                                  DropdownMenuItem(
                                    value: 'ActualCost',
                                    child: Text('Theo chi phí thực tế'),
                                  ),
                                ],
                                onChanged: (v) => setState(
                                  () => _settlementBasis = v ?? 'StandardCost',
                                ),
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 14),
                    Row(
                      children: [
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () => setState(() => _step = 0),
                            child: const Text('Quay lại'),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          flex: 2,
                          child: BrandPillButton(
                            label: _saving
                                ? 'Đang lưu…'
                                : 'Lưu & Xem hợp đồng',
                            icon: Icons.description_outlined,
                            busy: _saving,
                            onPressed: _saving ? null : _saveAllAndGoPreview,
                          ),
                        ),
                      ],
                    ),
                  ] else ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            'Kiểm tra 4 điều kiện trước khi gửi duyệt',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 10),
                          _CheckRow(
                            ok: (_batch?.plannedQuantity ?? 0) > 0,
                            label:
                                '1. Kế hoạch RAS (${_batch?.plannedQuantity ?? _qty} con)',
                          ),
                          _CheckRow(
                            ok: _batch?.costPlan != null &&
                                (_batch!.costPlan!.items.any(
                                  (i) => _isCreditA1 ? i.category == 'Seed' : i.category == 'MortalityReserve',
                                )),
                            label:
                                '2. Chi phí cả vụ',
                          ),
                          _CheckRow(
                            ok: (_batch?.offers.isNotEmpty ?? false) &&
                                (_batch?.floorPricePerKg ?? 0) > 0,
                            label:
                                '3. Chào giá (${_batch?.offers.length ?? _offers.length} quy cách · giá sàn ${formatVnd(_batch?.floorPricePerKg ?? 0)}/kg)',
                          ),
                          if (_isSingleSupplierV2) ...[
                            _CheckRow(
                              ok: _batch?.supplierTerms?.supplierPartyId != null &&
                                  _batch?.supplierTerms?.supplierVerificationStatus == 'Verified' &&
                                  (_batch?.supplierTerms?.supplierRoleActive ?? false),
                              label:
                                  '4. Nhà cung cấp đã xác minh (${_batch?.supplierTerms?.supplierName ?? 'Chưa chọn'})',
                            ),
                            _CheckRow(
                              ok: _batch?.supplierTerms?.agreementDocId != null,
                              label: '5. Chứng từ thoả thuận vựa',
                            ),
                          ] else
                            _CheckRow(
                              ok: (_batch?.offtakeBuyerPartyId != null) &&
                                  (_batch?.baseRemunerationPct != null),
                              label:
                                  '4. Bao tiêu & Chia lãi (${_batch?.baseRemunerationPct?.toStringAsFixed(0) ?? _baseRemuneration.text}%)',
                            ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Row(
                            children: [
                              Expanded(
                                child: Text(
                                  'Xem trước hợp đồng góp vốn',
                                  style: Theme.of(context).textTheme.titleMedium,
                                ),
                              ),
                              if (_preview != null)
                                InfoChip(label: _preview!.templateVersion),
                            ],
                          ),
                          const SizedBox(height: 8),
                          if (_loadingPreview)
                            const LoadingSkeleton(rows: 2)
                          else if (_preview == null)
                            OutlinedButton(
                              onPressed: _batch == null
                                  ? null
                                  : () =>
                                      _loadContractPreview(_batch!.batchCode),
                              child: const Text('Tải bản xem trước hợp đồng'),
                            )
                          else ...[
                            KeyValueList(
                              rows: [
                                ('Mã nháp', _preview!.contractNo),
                                ('Bên A (Hộ nuôi)', _preview!.operatorName),
                                (
                                  'Bên B (Nhà đầu tư)',
                                  _preview!.investorPlaceholder,
                                ),
                                for (final entry
                                    in _preview!.values.entries.take(6))
                                  (entry.key, entry.value),
                              ],
                            ),
                            if (_preview!.legalNotice.isNotEmpty) ...[
                              const SizedBox(height: 8),
                              Text(
                                _preview!.legalNotice,
                                style: TextStyle(
                                  fontSize: 12.5,
                                  color: palette.warning,
                                ),
                              ),
                            ],
                          ],
                          const SizedBox(height: 8),
                          CheckboxListTile(
                            contentPadding: EdgeInsets.zero,
                            value: _confirmedPreview,
                            onChanged: (v) =>
                                setState(() => _confirmedPreview = v ?? false),
                            title: const Text(
                              'Tôi đã kiểm tra bản xem trước hợp đồng góp vốn và xác nhận gửi duyệt.',
                              style: TextStyle(fontSize: 13.5),
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 14),
                    Row(
                      children: [
                        Expanded(
                          child: OutlinedButton(
                            onPressed: () => setState(() => _step = 1),
                            child: const Text('Sửa lại'),
                          ),
                        ),
                        const SizedBox(width: 10),
                        if (_batch?.canSubmit ?? false)
                          Expanded(
                            flex: 2,
                            child: BrandPillButton(
                              label: _saving ? 'Đang gửi…' : 'Gửi Admin duyệt',
                              icon: Icons.send_rounded,
                              busy: _saving,
                              onPressed: (!_confirmedPreview || _saving)
                                  ? null
                                  : _submitForApproval,
                            ),
                          ),
                      ],
                    ),
                    if (_batch?.canCancel ?? false) ...[
                      const SizedBox(height: 10),
                      OutlinedButton.icon(
                        style: OutlinedButton.styleFrom(
                          foregroundColor: palette.danger,
                        ),
                        onPressed: _saving ? null : _cancelDraftBatch,
                        icon: const Icon(Icons.cancel_outlined),
                        label: const Text('Huỷ Lô'),
                      ),
                    ],
                  ],
                ],
              ),
      ),
    );
  }
}

class _CheckRow extends StatelessWidget {
  const _CheckRow({required this.ok, required this.label});
  final bool ok;
  final String label;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4),
      child: Row(
        children: [
          Icon(
            ok ? Icons.check_circle_rounded : Icons.error_outline_rounded,
            size: 18,
            color: ok ? palette.success : palette.warning,
          ),
          const SizedBox(width: 8),
          Expanded(
            child: Text(
              label,
              style: TextStyle(
                fontSize: 13.5,
                color: ok ? palette.ink : palette.warning,
                fontWeight: ok ? FontWeight.w500 : FontWeight.w600,
              ),
            ),
          ),
        ],
      ),
    );
  }
}
