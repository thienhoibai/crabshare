import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/api/json.dart';
import '../../core/format/dates.dart';
import '../../core/format/money.dart';
import '../../features/auth/demo_accounts.dart';
import 'app_parts.dart';
import 'app_ui.dart';

/// Mô hình yêu cầu chuyển khoản VietQR dùng chung cho Góp vốn, Đặt cọc/Đơn hàng, Bán trực tiếp.
class PaymentRequestInfo {
  const PaymentRequestInfo({
    required this.paymentRequestId,
    required this.purpose,
    required this.status,
    required this.batchCode,
    required this.referenceCode,
    required this.amount,
    required this.expiresAt,
    required this.accountNo,
    this.qrContent,
    this.providerName,
  });

  final int paymentRequestId;
  final String purpose;
  final String status; // Pending | Paid | Expired | Cancelled
  final String batchCode;
  final String referenceCode;
  final int amount;
  final String? qrContent;
  final DateTime expiresAt;
  final String accountNo;
  final String? providerName;

  bool get isPending => status == 'Pending';
  bool get isPaid => status == 'Paid';
  bool get isCancelled => status == 'Cancelled';
  bool get isSandbox =>
      qrContent != null && qrContent!.startsWith('VIETQR|SANDBOX|');

  factory PaymentRequestInfo.fromJson(Json j) => PaymentRequestInfo(
    paymentRequestId: intOf(j, 'paymentRequestId'),
    purpose: str(j, 'purpose'),
    status: str(j, 'status', 'Pending'),
    batchCode: str(j, 'batchCode'),
    referenceCode: str(j, 'referenceCode'),
    amount: intOf(j, 'amount'),
    qrContent: strOrNull(j, 'qrContent'),
    expiresAt: dateOf(j, 'expiresAt'),
    accountNo: str(j, 'accountNo'),
    providerName: strOrNull(j, 'providerName'),
  );
}

/// Khung hiển thị thanh toán VietQR: tự poll trạng thái 3 giây/lần khi `Pending`, đếm ngược thời hạn,
/// copy nhanh thông tin chuyển khoản thủ công và hỗ trợ nút giả lập chuyển khoản khi chạy bản dev/demo.
class VietQrCard extends ConsumerStatefulWidget {
  const VietQrCard({
    super.key,
    required this.initial,
    this.onPaid,
    this.onExpired,
  });

  final PaymentRequestInfo initial;
  final ValueChanged<PaymentRequestInfo>? onPaid;
  final VoidCallback? onExpired;

  @override
  ConsumerState<VietQrCard> createState() => _VietQrCardState();
}

class _VietQrCardState extends ConsumerState<VietQrCard> {
  late PaymentRequestInfo _info = widget.initial;
  Timer? _pollTimer;
  Timer? _clockTimer;
  bool _manualOpen = false;
  bool _simulating = false;
  bool _notifiedPaid = false;
  bool _notifiedExpired = false;
  String? _simError;

  @override
  void initState() {
    super.initState();
    _syncTimers();
  }

  @override
  void didUpdateWidget(covariant VietQrCard oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (oldWidget.initial.paymentRequestId != widget.initial.paymentRequestId) {
      _info = widget.initial;
      _notifiedPaid = false;
      _notifiedExpired = false;
      _syncTimers();
    }
  }

  @override
  void dispose() {
    _pollTimer?.cancel();
    _clockTimer?.cancel();
    super.dispose();
  }

  void _syncTimers() {
    _pollTimer?.cancel();
    _clockTimer?.cancel();
    if (!_info.isPending) return;

    _clockTimer = Timer.periodic(const Duration(seconds: 1), (_) {
      if (!mounted) return;
      final left = _info.expiresAt.difference(DateTime.now());
      if (left.isNegative && !_notifiedExpired) {
        _notifiedExpired = true;
        widget.onExpired?.call();
      }
      setState(() {});
    });

    if (_info.paymentRequestId > 0) {
      _pollTimer = Timer.periodic(const Duration(seconds: 3), (_) => _poll());
    }
  }

