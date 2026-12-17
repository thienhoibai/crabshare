import 'package:crabshare_mobile/app/routes.dart';
import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/features/account/account_page.dart';
import 'package:crabshare_mobile/features/qc/data/grading_models.dart';
import 'package:crabshare_mobile/features/qc/data/grading_repository.dart';
import 'package:crabshare_mobile/features/qc/data/incoming_repository.dart';
import 'package:crabshare_mobile/features/qc/data/qc_models.dart';
import 'package:crabshare_mobile/features/qc/data/qc_repository.dart';
import 'package:crabshare_mobile/features/qc/data/site_visit_repository.dart';
import 'package:crabshare_mobile/features/qc/grading/grading_list_page.dart';
import 'package:crabshare_mobile/features/qc/incoming/incoming_list_page.dart';
import 'package:crabshare_mobile/features/qc/qc_routes.dart';
import 'package:crabshare_mobile/features/qc/tasks/qc_tasks_page.dart';
import 'package:crabshare_mobile/features/qc/visits/site_visits_page.dart';
import 'package:crabshare_mobile/features/qc/widgets/task_rows.dart';
import 'package:crabshare_mobile/shared/widgets/nav_shell.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/qc_fakes.dart';

List<QcTask> _tasks() => [
  QcTask.fromJson(taskJson(1, 'IncomingInspection', targetId: 40)),
  QcTask.fromJson(taskJson(2, 'GradingSession')),
  QcTask.fromJson(taskJson(3, 'SecondReview', targetId: 501)),
  QcTask.fromJson(taskJson(4, 'SecondReview', targetId: 502)),
  QcTask.fromJson(taskJson(5, 'SiteVisit')),
  QcTask.fromJson(taskJson(6, 'Dispatch')),
];

List<Override> _overrides(List<QcTask> tasks) => [
  qcTaskRepositoryProvider.overrideWithValue(FakeTaskRepository(tasks)),
  incomingRepositoryProvider.overrideWithValue(FakeIncomingRepository(GoodsReceipt.fromJson(receiptJson(declared: 40, accepted: 10, rejected: 2)))),
  gradingRepositoryProvider.overrideWithValue(
    FakeGradingRepository([
      GradeDecision.fromJson(decisionJson(no: 'GD1', crab: 'CU00000001')),
      GradeDecision.fromJson(decisionJson(no: 'GD2', crab: 'CU00000002', createdAt: '2026-11-12T03:05:00Z')),
    ]),
  ),
  siteVisitRepositoryProvider.overrideWithValue(FakeSiteVisitRepository()),
];

