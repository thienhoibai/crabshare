import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/investor/investor_routes.dart';
import 'package:crabshare_mobile/features/investor/votes/votes_page.dart';
import 'package:crabshare_mobile/features/operator/finance/operator_money_page.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:intl/date_symbol_data_local.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/investor_fixtures.dart';

/// WF3: biểu quyết thanh lý sớm theo tỷ lệ sống, cùng quy tắc và câu chữ với web.
const _question = 'Có đồng ý thanh lý sớm số cua còn sống của lô này không?';

/// Phiếu hệ thống tự mở ở 28/40, lúc này còn 27.
Map<String, dynamic> _autoVote({String no = 'QD0001', String status = 'Open', String? closeReason}) => {
  ...decisionJson(no: no, status: status, canVote: status == 'Open'),
  'proposal': _question,
  'source': 'AutoSurvival', 'triggerThresholdPct': 70, 'closeReason': closeReason,
  'survival': {
    'baseCount': 40, 'deadAtOpen': 12, 'deadLatest': status == 'Open' ? 13 : 28, 'remainingDays': null,
    'disbursedCapital': 7000000, 'undisbursedCapital': 10000000, 'myCapital': 10200000, 'myWeightPct': 60,
  },
};

Map<String, dynamic> _status({
  int? baseCount = 40,
  int? dead = 12,
  int? alive = 28,
  num? pct = 70,
  List<int> passed = const [70],
  int? next = 50,
  String? open = 'QD0001',
  bool canPropose = false,
  String? blocked = 'Đang có phiếu biểu quyết mở.',
  bool needsNewIncident = false,
  List<Map<String, dynamic>> incidents = const [],
  String? hold,
}) => {
  'batchCode': 'CS-P1', 'applies': true, 'baseCount': baseCount, 'dead': dead, 'alive': alive, 'survivalPct': pct,
  'thresholds': [70, 50, 30], 'passedThresholds': passed, 'nextThreshold': next, 'openDecisionNo': open, 'depleted': false,
  'canPropose': canPropose, 'proposeBlockedReason': blocked, 'needsNewIncident': needsNewIncident, 'incidents': incidents,
  'disbursementHold': hold,
};

Future<void> _pumpOperator(WidgetTester tester, FakeApi api) async {
  tester.view.physicalSize = const Size(390, 2400);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
  await tester.pumpWidget(
    ProviderScope(
      overrides: [
        sessionProvider.overrideWith(() => TestSession(testSession(roles: const [Roles.operatorMember]))),
        dioProvider.overrideWithValue(api.dio),
      ],
      child: MaterialApp(theme: buildAppTheme(), home: const OperatorMoneyPage(batchCode: 'CS-P1')),
    ),
  );
  await settle(tester);
}

/// Màn Tiền của người nuôi với một phiếu 30% đã bị bác, đã dùng hết ba mốc.
FakeApi _operatorApi(Map<String, dynamic> survival) => FakeApi()
  ..get('/api/operators/me/batches/CS-P1', {
    'batchCode': 'CS-P1', 'batchMode': 'P', 'status': 'InProduction', 'title': 'Lô CS-P1', 'targetCapital': 17000000,
  })
  ..get('/api/batches/CS-P1/money-summary', moneySummary())
  ..get('/api/batches/CS-P1/decisions', [_autoVote(no: 'QD0009', status: 'Rejected', closeReason: 'Majority')])
  ..get('/api/batches/CS-P1/site-visits', [])
  ..get('/api/batches/CS-P1/survival-status', survival);

Map<String, dynamic> _exhausted({List<Map<String, dynamic>>? incidents, String? hold}) => _status(
  dead: 28, alive: 12, pct: 30, passed: const [70, 50, 30], next: null, open: null, canPropose: true, blocked: null,
  needsNewIncident: true, hold: hold,
  incidents: incidents ?? [{'kind': 'Alert', 'id': 91, 'label': 'Độ mặn vượt ngưỡng nguy cấp', 'at': '2026-11-12T02:00:00Z'}],
);

