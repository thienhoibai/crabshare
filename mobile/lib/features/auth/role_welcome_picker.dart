import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';

/// 3 vai trò tự đăng ký chuẩn Web `RoleWelcomePicker.tsx` (PR #315 / #328).
enum WelcomeRole {
  customer(
    apiRole: 'Customer',
    label: 'Khách hàng mua sỉ',
    tagline: 'Quán ăn, nhà hàng, vựa hải sản mua cua đã thu hoạch',
    formHeading: 'Đăng ký mua sỉ B2B',
    speech:
        'Dành cho quán ăn, nhà hàng, vựa hải sản hoặc công ty — đăng ký xong mua được ngay, không cần chụp CCCD hay giấy phép kinh doanh.',
    icon: Icons.storefront_outlined,
    tileStart: Color(0xFFFDE8D7),
    tileEnd: Color(0xFFF9D5BB),
    iconColor: Color(0xFF9E3414),
  ),
  investor(
    apiRole: 'Investor',
    label: 'Nhà đầu tư cá nhân',
    tagline: 'Cá nhân góp vốn nuôi cua theo lô, theo dõi quyết toán',
    formHeading: 'Đăng ký Nhà đầu tư',
    speech:
        'Dành cho cá nhân góp vốn theo lô, xác minh nhanh bằng CCCD. Tài khoản này dùng riêng, không dùng chung với tài khoản Chủ trại.',
    icon: Icons.savings_outlined,
    tileStart: Color(0xFFDFF4F2),
    tileEnd: Color(0xFFC6ECE7),
    iconColor: Color(0xFF0E635C),
  ),
  operator(
    apiRole: 'Operator',
    label: 'Chủ trại nuôi',
    tagline: 'Hộ kinh doanh hoặc doanh nghiệp mở lô, vận hành trại',
    formHeading: 'Đăng ký Chủ trại nuôi',
    speech:
        'Dành cho hộ kinh doanh hoặc doanh nghiệp nuôi cua — tạo xong điền thông tin trại ngay. Tài khoản này dùng riêng, không dùng để góp vốn.',
    icon: Icons.eco_outlined,
    tileStart: Color(0xFFE5F3DC),
    tileEnd: Color(0xFFCFE9BF),
    iconColor: Color(0xFF246127),
  );

  const WelcomeRole({
    required this.apiRole,
    required this.label,
    required this.tagline,
    required this.formHeading,
    required this.speech,
    required this.icon,
    required this.tileStart,
    required this.tileEnd,
    required this.iconColor,
  });

  final String apiRole;
  final String label;
  final String tagline;
  final String formHeading;
  final String speech;
  final IconData icon;
  final Color tileStart;
  final Color tileEnd;
  final Color iconColor;
}

class RoleWelcomePicker extends StatelessWidget {
  const RoleWelcomePicker({
    super.key,
    required this.subtitle,
    required this.onSelect,
    this.disabled = false,
  });

  final String subtitle;
  final ValueChanged<WelcomeRole> onSelect;
  final bool disabled;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text(
          subtitle,
          style: const TextStyle(
            fontSize: 14,
            color: AppColors.inkMuted,
            height: 1.45,
          ),
        ),
        const SizedBox(height: 14),
        for (final role in WelcomeRole.values) ...[
          Material(
            color: const Color(0xFFFFFDF9),
            shape: RoundedRectangleBorder(
              borderRadius: BorderRadius.circular(16),
              side: const BorderSide(color: AppColors.authEdge, width: 1.4),
            ),
            child: InkWell(
              onTap: disabled ? null : () => onSelect(role),
              borderRadius: BorderRadius.circular(16),
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Row(
                  children: [
                    Container(
                      width: 52,
                      height: 52,
                      decoration: BoxDecoration(
                        gradient: LinearGradient(
                          begin: Alignment.topLeft,
                          end: Alignment.bottomRight,
                          colors: [role.tileStart, role.tileEnd],
                        ),
                        borderRadius: BorderRadius.circular(12),
                      ),
                      child: Icon(role.icon, color: role.iconColor, size: 26),
                    ),
                    const SizedBox(width: 14),
                    Expanded(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            role.label,
                            style: const TextStyle(
                              fontSize: 15.5,
                              fontWeight: FontWeight.w700,
                              color: AppColors.ink,
                            ),
                          ),
                          const SizedBox(height: 3),
                          Text(
                            role.tagline,
                            style: const TextStyle(
                              fontSize: 13,
                              color: AppColors.inkMuted,
                              height: 1.35,
                            ),
                          ),
                        ],
                      ),
                    ),
                    const Icon(
                      Icons.chevron_right_rounded,
                      color: AppColors.inkMuted,
                    ),
                  ],
                ),
              ),
            ),
          ),
          const SizedBox(height: 10),
        ],
      ],
    );
  }
}
