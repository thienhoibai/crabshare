import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../customer/data/customer_models.dart';
import '../../customer/data/customer_providers.dart';
import '../../customer/orders/orders_page.dart';
import '../data/batch_repository.dart';
import '../data/portfolio_repository.dart';
import '../widgets/investor_ui.dart';

/// Nhà đầu tư đặt mua trước cua của chính Lô mình đã góp vốn, rồi theo dõi đơn ngay tại đây (`/i/offtake`).
class OfftakePage extends ConsumerWidget {
  const OfftakePage({super.key});

  Future<void> _refresh(WidgetRef ref) {
    ref.invalidate(batchViewProvider);
    ref.invalidate(myOrdersProvider);
    return ref.refresh(portfolioProvider.future);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final orders = ref.watch(myOrdersProvider);
    return Scaffold(
      body: SubPageBody<List<PortfolioItem>>(
        title: 'Bao tiêu cua',
        value: ref.watch(portfolioProvider),
        onRefresh: () => _refresh(ref),
        children: (items) {
          final lots = [for (final i in items) if (i.canOfftake) i];
          final mine = [for (final o in orders.value?.items ?? const <Preorder>[]) if (!o.isPrepaidResale) o];
          return [
            Text(
              'Đặt mua trước cua của Lô bạn đã góp, trong lúc Lô còn gọi vốn. Lô mở rồi thì ngừng nhận, bạn mua như mọi khách hàng. Tiền cọc tách riêng khỏi vốn góp.',
              style: Theme.of(context).textTheme.bodySmall,
            ),
            const SectionHeader(title: 'Lô bạn có thể bao tiêu'),
            if (lots.isEmpty) ...[
              const EmptyState(
                icon: Icons.shopping_bag_outlined,
                title: 'Chưa có Lô nào để bao tiêu',
                message: 'Góp vốn vào một Lô đang gọi vốn. Khoản góp được xác nhận là bạn đặt mua trước được cua của Lô đó, cho tới khi Lô mở.',
              ),
              FilledButton(onPressed: () => context.go(Routes.investorBatches), child: const Text('Xem Lô đang gọi vốn')),
            ],
            for (final item in lots) ...[_LotCard(item: item), const SizedBox(height: 10)],
            const SectionHeader(title: 'Đơn bao tiêu của tôi'),
            if (orders.hasError && !orders.isLoading)
              SectionError(error: orders.error!, onRetry: () => ref.invalidate(myOrdersProvider))
            else if (orders.isLoading && !orders.hasValue)
              const LoadingSkeleton(rows: 2)
            else if (mine.isEmpty)
              const QuietNote('Bạn chưa có đơn bao tiêu nào.')
            else
              OrderList(orders: mine),
          ];
        },
      ),
    );
  }
}

class _LotCard extends ConsumerWidget {
  const _LotCard({required this.item});
  final PortfolioItem item;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final b = item.batch;
    final view = ref.watch(batchViewProvider(b.code));
    final stock = view.value?.availability;
    final left = stock?.remainingCrabs ?? 0;
    final open = (view.value?.preorderOpen ?? false) && left > 0;
    final text = Theme.of(context).textTheme;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(b.title, maxLines: 2, overflow: TextOverflow.ellipsis, style: text.titleMedium),
          const SizedBox(height: 2),
          Text('Bạn đã góp ${formatVnd(item.confirmedAmount)}', style: text.bodySmall),
          const SizedBox(height: 8),
          Text(
            view.isLoading && !view.hasValue
                ? 'Đang kiểm tra số con còn lại…'
                : view.hasError
                ? 'Chưa kiểm tra được số con còn lại.'
                : open
                ? 'Còn ${formatCount(left)} con, cọc ${formatCount(stock!.depositRatePct)}%'
                : 'Lô đã hết số lượng có thể bao tiêu.',
            style: const TextStyle(fontWeight: FontWeight.w600),
          ),
          if (open) ...[
            const SizedBox(height: 10),
            FilledButton.icon(
              onPressed: () => context.push(Routes.investorOfftakeOrder(b.code)),
              icon: const Icon(Icons.shopping_bag_outlined, size: 18),
              label: const Text('Đặt bao tiêu'),
            ),
          ],
        ],
      ),
    );
  }
}
