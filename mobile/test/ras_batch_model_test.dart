import 'package:crabshare_mobile/features/operator/batches/batch_form_page.dart' show contractPlainText;
import 'package:crabshare_mobile/features/operator/batches/ras_batch_model.dart';
import 'package:crabshare_mobile/features/operator/data/operator_extended_models.dart';
import 'package:flutter_test/flutter_test.dart';

SpecOption _spec(String code, String size, double from, double? to, {String grade = 'G1'}) => SpecOption(
  specCode: code,
  name: code,
  sizeCode: size,
  gradeCode: grade,
  weightFromG: from,
  weightToG: to,
  weightBoundary: 'LowerInclusive',
  conversionWeightG: ((from + (to ?? from + 100)) / 2).round(),
);

void main() {
  group('vốn tối thiểu', () {
    test('80% số con, làm tròn lên', () {
      expect(minViableCrabsFor(200), 160);
      expect(minViableCrabsFor(101), 81);
      expect(minViableCrabsFor(0), 0);
    });
  });

  group('chi phí cả vụ', () {
    test('200 con cỡ 200 – 250g, giá 300.000 đ/kg', () {
      final draft = CostDraft(bracketId: '200-250', seedPricePerKg: 300000, feedAmount: 1500000, utilitiesAmount: 5000000);
      final m = computeCostMetrics(draft, 'FatteningMudCrab', 200, 25);
      expect(m.totalSeedKg, 45);
      expect(m.seedAmount, 13500000);
      expect(m.errors, isEmpty);
      expect(m.costPerCrab, 100000);
      expect(m.targetCapital, 20000000);
      expect(m.minViableCapital, 16000000);
    });

    test('thức ăn lệch xa mức tham chiếu thì bắt ghi lý do', () {
      final draft = CostDraft(bracketId: '200-250', seedPricePerKg: 300000, feedAmount: 4000000, utilitiesAmount: 5000000);
      final m = computeCostMetrics(draft, 'FatteningMudCrab', 200, 25);
      expect(m.feed.note, isNotNull);
      expect(m.feed.basisError, isNotNull);
      expect(m.costPerCrab, 0);

      draft.feedBasis = 'Báo giá đại lý thức ăn tháng 12';
      final ok = computeCostMetrics(draft, 'FatteningMudCrab', 200, 25);
      expect(ok.feed.basisError, isNull);
      expect(ok.errors, isEmpty);
    });

    test('vượt trần điện nước thì báo lỗi', () {
      final draft = CostDraft(bracketId: '200-250', seedPricePerKg: 300000, feedAmount: 1500000, utilitiesAmount: 30000000);
      final m = computeCostMetrics(draft, 'FatteningMudCrab', 200, 25);
      expect(m.utilities.error, contains('Tối đa'));
    });

    test('gửi đúng 3 dòng, cua đầu vào tính theo kg', () {
      final draft = CostDraft(bracketId: '200-250', seedPricePerKg: 300000, feedAmount: 1500000, utilitiesAmount: 5000000);
      final body = costDraftToRequest(draft, 'FatteningMudCrab', 200);
      final items = body['items'] as List;
      expect(items.map((i) => i['category']), ['Seed', 'Feed', 'Utilities']);
      expect(items.first['unit'], 'kg');
      expect(items.first['quantity'], 45);
      expect(items[1]['basis'], isNull);
    });
  });

  group('giá bán theo cỡ', () {
    final specs = [
      _spec('M1', 'M', 150, 250),
      _spec('L1', 'L', 250, 350),
      _spec('XL1', 'XL', 350, 500),
    ];

    test('cỡ nhỏ hơn cua đầu vào bị chặn', () {
      final bracket = bracketById('250-350', 'FatteningMudCrab');
      final prep = prepareOffers(specs, {'M1': 300000}, bracket);
      expect(prep.rows.first.compatibility.blocked, isTrue);
      expect(prep.rows.first.error, isNotNull);
      expect(prep.offers, isEmpty);
    });

    test('giá cỡ lớn không được thấp hơn cỡ nhỏ', () {
      final bracket = bracketById('200-250', 'FatteningMudCrab');
      final prep = prepareOffers(specs, {'M1': 400000, 'L1': 350000}, bracket);
      expect(prep.rows[1].error, contains('cao hơn cỡ M'));
      expect(prep.invalid, isTrue);
    });

    test('chưa nhập giá cỡ nào thì báo thiếu', () {
      final prep = prepareOffers(specs, {}, bracketById('200-250', 'FatteningMudCrab'));
      expect(prep.error, isNotNull);
    });
  });

  group('nhà cung cấp', () {
    test('số di động và +84 đều hợp lệ', () {
      expect(normalizeSupplierPhone('0912 345 678'), '0912345678');
      expect(normalizeSupplierPhone('+84 912 345 678'), '0912345678');
      expect(formatSupplierPhone('0912345678'), '0912 345 678');
    });

    test('số sai đầu hoặc có chữ bị chặn', () {
      expect(validateSupplierPhone('0112345678'), isNotNull);
      expect(validateSupplierPhone('09123abc78'), isNotNull);
      expect(validateSupplierName('123'), isNotNull);
      expect(validateSupplierName('Vựa cua Rạch Gốc'), isNull);
    });
  });

  test('chia lời 3 bậc theo ngưỡng sống', () {
    final tiers = shareTiers(85, 20);
    expect(tiers.map((t) => t.operatorPct), [20, 10, 0]);
    expect(tiers.first.label, 'Từ 85%');
  });

  test('bán kính giao 50 đến 300 km', () {
    expect(radiusError(100), isNull);
    expect(radiusError(20), isNotNull);
    expect(radiusError(null), isNotNull);
  });

  test('toàn văn hợp đồng: điền chỗ trống, bỏ ký hiệu', () {
    const md = '# HỢP ĐỒNG\n\n**Bên A:** {{operator.legal_name}}\n| Mục | Giá trị |\n|---|---|\n| Vốn | {{batch.target_capital}} |\nBên B: {{investor.name}}';
    final text = contractPlainText(md, {'operator.legal_name': 'HTX Cần Giờ', 'batch.target_capital': '4.500.000 đ'});
    expect(text, contains('HỢP ĐỒNG'));
    expect(text, contains('Bên A: HTX Cần Giờ'));
    expect(text, contains('Vốn · 4.500.000 đ'));
    expect(text, contains('Bên B: ……'));
    expect(text, isNot(contains('#')));
    expect(text, isNot(contains('---')));
  });
}
