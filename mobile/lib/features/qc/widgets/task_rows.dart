import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/grading_repository.dart';
import '../data/incoming_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../visits/visit_schedule_card.dart';
import 'qc_parts.dart';

/// Tải lại việc của tôi cùng các số đi kèm từng hàng (tiến độ phiếu, số con chờ duyệt).
Future<void> refreshQcTasks(WidgetRef ref) {
  ref.invalidate(batchReceiptsProvider);
  ref.invalidate(gradingSummaryProvider);
  return ref.refresh(qcTasksProvider.future);
}

String _batchLine(String code, BatchHead? head) => head == null ? 'Lô $code' : 'Lô $code · ${head.title}';

/// Lịch kiểm đầu vào gắn với đơn mua nguồn V2 (chờ QC nhận lịch hoặc đã xác nhận trước khi tạo phiếu nhận).
class PoScheduleTaskRow extends ConsumerStatefulWidget {
  const PoScheduleTaskRow({super.key, required this.task});
  final QcTask task;

  @override
  ConsumerState<PoScheduleTaskRow> createState() => _PoScheduleTaskRowState();
}

class _PoScheduleTaskRowState extends ConsumerState<PoScheduleTaskRow> {
  bool _busy = false;

  Future<void> _respond(String decision, {String? reason}) async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      await ref.read(qcTaskRepositoryProvider).respondSchedule(
        widget.task.assignmentId,
        decision: decision,
        scheduleVersion: widget.task.scheduleVersion ?? 1,
        reason: reason,
      );
      if (!mounted) return;
      await refreshQcTasks(ref);
      if (mounted) {
        final isProposal = widget.task.isRescheduleProposal;
        showAppToast(
          context,
          decision == 'Accept'
              ? (isProposal ? 'Đã chấp nhận đề nghị đổi lịch.' : 'Đã xác nhận nhận lịch kiểm đầu vào.')
              : (isProposal ? 'Đã từ chối đề nghị đổi lịch.' : 'Đã từ chối lịch kiểm.'),
        );
      }
    } catch (e) {
      if (mounted) showAppToast(context, qcErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _checkIn() async {
    if (_busy) return;
    setState(() => _busy = true);
    try {
      await ref.read(qcTaskRepositoryProvider).checkInSchedule(widget.task.assignmentId);
      if (!mounted) return;
      await refreshQcTasks(ref);
      if (mounted) {
        showAppToast(context, 'Đã xác nhận QC có mặt tại trại.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, qcErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _decline() async {
    final reason = await showModalBottomSheet<String>(
      context: context,
      isScrollControlled: true,
      builder: (_) => const _DeclineReasonSheet(),
    );
    if (reason != null && reason.isNotEmpty && mounted) {
      await _respond('Decline', reason: reason);
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = widget.task;
    final head = ref.watch(batchHeadProvider(t.batchCode)).value;
    final isPending = (t.responseStatus ?? 'Pending') == 'Pending';
    final isProposal = t.isRescheduleProposal;
    final dueAt = t.responseDueAt ?? t.expiresAt;
    final isExpired = isPending && dueAt != null && !DateTime.now().isBefore(dueAt);
    final purposeLabel = t.schedulePurpose == 'Replacement' ? 'Giao bù' : 'Đợt đầu';
    final slotText = [
      if ((t.scheduledDate ?? '').isNotEmpty) t.scheduledDate!,
      if ((t.scheduledSlotLabel ?? t.scheduledSlotCode ?? '').isNotEmpty)
        (t.scheduledSlotLabel ?? t.scheduledSlotCode!),
    ].join(' · ');

    return Padding(
      padding: const EdgeInsets.only(bottom: 10),
      child: AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    '${isProposal ? 'Đề nghị đổi lịch' : 'Lịch kiểm'} · ${t.poNo ?? 'Đơn #${t.targetId}'}',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                ),
                StatusPill(
                  kind: 'scheduleResponse',
                  value: isExpired ? 'TimedOut' : (t.responseStatus ?? 'Pending'),
                ),
              ],
            ),
            const SizedBox(height: 4),
            Text(
              '${_batchLine(t.batchCode, head)}${!isProposal && t.attemptNo != null ? ' · Lượt ${t.attemptNo}/${t.maxAutoAttempts ?? 3}' : ''}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
            if (isPending && dueAt != null) ...[
              const SizedBox(height: 2),
              Text(
                isExpired
                    ? 'Đã quá hạn phản hồi lúc ${formatTime(dueAt)} ${formatDate(dueAt)}'
                    : 'Hạn phản hồi trước ${formatTime(dueAt)} ${formatDate(dueAt)}',
                style: Theme.of(context).textTheme.bodySmall?.copyWith(
                  color: isExpired ? AppColors.danger : null,
                  fontWeight: isExpired ? FontWeight.w600 : null,
                ),
              ),
            ],
            if (slotText.isNotEmpty || (t.supplierName ?? '').isNotEmpty || t.expectedCount != null) ...[
              const SizedBox(height: 6),
              Text(
                [
                  purposeLabel,
                  if (slotText.isNotEmpty) slotText,
                  if (t.expectedCount != null) '${t.expectedCount} con',
                  if ((t.supplierName ?? '').isNotEmpty) t.supplierName!,
                ].join(' · '),
                style: const TextStyle(fontSize: 13, fontWeight: FontWeight.w600),
              ),
            ],
            if (isProposal) ...[
              if ((t.previousScheduledDate ?? '').isNotEmpty || (t.previousScheduledSlotLabel ?? '').isNotEmpty) ...[
                const SizedBox(height: 4),
                Text(
                  'Lịch cũ: ${[
                    if ((t.previousScheduledDate ?? '').isNotEmpty) t.previousScheduledDate!,
                    if ((t.previousScheduledSlotLabel ?? '').isNotEmpty) t.previousScheduledSlotLabel!,
                  ].join(' · ')}',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
              if ((t.rescheduleReason ?? '').isNotEmpty) ...[
                const SizedBox(height: 2),
                Text('Lý do: ${t.rescheduleReason!}', style: Theme.of(context).textTheme.bodySmall),
              ],
              if (t.expiresAt != null) ...[
                const SizedBox(height: 2),
                Text(
                  'Hết hạn phản hồi: ${formatTime(t.expiresAt!)} ${formatDate(t.expiresAt!)}',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
            ],
            if (isPending) ...[
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton(
                      onPressed: (_busy || isExpired) ? null : _decline,
                      child: Text(isProposal ? 'Từ chối đổi' : 'Từ chối'),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: FilledButton(
                      onPressed: (_busy || isExpired) ? null : () => _respond('Accept'),
                      child: Text(_busy ? 'Đang gửi…' : (isProposal ? 'Chấp nhận đổi' : 'Nhận lịch')),
                    ),
                  ),
                ],
              ),
            ] else if (!isProposal) ...[
              const SizedBox(height: 8),
              if (t.arrivedAt != null)
                Text(
                  'Đã có mặt tại trại lúc ${formatTime(t.arrivedAt!)} ${formatDate(t.arrivedAt!)}',
                  style: TextStyle(color: Theme.of(context).colorScheme.primary, fontSize: 12.5, fontWeight: FontWeight.w600),
                )
              else ...[
                FilledButton.tonalIcon(
                  onPressed: _busy ? null : _checkIn,
                  icon: const Icon(Icons.where_to_vote_outlined, size: 18),
                  label: Text(_busy ? 'Đang xác nhận…' : 'Xác nhận đã có mặt tại trại'),
                ),
                const SizedBox(height: 6),
                Text(
                  [
                    'Đã xác nhận lịch. Khi QC tới trại, bấm xác nhận có mặt để hộ nuôi tạo phiếu nhận hàng.',
                    if (t.checkInAvailableFrom != null)
                      'Check-in mở từ ${formatTime(t.checkInAvailableFrom!)} ${formatDate(t.checkInAvailableFrom!)}',
                    if (t.scheduleExpiresAt != null)
                      'Khung giờ kết thúc lúc ${formatTime(t.scheduleExpiresAt!)} ${formatDate(t.scheduleExpiresAt!)}',
                  ].join(' · '),
                  style: Theme.of(context).textTheme.bodySmall,
                ),
              ],
            ],
          ],
        ),
      ),
    );
  }
}

/// Một phiếu nhận hàng chờ kiểm: số phiếu, tiến độ đã kiểm, số con bị loại.
class IncomingTaskRow extends ConsumerWidget {
  const IncomingTaskRow({super.key, required this.row});
  final ReceiptTask row;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final head = ref.watch(batchHeadProvider(row.task.batchCode)).value;
    final r = row.receipt;
    if (r == null) {
      return QcRowCard(
        icon: Icons.fact_check_outlined,
        title: 'Phiếu nhận hàng',
        subtitle: _batchLine(row.task.batchCode, head),
        onTap: () => showAppToast(context, 'Chưa tra được số phiếu. Kéo xuống để tải lại.'),
      );
    }
    return QcRowCard(
      icon: Icons.fact_check_outlined,
      title: r.receiptNo,
      subtitle: _batchLine(row.task.batchCode, head),
      bottom: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SoftProgressBar(value: r.declaredCount == 0 ? 0 : r.inspected / r.declaredCount),
          const SizedBox(height: 6),
          Text.rich(
            TextSpan(
              style: const TextStyle(fontSize: 12.5, fontWeight: FontWeight.w600),
              children: [
                TextSpan(text: '${r.inspected} / ${r.declaredCount} con'),
                if (r.rejectedCount > 0) TextSpan(text: ' · loại ${r.rejectedCount}', style: const TextStyle(color: AppColors.danger)),
              ],
            ),
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
          ),
        ],
      ),
      onTap: () => context.push(Routes.qcReceipt(r.receiptNo, batchCode: row.task.batchCode)),
    );
  }
}

