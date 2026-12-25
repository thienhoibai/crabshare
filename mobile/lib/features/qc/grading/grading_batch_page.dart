import 'dart:async';
import 'dart:math';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/grading_models.dart';
import '../data/grading_repository.dart';
import '../data/harvest_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../widgets/qc_parts.dart';
import 'decision_actions.dart';
import 'decision_card.dart';
import 'handled_tab.dart';
import 'harvest_visit_card.dart';
import 'weigh_tab.dart';

enum GradingTab { weigh, waiting, handled }

/// Cân và duyệt phân hạng của một Lô. Người được phân điểm danh tại trại rồi cân từng con ở tab "Cân".
/// Hàng chờ duyệt: mỗi lần một con trên một thẻ lớn; làm xong con này thì con kế tiếp hiện ra.
/// Buổi đo: người được phân việc của Lô duyệt, giữ lại, loại, nhập thước kẹp. Con đã bị giữ lại: chỉ người kiểm
/// thứ hai xác nhận giữ rồi duyệt hoặc loại; hồ sơ cũ còn thiếu chiều dài mai thì người được cân lô bổ sung trước. Đổi size, hạng chỉ làm với con đã duyệt nên nằm ở tab "Đã xử lý".
class GradingBatchPage extends ConsumerStatefulWidget {
  const GradingBatchPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<GradingBatchPage> createState() => _GradingBatchPageState();
}

class _GradingBatchPageState extends ConsumerState<GradingBatchPage> {
  /// Tab đang chọn; null thì trang tự chọn theo việc còn lại.
  GradingTab? _tab;
  int _pos = 0;

  /// Sau khi nhập thước kẹp, bám theo phiên bản đề xuất mới của đúng con đó.
  String? _pinnedCrab;
  Timer? _poll;

  @override
  void initState() {
    super.initState();
    // Trạm xử lý ảnh xong mới có đề xuất, nên tự hỏi lại để thấy đề xuất mới.
    _poll = Timer.periodic(const Duration(seconds: 20), (_) {
      ref.invalidate(gradeDecisionsProvider(widget.batchCode));
      ref.invalidate(gradingSummaryProvider(widget.batchCode));
      ref.invalidate(harvestVisitProvider(widget.batchCode));
    });
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }

  Future<void> _refresh() {
    ref.invalidate(gradingSummaryProvider(widget.batchCode));
    ref.invalidate(harvestVisitProvider(widget.batchCode));
    ref.invalidate(qcTasksProvider);
    return ref.refresh(gradeDecisionsProvider(widget.batchCode).future);
  }

  void _go(int next) => setState(() {
    _pinnedCrab = null;
    _pos = next;
  });

