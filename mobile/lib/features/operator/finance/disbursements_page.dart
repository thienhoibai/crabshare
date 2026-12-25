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
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Giải ngân theo mốc của tất cả các Lô P (`/o/disbursements`).
class DisbursementsPage extends ConsumerStatefulWidget {
  const DisbursementsPage({super.key});

  @override
  ConsumerState<DisbursementsPage> createState() => _DisbursementsPageState();
}

class _DisbursementsPageState extends ConsumerState<DisbursementsPage> {
  Future<void> _request(MilestoneTrancheItem item) async {
    final needsNote = item.status == 'NeedsExplanation';
    final ok = await showConfirmSheet(
      context,
      title: needsNote ? 'Gửi giải trình & xin lại mốc ${item.trancheNo}' : 'Xin giải ngân mốc ${item.trancheNo}',
      message: 'Gửi Admin duyệt chi ${formatVnd(item.plannedAmount)} về tài khoản nhận tiền của Lô ${item.batchCode}.',
      confirmLabel: 'Gửi yêu cầu',
      reasonLabel: needsNote ? 'Nội dung giải trình bổ sung' : null,
      reasonRequired: needsNote,
    );
    if (ok == null || !mounted) return;
    try {
      await ref.read(operatorExtendedRepositoryProvider).requestTranche(
            item.batchCode,
            item.trancheNo,
            explanationNote: needsNote ? ok : null,
          );
      ref.invalidate(operatorTranchesProvider);
      if (mounted) showAppToast(context, 'Đã gửi yêu cầu giải ngân mốc ${item.trancheNo}.');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final async = ref.watch(operatorTranchesProvider);
    final rows = async.value ?? const <MilestoneTrancheItem>[];
    final profile = ref.watch(operatorProfileProvider).value;
    final isOwner = profile?.isOwner ?? true;

    final grouped = <String, List<MilestoneTrancheItem>>{};
    for (final t in rows) {
      grouped.putIfAbsent(t.batchCode, () => []).add(t);
    }
    final todoBatches = [
      for (final e in grouped.entries)
        if (e.value.any((t) => t.needsAction)) e.key,
    ];
    final restBatches = [
      for (final e in grouped.entries)
        if (!todoBatches.contains(e.key)) e.key,
    ];
    final releasedTotal = rows.where((t) => t.status == 'Released').fold<int>(0, (n, t) => n + t.plannedAmount);

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<MilestoneTrancheItem>>(
          value: async,
          onRefresh: () => ref.refresh(operatorTranchesProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Giải ngân theo mốc'),
          ),
          data: (_) => ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Giải ngân theo mốc'),
              const SizedBox(height: 12),
              if (rows.isEmpty)
                const EmptyState(icon: Icons.payments_outlined, title: 'Chưa có mốc giải ngân nào', message: 'Mốc được lập khi Lô P có kế hoạch chi phí và được duyệt.')
              else ...[
                FactGrid(
                  facts: [
                    Fact('Xin được ngay', '${rows.where((t) => t.canRequest).length} mốc', color: palette.warning),
                    Fact('Cần giải trình', '${rows.where((t) => t.status == 'NeedsExplanation').length} mốc', color: palette.danger),
                    Fact('Chờ Admin duyệt', '${rows.where((t) => t.status == 'Requested').length} mốc'),
                    Fact('Đã giải ngân', formatVnd(releasedTotal), color: palette.success),
                  ],
                ),
                const SizedBox(height: 14),
                for (final code in todoBatches) ...[
                  _BatchMilestonePanel(
                    code: code,
                    rows: grouped[code]!,
                    isOwner: isOwner,
                    onRequest: _request,
                    onOpenBatch: () => context.push(Routes.operatorBatchMoney(code)),
                  ),
                  const SizedBox(height: 12),
                ],
                if (todoBatches.isEmpty)
                  for (final code in restBatches) ...[
                    _BatchMilestonePanel(
                      code: code,
                      rows: grouped[code]!,
                      isOwner: isOwner,
                      onRequest: _request,
                      onOpenBatch: () => context.push(Routes.operatorBatchMoney(code)),
                    ),
                    const SizedBox(height: 12),
                  ]
                else if (restBatches.isNotEmpty)
                  MoreSection(
                    label: 'Lô chưa có việc cần làm (${restBatches.length})',
                    children: [
                      for (final code in restBatches) ...[
                        _BatchMilestonePanel(
                          code: code,
                          rows: grouped[code]!,
                          isOwner: isOwner,
                          onRequest: _request,
                          onOpenBatch: () => context.push(Routes.operatorBatchMoney(code)),
                        ),
                        const SizedBox(height: 12),
                      ],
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

class _BatchMilestonePanel extends StatelessWidget {
  const _BatchMilestonePanel({
    required this.code,
    required this.rows,
    required this.isOwner,
    required this.onRequest,
    required this.onOpenBatch,
  });

  final String code;
  final List<MilestoneTrancheItem> rows;
  final bool isOwner;
  final Future<void> Function(MilestoneTrancheItem) onRequest;
  final VoidCallback onOpenBatch;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final total = rows.fold<int>(0, (n, t) => n + t.plannedAmount);
    final released = rows.where((t) => t.status == 'Released').fold<int>(0, (n, t) => n + t.plannedAmount);
    final ready = rows.where((t) => t.canRequest).firstOrNull;

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(child: Text('$code · ${rows.first.batchTitle}', style: Theme.of(context).textTheme.titleMedium)),
              TextButton(onPressed: onOpenBatch, child: const Text('Mở Lô')),
            ],
          ),
          const SizedBox(height: 4),
          SoftProgressBar(value: total == 0 ? 0 : released / total, color: palette.success),
          const SizedBox(height: 6),
          Text('Đã giải ngân ${formatVnd(released)} / ${formatVnd(total)}', style: Theme.of(context).textTheme.bodySmall),
          const Divider(height: 18),
          for (final t in rows) ...[
            Row(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Icon(
                  t.status == 'Released'
                      ? Icons.check_circle_rounded
                      : (t.canRequest || t.status == 'Requested')
                      ? Icons.timelapse_rounded
                      : t.status == 'NeedsExplanation' || t.status == 'Blocked'
                      ? Icons.error_outline_rounded
                      : Icons.radio_button_unchecked_rounded,
                  size: 18,
                  color: t.status == 'Released'
                      ? palette.success
                      : t.status == 'NeedsExplanation' || t.status == 'Blocked'
                      ? palette.danger
                      : palette.inkMuted,
                ),
                const SizedBox(width: 8),
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        '${(t.milestoneName ?? '').isNotEmpty ? t.milestoneName! : 'Mốc ${t.trancheNo}'} · ${formatVnd(t.plannedAmount)}',
                        style: const TextStyle(fontWeight: FontWeight.w600),
                      ),
                      Text(
                        t.status == 'Released' && t.releasedAt != null
                            ? 'Đã chi ${formatDate(t.releasedAt!)}'
                            : t.blockedReason ?? t.unlockCondition ?? statusLabel('tranche', t.status),
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                      if (t.awaitsConclusion)
                        Text('Không bổ sung được thì Admin kết luận theo hồ sơ.', style: Theme.of(context).textTheme.bodySmall)
                      else if (t.midCycleEligibleAt != null && t.status != 'Released')
                        Text(
                          'Đủ điều kiện giữa vụ từ ${formatDate(t.midCycleEligibleAt!)}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                    ],
                  ),
                ),
              ],
            ),
            const SizedBox(height: 8),
          ],
          if (ready != null)
            isOwner
                ? FilledButton.icon(
                    onPressed: () => onRequest(ready),
                    icon: const Icon(Icons.payments_outlined, size: 18),
                    label: Text('${ready.status == 'NeedsExplanation' ? 'Xin lại' : 'Xin giải ngân'} mốc ${ready.trancheNo}'),
                  )
                : Text('Chủ hộ nuôi mới gửi được yêu cầu giải ngân.', style: Theme.of(context).textTheme.bodySmall),
        ],
      ),
    );
  }
}