/// Buổi đo của một Lô, hoặc các con bị giữ lại của Lô đang chờ tôi xác nhận lần hai ([count] con).
class GradingTaskRow extends ConsumerWidget {
  const GradingTaskRow({super.key, required this.task, this.count = 1});
  final QcTask task;
  final int count;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final head = ref.watch(batchHeadProvider(task.batchCode)).value;
    final summary = ref.watch(gradingSummaryProvider(task.batchCode)).value;
    final second = task.kind == QcKinds.second;
    final waiting = second ? count : summary?.waiting;
    // Lời mời buổi thu hoạch chưa trả lời: mở Lô để nhận hoặc từ chối.
    final invited = task.schedulePurpose == 'Harvest' && (task.responseStatus ?? 'Pending') == 'Pending';
    final date = task.scheduledDate?.split('-');
    final appointment = task.schedulePurpose != 'Harvest' || date == null || date.length != 3
        ? null
        : '${task.scheduledSlotLabel ?? 'Điều phối khẩn'} · ${date[2]}/${date[1]}';
    return QcRowCard(
      icon: second ? Icons.verified_user_outlined : Icons.straighten_rounded,
      title: task.batchCode,
      subtitle: [
        ?appointment,
        if (head != null) head.title,
        if (!second && summary != null && summary.notMeasured > 0) '${summary.notMeasured} con chưa đo',
      ].join(' · '),
      trailing: invited
          ? InfoChip(
              label: 'Chờ bạn nhận lịch',
              background: AppColors.warning.withValues(alpha: 0.14),
              foreground: AppColors.accentText,
            )
          : waiting == null
          ? null
          : InfoChip(
              label: second ? '$waiting chờ xác nhận' : '$waiting chờ duyệt',
              background: (waiting > 0 ? AppColors.warning : AppColors.inkMuted).withValues(alpha: 0.14),
              foreground: waiting > 0 ? AppColors.accentText : AppColors.inkMuted,
            ),
      onTap: () => context.push(Routes.qcGradingBatch(task.batchCode)),
    );
  }
}

