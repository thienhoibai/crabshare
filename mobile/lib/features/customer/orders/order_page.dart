import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../customer_routes.dart';
import '../data/customer_models.dart';
import '../data/customer_providers.dart';
import '../preorder/tranche_editor_sheet.dart';
import 'order_actions.dart';
import 'order_more.dart';
import 'order_rating.dart';

/// Màn một đơn đặt trước. Đầu màn là việc khách cần làm ngay (chuyển cọc, xác nhận nghiệm thu, trả phần còn lại),
/// rồi bốn con số, quy cách đã đặt và các đợt giao; hoá đơn, khiếu nại đã gửi và huỷ đơn nằm trong "Xem thêm".
class CustomerOrderPage extends ConsumerWidget {
  const CustomerOrderPage({super.key, required this.orderNo});
  final String orderNo;

  Future<void> _refresh(WidgetRef ref) {
    ref.invalidate(orderDeliveriesProvider(orderNo));
    ref.invalidate(orderClaimsProvider(orderNo));
    return ref.refresh(orderProvider(orderNo).future);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      body: SafeArea(
        child: AsyncContent<Preorder>(
          value: ref.watch(orderProvider(orderNo)),
          onRefresh: () => _refresh(ref),
          header: Padding(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Đơn $orderNo'),
          ),
          data: (o) => _OrderBody(order: o),
        ),
      ),
    );
  }
}

class _OrderBody extends ConsumerWidget {
  const _OrderBody({required this.order});
  final Preorder order;

  static const _depositInUse = {'Deposited', 'Confirmed', 'Delivering', 'Delivered', 'Completed'};

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final o = order;
    final d = ref.watch(orderDeliveriesProvider(o.orderNo)).value;
    final shipments = d?.shipments ?? const <Shipment>[];
    final known = ref.watch(orderClaimsProvider(o.orderNo)).value ?? const <Claim>[];
    final canClaim = shipments.any((s) => s.inReturnWindow() && !known.any((c) => c.shipmentNo == s.shipmentNo));
    final note = switch (o.status) {
      'Forfeited' => 'Đơn đã mất cọc.${o.cancelReason == null ? '' : ' ${o.cancelReason}'}',
      'CancelRequested' => 'Đã xin huỷ. Tiền cọc được giữ tới khi Lô đóng gọi vốn.',
      _ => o.cancelReason == null ? null : 'Lý do đóng đơn: ${o.cancelReason}',
    };

