import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/nav_shell.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../../../shared/widgets/vietqr_sheet.dart';
import '../../account/data/sites_repository.dart';
import '../../account/sites_page.dart';
import '../data/customer_models.dart';
import '../data/customer_providers.dart';

/// Tab "Mua cua": cua mất cọc bán lại giảm 20% (`/c/resales`) theo V078 (`CustomerResalesController`).
class CustomerResalesPage extends ConsumerStatefulWidget {
  const CustomerResalesPage({super.key});

  @override
  ConsumerState<CustomerResalesPage> createState() =>
      _CustomerResalesPageState();
}

class _CustomerResalesPageState extends ConsumerState<CustomerResalesPage> {
  String _tab = 'available';
  bool _loading = true;
  String? _error;
  List<ResalePack> _packs = const [];
  List<ResaleReceipt> _mine = const [];

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final repo = ref.read(customerRepositoryProvider);
      final results = await Future.wait([repo.resales(), repo.myResales()]);
      if (!mounted) return;
      setState(() {
        _packs = results[0] as List<ResalePack>;
        _mine = results[1] as List<ResaleReceipt>;
        _loading = false;
      });
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = apiErrorMessage(e);
          _loading = false;
        });
      }
    }
  }

  Future<void> _openBuySheet(String sourceCode, List<ResalePack> group) async {
    final createdOrderNo = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => _BuyResaleSheet(sourceCode: sourceCode, group: group),
    );
    if (createdOrderNo != null && mounted) {
      ref.invalidate(myOrdersProvider);
      await _load();
      final receipt = _mine.where((r) => r.orderNo == createdOrderNo).firstOrNull;
      if (receipt?.payment != null && mounted) {
        await showVietQrSheet(
          context,
          initial: receipt!.payment!.toPaymentRequestInfo(
            group.first.batchCode,
          ),
          title: 'Thanh toán đơn mua lại $createdOrderNo',
        );
      }
      if (mounted) {
        context.push(Routes.customerOrder(createdOrderNo));
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final grouped = <String, List<ResalePack>>{};
    for (final p in _packs) {
      grouped.putIfAbsent(p.code, () => []).add(p);
    }

    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: AppRefreshIndicator(
          onRefresh: _load,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, kNavBarClearance),
            children: [
              Text('Cua đang bán', style: Theme.of(context).textTheme.headlineMedium),
              const SizedBox(height: 2),
              Text('Cua khách trước bỏ cọc, bán lại giảm 20%.', style: Theme.of(context).textTheme.bodySmall),
              const SizedBox(height: 10),
              PillTabs(
                items: [
                  PillTabItem(
                    id: 'available',
                    label: 'Đang mở bán (${_packs.length})',
                  ),
                  PillTabItem(id: 'mine', label: 'Đơn mua lại (${_mine.length})'),
                ],
                selectedId: _tab,
                onChanged: (v) => setState(() => _tab = v),
              ),
              const SizedBox(height: 14),
              if (_loading)
                const LoadingSkeleton(rows: 3)
              else if (_error != null)
                ErrorView(message: _error!, onRetry: _load)
              else if (_tab == 'available') ...[
                if (grouped.isEmpty)
                  const EmptyState(
                    icon: Icons.local_offer_outlined,
                    title: 'Chưa có gói cua mất cọc nào mở bán lại',
                  )
                else
                  for (final entry in grouped.entries) ...[
                    _ResaleGroupCard(
                      sourceCode: entry.key,
                      packs: entry.value,
                      onBuy: () => _openBuySheet(entry.key, entry.value),
                    ),
                    const SizedBox(height: 12),
                  ],
              ] else ...[
                if (_mine.isEmpty)
                  const EmptyState(
                    icon: Icons.receipt_long_outlined,
                    title: 'Bạn chưa có đơn mua lại cua nào',
                  )
                else
                  for (final r in _mine) ...[
                    _MyResaleCard(
                      receipt: r,
                      onPay: r.payment == null
                          ? null
                          : () async {
                              await showVietQrSheet(
                                context,
                                initial: r.payment!.toPaymentRequestInfo(
                                  r.orderNo,
                                ),
                                title: 'Thanh toán ${r.orderNo}',
                              );
                              await _load();
                            },
                    ),
                    const SizedBox(height: 10),
                  ],
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _ResaleGroupCard extends StatelessWidget {
  const _ResaleGroupCard({
    required this.sourceCode,
    required this.packs,
    required this.onBuy,
  });

  final String sourceCode;
  final List<ResalePack> packs;
  final VoidCallback onBuy;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final first = packs.first;
    final totalCrabs = packs.fold<int>(0, (sum, p) => sum + p.count);
    final totalKg = packs.fold<double>(0, (sum, p) => sum + p.kg);
    final totalOriginal = packs.fold<int>(0, (sum, p) => sum + p.original);
    final totalDiscounted = packs.fold<int>(0, (sum, p) => sum + p.total);

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  first.title.isEmpty ? 'Lô ${first.batchCode}' : first.title,
                  style: Theme.of(context).textTheme.titleMedium,
                ),
              ),
              InfoChip(
                label: 'Giảm 20%',
                background: palette.accentSoft,
                foreground: palette.accentText,
              ),
            ],
          ),
          const SizedBox(height: 4),
          Text(
            'Đơn nguồn $sourceCode · Lô ${first.batchCode} · ${packs.length} gói',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 8),
          for (final p in packs)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 3),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      'Gói đợt ${p.seq}: ${crabsAndKg(p.count, p.kg)}',
                      style: const TextStyle(fontSize: 13.5),
                    ),
                  ),
                  Text(
                    formatVnd(p.total),
                    style: const TextStyle(fontWeight: FontWeight.w700),
                  ),
                ],
              ),
            ),
          const Divider(height: 18),
          Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      crabsAndKg(totalCrabs, totalKg),
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    Wrap(
                      spacing: 8,
                      crossAxisAlignment: WrapCrossAlignment.center,
                      children: [
                        Text(
                          formatVnd(totalDiscounted),
                          style: TextStyle(
                            fontSize: 18,
                            fontWeight: FontWeight.w800,
                            color: palette.accentText,
                            fontFeatures: const [FontFeature.tabularFigures()],
                          ),
                        ),
                        Text(
                          formatVnd(totalOriginal),
                          style: TextStyle(
                            fontSize: 12.5,
                            color: palette.inkMuted,
                            decoration: TextDecoration.lineThrough,
                          ),
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              FilledButton(
                style: FilledButton.styleFrom(backgroundColor: palette.accent),
                onPressed: onBuy,
                child: const Text('Chọn mua'),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _MyResaleCard extends StatelessWidget {
  const _MyResaleCard({required this.receipt, this.onPay});

  final ResaleReceipt receipt;
  final VoidCallback? onPay;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final pendingPay = receipt.status == 'PendingPayment';
    return AppCard(
      onTap: () => context.push(Routes.customerOrder(receipt.orderNo)),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  receipt.orderNo,
                  style: Theme.of(context).textTheme.titleMedium,
                ),
              ),
              StatusPill(kind: 'order', value: receipt.status),
            ],
          ),
          const SizedBox(height: 4),
          Text(
            'Giao tới ${receipt.address}',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: Text(
                  formatVnd(receipt.total),
                  style: TextStyle(
                    fontWeight: FontWeight.w800,
                    fontSize: 16,
                    color: palette.ink,
                    fontFeatures: const [FontFeature.tabularFigures()],
                  ),
                ),
              ),
              if (pendingPay && onPay != null)
                FilledButton.tonal(
                  onPressed: onPay,
                  child: const Text('Quét VietQR trả tiền'),
                ),
            ],
          ),
          if (receipt.pendingRefund > 0 || receipt.paidRefund > 0) ...[
            const SizedBox(height: 6),
            Text(
              'Hoàn trả: chờ ${formatVnd(receipt.pendingRefund)} · đã hoàn ${formatVnd(receipt.paidRefund)}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        ],
      ),
    );
  }
}

