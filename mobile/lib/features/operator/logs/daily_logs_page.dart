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
/// Lô còn ngày thiếu mà còn ghi bù được thì nêu rõ ngày kèm lối ghi bù.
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
    ref.invalidate(careBatchesProvider);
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
    final missing = [
      for (final b in ref.watch(careBatchesProvider).value ?? const <CareBatch>[])
        if (b.backfillDays.isNotEmpty) b,
    ];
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
                for (final b in missing) ...[const SizedBox(height: 10), _MissingDays(batch: b)],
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

/// Các ngày còn thiếu nhật ký của một Lô và lối ghi bù.
class _MissingDays extends StatelessWidget {
  const _MissingDays({required this.batch});
  final CareBatch batch;

  static const _shown = 7;

  @override
  Widget build(BuildContext context) {
    final days = batch.backfillDays;
    final rest = days.length - _shown;
    final list = [for (final d in days.take(_shown)) formatDate(DateTime.parse(d))].join(', ');
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            'Lô ${batch.code} còn thiếu nhật ký ${days.length} ngày: $list${rest > 0 ? ' và $rest ngày khác' : ''}.',
            style: const TextStyle(color: AppColors.warning, fontWeight: FontWeight.w600),
          ),
          TextButton(onPressed: () => context.push(Routes.dailyLogFor(batch.code)), child: const Text('Ghi bù')),
        ],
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
              if (log.backfilled) const InfoChip(label: 'Ghi bù', background: AppColors.accentSoft, foreground: AppColors.accentText),
              if (log.backfilled && flag != null) const SizedBox(width: 6),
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
          if (log.backfilled && log.createdAt != null) ...[
            const SizedBox(height: 6),
            Text('Nhập lúc ${formatTime(log.createdAt!)} ${formatDate(log.createdAt!)}', style: Theme.of(context).textTheme.bodySmall),
          ],
          if (source != null) ...[const SizedBox(height: 6), Text('Nguồn: $source', style: Theme.of(context).textTheme.bodySmall)],
          if (log.note != null && log.note!.isNotEmpty) ...[const SizedBox(height: 6), Text(log.note!, style: Theme.of(context).textTheme.bodySmall)],
        ],
      ),
    );
  }
}
