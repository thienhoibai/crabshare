import 'package:flutter/services.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';

/// Khoảng trống dưới cùng để nội dung không bị thanh điều hướng nổi `.o2-tabbar` che mất.
const kNavBarClearance = 122.0;

class NavItem {
  const NavItem(this.icon, this.label, {this.badgeCount = 0});
  final IconData icon;
  final String label;
  final int badgeCount;
}

/// Khung điều hướng đáy đồng bộ `.o2-tabbar` của Web `origin/develop`:
/// nổi cách mép `10px`, bo `22px`, nền tối Espresso `#15130F`, 4 tab có pill sáng khi chọn
/// + nút hành động tròn phủ gradient cam thương hiệu ở giữa.
class NavShell extends StatelessWidget {
  const NavShell({
    super.key,
    required this.shell,
    required this.items,
    required this.centerIcon,
    required this.centerLabel,
    required this.onCenter,
  }) : assert(items.length == 4, 'Thanh điều hướng có đúng 4 tab + 1 nút giữa');

  final StatefulNavigationShell shell;
  final List<NavItem> items;
  final IconData centerIcon;
  final String centerLabel;
  final VoidCallback onCenter;

  void _goTab(int index) {
    HapticFeedback.selectionClick();
    shell.goBranch(index, initialLocation: index == shell.currentIndex);
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    Widget tab(int i) => Expanded(
      child: _NavTab(
        item: items[i],
        selected: shell.currentIndex == i,
        palette: palette,
        onTap: () => _goTab(i),
      ),
    );

    return Scaffold(
      extendBody: true,
      body: shell,
      bottomNavigationBar: SafeArea(
        minimum: const EdgeInsets.fromLTRB(10, 0, 10, 10),
        child: Container(
          height: 74,
          padding: const EdgeInsets.all(6),
          decoration: BoxDecoration(
            color: palette.nav,
            borderRadius: BorderRadius.circular(22),
            boxShadow: [
              BoxShadow(
                color: const Color(0xFF281E0A).withValues(alpha: 0.34),
                blurRadius: 30,
                offset: const Offset(0, 14),
              ),
            ],
          ),
          child: Row(
            children: [
              tab(0),
              tab(1),
              Expanded(
                child: Center(
                  child: Semantics(
                    button: true,
                    label: centerLabel,
                    child: Material(
                      color: Colors.transparent,
                      shape: const CircleBorder(),
                      child: Ink(
                        width: 52,
                        height: 52,
                        decoration: BoxDecoration(
                          gradient: AppColors.brandGradient,
                          shape: BoxShape.circle,
                          boxShadow: [
                            BoxShadow(
                              color: AppColors.accentBright.withValues(
                                alpha: 0.45,
                              ),
                              blurRadius: 16,
                              offset: const Offset(0, 6),
                            ),
                          ],
                        ),
                        child: InkWell(
                          customBorder: const CircleBorder(),
                          onTap: () {
                            HapticFeedback.lightImpact();
                            onCenter();
                          },
                          child: Icon(
                            centerIcon,
                            color: AppColors.onAccent,
                            size: 25,
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              ),
              tab(2),
              tab(3),
            ],
          ),
        ),
      ),
    );
  }
}

class _NavTab extends StatelessWidget {
  const _NavTab({
    required this.item,
    required this.selected,
    required this.palette,
    required this.onTap,
  });

  final NavItem item;
  final bool selected;
  final AppPalette palette;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    final fg = selected ? AppColors.onDark : palette.navMuted;
    return Semantics(
      button: true,
      selected: selected,
      label: item.badgeCount > 0
          ? '${item.label}, ${item.badgeCount} chưa đọc'
          : item.label,
      child: Material(
        color: Colors.transparent,
        child: InkWell(
          onTap: onTap,
          borderRadius: BorderRadius.circular(AppRadius.tab),
          child: AnimatedContainer(
            duration: const Duration(milliseconds: 180),
            constraints: const BoxConstraints(minWidth: 48, minHeight: 56),
            padding: const EdgeInsets.symmetric(horizontal: 3, vertical: 6),
            decoration: BoxDecoration(
              color: selected
                  ? AppColors.onDark.withValues(alpha: 0.13)
                  : Colors.transparent,
              borderRadius: BorderRadius.circular(AppRadius.tab),
            ),
            child: Column(
              mainAxisAlignment: MainAxisAlignment.center,
              children: [
                Stack(
                  clipBehavior: Clip.none,
                  children: [
                    Icon(item.icon, size: 21, color: fg),
                    if (item.badgeCount > 0)
                      Positioned(
                        right: -11,
                        top: -5,
                        child: Container(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 5,
                            vertical: 1,
                          ),
                          decoration: const BoxDecoration(
                            gradient: AppColors.brandGradient,
                            borderRadius: BorderRadius.all(
                              Radius.circular(999),
                            ),
                          ),
                          child: Text(
                            item.badgeCount > 99 ? '99+' : '${item.badgeCount}',
                            style: const TextStyle(
                              fontSize: 10,
                              fontWeight: FontWeight.w700,
                              color: AppColors.onAccent,
                            ),
                          ),
                        ),
                      ),
                  ],
                ),
                const SizedBox(height: 3),
                ExcludeSemantics(
                  child: Text(
                    item.label,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                    style: TextStyle(
                      fontSize: 10.5,
                      fontWeight: selected ? FontWeight.w700 : FontWeight.w500,
                      color: fg,
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
}
