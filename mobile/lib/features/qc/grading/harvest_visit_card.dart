import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/capture/location_reader.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/grading_repository.dart';
import '../data/harvest_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../data/weigh_repository.dart';
import '../widgets/qc_parts.dart';
import 'harvest_sheets.dart';

/// "08:00–10:00 · 29/09", hoặc điều phối khẩn khi buổi không gắn khung giờ.
String harvestWhen(HarvestVisit v) {
  final date = v.scheduledDate;
  if (date == null) return 'Chưa xếp lịch';
  final parts = date.split('-');
  final day = parts.length == 3 ? '${parts[2]}/${parts[1]}' : date;
  return '${v.slotLabel ?? 'Điều phối khẩn'} · $day';
}

/// Trạng thái người kiểm, dùng cho cả người kiểm và người nuôi.
String inspectorState(HarvestVisit v) {
  if (v.arrivedToday) return 'Đã có mặt lúc ${formatTime(v.arrivedAt ?? DateTime.now())}';
  if (v.verificationPending) return 'Chờ Admin xác minh vị trí';
  if (v.assignmentId == null) return 'Chưa phân được người kiểm';
  if (v.responseStatus == 'Accepted') return 'Đã nhận lịch, chưa điểm danh';
  return 'Chờ người kiểm nhận lịch';
}

/// Thẻ "Buổi thu hoạch" của người kiểm: nhận lịch, điểm danh có vị trí, tạm dừng và tiếp tục, báo sự cố,
/// kết luận báo cáo cua chết của người nuôi.
/// Nhận lịch và điểm danh mở ngay từ khi Lô còn nuôi, không phụ thuộc điều kiện cân.
class HarvestVisitCard extends ConsumerStatefulWidget {
  const HarvestVisitCard({super.key, required this.visit});
  final HarvestVisit visit;

  @override
  ConsumerState<HarvestVisitCard> createState() => _HarvestVisitCardState();
}

class _HarvestVisitCardState extends ConsumerState<HarvestVisitCard> {
  bool _busy = false;

  /// Lý do máy chủ từ chối lần điểm danh gần nhất.
  String? _refused;

  HarvestVisit get v => widget.visit;

  /// Kết luận cua chết hoặc báo hộp trống làm đổi cả hàng chờ duyệt và danh sách còn cân.
  void _reload() {
    ref.invalidate(harvestVisitProvider(v.batchCode));
    ref.invalidate(qcTasksProvider);
    ref.invalidate(gradeDecisionsProvider(v.batchCode));
    ref.invalidate(gradingSummaryProvider(v.batchCode));
    ref.invalidate(weighBoardProvider);
  }

  Future<void> _accept() async {
    setState(() => _busy = true);
    try {
      await ref.read(harvestRepositoryProvider).respond(v, action: 'Accept');
      if (mounted) showAppToast(context, 'Đã nhận lịch.');
    } catch (error) {
      if (mounted) showAppToast(context, qcErrorMessage(error), error: true);
    } finally {
      _done();
    }
  }

  /// Lấy vị trí đúng một lần rồi gửi. Không đạt thì hiện lý do, cho thử lại hoặc xin Admin xác minh.
  Future<void> _checkIn() async {
    setState(() => _busy = true);
    try {
      final location = await ref.read(locationReaderProvider).read();
      await ref.read(harvestRepositoryProvider).checkIn(v, location: location);
      _refused = null;
      if (mounted) showAppToast(context, 'Đã điểm danh tại trại.');
    } catch (error) {
      _refused = qcErrorMessage(error);
    } finally {
      _done();
    }
  }

  void _done() {
    if (!mounted) return;
    setState(() => _busy = false);
    _reload();
  }

  Future<void> _resume() async {
    setState(() => _busy = true);
    try {
      await ref.read(harvestRepositoryProvider).resume(v.batchCode);
    } catch (error) {
      if (mounted) showAppToast(context, qcErrorMessage(error), error: true);
    } finally {
      _done();
    }
  }

  Future<void> _open(Widget sheet) async {
    await showQcSheet<bool>(context, sheet);
    if (mounted) _reload();
  }

  bool get _canReturn =>
      v.responseStatus == 'Accepted' && !v.arrivedToday && v.harvestStartedAt == null && !v.openIncidents.any((i) => i.kind == 'QcUnavailable');