    return ListView(
      physics: const AlwaysScrollableScrollPhysics(),
      padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
      children: [
        SubPageHeader(title: 'Đơn ${o.orderNo}'),
        const SizedBox(height: 12),
        Row(
          children: [
            StatusPill(kind: 'order', value: o.status),
            if (o.isPrepaidResale) ...[
              const SizedBox(width: 8),
              InfoChip(
                label: 'Mua lại -20%',
                background: AppPalette.of(context).accentSoft,
                foreground: AppPalette.of(context).accentText,
              ),
            ],
            const SizedBox(width: 8),
            Flexible(
              child: GestureDetector(
                onTap: () => context.push(Routes.batch(o.batchCode)),
                child: InfoChip(
                  icon: Icons.grid_view_rounded,
                  label: 'Lô ${o.batchTitle ?? o.batchCode}',
                ),
              ),
            ),
          ],
        ),
        if (o.isCancellable && o.cancellationClosesAt != null) ...[
          const SizedBox(height: 10),
          InfoChip(
            icon: Icons.schedule_rounded,
            label:
                'Hạn xin huỷ: ${formatDueIn(o.cancellationClosesAt!)}${o.cancellationDepositLoss != null && o.cancellationDepositLoss! > 0 ? ' · Mất cọc ${formatVnd(o.cancellationDepositLoss!)}' : ''}',
            background: AppPalette.of(context).warning.withValues(alpha: 0.12),
            foreground: AppPalette.of(context).warning,
          ),
        ],
        if (note != null) ...[
          const SizedBox(height: 10),
          Text(note, style: TextStyle(color: o.status == 'Forfeited' ? AppColors.danger : AppColors.inkMuted)),
        ],
        if (o.outsideRadius) ...[
          const SizedBox(height: 10),
          AppCard(
            color: AppPalette.of(context).info.withValues(alpha: 0.08),
            borderColor: AppPalette.of(context).info.withValues(alpha: 0.3),
            child: Text(
              [
                'Đơn giao ngoài bán kính${o.deliveryDistanceKm != null ? ' (${o.deliveryDistanceKm!.toStringAsFixed(1)} km)' : ''}.',
                if ((o.deliveryTerms ?? '').isNotEmpty) o.deliveryTerms!,
                if (o.deliveryFeeTotal != null) 'Phụ phí giao xa: ${formatVnd(o.deliveryFeeTotal!)}.',
                if (o.qualityWaiverAccepted) 'Đã cam kết miễn trừ khiếu nại cua yếu, chết hoặc giao trễ do vận chuyển xa.',
              ].join(' '),
              style: TextStyle(fontSize: 13, color: AppPalette.of(context).info),
            ),
          ),
        ],
        const SizedBox(height: 14),
        OrderActions(order: o),
        FactGrid(
          facts: [
            Fact('Số lượng', '${o.convertedCrabs} con'),
            Fact('Giá trị ước tính', formatVnd(o.estimatedValue)),
            Fact('Tiền cọc', formatVnd(o.depositAmount)),
            if (d != null && d.depositApplied > 0 && _depositInUse.contains(o.status))
              Fact('Cọc chưa dùng', formatVnd(d.depositCredit))
            else
              Fact('Đợt giao', '${o.tranches.length} đợt'),
          ],
        ),
        const SectionHeader(title: 'Quy cách đã đặt'),
        AppCard(
          child: Column(
            children: [
              for (final l in o.lines) _LineRow(line: l),
            ],
          ),
        ),
        if (o.tranches.isNotEmpty) ...[
          SectionHeader(
            title: 'Đợt giao',
            actionLabel: o.canResplit ? 'Chia lại' : null,
            onAction: o.canResplit
                ? () async {
                    final splitLines = [
                      for (final l in o.lines)
                        SplitLineSpec(
                          specCode: l.specCode,
                          specName: l.specName,
                          mode: l.mode,
                          qty: (l.mode == 'ByKg' ? l.qtyKg : l.qtyCrabs?.toDouble()) ?? 0,
                        ),
                    ];
                    final initial = [
                      for (final t in o.tranches)
                        TrancheDraft(
                          dueDate: t.dueDate,
                          qty: {
                            for (final l in t.lines)
                              l.specCode: l.qtyKg ?? (l.qtyCrabs?.toDouble() ?? 0),
                          },
                        ),
                    ];
                    final next = await showTrancheEditorSheet(
                      context,
                      lines: splitLines,
                      initial: initial,
                      title: 'Chia lại đợt giao',
                      confirmLabel: 'Lưu các đợt giao',
                    );
                    if (next == null || !context.mounted) return;
                    try {
                      await ref
                          .read(customerRepositoryProvider)
                          .updateTranches(o.orderNo, toTrancheRequests(splitLines, next));
                      ref.invalidate(orderProvider(o.orderNo));
                      ref.invalidate(myOrdersProvider);
                      if (context.mounted) showAppToast(context, 'Đã cập nhật các đợt giao.');
                    } catch (e) {
                      if (context.mounted) showAppToast(context, apiErrorMessage(e), error: true);
                    }
                  }
                : null,
          ),
          AppCard(
            child: Column(
              children: [
                for (final t in o.tranches)
                  _TrancheRow(tranche: t, order: o, shipment: shipments.where((s) => s.trancheSeq == t.seq).lastOrNull),
              ],
            ),
          ),
        ],
        if (canClaim) ...[
          const SizedBox(height: 14),
          AddBar(label: 'Báo vấn đề về hàng đã nhận', onTap: () => context.push(CustomerRoutes.claimNew(o.orderNo))),
        ],
        if (o.isDelivered) ...[const SizedBox(height: 14), OrderRatingCard(orderNo: o.orderNo)],
        const SizedBox(height: 8),
        OrderMore(order: o),
      ],
    );
  }
}

class _LineRow extends StatelessWidget {
  const _LineRow({required this.line});
  final PreorderLine line;

  @override
  Widget build(BuildContext context) {
    final l = line;
    final small = Theme.of(context).textTheme.bodySmall;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Expanded(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(l.specName, style: const TextStyle(fontWeight: FontWeight.w700)),
                Text('${formatVnd(l.pricePerKg)} / kg', style: small),
              ],
            ),
          ),
          const SizedBox(width: 10),
          Column(
            crossAxisAlignment: CrossAxisAlignment.end,
            children: [
              Text(l.quantity, style: const TextStyle(fontWeight: FontWeight.w700)),
              Text('khoảng ${formatVnd(l.estimatedValue)}', style: small),
            ],
          ),
        ],
      ),
    );
  }
}

