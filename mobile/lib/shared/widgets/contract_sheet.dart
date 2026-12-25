import 'dart:async';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/api/json.dart';
import '../../core/auth/session.dart';
import '../../core/format/dates.dart';
import '../../core/format/lots.dart';
import '../../core/format/money.dart';
import 'app_parts.dart';
import 'app_ui.dart';

class ContractSignature {
  const ContractSignature({required this.role, required this.signedAt});
  final String role;
  final DateTime signedAt;

  factory ContractSignature.fromJson(Json j) => ContractSignature(
    role: str(j, 'role'),
    signedAt: dateOf(j, 'signedAt'),
  );
}

class ContractDetail {
  const ContractDetail({
    required this.contractId,
    required this.contractNo,
    required this.batchCode,
    required this.batchTitle,
    required this.amount,
    required this.status,
    required this.operatorName,
    required this.investorName,
    required this.canSign,
    required this.currentHash,
    required this.templateVersion,
    required this.signingMethod,
    required this.legalNotice,
    required this.signatures,
    this.nextSigner,
    this.awaitingPayment = false,
    this.operatorSignDueAt,
    this.canWithdraw = false,
  });

  final int contractId;
  final String contractNo;
  final String batchCode;
  final String batchTitle;
  final int amount;
  final String status; // Draft | OperatorSigned | InvestorSigned | FullySigned | Void
  final String operatorName;
  final String investorName;
  final String? nextSigner;

  /// Lô ký trước trả sau: nhà đầu tư đã ký, người nuôi chờ tiền về rồi mới ký được.
  final bool awaitingPayment;

  /// Hạn người nuôi ký, chỉ có khi tiền đã về và khoản góp còn giữ chỗ ở Lô ký trước trả sau.
  final DateTime? operatorSignDueAt;

  /// Quá hạn mà hợp đồng chưa đủ chữ ký: nhà đầu tư đang xem rút lại được.
  final bool canWithdraw;
  final bool canSign;
  final String currentHash;
  final String templateVersion;
  final String signingMethod;
  final String legalNotice;
  final List<ContractSignature> signatures;

  /// Lô ký trước trả sau và nhà đầu tư chưa ký. Ở Lô cũ, bản chưa ai ký không ghi người ký tiếp theo.
  bool get signsBeforePaying => status == 'Draft' && nextSigner == 'Investor';

  factory ContractDetail.fromJson(Json j) => ContractDetail(
    contractId: intOf(j, 'contractId'),
    contractNo: str(j, 'contractNo'),
    batchCode: str(j, 'batchCode'),
    batchTitle: str(j, 'batchTitle'),
    amount: intOf(j, 'amount'),
    status: str(j, 'status'),
    operatorName: str(j, 'operatorName'),
    investorName: str(j, 'investorName'),
    nextSigner: strOrNull(j, 'nextSigner'),
    awaitingPayment: boolOf(j, 'awaitingPayment'),
    operatorSignDueAt: dateOrNull(j, 'operatorSignDueAt'),
    canWithdraw: boolOf(j, 'canWithdraw'),
    canSign: boolOf(j, 'canSign'),
    currentHash: str(j, 'currentHash'),
    templateVersion: str(j, 'templateVersion'),
    signingMethod: str(j, 'signingMethod'),
    legalNotice: str(j, 'legalNotice'),
    signatures: [
      for (final s in asJsonList(j['signatures']))
        ContractSignature.fromJson(s),
    ],
  );
}

/// Mở bottom sheet xem chi tiết hợp đồng, kiểm tra tiến trình ký 2 bên, tải PDF và ký số trực tiếp.
/// [onWithdraw] nhận mã Lô và mở trang góp vốn, nơi rút lại được khoản quá hạn ký; trang góp vốn tự có nút rút nên để null.
Future<bool?> showContractSheet(
  BuildContext context, {
  required int contractId,
  String? waitingForRole,
  ValueChanged<String>? onWithdraw,
}) {
  return showModalBottomSheet<bool>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (ctx) => FractionallySizedBox(
      heightFactor: 0.88,
      child: _ContractSheetBody(
        contractId: contractId,
        waitingForRole: waitingForRole,
        onWithdraw: onWithdraw,
      ),
    ),
  );
}