  Future<void> _menu() async {
    final choice = await showModalBottomSheet<String>(
      context: context,
      backgroundColor: AppColors.surface,
      builder: (context) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            for (final (key, label, show) in [
              ('pause', 'Tạm dừng', v.canPause),
              ('missing', 'Báo không tìm thấy cua', v.canReportMissingCrab),
              ('site', 'Báo sự cố tại trại', v.canReportSiteIssue),
              ('return', 'Xin trả lịch', _canReturn),
            ])
              if (show) ListTile(title: Text(label), onTap: () => Navigator.of(context).pop(key)),
          ],
        ),
      ),
    );
    if (choice == null || !mounted) return;
    await _open(switch (choice) {
      'pause' => PauseSheet(batchCode: v.batchCode),
      'missing' => MissingCrabSheet(batchCode: v.batchCode),
      'site' => SiteIssueSheet(batchCode: v.batchCode),
      _ => ReasonSheet(visit: v, action: 'Return'),
    });
  }

  @override
  Widget build(BuildContext context) {
    final theme = Theme.of(context);
    final waitingWindow =
        !v.arrivedToday && v.responseStatus == 'Accepted' && !v.canCheckIn && v.checkInOpensAt != null && v.harvestStartedAt == null;
    final returned = v.openIncidents.any((i) => i.kind == 'QcUnavailable');
    final pauseLabel = harvestPauseReasons.where((r) => r.$1 == v.pauseReason).map((r) => r.$2).firstOrNull;
    final hasMenu = v.canPause || v.canReportMissingCrab || v.canReportSiteIssue || _canReturn;

    return Padding(
      padding: const EdgeInsets.only(bottom: 12),
      child: AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text('Buổi thu hoạch', style: theme.textTheme.titleMedium),
            const SizedBox(height: 4),
            Text([harvestWhen(v), ?v.siteName].join(' · ')),
            Text(inspectorState(v), style: theme.textTheme.bodySmall),
            if (v.canRespond) ...[
              if (v.responseDueAt != null) QcNote('Trả lời trước ${formatTime(v.responseDueAt!)} ${formatDate(v.responseDueAt!)}.'),
              const SizedBox(height: 10),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton(
                      onPressed: _busy ? null : () => _open(ReasonSheet(visit: v, action: 'Decline')),
                      child: const Text('Từ chối'),
                    ),
                  ),
                  const SizedBox(width: 10),
                  Expanded(child: FilledButton(onPressed: _busy ? null : _accept, child: const Text('Nhận lịch'))),
                ],
              ),
            ],
            if (returned) const QcNote('Bạn đã xin trả lịch. Chờ Quản trị viên điều phối.'),
            if (v.verificationPending) const QcNote('Đang chờ Quản trị viên xác minh vị trí. Chưa tính là đã điểm danh.'),
            if (waitingWindow)
              v.endsAt?.isBefore(DateTime.now()) == true
                  ? const QcNote('Đã quá khung giờ hẹn. Liên hệ Quản trị viên để đổi lịch.', color: AppColors.warning)
                  : QcNote('Điểm danh mở từ ${formatTime(v.checkInOpensAt!)}, chỉ trong ngày hẹn.'),
            if (v.canCheckIn) ...[
              if (_refused != null) ...[
                const SizedBox(height: 8),
                Text(_refused!, style: const TextStyle(color: AppColors.danger)),
              ],
              const SizedBox(height: 10),
              FilledButton.icon(
                onPressed: _busy ? null : _checkIn,
                icon: const Icon(Icons.location_on_outlined),
                label: Text(_busy ? 'Đang lấy vị trí…' : (_refused == null ? 'Tôi đã có mặt tại trại' : 'Thử lại')),
              ),
              if (_refused != null && !v.verificationPending) ...[
                const SizedBox(height: 8),
                OutlinedButton(
                  onPressed: _busy ? null : () => _open(VerifySheet(visit: v)),
                  child: const Text('Yêu cầu Admin xác minh'),
                ),
              ],
            ],
            if (v.arrivedToday && v.harvestStartedAt == null) const QcNote('Đã ghi nhận bạn có mặt. Chờ người nuôi bấm Bắt đầu thu hoạch.'),
            if (v.paused) ...[
              QcNote(
                'Buổi kiểm đang tạm dừng${pauseLabel == null ? '' : ' · $pauseLabel'}${v.pauseNote == null ? '' : ' · ${v.pauseNote}'}. '
                'Chưa mở lượt, lưu số hay duyệt được.',
              ),
              if (v.canResume) ...[
                Text(
                  'Đối chiếu trước khi tiếp tục: đã chốt ${v.decided}/${v.total} · chưa cân ${v.notMeasured} · chờ duyệt ${v.awaitingReview}.',
                  style: theme.textTheme.bodySmall,
                ),
                const SizedBox(height: 8),
                FilledButton(onPressed: _busy ? null : _resume, child: const Text('Tiếp tục buổi kiểm')),
              ],
            ],
            for (final i in v.openIncidents) ...[
              Padding(
                padding: const EdgeInsets.only(top: 6),
                child: Text(
                  [i.kindLabel, ?i.crabCode, if (i.slotCode != null) 'hộp ${i.slotCode}'].join(' · '),
                  style: theme.textTheme.bodySmall,
                ),
              ),
              if (i.isDeathReport && v.canDecide) ...[
                const SizedBox(height: 8),
                Row(
                  children: [
                    Expanded(
                      child: OutlinedButton(
                        onPressed: _busy ? null : () => _open(DeathVerdictSheet(incident: i, confirmed: false)),
                        child: const Text('Không xác nhận'),
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: FilledButton(
                        style: FilledButton.styleFrom(backgroundColor: AppColors.danger),
                        onPressed: _busy ? null : () => _open(DeathVerdictSheet(incident: i, confirmed: true)),
                        child: const Text('Xác nhận cua chết'),
                      ),
                    ),
                  ],
                ),
              ],
            ],
            if (hasMenu) ...[
              const SizedBox(height: 4),
              TextButton(onPressed: _busy ? null : _menu, child: const Text('Sự cố và tạm dừng')),
            ],
          ],
        ),
      ),
    );
  }
}