  Future<void> _poll() async {
    if (!mounted || !_info.isPending || _info.paymentRequestId <= 0) return;
    try {
      final res = await ref
          .read(dioProvider)
          .getJson('/api/payment-requests/${_info.paymentRequestId}');
      if (!mounted) return;
      final updated = PaymentRequestInfo.fromJson(res);
      setState(() => _info = updated);
      if (updated.isPaid && !_notifiedPaid) {
        _notifiedPaid = true;
        _pollTimer?.cancel();
        _clockTimer?.cancel();
        widget.onPaid?.call(updated);
      } else if (updated.status == 'Expired' && !_notifiedExpired) {
        _notifiedExpired = true;
        _pollTimer?.cancel();
        _clockTimer?.cancel();
        widget.onExpired?.call();
      }
    } catch (_) {
      /* Giữ nguyên trạng thái hiện tại, lần poll kế tiếp sẽ tự thử lại. */
    }
  }

  Future<void> _simulatePayment() async {
    if (_simulating) return;
    setState(() {
      _simulating = true;
      _simError = null;
    });
    try {
      await ref
          .read(dioProvider)
          .postJson(
            '/api/dev/payments/simulate',
            data: {'referenceCode': _info.referenceCode},
          );
      await _poll();
      if (mounted && !_info.isPaid) {
        // Nếu endpoint gốc trả về theo order/contribution không có paymentRequestId, đánh dấu đã hoàn tất để caller tải lại.
        final paid = PaymentRequestInfo(
          paymentRequestId: _info.paymentRequestId,
          purpose: _info.purpose,
          status: 'Paid',
          batchCode: _info.batchCode,
          referenceCode: _info.referenceCode,
          amount: _info.amount,
          expiresAt: _info.expiresAt,
          accountNo: _info.accountNo,
          qrContent: _info.qrContent,
          providerName: _info.providerName,
        );
        setState(() => _info = paid);
        if (!_notifiedPaid) {
          _notifiedPaid = true;
          widget.onPaid?.call(paid);
        }
      }
    } on DioException catch (e) {
      if (mounted) setState(() => _simError = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _simulating = false);
    }
  }

  Future<void> _copy(String value, String label) async {
    await Clipboard.setData(ClipboardData(text: value));
    if (mounted) showAppToast(context, 'Đã sao chép $label.');
  }

