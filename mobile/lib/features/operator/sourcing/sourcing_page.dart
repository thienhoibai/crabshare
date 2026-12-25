import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/capture/photo_camera.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../account/data/sites_repository.dart';
import '../batches/ras_batch_model.dart' show formatPct;
import '../data/holding_repository.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_repository.dart';
import '../evidence/evidence_repository.dart';
import '../measure/work_common.dart';

/// Số kg ước tính kèm sai số người nuôi đã khai trong hợp đồng; lô cũ chưa khai thì chỉ có số kg.
String _estimatedKg(SourcingConfirmPreviewModel p) {
  final kg = formatNumber(p.estimatedWeightKg, 'kg');
  final tolerance = p.seedWeightTolerancePct;
  return tolerance == null ? kg : '$kg (±${formatPct(tolerance)}%)';
}

/// Màn Nguồn cua của một Lô (`/o/batches/:code/sourcing`):
/// Đơn mua nguồn + Lập đơn mới + Lập phiếu nhận hàng + Xem tiến độ kiểm đầu vào (poll 15s).
class SourcingPage extends ConsumerStatefulWidget {
  const SourcingPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<SourcingPage> createState() => _SourcingPageState();
}

class _SourcingPageState extends ConsumerState<SourcingPage> {
  static const _canOrderStatuses = {'Sourcing', 'InProduction', 'Harvesting', 'Selling'};

