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
    this.nextSigner,
    this.awaitingPayment = false,
    this.fullySignedAt,
  });
  final int id, amount;
  final String contractNo, status, batchCode, batchTitle;
  final String? nextSigner;

  /// Lô ký trước trả sau: tôi đã ký, việc tiếp theo là chuyển khoản.
  final bool awaitingPayment;
  final DateTime? fullySignedAt;

  /// Tôi chưa ký: chưa ai ký (Draft) hoặc người nuôi đã ký, chờ tôi.
  bool get waitsForMe => status == 'Draft' || (nextSigner == 'Investor' && status != 'Void');

  /// Lô ký trước trả sau và tôi chưa ký. Ở Lô cũ, bản chưa ai ký không ghi người ký tiếp theo.
  bool get signsBeforePaying => status == 'Draft' && nextSigner == 'Investor';

  factory ContractSummary.fromJson(Json j) => ContractSummary(
    id: intOf(j, 'contractId'),
    contractNo: str(j, 'contractNo'),
    status: str(j, 'status'),
    batchCode: str(j, 'batchCode'),
    batchTitle: str(j, 'batchTitle'),
    amount: intOf(j, 'amount'),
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
