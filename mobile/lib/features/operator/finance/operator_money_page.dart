import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/lifecycle_stepper.dart';
import '../../investor/data/settlement_repository.dart';
import '../measure/work_common.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Tiền, Chi phí, Biểu quyết & Thăm trại của một Lô (`/o/batches/:code/money`).
class OperatorMoneyPage extends ConsumerStatefulWidget {
  const OperatorMoneyPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<OperatorMoneyPage> createState() => _OperatorMoneyPageState();
}

class _OperatorMoneyPageState extends ConsumerState<OperatorMoneyPage> {
  static const _closingStages = {'Selling', 'Liquidating', 'Settling', 'Settled', 'Closed'};
  static const _noActuals = {'Draft', 'PendingApproval', 'NeedsRevision', 'Rejected', 'Cancelled', 'Closed'};

  BatchDetailModel? _batch;
  BatchMoneySummary? _money;
  List<OperatorDecisionItem>? _decisions;
  List<SiteVisitItem>? _visits;
  List<SettlementConditionItem>? _readiness;
  bool _loading = true;
  Object? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = _batch == null;
      _error = null;
    });
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final batch = await repo.batchDetail(widget.batchCode);
      final inSettlement = _closingStages.contains(batch.status);
      final (money, decisions, visits, readiness) = await (
        repo.moneySummary(widget.batchCode).catchError((_) => const BatchMoneySummary(contributed: 0, disbursed: 0, heldInAccount: 0)),
        batch.batchMode == 'P' ? repo.decisions(widget.batchCode).catchError((_) => const <OperatorDecisionItem>[]) : Future.value(const <OperatorDecisionItem>[]),
        batch.batchMode == 'P' ? repo.siteVisits(widget.batchCode).catchError((_) => const <SiteVisitItem>[]) : Future.value(const <SiteVisitItem>[]),
        inSettlement ? repo.settlementReadiness(widget.batchCode).catchError((_) => const <SettlementConditionItem>[]) : Future.value(const <SettlementConditionItem>[]),
      ).wait;
      if (!mounted) return;
      setState(() {
        _batch = batch;
        _money = money;
        _decisions = decisions;
        _visits = visits;
        _readiness = readiness;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e;
        _loading = false;
      });
    }
  }

  Future<void> _recordActualCost(BatchCostPlanModel plan) async {
    if (plan.items.isEmpty) return;
    var itemId = plan.items.first.costItemId;
    final amountCtrl = TextEditingController();
    final refCtrl = TextEditingController();
    final noteCtrl = TextEditingController();
    var incurredOn = DateTime.now().toIso8601String().split('T').first;
    var busy = false;
    String? err;

    final ok = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final amount = int.tryParse(amountCtrl.text.trim()) ?? 0;
          final valid = amount > 0 && refCtrl.text.trim().isNotEmpty;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Ghi chi phí thực tế', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 12),
                    DropdownButtonFormField<int>(
                      initialValue: itemId,
                      decoration: const InputDecoration(labelText: 'Khoản chi'),
                      items: [for (final i in plan.items) DropdownMenuItem(value: i.costItemId, child: Text(i.description))],
                      onChanged: (v) => setModal(() => itemId = v ?? itemId),
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        Expanded(child: TextField(controller: amountCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số tiền (đ)'), onChanged: (_) => setModal(() {}))),
                        const SizedBox(width: 10),
                        Expanded(child: TextFormField(initialValue: incurredOn, decoration: const InputDecoration(labelText: 'Ngày chi (YYYY-MM-DD)'), onChanged: (v) => incurredOn = v.trim())),
                      ],
                    ),
                    const SizedBox(height: 8),
                    TextField(controller: refCtrl, decoration: const InputDecoration(labelText: 'Số chứng từ / mã chuyển khoản'), onChanged: (_) => setModal(() {})),
                    const SizedBox(height: 8),
                    TextField(controller: noteCtrl, maxLines: 2, decoration: const InputDecoration(labelText: 'Ghi chú (tuỳ chọn)')),
                    if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).recordActualCost(
                                  widget.batchCode,
                                  costItemId: itemId,
                                  amount: amount,
                                  incurredOn: incurredOn,
                                  documentRef: refCtrl.text.trim(),
                                  note: noteCtrl.text.trim().isEmpty ? null : noteCtrl.text.trim(),
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang ghi…' : 'Ghi chi phí thực tế'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    amountCtrl.dispose();
    refCtrl.dispose();
    noteCtrl.dispose();
    if (ok == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã ghi chi phí thực tế.');
    }
  }

  Future<void> _proposeVote(String batchStatus) async {
    const liquidationStages = {'Sourcing', 'InProduction', 'Harvesting', 'Selling'};
    var kind = liquidationStages.contains(batchStatus) ? 'EarlyLiquidation' : 'SurplusSale';
    final propCtrl = TextEditingController();
    final hrsCtrl = TextEditingController(text: '72');
    var busy = false;
    String? err;

    final ok = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final hrs = int.tryParse(hrsCtrl.text.trim()) ?? 72;
          final valid = propCtrl.text.trim().length >= 10 && hrs >= 1 && hrs <= 336;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Mở biểu quyết nhà đầu tư', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 10),
                    Wrap(
                      spacing: 8,
                      children: [
                        ChoiceChip(
                          label: const Text('Thanh lý sớm'),
                          selected: kind == 'EarlyLiquidation',
                          onSelected: !liquidationStages.contains(batchStatus) ? null : (_) => setModal(() => kind = 'EarlyLiquidation'),
                        ),
                        ChoiceChip(
                          label: const Text('Bán phần dư'),
                          selected: kind == 'SurplusSale',
                          onSelected: (_) => setModal(() => kind = 'SurplusSale'),
                        ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    TextField(
                      controller: propCtrl,
                      maxLines: 3,
                      maxLength: 1000,
                      decoration: const InputDecoration(labelText: 'Nội dung đề xuất (tối thiểu 10 ký tự)'),
                      onChanged: (_) => setModal(() {}),
                    ),
                    const SizedBox(height: 8),
                    TextField(
                      controller: hrsCtrl,
                      keyboardType: TextInputType.number,
                      decoration: const InputDecoration(labelText: 'Thời gian biểu quyết (giờ, 1–336)'),
                      onChanged: (_) => setModal(() {}),
                    ),
                    if (err != null) Text(err!, style: const TextStyle(color: AppColors.danger)),
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).proposeDecision(
                                  widget.batchCode,
                                  kind: kind,
                                  proposal: propCtrl.text.trim(),
                                  votingHours: hrs,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang mở…' : 'Mở biểu quyết'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    propCtrl.dispose();
    hrsCtrl.dispose();
    if (ok == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã mở biểu quyết.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final b = _batch;
    final m = _money;
    final plan = b?.costPlan;
    final canRecordCost = b != null && plan != null && plan.status == 'Locked' && !_noActuals.contains(b.status);
    final decisions = _decisions ?? const <OperatorDecisionItem>[];
    final visits = _visits ?? const <SiteVisitItem>[];
    final readiness = _readiness ?? const <SettlementConditionItem>[];
    final profile = ref.watch(operatorProfileProvider).value;
    final isOwner = profile?.isOwner ?? true;

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: _load,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(title: 'Tiền & Chi phí · ${widget.batchCode}'),
              const SizedBox(height: 14),
              if (_loading)
                const LoadingSkeleton(rows: 3)
              else if (_error != null)
                ErrorView(message: apiErrorMessage(_error!), onRetry: _load)
              else if (b != null) ...[
                if (m != null)
                  FactGrid(
                    facts: [
                      Fact('Đã góp', formatVnd(m.contributed)),
                      Fact('Đã giải ngân', formatVnd(m.disbursed), color: palette.success),
                      Fact('Còn trong TK Lô', formatVnd(m.heldInAccount), color: palette.info),
                      Fact('Mục tiêu', formatVnd(b.targetCapital)),
                    ],
                  ),
                const SizedBox(height: 14),
                if (plan != null) ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text('Kế hoạch chi phí (${plan.items.length} khoản)', style: Theme.of(context).textTheme.titleMedium)),
                            if (canRecordCost)
                              FilledButton.tonal(
                                onPressed: () => _recordActualCost(plan),
                                child: const Text('Ghi thực tế'),
                              ),
                          ],
                        ),
                        const SizedBox(height: 8),
                        for (final i in plan.items) ...[
                          Row(
                            children: [
                              Expanded(
                                child: Column(
                                  crossAxisAlignment: CrossAxisAlignment.start,
                                  children: [
                                    Text(i.description, style: const TextStyle(fontWeight: FontWeight.w600)),
                                    Text('${formatNumber(i.quantity, i.unit)} × ${formatVnd(i.unitPrice)}', style: Theme.of(context).textTheme.bodySmall),
                                  ],
                                ),
                              ),
                              Column(
                                crossAxisAlignment: CrossAxisAlignment.end,
                                children: [
                                  Text(formatVnd(i.amount), style: const TextStyle(fontWeight: FontWeight.w700)),
                                  Text('Thực: ${formatVnd(i.actualAmount)}', style: Theme.of(context).textTheme.bodySmall),
                                ],
                              ),
                            ],
                          ),
                          const Divider(height: 14),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 12),
                ],
                AppCard(
                  child: BatchLifecycleFlow(status: b.status),
                ),
                if (readiness.isNotEmpty) ...[
                  const SectionHeader(title: 'Điều kiện chờ quyết toán'),
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        for (final c in readiness) ...[
                          Row(
                            children: [
                              Icon(c.met ? Icons.check_circle_rounded : Icons.error_outline_rounded, size: 18, color: c.met ? palette.success : palette.danger),
                              const SizedBox(width: 8),
                              Expanded(child: Text(c.description)),
                              if (!c.met) Text('Còn ${c.pending}', style: TextStyle(color: palette.danger, fontSize: 12.5)),
                            ],
                          ),
                          const SizedBox(height: 6),
                        ],
                      ],
                    ),
                  ),
                ],
                if (b.batchMode == 'P') ...[
                  SectionHeader(
                    title: 'Biểu quyết NĐT (${decisions.length})',
                    actionLabel: isOwner ? '+ Mở biểu quyết' : null,
                    onAction: isOwner ? () => _proposeVote(b.status) : null,
                  ),
                  if (decisions.isEmpty)
                    const Text('Chưa có biểu quyết nào.')
                  else
                    for (final d in decisions) ...[
                      AppCard(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Row(
                              children: [
                                Expanded(child: Text(statusLabel('decisionKind', d.kind), style: Theme.of(context).textTheme.titleMedium)),
                                StatusPill(kind: 'decision', value: d.status),
                              ],
                            ),
                            const SizedBox(height: 6),
                            Text(d.proposal),
                            const SizedBox(height: 8),
                            SoftProgressBar(value: d.yesPct / 100, color: palette.success),
                            const SizedBox(height: 4),
                            Text('Đồng ý ${d.yesPct.toStringAsFixed(1)}% · Không ${d.noPct.toStringAsFixed(1)}%', style: Theme.of(context).textTheme.bodySmall),
                          ],
                        ),
                      ),
                      const SizedBox(height: 10),
                    ],
                ],
                if (visits.isNotEmpty)
                  MoreSection(
                    label: 'Biên bản thăm trại (${visits.length})',
                    children: [
                      for (final v in visits) ...[
                        AppCard(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text('${v.reportNo}${v.visitedAt != null ? ' · ${formatDate(v.visitedAt!)}' : ''}', style: const TextStyle(fontWeight: FontWeight.w700)),
                              Text('Hộp: ${v.boxCodes.join(', ')} · Thấy ${v.crabsSeen} con', style: Theme.of(context).textTheme.bodySmall),
                              const SizedBox(height: 4),
                              Text(v.findings),
                            ],
                          ),
                        ),
                        const SizedBox(height: 8),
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

/// Màn danh sách & chi tiết Quyết toán của Hộ nuôi (`/o/settlements`, chỉ đọc).
class OperatorSettlementsPage extends ConsumerStatefulWidget {
  const OperatorSettlementsPage({super.key});

  @override
  ConsumerState<OperatorSettlementsPage> createState() => _OperatorSettlementsPageState();
}

class _OperatorSettlementsPageState extends ConsumerState<OperatorSettlementsPage> {
  Future<void> _openStatement(OperatorSettlementSummary summary) async {
    showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => const Center(child: CircularProgressIndicator()),
    );
    SettlementStatement? detail;
    Object? err;
    try {
      detail = await ref.read(operatorExtendedRepositoryProvider).settlementDetail(summary.settlementId);
    } catch (e) {
      err = e;
    }
    if (!mounted) return;
    Navigator.of(context, rootNavigator: true).pop();
    if (err != null || detail == null) {
      showAppToast(context, apiErrorMessage(err ?? 'Không tải được bảng quyết toán.'), error: true);
      return;
    }

    await showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => SafeArea(
        child: DraggableScrollableSheet(
          expand: false,
          initialChildSize: 0.85,
          maxChildSize: 0.95,
          builder: (ctx, scrollCtrl) => ListView(
            controller: scrollCtrl,
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 28),
            children: [
              Row(
                children: [
                  Expanded(child: Text('${detail!.batchCode} · Lần tính ${detail.revisionNo}', style: Theme.of(ctx).textTheme.titleLarge)),
                  StatusPill(kind: 'settlement', value: detail.status),
                ],
              ),
              Text(detail.batchTitle, style: Theme.of(ctx).textTheme.bodySmall),
              const SizedBox(height: 12),
              KeyValueList(
                rows: [
                  ('Doanh thu thực thu', formatVnd(detail.actualRevenue)),
                  ('Còn lại sau phí & chi phí', formatVnd(detail.revenuePool)),
                  ('Thù lao người nuôi (${detail.operatorSharePct.toStringAsFixed(1)}%)', formatVnd(detail.operatorRemuneration)),
                  ('Chia cho nhà đầu tư', formatVnd(detail.distributable)),
                ],
              ),
              if (detail.feedback.isNotEmpty) ...[
                const SectionHeader(title: 'Góp ý từ nhà đầu tư'),
                for (final f in detail.feedback) ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text(f.authorName, style: const TextStyle(fontWeight: FontWeight.w700))),
                            StatusPill(kind: 'feedback', value: f.status),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text(f.content),
                        if (f.response != null && f.response!.isNotEmpty) ...[
                          const SizedBox(height: 4),
                          Text('Admin: ${f.response}', style: Theme.of(ctx).textTheme.bodySmall),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 8),
                ],
              ],
            ],
          ),
        ),
      ),
    );
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final async = ref.watch(operatorSettlementsProvider);
    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<OperatorSettlementSummary>>(
          value: async,
          onRefresh: () => ref.refresh(operatorSettlementsProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Quyết toán Lô'),
          ),
          data: (list) => ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Quyết toán Lô'),
              const SizedBox(height: 12),
              if (list.isEmpty)
                const EmptyState(icon: Icons.account_balance_outlined, title: 'Chưa có bảng quyết toán nào được công bố')
              else
                for (final s in list) ...[
                  AppCard(
                    onTap: () => _openStatement(s),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text(s.batchTitle, style: Theme.of(context).textTheme.titleMedium)),
                            StatusPill(kind: 'settlement', value: s.status),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text(s.batchCode, style: Theme.of(context).textTheme.bodySmall),
                        const SizedBox(height: 8),
                        Row(
                          children: [
                            Expanded(child: Text('Sau chi phí: ${formatVnd(s.revenuePool)}', style: TextStyle(fontWeight: FontWeight.w700, color: palette.accentText))),
                            if (s.openFeedback > 0) Text('${s.openFeedback} góp ý chờ', style: TextStyle(color: palette.warning, fontSize: 13)),
                          ],
                        ),
                      ],
                    ),
                  ),
                  const SizedBox(height: 10),
                ],
            ],
          ),
        ),
      ),
    );
  }
}
