import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:crabshare_mobile/features/operator/measure/measure_models.dart';
import 'package:crabshare_mobile/features/operator/measure/measure_repository.dart';
import 'package:crabshare_mobile/features/operator/measure/work_common.dart';
import 'package:crabshare_mobile/features/qc/data/grading_repository.dart';
import 'package:crabshare_mobile/features/qc/data/qc_models.dart';
import 'package:crabshare_mobile/features/qc/data/qc_repository.dart';
import 'package:crabshare_mobile/features/qc/data/weigh_repository.dart';
import 'package:crabshare_mobile/features/qc/grading/grading_batch_page.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/qc_fakes.dart' hide crabJson, decisionJson;
import 'helpers/work_fakes.dart' show FakeMeasureRepository, crabJson, deviceJson, recordingDio, sessionDetailJson, sessionJson, workBatchJson;

const _code = 'CS-2611-P1';
const _page = GradingBatchPage(batchCode: _code);

/// Cân phân hạng của Nhân viên kiểm phẩm trên điện thoại: điểm danh, giữ trạm, mở lượt, cân tay.
class FakeWeighRepository implements WeighRepository {
  FakeWeighRepository({this.stationList = const []});
  List<Map<String, dynamic>> stationList;
  StationWorkState current = const StationWorkState();
  final calls = <String>[];
  bool arrived = false;

  @override
  Future<void> checkIn(String batchCode) async {
    calls.add('checkin');
    arrived = true;
  }

  @override
  Future<List<Station>> stations(String batchCode) async => [for (final j in stationList) Station.fromJson(j)];
  @override
  Future<StationRuntimeReport> runtime(String batchCode, String stationCode) async => const StationRuntimeReport(
    fresh: true,
    hardwareOnline: true,
    busy: false,
    calibrationValid: true,
    sessionNo: 'MS1',
    crabTag: 'CS-2611-P1-001',
    webStartReady: true,
  );
  @override
  Future<StationWorkState> work(String batchCode, String stationCode) async => current;
  @override
  Future<void> setWork(String batchCode, String stationCode, {required String? expectedId, required bool hold}) async {
    calls.add('work:$expectedId:$hold');
    current = hold ? StationWorkState(id: 'w1', mode: 'Grading', reference: batchCode) : const StationWorkState();
  }

  @override
  Future<MeasureSession> openAtStation(
    String batchCode,
    String stationCode, {
    required String crabCode,
    required String? prefix,
    required int number,
  }) async {
    calls.add('open:$crabCode:${prefix ?? ''}#$number');
    return MeasureSession.fromJson(sessionJson(crabCode: crabCode));
  }

  @override
  Future<StationCommandStatus> start(String batchCode, String stationCode, String sessionNo) async {
    calls.add('start:$sessionNo');
    return const StationCommandStatus(id: 1, status: 'Pending');
  }
}

class _Tasks extends FakeTaskRepository {
  _Tasks(this.weigh) : super(const []);
  final FakeWeighRepository weigh;
  @override
  Future<List<QcTask>> tasks() async => [
    QcTask.fromJson({...taskJson(1, 'GradingSession'), 'arrivedAt': weigh.arrived ? '2026-11-12T02:30:00Z' : null}),
  ];
}

List<Override> _overrides(FakeWeighRepository weigh, FakeMeasureRepository measure) => [
  qcTaskRepositoryProvider.overrideWithValue(_Tasks(weigh)),
  gradingRepositoryProvider.overrideWithValue(FakeGradingRepository([])),
  measureRepositoryProvider.overrideWithValue(measure),
  weighRepositoryProvider.overrideWithValue(weigh),
];

WaitingCrab _crab(String code, [String? tag]) =>
    WaitingCrab(crabCode: code, slotCode: null, receivedWeightG: null, gradeAiPrefix: tag == null ? null : 'LA', gradeAiTag: tag);

FakeMeasureRepository _measure() => FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()));

