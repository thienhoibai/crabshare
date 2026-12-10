import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/router.dart';
import '../../app/routes.dart';
import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/auth/auth_repository.dart';
import '../../core/auth/session.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';
import '../../shared/widgets/nav_shell.dart';

/// Tab "Tài khoản" dùng chung cho mọi khu: hồ sơ, đổi giao diện, đổi khu khi đa vai, đăng xuất.
class AccountPage extends ConsumerWidget {
  const AccountPage({super.key});

  static const _roleLabels = {
    Roles.investor: 'Nhà đầu tư',
    Roles.customer: 'Khách hàng',
    Roles.operatorMember: 'Người nuôi',
    Roles.qcInspector: 'Nhân viên kiểm phẩm',
    Roles.platformAdmin: 'Quản trị',
    Roles.evidenceReviewer: 'Thẩm định bằng chứng',
  };

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final palette = AppPalette.of(context);
    final preset = ref.watch(themePresetProvider);
    final user = ref.watch(sessionProvider).user;
    if (user == null) return const SizedBox.shrink();
    final here = GoRouterState.of(context).matchedLocation;
    final otherAreas = [
      for (final a in areasFor(user))
        if (!here.startsWith(a.$2.substring(0, 3))) a,
    ];

    Future<void> refreshRole() async {
      try {
        final (token, updated) = await ref
            .read(authRepositoryProvider)
            .refreshSession();
        await ref.read(sessionProvider.notifier).signIn(token, updated);
        if (context.mounted) {
          showAppToast(context, 'Đã đồng bộ quyền mới nhất.');
        }
      } catch (e) {
        if (context.mounted) {
          showAppToast(context, apiErrorMessage(e), error: true);
        }
      }
    }

