import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import 'app_ui.dart';

/// Thanh bước cho các quy trình nhiều bước (Góp vốn, Đặt trước, Hoàn thiện hồ sơ, Tạo Lô P).
class WizardStepsBar extends StatelessWidget {
  const WizardStepsBar({
    super.key,
    required this.steps,
    required this.currentStep,
    this.doneSteps = const {},
  });

  final List<String> steps;
  final int currentStep;

  /// Các bước đứng sau bước đang mở mà đã làm xong.
  final Set<int> doneSteps;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final total = steps.length;
    final clamped = currentStep.clamp(0, total - 1);

    return AppCard(
      padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Text(
                'Bước ${clamped + 1}/$total',
                style: TextStyle(
                  fontSize: 12.5,
                  fontWeight: FontWeight.w700,
                  color: palette.accentText,
                ),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: Text(
                  steps[clamped],
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(
                    fontSize: 14,
                    fontWeight: FontWeight.w700,
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 10),
          Row(
            children: [
              for (var i = 0; i < total; i++) ...[
                if (i > 0) const SizedBox(width: 6),
                Expanded(
                  child: AnimatedContainer(
                    duration: const Duration(milliseconds: 200),
                    height: 5,
                    decoration: BoxDecoration(
                      color: i < clamped || doneSteps.contains(i)
                          ? palette.success
                          : i == clamped
                          ? palette.accent
                          : palette.surfaceMuted,
                      borderRadius: BorderRadius.circular(99),
                    ),
                  ),
                ),
              ],
            ],
          ),
        ],
      ),
    );
  }
}

/// Dòng tiến trình vòng đời Lô theo PR #146 (`BatchLifecycleFlow`): hiển thị trước khi Lô vào bước quyết toán.
class BatchLifecycleFlow extends StatelessWidget {
  const BatchLifecycleFlow({super.key, required this.status});

  final String status;

  static const _stages = [
    (key: 'funding', title: 'Gọi vốn & Đặt trước', hint: 'Chờ đủ vốn tối thiểu'),
    (key: 'holding', title: 'Nhập cua & Lưu nuôi', hint: 'Ghi nhật ký và ảnh hộp hằng ngày'),
    (key: 'harvest', title: 'Thu hoạch & Phân hạng', hint: 'Kiểm phẩm cân và duyệt tại trại'),
    (key: 'selling', title: 'Bán & Giao hàng', hint: 'Giao khách đặt trước và đơn cuối'),
    (key: 'settling', title: 'Quyết toán & Chi trả', hint: 'Công bố sao kê, góp ý và tất toán'),
  ];

  static int _indexFor(String status) => switch (status) {
    'Draft' || 'Submitted' || 'RevisionRequired' || 'Approved' || 'FundingOpen' => 0,
    'FundingClosed' || 'Sourcing' || 'Holding' => 1,
    'Harvesting' || 'Grading' => 2,
    'Selling' => 3,
    'Settling' || 'Settled' || 'Closed' => 4,
    _ => 0,
  };

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final current = _indexFor(status);
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Text(
            'Vòng đời lô nuôi',
            style: TextStyle(fontSize: 16, fontWeight: FontWeight.w700),
          ),
          const SizedBox(height: 4),
          Text(
            'Bảng 6 điều kiện quyết toán sẽ mở kiểm tra khi lô chuyển sang giai đoạn bán hàng.',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 14),
          for (var i = 0; i < _stages.length; i++) ...[
            _StageRow(
              index: i + 1,
              title: _stages[i].title,
              hint: _stages[i].hint,
              done: i < current,
              active: i == current,
              last: i == _stages.length - 1,
              palette: palette,
            ),
          ],
        ],
      ),
    );
  }
}

class _StageRow extends StatelessWidget {
  const _StageRow({
    required this.index,
    required this.title,
    required this.hint,
    required this.done,
    required this.active,
    required this.last,
    required this.palette,
  });

  final int index;
  final String title;
  final String hint;
  final bool done;
  final bool active;
  final bool last;
  final AppPalette palette;

  @override
  Widget build(BuildContext context) {
    final dotColor = done
        ? palette.success
        : active
        ? palette.accent
        : palette.surfaceMuted;
    final fg = done || active ? Colors.white : palette.inkMuted;

    return IntrinsicHeight(
      child: Row(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          SizedBox(
            width: 28,
            child: Column(
              children: [
                Container(
                  width: 24,
                  height: 24,
                  decoration: BoxDecoration(
                    color: dotColor,
                    shape: BoxShape.circle,
                  ),
                  alignment: Alignment.center,
                  child: done
                      ? Icon(Icons.check_rounded, size: 15, color: fg)
                      : Text(
                          '$index',
                          style: TextStyle(
                            fontSize: 12,
                            fontWeight: FontWeight.w700,
                            color: fg,
                          ),
                        ),
                ),
                if (!last)
                  Expanded(
                    child: Container(
                      width: 2,
                      margin: const EdgeInsets.symmetric(vertical: 3),
                      color: done ? palette.success : palette.border,
                    ),
                  ),
              ],
            ),
          ),
          const SizedBox(width: 10),
          Expanded(
            child: Padding(
              padding: EdgeInsets.only(bottom: last ? 0 : 12),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    title,
                    style: TextStyle(
                      fontWeight: active || done ? FontWeight.w700 : FontWeight.w500,
                      color: active ? palette.accentText : palette.ink,
                    ),
                  ),
                  Text(hint, style: Theme.of(context).textTheme.bodySmall),
                ],
              ),
            ),
          ),
        ],
      ),
    );
  }
}
