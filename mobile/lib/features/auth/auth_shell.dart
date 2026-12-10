import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/routes.dart';
import '../../app/theme/app_theme.dart';

/// Khung Auth đồng bộ 100% Web `AuthLayout.tsx` + `auth.css` (`origin/develop`):
/// - Sân khấu nền tối `#10191C` phủ ảnh `crab-ras.webp` có scrim tối.
/// - Banner linh vật cua `crab-mascot.png` + "Nuôi cua trong hộp — Hệ thống lọc nước tuần hoàn (RAS)" + bong bóng thoại.
/// - Thẻ biểu mẫu màu kem `#FCF7EE` bo `24px` có thanh gạt 2 tab `Đăng ký | Đăng nhập` ở đỉnh.
class AuthShell extends StatelessWidget {
  const AuthShell({
    super.key,
    required this.mode,
    required this.mascotSpeech,
    required this.child,
    this.showModeSwitch = true,
  });

  /// `'login'` hoặc `'register'`.
  final String mode;
  final String mascotSpeech;
  final Widget child;
  final bool showModeSwitch;

  @override
  Widget build(BuildContext context) {
    final isLogin = mode == 'login';
    return Scaffold(
      backgroundColor: AppColors.authStage,
      body: Stack(
        fit: StackFit.expand,
        children: [
          Image.asset(
            'assets/images/auth/crab-ras.webp',
            fit: BoxFit.cover,
            color: const Color(0xFF091013).withValues(alpha: 0.72),
            colorBlendMode: BlendMode.darken,
          ),
          DecoratedBox(
            decoration: BoxDecoration(
              gradient: LinearGradient(
                begin: Alignment.topCenter,
                end: Alignment.bottomCenter,
                colors: [
                  const Color(0xFF091013).withValues(alpha: 0.80),
                  const Color(0xFF10191C).withValues(alpha: 0.92),
                ],
              ),
            ),
          ),
          SafeArea(
            child: ListView(
              padding: const EdgeInsets.fromLTRB(16, 10, 16, 28),
              children: [
                // Thanh đỉnh: Logo CrabShare + nút Về màn chào / Chuẩn phân hạng
                Row(
                  children: [
                    ClipRRect(
                      borderRadius: BorderRadius.circular(10),
                      child: Image.asset(
                        'assets/images/auth/crabshare-mark.png',
                        width: 32,
                        height: 32,
                        fit: BoxFit.cover,
                      ),
                    ),
                    const SizedBox(width: 9),
                    const Expanded(
                      child: Text(
                        'CrabShare',
                        style: TextStyle(
                          color: AppColors.onDark,
                          fontSize: 18,
                          fontWeight: FontWeight.w700,
                          letterSpacing: -0.3,
                        ),
                      ),
                    ),
                    TextButton.icon(
                      style: TextButton.styleFrom(
                        foregroundColor: AppColors.onDark,
                        backgroundColor: Colors.white.withValues(alpha: 0.08),
                        shape: RoundedRectangleBorder(
                          borderRadius: BorderRadius.circular(AppRadius.pill),
                          side: BorderSide(
                            color: Colors.white.withValues(alpha: 0.16),
                          ),
                        ),
                        padding: const EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 8,
                        ),
                      ),
                      onPressed: () => context.push(Routes.standards),
                      icon: const Icon(Icons.rule_rounded, size: 16),
                      label: const Text(
                        'Chuẩn phân hạng',
                        style: TextStyle(fontSize: 12.5),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 14),
                // Khối giới thiệu RAS + Linh vật cua + Bong bóng thoại
                Container(
                  padding: const EdgeInsets.all(14),
                  decoration: BoxDecoration(
                    color: Colors.white.withValues(alpha: 0.06),
                    borderRadius: BorderRadius.circular(20),
                    border: Border.all(
                      color: Colors.white.withValues(alpha: 0.12),
                    ),
                  ),
                  child: Row(
                    children: [
                      Stack(
                        alignment: Alignment.center,
                        children: [
                          Container(
                            width: 68,
                            height: 68,
                            decoration: BoxDecoration(
                              shape: BoxShape.circle,
                              gradient: RadialGradient(
                                colors: [
                                  AppColors.accentBright.withValues(
                                    alpha: 0.34,
                                  ),
                                  Colors.transparent,
                                ],
                              ),
                            ),
                          ),
                          Image.asset(
                            'assets/images/auth/crab-mascot.png',
                            width: 72,
                            height: 58,
                            fit: BoxFit.contain,
                          ),
                        ],
                      ),
                      const SizedBox(width: 12),
                      Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            const Text(
                              'Nuôi cua trong hộp',
                              style: TextStyle(
                                color: AppColors.onDark,
                                fontSize: 15.5,
                                fontWeight: FontWeight.w700,
                              ),
                            ),
                            Text(
                              'Hệ thống lọc nước tuần hoàn (RAS)',
                              style: TextStyle(
                                color: AppColors.onDark.withValues(alpha: 0.72),
                                fontSize: 12,
                              ),
                            ),
                            const SizedBox(height: 7),
                            Container(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 10,
                                vertical: 6,
                              ),
                              decoration: BoxDecoration(
                                color: AppColors.authCard,
                                borderRadius: BorderRadius.circular(12),
                              ),
                              child: Text(
                                mascotSpeech,
                                style: const TextStyle(
                                  color: AppColors.ink,
                                  fontSize: 12,
                                  fontWeight: FontWeight.w600,
                                  height: 1.35,
                                ),
                              ),
                            ),
                          ],
                        ),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 14),
                // Thẻ biểu mẫu màu kem `#FCF7EE`
                Container(
                  padding: const EdgeInsets.fromLTRB(18, 18, 18, 22),
                  decoration: BoxDecoration(
                    color: AppColors.authCard,
                    borderRadius: BorderRadius.circular(24),
                    boxShadow: [
                      BoxShadow(
                        color: Colors.black.withValues(alpha: 0.38),
                        blurRadius: 32,
                        offset: const Offset(0, 16),
                      ),
                    ],
                  ),
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (showModeSwitch) ...[
                        Container(
                          padding: const EdgeInsets.all(4),
                          decoration: BoxDecoration(
                            color: const Color(0xFFEEE5D9),
                            borderRadius: BorderRadius.circular(14),
                          ),
                          child: Row(
                            children: [
                              Expanded(
                                child: _ModeTab(
                                  label: 'Đăng ký',
                                  selected: !isLogin,
                                  onTap: isLogin
                                      ? () => context.go(Routes.register)
                                      : null,
                                ),
                              ),
                              Expanded(
                                child: _ModeTab(
                                  label: 'Đăng nhập',
                                  selected: isLogin,
                                  onTap: !isLogin
                                      ? () => context.go(Routes.login)
                                      : null,
                                ),
                              ),
                            ],
                          ),
                        ),
                        const SizedBox(height: 18),
                      ],
                      child,
                    ],
                  ),
                ),
              ],
            ),
          ),
        ],
      ),
    );
  }
}

class _ModeTab extends StatelessWidget {
  const _ModeTab({
    required this.label,
    required this.selected,
    required this.onTap,
  });

  final String label;
  final bool selected;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    return Material(
      color: selected ? const Color(0xFFFFFDF9) : Colors.transparent,
      borderRadius: BorderRadius.circular(11),
      child: InkWell(
        onTap: onTap,
        borderRadius: BorderRadius.circular(11),
        child: Container(
          height: 40,
          alignment: Alignment.center,
          child: Text(
            label,
            style: TextStyle(
              fontWeight: FontWeight.w700,
              fontSize: 14,
              color: selected ? AppColors.accentText : AppColors.inkMuted,
            ),
          ),
        ),
      ),
    );
  }
}
