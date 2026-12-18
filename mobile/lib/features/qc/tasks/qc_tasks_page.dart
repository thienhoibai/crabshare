import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/nav_shell.dart';
import '../data/incoming_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../widgets/qc_parts.dart';
import '../widgets/task_rows.dart';

/// Tab "Việc": mọi việc đang chờ của tôi, gom theo loại, kèm danh sách phiếu tự kiểm từ xa chờ duyệt.
class QcTasksPage extends ConsumerWidget {
  const QcTasksPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 4),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      'Việc được giao',
                      style: Theme.of(context).textTheme.headlineMedium,
                    ),
                  ),
                  OutlinedButton.icon(
                    onPressed: () => context.push(Routes.qcStandards),
                    icon: const Icon(Icons.menu_book_outlined, size: 18),
                    label: const Text('Chuẩn hạng'),
                  ),
                ],
              ),
            ),
            Expanded(
              child: AsyncContent<List<QcTask>>(
                value: keepData(ref.watch(qcTasksProvider)),
                onRefresh: () {
                  ref.invalidate(remotePendingReceiptsProvider);
                  return refreshQcTasks(ref);
                },
                data: (tasks) {
                  final others = newestFirst(
                    tasks.where((t) => !QcKinds.work.contains(t.kind)),
                  );
                  final remotePending =
                      ref.watch(remotePendingReceiptsProvider).value ??
                      const <GoodsReceipt>[];
                  return ListView(
                    physics: const AlwaysScrollableScrollPhysics(),
                    padding: const EdgeInsets.fromLTRB(
                      20,
                      8,
                      20,
                      kNavBarClearance,
                    ),
                    children: [
                      if (remotePending.isNotEmpty) ...[
                        SectionHeader(
                          title: 'Duyệt phiếu tự kiểm từ xa',
                          actionLabel: '${remotePending.length}',
                        ),
                        for (final r in remotePending) ...[
                          AppCard(
                            onTap: () => _openRemoteReview(context, ref, r),
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Row(
                                  children: [
                                    Expanded(
                                      child: Text(
                                        '${r.receiptNo} · ${r.originRegion}',
                                        style: Theme.of(
                                          context,
                                        ).textTheme.titleMedium,
                                      ),
                                    ),
                                    StatusPill(kind: 'receipt', value: r.status),
                                  ],
                                ),
                                const SizedBox(height: 4),
                                Text(
                                  'Đơn ${r.poNo} · ${r.acceptedCount} đạt / ${r.declaredCount} con${r.remoteReviewDueAt != null ? ' · Hạn duyệt ${formatDueIn(r.remoteReviewDueAt!)}' : ''}',
                                  style: Theme.of(context).textTheme.bodySmall,
                                ),
                                if ((r.remoteFlagReason ?? '').isNotEmpty) ...[
                                  const SizedBox(height: 4),
                                  Text(
                                    'Cảnh báo ảnh: ${statusLabel('remoteFlagReason', r.remoteFlagReason)}',
                                    style: TextStyle(color: AppColors.danger, fontSize: 12.5, fontWeight: FontWeight.w600),
                                  ),
                                ],
                              ],
                            ),
                          ),
                          const SizedBox(height: 10),
                        ],
                      ],
                      if (tasks.isEmpty && remotePending.isEmpty)
                        const EmptyState(
                          icon: Icons.task_alt_rounded,
                          title: 'Chưa có việc nào chờ bạn',
                        )
                      else if (tasks.isNotEmpty) ...[
                        FactGrid(
                          facts: [
                            for (final kind in QcKinds.work)
                              () {
                                final count = tasks
                                    .where((t) => t.kind == kind)
                                    .length;
                                return Fact(
                                  statusLabel('qcKind', kind),
                                  '$count',
                                  color: count > 0
                                      ? AppColors.accentText
                                      : AppColors.inkMuted,
                                );
                              }(),
                          ],
                        ),
                        TaskGroups(
                          tasks: tasks,
                          kinds: QcKinds.work,
                          titles: true,
                        ),
                        if (others.isNotEmpty)
                          MoreSection(
                            label: 'Việc khác · ${others.length}',
                            children: [
                              KeyValueList(
                                rows: [
                                  for (final t in others)
                                    (
                                      statusLabel('qcKind', t.kind),
                                      'Lô ${t.batchCode}',
                                    ),
                                ],
                              ),
                            ],
                          ),
                      ],
                    ],
                  );
                },
              ),
            ),
          ],
        ),
      ),
    );
  }

  Future<void> _openRemoteReview(
    BuildContext context,
    WidgetRef ref,
    GoodsReceipt r,
  ) async {
    final isFlagged = (r.remoteFlagReason ?? '').isNotEmpty;
    var decision = isFlagged ? 'WithdrawFlag' : 'Approve';
    final noteCtrl = TextEditingController();
    var busy = false;
    String? err;
    final done = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(
              20,
              14,
              20,
              20 + MediaQuery.of(ctx).viewInsets.bottom,
            ),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  'Duyệt kiểm từ xa · ${r.receiptNo}',
                  style: Theme.of(ctx).textTheme.titleLarge,
                ),
                const SizedBox(height: 6),
                Text(
                  '${r.poNo} · ${r.acceptedCount} đạt / ${r.rejectedCount} loại',
                  style: Theme.of(ctx).textTheme.bodySmall,
                ),
                if (isFlagged) ...[
                  const SizedBox(height: 6),
                  Text(
                    'Đang gắn cờ: ${statusLabel('remoteFlagReason', r.remoteFlagReason)} (phải Gỡ cờ trước khi Duyệt nhập tồn)',
                    style: const TextStyle(color: AppColors.danger, fontSize: 12.5, fontWeight: FontWeight.w600),
                  ),
                ],
                const SizedBox(height: 12),
                DropdownButtonFormField<String>(
                  initialValue: decision,
                  decoration: const InputDecoration(
                    labelText: 'Quyết định kiểm định',
                  ),
                  items: [
                    if (!isFlagged)
                      const DropdownMenuItem(
                        value: 'Approve',
                        child: Text('Duyệt nhập tồn chính thức'),
                      ),
                    if (isFlagged)
                      const DropdownMenuItem(
                        value: 'WithdrawFlag',
                        child: Text('Gỡ cờ cảnh báo ảnh'),
                      ),
                    const DropdownMenuItem(
                      value: 'RequestRetake',
                      child: Text('Yêu cầu chụp lại ảnh'),
                    ),
                    const DropdownMenuItem(
                      value: 'RequireOnSite',
                      child: Text('Yêu cầu QC kiểm thực địa'),
                    ),
                    const DropdownMenuItem(
                      value: 'Reject',
                      child: Text('Từ chối phiếu'),
                    ),
                  ],
                  onChanged: (v) => setModal(() => decision = v ?? (isFlagged ? 'WithdrawFlag' : 'Approve')),
                ),
                const SizedBox(height: 10),
                TextField(
                  controller: noteCtrl,
                  maxLines: 2,
                  decoration: const InputDecoration(
                    labelText: 'Ghi chú phản hồi cho Hộ nuôi',
                  ),
                ),
                if (err != null) ...[
                  const SizedBox(height: 8),
                  Text(err!, style: const TextStyle(color: AppColors.danger)),
                ],
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: busy
                      ? null
                      : () async {
                          if (decision != 'Approve' &&
                              noteCtrl.text.trim().isEmpty) {
                            setModal(() => err = 'Ghi chú lý do khi không duyệt.');
                            return;
                          }
                          setModal(() {
                            busy = true;
                            err = null;
                          });
                          try {
                            await ref
                                .read(incomingRepositoryProvider)
                                .reviewRemote(
                                  r.receiptNo,
                                  decision: decision,
                                  note: noteCtrl.text,
                                );
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() {
                              busy = false;
                              err = apiErrorMessage(e);
                            });
                          }
                        },
                  child: Text(busy ? 'Đang gửi…' : 'Xác nhận quyết định'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    noteCtrl.dispose();
    if (done == true && context.mounted) {
      ref.invalidate(remotePendingReceiptsProvider);
      ref.invalidate(qcTasksProvider);
      showAppToast(context, 'Đã xử lý phiếu kiểm từ xa ${r.receiptNo}.');
    }
  }
}
