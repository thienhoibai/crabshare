import 'dart:convert';
import 'dart:typed_data';

import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:crabshare_mobile/features/operator/sourcing/sourcing_page.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

class _V2HttpAdapter implements HttpClientAdapter {
  _V2HttpAdapter(this.handlers);

  final Object? Function(RequestOptions options) handlers;
  final List<(String method, String path, Object? data)> sent = [];

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    if (requestStream != null) await requestStream.drain<void>();
    sent.add((options.method, options.path, options.data));
    final payload = handlers(options);
    return ResponseBody.fromString(
      jsonEncode(payload),
      options.method == 'POST' ? 201 : 200,
      headers: {
        Headers.contentTypeHeader: ['application/json; charset=utf-8'],
      },
    );
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  setUpAll(loadAppFonts);

  test('phân tích JSON SourcingConfirmPreviewModel và BatchSupplierPayablesModel', () {
    final preview = SourcingConfirmPreviewModel.fromJson({
      'termsVersion': 3,
      'sourcingTermsVersion': 2,
      'supplierPartyId': 12,
      'supplierName': 'Vựa Năm Căn A',
      'supplierVerificationStatus': 'Verified',
      'fundedQuantity': 40,
      'inputWeightBracketId': '350-450',
      'minWeightG': 350,
      'maxWeightG': 450,
      'representativeWeightG': 400,
      'pricePerKgVnd': 250000,
      'estimatedWeightKg': 16.0,
      'seedBudgetVnd': 4000000,
      'replacementWindowHours': 24,
      'creditDays': 7,
      'expectedDeliveryDate': '2026-12-20',
      'priceValidUntil': '2026-12-25',
      'canConfirm': true,
    });
    expect(preview.termsVersion, 3);
    expect(preview.sourcingTermsVersion, 2);
    expect(preview.supplierName, 'Vựa Năm Căn A');
    expect(preview.fundedQuantity, 40);
    expect(preview.seedBudgetVnd, 4000000);
    expect(preview.canConfirm, isTrue);

    final payables = BatchSupplierPayablesModel.fromJson({
      'sourcingTermsVersion': 2,
      'seedBudgetVnd': 4000000,
      'netPayableVnd': 4200000,
      'operatorOverageVnd': 200000,
      'underBudgetVnd': 0,
      'isProvisional': true,
      'totalPrincipalVnd': 4200000,
      'totalRemainingVnd': 4200000,
    });
    expect(payables.sourcingTermsVersion, 2);
    expect(payables.seedBudgetVnd, 4000000);
    expect(payables.netPayableVnd, 4200000);
    expect(payables.operatorOverageVnd, 200000);
    expect(payables.underBudgetVnd, 0);
    expect(payables.isProvisional, isTrue);
  });

