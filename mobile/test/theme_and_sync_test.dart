import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/validation/vn_validators.dart';
import 'package:crabshare_mobile/features/auth/role_welcome_picker.dart';
import 'package:crabshare_mobile/features/operator/batches/batch_form_page.dart';
import 'package:crabshare_mobile/features/qc/data/grading_models.dart';
import 'package:crabshare_mobile/shared/widgets/app_ui.dart';
import 'package:crabshare_mobile/shared/widgets/lifecycle_stepper.dart';
import 'package:crabshare_mobile/shared/widgets/pill_tabs.dart';
import 'package:crabshare_mobile/shared/widgets/sensor_chart.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

void main() {
  test('Default theme tokens match Web warmPaper (#F4F1EA) and espresso (#15130F)', () {
    expect(AppColors.background, const Color(0xFFF4F1EA));
    expect(AppColors.ink, const Color(0xFF15130F));

    final clean = buildAppTheme(AppThemePreset.fintechClean);
    final paper = buildAppTheme(AppThemePreset.warmPaper);

    expect(clean.scaffoldBackgroundColor, const Color(0xFFF8FAFC));
    expect(paper.scaffoldBackgroundColor, const Color(0xFFF4F1EA));
    expect(paper.extension<AppPalette>()!.preset, AppThemePreset.warmPaper);
    expect(paper.extension<AppPalette>()!.accent, const Color(0xFFEC5A1F));
    expect(AppColors.held, const Color(0xFF3B8FD9));
  });

  test('VN validators, RAS cost calc and roe grade caps follow V078 rules', () {
    expect(normalizeVnPhone('090 123 4567'), '0901234567');
    expect(isValidVnPhone('0901234567'), isTrue);
    expect(isValidVnPhone('012345'), isFalse);
    expect(isValidEmail('nhadautu@crabshare.vn'), isTrue);
    expect(isValidTaxCode('0123456789', partyType: 'Company'), isTrue);
    expect(vnBanks.length, 30);

    expect(calcStandardCostPerCrab(10000000, 200), 50000);
    expect(calcStandardCostPerCrab(10000001, 200), 50001);

    expect(maxGradeForRoe('RoeCrab', 'None'), 'BELOW');
    expect(maxGradeForRoe('RoeCrab', 'Low'), 'G1');
    expect(maxGradeForRoe('RoeCrab', 'High'), 'SPECIAL');
    expect(maxGradeForRoe('OilRoeCrab', 'None'), 'BELOW');
    expect(maxGradeForRoe('OilRoeCrab', 'Low'), 'SPECIAL');
  });

  testWidgets('Web-synced FundingProgressBar, RoleWelcomePicker, PillTabs and Charts fit narrow 360x800 phone', (tester) async {
    tester.view.physicalSize = const Size(360, 800);
    tester.view.devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    var selected = 'a';
    var pickedRole = 'Investor';
    await tester.pumpWidget(
      MaterialApp(
        theme: buildAppTheme(AppThemePreset.warmPaper),
        home: Scaffold(
          body: ListView(
            padding: const EdgeInsets.all(16),
            children: [
              RoleWelcomePicker(
                subtitle: 'Chọn vai trò tham gia CrabShare',
                onSelect: (v) => pickedRole = v.apiRole,
              ),
              const SizedBox(height: 12),
              const FundingProgressBar(
                confirmed: 60000000,
                reserved: 20000000,
                target: 100000000,
              ),
              const SizedBox(height: 12),
              StatefulBuilder(
                builder: (context, setState) => PillTabs(
                  items: const [
                    PillTabItem(id: 'a', label: 'Chờ tôi ký', count: 2),
                    PillTabItem(id: 'b', label: 'Đủ chữ ký', count: 5),
                    PillTabItem(id: 'c', label: 'Tất cả'),
                  ],
                  selectedId: selected,
                  onChanged: (v) => setState(() => selected = v),
                ),
              ),
              const SizedBox(height: 12),
              const WizardStepsBar(
                steps: ['1. Kế hoạch & Chi phí', '2. Giá bán & Chia lãi', '3. Hợp đồng & Duyệt'],
                currentStep: 1,
              ),
              const SizedBox(height: 12),
              const BatchLifecycleFlow(status: 'Harvesting'),
              const SizedBox(height: 12),
              SensorLineChart(
                title: 'Nhiệt độ nước',
                unit: '°C',
                points: [
                  SensorPoint(DateTime(2026, 12, 10, 8), 28.4),
                  SensorPoint(DateTime(2026, 12, 10, 12), 29.1),
                  SensorPoint(DateTime(2026, 12, 10, 16), 28.8),
                ],
                minThreshold: 26,
                maxThreshold: 31,
              ),
            ],
          ),
        ),
      ),
    );
    await tester.pumpAndSettle();

    expect(find.textContaining('Đang giữ chỗ'), findsOneWidget);
    expect(find.text('Chờ tôi ký'), findsOneWidget);
    expect(find.text('Vòng đời lô nuôi'), findsOneWidget);

    await tester.tap(find.text('Nhà đầu tư cá nhân'));
    await tester.pump();
    expect(pickedRole, 'Investor');

    await tester.tap(find.text('Đủ chữ ký'));
    await tester.pumpAndSettle();
    expect(selected, 'b');
    expect(tester.takeException(), isNull);
  });
}
