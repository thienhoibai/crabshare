import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/survival.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/decision_repository.dart';
import '../investor_routes.dart';
import '../widgets/investor_ui.dart';

/// Hậu quả khi cuộc biểu quyết được thông qua; chỉ hiện trong hộp xác nhận.
const _effects = {
  'EarlyLiquidation': 'Nếu thông qua: Lô thanh lý sớm, các mốc chưa giải ngân dừng lại, cua còn lại được bán rồi quyết toán.',
  'SurplusSale': 'Nếu chọn giảm giá: cua còn lại được bán thêm một đợt trên trang mua sỉ với giá thấp hơn. Nếu chọn dừng bán: cua được chia cho nhà đầu tư theo tỷ lệ vốn.',
};

/// Hỏi lại trước khi gửi phiếu, rồi gửi bằng [send] và báo kết quả ở đáy màn hình.
Future<void> confirmVote(
  BuildContext context,
  Decision decision,
  String choice,
  Future<void> Function(Decision decision, String choice) send,
) async {
  final label = choiceLabels(decision.kind)[choice]!;
  final confirmed = await showConfirmSheet(
    context,
    title: 'Biểu quyết: $label',
    message: [
      if (_effects[decision.kind] != null) _effects[decision.kind]!,
      'Phiếu tính theo vốn đã chốt của bạn và không đổi lại được.',
    ].join('\n\n'),
    confirmLabel: 'Gửi phiếu ${label.toLowerCase()}',
    // Nút đỏ cho lựa chọn làm Lô dừng: phiếu thanh lý là "Đồng ý", phiếu khác là "Không đồng ý".
    danger: (choice == 'Yes') == (decision.kind == 'EarlyLiquidation'),
  );
  if (confirmed == null || !context.mounted) return;
  try {
    await send(decision, choice);
    if (context.mounted) showAppToast(context, 'Đã ghi nhận phiếu của bạn.');
  } catch (error) {
    if (context.mounted) showAppToast(context, apiErrorMessage(error), error: true);
  }
}

/// Một cuộc biểu quyết: đề xuất, hai thanh vốn đồng ý và không đồng ý, hạn, và hai nút khi tôi còn quyền biểu quyết.
class DecisionCard extends StatefulWidget {
  const DecisionCard({super.key, required this.decision, required this.onVote, this.showBatch = false});
  final Decision decision;
  final Future<void> Function(Decision decision, String choice) onVote;
  final bool showBatch;

  @override
  State<DecisionCard> createState() => _DecisionCardState();
}

class _DecisionCardState extends State<DecisionCard> {
  bool _sending = false;

  Future<void> _vote(String choice) async {
    setState(() => _sending = true);
    await confirmVote(context, widget.decision, choice, widget.onVote);
    if (mounted) setState(() => _sending = false);
  }

  Widget _noButton(String label, {required Color color}) => OutlinedButton(
    style: outlinedPillStyle(color: color),
    onPressed: _sending ? null : () => _vote('No'),
    child: Text(label),
  );

