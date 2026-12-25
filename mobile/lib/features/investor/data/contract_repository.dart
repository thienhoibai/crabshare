import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import 'portfolio_repository.dart' show requireInvestor;

/// Hợp đồng của một khoản góp của tôi. Lô ký trước trả sau: tôi ký, chuyển khoản, rồi người nuôi ký.
/// Lô cũ: bên nào ký trước cũng được.
class ContractSummary {
  const ContractSummary({
    required this.id,
    required this.contractNo,
    required this.status,
    required this.batchCode,
    required this.batchTitle,
    required this.amount,
    this.signingMethod = '',
    this.group,
    this.nextSigner,
    this.awaitingPayment = false,
    this.fullySignedAt,
  });
  final int id, amount;
  final String contractNo, status, signingMethod, batchCode, batchTitle;

  /// Nhóm do máy chủ chia: AwaitingMe (tới lượt tôi ký hoặc chuyển khoản), AwaitingOther, Done.
  /// null (không thuộc nhóm nào) thì tôi không có việc gì.
  final String? group;
  final String? nextSigner;

  /// Lô ký trước trả sau: tôi đã ký, việc tiếp theo là chuyển khoản.
  final bool awaitingPayment;
  final DateTime? fullySignedAt;

  /// Tới lượt tôi ký.
  bool get waitsForMe => group == 'AwaitingMe' && !awaitingPayment;

  /// Tới lượt tôi ký ở Lô ký trước trả sau. Ở Lô cũ, bản chưa ai ký không ghi người ký tiếp theo.
  bool get signsBeforePaying => waitsForMe && status == 'Draft' && nextSigner == 'Investor';

  /// Bản ký tay đang chờ Admin đối chiếu.
  bool get scanPending => signingMethod == 'OfflineUpload' && status != 'FullySigned' && status != 'Void';

  factory ContractSummary.fromJson(Json j) => ContractSummary(
    id: intOf(j, 'contractId'),
    contractNo: str(j, 'contractNo'),
    status: str(j, 'status'),
    batchCode: str(j, 'batchCode'),
    batchTitle: str(j, 'batchTitle'),
    amount: intOf(j, 'amount'),
    signingMethod: str(j, 'signingMethod'),
    group: strOrNull(j, 'group'),
    nextSigner: strOrNull(j, 'nextSigner'),
    awaitingPayment: boolOf(j, 'awaitingPayment'),
    fullySignedAt: dateOrNull(j, 'fullySignedAt'),
  );
}

abstract interface class ContractRepository {
  Future<List<ContractSummary>> mine();
}

class ApiContractRepository implements ContractRepository {
  ApiContractRepository(this._dio);
  final Dio _dio;

  @override
  Future<List<ContractSummary>> mine() async => [
    for (final c in await _dio.getList('/api/me/contracts')) ContractSummary.fromJson(c),
  ];
}

final contractRepositoryProvider = Provider<ContractRepository>((ref) => ApiContractRepository(ref.watch(dioProvider)));

final myContractsProvider = FutureProvider.autoDispose<List<ContractSummary>>((ref) {
  requireInvestor(ref);
  return ref.watch(contractRepositoryProvider).mine();
}, retry: (_, _) => null);
