import 'package:crabshare_mobile/app/theme/app_theme.dart';
import 'package:crabshare_mobile/core/api/api_client.dart';
import 'package:crabshare_mobile/core/auth/session.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_repository.dart';
import 'package:crabshare_mobile/features/operator/finance/disbursements_page.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'helpers/operator_core_fixtures.dart';

Map<String, dynamic> _midCycle({String status = 'Blocked', String? reason, Map<String, dynamic>? conclusion}) => {
  'trancheId': 2,
  'batchCode': 'CS-P1',
  'batchTitle': 'Cua thịt hộp',
  'trancheNo': 2,
  'plannedAmount': 397500,
  'unlockCondition': 'Đủ nửa chu kỳ',
  'status': status,
  'canRequest': false,
  'blockedReason': reason,
  'milestoneKind': 'MidCycle',
  'milestoneName': 'Giữa vụ',
  'conclusion': conclusion,
};

void main() {
  testWidgets('a mid-cycle milestone stuck after harvest names the missing days and who decides next', (tester) async {
    Future<void> show(Map<String, dynamic> json) async {
      await tester.pumpWidget(
        ProviderScope(
          key: UniqueKey(),
          overrides: [
            sessionProvider.overrideWith(() => SessionController(operatorSession)),
            dioProvider.overrideWithValue(FarmServer().dio()),
            operatorTranchesProvider.overrideWith((ref) async => [MilestoneTrancheItem.fromJson(json)]),
          ],
          child: MaterialApp(theme: buildAppTheme(), home: const DisbursementsPage()),
        ),
      );
      await tester.settle();
    }

    const next = 'Không bổ sung được thì Admin kết luận theo hồ sơ.';
    await show(
      _midCycle(
        reason: 'Thiếu 2 ngày nhật ký chăm sóc tới mốc: 08/11/2026, 09/11/2026.',
        conclusion: {
          'issues': ['Thiếu 2 ngày nhật ký chăm sóc tới mốc: 08/11/2026, 09/11/2026.'],
          'cannotAccept': null,
          'evidenceRequired': false,
        },
      ),
    );
    expect(find.text('Thiếu 2 ngày nhật ký chăm sóc tới mốc: 08/11/2026, 09/11/2026.'), findsOneWidget);
    expect(find.text(next), findsOneWidget);

    await show(_midCycle(status: 'Stopped', reason: 'Hồ sơ không đủ căn cứ.'));
    expect(find.text('Hồ sơ không đủ căn cứ.'), findsOneWidget);
    expect(find.text(next), findsNothing);
  });
}
