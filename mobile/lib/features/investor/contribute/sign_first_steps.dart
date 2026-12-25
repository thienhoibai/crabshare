import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/portfolio_models.dart';
import '../widgets/investor_ui.dart';

// Câu chữ và thẻ riêng của Lô ký trước trả sau: ký hợp đồng, chuyển khoản, rồi chờ người nuôi ký.
// Lô cũ (tiền và chữ ký song song) chỉ dùng [retryTime] của tệp này.

/// Trần riêng của người này: còn được góp bao nhiêu sau khi trừ phần đã góp và đang giữ ([mine]).
String ownLimitMessage(int maxPerInvestor, int mine) =>
    'Mỗi nhà đầu tư góp tối đa ${formatVnd(maxPerInvestor)} ở lô này. '
    'Bạn còn được góp ${formatVnd(math.max(0, maxPerInvestor - mine))}';

/// Lô còn chỗ nhưng người khác đang giữ: chưa trả tiền (hết giờ thì nhả chỗ), hoặc đã trả tiền và chờ người nuôi ký.
bool waitsForPlace(String? block) =>
    block == 'WaitingForHolds' || block == 'WaitingForSignatures';

/// Vì sao lúc này không góp được. [block] là `amountBlock` của máy chủ; câu chữ trùng với câu máy chủ trả khi từ chối giữ chỗ.
String amountBlockMessage(
  String block, {
  required int mine,
  int? maxPerInvestor,
  DateTime? waitUntil,
}) {
  if (block == 'WaitingForHolds') {
    const held = 'Phần còn trống của lô đang được người khác giữ chỗ.';
    return waitUntil == null
        ? held
        : '$held Thử lại sau ${retryTime(waitUntil)}.';
  }
  if (block == 'WaitingForSignatures') {
    const paid =
        'Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước.';
    return waitUntil == null
        ? paid
        : '$paid Xem lại sau ${retryTime(waitUntil)}.';
  }
  if (block == 'InvestorLimit' && maxPerInvestor != null) {
    final limit = ownLimitMessage(maxPerInvestor, mine);
    return maxPerInvestor > mine
        ? '$limit, thấp hơn mức góp ít nhất của lô.'
        : '$limit.';
  }
  return 'Lô đã nhận đủ vốn tối đa.';
}

/// "09:31 ngày 05/03/2099", làm tròn lên phút để người quay lại đúng giờ này không bị từ chối lần nữa.
String retryTime(DateTime at) {
  const minute = Duration.millisecondsPerMinute;
  final up = DateTime.fromMillisecondsSinceEpoch(
    (at.millisecondsSinceEpoch / minute).ceil() * minute,
  );
  return '${formatTime(up)} ngày ${formatDate(up)}';
}

String _closingNote(DateTime deadline, {bool scanWaiting = false}) =>
    'Lô đóng lúc ${dateTimeText(deadline)}. '
    '${scanWaiting ? 'Hợp đồng chưa đủ chữ ký' : 'Người nuôi chưa ký'} trước giờ đó thì bạn được hoàn đủ.';

/// Một câu báo của luồng góp vốn, nền nhạt theo [color].
class FlowNote extends StatelessWidget {
  const FlowNote(this.text, {super.key, required this.color});
  final String text;
  final Color color;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.only(bottom: 12),
    child: AppCard(
      color: color.withValues(alpha: 0.08),
      borderColor: color.withValues(alpha: 0.35),
      child: Text(text, style: Theme.of(context).textTheme.bodyMedium),
    ),
  );
}

/// Lô đóng trong vòng 24 giờ: nói trước khi chuyển khoản rằng người nuôi có thể không kịp ký.
class ClosingSoonNote extends StatelessWidget {
  const ClosingSoonNote({super.key, required this.fundingDeadline});
  final DateTime? fundingDeadline;

  @override
  Widget build(BuildContext context) {
    final deadline = fundingDeadline;
    if (deadline == null ||
        deadline.difference(DateTime.now()) >= const Duration(hours: 24)) {
      return const SizedBox.shrink();
    }
    return FlowNote(
      _closingNote(deadline),
      color: AppPalette.of(context).warning,
    );
  }
}

