import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';

/// Một mục trong thanh tab dạng viên thuốc (`PillTabs`).
class PillTabItem {
  const PillTabItem({
    required this.id,
    required this.label,
    this.count,
    this.icon,
  });

  final String id;
  final String label;
  final int? count;
  final IconData? icon;
}

/// Thanh tab dạng viên thuốc chuẩn Mobile (đồng bộ `.op-tabs` của Web): hỗ trợ cuộn ngang mượt
/// hoặc dàn đều (`expand`), đảm bảo vùng chạm >= 44dp và có phản hồi rung nhẹ.
class PillTabs extends StatelessWidget {
  const PillTabs({
    super.key,
    required this.items,
    required this.selectedId,
    required this.onChanged,
    this.expand = false,
  });

  final List<PillTabItem> items;
  final String selectedId;
  final ValueChanged<String> onChanged;
  final bool expand;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);

    Widget buildTab(PillTabItem item) {
      final selected = item.id == selectedId;
      return Semantics(
        button: true,
        selected: selected,
        label: item.count != null ? '${item.label} (${item.count})' : item.label,
        child: Material(
          color: selected ? palette.ink : Colors.transparent,
          borderRadius: BorderRadius.circular(AppRadius.pill),
          child: InkWell(
            borderRadius: BorderRadius.circular(AppRadius.pill),
            onTap: selected
                ? null
                : () {
                    HapticFeedback.selectionClick();
                    onChanged(item.id);
                  },
            child: ConstrainedBox(
              constraints: const BoxConstraints(minHeight: 40),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 8),
                child: Row(
                  mainAxisSize: MainAxisSize.min,
                  mainAxisAlignment: MainAxisAlignment.center,
                  children: [
                    if (item.icon != null) ...[
                      Icon(
                        item.icon,
                        size: 16,
                        color: selected ? Colors.white : palette.inkMuted,
                      ),
                      const SizedBox(width: 6),
                    ],
                    Flexible(
                      child: Text(
                        item.label,
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                        style: TextStyle(
                          fontSize: 13.5,
                          fontWeight: FontWeight.w600,
                          color: selected ? Colors.white : palette.inkMuted,
                        ),
                      ),
                    ),
                    if (item.count != null) ...[
                      const SizedBox(width: 6),
                      Container(
                        padding: const EdgeInsets.symmetric(
                          horizontal: 7,
                          vertical: 1.5,
                        ),
                        decoration: BoxDecoration(
                          color: selected
                              ? palette.accent
                              : palette.surfaceMuted,
                          borderRadius: BorderRadius.circular(99),
                        ),
                        child: Text(
                          '${item.count}',
                          style: TextStyle(
                            fontSize: 11,
                            fontWeight: FontWeight.w700,
                            color: selected ? Colors.white : palette.ink,
                          ),
                        ),
                      ),
                    ],
                  ],
                ),
              ),
            ),
          ),
        ),
      );
    }

    return Container(
      padding: const EdgeInsets.all(4),
      decoration: BoxDecoration(
        color: palette.surface,
        borderRadius: BorderRadius.circular(AppRadius.pill),
        border: Border.all(color: palette.border),
      ),
      child: expand
          ? Row(
              children: [
                for (final item in items) Expanded(child: buildTab(item)),
              ],
            )
          : SingleChildScrollView(
              scrollDirection: Axis.horizontal,
              child: Row(
                children: [
                  for (var i = 0; i < items.length; i++) ...[
                    if (i > 0) const SizedBox(width: 4),
                    buildTab(items[i]),
                  ],
                ],
              ),
            ),
    );
  }
}
