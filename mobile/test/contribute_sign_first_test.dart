import 'package:crabshare_mobile/app/routes.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/investor/contracts/contracts_page.dart';
import 'package:crabshare_mobile/features/investor/contribute/contribute_page.dart';
import 'package:crabshare_mobile/features/investor/contribute/sign_first_steps.dart';
import 'package:crabshare_mobile/features/investor/home/investor_todos.dart';
import 'package:crabshare_mobile/features/operator/finance/operator_contracts_page.dart';
import 'package:crabshare_mobile/shared/widgets/vietqr_sheet.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/discovery_fakes.dart';
import 'helpers/investor_fixtures.dart';
import 'helpers/operator_core_fixtures.dart' show loadAppFonts;

/// Lô ký trước trả sau (`signFirst`): bước đang mở suy từ dữ liệu máy chủ, mỗi người có mức góp riêng.
/// Lô cũ (máy chủ không trả `signFirst`) giữ nguyên luồng tiền và chữ ký song song.
const _code = 'CS-F1';

/// Tên Lô trong khoản góp và hợp đồng mẫu của bài kiểm; câu báo nêu tên Lô, không nêu mã. Tên đã có chữ "Lô" nên câu báo không thêm nữa.
const _title = 'Lô đang gọi vốn';
const _fundingPath = '/api/funding/batches/$_code';

/// Đủ cao để mọi thẻ của màn đều được dựng.
const _tall = Size(390, 1700);

String _fromNow(Duration d) => DateTime.now().toUtc().add(d).toIso8601String();

Map<String, dynamic> _hold({
  int id = 31,
  String status = 'Reserved',
  bool signed = false,
  bool paid = false,
  bool canWithdraw = false,
  String? dueAt,
  String? expiresAt,
}) => {
  'contributionId': id, 'batchCode': _code, 'batchTitle': _title, 'amount': 5000000, 'status': status,
  'reservedAt': _fromNow(const Duration(minutes: -1)), 'expiresAt': expiresAt ?? _fromNow(const Duration(minutes: 14)),
  'confirmedAt': null, 'paid': paid, 'investorSigned': signed, 'paidAt': null, 'operatorSignDueAt': dueAt,
  'canWithdraw': canWithdraw,
};

/// Mã hợp đồng của một khoản góp trong máy chủ giả.
int _contractIdOf(int contributionId) => 900 + contributionId;

/// Máy chủ giả của Lô [_code]: trạng thái đổi theo từng lời gọi ghi như backend thật.
class _Server {
  _Server({this.held}) {
    api
      ..routes['GET $_fundingPath'] = ((_) => down ? _refuse(503, 'Máy chủ đang bận.') : funding)
      ..routes['GET /api/me/contributions'] = ((_) => [?held, ...past])
      ..get('/api/me/contracts', [])
      ..routes['POST /api/batches/$_code/contributions'] = ((_) => held = _hold());
    for (final id in [31, 32]) {
      final contractId = _contractIdOf(id);
      api
        ..routes['POST /api/contributions/$id/contract'] = ((_) => contract(id))
        ..routes['GET /api/contracts/$contractId'] = ((_) => contract(id))
        ..routes['POST /api/contracts/$contractId/sign'] = ((_) {
          held = _hold(id: id, signed: true);
          return contract(id);
        })
        ..routes['POST /api/contributions/$id/payment-requests'] = ((_) => payment())
        ..routes['DELETE /api/contributions/$id'] = ((_) {
          held = null;
          return ResponseBody.fromString('', 204);
        })
        ..routes['POST /api/contributions/$id/withdraw'] = ((_) {
          past = [_hold(id: id, status: 'Expired', signed: true, paid: true)];
          held = null;
          return ResponseBody.fromString('', 204);
        });
    }
  }

  final api = FakeApi();

  /// Khoản đang giữ chỗ và các khoản khác của tôi.
  Map<String, dynamic>? held;
  List<Map<String, dynamic>> past = [];

  /// Trường của Lô mà từng bài kiểm đổi.
  Map<String, dynamic> batch = {};
  bool down = false;
  String? paymentExpiresAt;

  Map<String, dynamic> get funding => {
    'batchCode': _code, 'title': 'Cua gạch Phú Tân tháng 12', 'crabType': 'RoeCrab', 'status': 'Funding',
    'operatorName': 'HTX Phú Tân', 'minContribution': 2000000, 'targetCapital': 120000000, 'maxCapital': 150000000,
    'confirmedCapital': 55000000, 'reservedCapital': 5000000, 'remainingCapacity': 90000000, 'investorCount': 6,
    'fundingDeadline': '2099-12-20T05:00:00Z', 'isOpen': true, 'reservationMinutes': 15,
    'me': {'kycVerified': true, 'riskAcknowledged': true}, 'myActiveReservation': held,
    'signFirst': true, 'maxPerInvestor': 30000000, 'myMin': 2000000, 'myMax': 30000000, 'amountBlock': null, 'waitUntil': null,
    ...batch,
  };

