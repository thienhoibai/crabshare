import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../data/site_visit_repository.dart';
import '../widgets/qc_parts.dart';

/// "20/11/2026 · 08:00–10:00"
String visitSlot(QcTask task) {
  final day = DateTime.tryParse(task.scheduledDate ?? '');
  return [if (day != null) formatDate(day), ?task.scheduledSlotLabel].join(' · ');
}

/// Tên và địa chỉ trại, bỏ phần máy chủ không gửi.
String visitPlace(QcTask task) => [
  for (final part in [task.siteName, task.siteAddress])
    if ((part ?? '').isNotEmpty) part!,
].join(' · ');

/// Một lần thăm trại giữa vụ có lịch hẹn: khung giờ, địa điểm, hạn trả lời và các nút nhận, từ chối, báo bận, lập biên bản.
/// Nút nào hiện do máy chủ quyết định. [showReport] tắt khi thẻ đã nằm trong màn biên bản.
class VisitScheduleCard extends ConsumerStatefulWidget {
  const VisitScheduleCard({super.key, required this.task, this.showReport = true});
  final QcTask task;
  final bool showReport;

  @override
  ConsumerState<VisitScheduleCard> createState() => _VisitScheduleCardState();
}

class _VisitScheduleCardState extends ConsumerState<VisitScheduleCard> {
  bool _busy = false;

  Future<void> _accept() async {
    if (_busy) return;
    final task = widget.task;
    setState(() => _busy = true);
    try {
      await ref
          .read(siteVisitRepositoryProvider)
          .respond(task.assignmentId, decision: VisitDecisions.accept, scheduleVersion: task.scheduleVersion);
      if (mounted) showAppToast(context, 'Đã nhận lịch thăm trại Lô ${task.batchCode}.');
    } catch (error) {
      if (mounted) showAppToast(context, qcErrorMessage(error), error: true);
    }
    if (!mounted) return;
    setState(() => _busy = false);
    // Kể cả khi bị từ chối: lịch có thể vừa đổi hoặc vừa quá hạn.
    ref.invalidate(qcTasksProvider);
  }

  Future<void> _refuse(String decision) async {
    final task = widget.task;
    final sent = await showQcSheet<bool>(context, _RefuseSheet(task: task, decision: decision));
    if (sent != true || !mounted) return;
    showAppToast(
      context,
      decision == VisitDecisions.withdraw
          ? 'Đã báo bận lịch thăm trại Lô ${task.batchCode}.'
          : 'Đã từ chối lịch thăm trại Lô ${task.batchCode}.',
    );
    ref.invalidate(qcTasksProvider);
  }

  @override
  Widget build(BuildContext context) {
    final t = widget.task;
    final head = ref.watch(batchHeadProvider(t.batchCode)).value;
    final small = Theme.of(context).textTheme.bodySmall;
    final accepted = t.responseStatus == 'Accepted';
    final dueAt = t.responseDueAt;
    final expired = !accepted && (!t.canRespond || (dueAt != null && !DateTime.now().isBefore(dueAt)));
    final place = visitPlace(t);
    final showBlocked = (accepted || expired) && (t.blockedReason ?? '').isNotEmpty;

    return Padding(
      padding: const EdgeInsets.only(bottom: 10),
      child: AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(t.batchCode, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.titleMedium),
                ),
                const SizedBox(width: 8),
                StatusPill(kind: 'scheduleResponse', value: accepted ? 'Accepted' : (expired ? 'TimedOut' : 'Pending')),
              ],
            ),
            if (head != null) Text(head.title, style: small),
            const SizedBox(height: 6),
            Text(visitSlot(t), style: const TextStyle(fontWeight: FontWeight.w700)),
            if (place.isNotEmpty) Text(place, style: small),
            if (!accepted && dueAt != null)
              Text(
                'Hạn trả lời ${formatTime(dueAt)} ${formatDate(dueAt)}',
                style: small?.copyWith(color: expired ? AppColors.danger : null, fontWeight: FontWeight.w600),
              ),
            if (!accepted && (t.attemptNo ?? 1) > 1) ...[
              const SizedBox(height: 6),
              const Align(alignment: Alignment.centerLeft, child: InfoChip(label: 'Phân lại')),
            ],
            if (showBlocked) ...[
              const SizedBox(height: 8),
              QcNote(t.blockedReason!, color: expired ? AppColors.warning : AppColors.info),
            ],
            if (!accepted && !expired) ...[
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton(onPressed: _busy ? null : () => _refuse(VisitDecisions.decline), child: const Text('Từ chối')),
                  ),
                  const SizedBox(width: 10),
                  Expanded(
                    child: FilledButton(onPressed: _busy ? null : _accept, child: Text(_busy ? 'Đang gửi…' : 'Nhận lịch')),
                  ),
                ],
              ),
            ],
            if (accepted && widget.showReport && t.canSubmitReport) ...[
              const SizedBox(height: 10),
              FilledButton.icon(
                onPressed: () => context.push(Routes.qcSiteVisit(t.assignmentId, batchCode: t.batchCode)),
                icon: const Icon(Icons.place_outlined, size: 18),
                label: const Text('Lập biên bản'),
              ),
            ],
            if (accepted && t.canWithdraw) ...[
              const SizedBox(height: 10),
              OutlinedButton(onPressed: () => _refuse(VisitDecisions.withdraw), child: const Text('Báo bận')),
            ],
          ],
        ),
      ),
    );
  }
}

