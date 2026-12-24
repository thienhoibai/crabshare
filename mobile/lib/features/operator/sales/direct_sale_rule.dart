import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Lô đang ở giai đoạn được lập đơn bán trực tiếp.
const directSellingStatuses = {'Selling', 'Liquidating'};

/// Lý do còn thiếu để bán phần dư, hoặc null nếu đã được bán phần dư.
/// Phần dư chỉ bán khi Lô đang thanh lý, hoặc bên cam kết đã từ chối đơn thu mua cuối
/// và (với Lô P) nhà đầu tư đã biểu quyết cho bán.
String? surplusBlockedReason({
  required BatchDetailModel batch,
  required List<DirectSaleItem> sales,
  required bool surplusVotePassed,
}) {
  if (batch.status == 'Liquidating') return null;
  final finalDeclined = sales.any((o) => o.isFinalOrder && o.status == 'Cancelled');
  if (!finalDeclined) return 'Bên cam kết chưa từ chối';
  if (batch.batchMode == 'P' && !surplusVotePassed) return 'Cần biểu quyết thông qua';
  return null;
}

/// Được lập đơn có hoá đơn: có cua loại 2, cua của đơn khách bỏ cọc, hoặc phần dư đã được bán.
bool canInvoiceSale({
  required BatchDetailModel batch,
  required List<SellableCrabItem> crabs,
  required List<DirectSaleItem> sales,
  required bool hasForfeited,
  required bool surplusVotePassed,
}) =>
    directSellingStatuses.contains(batch.status) &&
    crabs.isNotEmpty &&
    (crabs.any((c) => c.isSubstandard) ||
        hasForfeited ||
        surplusBlockedReason(batch: batch, sales: sales, surplusVotePassed: surplusVotePassed) == null);

/// Được gửi đơn thu mua cuối cho bên cam kết bao tiêu.
bool canFinalOrder({
  required BatchDetailModel batch,
  required List<SellableCrabItem> crabs,
  required List<DirectSaleItem> sales,
}) =>
    batch.status == 'Selling' &&
    batch.offtakeBuyerPartyId != null &&
    !sales.any((o) => o.isFinalOrder) &&
    crabs.isNotEmpty;

/// Lô có việc gì ở màn Bán trực tiếp không, cùng luật với mục "Bán có hoá đơn" trên web:
/// lập được đơn có hoá đơn, gửi được đơn thu mua cuối, hoặc đã từng có đơn bán trực tiếp.
/// Bình thường khách tự đặt trên trang mua sỉ nên màn này không cần hiện.
final directSaleUsefulProvider = FutureProvider.autoDispose.family<bool, String>((ref, code) async {
  final repo = ref.read(operatorExtendedRepositoryProvider);
  final (batch, crabs, sales, preorders, decisions) = await (
    repo.batchDetail(code),
    repo.sellableCrabs(code),
    repo.directSales(code),
    repo.preorders(batchCode: code, pageSize: 100),
    repo.decisions(code).catchError((_) => const <OperatorDecisionItem>[]),
  ).wait;
  if (sales.isNotEmpty) return true;
  return canFinalOrder(batch: batch, crabs: crabs, sales: sales) ||
      canInvoiceSale(
        batch: batch,
        crabs: crabs,
        sales: sales,
        hasForfeited: preorders.items.any((o) => o.status == 'Forfeited'),
        surplusVotePassed: decisions.any((d) => d.kind == 'SurplusSale' && d.status == 'Passed'),
      );
});
