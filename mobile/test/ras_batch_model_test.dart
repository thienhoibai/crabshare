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
    CostNormConfig norms({int maxPrice = 70000, double pct = 7, int investorSaleDays = 7}) => CostNormConfig(
      feedPctDefaultPerDay: pct,
      feedUnitPriceHardMaxVnd: maxPrice,
      utilitiesRateDefaultVnd: 1000,
      utilitiesRateHardMaxVnd: 5000,
      deviationYellowPct: 20,
      saleDays: 14,
      investorSaleDays: investorSaleDays,
    );
    CostDraft draft({int? feed = 30000, int utilities = 3700000, double? tolerance = 5}) => CostDraft(
      bracketId: '200-250',
      seedPricePerKg: 300000,
      seedTolerancePct: tolerance,
      feedPricePerKg: feed,
      utilitiesAmount: utilities,
    );
    CostMetrics metrics(CostDraft d, {CostNormConfig? n}) => computeCostMetrics(d, 'FatteningMudCrab', 100, 30, n ?? norms());

    test('chỉ nhập giá 1 kg, máy tự tính số kg và tiền thức ăn', () {
      // 100 con × 225 g = 22,5 kg; 7% × (30 + 50% × 7 = 33,5) ngày = 52,7625 → 52,8 kg × 30.000 đ
      final m = metrics(draft());
      expect(m.seedAmount, 6750000);
      expect((m.feed.kg, m.feed.days, m.feed.amount, m.feed.perCrabPerDay), (52.8, 37, 1584000, 473));
      expect(m.errors, isEmpty);
      expect(m.costPerCrab, 120340);
      expect(m.targetCapital, 12034000);
      expect(m.minViableCapital, 9627200);
      expect(metrics(draft(), n: norms(pct: 10, investorSaleDays: 0)).feed.kg, 67.5);
    });

    test('sai số khối lượng cua do người nuôi tự nhập, thiếu hoặc quá mức thì báo lỗi', () {
      expect(metrics(draft(tolerance: null)).errors, ['Nhập sai số khối lượng cua.']);
      for (final bad in [0.0, 50.1, 7.25]) {
        expect(metrics(draft(tolerance: bad)).seedToleranceError, 'Nhập từ 0,1% đến 50%, tối đa một chữ số lẻ.');
      }
      expect(metrics(draft(tolerance: 7.5)).errors, isEmpty);
      expect(costDraftToRequest(draft(tolerance: 7.5), 'FatteningMudCrab', 100, 1)['seedWeightTolerancePct'], 7.5);
    });

    test('giá vượt mức tối đa thì chặn, mức tối đa lấy từ cấu hình', () {
      expect(metrics(draft(feed: null)).feed.error, 'Nhập giá một kg thức ăn.');
      expect(
        metrics(draft(feed: 300000)).feed.error,
        'Giá 300.000 đ/kg cao hơn mức tối đa 70.000 đ/kg. Kiểm tra xem có gõ dư số 0 không.',
      );
      expect(metrics(draft(feed: 46000), n: norms(maxPrice: 45000)).feed.error, contains('45.000 đ/kg'));
      expect(metrics(draft(feed: 300000), n: norms(maxPrice: 300000)).feed.error, isNull);
    });

    test('chưa tải được cấu hình thì không đoán mức nào', () {
      final m = computeCostMetrics(draft(), 'FatteningMudCrab', 100, 30, null);
      expect(m.feed.error, startsWith('Chưa tải được'));
      expect(m.targetCapital, 0);
      expect(() => CostNormConfig.fromJson({'feedPctDefaultPerDay': 7}), throwsFormatException);
    });

    test('báo trước khoản người nuôi tự trả từ ngày bán thứ 8', () {
      final own = metrics(draft()).operatorOwnCost!;
      expect((own.fromDay, own.days), (8, 7));
      expect((own.feed, own.utilities, own.total, own.withDiscountRound), (331000, 700000, 1031000, 2062000));
    });

    test('vượt trần điện nước thì báo lỗi; thấp hơn chỉ cảnh báo, cao hơn mới bắt giải trình', () {
      expect(metrics(draft(utilities: 30000000)).utilities.error, contains('Tối đa'));
      final low = metrics(draft(utilities: 1000000));
      expect(low.utilities.requiresBasis, isFalse);
      expect(low.utilities.basisError, isNull);
      expect(low.utilities.note, contains('Thấp hơn mức tham chiếu'));
      final high = metrics(draft(utilities: 5000000));
      expect(high.utilities.requiresBasis, isTrue);
      expect(high.utilities.basisError, isNotNull);
    });

    test('gửi đúng 3 dòng, cua đầu vào và thức ăn tính theo kg', () {
      final d = draft();
      final items = costDraftToRequest(d, 'FatteningMudCrab', 100, metrics(d).feed.kg)['items'] as List;
      expect(items.map((i) => i['category']), ['Seed', 'Feed', 'Utilities']);
      expect((items.first['unit'], items.first['quantity']), ('kg', 22.5));
      expect((items[1]['unit'], items[1]['quantity'], items[1]['unitPrice']), ('kg', 52.8, 30000));
    });
  });

  group('giá bán theo cỡ', () {
    final specs = [
      _spec('M1', 'M', 150, 250),
      _spec('L1', 'L', 250, 350),
      _spec('XL1', 'XL', 350, 500),
    ];

    test('cỡ nhỏ hơn cua đầu vào bị chặn và mã cũ tự ánh xạ', () {
      expect(bracketById('250-350', 'FatteningMudCrab').id, '250-300');
      expect(bracketById('350-450', 'FatteningMudCrab').id, '300-350');
      final bracket = bracketById('250-300', 'FatteningMudCrab');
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
