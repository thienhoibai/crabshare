import 'package:dio/dio.dart';

import '../../../core/api/json.dart';
import 'customer_models.dart';

/// Các lệnh gọi API của khu khách hàng: đơn đặt trước, đặt hàng mới, ngoài bán kính, chuyến giao, nghiệm thu, khiếu nại, đánh giá.
abstract interface class CustomerRepository {
  Future<Paged<Preorder>> orders({int page = 1});
  Future<Preorder> order(String orderNo);
  Future<OrderDeliveries> deliveries(String orderNo);
  Future<Preorder> cancelOrder(String orderNo, {String? reason});
  Future<Shipment> confirmAcceptance(String shipmentNo);
  Future<Shipment> refuseDelivery(String shipmentNo, String reason);
  Future<Claim> createClaim(String orderNo, ClaimDraft draft);
  Future<Claim> claim(String claimNo);
  Future<Claim> replyClaim(String claimNo, {required bool agree});
  Future<OrderRating> rate(String orderNo, {required int stars, String? comment});
  Future<List<OpenBatch>> openBatches();

  Future<PreorderBatchAvailability> preorderSetup(String batchCode) =>
      throw UnimplementedError();
  Future<DeliveryAreaInfo> deliveryArea(String batchCode, int siteId) =>
      throw UnimplementedError();
  Future<List<DeliveryQuoteInfo>> deliveryQuotes(String batchCode) =>
      throw UnimplementedError();
  Future<DeliveryQuoteInfo> requestDeliveryQuote(Json body) =>
      throw UnimplementedError();
  Future<Preorder> createPreorder(Json body) => throw UnimplementedError();
  Future<Preorder> updateTranches(String orderNo, List<Json> tranches) =>
      throw UnimplementedError();
  Future<void> replyTrancheSchedule(int trancheId, String version, bool accept) =>
      throw UnimplementedError();
  Future<List<ResalePack>> resales() => throw UnimplementedError();
  Future<List<ResaleReceipt>> myResales() => throw UnimplementedError();
  Future<String> buyResale(String code, Json body) =>
      throw UnimplementedError();
}

String _enc(String value) => Uri.encodeComponent(value);

class ApiCustomerRepository implements CustomerRepository {
  ApiCustomerRepository(this.dio);
  final Dio dio;

  @override
  Future<Paged<Preorder>> orders({int page = 1}) async => Paged.fromJson(
    await dio.getJson('/api/preorders', query: {'page': page, 'pageSize': 100}),
    Preorder.fromJson,
  );

  @override
  Future<Preorder> order(String orderNo) async =>
      Preorder.fromJson(await dio.getJson('/api/preorders/${_enc(orderNo)}'));

  @override
  Future<OrderDeliveries> deliveries(String orderNo) async =>
      OrderDeliveries.fromJson(
        await dio.getJson('/api/preorders/${_enc(orderNo)}/deliveries'),
      );

  @override
  Future<Preorder> cancelOrder(String orderNo, {String? reason}) async {
    final text = reason?.trim() ?? '';
    return Preorder.fromJson(
      await dio.postJson(
        '/api/preorders/${_enc(orderNo)}/cancel',
        data: {'reason': text.isEmpty ? null : text},
      ),
    );
  }

  @override
  Future<Shipment> confirmAcceptance(String shipmentNo) async =>
      Shipment.fromJson(
        await dio.postJson(
          '/api/shipments/${_enc(shipmentNo)}/acceptance/confirm',
        ),
      );

  @override
  Future<Shipment> refuseDelivery(String shipmentNo, String reason) async =>
      Shipment.fromJson(
        await dio.postJson(
          '/api/shipments/${_enc(shipmentNo)}/acceptance/refuse',
          data: {'reason': reason.trim()},
        ),
      );

  @override
  Future<Claim> createClaim(String orderNo, ClaimDraft draft) async {
    final form = FormData.fromMap({
      'ShipmentNo': draft.shipmentNo,
      'SpecCode': draft.specCode,
      'ClaimType': draft.claimType,
      'IssueType': draft.issueType,
      if (draft.affectedCrabs != null) 'AffectedCrabs': '${draft.affectedCrabs}',
      if (draft.affectedKg != null) 'AffectedKg': draft.affectedKg!.toString(),
      'Description': draft.description.trim(),
      'Photo': MultipartFile.fromBytes(
        draft.photo.bytes,
        filename: 'photo.jpg',
        contentType: DioMediaType.parse(draft.photo.contentType),
      ),
    });
    return Claim.fromJson(
      await dio.postJson('/api/preorders/${_enc(orderNo)}/claims', data: form),
    );
  }

