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
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/lifecycle_stepper.dart';
import '../../account/data/payout_repository.dart';
import '../../account/data/sites_repository.dart';
import '../../investor/widgets/investor_ui.dart' show webLauncherProvider;
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_repository.dart';
import 'ras_batch_model.dart';
import 'supplier_account_sheet.dart';

/// Chi phí chuẩn mỗi con làm tròn lên (`ceil(totalCost / plannedQty)`), khớp web và máy chủ.
int calcStandardCostPerCrab(int totalCost, int plannedQty) {
  if (totalCost <= 0 || plannedQty <= 0) return 0;
  return (totalCost / plannedQty).ceil();
}

/// Tạo / sửa Lô P (`/o/batches/new`, `/o/batches/:code/edit`), cùng luồng với web:
/// 1. Thiết lập Lô (kế hoạch nuôi và nơi cung cấp cua, chi phí cả vụ 3 dòng, giá bán theo cỡ, chia tiền lời)
/// 2. Xem hợp đồng và gửi Admin duyệt.
class BatchFormPage extends ConsumerStatefulWidget {
  const BatchFormPage({super.key, this.batchCode});
  final String? batchCode;

  @override
  ConsumerState<BatchFormPage> createState() => _BatchFormPageState();
}

class _BatchFormPageState extends ConsumerState<BatchFormPage> {
  static const _steps = ['1. Thiết lập lô', '2. Xem và gửi duyệt'];

  int _step = 0;
  bool _loading = true;
  bool _saving = false;
  bool _attempted = false;
  bool _termsOpen = false;
  bool _loadingPreview = false;
  bool _confirmed = false;
  /// Đã mở toàn văn hợp đồng của đúng bản đang xem; chưa mở thì chưa cho xác nhận.
  bool _contractOpened = false;
  bool _uploadingProof = false;
  String? _conflictNote;
  Map<String, dynamic>? _activeRestriction;
  BatchDetailModel? _batch;
  ContractPreviewContent? _preview;

  List<PartySite> _sites = const [];
  int? _siteId;
  int? _freeBoxes;
  List<SpecOption> _specs = const [];
  bool _specsLoaded = false;
  List<DirectoryParty> _suppliers = const [];

  /// null khi chưa đọc được cấu hình của Quản trị: chưa cho lưu dự toán, không dùng mức ghi cứng.
  CostNormConfig? _norms;

  String _crabType = 'FatteningMudCrab';
  int? _supplierPartyId;
  Uint8List? _proofBytes;
  String? _proofName;
  int _replacementHours = 24;
  final Map<String, int> _offers = {};
  late CostDraft _cost = CostDraft(bracketId: defaultBracketId(_crabType));
  final _touched = <String>{};

  final _title = TextEditingController();
  final _qty = TextEditingController();
  final _days = TextEditingController();
  final _supplierName = TextEditingController();
  final _supplierPhone = TextEditingController();
  final _agreementNote = TextEditingController();
  final _seedPrice = TextEditingController();
  final _seedTolerance = TextEditingController();
  final _feedPrice = TextEditingController();
  final _utilities = TextEditingController();
  final _utilitiesBasis = TextEditingController();
  final _radius = TextEditingController(text: '$defaultDeliveryKm');
  final _survival = TextEditingController(text: formatPct(defaultSurvivalPct));
  final _remuneration = TextEditingController(text: formatPct(defaultRemunerationPct));
  final Map<String, TextEditingController> _priceCtrls = {};

  @override
  void initState() {
    super.initState();
    _title.text = 'Lô cua nuôi — đợt tháng ${DateTime.now().month}';
    _days.text = '${crabArchetype(_crabType).defaultDays}';
    _load();
  }

  @override
  void dispose() {
    for (final c in [
      _title, _qty, _days, _supplierName, _supplierPhone, _agreementNote, _seedPrice, _seedTolerance, _feedPrice,
      _utilities, _utilitiesBasis, _radius, _survival, _remuneration, ..._priceCtrls.values,
    ]) {
      c.dispose();
    }
    super.dispose();
  }

  bool get _isSingleSupplierV2 => _batch == null ? true : _batch!.isSingleSupplierV2;

  // ---------- nạp dữ liệu ----------

