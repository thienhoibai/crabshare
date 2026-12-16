import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/features/common/unsupported_role_page.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  testWidgets('tài khoản quản trị hoặc thẩm định: nút mở web CrabShare và nút đăng xuất', (tester) async {
    final opened = <Uri>[];
    var result = true;
    await tester.pumpWidget(
      ProviderScope(
        overrides: [
          webLauncherProvider.overrideWithValue((uri) async {
            opened.add(uri);
            return result;
          }),
        ],
        child: MaterialApp(theme: buildAppTheme(), home: const UnsupportedRolePage()),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.text('Tài khoản này dùng trên web'), findsOneWidget);
    expect(find.text('Đăng xuất'), findsOneWidget);

    await tester.tap(find.text('Mở web CrabShare'));
    await tester.pumpAndSettle();
    expect(opened, [Uri.parse(webUrl)]);

    result = false;
    await tester.tap(find.text('Mở web CrabShare'));
    await tester.pumpAndSettle();
    expect(find.text('Không mở được trang web.'), findsOneWidget);
    expect(tester.takeException(), isNull);
  });
}
