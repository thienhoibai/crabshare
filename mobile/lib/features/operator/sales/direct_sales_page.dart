import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/vietqr_sheet.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../measure/work_common.dart';

/// Màn Bán trực tiếp có hoá đơn & Đơn hàng cuối (`/o/batches/:code/sales`).
class DirectSalesPage extends ConsumerStatefulWidget {
  const DirectSalesPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<DirectSalesPage> createState() => _DirectSalesPageState();
}

class _DirectSalesPageState extends ConsumerState<DirectSalesPage> {
  static const _sellingStatuses = {'Sourcing', 'Harvesting', 'Selling', 'Liquidating'};

  List<SellableCrabItem>? _crabs;
  List<DirectSaleItem>? _sales;
  BatchDetailModel? _batch;
  List<String> _forfeited = const [];
  bool _surplusVotePassed = false;
  bool _loading = true;
  Object? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = _crabs == null;
      _error = null;
    });
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (batch, crabs, sales, preorders, decisions) = await (
        repo.batchDetail(widget.batchCode),
        repo.sellableCrabs(widget.batchCode),
        repo.directSales(widget.batchCode),
        repo.preorders(batchCode: widget.batchCode, pageSize: 100),
        repo.decisions(widget.batchCode).catchError((_) => const <OperatorDecisionItem>[]),
      ).wait;
      if (!mounted) return;
      setState(() {
        _batch = batch;
        _crabs = crabs;
        _sales = sales;
        _forfeited = [for (final o in preorders.items) if (o.status == 'Forfeited') o.orderNo];
        _surplusVotePassed = decisions.any((d) => d.kind == 'SurplusSale' && d.status == 'Passed');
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

  Future<void> _openPayment(DirectSaleItem order) async {
    var detail = order;
    if (detail.payment == null) {
      try {
        detail = await ref.read(operatorExtendedRepositoryProvider).directSaleDetail(order.orderNo);
      } catch (e) {
        if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
        return;
      }
    }
    if (!mounted) return;
    final info = detail.payment?.toPaymentRequestInfo(widget.batchCode);
    if (info != null) {
      await showVietQrSheet(context, initial: info, title: 'Thanh toán ${detail.orderNo}');
      await _load();
    } else {
      showAppToast(context, 'Đơn ${detail.orderNo} · ${formatVnd(detail.totalAmount)} · ${statusLabel('order', detail.status)}');
    }
  }

  Future<void> _cancelOrder(DirectSaleItem order) async {
    final ctrl = TextEditingController();
    var busy = false;
    String? err;
    final ok = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(order.isFinalOrder ? 'Bên cam kết không mua' : 'Huỷ đơn ${order.orderNo}', style: Theme.of(ctx).textTheme.titleLarge),
                const SizedBox(height: 6),
                const Text('Hoá đơn và mã chuyển khoản bị huỷ, cua quay về tồn.'),
                const SizedBox(height: 10),
                TextField(
                  controller: ctrl,
                  maxLines: 3,
                  maxLength: 300,
                  decoration: const InputDecoration(labelText: 'Lý do (tối thiểu 3 ký tự)'),
                  onChanged: (_) => setModal(() {}),
                ),
                if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                const SizedBox(height: 10),
                FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: AppColors.danger),
                  onPressed: busy || ctrl.text.trim().length < 3
                      ? null
                      : () async {
                          setModal(() {
                            busy = true;
                            err = null;
                          });
                          try {
                            await ref.read(operatorExtendedRepositoryProvider).cancelDirectSale(order.orderNo, reason: ctrl.text.trim());
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() {
                              busy = false;
                              err = apiErrorMessage(e);
                            });
                          }
                        },
                  child: Text(busy ? 'Đang xử lý…' : 'Xác nhận'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    ctrl.dispose();
    if (ok == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã cập nhật đơn.');
    }
  }

  Future<void> _openInvoicedSale(List<SellableCrabItem> crabs, String? surplusBlocked) async {
    final substandard = [for (final c in crabs) if (c.isSubstandard) c];
    var reason = substandard.isNotEmpty
        ? 'LowGrade'
        : _forfeited.isNotEmpty
        ? 'ForfeitResale'
        : (surplusBlocked == null ? 'Surplus' : 'LowGrade');
    final picked = <String>{};
    final buyerCtrl = TextEditingController();
    final phoneCtrl = TextEditingController();
    final kgCtrl = TextEditingController();
    final priceCtrl = TextEditingController();
    var sourceOrder = _forfeited.length == 1 ? _forfeited.first : '';
    var busy = false;
    String? err;

    final created = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final pool = reason == 'LowGrade' ? substandard : crabs;
          final kg = double.tryParse(kgCtrl.text.trim().replaceAll(',', '.')) ?? 0;
          final price = int.tryParse(priceCtrl.text.trim()) ?? 0;
          final valid = picked.isNotEmpty &&
              buyerCtrl.text.trim().length >= 2 &&
              kg > 0 &&
              price > 0 &&
              (reason != 'ForfeitResale' || sourceOrder.isNotEmpty);
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Lập đơn có hoá đơn · ${widget.batchCode}', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 10),
                    Wrap(
                      spacing: 8,
                      children: [
                        ChoiceChip(
                          label: Text('Dưới chuẩn (${substandard.length})'),
                          selected: reason == 'LowGrade',
                          onSelected: substandard.isEmpty
                              ? null
                              : (_) => setModal(() {
                                    reason = 'LowGrade';
                                    picked.clear();
                                  }),
                        ),
                        ChoiceChip(
                          label: Text('Mất cọc (${_forfeited.length})'),
                          selected: reason == 'ForfeitResale',
                          onSelected: _forfeited.isEmpty
                              ? null
                              : (_) => setModal(() {
                                    reason = 'ForfeitResale';
                                    picked.clear();
                                  }),
                        ),
                        ChoiceChip(
                          label: const Text('Phần dư'),
                          selected: reason == 'Surplus',
                          onSelected: surplusBlocked != null
                              ? null
                              : (_) => setModal(() {
                                    reason = 'Surplus';
                                    picked.clear();
                                  }),
                        ),
                      ],
                    ),
                    if (reason == 'ForfeitResale' && _forfeited.length > 1) ...[
                      const SizedBox(height: 8),
                      DropdownButtonFormField<String>(
                        initialValue: sourceOrder.isEmpty ? null : sourceOrder,
                        decoration: const InputDecoration(labelText: 'Đơn đã mất cọc'),
                        items: [for (final no in _forfeited) DropdownMenuItem(value: no, child: Text(no))],
                        onChanged: (v) => setModal(() => sourceOrder = v ?? ''),
                      ),
                    ],
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        Expanded(child: Text('Chọn cua: ${picked.length}/${pool.length} con', style: const TextStyle(fontWeight: FontWeight.w600))),
                        TextButton(
                          onPressed: () => setModal(() {
                            if (picked.length == pool.length) {
                              picked.clear();
                            } else {
                              picked.addAll(pool.map((e) => e.crabCode));
                            }
                          }),
                          child: Text(picked.length == pool.length ? 'Bỏ chọn' : 'Chọn tất cả'),
                        ),
                      ],
                    ),
                    Wrap(
                      spacing: 6,
                      runSpacing: 6,
                      children: [
                        for (final c in pool.take(24))
                          FilterChip(
                            label: Text('${c.crabCode} (${c.weightG?.round() ?? 0}g)'),
                            selected: picked.contains(c.crabCode),
                            onSelected: (on) => setModal(() {
                              if (on) {
                                picked.add(c.crabCode);
                              } else {
                                picked.remove(c.crabCode);
                              }
                            }),
                          ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    TextField(controller: buyerCtrl, decoration: const InputDecoration(labelText: 'Tên bên mua'), onChanged: (_) => setModal(() {})),
                    const SizedBox(height: 8),
                    TextField(controller: phoneCtrl, keyboardType: TextInputType.phone, decoration: const InputDecoration(labelText: 'SĐT bên mua (tuỳ chọn)')),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        Expanded(child: TextField(controller: kgCtrl, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Khối lượng (kg)'), onChanged: (_) => setModal(() {}))),
                        const SizedBox(width: 10),
                        Expanded(child: TextField(controller: priceCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Giá / kg (đ)'), onChanged: (_) => setModal(() {}))),
                      ],
                    ),
                    if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).createInvoicedSale(
                                  widget.batchCode,
                                  saleReason: reason,
                                  buyerName: buyerCtrl.text.trim(),
                                  buyerPhone: phoneCtrl.text.trim().isEmpty ? null : phoneCtrl.text.trim(),
                                  crabCodes: picked.toList(),
                                  kg: kg,
                                  pricePerKg: price,
                                  sourceOrderNo: reason == 'ForfeitResale' ? sourceOrder : null,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang lập…' : 'Lập đơn có hoá đơn'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    buyerCtrl.dispose();
    phoneCtrl.dispose();
    kgCtrl.dispose();
    priceCtrl.dispose();
    if (created == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã lập đơn có hoá đơn.');
    }
  }

  Future<void> _openFinalOrder(BatchDetailModel batch, List<SellableCrabItem> crabs) async {
    final floor = batch.floorPricePerKg ?? 0;
    final weighedKg = crabs.fold<double>(0, (n, c) => n + (c.weightG ?? 0)) / 1000;
    final kgCtrl = TextEditingController(text: weighedKg > 0 ? weighedKg.toStringAsFixed(2) : '');
    final priceCtrl = TextEditingController(text: floor > 0 ? '$floor' : '');
    var busy = false;
    String? err;

    final created = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final kg = double.tryParse(kgCtrl.text.trim().replaceAll(',', '.')) ?? 0;
          final price = int.tryParse(priceCtrl.text.trim()) ?? 0;
          final below = price > 0 && price < floor;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Đơn hàng cuối · ${batch.offtakeBuyerName ?? ''}', style: Theme.of(ctx).textTheme.titleLarge),
                  Text('${crabs.length} con còn lại · Giá sàn ${formatVnd(floor)}/kg', style: Theme.of(ctx).textTheme.bodySmall),
                  const SizedBox(height: 12),
                  TextField(controller: kgCtrl, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Khối lượng (kg)'), onChanged: (_) => setModal(() {})),
                  const SizedBox(height: 8),
                  TextField(
                    controller: priceCtrl,
                    keyboardType: TextInputType.number,
                    decoration: InputDecoration(labelText: 'Giá mỗi kg (đ)', errorText: below ? 'Không dưới giá sàn ${formatVnd(floor)}' : null),
                    onChanged: (_) => setModal(() {}),
                  ),
                  if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: (kg <= 0 || price <= 0 || below || busy)
                        ? null
                        : () async {
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).createFinalOrder(widget.batchCode, kg: kg, pricePerKg: price);
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang lập…' : 'Lập đơn hàng cuối'),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
    kgCtrl.dispose();
    priceCtrl.dispose();
    if (created == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã lập đơn hàng cuối.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final b = _batch;
    final crabs = _crabs ?? const <SellableCrabItem>[];
    final orders = _sales ?? const <DirectSaleItem>[];
    final substandard = crabs.where((c) => c.isSubstandard).length;
    final collected = orders.where((o) => o.status == 'Completed').fold<int>(0, (n, o) => n + o.totalAmount);

    final finalOrder = orders.where((o) => o.isFinalOrder && o.status != 'Cancelled').firstOrNull;
    final finalDeclined = orders.any((o) => o.isFinalOrder && o.status == 'Cancelled');
    final isP = b?.batchMode == 'P';
    final surplusBlocked = b?.status == 'Liquidating'
        ? null
        : !finalDeclined
        ? 'Bên cam kết chưa từ chối'
        : (isP && !_surplusVotePassed)
        ? 'Cần biểu quyết thông qua'
        : null;
    final canSell = b != null && _sellingStatuses.contains(b.status);
    final canInvoice = canSell && crabs.isNotEmpty && (substandard > 0 || _forfeited.isNotEmpty || surplusBlocked == null);
    final canFinal = b != null && b.status == 'Selling' && b.offtakeBuyerPartyId != null && finalOrder == null && !finalDeclined && crabs.isNotEmpty;

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: _load,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(title: 'Bán trực tiếp · ${widget.batchCode}'),
              const SizedBox(height: 14),
              if (_loading)
                const LoadingSkeleton(rows: 3)
              else if (_error != null)
                ErrorView(message: apiErrorMessage(_error!), onRetry: _load)
              else ...[
                FactGrid(
                  facts: [
                    Fact('Cua còn bán được', '${crabs.length} con', color: palette.info),
                    Fact('Dưới chuẩn', '$substandard con', color: substandard > 0 ? palette.warning : null),
                    Fact('Chờ thu tiền', '${orders.where((o) => o.isPendingPayment).length}'),
                    Fact('Đã thu', formatVnd(collected), color: palette.success),
                  ],
                ),
                if (canInvoice || canFinal) ...[
                  const SizedBox(height: 12),
                  if (canInvoice)
                    FilledButton.icon(
                      onPressed: () => _openInvoicedSale(crabs, surplusBlocked),
                      icon: const Icon(Icons.receipt_long_rounded),
                      label: const Text('Lập đơn có hoá đơn'),
                    ),
                  if (canInvoice && canFinal) const SizedBox(height: 8),
                  if (canFinal)
                    OutlinedButton.icon(
                      onPressed: () => _openFinalOrder(b, crabs),
                      icon: const Icon(Icons.handshake_outlined),
                      label: Text('Đơn hàng cuối (${b.offtakeBuyerName ?? 'Bên cam kết'})'),
                    ),
                ],
                const SectionHeader(title: 'Đơn đã lập'),
                if (orders.isEmpty)
                  const EmptyState(icon: Icons.receipt_long_outlined, title: 'Chưa có đơn bán trực tiếp nào')
                else
                  for (final o in orders) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Row(
                            children: [
                              Expanded(child: Text('${o.orderNo} · ${o.buyerName}', style: Theme.of(context).textTheme.titleMedium)),
                              StatusPill(kind: 'order', value: o.status),
                            ],
                          ),
                          const SizedBox(height: 4),
                          Text(
                            '${statusLabel(o.saleReason != null ? 'saleReason' : 'orderType', o.saleReason ?? o.orderType)} · ${o.crabs} con · ${formatNumber(o.kg, 'kg')}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 6),
                          Row(
                            children: [
                              Expanded(child: Text(formatVnd(o.totalAmount), style: TextStyle(fontWeight: FontWeight.w800, color: palette.accentText))),
                              if (o.placedAt != null) Text(formatDate(o.placedAt!), style: Theme.of(context).textTheme.bodySmall),
                            ],
                          ),
                          const SizedBox(height: 10),
                          Row(
                            children: [
                              Expanded(
                                child: OutlinedButton.icon(
                                  onPressed: () => _openPayment(o),
                                  icon: const Icon(Icons.qr_code_2_rounded, size: 18),
                                  label: Text(o.isPendingPayment ? 'Mã thanh toán' : 'Xem đơn'),
                                ),
                              ),
                              if (o.isPendingPayment) ...[
                                const SizedBox(width: 8),
                                OutlinedButton(
                                  style: OutlinedButton.styleFrom(foregroundColor: palette.danger),
                                  onPressed: () => _cancelOrder(o),
                                  child: Text(o.isFinalOrder ? 'Không mua' : 'Huỷ'),
                                ),
                              ],
                            ],
                          ),
                        ],
                      ),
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
