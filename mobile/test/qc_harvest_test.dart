import 'dart:convert';

import 'package:crabshare_mobile/core/capture/location_reader.dart';
import 'package:crabshare_mobile/features/operator/data/holding_models.dart' show crabEventLabel, leaveReasonLabel;
import 'package:crabshare_mobile/features/operator/measure/work_common.dart';
import 'package:crabshare_mobile/features/operator/measure/measure_page.dart';
import 'package:crabshare_mobile/features/operator/measure/measure_repository.dart';
import 'package:crabshare_mobile/features/qc/data/grading_models.dart';
import 'package:crabshare_mobile/features/qc/data/grading_repository.dart';
import 'package:crabshare_mobile/features/qc/data/harvest_repository.dart';
import 'package:crabshare_mobile/features/qc/data/qc_models.dart';
import 'package:crabshare_mobile/features/qc/data/qc_repository.dart';
import 'package:crabshare_mobile/features/qc/data/weigh_repository.dart';
import 'package:crabshare_mobile/features/qc/grading/grading_batch_page.dart';
import 'package:crabshare_mobile/features/qc/widgets/task_rows.dart';
import 'package:crabshare_mobile/shared/status_labels.dart' show statusLabel;
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/qc_fakes.dart' hide crabJson, decisionJson;
import 'helpers/qc_fakes.dart' as qc show decisionJson;
import 'helpers/work_fakes.dart' hide decisionJson;
import 'qc_weigh_test.dart' show FakeWeighRepository;

/// Buổi kiểm thu hoạch trên điện thoại (WF-03, Q1–Q5). Máy chủ được giả lập; quy tắc đã kiểm ở test tích hợp backend.
const _code = 'CS-2611-P1';
const _page = GradingBatchPage(batchCode: _code);

HarvestVisit _visit({
  String? responseStatus = 'Accepted',
  bool canRespond = false,
  bool canCheckIn = false,
  bool arrivedToday = false,
  bool harvestStarted = false,
  bool paused = false,
  bool canMeasure = false,
  bool canDecide = false,
  bool canPause = false,
  bool canReportMissingCrab = false,
  bool canStartHarvest = false,
  bool canReportQcMissing = false,
  String? startBlockedReason,
  List<HarvestIncident> incidents = const [],
  DateTime? endsAt,
}) => HarvestVisit(
  batchCode: _code,
  applies: true,
  scheduledDate: '2026-11-12',
  slotLabel: '08:00–10:00',
  siteName: 'Trại cua Năm Căn',
  scheduleVersion: 3,
  assignmentId: 1,
  qcName: 'Lê Kiểm',
  responseStatus: responseStatus,
  canRespond: canRespond,
  canCheckIn: canCheckIn,
  arrivedToday: arrivedToday,
  arrivedAt: arrivedToday ? DateTime.utc(2026, 11, 12, 1) : null,
  harvestStartedAt: harvestStarted ? DateTime.utc(2026, 11, 12, 2) : null,
  paused: paused,
  canMeasure: canMeasure,
  canDecide: canDecide,
  canPause: canPause,
  canReportMissingCrab: canReportMissingCrab,
  canStartHarvest: canStartHarvest,
  canReportQcMissing: canReportQcMissing,
  startBlockedReason: startBlockedReason,
  incidents: incidents,
  checkInOpensAt: endsAt?.subtract(const Duration(hours: 3)),
  endsAt: endsAt,
);

class _Tasks extends FakeTaskRepository {
  _Tasks() : super(const []);
  @override
  Future<List<QcTask>> tasks() async => [QcTask.fromJson(taskJson(1, 'GradingSession'))];
}

/// Lô lưu nuôi đang thanh lý sớm.
class _Liquidating extends FakeGradingRepository {
  _Liquidating() : super([]);
  @override
  Future<GradingSummary> summary(String batchCode) async =>
      GradingSummary.fromJson({...summaryJson(draft: 0, notMeasured: 3), 'batchStatus': 'Liquidating'});
}

List<Override> _overrides(FakeMeasureRepository measure, {List<GradeDecision> decisions = const [], GradingRepository? grading}) => [
  qcTaskRepositoryProvider.overrideWithValue(_Tasks()),
  gradingRepositoryProvider.overrideWithValue(grading ?? FakeGradingRepository([...decisions])),
  measureRepositoryProvider.overrideWithValue(measure),
  weighRepositoryProvider.overrideWithValue(FakeWeighRepository()),
];

