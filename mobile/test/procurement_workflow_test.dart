import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('Procurement workflow models (WF-02 v2.0)', () {
    test('SourcingConfirmPreviewModel parses deadlines, flags, waitingFor and blockedReasons', () {
      final json = {
        'batchCode': 'CS-2612-P1',
        'sourcingTermsVersion': 2,
        'canConfirm': false,
        'canConfirmDeliverySchedule': true,
        'existingPoNo': 'PO-2612-001',
        'existingPoStatus': 'AwaitingSchedule',
        'supplierName': 'Vựa Cua A',
        'fundedQuantity': 40,
        'pricePerKgVnd': 250000,
        'estimatedWeightKg': 16.0,
        'seedBudgetVnd': 4000000,
        'replacementWindowHours': 24,
        'creditDays': 7,
        'scheduleDueAt': '2026-12-16T02:00:00Z',
        'initialDeliveryDueAt': '2026-12-21T16:59:59Z',
        'extensionLimitAt': '2026-12-24T16:59:59Z',
        'serverNow': '2026-12-15T02:00:00Z',
        'extensionUsed': true,
        'supplierChangeUsed': false,
        'procurementCaseStatus': 'DeliveryOverdue',
        'waitingFor': 'OperatorOverdue',
        'blockedReasons': ['Đã dùng hết lượt gia hạn một lần.'],
        'caseVersion': 4,
        'scheduleOverdue': true,
        'isInitialDeliveryDateExpired': false,
      };

      final model = SourcingConfirmPreviewModel.fromJson(json);

      expect(model.scheduleDueAt, isNotNull);
      expect(model.initialDeliveryDueAt, isNotNull);
      expect(model.extensionLimitAt, isNotNull);
      expect(model.serverNow, isNotNull);
      expect(model.extensionUsed, isTrue);
      expect(model.supplierChangeUsed, isFalse);
      expect(model.procurementCaseStatus, 'DeliveryOverdue');
      expect(model.waitingFor, 'OperatorOverdue');
      expect(model.blockedReasons, ['Đã dùng hết lượt gia hạn một lần.']);
      expect(model.caseVersion, 4);
      expect(model.scheduleOverdue, isTrue);
    });

    test('ProcurementOrderItem parses caseVersion, deadlines, usage flags, request and blockedReasons', () {
      final json = {
        'poNo': 'PO-2612-002',
        'supplierName': 'Vựa Cua B',
        'agreedSpec': '350-450g',
        'quantity': 40,
        'unitPrice': 265000,
        'receivedCount': 0,
        'status': 'AwaitingSchedule',
        'sourcingTermsVersion': 2,
        'caseVersion': 2,
        'initialDeliveryDueAt': '2026-12-21T16:59:59Z',
        'extensionLimitAt': '2026-12-24T16:59:59Z',
        'extensionUsed': true,
        'supplierChangeUsed': true,
        'procurementCaseStatus': 'ScheduleAssistance',
        'procurementRequest': '{"Kind":"ScheduleSupport","Reason":"Cần hỗ trợ lịch QC"}',
        'waitingFor': 'AdminReview',
        'blockedReasons': [
          'Đã dùng hết lượt gia hạn một lần.',
          'Đã dùng hết lượt thay nhà cung cấp một lần.',
        ],
      };

      final item = ProcurementOrderItem.fromJson(json);

      expect(item.caseVersion, 2);
      expect(item.initialDeliveryDueAt, isNotNull);
      expect(item.extensionLimitAt, isNotNull);
      expect(item.extensionUsed, isTrue);
      expect(item.supplierChangeUsed, isTrue);
      expect(item.procurementCaseStatus, 'ScheduleAssistance');
      expect(item.procurementRequest, contains('ScheduleSupport'));
      expect(item.waitingFor, 'AdminReview');
      expect(item.blockedReasons.length, 2);
    });

    test('ProcurementOrderItem defaults new procurement fields safely for legacy orders', () {
      final item = ProcurementOrderItem.fromJson({
        'poNo': 'PO-LEG-01',
        'supplierName': 'Vựa Cũ',
        'agreedSpec': 'M',
        'quantity': 10,
        'unitPrice': 200000,
        'receivedCount': 0,
        'status': 'Ordered',
      });

      expect(item.caseVersion, 0);
      expect(item.initialDeliveryDueAt, isNull);
      expect(item.extensionLimitAt, isNull);
      expect(item.extensionUsed, isFalse);
      expect(item.supplierChangeUsed, isFalse);
      expect(item.procurementCaseStatus, isNull);
      expect(item.procurementRequest, isNull);
      expect(item.waitingFor, isNull);
      expect(item.blockedReasons, isEmpty);
    });
  });
}
