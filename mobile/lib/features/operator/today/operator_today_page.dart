import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/auth/session.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/nav_shell.dart';
import '../data/alert_repository.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_repository.dart';
import '../evidence/capture_requests_repository.dart';
import '../evidence/evidence_explanation_repository.dart';

/// Tab "Hôm nay" của người nuôi: ba con số, danh sách việc đang chờ (bấm vào là tới màn xử lý), hai lối tắt.
class OperatorTodayPage extends ConsumerStatefulWidget {
  const OperatorTodayPage({super.key});

  @override
  ConsumerState<OperatorTodayPage> createState() => _OperatorTodayPageState();
}

class _Todo {
  const _Todo({required this.icon, required this.title, required this.sub, required this.route, this.color = AppColors.accentText});
  final IconData icon;
  final String title;
  final String sub;
  final String route;
  final Color color;
}

class _OperatorTodayPageState extends ConsumerState<OperatorTodayPage> with WidgetsBindingObserver {
  /// Số yêu cầu chụp hiện thành từng dòng; phần còn lại gộp thành một câu.
  static const _maxCaptureRows = 4;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  // Mở lại ứng dụng thì việc đang chờ có thể đã đổi (yêu cầu chụp quá hạn, cảnh báo mới).
  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed && mounted) _invalidate();
  }

  void _invalidate() {
    ref.invalidate(operatorProfileProvider);
    ref.invalidate(operatorDashboardProvider);
    ref.invalidate(operatorBatchesProvider);
    ref.invalidate(alertsProvider);
    ref.invalidate(captureRequestsProvider);
    ref.invalidate(flaggedEvidenceProvider);
  }

  Future<void> _refresh() async {
    _invalidate();
    await Future.wait([
      ref.read(operatorProfileProvider.future).catchError((_) => null),
      ref.read(operatorDashboardProvider.future),
      ref.read(operatorBatchesProvider.future),
      ref.read(alertsProvider.future),
      ref.read(captureRequestsProvider.future),
      ref.read(flaggedEvidenceProvider.future),
    ]);
  }

  Future<void> _openAppeal(OperatorProfile profile) async {
    final ctrl = TextEditingController(text: profile.appealReason ?? '');
    var sending = false;
    String? error;
    final sent = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModalState) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Kháng nghị tạm dừng hộ nuôi', style: Theme.of(ctx).textTheme.titleLarge),
                const SizedBox(height: 4),
                Text(profile.legalName, style: Theme.of(ctx).textTheme.bodySmall),
                if (profile.suspensionReason != null && profile.suspensionReason!.isNotEmpty) ...[
                  const SizedBox(height: 10),
                  AppCard(
                    color: AppColors.danger.withValues(alpha: 0.08),
                    child: Text('Lý do tạm dừng: ${profile.suspensionReason}'),
                  ),
                ],
                const SizedBox(height: 12),
                TextField(
                  controller: ctrl,
                  maxLines: 4,
                  maxLength: 500,
                  decoration: const InputDecoration(
                    labelText: 'Nội dung giải trình / biện pháp khắc phục',
                    hintText: 'Nêu rõ biện pháp đã khắc phục để Admin xem xét khôi phục.',
                  ),
                  onChanged: (_) => setModalState(() {}),
                ),
                if (error != null) ...[
                  const SizedBox(height: 8),
                  Text(error!, style: const TextStyle(color: AppColors.danger)),
                ],
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: sending || ctrl.text.trim().isEmpty
                      ? null
                      : () async {
                          setModalState(() {
                            sending = true;
                            error = null;
                          });
                          try {
                            await ref.read(operatorExtendedRepositoryProvider).appealSuspension(ctrl.text.trim());
                            ref.invalidate(operatorProfileProvider);
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModalState(() {
                              sending = false;
                              error = apiErrorMessage(e);
                            });
                          }
                        },
                  child: Text(sending ? 'Đang gửi…' : 'Gửi kháng nghị'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    ctrl.dispose();
    if (sent == true && mounted) showAppToast(context, 'Đã gửi kháng nghị tới quản trị viên.');
  }

  @override
  Widget build(BuildContext context) {
    final user = ref.watch(sessionProvider).user;
    final profile = ref.watch(operatorProfileProvider).value;
    final dash = ref.watch(operatorDashboardProvider);
    final batches = ref.watch(operatorBatchesProvider);
    final alerts = ref.watch(alertsProvider);
    final requests = ref.watch(captureRequestsProvider);
    final flagged = ref.watch(flaggedEvidenceProvider);
    final sources = <AsyncValue<Object?>>[dash, alerts, requests, flagged];
    final loading = sources.any((s) => s.isLoading && !s.hasValue);
    final failed = sources.where((s) => s.hasError && !s.isLoading).firstOrNull;

    final now = DateTime.now();
    final openAlerts = [...?alerts.value].where((a) => a.isOpen).toList();
    final logsDue = dash.value?.logsDue ?? const [];
    final waiting = [...?requests.value].where((r) => r.status == 'Open' && r.dueAt.isAfter(now)).toList();
    final toExplain = [...?flagged.value].where((e) => e.needsExplanation).toList();

    final todos = <_Todo>[
      if (openAlerts.isNotEmpty)
        _Todo(
          icon: Icons.warning_amber_rounded,
          title: '${openAlerts.length} cảnh báo cần phản hồi',
          sub: openAlerts.first.message,
          route: Routes.operatorAlerts,
          color: AppColors.danger,
        ),
      for (final r in waiting.take(_maxCaptureRows))
        _Todo(
          icon: Icons.photo_camera_outlined,
          title: 'Chụp ảnh hộp ${r.slotCode}',
          sub: '${r.batchCode} · ${formatDueIn(r.dueAt, now: now)}',
          route: Routes.captureRequest(id: r.id, slotCode: r.slotCode, batchCode: r.batchCode, dueAt: r.dueAt),
        ),
      for (final b in logsDue)
        _Todo(icon: Icons.edit_note_rounded, title: 'Ghi nhật ký hôm nay', sub: '${b.code} · ${b.title}', route: Routes.dailyLogFor(b.code)),
      if (toExplain.isNotEmpty)
        _Todo(
          icon: Icons.flag_outlined,
          title: '${toExplain.length} ảnh cần giải trình',
          sub: toExplain.length == 1 ? 'Hộp ${toExplain.first.slotCode ?? '—'} · ${toExplain.first.batchCode}' : 'Ảnh chụp tại hộp bị gắn cờ',
          route: toExplain.length == 1 ? Routes.evidenceExplanation(toExplain.first.id) : Routes.flaggedEvidence,
          color: AppColors.warning,
        ),
    ];
    final moreCaptures = waiting.length - _maxCaptureRows;

    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: AppRefreshIndicator(
          onRefresh: _refresh,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, kNavBarClearance),
            children: [
              GreetingHeader(
                name: user?.fullName ?? '',
                subtitle: dash.value?.farmName ?? profile?.legalName ?? '',
              ),
              if (profile != null && profile.isSuspended) ...[
                const SizedBox(height: 12),
                _SuspendedBanner(profile: profile, onAppeal: profile.isOwner ? () => _openAppeal(profile) : null),
              ],
              const SizedBox(height: 18),
              IntrinsicHeight(
                child: Row(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Expanded(
                      child: _Number(label: 'Lô đang chạy', value: batches.hasValue ? '${batches.value!.where((b) => b.onFarm).length}' : '—'),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: _Number(
                        label: 'Cảnh báo mở',
                        value: alerts.hasValue ? '${openAlerts.length}' : '—',
                        color: openAlerts.isEmpty ? null : AppColors.danger,
                      ),
                    ),
                    const SizedBox(width: 10),
                    Expanded(
                      child: _Number(
                        label: 'Chưa ghi nhật ký',
                        value: dash.hasValue ? '${logsDue.length}' : '—',
                        color: logsDue.isEmpty ? null : AppColors.warning,
                      ),
                    ),
                  ],
                ),
              ),
              const SectionHeader(title: 'Việc hôm nay'),
              for (final todo in todos) ...[_TodoCard(todo: todo), const SizedBox(height: 10)],
              if (moreCaptures > 0)
                Padding(
                  padding: const EdgeInsets.only(bottom: 10),
                  child: Text('Còn $moreCaptures hộp khác cần chụp.', style: Theme.of(context).textTheme.bodySmall),
                ),
              if (loading)
                const LoadingSkeleton(rows: 2)
              else if (failed != null)
                ErrorView(message: apiErrorMessage(failed.error!), onRetry: _invalidate)
              else if (todos.isEmpty)
                const EmptyState(icon: Icons.check_circle_outline_rounded, title: 'Hôm nay không còn việc đang chờ'),
              const SectionHeader(title: 'Trung tâm vận hành trại'),
              _FarmOpsHub(
                items: [
                  _HubTile(icon: Icons.precision_manufacturing_rounded, label: 'Trạm cân GradeAI', sub: 'Cân, chụp & Wi-Fi', onTap: () => context.push(Routes.operatorGradeAi)),
                  _HubTile(icon: Icons.inventory_2_outlined, label: 'Hộp nuôi', sub: 'Quản lý ô & bảo trì', onTap: () => context.push(Routes.operatorBoxes)),
                  _HubTile(icon: Icons.local_shipping_outlined, label: 'Giao hàng', sub: 'Chuyến giao & nhận', onTap: () => context.push(Routes.operatorDeliveries)),
                  _HubTile(icon: Icons.shopping_bag_outlined, label: 'Đơn đặt trước', sub: 'Đơn & báo giá xa', onTap: () => context.push(Routes.operatorPreorders)),
                  _HubTile(icon: Icons.report_problem_outlined, label: 'Khiếu nại', sub: 'Phản hồi 48 giờ', onTap: () => context.push(Routes.operatorClaims)),
                  _HubTile(icon: Icons.payments_outlined, label: 'Giải ngân mốc', sub: 'Theo dõi & xin chi', onTap: () => context.push(Routes.operatorDisbursements)),
                  _HubTile(icon: Icons.description_outlined, label: 'Hợp đồng', sub: 'Ký PDF góp vốn', onTap: () => context.push(Routes.operatorContracts)),
                  _HubTile(icon: Icons.account_balance_outlined, label: 'Quyết toán', sub: 'Bảng công bố', onTap: () => context.push(Routes.operatorSettlements)),
                  _HubTile(icon: Icons.storefront_outlined, label: 'Hồ sơ trại', sub: 'Đối tác & địa điểm', onTap: () => context.push(Routes.operatorProfile)),
                  _HubTile(icon: Icons.edit_note_rounded, label: 'Nhật ký chăm sóc', sub: 'Ghi hàng ngày', onTap: () => context.push(Routes.operatorLogs)),
                ],
              ),
            ],
          ),
        ),
      ),
    );
  }
}

