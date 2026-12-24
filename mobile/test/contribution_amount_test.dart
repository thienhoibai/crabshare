import 'package:crabshare_mobile/features/investor/contribute/contribute_page.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/investor_fixtures.dart';

/// Bước số tiền của luồng góp vốn: không dưới mức tối thiểu, không quá phần còn lại, không để lại phần lẻ dưới mức tối thiểu;
/// giữ chỗ nhiều lần mà không chuyển khoản thì phải chờ; hợp đồng mẫu đọc được trước khi giữ chỗ.
void main() {
  const min = 1000000;

  test('còn 10 triệu: góp 9,5 triệu để lại 500 nghìn nên bị chặn, 9 triệu hoặc đủ 10 triệu thì được', () {
    expect(contributionAmountProblem(9500000, min: min, room: 10000000), 'Góp tối đa 9.000.000 đ, hoặc góp đủ 10.000.000 đ.');
    expect(contributionAmountProblem(9000000, min: min, room: 10000000), isNull);
    expect(contributionAmountProblem(10000000, min: min, room: 10000000), isNull);
  });

  test('còn 1,5 triệu: chỉ góp đủ phần còn lại', () {
    expect(contributionAmountProblem(1000000, min: min, room: 1500000), 'Hãy góp đủ 1.500.000 đ.');
    expect(contributionAmountProblem(1500000, min: min, room: 1500000), isNull);
  });

  test('dưới mức tối thiểu và quá phần còn lại vẫn báo như cũ', () {
    expect(contributionAmountProblem(999999, min: min, room: 10000000), 'Góp tối thiểu 1.000.000 đ.');
    expect(contributionAmountProblem(10000001, min: min, room: 10000000), 'Lô chỉ còn nhận tối đa 10.000.000 đ.');
  });

  Map<String, dynamic> funding({String? reserveBlockedUntil}) => {
    'batchCode': 'CS-F9',
    'title': 'Cua gạch tháng 12',
    'targetCapital': 42500000,
    'minContribution': min,
    'maxCapital': 42500000,
    'confirmedCapital': 25000000,
    'reservedCapital': 0,
    'remainingCapacity': 17500000,
    'reservationMinutes': 30,
    'isOpen': true,
    'me': {'kycVerified': true, 'riskAcknowledged': true},
    'myActiveReservation': null,
    'reserveBlockedUntil': reserveBlockedUntil,
  };

  FakeApi api({String? reserveBlockedUntil}) => FakeApi()
    ..get('/api/funding/batches/CS-F9', funding(reserveBlockedUntil: reserveBlockedUntil))
    ..get('/api/me/contributions', [])
    ..get('/api/me/contracts', [])
    ..get('/api/batches/CS-F9/contract-preview/content', {
      'batchCode': 'CS-F9',
      'contractNo': 'BẢN NHÁP',
      'templateVersion': 'CT-2026-07',
      'operatorName': 'HTX Long Bình',
      'investorPlaceholder': '……',
      'legalNotice': '',
      'templateMarkdown': '# HỢP ĐỒNG GÓP VỐN\nBên A: {{operator.legal_name}}\nSố tiền góp: {{contribution.amount}}',
      'values': {'operator.legal_name': 'HTX Long Bình'},
    });

  testWidgets('số tiền để lại phần lẻ thì báo lỗi và không giữ chỗ được; nút chọn nhanh có mức góp hết', (tester) async {
    await pumpInvestor(tester, api(), home: const ContributePage(batchCode: 'CS-F9'));

    expect(find.text('17.500.000 đ'), findsOneWidget); // nút chọn nhanh: góp hết phần còn lại
    expect(find.text('20.000.000 đ'), findsNothing);
    await tester.enterText(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'), '17000000');
    await tester.pump();
    expect(find.text('Góp tối đa 16.500.000 đ, hoặc góp đủ 17.500.000 đ.'), findsOneWidget);
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Giữ chỗ 30 phút')).onPressed, isNull);

    await tester.enterText(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'), '16500000');
    await tester.pump();
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Giữ chỗ 30 phút')).onPressed, isNotNull);
    expect(tester.takeException(), isNull);
  });

  testWidgets('đã giữ chỗ nhiều lần mà không chuyển khoản thì nút giữ chỗ khoá; hợp đồng mẫu vẫn mở được', (tester) async {
    await pumpInvestor(
      tester,
      api(reserveBlockedUntil: '2026-12-24T09:11:00Z'),
      home: const ContributePage(batchCode: 'CS-F9'),
    );

    expect(find.textContaining('Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản.'), findsOneWidget);
    await tester.enterText(find.widgetWithText(TextField, 'Số tiền góp (VNĐ)'), '5000000');
    await tester.pump();
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Giữ chỗ 30 phút')).onPressed, isNull);

    await tapVisible(tester, find.text('Xem hợp đồng mẫu'));
    expect(find.text('Hợp đồng mẫu'), findsOneWidget);
    expect(find.textContaining('Bên A: HTX Long Bình'), findsOneWidget);
    expect(find.textContaining('Số tiền góp: ……'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
