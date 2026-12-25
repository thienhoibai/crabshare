import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/format/lots.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/contract_sheet.dart';
import '../data/contract_repository.dart';
import '../data/portfolio_repository.dart';
import '../home/investor_todos.dart';
import '../widgets/investor_ui.dart';

/// Hợp đồng của các khoản góp của tôi — xem PDF, kiểm tra SHA-256 và ký số trực tiếp trên Mobile.
class ContractsPage extends ConsumerWidget {
  const ContractsPage({super.key});

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final palette = AppPalette.of(context);
    final text = Theme.of(context).textTheme;

    void reload() {
      ref.invalidate(myContractsProvider);
      ref.invalidate(investorTodosProvider);
      ref.invalidate(portfolioProvider);
    }

    Future<void> openContribution(String batchCode) async {
      await context.push(Routes.investorContribute(batchCode));
      if (context.mounted) reload();
    }

    Future<void> openContract(int contractId) async {
      final changed = await showContractSheet(
        context,
        contractId: contractId,
        waitingForRole: 'Operator',
        onWithdraw: openContribution,
      );
      if (changed == true && context.mounted) reload();
    }

    return Scaffold(
      body: SubPageBody<List<ContractSummary>>(
        title: 'Hợp đồng',
        value: ref.watch(myContractsProvider),
        onRefresh: () => ref.refresh(myContractsProvider.future),
        children: (rows) {
          final firstWaiting = rows.where((c) => c.waitsForMe).firstOrNull;
          final firstUnpaid = rows.where((c) => c.awaitingPayment).firstOrNull;
          return [
            if (rows.isEmpty)
              const EmptyState(
                icon: Icons.draw_outlined,
                title: 'Bạn chưa có hợp đồng nào',
              ),
            if (firstWaiting != null) ...[
              FilledButton.icon(
                style: FilledButton.styleFrom(backgroundColor: palette.accent),
                onPressed: () => openContract(firstWaiting.id),
                icon: const Icon(Icons.draw_rounded, size: 18),
                label: Text('Ký hợp đồng ${firstWaiting.contractNo} ngay'),
              ),
              const SizedBox(height: 14),
            ],
            // Lô ký trước trả sau: đã ký thì việc tiếp theo ở luồng góp vốn, không ở tờ hợp đồng.
            if (firstUnpaid != null) ...[
              FilledButton.icon(
                style: FilledButton.styleFrom(backgroundColor: palette.accent),
                onPressed: () => openContribution(firstUnpaid.batchCode),
                icon: const Icon(Icons.qr_code_2_rounded, size: 18),
                label: Text('Chuyển khoản cho ${lotLabel(firstUnpaid.batchTitle)}'),
              ),
              const SizedBox(height: 14),
            ],
            for (final c in rows) ...[
              AppCard(
                onTap: () => openContract(c.id),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Row(
                      children: [
                        Expanded(
                          child: Text(
                            c.contractNo,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: text.titleMedium,
                          ),
                        ),
                        const SizedBox(width: 8),
                        if (c.scanPending)
                          InfoChip(
                            label: 'Chờ duyệt',
                            background: palette.surfaceMuted,
                            foreground: palette.inkMuted,
                          )
                        else if (c.waitsForMe)
                          InfoChip(
                            label: 'Tới lượt bạn ký',
                            background: palette.accentSoft,
                            foreground: palette.accentText,
                          )
                        else if (c.awaitingPayment)
                          Flexible(
                            child: InfoChip(
                              label: 'Chờ bạn chuyển khoản',
                              background: palette.accentSoft,
                              foreground: palette.accentText,
                            ),
                          )
                        else
                          StatusPill(kind: 'contract', value: c.status),
                      ],
                    ),
                    const SizedBox(height: 4),
                    Row(
                      children: [
                        Expanded(
                          child: Text(
                            'Lô ${c.batchCode} · ${formatVnd(c.amount)}',
                            style: text.bodySmall,
                          ),
                        ),
                        Icon(
                          Icons.chevron_right_rounded,
                          color: palette.inkMuted,
                        ),
                      ],
                    ),
                  ],
                ),
              ),
              const SizedBox(height: 10),
            ],
          ];
        },
      ),
    );
  }
}
