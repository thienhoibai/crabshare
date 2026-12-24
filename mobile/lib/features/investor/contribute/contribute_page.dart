import 'dart:async';

import 'package:flutter/services.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/contract_sheet.dart';
import '../../../shared/widgets/lifecycle_stepper.dart';
import '../../../shared/widgets/vietqr_sheet.dart';
import '../../operator/batches/batch_form_page.dart' show contractPlainText;
import '../../operator/data/operator_extended_models.dart' show ContractPreviewContent;
import '../data/contract_repository.dart';
import '../data/portfolio_repository.dart';

/// Lỗi của số tiền góp, hoặc null nếu hợp lệ. Góp xong thì Lô phải vừa đủ vốn hoặc còn ít nhất bằng mức góp tối thiểu,
/// để không còn phần lẻ không ai góp được (máy chủ kiểm lại cùng quy tắc).
String? contributionAmountProblem(int amount, {required int min, required int room}) {
  if (amount < min) return 'Góp tối thiểu ${formatVnd(min)}.';
  if (amount > room) return 'Lô chỉ còn nhận tối đa ${formatVnd(room)}.';
  final left = room - amount;
  if (left > 0 && left < min) {
    return room - min >= min
        ? 'Góp tối đa ${formatVnd(room - min)}, hoặc góp đủ ${formatVnd(room)}.'
        : 'Hãy góp đủ ${formatVnd(room)}.';
  }
  return null;
}

class _FundingBatchData {
  const _FundingBatchData({
    required this.batchCode,
    required this.title,
    required this.targetCapital,
    required this.minContribution,
    required this.maxCapital,
    required this.confirmedCapital,
    required this.reservedCapital,
    required this.remainingCapacity,
    required this.reservationMinutes,
    required this.isOpen,
    required this.kycVerified,
    required this.riskAcknowledged,
    this.legalDossierVerified,
    this.blockedByOperatorRole = false,
    this.reservationId,
    this.reservationAmount,
    this.reservationExpiresAt,
    this.reserveBlockedUntil,
  });

  final String batchCode;
  final String title;
  final int targetCapital;
  final int minContribution;
  final int maxCapital;
  final int confirmedCapital;
  final int reservedCapital;
  final int remainingCapacity;
  final int reservationMinutes;
  final bool isOpen;
  final bool kycVerified;
  final bool? legalDossierVerified;
  final bool blockedByOperatorRole;
  final bool riskAcknowledged;
  final int? reservationId;
  final int? reservationAmount;
  final DateTime? reservationExpiresAt;

  /// Đã giữ chỗ nhiều lần mà không chuyển khoản: tới lúc này mới giữ chỗ lại được.
  final DateTime? reserveBlockedUntil;

  bool get verified => legalDossierVerified ?? kycVerified;
  bool get isOrganization => legalDossierVerified != null;

  factory _FundingBatchData.fromJson(Json j) {
    final me = asJsonOrNull(j['me']) ?? const <String, dynamic>{};
    final res = asJsonOrNull(j['myActiveReservation']);
    return _FundingBatchData(
      batchCode: str(j, 'batchCode'),
      title: str(j, 'title'),
      targetCapital: intOf(j, 'targetCapital'),
      minContribution: intOf(j, 'minContribution'),
      maxCapital: intOf(j, 'maxCapital', intOf(j, 'targetCapital')),
      confirmedCapital: intOf(j, 'confirmedCapital'),
      reservedCapital: intOf(j, 'reservedCapital'),
      remainingCapacity: intOf(j, 'remainingCapacity'),
      reservationMinutes: intOf(j, 'reservationMinutes', 15),
      isOpen: boolOf(j, 'isOpen', true),
      kycVerified: boolOf(me, 'kycVerified'),
      legalDossierVerified: me['legalDossierVerified'] as bool?,
      blockedByOperatorRole: boolOf(me, 'blockedByOperatorRole'),
      riskAcknowledged: boolOf(me, 'riskAcknowledged'),
      reservationId: res == null ? null : intOf(res, 'contributionId'),
      reservationAmount: res == null ? null : intOf(res, 'amount'),
      reservationExpiresAt:
          res == null ? null : dateOrNull(res, 'expiresAt'),
      reserveBlockedUntil: dateOrNull(j, 'reserveBlockedUntil'),
    );
  }
}