/// Từ chối lời mời hoặc báo bận lịch đã nhận: phạm vi và lý do. Trả true khi máy chủ đã ghi.
class _RefuseSheet extends ConsumerStatefulWidget {
  const _RefuseSheet({required this.task, required this.decision});
  final QcTask task;
  final String decision;

  @override
  ConsumerState<_RefuseSheet> createState() => _RefuseSheetState();
}

class _RefuseSheetState extends ConsumerState<_RefuseSheet> {
  final _reason = TextEditingController();
  String _scope = VisitDecisions.scopeSlot;
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref
          .read(siteVisitRepositoryProvider)
          .respond(
            widget.task.assignmentId,
            decision: widget.decision,
            scheduleVersion: widget.task.scheduleVersion,
            reason: _reason.text.trim(),
            declineScope: _scope,
          );
      if (mounted) Navigator.of(context).pop(true);
    } catch (error) {
      if (!mounted) return;
      setState(() {
        _busy = false;
        _error = qcErrorMessage(error);
      });
      ref.invalidate(qcTasksProvider);
    }
  }

  @override
  Widget build(BuildContext context) {
    final withdraw = widget.decision == VisitDecisions.withdraw;
    return QcSheet(
      title: withdraw ? 'Báo bận lịch đã nhận' : 'Từ chối lịch thăm trại',
      message: 'Lô ${widget.task.batchCode} · ${visitSlot(widget.task)}',
      confirmLabel: withdraw ? 'Gửi báo bận' : 'Gửi từ chối',
      danger: true,
      busy: _busy,
      error: _error,
      onConfirm: _reason.text.trim().isEmpty ? null : _send,
      children: [
        if (withdraw) ...[
          const SizedBox(height: 12),
          const QcNote(
            'Bạn đã nhận lịch này nên chủ hộ sẽ được báo huỷ. Hệ thống tìm QC khác ngay sau khi bạn gửi.',
            color: AppColors.warning,
          ),
        ],
        const QcLabel('Phạm vi'),
        QcChoice<String>(
          options: const [(VisitDecisions.scopeSlot, 'Bận khung giờ này'), (VisitDecisions.scopeVisit, 'Không nhận lần thăm này')],
          value: _scope,
          onChanged: (value) => setState(() => _scope = value),
        ),
        const SizedBox(height: 6),
        Text(
          _scope == VisitDecisions.scopeSlot
              ? 'Hệ thống vẫn có thể mời bạn ở khung khác của cùng lần thăm.'
              : 'Hệ thống không mời lại bạn cho lần thăm này.',
          style: Theme.of(context).textTheme.bodySmall,
        ),
        const SizedBox(height: 12),
        QcTextField(controller: _reason, label: 'Lý do', onChanged: (_) => setState(() {})),
      ],
    );
  }
}
