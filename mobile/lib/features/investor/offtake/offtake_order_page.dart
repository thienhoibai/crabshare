import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/vietqr_sheet.dart';
import '../../account/data/sites_repository.dart';
import '../../account/sites_page.dart';
import '../../customer/data/customer_models.dart';
import '../../customer/data/customer_providers.dart';
import '../../customer/preorder/tranche_editor_sheet.dart';

class _SpecLineDraft {
  const _SpecLineDraft({this.mode = 'ByCount', this.crabs, this.kg});
  final String mode;
  final int? crabs;
  final double? kg;
}

/// Màn nhà đầu tư đặt bao tiêu theo quy cách ở Lô mình đã góp vốn (`/i/offtake/:code`).
class OfftakeOrderPage extends ConsumerStatefulWidget {
  const OfftakeOrderPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<OfftakeOrderPage> createState() =>
      _OfftakeOrderPageState();
}

class _OfftakeOrderPageState extends ConsumerState<OfftakeOrderPage> {
  final Map<String, _SpecLineDraft> _draft = {};
  final Map<String, TextEditingController> _controllers = {};

  int? _siteId;
  List<TrancheDraft>? _split;
  bool _acceptTerms = false;
  bool _acceptWaiver = false;
  bool _acceptFreshnessRisk = false;
  bool _submitting = false;
  bool _requestingQuote = false;
  String? _error;

