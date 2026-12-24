import 'dart:convert';
import 'dart:typed_data';

import 'package:crabshare_mobile/features/operator/measure/measure_models.dart' show WaitingCrab;
import 'package:crabshare_mobile/features/operator/measure/measure_repository.dart';
import 'package:crabshare_mobile/features/operator/measure/session_card.dart';
import 'package:crabshare_mobile/features/operator/measure/work_common.dart';
import 'package:crabshare_mobile/features/qc/data/grading_repository.dart';
import 'package:crabshare_mobile/features/qc/data/qc_models.dart';
import 'package:crabshare_mobile/features/qc/data/qc_repository.dart';
import 'package:crabshare_mobile/features/qc/data/weigh_repository.dart';
import 'package:crabshare_mobile/features/qc/grading/grading_batch_page.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/misc.dart' show Override;
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/qc_fakes.dart' hide crabJson, decisionJson;
import 'helpers/qc_fakes.dart' as qc show crabJson, decisionJson;
import 'helpers/work_fakes.dart' show FakeMeasureRepository, crabJson, decisionJson, sessionDetailJson, sessionJson, workBatchJson;
import 'qc_weigh_test.dart' show FakeWeighRepository;

/// Ba lỗi của luồng cân và duyệt từng con (WF-03) trên điện thoại: lô thanh lý sớm mất tab Cân (L1),
/// giữ cua còn thiếu chiều dài mai thì kẹt (L2), hai nơi sửa làm trộn số đo (L3).

const _code = 'CS-2611-P1';
const _page = GradingBatchPage(batchCode: _code);
const _conflict = 'Số đo của con cua này đã thay đổi ở cửa sổ khác. Hãy xem bản mới trước khi đo lại.';
const _needLength = 'Đo chiều dài mai trước khi chuyển cho QC thứ hai.';

/// Máy chủ giả qua HTTP, để kiểm đúng thân yêu cầu ứng dụng gửi và cách nó xử lý khi bị từ chối.
class _Server implements HttpClientAdapter {
  List<Map<String, dynamic>> decisions = [];
  Map<String, dynamic> summary = summaryJson(draft: 1, notMeasured: 3);
  Map<String, dynamic> Function()? session;

  /// Trả lời cho yêu cầu ghi; null là thành công với số đo mới.
  (int, Object) Function(RequestOptions)? refuse;
  final requests = <RequestOptions>[];

  Iterable<RequestOptions> get writes => requests.where((r) => r.method == 'POST');
  int get decisionReads => requests.where((r) => r.path.endsWith('/grade-decisions')).length;

  Object _get(String path) {
    if (path == '/api/grading/standards') return standardsJson();
    if (path.endsWith('/grading')) return summary;
    if (path.endsWith('/grade-decisions')) return decisions;
    if (path.endsWith('/measurements')) {
      return session?.call() ?? measurementsJson(images: false, decision: decisions.firstOrNull);
    }
    if (path.startsWith('/api/crab-units/')) return qc.crabJson();
    return <String, dynamic>{};
  }

  @override
  Future<ResponseBody> fetch(RequestOptions options, Stream<Uint8List>? requestStream, Future<void>? cancelFuture) async {
    requests.add(options);
    if (requestStream != null) await requestStream.drain<void>();
    var status = 200;
    Object body;
    if (options.method == 'GET') {
      body = _get(options.path);
    } else if (refuse != null) {
      (status, body) = refuse!(options);
    } else {
      body = session?.call() ?? measurementsJson(images: false, decision: qc.decisionJson(no: 'GD-NEW', version: 2));
    }
    return ResponseBody.fromString(
      jsonEncode(body),
      status,
      headers: {
        Headers.contentTypeHeader: ['application/json'],
      },
    );
  }

  @override
  void close({bool force = false}) {}

  Dio get dio => Dio(BaseOptions(baseUrl: 'http://localhost'))..httpClientAdapter = this;
}

/// Lọc theo trạng thái tồn như máy chủ: lô còn cả hai loại thì app đọc từng loại rồi ghép.
class _StockedRepository extends FakeMeasureRepository {
  _StockedRepository(List<Map<String, dynamic>> crabs) : super(batchValue: WorkBatch.fromJson(workBatchJson()), crabs: crabs);

  @override
  Future<List<WaitingCrab>> waitingCrabs(String batchCode, String inventoryStatus) async {
    calls.add('crabs:$inventoryStatus');
    return [
      for (final j in crabs)
        if (j['inventoryStatus'] == inventoryStatus) WaitingCrab.fromJson(j),
    ];
  }
}