  Future<void> _load() async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    try {
      final (suppliers, sites, existing, norms, boxes, params, restrictions) = await (
        repo.partyDirectory(roleType: 'Supplier').catchError((_) => const <DirectoryParty>[]),
        ref.read(mySitesProvider(null).future).catchError((_) => const <PartySite>[]),
        widget.batchCode != null ? repo.batchDetail(widget.batchCode!) : Future<BatchDetailModel?>.value(null),
        repo.costNorms().then<CostNormConfig?>((n) => n).catchError((_) => null),
        repo.farmBoxes(status: 'Available', pageSize: 1).then<int?>((p) => p.total).catchError((_) => null),
        repo.publicParameters().catchError((_) => const <String, double>{}),
        repo.myRestrictions().catchError((_) => const <Map<String, dynamic>>[]),
      ).wait;
      if (!mounted) return;
      setState(() {
        _suppliers = suppliers;
        _sites = [
          for (final s in sites)
            if (s.siteType == 'Farm' || s.siteType == 'Warehouse') s,
        ];
        _norms = norms;
        _freeBoxes = boxes;
        _replacementHours = params['SupplierReplacementWindowHours']?.round() ?? _replacementHours;
        _activeRestriction = restrictions.cast<Map<String, dynamic>?>().firstWhere(
          (r) => r != null && r['status'] == 'Active',
          orElse: () => null,
        );
        if (existing != null) _apply(existing);
        _loading = false;
      });
      await _loadSpecs();
    } catch (e) {
      if (!mounted) return;
      setState(() => _loading = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _loadSpecs() async {
    setState(() => _specsLoaded = false);
    try {
      final list = await ref.read(operatorExtendedRepositoryProvider).specs(_crabType);
      if (mounted) {
        setState(() {
          _specs = list;
          _specsLoaded = true;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _specsLoaded = false);
    }
  }

  void _apply(BatchDetailModel b) {
    _batch = b;
    _crabType = b.crabType;
    _title.text = b.title;
    _qty.text = '${b.plannedQuantity}';
    _days.text = '${b.holdingDays ?? crabArchetype(b.crabType).defaultDays}';
    _siteId = b.dispatchSiteId;
    _radius.text = b.deliveryRadiusKm.round().toString();
    _survival.text = formatPct(b.survivalThresholdPct ?? defaultSurvivalPct);
    _remuneration.text = formatPct(b.baseRemunerationPct ?? defaultRemunerationPct);
    final supplier = b.plannedSupplier;
    final st = b.supplierTerms;
    if (supplier != null) {
      _supplierPartyId = supplier.partyId;
      _supplierName.text = supplier.legalName;
      _supplierPhone.text = supplier.phone == null ? '' : formatSupplierPhone(supplier.phone!);
    } else if (st != null && st.supplierPartyId != null) {
      _supplierPartyId = st.supplierPartyId;
      final dirMatch = _suppliers.where((p) => p.partyId == st.supplierPartyId).firstOrNull;
      _supplierName.text = st.supplierName ?? dirMatch?.legalName ?? '';
      final dirPhone = dirMatch?.phone;
      if (dirPhone != null) _supplierPhone.text = formatSupplierPhone(dirPhone);
    }
    _agreementNote.text = st?.agreementNote ?? '';
    _replacementHours = st?.replacementWindowHours ?? _replacementHours;
    _offers
      ..clear()
      ..addEntries(b.offers.map((o) => MapEntry(o.specCode, o.pricePerKg)));
    _cost = initialCostDraft(b, b.crabType);
    final stBracketId = st?.inputWeightBracketId;
    if (stBracketId != null && inputBracketsFor(b.crabType).any((br) => br.id == stBracketId)) {
      _cost.bracketId = stBracketId;
    }
    _setMoney(_seedPrice, _cost.seedPricePerKg);
    _seedTolerance.text = _cost.seedTolerancePct == null ? '' : formatPct(_cost.seedTolerancePct!);
    _setMoney(_feedPrice, _cost.feedPricePerKg);
    _setMoney(_utilities, _cost.utilitiesAmount);
    _utilitiesBasis.text = _cost.utilitiesBasis;
  }

  void _setMoney(TextEditingController c, int? v) => c.text = v == null ? '' : formatCount(v);

  // ---------- số liệu tính ra ----------

  int? get _plannedQty => int.tryParse(_qty.text.trim());
  int? get _holdingDays => int.tryParse(_days.text.trim());
  CrabArchetype get _type => crabArchetype(_crabType);

  String? get _daysError {
    final d = _holdingDays;
    if (_days.text.trim().isEmpty) return 'Nhập số ngày nuôi, từ ${_type.minDays} đến ${_type.maxDays} ngày.';
    if (d == null || d < _type.minDays || d > _type.maxDays) {
      return '${_type.label} nuôi từ ${_type.minDays} đến ${_type.maxDays} ngày.';
    }
    return null;
  }

  int get _maxQty => _freeBoxes == null ? 100000 : _freeBoxes!.clamp(0, 100000);

  String? get _qtyError {
    final q = _plannedQty;
    if (q == null || q < 1) return 'Nhập ít nhất 1 con.';
    if (q > _maxQty) return 'Tối đa ${formatCount(_maxQty)} con (số hộp trống).';
    return null;
  }

  DirectoryParty? get _matchedSupplier {
    final phone = normalizeSupplierPhone(_supplierPhone.text);
    if (phone == null) return null;
    return _suppliers.where((p) => p.phone != null && normalizeSupplierPhone(p.phone!) == phone).firstOrNull;
  }

  double? _pct(TextEditingController c) => double.tryParse(c.text.trim().replaceAll(',', '.'));

  bool _pctInvalid(TextEditingController c, double min, double max) {
    final v = _pct(c);
    return v == null || v < min || v > max || v != double.parse(v.toStringAsFixed(2));
  }

  CostMetrics get _metrics =>
      computeCostMetrics(_cost, _crabType, _plannedQty ?? 0, _daysError == null ? _holdingDays : null, _norms);

  // ---------- thao tác ----------

  void _changeCrabType(String next) {
    if (next == _crabType) return;
    setState(() {
      _crabType = next;
      _days.text = '${crabArchetype(next).defaultDays}';
      _cost.bracketId = defaultBracketId(next);
      _offers.clear();
      for (final c in _priceCtrls.values) {
        c.clear();
      }
    });
    _loadSpecs();
  }

  void _changeBracket(String id) {
    setState(() {
      _cost.bracketId = id;
      final bracket = bracketById(id, _crabType);
      final bySpec = {for (final s in _specs) s.specCode: s};
      _offers.removeWhere((code, _) {
        final spec = bySpec[code];
        final blocked = spec != null && assessOutputSize(spec, bracket).blocked;
        if (blocked) _priceCtrls[spec.sizeCode ?? '']?.clear();
        return blocked;
      });
    });
  }

  void _setPrice(OfferRow row, String text) {
    final v = _digits(text);
    setState(() {
      for (final c in row.candidates) {
        _offers.remove(c.specCode);
      }
      if (v != null) _offers[row.spec.specCode] = v;
    });
  }

  void _pickSupplier(DirectoryParty p) {
    setState(() {
      _supplierPartyId = p.partyId;
      _supplierName.text = p.legalName;
      if (p.phone != null) _supplierPhone.text = formatSupplierPhone(p.phone!);
      _touched.removeAll(['supplierName', 'supplierPhone']);
    });
  }

  bool _show(String key) => _attempted || _touched.contains(key);

  Future<void> _saveAndContinue() async {
    final m = _metrics;
    final prices = prepareOffers(_specs, _offers, m.bracket);
    final survivalBad = _pctInvalid(_survival, minSurvivalPct, maxSurvivalPct);
    final remunBad = _pctInvalid(_remuneration, minRemunerationPct, maxRemunerationPct);
    final radiusKm = int.tryParse(_radius.text.trim());
    final invalid = _title.text.trim().isEmpty ||
        _qtyError != null ||
        _daysError != null ||
        validateSupplierName(_supplierName.text) != null ||
        validateSupplierPhone(_supplierPhone.text) != null ||
        m.errors.isNotEmpty ||
        !_specsLoaded ||
        prices.invalid ||
        radiusError(radiusKm) != null ||
        survivalBad ||
        remunBad;
    if (invalid) {
      setState(() {
        _attempted = true;
        if (survivalBad || remunBad) _termsOpen = true;
      });
      showAppToast(context, 'Kiểm tra các mục còn thiếu (chữ đỏ).', error: true);
      return;
    }

    final qty = _plannedQty!;
    final matched = _matchedSupplier;
    final batchBody = <String, dynamic>{
      'title': _title.text.trim(),
      'crabType': _crabType,
      'plannedQuantity': qty,
      'hasHolding': true,
      'holdingDays': _holdingDays,
      'expectedAvgWeightG': null,
      'inputAvgWeightG': m.bracket.midpointG,
      'expectedGrade': null,
      'expectedReceiptDate': null,
      'deliveryRadiusKm': radiusKm,
      'dispatchSiteId': _siteId ?? (_sites.length == 1 ? _sites.first.siteId : null),
      'survivalThresholdPct': _pct(_survival),
      'minPreorderRatioPct': 0,
      'baseRemunerationPct': _pct(_remuneration),
      'remunerationTiers': const [],
      'floorPricePerKg': null,
      'offtakeBuyerPartyId': null,
      'supplierPartyId': matched?.partyId ?? _supplierPartyId,
      'supplierName': normalizeSupplierName(_supplierName.text),
      'supplierPhone': normalizeSupplierPhone(_supplierPhone.text),
      if (_isSingleSupplierV2) ...{
        'inputWeightBracketId': m.bracket.id,
        'supplierAgreementNote': _agreementNote.text.trim().isEmpty ? null : _agreementNote.text.trim(),
      },
      'settlementBasis': 'StandardCost',
      'offers': prices.offers,
    };
    final costBody = <String, dynamic>{
      ...costDraftToRequest(_cost, _crabType, qty, _metrics.feed.kg),
      if (_isSingleSupplierV2) 'inputWeightBracketId': m.bracket.id,
    };

    setState(() => _saving = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final saved = _batch == null
          ? await repo.createBatch(batchBody)
          : await repo.updateBatch(_batch!.batchCode, batchBody);
      _batch = saved;
      var latest = await repo.saveCostPlan(saved.batchCode, costBody);
      _batch = latest;
      final proofBytes = _proofBytes;
      final proofName = _proofName;
      if (proofBytes != null && proofName != null) {
        latest = await repo.uploadSupplierAgreementProof(
          saved.batchCode,
          bytes: proofBytes,
          fileName: proofName,
          note: _agreementNote.text.trim().isEmpty ? null : _agreementNote.text.trim(),
        );
      }
      ref.invalidate(operatorBatchesProvider);
      if (!mounted) return;
      setState(() {
        _batch = latest;
        _proofBytes = null;
        _proofName = null;
        _conflictNote = null;
        _saving = false;
        _confirmed = false;
        _contractOpened = false;
        _preview = null;
        _step = 1;
      });
      showAppToast(context, widget.batchCode == null ? 'Đã tạo Lô nháp.' : 'Đã lưu Lô.');
      await _loadPreview(latest.batchCode);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _pickAgreementProof({bool uploadImmediately = false}) async {
    final file = await ImagePicker().pickImage(
      source: ImageSource.gallery,
      maxWidth: 2000,
      imageQuality: 88,
    );
    if (file == null) return;
    final bytes = await file.readAsBytes();
    if (!mounted) return;
    final batch = _batch;
    if (!uploadImmediately || batch == null) {
      setState(() {
        _proofBytes = bytes;
        _proofName = file.name;
      });
      return;
    }
    setState(() => _uploadingProof = true);
    try {
      final updated = await ref.read(operatorExtendedRepositoryProvider).uploadSupplierAgreementProof(
        batch.batchCode,
        bytes: bytes,
        fileName: file.name,
        priceValidUntil: batch.supplierTerms?.priceValidUntil,
        note: _agreementNote.text.trim().isEmpty
            ? batch.supplierTerms?.agreementNote
            : _agreementNote.text.trim(),
      );
      ref.invalidate(operatorBatchesProvider);
      if (!mounted) return;
      setState(() {
        _batch = updated;
        _uploadingProof = false;
        _confirmed = false;
        _contractOpened = false;
        _conflictNote = null;
      });
      showAppToast(context, 'Đã tải chứng từ thoả thuận nhà cung cấp.');
    } catch (e) {
      if (!mounted) return;
      setState(() => _uploadingProof = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _loadPreview(String code) async {
    setState(() => _loadingPreview = true);
    try {
      final p = await ref.read(operatorExtendedRepositoryProvider).contractPreviewContent(code);
      if (mounted) {
        setState(() {
          _preview = p;
          _loadingPreview = false;
        });
      }
    } catch (_) {
      if (mounted) setState(() => _loadingPreview = false);
    }
  }

  String _supplierAccountSub(AsyncValue<SupplierAccountModel> account) {
    final data = account.value;
    if (data == null) return account.isLoading ? 'Đang kiểm tra…' : 'Chưa tải được';
    if (data.state == null) return 'Chưa khai';
    if (data.state == 'Rejected' && !data.verified) {
      return 'Admin từ chối: ${data.reviewNote ?? 'khai lại tài khoản đúng'}';
    }
    return '${data.line} · ${data.state == 'Verified' ? 'đã xác minh' : 'Admin xác minh khi duyệt lô'}';
  }

  Future<void> _declareSupplierAccount(String supplierName) async {
    final batch = _batch;
    if (batch == null) return;
    final saved = await showSupplierAccountSheet(context, batchCode: batch.batchCode, supplierName: supplierName);
    if (saved != true || !mounted) return;
    ref.invalidate(supplierAccountProvider(batch.batchCode));
    showAppToast(context, 'Đã gửi tài khoản nhà cung cấp cho Admin xác minh.');
  }

  Future<void> _submit() async {
    final batch = _batch;
    if (batch == null) return;
    final ok = await showConfirmSheet(
      context,
      title: 'Gửi Lô cho Admin duyệt',
      message: 'Trong lúc chờ duyệt Lô không sửa được.',
      confirmLabel: 'Gửi duyệt',
    );
    if (ok == null || !mounted) return;
    setState(() => _saving = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      await repo.submitBatch(
        batch.batchCode,
        termsVersion: batch.isSingleSupplierV2 ? batch.supplierTerms?.termsVersion : null,
        supplierTermsConfirmed: batch.isSingleSupplierV2 ? _confirmed : null,
        contractReadVersion: batch.isSingleSupplierV2 ? _preview?.templateVersion : null,
      );
      ref.invalidate(operatorBatchesProvider);
      if (!mounted) return;
      showAppToast(context, 'Đã gửi Lô cho Admin duyệt.');
      context.go(Routes.operatorBatch(batch.batchCode));
    } on DioException catch (e) {
      if (!mounted) return;
      if (e.response?.statusCode == 409) {
        try {
          final refreshed = await ref.read(operatorExtendedRepositoryProvider).batchDetail(batch.batchCode);
          if (!mounted) return;
          setState(() {
            _batch = refreshed;
            _confirmed = false;
            _contractOpened = false;
            _saving = false;
            _conflictNote = 'Điều khoản nhà cung cấp hoặc chi phí đã thay đổi — hệ thống vừa tải lại bản mới nhất để bạn kiểm tra.';
          });
          showAppToast(context, 'Điều khoản đã thay đổi — vui lòng kiểm tra lại và xác nhận gửi duyệt.', error: true);
          await _loadPreview(refreshed.batchCode);
          return;
        } catch (_) {
          // rơi xuống báo lỗi chuẩn nếu không tải lại được
        }
      }
      if (!mounted) return;
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    } catch (e) {
      if (!mounted) return;
      setState(() => _saving = false);
      showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  Future<void> _cancelBatch() async {
    final batch = _batch;
    if (batch == null) return;
    final reason = await showConfirmSheet(
      context,
      title: 'Huỷ Lô',
      message: batch.title,
      confirmLabel: 'Huỷ Lô',
      reasonLabel: 'Lý do huỷ',
      reasonRequired: true,
      danger: true,
    );
    if (reason == null || reason.trim().isEmpty || !mounted) return;
    try {
      await ref.read(operatorExtendedRepositoryProvider).cancelBatch(batch.batchCode, reason.trim());
      ref.invalidate(operatorBatchesProvider);
      if (!mounted) return;
      showAppToast(context, 'Đã huỷ Lô.');
      context.go(Routes.operatorBatches);
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  // ---------- giao diện ----------

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final profile = ref.watch(operatorProfileProvider).value;
    final batch = _batch;
    final blocked = widget.batchCode == null && profile != null && (!profile.isApproved || !profile.isOwner);
    final readOnly = batch != null && (batch.batchMode != 'P' || !batch.canEdit) && _step == 0;
    final metrics = _metrics;

    return Scaffold(
      bottomNavigationBar: _loading || blocked || readOnly || _step != 0 ? null : _setupBar(metrics),
      body: SafeArea(
        child: _loading
            ? const Padding(padding: EdgeInsets.all(20), child: LoadingSkeleton(rows: 4))
            : ListView(
                padding: const EdgeInsets.fromLTRB(16, 12, 16, 32),
                children: [
                  SubPageHeader(
                    title: batch?.title ?? 'Tạo lô nuôi',
                    trailing: batch != null ? StatusPill(kind: 'batch', value: batch.status) : null,
                  ),
                  const SizedBox(height: 12),
                  if (blocked)
                    _Notice(
                      danger: true,
                      text: profile.isOwner
                          ? 'Hồ sơ hộ nuôi chưa được duyệt nên chưa tạo được Lô.'
                          : 'Chỉ chủ hộ nuôi mới được tạo Lô.',
                    )
                  else if (readOnly)
                    _Notice(
                      text: batch.batchMode != 'P' ? 'Lô ${batch.batchMode} do Admin soạn.' : 'Lô này không sửa được nữa.',
                    )
                  else ...[
                    WizardStepsBar(steps: _steps, currentStep: _step),
                    const SizedBox(height: 12),
                    if (_activeRestriction != null) ...[
                      _Notice(
                        danger: true,
                        text:
                            'Trại đang bị tạm khoá tạo lô mới (lô ${_activeRestriction!['batchCode'] ?? '—'}): ${_activeRestriction!['reason'] ?? ''}. Lô đang chạy vẫn vận hành bình thường.',
                      ),
                      const SizedBox(height: 12),
                    ],
                    if (batch?.rejectionReason?.isNotEmpty ?? false) ...[
                      _Notice(danger: true, text: 'Admin yêu cầu sửa: ${batch!.rejectionReason}'),
                      const SizedBox(height: 12),
                    ],
                    if (_step == 0) ..._setup(palette, metrics) else ..._review(palette),
                  ],
                ],
              ),
      ),
    );
  }

  Widget _setupBar(CostMetrics m) {
    final palette = AppPalette.of(context);
    return SafeArea(
      top: false,
      child: Container(
        padding: const EdgeInsets.fromLTRB(16, 10, 16, 10),
        decoration: BoxDecoration(
          color: palette.surface,
          border: Border(top: BorderSide(color: palette.border)),
        ),
        child: Row(
          children: [
            Expanded(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text('Vốn tối thiểu ($minViableRatioPct%)', style: TextStyle(fontSize: 12, color: palette.inkMuted)),
                  Text(m.minViableCapital > 0 ? formatVnd(m.minViableCapital) : '—',
                      style: const TextStyle(fontWeight: FontWeight.w700)),
                  Text('Tối đa: ${m.targetCapital > 0 ? formatVnd(m.targetCapital) : '—'}',
                      style: TextStyle(fontSize: 12, color: palette.inkMuted)),
                ],
              ),
            ),
            const SizedBox(width: 12),
            SizedBox(
              width: 150,
              child: BrandPillButton(
                label: _saving ? 'Đang lưu…' : 'Tiếp tục',
                icon: Icons.arrow_forward_rounded,
                busy: _saving,
                onPressed: _saving ? null : _saveAndContinue,
              ),
            ),
          ],
        ),
      ),
    );
  }

  List<Widget> _setup(AppPalette palette, CostMetrics m) {
    final text = Theme.of(context).textTheme;
    final site = _sites.where((s) => s.siteId == _siteId).firstOrNull ??
        _sites.where((s) => s.isDefault).firstOrNull ??
        _sites.firstOrNull;
    final ownerName = ref.watch(operatorProfileProvider).value?.legalName;
    final matched = _matchedSupplier;
    final supplierNameError = validateSupplierName(_supplierName.text);
    final supplierPhoneError = validateSupplierPhone(_supplierPhone.text);
    final prices = prepareOffers(_specs, _offers, m.bracket);
    final radiusKm = int.tryParse(_radius.text.trim());
    final survivalBad = _pctInvalid(_survival, minSurvivalPct, maxSurvivalPct);
    final remunBad = _pctInvalid(_remuneration, minRemunerationPct, maxRemunerationPct);
    final crabTypes = [...crabArchetypes, if (_crabType == 'OilRoeCrab') crabArchetype('OilRoeCrab')];
    final muted = TextStyle(fontSize: 12.5, color: palette.inkMuted);
    final tolerance = m.seedToleranceError == null ? _cost.seedTolerancePct : null;

    return [
      // 1. Kế hoạch nuôi
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Kế hoạch nuôi', style: text.titleMedium),
            const SizedBox(height: 10),
            Row(
              children: [
                Icon(Icons.place_outlined, color: palette.accent),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(site?.name ?? 'Trại chính', style: const TextStyle(fontWeight: FontWeight.w700)),
                      if (ownerName != null) Text(ownerName, style: muted),
                    ],
                  ),
                ),
                TextButton(
                  onPressed: () => context.push(Routes.operatorBoxes),
                  child: Text(_freeBoxes == null
                      ? 'Xem hộp nuôi'
                      : _freeBoxes == 0
                      ? 'Thêm hộp nuôi'
                      : '${formatCount(_freeBoxes!)} hộp trống'),
                ),
              ],
            ),
            if (_sites.length >= 2) ...[
              const SizedBox(height: 8),
              DropdownButtonFormField<int?>(
                initialValue: _siteId,
                decoration: const InputDecoration(labelText: 'Trại nuôi'),
                items: [
                  const DropdownMenuItem<int?>(value: null, child: Text('Trại chính mặc định')),
                  for (final s in _sites)
                    DropdownMenuItem<int?>(
                      value: s.siteId,
                      enabled: s.latitude != null,
                      child: Text(s.latitude == null ? '${s.name} (chưa có toạ độ)' : s.name),
                    ),
                ],
                onChanged: (v) => setState(() => _siteId = v),
              ),
            ],
            const SizedBox(height: 12),
            const _Label('Loại cua'),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final a in crabTypes)
                  ChoiceChip(
                    label: Text(a.label),
                    selected: _crabType == a.value,
                    onSelected: (_) => _changeCrabType(a.value),
                  ),
              ],
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _title,
              maxLength: 200,
              decoration: InputDecoration(
                labelText: 'Tên lô',
                counterText: '',
                errorText: _attempted && _title.text.trim().isEmpty ? 'Nhập tên Lô.' : null,
              ),
              onChanged: (_) => setState(() {}),
            ),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: TextField(
                    controller: _qty,
                    keyboardType: TextInputType.number,
                    inputFormatters: [FilteringTextInputFormatter.digitsOnly],
                    decoration: InputDecoration(
                      labelText: 'Số cua nuôi',
                      suffixText: 'con',
                      errorText: _show('qty') || (_plannedQty ?? 0) > _maxQty ? _qtyError : null,
                      errorMaxLines: 3,
                    ),
                    onChanged: (_) => setState(() => _touched.add('qty')),
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: TextField(
                    controller: _days,
                    keyboardType: TextInputType.number,
                    inputFormatters: [FilteringTextInputFormatter.digitsOnly],
                    decoration: InputDecoration(
                      labelText: 'Số ngày nuôi',
                      suffixText: 'ngày',
                      helperText: '${_type.minDays}–${_type.maxDays} ngày',
                      errorText: _show('days') ? _daysError : null,
                      errorMaxLines: 3,
                    ),
                    onChanged: (_) => setState(() => _touched.add('days')),
                  ),
                ),
              ],
            ),
            const SizedBox(height: 16),
            const _Label('Nhà cung cấp cua đầu vào'),
            Text('Tên vựa hoặc cơ sở bán cua và số điện thoại, để truy xuất nguồn gốc.', style: muted),
            if (_suppliers.isNotEmpty) ...[
              const SizedBox(height: 8),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final p in _suppliers.take(6))
                    ChoiceChip(
                      label: Text(p.legalName),
                      selected: (matched?.partyId ?? _supplierPartyId) == p.partyId,
                      onSelected: (_) => _pickSupplier(p),
                    ),
                ],
              ),
            ],
            const SizedBox(height: 8),
            TextField(
              controller: _supplierName,
              maxLength: 200,
              decoration: InputDecoration(
                labelText: 'Tên nơi cung cấp cua',
                counterText: '',
                hintText: 'VD: Vựa cua Rạch Gốc',
                errorText: _show('supplierName') ? supplierNameError : null,
              ),
              onChanged: (_) => setState(() {
                _touched.add('supplierName');
                if (matched?.legalName != normalizeSupplierName(_supplierName.text)) _supplierPartyId = null;
              }),
            ),
            TextField(
              controller: _supplierPhone,
              keyboardType: TextInputType.phone,
              maxLength: 15,
              decoration: InputDecoration(
                labelText: 'Số điện thoại nhà cung cấp',
                counterText: '',
                hintText: 'VD: 0912 345 678',
                errorText: _show('supplierPhone') ? supplierPhoneError : null,
                errorMaxLines: 3,
              ),
              onChanged: (_) => setState(() {
                _touched.add('supplierPhone');
                _supplierPartyId = _matchedSupplier?.partyId;
              }),
              onEditingComplete: () => setState(() => _supplierPhone.text = formatSupplierPhone(_supplierPhone.text)),
            ),
            if (matched != null)
              Text(
                matched.verificationStatus == 'Verified'
                    ? 'Khớp nhà cung cấp đã xác minh: ${matched.legalName}.'
                    : 'Khớp nhà cung cấp: ${matched.legalName} (chờ Admin xác minh).',
                style: TextStyle(
                  fontSize: 12.5,
                  color: matched.verificationStatus == 'Verified' ? palette.success : palette.warning,
                ),
              )
            else if (supplierNameError == null && supplierPhoneError == null)
              Text('Nhà cung cấp mới sẽ được Admin xác minh cùng Lô.', style: muted),
            if (_isSingleSupplierV2) ...[
              const SizedBox(height: 10),
              OutlinedButton.icon(
                onPressed: () => _pickAgreementProof(),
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
                decoration: const InputDecoration(
                  labelText: 'Ghi chú thoả thuận với vựa (tuỳ chọn)',
                  counterText: '',
                ),
              ),
              const SizedBox(height: 4),
              Text(
                'Giao bù trong $_replacementHours giờ · Vượt ngân sách đầu vào do hộ nuôi tự bù.',
                style: muted,
              ),
            ],
          ],
        ),
      ),
      const SizedBox(height: 12),

      // 2. Chi phí cả vụ
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Chi phí cả vụ', style: text.titleMedium),
            const SizedBox(height: 10),
            const _Label('Cỡ cua đầu vào (g/con)'),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final b in inputBracketsFor(_crabType))
                  ChoiceChip(
                    label: Text(b.label.replaceAll('g', '')),
                    selected: m.bracket.id == b.id,
                    onSelected: (_) => _changeBracket(b.id),
                  ),
              ],
            ),
            const SizedBox(height: 12),
            TextField(
              controller: _seedPrice,
              keyboardType: TextInputType.number,
              inputFormatters: [_GroupedDigits()],
              decoration: InputDecoration(
                labelText: 'Giá mua cua đầu vào',
                suffixText: 'đ/kg',
                errorText: _show('seed') ? m.seedError : null,
                errorMaxLines: 2,
              ),
              onChanged: (v) => setState(() {
                _touched.add('seed');
                _cost.seedPricePerKg = _digits(v);
              }),
            ),
            const SizedBox(height: 12),
            TextField(
              key: const Key('seed-tolerance'),
              controller: _seedTolerance,
              keyboardType: const TextInputType.numberWithOptions(decimal: true),
              decoration: InputDecoration(
                labelText: 'Sai số khối lượng cua (±%)',
                suffixText: '%',
                helperText: 'Ghi vào hợp đồng để nhà đầu tư xem trước khi ký',
                helperMaxLines: 2,
                errorText: _show('tolerance') ? m.seedToleranceError : null,
                errorMaxLines: 2,
              ),
              onChanged: (_) => setState(() {
                _touched.add('tolerance');
                _cost.seedTolerancePct = _pct(_seedTolerance);
              }),
            ),
            const SizedBox(height: 6),
            _ComputedRow(
              label: 'Tiền mua cua${m.totalSeedKg > 0 ? ' · ước tính ${formatCount(m.totalSeedKg)} kg${tolerance == null ? '' : ' (±${formatPct(tolerance)}%)'}' : ''}',
              value: m.seedAmount > 0 && m.seedError == null ? formatVnd(m.seedAmount) : '—',
            ),
            if (tolerance != null && m.seedAmount > 0 && m.seedError == null) ...[
              const SizedBox(height: 4),
              Text(
                'Cân thật có thể từ ${formatPct(m.totalSeedKg * (100 - tolerance) / 100)} '
                'đến ${formatPct(m.totalSeedKg * (100 + tolerance) / 100)} kg.',
                style: muted,
              ),
            ],
            const SizedBox(height: 12),
            TextField(
              key: const Key('feed-price'),
              controller: _feedPrice,
              keyboardType: TextInputType.number,
              inputFormatters: [_GroupedDigits()],
              decoration: InputDecoration(
                labelText: 'Giá dự kiến 1 kg thức ăn tươi',
                hintText: 'Cá tạp, ốc…',
                suffixText: 'đ/kg',
                suffixIcon: IconButton(
                  tooltip: 'Cách tính tiền thức ăn',
                  icon: const Icon(Icons.help_outline_rounded),
                  onPressed: () => showModalBottomSheet<void>(
                    context: context,
                    isScrollControlled: true,
                    showDragHandle: true,
                    builder: (_) => FeedSourceSheet(pctPerDay: m.feed.pctPerDay),
                  ),
                ),
                errorText: _show('feed') ? m.feed.error : null,
                errorMaxLines: 3,
              ),
              onChanged: (v) => setState(() {
                _touched.add('feed');
                _cost.feedPricePerKg = _digits(v);
              }),
            ),
            const SizedBox(height: 6),
            _ComputedRow(
              label: 'Tiền thức ăn${m.feed.kg > 0 ? ' · ước tính ${formatCount(m.feed.kg)} kg (±${formatCount(_norms?.deviationYellowPct ?? 0)}%)' : ''}',
              value: m.feed.amount > 0 && m.feed.error == null ? formatVnd(m.feed.amount) : '—',
            ),
            if (m.feed.kg > 0) ...[
              const SizedBox(height: 4),
              Text(
                '${formatCount(m.feed.pctPerDay)}% khối lượng cua mỗi ngày trong ${_feedDaysText(m)}'
                '${m.feed.perCrabPerDay > 0 && m.feed.error == null ? '. Khoảng ${formatCount(m.feed.perCrabPerDay)} đ/con/ngày' : ''}',
                style: muted,
              ),
            ],
            const SizedBox(height: 12),
            ..._expense(
              key: 'utilities',
              name: 'Điện, nước RAS cả vụ',
              reasonLabel: 'Giải trình chi phí điện, nước cao hơn tham chiếu',
              amount: _utilities,
              basis: _utilitiesBasis,
              check: m.utilities,
              onAmount: (v) => _cost.utilitiesAmount = v,
              onBasis: (v) => _cost.utilitiesBasis = v,
            ),
            if (m.feed.days > 0) ...[
              const SizedBox(height: 4),
              Text('Tính cho ${_fundedDaysText(m)}', style: muted),
            ],
            if (m.operatorOwnCost case final own?) ...[
              const SizedBox(height: 10),
              _Notice(
                text: 'Vốn góp trả tiền thức ăn, điện, nước đến hết ngày bán thứ ${own.fromDay - 1}. '
                    'Sau đó còn cua chưa bán thì bạn tự trả tiền nuôi, khoảng ${formatVnd(own.total)} cho ${own.days} ngày. '
                    'Bán giảm giá thêm $discountRoundDays ngày thì tổng khoảng ${formatVnd(own.withDiscountRound)}.',
              ),
            ],
            const SizedBox(height: 14),
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Expanded(
                  child: _CapitalTile(
                    title: 'Vốn tối thiểu mở lô ($minViableRatioPct%)',
                    value: m.minViableCapital > 0 ? formatVnd(m.minViableCapital) : '—',
                    sub: m.minViableCapital > 0
                        ? 'Từ ${formatCount(m.minViableCrabs)} con'
                        : 'Tự tính khi nhập đủ số cua và chi phí',
                  ),
                ),
                const SizedBox(width: 10),
                Expanded(
                  child: _CapitalTile(
                    title: 'Vốn tối đa (100%)',
                    value: m.targetCapital > 0 ? formatVnd(m.targetCapital) : '—',
                    sub: m.targetCapital > 0
                        ? '${formatCount(_plannedQty ?? 0)} con · ${formatVnd(m.costPerCrab)}/con'
                        : 'Tự tính từ tổng chi phí',
                    strong: true,
                  ),
                ),
              ],
            ),
          ],
        ),
      ),
      const SizedBox(height: 12),

      // 3. Giá bán sỉ và giao hàng
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Giá bán sỉ và giao hàng', style: text.titleMedium),
            const SizedBox(height: 4),
            Text('Nhập giá cho ít nhất một cỡ hợp với cua đầu vào ${m.bracket.label}. Để trống cỡ không bán.', style: muted),
            const SizedBox(height: 8),
            if (!_specsLoaded)
              const LoadingSkeleton(rows: 2)
            else if (prices.rows.isEmpty)
              const Text('Chưa có cỡ cua để bán.')
            else
              for (final row in prices.rows) _offerRow(palette, row, m),
            if (_attempted && prices.error != null && !prices.outdated)
              Padding(
                padding: const EdgeInsets.only(top: 4),
                child: Text(prices.error!, style: TextStyle(color: palette.danger, fontSize: 12.5)),
              ),
            if (prices.outdated)
              _Notice(
                text: prices.error!,
                action: (
                  'Xoá giá đã ngừng bán',
                  () => setState(() => _offers.removeWhere((code, _) => !prices.codes.contains(code))),
                ),
              ),
            const SizedBox(height: 12),
            TextField(
              controller: _radius,
              keyboardType: TextInputType.number,
              inputFormatters: [FilteringTextInputFormatter.digitsOnly],
              decoration: InputDecoration(
                labelText: 'Bán kính giao hàng',
                suffixText: 'km',
                helperText: 'Giá bán đã gồm phí giao trong phạm vi này.',
                helperMaxLines: 2,
                errorText: _show('radius') ? radiusError(radiusKm) : null,
              ),
              onChanged: (_) => setState(() => _touched.add('radius')),
            ),
          ],
        ),
      ),
      const SizedBox(height: 12),

      // 4. Chia tiền lời
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Chia tiền lời', style: text.titleMedium),
            const SizedBox(height: 4),
            Text(
              'Tiền lời là tiền thực thu sau khi trừ phí nền tảng và chi phí chuẩn. Hòa vốn hoặc lỗ thì người nuôi không nhận phần chia.',
              style: muted,
            ),
            const SizedBox(height: 10),
            if (!survivalBad && !remunBad) _ShareTable(tiers: shareTiers(_pct(_survival)!, _pct(_remuneration)!)),
            const SizedBox(height: 8),
            Text('Tỷ lệ sống tính trên số cua được cấp vốn. Ví dụ nhận 100 con, chết 15 con thì tỷ lệ sống là 85%.', style: muted),
            Align(
              alignment: Alignment.centerLeft,
              child: TextButton.icon(
                onPressed: () => setState(() => _termsOpen = !_termsOpen),
                icon: Icon(_termsOpen ? Icons.expand_less_rounded : Icons.expand_more_rounded),
                label: Text(_termsOpen ? 'Thu gọn' : 'Điều chỉnh tỷ lệ'),
              ),
            ),
            if (_termsOpen)
              Row(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Expanded(
                    child: TextField(
                      controller: _survival,
                      keyboardType: const TextInputType.numberWithOptions(decimal: true),
                      decoration: InputDecoration(
                        labelText: 'Tỷ lệ sống để nhận đủ công',
                        suffixText: '%',
                        errorText: survivalBad ? 'Từ 75% đến 95%.' : null,
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: TextField(
                      controller: _remuneration,
                      keyboardType: const TextInputType.numberWithOptions(decimal: true),
                      decoration: InputDecoration(
                        labelText: 'Phần lời tối đa người nuôi',
                        suffixText: '%',
                        errorText: remunBad ? 'Từ 10% đến 30%.' : null,
                      ),
                      onChanged: (_) => setState(() {}),
                    ),
                  ),
                ],
              ),
          ],
        ),
      ),
    ];
  }

  String _fundedDaysText(CostMetrics m) {
    final sale = _norms?.investorSaleDays ?? 0;
    return '${m.feed.days} ngày${sale > 0 ? ' (${m.feed.days - sale} ngày nuôi và $sale ngày bán đầu)' : ''}';
  }

  /// Các ngày bán đầu cua chỉ ăn duy trì nên số kg tính bằng nửa ngày nuôi.
  String _feedDaysText(CostMetrics m) {
    final sale = _norms?.investorSaleDays ?? 0;
    return '${m.feed.days - sale} ngày nuôi${sale > 0 ? ', $sale ngày bán đầu ăn một nửa' : ''}';
  }

  List<Widget> _expense({
    required String key,
    required String name,
    required String reasonLabel,
    required TextEditingController amount,
    required TextEditingController basis,
    required ExpenseCheck check,
    required void Function(int?) onAmount,
    required void Function(String) onBasis,
  }) {
    final palette = AppPalette.of(context);
    final show = _show(key);
    return [
      TextField(
        controller: amount,
        keyboardType: TextInputType.number,
        inputFormatters: [_GroupedDigits()],
        decoration: InputDecoration(
          labelText: name,
          suffixText: 'đ',
          hintText: 'Tối thiểu 1.000',
          errorText: show ? check.error : null,
        ),
        onChanged: (v) => setState(() {
          _touched.add(key);
          onAmount(_digits(v));
        }),
      ),
      if (show && check.note != null && !check.requiresBasis)
        Padding(
          padding: const EdgeInsets.only(top: 6),
          child: Text(check.note!, style: TextStyle(fontSize: 12.5, color: palette.warning, fontWeight: FontWeight.w600)),
        ),
      if ((show && check.requiresBasis) || basis.text.isNotEmpty) ...[
        if (check.note != null)
          Padding(
            padding: const EdgeInsets.only(top: 6),
            child: Text(check.note!, style: TextStyle(fontSize: 12.5, color: palette.warning, fontWeight: FontWeight.w600)),
          ),
        const SizedBox(height: 6),
        TextField(
          controller: basis,
          maxLength: 300,
          maxLines: 2,
          decoration: InputDecoration(
            labelText: reasonLabel,
            hintText: 'Ghi lý do hoặc báo giá',
            errorText: _attempted ? check.basisError : null,
          ),
          onChanged: (v) => setState(() => onBasis(v)),
        ),
      ],
    ];
  }

  Widget _offerRow(AppPalette palette, OfferRow row, CostMetrics m) {
    final ctrl = _priceCtrls.putIfAbsent(
      row.size,
      () => TextEditingController(text: row.price == null ? '' : formatCount(row.price!)),
    );
    final blocked = row.compatibility.blocked;
    final disabled = blocked && row.price == null;
    final show = _attempted || _touched.contains('price-${row.size}') || (blocked && row.price != null);
    final issue = show ? row.error : null;
    final weight = row.spec.conversionWeightG;
    final below = show && issue == null && !blocked && row.price != null && weight != null && m.costPerCrab > 0 &&
        row.price! * weight < m.costPerCrab * 1000;
    final sizeWarn = issue == null && !blocked && row.price != null &&
            (row.compatibility.status == OutputSizeStatus.warnBorderlineLow ||
                row.compatibility.status == OutputSizeStatus.warnHighJump)
        ? row.compatibility.message
        : null;
    final notes = [
      if (below)
        'Thấp hơn chi phí nuôi. Cần ít nhất ${formatVnd((m.costPerCrab * 1000 / weight).ceil())}/kg để hòa vốn, chưa tính phí nền tảng.',
      ?sizeWarn,
    ];
    return Padding(
      padding: const EdgeInsets.only(bottom: 10),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              SizedBox(
                width: 108,
                child: Padding(
                  padding: const EdgeInsets.only(top: 6),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(row.size, style: const TextStyle(fontWeight: FontWeight.w800, fontSize: 16)),
                      Text(weightRangeLabel(row.spec), style: TextStyle(fontSize: 12, color: palette.inkMuted)),
                    ],
                  ),
                ),
              ),
              Expanded(
                child: TextField(
                  controller: ctrl,
                  enabled: !disabled,
                  keyboardType: TextInputType.number,
                  inputFormatters: [_GroupedDigits()],
                  decoration: InputDecoration(
                    isDense: true,
                    hintText: disabled ? 'Không áp dụng' : 'Nhập giá',
                    suffixText: 'đ/kg',
                    errorText: issue,
                    errorMaxLines: 3,
                  ),
                  onChanged: (v) {
                    _touched.add('price-${row.size}');
                    _setPrice(row, v);
                  },
                ),
              ),
            ],
          ),
          if (disabled)
            Padding(
              padding: const EdgeInsets.only(top: 4, left: 108),
              child: Text('Nhỏ hơn cỡ cua đầu vào (${m.bracket.label}).',
                  style: TextStyle(fontSize: 12, color: palette.inkMuted)),
            )
          else if (issue != null && blocked)
            Padding(
              padding: const EdgeInsets.only(left: 100),
              child: TextButton(
                onPressed: () => setState(() {
                  ctrl.clear();
                  for (final c in row.candidates) {
                    _offers.remove(c.specCode);
                  }
                }),
                child: Text('Xoá giá cỡ ${row.size}'),
              ),
            )
          else if (notes.isNotEmpty)
            Padding(
              padding: const EdgeInsets.only(top: 4, left: 108),
              child: Text(notes.join(' '),
                  style: TextStyle(fontSize: 12, color: palette.warning, fontWeight: FontWeight.w600)),
            ),
        ],
      ),
    );
  }

  List<Widget> _review(AppPalette palette) {
    final batch = _batch!;
    final text = Theme.of(context).textTheme;
    final payout = ref.watch(payoutProfileProvider('Operator'));
    final account = payout.value?.account;
    final payoutReady = account != null && account.status == 'Active' && account.nameMatchStatus == 'Matched';
    final plan = batch.costPlan;
    final planReady = plan != null && plan.status == 'Draft' && plan.items.isNotEmpty;
    final capitalOk = planReady && batch.minViableCapital <= batch.targetCapital;
    final supplier = batch.plannedSupplier;
    final isV2 = batch.isSingleSupplierV2;
    final st = batch.supplierTerms;
    final supplierReady = !isV2 ||
        (st != null &&
            st.supplierPartyId != null &&
            st.supplierVerificationStatus == 'Verified' &&
            st.supplierRoleActive);
    final agreementReady = !isV2 || st?.agreementDocId != null;
    final supplierLabel = supplier?.legalName ?? st?.supplierName;
    final validUntil = st?.priceValidUntil;
    final supplierStatusSub = st == null || st.supplierPartyId == null
        ? 'Chưa chọn nhà cung cấp ở bước 1'
        : st.supplierVerificationStatus != 'Verified'
        ? '${st.supplierName ?? 'Nhà cung cấp'} · chờ Admin xác minh'
        : !st.supplierRoleActive
        ? '${st.supplierName ?? 'Nhà cung cấp'} · vai trò cung cấp chưa kích hoạt'
        : '${st.supplierName ?? 'Nhà cung cấp'} · đã xác minh';
    final supplierAccount = batch.paysSupplierDirectly ? ref.watch(supplierAccountProvider(batch.batchCode)) : null;
    final declared = supplierAccount?.value;
    final checks = <(bool?, String, String)>[
      (
        payout.isLoading ? null : payoutReady,
        'Tài khoản nhận tiền (Bên A)',
        payout.isLoading
            ? 'Đang kiểm tra…'
            : payoutReady
            ? '${account.bankCode} · ****${account.accountNo.length > 4 ? account.accountNo.substring(account.accountNo.length - 4) : account.accountNo}'
            : 'Chưa khai hoặc chưa khớp tên hộ nuôi',
      ),
      (
        true,
        'Kế hoạch nuôi RAS',
        '${formatCount(batch.plannedQuantity)} con · nuôi ${batch.holdingDays ?? 0} ngày'
            '${supplierLabel != null ? ' · $supplierLabel' : ''}',
      ),
      if (isV2) ...[
        (supplierReady, 'Nhà cung cấp cua đầu vào', supplierStatusSub),
        (
          agreementReady,
          'Chứng từ thoả thuận vựa',
          agreementReady
              ? 'Đã đính kèm${validUntil != null ? ' · hiệu lực tới $validUntil' : ''}'
              : 'Cần tải ảnh thoả thuận giá & giao bù',
        ),
        if (supplierAccount != null)
          (
            supplierAccount.isLoading ? null : declared?.ready ?? false,
            'Tài khoản nhà cung cấp',
            _supplierAccountSub(supplierAccount),
          ),
      ],
      (
        batch.offers.isNotEmpty,
        'Giá bán sỉ',
        batch.offers.isNotEmpty
            ? '${batch.offers.length} cỡ${batch.floorPricePerKg != null ? ' · giá sàn ${formatVnd(batch.floorPricePerKg!)}/kg' : ''}'
            : 'Chưa đủ',
      ),
      (planReady, 'Chi phí cả vụ', planReady ? '${plan.items.length} khoản · ${formatVnd(plan.total)}' : 'Cần lưu lại ở bước 1'),
      (
        planReady ? capitalOk : null,
        'Điều kiện mở lô',
        capitalOk
            ? 'Tối thiểu ${formatVnd(batch.minViableCapital)} · Tối đa ${formatVnd(batch.targetCapital)}'
            : 'Kiểm tra lại chi phí',
      ),
    ];
    final ready = checks.every((c) => c.$1 == true);

    return [
      if (_conflictNote != null) ...[
        _Notice(text: _conflictNote!),
        const SizedBox(height: 12),
      ],
      if (payout.hasValue && !payoutReady) ...[
        _Notice(
          danger: true,
          text: 'Cần khai và xác minh tài khoản ngân hàng khớp tên hộ nuôi trước khi gửi duyệt.',
          action: ('Khai tài khoản nhận tiền', () => context.push(Routes.payoutAccount)),
        ),
        const SizedBox(height: 12),
      ],
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Kiểm tra trước khi gửi', style: text.titleMedium),
            const SizedBox(height: 8),
            for (final c in checks) _CheckRow(ok: c.$1, title: c.$2, sub: c.$3),
            if (isV2 && !agreementReady) ...[
              const SizedBox(height: 10),
              OutlinedButton.icon(
                onPressed: _uploadingProof ? null : () => _pickAgreementProof(uploadImmediately: true),
                icon: const Icon(Icons.upload_file_rounded, size: 18),
                label: Text(_uploadingProof ? 'Đang tải chứng từ…' : 'Tải ảnh chứng từ thoả thuận vựa'),
              ),
            ],
            if (declared != null) ...[
              const SizedBox(height: 10),
              OutlinedButton.icon(
                onPressed: () => _declareSupplierAccount(declared.supplierName),
                icon: const Icon(Icons.account_balance_outlined, size: 18),
                label: Text(declared.state == null ? 'Khai tài khoản nhà cung cấp' : 'Đổi tài khoản nhà cung cấp'),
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
            Row(
              children: [
                Expanded(child: Text('Xem trước hợp đồng', style: text.titleMedium)),
                if (_preview != null) InfoChip(label: _preview!.templateVersion),
              ],
            ),
            const SizedBox(height: 8),
            if (_loadingPreview)
              const LoadingSkeleton(rows: 2)
            else if (_preview == null)
              OutlinedButton(
                onPressed: () => _loadPreview(batch.batchCode),
                child: const Text('Tải bản xem trước hợp đồng'),
              )
            else ...[
              KeyValueList(
                rows: [
                  ('Bên A (hộ nuôi)', _preview!.operatorName),
                  ('Bên B (nhà đầu tư)', _preview!.investorPlaceholder),
                  for (final e in _contractSummaryLabels.entries)
                    if (_preview!.values[e.key]?.trim().isNotEmpty ?? false)
                      (e.value.$1, _withUnit(_preview!.values[e.key]!, e.value.$2)),
                ],
              ),
              if (_preview!.templateMarkdown.trim().isNotEmpty)
                Theme(
                  data: Theme.of(context).copyWith(dividerColor: Colors.transparent),
                  child: ExpansionTile(
                    key: ValueKey('contract-${st?.termsVersion}-${plan?.versionNo}'),
                    onExpansionChanged: (open) {
                      if (open && !_contractOpened) setState(() => _contractOpened = true);
                    },
                    tilePadding: EdgeInsets.zero,
                    childrenPadding: const EdgeInsets.only(bottom: 8),
                    title: const Text('Xem toàn văn hợp đồng', style: TextStyle(fontSize: 14, fontWeight: FontWeight.w600)),
                    children: [
                      SelectableText(
                        contractPlainText(_preview!.templateMarkdown, _preview!.values),
                        style: const TextStyle(fontSize: 13, height: 1.45),
                      ),
                    ],
                  ),
                ),
              if (_preview!.legalNotice.isNotEmpty) ...[
                const SizedBox(height: 8),
                Text(_preview!.legalNotice, style: TextStyle(fontSize: 12.5, color: palette.warning)),
              ],
            ],
          ],
        ),
      ),
      const SizedBox(height: 12),
      AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Xác nhận trước khi gửi', style: text.titleMedium),
            const SizedBox(height: 6),
            Text(
              isV2
                  ? 'Đã đối chiếu nhà cung cấp, chứng từ thoả thuận, giao bù ${st?.replacementWindowHours ?? _replacementHours} giờ. Các điều khoản sẽ khoá sau khi Admin duyệt Lô.'
                  : 'Các điều khoản sẽ khoá sau khi Admin duyệt Lô.',
              style: TextStyle(fontSize: 12.5, color: palette.inkMuted),
            ),
            CheckboxListTile(
              contentPadding: EdgeInsets.zero,
              value: _confirmed,
              onChanged: ready && _contractOpened ? (v) => setState(() => _confirmed = v ?? false) : null,
              title: const Text('Tôi đã đọc hợp đồng, thông tin lô là đúng và đồng ý gửi duyệt',
                  style: TextStyle(fontSize: 13.5)),
              subtitle: _contractOpened
                  ? null
                  : const Text('Mở “Xem toàn văn hợp đồng” ở trên và đọc hết rồi mới xác nhận được.',
                      style: TextStyle(fontSize: 12.5)),
            ),
            if (batch.canSubmit)
              BrandPillButton(
                label: _saving ? 'Đang gửi…' : 'Gửi Admin duyệt',
                icon: Icons.send_rounded,
                busy: _saving,
                onPressed: !ready || !_confirmed || _saving ? null : _submit,
              ),
            const SizedBox(height: 8),
            OutlinedButton.icon(
              onPressed: () => setState(() => _step = 0),
              icon: const Icon(Icons.arrow_back_rounded),
              label: const Text('Quay lại chỉnh sửa'),
            ),
            if (batch.canCancel)
              TextButton.icon(
                style: TextButton.styleFrom(foregroundColor: palette.danger),
                onPressed: _saving ? null : _cancelBatch,
                icon: const Icon(Icons.cancel_outlined),
                label: const Text('Huỷ Lô'),
              ),
          ],
        ),
      ),
    ];
  }
}

