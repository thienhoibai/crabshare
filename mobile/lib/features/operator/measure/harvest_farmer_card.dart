import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/capture/captured_photo.dart';
import '../../../core/capture/photo_camera.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../qc/data/harvest_repository.dart';
import '../../qc/data/qc_models.dart';
import '../../qc/grading/harvest_visit_card.dart' show harvestWhen, inspectorState;
import '../../qc/widgets/qc_parts.dart';

/// Người kiểm trong màn thu hoạch của người nuôi: lịch hẹn, trạng thái, điều còn thiếu để bắt đầu, báo sự cố và
/// giải trình hộp trống. Người nuôi không phải nhập lại lịch; chỉ bấm khi có việc cần làm.
class HarvestFarmerCard extends ConsumerStatefulWidget {
  const HarvestFarmerCard({super.key, required this.visit});
  final HarvestVisit visit;

  @override
  ConsumerState<HarvestFarmerCard> createState() => _HarvestFarmerCardState();
}

class _HarvestFarmerCardState extends ConsumerState<HarvestFarmerCard> {
  bool _busy = false;

  HarvestVisit get v => widget.visit;

  void _reload() => ref.invalidate(harvestVisitProvider(v.batchCode));

  Future<void> _noShow() async {
    setState(() => _busy = true);
    try {
      await ref.read(harvestRepositoryProvider).report(v.batchCode, 'QcNoShow');
      if (mounted) showAppToast(context, 'Đã báo Quản trị viên.');
    } catch (error) {
      if (mounted) showAppToast(context, qcErrorMessage(error), error: true);
    } finally {
      if (mounted) {
        setState(() => _busy = false);
        _reload();
      }
    }
  }

  Future<void> _open(Widget sheet) async {
    await showQcSheet<bool>(context, sheet);
    if (mounted) _reload();
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Người kiểm thu hoạch', style: theme.textTheme.titleMedium),
          const SizedBox(height: 4),
          Text([harvestWhen(v), ?v.siteName].join(' · ')),
          Text([v.qcName ?? 'Chưa có người kiểm', inspectorState(v)].join(' · '), style: theme.textTheme.bodySmall),
          if (v.startBlockedReason != null) QcNote(v.startBlockedReason!),
          if (v.waitUntil != null && !v.arrivedToday)
            QcNote('Quản trị viên đang chờ người kiểm đã phân, sẽ kiểm tra lại lúc ${formatTime(v.waitUntil!)}.'),
          if (v.paused) const QcNote('Buổi kiểm đang tạm dừng. Chờ người kiểm tiếp tục hoặc được đổi người.'),
          if (v.canReportQcMissing) ...[
            const SizedBox(height: 10),
            OutlinedButton(
              style: OutlinedButton.styleFrom(foregroundColor: AppColors.danger),
              onPressed: _busy ? null : _noShow,
              child: const Text('Báo người kiểm chưa đến'),
            ),
          ],
          if (v.canReportInterruption)
            TextButton(
              onPressed: () => _open(FarmerReportSheet(batchCode: v.batchCode, kind: 'Interruption')),
              child: const Text('Báo gián đoạn buổi kiểm'),
            ),
          if (v.canRequestReschedule)
            TextButton(
              onPressed: () => _open(FarmerReportSheet(batchCode: v.batchCode, kind: 'RescheduleRequest')),
              child: const Text('Xin đổi lịch'),
            ),
          for (final i in v.openIncidents) ...[
            const SizedBox(height: 8),
            Text(
              [i.kindLabel, ?i.crabCode, if (i.slotCode != null) 'hộp ${i.slotCode}'].join(' · '),
              style: const TextStyle(fontWeight: FontWeight.w600),
            ),
            if (i.isDeathReport) Text('Chờ QC xác nhận', style: theme.textTheme.bodySmall),
            if (i.resolutionNote != null) Text('Quản trị viên: ${i.resolutionNote}', style: theme.textTheme.bodySmall),
            if (i.kind == 'MissingCrab' && i.status == 'Open')
              Align(
                alignment: Alignment.centerLeft,
                child: FilledButton.tonal(
                  onPressed: () => _open(ExplainSheet(incident: i)),
                  child: Text(i.explanationChoice == null ? 'Giải trình' : 'Bổ sung giải trình'),
                ),
              ),
          ],
        ],
      ),
    );
  }
}

