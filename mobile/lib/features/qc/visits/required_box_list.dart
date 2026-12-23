import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../shared/widgets/app_ui.dart';
import '../widgets/qc_parts.dart';

/// Các hộp hệ thống giao kiểm khi thăm trại giữa vụ: mỗi hộp một dòng, ghi có cua hay không. Hộp lần trước không thấy cua
/// có nhãn Kiểm lại.
class RequiredBoxList extends StatelessWidget {
  const RequiredBoxList({super.key, required this.codes, required this.recheck, required this.marks, required this.onMark});
  final List<String> codes;
  final List<String> recheck;
  final Map<String, bool> marks;
  final void Function(String code, bool hasCrab) onMark;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text('Hệ thống chọn sẵn các hộp này. Mở từng hộp rồi ghi có cua hay không.', style: Theme.of(context).textTheme.bodySmall),
        for (final code in codes)
          Padding(
            key: ValueKey('visit-box-$code'),
            padding: const EdgeInsets.only(top: 12),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Wrap(
                  spacing: 8,
                  runSpacing: 4,
                  crossAxisAlignment: WrapCrossAlignment.center,
                  children: [
                    Text(code, style: const TextStyle(fontWeight: FontWeight.w700)),
                    if (recheck.contains(code))
                      const InfoChip(label: 'Kiểm lại', background: AppColors.accentSoft, foreground: AppColors.accentText),
                  ],
                ),
                const SizedBox(height: 6),
                QcChoice<bool>(
                  options: const [(true, 'Có cua'), (false, 'Không có')],
                  value: marks[code],
                  expand: true,
                  onChanged: (hasCrab) => onMark(code, hasCrab),
                ),
              ],
            ),
          ),
      ],
    );
  }
}