void main() {
  test('repository: check-in, station and session calls go through the batch of the inspector', () async {
    final (dio, requests) = recordingDio((o) {
      if (o.path.endsWith('/devices')) return [deviceJson()];
      if (o.path.endsWith('/measurement-sessions')) return sessionJson();
      return {'id': 1, 'status': 'Pending'};
    });
    final repo = ApiWeighRepository(dio);
    await repo.checkIn(_code);
    await repo.stations(_code);
    await repo.setWork(_code, 'ST-NC-01', expectedId: null, hold: true);
    await repo.setWork(_code, 'ST-NC-01', expectedId: 'w1', hold: false);
    await repo.openAtStation(_code, 'ST-NC-01', crabCode: 'CU1', prefix: 'LA', number: 2);
    await repo.openAtStation(_code, 'ST-NC-01', crabCode: 'CU1', prefix: null, number: 1);
    await repo.start(_code, 'ST-NC-01', 'MS1');
    expect(requests.map((r) => '${r.method} ${r.path}'), [
      'POST /api/qc/batches/$_code/grading/check-in',
      'GET /api/qc/batches/$_code/devices',
      'PUT /api/qc/batches/$_code/devices/ST-NC-01/work',
      'PUT /api/qc/batches/$_code/devices/ST-NC-01/work',
      'POST /api/measurement-sessions',
      'POST /api/measurement-sessions',
      'POST /api/qc/batches/$_code/devices/ST-NC-01/measurement-sessions/MS1/start',
    ]);
    expect(requests[2].data, {'expectedId': null, 'mode': 'Grading', 'reference': _code});
    expect(requests[3].data, {'expectedId': 'w1', 'mode': null, 'reference': null});
    expect(requests[4].data, {
      'crabCode': 'CU1',
      'batchCode': _code,
      'gradeAiPrefix': 'LA',
      'crabNumber': 2,
      'stationCode': 'ST-NC-01',
      'procedure': 'Station',
    });
    // Lô chưa có mã trên trạm: bỏ trống để máy chủ cấp, không gửi mã lô.
    expect(requests[5].data, {
      'crabCode': 'CU1',
      'batchCode': _code,
      'crabNumber': 1,
      'stationCode': 'ST-NC-01',
      'procedure': 'Station',
    });
  });

  test('a crab keeps its tag; the others take the lowest free numbers in order', () {
    final crabs = [_crab('C3'), _crab('C1'), _crab('C2', 'LA-001')];
    expect(stationTagsOf(crabs, crabs).prefix, 'LA');
    expect(stationTagsOf(crabs, crabs).numbers, {'C1': 2, 'C2': 1, 'C3': 3});
  });

  test('the number of a graded crab is never given to another one', () {
    final waiting = [_crab('C3'), _crab('C4', 'LA-004')];
    final all = [_crab('C1', 'LA-001'), _crab('C2', 'LA-002'), ...waiting];
    expect(stationTagsOf(waiting, all).numbers, {'C3': 3, 'C4': 4});
  });

  test('a lot without a station code leaves the prefix to the server, whatever its lot code is', () {
    final tags = stationTagsOf([_crab('C2'), _crab('C1')], [_crab('C2'), _crab('C1')]);
    expect(tags.prefix, isNull);
    expect(tags.numbers, {'C1': 1, 'C2': 2});
  });

  testWidgets('check in first, then weigh by hand', (tester) async {
    final weigh = FakeWeighRepository();
    final measure = _measure()..sessionAnswers = [sessionDetailJson(procedure: 'Manual')];
    await pumpQc(tester, _page, _overrides(weigh, measure));

    expect(find.text('Chọn cua cần đo'), findsNothing);
    await tester.tap(find.text('Tôi đã có mặt tại trại'));
    await tester.pumpAndSettle();
    expect(weigh.calls, ['checkin']);
    expect(find.text('Chọn cua cần đo'), findsOneWidget);

    await tester.tap(find.text('Hộp 1705'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Mở lượt đo tay · hộp 1705'));
    await tester.tap(find.widgetWithText(FilledButton, 'Mở lượt đo tay · hộp 1705'));
    await tester.pumpAndSettle();
    expect(measure.calls, contains('open:CU2611P105:manual'));
    await tester.enterText(find.widgetWithText(TextField, 'Khối lượng cân tay'), '318,6');
    await tester.enterText(find.widgetWithText(TextField, 'Chiều dài mai'), '7.98');
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Ghi số đo'));
    await tester.tap(find.widgetWithText(FilledButton, 'Ghi số đo'));
    await tester.pumpAndSettle();
    expect((measure.recorded!.weightG, measure.recorded!.carapaceLengthCm), (318.6, 7.98));
    expect(find.text('318,6 g'), findsOneWidget);
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Cân con tiếp theo'));
    await tester.tap(find.widgetWithText(FilledButton, 'Cân con tiếp theo'));
    await tester.pumpAndSettle();
    expect(find.text('Chọn cua cần đo'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('weigh at the station: hold it for the batch, open, start and give it back', (tester) async {
    final weigh = FakeWeighRepository(stationList: [deviceJson()])..arrived = true;
    final measure = _measure()..sessionAnswers = [sessionDetailJson()];
    await pumpQc(tester, _page, _overrides(weigh, measure));
    await tester.tap(find.text('Hộp 1703'));
    await tester.pumpAndSettle();
    measure.sessionList = [sessionJson()];
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Mở lượt đo · hộp 1703'));
    await tester.tap(find.widgetWithText(FilledButton, 'Mở lượt đo · hộp 1703'));
    await tester.pumpAndSettle();
    expect(weigh.calls, ['work:null:true', 'open:CU2611P103:#1']);
    expect(find.text('Đặt cua lên trạm ST-NC-01'), findsOneWidget);

    await tester.ensureVisible(find.text('Bắt đầu cân CS-2611-P1-001'));
    await tester.tap(find.text('Bắt đầu cân CS-2611-P1-001'));
    await tester.pumpAndSettle();
    expect(weigh.calls.last, 'start:MS1');

    measure
      ..sessionAnswers = [sessionDetailJson(status: 'Measured', decided: true, images: true)]
      ..sessionList = [sessionJson(status: 'Measured')];
    await tester.pump(const Duration(seconds: 3));
    await tester.pumpAndSettle();
    expect(find.text('318,6 g'), findsOneWidget);
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Cân con tiếp theo'));
    await tester.tap(find.widgetWithText(FilledButton, 'Cân con tiếp theo'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.text('Cân xong, trả trạm ST-NC-01'));
    await tester.tap(find.text('Cân xong, trả trạm ST-NC-01'));
    await tester.pumpAndSettle();
    expect(weigh.calls.last, 'work:w1:false');
    expect(tester.takeException(), isNull);
  });

  testWidgets('the next crab gets the lot code the server gave and a number no graded crab holds', (tester) async {
    final weigh = FakeWeighRepository(stationList: [deviceJson()])..arrived = true;
    final measure = _measure()..sessionAnswers = [sessionDetailJson()];
    Map<String, dynamic> graded(String code, String tag) =>
        {...crabJson(code, null), 'inventoryStatus': 'Graded', 'gradeAiPrefix': 'L37', 'gradeAiTag': tag};
    measure.allCrabs = [
      graded('CU2611P101', 'L37-001'),
      graded('CU2611P102', 'L37-002'),
      for (final c in measure.crabs) {...c, 'gradeAiPrefix': 'L37'},
    ];
    await pumpQc(tester, _page, _overrides(weigh, measure));
    await tester.tap(find.text('Hộp 1704'));
    await tester.pumpAndSettle();
    await tester.ensureVisible(find.widgetWithText(FilledButton, 'Mở lượt đo · hộp 1704'));
    await tester.tap(find.widgetWithText(FilledButton, 'Mở lượt đo · hộp 1704'));
    await tester.pumpAndSettle();

    expect(weigh.calls.last, 'open:CU2611P104:L37#4');
    expect(tester.takeException(), isNull);
  });
}