/// Ô số liệu nhỏ; ba ô đứng một hàng (FactGrid của bộ khối chỉ có hai cột).
class _Number extends StatelessWidget {
  const _Number({required this.label, required this.value, this.color});
  final String label;
  final String value;
  final Color? color;

  @override
  Widget build(BuildContext context) => AppCard(
    padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 12),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          value,
          style: AppFonts.figure(28, color: color ?? AppColors.ink),
        ),
        const SizedBox(height: 2),
        Text(label, maxLines: 2, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
      ],
    ),
  );
}

class _TodoCard extends StatelessWidget {
  const _TodoCard({required this.todo});
  final _Todo todo;

  @override
  Widget build(BuildContext context) => AppCard(
    padding: const EdgeInsets.all(12),
    // Cảnh báo là tab Thông báo nên chuyển tab, các việc khác mở màn mới.
    onTap: () => todo.route == Routes.operatorAlerts ? context.go(todo.route) : context.push(todo.route),
    child: Row(
      children: [
        IconTile(icon: todo.icon, foreground: todo.color, background: todo.color.withValues(alpha: 0.12)),
        const SizedBox(width: 12),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(todo.title, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.titleMedium),
              Text(todo.sub, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
            ],
          ),
        ),
        const Icon(Icons.chevron_right_rounded, color: AppColors.inkMuted),
      ],
    ),
  );
}