List<Override> _overrides(
  _Server server, {
  FakeMeasureRepository? measure,
  String? task = 'GradingSession',
  bool arrived = true,
}) => [
  qcTaskRepositoryProvider.overrideWithValue(
    FakeTaskRepository([
      if (task != null) QcTask.fromJson({...taskJson(1, task), 'arrivedAt': arrived ? '2026-11-12T02:30:00Z' : null}),
    ]),
  ),
  gradingRepositoryProvider.overrideWithValue(ApiGradingRepository(server.dio)),
  measureRepositoryProvider.overrideWithValue(measure ?? FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()))),
  weighRepositoryProvider.overrideWithValue(FakeWeighRepository()..arrived = arrived),
];

Map<String, dynamic> _noLength({String status = 'Hold', List<String> holds = const ['CaliperRequired'], int? heldBy, String? secondConfirmedAt}) =>
    qc.decisionJson(
      status: status,
      holds: holds,
      proposedGrade: null,
      cIndex: null,
      lengthCm: null,
      heldBy: heldBy,
      secondConfirmedAt: secondConfirmedAt,
      reason: heldBy == null ? null : 'Nghi càng yếu',
    );

/// Nút bọc quanh chữ [label] có bấm được không.
bool _enabled(WidgetTester tester, String label) =>
    tester.widget<ButtonStyleButton>(find.ancestor(of: find.text(label), matching: find.bySubtype<ButtonStyleButton>())).onPressed != null;

Future<void> _tap(WidgetTester tester, Finder finder) async {
  await tester.ensureVisible(finder);
  await tester.tap(finder);
  await tester.pumpAndSettle();
}

