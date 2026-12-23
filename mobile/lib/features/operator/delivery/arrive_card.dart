import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../measure/work_common.dart';
import 'delivery_repository.dart';

/// Đang trên đường giao: tới nơi thì bấm để báo khách ra nhận, rồi mới mở phần cân lần hai.
class ArriveCard extends ConsumerStatefulWidget {
  const ArriveCard({super.key, required this.shipmentNo, required this.onDone});
  final String shipmentNo;
  final VoidCallback onDone;

  @override
  ConsumerState<ArriveCard> createState() => _ArriveCardState();
}

class _ArriveCardState extends ConsumerState<ArriveCard> {
  bool _busy = false;
  String? _error;

  Future<void> _arrive() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(deliveryRepositoryProvider).arrive(widget.shipmentNo);
      if (!mounted) return;
      showAppToast(context, 'Đã báo khách ra nhận hàng.');
      widget.onDone();
    } catch (error) {
      if (mounted) setState(() => _error = workError(error));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => AppCard(
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text('Đang trên đường giao', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 6),
        const Text('Tới nơi thì bấm nút dưới đây. Khách nhận được thông báo ra nhận, rồi hai bên cùng đếm và cân lại cua.'),
        if (_error != null) ...[
          const SizedBox(height: 8),
          Text(_error!, style: const TextStyle(color: AppColors.danger)),
        ],
        const SizedBox(height: 12),
        FilledButton.icon(
          style: FilledButton.styleFrom(minimumSize: const Size.fromHeight(50)),
          onPressed: _busy ? null : _arrive,
          icon: const Icon(Icons.place_rounded),
          label: const Text('Đã tới điểm hẹn'),
        ),
      ],
    ),
  );
}
