import 'package:crabshare_mobile/app/routes.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_repository.dart';
import 'package:crabshare_mobile/shared/widgets/app_parts.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

void main() {
  setUpAll(loadAppFonts);

  testWidgets('Hôm nay: ba con số và danh sách việc; bấm mỗi việc là tới màn xử lý', (tester) async {
    final server = FarmServer()
      ..batches = [farmBatchJson(), farmBatchJson(code: 'CS-F1', status: 'Funding')]
      ..alerts = [alertJson()]
      ..captureRequests = [captureRequestJson()]
      ..flagged = [flaggedJson()];
    final router = await pumpFarmApp(tester, server, location: Routes.operatorToday);

    expect(find.text('Xin chào, Trần Văn Nuôi'), findsOneWidget);
    expect(find.text('HTX Nuôi cua Năm Căn'), findsOneWidget);
    for (final label in ['Lô đang chạy', 'Cảnh báo mở', 'Chưa ghi nhật ký']) {
      expect(find.text(label), findsOneWidget);
    }
    // Ba ô số đều là 1 (đã bỏ chuông, cảnh báo nằm ở tab Thông báo).
    expect(find.text('1'), findsNWidgets(3));

    Future<void> opens(String todo, String location) async {
      final scrollable = find.byType(Scrollable).first;
      await tester.scrollUntilVisible(find.text(todo), 200, scrollable: scrollable);
      await tester.tap(find.text(todo));
      await tester.settle();
      expect(router.state.uri.toString(), location, reason: todo);
      router.pop();
      await tester.settle();
    }

    // Cảnh báo là tab Thông báo: chuyển tab chứ không mở màn chồng lên.
    await tester.tap(find.text('1 cảnh báo cần phản hồi'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorAlerts);
    expect(router.canPop(), isFalse);
    router.go(Routes.operatorToday);
    await tester.settle();
    await opens('Ghi nhật ký hôm nay', Routes.dailyLogFor('CS-P1'));
    await opens('1 ảnh cần giải trình', Routes.evidenceExplanation(57));

    await tester.scrollUntilVisible(find.text('Chụp ảnh hộp 1701'), -200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Chụp ảnh hộp 1701'));
    await tester.settle();
    expect(router.state.uri.path, Routes.capture);
    expect(router.state.uri.queryParameters['requestId'], '50');
    expect(router.state.uri.queryParameters['slot'], '1701');
    expect(router.state.uri.queryParameters['batch'], 'CS-P1');
    expect(tester.takeException(), isNull);
  });

  testWidgets('Hôm nay không còn việc: một câu báo trống và trung tâm vận hành trại', (tester) async {
    final server = FarmServer()..careBatches = [careBatchJson(loggedToday: true)];
    final router = await pumpFarmApp(tester, server, location: Routes.operatorToday);

    expect(find.text('Hôm nay không còn việc đang chờ'), findsOneWidget);
    expect(find.text('0'), findsNWidgets(2));
    expect(find.text('Trung tâm vận hành trại'), findsOneWidget);

    await tester.drag(find.byType(ListView), const Offset(0, -600));
    await tester.settle();
    await tester.tap(find.text('Giao hàng'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorDeliveries);
    router.pop();
    await tester.settle();
    await tester.drag(find.byType(ListView), const Offset(0, -600));
    await tester.settle();
    await tester.tap(find.text('Nhật ký chăm sóc'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorLogs);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Hôm nay: yêu cầu chụp quá hạn không còn là việc; nhiều yêu cầu thì gộp phần dư thành một câu', (tester) async {
    final server = FarmServer()
      ..careBatches = [careBatchJson(loggedToday: true)]
      ..captureRequests = [
        captureRequestJson(id: 1, slot: '1701', dueIn: const Duration(minutes: -5)),
        for (var i = 2; i <= 7; i++)
          captureRequestJson(
            id: i,
            slot: '170$i',
            dueIn: Duration(hours: i),
          ),
      ];
    await pumpFarmApp(tester, server, location: Routes.operatorToday);

    expect(find.text('Chụp ảnh hộp 1701'), findsNothing);
    expect(find.textContaining('Chụp ảnh hộp'), findsNWidgets(4));
    expect(find.text('Chụp ảnh hộp 1702'), findsOneWidget);
    expect(find.text('Còn 2 hộp khác cần chụp.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Hôm nay: lỗi tải tổng quan hiện câu báo của máy chủ và nút thử lại', (tester) async {
    final server = FarmServer()..failures['GET /api/operators/me/dashboard'] = (403, 'Hồ sơ hộ nuôi chưa được duyệt.');
    await pumpFarmApp(tester, server, location: Routes.operatorToday);

    expect(find.text('Hồ sơ hộ nuôi chưa được duyệt.'), findsOneWidget);
    expect(find.text('Hôm nay không còn việc đang chờ'), findsNothing);
    server.failures.clear();
    await tester.tap(find.text('Thử lại'));
    await tester.settle();
    expect(find.text('Hồ sơ hộ nuôi chưa được duyệt.'), findsNothing);
    expect(find.text('Ghi nhật ký hôm nay'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Lô: Lô đang chạy thành thẻ có trạng thái và số con trong hộp; Lô khác nằm trong khối gấp', (tester) async {
    final server = FarmServer()
      ..batches = [
        farmBatchJson(title: 'Cua thịt hộp RAS'),
        farmBatchJson(code: 'CS-T1', status: 'Selling', hasHolding: false, title: 'Cua thu mua'),
        farmBatchJson(code: 'CS-F1', status: 'Funding', title: 'Cua gạch gọi vốn'),
      ];
    final router = await pumpFarmApp(tester, server, location: Routes.operatorBatches);

    expect(find.text('Cua thịt hộp RAS'), findsOneWidget);
    expect(find.text('Lô P · góp vốn'), findsWidgets);
    expect(find.textContaining('CS-P1'), findsNothing);
    expect(find.widgetWithText(StatusPill, 'Đang lưu nuôi'), findsOneWidget);
    expect(find.text('2 con trong hộp'), findsOneWidget);
    // Lô không lưu nuôi: hiện số con của Lô, không hỏi đợt lưu nuôi.
    expect(find.widgetWithText(StatusPill, 'Đã phân hạng · Đang bán'), findsOneWidget);
    expect(find.text('40 con'), findsOneWidget);
    expect(server.calls, isNot(contains('GET /api/batches/CS-T1/holding')));
    expect(find.text('Cua gạch gọi vốn'), findsNothing);
    await tester.tap(find.text('Lô khác (1)'));
    await tester.settle();
    expect(find.text('Cua gạch gọi vốn'), findsOneWidget);

    await tester.tap(find.text('Cua thịt hộp RAS'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorBatch('CS-P1'));
    expect(tester.takeException(), isNull);
  });

  testWidgets('Lô: nhân viên trại không thấy nút Tạo Lô P mới (chỉ chủ hộ được tạo)', (tester) async {
    final server = FarmServer()..batches = [];
    await pumpFarmApp(
      tester,
      server,
      location: Routes.operatorBatches,
      overrides: [
        operatorProfileProvider.overrideWith(
          (ref) async => OperatorProfile.fromJson({'operatorId': 1, 'legalName': 'HTX', 'status': 'Approved', 'memberRole': 'Staff'}),
        ),
      ],
    );

    expect(find.text('Tạo Lô P mới'), findsNothing);
    expect(find.text('Chủ hộ nuôi tạo Lô mới.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });

  testWidgets('Lô: chưa có Lô nào thì hiển thị nút Tạo Lô P mới ngay trong app', (tester) async {
    final server = FarmServer()..batches = [];
    final router = await pumpFarmApp(tester, server, location: Routes.operatorBatches);

    expect(find.text('Chưa có Lô nào'), findsOneWidget);
    await tester.tap(find.text('Tạo Lô P mới'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorBatchNew);
    expect(tester.takeException(), isNull);
  });
}