  List<ProcurementOrderItem>? _orders;
  List<GoodsReceiptItem>? _receipts;
  RemoteIntakeQuotaItem? _quota;
  SourcingConfirmPreviewModel? _preview;
  BatchSupplierPayablesModel? _payables;
  String? _selectedSlot;
  bool _confirming = false;
  late final String _confirmIdemKey = 'mob-po-${widget.batchCode}-${DateTime.now().millisecondsSinceEpoch}';
  bool _loading = true;
  Object? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() {
      _loading = _orders == null;
      _error = null;
    });
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (orders, receipts, quota, preview, payables) = await (
        repo.procurementOrders(widget.batchCode),
        repo.goodsReceipts(widget.batchCode),
        repo.remoteIntakeQuota(widget.batchCode).catchError((_) => const RemoteIntakeQuotaItem(
          eligible: false,
          fundedQuantity: 0,
          minOnSiteRequired: 0,
          onSiteAccepted: 0,
          minOnSitePct: 30,
          maxPerReceipt: 0,
          batchRemoteCap: 0,
          remoteUsed: 0,
          remoteRemaining: 0,
          slaHours: 12,
        )),
        repo.sourcingPreview(widget.batchCode).then<SourcingConfirmPreviewModel?>((v) => v).catchError((_) => null),
        repo.supplierPayablesSummary(widget.batchCode).then<BatchSupplierPayablesModel?>((v) => v).catchError((_) => null),
      ).wait;
      if (!mounted) return;
      setState(() {
        _orders = orders;
        _receipts = receipts;
        _quota = quota;
        _preview = preview;
        _payables = payables;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e;
        _loading = false;
      });
    }
  }

  Future<void> _confirmSingleOrder() async {
    final preview = _preview;
    if (preview == null || _confirming) return;
    final slot = _selectedSlot ?? preview.recommendedSlotCode;
    final isAwaiting = preview.existingPoNo != null && preview.existingPoStatus == 'AwaitingSchedule';
    if (isAwaiting && ((preview.expectedDeliveryDate ?? '').isEmpty || (slot ?? '').isEmpty)) return;
    String? delayReason;
    if (isAwaiting && (preview.isInitialDeliveryDateExpired || preview.scheduleOverdue)) {
      final typed = await showConfirmSheet(
        context,
        title: 'Khôi phục lịch giao đã quá hạn',
        message: 'Ngày giao ban đầu (${preview.originalExpectedDeliveryDate ?? preview.expectedDeliveryDate ?? '—'}) đã qua. Nhập lý do trễ để đặt lại lịch.',
        confirmLabel: 'Xác nhận đặt lịch',
        reasonLabel: 'Lý do giao trễ (bắt buộc)',
        danger: false,
      );
      if (typed == null || typed.trim().isEmpty) {
        if (typed != null && mounted) showAppToast(context, 'Vui lòng nhập lý do giao trễ.', error: true);
        return;
      }
      delayReason = typed.trim();
    }
    if (!mounted) return;
    setState(() => _confirming = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      if (isAwaiting) {
        await repo.scheduleOrder(
          preview.existingPoNo!,
          scheduledDate: preview.expectedDeliveryDate!,
          scheduledSlotCode: slot!,
          siteId: preview.receivingSiteId,
          expectedScheduleVersion: preview.scheduleVersion,
          delayReason: delayReason,
          idempotencyKey: _confirmIdemKey,
        );
      } else {
        await repo.confirmProcurementOrder(
          widget.batchCode,
          termsVersion: preview.termsVersion,
          scheduledSlotCode: slot,
          siteId: preview.receivingSiteId,
          idempotencyKey: _confirmIdemKey,
        );
      }
      if (!mounted) return;
      setState(() => _confirming = false);
      await _load();
      if (mounted) {
        showAppToast(context, isAwaiting ? 'Đã xác nhận lịch giao cua và phân QC.' : 'Đã xác nhận đơn mua nguồn.');
      }
    } catch (e) {
      if (!mounted) return;
      setState(() => _confirming = false);
      showAppToast(context, apiErrorMessage(e), error: true);
      await _load();
    }
  }

  Future<void> _openSchedule(ProcurementOrderItem order) async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    final isReplacement = order.shortageStartedAt != null && order.shortageCount > 0;
    final currentPurpose = isReplacement ? 'Replacement' : 'Initial';
    final samePurpose = order.schedulePurpose == null || order.schedulePurpose == currentPurpose;
    final isConfirmedReschedule = samePurpose && order.scheduleStatus == 'Confirmed';
    final hasPendingProposal = order.pendingScheduleStatus == 'PendingQcResponse';
    final usedReschedule = isConfirmedReschedule && order.operatorRescheduleCount >= 1;
    final idemKey = 'mob-sched-${order.poNo}-${DateTime.now().millisecondsSinceEpoch}';

    final date = order.scheduledDate ?? DateTime.now().toIso8601String().split('T').first;
    final dateCtrl = TextEditingController(text: date);
    final reasonCtrl = TextEditingController();
    ScheduleSlotsResult? slotsRes;
    String? slotCode = samePurpose ? order.scheduledSlotCode : null;
    String? reasonCode;
    var loadingSlots = false;
    var busy = false;
    String? err;

    const rescheduleReasons = [
      ('SupplierRescheduled', 'Nhà cung cấp dời giờ giao'),
      ('TransportDelayed', 'Xe vận chuyển giao trễ'),
      ('FarmNotReady', 'Trại chưa sẵn sàng tiếp nhận'),
      ('Other', 'Lý do khác'),
    ];

    try {
      slotsRes = await repo.scheduleSlots(order.poNo, date: date);
    } catch (_) {}
    if (!mounted) {
      dateCtrl.dispose();
      reasonCtrl.dispose();
      return;
    }

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => _ControllerScope(
        controllers: [dateCtrl, reasonCtrl],
        child: StatefulBuilder(
          builder: (ctx, setModal) {
            final d = dateCtrl.text.trim();
            final validDate = RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(d);
            final slots = slotsRes?.slots ?? const <QcScheduleSlotOption>[];
            final oldSlotUnavailable = slotCode != null && slots.any((s) => s.slotCode == slotCode && !s.available);
            final selectedAvail = slotCode != null && (slots.isEmpty ? true : slots.any((s) => s.slotCode == slotCode && s.available));
            final isUnchanged = samePurpose && order.scheduledDate == d && order.scheduledSlotCode == slotCode;
            final reasonOk = !isConfirmedReschedule ||
                (reasonCode != null && (reasonCode != 'Other' || reasonCtrl.text.trim().length >= 3));
            final blocked = usedReschedule || hasPendingProposal;
            final canSubmit = validDate && slotCode != null && selectedAvail && !isUnchanged && reasonOk && !blocked && !busy && !loadingSlots;
            final effectiveDueAt = order.lateDeliveryDueAt ?? slotsRes?.replacementDueAt ?? order.replacementDueAt;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Đặt / Đổi lịch QC · ${order.poNo}', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 10),
                    if (order.scheduledDate != null && order.scheduleStatus != null) ...[
                      Container(
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: AppColors.surfaceMuted,
                          borderRadius: BorderRadius.circular(AppRadius.chip),
                        ),
                        child: Text(
                          'Lịch hiện tại: ${order.scheduledDate!} · ${order.scheduledSlotLabel ?? order.scheduledSlotCode ?? ''} (${statusLabel('scheduleStatus', order.scheduleStatus)})'
                          '${order.scheduleArrivedAt != null ? ' · QC đã có mặt ${formatTime(order.scheduleArrivedAt!)}' : ''}',
                          style: Theme.of(ctx).textTheme.bodySmall,
                        ),
                      ),
                      const SizedBox(height: 8),
                    ],
                    if (isReplacement && effectiveDueAt != null) ...[
                      Text(
                        'Hạn chót giao bù: ${formatTime(effectiveDueAt)} ${formatDate(effectiveDueAt)}. Chỉ chọn được khung giờ kết thúc trước hoặc đúng hạn này.',
                        style: const TextStyle(color: AppColors.warning, fontSize: 12.5),
                      ),
                      const SizedBox(height: 8),
                    ],
                    if (hasPendingProposal) ...[
                      Container(
                        padding: const EdgeInsets.all(10),
                        decoration: BoxDecoration(
                          color: AppColors.surfaceMuted,
                          borderRadius: BorderRadius.circular(AppRadius.chip),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'Đang chờ QC duyệt đổi sang ${order.pendingScheduleDate ?? ''} · ${order.pendingScheduleSlotLabel ?? order.pendingScheduleSlotCode ?? ''}',
                              style: Theme.of(ctx).textTheme.bodySmall,
                            ),
                            const SizedBox(height: 6),
                            OutlinedButton(
                              onPressed: busy
                                  ? null
                                  : () async {
                                      setModal(() {
                                        busy = true;
                                        err = null;
                                      });
                                      try {
                                        await repo.cancelPendingReschedule(order.poNo);
                                        if (ctx.mounted) Navigator.of(ctx).pop(true);
                                      } catch (e) {
                                        setModal(() {
                                          busy = false;
                                          err = apiErrorMessage(e);
                                        });
                                      }
                                    },
                              child: const Text('Huỷ đề nghị đổi lịch'),
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(height: 8),
                    ],
                    if (samePurpose && order.scheduleStatus == 'WaitingForQc') ...[
                      if ((order.scheduleWaitingDetail ?? '').isNotEmpty) ...[
                        Text(
                          order.scheduleWaitingDetail!,
                          style: const TextStyle(color: AppColors.danger, fontSize: 12.5),
                        ),
                        const SizedBox(height: 6),
                      ],
                      if (order.scheduleWaitingReason != 'MaxAttemptsReached' &&
                          order.scheduleWaitingReason != 'UrgentWindow' &&
                          order.scheduleWaitingReason != 'InsufficientBusinessTime') ...[
                        OutlinedButton.icon(
                          onPressed: busy
                              ? null
                              : () async {
                                  setModal(() {
                                    busy = true;
                                    err = null;
                                  });
                                  try {
                                    await repo.retryAssignPoQc(order.poNo);
                                    if (ctx.mounted) Navigator.of(ctx).pop(true);
                                  } catch (e) {
                                    setModal(() {
                                      busy = false;
                                      err = apiErrorMessage(e);
                                    });
                                  }
                                },
                          icon: const Icon(Icons.refresh_rounded, size: 18),
                          label: const Text('Thử phân QC lại cho khung giờ đang giữ'),
                        ),
                        const SizedBox(height: 8),
                      ],
                    ],
                    if (usedReschedule && !hasPendingProposal) ...[
                      const Text(
                        'Lượt giao này đã sử dụng 1 lần tự đề nghị đổi lịch sau khi QC xác nhận. Hãy dùng Báo sự cố nếu cần hỗ trợ.',
                        style: TextStyle(color: AppColors.danger, fontSize: 12.5),
                      ),
                      const SizedBox(height: 8),
                    ],
                    Row(
                      children: [
                        Expanded(
                          child: TextField(
                            controller: dateCtrl,
                            decoration: const InputDecoration(labelText: 'Ngày hẹn kiểm (YYYY-MM-DD) *'),
                            onChanged: (_) => setModal(() {
                              slotCode = null;
                              err = null;
                            }),
                          ),
                        ),
                        const SizedBox(width: 8),
                        OutlinedButton(
                          onPressed: (!validDate || loadingSlots)
                              ? null
                              : () async {
                                  setModal(() {
                                    loadingSlots = true;
                                    err = null;
                                  });
                                  try {
                                    final next = await repo.scheduleSlots(order.poNo, date: dateCtrl.text.trim());
                                    setModal(() {
                                      slotsRes = next;
                                      slotCode = null;
                                      loadingSlots = false;
                                    });
                                  } catch (e) {
                                    setModal(() {
                                      loadingSlots = false;
                                      err = apiErrorMessage(e);
                                    });
                                  }
                                },
                          child: Text(loadingSlots ? 'Đang tải…' : 'Xem khung giờ'),
                        ),
                      ],
                    ),
                    const SizedBox(height: 10),
                    if (slots.isNotEmpty) ...[
                      Text('Khung giờ khả dụng', style: Theme.of(ctx).textTheme.labelLarge),
                      const SizedBox(height: 6),
                      Wrap(
                        spacing: 8,
                        runSpacing: 6,
                        children: [
                          for (final s in slots)
                            ChoiceChip(
                              label: Text(s.available ? s.label : '${s.label} (${s.unavailableReason ?? 'Hết QC'})'),
                              selected: slotCode == s.slotCode,
                              onSelected: s.available ? (_) => setModal(() => slotCode = s.slotCode) : null,
                            ),
                        ],
                      ),
                      if (oldSlotUnavailable) ...[
                        const SizedBox(height: 6),
                        const Text(
                          'Khung giờ trước đó không còn khả dụng trong ngày này; vui lòng chọn khung giờ trống.',
                          style: TextStyle(color: AppColors.danger, fontSize: 12.5),
                        ),
                      ],
                    ] else
                      const Text('Không có khung giờ trống cho ngày này.'),
                    if (isConfirmedReschedule) ...[
                      const SizedBox(height: 10),
                      DropdownButtonFormField<String>(
                        initialValue: reasonCode,
                        decoration: const InputDecoration(labelText: 'Lý do đổi lịch *'),
                        items: [
                          for (final r in rescheduleReasons)
                            DropdownMenuItem(value: r.$1, child: Text(r.$2)),
                        ],
                        onChanged: (v) => setModal(() => reasonCode = v),
                      ),
                      if (reasonCode == 'Other') ...[
                        const SizedBox(height: 8),
                        TextField(
                          controller: reasonCtrl,
                          maxLength: 300,
                          decoration: const InputDecoration(labelText: 'Mô tả lý do khác (tối thiểu 3 ký tự) *'),
                          onChanged: (_) => setModal(() => err = null),
                        ),
                      ],
                    ] else ...[
                      const SizedBox(height: 10),
                      TextField(
                        controller: reasonCtrl,
                        maxLength: 300,
                        decoration: const InputDecoration(labelText: 'Ghi chú (tuỳ chọn)'),
                      ),
                    ],
                    if (err != null) ...[
                      const SizedBox(height: 6),
                      Text(err!, style: const TextStyle(color: AppColors.danger)),
                    ],
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: !canSubmit
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await repo.scheduleOrder(
                                  order.poNo,
                                  scheduledDate: d,
                                  scheduledSlotCode: slotCode!,
                                  expectedScheduleVersion: order.scheduleVersion,
                                  reasonCode: isConfirmedReschedule ? reasonCode : null,
                                  reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
                                  idempotencyKey: idemKey,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang lưu lịch…' : (isConfirmedReschedule ? 'Gửi đề nghị đổi lịch' : 'Lưu lịch QC')),
                    ),
                  ],
                ),
              ),
            ),
          );
          },
        ),
      ),
    );
    if (saved == true && mounted) {
      await _load();
      if (mounted) showAppToast(context, 'Đã cập nhật lịch hẹn QC.');
    }
  }

  Future<void> _openScheduleIncident(ProcurementOrderItem order) async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    var kind = 'QcNoShow';
    final reasonCtrl = TextEditingController();
    var busy = false;
    String? err;

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => _ControllerScope(
        controllers: [reasonCtrl],
        child: StatefulBuilder(
          builder: (ctx, setModal) {
            final canSubmit = reasonCtrl.text.trim().length >= 3 && !busy;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Báo sự cố lịch hẹn · ${order.poNo}', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 10),
                    DropdownButtonFormField<String>(
                      initialValue: kind,
                      decoration: const InputDecoration(labelText: 'Loại sự cố *'),
                      items: const [
                        DropdownMenuItem(value: 'QcNoShow', child: Text('QC không tới / trễ khung giờ')),
                        DropdownMenuItem(value: 'SupplierDelayed', child: Text('Nhà cung cấp giao trễ')),
                        DropdownMenuItem(value: 'Other', child: Text('Sự cố khác')),
                      ],
                      onChanged: (v) => setModal(() => kind = v ?? 'QcNoShow'),
                    ),
                    const SizedBox(height: 10),
                    TextField(
                      controller: reasonCtrl,
                      maxLength: 300,
                      maxLines: 2,
                      decoration: const InputDecoration(labelText: 'Mô tả sự cố *'),
                      onChanged: (_) => setModal(() => err = null),
                    ),
                    if (err != null) ...[
                      const SizedBox(height: 6),
                      Text(err!, style: const TextStyle(color: AppColors.danger)),
                    ],
                    const SizedBox(height: 12),
                    FilledButton(
                      style: FilledButton.styleFrom(backgroundColor: AppColors.danger),
                      onPressed: !canSubmit
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await repo.reportScheduleIncident(
                                  order.poNo,
                                  incidentKind: kind,
                                  reason: reasonCtrl.text.trim(),
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang gửi…' : 'Gửi báo cáo sự cố'),
                    ),
                  ],
                ),
              ),
            ),
          );
          },
        ),
      ),
    );
    if (saved == true && mounted) {
      await _load();
      if (mounted) showAppToast(context, 'Đã ghi nhận sự cố và thông báo Admin.');
    }
  }

  Future<void> _openProcurementCase(ProcurementOrderItem order) async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    final hasPending = order.procurementRequest != null && order.procurementRequest!.trim().isNotEmpty;
    var kind = order.extensionUsed ? 'ScheduleSupport' : 'Extend';
    var supplementAction = 'Supplement';
    final reasonCtrl = TextEditingController();
    final idemKey = 'mob-case-${order.poNo}-${DateTime.now().millisecondsSinceEpoch}';
    var busy = false;
    var reloadNeeded = false;
    String? err;

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => _ControllerScope(
        controllers: [reasonCtrl],
        child: StatefulBuilder(
          builder: (ctx, setModal) {
            final canSubmit = reasonCtrl.text.trim().length >= 3 && !busy;
            return SafeArea(
              child: Padding(
                padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
                child: SingleChildScrollView(
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text(
                        hasPending ? 'Cập nhật đề nghị · ${order.poNo}' : 'Sự cố mua nguồn · ${order.poNo}',
                        style: Theme.of(ctx).textTheme.titleLarge,
                      ),
                      const SizedBox(height: 10),
                      if (hasPending)
                        DropdownButtonFormField<String>(
                          initialValue: supplementAction,
                          decoration: const InputDecoration(labelText: 'Thao tác *'),
                          items: const [
                            DropdownMenuItem(value: 'Supplement', child: Text('Bổ sung giải trình / chứng cứ')),
                            DropdownMenuItem(value: 'Withdraw', child: Text('Rút đề nghị')),
                          ],
                          onChanged: (v) => setModal(() => supplementAction = v ?? 'Supplement'),
                        )
                      else
                        DropdownButtonFormField<String>(
                          initialValue: kind,
                          decoration: const InputDecoration(labelText: 'Loại đề nghị *'),
                          items: [
                            if (!order.extensionUsed)
                              const DropdownMenuItem(value: 'Extend', child: Text('Gia hạn giao lần đầu (tối đa D10)')),
                            const DropdownMenuItem(value: 'ScheduleSupport', child: Text('Hỗ trợ lịch / báo QC vắng')),
                            const DropdownMenuItem(value: 'UnableToSource', child: Text('Dừng mua và đối soát')),
                          ],
                          onChanged: (v) => setModal(() => kind = v ?? 'ScheduleSupport'),
                        ),
                      const SizedBox(height: 10),
                      TextField(
                        controller: reasonCtrl,
                        maxLength: 300,
                        maxLines: 3,
                        decoration: const InputDecoration(labelText: 'Lý do / nội dung *'),
                        onChanged: (_) => setModal(() => err = null),
                      ),
                      if (err != null) ...[
                        const SizedBox(height: 6),
                        Text(err!, style: const TextStyle(color: AppColors.danger)),
                      ],
                      const SizedBox(height: 12),
                      FilledButton(
                        onPressed: !canSubmit
                            ? null
                            : () async {
                                setModal(() {
                                  busy = true;
                                  err = null;
                                });
                                try {
                                  if (hasPending) {
                                    await repo.supplementProcurementCase(
                                      order.poNo,
                                      action: supplementAction,
                                      reason: reasonCtrl.text.trim(),
                                      version: order.caseVersion,
                                      idempotencyKey: idemKey,
                                    );
                                  } else {
                                    await repo.requestProcurementCase(
                                      order.poNo,
                                      kind: kind,
                                      reason: reasonCtrl.text.trim(),
                                      version: order.caseVersion,
                                      idempotencyKey: idemKey,
                                    );
                                  }
                                  if (ctx.mounted) Navigator.of(ctx).pop(true);
                                } catch (e) {
                                  final msg = apiErrorMessage(e);
                                  if (msg.contains('409') || msg.contains('thay đổi') || msg.contains('phiên bản')) {
                                    reloadNeeded = true;
                                  }
                                  setModal(() {
                                    busy = false;
                                    err = msg;
                                  });
                                }
                              },
                        child: Text(busy ? 'Đang gửi…' : 'Gửi yêu cầu'),
                      ),
                    ],
                  ),
                ),
              ),
            );
          },
        ),
      ),
    );
    if (saved == true && mounted) {
      await _load();
      if (mounted) showAppToast(context, hasPending ? 'Đã cập nhật đề nghị mua nguồn.' : 'Đã gửi đề nghị mua nguồn cho Admin.');
    } else if (reloadNeeded && mounted) {
      await _load();
      if (mounted) showAppToast(context, 'Hồ sơ vừa được cập nhật, đã tải lại dữ liệu mới nhất.', error: true);
    }
  }

  Future<void> _openCreateOrder() async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    List<DirectoryParty> suppliers;
    try {
      suppliers = await repo.partyDirectory(roleType: 'Supplier');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
      return;
    }
    if (!mounted) return;
    if (suppliers.isEmpty) {
      showAppToast(context, 'Chưa có nhà cung cấp nào đã xác minh. Thêm đối tác trong Hồ sơ trại.', error: true);
      return;
    }

    final batch = ref.read(operatorBatchProvider(widget.batchCode)).value;
    final isCreditA1 = batch?.isCreditA1 == true;
    int? supplierId = suppliers.first.partyId;
    final qtyCtrl = TextEditingController();
    final priceCtrl = TextEditingController();
    final specCtrl = TextEditingController();
    final creditDaysCtrl = TextEditingController(text: isCreditA1 ? '3' : '');
    final varianceReasonCtrl = TextEditingController();
    var orderedOn = DateTime.now().toIso8601String().split('T').first;
    var busy = false;
    String? err;

    final created = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => _ControllerScope(
        controllers: [qtyCtrl, priceCtrl, specCtrl, creditDaysCtrl, varianceReasonCtrl],
        child: StatefulBuilder(
          builder: (ctx, setModal) {
            final qty = int.tryParse(qtyCtrl.text.trim()) ?? 0;
            final price = int.tryParse(priceCtrl.text.trim()) ?? 0;
            final creditDays = int.tryParse(creditDaysCtrl.text.trim()) ?? 0;
          final valid = supplierId != null &&
              qty > 0 &&
              (isCreditA1 ? (price > 0 && creditDays > 0) : (price >= 0 && specCtrl.text.trim().isNotEmpty));
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Lập đơn mua nguồn · ${widget.batchCode}', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 12),
                    DropdownButtonFormField<int>(
                      initialValue: supplierId,
                      decoration: const InputDecoration(labelText: 'Nhà cung cấp'),
                      items: [for (final s in suppliers) DropdownMenuItem(value: s.partyId, child: Text(s.legalName))],
                      onChanged: (v) => setModal(() => supplierId = v),
                    ),
                    const SizedBox(height: 10),
                    Row(
                      children: [
                        Expanded(
                          child: TextField(
                            controller: qtyCtrl,
                            keyboardType: TextInputType.number,
                            decoration: const InputDecoration(labelText: 'Số con', suffixText: 'con'),
                            onChanged: (_) => setModal(() {}),
                          ),
                        ),
                        const SizedBox(width: 10),
                        Expanded(
                          child: TextField(
                            controller: priceCtrl,
                            keyboardType: TextInputType.number,
                            decoration: InputDecoration(
                              labelText: isCreditA1 ? 'Giá thực tế mỗi kg' : 'Giá mỗi kg',
                              suffixText: 'đ/kg',
                            ),
                            onChanged: (_) => setModal(() {}),
                          ),
                        ),
                      ],
                    ),
                    if (isCreditA1) ...[
                      const SizedBox(height: 10),
                      TextField(
                        controller: creditDaysCtrl,
                        keyboardType: TextInputType.number,
                        decoration: const InputDecoration(labelText: 'Thời hạn trả vựa (ngày)', suffixText: 'ngày'),
                        onChanged: (_) => setModal(() {}),
                      ),
                      const SizedBox(height: 10),
                      TextField(
                        controller: varianceReasonCtrl,
                        maxLength: 300,
                        decoration: const InputDecoration(labelText: 'Lý do nếu vượt giá kế hoạch (tuỳ chọn)'),
                        onChanged: (_) => setModal(() {}),
                      ),
                    ],
                    const SizedBox(height: 10),
                    TextField(
                      controller: specCtrl,
                      maxLength: 300,
                      decoration: const InputDecoration(
                        labelText: 'Quy cách thoả thuận',
                        hintText: 'Cua thịt 280–320 g, còn sống, đủ càng',
                      ),
                      onChanged: (_) => setModal(() {}),
                    ),
                    const SizedBox(height: 6),
                    TextFormField(
                      initialValue: orderedOn,
                      decoration: const InputDecoration(labelText: 'Ngày đặt (YYYY-MM-DD)'),
                      onChanged: (v) => orderedOn = v.trim(),
                    ),
                    if (err != null) ...[
                      const SizedBox(height: 8),
                      Text(err!, style: const TextStyle(color: AppColors.danger)),
                    ],
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await repo.createProcurementOrder(
                                  widget.batchCode,
                                  supplierPartyId: supplierId!,
                                  orderedOn: orderedOn,
                                  agreedSpec: specCtrl.text.trim(),
                                  quantity: qty,
                                  unitPrice: price,
                                  creditDays: isCreditA1 ? creditDays : null,
                                  priceVarianceReason: varianceReasonCtrl.text.trim().isEmpty ? null : varianceReasonCtrl.text.trim(),
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang lập đơn…' : (qty > 0 && price > 0 ? 'Lập đơn · ${formatVnd(price)}/kg' : 'Lập đơn')),
                    ),
                  ],
                ),
              ),
            ),
          );
          },
        ),
      ),
    );
    if (created == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã lập đơn mua nguồn.');
    }
  }

  Future<void> _openCreateReceipt(ProcurementOrderItem order) async {
    final isV2 = order.isV2;
    final sites = isV2
        ? const <PartySite>[]
        : await ref.read(mySitesProvider(null).future).catchError((_) => const <PartySite>[]);
    if (!mounted) return;
    final receivingSites = [for (final s in sites) if (s.siteType != 'DeliveryAddress') s];

    final isInitialV2 = isV2 && order.receivedCount == 0 && order.pendingCount == 0 && order.shortageStartedAt == null;
    final idemKey = 'mob-gr-${order.poNo}-${DateTime.now().millisecondsSinceEpoch}';
    final countCtrl = TextEditingController();
    final kgCtrl = TextEditingController();
    final regionCtrl = TextEditingController(text: isV2 ? (order.lastOriginRegion ?? '') : '');
    final harvestedCtrl = TextEditingController(
      text: isV2 ? '' : DateTime.now().toIso8601String().split('T').first,
    );
    final speciesCtrl = TextEditingController(text: 'Scylla paramamosain');
    final lotCtrl = TextEditingController();
    final noteCtrl = TextEditingController();
    int? siteId;
    final canRemote = _quota?.eligible == true;
    final hasConfirmedReplacementSchedule = order.scheduleStatus == 'Confirmed' && order.schedulePurpose == 'Replacement';
    final remaining = (order.quantity - order.receivedCount).clamp(0, order.quantity);
    var inspectionMode = isInitialV2
        ? 'OnSite'
        : ((isV2 && canRemote && !hasConfirmedReplacementSchedule && remaining > 0 && remaining <= (_quota?.remoteRemaining ?? 0))
            ? 'Remote'
            : 'OnSite');
    var cancelExistingOnSiteSchedule = hasConfirmedReplacementSchedule && remaining > 0 && remaining <= (_quota?.remoteRemaining ?? 0);
    var busy = false;
    String? err;

    final created = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => _ControllerScope(
        controllers: [countCtrl, kgCtrl, regionCtrl, harvestedCtrl, speciesCtrl, lotCtrl, noteCtrl],
        child: StatefulBuilder(
          builder: (ctx, setModal) {
            final count = int.tryParse(countCtrl.text.trim()) ?? 0;
            final kg = double.tryParse(kgCtrl.text.trim().replaceAll(',', '.')) ?? 0;
            final harvestedStr = harvestedCtrl.text.trim();
          final harvestedOk = RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(harvestedStr);
          final replacementNeedSchedule = isV2 && !isInitialV2 && inspectionMode == 'OnSite' && !hasConfirmedReplacementSchedule;
          final valid = isV2
              ? (count > 0 && regionCtrl.text.trim().isNotEmpty && harvestedOk && !replacementNeedSchedule)
              : (count > 0 && kg > 0 && regionCtrl.text.trim().isNotEmpty && speciesCtrl.text.trim().isNotEmpty && harvestedOk);
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Nhận lô nguồn · ${order.poNo}', style: Theme.of(ctx).textTheme.titleLarge),
                    Text('${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con', style: Theme.of(ctx).textTheme.bodySmall),
                    const SizedBox(height: 12),
                    TextField(
                      controller: regionCtrl,
                      maxLength: 150,
                      decoration: InputDecoration(
                        labelText: isV2 ? 'Vùng thu hoạch *' : 'Vùng xuất xứ',
                        hintText: 'Rạch Gốc, Ngọc Hiển',
                      ),
                      onChanged: (_) => setModal(() {}),
                    ),
                    const SizedBox(height: 8),
                    if (isV2) ...[
                      TextField(
                        controller: countCtrl,
                        keyboardType: TextInputType.number,
                        decoration: InputDecoration(
                          labelText: 'Số con thực giao *',
                          suffixText: 'con',
                          helperText: order.availableToReceiveCount > 0 ? 'Tối đa ${order.availableToReceiveCount} con' : null,
                        ),
                        onChanged: (_) => setModal(() {}),
                      ),
                      const SizedBox(height: 10),
                      TextField(
                        controller: harvestedCtrl,
                        decoration: const InputDecoration(
                          labelText: 'Ngày thu hoạch (YYYY-MM-DD) *',
                          hintText: '2026-12-16',
                        ),
                        onChanged: (_) => setModal(() {}),
                      ),
                      const SizedBox(height: 10),
                      if (isInitialV2)
                        Container(
                          padding: const EdgeInsets.all(10),
                          decoration: BoxDecoration(
                            color: AppColors.surfaceMuted,
                            borderRadius: BorderRadius.circular(AppRadius.chip),
                          ),
                          child: Text(
                            'Hình thức kiểm: Kiểm trực tiếp tại trại (QC ${order.scheduledDate ?? ''} ${order.scheduledSlotLabel ?? order.scheduledSlotCode ?? ''})',
                            style: Theme.of(ctx).textTheme.bodySmall,
                          ),
                        )
                      else ...[
                        DropdownButtonFormField<String>(
                          initialValue: inspectionMode,
                          decoration: InputDecoration(
                            labelText: 'Hình thức kiểm giao bù',
                            helperText: canRemote
                                ? 'Còn hạn mức kiểm từ xa ${_quota!.remoteRemaining} con'
                                : (_quota?.blockedReason ?? 'Cần đạt tối thiểu kiểm tại trại để mở tự kiểm từ xa'),
                          ),
                          items: [
                            const DropdownMenuItem(value: 'OnSite', child: Text('QC kiểm tại trại (OnSite)')),
                            if (canRemote)
                              const DropdownMenuItem(value: 'Remote', child: Text('Hộ nuôi tự kiểm từ xa (Remote)')),
                          ],
                          onChanged: (v) => setModal(() => inspectionMode = v ?? 'OnSite'),
                        ),
                        if (replacementNeedSchedule) ...[
                          const SizedBox(height: 6),
                          const Text(
                            'Cần đặt lịch hẹn QC kiểm trực tiếp cho đợt giao bù và chờ QC nhận lịch trước khi lập phiếu.',
                            style: TextStyle(color: AppColors.danger, fontSize: 12.5),
                          ),
                        ],
                        if (inspectionMode == 'Remote' && hasConfirmedReplacementSchedule) ...[
                          const SizedBox(height: 4),
                          CheckboxListTile(
                            contentPadding: EdgeInsets.zero,
                            dense: true,
                            value: cancelExistingOnSiteSchedule,
                            onChanged: (v) => setModal(() => cancelExistingOnSiteSchedule = v ?? false),
                            title: const Text('Huỷ lịch hẹn QC tại trại hiện có'),
                          ),
                        ],
                      ],
                    ] else ...[
                      Row(
                        children: [
                          Expanded(
                            child: TextField(
                              controller: countCtrl,
                              keyboardType: TextInputType.number,
                              decoration: const InputDecoration(labelText: 'Số con', suffixText: 'con'),
                              onChanged: (_) => setModal(() {}),
                            ),
                          ),
                          const SizedBox(width: 10),
                          Expanded(
                            child: TextField(
                              controller: kgCtrl,
                              keyboardType: const TextInputType.numberWithOptions(decimal: true),
                              decoration: const InputDecoration(labelText: 'Khối lượng', suffixText: 'kg'),
                              onChanged: (_) => setModal(() {}),
                            ),
                          ),
                        ],
                      ),
                      const SizedBox(height: 8),
                      TextField(
                        controller: harvestedCtrl,
                        decoration: const InputDecoration(labelText: 'Ngày thu (YYYY-MM-DD)'),
                        onChanged: (_) => setModal(() {}),
                      ),
                      const SizedBox(height: 8),
                      TextField(
                        controller: speciesCtrl,
                        maxLength: 60,
                        decoration: const InputDecoration(labelText: 'Loài'),
                        onChanged: (_) => setModal(() {}),
                      ),
                      if (receivingSites.isNotEmpty) ...[
                        const SizedBox(height: 8),
                        DropdownButtonFormField<int?>(
                          initialValue: siteId,
                          decoration: const InputDecoration(labelText: 'Nơi nhận (tuỳ chọn)'),
                          items: [
                            const DropdownMenuItem<int?>(value: null, child: Text('Không ghi')),
                            for (final s in receivingSites) DropdownMenuItem<int?>(value: s.siteId, child: Text(s.name)),
                          ],
                          onChanged: (v) => setModal(() => siteId = v),
                        ),
                      ],
                      const SizedBox(height: 8),
                      TextField(
                        controller: lotCtrl,
                        maxLength: 30,
                        decoration: const InputDecoration(labelText: 'Mã lô nguồn (để trống: tự cấp)'),
                      ),
                      const SizedBox(height: 8),
                      TextField(
                        controller: noteCtrl,
                        maxLength: 300,
                        decoration: const InputDecoration(labelText: 'Ghi chú'),
                      ),
                      const SizedBox(height: 8),
                      DropdownButtonFormField<String>(
                        initialValue: inspectionMode,
                        decoration: InputDecoration(
                          labelText: 'Hình thức kiểm đầu vào',
                          helperText: canRemote
                              ? 'Còn hạn mức kiểm từ xa ${_quota!.remoteRemaining} con'
                              : (_quota?.blockedReason ?? 'Cần đạt tối thiểu kiểm tại trại để mở tự kiểm từ xa'),
                        ),
                        items: [
                          const DropdownMenuItem(value: 'OnSite', child: Text('QC kiểm tại trại (OnSite)')),
                          if (canRemote)
                            const DropdownMenuItem(value: 'Remote', child: Text('Hộ nuôi tự kiểm từ xa (Remote)')),
                        ],
                        onChanged: (v) => setModal(() => inspectionMode = v ?? 'OnSite'),
                      ),
                    ],
                    if (err != null) ...[
                      const SizedBox(height: 8),
                      Text(err!, style: const TextStyle(color: AppColors.danger)),
                    ],
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!valid || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).createGoodsReceipt(
                                  order.poNo,
                                  lotCode: isV2 || lotCtrl.text.trim().isEmpty ? null : lotCtrl.text.trim(),
                                  originRegion: regionCtrl.text.trim(),
                                  harvestedOn: harvestedStr,
                                  declaredSpecies: isV2 ? 'Scylla paramamosain' : speciesCtrl.text.trim(),
                                  declaredCount: count,
                                  declaredWeightKg: isV2 ? null : kg,
                                  siteId: isV2 ? null : siteId,
                                  note: isV2 || noteCtrl.text.trim().isEmpty ? null : noteCtrl.text.trim(),
                                  inspectionMode: inspectionMode,
                                  cancelExistingOnSiteSchedule: inspectionMode == 'Remote' && hasConfirmedReplacementSchedule ? cancelExistingOnSiteSchedule : false,
                                  idempotencyKey: idemKey,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang lập phiếu…' : 'Lập phiếu nhận'),
                    ),
                  ],
                ),
              ),
            ),
          );
          },
        ),
      ),
    );
    if (created == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã lập phiếu nhận. Chờ QC kiểm đầu vào.');
    }
  }

  Future<void> _showReceiptDetail(GoodsReceiptItem initial) async {
    final changed = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (_) => _ReceiptDetailSheet(batchCode: widget.batchCode, initial: initial),
    );
    if (changed == true && mounted) {
      await _load();
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final batch = ref.watch(operatorBatchProvider(widget.batchCode)).value;
    final holding = (batch?.hasHolding ?? true) ? ref.watch(batchHoldingProvider(widget.batchCode)).value : null;
    final isCreditA1 = batch?.isCreditA1 == true;
    final isV2 = batch?.isSingleSupplierV2 == true || (_preview?.sourcingTermsVersion == 2) || (_orders?.any((o) => o.isV2) ?? false);
    final canOrder = batch != null && _canOrderStatuses.contains(batch.status);
    final orders = _orders ?? const <ProcurementOrderItem>[];
    final receipts = _receipts ?? const <GoodsReceiptItem>[];
    final funded = batch?.quantity ?? 0;
    final ordered = orders.where((o) => o.status != 'Cancelled').fold<int>(0, (n, o) => n + o.quantity);
    final received = orders.fold<int>(0, (n, o) => n + o.receivedCount);
    final openReceipts = [
      for (final r in receipts)
        if (r.status == 'Inspecting' || r.status == 'PendingVerification' || r.status == 'Flagged') r,
    ];
    final hasOpenReceipt = openReceipts.isNotEmpty;
    final pendingBatch = isV2
        ? openReceipts.fold<int>(0, (n, r) => n + r.declaredCount)
        : openReceipts.fold<int>(0, (n, r) => n + (r.declaredCount - r.acceptedCount).clamp(0, r.declaredCount));

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: _load,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: 'Nguồn cua · ${widget.batchCode}',
                trailing: canOrder && !isV2
                    ? FilledButton.tonalIcon(
                        onPressed: _openCreateOrder,
                        icon: const Icon(Icons.add_rounded, size: 18),
                        label: const Text('Lập đơn'),
                      )
                    : null,
              ),
              const SizedBox(height: 14),
              FactGrid(
                facts: [
                  Fact('Được cấp vốn', '$funded con'),
                  if ((batch?.allowRestock ?? true) && !isCreditA1 && !isV2)
                    Fact('Thả bù tối đa', holding == null ? '—' : '${holding.maxRestock} con'),
                  Fact('Đã đặt mua', '$ordered con', color: palette.info),
                  Fact(isV2 ? 'Đạt · Chờ' : 'Đạt đầu vào', isV2 ? '$received đạt · $pendingBatch chờ' : '$received con', color: palette.success),
                ],
              ),
              if (isV2 &&
                  canOrder &&
                  _preview != null &&
                  (orders.isEmpty || orders.any((o) => o.status == 'AwaitingSchedule'))) ...[
                const SizedBox(height: 12),
                Builder(
                  builder: (context) {
                    final preview = _preview!;
                    final isAwaiting = preview.existingPoStatus == 'AwaitingSchedule' && preview.existingPoNo != null;
                    final chosenSlot = _selectedSlot ?? preview.recommendedSlotCode;
                    final canSubmit = isAwaiting
                        ? (preview.canConfirmDeliverySchedule && !preview.scheduleRecoveryRequiresAdmin && (chosenSlot ?? '').isNotEmpty && (preview.expectedDeliveryDate ?? '').isNotEmpty)
                        : preview.canConfirm;
                    return AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text(
                            isAwaiting ? 'Lịch giao cua nguồn · ${preview.existingPoNo}' : 'Lịch giao cua nguồn',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          const SizedBox(height: 8),
                          KeyValueList(
                            rows: [
                              ('Nhà cung cấp duy nhất', preview.supplierName ?? '—'),
                              if (preview.scheduleDueAt != null)
                                ('Hạn chọn lịch', preview.scheduleDueAt!.toLocal().toString().substring(0, 16)),
                              if (preview.initialDeliveryDueAt != null)
                                ('Hạn giao lần đầu', preview.initialDeliveryDueAt!.toLocal().toString().substring(0, 16)),
                              if (preview.waitingFor != null && preview.waitingFor!.isNotEmpty)
                                ('Đang chờ', preview.waitingFor!),
                              ('Số con được cấp vốn', '${preview.fundedQuantity} con'),
                              (
                                'Cỡ cua đầu vào',
                                preview.minWeightG != null && preview.maxWeightG != null
                                    ? '${preview.minWeightG}–${preview.maxWeightG} g (TB ${preview.representativeWeightG ?? '—'} g)'
                                    : (preview.inputWeightBracketId ?? '—'),
                              ),
                              ('Đơn giá đầu vào', '${formatVnd(preview.pricePerKgVnd)}/kg'),
                              ('Khối lượng ước tính', _estimatedKg(preview)),
                              ('Ngân sách mua nguồn', formatVnd(preview.seedBudgetVnd)),
                              if ((preview.expectedDeliveryDate ?? '').isNotEmpty)
                                ('Ngày giao dự kiến', preview.expectedDeliveryDate!),
                              if ((preview.receivingSiteName ?? '').isNotEmpty)
                                (
                                  'Địa điểm nhận',
                                  '${preview.receivingSiteName}${(preview.receivingSiteAddress ?? '').isNotEmpty ? ' — ${preview.receivingSiteAddress}' : ''}',
                                ),
                              ('Thời hạn giao bù', '${preview.replacementWindowHours} giờ'),
                              if (_payables?.paysSupplierDirectly ?? false)
                                ('Trả tiền cua', 'CrabShare trả thẳng vựa trong 24 giờ sau khi QC nhận xong')
                              else
                                ('Hạn công nợ vựa', '${preview.creditDays} ngày'),
                            ],
                          ),
                          if (preview.scheduleRecoveryRequiresAdmin) ...[
                            const SizedBox(height: 8),
                            Text(
                              'Ngày giao dự kiến (${preview.originalExpectedDeliveryDate ?? preview.expectedDeliveryDate ?? '—'}) đã quá hạn khôi phục tự động. Vui lòng liên hệ Admin dời ngày giao.',
                              style: TextStyle(color: palette.danger, fontSize: 12.5, fontWeight: FontWeight.w600),
                            ),
                          ],
                          if (preview.availableSlots.isNotEmpty) ...[
                            const SizedBox(height: 10),
                            Text('Khung giờ QC kiểm tại trại', style: Theme.of(context).textTheme.labelLarge),
                            const SizedBox(height: 6),
                            Wrap(
                              spacing: 8,
                              runSpacing: 6,
                              children: [
                                for (final slot in preview.availableSlots)
                                  ChoiceChip(
                                    label: Text(slot.available ? slot.label : '${slot.label} (${slot.unavailableReason ?? 'Hết QC'})'),
                                    selected: chosenSlot == slot.slotCode,
                                    onSelected: slot.available ? (_) => setState(() => _selectedSlot = slot.slotCode) : null,
                                  ),
                              ],
                            ),
                          ],
                          if (!canSubmit && (preview.blockedReason ?? '').isNotEmpty) ...[
                            const SizedBox(height: 8),
                            Text(preview.blockedReason!, style: TextStyle(color: palette.danger)),
                          ],
                          const SizedBox(height: 12),
                          FilledButton.icon(
                            onPressed: (!canSubmit || _confirming) ? null : _confirmSingleOrder,
                            icon: const Icon(Icons.check_circle_outline_rounded, size: 18),
                            label: Text(_confirming ? 'Đang xác nhận…' : 'Xác nhận lịch giao cua'),
                          ),
                        ],
                      ),
                    );
                  },
                ),
              ],
              if (_payables != null && _payables!.payablePolicyVersion >= 2) ...[
                const SizedBox(height: 10),
                Builder(
                  builder: (context) {
                    final p = _payables!;
                    final reportedFullPending = p.totalRemainingVnd > 0 && p.totalPendingPaidVnd >= p.totalRemainingVnd;
                    final String statusLine;
                    final Color statusColor;
                    if (p.totalPrincipalVnd <= 0) {
                      statusLine = 'Chưa phát sinh công nợ nhà cung cấp';
                      statusColor = palette.inkMuted;
                    } else if (reportedFullPending) {
                      statusLine = 'Đã báo trả đủ ${formatVnd(p.totalPendingPaidVnd)}, chờ Admin kiểm tra';
                      statusColor = palette.info;
                    } else if (p.totalRemainingVnd <= 0) {
                      statusLine = 'Đã thanh toán xong';
                      statusColor = palette.success;
                    } else if (p.platformPayVnd > 0) {
                      statusLine = p.totalReportableRemainingVnd > 0
                          ? 'CrabShare trả ${formatVnd(p.platformPayVnd)} · Bạn trả phần vượt ${formatVnd(p.totalReportableRemainingVnd)}'
                          : 'CrabShare trả ${formatVnd(p.platformPayVnd)}, bạn không phải trả khoản này';
                      statusColor = palette.info;
                    } else if (p.overdueCount > 0) {
                      statusLine = 'Quá hạn trả · còn phải trả ${formatVnd(p.totalRemainingVnd)}';
                      statusColor = palette.danger;
                    } else if (p.dueDateStatus == 'Provisional') {
                      statusLine = 'Tạm tính — chưa bắt đầu kỳ hạn chung (chờ hoàn tất nghiệm thu)';
                      statusColor = palette.warning;
                    } else if (p.totalVerifiedPaidVnd > 0 || p.totalPendingPaidVnd > 0) {
                      statusLine = 'Đã xác nhận ${formatVnd(p.totalVerifiedPaidVnd)} · Chờ duyệt ${formatVnd(p.totalPendingPaidVnd)}';
                      statusColor = palette.info;
                    } else {
                      statusLine = 'Còn được báo trả ${formatVnd(p.totalReportableRemainingVnd)}';
                      statusColor = palette.warning;
                    }
                    return AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Text('Công nợ nhà cung cấp', style: Theme.of(context).textTheme.titleMedium),
                          const SizedBox(height: 6),
                          Text(statusLine, style: TextStyle(color: statusColor, fontWeight: FontWeight.w600, fontSize: 13)),
                          const SizedBox(height: 8),
                          KeyValueList(
                            rows: [
                              ('Tiền mua cua', formatVnd(p.netPayableVnd)),
                              ('Đã xác nhận trả', formatVnd(p.totalVerifiedPaidVnd)),
                              if (p.totalPendingPaidVnd > 0)
                                ('Đang chờ Admin duyệt', formatVnd(p.totalPendingPaidVnd)),
                              if (!p.paysSupplierDirectly || p.totalReportableRemainingVnd > 0)
                                ('Còn được báo trả', formatVnd(p.totalReportableRemainingVnd)),
                              if (!p.paysSupplierDirectly)
                                (
                                  'Hạn trả chung',
                                  p.commonEffectiveDueDate != null && p.commonEffectiveDueDate!.isNotEmpty
                                      ? p.commonEffectiveDueDate!
                                      : 'Chờ hoàn tất nghiệm thu',
                                ),
                              if (p.operatorOverageVnd > 0)
                                ('Hộ nuôi tự bù vượt ngân sách', formatVnd(p.operatorOverageVnd)),
                              if (p.underBudgetVnd > 0 && (p.dueDateStatus == 'Locked' || p.dueDateStatus == 'ShortCloseLocked'))
                                ('Dưới ngân sách cua đầu vào', formatVnd(p.underBudgetVnd)),
                            ],
                          ),
                          if (p.operatorOverageVnd > 0) ...[
                            const SizedBox(height: 6),
                            Text(
                              'Phần vượt ngân sách do hộ nuôi tự thanh toán với vựa, không khấu trừ vào vốn vận hành.',
                              style: TextStyle(color: palette.warning, fontSize: 12),
                            ),
                          ],
                          if ((p.blockedReason ?? '').isNotEmpty && p.platformPayVnd == 0) ...[
                            const SizedBox(height: 6),
                            Text(p.blockedReason!, style: TextStyle(color: palette.danger, fontSize: 12)),
                          ],
                        ],
                      ),
                    );
                  },
                ),
              ] else if (_payables != null && _payables!.sourcingTermsVersion == 2) ...[
                const SizedBox(height: 10),
                AppCard(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Text('Ngân sách & Công nợ nhà cung cấp', style: Theme.of(context).textTheme.titleMedium),
                      const SizedBox(height: 8),
                      KeyValueList(
                        rows: [
                          ('Ngân sách cua đầu vào', formatVnd(_payables!.seedBudgetVnd)),
                          (
                            _payables!.isProvisional ? 'Công nợ ròng (tạm tính)' : 'Công nợ ròng phải trả vựa',
                            formatVnd(_payables!.netPayableVnd),
                          ),
                          if (_payables!.operatorOverageVnd > 0)
                            ('Hộ nuôi tự bù vượt ngân sách', formatVnd(_payables!.operatorOverageVnd)),
                          if (_payables!.underBudgetVnd > 0)
                            ('Dưới ngân sách', formatVnd(_payables!.underBudgetVnd)),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
              if (_quota != null) ...[
                const SizedBox(height: 10),
                AppCard(
                  color: _quota!.eligible ? palette.success.withValues(alpha: 0.08) : palette.surfaceMuted,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        _quota!.eligible
                            ? 'Đã mở kiểm đầu vào từ xa: còn ${_quota!.remoteRemaining}/${_quota!.batchRemoteCap} con'
                            : 'Kiểm từ xa chưa mở',
                        style: const TextStyle(fontWeight: FontWeight.w700),
                      ),
                      const SizedBox(height: 2),
                      Text(
                        _quota!.blockedReason ??
                            'Đã nhận tại trại ${_quota!.onSiteAccepted}/${_quota!.minOnSiteRequired} con (${_quota!.minOnSitePct.toStringAsFixed(0)}%) · Tối đa ${_quota!.maxPerReceipt} con/phiếu.',
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                    ],
                  ),
                ),
              ],
              if (_loading)
                const Padding(padding: EdgeInsets.only(top: 16), child: LoadingSkeleton(rows: 2))
              else if (_error != null)
                Padding(
                  padding: const EdgeInsets.only(top: 16),
                  child: ErrorView(message: apiErrorMessage(_error!), onRetry: _load),
                )
              else ...[
                const SectionHeader(title: 'Đơn mua nguồn'),
                if (orders.isEmpty)
                  const EmptyState(icon: Icons.shopping_cart_outlined, title: 'Chưa có đơn mua nguồn')
                else
                  for (final o in orders) ...[
                    Builder(
                      builder: (context) {
                        final isInitialDelivery =
                            o.receivedCount == 0 && o.pendingCount == 0 && o.shortageStartedAt == null;
                        final needsConfirmedInitialSchedule =
                            isV2 && isInitialDelivery && o.scheduleStatus != 'Confirmed';
                        return AppCard(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.stretch,
                            children: [
                              Row(
                                children: [
                                  Expanded(child: Text(o.supplierName, style: Theme.of(context).textTheme.titleMedium)),
                                  StatusPill(kind: 'procurement', value: o.status),
                                ],
                              ),
                              const SizedBox(height: 4),
                              Text('${o.poNo} · ${o.agreedSpec}', style: Theme.of(context).textTheme.bodySmall),
                              const SizedBox(height: 8),
                              KeyValueList(
                                rows: [
                                  (
                                    'Số lượng đã nhận',
                                    isV2 && o.pendingCount > 0
                                        ? '${o.receivedCount} / ${o.quantity} đạt · ${o.pendingCount} chờ'
                                        : '${o.receivedCount} / ${o.quantity} con',
                                  ),
                                  if (isV2) ('Có thể nhận thêm', '${o.availableToReceiveCount} con'),
                                  ('Đơn giá', '${formatVnd(o.unitPrice)}/kg'),
                                  if (o.creditDays != null && !(_payables?.paysSupplierDirectly ?? false)) ('Thời hạn trả vựa', '${o.creditDays} ngày'),
                                  if (o.orderedOn != null) ('Ngày đặt', formatDate(o.orderedOn!)),
                                  if (isV2 && (o.scheduledDate ?? '').isNotEmpty)
                                    (
                                      'Lịch QC hẹn kiểm',
                                      '${o.scheduledDate!} · ${o.scheduledSlotLabel ?? o.scheduledSlotCode ?? ''}',
                                    ),
                                  if (isV2 && (o.scheduleStatus ?? '').isNotEmpty)
                                    ('Trạng thái lịch QC', statusLabel('scheduleStatus', o.scheduleStatus)),
                                  if (isV2 && o.scheduleStatus == 'PendingQcResponse' && o.scheduleResponseDueAt != null)
                                    (
                                      'Hạn QC phản hồi',
                                      'trước ${formatTime(o.scheduleResponseDueAt!)} ${formatDate(o.scheduleResponseDueAt!)}${o.scheduleAttemptNo != null ? ' · lượt ${o.scheduleAttemptNo}/${o.scheduleMaxAutoAttempts ?? 3}' : ''}',
                                    ),
                                  if (isV2 && (o.scheduledQcResponseStatus ?? '').isNotEmpty)
                                    ('Phản hồi QC', statusLabel('scheduleResponse', o.scheduledQcResponseStatus)),
                                  if (isV2 && (o.scheduleSiteName ?? '').isNotEmpty)
                                    ('Địa điểm kiểm', o.scheduleSiteName!),
                                  if (isV2 && o.scheduleArrivedAt != null)
                                    ('QC có mặt lúc', '${formatTime(o.scheduleArrivedAt!)} ${formatDate(o.scheduleArrivedAt!)}'),
                                  if (isV2 && o.pendingScheduleStatus == 'PendingQcResponse' && (o.pendingScheduleDate ?? '').isNotEmpty)
                                    (
                                      'Đề nghị đổi lịch (chờ QC)',
                                      '${o.pendingScheduleDate!} · ${o.pendingScheduleSlotLabel ?? o.pendingScheduleSlotCode ?? ''}',
                                    ),
                                  if (o.lateDeliveryDueAt != null && o.shortageCount > 0)
                                    ('Hạn giao trễ được duyệt', '${formatTime(o.lateDeliveryDueAt!)} ${formatDate(o.lateDeliveryDueAt!)}')
                                  else if ((o.effectiveReplacementDueAt ?? o.replacementDueAt) != null && o.shortageCount > 0)
                                    (
                                      'Hạn giao bù (${o.shortageCount} con)',
                                      '${formatTime((o.effectiveReplacementDueAt ?? o.replacementDueAt)!)} ${formatDate((o.effectiveReplacementDueAt ?? o.replacementDueAt)!)}',
                                    ),
                                  if (isV2 && o.initialDeliveryDueAt != null)
                                    ('Hạn giao lần đầu', '${formatTime(o.initialDeliveryDueAt!)} ${formatDate(o.initialDeliveryDueAt!)}'),
                                  if (isV2 && (o.waitingFor ?? '').isNotEmpty)
                                    ('Trạng thái chờ', o.waitingFor!),
                                  if (isV2 && o.extensionUsed)
                                    ('Gia hạn', 'Đã dùng 1/1 (tối đa D10)'),
                                  if (isV2 && o.supplierChangeUsed)
                                    ('Thay vựa', 'Đã dùng 1/1'),
                                  if (o.isShortClosed) ('Trạng thái đơn', 'Đã chốt thiếu'),
                                ],
                              ),
                              if (isV2 && o.blockedReasons.isNotEmpty) ...[
                                const SizedBox(height: 6),
                                Text(
                                  o.blockedReasons.join(' '),
                                  style: TextStyle(color: palette.warning, fontSize: 12.5),
                                ),
                              ],
                              if (isV2 && o.isInitialDeliveryDateExpired) ...[
                                const SizedBox(height: 6),
                                Text(
                                  'Ngày giao ban đầu (${o.originalExpectedDeliveryDate ?? '—'}) đã quá hạn.',
                                  style: TextStyle(color: palette.danger, fontSize: 12.5),
                                ),
                              ],
                              if (isV2 && o.scheduleStatus == 'WaitingForQc' && (o.scheduleWaitingDetail ?? '').isNotEmpty) ...[
                                const SizedBox(height: 6),
                                Text(
                                  o.scheduleWaitingDetail!,
                                  style: TextStyle(color: palette.danger, fontSize: 12.5),
                                ),
                              ],
                              if (isV2 && (o.scheduleIncidentNote ?? '').isNotEmpty) ...[
                                const SizedBox(height: 6),
                                Text(
                                  'Sự cố lịch hẹn: ${o.scheduleIncidentNote!}',
                                  style: TextStyle(color: palette.danger, fontSize: 12.5),
                                ),
                              ],
                              if (isV2 && o.shortageIncidentStatus == 'Overdue') ...[
                                const SizedBox(height: 6),
                                Text('Quá hạn giao bù — chờ Admin xử lý sự cố hoặc vựa giao bù.', style: TextStyle(color: palette.danger, fontSize: 12.5)),
                              ],
                              if (o.canReceive && canOrder) ...[
                                const SizedBox(height: 8),
                                OutlinedButton.icon(
                                  onPressed: ((isV2 && hasOpenReceipt) || needsConfirmedInitialSchedule)
                                      ? null
                                      : () => _openCreateReceipt(o),
                                  icon: const Icon(Icons.assignment_returned_outlined, size: 18),
                                  label: Text(
                                    needsConfirmedInitialSchedule
                                        ? 'Chờ QC nhận lịch kiểm'
                                        : (isV2 && hasOpenReceipt)
                                            ? 'Hoàn tất phiếu đang mở trước'
                                            : (isV2 && o.shortageCount > 0 && o.shortageStartedAt != null)
                                                ? 'Nhận giao bù · ${o.shortageCount} con'
                                                : 'Nhận lô nguồn',
                                  ),
                                ),
                                if (isV2 && !hasOpenReceipt) ...[
                                  const SizedBox(height: 6),
                                  Row(
                                    children: [
                                      Expanded(
                                        child: TextButton.icon(
                                          onPressed: () => _openSchedule(o),
                                          icon: const Icon(Icons.event_available_outlined, size: 16),
                                          label: const Text('Đặt / Đổi lịch QC'),
                                        ),
                                      ),
                                      Expanded(
                                        child: TextButton.icon(
                                          onPressed: () => _openScheduleIncident(o),
                                          icon: const Icon(Icons.report_problem_outlined, size: 16),
                                          label: const Text('Báo sự cố'),
                                        ),
                                      ),
                                    ],
                                  ),
                                ],
                              ],
                              if (isV2 && canOrder && o.initialDeliveryDueAt != null) ...[
                                const SizedBox(height: 6),
                                OutlinedButton.icon(
                                  onPressed: () => _openProcurementCase(o),
                                  icon: const Icon(Icons.support_agent_outlined, size: 16),
                                  label: Text(
                                    (o.procurementRequest ?? '').isNotEmpty
                                        ? 'Cập nhật / rút đề nghị'
                                        : 'Báo sự cố mua nguồn',
                                  ),
                                ),
                              ],
                            ],
                          ),
                        );
                      },
                    ),
                    const SizedBox(height: 10),
                  ],
                const SectionHeader(title: 'Phiếu nhận hàng'),
                if (receipts.isEmpty)
                  const EmptyState(icon: Icons.receipt_outlined, title: 'Chưa có phiếu nhận hàng nào')
                else
                  for (final r in receipts) ...[
                    AppCard(
                      onTap: () => _showReceiptDetail(r),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Row(
                            children: [
                              Expanded(child: Text('${r.receiptNo} · ${r.originRegion}', style: Theme.of(context).textTheme.titleMedium)),
                              StatusPill(kind: 'receipt', value: r.status),
                            ],
                          ),
                          const SizedBox(height: 6),
                          SoftProgressBar(
                            value: r.declaredCount == 0 ? 0 : r.checkedCount / r.declaredCount,
                            color: palette.success,
                          ),
                          const SizedBox(height: 6),
                          Text(
                            'Đã kiểm ${r.checkedCount}/${r.declaredCount} con · Đạt ${r.acceptedCount} · Loại ${r.rejectedCount}',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 10),
                  ],
              ],
            ],
          ),
        ),
      ),
    );
  }
}