  Map<String, dynamic> contract(int contributionId) {
    final signed = held?['investorSigned'] == true;
    final id = _contractIdOf(contributionId);
    return {
      'contractId': id, 'contractNo': 'HD-$id', 'status': signed ? 'InvestorSigned' : 'Draft', 'signingMethod': 'DigitalSignature',
      'batchCode': _code, 'batchTitle': _title, 'operatorName': 'HTX Phú Tân', 'investorName': 'Nguyễn Minh', 'contributionId': contributionId,
      'amount': 5000000, 'templateVersion': 'HDGV-2026.1', 'currentHash': 'sha256-abc', 'legalNotice': '',
      'signatures': [
        if (signed) {'role': 'Investor', 'signedAt': _fromNow(Duration.zero)},
      ],
      'nextSigner': signed ? 'Operator' : 'Investor',
      'canSign': !signed && held?['contributionId'] == contributionId,
      'awaitingPayment': signed && held?['paid'] != true,
      'operatorSignDueAt': held?['operatorSignDueAt'],
      'canWithdraw': held?['canWithdraw'] == true,
    };
  }

  Map<String, dynamic> payment() => {
    'paymentRequestId': 71, 'purpose': 'Contribution', 'status': 'Pending', 'batchCode': _code, 'referenceCode': 'CSF171',
    'amount': 5000000, 'qrContent': 'VIETQR|SANDBOX|CSF171', 'expiresAt': paymentExpiresAt ?? _fromNow(const Duration(minutes: 14)),
    'accountNo': '0123456789', 'providerName': 'CrabShare',
  };

  int get fundingReads => api.paths('GET').where((p) => p == _fundingPath).length;
  List<String> get paymentCalls => [for (final p in api.paths('POST')) if (p.endsWith('/payment-requests')) p];

  Future<void> open(WidgetTester tester) =>
      pumpInvestor(tester, api, home: const ContributePage(batchCode: _code), size: _tall);
}

ResponseBody _refuse(int status, String detail, {String? code}) => jsonResponse({'detail': detail, 'code': ?code}, status);

/// Để trôi quá một nhịp hỏi lại rồi chờ màn tải xong.
Future<void> _nextPoll(WidgetTester tester) async {
  await tester.pump(const Duration(seconds: 5));
  await settle(tester);
}