/// Một đợt giao của đơn: ngày hẹn, số lượng theo quy cách, trạng thái và tình hình chuyến giao của đợt.
class _TrancheRow extends StatelessWidget {
  const _TrancheRow({required this.tranche, required this.order, required this.shipment});
  final OrderTranche tranche;
  final Preorder order;
  final Shipment? shipment;

  String? get _shipmentNote {
    final s = shipment;
    if (s == null) return null;
    return switch (s.stage) {
      ShipmentStage.scheduled => s.scheduledAt == null ? null : 'Hẹn giao ${formatDayTime(s.scheduledAt!)}',
      ShipmentStage.transit => s.dispatchedAt == null ? 'Đang giao' : 'Đang giao, xuất lúc ${formatDayTime(s.dispatchedAt!)}',
      ShipmentStage.accept => 'Chờ bạn xác nhận nghiệm thu',
      ShipmentStage.pay || ShipmentStage.done => 'Đã nghiệm thu ${crabsAndKg(s.crabs, s.kg)}',
      ShipmentStage.closed => statusLabel('shipment', s.status),
    };
  }

  @override
  Widget build(BuildContext context) {
    final t = tranche;
    final note = _shipmentNote;
    final small = Theme.of(context).textTheme.bodySmall;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  ['Đợt ${t.seq}', if (t.dueDate != null) formatDate(t.dueDate!)].join(' · '),
                  style: const TextStyle(fontWeight: FontWeight.w700),
                ),
              ),
              StatusPill(kind: 'deliveryTranche', value: t.status),
            ],
          ),
          const SizedBox(height: 2),
          for (final l in t.lines) Text('${order.specName(l.specCode)}: ${l.quantity}', style: small),
          if (note != null)
            Padding(
              padding: const EdgeInsets.only(top: 2),
              child: Text(note, style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600, color: AppColors.accentText)),
            ),
          if (t.hasPendingSchedule) _PendingScheduleBanner(tranche: t, orderNo: order.orderNo),
        ],
      ),
    );
  }
}

class _PendingScheduleBanner extends ConsumerStatefulWidget {
  const _PendingScheduleBanner({required this.tranche, required this.orderNo});
  final OrderTranche tranche;
  final String orderNo;

  @override
  ConsumerState<_PendingScheduleBanner> createState() => _PendingScheduleBannerState();
}

class _PendingScheduleBannerState extends ConsumerState<_PendingScheduleBanner> {
  bool _busy = false;

  Future<void> _reply(bool accept) async {
    setState(() => _busy = true);
    try {
      await ref.read(customerRepositoryProvider).replyTrancheSchedule(
        widget.tranche.trancheId,
        widget.tranche.scheduleVersion!,
        accept,
      );
      ref.invalidate(orderProvider(widget.orderNo));
      ref.invalidate(myOrdersProvider);
      if (mounted) {
        showAppToast(context, accept ? 'Đã đồng ý dời lịch giao.' : 'Đã từ chối dời lịch giao.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final t = widget.tranche;
    return Container(
      margin: const EdgeInsets.only(top: 8),
      padding: const EdgeInsets.all(10),
      decoration: BoxDecoration(
        color: palette.warning.withValues(alpha: 0.1),
        borderRadius: BorderRadius.circular(12),
        border: Border.all(color: palette.warning.withValues(alpha: 0.32)),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Hộ nuôi đề nghị giao lúc ${formatDayTime(t.proposedAt!)}',
            style: TextStyle(fontWeight: FontWeight.w700, fontSize: 13, color: palette.ink),
          ),
          if ((t.scheduleReason ?? '').isNotEmpty) ...[
            const SizedBox(height: 2),
            Text('Lý do: ${t.scheduleReason}', style: Theme.of(context).textTheme.bodySmall),
          ],
          if ((t.scheduleRefund ?? 0) > 0) ...[
            const SizedBox(height: 2),
            Text('Hoàn cọc nếu từ chối: ${formatVnd(t.scheduleRefund!)}', style: Theme.of(context).textTheme.bodySmall),
          ],
          const SizedBox(height: 8),
          Row(
            children: [
              Expanded(
                child: OutlinedButton(
                  onPressed: _busy ? null : () => _reply(false),
                  child: const Text('Từ chối'),
                ),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: palette.accent),
                  onPressed: _busy ? null : () => _reply(true),
                  child: const Text('Đồng ý'),
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
}
