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
import '../../../shared/widgets/nav_shell.dart';
import '../data/holding_repository.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_models.dart';
import '../data/operator_repository.dart';

/// Tab "Lô": Lô đang có việc tại trại đứng trước; hỗ trợ phân trang tải thêm và tạo Lô P mới ngay trong app.
class OperatorBatchesPage extends ConsumerStatefulWidget {
  const OperatorBatchesPage({super.key});

  @override
  ConsumerState<OperatorBatchesPage> createState() => _OperatorBatchesPageState();
}

class _OperatorBatchesPageState extends ConsumerState<OperatorBatchesPage> {
  final List<FarmBatch> _extra = [];
  int _page = 1;
  int? _total;
  bool _loadingMore = false;

  Future<void> _refresh() async {
    setState(() {
      _extra.clear();
      _page = 1;
      _total = null;
    });
    final _ = await ref.refresh(operatorRepositoryProvider).batchesPage(page: 1, pageSize: 50);
    ref.invalidate(operatorBatchesProvider);
  }

  Future<void> _loadMore() async {
    if (_loadingMore) return;
    setState(() => _loadingMore = true);
    try {
      final next = await ref.read(operatorRepositoryProvider).batchesPage(page: _page + 1, pageSize: 50);
      if (!mounted) return;
      setState(() {
        _page = next.page;
        _total = next.total;
        _extra.addAll(next.items);
      });
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _loadingMore = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final batches = ref.watch(operatorBatchesProvider);
    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: AsyncContent<List<FarmBatch>>(
          value: batches,
          onRefresh: _refresh,
          header: const _Title(),
          data: (firstPage) {
            final seen = <String>{for (final b in firstPage) b.code};
            final list = [
              ...firstPage,
              for (final b in _extra)
                if (seen.add(b.code)) b,
            ];
            final onFarm = [for (final b in list) if (b.onFarm) b];
            final others = [for (final b in list) if (!b.onFarm) b];
            final hasMore = _total == null ? firstPage.length >= 100 : list.length < _total!;

            // Chỉ chủ hộ nuôi được tạo Lô (backend chặn nhân viên trại), nên nhân viên không thấy nút.
            final canCreate = ref.watch(operatorProfileProvider).value?.isOwner ?? true;
            return ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(20, 0, 20, kNavBarClearance),
              children: [
                const _Title(padded: false),
                if (canCreate) ...[
                  AddBar(label: 'Tạo Lô P mới', onTap: () => context.push(Routes.operatorBatchNew)),
                  const SizedBox(height: 12),
                ],
                if (onFarm.isEmpty && others.isEmpty)
                  EmptyState(
                    icon: Icons.grid_view_rounded,
                    title: 'Chưa có Lô nào',
                    message: canCreate ? 'Bấm "Tạo Lô P mới" ở trên để bắt đầu.' : 'Chủ hộ nuôi tạo Lô mới.',
                  )
                else if (onFarm.isEmpty)
                  const Padding(
                    padding: EdgeInsets.only(bottom: 12),
                    child: EmptyState(icon: Icons.grid_view_rounded, title: 'Chưa có Lô nào đang chạy tại trại'),
                  ),
                for (final b in onFarm) ...[_BatchCard(batch: b), const SizedBox(height: 12)],
                if (others.isNotEmpty)
                  MoreSection(
                    label: 'Lô khác (${others.length})',
                    children: [
                      for (final b in others) ...[_BatchCard(batch: b), const SizedBox(height: 12)],
                    ],
                  ),
                if (hasMore) ...[
                  const SizedBox(height: 8),
                  OutlinedButton(
                    onPressed: _loadingMore ? null : _loadMore,
                    child: Text(_loadingMore ? 'Đang tải…' : 'Tải thêm Lô'),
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

class _Title extends StatelessWidget {
  const _Title({this.padded = true});
  final bool padded;

  @override
  Widget build(BuildContext context) => Padding(
    padding: EdgeInsets.fromLTRB(padded ? 20 : 0, 12, padded ? 20 : 0, 14),
    child: Text('Lô của tôi', style: Theme.of(context).textTheme.headlineMedium),
  );
}

class _BatchCard extends ConsumerWidget {
  const _BatchCard({required this.batch});
  final FarmBatch batch;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final b = batch;
    final holding = b.hasHolding && b.onFarm ? ref.watch(batchHoldingProvider(b.code)).value : null;
    final crabs = holding != null ? '${formatCount(holding.boxed)} con trong hộp' : '${formatCount(b.quantity)} con';
    return AppCard(
      onTap: () => context.push(Routes.operatorBatch(b.code)),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(
                child: Text(b.title, maxLines: 2, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.titleMedium),
              ),
              const SizedBox(width: 10),
              StatusPill(kind: 'batch', value: b.status),
            ],
          ),
          const SizedBox(height: 4),
          // Loại Lô bằng chữ, không hiện mã Lô thô.
          Text(statusLabel('batchMode', b.mode), style: Theme.of(context).textTheme.bodySmall),
          const SizedBox(height: 10),
          Row(
            children: [
              Expanded(
                child: Text(crabs, style: const TextStyle(fontSize: 17, fontWeight: FontWeight.w700)),
              ),
              const Icon(Icons.chevron_right_rounded, color: AppColors.inkMuted),
            ],
          ),
        ],
      ),
    );
  }
}
