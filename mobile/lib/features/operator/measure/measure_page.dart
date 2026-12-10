import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import 'crab_picker.dart';
import 'measure_models.dart';
import 'measure_repository.dart';
import 'measure_results.dart';
import 'session_card.dart';
import 'work_common.dart';

/// Đo cua của một Lô, dùng khi đứng ở trạm: bắt đầu thu hoạch, chọn cua theo số hộp, mở lượt đo, xem kết quả.
/// Người nuôi chỉ đo và xem; Nhân viên kiểm phẩm duyệt hạng cuối.
class MeasurePage extends ConsumerStatefulWidget {
  const MeasurePage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<MeasurePage> createState() => _MeasurePageState();
}

class _MeasurePageState extends ConsumerState<MeasurePage> {
  final _scroll = ScrollController();
  bool _starting = false;

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  /// Mở thẻ của một lượt đo ở đầu màn, hoặc đóng thẻ khi [sessionNo] null.
  void _show(String? sessionNo, {String? slotCode}) {
    final sessions = ref.read(activeSessionsProvider.notifier);
    if (sessionNo == null) {
      sessions.close(widget.batchCode);
    } else {
      sessions.show(widget.batchCode, sessionNo, slotCode: slotCode);
    }
    if (_scroll.hasClients) _scroll.jumpTo(0);
  }

