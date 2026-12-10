import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../investor/notifications/notification_repository.dart';
import '../data/customer_models.dart';
import '../data/customer_providers.dart';
import '../widgets/customer_parts.dart';

/// Thông báo & Việc cần làm của Khách hàng (`/c/notifications`).
class CustomerNotificationsPage extends ConsumerWidget {
  const CustomerNotificationsPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final palette = AppPalette.of(context);
    final user = ref.watch(sessionProvider).user;
    final ordersAsync = ref.watch(myOrdersProvider);
    final shipments = ref.watch(myShipmentsProvider).value ?? const <Shipment>[];
    final invNotis = (user?.isInvestor ?? false)
        ? ref.watch(investorNotificationsProvider).value ?? const <NotificationEvent>[]
        : const <NotificationEvent>[];

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<Paged<Preorder>>(
          value: ordersAsync,
          onRefresh: () async {
            if (user?.isInvestor ?? false) {
              ref.invalidate(investorNotificationsProvider);
            }
            await refreshMyOrders(ref);
          },
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Thông báo đơn hàng'),
          ),
          data: (page) {
            final todos = <Widget>[
              for (final o in page.items)
                if (o.status == 'PendingDeposit')
                  ActionRow(
                    icon: Icons.account_balance_wallet_outlined,
                    tone: palette.warning,
                    title: 'Đặt cọc ${formatVnd(o.depositAmount)}',
                    subtitle: [
                      'Đơn ${o.orderNo}',
                      if (o.holdExpiresAt != null)
                        'giữ đơn ${formatDueIn(o.holdExpiresAt!)}',
                    ].join(' · '),
                    onTap: () => context.push(Routes.customerOrder(o.orderNo)),
                  ),
              for (final s in shipments)
                if (s.stage == ShipmentStage.accept)
                  ActionRow(
                    icon: Icons.fact_check_outlined,
                    title: 'Nghiệm thu đợt ${s.trancheSeq}',
                    subtitle: 'Đơn ${s.orderNo} · ${crabsAndKg(s.crabs, s.kg)}',
                    onTap: () => context.push(Routes.customerOrder(s.orderNo)),
                  ),
              for (final s in shipments)
                if (s.stage == ShipmentStage.pay)
                  ActionRow(
                    icon: Icons.payments_outlined,
                    tone: palette.danger,
                    title:
                        'Còn phải trả ${formatVnd(s.acceptance?.balanceDue ?? 0)}',
                    subtitle: [
                      'Đơn ${s.orderNo}',
                      if (s.acceptance?.balanceDueAt != null)
                        formatDueIn(s.acceptance!.balanceDueAt!),
                    ].join(' · '),
                    onTap: () => context.push(Routes.customerOrder(s.orderNo)),
                  ),
            ];

            return ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
              children: [
                const SubPageHeader(title: 'Thông báo đơn hàng'),
                const SizedBox(height: 12),
                if (todos.isEmpty && invNotis.isEmpty)
                  const EmptyState(
                    icon: Icons.notifications_none_rounded,
                    title: 'Không có thông báo mới',
                    message: 'Mọi đơn đặt trước và chuyến giao đều đang ổn định.',
                  )
                else ...[
                  if (todos.isNotEmpty) ...[
                    const SectionHeader(title: 'Việc cần xử lý'),
                    for (final w in todos) ...[w, const SizedBox(height: 10)],
                  ],
                  if (invNotis.isNotEmpty) ...[
                    const SectionHeader(title: 'Thông báo hệ thống'),
                    for (final n in invNotis) ...[
                      AppCard(
                        onTap: !n.canOpenPortfolio || n.batchCode.isEmpty
                            ? null
                            : () => context.push(
                                Routes.portfolioBatch(n.batchCode),
                              ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              n.title,
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                            if (n.body.isNotEmpty) ...[
                              const SizedBox(height: 4),
                              Text(
                                n.body,
                                style: Theme.of(context).textTheme.bodySmall,
                              ),
                            ],
                          ],
                        ),
                      ),
                      const SizedBox(height: 10),
                    ],
                  ],
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}