void main() {
  test('repository reads my tasks and the public batch head', () async {
    final adapter = QcAdapter((o) => o.path == '/api/qc/tasks' ? [taskJson(5, 'SiteVisit', targetId: 9)] : batchJson());
    final repo = ApiQcTaskRepository(qcDio(adapter));

    final task = (await repo.tasks()).single;
    expect((task.assignmentId, task.kind, task.batchCode, task.targetId), (5, 'SiteVisit', 'CS-2611-P1', 9));
    expect(task.assignedAt, DateTime.utc(2026, 11, 12, 2));

    final head = await repo.batchHead('CS-2611-P1');
    expect((head.title, head.crabType, head.executorName), ('Cua gạch Năm Căn', 'RoeCrab', 'Trại Út Hiền'));
    expect(adapter.requests.map((r) => '${r.method} ${r.path}'), ['GET /api/qc/tasks', 'GET /api/batches/CS-2611-P1']);
  });

  test('an incoming task finds its receipt number among my open receipts of the batch', () {
    final receipts = [
      GoodsReceipt.fromJson(receiptJson(no: 'GR-DONE', status: 'Completed')),
      GoodsReceipt.fromJson(receiptJson(no: 'GR-OTHER', qcUser: 99)),
      GoodsReceipt.fromJson(receiptJson(no: 'GR-A')),
      GoodsReceipt.fromJson(receiptJson(no: 'GR-B')),
    ];
    final tasks = [
      QcTask.fromJson(taskJson(2, 'IncomingInspection', targetId: 41)),
      QcTask.fromJson(taskJson(1, 'IncomingInspection', targetId: 40)),
      QcTask.fromJson(taskJson(3, 'IncomingInspection', targetId: 42)),
    ];
    final rows = matchReceipts(tasks, receipts, qcUserId);
    expect([for (final r in rows) (r.task.assignmentId, r.receipt?.receiptNo)], [(1, 'GR-A'), (2, 'GR-B'), (3, null)]);
  });

  test('server messages lose their rule numbers; numbers use the Vietnamese comma', () {
    expect(qcErrorMessage(apiError('Bạn không được phân công thăm trại này (BR-017, BR-233).')), 'Bạn không được phân công thăm trại này.');
    expect(formatNum(412.34, 1), '412,3');
    expect(formatNum(null), '—');
    expect(parseDecimal('412,5'), 412.5);
  });

  testWidgets('tasks tab: four counts and the rows grouped by kind', (tester) async {
    await pumpQc(tester, const QcTasksPage(), _overrides(_tasks()));

    expect(find.text('Việc được giao'), findsOneWidget);
    // Bốn ô số: nhãn loại việc xuất hiện ở ô số và ở tên nhóm.
    for (final label in ['Kiểm đầu vào', 'Duyệt phân hạng', 'Xác nhận lần hai', 'Thăm trại giữa vụ']) {
      expect(find.text(label), findsNWidgets(2), reason: label);
    }
    expect(find.byType(IncomingTaskRow), findsOneWidget);
    expect(find.text('GR0000000001'), findsOneWidget);
    expect(find.text('12 / 40 con · loại 2', findRichText: true), findsOneWidget);
    // Hai việc xác nhận lần hai của cùng một Lô gom thành một hàng.
    expect(find.byType(GradingTaskRow), findsNWidgets(2));
    expect(find.text('2 chờ xác nhận'), findsOneWidget);
    expect(find.text('2 chờ duyệt'), findsOneWidget);
    expect(find.byType(VisitTaskRow), findsOneWidget);
    expect(find.text('Việc khác · 1'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('small phone: the task rows lay out without overflow', (tester) async {
    await pumpQc(tester, const QcTasksPage(), _overrides(_tasks()), size: smallPhone);
    expect(find.byType(GradingTaskRow), findsNWidgets(2));
    expect(tester.takeException(), isNull);
  });

  testWidgets('tasks tab: one sentence when nothing waits', (tester) async {
    await pumpQc(tester, const QcTasksPage(), _overrides(const []));
    expect(find.text('Chưa có việc nào chờ bạn'), findsOneWidget);
    expect(find.byType(GradingTaskRow), findsNothing);
  });

  testWidgets('list tabs show only their kinds', (tester) async {
    await pumpQc(tester, const IncomingListPage(), _overrides(_tasks()));
    expect(find.byType(IncomingTaskRow), findsOneWidget);
    expect(find.byType(GradingTaskRow), findsNothing);

    await pumpQc(tester, const GradingListPage(), _overrides(_tasks()));
    expect(find.byType(GradingTaskRow), findsNWidgets(2));
    expect(find.text('Mở Lô khác theo mã'), findsOneWidget);

    await pumpQc(tester, const SiteVisitsPage(), _overrides(const []));
    expect(find.text('Chưa có lần thăm trại nào được phân cho bạn'), findsOneWidget);
  });

  testWidgets('routes: four tabs with the account tab, centre button opens site visits, rows open work screens', (tester) async {
    tester.view.physicalSize = const Size(1080, 2400);
    tester.view.devicePixelRatio = 2.5;
    addTearDown(tester.view.reset);
    final router = GoRouter(initialLocation: Routes.qcTasks, routes: qcRoutes());
    addTearDown(router.dispose);
    await tester.pumpWidget(
      ProviderScope(
        overrides: [...qcBaseOverrides(), ..._overrides(_tasks())],
        child: MaterialApp.router(theme: buildAppTheme(), routerConfig: router),
      ),
    );
    await tester.pumpAndSettle();
    expect(find.byType(NavShell), findsOneWidget);
    expect(find.byType(QcTasksPage), findsOneWidget);
    // Nút giữa có chữ để ai cũng hiểu nó mở Thăm trại.
    expect(find.text('Thăm trại'), findsOneWidget);

    router.go(Routes.qcIncoming);
    await tester.pumpAndSettle();
    expect(find.byType(IncomingListPage), findsOneWidget);
    router.go(Routes.qcGrading);
    await tester.pumpAndSettle();
    expect(find.byType(GradingListPage), findsOneWidget);
    router.go(Routes.qcAccount);
    await tester.pumpAndSettle();
    expect(find.byType(AccountPage), findsOneWidget);
    expect(find.text('Lê Kiểm'), findsOneWidget);

    await tester.tap(find.byIcon(Icons.place_rounded));
    await tester.pumpAndSettle();
    expect(find.byType(SiteVisitsPage), findsOneWidget);
    await tester.tap(find.byType(VisitTaskRow));
    await tester.pumpAndSettle();
    expect(router.state.uri.toString(), Routes.qcSiteVisit(5, batchCode: 'CS-2611-P1'));
    expect(find.text('Còn thiếu: ảnh, hộp đã xem, số cua, nhận xét'), findsOneWidget);

    router.go(Routes.qcReceipt('GR0000000001', batchCode: 'CS-2611-P1'));
    await tester.pumpAndSettle();
    expect(find.text('Đã kiểm 12 / 40 con'), findsOneWidget);
    router.go(Routes.qcGradingBatch('CS-2611-P1'));
    await tester.pumpAndSettle();
    expect(find.text('Con 1 / 2'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('PO schedule task: shows before GR and lets QC accept or decline with reason', (tester) async {
    final poTask = QcTask.fromJson({
      'assignmentId': 91,
      'kind': 'IncomingInspection',
      'batchCode': 'CS-2611-P1',
      'targetType': 'ProcurementOrder',
      'targetId': 55,
      'assignedAt': '2026-12-14T02:00:00Z',
      'poNo': 'PO2612V299',
      'scheduledDate': '2026-12-20',
      'scheduledSlotCode': 'S08_10',
      'scheduledSlotLabel': '08:00–10:00',
      'scheduleVersion': 2,
      'schedulePurpose': 'Initial',
      'responseStatus': 'Pending',
      'expectedCount': 40,
      'supplierName': 'Vựa Năm Căn A',
      'responseDueAt': DateTime.now().toUtc().add(const Duration(hours: 2)).toIso8601String(),
      'attemptNo': 2,
      'maxAutoAttempts': 3,
    });
    final repo = FakeTaskRepository([poTask]);
    await pumpQc(tester, const QcTasksPage(), [
      qcTaskRepositoryProvider.overrideWithValue(repo),
      incomingRepositoryProvider.overrideWithValue(FakeIncomingRepository(GoodsReceipt.fromJson(receiptJson()))),
      gradingRepositoryProvider.overrideWithValue(FakeGradingRepository(const [])),
      siteVisitRepositoryProvider.overrideWithValue(FakeSiteVisitRepository()),
    ]);

    expect(find.textContaining('PO2612V299'), findsOneWidget);
    expect(find.textContaining('08:00–10:00'), findsOneWidget);
    expect(find.textContaining('Lượt 2/3'), findsOneWidget);
    expect(find.textContaining('Hạn phản hồi trước'), findsOneWidget);

    await tester.tap(find.text('Nhận lịch'));
    await tester.pumpAndSettle();
    expect(repo.responded, [(91, 'Accept', 2, null)]);

    await tester.tap(find.text('Từ chối'));
    await tester.pumpAndSettle();
    await tester.enterText(find.widgetWithText(TextField, 'Lý do từ chối *'), 'Bận trạm khác');
    await tester.pump();
    await tester.tap(find.text('Xác nhận từ chối'));
    await tester.pumpAndSettle();
    expect(repo.responded.last, (91, 'Decline', 2, 'Bận trạm khác'));
    expect(tester.takeException(), isNull);
  });

  testWidgets('PO schedule check-in & reschedule proposal card work', (tester) async {
    final acceptedPo = QcTask.fromJson({
      'assignmentId': 92,
      'kind': 'IncomingInspection',
      'batchCode': 'CS-2611-P1',
      'targetType': 'ProcurementOrder',
      'targetId': 56,
      'assignedAt': '2026-12-14T02:00:00Z',
      'poNo': 'PO2612V287',
      'scheduledDate': '2026-12-20',
      'scheduledSlotCode': 'S08_10',
      'scheduledSlotLabel': '08:00–10:00',
      'scheduleVersion': 1,
      'schedulePurpose': 'Initial',
      'responseStatus': 'Accepted',
      'expectedCount': 40,
      'supplierName': 'Vựa Năm Căn A',
    });
    final proposal = QcTask.fromJson({
      'assignmentId': 93,
      'kind': 'IncomingInspection',
      'batchCode': 'CS-2611-P1',
      'targetType': 'ProcurementOrderReschedule',
      'targetId': 57,
      'assignedAt': '2026-12-14T03:00:00Z',
      'poNo': 'PO2612V288',
      'scheduledDate': '2026-12-21',
      'scheduledSlotCode': 'S14_16',
      'scheduledSlotLabel': '14:00–16:00',
      'scheduleVersion': 2,
      'schedulePurpose': 'Initial',
      'responseStatus': 'Pending',
      'expectedCount': 40,
      'supplierName': 'Vựa Năm Căn A',
      'previousScheduledDate': '2026-12-20',
      'previousScheduledSlotLabel': '08:00–10:00',
      'rescheduleReason': 'Xe vận chuyển giao trễ',
    });
    final repo = FakeTaskRepository([acceptedPo, proposal]);
    await pumpQc(tester, const QcTasksPage(), [
      qcTaskRepositoryProvider.overrideWithValue(repo),
      incomingRepositoryProvider.overrideWithValue(FakeIncomingRepository(GoodsReceipt.fromJson(receiptJson()))),
      gradingRepositoryProvider.overrideWithValue(FakeGradingRepository(const [])),
      siteVisitRepositoryProvider.overrideWithValue(FakeSiteVisitRepository()),
    ]);

    expect(find.textContaining('Đề nghị đổi lịch · PO2612V288'), findsOneWidget);
    expect(find.textContaining('Lịch cũ: 2026-12-20 · 08:00–10:00'), findsOneWidget);
    expect(find.textContaining('Lý do: Xe vận chuyển giao trễ'), findsOneWidget);

    await tester.ensureVisible(find.text('Xác nhận đã có mặt tại trại'));
    await tester.tap(find.text('Xác nhận đã có mặt tại trại'));
    await tester.pumpAndSettle();
    expect(repo.checkedIn, [92]);

    await tester.ensureVisible(find.text('Chấp nhận đổi'));
    await tester.tap(find.text('Chấp nhận đổi'));
    await tester.pumpAndSettle();
    expect(repo.responded, [(93, 'Accept', 2, null)]);
    expect(tester.takeException(), isNull);
  });
}