/// Vài điều khoản chính hiện ngay ở bước 2; toàn văn nằm trong "Xem toàn văn hợp đồng".
const _contractSummaryLabels = {
  'batch.title': ('Tên Lô', ''),
  'batch.planned_quantity': ('Sản lượng kế hoạch', ' con'),
  'batch.cycle_days': ('Số ngày nuôi', ' ngày'),
  'batch.standard_cost_per_crab': ('Chi phí chuẩn mỗi con', ' đ'),
  'batch.min_viable_capital': ('Vốn tối thiểu', ' đ'),
  'batch.target_capital': ('Vốn mục tiêu', ' đ'),
  'batch.delivery_radius_km': ('Bán kính giao hàng', ' km'),
};

/// Giá trị chỉ là số thì thêm đơn vị (40 con, 112.500 đ); chữ thì giữ nguyên.
String _withUnit(String value, String unit) =>
    unit.isNotEmpty && _plainNumber.hasMatch(value.trim()) ? '${value.trim()}$unit' : value;

final _plainNumber = RegExp(r'^[\d.,]+$');

final _placeholder = RegExp(r'\{\{\s*([a-z_]+\.[a-z_]+)\s*\}\}');
final _annexLine = RegExp(r'^\s*\{\{\s*(annex\.[a-z_]+)\s*\}\}\s*$');
final _tableRule = RegExp(r'^\|?\s*:?-{3,}');
// Ký hiệu dòng của mẫu hợp đồng (giống contractMarkdown.ts trên web): tiêu đề, căn giữa, căn phải, ghi chú, công thức.
final _lineMarker = RegExp(r'^(#{1,6}|\^\^|\^>|\^|>>|>)\s+');