/// Một lần thăm trại giao tay, không có khung hẹn. Lần thăm có lịch hẹn dùng [VisitScheduleCard].
class VisitTaskRow extends ConsumerWidget {
  const VisitTaskRow({super.key, required this.task});
  final QcTask task;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final head = ref.watch(batchHeadProvider(task.batchCode)).value;
    return QcRowCard(
      icon: Icons.place_outlined,
      title: task.batchCode,
      subtitle: [if (head != null) head.title, if (head?.executorName != null) head!.executorName!].join(' · '),
      onTap: () => context.push(Routes.qcSiteVisit(task.assignmentId, batchCode: task.batchCode)),
    );
  }
}

/// Các hàng việc của những loại [kinds], gom theo loại, mới nhất trước. [titles]: hiện tên loại phía trên mỗi nhóm.
class TaskGroups extends ConsumerWidget {
  const TaskGroups({super.key, required this.tasks, required this.kinds, this.titles = false});
  final List<QcTask> tasks;
  final List<String> kinds;
  final bool titles;

  List<Widget> _rows(WidgetRef ref, String kind) {
    final list = newestFirst(tasks.where((t) => t.kind == kind));
    switch (kind) {
      case QcKinds.incoming:
        final me = ref.watch(myUserIdProvider);
        final byTask = <int, ReceiptTask>{};
        final grList = [for (final t in list) if (!t.isPoSchedule) t];
        for (final code in {for (final t in grList) t.batchCode}) {
          final receipts = ref.watch(batchReceiptsProvider(code)).value ?? const [];
          for (final row in matchReceipts(grList.where((t) => t.batchCode == code), receipts, me)) {
            byTask[row.task.assignmentId] = row;
          }
        }
        return [
          for (final t in list)
            if (t.isPoSchedule)
              PoScheduleTaskRow(key: ValueKey('po-${t.assignmentId}'), task: t)
            else
              IncomingTaskRow(key: ValueKey(t.assignmentId), row: byTask[t.assignmentId] ?? ReceiptTask(t, null)),
        ];
      case QcKinds.second:
        // Mỗi con bị giữ lại là một việc; gom theo Lô vì cùng dẫn tới hàng chờ của Lô đó.
        final seen = <String>{};
        return [
          for (final t in list)
            if (seen.add(t.batchCode))
              GradingTaskRow(key: ValueKey(t.assignmentId), task: t, count: list.where((x) => x.batchCode == t.batchCode).length),
        ];
      case QcKinds.grading:
        return [for (final t in list) GradingTaskRow(key: ValueKey(t.assignmentId), task: t)];
      case QcKinds.visit:
        return [
          for (final t in list)
            if (t.isScheduledVisit)
              VisitScheduleCard(key: ValueKey(t.assignmentId), task: t)
            else
              VisitTaskRow(key: ValueKey(t.assignmentId), task: t),
        ];
      default:
        return const [];
    }
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        for (final kind in kinds)
          if (tasks.any((t) => t.kind == kind)) ...[
            if (titles) SectionHeader(title: statusLabel('qcKind', kind)),
            ..._rows(ref, kind),
          ],
      ],
    );
  }
}