void main() {
  setUpAll(() => initializeDateFormatting('vi_VN'));

  testWidgets('phiếu tỷ lệ sống: số lúc mở và hiện tại, chỗ thiếu dữ liệu và hai lựa chọn rõ nghĩa', (tester) async {
    var voted = false;
    Map<String, dynamic> current() => voted ? {..._autoVote(), 'canVote': false, 'myChoice': 'No'} : _autoVote();
    final api = FakeApi()
      ..get('/api/investor/portfolio', portfolioPage([portfolioItem()]))
      ..routes['GET /api/batches/CS-P1/decisions'] = ((_) => [current()])
      ..routes['POST /api/decisions/QD0001/votes'] = ((request) {
        expect(request.data, {'choice': 'No'});
        voted = true;
        return current();
      });
    await pumpInvestor(tester, api, home: const VotesPage(), size: const Size(390, 2400));

    expect(find.text(_question), findsOneWidget);
    expect(find.text('Hệ thống mở khi tỷ lệ sống xuống mốc 70%'), findsOneWidget);
    expect(find.text('28/40 con còn sống (70%)'), findsOneWidget);
    expect(find.text('27/40 con còn sống (67,5%)'), findsOneWidget);
    // Ngày nuôi còn lại và chi phí dự kiến chưa có căn cứ.
    expect(find.text('Chưa đủ dữ liệu'), findsNWidgets(2));
    expect(find.text('10.200.000 đ (60% quyền biểu quyết)'), findsOneWidget);
    expect(find.textContaining('vẫn hoà thì tiếp tục nuôi'), findsOneWidget);
    expect(find.text('Xem ảnh cua chết trong nhật trình'), findsOneWidget);
    expect(find.widgetWithText(FilledButton, 'Đồng ý thanh lý sớm'), findsOneWidget);

    await tapVisible(tester, find.widgetWithText(OutlinedButton, 'Tiếp tục nuôi'));
    await tester.tap(find.text('Gửi phiếu tiếp tục nuôi'));
    await settle(tester);
    expect(api.paths('POST'), ['/api/decisions/QD0001/votes']);
    expect(find.textContaining('Bạn đã chọn: Tiếp tục nuôi'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('chưa chốt số cua nhận thì ghi "Đang nhận cua", không hiện tỷ lệ sống 0%', (tester) async {
    final api = FakeApi()
      ..get('/api/investor/portfolio/CS-P1', portfolioDetail(portfolioItem()))
      ..get('/api/batches/CS-P1/money-summary', moneySummary())
      ..get('/api/batches/CS-P1/progress', progressJson())
      ..get('/api/batches/CS-P1/decisions', [])
      ..get('/api/batches/CS-P1/survival-status',
          _status(baseCount: null, dead: null, alive: null, pct: null, passed: const [], next: 70, open: null));
    await pumpInvestor(tester, api, location: InvestorRoutes.portfolioTab('CS-P1', 'bieu-quyet'), size: const Size(390, 2400));

    expect(find.textContaining('Đang nhận cua'), findsOneWidget);
    expect(find.text('0%'), findsNothing);
    expect(find.text('Lô này chưa có cuộc biểu quyết nào'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('phiếu không ai bỏ không được nói thành đồng ý nuôi tiếp; phiếu huỷ vì hết cua nói rõ lý do', (tester) async {
    final api = FakeApi()
      ..get('/api/investor/portfolio', portfolioPage([portfolioItem()]))
      ..get('/api/batches/CS-P1/decisions', [
        _autoVote(no: 'QD0002', status: 'Rejected', closeReason: 'NoVotes'),
        _autoVote(no: 'QD0003', status: 'Cancelled', closeReason: 'NoLiveStock'),
      ]);
    await pumpInvestor(tester, api, home: const VotesPage(), size: const Size(390, 2400));
    await tapVisible(tester, find.text('Đã kết thúc (2)'));

    expect(find.textContaining('Đây không phải là nhà đầu tư đã đồng ý nuôi tiếp.'), findsOneWidget);
    expect(find.text('Phiếu bị huỷ vì Lô không còn cua sống.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('người nuôi: đã dùng hết mốc; đề nghị lại phải kèm sự cố mới và có khoá chống gửi lặp', (tester) async {
    final api = _operatorApi(_exhausted(hold: 'Đang chờ Quản trị viên đối soát cử tri.'))
      ..routes['POST /api/batches/CS-P1/decisions'] = ((_) => _autoVote(no: 'QD0010'));
    await _pumpOperator(tester, api);

    expect(find.text('12/40 con'), findsOneWidget);
    expect(find.text('Đã dùng hết mốc tự động'), findsOneWidget);
    expect(find.text('Được đề nghị'), findsOneWidget);
    expect(find.text('Tạm giữ giải ngân: Đang chờ Quản trị viên đối soát cử tri.'), findsOneWidget);

    await tapVisible(tester, find.text('+ Mở biểu quyết'));
    expect(find.text('12/40 con (30%)'), findsOneWidget);
    expect(find.text('0 con'), findsOneWidget);
    await tester.enterText(
      find.widgetWithText(TextField, 'Nội dung đề xuất (tối thiểu 10 ký tự)'),
      'Độ mặn tăng nhanh, đề nghị thanh lý sớm.',
    );
    await tester.pump();
    final submit = find.widgetWithText(FilledButton, 'Mở biểu quyết');
    expect(tester.widget<FilledButton>(submit).onPressed, isNull);

    await tapVisible(tester, find.text('Độ mặn vượt ngưỡng nguy cấp'));
    await tapVisible(tester, submit);

    final body = api.requests.singleWhere((r) => r.method == 'POST').data as Map;
    expect(body['kind'], 'EarlyLiquidation');
    expect(body['incidentAlertId'], 91);
    expect(body['idempotencyKey'], matches(RegExp(r'^[A-Za-z0-9._-]{1,80}$')));
    expect(tester.takeException(), isNull);
  });

  testWidgets('người nuôi: chưa có cua chết thêm hay sự cố mới thì không đề nghị lại được', (tester) async {
    await _pumpOperator(tester, _operatorApi(_exhausted(incidents: [])));
    expect(find.text('Chưa được đề nghị'), findsOneWidget);

    await tapVisible(tester, find.text('+ Mở biểu quyết'));
    await tester.enterText(
      find.widgetWithText(TextField, 'Nội dung đề xuất (tối thiểu 10 ký tự)'),
      'Đề nghị thanh lý sớm vì sức khoẻ đàn kém.',
    );
    await tester.pump();
    expect(
      find.text('Chưa có cua chết thêm hay sự cố mới sau lần biểu quyết trước nên chưa đề nghị lại được.'),
      findsWidgets,
    );
    expect(tester.widget<FilledButton>(find.widgetWithText(FilledButton, 'Mở biểu quyết')).onPressed, isNull);
    expect(tester.takeException(), isNull);
  });
}
