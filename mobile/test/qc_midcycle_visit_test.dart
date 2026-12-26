import 'package:crabshare_mobile/core/format/dates.dart';
import 'package:crabshare_mobile/features/qc/data/qc_models.dart';
import 'package:crabshare_mobile/features/qc/data/qc_repository.dart';
import 'package:crabshare_mobile/features/qc/data/site_visit_repository.dart';
import 'package:crabshare_mobile/features/qc/visits/site_visit_report_page.dart';
import 'package:crabshare_mobile/features/qc/visits/site_visits_page.dart';
import 'package:crabshare_mobile/features/qc/visits/visit_schedule_card.dart';
import 'package:crabshare_mobile/features/qc/widgets/task_rows.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/qc_fakes.dart';

String _iso(DateTime value) => value.toUtc().toIso8601String();
String _day(DateTime value) =>
    '${value.year}-${value.month.toString().padLeft(2, '0')}-${value.day.toString().padLeft(2, '0')}';

/// Lời mời thăm trại vào khung 08:00–10:00 ngày mai, còn hai giờ để trả lời.
Map<String, dynamic> _visitJson([Map<String, dynamic> over = const {}]) {
  final now = DateTime.now();
  final slot = DateTime(now.year, now.month, now.day + 1, 8);
  return {
    ...taskJson(12, 'SiteVisit'),
    'scheduledDate': _day(slot),
    'scheduledSlotCode': 'S08_10',
    'scheduledSlotLabel': '08:00–10:00',
    'scheduleVersion': 3,
    'schedulePurpose': 'MidCycle',
    'responseStatus': 'Pending',
    'responseDueAt': _iso(now.add(const Duration(hours: 2))),
    'attemptNo': 2,
    'slotStartsAt': _iso(slot),
    'slotEndsAt': _iso(slot.add(const Duration(hours: 2))),
    'location': {'siteName': 'Trại Chà Là', 'address': 'Năm Căn, Cà Mau'},
    'requiredBoxCodes': null,
    'recheckBoxCodes': null,
    'canRespond': true,
    'canDecline': true,
    'canWithdraw': false,
    'canSubmit': false,
    'lateReasonRequired': false,
    'blockedReason': 'Nhận lịch trước khi lập biên bản.',
    ...over,
  };
}

Map<String, dynamic> _accepted([Map<String, dynamic> over = const {}]) => _visitJson({
  'responseStatus': 'Accepted',
  'canRespond': false,
  'canDecline': false,
  'canWithdraw': false,
  'blockedReason': 'Lập được biên bản từ 08:00 ngày mai.',
  'requiredBoxCodes': ['A-01-01', 'A-01-02'],
  ...over,
});

/// Đang trong khung hẹn: lập được biên bản, hết quyền báo bận.
Map<String, dynamic> _open([Map<String, dynamic> over = const {}]) =>
    _accepted({'canWithdraw': false, 'canSubmit': true, 'blockedReason': null, ...over});

FakeTaskRepository _tasksOf(List<Map<String, dynamic>> items) => FakeTaskRepository([for (final j in items) QcTask.fromJson(j)]);

List<Override> _with(FakeTaskRepository tasks, FakeSiteVisitRepository visits) => [
  qcTaskRepositoryProvider.overrideWithValue(tasks),
  siteVisitRepositoryProvider.overrideWithValue(visits),
];

const _list = SiteVisitsPage();
const _report = SiteVisitReportPage(assignmentId: 12);

Future<void> _fillReport(WidgetTester tester) async {
  await tester.tap(find.text('Chụp ảnh tại trại'));
  await tester.pumpAndSettle();
  for (final box in ['A-01-01', 'A-01-02']) {
    final button = find.descendant(of: find.byKey(ValueKey('visit-box-$box')), matching: find.text('Có cua'));
    await tester.ensureVisible(button);
    await tester.tap(button);
    await tester.pump();
  }
  final findings = find.widgetWithText(TextField, 'Nhận xét');
  await tester.ensureVisible(findings);
  await tester.enterText(findings, 'Đủ cua, nước trong.');
  await tester.pump();
}

