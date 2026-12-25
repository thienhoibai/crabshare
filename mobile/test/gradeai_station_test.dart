import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/operator/measure/gradeai_station_page.dart';
import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart' show FarmTester, farmBatchJson, operatorSession, pageJson;
import 'helpers/work_fakes.dart';

/// Lô thử trạm của người nuôi: mã lô dài hơn mức trạm nhận, mã trên trạm do máy chủ cấp.
const _code = 'CS-2612-THU-TRAM-0007';

void main() {
  Future<List<RequestOptions>> open(WidgetTester tester, {String? prefix, String? firstTag}) async {
    usePhoneScreen(tester);
    final (dio, requests) = recordingDio((o) {
      final path = o.path;
      if (path == '/api/operators/me/devices') return [deviceJson()];
      if (path == '/api/operators/me/batches') return pageJson([farmBatchJson(code: _code, status: 'GradingTest', hasHolding: false)]);
      if (path == '/api/operators/me/batches/$_code') return workBatchJson(code: _code, status: 'GradingTest', hasHolding: false);
      if (path.endsWith('/grading')) return gradingJson();
      if (path.endsWith('/grade-decisions')) return <Object>[];
      if (path.endsWith('/crab-units')) {
        return [
          {...crabJson('CU2', null), 'gradeAiPrefix': prefix, 'gradeAiTag': firstTag},
          {...crabJson('CU1', null), 'gradeAiPrefix': prefix},
        ];
      }
      if (path.endsWith('/measurement-sessions') && o.method == 'GET') return pageJson([]);
      if (path.endsWith('/gradeai-labels')) return {'prefix': prefix ?? 'L88', 'assigned': 2};
      if (path == '/api/measurement-sessions') return sessionJson();
      return <String, dynamic>{};
    });
    await tester.pumpWidget(
      ProviderScope(
        retry: (count, error) => null,
        overrides: [
          sessionProvider.overrideWith(() => SessionController(operatorSession)),
          dioProvider.overrideWithValue(dio),
        ],
        child: MaterialApp(home: const GradeAiStationPage(), builder: (context, child) => child!),
      ),
    );
    addTearDown(() => tester.pumpWidget(const SizedBox()));
    await tester.settle();
    final button = find.widgetWithText(FilledButton, 'Mở lượt cân tiếp theo');
    await tester.ensureVisible(button);
    await tester.tap(button);
    await tester.settle();
    return requests.where((r) => r.method == 'POST').toList();
  }

  testWidgets('a test lot lets the server give the station code and opens with it', (tester) async {
    final sent = await open(tester);
    expect(sent.map((r) => r.path), ['/api/batches/$_code/gradeai-labels', '/api/measurement-sessions']);
    expect(sent[0].data, {
      'labels': [
        {'crabCode': 'CU1', 'crabNumber': 1},
        {'crabCode': 'CU2', 'crabNumber': 2},
      ],
    });
    expect((sent[1].data as Map)['gradeAiPrefix'], 'L88');
    expect((sent[1].data as Map)['crabNumber'], 1);
    expect(find.text('Đã mở lượt cho L88-001.'), findsOneWidget);
  });

  testWidgets('a lot that already has a station code keeps it, and every crab keeps its number', (tester) async {
    final sent = await open(tester, prefix: 'LA', firstTag: 'LA-001');
    expect(sent[0].data, {
      'prefix': 'LA',
      'labels': [
        {'crabCode': 'CU1', 'crabNumber': 2},
        {'crabCode': 'CU2', 'crabNumber': 1},
      ],
    });
    expect((sent[1].data as Map)['crabNumber'], 2);
    expect(find.text('Đã mở lượt cho LA-002.'), findsOneWidget);
  });
}