  PreorderBatchAvailability? _setup;
  bool _loading = true;
  String? _loadError;
  DeliveryAreaInfo? _area;
  List<DeliveryQuoteInfo> _quotes = const [];

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    for (final c in _controllers.values) {
      c.dispose();
    }
    super.dispose();
  }

  TextEditingController _ctrlFor(String specCode) =>
      _controllers.putIfAbsent(specCode, TextEditingController.new);

  Future<void> _load() async {
    setState(() {
      _loading = true;
      _loadError = null;
    });
    try {
      final repo = ref.read(customerRepositoryProvider);
      final setup = await repo.preorderSetup(widget.batchCode);
      final quotes = await repo.deliveryQuotes(widget.batchCode);
      if (!mounted) return;
      setState(() {
        _setup = setup;
        _quotes = quotes;
        _loading = false;
      });
    } catch (e) {
      if (mounted) {
        setState(() {
          _loadError = apiErrorMessage(e);
          _loading = false;
        });
      }
    }
  }

  Future<void> _checkArea(int siteId) async {
    setState(() => _area = null);
    try {
      final area = await ref
          .read(customerRepositoryProvider)
          .deliveryArea(widget.batchCode, siteId);
      if (mounted) setState(() => _area = area);
    } catch (_) {
      /* Bỏ qua nếu địa điểm chưa có tọa độ. */
    }
  }

  int _gramsOf(PreorderSpecAvailability spec, _SpecLineDraft d) =>
      d.mode == 'ByKg'
      ? ((d.kg ?? 0) * 1000).round()
      : (d.crabs ?? 0) * spec.conversionWeightG;

  int _crabsOf(PreorderSpecAvailability spec, _SpecLineDraft d) =>
      d.mode == 'ByKg'
      ? (_gramsOf(spec, d) / spec.conversionWeightG).ceil()
      : (d.crabs ?? 0);

  List<Map<String, dynamic>> _reqLines(List<PreorderSpecAvailability> specs) {
    final res = <Map<String, dynamic>>[];
    for (final s in specs) {
      final d = _draft[s.specCode] ?? const _SpecLineDraft();
      final crabs = _crabsOf(s, d);
      if (crabs <= 0) continue;
      if (d.mode == 'ByKg') {
        res.add({
          'specCode': s.specCode,
          'mode': 'ByKg',
          'qtyKg': _gramsOf(s, d) / 1000,
        });
      } else {
        res.add({
          'specCode': s.specCode,
          'mode': 'ByCount',
          'qtyCrabs': crabs,
        });
      }
    }
    return res;
  }

  List<SplitLineSpec> _splitSpecs(List<PreorderSpecAvailability> specs) {
    final res = <SplitLineSpec>[];
    for (final s in specs) {
      final d = _draft[s.specCode] ?? const _SpecLineDraft();
      final crabs = _crabsOf(s, d);
      if (crabs <= 0) continue;
      res.add(
        SplitLineSpec(
          specCode: s.specCode,
          specName: s.specName,
          mode: d.mode,
          qty: d.mode == 'ByKg'
              ? _gramsOf(s, d) / 1000
              : crabs.toDouble(),
        ),
      );
    }
    return res;
  }

  bool _sameQuoteDraft(
    DeliveryQuoteInfo q,
    String addressLine,
    List<Map<String, dynamic>> reqLines,
    List<Map<String, dynamic>>? reqTranches,
  ) {
    if (q.deliveryAddress != addressLine) return false;
    if (q.lines.length != reqLines.length) return false;
    final ql = [...q.lines]
      ..sort((a, b) => '${a['specCode']}'.compareTo('${b['specCode']}'));
    final rl = [...reqLines]
      ..sort((a, b) => '${a['specCode']}'.compareTo('${b['specCode']}'));
    for (var i = 0; i < ql.length; i++) {
      if (ql[i]['specCode'] != rl[i]['specCode'] ||
          ql[i]['mode'] != rl[i]['mode'] ||
          ql[i]['qtyCrabs'] != rl[i]['qtyCrabs'] ||
          ql[i]['qtyKg'] != rl[i]['qtyKg']) {
        return false;
      }
    }
    if (reqTranches == null) return q.tranches.length == 1;
    if (q.tranches.length != reqTranches.length) return false;
    return true;
  }

  Future<void> _openSplit(PreorderBatchAvailability setup) async {
    final lines = _splitSpecs(setup.specs);
    if (lines.isEmpty) {
      showAppToast(context, 'Nhập số lượng cho ít nhất 1 quy cách.', error: true);
      return;
    }
    final next = await showTrancheEditorSheet(
      context,
      lines: lines,
      initial: _split ?? startTrancheSplit(lines, setup.expectedReceiptDate),
      minDate: setup.expectedReceiptDate,
    );
    if (next != null && mounted) {
      setState(() {
        _split = next;
        _acceptTerms = false;
        _acceptWaiver = false;
      });
    }
  }

  Future<void> _askQuote(
    PreorderBatchAvailability setup,
    PartySite site,
    List<Map<String, dynamic>> reqLines,
    List<Map<String, dynamic>>? reqTranches,
  ) async {
    setState(() {
      _requestingQuote = true;
      _error = null;
    });
    try {
      await ref.read(customerRepositoryProvider).requestDeliveryQuote({
        'batchCode': setup.batchCode,
        'deliverySiteId': site.siteId,
        'lines': reqLines,
        'tranches': reqTranches,
      });
      final quotes = await ref
          .read(customerRepositoryProvider)
          .deliveryQuotes(setup.batchCode);
      if (mounted) {
        setState(() => _quotes = quotes);
        showAppToast(
          context,
          'Đã gửi yêu cầu điều kiện & phụ phí giao xa cho người nuôi.',
        );
      }
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _requestingQuote = false);
    }
  }

  Future<void> _submitOrder(
    PreorderBatchAvailability setup,
    PartySite site,
    List<Map<String, dynamic>> reqLines,
    List<Map<String, dynamic>>? reqTranches,
    DeliveryQuoteInfo? offeredQuote,
  ) async {
    setState(() {
      _submitting = true;
      _error = null;
    });
    try {
      final outside = _area?.outsideRadius ?? false;
      final longDist = _area?.longDistance ?? false;
      final order = await ref.read(customerRepositoryProvider).createPreorder({
        'batchCode': setup.batchCode,
        'deliverySiteId': site.siteId,
        'lines': reqLines,
        'tranches': reqTranches,
        if (longDist) 'acceptFreshnessRisk': _acceptFreshnessRisk,
        if (outside) ...{
          'deliveryQuoteId': offeredQuote?.quoteId,
          'acceptDeliveryTerms': _acceptTerms,
          'acceptQualityWaiver': _acceptWaiver,
        },
      });
      ref.invalidate(myOrdersProvider);
      if (!mounted) return;
      if (order.deposit != null) {
        await showVietQrSheet(
          context,
          initial: order.deposit!.toPaymentRequestInfo(order.batchCode),
          title: 'Chuyển cọc đơn ${order.orderNo}',
        );
      }
      if (mounted) {
        context.pushReplacement(Routes.customerOrder(order.orderNo));
      }
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _submitting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final sitesAsync = ref.watch(mySitesProvider('DeliveryAddress'));
    final sites = sitesAsync.asData?.value ?? const <PartySite>[];
    final chosen = _siteId == null
        ? (sites.where((s) => s.isDefault).firstOrNull ?? sites.firstOrNull)
        : sites.where((s) => s.siteId == _siteId).firstOrNull;

    if (chosen != null &&
        chosen.latitude != null &&
        chosen.longitude != null &&
        _area == null &&
        !_loading) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _area == null) _checkArea(chosen.siteId);
      });
    }

    if (_loading) {
      return Scaffold(
        body: SafeArea(
          child: ListView(
            padding: const EdgeInsets.all(20),
            children: const [
              SubPageHeader(title: 'Đặt bao tiêu'),
              SizedBox(height: 16),
              LoadingSkeleton(rows: 3),
            ],
          ),
        ),
      );
    }

    if (_loadError != null || _setup == null) {
      return Scaffold(
        body: SafeArea(
          child: Column(
            children: [
              const Padding(
                padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
                child: SubPageHeader(title: 'Đặt bao tiêu'),
              ),
              Expanded(
                child: ErrorView(
                  message: _loadError ?? 'Không tải được dữ liệu Lô.',
                  onRetry: _load,
                ),
              ),
            ],
          ),
        ),
      );
    }

    final setup = _setup!;
    final blocked = setup.preorderBlockedReason;
    if (blocked != null && blocked.isNotEmpty) {
      return Scaffold(
        body: SafeArea(
          child: Padding(
            padding: const EdgeInsets.all(20),
            child: Column(
              children: [
                SubPageHeader(title: 'Đặt bao tiêu · ${setup.batchCode}'),
                const SizedBox(height: 30),
                EmptyState(
                  icon: Icons.event_busy_outlined,
                  title: 'Chưa thể bao tiêu lô này',
                  message: blocked,
                ),
              ],
            ),
          ),
        ),
      );
    }

    final splitLines = _splitSpecs(setup.specs);
    final reqLines = _reqLines(setup.specs);
    final reqTranches = _split == null
        ? null
        : toTrancheRequests(splitLines, _split!);

    var totalCrabs = 0;
    var totalGrams = 0;
    var totalValue = 0;
    for (final s in setup.specs) {
      final d = _draft[s.specCode] ?? const _SpecLineDraft();
      final c = _crabsOf(s, d);
      if (c <= 0) continue;
      final g = _gramsOf(s, d);
      totalCrabs += c;
      totalGrams += g;
      totalValue += ((g * s.pricePerKg) / 1000).round();
    }
    final deposit = ((totalValue * setup.depositRatePct) / 100).round();

    final outsideRadius = _area?.outsideRadius ?? false;
    final exceedsLimit = _area?.exceedsDeliveryLimit ?? false;
    final longDistance = _area?.longDistance ?? false;
    final matchingQuote = outsideRadius && chosen != null
        ? _quotes
              .where(
                (q) => _sameQuoteDraft(
                  q,
                  chosen.addressLine,
                  reqLines,
                  reqTranches,
                ),
              )
              .firstOrNull
        : null;
    final offeredQuote =
        matchingQuote?.status == 'Offered' ? matchingQuote : null;

    String? baseProblem;
    if (reqLines.isEmpty) {
      baseProblem = 'Nhập số lượng cho ít nhất một quy cách.';
    } else if (_split != null &&
        trancheSplitProblem(splitLines, _split!, setup.expectedReceiptDate) !=
            null) {
      baseProblem = trancheSplitProblem(
        splitLines,
        _split!,
        setup.expectedReceiptDate,
      );
    } else if (totalCrabs > setup.remainingCrabs) {
      baseProblem = 'Lô chỉ còn đặt được ${setup.remainingCrabs} con.';
    } else if (totalCrabs < setup.minOrderCrabs) {
      baseProblem =
          'Đơn tối thiểu ${setup.minOrderCrabs} con, hiện có $totalCrabs con.';
    } else if (chosen == null) {
      baseProblem = 'Chọn hoặc thêm địa điểm nhận hàng.';
    } else if (chosen.latitude == null || chosen.longitude == null) {
      baseProblem = 'Địa chỉ giao chưa có toạ độ vị trí.';
    } else if (exceedsLimit) {
      baseProblem = 'Địa chỉ vượt quá bán kính giao hàng cho phép của Lô.';
    }

    final finalProblem =
        baseProblem ??
        (longDistance && !_acceptFreshnessRisk
            ? 'Xác nhận cam kết giao xa (trên 50 km) trước khi đặt.'
            : outsideRadius && offeredQuote == null
            ? 'Địa chỉ ngoài bán kính giao: cần người nuôi báo điều kiện & phụ phí trước.'
            : outsideRadius && (!_acceptTerms || !_acceptWaiver)
            ? 'Vui lòng đồng ý điều kiện giao và cam kết rủi ro vận chuyển xa.'
            : null);

    return Scaffold(
      body: SafeArea(
        child: Column(
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 6),
              child: SubPageHeader(
                title: 'Đặt bao tiêu · ${setup.batchCode}',
              ),
            ),
            Expanded(
              child: ListView(
                padding: const EdgeInsets.fromLTRB(20, 8, 20, 24),
                children: [
                  if (setup.batchTitle != null) ...[
                    Text(
                      '${setup.batchTitle} · ${setup.crabType != null ? statusLabel('crabType', setup.crabType!) : ''}',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    const SizedBox(height: 10),
                  ],
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          mainAxisAlignment: MainAxisAlignment.spaceBetween,
                          children: [
                            Text(
                              'Quy cách & Số lượng',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            Text(
                              'Tối thiểu ${setup.minOrderCrabs} con',
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        Text(
                          'Lô còn tối đa ${setup.remainingCrabs} con · Đã chọn $totalCrabs/${setup.remainingCrabs} con',
                          style: TextStyle(
                            fontSize: 13,
                            fontWeight: FontWeight.w600,
                            color: totalCrabs > setup.remainingCrabs
                                ? palette.danger
                                : palette.inkMuted,
                          ),
                        ),
                        const SizedBox(height: 6),
                        SoftProgressBar(
                          value: setup.remainingCrabs <= 0
                              ? 0
                              : (totalCrabs / setup.remainingCrabs).clamp(0.0, 1.0),
                          color: totalCrabs > setup.remainingCrabs
                              ? palette.danger
                              : palette.accent,
                        ),
                        const SizedBox(height: 12),
                        for (final spec in setup.specs) ...[
                          () {
                            final currentCrabs = _crabsOf(
                              spec,
                              _draft[spec.specCode] ?? const _SpecLineDraft(),
                            );
                            final otherSelected = totalCrabs - currentCrabs;
                            final specCap = (setup.remainingCrabs - otherSelected)
                                .clamp(0, spec.remaining);
                            return _SpecPickerCard(
                              spec: spec,
                              maxRemainingCrabs: specCap,
                              draft: _draft[spec.specCode] ??
                                  const _SpecLineDraft(),
                              controller: _ctrlFor(spec.specCode),
                              palette: palette,
                              onModeChanged: (m) {
                                _ctrlFor(spec.specCode).clear();
                                setState(() {
                                  _draft[spec.specCode] = _SpecLineDraft(mode: m);
                                  _split = null;
                                  _acceptTerms = false;
                                  _acceptWaiver = false;
                                });
                              },
                              onQtyChanged: (raw) {
                                final d =
                                    _draft[spec.specCode] ??
                                    const _SpecLineDraft();
                                final normalized = raw.trim().replaceAll(',', '.');
                                var parsedDraft = d.mode == 'ByKg'
                                    ? _SpecLineDraft(
                                        mode: 'ByKg',
                                        kg: double.tryParse(normalized),
                                      )
                                    : _SpecLineDraft(
                                        mode: 'ByCount',
                                        crabs: int.tryParse(normalized),
                                      );
                                if (_crabsOf(spec, parsedDraft) > specCap) {
                                  if (d.mode == 'ByKg') {
                                    final maxKg =
                                        (specCap * spec.conversionWeightG) / 1000;
                                    parsedDraft = _SpecLineDraft(
                                      mode: 'ByKg',
                                      kg: maxKg,
                                    );
                                    _ctrlFor(spec.specCode).text =
                                        maxKg.toStringAsFixed(1);
                                  } else {
                                    parsedDraft = _SpecLineDraft(
                                      mode: 'ByCount',
                                      crabs: specCap,
                                    );
                                    _ctrlFor(spec.specCode).text = '$specCap';
                                  }
                                }
                                setState(() {
                                  _draft[spec.specCode] = parsedDraft;
                                  _split = null;
                                  _acceptTerms = false;
                                  _acceptWaiver = false;
                                });
                              },
                            );
                          }(),
                          const SizedBox(height: 10),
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
                            Expanded(
                              child: Column(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  Text(
                                    'Giao tới',
                                    style: Theme.of(
                                      context,
                                    ).textTheme.titleMedium,
                                  ),
                                  if (setup.deliveryRadiusKm != null)
                                    Text(
                                      'Bán kính chuẩn ${setup.deliveryRadiusKm!.toStringAsFixed(0)} km',
                                      style: Theme.of(
                                        context,
                                      ).textTheme.bodySmall,
                                    ),
                                ],
                              ),
                            ),
                            TextButton.icon(
                              onPressed: () async {
                                final created = await showSiteFormSheet(
                                  context,
                                  siteType: 'DeliveryAddress',
                                );
                                if (created != null && mounted) {
                                  setState(() {
                                    _siteId = created.siteId;
                                    _area = null;
                                    _acceptTerms = false;
                                    _acceptWaiver = false;
                                  });
                                  await _checkArea(created.siteId);
                                }
                              },
                              icon: const Icon(
                                Icons.add_location_alt_outlined,
                                size: 18,
                              ),
                              label: const Text('Thêm'),
                            ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        if (sitesAsync.isLoading)
                          const LoadingSkeleton(rows: 1)
                        else if (sites.isEmpty)
                          Text(
                            'Chưa có địa điểm nhận hàng. Bấm "Thêm" để tạo mới.',
                            style: Theme.of(context).textTheme.bodySmall,
                          )
                        else
                          RadioGroup<int>(
                            groupValue: chosen?.siteId,
                            onChanged: (id) {
                              if (id == null) return;
                              setState(() {
                                _siteId = id;
                                _area = null;
                                _acceptTerms = false;
                                _acceptWaiver = false;
                              });
                              _checkArea(id);
                            },
                            child: Column(
                              children: [
                                for (final s in sites)
                                  RadioListTile<int>(
                                    contentPadding: EdgeInsets.zero,
                                    value: s.siteId,
                                    title: Text(
                                      s.name,
                                      style: const TextStyle(
                                        fontWeight: FontWeight.w600,
                                      ),
                                    ),
                                    subtitle: Text(
                                      '${s.addressLine}${s.province != null && s.province!.isNotEmpty ? ', ${s.province}' : ''}',
                                    ),
                                  ),
                              ],
                            ),
                          ),
                        if (exceedsLimit && _area != null) ...[
                          const Divider(),
                          const SizedBox(height: 8),
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: palette.danger.withValues(alpha: 0.08),
                              borderRadius: BorderRadius.circular(14),
                              border: Border.all(
                                color: palette.danger.withValues(alpha: 0.3),
                              ),
                            ),
                            child: Text(
                              'Địa chỉ cách trại ${(_area!.distanceKm ?? 0).toStringAsFixed(1)} km — vượt quá bán kính giao hàng tối đa (${(_area!.deliveryRadiusKm ?? 0).toStringAsFixed(0)} km). Vui lòng chọn điểm nhận gần hơn.',
                              style: TextStyle(fontSize: 13, color: palette.danger),
                            ),
                          ),
                        ] else if (longDistance && _area != null) ...[
                          const Divider(),
                          const SizedBox(height: 8),
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: palette.warning.withValues(alpha: 0.1),
                              borderRadius: BorderRadius.circular(14),
                              border: Border.all(
                                color: palette.warning.withValues(alpha: 0.35),
                              ),
                            ),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text(
                                  'Giao hàng đường dài (${(_area!.distanceKm ?? 0).toStringAsFixed(1)} km > 50 km)',
                                  style: TextStyle(
                                    fontWeight: FontWeight.w700,
                                    color: palette.warning,
                                  ),
                                ),
                                const SizedBox(height: 4),
                                Text(
                                  (_area!.commitment ?? '').isNotEmpty
                                      ? _area!.commitment!
                                      : 'Điểm nhận cách điểm xuất hàng hơn 50 km. Cua sống vận chuyển xa có thể hao hụt độ tươi.',
                                  style: Theme.of(context).textTheme.bodySmall,
                                ),
                                CheckboxListTile(
                                  contentPadding: EdgeInsets.zero,
                                  value: _acceptFreshnessRisk,
                                  onChanged: (v) => setState(
                                    () => _acceptFreshnessRisk = v ?? false,
                                  ),
                                  title: const Text(
                                    'Tôi xác nhận cam kết giao xa & rủi ro hao hụt độ tươi',
                                    style: TextStyle(
                                      fontSize: 13.5,
                                      fontWeight: FontWeight.w600,
                                    ),
                                  ),
                                ),
                              ],
                            ),
                          ),
                        ],
                        if (outsideRadius && _area != null) ...[
                          const Divider(),
                          const SizedBox(height: 8),
                          Container(
                            padding: const EdgeInsets.all(12),
                            decoration: BoxDecoration(
                              color: palette.info.withValues(alpha: 0.08),
                              borderRadius: BorderRadius.circular(14),
                              border: Border.all(
                                color: palette.info.withValues(alpha: 0.3),
                              ),
                            ),
                            child: Text(
                              'Địa chỉ cách trại ${(_area!.distanceKm ?? 0).toStringAsFixed(1)} km (vượt bán kính ${(_area!.deliveryRadiusKm ?? 0).toStringAsFixed(0)} km). Bạn có thể xin người nuôi báo điều kiện & phụ phí giao xa.',
                              style: TextStyle(
                                fontSize: 13,
                                color: palette.info,
                              ),
                            ),
                          ),
                          const SizedBox(height: 10),
                          if (matchingQuote == null ||
                              matchingQuote.status == 'Declined' ||
                              matchingQuote.status == 'Expired') ...[
                            if (matchingQuote?.status == 'Declined')
                              Padding(
                                padding: const EdgeInsets.only(bottom: 8),
                                child: Text(
                                  'Yêu cầu trước bị từ chối: ${matchingQuote?.terms ?? ''}',
                                  style: TextStyle(color: palette.danger),
                                ),
                              ),
                            OutlinedButton(
                              onPressed: baseProblem != null || _requestingQuote
                                  ? null
                                  : () => _askQuote(
                                      setup,
                                      chosen!,
                                      reqLines,
                                      reqTranches,
                                    ),
                              child: Text(
                                _requestingQuote
                                    ? 'Đang gửi yêu cầu…'
                                    : 'Xin điều kiện & phụ phí giao xa',
                              ),
                            ),
                          ] else if (matchingQuote.status == 'Requested')
                            Text(
                              'Đã gửi yêu cầu giao xa. Đang chờ người nuôi báo phụ phí.',
                              style: TextStyle(
                                color: palette.accentText,
                                fontWeight: FontWeight.w600,
                              ),
                            )
                          else if (offeredQuote != null) ...[
                            Text(
                              'Báo phí từ người nuôi: ${offeredQuote.terms ?? ''}',
                              style: const TextStyle(
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                            const SizedBox(height: 4),
                            Text(
                              'Tổng phụ phí giao xa: ${formatVnd(offeredQuote.totalDeliveryFee ?? 0)} (trả khi nhận)',
                              style: TextStyle(
                                color: palette.accentText,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: _acceptTerms,
                              onChanged: (v) =>
                                  setState(() => _acceptTerms = v ?? false),
                              title: Text(
                                'Đồng ý điều kiện giao và phụ phí ${formatVnd(offeredQuote.totalDeliveryFee ?? 0)}.',
                                style: const TextStyle(fontSize: 13.5),
                              ),
                            ),
                            CheckboxListTile(
                              contentPadding: EdgeInsets.zero,
                              value: _acceptWaiver,
                              onChanged: (v) =>
                                  setState(() => _acceptWaiver = v ?? false),
                              title: const Text(
                                'Miễn trừ khiếu nại giảm chất lượng / giao trễ',
                                style: TextStyle(fontSize: 13.5, fontWeight: FontWeight.w600),
                              ),
                              subtitle: const Text(
                                'Cam kết chấp nhận rủi ro cua giảm chất lượng, yếu, chết hoặc giao trễ do quãng đường ngoài bán kính (không khiếu nại các lý do này).',
                                style: TextStyle(fontSize: 13),
                              ),
                            ),
                          ],
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                  AppCard(
                    onTap: () => _openSplit(setup),
                    child: Row(
                      children: [
                        const IconTile(icon: Icons.calendar_month_rounded),
                        const SizedBox(width: 12),
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text(
                                _split == null
                                    ? 'Giao một đợt (mặc định)'
                                    : 'Đã chia ${_split!.length} đợt giao',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                              Text(
                                'Chạm để chia nhiều đợt giao hàng theo ngày hẹn.',
                                style: Theme.of(context).textTheme.bodySmall,
                              ),
                            ],
                          ),
                        ),
                        const Icon(Icons.chevron_right_rounded),
                      ],
                    ),
                  ),
                  if (_error != null) ...[
                    const SizedBox(height: 10),
                    Text(
                      _error!,
                      style: TextStyle(
                        color: palette.danger,
                        fontWeight: FontWeight.w600,
                      ),
                    ),
                  ],
                ],
              ),
            ),
            Container(
              padding: const EdgeInsets.fromLTRB(20, 10, 20, 14),
              decoration: BoxDecoration(
                color: palette.surface,
                border: Border(top: BorderSide(color: palette.border)),
              ),
              child: SafeArea(
                top: false,
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(
                          '$totalCrabs con · ${formatKg(totalGrams / 1000)}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        Text(
                          'Cọc ${setup.depositRatePct}%: ${formatVnd(deposit)}',
                          style: TextStyle(
                            fontWeight: FontWeight.w700,
                            fontSize: 16,
                            color: palette.accentText,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    FilledButton(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: (finalProblem != null || _submitting)
                          ? null
                          : () => _submitOrder(
                              setup,
                              chosen!,
                              reqLines,
                              reqTranches,
                              offeredQuote,
                            ),
                      child: Text(
                        _submitting
                            ? 'Đang tạo đơn…'
                            : (finalProblem ?? 'Đặt bao tiêu & Chuyển cọc'),
                      ),
                    ),
                  ],
                ),
              ),
            ),
          ],
        ),
      ),
    );
  }
}

