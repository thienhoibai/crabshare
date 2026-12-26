import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/format/lots.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../data/batch_repository.dart' show optional;
import '../data/contract_repository.dart';
import '../data/decision_repository.dart';
import '../data/portfolio_repository.dart';
import '../data/settlement_repository.dart';
import '../kyc/kyc_repository.dart';
import '../widgets/investor_ui.dart';

/// `hold` là khoản đang giữ chỗ có việc khác chuyển khoản: mở luồng góp vốn, ở đó máy chủ cho biết bước đang dở.
enum TodoKind { kyc, payment, hold, contract, vote, settlement }

/// Một việc nhà đầu tư cần làm tiếp, hiện ở đầu màn Trang chủ.
class InvestorTodo {
  const InvestorTodo(this.kind, this.title, this.sub, {this.batchCode, this.settlementId});
  final TodoKind kind;
  final String title, sub;
  final String? batchCode;
  final int? settlementId;
}

/// Bước tiếp theo của một khoản đang giữ chỗ; null khi chỉ còn chờ người nuôi, hoặc việc của tôi là hợp đồng đã có dòng riêng.
/// [open] là hợp đồng chưa đủ chữ ký của tôi ở cùng Lô.
InvestorTodo? _heldTodo(MyContribution c, Iterable<ContractSummary> open) {
  final amount = formatVnd(c.amount);
  InvestorTodo todo(TodoKind kind, String title, String sub) => InvestorTodo(kind, title, sub, batchCode: c.batchCode);
  if (c.canWithdraw) {
    return todo(TodoKind.hold, 'Hợp đồng chưa đủ chữ ký sau 24 giờ, ${lotLabel(c.batchTitle)}', '$amount, bạn rút lại được và được hoàn đủ 100%');
  }
  if (c.paid) {
    if (c.investorSigned == true || open.isNotEmpty) return null;
    return todo(TodoKind.hold, 'Ký hợp đồng ${lotLabel(c.batchTitle)}', 'Đã nhận $amount');
  }
  final until = '$amount · giữ chỗ tới ${dateTimeText(c.expiresAt)}';
  // Bản ký tay đang chờ Admin đối chiếu: không mời ký, cũng chưa mời chuyển khoản.
  if (open.any((k) => k.scanPending)) {
    return todo(TodoKind.hold, 'Tiếp tục góp vốn ${lotLabel(c.batchTitle)}', until);
  }
  // Lô ký trước trả sau thì ký rồi mới chuyển khoản; Lô cũ và máy chủ bản cũ chuyển khoản được ngay.
  if (c.investorSigned != false || open.any((k) => k.waitsForMe && !k.signsBeforePaying)) {
    return todo(TodoKind.payment, 'Chuyển khoản cho ${lotLabel(c.batchTitle)}', until);
  }
  if (open.any((k) => k.signsBeforePaying)) {
    return todo(TodoKind.hold, 'Ký hợp đồng rồi chuyển khoản, ${lotLabel(c.batchTitle)}', until);
  }
  return todo(TodoKind.hold, 'Tiếp tục góp vốn ${lotLabel(c.batchTitle)}', until);
}

/// Việc cần làm: xác minh danh tính, bước tiếp theo của khoản đang giữ chỗ, ký hợp đồng tới lượt,
/// biểu quyết đang mở, bảng quyết toán còn hạn góp ý. Nguồn nào lỗi thì bỏ qua nguồn đó.
final investorTodosProvider = FutureProvider.autoDispose<List<InvestorTodo>>((ref) async {
  ref.watch(voteRevisionProvider);
  final decisionRepo = ref.watch(decisionRepositoryProvider);
  final kycFuture = optional(ref.watch(kycDetailsProvider.future));
  final contributionsFuture = optional(ref.watch(myContributionsProvider.future));
  final contractsFuture = optional(ref.watch(myContractsProvider.future));
  final settlementsFuture = optional(ref.watch(mySettlementsProvider.future));
  final items = await ref.watch(portfolioProvider.future);

  final decisionLists = await Future.wait([
    for (final p in items)
      if (p.frozen) optional(decisionRepo.list(p.batch.code)),
  ]);
  final kyc = await kycFuture;
  final contributions = await contributionsFuture;
  final contracts = await contractsFuture ?? const <ContractSummary>[];
  final settlements = await settlementsFuture ?? const <SettlementSummary>[];
  // Các Lô tôi đang giữ chỗ mà chưa trả tiền.
  final unpaid = {
    for (final c in contributions ?? const <MyContribution>[])
      if (c.isHeld() && !c.paid) c.batchCode,
  };

  return [
    if (kyc != null && kyc.status != KycStatus.verified)
      const InvestorTodo(TodoKind.kyc, 'Xác minh danh tính', 'Cần có trước khi góp vốn')
    else if (kyc != null && kyc.needsIdNumber)
      const InvestorTodo(TodoKind.kyc, 'Xác minh danh tính', 'Cần xác minh lại một lần để góp vốn vào Lô mới.'),
    for (final c in contributions ?? const <MyContribution>[])
      if (c.isHeld())
        ?_heldTodo(c, contracts.where((k) => k.batchCode == c.batchCode && k.status != 'FullySigned' && k.status != 'Void')),
    // Hợp đồng phải ký trước khi trả tiền đã có dòng của khoản đang giữ chỗ ở trên.
    for (final c in contracts)
      if (c.waitsForMe && !(c.signsBeforePaying && unpaid.contains(c.batchCode))) InvestorTodo(TodoKind.contract, 'Ký hợp đồng ${c.contractNo}', '${lotLabel(c.batchTitle)} · ${formatVnd(c.amount)}'),
    for (final list in decisionLists)
      for (final d in list ?? const <Decision>[])
        if (d.canVote)
          InvestorTodo(
            TodoKind.vote,
            'Biểu quyết: ${statusLabel('decisionKind', d.kind)}',
            'Lô ${d.batchCode} · hạn ${dateTimeText(d.closesAt)}',
            batchCode: d.batchCode,
          ),
    for (final s in settlements)
      if (s.feedbackOpen)
        InvestorTodo(
          TodoKind.settlement,
          'Xem bảng quyết toán Lô ${s.batchCode}',
          s.feedbackDeadline == null ? 'Đang lấy góp ý' : 'Góp ý tới ${dateTimeText(s.feedbackDeadline!)}',
          settlementId: s.id,
        ),
  ];
}, retry: (_, _) => null);