void main() {
  test('a scheduled visit carries its slot, place and what the server allows', () {
    final t = QcTask.fromJson(_visitJson());
    expect(t.isScheduledVisit, isTrue);
    expect((t.siteName, t.siteAddress), ('Trại Chà Là', 'Năm Căn, Cà Mau'));
    expect((t.canRespond, t.canWithdraw, t.canSubmitReport, t.lateReasonRequired), (true, false, false, false));
    expect(t.blockedReason, 'Nhận lịch trước khi lập biên bản.');
    expect(t.slotEndsAt!.difference(t.slotStartsAt!), const Duration(hours: 2));
    expect(t.requiredBoxCodes, isEmpty);
  });

  test('a visit assigned before scheduling existed has no slot and its report stays open', () {
    final t = QcTask.fromJson(taskJson(12, 'SiteVisit'));
    expect(t.isScheduledVisit, isFalse);
    expect((t.canRespond, t.canWithdraw, t.canSubmitReport, t.lateReasonRequired), (false, false, true, false));
    // Việc đầu vào có lịch hẹn vẫn là việc đầu vào.
    expect(QcTask.fromJson({..._visitJson(), 'kind': 'IncomingInspection'}).isScheduledVisit, isFalse);
  });

  test('repository: answers go to the visit endpoint and a late report carries its reason', () async {
    final adapter = QcAdapter((o) => o.path.endsWith('/report') ? reportJson() : {'assignmentId': 12, 'responseStatus': 'Accepted'});
    final repo = ApiSiteVisitRepository(qcDio(adapter));

    await repo.respond(12, decision: VisitDecisions.accept, scheduleVersion: 3);
    await repo.respond(12, decision: VisitDecisions.decline, scheduleVersion: 3, reason: ' Bận việc nhà ', declineScope: VisitDecisions.scopeVisit);
    await repo.submit(
      12,
      SiteVisitInput(photo: qcPhoto(), boxCodes: const ['A-01-01'], crabsSeen: 1, findings: 'Đủ cua.', lateReason: 'Mất sóng ở trại'),
    );

    expect(adapter.requests.map((r) => '${r.method} ${r.path}'), [
      'POST /api/qc/site-visits/12/response',
      'POST /api/qc/site-visits/12/response',
      'POST /api/qc/site-visits/12/report',
    ]);
    expect(adapter.requests[0].data, {'decision': 'Accept', 'scheduleVersion': 3});
    expect(adapter.requests[1].data, {'decision': 'Decline', 'scheduleVersion': 3, 'reason': 'Bận việc nhà', 'declineScope': 'Visit'});
    expect(formFields(adapter.requests[2])['LateReason'], 'Mất sóng ở trại');
  });

  test('tasks reload at the next deadline or slot edge, otherwise every minute', () {
    final now = DateTime.now();
    Duration wait(Map<String, dynamic> over) => nextTaskReload([QcTask.fromJson(_visitJson(over))], now);
    expect(wait(const {}), const Duration(minutes: 1));
    expect(wait({'responseDueAt': _iso(now.add(const Duration(seconds: 20)))}).inSeconds, inInclusiveRange(20, 21));
    expect(wait({'slotStartsAt': _iso(now.add(const Duration(seconds: 5)))}).inSeconds, inInclusiveRange(5, 6));
    // Mốc đã qua không làm danh sách tải lại liên tục.
    expect(wait({'responseDueAt': _iso(now.subtract(const Duration(seconds: 5)))}), const Duration(minutes: 1));
    expect(nextTaskReload(const [], now), const Duration(minutes: 1));
  });

  testWidgets('an invitation shows the slot, the farm and the deadline, and is accepted in one tap', (tester) async {
    final tasks = _tasksOf([_visitJson()]);
    final visits = FakeSiteVisitRepository();
    await pumpQc(tester, _list, _with(tasks, visits));

    final t = tasks.items.single;
    expect(find.text('${formatDate(t.slotStartsAt!)} · 08:00–10:00'), findsOneWidget);
    expect(find.text('Trại Chà Là · Năm Căn, Cà Mau'), findsOneWidget);
    expect(find.text('Hạn trả lời ${formatTime(t.responseDueAt!)} ${formatDate(t.responseDueAt!)}'), findsOneWidget);
    expect(find.text('Phân lại'), findsOneWidget);
    expect(find.text('Lập biên bản'), findsNothing);
    expect(find.text('Báo bận'), findsNothing);

    tasks.items = [QcTask.fromJson(_accepted())];
    await tester.tap(find.text('Nhận lịch'));
    await tester.pumpAndSettle();

    expect(visits.answered.single, (12, 'Accept', 3, null, null));
    expect(find.text('Đã nhận lịch thăm trại Lô CS-2611-P1.'), findsOneWidget);
    expect(find.text('Đã nhận lịch'), findsOneWidget);
    expect(find.text('Lập được biên bản từ 08:00 ngày mai.'), findsOneWidget);
    expect(find.text('Nhận lịch'), findsNothing);
  });

  testWidgets('declining needs a reason and says whether only this slot or the whole visit is refused', (tester) async {
    final tasks = _tasksOf([_visitJson()]);
    final visits = FakeSiteVisitRepository();
    await pumpQc(tester, _list, _with(tasks, visits));

    await tester.tap(find.text('Từ chối'));
    await tester.pumpAndSettle();
    final confirm = find.widgetWithText(FilledButton, 'Gửi từ chối');
    expect(tester.widget<FilledButton>(confirm).onPressed, isNull);
    expect(find.text('Hệ thống vẫn có thể mời bạn ở khung khác của cùng lần thăm.'), findsOneWidget);

    await tester.tap(find.text('Không nhận lần thăm này'));
    await tester.enterText(find.widgetWithText(TextField, 'Lý do'), 'Đang công tác');
    await tester.pump();
    expect(find.text('Hệ thống không mời lại bạn cho lần thăm này.'), findsOneWidget);
    tasks.items = [];
    await tester.tap(confirm);
    await tester.pumpAndSettle();

    expect(visits.answered.single, (12, 'Decline', 3, 'Đang công tác', 'Visit'));
    expect(find.text('Chưa có lần thăm trại nào được phân cho bạn'), findsOneWidget);
  });

  testWidgets('an accepted visit cannot be withdrawn and points QC to Admin for incidents', (tester) async {
    final visits = FakeSiteVisitRepository();
    await pumpQc(tester, _list, _with(_tasksOf([_accepted()]), visits));

    expect(find.text('Báo bận'), findsNothing);
    expect(find.text('Từ chối'), findsNothing);
    expect(find.text('Nếu có sự cố, liên hệ Admin để điều phối.'), findsOneWidget);
  });

  testWidgets('a single-batch invitation hides Decline when canDecline is false', (tester) async {
    final tasks = _tasksOf([_visitJson({'canDecline': false})]);
    await pumpQc(tester, _list, _with(tasks, FakeSiteVisitRepository()));

    expect(find.text('Nhận lịch'), findsOneWidget);
    expect(find.text('Từ chối'), findsNothing);
  });

  testWidgets('past the deadline the answer buttons are gone', (tester) async {
    final late = DateTime.now().subtract(const Duration(minutes: 3));
    await pumpQc(tester, _list, _with(_tasksOf([_visitJson({'responseDueAt': _iso(late), 'canRespond': false, 'blockedReason': 'Đã quá hạn trả lời.'})]), FakeSiteVisitRepository()));
    expect(find.text('Quá hạn phản hồi'), findsOneWidget);
    expect(find.text('Đã quá hạn trả lời.'), findsOneWidget);
    expect(find.text('Nhận lịch'), findsNothing);
    expect(find.text('Từ chối'), findsNothing);
  });

  testWidgets('a schedule changed meanwhile: the server message shows and the list reloads', (tester) async {
    final tasks = _tasksOf([_visitJson()]);
    final visits = FakeSiteVisitRepository()..failRespond = apiError('Lịch đã thay đổi. Tải lại để xem lịch mới.');
    await pumpQc(tester, _list, _with(tasks, visits));
    tasks.items = [QcTask.fromJson(_visitJson({'scheduledSlotLabel': '14:00–16:00', 'scheduleVersion': 4}))];
    await tester.tap(find.text('Nhận lịch'));
    await tester.pumpAndSettle();
    expect(find.text('Lịch đã thay đổi. Tải lại để xem lịch mới.'), findsOneWidget);
    expect(find.textContaining('14:00–16:00'), findsOneWidget);
  });

  testWidgets('coming back to the app reloads the tasks', (tester) async {
    final tasks = _tasksOf([_visitJson()]);
    await pumpQc(tester, _list, _with(tasks, FakeSiteVisitRepository()));
    expect(find.byType(VisitScheduleCard), findsOneWidget);
    tasks.items = [];
    for (final state in [AppLifecycleState.inactive, AppLifecycleState.hidden, AppLifecycleState.paused, AppLifecycleState.hidden, AppLifecycleState.inactive, AppLifecycleState.resumed]) {
      tester.binding.handleAppLifecycleStateChanged(state);
    }
    await tester.pumpAndSettle();
    expect(find.byType(VisitScheduleCard), findsNothing);
  });

  testWidgets('a visit without a slot keeps the old row', (tester) async {
    await pumpQc(tester, _list, _with(_tasksOf([taskJson(12, 'SiteVisit')]), FakeSiteVisitRepository()));
    expect(find.byType(VisitTaskRow), findsOneWidget);
    expect(find.byType(VisitScheduleCard), findsNothing);
  });

  testWidgets('report page: before the slot the reason shows instead of the form', (tester) async {
    await pumpQc(tester, _report, _with(_tasksOf([_accepted()]), FakeSiteVisitRepository()));
    expect(find.text('Lập được biên bản từ 08:00 ngày mai.'), findsOneWidget);
    expect(find.text('Chụp ảnh tại trại'), findsNothing);
    expect(find.text('Báo bận'), findsNothing);
    expect(find.text('Nếu có sự cố, liên hệ Admin để điều phối.'), findsOneWidget);
  });

  testWidgets('report page: inside the slot the assigned boxes are checked and sent', (tester) async {
    final visits = FakeSiteVisitRepository();
    await pumpQc(tester, _report, _with(_tasksOf([_open()]), visits));
    expect(find.textContaining('08:00–10:00'), findsOneWidget);
    expect(find.widgetWithText(TextField, 'Lý do nộp muộn'), findsNothing);
    await _fillReport(tester);
    await tester.ensureVisible(find.text('Gửi biên bản'));
    await tester.tap(find.text('Gửi biên bản'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Gửi biên bản').last);
    await tester.pumpAndSettle();
    expect(visits.submitted.single.$2.lateReason, isNull);
    expect(find.text('Đã lập biên bản'), findsOneWidget);
  });

  testWidgets('report page: after the slot a reason for being late is required', (tester) async {
    final visits = FakeSiteVisitRepository();
    await pumpQc(tester, _report, _with(_tasksOf([_open({'lateReasonRequired': true})]), visits));
    await _fillReport(tester);
    expect(find.text('Còn thiếu: lý do nộp muộn'), findsOneWidget);
    final field = find.widgetWithText(TextField, 'Lý do nộp muộn');
    await tester.ensureVisible(field);
    await tester.enterText(field, 'Mất sóng ở trại');
    await tester.pump();
    await tester.ensureVisible(find.text('Gửi biên bản'));
    await tester.tap(find.text('Gửi biên bản'));
    await tester.pumpAndSettle();
    await tester.tap(find.widgetWithText(FilledButton, 'Gửi biên bản').last);
    await tester.pumpAndSettle();
    expect(visits.submitted.single.$2.lateReason, 'Mất sóng ở trại');
  });

  testWidgets('small phone: the invitation and the refusal sheet lay out without overflow', (tester) async {
    await pumpQc(tester, _list, _with(_tasksOf([_visitJson()]), FakeSiteVisitRepository()), size: smallPhone);
    await tester.tap(find.text('Từ chối'));
    await tester.pumpAndSettle();
    expect(tester.takeException(), isNull);
  });
}