class _RiskDisclosure {
  const _RiskDisclosure({
    required this.riskDisclosureId,
    required this.versionCode,
    required this.content,
    this.acknowledgedAt,
  });

  final int riskDisclosureId;
  final String versionCode;
  final String content;
  final DateTime? acknowledgedAt;

  factory _RiskDisclosure.fromJson(Json j) => _RiskDisclosure(
    riskDisclosureId: intOf(j, 'riskDisclosureId'),
    versionCode: str(j, 'versionCode'),
    content: str(j, 'content'),
    acknowledgedAt: dateOrNull(j, 'acknowledgedAt'),
  );
}

/// Luồng góp vốn 5 bước ngay trong App (`/i/contribute/:code`):
/// eKYC → Công bố rủi ro → Số tiền & Giữ chỗ → VietQR → Lập & Ký Hợp đồng.
class ContributePage extends ConsumerStatefulWidget {
  const ContributePage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<ContributePage> createState() => _ContributePageState();
}

class _ContributePageState extends ConsumerState<ContributePage> {
  static const _stepNames = [
    'Xác minh danh tính',
    'Công bố rủi ro',
    'Số tiền góp',
    'Chuyển khoản VietQR',
    'Hợp đồng',
  ];

  bool _loading = true;
  String? _loadError;
  _FundingBatchData? _funding;
  _RiskDisclosure? _risk;
  PaymentRequestInfo? _payment;
  ContractSummary? _batchContract;
  int? _createdContractId;
  bool _hasConfirmed = false;

  // Step state
  int? _pickedStep;
  final _riskScroll = ScrollController();
  bool _riskAtEnd = false;
  bool _riskAgree = false;

  final _amountCtrl = TextEditingController();
  final _pctCtrl = TextEditingController();
  int? _amount;
  double? _pct;
  bool _byPct = false;
  bool _busy = false;
  bool _openingTemplate = false;
  String? _actionError;
  Timer? _statusPoll;

  @override
  void initState() {
    super.initState();
    _riskScroll.addListener(_onRiskScroll);
    _load();
  }

  @override
  void dispose() {
    _statusPoll?.cancel();
    _riskScroll.dispose();
    _amountCtrl.dispose();
    _pctCtrl.dispose();
    super.dispose();
  }

  void _syncStatusPoll(_FundingBatchData f, ContractSummary? contract) {
    _statusPoll?.cancel();
    final waitingContract = contract != null &&
        (contract.status == 'InvestorSigned' || contract.status == 'OperatorSigned');
    if (f.reservationId != null && (_payment?.isPaid != true || waitingContract)) {
      _statusPoll = Timer.periodic(const Duration(seconds: 5), (_) {
        if (mounted && !_busy) _load(silent: true);
      });
    }
  }

  void _onRiskScroll() {
    if (_riskAtEnd || !_riskScroll.hasClients) return;
    final p = _riskScroll.position;
    if (p.maxScrollExtent <= 16 || p.pixels >= p.maxScrollExtent - 24) {
      setState(() => _riskAtEnd = true);
    }
  }