/// Toàn văn hợp đồng dạng chữ: điền giá trị vào chỗ trống, bỏ ký hiệu định dạng, bảng thành từng dòng.
String contractPlainText(String markdown, Map<String, String> values) {
  final lines = <String>[];
  for (final raw in markdown.split('\n')) {
    final annex = _annexLine.firstMatch(raw);
    if (annex == null) {
      lines.add(raw);
    } else {
      final v = values[annex.group(1)]?.trim() ?? '';
      if (v.isNotEmpty) lines.addAll(v.split('\n'));
    }
  }
  final out = <String>[];
  for (final raw in lines) {
    final indent = raw.length - raw.trimLeft().length;
    var text = raw.trim();
    if (_tableRule.hasMatch(text)) continue;
    text = text.replaceAllMapped(_placeholder, (m) {
      final v = values[m.group(1)]?.trim();
      return v == null || v.isEmpty ? '……' : v;
    });
    text = text.replaceFirst(_lineMarker, '').replaceAll('**', '');
    if (text.startsWith('|')) {
      text = text.split('|').map((c) => c.trim()).where((c) => c.isNotEmpty).join(' · ');
    }
    if (text.isEmpty) {
      if (out.isNotEmpty && out.last.isNotEmpty) out.add('');
      continue;
    }
    out.add('${' ' * indent}$text');
  }
  return out.join('\n').trim();
}