/// Đang giữ chỗ, tôi chưa ký: ký trước rồi mới có mã chuyển khoản. Đổi ý thì huỷ giữ chỗ ngay ở đây.
class SignContractCard extends StatelessWidget {
  const SignContractCard({
    super.key,
    required this.busy,
    required this.onSign,
    required this.onCancel,
  });
  final bool busy;
  final VoidCallback onSign, onCancel;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final text = Theme.of(context).textTheme;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Hợp đồng góp vốn', style: text.titleMedium),
          const SizedBox(height: 6),
          Text(
            'Ký hợp đồng trước, rồi mới chuyển khoản. Không cần USB token.',
            style: text.bodySmall,
          ),
          const SizedBox(height: 14),
          FilledButton.icon(
            style: FilledButton.styleFrom(backgroundColor: palette.accent),
            onPressed: busy ? null : onSign,
            icon: const Icon(Icons.draw_rounded),
            label: Text(busy ? 'Đang mở hợp đồng…' : 'Xem và ký hợp đồng'),
          ),
          const SizedBox(height: 8),
          OutlinedButton(
            style: OutlinedButton.styleFrom(foregroundColor: palette.danger),
            onPressed: busy ? null : onCancel,
            child: const Text('Huỷ giữ chỗ'),
          ),
        ],
      ),
    );
  }
}

/// Đã ký và đã trả tiền: chờ người nuôi ký. Hạn ký và quyền rút lại do máy chủ quyết định.
class OperatorWaitCard extends StatelessWidget {
  const OperatorWaitCard({
    super.key,
    required this.held,
    required this.fundingDeadline,
    required this.scanWaiting,
    required this.busy,
    required this.onOpenContract,
    required this.onWithdraw,
  });
  final MyContribution held;
  final DateTime? fundingDeadline;

  /// Bản ký tay đang chờ Admin đối chiếu: người nuôi không ký số được, nên không nói là chờ họ ký.
  final bool scanWaiting;
  final bool busy;
  final VoidCallback onOpenContract;

  /// null khi khoản này vừa được rút lại mà trang chưa tải lại được.
  final VoidCallback? onWithdraw;

  String get _message {
    final amount = formatVnd(held.amount);
    final due = held.operatorSignDueAt;
    final deadline = fundingDeadline;
    final wait = held.canWithdraw
        ? 'Hợp đồng chưa đủ chữ ký sau 24 giờ. '
              'Bạn rút lại được và được hoàn đủ 100%.'
        : scanWaiting
        ? 'Bản ký tay đang chờ Admin đối chiếu.'
        : 'Chờ người nuôi ký${due == null ? '' : ' trước ${dateTimeText(due)}'}.';
    return [
      'Đã nhận $amount.',
      wait,
      if (deadline != null) _closingNote(deadline, scanWaiting: scanWaiting),
    ].join(' ');
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final text = Theme.of(context).textTheme;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Hợp đồng góp vốn', style: text.titleMedium),
          const SizedBox(height: 6),
          Text(_message, style: text.bodyMedium),
          const SizedBox(height: 14),
          OutlinedButton(
            onPressed: busy ? null : onOpenContract,
            child: const Text('Xem hợp đồng'),
          ),
          if (held.canWithdraw) ...[
            const SizedBox(height: 8),
            OutlinedButton(
              style: OutlinedButton.styleFrom(foregroundColor: palette.danger),
              onPressed: busy ? null : onWithdraw,
              child: const Text('Rút lại, hoàn đủ 100%'),
            ),
          ],
        ],
      ),
    );
  }
}

/// Các khoản đã được xác nhận của tôi ở Lô này: mở lại hợp đồng của từng khoản.
class ConfirmedContractsCard extends StatelessWidget {
  const ConfirmedContractsCard({
    super.key,
    required this.confirmed,
    required this.busy,
    required this.onOpenContract,
    required this.onOpenBatch,
  });
  final List<MyContribution> confirmed;
  final bool busy;
  final ValueChanged<MyContribution> onOpenContract;
  final VoidCallback onOpenBatch;

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Hợp đồng góp vốn', style: text.titleMedium),
          for (final c in confirmed) ...[
            const SizedBox(height: 10),
            Text(
              'Khoản góp ${formatVnd(c.amount)} đã được xác nhận.',
              style: text.bodyMedium,
            ),
            const SizedBox(height: 6),
            OutlinedButton(
              onPressed: busy ? null : () => onOpenContract(c),
              child: const Text('Xem hợp đồng'),
            ),
          ],
          const SizedBox(height: 14),
          FilledButton(
            onPressed: onOpenBatch,
            child: const Text('Xem Lô đã góp'),
          ),
        ],
      ),
    );
  }
}