FakeMeasureRepository _measure() => FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()));

Finder _button(String label) => find.ancestor(of: find.text(label), matching: find.bySubtype<ButtonStyleButton>());

Future<void> _tap(WidgetTester tester, Finder finder) async {
  await tester.ensureVisible(finder.last);
  await tester.tap(finder.last);
  await tester.pumpAndSettle();
}

void main() {
  test('a lost crab reads in Vietnamese wherever its history is shown', () {
    expect(statusLabel('crabInventory', 'Lost'), 'Thất thoát');
    expect(crabEventLabel('Lost'), 'Thất thoát');
    expect(leaveReasonLabel('Lost'), 'Thất thoát');
  });

  test('repository: every harvest call carries the data the server checks', () async {
    final (dio, requests) = recordingDio((o) => o.path.endsWith('/check-in') ? {'status': 'CheckedIn'} : null);
    final repo = ApiHarvestRepository(dio);
    final visit = _visit();

    await repo.visit(_code);
    await repo.respond(visit, action: 'Decline', reason: 'Trùng lịch');
    final arrived = await repo.checkIn(
      visit,
      location: LocationSample(latitude: 8.602, longitude: 104.958, accuracyM: 12, sampledAt: DateTime.utc(2026, 11, 12, 1)),
    );
    await repo.pause(_code, 'PowerCut', null);
    await repo.resume(_code);
    await repo.report(_code, 'QcNoShow');
    await repo.reportMissingCrab(_code, crabCode: 'CU1', slotCode: 'A-01', note: 'Hộp mở', photo: qcPhoto());
    await repo.explain(71, choice: 'Found', photo: qcPhoto());

    expect(arrived, isTrue);
    // Máy chủ đọc độ chính xác là số nguyên: "12.0" trong JSON bị từ chối trước khi tới nghiệp vụ.
    expect(jsonEncode(requests[2].data), contains('"accuracyM":12,'));
    expect(requests.map((r) => '${r.method} ${r.path}'), [
      'GET /api/batches/$_code/harvest-visit',
      'POST /api/qc/harvest-assignments/1/respond',
      'POST /api/qc/batches/$_code/grading/check-in',
      'POST /api/qc/batches/$_code/grading/pause',
      'POST /api/qc/batches/$_code/grading/resume',
      'POST /api/batches/$_code/harvest-incidents',
      'POST /api/qc/batches/$_code/harvest-incidents/missing-crab',
      'POST /api/harvest-incidents/71/explanation',
    ]);
    expect(requests[1].data, {'action': 'Decline', 'reason': 'Trùng lịch', 'scheduleVersion': 3});
    expect(requests[2].data, {
      'assignmentId': 1,
      'scheduleVersion': 3,
      'latitude': 8.602,
      'longitude': 104.958,
      'accuracyM': 12,
      'sampledAt': '2026-11-12T01:00:00.000Z',
      'requestVerification': false,
      'note': null,
    });
    expect(requests[3].data, {'reason': 'PowerCut', 'note': null});
    expect(requests[5].data, {'kind': 'QcNoShow', 'note': null});
    Map<String, String> fields(RequestOptions r) => {for (final f in (r.data as FormData).fields) f.key: f.value};
    expect(fields(requests[6]), {'crabCode': 'CU1', 'slotCode': 'A-01', 'note': 'Hộp mở'});
    expect((requests[6].data as FormData).files.single.key, 'photo');
    expect(fields(requests[7]), {'choice': 'Found'});
    expect((requests[7].data as FormData).files.single.key, 'photo');
  });

  testWidgets('accept the invitation, then check in with one location reading', (tester) async {
    final harvest = FakeHarvestRepository(_visit(responseStatus: 'Pending', canRespond: true))..next = _visit(canCheckIn: true);
    final location = FakeLocation();
    await pumpQc(tester, _page, _overrides(_measure()), harvest: harvest, location: location);
    expect(find.text('Buổi thu hoạch'), findsOneWidget);
    expect(location.reads, 0);

    await _tap(tester, _button('Nhận lịch'));
    harvest.next = _visit(arrivedToday: true);
    await _tap(tester, _button('Tôi đã có mặt tại trại'));

    expect(harvest.calls, ['respond:Accept:v3', 'checkin:8.602,104.958']);
    expect(location.reads, 1);
    expect(find.textContaining('Chờ người nuôi bấm Bắt đầu thu hoạch'), findsWidgets);
  });

  testWidgets('a refused location shows why, allows a retry and a request for Admin to verify', (tester) async {
    final harvest = FakeHarvestRepository(_visit(canCheckIn: true))
      ..failCheckIn = DioException(
        requestOptions: RequestOptions(),
        response: Response(requestOptions: RequestOptions(), statusCode: 422, data: {'detail': 'Bạn đang cách điểm hẹn 1.250 m.'}),
      );
    await pumpQc(tester, _page, _overrides(_measure()), harvest: harvest);

    await _tap(tester, _button('Tôi đã có mặt tại trại'));
    expect(find.textContaining('cách điểm hẹn 1.250 m'), findsWidgets);
    expect(_button('Thử lại'), findsOneWidget);
    await _tap(tester, _button('Yêu cầu Admin xác minh'));
    await tester.enterText(find.byType(TextField).last, 'Trại bên kia sông');
    await _tap(tester, _button('Gửi yêu cầu'));

    expect(harvest.calls, ['checkin-refused:8.602,104.958', 'verify:8.602,104.958:Trại bên kia sông']);
  });

  testWidgets('before check-in nothing can be weighed or approved', (tester) async {
    final harvest = FakeHarvestRepository(_visit(canCheckIn: true));
    final overrides = _overrides(_measure(), decisions: [GradeDecision.fromJson(qc.decisionJson(no: 'GD-1', crab: 'CU1'))]);
    await pumpQc(tester, _page, overrides, harvest: harvest);

    // Có con đang chờ duyệt nên trang mở tab Chờ duyệt trước.
    expect(find.textContaining('nên chưa chốt được con này'), findsOneWidget);
    await _tap(tester, find.textContaining('Cân ·'));
    expect(find.text('Điểm danh ở thẻ Buổi thu hoạch phía trên rồi mới cân được.'), findsOneWidget);
    expect(find.text('Chọn cua cần đo'), findsNothing);
    await _tap(tester, find.textContaining('Chờ duyệt ·'));
    expect(find.textContaining('nên chưa chốt được con này'), findsOneWidget);
    expect(_button('Duyệt'), findsNothing);
  });

  testWidgets('after the slot has passed it says to contact Admin, not when check-in opens', (tester) async {
    final harvest = FakeHarvestRepository(_visit(endsAt: DateTime.now().subtract(const Duration(hours: 1))));
    await pumpQc(tester, _page, _overrides(_measure()), harvest: harvest);

    expect(find.text('Đã quá khung giờ hẹn. Liên hệ Quản trị viên để đổi lịch.'), findsOneWidget);
    expect(find.textContaining('Điểm danh mở từ'), findsNothing);
  });

  testWidgets('a liquidating lot not yet started opens no weighing turn and says why', (tester) async {
    final harvest = FakeHarvestRepository(_visit(arrivedToday: true));
    await pumpQc(tester, _page, _overrides(_measure(), grading: _Liquidating()), harvest: harvest);

    expect(find.textContaining('Lô chưa bắt đầu thu hoạch nên chưa mở lượt cân mới.'), findsOneWidget);
    expect(find.textContaining('Cân · '), findsNothing);
  });

  testWidgets('pause to hand over', (tester) async {
    final harvest = FakeHarvestRepository(_visit(arrivedToday: true, harvestStarted: true, canMeasure: true, canPause: true));
    await pumpQc(tester, _page, _overrides(_measure()), harvest: harvest);
    harvest.next = _visit(arrivedToday: true, harvestStarted: true, paused: true);

    await _tap(tester, _button('Sự cố và tạm dừng'));
    await _tap(tester, find.text('Tạm dừng'));
    await _tap(tester, find.text('Cần bàn giao'));
    await _tap(tester, _button('Tạm dừng'));

    expect(harvest.calls, ['pause:Handover:']);
    expect(find.textContaining('Buổi kiểm đang tạm dừng'), findsWidgets);
  });

  testWidgets('a missing crab needs the crab and a photo of the empty box', (tester) async {
    final harvest = FakeHarvestRepository(
      _visit(arrivedToday: true, harvestStarted: true, canMeasure: true, canReportMissingCrab: true),
    );
    await pumpQc(tester, _page, _overrides(_measure()), harvest: harvest);

    await _tap(tester, _button('Sự cố và tạm dừng'));
    await _tap(tester, find.text('Báo không tìm thấy cua'));
    expect(tester.widget<ButtonStyleButton>(_button('Gửi báo cáo')).onPressed, isNull);
    await _tap(tester, find.text('Hộp 1703 · CU2611P103'));
    expect(tester.widget<ButtonStyleButton>(_button('Gửi báo cáo')).onPressed, isNull);
    await _tap(tester, _button('Chụp hộp trống'));
    await _tap(tester, _button('Gửi báo cáo'));

    // Gửi kèm hộp đang thấy để máy chủ từ chối khi cua đã đổi hộp.
    expect(harvest.calls, ['missing:CU2611P103@1703:']);
  });

  testWidgets('the farmer cannot start harvest until the inspector arrived, and can report a no-show', (tester) async {
    usePhoneScreen(tester);
    final harvest = FakeHarvestRepository(
      _visit(startBlockedReason: 'Người kiểm chưa điểm danh tại trại.', canReportQcMissing: true),
    );
    final repo = FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson(status: 'InProduction')));
    await tester.pumpWidget(workApp(const MeasurePage(batchCode: _code), measure: repo, harvest: harvest));
    await tester.pumpAndSettle();

    expect(find.text('Người kiểm chưa điểm danh tại trại.'), findsOneWidget);
    expect(tester.widget<ButtonStyleButton>(_button('Bắt đầu thu hoạch')).onPressed, isNull);
    await _tap(tester, _button('Báo người kiểm chưa đến'));
    expect(harvest.calls, ['report:QcNoShow:']);
  });

  testWidgets('the farmer starts harvest on a lot under early liquidation', (tester) async {
    usePhoneScreen(tester);
    final harvest = FakeHarvestRepository(_visit(arrivedToday: true, canStartHarvest: true));
    final repo = FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson(status: 'Liquidating')));
    await tester.pumpWidget(workApp(const MeasurePage(batchCode: _code), measure: repo, harvest: harvest));
    await tester.pumpAndSettle();

    await _tap(tester, _button('Bắt đầu thu hoạch'));
    await _tap(tester, _button('Bắt đầu thu hoạch'));
    expect(repo.calls, contains('start:$_code'));
  });

  testWidgets('the farmer explains an empty box', (tester) async {
    usePhoneScreen(tester);
    final harvest = FakeHarvestRepository(
      _visit(
        harvestStarted: true,
        incidents: const [
          HarvestIncident(id: 71, kind: 'MissingCrab', kindLabel: 'Không tìm thấy cua', status: 'Open', crabCode: 'CU1', slotCode: 'A-01'),
        ],
      ),
    );
    await tester.pumpWidget(workApp(const MeasurePage(batchCode: _code), measure: _measure(), harvest: harvest));
    await tester.pumpAndSettle();

    await _tap(tester, _button('Giải trình'));
    expect(tester.widget<ButtonStyleButton>(_button('Gửi giải trình')).onPressed, isNull);
    await _tap(tester, find.text('Đã tìm thấy'));
    await _tap(tester, _button('Gửi giải trình'));
    expect(harvest.calls, ['explain:71:Found:']);
  });

  testWidgets('an unanswered harvest invitation is marked in the task list', (tester) async {
    final task = QcTask.fromJson({
      ...taskJson(1, 'GradingSession'),
      'schedulePurpose': 'Harvest',
      'responseStatus': 'Pending',
      'scheduledDate': '2026-11-12',
      'scheduledSlotLabel': '08:00–10:00',
    });
    await pumpQc(tester, Scaffold(body: GradingTaskRow(task: task)), _overrides(_measure()));
    expect(find.text('Chờ bạn nhận lịch'), findsOneWidget);
    expect(find.textContaining('08:00–10:00 · 12/11'), findsOneWidget);
  });
}