  String _countdownText() {
    final diff = _info.expiresAt.difference(DateTime.now());
    if (diff.isNegative) return '00:00';
    final mins = diff.inMinutes.toString().padLeft(2, '0');
    final secs = (diff.inSeconds % 60).toString().padLeft(2, '0');
    return '$mins:$secs';
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final diff = _info.expiresAt.difference(DateTime.now());
    final expired = _info.status == 'Expired' || (_info.isPending && diff.isNegative);

    if (_info.isPaid) {
      return AppCard(
        color: palette.success.withValues(alpha: 0.08),
        borderColor: palette.success.withValues(alpha: 0.35),
        child: Column(
          children: [
            IconTile(
              icon: Icons.check_circle_rounded,
              background: palette.success.withValues(alpha: 0.16),
              foreground: palette.success,
              size: 56,
            ),
            const SizedBox(height: 12),
            Text(
              'Đã nhận ${formatVnd(_info.amount)}',
              style: Theme.of(context).textTheme.titleLarge?.copyWith(
                color: palette.success,
              ),
            ),
            const SizedBox(height: 4),
            Text(
              'Mã đối chiếu ${_info.referenceCode}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        ),
      );
    }

    if (_info.isCancelled || expired || _info.qrContent == null) {
      return AppCard(
        child: Column(
          children: [
            IconTile(
              icon: _info.isCancelled
                  ? Icons.block_rounded
                  : Icons.schedule_rounded,
              background: palette.surfaceMuted,
              foreground: palette.inkMuted,
              size: 52,
            ),
            const SizedBox(height: 10),
            Text(
              _info.isCancelled
                  ? 'Mã chuyển khoản đã huỷ'
                  : 'Mã QR đã hết hạn lúc ${formatDate(_info.expiresAt)} ${formatTime(_info.expiresAt)}',
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.titleMedium,
            ),
            const SizedBox(height: 4),
            Text(
              'Không chuyển tiền theo mã cũ ${_info.referenceCode}.',
              textAlign: TextAlign.center,
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        ),
      );
    }

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              IconTile(
                icon: Icons.qr_code_2_rounded,
                background: palette.accentSoft,
                foreground: palette.accentText,
                size: 42,
              ),
              const SizedBox(width: 12),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Chuyển khoản VietQR',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    Text(
                      _info.isSandbox
                          ? 'Môi trường thử nghiệm · Không chuyển tiền thật'
                          : 'Quét mã hoặc chuyển khoản đúng nội dung',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ],
                ),
              ),
              Container(
                padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
                decoration: BoxDecoration(
                  color: palette.accentSoft,
                  borderRadius: BorderRadius.circular(99),
                ),
                child: Text(
                  _countdownText(),
                  style: TextStyle(
                    fontWeight: FontWeight.w700,
                    fontSize: 13,
                    color: palette.accentText,
                    fontFeatures: const [FontFeature.tabularFigures()],
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 16),
          Container(
            padding: const EdgeInsets.all(14),
            decoration: BoxDecoration(
              color: palette.surfaceMuted,
              borderRadius: BorderRadius.circular(AppRadius.chip),
            ),
            child: Column(
              children: [
                if (!_info.isSandbox && _info.accountNo.isNotEmpty)
                  ClipRRect(
                    borderRadius: BorderRadius.circular(12),
                    child: Image.network(
                      'https://api.qrserver.com/v1/create-qr-code/?size=220x220&data=${Uri.encodeComponent(_info.qrContent!)}',
                      width: 184,
                      height: 184,
                      fit: BoxFit.contain,
                      errorBuilder: (_, _, _) => _QrFallbackBadge(
                        referenceCode: _info.referenceCode,
                        isSandbox: false,
                        palette: palette,
                      ),
                    ),
                  )
                else
                  _QrFallbackBadge(
                    referenceCode: _info.referenceCode,
                    isSandbox: _info.isSandbox,
                    palette: palette,
                  ),
                const SizedBox(height: 12),
                Text(
                  formatVnd(_info.amount),
                  style: AppFonts.figure(24, color: palette.ink),
                ),
                const SizedBox(height: 2),
                Text(
                  'Nội dung: ${_info.referenceCode}',
                  style: TextStyle(
                    fontWeight: FontWeight.w700,
                    color: palette.accentText,
                  ),
                ),
              ],
            ),
          ),
          const SizedBox(height: 12),
          OutlinedButton.icon(
            onPressed: () => setState(() => _manualOpen = !_manualOpen),
            icon: Icon(
              _manualOpen
                  ? Icons.keyboard_arrow_up_rounded
                  : Icons.keyboard_arrow_down_rounded,
            ),
            label: Text(
              _manualOpen
                  ? 'Ẩn thông tin chuyển khoản tay'
                  : 'Chuyển khoản thủ công',
            ),
          ),
          if (_manualOpen) ...[
            const SizedBox(height: 10),
            Container(
              padding: const EdgeInsets.all(12),
              decoration: BoxDecoration(
                color: palette.warning.withValues(alpha: 0.08),
                borderRadius: BorderRadius.circular(12),
                border: Border.all(
                  color: palette.warning.withValues(alpha: 0.28),
                ),
              ),
              child: Text(
                'Ghi ĐÚNG nội dung ${_info.referenceCode} và đúng số tiền để hệ thống tự khớp lệnh.',
                style: TextStyle(fontSize: 12.5, color: palette.warning),
              ),
            ),
            const SizedBox(height: 8),
            if (_info.providerName != null && _info.providerName!.isNotEmpty)
              _CopyRow(
                label: 'Đơn vị thụ hưởng',
                value: _info.providerName!,
              ),
            if (_info.accountNo.isNotEmpty)
              _CopyRow(
                label: 'Số tài khoản',
                value: _info.accountNo,
                onCopy: () => _copy(_info.accountNo, 'số tài khoản'),
              ),
            _CopyRow(
              label: 'Số tiền',
              value: formatVnd(_info.amount),
              onCopy: () => _copy('${_info.amount}', 'số tiền'),
            ),
            _CopyRow(
              label: 'Nội dung CK',
              value: _info.referenceCode,
              onCopy: () => _copy(_info.referenceCode, 'nội dung chuyển khoản'),
            ),
          ],
          if (showDemoAccounts) ...[
            const SizedBox(height: 12),
            FilledButton.icon(
              style: FilledButton.styleFrom(backgroundColor: palette.accent),
              onPressed: _simulating ? null : _simulatePayment,
              icon: _simulating
                  ? const SizedBox(
                      width: 18,
                      height: 18,
                      child: CircularProgressIndicator(
                        strokeWidth: 2.2,
                        color: Colors.white,
                      ),
                    )
                  : const Icon(Icons.bolt_rounded),
              label: const Text('Giả lập đã chuyển khoản (Demo)'),
            ),
          ],
          if (_simError != null) ...[
            const SizedBox(height: 8),
            Text(
              _simError!,
              style: TextStyle(color: palette.danger, fontSize: 13),
            ),
          ],
        ],
      ),
    );
  }
}

class _QrFallbackBadge extends StatelessWidget {
  const _QrFallbackBadge({
    required this.referenceCode,
    required this.isSandbox,
    required this.palette,
  });