int? _digits(String text) {
  final d = text.replaceAll(RegExp(r'\D'), '');
  return d.isEmpty ? null : int.tryParse(d);
}

/// Ô tiền: chỉ nhận số, tự chèn dấu chấm ngăn nghìn (120.000).
class _GroupedDigits extends TextInputFormatter {
  @override
  TextEditingValue formatEditUpdate(TextEditingValue oldValue, TextEditingValue newValue) {
    final digits = newValue.text.replaceAll(RegExp(r'\D'), '');
    if (digits.isEmpty) return TextEditingValue.empty;
    final trimmed = digits.length > 13 ? digits.substring(0, 13) : digits;
    final text = formatCount(int.parse(trimmed));
    return TextEditingValue(text: text, selection: TextSelection.collapsed(offset: text.length));
  }
}

class _Label extends StatelessWidget {
  const _Label(this.text);
  final String text;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 6),
    child: Text(text, style: const TextStyle(fontWeight: FontWeight.w700, fontSize: 13.5)),
  );
}

/// Nguồn của mức thức ăn mỗi ngày; liên kết mở đúng trang tài liệu.
const _feedSources = [
  (
    name: 'FAO, sổ tay nuôi cua (Technical Paper 567), mục 9.3.3, trang 61',
    range: '7–10% khối lượng cua mỗi ngày',
    url: 'https://www.fao.org/docrep/015/ba0110e/ba0110e.pdf#page=81',
    find: 'percent of their total body weight',
  ),
  (
    name: 'Giáo trình Nguyên lý và kỹ thuật nuôi cua biển, PGS.TS. Trần Ngọc Hải, Đại học Cần Thơ, mục 4.2.3, trang 101',
    range: '5–10% khối lượng thân mỗi ngày',
    url:
        'https://sdmd2045.ctu.edu.vn/images/maic/books/8%20-%20Nguy%C3%AAn%20l%C3%BD%20v%C3%A0%20k%E1%BB%B9%20thu%E1%BA%ADt%20nu%C3%B4i%20cua%20bi%E1%BB%83n.pdf#page=115',
    find: 'từ 5-10% khối lượng thân',
  ),
];