void main() {
  group('L1 · thanh lý sớm', () {
    for (final (holding, stock) in [(true, ['Holding', 'Received']), (false, ['Received'])]) {
      testWidgets('lô thanh lý sớm ${holding ? 'còn' : 'không'} lưu nuôi vẫn có tab Cân và lấy cua ở ${stock.join(', ')}', (tester) async {
        final server = _Server()..summary = {...summaryJson(draft: 0, notMeasured: 3), 'batchStatus': 'Liquidating', 'hasHolding': holding};
        final measure = FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()));
        await pumpQc(tester, _page, _overrides(server, measure: measure));

        expect(find.text('Cân · 3'), findsOneWidget);
        expect(find.text('Chọn cua cần đo'), findsOneWidget);
        expect(measure.calls.where((c) => c.startsWith('crabs:')), [for (final s in stock) 'crabs:$s']);
      });
    }

    testWidgets('lô lưu nuôi thanh lý sớm mời cân cả cua ở hộp lẫn cua chưa xếp hộp, bỏ cua đã ra khỏi chờ cân', (tester) async {
      final server = _Server()..summary = {...summaryJson(draft: 0, notMeasured: 2), 'batchStatus': 'Liquidating', 'hasHolding': true};
      final measure = _StockedRepository([
        crabJson('CU2611P103', '1703'),
        crabJson('CU2611P104', null),
        {...crabJson('CU2611P105', null), 'inventoryStatus': 'Graded'},
      ]);
      await pumpQc(tester, _page, _overrides(server, measure: measure));

      expect(find.text('Hộp 1703'), findsOneWidget);
      expect(find.text('CU2611P104'), findsOneWidget);
      expect(find.text('CU2611P105'), findsNothing);
    });

    testWidgets('chưa đọc được loại lô thì không đoán, cho tải lại', (tester) async {
      final server = _Server()..summary = ({...summaryJson(draft: 0, notMeasured: 3), 'batchStatus': 'Liquidating'}..remove('hasHolding'));
      final measure = FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()));
      await pumpQc(tester, _page, _overrides(server, measure: measure));

      expect(find.textContaining('Chưa đọc được loại lô'), findsOneWidget);
      expect(find.text('Chọn cua cần đo'), findsNothing);
      expect(measure.calls, isEmpty);

      server.summary = {...server.summary, 'hasHolding': true};
      await _tap(tester, find.text('Tải lại'));
      expect(find.text('Chọn cua cần đo'), findsOneWidget);
    });

    testWidgets('lô không còn mở lượt cân mới thì nói rõ lý do', (tester) async {
      final server = _Server()..summary = {...summaryJson(draft: 0, notMeasured: 3), 'batchStatus': 'Selling', 'hasHolding': true};
      await pumpQc(tester, _page, _overrides(server));

      expect(find.textContaining('nên không mở lượt cân mới'), findsOneWidget);
      expect(find.textContaining('Cân · '), findsNothing);
    });
  });

  group('L2 · thiếu chiều dài mai', () {
    testWidgets('chưa đo chiều dài thì chưa giữ lại được', (tester) async {
      final server = _Server()..decisions = [_noLength()];
      await pumpQc(tester, _page, _overrides(server));

      expect(_enabled(tester, 'Giữ lại'), isFalse);
      expect(find.text(_needLength), findsOneWidget);
      expect(_enabled(tester, 'Loại bỏ'), isTrue);
    });

    testWidgets('màn mở từ trước bấm giữ lại thì báo lỗi của máy chủ và tải lại bản mới', (tester) async {
      final server = _Server()
        ..decisions = [qc.decisionJson()]
        ..refuse = (_) => (422, {'detail': _needLength, 'code': 'grading.caliper_required'});
      await pumpQc(tester, _page, _overrides(server));

      await _tap(tester, find.text('Giữ lại'));
      await tester.enterText(find.widgetWithText(TextField, 'Lý do'), 'Càng yếu');
      await tester.pump();
      server.decisions = [_noLength()];
      final reads = server.decisionReads;
      await _tap(tester, find.widgetWithText(FilledButton, 'Giữ lại'));

      expect(find.text(_needLength), findsWidgets);
      expect(server.decisionReads, greaterThan(reads));
    });

    testWidgets('hồ sơ kẹt: người được cân lô bổ sung đúng chiều dài mai, kể cả khi chính họ là người giữ', (tester) async {
      final server = _Server()..decisions = [_noLength(holds: ['CaliperRequired', 'QcHold'], heldBy: qcUserId)];
      await pumpQc(tester, _page, _overrides(server));

      expect(find.textContaining('Thiếu chiều dài mai · Cần QC buổi cân bổ sung'), findsOneWidget);
      expect(find.text('Xác nhận giữ'), findsNothing);
      await _tap(tester, find.text('Bổ sung chiều dài mai'));
      expect(find.byType(TextField), findsOneWidget);
      await tester.enterText(find.byType(TextField), '2');
      await tester.pump();
      expect(_enabled(tester, 'Ghi số đo'), isFalse);
      await tester.enterText(find.byType(TextField), '8,2');
      await tester.pump();
      await _tap(tester, find.text('Ghi số đo'));

      expect(server.writes.map((r) => r.data), [
        {
          'carapaceLengthCm': 8.2,
          'carapaceWidthCm': null,
          'edgeBandMm': null,
          'expectedDecisionNo': 'GD0000000001',
          'expectedVersionNo': 1,
        },
      ]);
    });

    testWidgets('người chỉ kiểm lần hai thấy lý do chờ, không nhập số và không xác nhận', (tester) async {
      final server = _Server()..decisions = [_noLength(holds: ['CaliperRequired', 'QcHold'], heldBy: 99)];
      await pumpQc(tester, _page, _overrides(server, task: 'SecondReview'));

      expect(find.textContaining('Chờ QC buổi cân đo xong'), findsOneWidget);
      expect(find.text('Xác nhận giữ'), findsNothing);
      expect(find.text('Bổ sung chiều dài mai'), findsNothing);
      expect(find.text('Duyệt'), findsNothing);
    });

    testWidgets('không còn được phân cân lô thì hướng dẫn liên hệ Admin', (tester) async {
      final server = _Server()..decisions = [_noLength(holds: ['CaliperRequired', 'QcHold'], heldBy: qcUserId)];
      await pumpQc(tester, _page, _overrides(server, task: null));

      expect(find.textContaining('liên hệ Admin để phân việc'), findsOneWidget);
      expect(find.text('Bổ sung chiều dài mai'), findsNothing);
    });
  });

  group('L3 · hai nơi cùng sửa', () {
    Future<_Server> openCaliper(WidgetTester tester) async {
      final server = _Server()..decisions = [_noLength()];
      await pumpQc(tester, _page, _overrides(server));
      await _tap(tester, find.text('Nhập thước kẹp'));
      return server;
    }

    testWidgets('hộp thước kẹp chặn số ngoài khoảng của API', (tester) async {
      await openCaliper(tester);
      final field = find.byType(TextField).first;
      for (final bad in ['2', '25', '8,123']) {
        await tester.enterText(field, bad);
        await tester.pump();
        expect(_enabled(tester, 'Ghi số đo'), isFalse, reason: 'dài mai $bad');
      }
      await tester.enterText(field, '8,4');
      await tester.pump();
      expect(_enabled(tester, 'Ghi số đo'), isTrue);
    });

    testWidgets('bản đổi trong lúc đang nhập thì khoá lưu, giữ số và cho xem bản mới', (tester) async {
      final server = await openCaliper(tester);
      await tester.enterText(find.byType(TextField).first, '8,4');
      await tester.pump();

      server.decisions = [qc.decisionJson(no: 'GD2', version: 2)];
      await tester.pump(const Duration(seconds: 21));
      await tester.pumpAndSettle();

      expect(find.text(_conflict), findsOneWidget);
      expect(_enabled(tester, 'Ghi số đo'), isFalse);
      expect(find.text('8,4'), findsOneWidget);
      expect(server.writes, isEmpty);

      await _tap(tester, find.text('Xem bản mới'));
      expect(find.byType(TextField), findsNothing);
    });

    testWidgets('máy chủ từ chối vì bản đã đổi thì khoá, không tự gửi lại', (tester) async {
      final server = await openCaliper(tester);
      server.refuse = (_) => (409, {'detail': _conflict, 'code': 'grading.measurement_conflict'});
      await tester.enterText(find.byType(TextField).first, '8,4');
      await tester.pump();
      await _tap(tester, find.text('Ghi số đo'));

      expect(find.text(_conflict), findsOneWidget);
      expect(_enabled(tester, 'Ghi số đo'), isFalse);
      expect(find.text('Xem bản mới'), findsOneWidget);
      expect(server.writes, hasLength(1));
    });

    testWidgets('sửa số trên thẻ lượt đo gửi kèm phiên bản; bị từ chối thì khoá tới khi xem bản mới', (tester) async {
      final server = _Server()
        ..session = (() => {
          ...sessionDetailJson(status: 'Measured', procedure: 'Manual', decided: true),
          'decision': {...decisionJson(), 'versionNo': 3, 'isCurrent': true},
        })
        ..refuse = (_) => (409, {'detail': _conflict, 'code': 'grading.measurement_conflict'});
      await pumpQc(
        tester,
        Scaffold(
          body: ListView(
            children: [SessionCard(sessionNo: 'MS1', roe: false, closeLabel: 'Đóng thẻ', onClose: () {}, onChanged: () {})],
          ),
        ),
        [measureRepositoryProvider.overrideWithValue(ApiMeasureRepository(server.dio))],
      );

      await _tap(tester, find.text('Sửa số đo tay'));
      await tester.enterText(find.widgetWithText(TextField, 'Chiều dài mai'), '8,4');
      await tester.pump();
      await _tap(tester, find.text('Ghi số đo'));

      expect(server.writes.single.data, {
        'weightG': null,
        'carapaceLengthCm': 8.4,
        'carapaceWidthCm': null,
        'edgeBandMm': null,
        'expectedDecisionNo': 'GD1',
        'expectedVersionNo': 3,
      });
      expect(find.text(_conflict), findsOneWidget);
      expect(_enabled(tester, 'Ghi số đo'), isFalse);

      await _tap(tester, find.text('Xem bản mới'));
      expect(find.text(_conflict), findsNothing);
      expect(find.widgetWithText(TextField, '8,4'), findsNothing);
    });

    testWidgets('lượt đã chuyển người kiểm thứ hai thì chỉ xem, không còn ô sửa số', (tester) async {
      final server = _Server()
        ..session = (() => {
          ...sessionDetailJson(status: 'Measured', procedure: 'Manual', decided: true),
          'decision': {...decisionJson(holdReasons: ['QcHold']), 'isCurrent': true},
        });
      await pumpQc(
        tester,
        Scaffold(
          body: ListView(
            children: [SessionCard(sessionNo: 'MS1', roe: false, closeLabel: 'Đóng thẻ', onClose: () {}, onChanged: () {})],
          ),
        ),
        [measureRepositoryProvider.overrideWithValue(ApiMeasureRepository(server.dio))],
      );

      expect(find.textContaining('Đã chuyển người kiểm thứ hai nên không sửa số đo'), findsOneWidget);
      expect(find.text('Sửa số đo tay'), findsNothing);
    });

    testWidgets('đo tay một con đã có đề xuất thì quay lại đúng lượt cũ, không mở lượt mới chồng lên', (tester) async {
      final measure = FakeMeasureRepository(batchValue: WorkBatch.fromJson(workBatchJson()))
        ..decisionList = [decisionJson(crabCode: 'CU2611P103', sessionNo: 'MS1', status: 'Draft', holdReasons: const [])]
        ..sessionList = [sessionJson(status: 'Measured', procedure: 'Manual')]
        ..sessionAnswers = [sessionDetailJson(status: 'Measured', procedure: 'Manual', decided: true)];
      final server = _Server()..summary = {...summaryJson(draft: 1, notMeasured: 2), 'hasHolding': true};
      await pumpQc(tester, _page, _overrides(server, measure: measure));
      await _tap(tester, find.textContaining('Cân · '));

      await _tap(tester, find.text('Hộp 1703'));
      await _tap(tester, find.widgetWithText(FilledButton, 'Mở lượt đo tay · hộp 1703'));

      expect(measure.calls.where((c) => c.startsWith('open:')), isEmpty);
      expect(find.text('Sửa số đo tay'), findsOneWidget);
    });
  });
}
