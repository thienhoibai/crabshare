import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

/// Bề ngang của một dòng chữ mẫu có đủ dấu tiếng Việt và số tiền.
double _width(TextStyle style) {
  final painter = TextPainter(
    text: TextSpan(text: 'Việc hôm nay 120.200.000 đ', style: style.copyWith(fontSize: 40, letterSpacing: 0)),
    textDirection: TextDirection.ltr,
  )..layout();
  return painter.width;
}

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  setUpAll(loadAppFonts);

  test('chữ thường: đậm hơn thì rộng hơn, tức là các tệp phông Be Vietnam Pro được nhận đúng độ đậm', () {
    const regular = TextStyle(fontFamily: AppFonts.text, fontWeight: FontWeight.w400);
    const bold = TextStyle(fontFamily: AppFonts.text, fontWeight: FontWeight.w700);
    const extraBold = TextStyle(fontFamily: AppFonts.text, fontWeight: FontWeight.w800);
    expect(_width(bold), greaterThan(_width(regular)));
    expect(_width(extraBold), greaterThan(_width(bold)));
  });

  test('tiêu đề và con số lớn dùng Be Vietnam Pro kèm tabularFigures và letterSpacing tinh gọn', () {
    expect(AppFonts.text, 'Be Vietnam Pro');
    expect(AppFonts.display, 'Be Vietnam Pro');
    final fig = AppFonts.figure(40);
    final head = AppFonts.heading(40);
    expect(fig.fontFeatures, contains(const FontFeature.tabularFigures()));
    expect(head.letterSpacing, lessThan(0));
  });
}