class _SpecPickerCard extends StatelessWidget {
  const _SpecPickerCard({
    required this.spec,
    required this.maxRemainingCrabs,
    required this.draft,
    required this.controller,
    required this.palette,
    required this.onModeChanged,
    required this.onQtyChanged,
  });

  final PreorderSpecAvailability spec;
  final int maxRemainingCrabs;
  final _SpecLineDraft draft;
  final TextEditingController controller;
  final AppPalette palette;
  final ValueChanged<String> onModeChanged;
  final ValueChanged<String> onQtyChanged;

  @override
  Widget build(BuildContext context) {
    final soldOut = spec.remaining <= 0 || maxRemainingCrabs <= 0;
    final grams = draft.mode == 'ByKg'
        ? ((draft.kg ?? 0) * 1000).round()
        : (draft.crabs ?? 0) * spec.conversionWeightG;
    final estValue = ((grams * spec.pricePerKg) / 1000).round();

    return Container(
      padding: const EdgeInsets.all(12),
      decoration: BoxDecoration(
        color: palette.surfaceMuted,
        borderRadius: BorderRadius.circular(14),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      spec.specName,
                      style: const TextStyle(fontWeight: FontWeight.w700),
                    ),
                    Text(
                      '${formatVnd(spec.pricePerKg)} / kg · ${soldOut ? 'Đã hết hạn mức' : 'Còn tối đa $maxRemainingCrabs con'}',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ],
                ),
              ),
              if (estValue > 0)
                Text(
                  formatVnd(estValue),
                  style: TextStyle(
                    fontWeight: FontWeight.w700,
                    color: palette.accentText,
                  ),
                ),
            ],
          ),
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: TextField(
                  controller: controller,
                  enabled: !soldOut,
                  keyboardType: draft.mode == 'ByKg'
                      ? const TextInputType.numberWithOptions(decimal: true)
                      : TextInputType.number,
                  inputFormatters: [
                    draft.mode == 'ByKg'
                        ? FilteringTextInputFormatter.allow(RegExp(r'[0-9.,]'))
                        : FilteringTextInputFormatter.digitsOnly,
                  ],
                  decoration: InputDecoration(
                    hintText: '0',
                    suffixText: draft.mode == 'ByKg' ? 'kg' : 'con',
                  ),
                  onChanged: onQtyChanged,
                ),
              ),
              const SizedBox(width: 8),
              SegmentedButton<String>(
                segments: const [
                  ButtonSegment(value: 'ByCount', label: Text('Con')),
                  ButtonSegment(value: 'ByKg', label: Text('Kg')),
                ],
                selected: {draft.mode},
                onSelectionChanged: soldOut
                    ? null
                    : (s) => onModeChanged(s.first),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