  @override
  Future<Claim> claim(String claimNo) async =>
      Claim.fromJson(await dio.getJson('/api/claims/${_enc(claimNo)}'));

  @override
  Future<Claim> replyClaim(String claimNo, {required bool agree}) async =>
      Claim.fromJson(
        await dio.postJson(
          '/api/claims/${_enc(claimNo)}/customer-reply',
          data: {'agree': agree},
        ),
      );

  @override
  Future<OrderRating> rate(
    String orderNo, {
    required int stars,
    String? comment,
  }) async {
    final text = comment?.trim() ?? '';
    return OrderRating.fromJson(
      await dio.postJson(
        '/api/preorders/${_enc(orderNo)}/rating',
        data: {'stars': stars, 'comment': text.isEmpty ? null : text},
      ),
    );
  }

  @override
  Future<List<OpenBatch>> openBatches() async {
    final page = await dio.getJson(
      '/api/batches',
      query: {'scope': 'open', 'pageSize': 60},
    );
    return [for (final b in asJsonList(page['items'])) OpenBatch.fromJson(b)];
  }

  @override
  Future<PreorderBatchAvailability> preorderSetup(String batchCode) async {
    final batch = await dio.getJson('/api/batches/${_enc(batchCode)}');
    final avail = await dio.getJson(
      '/api/batches/${_enc(batchCode)}/availability',
    );
    return PreorderBatchAvailability.fromJson({
      ...avail,
      'title': batch['title'],
      'crabType': batch['crabType'],
      'expectedReceiptDate': batch['expectedReceiptDate'],
      'deliveryRadiusKm': batch['deliveryRadiusKm'],
    });
  }

  @override
  Future<DeliveryAreaInfo> deliveryArea(String batchCode, int siteId) async =>
      DeliveryAreaInfo.fromJson(
        await dio.getJson(
          '/api/batches/${_enc(batchCode)}/delivery-area',
          query: {'siteId': siteId},
        ),
      );

  @override
  Future<List<DeliveryQuoteInfo>> deliveryQuotes(String batchCode) async => [
    for (final q in await dio.getList(
      '/api/preorders/delivery-quotes',
      query: {'batchCode': batchCode},
    ))
      DeliveryQuoteInfo.fromJson(q),
  ];

  @override
  Future<DeliveryQuoteInfo> requestDeliveryQuote(Json body) async =>
      DeliveryQuoteInfo.fromJson(
        await dio.postJson('/api/preorders/delivery-quotes', data: body),
      );

  @override
  Future<Preorder> createPreorder(Json body) async =>
      Preorder.fromJson(await dio.postJson('/api/preorders', data: body));

  @override
  Future<Preorder> updateTranches(String orderNo, List<Json> tranches) async =>
      Preorder.fromJson(
        await dio.putJson(
          '/api/preorders/${_enc(orderNo)}/tranches',
          data: {'tranches': tranches},
        ),
      );

  @override
  Future<void> replyTrancheSchedule(
    int trancheId,
    String version,
    bool accept,
  ) =>
      dio.post<void>(
        '/api/delivery-tranches/$trancheId/schedule/reply',
        data: {'version': version, 'accept': accept},
      );

  @override
  Future<List<ResalePack>> resales() async => [
    for (final r in await dio.getList('/api/customer/resales'))
      ResalePack.fromJson(r),
  ];

  @override
  Future<List<ResaleReceipt>> myResales() async => [
    for (final r in await dio.getList('/api/customer/resales/mine'))
      ResaleReceipt.fromJson(r),
  ];

  @override
  Future<String> buyResale(String code, Json body) async {
    final res = await dio.postJson('/api/customer/resales/${_enc(code)}', data: body);
    return str(res, 'orderNo');
  }
}

String claimPhotoPath(String claimNo) => '/api/claims/${_enc(claimNo)}/photo';