class _ContractSheetBody extends ConsumerStatefulWidget {
  const _ContractSheetBody({
    required this.contractId,
    this.waitingForRole,
    this.onWithdraw,
  });

  final int contractId;
  final String? waitingForRole;
  final ValueChanged<String>? onWithdraw;

  @override
  ConsumerState<_ContractSheetBody> createState() => _ContractSheetBodyState();
}

class _ContractSheetBodyState extends ConsumerState<_ContractSheetBody> {
  ContractDetail? _contract;
  bool _loading = true;
  bool _signing = false;
  bool _downloading = false;
  bool _changed = false;
  String? _error;
  String? _savedPdfNote;
  Timer? _pollTimer;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _pollTimer?.cancel();
    super.dispose();
  }

  void _schedulePoll(ContractDetail detail) {
    _pollTimer?.cancel();
    final waitRole = widget.waitingForRole ?? detail.nextSigner;
    if (waitRole != null &&
        !detail.canSign &&
        detail.nextSigner == waitRole &&
        detail.status != 'Void' &&
        detail.status != 'FullySigned') {
      _pollTimer = Timer.periodic(
        const Duration(seconds: 5),
        (_) => _load(silent: true),
      );
    }
  }

  Future<void> _load({bool silent = false}) async {
    if (!silent) {
      setState(() {
        _loading = true;
        _error = null;
      });
    }
    try {
      final res = await ref
          .read(dioProvider)
          .getJson('/api/contracts/${widget.contractId}');
      if (!mounted) return;
      final detail = ContractDetail.fromJson(res);
      setState(() {
        _contract = detail;
        _loading = false;
      });
      _schedulePoll(detail);
    } catch (e) {
      if (mounted && !silent) {
        setState(() {
          _error = apiErrorMessage(e);
          _loading = false;
        });
      }
    }
  }

  Future<void> _sign() async {
    final detail = _contract;
    if (detail == null || _signing) return;
    final consequence = detail.signsBeforePaying
        ? 'Ký xong thì bạn chuyển khoản, người nuôi ký sau khi tiền về. Đã ký thì không sửa được nội dung.'
        : 'Sau khi ký không sửa được nội dung hợp đồng.';
    final ok = await showConfirmSheet(
      context,
      title: 'Ký số hợp đồng ${detail.contractNo}',
      message:
          '${lotLabel(detail.batchTitle)} · Vốn góp ${formatVnd(detail.amount)}. $consequence',
      confirmLabel: 'Xác nhận ký số',
    );
    if (ok == null || !mounted) return;

    setState(() {
      _signing = true;
      _error = null;
    });
    try {
      final res = await ref
          .read(dioProvider)
          .postJson('/api/contracts/${detail.contractId}/sign');
      if (!mounted) return;
      final updated = ContractDetail.fromJson(res);
      setState(() {
        _contract = updated;
        _changed = true;
      });
      _schedulePoll(updated);
      // Lô ký trước trả sau: ký xong mà không chờ chuyển khoản, cũng không phải đã trả tiền (ký lại sau khi Admin trả
      // bản ký tay), là chỗ đã hết hạn trong lúc ký.
      final holdEnded =
          detail.signsBeforePaying &&
          updated.status == 'InvestorSigned' &&
          !updated.awaitingPayment &&
          updated.operatorSignDueAt == null;
      final toastMsg = switch (updated.status) {
        _ when updated.awaitingPayment =>
          'Đã ký hợp đồng. Bước tiếp theo là chuyển khoản.',
        _ when holdEnded =>
          'Đã hết thời gian giữ chỗ trong lúc ký. Giữ chỗ lại nếu bạn vẫn muốn góp.',
        'InvestorSigned' => 'Đã ký hợp đồng. Đã báo người nuôi ký.',
        'OperatorSigned' => 'Đã ký hợp đồng. Đã báo nhà đầu tư ký.',
        'FullySigned' => 'Hợp đồng ${updated.contractNo} đã đủ hai chữ ký.',
        _ => 'Đã ký hợp đồng ${updated.contractNo}.',
      };
      showAppToast(context, toastMsg);
      // Việc tiếp theo là chuyển khoản hoặc giữ chỗ lại nên đóng tờ này, trừ khi người dùng đã tự đóng.
      if ((updated.awaitingPayment || holdEnded) &&
          (ModalRoute.of(context)?.isCurrent ?? false)) {
        Navigator.of(context).pop(true);
      }
    } catch (e) {
      if (mounted) {
        setState(() => _error = apiErrorMessage(e));
        // Chỗ có thể vừa hết hạn: lấy lại trạng thái để không mời ký nữa, và báo cho màn đã mở tờ này tải lại.
        if (detail.signsBeforePaying) {
          _changed = true;
          await _load(silent: true);
        }
      }
    } finally {
      if (mounted) setState(() => _signing = false);
    }
  }

  Future<void> _downloadPdf() async {
    final detail = _contract;
    if (detail == null || _downloading) return;
    setState(() {
      _downloading = true;
      _savedPdfNote = null;
    });
    try {
      final res = await ref.read(dioProvider).get<List<int>>(
        '/api/contracts/${detail.contractId}/file',
        options: Options(responseType: ResponseType.bytes),
      );
      final bytes = res.data ?? const <int>[];
      if (!mounted) return;
      if (bytes.isEmpty) {
        showAppToast(context, 'Tệp PDF hợp đồng trống.', error: true);
        return;
      }
      if (!kIsWeb) {
        final file = File(
          '${Directory.systemTemp.path}${Platform.pathSeparator}${detail.contractNo}.pdf',
        );
        await file.writeAsBytes(bytes, flush: true);
        if (mounted) {
          setState(
            () => _savedPdfNote =
                'Đã tải PDF (${(bytes.length / 1024).toStringAsFixed(1)} KB) tại ${file.path}',
          );
          showAppToast(context, 'Đã tải bản PDF hợp đồng (${(bytes.length / 1024).toStringAsFixed(1)} KB).');
        }
      } else {
        showAppToast(context, 'Đã kiểm tra bản PDF (${bytes.length} bytes).');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _downloading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final detail = _contract;
    final isOperator = ref.watch(sessionProvider).user?.isOperator ?? false;
    // Nhà đầu tư chưa ký mà không ký được nữa: đã hết giữ chỗ.
    final lapsed =
        detail != null &&
        !isOperator &&
        detail.signsBeforePaying &&
        !detail.canSign;
    // Việc tiếp theo ở Lô ký trước trả sau, nói với đúng người đang xem. Lô cũ không có dòng này.
    final String? note = detail == null
        ? null
        : detail.awaitingPayment
        ? isOperator
              ? 'Nhà đầu tư chưa chuyển tiền. Bạn ký được khi tiền đã về.'
              : 'Bạn đã ký hợp đồng này. Bước tiếp theo là chuyển khoản.'
        : lapsed
        ? 'Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.'
        : detail.canWithdraw
        ? 'Hợp đồng chưa đủ chữ ký sau 24 giờ. Bạn rút lại được và được hoàn đủ 100%.'
        : isOperator && detail.signsBeforePaying
        ? 'Nhà đầu tư chưa ký. Bạn ký sau khi họ ký và chuyển tiền.'
        : null;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(20, 14, 12, 8),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  detail == null
                      ? 'Chi tiết hợp đồng'
                      : 'Hợp đồng ${detail.contractNo}',
                  style: Theme.of(context).textTheme.titleLarge,
                ),
              ),
              IconButton(
                onPressed: () => Navigator.of(context).pop(_changed),
                icon: const Icon(Icons.close_rounded),
              ),
            ],
          ),
        ),
        const Divider(height: 1),
        Expanded(
          child: _loading
              ? const LoadingSkeleton(rows: 3)
              : detail == null
              ? ErrorView(
                  message: _error ?? 'Không tải được hợp đồng.',
                  onRetry: _load,
                )
              : ListView(
                  padding: const EdgeInsets.fromLTRB(20, 14, 20, 24),
                  children: [
                    if (detail.legalNotice.isNotEmpty) ...[
                      Container(
                        padding: const EdgeInsets.all(12),
                        decoration: BoxDecoration(
                          color: palette.warning.withValues(alpha: 0.08),
                          borderRadius: BorderRadius.circular(14),
                          border: Border.all(
                            color: palette.warning.withValues(alpha: 0.3),
                          ),
                        ),
                        child: Text(
                          detail.legalNotice,
                          style: TextStyle(
                            fontSize: 13,
                            color: palette.warning,
                          ),
                        ),
                      ),
                      const SizedBox(height: 12),
                    ],
                    AppCard(
                      child: Column(
                        children: [
                          Row(
                            mainAxisAlignment: MainAxisAlignment.spaceBetween,
                            children: [
                              Text(
                                'Lô ${detail.batchCode}',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                              StatusPill(
                                kind: 'contract',
                                value: detail.status,
                              ),
                            ],
                          ),
                          const SizedBox(height: 10),
                          KeyValueList(
                            rows: [
                              ('Số hợp đồng', detail.contractNo),
                              ('Vốn góp', formatVnd(detail.amount)),
                              ('Người nuôi', detail.operatorName),
                              ('Nhà đầu tư', detail.investorName),
                              ('Mẫu hợp đồng', detail.templateVersion),
                              (
                                'Hình thức ký',
                                detail.signingMethod == 'OfflineUpload'
                                    ? 'Ký ngoài hệ thống'
                                    : 'Ký số',
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            'Tiến trình chữ ký (Hai bên ký số)',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          if (note != null) ...[
                            const SizedBox(height: 6),
                            Text(
                              note,
                              style: Theme.of(context).textTheme.bodyMedium,
                            ),
                          ],
                          if (detail.canWithdraw &&
                              widget.onWithdraw != null) ...[
                            const SizedBox(height: 8),
                            OutlinedButton(
                              onPressed: () {
                                Navigator.of(context).pop(_changed);
                                widget.onWithdraw!(detail.batchCode);
                              },
                              child: const Text('Xem và rút lại'),
                            ),
                          ],
                          const SizedBox(height: 10),
                          for (final party in [
                            ('Operator', 'Người nuôi', detail.operatorName),
                            ('Investor', 'Nhà đầu tư', detail.investorName),
                          ]) ...[
                            _SignatureRow(
                              roleLabel: party.$2,
                              name: party.$3,
                              signed: detail.signatures
                                  .where((s) => s.role == party.$1)
                                  .firstOrNull,
                              waiting:
                                  detail.nextSigner == party.$1 &&
                                  !detail.awaitingPayment &&
                                  !lapsed,
                              lapsed: lapsed && party.$1 == 'Investor',
                              isVoid: detail.status == 'Void',
                              isFullySigned: detail.status == 'FullySigned',
                              palette: palette,
                            ),
                            const SizedBox(height: 8),
                          ],
                        ],
                      ),
                    ),
                    const SizedBox(height: 12),
                    AppCard(
                      child: MoreSection(
                        label: 'Chi tiết toàn vẹn & tệp PDF',
                        children: [
                          Text(
                            'Mã băm SHA-256:',
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                          const SizedBox(height: 4),
                          SelectableText(
                            detail.currentHash,
                            style: const TextStyle(
                              fontSize: 12,
                              fontFamily: 'monospace',
                            ),
                          ),
                          if (_savedPdfNote != null) ...[
                            const SizedBox(height: 8),
                            Text(
                              _savedPdfNote!,
                              style: TextStyle(
                                fontSize: 12.5,
                                color: palette.success,
                              ),
                            ),
                          ],
                          const SizedBox(height: 10),
                          OutlinedButton.icon(
                            onPressed: _downloading ? null : _downloadPdf,
                            icon: _downloading
                                ? const SizedBox(
                                    width: 16,
                                    height: 16,
                                    child: CircularProgressIndicator(
                                      strokeWidth: 2,
                                    ),
                                  )
                                : const Icon(Icons.picture_as_pdf_outlined),
                            label: const Text('Tải / Kiểm tra tệp PDF'),
                          ),
                        ],
                      ),
                    ),
                    if (_error != null) ...[
                      const SizedBox(height: 10),
                      Text(
                        _error!,
                        style: TextStyle(
                          color: palette.danger,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                    ],
                  ],
                ),
        ),
        if (detail != null)
          SafeArea(
            top: false,
            child: Padding(
              padding: const EdgeInsets.fromLTRB(20, 8, 20, 14),
              child: Row(
                children: [
                  Expanded(
                    child: OutlinedButton.icon(
                      onPressed: _downloading ? null : _downloadPdf,
                      icon: const Icon(Icons.download_rounded),
                      label: const Text('Tải PDF'),
                    ),
                  ),
                  if (detail.canSign) ...[
                    const SizedBox(width: 10),
                    Expanded(
                      flex: 2,
                      child: FilledButton.icon(
                        style: FilledButton.styleFrom(
                          backgroundColor: palette.accent,
                        ),
                        onPressed: _signing ? null : _sign,
                        icon: _signing
                            ? const SizedBox(
                                width: 18,
                                height: 18,
                                child: CircularProgressIndicator(
                                  strokeWidth: 2.2,
                                  color: Colors.white,
                                ),
                              )
                            : const Icon(Icons.draw_rounded),
                        label: const Text('Ký số hợp đồng'),
                      ),
                    ),
                  ],
                ],
              ),
            ),
          ),
      ],
    );
  }
}

class _SignatureRow extends StatelessWidget {
  const _SignatureRow({
    required this.roleLabel,
    required this.name,
    required this.signed,
    required this.waiting,
    required this.lapsed,
    required this.isVoid,
    required this.isFullySigned,
    required this.palette,
  });

  final String roleLabel;
  final String name;
  final ContractSignature? signed;
  final bool waiting;
  final bool lapsed;
  final bool isVoid;
  final bool isFullySigned;
  final AppPalette palette;

  @override
  Widget build(BuildContext context) {
    final done = signed != null || isFullySigned;
    final statusText = signed != null
        ? 'Đã ký ${formatDate(signed!.signedAt)} ${formatTime(signed!.signedAt)}'
        : isVoid
        ? 'Hợp đồng đã huỷ'
        : lapsed
        ? 'Không ký tiếp được'
        : waiting
        ? 'Đang chờ ký'
        : isFullySigned
        ? 'Đã ký ngoài hệ thống'
        : 'Chưa tới lượt';
    final color = done
        ? palette.success
        : isVoid
        ? palette.danger
        : waiting
        ? palette.accentText
        : palette.inkMuted;

    return Row(
      children: [
        Icon(
          done
              ? Icons.check_circle_rounded
              : waiting
              ? Icons.pending_rounded
              : Icons.radio_button_unchecked_rounded,
          color: color,
          size: 20,
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Column(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Text(
                '$roleLabel: $name',
                style: const TextStyle(fontWeight: FontWeight.w600),
              ),
              Text(statusText, style: TextStyle(fontSize: 12.5, color: color)),
            ],
          ),
        ),
      ],
    );
  }
}
