import 'package:crabshare_mobile/app/routes.dart';
import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/core/capture/photo_camera.dart';
import 'package:crabshare_mobile/features/operator/operator_routes.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

void main() {
  setUpAll(loadAppFonts);

  testWidgets('thanh đáy người nuôi: Trang chủ, Lô, Chụp ảnh, Thông báo, Tài khoản; Thông báo là cảnh báo đang mở', (tester) async {
    final server = FarmServer()..alerts = [alertJson()];
    tester.view.physicalSize = const Size(390, 844);
    tester.view.devicePixelRatio = 1;
    final router = GoRouter(initialLocation: Routes.operatorToday, routes: operatorRoutes());
    addTearDown(tester.view.reset);
    addTearDown(router.dispose);
    addTearDown(() => tester.pumpWidget(const SizedBox()));
    await tester.pumpWidget(
      ProviderScope(
        retry: (count, error) => null,
        overrides: [
          sessionProvider.overrideWith(() => SessionController(operatorSession)),
          dioProvider.overrideWithValue(server.dio()),
          photoCameraProvider.overrideWithValue(FakeCamera()),
        ],
        child: MaterialApp.router(theme: buildAppTheme(), routerConfig: router),
      ),
    );
    await tester.settle();

    for (final label in ['Trang chủ', 'Lô', 'Chụp ảnh', 'Thông báo', 'Tài khoản']) {
      expect(find.text(label), findsOneWidget, reason: label);
    }
    // Tab cũ khó hiểu đã bỏ; chuông trên đầu trang cũng bỏ vì đã có tab Thông báo.
    expect(find.text('Hôm nay'), findsNothing);
    expect(find.byIcon(Icons.notifications_none_rounded), findsNothing);
    expect(find.bySemanticsLabel(RegExp(r'^Thông báo, 1 chưa đọc')), findsOneWidget);

    await tester.tap(find.text('Thông báo'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorAlerts);
    expect(find.text('Thiết bị mất kết nối'), findsOneWidget);

    await tester.tap(find.text('Trang chủ'));
    await tester.settle();
    await tester.scrollUntilVisible(find.text('Giao hàng'), 200, scrollable: find.byType(Scrollable).first);
    await tester.tap(find.text('Giao hàng'));
    await tester.settle();
    expect(router.state.uri.path, Routes.operatorDeliveries);
    expect(router.canPop(), isTrue);
    expect(tester.takeException(), isNull);
  });
}