  testWidgets('SourcingPage Lô V2 hiện PO chờ lịch và thẻ Xác nhận lịch giao cua không nhập liệu, ẩn nút + Lập đơn', (tester) async {
    var orders = <Map<String, dynamic>>[
      {
        'poId': 901,
        'poNo': 'PO2612V201',
        'batchCode': 'CS-V2',
        'supplierPartyId': 12,
        'supplierName': 'Vựa Năm Căn A',
        'orderedOn': '2026-12-16',
        'agreedSpec': 'FatteningMudCrab · 350–450 g/con',
        'quantity': 40,
        'unitPrice': 250000,
        'plannedUnitPrice': 250000,
        'creditDays': 7,
        'status': 'AwaitingSchedule',
        'sourcingTermsVersion': 2,
        'minWeightG': 350,
        'maxWeightG': 450,
        'receivedCount': 0,
        'pendingCount': 0,
        'shortageCount': 0,
        'scheduleVersion': 0,
        'availableToReceiveCount': 40,
      },
    ];
    final adapter = _V2HttpAdapter((req) {
      final path = req.path;
      if (path == '/api/operators/me/batches/CS-V2') {
        return {
          ...farmBatchJson(code: 'CS-V2', status: 'Sourcing'),
          'sourcingPolicy': 'CreditA1',
          'sourcingTermsVersion': 2,
        };
      }
      if (path == '/api/batches/CS-V2/holding') {
        return {
          'batchCode': 'CS-V2',
          'fundedQuantity': 40,
          'boxed': 0,
          'healthy': 0,
          'molting': 0,
          'dead': 0,
          'restocked': 0,
          'allowRestock': false,
        };
      }
      if (path == '/api/batches/CS-V2/procurement-orders') return orders;
      if (path == '/api/batches/CS-V2/goods-receipts') return <Map<String, dynamic>>[];
      if (path == '/api/batches/CS-V2/remote-intake-quota') {
        return {
          'batchCode': 'CS-V2',
          'fundedQuantity': 40,
          'onsiteAccepted': 0,
          'minOnsiteRequired': 32,
          'eligible': false,
          'batchRemoteCap': 4,
          'remoteUsedOrOpen': 0,
          'remoteRemaining': 4,
          'slaHours': 24,
        };
      }
      if (path == '/api/batches/CS-V2/sourcing-preview') {
        return {
          'termsVersion': 2,
          'sourcingTermsVersion': 2,
          'supplierPartyId': 12,
          'supplierName': 'Vựa Năm Căn A',
          'supplierVerificationStatus': 'Verified',
          'fundedQuantity': 40,
          'inputWeightBracketId': '350-450',
          'minWeightG': 350,
          'maxWeightG': 450,
          'representativeWeightG': 400,
          'pricePerKgVnd': 250000,
          'estimatedWeightKg': 16.0,
          'seedBudgetVnd': 4000000,
          'replacementWindowHours': 24,
          'creditDays': 7,
          'expectedDeliveryDate': '2026-12-20',
          'priceValidUntil': '2026-12-25',
          'canConfirm': false,
          'canConfirmDeliverySchedule': true,
          'existingPoNo': 'PO2612V201',
          'existingPoStatus': 'AwaitingSchedule',
          'scheduleVersion': 0,
          'receivingSiteId': 51,
          'receivingSiteName': 'Trại V2 Năm Căn',
          'receivingSiteAddress': 'Ấp 2, Năm Căn',
          'availableSlots': [
            {'slotCode': 'S08_10', 'label': '08:00–10:00', 'available': true},
            {'slotCode': 'S14_16', 'label': '14:00–16:00', 'available': true},
          ],
          'recommendedSlotCode': 'S08_10',
        };
      }
      if (path == '/api/batches/CS-V2/supplier-payables') {
        return {
          'sourcingTermsVersion': 2,
          'seedBudgetVnd': 4000000,
          'netPayableVnd': 0,
          'operatorOverageVnd': 0,
          'underBudgetVnd': 0,
          'isProvisional': false,
          'totalPrincipalVnd': 0,
          'totalRemainingVnd': 0,
        };
      }
      if (req.method == 'POST' && path == '/api/procurement-orders/PO2612V201/schedule') {
        final created = {
          'poId': 901,
          'poNo': 'PO2612V201',
          'batchCode': 'CS-V2',
          'supplierPartyId': 12,
          'supplierName': 'Vựa Năm Căn A',
          'orderedOn': '2026-12-16',
          'agreedSpec': 'FatteningMudCrab · 350–450 g/con',
          'quantity': 40,
          'unitPrice': 250000,
          'plannedUnitPrice': 250000,
          'creditDays': 7,
          'status': 'Ordered',
          'sourcingTermsVersion': 2,
          'minWeightG': 350,
          'maxWeightG': 450,
          'receivedCount': 0,
          'pendingCount': 0,
          'shortageCount': 0,
          'availableToReceiveCount': 40,
          'scheduledDate': '2026-12-20',
          'scheduledSlotCode': 'S14_16',
          'scheduledSlotLabel': '14:00–16:00',
          'scheduleVersion': 1,
          'scheduleStatus': 'Confirmed',
          'schedulePurpose': 'Initial',
          'scheduledQcResponseStatus': 'Accepted',
        };
        orders = [created];
        return created;
      }
      if (req.method == 'POST' && path == '/api/procurement-orders/PO2612V201/receipts') {
        return {
          'receiptNo': 'GR2612V201',
          'poNo': 'PO2612V201',
          'lotCode': 'LN2612V201',
          'originRegion': 'Năm Căn, Cà Mau',
          'harvestedOn': '2026-12-19',
          'declaredSpecies': 'Scylla paramamosain',
          'declaredCount': 40,
          'declaredWeightKg': null,
          'acceptedCount': 0,
          'rejectedCount': 0,
          'acceptedWeightG': 0,
          'status': 'Inspecting',
          'inspectionMode': 'OnSite',
        };
      }
      return <String, dynamic>{};
    });

    final dio = Dio(BaseOptions(baseUrl: 'http://test.local'))..httpClientAdapter = adapter;

    await tester.pumpWidget(
      ProviderScope(
        retry: (_, _) => null,
        overrides: [
          sessionProvider.overrideWith(() => SessionController(operatorSession)),
          dioProvider.overrideWithValue(dio),
        ],
        child: MaterialApp(
          theme: buildAppTheme(),
          home: const SourcingPage(batchCode: 'CS-V2'),
        ),
      ),
    );
    await tester.settle();

    expect(find.text('Lịch giao cua nguồn · PO2612V201'), findsOneWidget);
    expect(find.text('Vựa Năm Căn A'), findsWidgets);
    expect(find.text('08:00–10:00'), findsOneWidget);
    expect(find.text('Xác nhận lịch giao cua'), findsOneWidget);
    expect(find.text('Xác nhận mua'), findsNothing);
    expect(find.text('Lập đơn'), findsNothing);
    expect(find.byType(TextField), findsNothing);

    await tester.ensureVisible(find.text('14:00–16:00'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('14:00–16:00'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Xác nhận lịch giao cua'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Xác nhận lịch giao cua'));
    await tester.settle();

    final schedCalls = adapter.sent.where((c) => c.$1 == 'POST' && c.$2 == '/api/procurement-orders/PO2612V201/schedule').toList();
    expect(schedCalls, hasLength(1));
    expect((schedCalls.single.$3 as Map)['expectedScheduleVersion'], 0);
    expect((schedCalls.single.$3 as Map)['scheduledSlotCode'], 'S14_16');
    expect(find.textContaining('PO2612V201'), findsWidgets);

    // Mở bottom sheet Nhận lô nguồn V2: chỉ có 3 trường, ngày thu trống mặc định, không đòi kg
    await tester.ensureVisible(find.text('Nhận lô nguồn'));
    await tester.tap(find.text('Nhận lô nguồn'));
    await tester.pumpAndSettle();

    expect(find.text('Vùng thu hoạch *'), findsOneWidget);
    expect(find.text('Số con thực giao *'), findsOneWidget);
    expect(find.text('Ngày thu hoạch (YYYY-MM-DD) *'), findsOneWidget);
    expect(find.text('Khối lượng'), findsNothing);

    await tester.enterText(find.widgetWithText(TextField, 'Vùng thu hoạch *'), 'Năm Căn, Cà Mau');
    await tester.enterText(find.widgetWithText(TextField, 'Số con thực giao *'), '40');
    await tester.enterText(find.widgetWithText(TextField, 'Ngày thu hoạch (YYYY-MM-DD) *'), '2026-12-19');
    await tester.pump();

    await tester.ensureVisible(find.text('Lập phiếu nhận'));
    await tester.tap(find.text('Lập phiếu nhận'));
    await tester.settle();

    final grCalls = adapter.sent.where((c) => c.$1 == 'POST' && c.$2 == '/api/procurement-orders/PO2612V201/receipts').toList();
    expect(grCalls, hasLength(1));
    final grBody = grCalls.single.$3 as Map;
    expect(grBody.containsKey('declaredWeightKg'), isFalse);
    expect(grBody['inspectionMode'], 'OnSite');
    expect(grBody['idempotencyKey'], isNotEmpty);
    expect(tester.takeException(), isNull);
  });

  testWidgets('SourcingPage Lô V2 đổi lịch Confirmed gửi expectedScheduleVersion + reasonCode + retry-assign', (tester) async {
    final orders = [
      {
        'poId': 902,
        'poNo': 'PO2612V202',
        'batchCode': 'CS-V2-R',
        'supplierPartyId': 12,
        'supplierName': 'Vựa Năm Căn A',
        'orderedOn': '2026-12-16',
        'agreedSpec': 'FatteningMudCrab · 350–450 g/con',
        'quantity': 40,
        'unitPrice': 250000,
        'plannedUnitPrice': 250000,
        'creditDays': 7,
        'status': 'Ordered',
        'sourcingTermsVersion': 2,
        'minWeightG': 350,
        'maxWeightG': 450,
        'receivedCount': 0,
        'pendingCount': 0,
        'shortageCount': 0,
        'availableToReceiveCount': 40,
        'scheduledDate': '2026-12-20',
        'scheduledSlotCode': 'S08_10',
        'scheduledSlotLabel': '08:00–10:00',
        'scheduleVersion': 3,
        'scheduleStatus': 'Confirmed',
        'schedulePurpose': 'Initial',
        'scheduledQcResponseStatus': 'Accepted',
      },
    ];
    final sentHeaders = <Map<String, dynamic>>[];
    final adapter = _V2HttpAdapter((req) {
      sentHeaders.add(Map<String, dynamic>.from(req.headers));
      final path = req.path;
      if (path == '/api/operators/me/batches/CS-V2-R') {
        return {
          ...farmBatchJson(code: 'CS-V2-R', status: 'Sourcing'),
          'sourcingPolicy': 'CreditA1',
          'sourcingTermsVersion': 2,
        };
      }
      if (path == '/api/batches/CS-V2-R/holding') {
        return {'batchCode': 'CS-V2-R', 'fundedQuantity': 40, 'boxed': 0, 'healthy': 0, 'molting': 0, 'dead': 0, 'restocked': 0, 'allowRestock': false};
      }
      if (path == '/api/batches/CS-V2-R/procurement-orders') return orders;
      if (path == '/api/batches/CS-V2-R/goods-receipts') return <Map<String, dynamic>>[];
      if (path == '/api/batches/CS-V2-R/remote-intake-quota') {
        return {'batchCode': 'CS-V2-R', 'fundedQuantity': 40, 'onsiteAccepted': 0, 'minOnsiteRequired': 32, 'eligible': false, 'batchRemoteCap': 4, 'remoteUsedOrOpen': 0, 'remoteRemaining': 4, 'slaHours': 24};
      }
      if (path == '/api/batches/CS-V2-R/sourcing-preview') return null;
      if (path == '/api/batches/CS-V2-R/supplier-payables') {
        return {'sourcingTermsVersion': 2, 'seedBudgetVnd': 4000000, 'netPayableVnd': 0, 'operatorOverageVnd': 0, 'underBudgetVnd': 0, 'isProvisional': false, 'totalPrincipalVnd': 0, 'totalRemainingVnd': 0};
      }
      if (path == '/api/procurement-orders/PO2612V202/schedule-slots') {
        return {
          'date': '2026-12-20',
          'slots': [
            {'slotCode': 'S08_10', 'label': '08:00–10:00', 'available': false, 'unavailableReason': 'Khung giờ đã hết QC trống'},
            {'slotCode': 'S14_16', 'label': '14:00–16:00', 'available': true},
          ],
          'recommendedSlotCode': 'S14_16',
        };
      }
      if (req.method == 'POST' && path == '/api/procurement-orders/PO2612V202/schedule') {
        return {
          ...orders[0],
          'pendingScheduleDate': '2026-12-20',
          'pendingScheduleSlotCode': 'S14_16',
          'pendingScheduleSlotLabel': '14:00–16:00',
          'pendingScheduleStatus': 'Pending',
        };
      }
      return <String, dynamic>{};
    });

    final dio = Dio(BaseOptions(baseUrl: 'http://test.local'))..httpClientAdapter = adapter;
    await tester.pumpWidget(
      ProviderScope(
        retry: (_, _) => null,
        overrides: [
          sessionProvider.overrideWith(() => SessionController(operatorSession)),
          dioProvider.overrideWithValue(dio),
        ],
        child: MaterialApp(theme: buildAppTheme(), home: const SourcingPage(batchCode: 'CS-V2-R')),
      ),
    );
    await tester.settle();

    await tester.ensureVisible(find.text('Đặt / Đổi lịch QC'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Đặt / Đổi lịch QC'));
    await tester.pumpAndSettle();

    expect(find.textContaining('hết QC trống'), findsOneWidget);
    expect(find.textContaining('không còn khả dụng'), findsOneWidget);

    await tester.ensureVisible(find.text('14:00–16:00'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('14:00–16:00'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.byType(DropdownButtonFormField<String>));
    await tester.pumpAndSettle();
    await tester.tap(find.byType(DropdownButtonFormField<String>));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Xe vận chuyển giao trễ').last);
    await tester.pumpAndSettle();

    await tester.ensureVisible(find.text('Gửi đề nghị đổi lịch'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Gửi đề nghị đổi lịch'));
    await tester.settle();

    final schedCalls = adapter.sent.where((c) => c.$1 == 'POST' && c.$2 == '/api/procurement-orders/PO2612V202/schedule').toList();
    expect(schedCalls, hasLength(1));
    final body = schedCalls.single.$3 as Map;
    expect(body['scheduledSlotCode'], 'S14_16');
    expect(body['expectedScheduleVersion'], 3);
    expect(body['reasonCode'], 'TransportDelayed');
    expect(tester.takeException(), isNull);
  });
}
