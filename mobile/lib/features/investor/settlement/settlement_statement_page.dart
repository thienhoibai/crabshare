import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/settlement_repository.dart';
import '../home/investor_todos.dart';
import '../widgets/investor_ui.dart';

/// Sao kê quyết toán của một Lô: bốn số của tôi ở đầu, bảng của Lô, góp ý & gửi góp ý trực tiếp.
class SettlementStatementPage extends ConsumerStatefulWidget {
  const SettlementStatementPage({super.key, required this.id});
  final int id;

  @override
  ConsumerState<SettlementStatementPage> createState() =>
      _SettlementStatementPageState();
}

class _SettlementStatementPageState
    extends ConsumerState<SettlementStatementPage> {
  static String _minus(int amount) => formatVnd(amount == 0 ? 0 : -amount);

  Future<void> _openFeedbackSheet(SettlementStatement s) async {
    final palette = AppPalette.of(context);
    final ctrl = TextEditingController();
    bool busy = false;
    String? error;

    final sent = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      useSafeArea: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModalState) => Padding(
          padding: EdgeInsets.fromLTRB(
            20,
            18,
            20,
            20 + MediaQuery.viewInsetsOf(ctx).bottom,
          ),
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text(
                'Gửi góp ý quyết toán',
                style: Theme.of(ctx).textTheme.titleLarge,
              ),
              const SizedBox(height: 4),
              Text(
                'Lô ${s.batchCode}, lần tính ${s.revisionNo}. Bảng chưa chốt chi trả cho tới khi góp ý được trả lời.',
                style: Theme.of(ctx).textTheme.bodySmall,
              ),
              const SizedBox(height: 12),
              TextField(
                controller: ctrl,
                minLines: 4,
                maxLines: 6,
                maxLength: 1000,
                onChanged: (_) => setModalState(() {}),
                decoration: const InputDecoration(
                  labelText: 'Nội dung góp ý (tối thiểu 10 ký tự)',
                  hintText: 'Nêu rõ số liệu hoặc chứng từ cần đối chiếu…',
                ),
              ),
              if (error != null) ...[
                const SizedBox(height: 6),
                Text(error!, style: TextStyle(color: palette.danger)),
              ],
              const SizedBox(height: 12),
              FilledButton(
                style: FilledButton.styleFrom(backgroundColor: palette.accent),
                onPressed: (ctrl.text.trim().length < 10 || busy)
                    ? null
                    : () async {
                        setModalState(() {
                          busy = true;
                          error = null;
                        });
                        try {
                          await ref
                              .read(settlementRepositoryProvider)
                              .sendFeedback(s.id, ctrl.text);
                          if (ctx.mounted) Navigator.of(ctx).pop(true);
                        } catch (e) {
                          setModalState(() {
                            error = apiErrorMessage(e);
                            busy = false;
                          });
                        }
                      },
                child: Text(busy ? 'Đang gửi…' : 'Gửi góp ý'),
              ),
            ],
          ),
        ),
      ),
    );
    ctrl.dispose();

    if (sent == true && mounted) {
      ref.invalidate(settlementStatementProvider(widget.id));
      ref.invalidate(mySettlementsProvider);
      ref.invalidate(investorTodosProvider);
      showAppToast(context, 'Đã gửi góp ý bảng quyết toán.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final provider = settlementStatementProvider(widget.id);
    final statement = ref.watch(provider);
    final loaded = statement.value;
    final text = Theme.of(context).textTheme;

    return Scaffold(
      body: SubPageBody<SettlementStatement>(
        title: loaded == null
            ? 'Quyết toán'
            : 'Quyết toán Lô ${loaded.batchCode}',
        value: statement,
        onRefresh: () => ref.refresh(provider.future),
        children: (s) {
          final mine = s.mine;
          final open = s.feedbackOpen();
          return [
            Text(s.batchTitle, style: text.titleLarge),
            const SizedBox(height: 8),
            Wrap(
              spacing: 6,
              runSpacing: 6,
              children: [
                StatusPill(kind: 'settlement', value: s.status),
                if (s.isLiquidation)
                  InfoChip(
                    label: 'Lô thanh lý sớm',
                    background: palette.danger.withValues(alpha: 0.12),
                    foreground: palette.danger,
                  ),
              ],
            ),
            const SizedBox(height: 14),
            if (mine != null)
              FactGrid(
                facts: [
                  Fact('Vốn hoàn', formatVnd(mine.capitalReturn)),
                  Fact(
                    'Phần chia',
                    formatVnd(mine.profitShare),
                    color: mine.profitShare < 0 ? palette.danger : null,
                  ),
                  Fact(
                    'Tôi thực nhận',
                    formatVnd(mine.netPayout),
                    color: palette.success,
                  ),
                  Fact(
                    'Chi trả',
                    mine.payoutStatus == null
                        ? 'Chưa chi'
                        : statusLabel('instruction', mine.payoutStatus),
                  ),
                ],
              ),
            const SectionHeader(title: 'Bảng của Lô'),
            AppCard(
              child: KeyValueList(
                rows: [
                  ('Doanh thu thực thu', formatVnd(s.actualRevenue)),
                  (
                    'Phí nền tảng (${formatCount(s.platformFeeRatePct)}%)',
                    _minus(s.platformFee),
                  ),
                  ('Chi phí được trừ', _minus(s.lockedStandardCost)),
                  ('Còn lại sau phí và chi phí', formatVnd(s.revenuePool)),
                  (
                    'Thù lao người nuôi (${formatCount(s.operatorSharePct)}%)',
                    _minus(s.operatorRemuneration),
                  ),
                  ('Chia cho nhà đầu tư', formatVnd(s.distributable)),
                ],
              ),
            ),
            MoreSection(
              label: 'Chi tiết',
              children: [
                KeyValueList(
                  rows: [
                    ('Lần tính', '${s.revisionNo}'),
                    ('Số nhà đầu tư', '${s.investorCount}'),
                    ('Tổng vốn của Lô', formatVnd(s.totalCapital)),
                    ('Đã giải ngân theo mốc', formatVnd(s.disbursedTotal)),
                    if (mine != null && mine.taxWithheld > 0)
                      ('Thuế khấu trừ của tôi', _minus(mine.taxWithheld)),
                  ],
                ),
              ],
            ),
            if (open || s.feedback.isNotEmpty) ...[
              SectionHeader(
                title: 'Góp ý bảng quyết toán',
                actionLabel: open ? 'Viết góp ý' : null,
                onAction: open ? () => _openFeedbackSheet(s) : null,
              ),
              if (open && s.feedbackDeadline != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 10),
                  child: QuietNote(
                    'Nhận góp ý tới ${dateTimeText(s.feedbackDeadline!)}.',
                  ),
                ),
              if (s.feedback.isEmpty)
                const AppCard(
                  child: Text('Chưa có góp ý nào trên bảng quyết toán này.'),
                )
              else
                for (final f in s.feedback) ...[
                  AppCard(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${f.authorName}${f.isMine ? ' (bạn)' : ''}',
                                style: const TextStyle(
                                  fontWeight: FontWeight.w700,
                                ),
                              ),
                            ),
                            StatusPill(kind: 'feedback', value: f.status),
                          ],
                        ),
                        const SizedBox(height: 2),
                        Text(
                          dateTimeText(f.createdAt),
                          style: text.bodySmall,
                        ),
                        const SizedBox(height: 6),
                        Text(f.content),
                        if (f.response != null && f.response!.isNotEmpty) ...[
                          const SizedBox(height: 8),
                          Container(
                            padding: const EdgeInsets.all(10),
                            decoration: BoxDecoration(
                              color: f.status == 'Unresolved'
                                  ? palette.danger.withValues(alpha: 0.08)
                                  : palette.success.withValues(alpha: 0.08),
                              borderRadius: BorderRadius.circular(12),
                            ),
                            child: Text(
                              'Trả lời${f.respondedAt != null ? ' lúc ${dateTimeText(f.respondedAt!)}' : ''}: ${f.response}',
                              style: TextStyle(
                                fontSize: 13,
                                color: f.status == 'Unresolved'
                                    ? palette.danger
                                    : palette.success,
                              ),
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 10),
                ],
              if (open) ...[
                const SizedBox(height: 4),
                FilledButton.icon(
                  style: FilledButton.styleFrom(backgroundColor: palette.accent),
                  onPressed: () => _openFeedbackSheet(s),
                  icon: const Icon(Icons.rate_review_outlined, size: 18),
                  label: const Text('Gửi góp ý'),
                ),
              ],
            ],
          ];
        },
      ),
    );
  }
}
