import 'dart:convert';
import 'dart:typed_data';

import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:crabshare_mobile/features/operator/sourcing/sourcing_page.dart';
import 'package:crabshare_mobile/shared/status_labels.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

class _PayablesV2Adapter implements HttpClientAdapter {
  _PayablesV2Adapter(this.handler);

  final Object? Function(RequestOptions options) handler;

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    if (requestStream != null) await requestStream.drain<void>();
    final data = handler(options);
    if (data == null) {
      return ResponseBody.fromString(
        '{"title":"not_found"}',
        404,
        headers: {Headers.contentTypeHeader: ['application/json; charset=utf-8']},
      );
    }
    return ResponseBody.fromString(
      jsonEncode(data),
      200,
      headers: {Headers.contentTypeHeader: ['application/json; charset=utf-8']},
    );
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  setUpAll(loadAppFonts);

  test('BatchSupplierPayablesModel phân tích đầy đủ trường công nợ V2 và statusLabel ánh xạ Partial', () {
    final model = BatchSupplierPayablesModel.fromJson({
      'sourcingTermsVersion': 2,
      'payablePolicyVersion': 2,
      'dueDateStatus': 'Locked',
      'commonEffectiveDueDate': '2026-12-28',
      'seedBudgetVnd': 3000000,
      'netPayableVnd': 3200000,
      'operatorOverageVnd': 200000,
      'underBudgetVnd': 0,
      'isProvisional': false,
      'totalPrincipalVnd': 3200000,
      'totalVerifiedPaidVnd': 1000000,
      'totalPendingPaidVnd': 2000000,
      'totalRemainingVnd': 2200000,
      'totalReportableRemainingVnd': 200000,
      'overdueCount': 0,
      'canReportPayment': true,
      'blockedReason': null,
    });

    expect(model.payablePolicyVersion, 2);
    expect(model.dueDateStatus, 'Locked');
    expect(model.commonEffectiveDueDate, '2026-12-28');
    expect(model.totalVerifiedPaidVnd, 1000000);
    expect(model.totalPendingPaidVnd, 2000000);
    expect(model.totalReportableRemainingVnd, 200000);
    expect(model.overdueCount, 0);
    expect(model.canReportPayment, isTrue);

    expect(statusLabel('payable', 'Partial'), 'Đã trả một phần');
    expect(statusLabel('payable', 'PartiallyPaid'), 'Đã trả một phần');
  });

  testWidgets('SourcingPage hiện thẻ công nợ hợp nhất V2 khi đã báo trả đủ và vượt ngân sách', (tester) async {
    final adapter = _PayablesV2Adapter((req) {
      if (req.path == '/api/operators/me/batches/CS-CN10') {
        return {
          ...farmBatchJson(code: 'CS-CN10', status: 'Sourcing'),
          'sourcingPolicy': 'CreditA1',
          'sourcingTermsVersion': 2,
        };
      }
      if (req.path == '/api/batches/CS-CN10/holding') {
        return {
          'batchCode': 'CS-CN10', 'fundedQuantity': 40, 'boxed': 0, 'healthy': 0,
          'molting': 0, 'dead': 0, 'restocked': 0, 'allowRestock': false,
        };
      }
      if (req.path == '/api/batches/CS-CN10/procurement-orders') return <Map<String, dynamic>>[];
      if (req.path == '/api/batches/CS-CN10/goods-receipts') return <Map<String, dynamic>>[];
      if (req.path == '/api/batches/CS-CN10/remote-intake-quota') {
        return {
          'batchCode': 'CS-CN10',
          'fundedQuantity': 40,
          'eligible': false,
          'minOnSiteRequired': 32,
          'onSiteAccepted': 0,
          'minOnSitePct': 80,
          'maxPerReceipt': 4,
          'batchRemoteCap': 8,
          'remoteUsed': 0,
          'remoteRemaining': 0,
          'slaHours': 24,
        };
      }
      if (req.path == '/api/batches/CS-CN10/supplier-payables') {
        return {
          'batchCode': 'CS-CN10',
          'sourcingTermsVersion': 2,
          'payablePolicyVersion': 2,
          'dueDateStatus': 'Locked',
          'commonEffectiveDueDate': '2026-12-28',
          'seedBudgetVnd': 3000000,
          'netPayableVnd': 3200000,
          'operatorOverageVnd': 200000,
          'underBudgetVnd': 0,
          'isProvisional': false,
          'totalPrincipalVnd': 3200000,
          'totalVerifiedPaidVnd': 0,
          'totalPendingPaidVnd': 3200000,
          'totalRemainingVnd': 3200000,
          'totalReportableRemainingVnd': 0,
          'overdueCount': 0,
          'canReportPayment': false,
          'suppliers': <Map<String, dynamic>>[],
        };
      }
      return null;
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
          home: const SourcingPage(batchCode: 'CS-CN10'),
        ),
      ),
    );
    await tester.settle();

    expect(find.text('Công nợ nhà cung cấp'), findsOneWidget);
    expect(find.textContaining('Đã báo trả đủ'), findsOneWidget);
    expect(find.textContaining('chờ Admin kiểm tra'), findsOneWidget);
    expect(find.text('Hộ nuôi tự bù vượt ngân sách'), findsOneWidget);
    expect(find.text('2026-12-28'), findsOneWidget);
    expect(find.text('Chưa trả'), findsNothing);
  });
}