  Widget _yesButton(String label) => FilledButton(
    style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(52)),
    onPressed: _sending ? null : () => _vote('Yes'),
    child: Text(label),
  );

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    final text = Theme.of(context).textTheme;
    final liquidation = d.kind == 'EarlyLiquidation';
    final choice = choiceLabels(d.kind);
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  '${statusLabel('decisionKind', d.kind)}${widget.showBatch ? ' · Lô ${d.batchCode}' : ''}',
                  style: text.titleMedium,
                ),
              ),
              const SizedBox(width: 8),
              StatusPill(kind: 'decision', value: d.status),
            ],
          ),
          const SizedBox(height: 8),
          Text(d.proposal),
          if (d.source == 'AutoSurvival')
            Text('Hệ thống mở khi tỷ lệ sống xuống mốc ${d.triggerThresholdPct}%', style: text.bodySmall),
          if (d.source == 'Operator' && liquidation) Text('Người nuôi đề nghị', style: text.bodySmall),
          if (liquidation && d.survival != null) ...[
            const SizedBox(height: 8),
            _SurvivalFacts(vote: d.survival!, open: d.isOpen),
          ],
          if (liquidation)
            Align(
              alignment: Alignment.centerLeft,
              child: TextButton(
                onPressed: () => context.push(InvestorRoutes.portfolioTab(d.batchCode, 'nhat-trinh')),
                child: const Text('Xem ảnh cua chết trong nhật trình'),
              ),
            ),
          if (closeNote(d.kind, d.closeReason) != null) ...[
            const SizedBox(height: 8),
            Text(closeNote(d.kind, d.closeReason)!, style: text.bodySmall),
          ],
          const SizedBox(height: 12),
          _CapitalBar(label: choice['Yes']!, capital: d.yesCapital, pct: d.yesPct, eligible: d.eligibleCapital, color: liquidation ? AppColors.danger : AppColors.success),
          const SizedBox(height: 8),
          _CapitalBar(label: choice['No']!, capital: d.noCapital, pct: d.noPct, eligible: d.eligibleCapital, color: liquidation ? AppColors.success : AppColors.danger),
          const SizedBox(height: 10),
          Text(
            [
              d.isOpen ? 'Hạn ${dateTimeText(d.closesAt)}' : 'Kết thúc ${dateTimeText(d.decidedAt ?? d.closesAt)}',
              if (d.myChoice != null) 'Bạn đã chọn: ${choice[d.myChoice] ?? d.myChoice}',
            ].join(' · '),
            style: text.bodySmall,
          ),
          if (d.canVote) ...[
            const SizedBox(height: 12),
            if (liquidation || d.kind == 'SurplusSale') ...[
              Text(
                liquidation ? liquidationRules : 'Bên nhiều vốn hơn thắng. Hoà hoặc không ai bỏ phiếu thì giảm giá.',
                style: text.bodySmall,
              ),
              const SizedBox(height: 10),
              // Hai nhãn dài nên xếp dọc: xếp ngang trên máy hẹp thì chữ bị gãy.
              _noButton(choice['No']!, color: AppColors.ink),
              const SizedBox(height: 8),
              _yesButton(choice['Yes']!),
            ] else
              Row(
                children: [
                  Expanded(child: _noButton(choice['No']!, color: AppColors.danger)),
                  const SizedBox(width: 10),
                  Expanded(child: _yesButton(choice['Yes']!)),
                ],
              ),
          ],
        ],
      ),
    );
  }
}

/// Số liệu để nhà đầu tư quyết định. Chỗ chưa có căn cứ thì nói rõ, không suy ra từ số khác.
class _SurvivalFacts extends StatelessWidget {
  const _SurvivalFacts({required this.vote, required this.open});
  final SurvivalVote vote;
  final bool open;

  @override
  Widget build(BuildContext context) => KeyValueList(
    rows: [
      ('Lúc mở phiếu', aliveText(vote.baseCount, vote.deadAtOpen)),
      (open ? 'Hiện tại' : 'Lúc chốt', aliveText(vote.baseCount, vote.deadLatest)),
      if (open) ...[
        ('Ngày nuôi còn lại', vote.remainingDays == null ? noData : '${vote.remainingDays} ngày'),
        ('Vốn đã giải ngân', formatVnd(vote.disbursedCapital)),
        ('Vốn chưa giải ngân', formatVnd(vote.undisbursedCapital)),
        ('Chi phí dự kiến còn lại', noData),
        if (vote.myCapital != null && vote.myWeightPct != null)
          ('Vốn của bạn', '${formatVnd(vote.myCapital!)} (${formatCount(vote.myWeightPct!)}% quyền biểu quyết)'),
      ],
    ],
  );
}

class _CapitalBar extends StatelessWidget {
  const _CapitalBar({required this.label, required this.capital, required this.pct, required this.eligible, required this.color});
  final String label;
  final int capital, eligible;
  final double pct;
  final Color color;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Row(
          children: [
            Expanded(child: Text(label, style: const TextStyle(fontWeight: FontWeight.w600))),
            Text('${formatVnd(capital)} · ${formatCount(pct)}%', style: Theme.of(context).textTheme.bodySmall),
          ],
        ),
        const SizedBox(height: 4),
        SoftProgressBar(value: eligible <= 0 ? 0 : capital / eligible, color: color),
      ],
    );
  }
}