  Future<void> _load({bool silent = false}) async {
    if (!silent) {
      setState(() {
        _loading = true;
        _loadError = null;
      });
    }
    try {
      final dio = ref.read(dioProvider);
      final fundingJson = await dio.getJson(
        '/api/funding/batches/${Uri.encodeComponent(widget.batchCode)}',
      );
      final funding = _FundingBatchData.fromJson(fundingJson);
      _RiskDisclosure? risk;
      if (funding.verified && !funding.riskAcknowledged) {
        risk = _RiskDisclosure.fromJson(
          await dio.getJson('/api/risk-disclosures/active'),
        );
      }

      if (silent) ref.invalidate(myContributionsProvider);
      if (silent) ref.invalidate(myContractsProvider);
      final contributions = await ref.read(myContributionsProvider.future);
      final hasConfirmed = contributions.any(
        (c) => c.batchCode == funding.batchCode && c.status == 'Confirmed',
      );
      final contracts = await ref.read(myContractsProvider.future);
      final batchContract = contracts
          .where((c) => c.batchCode == funding.batchCode && c.status != 'Void')
          .firstOrNull;

      PaymentRequestInfo? payment;
      if (funding.reservationId != null && funding.reservationId! > 0) {
        try {
          final pJson = await dio.postJson(
            '/api/contributions/${funding.reservationId}/payment-requests',
          );
          payment = PaymentRequestInfo.fromJson(pJson);
        } catch (_) {
          /* Không chặn màn hình nếu chưa tạo được QR ngay. */
        }
      }

      if (!mounted) return;
      setState(() {
        _funding = funding;
        _risk = risk;
        _payment = payment;
        _hasConfirmed = hasConfirmed;
        _batchContract = batchContract;
        _loading = false;
      });
      _syncStatusPoll(funding, batchContract);
      WidgetsBinding.instance.addPostFrameCallback((_) => _onRiskScroll());
    } catch (e) {
      if (mounted && !silent) {
        setState(() {
          _loadError = apiErrorMessage(e);
          _loading = false;
        });
      }
    }
  }

  int _effectiveStep(_FundingBatchData f) {
    if (_pickedStep != null) return _pickedStep!;
    if (!f.verified) return 0;
    if (!f.riskAcknowledged) return 1;
    if (f.reservationId != null) {
      if (_payment?.isPaid == true) return 4;
      return 3;
    }
    return 2;
  }