class FeedSourceSheet extends ConsumerWidget {
  const FeedSourceSheet({super.key, required this.pctPerDay});
  final double pctPerDay;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final text = Theme.of(context).textTheme;
    return SafeArea(
      child: SingleChildScrollView(
        padding: const EdgeInsets.fromLTRB(20, 0, 20, 20),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('Cách tính tiền thức ăn', style: text.titleMedium),
            const SizedBox(height: 8),
            Text(
              'Máy tính số kg thức ăn tươi${pctPerDay > 0 ? ' bằng ${formatCount(pctPerDay)}% khối lượng cua mỗi ngày' : ''}. '
              'Mức này do Quản trị đặt, dựa vào:',
            ),
            for (final s in _feedSources) ...[
              const SizedBox(height: 12),
              InkWell(
                onTap: () => ref.read(webLauncherProvider)(Uri.parse(s.url)),
                child: Padding(
                  padding: const EdgeInsets.symmetric(vertical: 4),
                  child: Text(
                    s.name,
                    style: const TextStyle(fontWeight: FontWeight.w600, decoration: TextDecoration.underline),
                  ),
                ),
              ),
              Text('${s.range}. Mở tài liệu rồi tìm: “${s.find}”', style: text.bodySmall),
            ],
            const SizedBox(height: 12),
            const Text('Áp dụng cho thức ăn tươi như cá tạp, ốc.'),
          ],
        ),
      ),
    );
  }
}