/// Báo gián đoạn buổi kiểm hoặc xin đổi lịch. Lịch hiện tại giữ cho tới khi Quản trị viên chốt lịch mới.
class FarmerReportSheet extends ConsumerStatefulWidget {
  const FarmerReportSheet({super.key, required this.batchCode, required this.kind});
  final String batchCode;
  final String kind;
  @override
  ConsumerState<FarmerReportSheet> createState() => _FarmerReportSheetState();
}

class _FarmerReportSheetState extends ConsumerState<FarmerReportSheet> {
  final _note = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    final note = _note.text.trim();
    try {
      await ref.read(harvestRepositoryProvider).report(widget.batchCode, widget.kind, note: note.isEmpty ? null : note);
      if (!mounted) return;
      showAppToast(context, 'Đã gửi Quản trị viên.');
      Navigator.of(context).pop(true);
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = qcErrorMessage(e);
          _busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final reschedule = widget.kind == 'RescheduleRequest';
    return QcSheet(
      title: reschedule ? 'Xin đổi lịch người kiểm' : 'Báo gián đoạn buổi kiểm',
      message: reschedule ? 'Lịch hiện tại vẫn giữ cho tới khi Quản trị viên chốt lịch mới. Đổi giờ kiểm không đổi hạn nuôi.' : null,
      confirmLabel: 'Gửi',
      busy: _busy,
      error: _error,
      onConfirm: reschedule && _note.text.trim().isEmpty ? null : _send,
      children: [
        const SizedBox(height: 10),
        QcTextField(controller: _note, label: reschedule ? 'Lý do và giờ muốn đổi' : 'Mô tả', maxLength: 500, onChanged: (_) => setState(() {})),
      ],
    );
  }
}

/// Giải trình hộp trống; ảnh kèm theo không bắt buộc.
class ExplainSheet extends ConsumerStatefulWidget {
  const ExplainSheet({super.key, required this.incident});
  final HarvestIncident incident;
  @override
  ConsumerState<ExplainSheet> createState() => _ExplainSheetState();
}

class _ExplainSheetState extends ConsumerState<ExplainSheet> {
  String? _choice;
  CapturedPhoto? _photo;
  final _note = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _capture() async {
    try {
      final photo = await ref.read(photoCameraProvider).capture();
      if (photo != null && mounted) setState(() => _photo = photo);
    } on PhotoCaptureException catch (e) {
      if (mounted) setState(() => _error = e.message);
    } on FormatException catch (e) {
      if (mounted) setState(() => _error = e.message);
    }
  }

  Future<void> _send() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    final note = _note.text.trim();
    try {
      await ref.read(harvestRepositoryProvider).explain(widget.incident.id, choice: _choice!, note: note.isEmpty ? null : note, photo: _photo);
      if (!mounted) return;
      showAppToast(context, 'Đã gửi giải trình.');
      Navigator.of(context).pop(true);
    } catch (e) {
      if (mounted) {
        setState(() {
          _error = qcErrorMessage(e);
          _busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final i = widget.incident;
    final ready = _choice != null && (_choice != 'Other' || _note.text.trim().isNotEmpty);
    return QcSheet(
      title: 'Giải trình hộp trống',
      message: [if (i.slotCode != null) 'Hộp ${i.slotCode}', ?i.crabCode].join(' · '),
      confirmLabel: 'Gửi giải trình',
      busy: _busy,
      error: _error,
      onConfirm: ready ? _send : null,
      children: [
        const QcLabel('Tình hình'),
        QcChoice<String>(options: harvestExplanations, value: _choice, onChanged: (v) => setState(() => _choice = v)),
        const SizedBox(height: 10),
        QcTextField(controller: _note, label: 'Ghi chú', maxLength: 500, onChanged: (_) => setState(() {})),
        const SizedBox(height: 10),
        OutlinedButton.icon(
          onPressed: _busy ? null : _capture,
          icon: Icon(_photo == null ? Icons.photo_camera_outlined : Icons.check_circle_outline_rounded),
          label: Text(_photo == null ? 'Chụp ảnh kèm theo' : 'Đã chụp, chụp lại'),
        ),
      ],
    );
  }
}