    return Scaffold(
      body: SafeArea(
        bottom: false,
        child: ListView(
          physics: const AlwaysScrollableScrollPhysics(),
          padding: const EdgeInsets.fromLTRB(20, 12, 20, kNavBarClearance),
          children: [
            Text('Tài khoản', style: Theme.of(context).textTheme.headlineMedium),
            const SizedBox(height: 14),
            AppCard(
              child: Row(
                children: [
                  CircleAvatar(
                    radius: 30,
                    backgroundColor: palette.accentSoft,
                    child: Text(
                      user.fullName.trim().isEmpty
                          ? '?'
                          : user.fullName.trim().characters.first,
                      style: TextStyle(
                        fontSize: 22,
                        fontWeight: FontWeight.w700,
                        color: palette.accentText,
                      ),
                    ),
                  ),
                  const SizedBox(width: 14),
                  Expanded(
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          user.fullName,
                          style: Theme.of(context).textTheme.titleLarge,
                        ),
                        Text(
                          user.email,
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        const SizedBox(height: 8),
                        Wrap(
                          spacing: 6,
                          runSpacing: 6,
                          children: [
                            for (final r in user.roles)
                              InfoChip(
                                label: _roleLabels[r] ?? r,
                                background: palette.accentSoft,
                                foreground: palette.accentText,
                              ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            ),
            const SizedBox(height: 14),
            AppCard(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    'Giao diện ứng dụng',
                    style: Theme.of(context).textTheme.titleMedium,
                  ),
                  const SizedBox(height: 4),
                  Text(
                    'Chọn bộ màu dễ đọc theo sở thích của bạn.',
                    style: Theme.of(context).textTheme.bodySmall,
                  ),
                  const SizedBox(height: 10),
                      Row(
                        children: [
                          Expanded(
                            child: _PresetButton(
                              label: 'Giấy ấm Web',
                              subtitle: '#F4F1EA · mặc định',
                              selected: preset == AppThemePreset.warmPaper,
                              palette: palette,
                              onTap: () => ref
                                  .read(themePresetProvider.notifier)
                                  .setPreset(AppThemePreset.warmPaper),
                            ),
                          ),
                          const SizedBox(width: 10),
                          Expanded(
                            child: _PresetButton(
                              label: 'Fintech Sáng',
                              subtitle: '#F8FAFC · tuỳ chọn',
                              selected: preset == AppThemePreset.fintechClean,
                              palette: palette,
                              onTap: () => ref
                                  .read(themePresetProvider.notifier)
                                  .setPreset(AppThemePreset.fintechClean),
                            ),
                          ),
                        ],
                      ),
                ],
              ),
            ),
            if (otherAreas.isNotEmpty) ...[
              const SizedBox(height: 14),
              AppCard(
                padding: const EdgeInsets.symmetric(vertical: 6),
                child: Column(
                  children: [
                    for (final a in otherAreas)
                      _MenuTile(
                        icon: Icons.swap_horiz_rounded,
                        title: 'Chuyển sang khu ${a.$1.toLowerCase()}',
                        onTap: () => context.go(a.$2),
                      ),
                  ],
                ),
              ),
            ],
            const SizedBox(height: 14),
            AppCard(
              padding: const EdgeInsets.symmetric(vertical: 6),
              child: Column(
                children: [
                  _MenuTile(
                    icon: Icons.badge_outlined,
                    title: 'Hồ sơ đối tác & Giấy tờ',
                    onTap: () => context.push(Routes.partyProfile),
                  ),
                  if (user.isCustomer)
                    _MenuTile(
                      icon: Icons.location_on_outlined,
                      title: 'Địa điểm nhận hàng',
                      onTap: () => context.push(Routes.sites),
                    ),
                  if (user.isInvestor)
                    _MenuTile(
                      icon: Icons.verified_user_outlined,
                      title: 'Xác minh danh tính (eKYC)',
                      onTap: () => context.push(Routes.kyc),
                    ),
                  if (user.isInvestor && !user.isOperator)
                    _MenuTile(
                      icon: Icons.account_balance_outlined,
                      title: 'Tài khoản nhận tiền',
                      onTap: () => context.push(Routes.payoutAccount),
                    )
                  else if (user.isOperator)
                    _MenuTile(
                      icon: Icons.account_balance_outlined,
                      title: 'Tài khoản nhận tiền',
                      onTap: () => context.push(Routes.payoutAccount),
                    ),
                  if (user.isOperator)
                    _MenuTile(
                      icon: Icons.agriculture_outlined,
                      title: 'Hồ sơ hộ nuôi & Đối tác',
                      onTap: () => context.push(Routes.operatorProfile),
                    )
                  else if (!user.isInvestor)
                    _MenuTile(
                      icon: Icons.agriculture_outlined,
                      title: 'Đăng ký trở thành Hộ nuôi',
                      onTap: () => context.push(Routes.operatorRegister),
                    ),
                  _MenuTile(
                    icon: Icons.rule_rounded,
                    title: 'Chuẩn phân hạng cua',
                    onTap: () => context.push(Routes.standards),
                  ),
                  _MenuTile(
                    icon: Icons.qr_code_scanner_rounded,
                    title: 'Quét QR đơn hàng',
                    onTap: () => context.push(Routes.scan),
                  ),
                  _MenuTile(
                    icon: Icons.sync_rounded,
                    title: 'Làm mới quyền tài khoản',
                    onTap: refreshRole,
                  ),
                  _MenuTile(
                    icon: Icons.description_outlined,
                    title: 'Điều khoản sử dụng',
                    onTap: () => context.push(Routes.terms),
                  ),
                  _MenuTile(
                    icon: Icons.dns_outlined,
                    title: 'Máy chủ',
                    trailing: apiUrl.replaceFirst(RegExp(r'^https?://'), ''),
                    onTap: null,
                  ),
                ],
              ),
            ),
            const SizedBox(height: 14),
            OutlinedButton.icon(
              style: OutlinedButton.styleFrom(
                minimumSize: const Size.fromHeight(52),
                foregroundColor: palette.danger,
                side: BorderSide(color: palette.danger),
                shape: RoundedRectangleBorder(
                  borderRadius: BorderRadius.circular(AppRadius.pill),
                ),
              ),
              onPressed: () async {
                final messenger = ScaffoldMessenger.of(context);
                try {
                  await ref.read(sessionProvider.notifier).signOut();
                } catch (_) {
                  if (messenger.mounted) {
                    messenger.showSnackBar(
                      const SnackBar(
                        content: Text(
                          'Đã đăng xuất. Không xoá được phiên đã lưu; hãy thử lại trước khi đóng ứng dụng.',
                        ),
                      ),
                    );
                  }
                }
              },
              icon: const Icon(Icons.logout_rounded),
              label: const Text('Đăng xuất'),
            ),
          ],
        ),
      ),
    );
  }
}

class _PresetButton extends StatelessWidget {
  const _PresetButton({
    required this.label,
    required this.subtitle,
    required this.selected,
    required this.palette,
    required this.onTap,
  });

  final String label;
  final String subtitle;
  final bool selected;
  final AppPalette palette;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return Material(
      color: selected ? palette.accentSoft : palette.surfaceMuted,
      borderRadius: BorderRadius.circular(14),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(14),
        child: Container(
          padding: const EdgeInsets.all(12),
          decoration: BoxDecoration(
            borderRadius: BorderRadius.circular(14),
            border: Border.all(
              color: selected ? palette.accent : palette.border,
              width: selected ? 1.5 : 1,
            ),
          ),
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Row(
                children: [
                  Expanded(
                    child: Text(
                      label,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: TextStyle(
                        fontWeight: FontWeight.w700,
                        color: selected ? palette.accentText : palette.ink,
                      ),
                    ),
                  ),
                  if (selected)
                    Icon(
                      Icons.check_circle_rounded,
                      size: 16,
                      color: palette.accent,
                    ),
                ],
              ),
              const SizedBox(height: 2),
              Text(
                subtitle,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
          ),
        ),
      ),
    );
  }
}

class _MenuTile extends StatelessWidget {
  const _MenuTile({
    required this.icon,
    required this.title,
    required this.onTap,
    this.trailing,
  });

  final IconData icon;
  final String title;
  final String? trailing;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    return ListTile(
      onTap: onTap,
      leading: IconTile(icon: icon, size: 40),
      title: Text(title, style: const TextStyle(fontWeight: FontWeight.w600)),
      trailing: trailing != null
          ? SizedBox(
              width: MediaQuery.sizeOf(context).width * .30,
              child: Text(
                trailing!,
                maxLines: 2,
                overflow: TextOverflow.ellipsis,
                textAlign: TextAlign.end,
                style: Theme.of(context).textTheme.bodySmall,
              ),
            )
          : (onTap == null ? null : const Icon(Icons.chevron_right_rounded)),
    );
  }
}
