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
import '../../../core/format/lots.dart';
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
import '../kyc/kyc_repository.dart';
import 'sign_first_steps.dart';

/// Lô cũ: lỗi của số tiền góp, hoặc null nếu hợp lệ. Góp xong thì Lô phải vừa đủ vốn hoặc còn ít nhất bằng mức góp tối thiểu,
/// để không còn phần lẻ không ai góp được (máy chủ kiểm lại cùng quy tắc). Lô ký trước trả sau không dùng: máy chủ cho sẵn
/// khoảng góp của từng người, và người góp cuối lấy được phần lẻ.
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
    required this.status,
    required this.kycVerified,
    required this.riskAcknowledged,
    this.legalDossierVerified,
    this.blockedByOperatorRole = false,
    this.reservation,
    this.signFirst = false,
    this.fundingDeadline,
    this.maxPerInvestor,
    this.myMin = 0,
    this.myMax = 0,
    this.amountBlock,
    this.waitUntil,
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
  final String status;
  final bool kycVerified;
  final bool? legalDossierVerified;
  final bool blockedByOperatorRole;
  final bool riskAcknowledged;

  /// Khoản đang giữ chỗ của tôi ở Lô này.
  final MyContribution? reservation;

  /// Lô ký hợp đồng trước, trả tiền sau. Máy chủ bản cũ không có trường này: chạy như Lô cũ.
  final bool signFirst;
  final DateTime? fundingDeadline;

  /// Trần mỗi người và khoảng tôi góp được lúc này, chỉ dùng ở Lô ký trước trả sau.
  final int? maxPerInvestor;
  final int myMin;
  final int myMax;

  /// Vì sao lúc này tôi không góp được: WaitingForHolds, WaitingForSignatures, InvestorLimit, Full; null là góp được.
  final String? amountBlock;
  final DateTime? waitUntil;

  /// Đã giữ chỗ nhiều lần mà không chuyển khoản: tới lúc này mới giữ chỗ lại được. Có ở cả Lô cũ và Lô mới.
  final DateTime? reserveBlockedUntil;

  int? get reservationId => reservation?.id;
  DateTime? get reservationExpiresAt => reservation?.expiresAt;

  int get minAmount => signFirst ? myMin : minContribution;
  int get maxAmount => signFirst ? myMax : remainingCapacity;

  /// Chỉ góp được đúng một số tiền: ô số tiền điền sẵn và khoá.
  int? get fixedAmount =>
      signFirst && amountBlock == null && myMin > 0 && myMin == myMax
      ? myMin
      : null;

  bool get verified => legalDossierVerified ?? kycVerified;
  bool get isOrganization => legalDossierVerified != null;

  factory _FundingBatchData.fromJson(Json j) {
    final me = asJsonOrNull(j['me']) ?? const <String, dynamic>{};
    final res = asJsonOrNull(j['myActiveReservation']);
    final minContribution = intOf(j, 'minContribution');
    final remainingCapacity = intOf(j, 'remainingCapacity');
    return _FundingBatchData(
      batchCode: str(j, 'batchCode'),
      title: str(j, 'title'),
      targetCapital: intOf(j, 'targetCapital'),
      minContribution: minContribution,
      maxCapital: intOf(j, 'maxCapital', intOf(j, 'targetCapital')),
      confirmedCapital: intOf(j, 'confirmedCapital'),
      reservedCapital: intOf(j, 'reservedCapital'),
      remainingCapacity: remainingCapacity,
      reservationMinutes: intOf(j, 'reservationMinutes', 15),
      isOpen: boolOf(j, 'isOpen', true),
      status: str(j, 'status'),
      kycVerified: boolOf(me, 'kycVerified'),
      legalDossierVerified: me['legalDossierVerified'] as bool?,
      blockedByOperatorRole: boolOf(me, 'blockedByOperatorRole'),
      riskAcknowledged: boolOf(me, 'riskAcknowledged'),
      reservation: res == null ? null : MyContribution.fromJson(res),
      signFirst: boolOf(j, 'signFirst'),
      fundingDeadline: dateOrNull(j, 'fundingDeadline'),
      maxPerInvestor: intOrNull(j, 'maxPerInvestor'),
      myMin: intOf(j, 'myMin', minContribution),
      myMax: intOf(j, 'myMax', remainingCapacity),
      amountBlock: strOrNull(j, 'amountBlock'),
      waitUntil: dateOrNull(j, 'waitUntil'),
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

enum _Step {
  kyc('Xác minh danh tính'),
  risk('Công bố rủi ro'),
  amount('Số tiền góp'),
  pay('Chuyển khoản VietQR'),
  contract('Hợp đồng');

  const _Step(this.title);
  final String title;

  /// Lô ký trước trả sau: hợp đồng là bước 4, chuyển khoản là bước 5.
  static const signFirst = [kyc, risk, amount, contract, pay];
}

/// Luồng góp vốn 5 bước ngay trong App (`/i/contribute/:code`).
/// Lô cũ: eKYC → Công bố rủi ro → Số tiền & Giữ chỗ → VietQR → Lập & Ký Hợp đồng, hai bước cuối song song.
/// Lô ký trước trả sau (`signFirst`): ký hợp đồng, rồi VietQR, rồi chờ người nuôi ký; bước đang mở suy hoàn toàn từ
/// dữ liệu máy chủ.
class ContributePage extends ConsumerStatefulWidget {
  const ContributePage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<ContributePage> createState() => _ContributePageState();
}

class _ContributePageState extends ConsumerState<ContributePage> {
  bool _loading = true;
  String? _loadError;
  _FundingBatchData? _funding;
  _RiskDisclosure? _risk;
  PaymentRequestInfo? _payment;
  ContractSummary? _batchContract;
  int? _createdContractId;
  bool _hasConfirmed = false;

  // Lô ký trước trả sau
  /// Các khoản góp của tôi ở Lô này.
  List<MyContribution> _mine = const [];

  /// Khoản đã trả tiền của tôi có bản ký tay đang chờ Admin đối chiếu.
  bool _scanWaiting = false;

  /// Khoản giữ chỗ thấy gần nhất; tự huỷ hoặc rút lại thì quên đi, còn mất theo cách khác là hết hạn hoặc đã được xác nhận.
  MyContribution? _held;

  /// Khoản vừa rút lại trong lần mở trang này.
  MyContribution? _withdrawn;

  /// Khoản góp mà [_payment] là mã chuyển khoản của nó.
  int? _paymentFor;
  String? _paymentError;

  /// Lần tải mới nhất; câu trả lời của lần cũ về sau thì bỏ.
  int _loadSeq = 0;

  // Step state
  _Step? _pickedStep;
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

  /// Bước mà [_actionError] thuộc về; null khi trang đang tải lại ngay sau thao tác lỗi, bước của lần tải đó được nhận làm bước này.
  _Step? _errorStep;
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

  /// Lô ký trước trả sau: còn giữ chỗ thì vài giây hỏi lại một lần (người nuôi ký, tới hạn rút lại, hết giờ giữ chỗ).
  /// Đồng hồ máy có thể nhanh hơn máy chủ, nên hỏi tới khi máy chủ trả lời khác đi chứ không theo đồng hồ máy.
  /// Hẹn lần sau khi lần này đã xong, để máy chủ trả lời chậm hơn nhịp hỏi thì câu trả lời vẫn tới được.
  void _scheduleReload({bool failed = false}) {
    _statusPoll?.cancel();
    final f = _funding;
    if (!mounted || f == null || !f.signFirst) return;
    const interval = Duration(seconds: 4);
    final waitUntil = f.waitUntil ?? f.reserveBlockedUntil;
    final Duration wait;
    if (failed || f.reservation != null || _settling) {
      wait = interval;
    } else if (waitUntil != null) {
      // Đang chờ người khác hết giờ giữ chỗ, hoặc chờ tới giờ tôi được giữ chỗ lại: hỏi lại đúng lúc đó.
      final left = waitUntil.difference(DateTime.now());
      wait = left > interval ? left : interval;
    } else {
      return;
    }
    _statusPoll = Timer(wait, () {
      if (_busy) {
        _scheduleReload(failed: failed);
      } else {
        _load(silent: true);
      }
    });
  }

  /// Khoản vừa không còn được giữ chỗ (không phải do tôi huỷ hay rút lại), theo danh sách khoản góp mới nhất.
  MyContribution? get _released {
    final held = _held;
    if (held == null || _funding?.reservation != null) return null;
    return _mine.where((c) => c.id == held.id).firstOrNull ?? held;
  }

  /// Khoản đã trả tiền vừa hết hạn, máy chủ chưa ghi là được xác nhận hay phải hoàn.
  bool get _settling {
    final released = _released;
    return released != null && released.paid && released.status == 'Reserved';
  }

  /// Phần đã góp và đang giữ của tôi ở Lô này, để nói còn được góp bao nhiêu theo trần mỗi người.
  int get _mineTotal => _mine
      .where((c) => c.status == 'Confirmed' || c.isHeld())
      .fold(0, (sum, c) => sum + c.amount);

  /// Tiền đã chuyển cho khoản không còn được giữ hay xác nhận (đóng Lô mà chưa đủ chữ ký): đang chờ hoàn.
  int get _refunding => _mine
      .where(
        (c) =>
            c.paid &&
            c.id != _withdrawn?.id &&
            !const ['Reserved', 'Confirmed', 'Refunded'].contains(c.status),
      )
      .fold(0, (sum, c) => sum + c.amount);

  /// Phần tải riêng của Lô ký trước trả sau: khoản góp của tôi, và mã chuyển khoản khi đã ký mà tiền chưa về.
  Future<void> _loadSignFirst(
    _FundingBatchData funding,
    _RiskDisclosure? risk,
    int seq,
  ) async {
    final all = await ref.read(portfolioRepositoryProvider).contributions();
    if (!mounted || seq != _loadSeq) return;
    final mine = [
      for (final c in all)
        if (c.batchCode == funding.batchCode) c,
    ];
    final held = funding.reservation;
    PaymentRequestInfo? payment;
    String? paymentError;
    if (held != null && held.investorSigned == true && !held.paid) {
      payment = _paymentFor == held.id ? _payment : null;
      // Mã đã quá giờ thì hỏi lại: máy chủ trả đúng mã cũ nếu còn hạn, không thì mã mới.
      if (payment == null || !payment.expiresAt.isAfter(DateTime.now())) {
        try {
          payment = PaymentRequestInfo.fromJson(
            await ref
                .read(dioProvider)
                .postJson('/api/contributions/${held.id}/payment-requests'),
          );
        } catch (e) {
          if (payment == null) paymentError = apiErrorMessage(e);
        }
        if (!mounted || seq != _loadSeq) return;
      }
    }

    // Đã trả tiền: đang chờ người nuôi ký hay chờ Admin đối chiếu bản ký tay. Không hỏi được thì giữ câu trả lời trước.
    var scanWaiting = false;
    if (held != null && held.paid) {
      try {
        final contracts = await ref.read(contractRepositoryProvider).mine();
        scanWaiting = contracts.any(
          (c) => c.batchCode == funding.batchCode && c.scanPending,
        );
      } catch (_) {
        scanWaiting = _scanWaiting;
      }
      if (!mounted || seq != _loadSeq) return;
    }

    final released = held == null && _funding?.reservation != null;
    setState(() {
      _scanWaiting = scanWaiting;
      _funding = funding;
      _risk = risk;
      _mine = mine;
      _hasConfirmed = mine.any((c) => c.status == 'Confirmed');
      if (held != null) _held = held;
      _payment = payment;
      _paymentFor = payment == null ? null : held?.id;
      _paymentError = paymentError;
      _loading = false;
      final fixed = funding.fixedAmount;
      if (held == null && fixed != null) _fillAmount(funding, fixed);
      _dropStaleError(funding);
    });
    if (released) {
      ref.invalidate(myContributionsProvider);
      ref.invalidate(myContractsProvider);
      ref.invalidate(portfolioProvider);
    }
    _scheduleReload();
    WidgetsBinding.instance.addPostFrameCallback((_) => _onRiskScroll());
  }

  /// Điền số tiền chọn sẵn và tỷ lệ tương ứng.
  void _fillAmount(_FundingBatchData f, int value) {
    final pct = f.targetCapital > 0
        ? ((value / f.targetCapital) * 10000).round() / 100
        : null;
    _amount = value;
    _byPct = false;
    _pct = pct;
    _amountCtrl.text = '$value';
    _pctCtrl.text = pct == null ? '' : '$pct';
  }

  void _onRiskScroll() {
    if (_riskAtEnd || !_riskScroll.hasClients) return;
    final p = _riskScroll.position;
    if (p.maxScrollExtent <= 16 || p.pixels >= p.maxScrollExtent - 24) {
      setState(() => _riskAtEnd = true);
    }
  }

  Future<void> _load({bool silent = false}) async {
    final seq = ++_loadSeq;
    // Lô ký trước trả sau đã có dữ liệu thì giữ trang đang xem trong lúc tải lại, kể cả khi lần tải lại bị lỗi.
    final keepPage = _funding?.signFirst ?? false;
    if (!silent && !keepPage) {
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
      if (funding.signFirst) {
        await _loadSignFirst(funding, risk, seq);
        return;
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
        _dropStaleError(funding);
      });
      _syncStatusPoll(funding, batchContract);
      WidgetsBinding.instance.addPostFrameCallback((_) => _onRiskScroll());
    } catch (e) {
      if (keepPage) {
        if (seq == _loadSeq) _scheduleReload(failed: true);
        return;
      }
      if (mounted && !silent) {
        setState(() {
          _loadError = apiErrorMessage(e);
          _loading = false;
        });
      }
    }
  }

  /// Báo lỗi của thao tác vừa rồi. [reloading]: trang tải lại ngay sau đó và lý do phải còn hiện ở bước mới.
  void _fail(Object e, {bool reloading = false}) {
    final f = _funding;
    setState(() {
      _actionError = apiErrorMessage(e);
      _errorStep = reloading || f == null ? null : _effectiveStep(f);
    });
  }

  /// Sang bước khác thì lỗi của bước trước không còn đúng.
  void _dropStaleError(_FundingBatchData f) {
    if (_actionError == null) return;
    final step = _effectiveStep(f);
    if (_errorStep != null && _errorStep != step) _actionError = null;
    _errorStep = step;
  }

  void _go(_Step step) => setState(() {
    _pickedStep = step;
    _actionError = null;
  });

  _Step _effectiveStep(_FundingBatchData f) {
    if (f.signFirst) return _signFirstStep(f);
    if (_pickedStep != null) return _pickedStep!;
    if (!f.verified) return _Step.kyc;
    if (!f.riskAcknowledged) return _Step.risk;
    if (f.reservationId != null) {
      if (_payment?.isPaid == true) return _Step.contract;
      return _Step.pay;
    }
    return _Step.amount;
  }

  /// Lô ký trước trả sau: chưa ký thì hợp đồng, ký rồi mà tiền chưa về thì chuyển khoản, tiền về thì chờ ở bước hợp đồng.
  _Step _signFirstStep(_FundingBatchData f) {
    final held = f.reservation;
    if (held != null) {
      return held.investorSigned == true && !held.paid
          ? _Step.pay
          : _Step.contract;
    }
    // Người nuôi vừa ký cho đủ: ở lại bước hợp đồng để thấy kết quả.
    if (_released?.status == 'Confirmed') return _Step.contract;
    if (_pickedStep == _Step.contract && _hasConfirmed) return _Step.contract;
    if (!f.verified) return _Step.kyc;
    if (!f.riskAcknowledged) return _Step.risk;
    return _Step.amount;
  }

  /// Số tiền sẽ giữ chỗ. Quy đổi tỷ lệ làm tròn tới đồng nên có thể lệch 1 đồng so với mức cho phép của Lô ký trước
  /// trả sau; máy chủ chỉnh về đúng mức nên ở đây cũng vậy.
  int? _amountFor(_FundingBatchData f) {
    final typed = _amount;
    if (typed == null || !f.signFirst || !_byPct) return typed;
    if ((typed - f.minAmount).abs() == 1) return f.minAmount;
    if ((typed - f.maxAmount).abs() == 1) return f.maxAmount;
    return typed;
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
      if (mounted) _fail(e);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _reserve(_FundingBatchData f) async {
    final amount = _amountFor(f);
    if (amount == null || amount <= 0) return;
    final next = f.signFirst
        ? 'ký hợp đồng và chuyển khoản'
        : 'chuyển khoản và ký hợp đồng';
    final ok = await showConfirmSheet(
      context,
      title: 'Giữ chỗ ${formatVnd(amount)}',
      message:
          '${lotLabel(f.title)} · Giữ chỗ trong ${f.reservationMinutes} phút để $next.',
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
            data: _byPct && _pct != null ? {'pct': _pct} : {'amount': amount},
          );
      ref.invalidate(myContributionsProvider);
      if (mounted) {
        showAppToast(context, 'Đã giữ chỗ ${formatVnd(amount)}.');
        _pickedStep = null;
        _withdrawn = null;
        await _load();
      }
    } catch (e) {
      if (mounted) {
        _fail(e, reloading: f.signFirst);
        // Người khác vừa giữ chỗ hoặc mức còn góp được đã đổi: lấy lại số mới.
        if (f.signFirst) await _load(silent: true);
      }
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
      if (mounted) _fail(e);
    } finally {
      if (mounted) setState(() => _openingTemplate = false);
    }
  }

  Future<void> _cancelReservation(
    int contributionId, {
    String message =
        'Mã chuyển khoản và hợp đồng chưa đủ chữ ký của khoản này sẽ bị huỷ.',
  }) async {
    final ok = await showConfirmSheet(
      context,
      title: 'Huỷ giữ chỗ?',
      message: message,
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
          _held = null;
          _pickedStep = _Step.amount;
        });
        await _load();
      }
    } catch (e) {
      if (mounted) {
        final signFirst = _funding?.signFirst ?? false;
        _fail(e, reloading: signFirst);
        // Tiền vừa về hoặc vừa hết giờ giữ chỗ: sang đúng bước mới.
        if (signFirst) await _load(silent: true);
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  /// Lô ký trước trả sau: người nuôi quá hạn ký thì rút lại, được hoàn đủ.
  Future<void> _withdraw(MyContribution held) async {
    final ok = await showConfirmSheet(
      context,
      title: 'Rút lại khoản góp',
      message:
          'Bạn rút lại ${formatVnd(held.amount)} ở ${lotLabel(held.batchTitle)}. Chỗ của bạn được trả lại và khoản này được hoàn đủ 100%.',
      confirmLabel: 'Rút lại, hoàn đủ 100%',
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
          .postJson('/api/contributions/${held.id}/withdraw');
      if (mounted) {
        setState(() {
          _withdrawn = held;
          _held = null;
        });
      }
    } catch (e) {
      // Người nuôi vừa ký, hoặc chưa quá hạn: báo lý do, dưới đây tải lại để trang đúng với dữ liệu mới.
      if (mounted) _fail(e, reloading: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
    if (mounted) await _load(silent: true);
  }

  /// Lô ký trước trả sau: máy chủ trả đúng hợp đồng của khoản này (chưa có thì lập từ mẫu). Luôn hỏi theo mã khoản góp,
  /// nên giữ chỗ lại sau khi hết giờ không bao giờ mở nhầm bản của khoản cũ.
  Future<void> _openContractOf(int contributionId) async {
    setState(() {
      _busy = true;
      _actionError = null;
    });
    int? contractId;
    try {
      final res = await ref
          .read(dioProvider)
          .postJson('/api/contributions/$contributionId/contract');
      contractId = intOf(res, 'contractId');
    } catch (e) {
      if (mounted) _fail(e, reloading: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
    if (!mounted) return;
    if (contractId != null) {
      await showContractSheet(
        context,
        contractId: contractId,
        waitingForRole: 'Operator',
      );
      if (!mounted) return;
      ref.invalidate(myContractsProvider);
      ref.invalidate(myContributionsProvider);
    }
    // Vừa ký xong, hoặc chỗ vừa hết hạn lúc đang xem: sang đúng bước mới.
    await _load(silent: true);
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
        if (mounted) _fail(e);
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
    final steps = f.signFirst ? _Step.signFirst : _Step.values;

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
            WizardStepsBar(
              steps: [for (final s in steps) s.title],
              currentStep: steps.indexOf(step),
              // Đã trả tiền thì bước 5 xong, dù trang quay về bước 4 chờ người nuôi ký.
              doneSteps: {
                if (f.signFirst && (f.reservation?.paid ?? false))
                  steps.indexOf(_Step.pay),
              },
            ),
            const SizedBox(height: 14),
            if (f.signFirst) ..._signFirstNotes(step, palette),
            if (step == _Step.kyc)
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
                          // Đã xác minh từ trước nhưng Lô ký trước trả sau còn cần số CCCD.
                          : f.signFirst &&
                                (ref
                                        .watch(kycDetailsProvider)
                                        .value
                                        ?.needsIdNumber ??
                                    false)
                          ? 'Cần xác minh lại một lần để góp vốn vào Lô mới.'
                          : 'Nhà đầu tư cá nhân cần hoàn tất eKYC trước khi đặt giữ chỗ vốn.',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                    const SizedBox(height: 14),
                    FilledButton.icon(
                      style: FilledButton.styleFrom(
                        backgroundColor: palette.accent,
                      ),
                      onPressed: () async {
                        await context.push(
                          f.isOrganization ? Routes.partyProfile : Routes.kyc,
                        );
                        if (mounted && f.signFirst) await _load(silent: true);
                      },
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
            if (step == _Step.risk && _risk != null) ...[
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
            if (step == _Step.amount) ...[_buildAmountStep(f, palette)],
            if (f.signFirst && (step == _Step.contract || step == _Step.pay))
              ..._signFirstTail(f, palette),
            if (!f.signFirst && step == _Step.pay) ...[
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
                      _go(_Step.contract);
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
                      onPressed: () => _go(_Step.contract),
                      child: const Text('Lập / Ký hợp đồng'),
                    ),
                  ),
                ],
              ),
            ],
            if (!f.signFirst && step == _Step.contract)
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
                        onPressed: () => _go(_Step.pay),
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

  /// Câu báo ở đầu trang của Lô ký trước trả sau: vừa rút lại, vừa hết giờ giữ chỗ, tiền đang được hoàn.
  List<Widget> _signFirstNotes(_Step step, AppPalette palette) {
    final withdrawn = _withdrawn;
    final released = _released;
    return [
      if (withdrawn != null)
        FlowNote(
          'Đã ghi nhận hoàn ${formatVnd(withdrawn.amount)}. Admin sẽ chuyển khoản hoàn cho bạn.',
          color: palette.success,
        ),
      if (released != null && !released.paid && step == _Step.amount)
        FlowNote('Đã hết thời gian giữ chỗ.', color: palette.danger),
      if (_refunding > 0)
        FlowNote(
          'Khoản ${formatVnd(_refunding)} bạn đã chuyển đang được hoàn. '
          '${_funding?.status == 'Cancelled' ? 'Hệ thống tự hoàn tiền về tài khoản của bạn.' : 'Quản trị viên gửi lệnh hoàn tiền.'}',
          color: palette.info,
        ),
    ];
  }

  /// Hai bước cuối của Lô ký trước trả sau: ký hợp đồng, chuyển khoản, chờ người nuôi ký, rồi xem kết quả.
  List<Widget> _signFirstTail(_FundingBatchData f, AppPalette palette) {
    final held = f.reservation;
    if (held == null) {
      return [
        ConfirmedContractsCard(
          confirmed: [
            for (final c in _mine)
              if (c.status == 'Confirmed') c,
          ],
          busy: _busy,
          onOpenContract: (c) => _openContractOf(c.id),
          onOpenBatch: () => context.push(Routes.portfolioBatch(f.batchCode)),
        ),
      ];
    }
    if (held.paid) {
      return [
        OperatorWaitCard(
          held: held,
          fundingDeadline: f.fundingDeadline,
          scanWaiting: _scanWaiting,
          busy: _busy,
          onOpenContract: () => _openContractOf(held.id),
          onWithdraw: _withdrawn?.id == held.id ? null : () => _withdraw(held),
        ),
      ];
    }
    final payment = _payment;
    return [
      Padding(
        padding: const EdgeInsets.only(bottom: 10),
        child: InfoChip(
          icon: Icons.schedule_rounded,
          label:
              'Đang giữ chỗ tới ${formatTime(held.expiresAt)} ${formatDate(held.expiresAt)}',
          background: palette.warning.withValues(alpha: 0.14),
          foreground: palette.warning,
        ),
      ),
      if (held.investorSigned != true)
        SignContractCard(
          busy: _busy,
          onSign: () => _openContractOf(held.id),
          onCancel: () => _cancelReservation(
            held.id,
            message:
                'Hợp đồng chưa đủ chữ ký của khoản này sẽ bị huỷ và chỗ được trả lại.',
          ),
        )
      else ...[
        ClosingSoonNote(fundingDeadline: f.fundingDeadline),
        if (payment != null)
          VietQrCard(
            initial: payment,
            onPaid: (_) {
              if (!mounted) return;
              ref.invalidate(myContributionsProvider);
              showAppToast(
                context,
                'Đã nhận tiền. Chờ người nuôi ký để hoàn tất khoản góp.',
              );
              _load(silent: true);
            },
            // Mã hết hạn mà chỗ còn giữ thì xin mã khác; chỗ đã hết thì về bước số tiền.
            onExpired: () {
              _paymentFor = null;
              _load(silent: true);
            },
          )
        else
          AppCard(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(_paymentError ?? 'Đang tạo mã…'),
                if (_paymentError != null) ...[
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: () {
                      setState(() => _paymentError = null);
                      _load(silent: true);
                    },
                    child: const Text('Thử lại'),
                  ),
                ],
              ],
            ),
          ),
        const SizedBox(height: 12),
        OutlinedButton(
          style: OutlinedButton.styleFrom(foregroundColor: palette.danger),
          onPressed: _busy ? null : () => _cancelReservation(held.id),
          child: const Text('Huỷ giữ chỗ'),
        ),
      ],
    ];
  }

  Widget _buildAmountStep(_FundingBatchData f, AppPalette palette) {
    final room = f.remainingCapacity;
    final min = f.minAmount;
    final max = f.maxAmount;
    final block = f.amountBlock;
    final String? closed;
    if (!f.isOpen) {
      closed = 'Lô đã hết hạn hoặc đã chốt vốn.';
    } else if (f.signFirst) {
      closed = block == null
          ? null
          : amountBlockMessage(
              block,
              mine: _mineTotal,
              maxPerInvestor: f.maxPerInvestor,
              waitUntil: f.waitUntil,
            );
    } else {
      closed = room < min ? 'Phần còn lại không đủ mức góp tối thiểu.' : null;
    }
    final blockedUntil = f.reserveBlockedUntil;
    final blockedNote = blockedUntil == null
        ? null
        : Text(
            'Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản. '
            'Bạn giữ chỗ lại được sau ${retryTime(blockedUntil)}.',
            style: TextStyle(color: palette.warning, fontWeight: FontWeight.w600),
          );
    if (closed != null) {
      return AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(closed),
            // Hết giờ giữ chỗ của người khác mà tôi vẫn đang phải chờ thì nói luôn cả hai giờ.
            if (f.isOpen && waitsForPlace(block) && blockedNote != null) ...[
              const SizedBox(height: 8),
              blockedNote,
            ],
            const SizedBox(height: 12),
            if (_hasConfirmed)
              FilledButton(
                onPressed: () => _go(_Step.contract),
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

    final fixed = f.fixedAmount;
    final quick = [
      if (fixed == null) ...[min, 5000000, 10000000, 20000000, 50000000],
      // Góp hết phần còn lại chỉ có ở Lô cũ: ở Lô mới số đó có thể vượt trần của tôi.
      if (!f.signFirst) room,
    ]
        .where(
          (v) => f.signFirst
              ? v >= min && v <= max
              : contributionAmountProblem(v, min: min, room: room) == null,
        )
        .toSet()
        .toList();

    final amount = _amountFor(f);
    final maxPerInvestor = f.maxPerInvestor;
    String? problem;
    if (amount != null && amount > 0) {
      if (!f.signFirst) {
        problem = contributionAmountProblem(amount, min: min, room: room);
      } else if (amount < min) {
        problem = 'Số tiền góp tối thiểu là ${formatVnd(min)}.';
      } else if (amount > max) {
        problem =
            maxPerInvestor != null && max == maxPerInvestor - _mineTotal
            ? '${ownLimitMessage(maxPerInvestor, _mineTotal)}.'
            : 'Lô chỉ còn nhận tối đa ${formatVnd(max)}.';
      }
    }
    final onlyWholeRemainder = !f.signFirst && room - min < min;

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text(
            'Số tiền góp',
            style: Theme.of(context).textTheme.titleMedium,
          ),
          Text(
            f.signFirst
                ? 'Giữ chỗ ${f.reservationMinutes} phút để ký hợp đồng và chuyển khoản. Quá hạn mà tiền chưa về thì chỗ được trả lại.'
                : onlyWholeRemainder
                ? 'Góp đủ ${formatVnd(room)} · Giữ chỗ ${f.reservationMinutes} phút'
                : 'Từ ${formatVnd(min)} đến ${formatVnd(max)} · Giữ chỗ ${f.reservationMinutes} phút',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          if (f.signFirst) ...[
            const SizedBox(height: 6),
            KeyValueList(
              rows: [
                ('Lô còn nhận', formatVnd(room)),
                ('Góp tối thiểu', formatVnd(min)),
                ('Bạn góp tối đa', formatVnd(max)),
              ],
            ),
          ],
          const SizedBox(height: 12),
          TextField(
            controller: _amountCtrl,
            enabled: fixed == null,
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
                    selected: amount == q,
                    onSelected: (_) => setState(() => _fillAmount(f, q)),
                  ),
              ],
            ),
          ],
          const SizedBox(height: 12),
          TextField(
            controller: _pctCtrl,
            enabled: fixed == null,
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
          if (blockedNote != null) ...[
            const SizedBox(height: 8),
            blockedNote,
          ],
          const SizedBox(height: 16),
          FilledButton(
            style: FilledButton.styleFrom(backgroundColor: palette.accent),
            onPressed:
                (amount == null ||
                    amount <= 0 ||
                    problem != null ||
                    blockedNote != null ||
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
              onPressed: () => _go(_Step.contract),
              child: const Text('Xem hợp đồng khoản đã góp'),
            ),
          ],
        ],
      ),
    );
  }
}