  Future<void> _startHarvest(WorkBatch batch) async {
    final ok = await showConfirmSheet(
      context,
      title: 'Bắt đầu thu hoạch',
      message: 'Lô ${batch.code} chuyển sang đang thu hoạch và không quay lại được.',
      confirmLabel: 'Bắt đầu thu hoạch',
    );
    if (ok == null || !mounted) return;
    setState(() => _starting = true);
    final provider = measureBoardProvider(widget.batchCode);
    try {
      await ref.read(measureRepositoryProvider).startHarvest(batch.code);
      ref.invalidate(provider);
      await ref.read(provider.future);
      if (mounted) showAppToast(context, 'Đã bắt đầu thu hoạch.');
    } catch (error) {
      if (mounted) showAppToast(context, workError(error), error: true);
    } finally {
      if (mounted) setState(() => _starting = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final provider = measureBoardProvider(widget.batchCode);
    final board = ref.watch(provider);
    final active = ref.watch(activeSessionsProvider.select((sessions) => sessions[widget.batchCode]));
    return Scaffold(
      body: SafeArea(
        child: AppRefreshIndicator(
          onRefresh: () => ref.refresh(provider.future),
          child: ListView(
            controller: _scroll,
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: 'Đo cua',
                trailing: InfoChip(label: 'Lô ${widget.batchCode}', icon: Icons.grid_view_rounded),
              ),
              const SizedBox(height: 16),
              ...board.when(
                loading: () => [const LoadingSkeleton(rows: 2)],
                error: (error, _) => [ErrorView(message: workError(error), onRetry: () => ref.invalidate(provider))],
                data: (b) => _content(b, active),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Future<void> _remeasure(MeasureSession old, List<Station> stations) async {
    final stationCode = old.stationCode ?? stations.firstOrNull?.code;
    if (stationCode == null) {
      showAppToast(context, 'Không tìm thấy trạm đo để cân lại.', error: true);
      return;
    }
    final ok = await showConfirmSheet(
      context,
      title: 'Cân lại · ${old.gradeAiTag ?? old.crabCode}',
      message: 'Tạo lượt đo mới trên trạm $stationCode cho con cua này. Kết quả mới sẽ chờ QC duyệt.',
      confirmLabel: 'Mở lượt cân lại',
    );
    if (ok == null || !mounted) return;
    try {
      final created = await ref.read(measureRepositoryProvider).remeasure(old.sessionNo, stationCode: stationCode);
      ref.invalidate(measureBoardProvider(widget.batchCode));
      _show(created.sessionNo);
      if (mounted) showAppToast(context, 'Đã mở lượt cân lại ${created.sessionNo}.');
    } catch (error) {
      if (mounted) showAppToast(context, workError(error), error: true);
    }
  }

  List<Widget> _content(MeasureBoard board, ActiveSession? active) {
    final batch = board.batch;
    final g = board.summary;
    final openSessions = [for (final s in board.sessions) if (s.isOpenOrReceived) s];
    final hasOpenSession = openSessions.isNotEmpty;
    return [
      if (active != null)
        SessionCard(
          key: ValueKey(active.sessionNo),
          sessionNo: active.sessionNo,
          slotCode: active.slotCode,
          roe: batch.isRoe,
          closeLabel: batch.canMeasure ? 'Đo con tiếp theo' : 'Đóng',
          onClose: () => _show(null),
          onChanged: () => ref.invalidate(measureBoardProvider(widget.batchCode)),
        )
      else ...[
        if (hasOpenSession) ...[
          AppCard(
            color: AppColors.accentSoft,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Lượt đo đang mở (${openSessions.length})', style: Theme.of(context).textTheme.titleMedium),
                const SizedBox(height: 6),
                for (final s in openSessions.take(3))
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: OutlinedButton.icon(
                      onPressed: () => _show(s.sessionNo),
                      icon: const Icon(Icons.play_arrow_rounded),
                      label: Text('Tiếp tục · ${s.gradeAiTag ?? s.crabCode} (${s.sessionNo})'),
                    ),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 12),
        ],
        if (batch.canStartHarvest)
          AppCard(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    Expanded(child: Text('Lô chưa thu hoạch', style: Theme.of(context).textTheme.titleMedium)),
                    StatusPill(kind: 'batch', value: batch.status),
                  ],
                ),
                const SizedBox(height: 14),
                FilledButton(
                  onPressed: _starting ? null : () => _startHarvest(batch),
                  child: Text(_starting ? 'Đang chuyển…' : 'Bắt đầu thu hoạch'),
                ),
              ],
            ),
          )
        else if (batch.canMeasure && board.crabs.isNotEmpty)
          CrabPicker(board: board, onOpened: (session, crab) => _show(session.sessionNo, slotCode: crab.slotCode))
        else if (batch.canMeasure)
          const EmptyState(icon: Icons.check_circle_outline_rounded, title: 'Không còn cua chờ đo')
        else if (board.decisions.isEmpty)
          const EmptyState(icon: Icons.scale_outlined, title: 'Lô chưa tới lúc đo cua'),
      ],
      if (g.received > 0) ...[
        const SizedBox(height: 16),
        FactGrid(
          facts: [
            Fact('Chờ đo', '${g.notMeasured}', color: g.notMeasured > 0 ? AppColors.warning : null),
            Fact('Chờ duyệt', '${g.waitingQc}', color: g.waitingQc > 0 ? AppColors.info : null),
            Fact('Đã duyệt', '${g.approved}', color: AppColors.success),
            Fact('Loại bỏ', '${g.rejected}', color: g.rejected > 0 ? AppColors.danger : null),
          ],
        ),
      ],
      MeasureResults(decisions: board.decisions, onOpen: (d) => _show(d.sessionNo)),
      if (board.sessions.isNotEmpty)
        MoreSection(
          label: 'Lịch sử cân (${board.sessions.length} lượt gần nhất)',
          children: [
            for (final s in board.sessions)
              Padding(
                padding: const EdgeInsets.only(bottom: 8),
                child: AppCard(
                  onTap: () => _show(s.sessionNo),
                  child: Row(
                    children: [
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(s.gradeAiTag ?? s.crabCode, style: const TextStyle(fontWeight: FontWeight.w700)),
                            Text(
                              [
                                s.sessionNo,
                                if (s.weightG != null) formatNumber(s.weightG, 'g'),
                                if (s.openedAt != null) formatTime(s.openedAt!),
                              ].join(' · '),
                              style: Theme.of(context).textTheme.bodySmall,
                            ),
                            if (s.failReason != null && s.failReason!.isNotEmpty)
                              Text(s.failReason!, style: const TextStyle(color: AppColors.danger, fontSize: 12.5)),
                          ],
                        ),
                      ),
                      const SizedBox(width: 8),
                      Column(
                        crossAxisAlignment: CrossAxisAlignment.end,
                        children: [
                          StatusPill(kind: 'session', value: s.status),
                          if (s.canRemeasure && !hasOpenSession) ...[
                            const SizedBox(height: 6),
                            TextButton(
                              style: TextButton.styleFrom(
                                visualDensity: VisualDensity.compact,
                                padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                              ),
                              onPressed: () => _remeasure(s, board.stations),
                              child: const Text('Cân lại'),
                            ),
                          ],
                        ],
                      ),
                    ],
                  ),
                ),
              ),
          ],
        ),
    ];
  }
}
