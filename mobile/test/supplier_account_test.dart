import 'dart:convert';
import 'dart:typed_data';

import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/operator/batches/supplier_account_sheet.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

class _RecordingAdapter implements HttpClientAdapter {
  final requests = <RequestOptions>[];

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    if (requestStream != null) await requestStream.drain<void>();
    requests.add(options);
    return ResponseBody.fromString(
      jsonEncode({
        'partyId': 10,
        'supplierName': 'Vựa cua Năm Căn',
        'verified': null,
        'proposed': {'bankCode': 'VCB', 'accountNo': '••••6789', 'accountHolderName': 'VUA CUA NAM CAN', 'state': 'Pending'},
      }),
      200,
      headers: {Headers.contentTypeHeader: ['application/json; charset=utf-8']},
    );
  }

  @override
  void close({bool force = false}) {}
}

void main() {
  setUpAll(loadAppFonts);

  test('tài khoản nhà cung cấp: đã khai hoặc đã xác minh thì gửi duyệt được, bị từ chối thì không', () {
    SupplierAccountModel read(Map<String, dynamic>? verified, Map<String, dynamic>? proposed) =>
        SupplierAccountModel.fromJson({'supplierName': 'Vựa cua Năm Căn', 'verified': verified, 'proposed': proposed});
    Map<String, dynamic> account(String state) => {'bankCode': 'VCB', 'accountNo': '••••6789', 'state': state, 'reviewNote': 'Sai số'};

    expect(read(null, null).ready, isFalse);
    expect(read(null, account('Pending')).ready, isTrue);
    expect(read(null, account('Rejected')).ready, isFalse);
    expect(read(account('Verified'), null).ready, isTrue);
    // Đang có tài khoản đã xác minh thì bản khai mới bị từ chối không chặn gửi duyệt.
    expect(read(account('Verified'), account('Rejected')).ready, isTrue);
    expect(read(null, account('Pending')).line, 'VCB · ••••6789');
  });

  test('đợt 1 của Lô trả thẳng chỉ tính phần về hộ nuôi', () {
    final base = {
      'trancheId': 1, 'batchCode': 'CS-P1', 'batchTitle': 'Lô', 'trancheNo': 1, 'plannedAmount': 2544000,
      'status': 'Planned', 'canRequest': false, 'milestoneKind': 'Receipt', 'milestoneName': 'Đợt 1',
    };
    final direct = MilestoneTrancheItem.fromJson({...base, 'paysSupplierDirectly': true, 'operatorAmount': 294000});
    expect(direct.operatorAmount, 294000);
    expect(direct.displayName, 'Đợt 1 · Thức ăn, điện nước đầu vụ');
    final legacy = MilestoneTrancheItem.fromJson(base);
    expect(legacy.operatorAmount, 2544000);
    expect(legacy.displayName, 'Đợt 1');
  });

  testWidgets('khai tài khoản nhà cung cấp gửi đúng ngân hàng, số và tên', (tester) async {
    final adapter = _RecordingAdapter();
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
          home: const Scaffold(body: SupplierAccountSheet(batchCode: 'CS-P1', supplierName: 'Vựa cua Năm Căn')),
        ),
      ),
    );
    await tester.settle();

    await tester.tap(find.text('Lưu tài khoản'));
    await tester.settle();
    expect(find.text('Vui lòng chọn ngân hàng.'), findsOneWidget);
    expect(adapter.requests, isEmpty);

    await tester.tap(find.byType(DropdownButtonFormField<String>));
    await tester.settle();
    await tester.tap(find.text('VCB — Vietcombank').last);
    await tester.settle();
    await tester.enterText(find.byType(TextFormField).first, '0071000456789');
    await tester.tap(find.text('Lưu tài khoản'));
    await tester.settle();

    final sent = adapter.requests.single;
    expect(sent.method, 'PUT');
    expect(sent.path, '/api/batches/CS-P1/supplier-account');
    expect(sent.data, {'bankCode': 'VCB', 'accountNo': '0071000456789', 'accountHolderName': 'Vựa cua Năm Căn'});
    expect(tester.takeException(), isNull);
  });
}
