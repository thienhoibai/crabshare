import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/care_log_repository.dart';
import 'log_numbers.dart';

/// Các bản nhật ký chăm sóc đã ghi của hộ nuôi, mới nhất đứng trước, hỗ trợ tải thêm trang tiếp theo.
class DailyLogsPage extends ConsumerStatefulWidget {
  const DailyLogsPage({super.key});

  @override
  ConsumerState<DailyLogsPage> createState() => _DailyLogsPageState();
}

class _DailyLogsPageState extends ConsumerState<DailyLogsPage> {
  static const _header = Padding(
    padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
    child: SubPageHeader(title: 'Nhật ký chăm sóc'),
  );

  final List<DailyLog> _extra = [];
  int _page = 1;
  bool _loadingMore = false;

  Future<void> _refresh() async {
    setState(() {
      _extra.clear();
      _page = 1;
    });
    final _ = await ref.refresh(careLogsProvider.future);
  }

  Future<void> _loadMore() async {
    if (_loadingMore) return;
    setState(() => _loadingMore = true);
    try {
      final next = await ref.read(careLogRepositoryProvider).logs(page: _page + 1);
      if (!mounted) return;
      setState(() {
        _page = next.page;
        _extra.addAll(next.items);
      });
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _loadingMore = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final logs = ref.watch(careLogsProvider);
    return Scaffold(
      body: SafeArea(
        child: AsyncContent<Paged<DailyLog>>(
          value: logs,
          onRefresh: _refresh,
          header: _header,
          data: (page) {
            final seen = <int>{for (final l in page.items) l.id};
            final items = [
              ...page.items,
              for (final l in _extra)
                if (seen.add(l.id)) l,
            ];
            return ListView(
              physics: const AlwaysScrollableScrollPhysics(),
              padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
              children: [
                const SubPageHeader(title: 'Nhật ký chăm sóc'),
                const SizedBox(height: 14),
                AddBar(label: 'Ghi nhật ký hôm nay', onTap: () => context.push(Routes.dailyLogNew)),
                if (items.isEmpty) const EmptyState(icon: Icons.edit_note_rounded, title: 'Chưa có nhật ký nào'),
                for (final log in items) ...[const SizedBox(height: 10), _LogCard(log: log)],
                if (page.total > items.length) ...[
                  const SizedBox(height: 14),
                  OutlinedButton(
                    onPressed: _loadingMore ? null : _loadMore,
                    child: Text(_loadingMore ? 'Đang tải…' : 'Tải thêm (${items.length}/${page.total})'),
                  ),
                ],
              ],
            );
          },
        ),
      ),
    );
  }
}

class _LogCard extends StatelessWidget {
  const _LogCard({required this.log});
  final DailyLog log;

  static const _flags = {'OutOfRange': 'Ngoài khoảng', 'Inconsistent': 'Không nhất quán'};
  static const _sources = {'FarmApi': 'Phần mềm của trại', 'Device': 'Thiết bị'};

  @override
  Widget build(BuildContext context) {
    final flag = _flags[log.flag];
    final source = _sources[log.source];
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(child: Text('${formatDate(log.logDate)} · ${log.batchCode}', style: Theme.of(context).textTheme.titleMedium)),
              if (flag != null) InfoChip(label: flag, background: AppColors.accentSoft, foreground: AppColors.accentText),
            ],
          ),
          const SizedBox(height: 10),
          MetricRow(
            metrics: [
              Metric('kg thức ăn', formatLogNumber(log.feedKg, digits: 3), color: AppColors.success),
              Metric('pH', formatLogNumber(log.ph)),
              Metric('°C', formatLogNumber(log.waterTempC), color: AppColors.danger),
              Metric('‰', formatLogNumber(log.salinityPpt), color: AppColors.info),
            ],
          ),
          if (source != null) ...[const SizedBox(height: 6), Text('Nguồn: $source', style: Theme.of(context).textTheme.bodySmall)],
          if (log.note != null && log.note!.isNotEmpty) ...[const SizedBox(height: 6), Text(log.note!, style: Theme.of(context).textTheme.bodySmall)],
        ],
      ),
    );
  }
}