/// Thân của một màn danh sách việc theo loại: các hàng việc, hoặc một câu khi chưa có việc.
class KindTaskList extends ConsumerWidget {
  const KindTaskList({
    super.key,
    required this.kinds,
    required this.emptyIcon,
    required this.emptyTitle,
    this.bottomPadding = 24,
    this.footer,
  });
  final List<String> kinds;
  final IconData emptyIcon;
  final String emptyTitle;
  final double bottomPadding;

  /// Phần thêm bên dưới danh sách.
  final Widget? footer;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return AsyncContent<List<QcTask>>(
      value: keepData(ref.watch(qcTasksProvider)),
      onRefresh: () => refreshQcTasks(ref),
      data: (tasks) => ListView(
        physics: const AlwaysScrollableScrollPhysics(),
        padding: EdgeInsets.fromLTRB(20, 8, 20, bottomPadding),
        children: [
          if (tasks.any((t) => kinds.contains(t.kind)))
            TaskGroups(tasks: tasks, kinds: kinds, titles: kinds.length > 1)
          else
            EmptyState(icon: emptyIcon, title: emptyTitle),
          ?footer,
        ],
      ),
    );
  }
}

class _DeclineReasonSheet extends StatefulWidget {
  const _DeclineReasonSheet();

  @override
  State<_DeclineReasonSheet> createState() => _DeclineReasonSheetState();
}

class _DeclineReasonSheetState extends State<_DeclineReasonSheet> {
  final _ctrl = TextEditingController();

  @override
  void dispose() {
    _ctrl.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return SafeArea(
      child: Padding(
        padding: EdgeInsets.fromLTRB(20, 16, 20, 20 + MediaQuery.of(context).viewInsets.bottom),
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text('Từ chối lịch kiểm', style: Theme.of(context).textTheme.titleLarge),
              const SizedBox(height: 6),
              const Text('Hệ thống sẽ tự tìm kiểm phẩm viên khác rảnh khung giờ này.'),
              const SizedBox(height: 12),
              TextField(
                controller: _ctrl,
                maxLength: 300,
                decoration: const InputDecoration(labelText: 'Lý do từ chối *'),
                onChanged: (_) => setState(() {}),
              ),
              const SizedBox(height: 12),
              FilledButton(
                style: FilledButton.styleFrom(backgroundColor: AppColors.danger),
                onPressed: _ctrl.text.trim().isEmpty ? null : () => Navigator.of(context).pop(_ctrl.text.trim()),
                child: const Text('Xác nhận từ chối'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
