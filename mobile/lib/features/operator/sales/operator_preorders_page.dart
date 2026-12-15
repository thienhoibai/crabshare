import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_models.dart';
import '../data/operator_repository.dart';

/// Màn Đơn đặt trước & Báo giá giao ngoài bán kính của Hộ nuôi (`/o/preorders`).
class OperatorPreordersPage extends ConsumerStatefulWidget {
  const OperatorPreordersPage({super.key});

  @override
  ConsumerState<OperatorPreordersPage> createState() => _OperatorPreordersPageState();
}

class _OperatorPreordersPageState extends ConsumerState<OperatorPreordersPage> {
  static const _holdingStatuses = {'Deposited', 'Confirmed', 'Delivering'};
  static const _allStatuses = [
    '',
    'PendingDeposit',
    'Deposited',
    'Confirmed',
    'Delivering',
    'Delivered',
    'Completed',
    'CancelRequested',
    'Cancelled',
    'Forfeited',
    'Refunded',
  ];

  String _batchCode = '';
  String _status = '';
  int _page = 1;
  Paged<OperatorPreorderItem>? _orders;
  bool _loading = true;
  Object? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load({int? page}) async {
    final target = page ?? _page;
    setState(() {
      _loading = _orders == null;
      _error = null;
      _page = target;
    });
    try {
      final res = await ref.read(operatorExtendedRepositoryProvider).preorders(batchCode: _batchCode, page: target, pageSize: 50);
      ref.invalidate(operatorQuotesProvider);
      if (!mounted) return;
      setState(() {
        _orders = res;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e;
        _loading = false;
      });
    }
  }

