import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../qc/data/harvest_repository.dart';
import 'harvest_farmer_card.dart';
import 'measure_models.dart';
import 'measure_repository.dart';
import 'measure_results.dart';
import 'session_card.dart';
import 'work_common.dart';

/// Thu hoạch và phân hạng của một Lô: người nuôi bắt đầu thu hoạch, bắt cua đưa tới trạm và xem kết quả.
/// Nhân viên kiểm phẩm được phân tới trại cân từng con rồi duyệt hạng ở khu kiểm phẩm của họ.
class MeasurePage extends ConsumerStatefulWidget {
  const MeasurePage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<MeasurePage> createState() => _MeasurePageState();
}

const _weigherNotes = {
  'Unassigned': 'Chưa có nhân viên kiểm phẩm nào được phân cho lô. Báo Admin phân công.',
  'Assigned': 'Đã phân nhân viên kiểm phẩm. Khi họ tới trại và điểm danh, bạn bắt cua đưa tới trạm để họ cân.',
  'OnSite': 'Nhân viên kiểm phẩm đã có mặt tại trại. Bạn bắt cua đưa tới trạm để họ cân, kết quả hiện ở dưới.',
};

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
      message: 'Lô ${batch.code} chuyển sang đang thu hoạch và không quay lại được. Người kiểm phẩm đã có mặt sẽ cân từng con.',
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
    // Lô lưu nuôi có buổi thu hoạch: người kiểm phải có mặt thì mới bắt đầu được.
    final visitValue = board.value?.batch.hasHolding == true ? ref.watch(harvestVisitProvider(widget.batchCode)).value : null;
    final visit = visitValue?.applies == true ? visitValue : null;
    final active = ref.watch(activeSessionsProvider.select((sessions) => sessions[widget.batchCode]));
    return Scaffold(
      body: SafeArea(
        child: AppRefreshIndicator(
          onRefresh: () {
            ref.invalidate(harvestVisitProvider(widget.batchCode));
            return ref.refresh(provider.future);
          },
          child: ListView(
            controller: _scroll,
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: 'Thu hoạch',
                trailing: InfoChip(label: 'Lô ${widget.batchCode}', icon: Icons.grid_view_rounded),
              ),
              const SizedBox(height: 16),
              ...board.when(
                loading: () => [const LoadingSkeleton(rows: 2)],
                error: (error, _) => [ErrorView(message: workError(error), onRetry: () => ref.invalidate(provider))],
                data: (b) => _content(b, active, visit),
              ),
            ],
          ),
        ),
      ),
    );
  }

  List<Widget> _content(MeasureBoard board, ActiveSession? active, HarvestVisit? visit) {
    final batch = board.batch;
    final g = board.summary;
    final openSessions = [for (final s in board.sessions) if (s.isOpenOrReceived) s];
    final weigherNote = batch.canMeasure && g.notMeasured + g.waitingQc > 0 ? _weigherNotes[g.qcStage] : null;
    // Lô thanh lý sớm chưa bắt đầu thu hoạch thì vẫn phải bắt đầu rồi mới cân.
    final canStart =
        batch.canStartHarvest ||
        (batch.hasHolding && batch.status == 'Liquidating' && visit != null && visit.harvestStartedAt == null);
    return [
      if (active != null)
        SessionCard(
          key: ValueKey(active.sessionNo),
          sessionNo: active.sessionNo,
          slotCode: active.slotCode,
          roe: batch.isRoe,
          readOnly: true,
          closeLabel: 'Đóng',
          onClose: () => _show(null),
          onChanged: () => ref.invalidate(measureBoardProvider(widget.batchCode)),
        )
      else ...[
        if (openSessions.isNotEmpty) ...[
          AppCard(
            color: AppColors.accentSoft,
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Kiểm phẩm đang cân (${openSessions.length})', style: Theme.of(context).textTheme.titleMedium),
                const SizedBox(height: 6),
                for (final s in openSessions.take(3))
                  Padding(
                    padding: const EdgeInsets.only(top: 6),
                    child: OutlinedButton.icon(
                      onPressed: () => _show(s.sessionNo),
                      icon: const Icon(Icons.visibility_outlined),
                      label: Text('Xem · ${s.gradeAiTag ?? s.crabCode} (${s.sessionNo})'),
                    ),
                  ),
              ],
            ),
          ),
          const SizedBox(height: 12),
        ],
        if (canStart)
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
                  onPressed: _starting || (visit != null && !visit.canStartHarvest) ? null : () => _startHarvest(batch),
                  child: Text(_starting ? 'Đang chuyển…' : 'Bắt đầu thu hoạch'),
                ),
              ],
            ),
          )
        else if (weigherNote != null)
          AppCard(
            child: Row(
              children: [
                Icon(
                  g.qcStage == 'Unassigned' ? Icons.person_search_rounded : Icons.badge_outlined,
                  color: g.qcStage == 'Unassigned' ? AppColors.warning : AppColors.info,
                ),
                const SizedBox(width: 12),
                Expanded(child: Text(weigherNote)),
              ],
            ),
          )
        else if (!batch.canMeasure && board.decisions.isEmpty)
          const EmptyState(icon: Icons.scale_outlined, title: 'Lô chưa tới lúc thu hoạch'),
        if (visit != null && (canStart || visit.harvestStartedAt != null || visit.incidents.isNotEmpty)) ...[
          const SizedBox(height: 12),
          HarvestFarmerCard(visit: visit),
        ],
      ],
      if (g.received > 0) ...[
        const SizedBox(height: 16),
        FactGrid(
          facts: [
            Fact('Chờ cân', '${g.notMeasured}', color: g.notMeasured > 0 ? AppColors.warning : null),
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
                      StatusPill(kind: 'session', value: s.status),
                    ],
                  ),
                ),
              ),
          ],
        ),
    ];
  }
}