class _SuspendedBanner extends StatelessWidget {
  const _SuspendedBanner({required this.profile, this.onAppeal});
  final OperatorProfile profile;
  final VoidCallback? onAppeal;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return AppCard(
      color: palette.danger.withValues(alpha: 0.08),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Icon(Icons.pause_circle_filled_rounded, color: palette.danger),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  'Hộ nuôi đang tạm dừng tạo Lô mới',
                  style: Theme.of(context).textTheme.titleMedium?.copyWith(color: palette.danger),
                ),
              ),
            ],
          ),
          const SizedBox(height: 6),
          Text(
            '${profile.suspensionReason != null && profile.suspensionReason!.isNotEmpty ? '${profile.suspensionReason}. ' : ''}Các Lô đang chạy vẫn tiếp tục vận hành tới quyết toán.',
          ),
          if (profile.appealReason != null && profile.appealReason!.isNotEmpty) ...[
            const SizedBox(height: 6),
            Text(
              'Đã gửi kháng nghị${profile.appealedAt != null ? ' lúc ${formatTime(profile.appealedAt!)} ${formatDate(profile.appealedAt!)}' : ''}: “${profile.appealReason}” — đang chờ Admin xem xét.',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
          if (onAppeal != null) ...[
            const SizedBox(height: 10),
            OutlinedButton.icon(
              onPressed: onAppeal,
              icon: const Icon(Icons.gavel_rounded, size: 18),
              label: Text(profile.appealReason != null && profile.appealReason!.isNotEmpty ? 'Cập nhật kháng nghị' : 'Gửi kháng nghị'),
            ),
          ],
        ],
      ),
    );
  }
}

class _HubTile {
  const _HubTile({required this.icon, required this.label, required this.sub, required this.onTap});
  final IconData icon;
  final String label;
  final String sub;
  final VoidCallback onTap;
}

class _FarmOpsHub extends StatelessWidget {
  const _FarmOpsHub({required this.items});
  final List<_HubTile> items;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final rows = <Widget>[];
    for (var i = 0; i < items.length; i += 2) {
      final left = items[i];
      final right = i + 1 < items.length ? items[i + 1] : null;
      rows.add(
        IntrinsicHeight(
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Expanded(child: _buildCard(context, palette, left)),
              const SizedBox(width: 10),
              Expanded(child: right == null ? const SizedBox.shrink() : _buildCard(context, palette, right)),
            ],
          ),
        ),
      );
      if (i + 2 < items.length) rows.add(const SizedBox(height: 10));
    }
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: rows);
  }

  Widget _buildCard(BuildContext context, AppPalette palette, _HubTile t) => AppCard(
    color: palette.surface,
    padding: const EdgeInsets.all(14),
    onTap: t.onTap,
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        IconTile(icon: t.icon, foreground: palette.accentText, background: palette.accentSoft),
        const SizedBox(height: 10),
        Text(t.label, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 2),
        Text(t.sub, maxLines: 1, overflow: TextOverflow.ellipsis, style: Theme.of(context).textTheme.bodySmall),
      ],
    ),
  );
}