  Future<void> _decideQuote(DeliveryQuoteRequestItem quote, {required bool accept}) async {
    final termsCtrl = TextEditingController(text: accept ? 'Giao xe lạnh đóng thùng xốp, nhận trong ngày' : '');
    final feeCtrls = <int, TextEditingController>{
      for (final t in quote.tranches) t.seq: TextEditingController(text: '0'),
    };
    var busy = false;
    String? err;

    final sent = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text(accept ? 'Báo điều kiện & phụ phí' : 'Từ chối giao xa', style: Theme.of(ctx).textTheme.titleLarge),
                  Text('Lô ${quote.batchCode} · ${quote.distanceKm} km', style: Theme.of(ctx).textTheme.bodySmall),
                  const SizedBox(height: 6),
                  Text(quote.deliveryAddress, style: Theme.of(ctx).textTheme.bodySmall),
                  const SizedBox(height: 12),
                  TextField(
                    controller: termsCtrl,
                    maxLines: 3,
                    maxLength: 500,
                    decoration: InputDecoration(
                      labelText: accept ? 'Điều kiện giao ngoài bán kính' : 'Lý do từ chối',
                    ),
                    onChanged: (_) => setModal(() {}),
                  ),
                  if (accept)
                    for (final t in quote.tranches) ...[
                      const SizedBox(height: 8),
                      TextField(
                        controller: feeCtrls[t.seq],
                        keyboardType: TextInputType.number,
                        decoration: InputDecoration(
                          labelText: 'Phụ phí đợt ${t.seq}${t.dueDate != null ? ' (giao ${formatDate(t.dueDate!)})' : ''}',
                          suffixText: 'đ',
                        ),
                      ),
                    ],
                  if (err != null) ...[
                    const SizedBox(height: 8),
                    Text(err!, style: const TextStyle(color: AppColors.danger)),
                  ],
                  const SizedBox(height: 12),
                  FilledButton(
                    style: accept ? null : FilledButton.styleFrom(backgroundColor: AppColors.danger),
                    onPressed: busy || termsCtrl.text.trim().length < 3
                        ? null
                        : () async {
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).decideDeliveryQuote(
                                quote.quoteId,
                                accept: accept,
                                terms: termsCtrl.text.trim(),
                                fees: accept
                                    ? [
                                        for (final t in quote.tranches)
                                          (seq: t.seq, deliveryFee: int.tryParse(feeCtrls[t.seq]?.text.trim() ?? '0') ?? 0),
                                      ]
                                    : null,
                              );
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang gửi…' : (accept ? 'Gửi điều kiện & phụ phí' : 'Xác nhận từ chối')),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
    termsCtrl.dispose();
    for (final c in feeCtrls.values) {
      c.dispose();
    }
    if (sent == true) {
      ref.invalidate(operatorQuotesProvider);
      if (mounted) showAppToast(context, accept ? 'Đã báo điều kiện & phụ phí giao xa.' : 'Đã từ chối yêu cầu giao xa.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final batches = ref.watch(operatorBatchesProvider).value ?? const <FarmBatch>[];
    final quotes = [
      for (final q in ref.watch(operatorQuotesProvider).value ?? const <DeliveryQuoteRequestItem>[])
        if (_batchCode.isEmpty || q.batchCode == _batchCode) q,
    ];
    final pageData = _orders;
    final rows = [
      for (final o in pageData?.items ?? const <OperatorPreorderItem>[])
        if (_status.isEmpty || o.status == _status) o,
    ];
    final active = [for (final o in pageData?.items ?? const <OperatorPreorderItem>[]) if (_holdingStatuses.contains(o.status)) o];

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: () => _load(page: 1),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Đơn đặt trước'),
              if (quotes.isNotEmpty) ...[
                const SectionHeader(title: 'Yêu cầu giao ngoài bán kính'),
                for (final q in quotes) ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text('Lô ${q.batchCode} · ${q.distanceKm} km', style: Theme.of(context).textTheme.titleMedium)),
                            InfoChip(
                              label: q.status == 'Requested' ? 'Chờ báo phí' : 'Đã báo ${formatVnd(q.totalDeliveryFee ?? 0)}',
                              background: palette.accentSoft,
                              foreground: palette.accentText,
                            ),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text(q.deliveryAddress, style: Theme.of(context).textTheme.bodySmall),
                        Text('${q.tranches.length} đợt giao', style: Theme.of(context).textTheme.bodySmall),
                        if (q.status == 'Requested') ...[
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: FilledButton(
                                  onPressed: () => _decideQuote(q, accept: true),
                                  child: const Text('Báo phí'),
                                ),
                              ),
                              const SizedBox(width: 8),
                              Expanded(
                                child: OutlinedButton(
                                  onPressed: () => _decideQuote(q, accept: false),
                                  child: const Text('Từ chối'),
                                ),
                              ),
                            ],
                          ),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 10),
                ],
              ],
              const SizedBox(height: 10),
              if (pageData != null)
                FactGrid(
                  facts: [
                    Fact('Tổng đơn', '${pageData.total}'),
                    Fact('Đang giữ hàng', '${active.length} đơn', color: palette.info),
                    Fact('Số con giữ', '${active.fold<int>(0, (n, o) => n + o.convertedCrabs)} con'),
                    Fact('Ước tính', formatVnd(active.fold<int>(0, (n, o) => n + o.estimatedValue))),
                  ],
                ),
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: DropdownButtonFormField<String>(
                      initialValue: _batchCode,
                      decoration: const InputDecoration(labelText: 'Lô'),
                      items: [
                        const DropdownMenuItem(value: '', child: Text('Tất cả Lô')),
                        for (final b in batches) DropdownMenuItem(value: b.code, child: Text(b.code)),
                      ],
                      onChanged: (v) {
                        _batchCode = v ?? '';
                        _load(page: 1);
                      },
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: DropdownButtonFormField<String>(
                      initialValue: _status,
                      decoration: const InputDecoration(labelText: 'Trạng thái'),
                      items: [
                        for (final s in _allStatuses)
                          DropdownMenuItem(value: s, child: Text(s.isEmpty ? 'Tất cả' : statusLabel('order', s), overflow: TextOverflow.ellipsis)),
                      ],
                      onChanged: (v) => setState(() => _status = v ?? ''),
                    ),
                  ),
                ],
              ),
              const SizedBox(height: 14),
              if (_loading)
                const LoadingSkeleton(rows: 3)
              else if (_error != null)
                ErrorView(message: apiErrorMessage(_error!), onRetry: () => _load(page: 1))
              else if (rows.isEmpty)
                const EmptyState(icon: Icons.shopping_bag_outlined, title: 'Chưa có đơn đặt trước nào khớp bộ lọc')
              else
                for (final o in rows) ...[
                  AppCard(
                    onTap: () => context.push(Routes.operatorBatch(o.batchCode)),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text(o.orderNo, style: Theme.of(context).textTheme.titleMedium)),
                            StatusPill(kind: 'order', value: o.status),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text('Lô ${o.batchCode}${o.customerName.isNotEmpty ? ' · ${o.customerName}' : ''}', style: Theme.of(context).textTheme.bodySmall),
                        const SizedBox(height: 6),
                        Row(
                          children: [
                            Expanded(child: Text('${o.convertedCrabs} con quy đổi', style: const TextStyle(fontWeight: FontWeight.w600))),
                            Text(formatVnd(o.estimatedValue), style: TextStyle(fontWeight: FontWeight.w700, color: palette.accentText)),
                          ],
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 10),
                ],
              if (pageData != null && pageData.total > pageData.pageSize) ...[
                Row(
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    OutlinedButton(onPressed: _page <= 1 ? null : () => _load(page: _page - 1), child: const Text('Trước')),
                    Padding(padding: const EdgeInsets.symmetric(horizontal: 12), child: Text('Trang $_page')),
                    OutlinedButton(
                      onPressed: _page * pageData.pageSize >= pageData.total ? null : () => _load(page: _page + 1),
                      child: const Text('Sau'),
                    ),
                  ],
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
