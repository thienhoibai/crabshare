import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/contract_sheet.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Hợp đồng góp vốn của Hộ nuôi (`/o/contracts`): ký ngay trong app bằng PDF + SHA-256.
/// Lô ký trước trả sau: nhà đầu tư ký và chuyển tiền trước, hộ nuôi ký sau cùng. Lô cũ: ai ký trước cũng được.
class OperatorContractsPage extends ConsumerStatefulWidget {
  const OperatorContractsPage({super.key});

  @override
  ConsumerState<OperatorContractsPage> createState() => _OperatorContractsPageState();
}

class _OperatorContractsPageState extends ConsumerState<OperatorContractsPage> {
  String _tab = 'mine';

  bool _matches(OperatorContractSummary c, String tab) => switch (tab) {
    'mine' => c.waitsForMe,
    'investor' => c.group == 'AwaitingOther',
    'done' => c.group == 'Done',
    _ => true,
  };

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final async = ref.watch(operatorContractsProvider);
    final all = async.value ?? const <OperatorContractSummary>[];
    final mineCount = all.where((c) => _matches(c, 'mine')).length;
    final activeTab = (_tab == 'mine' && all.isNotEmpty && mineCount == 0) ? 'all' : _tab;
    final shown = [for (final c in all) if (_matches(c, activeTab)) c];

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<OperatorContractSummary>>(
          value: async,
          onRefresh: () => ref.refresh(operatorContractsProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Hợp đồng góp vốn'),
          ),
          data: (_) => ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Hợp đồng góp vốn'),
              const SizedBox(height: 6),
              Text(
                'Lô mới: nhà đầu tư ký và chuyển tiền trước, bạn ký sau cùng. Lô cũ: ai ký trước cũng được.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
              const SizedBox(height: 12),
              PillTabs(
                items: [
                  PillTabItem(id: 'mine', label: 'Chờ tôi ký', count: mineCount),
                  const PillTabItem(id: 'investor', label: 'Chờ NĐT'),
                  const PillTabItem(id: 'done', label: 'Đủ chữ ký'),
                  PillTabItem(id: 'all', label: 'Tất cả (${all.length})'),
                ],
                selectedId: activeTab,
                onChanged: (v) => setState(() => _tab = v),
                expand: false,
              ),
              const SizedBox(height: 14),
              if (shown.isEmpty)
                const EmptyState(icon: Icons.description_outlined, title: 'Không có hợp đồng nào ở mục này')
              else
                for (final c in shown) ...[
                  AppCard(
                    onTap: () async {
                      await showContractSheet(
                        context,
                        contractId: c.contractId,
                        waitingForRole: c.status == 'OperatorSigned' ? 'Investor' : null,
                      );
                      ref.invalidate(operatorContractsProvider);
                    },
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(child: Text(c.investorName, style: Theme.of(context).textTheme.titleMedium)),
                            if (c.scanPending || c.awaitingPayment || c.awaitingInvestor)
                              Flexible(
                                child: InfoChip(
                                  label: c.scanPending
                                      ? 'Chờ duyệt'
                                      : c.awaitingPayment
                                      ? 'Chờ nhà đầu tư chuyển tiền'
                                      : 'Chờ nhà đầu tư ký',
                                  background: palette.surfaceMuted,
                                  foreground: palette.inkMuted,
                                ),
                              )
                            else
                              StatusPill(kind: 'contract', value: c.status),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text('${c.contractNo} · Lô ${c.batchCode}', style: Theme.of(context).textTheme.bodySmall),
                        const SizedBox(height: 6),
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                formatVnd(c.amount),
                                style: TextStyle(fontWeight: FontWeight.w800, color: palette.accentText),
                              ),
                            ),
                            Text(
                              c.waitsForMe ? 'Xem và ký ngay →' : 'Xem hợp đồng →',
                              style: TextStyle(color: palette.accentText, fontWeight: FontWeight.w600, fontSize: 13),
                            ),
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