  Future<void> _acknowledgeRisk(_RiskDisclosure risk) async {
    setState(() {
      _busy = true;
      _actionError = null;
    });
    try {
      await ref
          .read(dioProvider)
          .postJson(
            '/api/risk-acknowledgements',
            data: {
              'riskDisclosureId': risk.riskDisclosureId,
              'scrolledToEnd': true,
            },
          );
      if (mounted) {
        showAppToast(context, 'Đã xác nhận công bố rủi ro.');
        _pickedStep = null;
        await _load();
      }
    } catch (e) {
      if (mounted) setState(() => _actionError = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reserve(_FundingBatchData f) async {
    if (_amount == null || _amount! <= 0) return;
    final ok = await showConfirmSheet(
      context,
      title: 'Giữ chỗ ${formatVnd(_amount!)}',
      message:
          'Lô ${f.batchCode} · Giữ chỗ trong ${f.reservationMinutes} phút để chuyển khoản và ký hợp đồng.',
      confirmLabel: 'Xác nhận giữ chỗ',
    );
    if (ok == null || !mounted) return;

    setState(() {
      _busy = true;
      _actionError = null;
    });
    try {
      await ref
          .read(dioProvider)
          .postJson(
            '/api/batches/${Uri.encodeComponent(f.batchCode)}/contributions',
            data: _byPct && _pct != null ? {'pct': _pct} : {'amount': _amount},
          );
      ref.invalidate(myContributionsProvider);
      if (mounted) {
        showAppToast(context, 'Đã giữ chỗ ${formatVnd(_amount!)}.');
        _pickedStep = null;
        await _load();
      }
    } catch (e) {
      if (mounted) setState(() => _actionError = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  /// Hợp đồng mẫu của Lô, đọc được trước khi giữ chỗ; phần của nhà đầu tư và số tiền góp còn để trống.
  Future<void> _openContractTemplate(_FundingBatchData f) async {
    setState(() {
      _openingTemplate = true;
      _actionError = null;
    });
    try {
      final preview = ContractPreviewContent.fromJson(
        await ref
            .read(dioProvider)
            .getJson('/api/batches/${Uri.encodeComponent(f.batchCode)}/contract-preview/content'),
      );
      if (!mounted) return;
      await showModalBottomSheet<void>(
        context: context,
        isScrollControlled: true,
        useSafeArea: true,
        showDragHandle: true,
        builder: (ctx) => FractionallySizedBox(
          heightFactor: 0.88,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 0, 16, 16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Hợp đồng mẫu', style: Theme.of(ctx).textTheme.titleMedium),
                Text(
                  'Tên bạn và số tiền góp được điền sau khi giữ chỗ.',
                  style: Theme.of(ctx).textTheme.bodySmall,
                ),
                const SizedBox(height: 12),
                Expanded(
                  child: SingleChildScrollView(
                    child: SelectableText(
                      contractPlainText(preview.templateMarkdown, preview.values),
                      style: const TextStyle(fontSize: 13, height: 1.45),
                    ),
                  ),
                ),
              ],
            ),
          ),
        ),
      );
    } catch (e) {
      if (mounted) setState(() => _actionError = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _openingTemplate = false);
    }
  }

  Future<void> _cancelReservation(int contributionId) async {
    final ok = await showConfirmSheet(
      context,
      title: 'Huỷ giữ chỗ?',
      message:
          'Mã chuyển khoản và hợp đồng chưa đủ chữ ký của khoản này sẽ bị huỷ.',
      confirmLabel: 'Huỷ giữ chỗ',
      danger: true,
    );
    if (ok == null || !mounted) return;

    setState(() {
      _busy = true;
      _actionError = null;
    });
    try {
      await ref
          .read(dioProvider)
          .delete<void>('/api/contributions/$contributionId');
      ref.invalidate(myContributionsProvider);
      if (mounted) {
        showAppToast(context, 'Đã huỷ giữ chỗ.');
        setState(() {
          _payment = null;
          _pickedStep = 2;
        });
        await _load();
      }
    } catch (e) {
      if (mounted) setState(() => _actionError = apiErrorMessage(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _createAndOpenContract(_FundingBatchData f) async {
    var contractId = _createdContractId ?? _batchContract?.id;
    if (contractId == null && f.reservationId != null) {
      setState(() {
        _busy = true;
        _actionError = null;
      });
      try {
        final res = await ref
            .read(dioProvider)
            .postJson('/api/contributions/${f.reservationId}/contract');
        contractId = intOf(res, 'contractId');
        _createdContractId = contractId;
        ref.invalidate(myContractsProvider);
      } catch (e) {
        if (mounted) setState(() => _actionError = apiErrorMessage(e));
      } finally {
        if (mounted) setState(() => _busy = false);
      }
    }
    if (contractId != null && mounted) {
      final changed = await showContractSheet(
        context,
        contractId: contractId,
        waitingForRole: 'Operator',
      );
      if (changed == true && mounted) {
        ref.invalidate(myContractsProvider);
        ref.invalidate(portfolioProvider);
        await _load();
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);

    if (_loading) {
      return Scaffold(
        body: SafeArea(
          child: ListView(
            padding: const EdgeInsets.all(20),
            children: const [
              SubPageHeader(title: 'Góp vốn'),
              SizedBox(height: 16),
              LoadingSkeleton(rows: 3),
            ],
          ),
        ),
      );
    }

    if (_loadError != null || _funding == null) {
      return Scaffold(
        body: SafeArea(
          child: Column(
            children: [
              const Padding(
                padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
                child: SubPageHeader(title: 'Góp vốn'),
              ),
              Expanded(
                child: ErrorView(
                  message: _loadError ?? 'Không tải được dữ liệu gọi vốn.',
                  onRetry: _load,
                ),
              ),
            ],
          ),
        ),
      );
    }

    final f = _funding!;
    final user = ref.watch(sessionProvider).user;
    if ((user?.isOperator ?? false) || f.blockedByOperatorRole) {
      return Scaffold(
        body: SafeArea(
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(title: 'Góp vốn · ${f.batchCode}'),
              const SizedBox(height: 16),
              AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      children: [
                        Icon(Icons.shield_outlined, color: palette.danger),
                        const SizedBox(width: 8),
                        Expanded(
                          child: Text(
                            'Tài khoản thuộc hộ nuôi không thể góp vốn',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                        ),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Text(
                      'Quy định tách cổng giữa Hộ nuôi và Nhà đầu tư không cho phép tài khoản hộ nuôi tham gia góp vốn hoặc đặt chỗ trên cùng hệ thống.',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    const SizedBox(height: 14),
                    BrandPillButton(
                      label: 'Quay lại Lô',
                      icon: Icons.arrow_back_rounded,
                      onPressed: () => Navigator.of(context).maybePop(),
                    ),
                  ],
                ),
              ),
            ],
          ),
        ),
      );
    }
    final step = _effectiveStep(f);

    return Scaffold(
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
          children: [
            SubPageHeader(
              title: 'Góp vốn · ${f.batchCode}',
              trailing: IconButton(
                onPressed: _load,
                icon: const Icon(Icons.refresh_rounded),
              ),
            ),
            const SizedBox(height: 6),
            Text(f.title, style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 10),
            FundingProgressBar(
              confirmed: f.confirmedCapital,
              reserved: f.reservedCapital,
              target: f.targetCapital,
            ),
            const SizedBox(height: 12),
            WizardStepsBar(steps: _stepNames, currentStep: step),
            const SizedBox(height: 14),
            if (step == 0)
              AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      f.isOrganization
                          ? 'Cần xác minh hồ sơ tổ chức'
                          : 'Cần xác minh danh tính (eKYC)',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 6),
                    Text(
                      f.isOrganization
                          ? 'Hãy gửi giấy tờ pháp lý để Admin xác minh trước khi góp vốn.'
                          : 'Nhà đầu tư cá nhân cần hoàn tất eKYC trước khi đặt giữ chỗ vốn.',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    const SizedBox(height: 14),
                    FilledButton.icon(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: () => context.push(
                        f.isOrganization ? Routes.partyProfile : Routes.kyc,
                      ),
                      icon: const Icon(Icons.verified_user_outlined),
                      label: Text(
                        f.isOrganization
                            ? 'Mở hồ sơ đối tác'
                            : 'Thực hiện eKYC ngay',
                      ),
                    ),
                  ],
                ),
              ),
            if (step == 1 && _risk != null) ...[
              AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(
                          'Công bố rủi ro',
                          style: Theme.of(context).textTheme.titleMedium,
                        ),
                        InfoChip(label: _risk!.versionCode),
                      ],
                    ),
                    const SizedBox(height: 10),
                    Container(
                      height: 280,
                      padding: const EdgeInsets.all(12),
                      decoration: BoxDecoration(
                        color: palette.surfaceMuted,
                        borderRadius: BorderRadius.circular(14),
                      ),
                      child: SingleChildScrollView(
                        controller: _riskScroll,
                        child: Text(
                          _risk!.content,
                          style: Theme.of(context).textTheme.bodyMedium,
                        ),
                      ),
                    ),
                    const SizedBox(height: 10),
                    CheckboxListTile(
                      contentPadding: EdgeInsets.zero,
                      value: _riskAgree,
                      onChanged: _riskAtEnd
                          ? (v) => setState(() => _riskAgree = v ?? false)
                          : null,
                      title: Text(
                        _riskAtEnd
                            ? 'Tôi đã đọc hết và hiểu các rủi ro trên.'
                            : 'Cuộn xuống cuối văn bản để mở ô xác nhận.',
                        style: const TextStyle(fontSize: 13.5),
                      ),
                    ),
                    const SizedBox(height: 8),
                    FilledButton(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: (_riskAtEnd && _riskAgree && !_busy)
                          ? () => _acknowledgeRisk(_risk!)
                          : null,
                      child: Text(
                        _busy ? 'Đang ghi nhận…' : 'Xác nhận đã đọc',
                      ),
                    ),
                  ],
                ),
              ),
            ],
            if (step == 2) ...[_buildAmountStep(f, palette)],
            if (step == 3) ...[
              if (f.reservationExpiresAt != null)
                Padding(
                  padding: const EdgeInsets.only(bottom: 10),
                  child: InfoChip(
                    icon: Icons.schedule_rounded,
                    label:
                        'Đang giữ chỗ tới ${formatTime(f.reservationExpiresAt!)} ${formatDate(f.reservationExpiresAt!)}',
                    background: palette.warning.withValues(alpha: 0.14),
                    foreground: palette.warning,
                  ),
                ),
              if (_payment != null)
                VietQrCard(
                  initial: _payment!,
                  onPaid: (_) {
                    ref.invalidate(myContributionsProvider);
                    ref.invalidate(portfolioProvider);
                    if (mounted) {
                      showAppToast(
                        context,
                        'Đã nhận tiền góp vốn! Kiểm tra hợp đồng để hoàn tất.',
                      );
                      setState(() => _pickedStep = 4);
                    }
                  },
                  onExpired: _load,
                )
              else
                const AppCard(
                  child: Text('Không tạo được mã QR thanh toán. Bấm làm mới ở trên.'),
                ),
              const SizedBox(height: 12),
              Row(
                children: [
                  if (f.reservationId != null)
                    Expanded(
                      child: OutlinedButton(
                        style: OutlinedButton.styleFrom(
                          foregroundColor: palette.danger,
                        ),
                        onPressed: _busy
                            ? null
                            : () => _cancelReservation(f.reservationId!),
                        child: const Text('Huỷ giữ chỗ'),
                      ),
                    ),
                  const SizedBox(width: 10),
                  Expanded(
                    flex: 2,
                    child: FilledButton(
                      onPressed: () => setState(() => _pickedStep = 4),
                      child: const Text('Lập / Ký hợp đồng'),
                    ),
                  ),
                ],
              ),
            ],
            if (step == 4)
              AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text(
                      'Hợp đồng góp vốn',
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 6),
                    Text(
                      'Hai bên ký số trên cùng một tệp hợp đồng PDF. Bạn có thể ký trước hoặc sau người nuôi; trạng thái tự cập nhật mỗi 5 giây.',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    if (_batchContract?.status == 'InvestorSigned') ...[
                      const SizedBox(height: 8),
                      InfoChip(
                        icon: Icons.hourglass_top_rounded,
                        label: 'Bạn đã ký · Đang chờ người nuôi ký hoàn tất',
                        background: palette.warning.withValues(alpha: 0.14),
                        foreground: palette.warning,
                      ),
                    ],
                    const SizedBox(height: 14),
                    FilledButton.icon(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: _busy ? null : () => _createAndOpenContract(f),
                      icon: const Icon(Icons.draw_rounded),
                      label: Text(
                        _busy
                            ? 'Đang mở hợp đồng…'
                            : (_createdContractId ?? _batchContract?.id) == null
                            ? 'Lập hợp đồng từ mẫu & Ký'
                            : 'Mở hợp đồng & Ký số',
                      ),
                    ),
                    if (f.reservationId != null && _payment?.isPaid != true) ...[
                      const SizedBox(height: 8),
                      OutlinedButton(
                        onPressed: () => setState(() => _pickedStep = 3),
                        child: const Text('Về bước chuyển khoản'),
                      ),
                    ],
                  ],
                ),
              ),
            if (_actionError != null) ...[
              const SizedBox(height: 12),
              Text(
                _actionError!,
                style: TextStyle(
                  color: palette.danger,
                  fontWeight: FontWeight.w600,
                ),
              ),
            ],
          ],
        ),
      ),
    );
  }

  Widget _buildAmountStep(_FundingBatchData f, AppPalette palette) {
    final room = f.remainingCapacity;
    if (!f.isOpen || room < f.minContribution) {
      return AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              !f.isOpen
                  ? 'Lô đã hết hạn hoặc đã chốt vốn.'
                  : 'Phần còn lại không đủ mức góp tối thiểu.',
            ),
            const SizedBox(height: 12),
            if (_hasConfirmed)
              FilledButton(
                onPressed: () => setState(() => _pickedStep = 4),
                child: const Text('Xem hợp đồng đã góp'),
              )
            else
              FilledButton(
                onPressed: () => context.go(Routes.investorBatches),
                child: const Text('Xem Lô khác'),
              ),
          ],
        ),
      );
    }

    final quick = [
      f.minContribution,
      5000000,
      10000000,
      20000000,
      50000000,
      room,
    ]
        .where((v) => contributionAmountProblem(v, min: f.minContribution, room: room) == null)
        .toSet()
        .toList();

    final problem = _amount != null && _amount! > 0
        ? contributionAmountProblem(_amount!, min: f.minContribution, room: room)
        : null;
    final blockedUntil = f.reserveBlockedUntil;
    final onlyWholeRemainder = room - f.minContribution < f.minContribution;

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Số tiền góp',
            style: Theme.of(context).textTheme.titleMedium,
          ),
          Text(
            onlyWholeRemainder
                ? 'Góp đủ ${formatVnd(room)} · Giữ chỗ ${f.reservationMinutes} phút'
                : 'Từ ${formatVnd(f.minContribution)} đến ${formatVnd(room)} · Giữ chỗ ${f.reservationMinutes} phút',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _amountCtrl,
            keyboardType: TextInputType.number,
            inputFormatters: [FilteringTextInputFormatter.digitsOnly],
            decoration: const InputDecoration(
              labelText: 'Số tiền góp (VNĐ)',
              suffixText: 'đ',
            ),
            onChanged: (raw) {
              final v = int.tryParse(raw.trim());
              setState(() {
                _amount = v;
                _byPct = false;
                _pct = (v != null && f.targetCapital > 0)
                    ? ((v / f.targetCapital) * 10000).round() / 100
                    : null;
                _pctCtrl.text = _pct == null ? '' : '$_pct';
              });
            },
          ),
          if (quick.isNotEmpty) ...[
            const SizedBox(height: 10),
            Wrap(
              spacing: 8,
              runSpacing: 8,
              children: [
                for (final q in quick)
                  ChoiceChip(
                    label: Text(formatVnd(q)),
                    selected: _amount == q,
                    onSelected: (_) {
                      _amountCtrl.text = '$q';
                      final pct = f.targetCapital > 0
                          ? ((q / f.targetCapital) * 10000).round() / 100
                          : null;
                      _pctCtrl.text = pct == null ? '' : '$pct';
                      setState(() {
                        _amount = q;
                        _byPct = false;
                        _pct = pct;
                      });
                    },
                  ),
              ],
            ),
          ],
          const SizedBox(height: 12),
          TextField(
            controller: _pctCtrl,
            keyboardType: const TextInputType.numberWithOptions(decimal: true),
            inputFormatters: [
              FilteringTextInputFormatter.allow(RegExp(r'[0-9.,]')),
            ],
            decoration: InputDecoration(
              labelText: 'Hoặc nhập theo % vốn mục tiêu (${formatVnd(f.targetCapital)})',
              suffixText: '%',
            ),
            onChanged: (raw) {
              final p = double.tryParse(raw.trim().replaceAll(',', '.'));
              setState(() {
                _pct = p;
                _byPct = p != null;
                _amount = p == null
                    ? null
                    : ((p / 100) * f.targetCapital).round();
                _amountCtrl.text = _amount == null ? '' : '$_amount';
              });
            },
          ),
          if (problem != null) ...[
            const SizedBox(height: 8),
            Text(problem, style: TextStyle(color: palette.danger)),
          ],
          if (blockedUntil != null) ...[
            const SizedBox(height: 8),
            Text(
              'Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản. '
              'Bạn giữ chỗ lại được sau ${formatTime(blockedUntil)} ${formatDate(blockedUntil)}.',
              style: TextStyle(color: palette.warning, fontWeight: FontWeight.w600),
            ),
          ],
          const SizedBox(height: 16),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: palette.accent),
            onPressed: (_amount == null ||
                    _amount! <= 0 ||
                    problem != null ||
                    blockedUntil != null ||
                    _busy)
                ? null
                : () => _reserve(f),
            child: Text(
              _busy ? 'Đang giữ chỗ…' : 'Giữ chỗ ${f.reservationMinutes} phút',
            ),
          ),
          const SizedBox(height: 8),
          OutlinedButton.icon(
            onPressed: _openingTemplate ? null : () => _openContractTemplate(f),
            icon: const Icon(Icons.description_outlined),
            label: Text(_openingTemplate ? 'Đang mở…' : 'Xem hợp đồng mẫu'),
          ),
          if (_hasConfirmed) ...[
            const SizedBox(height: 8),
            OutlinedButton(
              onPressed: () => setState(() => _pickedStep = 4),
              child: const Text('Xem hợp đồng khoản đã góp'),
            ),
          ],
        ],
      ),
    );
  }
}