  @override
  Widget build(BuildContext context) {
    final code = widget.batchCode;
    final decisions = ref.watch(gradeDecisionsProvider(code));
    final summary = ref.watch(gradingSummaryProvider(code)).value;
    final head = ref.watch(batchHeadProvider(code)).value;
    final tasks = ref.watch(qcTasksProvider);
    final ruleSets = ref.watch(gradeRuleSetsProvider).value;
    final me = ref.watch(myUserIdProvider);
    final mine = (tasks.value ?? const <QcTask>[]).where((t) => t.batchCode == code);
    final session = mine.where((t) => t.kind == QcKinds.grading).firstOrNull;
    final hasSession = session != null;
    final hasSecond = mine.any((t) => t.kind == QcKinds.second);
    // Buổi thu hoạch của Lô lưu nuôi; Lô không lưu nuôi trả applies = false và giữ cách điểm danh cũ.
    final visitValue = hasSession ? keepData(ref.watch(harvestVisitProvider(code))) : null;
    final visit = visitValue?.value?.applies == true ? visitValue!.value : null;
    final header = visit == null ? null : HarvestVisitCard(visit: visit);
    DecisionRole role(GradeDecision d) => roleOf(d, me: me, hasSession: hasSession, hasSecond: hasSecond);

    final all = decisions.value ?? const <GradeDecision>[];
    final queue = [for (final d in all) if (d.isWaiting) d]
      ..sort((a, b) {
        final byRole = role(a).order - role(b).order;
        return byRole != 0 ? byRole : a.createdAt.compareTo(b.createdAt);
      });
    final handled = [for (final d in all) if (d.isHandled) d]
      ..sort((a, b) => (b.decidedAt ?? b.createdAt).compareTo(a.decidedAt ?? a.createdAt));
    // Chưa đọc được loại lô thì không đoán.
    final hasHolding = summary?.hasHolding;
    final stock = summary == null || hasHolding == null ? null : stockToWeigh(summary.batchStatus, hasHolding);
    // Lô lưu nuôi thanh lý sớm còn phải bấm bắt đầu thu hoạch rồi mới cân. Đang tải buổi kiểm lần đầu thì chờ;
    // tải xong mà không đọc được thì để máy chủ quyết.
    final visitPending = visitValue != null && visitValue.isLoading && !visitValue.hasValue;
    final notStarted =
        hasHolding == true && summary?.batchStatus == 'Liquidating' && (visitPending || visit != null && visit.harvestStartedAt == null);
    final canWeigh = session != null && stock != null && !notStarted;
    final unsure = session != null && summary != null && hasHolding == null;
    // Được phân, còn cua chưa cân mà chưa mở được lượt mới: nói rõ lý do.
    final closed = session == null || summary == null || hasHolding == null
        ? null
        : stock == null
        ? 'Lô "${statusLabel('batch', summary.batchStatus)}" nên không mở lượt cân mới.'
        : notStarted && !visitPending
        ? 'Lô chưa bắt đầu thu hoạch nên chưa mở lượt cân mới.'
        : null;
    final arrived = visit != null ? visit.arrivedToday : session?.arrivedAt != null;
    final chosen =
        _tab ??
        ((canWeigh || unsure) && decisions.hasValue && queue.isEmpty && (unsure || summary!.notMeasured > 0 || !arrived)
            ? GradingTab.weigh
            : GradingTab.waiting);
    // Lô đổi trạng thái khi đang đứng ở tab Cân thì về hàng chờ, không để màn trống.
    final tab = chosen == GradingTab.weigh && !canWeigh && !unsure ? GradingTab.waiting : chosen;
    final crabType = summary?.crabType ?? head?.crabType;
    final caption = [?head?.title, if (summary != null) statusLabel('crabType', summary.crabType)].join(' · ');

    return Scaffold(
      body: SafeArea(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 0),
              child: SubPageHeader(
                title: 'Lô $code',
                trailing: IconButton(
                  tooltip: 'Chuẩn phân hạng',
                  onPressed: () => context.push(Routes.qcStandards),
                  icon: const Icon(Icons.menu_book_outlined),
                ),
              ),
            ),
            if (caption.isNotEmpty)
              Padding(
                padding: const EdgeInsets.fromLTRB(78, 0, 20, 0),
                child: Text(caption, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
              ),
            Padding(
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 4),
              child: QcChoice<GradingTab>(
                expand: true,
                value: tab,
                onChanged: (v) => setState(() => _tab = v),
                options: [
                  if (canWeigh || unsure) (GradingTab.weigh, 'Cân · ${summary!.notMeasured}'),
                  (GradingTab.waiting, 'Chờ duyệt · ${queue.length}'),
                  (GradingTab.handled, 'Đã xử lý · ${handled.length}'),
                ],
              ),
            ),
            Expanded(
              child: AsyncContent<List<GradeDecision>>(
                value: keepData(decisions),
                onRefresh: _refresh,
                data: (_) {
                  if (tab == GradingTab.weigh && unsure) {
                    return ListView(
                      physics: const AlwaysScrollableScrollPhysics(),
                      padding: const EdgeInsets.fromLTRB(20, 8, 20, 28),
                      children: [
                        const EmptyState(
                          icon: Icons.sync_problem_rounded,
                          title: 'Chưa đọc được loại lô',
                          message: 'Chưa mở được lượt cân mới. Tải lại để thử tiếp.',
                        ),
                        OutlinedButton(onPressed: _refresh, child: const Text('Tải lại')),
                      ],
                    );
                  }
                  if (tab == GradingTab.weigh && canWeigh) {
                    return WeighTab(
                      batchCode: code,
                      status: summary!.batchStatus,
                      crabType: summary.crabType,
                      hasHolding: hasHolding!,
                      arrivedAt: session.arrivedAt,
                      visit: visit,
                      checking: visitValue?.isLoading ?? false,
                      header: header,
                      onOpen: () => _tab = GradingTab.weigh,
                    );
                  }
                  if (tab == GradingTab.handled) {
                    return HandledTab(
                      decisions: handled,
                      bySpec: summary?.bySpec ?? const [],
                      crabType: crabType,
                      canEdit: hasSession && (visit != null ? visit.canDecide : arrived),
                    );
                  }
                  // Chỉ bám theo con vừa đo lại khi tôi còn việc phải làm với nó; còn lại giữ vị trí trong hàng chờ.
                  final pinned = _pinnedCrab == null ? -1 : queue.indexWhere((d) => d.crabCode == _pinnedCrab && role(d).order == 0);
                  final index = pinned >= 0 ? pinned : min(_pos, queue.length - 1);
                  return ListView(
                    physics: const AlwaysScrollableScrollPhysics(),
                    padding: const EdgeInsets.fromLTRB(20, 8, 20, 28),
                    children: [
                      ?header,
                      if (queue.isEmpty)
                        EmptyState(
                          icon: Icons.check_circle_outline_rounded,
                          title: 'Không có con nào chờ duyệt',
                          message: summary != null && summary.notMeasured > 0
                              ? ['Còn ${summary.notMeasured} con chưa cân.', ?closed].join(' ')
                              : null,
                        )
                      else ...[
                        if (queue.length > 1) _Pager(index: index, total: queue.length, onGo: _go),
                        _waitingCard(
                          queue[index],
                          role(queue[index]),
                          ruleSetOf(ruleSets, summary?.crabType, queue[index].ruleSetVersion),
                          !tasks.hasValue,
                          crabType,
                          session == null ? Weigher.none : (arrived ? Weigher.arrived : Weigher.assigned),
                          blocked: visit != null && !visit.canDecide,
                          underCheck: visit?.underCheck.contains(queue[index].crabCode) ?? false,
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

  /// [blocked]: buổi kiểm đang tạm dừng hoặc người được phân chưa điểm danh hôm nay, chỉ xem.
  /// [underCheck]: con này đang chờ kết luận hộp trống hoặc cua chết, không ai chốt được.
  Widget _waitingCard(
    GradeDecision d,
    DecisionRole role,
    GradeRuleSet? ruleSet,
    bool checking,
    String? crabType,
    Weigher weigher, {
    required bool blocked,
    required bool underCheck,
  }) {
    void pin(String crabCode) => setState(() => _pinnedCrab = crabCode);
    // Hồ sơ cũ còn thiếu chiều dài mai thì người được cân lô bổ sung, nên cũng khoá khi buổi kiểm bị khoá.
    final locked = underCheck || blocked && (role == DecisionRole.session || d.qcHeld && d.needsCaliper && weigher != Weigher.none);
    return DecisionCard(
      key: ValueKey(d.decisionNo),
      decision: d,
      ruleSet: ruleSet,
      actions: locked
          ? QcNote(
              underCheck
                  ? 'Con này đang chờ kết luận ở thẻ Buổi thu hoạch phía trên nên chưa chốt được.'
                  : 'Buổi kiểm đang tạm dừng hoặc bạn chưa điểm danh hôm nay, nên chưa chốt được con này.',
            )
          : DecisionActions(decision: d, role: role, checking: checking, weigher: weigher, onRemeasured: pin, crabType: crabType),
      extra: !locked && role == DecisionRole.session && !d.needsCaliper
          ? Padding(padding: const EdgeInsets.only(top: 8), child: CaliperButton(decision: d, onRemeasured: pin))
          : null,
    );
  }
}

/// "Con 2 / 5" với nút lùi, tới để xem con khác trong hàng chờ.
class _Pager extends StatelessWidget {
  const _Pager({required this.index, required this.total, required this.onGo});
  final int index;
  final int total;
  final ValueChanged<int> onGo;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 10),
    child: Row(
      children: [
        Semantics(
          label: 'Con trước',
          child: CircleIconButton(
            icon: Icons.chevron_left_rounded,
            foreground: index == 0 ? AppColors.surfaceMuted : AppColors.ink,
            onTap: index == 0 ? null : () => onGo(index - 1),
          ),
        ),
        Expanded(
          child: Text('Con ${index + 1} / $total', textAlign: TextAlign.center, style: Theme.of(context).textTheme.titleMedium),
        ),
        Semantics(
          label: 'Con sau',
          child: CircleIconButton(
            icon: Icons.chevron_right_rounded,
            foreground: index >= total - 1 ? AppColors.surfaceMuted : AppColors.ink,
            onTap: index >= total - 1 ? null : () => onGo(index + 1),
          ),
        ),
      ],
    ),
  );
}
