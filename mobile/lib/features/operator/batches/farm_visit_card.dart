import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/operator_models.dart';

/// Lịch QC thăm trại giữa vụ mà chủ hộ thấy (GET /api/batches/{code}/mid-cycle-visit). Máy chủ chỉ trả lịch đã có QC nhận.
class FarmVisit {
  const FarmVisit({required this.state, this.scheduledDate, this.slotLabel, this.siteName, this.siteAddress, this.qcName});

  /// None, Scheduled, Cancelled hoặc Completed.
  final String state;
  final String? scheduledDate;
  final String? slotLabel;
  final String? siteName;
  final String? siteAddress;
  final String? qcName;

  factory FarmVisit.fromJson(Json j) => FarmVisit(
    state: str(j, 'state', 'None'),
    scheduledDate: strOrNull(j, 'scheduledDate'),
    slotLabel: strOrNull(j, 'slotLabel'),
    siteName: strOrNull(j, 'siteName'),
    siteAddress: strOrNull(j, 'siteAddress'),
    qcName: strOrNull(j, 'qcName'),
  );

  String get slot {
    final day = DateTime.tryParse(scheduledDate ?? '');
    return [if (day != null) formatDate(day), ?slotLabel].join(' · ');
  }
}

final farmVisitProvider = FutureProvider.autoDispose.family<FarmVisit, String>((ref, code) async {
  final lifecycle = AppLifecycleListener(onResume: ref.invalidateSelf);
  ref.onDispose(lifecycle.dispose);
  return FarmVisit.fromJson(await ref.watch(dioProvider).getJson('/api/batches/${Uri.encodeComponent(code)}/mid-cycle-visit'));
}, retry: (_, _) => null);

/// Thẻ lịch thăm trại trên màn Lô. Chỉ để biết, không có nút duyệt; chưa có lịch hoặc không đọc được thì không hiện gì.
class FarmVisitCard extends ConsumerWidget {
  const FarmVisitCard({super.key, required this.batch});
  final FarmBatch batch;

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    if (batch.mode != 'P' || !batch.canLog) return const SizedBox.shrink();
    final visit = ref.watch(farmVisitProvider(batch.code)).value;
    final cancelled = visit?.state == 'Cancelled';
    if (visit == null || !(cancelled || visit.state == 'Scheduled')) return const SizedBox.shrink();
    final small = Theme.of(context).textTheme.bodySmall;
    final place = [
      for (final part in [visit.siteName, visit.siteAddress])
        if ((part ?? '').isNotEmpty) part!,
    ].join(' · ');
    return Padding(
      padding: const EdgeInsets.only(top: 12),
      child: AppCard(
        color: AppColors.accentSoft,
        padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text('QC thăm trại giữa vụ', style: small),
            if (cancelled)
              Text('Lịch ${visit.slot} đã huỷ. Bạn sẽ được báo khi có lịch mới.', style: const TextStyle(fontWeight: FontWeight.w600))
            else ...[
              Text(visit.slot, style: const TextStyle(fontWeight: FontWeight.w700)),
              if (place.isNotEmpty) Text(place, style: small),
              if ((visit.qcName ?? '').isNotEmpty) Text('QC ${visit.qcName}', style: small),
              const SizedBox(height: 6),
              Text('Cần có người ở trại để mở hộp cho QC xem. Chuẩn bị sẵn nhật ký và giữ cua đúng hộp như trong sổ.', style: small),
            ],
          ],
        ),
      ),
    );
  }
}