class _BuyResaleSheet extends ConsumerStatefulWidget {
  const _BuyResaleSheet({required this.sourceCode, required this.group});

  final String sourceCode;
  final List<ResalePack> group;

  @override
  ConsumerState<_BuyResaleSheet> createState() => _BuyResaleSheetState();
}

class _BuyResaleSheetState extends ConsumerState<_BuyResaleSheet> {
  final Set<int> _selectedIds = {};
  int? _siteId;
  DeliveryAreaInfo? _area;
  bool _acceptFreshnessRisk = false;
  bool _busy = false;
  String? _error;

  @override
  void initState() {
    super.initState();
    _selectedIds.addAll(widget.group.map((p) => p.trancheId));
  }

  Future<void> _checkArea(int siteId) async {
    setState(() {
      _area = null;
      _acceptFreshnessRisk = false;
    });
    try {
      final area = await ref
          .read(customerRepositoryProvider)
          .deliveryArea(widget.group.first.batchCode, siteId);
      if (mounted) setState(() => _area = area);
    } catch (_) {
      /* Bỏ qua nếu điểm nhận thiếu tọa độ */
    }
  }

  Future<void> _submit(PartySite site, int expectedTotal) async {
    if (_selectedIds.isEmpty || _busy) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final orderNo = await ref.read(customerRepositoryProvider).buyResale(
        widget.sourceCode,
        {
          'siteId': site.siteId,
          'acceptFreshnessRisk': _acceptFreshnessRisk,
          'expectedTotal': expectedTotal,
          'packages': [
            for (final id in _selectedIds) {'trancheId': id, 'receiveAt': null},
          ],
        },
      );
      if (mounted) Navigator.of(context).pop(orderNo);
    } catch (e) {
      if (mounted) setState(() => _error = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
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

    if (chosen != null && _area == null && chosen.latitude != null) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _area == null) _checkArea(chosen.siteId);
      });
    }

    final pickedPacks = [
      for (final p in widget.group)
        if (_selectedIds.contains(p.trancheId)) p,
    ];
    final expectedTotal = pickedPacks.fold<int>(0, (s, p) => s + p.total);
    final exceedsLimit = _area?.exceedsDeliveryLimit ?? false;
    final longDistance = _area?.longDistance ?? false;
    final canSubmit =
        pickedPacks.isNotEmpty &&
        chosen != null &&
        chosen.latitude != null &&
        chosen.longitude != null &&
        !exceedsLimit &&
        (!longDistance || _acceptFreshnessRisk) &&
        !_busy;

    return Padding(
      padding: EdgeInsets.fromLTRB(
        20,
        16,
        20,
        MediaQuery.viewInsetsOf(context).bottom + 20,
      ),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    'Mua lại gói cua (${widget.sourceCode})',
                    style: Theme.of(context).textTheme.titleLarge,
                  ),
                ),
                IconButton(
                  onPressed: () => Navigator.of(context).pop(),
                  icon: const Icon(Icons.close_rounded),
                ),
              ],
            ),
            const SizedBox(height: 8),
            for (final p in widget.group)
              CheckboxListTile(
                contentPadding: EdgeInsets.zero,
                value: _selectedIds.contains(p.trancheId),
                onChanged: (v) {
                  setState(() {
                    if (v == true) {
                      _selectedIds.add(p.trancheId);
                    } else {
                      _selectedIds.remove(p.trancheId);
                    }
                  });
                },
                title: Text(
                  'Gói đợt ${p.seq}: ${crabsAndKg(p.count, p.kg)}',
                  style: const TextStyle(fontWeight: FontWeight.w600),
                ),
                subtitle: Text(
                  '${formatVnd(p.total)} (giá gốc ${formatVnd(p.original)})'
                  '${p.earliestDispatchDate != null ? ' · Xuất từ ${formatDate(p.earliestDispatchDate!)}' : ''}',
                ),
              ),
            const Divider(),
            Row(
              children: [
                Expanded(
                  child: Text(
                    'Điểm giao hàng',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                ),
                TextButton(
                  onPressed: () async {
                    final created = await showSiteFormSheet(
                      context,
                      siteType: 'DeliveryAddress',
                    );
                    if (created != null && mounted) {
                      setState(() => _siteId = created.siteId);
                      await _checkArea(created.siteId);
                    }
                  },
                  child: const Text('+ Thêm điểm'),
                ),
              ],
            ),
            if (sites.isEmpty)
              const Text('Chưa có địa điểm nhận hàng.')
            else
              RadioGroup<int>(
                groupValue: chosen?.siteId,
                onChanged: (v) {
                  if (v == null) return;
                  setState(() => _siteId = v);
                  _checkArea(v);
                },
                child: Column(
                  children: [
                    for (final s in sites)
                      RadioListTile<int>(
                        contentPadding: EdgeInsets.zero,
                        value: s.siteId,
                        title: Text(s.name),
                        subtitle: Text(s.addressLine),
                      ),
                  ],
                ),
              ),
            if (exceedsLimit)
              Text(
                'Địa điểm vượt bán kính giao của trại.',
                style: TextStyle(color: palette.danger),
              )
            else if (longDistance)
              CheckboxListTile(
                contentPadding: EdgeInsets.zero,
                value: _acceptFreshnessRisk,
                onChanged: (v) =>
                    setState(() => _acceptFreshnessRisk = v ?? false),
                title: Text(
                  'Xác nhận giao xa ${(_area!.distanceKm ?? 0).toStringAsFixed(1)} km (>50 km)',
                  style: const TextStyle(fontSize: 13.5),
                ),
              ),
            if (_error != null) ...[
              const SizedBox(height: 8),
              Text(_error!, style: TextStyle(color: palette.danger)),
            ],
            const SizedBox(height: 12),
            BrandPillButton(
              label: _busy
                  ? 'Đang tạo đơn…'
                  : 'Xác nhận mua ${formatVnd(expectedTotal)}',
              icon: Icons.local_offer_rounded,
              busy: _busy,
              onPressed: canSubmit ? () => _submit(chosen, expectedTotal) : null,
            ),
          ],
        ),
      ),
    );
  }
}