class _ReceiptDetailSheet extends ConsumerStatefulWidget {
  const _ReceiptDetailSheet({required this.batchCode, required this.initial});
  final String batchCode;
  final GoodsReceiptItem initial;

  @override
  ConsumerState<_ReceiptDetailSheet> createState() => _ReceiptDetailSheetState();
}

class _ReceiptDetailSheetState extends ConsumerState<_ReceiptDetailSheet> {
  late GoodsReceiptItem _r = widget.initial;
  Timer? _timer;
  bool _busy = false;
  bool _changed = false;

  @override
  void initState() {
    super.initState();
    _timer = Timer.periodic(const Duration(seconds: 15), (_) => _refresh());
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  Future<void> _refresh() async {
    try {
      final latest = await ref.read(operatorExtendedRepositoryProvider).goodsReceipt(_r.receiptNo);
      if (mounted) setState(() => _r = latest);
    } catch (_) {}
  }

  Future<void> _recordRemoteCrab() async {
    final weightCtrl = TextEditingController();
    final tareCtrl = TextEditingController();
    final slotCtrl = TextEditingController();
    var sex = 'Male';
    var maturity = 'Mature';
    String? token;
    int? intakeEvId;
    var busy = false;
    String? err;

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Ghi nhận cua từ xa · ${_r.receiptNo}', style: Theme.of(ctx).textTheme.titleLarge),
                  const SizedBox(height: 10),
                  Row(
                    children: [
                      Expanded(
                        child: TextField(
                          controller: weightCtrl,
                          keyboardType: const TextInputType.numberWithOptions(decimal: true),
                          decoration: const InputDecoration(labelText: 'Khối lượng (g)', suffixText: 'g'),
                        ),
                      ),
                      const SizedBox(width: 8),
                      OutlinedButton.icon(
                        onPressed: busy
                            ? null
                            : () async {
                                setModal(() => busy = true);
                                try {
                                  final w = await ref
                                      .read(operatorExtendedRepositoryProvider)
                                      .operatorCaptureWeight(_r.receiptNo);
                                  weightCtrl.text = w.weightG.toStringAsFixed(1);
                                  token = w.weightReadingToken;
                                  setModal(() {
                                    busy = false;
                                    err = null;
                                  });
                                } catch (e) {
                                  setModal(() {
                                    busy = false;
                                    err = apiErrorMessage(e);
                                  });
                                }
                              },
                        icon: const Icon(Icons.scale_rounded, size: 18),
                        label: const Text('Lấy cân AI'),
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(
                    controller: tareCtrl,
                    keyboardType: const TextInputType.numberWithOptions(decimal: true),
                    decoration: const InputDecoration(labelText: 'Trừ dây / bì (tuỳ chọn)', suffixText: 'g'),
                  ),
                  const SizedBox(height: 8),
                  Row(
                    children: [
                      Expanded(
                        child: DropdownButtonFormField<String>(
                          initialValue: sex,
                          decoration: const InputDecoration(labelText: 'Giới tính'),
                          items: const [
                            DropdownMenuItem(value: 'Male', child: Text('Đực')),
                            DropdownMenuItem(value: 'Female', child: Text('Cái')),
                          ],
                          onChanged: (v) => setModal(() => sex = v ?? 'Male'),
                        ),
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: DropdownButtonFormField<String>(
                          initialValue: maturity,
                          decoration: const InputDecoration(labelText: 'Độ trưởng thành'),
                          items: const [
                            DropdownMenuItem(value: 'Mature', child: Text('Trưởng thành')),
                            DropdownMenuItem(value: 'Immature', child: Text('Non')),
                          ],
                          onChanged: (v) => setModal(() => maturity = v ?? 'Mature'),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(
                    controller: slotCtrl,
                    decoration: const InputDecoration(labelText: 'Mã hộp xếp tạm (tuỳ chọn)', hintText: 'B001'),
                  ),
                  const SizedBox(height: 8),
                  OutlinedButton.icon(
                    onPressed: busy
                        ? null
                        : () async {
                            final photo = await ref.read(photoCameraProvider).capture();
                            if (photo == null) return;
                            setModal(() => busy = true);
                            try {
                              final ev = await ref.read(evidenceRepositoryProvider).upload(
                                batchCode: widget.batchCode,
                                slotCode: slotCtrl.text.trim().isEmpty
                                    ? 'INTAKE'
                                    : slotCtrl.text.trim().toUpperCase(),
                                photo: photo,
                                slotEventType: _r.status == 'RetakeRequired' ? 'Retake' : 'ScaleTicket',
                              );
                              setModal(() {
                                intakeEvId = ev.id;
                                busy = false;
                                err = null;
                              });
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    icon: Icon(intakeEvId == null ? Icons.camera_alt_outlined : Icons.check_circle_rounded),
                    label: Text(intakeEvId == null ? 'Chụp ảnh cua + cân (GPS)' : 'Đã có ảnh #$intakeEvId'),
                  ),
                  if (err != null) ...[
                    const SizedBox(height: 8),
                    Text(err!, style: const TextStyle(color: AppColors.danger)),
                  ],
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: busy
                        ? null
                        : () async {
                            final w = double.tryParse(weightCtrl.text.trim().replaceAll(',', '.'));
                            final tare = double.tryParse(tareCtrl.text.trim().replaceAll(',', '.'));
                            if (w == null || w <= 0) {
                              setModal(() => err = 'Nhập khối lượng > 0 g.');
                              return;
                            }
                            if (tare != null && tare > 0 && tare >= w) {
                              setModal(() => err = 'Trừ bì phải nhỏ hơn khối lượng cân.');
                              return;
                            }
                            if (token == null && intakeEvId == null) {
                              setModal(() => err = 'Cần lấy cân GradeAI hoặc chụp ảnh cân kèm GPS.');
                              return;
                            }
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).recordRemoteIntake(_r.receiptNo, {
                                'species': 'Scylla paramamosain',
                                'sex': sex,
                                'maturity': maturity,
                                'speciesOk': true,
                                'alive': true,
                                'healthy': true,
                                'twoClaws': true,
                                'foodSafe': true,
                                'weightG': w,
                                if (tare != null && tare > 0) 'tareWeightG': tare,
                                'weightReadingToken': ?token,
                                'intakeEvidenceId': ?intakeEvId,
                                if (slotCtrl.text.trim().isNotEmpty) 'slotCode': slotCtrl.text.trim().toUpperCase(),
                              });
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang gửi…' : 'Ghi nhận con cua'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
    weightCtrl.dispose();
    tareCtrl.dispose();
    slotCtrl.dispose();
    if (saved == true) {
      _changed = true;
      await _refresh();
      if (mounted) showAppToast(context, 'Đã ghi nhận con cua kiểm từ xa.');
    }
  }

  Future<void> _submitRemote() async {
    int? confirmedDeliveredCount;
    String? shortDeliveryReason;
    if (_r.checkedCount < _r.declaredCount) {
      final typed = await showConfirmSheet(
        context,
        title: 'Xác nhận giao thiếu khi kiểm từ xa',
        message: 'Mới kiểm ${_r.checkedCount}/${_r.declaredCount} con. Nhập lý do giao thiếu để gửi QC duyệt.',
        confirmLabel: 'Gửi QC duyệt (${_r.checkedCount} con)',
        reasonLabel: 'Lý do giao thiếu (bắt buộc)',
        danger: false,
      );
      if (typed == null || typed.trim().isEmpty) {
        if (typed != null && mounted) showAppToast(context, 'Vui lòng nhập lý do giao thiếu.', error: true);
        return;
      }
      confirmedDeliveredCount = _r.checkedCount;
      shortDeliveryReason = typed.trim();
    }
    if (!mounted) return;
    setState(() => _busy = true);
    try {
      final updated = await ref.read(operatorExtendedRepositoryProvider).submitRemoteReceipt(
        _r.receiptNo,
        confirmedDeliveredCount: confirmedDeliveredCount,
        shortDeliveryReason: shortDeliveryReason,
        expectedSubmissionVersion: _r.remoteSubmissionVersion,
      );
      _changed = true;
      if (mounted) {
        setState(() {
          _r = updated;
          _busy = false;
        });
        showAppToast(context, 'Đã gửi phiếu kiểm từ xa lên QC duyệt.');
      }
    } catch (e) {
      if (mounted) {
        setState(() => _busy = false);
        showAppToast(context, apiErrorMessage(e), error: true);
      }
    }
  }

  Future<void> _cancelReceipt() async {
    final ok = await showConfirmSheet(
      context,
      title: 'Huỷ phiếu ${_r.receiptNo}',
      message: 'Chỉ huỷ được khi phiếu chưa có cua nhập tồn.',
      confirmLabel: 'Huỷ phiếu',
      danger: true,
    );
    if (ok == null || !mounted) return;
    setState(() => _busy = true);
    try {
      final updated = await ref.read(operatorExtendedRepositoryProvider).cancelReceipt(_r.receiptNo, reason: 'Huỷ trên Mobile');
      _changed = true;
      if (mounted) {
        setState(() {
          _r = updated;
          _busy = false;
        });
        showAppToast(context, 'Đã huỷ phiếu ${_r.receiptNo}.');
      }
    } catch (e) {
      if (mounted) {
        setState(() => _busy = false);
        showAppToast(context, apiErrorMessage(e), error: true);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return SafeArea(
      child: Padding(
        padding: const EdgeInsets.fromLTRB(20, 14, 20, 24),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(child: Text('Phiếu nhận ${_r.receiptNo}', style: Theme.of(context).textTheme.titleLarge)),
                StatusPill(kind: 'receipt', value: _r.status),
              ],
            ),
            const SizedBox(height: 12),
            SoftProgressBar(
              value: _r.declaredCount == 0 ? 0 : _r.checkedCount / _r.declaredCount,
              color: palette.success,
            ),
            const SizedBox(height: 10),
            KeyValueList(
              rows: [
                ('Hình thức', _r.isRemote ? 'Tự kiểm từ xa (Remote)' : 'QC tại trại (OnSite)'),
                ('Mã lô nguồn', _r.lotCode),
                ('Đơn mua', _r.poNo),
                if ((_r.supplierName ?? '').isNotEmpty) ('Nhà cung cấp', _r.supplierName!),
                ('Vùng xuất xứ', _r.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : _r.originRegion),
                if ((_r.payableNo ?? '').isNotEmpty) ('Mã công nợ vựa', _r.payableNo!),
                (
                  'Thực giao',
                  _r.declaredWeightKg != null
                      ? '${_r.declaredCount} con · ${formatNumber(_r.declaredWeightKg!, 'kg')}'
                      : '${_r.declaredCount} con',
                ),
                ('Đạt / Loại', '${_r.acceptedCount} đạt · ${_r.rejectedCount} loại'),
                ('Khối lượng đạt', formatNumber(_r.acceptedWeightG / 1000, 'kg')),
                if (_r.receivedAt != null) ('Nhận lúc', '${formatTime(_r.receivedAt!)} ${formatDate(_r.receivedAt!)}'),
                if (_r.completedAt != null) ('Kiểm xong', '${formatTime(_r.completedAt!)} ${formatDate(_r.completedAt!)}'),
                if ((_r.remoteReviewNote ?? '').isNotEmpty) ('Phản hồi QC', _r.remoteReviewNote!),
                if ((_r.remoteFlagReason ?? '').isNotEmpty) ('Cờ cảnh báo ảnh', statusLabel('remoteFlagReason', _r.remoteFlagReason)),
              ],
            ),
            if (_r.isRemote && _r.remoteListLockedAt != null) ...[
              const SizedBox(height: 8),
              Text(
                'Danh sách cua kiểm từ xa đã khoá lúc ${formatTime(_r.remoteListLockedAt!)} ${formatDate(_r.remoteListLockedAt!)}.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ],
            if (_r.isRemote && _r.status == 'OnSiteRequired') ...[
              const SizedBox(height: 8),
              Text(
                'Phiếu đã chuyển sang yêu cầu QC kiểm thực địa tại trại.',
                style: TextStyle(color: palette.danger, fontSize: 12.5, fontWeight: FontWeight.w600),
              ),
            ],
            if (_r.isRemote && (_r.status == 'Inspecting' || _r.status == 'RetakeRequired')) ...[
              const SizedBox(height: 12),
              Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: _busy ? null : _recordRemoteCrab,
                      icon: const Icon(Icons.add_a_photo_outlined, size: 18),
                      label: const Text('Ghi nhận cua'),
                    ),
                  ),
                  const SizedBox(width: 8),
                  Expanded(
                    child: FilledButton(
                      style: FilledButton.styleFrom(backgroundColor: palette.accent),
                      onPressed: _busy || _r.checkedCount == 0 ? null : _submitRemote,
                      child: const Text('Gửi QC duyệt'),
                    ),
                  ),
                ],
              ),
            ],
            if (_r.status == 'Inspecting' && _r.checkedCount == 0) ...[
              const SizedBox(height: 8),
              OutlinedButton(
                style: OutlinedButton.styleFrom(foregroundColor: palette.danger),
                onPressed: _busy ? null : _cancelReceipt,
                child: const Text('Huỷ phiếu nhận'),
              ),
            ],
            if (!_r.isRemote && _r.status == 'Inspecting' && _r.qcUserId == null) ...[
              const SizedBox(height: 8),
              Text('Phiếu chưa được phân Nhân viên kiểm phẩm. Liên hệ Admin.', style: TextStyle(color: palette.danger)),
            ],
            const SizedBox(height: 6),
            TextButton(
              onPressed: () => Navigator.of(context).pop(_changed),
              child: const Text('Đóng'),
            ),
          ],
        ),
      ),
    );
  }
}

class _ControllerScope extends StatefulWidget {
  const _ControllerScope({required this.controllers, required this.child});
  final List<TextEditingController> controllers;
  final Widget child;

  @override
  State<_ControllerScope> createState() => _ControllerScopeState();
}

class _ControllerScopeState extends State<_ControllerScope> {
  @override
  void dispose() {
    for (final c in widget.controllers) {
      c.dispose();
    }
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => widget.child;
}
