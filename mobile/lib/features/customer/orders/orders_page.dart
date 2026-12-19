import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/nav_shell.dart';
import '../data/customer_models.dart';
import '../data/customer_providers.dart';
import '../widgets/customer_parts.dart';

/// Tab "Đơn": việc cần làm trước (đặt cọc, xác nhận nghiệm thu, trả phần còn lại), rồi các đơn của tôi.
/// Nhà đầu tư xem đơn bao tiêu ở khu nhà đầu tư, nên ở đây chỉ còn đơn mua trực tiếp.
class CustomerOrdersPage extends ConsumerWidget {
  const CustomerOrdersPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final investor = ref.watch(sessionProvider.select((s) => s.user?.isInvestor ?? false));
    final header = Row(
      children: [
        Expanded(
          child: Text('Đơn của tôi', style: Theme.of(context).textTheme.headlineMedium),
        ),
        CircleIconButton(
          icon: Icons.location_on_outlined,
          onTap: () => context.push(Routes.sites),
        ),
        const SizedBox(width: 8),
        CircleIconButton(
          icon: Icons.notifications_none_rounded,
          onTap: () => context.push(Routes.customerNotifications),
        ),
      ],
    );
    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: AsyncContent<Paged<Preorder>>(
          value: ref.watch(myOrdersProvider),
          onRefresh: () => refreshMyOrders(ref),
          header: Padding(padding: const EdgeInsets.fromLTRB(20, 12, 20, 0), child: header),
          data: (page) {
            final orders = [for (final o in page.items) if (!investor || o.isPrepaidResale) o];
            return ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(20, 12, 20, kNavBarClearance),
              children: [
                header,
                if (orders.isEmpty) ...[
                  const EmptyState(icon: Icons.receipt_long_outlined, title: 'Bạn chưa có đơn hàng nào'),
                  FilledButton(onPressed: () => context.go(Routes.customerResales), child: const Text('Xem cua đang bán')),
                ] else ...[
                  const SizedBox(height: 12),
                  OrderList(orders: orders),
                  if (page.total > page.items.length)
                    Padding(
                      padding: const EdgeInsets.only(top: 4),
                      child: Text(
                        'Đang hiện ${page.items.length} đơn mới nhất trong ${page.total} đơn.',
                        textAlign: TextAlign.center,
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                    ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}

/// Việc cần làm, đơn đang mở và phần gấp lại của đơn đã xong. Dùng chung với màn Bao tiêu của nhà đầu tư.
class OrderList extends StatelessWidget {
  const OrderList({super.key, required this.orders});
  final List<Preorder> orders;

  @override
  Widget build(BuildContext context) {
    final open = [for (final o in orders) if (o.isOpen) o];
    final closed = [for (final o in orders) if (!o.isOpen) o];
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        _Todo(orders: orders),
        const SizedBox(height: 14),
        for (final o in open) ...[_OrderCard(order: o), const SizedBox(height: 10)],
        if (closed.isNotEmpty)
          MoreSection(
            label: 'Đơn đã xong (${closed.length})',
            initiallyOpen: open.isEmpty,
            children: [
              for (final o in closed) ...[_OrderCard(order: o), const SizedBox(height: 10)],
            ],
          ),
      ],
    );
  }
}

/// Việc khách cần làm ngay, lấy từ đơn chờ cọc và chuyến giao của các đơn đang giao.
class _Todo extends ConsumerWidget {
  const _Todo({required this.orders});
  final List<Preorder> orders;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final shipments = ref.watch(myShipmentsProvider);
    final mine = {for (final o in orders) o.orderNo};
    final list = [for (final s in shipments.value ?? const <Shipment>[]) if (mine.contains(s.orderNo)) s];
    void open(String orderNo) => context.push(Routes.customerOrder(orderNo));

    final rows = <Widget>[
      for (final o in orders)
        if (o.status == 'PendingDeposit')
          ActionRow(
            icon: Icons.account_balance_wallet_outlined,
            tone: AppColors.warning,
            title: 'Đặt cọc ${formatVnd(o.depositAmount)}',
            subtitle: [
              'Đơn ${o.orderNo}',
              if (o.holdExpiresAt != null) 'giữ đơn ${formatDueIn(o.holdExpiresAt!)}',
            ].join(' · '),
            onTap: () => open(o.orderNo),
          ),
      for (final s in list)
        if (s.stage == ShipmentStage.accept)
          ActionRow(
            icon: Icons.fact_check_outlined,
            title: 'Nghiệm thu đợt ${s.trancheSeq}',
            subtitle: 'Đơn ${s.orderNo} · ${crabsAndKg(s.crabs, s.kg)}',
            onTap: () => open(s.orderNo),
          ),
      for (final s in list)
        if (s.stage == ShipmentStage.pay)
          ActionRow(
            icon: Icons.payments_outlined,
            tone: AppColors.danger,
            title: 'Còn phải trả ${formatVnd(s.acceptance?.balanceDue ?? 0)}',
            subtitle: [
              'Đơn ${s.orderNo}',
              if (s.acceptance?.balanceDueAt != null) formatDueIn(s.acceptance!.balanceDueAt!),
            ].join(' · '),
            onTap: () => open(s.orderNo),
          ),
    ];
    final failed = shipments.hasError && !shipments.isLoading;
    if (rows.isEmpty && !failed) return const SizedBox.shrink();

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        SectionHeader(title: 'Cần làm', actionLabel: rows.isEmpty ? null : '${rows.length}'),
        for (final row in rows) ...[row, const SizedBox(height: 10)],
        if (failed)
          Row(
            children: [
              Expanded(child: Text('Chưa tải được chuyến giao.', style: Theme.of(context).textTheme.bodySmall)),
              TextButton(onPressed: () => ref.invalidate(orderDeliveriesProvider), child: const Text('Thử lại')),
            ],
          ),
      ],
    );
  }
}

class _OrderCard extends StatelessWidget {
  const _OrderCard({required this.order});
  final Preorder order;

