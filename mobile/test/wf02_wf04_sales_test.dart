import 'package:crabshare_mobile/features/customer/data/shortage_models.dart';
import 'package:flutter_test/flutter_test.dart';

void main() {
  group('WF-02 / WF-04 mobile models', () {
    test('parses ShortageResponseItem and evaluates 24h expiry', () {
      final issued = DateTime.parse('2026-12-20T08:00:00Z');
      final expires = DateTime.parse('2026-12-21T08:00:00Z');
      final item = ShortageResponseItem.fromJson({
        'shortageId': 12,
        'batchCode': 'CS-P1',
        'orderNo': 'DH-001',
        'trancheId': 7,
        'trancheSeq': 1,
        'lineId': 3,
        'specCode': 'THIT-200-300-G1',
        'specName': 'Cua thịt 200-300g Đạt',
        'version': 2,
        'orderedCrabs': 10,
        'allocatedCrabs': 6,
        'missingCrabs': 4,
        'estimatedRefundAccept': 400000,
        'estimatedRefundCancel': 1000000,
        'status': 'Pending',
        'issuedAt': issued.toIso8601String(),
        'expiresAt': expires.toIso8601String(),
        'refundAmount': 0,
      });

      expect(item.isPending, isTrue);
      expect(item.missingCrabs, 4);
      expect(item.isExpiredAt(DateTime.parse('2026-12-21T07:59:59Z')), isFalse);
      expect(item.isExpiredAt(expires), isTrue);
    });

    test('parses SellingPermissionSummary from server', () {
      final perms = SellingPermissionSummary.fromJson({
        'canOfftake': false,
        'canWholesale': true,
        'canDirectOffPlatformSale': false,
        'salesCloseAt': '2026-12-30T00:00:00Z',
        'blockedReason': null,
      });

      expect(perms.canOfftake, isFalse);
      expect(perms.canWholesale, isTrue);
      expect(perms.canDirectOffPlatformSale, isFalse);
      expect(perms.salesCloseAt, isNotNull);
    });

    test('enforces wholesale 14d close and 48h max receive window', () {
      final w = WholesaleWindowInfo.fromJson({
        'salesCloseAt': '2026-12-30T00:00:00Z',
        'maxReceiveAt': '2026-12-22T08:00:00Z',
      });

      expect(w.isOpenAt(DateTime.parse('2026-12-29T23:59:59Z')), isTrue);
      expect(w.isOpenAt(DateTime.parse('2026-12-30T00:00:00Z')), isFalse);
      expect(w.isReceiveAllowed(DateTime.parse('2026-12-22T08:00:00Z')), isTrue);
      expect(w.isReceiveAllowed(DateTime.parse('2026-12-22T08:00:01Z')), isFalse);
    });
  });
}