/// Gỡ màn để huỷ các đồng hồ hỏi lại trước khi bài kiểm kết thúc.
Future<void> _close(WidgetTester tester) async {
  expect(tester.takeException(), isNull);
  await tester.pumpWidget(const SizedBox());
}

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));
  setUpAll(loadAppFonts);

  testWidgets('Lô mới: đang giữ chỗ mà chưa ký thì ở bước hợp đồng và không xin mã chuyển khoản', (tester) async {
    final server = _Server(held: _hold());
    await server.open(tester);

    expect(find.text('Bước 4/5'), findsOneWidget);
    expect(find.text('Ký hợp đồng trước, rồi mới chuyển khoản. Không cần USB token.'), findsOneWidget);
    expect(find.text('Xem và ký hợp đồng'), findsOneWidget);
    expect(find.byType(VietQrCard), findsNothing);
    await _nextPoll(tester);
    expect(server.paymentCalls, isEmpty);
    expectNoProjection();
    await _close(tester);
  });

  testWidgets('Lô mới: ký xong thì tờ hợp đồng đóng lại và hiện mã VietQR', (tester) async {
    final server = _Server(held: _hold());
    await server.open(tester);

    await tapVisible(tester, find.text('Xem và ký hợp đồng'));
    expect(find.text('Hợp đồng HD-931'), findsOneWidget);
    await tapVisible(tester, find.text('Ký số hợp đồng'));
    expect(
      find.textContaining('Ký xong thì bạn chuyển khoản, người nuôi ký sau khi tiền về. Đã ký thì không sửa được nội dung.'),
      findsOneWidget,
    );
    await tapVisible(tester, find.text('Xác nhận ký số'));
    await settle(tester);

    expect(find.text('Hợp đồng HD-931'), findsNothing);
    expect(find.text('Đã ký hợp đồng. Bước tiếp theo là chuyển khoản.'), findsOneWidget);
    expect(find.text('Bước 5/5'), findsOneWidget);
    expect(find.byType(VietQrCard), findsOneWidget);
    expect(server.paymentCalls, ['/api/contributions/31/payment-requests']);
    await _close(tester);
  });

  testWidgets('Lô mới: chỗ hết hạn trong lúc ký thì nói đã hết giờ giữ chỗ và đóng tờ hợp đồng', (tester) async {
    final server = _Server(held: _hold());
    server.api.routes['POST /api/contracts/931/sign'] = (_) {
      server
        ..past = [_hold(signed: true, status: 'Expired')]
        ..held = null;
      return {...server.contract(31), 'status': 'InvestorSigned', 'nextSigner': 'Operator', 'canSign': false, 'awaitingPayment': false};
    };
    await server.open(tester);
    await tapVisible(tester, find.text('Xem và ký hợp đồng'));
    await tapVisible(tester, find.text('Ký số hợp đồng'));
    await tapVisible(tester, find.text('Xác nhận ký số'));
    await settle(tester);

    expect(find.text('Hợp đồng HD-931'), findsNothing);
    expect(find.text('Đã hết thời gian giữ chỗ trong lúc ký. Giữ chỗ lại nếu bạn vẫn muốn góp.'), findsOneWidget);
    expect(find.textContaining('Đã báo người nuôi ký'), findsNothing);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(find.byType(VietQrCard), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: đã trả tiền rồi ký lại sau khi bản ký tay bị trả thì không nói hết giờ giữ chỗ', (tester) async {
    const due = '2099-12-13T05:00:00Z';
    final server = _Server(held: _hold(paid: true, dueAt: due));
    server.api.routes['POST /api/contracts/931/sign'] = (_) {
      server.held = _hold(signed: true, paid: true, dueAt: due);
      return server.contract(31);
    };
    await server.open(tester);
    await tapVisible(tester, find.text('Xem hợp đồng'));
    await tapVisible(tester, find.text('Ký số hợp đồng'));
    await tapVisible(tester, find.text('Xác nhận ký số'));
    await settle(tester);

    expect(find.text('Đã ký hợp đồng. Đã báo người nuôi ký.'), findsOneWidget);
    expect(find.textContaining('Đã hết thời gian giữ chỗ'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: lỗi của bước trước mất khi sang bước khác, lỗi của thao tác vừa rồi thì còn', (tester) async {
    final server = _Server(held: _hold());
    server.api.routes['POST /api/contributions/31/contract'] = (_) => _refuse(503, 'Kho hợp đồng đang bận.');
    await server.open(tester);
    await tapVisible(tester, find.text('Xem và ký hợp đồng'));
    await settle(tester);
    expect(find.text('Kho hợp đồng đang bận.'), findsOneWidget);
    await _nextPoll(tester);
    expect(find.text('Bước 4/5'), findsOneWidget);
    expect(find.text('Kho hợp đồng đang bận.'), findsOneWidget);

    // Ký ở máy khác: sang bước chuyển khoản, lỗi mở hợp đồng không còn đúng.
    server.held = _hold(signed: true);
    await _nextPoll(tester);
    expect(find.text('Bước 5/5'), findsOneWidget);
    expect(find.text('Kho hợp đồng đang bận.'), findsNothing);

    // Huỷ bị từ chối vì chỗ vừa hết hạn: trang lùi về bước số tiền và vẫn nói lý do.
    server.api.routes['DELETE /api/contributions/31'] = (_) {
      server
        ..past = [_hold(signed: true, status: 'Expired')]
        ..held = null;
      return _refuse(422, 'Khoản góp này không còn giữ chỗ.');
    };
    await tapVisible(tester, find.widgetWithText(OutlinedButton, 'Huỷ giữ chỗ'));
    await tapVisible(tester, find.widgetWithText(FilledButton, 'Huỷ giữ chỗ'));
    await settle(tester);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(find.text('Khoản góp này không còn giữ chỗ.'), findsOneWidget);
    await _close(tester);
  });

  testWidgets('Lô mới: đã ký thì mở lại trang vào thẳng mã VietQR; mã còn hạn thì không xin lại', (tester) async {
    final server = _Server(held: _hold(signed: true));
    await server.open(tester);
    expect(find.text('Bước 5/5'), findsOneWidget);
    expect(find.byType(VietQrCard), findsOneWidget);
    expect(find.text('Nội dung: CSF171'), findsOneWidget);
    await _nextPoll(tester);
    expect(server.paymentCalls, hasLength(1));
    await _close(tester);
  });

  testWidgets('Lô mới còn dưới 24 giờ: bước chuyển khoản nói trước giờ đóng Lô và cam kết hoàn', (tester) async {
    final server = _Server(held: _hold(signed: true))..batch = {'fundingDeadline': _fromNow(const Duration(hours: 5))};
    await server.open(tester);
    expect(find.textContaining('Người nuôi chưa ký trước giờ đó thì bạn được hoàn đủ.'), findsOneWidget);
    await _close(tester);
  });

  testWidgets('Lô mới: tạo mã lỗi thì báo lý do và có nút Thử lại', (tester) async {
    final server = _Server(held: _hold(signed: true));
    server.api.routes['POST /api/contributions/31/payment-requests'] = (_) => _refuse(503, 'Cổng thanh toán đang bận.');
    await server.open(tester);
    expect(find.text('Cổng thanh toán đang bận.'), findsOneWidget);
    expect(find.byType(VietQrCard), findsNothing);

    server.api.routes['POST /api/contributions/31/payment-requests'] = (_) => server.payment();
    await tapVisible(tester, find.text('Thử lại'));
    expect(find.byType(VietQrCard), findsOneWidget);
    expect(find.text('Cổng thanh toán đang bận.'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: chỉ góp được đúng một số tiền thì ô điền sẵn, khoá, và gửi đúng số đó', (tester) async {
    final server = _Server()..batch = {'myMin': 2500000, 'myMax': 2500000};
    await server.open(tester);
    final field = tester.widget<TextField>(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'));
    expect(field.controller!.text, '2500000');
    expect(field.enabled, isFalse);
    expect(find.byType(ChoiceChip), findsNothing);

    await tapVisible(tester, find.text('Giữ chỗ 15 phút'));
    await tapVisible(tester, find.text('Xác nhận giữ chỗ'));
    await settle(tester);
    final reserve = server.api.requests.firstWhere((r) => r.path == '/api/batches/$_code/contributions');
    expect(reserve.data, {'amount': 2500000});
    expect(find.text('Xem và ký hợp đồng'), findsOneWidget);
    await _close(tester);
  });

  testWidgets('Lô mới: mức góp riêng của tôi hiện trên màn và vượt mức thì nói rõ trần nào', (tester) async {
    final server = _Server()
      ..past = [_hold(id: 40, status: 'Confirmed', signed: true, paid: true)]
      ..batch = {'myMax': 25000000};
    await server.open(tester);
    expect(find.text('Bạn góp tối đa'), findsOneWidget);
    expect(find.text('25.000.000 đ'), findsOneWidget);

    final amount = find.widgetWithText(TextField, 'Số tiền góp (VNĐ)');
    await tester.enterText(amount, '26000000');
    await settle(tester);
    expect(
      find.text('Mỗi nhà đầu tư góp tối đa 30.000.000 đ ở lô này. Bạn còn được góp 25.000.000 đ.'),
      findsOneWidget,
    );
    await tester.enterText(amount, '1000000');
    await settle(tester);
    expect(find.text('Số tiền góp tối thiểu là 2.000.000 đ.'), findsOneWidget);
    await _close(tester);
  });

  testWidgets('Lô mới: không áp luật phần lẻ và nút góp hết phần còn lại của Lô cũ', (tester) async {
    // Lô còn nhận 22 triệu, góp ít nhất 3 triệu: góp 20 triệu để lại 2 triệu, người góp cuối lấy được phần lẻ đó.
    final server = _Server()
      ..batch = {'minContribution': 3000000, 'myMin': 3000000, 'myMax': 22000000, 'remainingCapacity': 22000000};
    await server.open(tester);
    expect(find.widgetWithText(ChoiceChip, '3.000.000 đ'), findsOneWidget);
    expect(find.widgetWithText(ChoiceChip, '22.000.000 đ'), findsNothing);
    await tester.enterText(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'), '20000000');
    await settle(tester);
    expect(find.textContaining('hoặc góp đủ'), findsNothing);
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Giữ chỗ 15 phút')).onPressed, isNotNull);
    await _close(tester);
  });

  testWidgets('Lô mới: giữ chỗ rồi bỏ nhiều lần thì báo giờ được giữ lại và khoá nút giữ chỗ', (tester) async {
    final server = _Server()..batch = {'reserveBlockedUntil': '2099-03-05T02:30:10Z'};
    await server.open(tester);
    expect(find.textContaining('Bạn giữ chỗ lại được sau ${retryTime(DateTime.utc(2099, 3, 5, 2, 31))}.'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'), '5000000');
    await settle(tester);
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Giữ chỗ 15 phút')).onPressed, isNull);
    await _close(tester);
  });

  test('mỗi lý do chưa góp được có một câu như máy chủ', () {
    expect(
      amountBlockMessage('WaitingForHolds', mine: 0, waitUntil: DateTime(2099, 3, 5, 9, 30, 10)),
      'Phần còn trống của lô đang được người khác giữ chỗ. Thử lại sau 09:31 ngày 05/03/2099.',
    );
    // Người góp trước đã trả tiền: chờ người nuôi ký, không phải chờ hết giờ giữ chỗ.
    expect(
      amountBlockMessage('WaitingForSignatures', mine: 0, waitUntil: DateTime(2099, 3, 5, 9, 30, 10)),
      'Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước. Xem lại sau 09:31 ngày 05/03/2099.',
    );
    expect(
      amountBlockMessage('WaitingForSignatures', mine: 0),
      'Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước.',
    );
    expect(
      amountBlockMessage('InvestorLimit', mine: 29000000, maxPerInvestor: 30000000),
      'Mỗi nhà đầu tư góp tối đa 30.000.000 đ ở lô này. Bạn còn được góp 1.000.000 đ, thấp hơn mức góp ít nhất của lô.',
    );
    expect(
      amountBlockMessage('InvestorLimit', mine: 30000000, maxPerInvestor: 30000000),
      'Mỗi nhà đầu tư góp tối đa 30.000.000 đ ở lô này. Bạn còn được góp 0 đ.',
    );
    expect(amountBlockMessage('Full', mine: 0), 'Lô đã nhận đủ vốn tối đa.');
  });

  testWidgets('Lô mới: đang bị chặn thì không có ô nhập, chỉ có lý do', (tester) async {
    final server = _Server()..batch = {'myMin': 0, 'myMax': 0, 'amountBlock': 'Full'};
    await server.open(tester);
    expect(find.text('Lô đã nhận đủ vốn tối đa.'), findsOneWidget);
    expect(find.byType(TextField), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: phần trống chờ người nuôi ký thì nói đúng việc đang chờ, kèm giờ tôi được giữ chỗ lại', (tester) async {
    final server = _Server()
      ..batch = {
        'myMin': 0, 'myMax': 0, 'amountBlock': 'WaitingForSignatures', 'waitUntil': null, 'reserveBlockedUntil': '2099-03-05T02:30:10Z',
      };
    await server.open(tester);
    expect(find.text('Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước.'), findsOneWidget);
    expect(find.textContaining('Bạn giữ chỗ lại được sau '), findsOneWidget);
    expect(find.byType(TextField), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: huỷ được giữ chỗ khi chưa ký, không báo là hết giờ', (tester) async {
    final server = _Server(held: _hold());
    await server.open(tester);
    await tapVisible(tester, find.widgetWithText(OutlinedButton, 'Huỷ giữ chỗ'));
    expect(
      find.text('Hợp đồng chưa đủ chữ ký của khoản này sẽ bị huỷ và chỗ được trả lại.'),
      findsOneWidget,
    );
    await tapVisible(tester, find.widgetWithText(FilledButton, 'Huỷ giữ chỗ'));
    await settle(tester);
    expect(server.api.paths('DELETE'), ['/api/contributions/31']);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(find.text('Đã hết thời gian giữ chỗ.'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: đồng hồ máy nhanh hơn máy chủ thì trang hỏi lại tới khi chỗ được trả', (tester) async {
    final past = _fromNow(const Duration(minutes: -1));
    final server = _Server(held: _hold(signed: true, expiresAt: past))..paymentExpiresAt = past;
    await server.open(tester);
    expect(find.text('Bước 5/5'), findsOneWidget);
    var reads = server.fundingReads;
    for (var i = 0; i < 2; i++) {
      await _nextPoll(tester);
      expect(server.fundingReads, greaterThan(reads));
      reads = server.fundingReads;
    }

    server
      ..past = [_hold(signed: true, status: 'Expired', expiresAt: past)]
      ..held = null;
    await _nextPoll(tester);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(find.text('Đã hết thời gian giữ chỗ.'), findsOneWidget);
    expect(find.byType(VietQrCard), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: một lần hỏi lại bị lỗi thì vẫn giữ trang và hỏi tiếp', (tester) async {
    final server = _Server(held: _hold());
    await server.open(tester);
    server.down = true;
    await _nextPoll(tester);
    expect(find.text('Xem và ký hợp đồng'), findsOneWidget);
    server
      ..down = false
      ..held = _hold(signed: true);
    await _nextPoll(tester);
    expect(find.byType(VietQrCard), findsOneWidget);
    await _close(tester);
  });

  testWidgets('Lô mới: giữ chỗ lại sau khi hết giờ thì mở hợp đồng của khoản mới', (tester) async {
    final server = _Server(held: _hold());
    await server.open(tester);
    await tapVisible(tester, find.text('Xem và ký hợp đồng'));
    expect(find.text('Hợp đồng HD-931'), findsOneWidget);
    await tapVisible(tester, find.byIcon(Icons.close_rounded));

    server
      ..past = [_hold(status: 'Expired')]
      ..held = _hold(id: 32);
    await _nextPoll(tester);
    await tapVisible(tester, find.text('Xem và ký hợp đồng'));
    expect(server.api.paths('POST').last, '/api/contributions/32/contract');
    expect(find.text('Hợp đồng HD-932'), findsOneWidget);
    expect(find.text('Hợp đồng HD-931'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: đã trả tiền thì chờ người nuôi ký, chưa quá hạn thì chưa rút được', (tester) async {
    final server = _Server(held: _hold(signed: true, paid: true, dueAt: '2099-12-13T05:00:00Z'));
    await server.open(tester);
    expect(find.textContaining('Đã nhận 5.000.000 đ. Chờ người nuôi ký trước '), findsOneWidget);
    expect(find.text('Rút lại, hoàn đủ 100%'), findsNothing);
    expect(find.text('Huỷ giữ chỗ'), findsNothing);
    expect(server.paymentCalls, isEmpty);

    // Người nuôi ký trong lúc trang đang mở: thấy khoản góp đã được xác nhận.
    server
      ..past = [_hold(status: 'Confirmed', signed: true, paid: true)]
      ..held = null;
    await _nextPoll(tester);
    expect(find.text('Khoản góp 5.000.000 đ đã được xác nhận.'), findsOneWidget);
    expect(find.text('Đã hết thời gian giữ chỗ.'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: bản ký tay đang chờ Admin thì không nói là chờ người nuôi ký', (tester) async {
    final server = _Server(held: _hold(paid: true, dueAt: '2099-12-13T05:00:00Z'));
    server.api.get('/api/me/contracts', [
      {...contractJson(id: 931, nextSigner: null, status: 'Draft'), 'signingMethod': 'OfflineUpload', 'group': 'AwaitingOther'},
    ]);
    await server.open(tester);
    expect(find.textContaining('Đã nhận 5.000.000 đ. Bản ký tay đang chờ Admin đối chiếu.'), findsOneWidget);
    expect(find.textContaining('Hợp đồng chưa đủ chữ ký trước giờ đó thì bạn được hoàn đủ.'), findsOneWidget);
    expect(find.textContaining('Chờ người nuôi ký'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: đóng Lô mà chưa đủ chữ ký thì nói khoản đang được hoàn và ai gửi tiền', (tester) async {
    final server = _Server()..past = [_hold(status: 'Expired', signed: true, paid: true)];
    for (final (status, sender) in [
      ('Sourcing', 'Quản trị viên gửi lệnh hoàn tiền.'),
      ('Cancelled', 'Hệ thống tự hoàn tiền về tài khoản của bạn.'),
    ]) {
      server.batch = {'status': status, 'isOpen': false};
      await server.open(tester);
      expect(find.text('Khoản 5.000.000 đ bạn đã chuyển đang được hoàn. $sender'), findsOneWidget);
      await _close(tester);
    }
  });

  testWidgets('Lô mới: người nuôi quá hạn ký thì rút lại được và được hoàn đủ', (tester) async {
    final server = _Server(
      held: _hold(signed: true, paid: true, canWithdraw: true, dueAt: _fromNow(const Duration(hours: -1))),
    );
    await server.open(tester);
    expect(
      find.textContaining('Hợp đồng chưa đủ chữ ký sau 24 giờ. Bạn rút lại được và được hoàn đủ 100%.'),
      findsOneWidget,
    );
    await tapVisible(tester, find.widgetWithText(OutlinedButton, 'Rút lại, hoàn đủ 100%'));
    expect(
      find.text('Bạn rút lại 5.000.000 đ ở $_title. Chỗ của bạn được trả lại và khoản này được hoàn đủ 100%.'),
      findsOneWidget,
    );
    await tapVisible(tester, find.widgetWithText(FilledButton, 'Rút lại, hoàn đủ 100%'));
    await settle(tester);
    expect(server.api.paths('POST'), contains('/api/contributions/31/withdraw'));
    expect(find.text('Đã ghi nhận hoàn 5.000.000 đ. Admin sẽ chuyển khoản hoàn cho bạn.'), findsOneWidget);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(find.text('Đã hết thời gian giữ chỗ.'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: rút lại xong mà trang chưa tải lại được thì không rút lần hai được', (tester) async {
    final server = _Server(
      held: _hold(signed: true, paid: true, canWithdraw: true, dueAt: _fromNow(const Duration(hours: -1))),
    );
    final withdraw = server.api.routes['POST /api/contributions/31/withdraw']!;
    server.api.routes['POST /api/contributions/31/withdraw'] = (request) {
      server.down = true;
      return withdraw(request);
    };
    await server.open(tester);
    final button = find.widgetWithText(OutlinedButton, 'Rút lại, hoàn đủ 100%');
    expect(tester.widget<OutlinedButton>(button).onPressed, isNotNull);
    await tapVisible(tester, button);
    await tapVisible(tester, find.widgetWithText(FilledButton, 'Rút lại, hoàn đủ 100%'));
    await settle(tester);
    expect(find.text('Đã ghi nhận hoàn 5.000.000 đ. Admin sẽ chuyển khoản hoàn cho bạn.'), findsOneWidget);
    expect(tester.widget<OutlinedButton>(button).onPressed, isNull);

    server.down = false;
    await _nextPoll(tester);
    expect(find.text('Bước 3/5'), findsOneWidget);
    expect(button, findsNothing);
    await _close(tester);
  });

  testWidgets('Lô mới: máy chủ từ chối rút lại thì báo lý do', (tester) async {
    final server = _Server(
      held: _hold(signed: true, paid: true, canWithdraw: true, dueAt: _fromNow(const Duration(hours: -1))),
    );
    server.api.routes['POST /api/contributions/31/withdraw'] = (_) =>
        _refuse(422, 'Khoản góp này chưa rút lại được.', code: 'contribution.not_withdrawable');
    await server.open(tester);
    await tapVisible(tester, find.widgetWithText(OutlinedButton, 'Rút lại, hoàn đủ 100%'));
    await tapVisible(tester, find.widgetWithText(FilledButton, 'Rút lại, hoàn đủ 100%'));
    await settle(tester);
    expect(find.text('Khoản góp này chưa rút lại được.'), findsOneWidget);
    expect(find.textContaining('Đã ghi nhận hoàn'), findsNothing);
    await _close(tester);
  });

  testWidgets('Lô cũ (máy chủ không trả signFirst): vẫn xin mã chuyển khoản ngay khi giữ chỗ', (tester) async {
    final held = myContributionJson()
      ..['contributionId'] = 31
      ..['expiresAt'] = _fromNow(const Duration(minutes: 14));
    final server = _Server(held: held);
    server.api.routes['GET $_fundingPath'] = (_) {
      final old = {...server.funding};
      for (final key in ['signFirst', 'maxPerInvestor', 'myMin', 'myMax', 'amountBlock', 'waitUntil']) {
        old.remove(key);
      }
      return old;
    };
    await server.open(tester);
    expect(find.text('Bước 4/5'), findsOneWidget);
    expect(find.text('Chuyển khoản VietQR'), findsWidgets);
    expect(find.byType(VietQrCard), findsOneWidget);
    expect(find.text('Lập / Ký hợp đồng'), findsOneWidget);
    expect(server.paymentCalls, isNotEmpty);

    await tapVisible(tester, find.text('Lập / Ký hợp đồng'));
    expect(find.text('Lập hợp đồng từ mẫu & Ký'), findsOneWidget);
    expect(find.text('Về bước chuyển khoản'), findsOneWidget);
    await _close(tester);
  });

  group('việc cần làm ở Trang chủ', () {
    Future<List<InvestorTodo>> todos({
      required List<Map<String, dynamic>> held,
      List<Map<String, dynamic>> contracts = const [],
      bool needsIdNumber = false,
    }) {
      final api = FakeApi()
        ..get('/api/investor/portfolio', portfolioPage([]))
        ..get('/api/me/kyc', {
          'verificationStatus': 'Verified', 'verifiedAt': null, 'lastCheck': null, 'needsIdNumber': needsIdNumber,
        })
        ..get('/api/me/contributions', held)
        ..get('/api/me/contracts', contracts)
        ..get('/api/me/settlements', []);
      final container = ProviderContainer(overrides: [
        sessionProvider.overrideWith(TestSession.new),
        dioProvider.overrideWithValue(api.dio),
      ]);
      addTearDown(container.dispose);
      return container.read(investorTodosProvider.future);
    }

    Future<List<String>> titles(Map<String, dynamic> held, [List<Map<String, dynamic>> contracts = const []]) async =>
        [for (final t in await todos(held: [held], contracts: contracts)) t.title];

    test('phải ký trước thì nói ký, không nói chuyển khoản, và chỉ một dòng', () async {
      final draft = contractJson(id: 31, status: 'Draft')..['contributionStatus'] = 'Reserved';
      expect(await titles(_hold(), [draft]), ['Ký hợp đồng rồi chuyển khoản, $_title']);
      expect(await titles(_hold()), ['Tiếp tục góp vốn $_title']);
      // Chỗ đã hết hạn mà job chưa huỷ hợp đồng: máy chủ xếp nó vào nhóm chờ bên kia, không mời ký nữa.
      final lapsed = {...draft, 'group': 'AwaitingOther'};
      expect(await titles(_hold(expiresAt: _fromNow(const Duration(minutes: -1))), [lapsed]), isEmpty);
    });

    test('đã ký thì chuyển khoản; đã trả tiền thì chỉ báo khi rút lại được', () async {
      final signed = contractJson(id: 31, nextSigner: 'Operator', status: 'InvestorSigned', awaitingPayment: true);
      expect(await titles(_hold(signed: true), [signed]), ['Chuyển khoản cho $_title']);
      const due = '2099-12-13T05:00:00Z';
      expect(await titles(_hold(signed: true, paid: true, dueAt: due)), isEmpty);
      expect(
        await titles(_hold(signed: true, paid: true, dueAt: due, canWithdraw: true)),
        ['Hợp đồng chưa đủ chữ ký sau 24 giờ, $_title'],
      );
    });

    test('bản ký tay đang chờ Admin đối chiếu thì không mời ký, không mời chuyển khoản', () async {
      for (final status in ['Draft', 'InvestorSigned']) {
        final scan = {
          ...contractJson(id: 31, nextSigner: null, status: status), 'signingMethod': 'OfflineUpload', 'group': 'AwaitingOther',
        };
        expect(await titles(_hold(signed: status == 'InvestorSigned'), [scan]), ['Tiếp tục góp vốn $_title'], reason: status);
      }
    });

    test('đã trả tiền mà bản ký tay bị trả lại thì mời ký số', () async {
      final draft = contractJson(id: 31, status: 'Draft');
      expect(await titles(_hold(paid: true, dueAt: '2099-12-13T05:00:00Z'), [draft]), ['Ký hợp đồng HD-31']);
    });

    test('Lô cũ: chưa trả thì chuyển khoản và ký song song, đã trả thì chỉ còn ký', () async {
      final draft = contractJson(id: 31, nextSigner: null, status: 'Draft');
      expect(await titles(_hold(), [draft]), ['Chuyển khoản cho $_title', 'Ký hợp đồng HD-31']);
      expect(await titles(_hold(paid: true), [draft]), ['Ký hợp đồng HD-31']);
      expect(await titles(_hold(paid: true)), ['Ký hợp đồng $_title']);
    });

    test('đã xác minh mà chưa có số CCCD thì mời xác minh lại', () async {
      final list = await todos(held: [], needsIdNumber: true);
      expect(list.single.kind, TodoKind.kyc);
      expect(list.single.sub, 'Cần xác minh lại một lần để góp vốn vào Lô mới.');
    });
  });

  testWidgets('hợp đồng của tôi: đã ký ở Lô mới thì nhắc chuyển khoản, không nhắc ký', (tester) async {
    final api = FakeApi()
      ..get('/api/me/contracts', [
        contractJson(id: 31, nextSigner: 'Operator', status: 'InvestorSigned', awaitingPayment: true),
      ]);
    await pumpInvestor(tester, api, home: const ContractsPage(), size: _tall);
    expect(find.text('Chờ bạn chuyển khoản'), findsOneWidget);
    expect(find.text('Chuyển khoản cho $_title'), findsOneWidget);
    expect(find.text('Tới lượt bạn ký'), findsNothing);
    await _close(tester);
  });

  testWidgets('hợp đồng của tôi: bản ký tay chờ Admin thì ghi Chờ duyệt, không mời ký hay chuyển khoản', (tester) async {
    final api = FakeApi()
      ..get('/api/me/contracts', [
        {...contractJson(id: 31, nextSigner: null, status: 'Draft'), 'signingMethod': 'OfflineUpload', 'group': 'AwaitingOther'},
      ]);
    await pumpInvestor(tester, api, home: const ContractsPage(), size: _tall);
    expect(find.text('Chờ duyệt'), findsOneWidget);
    expect(find.text('Tới lượt bạn ký'), findsNothing);
    expect(find.byType(FilledButton), findsNothing);
    await _close(tester);
  });

  testWidgets('tờ hợp đồng của khoản đã hết giờ giữ chỗ không nói tôi đã ký và không mời ký', (tester) async {
    final server = _Server();
    server.api.get('/api/me/contracts', [contractJson(id: 931, status: 'Draft')..['group'] = 'AwaitingOther']);
    await pumpInvestor(tester, server.api, home: const ContractsPage(), size: _tall);
    expect(find.text('Tới lượt bạn ký'), findsNothing);
    expect(find.byType(FilledButton), findsNothing);
    await tapVisible(tester, find.text('HD-931'));
    expect(
      find.text('Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.'),
      findsOneWidget,
    );
    expect(find.textContaining('Bạn đã ký'), findsNothing);
    expect(find.text('Đang chờ ký'), findsNothing);
    expect(find.text('Ký số hợp đồng'), findsNothing);
    await _close(tester);
  });

  testWidgets('hợp đồng của tôi: quá hạn người nuôi ký thì tờ hợp đồng mở được trang góp vốn để rút lại', (tester) async {
    final server = _Server(
      held: _hold(signed: true, paid: true, canWithdraw: true, dueAt: _fromNow(const Duration(hours: -1))),
    );
    server.api.get('/api/me/contracts', [contractJson(id: 931, nextSigner: 'Operator', status: 'InvestorSigned')]);
    await pumpInvestor(tester, server.api, location: Routes.investorContracts, size: _tall);
    await tapVisible(tester, find.text('HD-931'));
    expect(find.text('Hợp đồng chưa đủ chữ ký sau 24 giờ. Bạn rút lại được và được hoàn đủ 100%.'), findsOneWidget);
    await tapVisible(tester, find.text('Xem và rút lại'));
    await settle(tester);
    expect(find.byType(ContributePage), findsOneWidget);
    expect(find.widgetWithText(OutlinedButton, 'Rút lại, hoàn đủ 100%'), findsOneWidget);
    // Tờ hợp đồng mở từ trang góp vốn không mời mở lại chính trang đó.
    await tapVisible(tester, find.text('Xem hợp đồng'));
    expect(find.text('Hợp đồng HD-931'), findsOneWidget);
    expect(find.text('Xem và rút lại'), findsNothing);
    await _close(tester);
  });

  testWidgets('người nuôi: các tab theo nhóm máy chủ trả, không tự suy từ trạng thái', (tester) async {
    Map<String, dynamic> inGroup(String group, Map<String, dynamic> contract) => {...contract, 'group': group};
    final api = FakeApi()
      ..get('/api/operator/contracts', [
        inGroup('AwaitingMe', contractJson(id: 1, nextSigner: 'Operator', status: 'InvestorSigned')),
        inGroup('AwaitingMe', contractJson(id: 2, nextSigner: null, status: 'Draft')),
        inGroup('AwaitingOther', contractJson(id: 3, nextSigner: 'Investor', status: 'Draft')),
        inGroup('AwaitingOther', contractJson(id: 4, nextSigner: 'Operator', status: 'InvestorSigned', awaitingPayment: true)),
        inGroup('AwaitingOther', contractJson(id: 5)),
        // Bản ký tay chờ Admin, và khoản đã hết giờ giữ chỗ mà job chưa huỷ hợp đồng.
        inGroup('AwaitingOther', contractJson(id: 6, nextSigner: null, status: 'InvestorSigned')..['signingMethod'] = 'OfflineUpload'),
        inGroup('AwaitingOther', contractJson(id: 7, nextSigner: 'Operator', status: 'InvestorSigned')),
        inGroup('Done', contractJson(id: 8, nextSigner: null, status: 'FullySigned')),
      ]);
    await pumpInvestor(
      tester,
      api,
      home: const OperatorContractsPage(),
      session: testSession(roles: [Roles.operatorMember]),
      size: _tall,
    );
    Finder row(int id) => find.text('HD-$id · Lô $_code');
    expect(row(1), findsOneWidget);
    expect(row(2), findsOneWidget);
    for (final id in [3, 4, 5, 6, 7, 8]) {
      expect(row(id), findsNothing);
    }
    expect(find.text('2'), findsOneWidget);
    expect(find.text('Xem và ký ngay →'), findsNWidgets(2));

    await tapVisible(tester, find.text('Chờ NĐT'));
    for (final id in [3, 4, 5, 6, 7]) {
      expect(row(id), findsOneWidget);
    }
    expect(row(8), findsNothing);
    expect(find.text('Chờ duyệt'), findsOneWidget);
    expect(find.text('Chờ nhà đầu tư ký'), findsOneWidget);
    expect(find.text('Chờ nhà đầu tư chuyển tiền'), findsOneWidget);
    expect(find.text('Xem và ký ngay →'), findsNothing);
    await _close(tester);
  });
}