  final String referenceCode;
  final bool isSandbox;
  final AppPalette palette;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: 170,
      height: 170,
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: palette.surface,
        borderRadius: BorderRadius.circular(14),
        border: Border.all(color: palette.border),
      ),
      child: Column(
        mainAxisAlignment: MainAxisAlignment.center,
        children: [
          Icon(Icons.qr_code_2_rounded, size: 76, color: palette.ink),
          const SizedBox(height: 6),
          Text(
            referenceCode,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: TextStyle(
              fontWeight: FontWeight.w700,
              fontSize: 13,
              color: palette.ink,
            ),
          ),
          if (isSandbox) ...[
            const SizedBox(height: 4),
            Container(
              padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 2),
              decoration: BoxDecoration(
                color: palette.accentSoft,
                borderRadius: BorderRadius.circular(99),
              ),
              child: Text(
                'THỬ NGHIỆM',
                style: TextStyle(
                  fontSize: 10,
                  fontWeight: FontWeight.w700,
                  color: palette.accentText,
                ),
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _CopyRow extends StatelessWidget {
  const _CopyRow({
    required this.label,
    required this.value,
    this.onCopy,
  });

  final String label;
  final String value;
  final VoidCallback? onCopy;

  @override
  Widget build(BuildContext context) {
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 4),
      child: Row(
        children: [
          Expanded(
            flex: 4,
            child: Text(label, style: Theme.of(context).textTheme.bodySmall),
          ),
          Expanded(
            flex: 6,
            child: Text(
              value,
              textAlign: TextAlign.end,
              style: const TextStyle(fontWeight: FontWeight.w700),
            ),
          ),
          if (onCopy != null)
            IconButton(
              onPressed: onCopy,
              icon: const Icon(Icons.copy_rounded, size: 18),
              tooltip: 'Sao chép $label',
            ),
        ],
      ),
    );
  }
}

/// Mở hộp thanh toán VietQR từ bất kỳ màn hình nào (trả `true` nếu thanh toán thành công).
Future<bool?> showVietQrSheet(
  BuildContext context, {
  required PaymentRequestInfo initial,
  String title = 'Thanh toán chuyển khoản',
}) {
  return showModalBottomSheet<bool>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (ctx) => Padding(
      padding: EdgeInsets.fromLTRB(
        16,
        16,
        16,
        20 + MediaQuery.viewInsetsOf(ctx).bottom,
      ),
      child: SingleChildScrollView(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Row(
              children: [
                Expanded(
                  child: Text(
                    title,
                    style: Theme.of(ctx).textTheme.titleLarge,
                  ),
                ),
                IconButton(
                  onPressed: () => Navigator.of(ctx).pop(false),
                  icon: const Icon(Icons.close_rounded),
                ),
              ],
            ),
            const SizedBox(height: 10),
            VietQrCard(
              initial: initial,
              onPaid: (_) {
                Future.delayed(const Duration(milliseconds: 900), () {
                  if (ctx.mounted) Navigator.of(ctx).pop(true);
                });
              },
            ),
            const SizedBox(height: 10),
            TextButton(
              onPressed: () => Navigator.of(ctx).pop(false),
              child: const Text('Đóng'),
            ),
          ],
        ),
      ),
    ),
  );
}