  String get _purchaseTitle {
    if (order.lines.isEmpty) return '${order.convertedCrabs} con';
    final first = order.lines.first;
    final extra = order.lines.length > 1 ? ' +${order.lines.length - 1}' : '';
    return '${first.specName} · ${first.quantity}$extra';
  }

  String get _depositHeading => switch (order.depositState) {
    'Pending' => 'Cọc chờ chuyển',
    'Held' => 'Cọc đang giữ',
    'Applied' => 'Cọc đã khấu trừ',
    'Forfeited' => 'Cọc đã mất',
    'Refunded' => 'Cọc đã hoàn',
    _ => 'Tiền cọc',
  };

  @override
  Widget build(BuildContext context) {
    final o = order;
    final palette = AppPalette.of(context);
    final text = Theme.of(context).textTheme;
    final next = o.nextTranche;
    final trancheText = next == null
        ? '${o.tranches.length} đợt'
        : next.dueDate == null
        ? 'Đợt ${next.seq}'
        : 'Đợt ${next.seq} (${formatDayMonth(next.dueDate!)})';

    return AppCard(
      onTap: () => context.push(Routes.customerOrder(o.orderNo)),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  _purchaseTitle,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: text.titleMedium,
                ),
              ),
              if (o.isPrepaidResale)
                InfoChip(
                  label: 'Mua lại -20%',
                  background: palette.accentSoft,
                  foreground: palette.accentText,
                ),
            ],
          ),
          const SizedBox(height: 4),
          Text(
            'Lô ${o.batchTitle ?? o.batchCode}',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(fontSize: 13.5, fontWeight: FontWeight.w600),
          ),
          const SizedBox(height: 2),
          Text(
            'Giao tới ${o.deliveryAddress}',
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: text.bodySmall,
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              StatusPill(kind: 'order', value: o.status),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  'Mã đơn ${o.orderNo}',
                  textAlign: TextAlign.end,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: text.bodySmall?.copyWith(fontFeatures: const [FontFeature.tabularFigures()]),
                ),
              ),
            ],
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: _CardMetric(
                  label: 'Tạm tính',
                  value: formatVnd(o.estimatedValue),
                ),
              ),
              Expanded(
                child: _CardMetric(
                  label: _depositHeading,
                  value: formatVnd(o.depositAmount),
                ),
              ),
              Expanded(
                child: _CardMetric(
                  label: 'Giao hàng',
                  value: trancheText,
                  alignEnd: true,
                ),
              ),
            ],
          ),
        ],
      ),
    );
  }
}

class _CardMetric extends StatelessWidget {
  const _CardMetric({
    required this.label,
    required this.value,
    this.alignEnd = false,
  });

  final String label;
  final String value;
  final bool alignEnd;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return Column(
      crossAxisAlignment:
          alignEnd ? CrossAxisAlignment.end : CrossAxisAlignment.start,
      children: [
        Text(
          label,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(fontSize: 11.5, color: palette.inkMuted),
        ),
        const SizedBox(height: 2),
        Text(
          value,
          maxLines: 1,
          overflow: TextOverflow.ellipsis,
          style: TextStyle(
            fontSize: 13,
            fontWeight: FontWeight.w700,
            color: palette.ink,
            fontFeatures: const [FontFeature.tabularFigures()],
          ),
        ),
      ],
    );
  }
}