class _ComputedRow extends StatelessWidget {
  const _ComputedRow({required this.label, required this.value});
  final String label;
  final String value;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return Container(
      padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 10),
      decoration: BoxDecoration(color: palette.surfaceMuted, borderRadius: BorderRadius.circular(12)),
      child: Row(
        children: [
          Expanded(child: Text(label, style: TextStyle(fontSize: 13, color: palette.inkMuted))),
          Text(value, style: const TextStyle(fontWeight: FontWeight.w700)),
        ],
      ),
    );
  }
}

class _CapitalTile extends StatelessWidget {
  const _CapitalTile({required this.title, required this.value, required this.sub, this.strong = false});
  final String title;
  final String value;
  final String sub;
  final bool strong;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: strong ? palette.accent.withValues(alpha: 0.08) : palette.surfaceMuted,
        borderRadius: BorderRadius.circular(14),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(title, style: TextStyle(fontSize: 12, color: palette.inkMuted)),
          const SizedBox(height: 4),
          Text(value, style: const TextStyle(fontWeight: FontWeight.w800, fontSize: 15.5)),
          const SizedBox(height: 2),
          Text(sub, style: TextStyle(fontSize: 11.5, color: palette.inkMuted)),
        ],
      ),
    );
  }
}

class _ShareTable extends StatelessWidget {
  const _ShareTable({required this.tiers});
  final List<ShareTier> tiers;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final head = TextStyle(fontSize: 12, color: palette.inkMuted, fontWeight: FontWeight.w600);
    Widget cell(String s, {TextStyle? style, TextAlign align = TextAlign.right}) =>
        Padding(padding: const EdgeInsets.symmetric(vertical: 7), child: Text(s, style: style, textAlign: align));
    return Table(
      columnWidths: const {0: FlexColumnWidth(2.2), 1: FlexColumnWidth(1), 2: FlexColumnWidth(1.1)},
      border: TableBorder(horizontalInside: BorderSide(color: palette.border)),
      children: [
        TableRow(children: [
          cell('Tỷ lệ cua sống', style: head, align: TextAlign.left),
          cell('Người nuôi', style: head),
          cell('Nhà đầu tư', style: head),
        ]),
        for (final t in tiers)
          TableRow(children: [
            cell(t.label, align: TextAlign.left, style: const TextStyle(fontWeight: FontWeight.w600)),
            cell('${formatPct(t.operatorPct)}%'),
            cell('${formatPct(t.investorPct)}%'),
          ]),
      ],
    );
  }
}

class _Notice extends StatelessWidget {
  const _Notice({required this.text, this.danger = false, this.action});
  final String text;
  final bool danger;
  final (String, VoidCallback)? action;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final color = danger ? palette.danger : palette.warning;
    return AppCard(
      color: color.withValues(alpha: 0.08),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(text),
          if (action case (final label, final onTap))
            TextButton(onPressed: onTap, style: TextButton.styleFrom(padding: EdgeInsets.zero), child: Text(label)),
        ],
      ),
    );
  }
}

class _CheckRow extends StatelessWidget {
  const _CheckRow({required this.ok, required this.title, required this.sub});
  final bool? ok;
  final String title;
  final String sub;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final color = ok == null
        ? palette.inkMuted
        : ok!
        ? palette.success
        : palette.danger;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Icon(
            ok == null
                ? Icons.schedule_rounded
                : ok!
                ? Icons.check_circle_rounded
                : Icons.error_outline_rounded,
            size: 20,
            color: color,
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(title, style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 14)),
                Text(sub, style: TextStyle(fontSize: 12.5, color: ok == false ? palette.danger : palette.inkMuted)),
              ],
            ),
          ),
        ],
      ),
    );
  }
}
