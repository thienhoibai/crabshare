import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  evaluateFeedDraft,
  evaluateUtilitiesDraft,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './costPlanLogic.ts'
import { DEFAULT_COST_NORM_CONFIG } from './rasBatchModel.ts'

describe('costPlanLogic', () => {
  it('computes Seed from weight bracket midpoint and auto-computes Feed and Utilities', () => {
    const draft: RasCostPlanDraft = {
      seedBracketId: '200-250', // midpoint 225g
      seedPricePerKg: 320_000,
      feedManual: false,
      feedQuantityKg: null,
      feedUnitPrice: null,
      feedBasis: '',
      utilitiesManual: false,
      utilitiesAmount: null,
      utilitiesBasis: '',
    }
    const m = computeCostPlanMetrics(draft, 40, 25)
    assert.equal(m.seedMidpointG, 225)
    assert.equal(m.totalSeedKg, 9)
    assert.equal(m.seedAmount, 2_880_000)
    assert.equal(m.perCrabSeed, 72_000)
    assert.equal(m.feedQuantityKg, 11.3)
    assert.equal(m.feedUnitPrice, 35_000)
    assert.equal(m.feedAmount, 395_500)
    assert.equal(m.feedAssessment.level, 'ok')
    assert.equal(m.utilitiesAmount, 1_000_000)
    assert.equal(m.utilitiesAssessment.level, 'ok')
    assert.equal(m.batchTotal, 4_275_500)
    assert.equal(m.costPerCrab, 106_888)
    assert.equal(m.targetCapital, 4_275_520)
    assert.deepEqual(m.missing, [])
    assert.deepEqual(m.errors, [])

    const req = costPlanDraftToRequest(draft, 40, 25)
    assert.equal(req.milestones, null)
    assert.deepEqual(req.items, [
      {
        category: 'Seed',
        description: 'Cua đầu vào',
        quantity: 9,
        unit: 'kg',
        unitPrice: 320_000,
        basis: 'Khoảng 200 – 250g/con (~225g) × 40 con',
        costBearer: 'Batch',
      },
      {
        category: 'Feed',
        description: 'Thức ăn cả vụ',
        quantity: 11.3,
        unit: 'kg',
        unitPrice: 35_000,
        basis: 'Tự tính 5% khối lượng/ngày × 25 ngày',
        costBearer: 'Batch',
      },
      {
        category: 'Utilities',
        description: 'Chi phí vận hành RAS (điện, nước)',
        quantity: 1,
        unit: 'vụ',
        unitPrice: 1_000_000,
        basis: 'Định mức 1.000 đ/hộp/ngày × 40 hộp × 25 ngày',
        costBearer: 'Batch',
      },
    ])
  })

  it('recalculates auto Feed and Utilities when quantity or bracket changes, without touching manual overrides', () => {
    const manualFeedDraft: RasCostPlanDraft = {
      seedBracketId: '250-350', // midpoint 300g
      seedPricePerKg: 350_000,
      feedManual: true,
      feedQuantityKg: 20, // 20 / (12 * 25) = 6.67%/ngày (trong chuẩn 3–8%)
      feedUnitPrice: 30_000,
      feedBasis: '',
      utilitiesManual: false,
      utilitiesAmount: null,
      utilitiesBasis: '',
    }
    const m1 = computeCostPlanMetrics(manualFeedDraft, 40, 25)
    assert.equal(m1.feedAmount, 600_000)
    assert.equal(m1.feedAssessment.level, 'ok')
    assert.equal(m1.utilitiesAmount, 1_000_000)
    assert.deepEqual(m1.errors, [])

    const m2 = computeCostPlanMetrics(manualFeedDraft, 60, 25)
    assert.equal(m2.feedAmount, 600_000) // manual override untouched
    assert.equal(m2.utilitiesAmount, 1_500_000) // auto utilities updated to 60 * 25 * 1000
  })

  it('validates per-crab seed bounds (10,000 - 1,000,000 VND/crab) and missing manual overrides', () => {
    const tooCheap = computeCostPlanMetrics(
      {
        seedBracketId: '150-200', // 175g
        seedPricePerKg: 40_000, // 7,000/con < 10,000
        feedManual: false,
        feedQuantityKg: null,
        feedUnitPrice: null,
        feedBasis: '',
        utilitiesManual: false,
        utilitiesAmount: null,
        utilitiesBasis: '',
      },
      40,
      25,
    )
    assert.ok(tooCheap.errors.some((e) => e.includes('10.000 đ/con') && e.includes('57.143 đ/kg')))

    const missingManual = computeCostPlanMetrics(
      {
        seedBracketId: '200-250',
        seedPricePerKg: 320_000,
        feedManual: true,
        feedQuantityKg: null,
        feedUnitPrice: 30_000,
        feedBasis: '',
        utilitiesManual: true,
        utilitiesAmount: null,
        utilitiesBasis: '',
      },
      40,
      25,
    )
    assert.ok(missingManual.missing.includes('Số lượng thức ăn cả vụ'))
    assert.ok(missingManual.missing.includes('Chi phí điện, nước cả vụ'))

    // Finding #2: sub-0.001 kg manual feed rounds to 0 kg and must fail client validation
    const subMilliFeed = computeCostPlanMetrics(
      {
        seedBracketId: '200-250',
        seedPricePerKg: 320_000,
        feedManual: true,
        feedQuantityKg: 0.0004,
        feedUnitPrice: 35_000,
        feedBasis: '',
        utilitiesManual: false,
        utilitiesAmount: null,
        utilitiesBasis: '',
      },
      40,
      25,
    )
    assert.ok(subMilliFeed.errors.some((e) => e.includes('0,001 kg')))
  })

  it('blocks biological/utilities hard caps and requires Basis on warning/highRisk deviations', () => {
    // 40 con × 225g = 9 kg đàn × 25 ngày = 225 kg-ngày. Trần sinh học 10% = 22.5 kg.
    const bioBlocked = computeCostPlanMetrics(
      {
        seedBracketId: '200-250',
        seedPricePerKg: 320_000,
        feedManual: true,
        feedQuantityKg: 30, // 13.3%/ngày > 10%
        feedUnitPrice: 35_000,
        feedBasis: 'Lý do dài hơn 8 ký tự vẫn phải bị chặn cứng',
        utilitiesManual: true,
        utilitiesAmount: 6_000_000, // 6.000 đ/hộp/ngày > 5.000 đ/hộp/ngày
        utilitiesBasis: 'Lý do cũng phải bị chặn cứng',
      },
      40,
      25,
    )
    assert.equal(bioBlocked.feedAssessment.level, 'blocked')
    assert.equal(bioBlocked.utilitiesAssessment.level, 'blocked')
    assert.ok(bioBlocked.errors.some((e) => e.includes('quá nhiều cho đàn cua')))
    assert.ok(bioBlocked.errors.some((e) => e.includes('trần cho phép')))

    // Mức Vàng/Đỏ (+35% giá thức ăn, +30% điện nước) mà thiếu Basis => missing
    const flaggedNoBasis = computeCostPlanMetrics(
      {
        seedBracketId: '200-250',
        seedPricePerKg: 320_000,
        feedManual: true,
        feedQuantityKg: 11.3,
        feedUnitPrice: 48_000, // +37.1% => warning
        feedBasis: '',
        utilitiesManual: true,
        utilitiesAmount: 1_500_000, // +50% => highRisk
        utilitiesBasis: 'ngắn',
      },
      40,
      25,
    )
    assert.equal(flaggedNoBasis.feedAssessment.level, 'warning')
    assert.equal(flaggedNoBasis.utilitiesAssessment.level, 'highRisk')
    assert.ok(flaggedNoBasis.missing.includes('Căn cứ giải trình thức ăn'))
    assert.ok(flaggedNoBasis.errors.some((e) => e.includes('tối thiểu 8 ký tự')))

    // Đủ Basis >= 8 ký tự => Pass và đẩy Basis vào payload
    const validFlagged: RasCostPlanDraft = {
      seedBracketId: '200-250',
      seedPricePerKg: 320_000,
      feedManual: true,
      feedQuantityKg: 11.3,
      feedUnitPrice: 48_000,
      feedBasis: 'Báo giá cá tạp vựa Năm Căn mùa mưa ngày 14/12',
      utilitiesManual: true,
      utilitiesAmount: 1_500_000,
      utilitiesBasis: 'Bổ sung máy làm lạnh nước theo hóa đơn EVN tháng 11',
    }
    const okFlagged = computeCostPlanMetrics(validFlagged, 40, 25)
    assert.deepEqual(okFlagged.missing, [])
    assert.deepEqual(okFlagged.errors, [])
    const req = costPlanDraftToRequest(validFlagged, 40, 25)
    assert.equal(req.items[1].basis, validFlagged.feedBasis)
    assert.equal(req.items[2].basis, validFlagged.utilitiesBasis)

    // Đổi cấu hình DB (norms) => evaluate phản ánh ngay
    const customNorms = { ...DEFAULT_COST_NORM_CONFIG, feedUnitPriceRefVnd: 50_000 }
    assert.equal(evaluateFeedDraft(11.3, 48_000, 9, 25, customNorms).level, 'ok')
    assert.equal(evaluateUtilitiesDraft(1_200_000, 40, 25, DEFAULT_COST_NORM_CONFIG).level, 'ok') // +20% (biên)
    assert.equal(evaluateUtilitiesDraft(1_250_000, 40, 25, DEFAULT_COST_NORM_CONFIG).level, 'warning') // +25%
  })

  it('rounds milli-unit money exactly like C# decimal AwayFromZero (no IEEE-754 1-VND drift)', () => {
    const m = computeCostPlanMetrics(
      {
        seedBracketId: '150-200', // 0.175 kg for 1 crab
        seedPricePerKg: 81_940, // 0.175 * 81940 = 14339.5 exact (IEEE-754 gives 14339.499999999998)
        feedManual: false,
        feedQuantityKg: null,
        feedUnitPrice: null,
        feedBasis: '',
        utilitiesManual: false,
        utilitiesAmount: null,
        utilitiesBasis: '',
      },
      1,
      15,
    )
    assert.equal(m.seedAmount, 14_340)
  })

  it('recovers legacy saved draft (unit=con or unit=kg) into nearest bracket and preserves manual overrides', () => {
    const legacyConDraft = initialCostPlanDraft({
      plannedQuantity: 600,
      holdingDays: 30,
      crabType: 'FatteningMudCrab',
      costPlan: {
        items: [
          { category: 'Seed', unit: 'con', quantity: 600, unitPrice: 220_000, basis: null },
          { category: 'Feed', unit: 'kg', quantity: 1200, unitPrice: 30_000, basis: null },
          { category: 'Utilities', unit: 'vụ', quantity: 1, unitPrice: 12_000_000, basis: null },
        ],
      },
    })
    // Legacy unit=con maps to nearest default bracket 200-250 (225g) and preserves unit cost
    assert.equal(legacyConDraft.seedBracketId, '200-250')
    assert.equal(legacyConDraft.seedPricePerKg, Math.round((220_000 * 1000) / 225))
    assert.equal(legacyConDraft.feedManual, true)
    assert.equal(legacyConDraft.feedQuantityKg, 1200)
    assert.equal(legacyConDraft.feedUnitPrice, 30_000)
    assert.equal(legacyConDraft.utilitiesManual, true)
    assert.equal(legacyConDraft.utilitiesAmount, 12_000_000)

    const autoSavedDraft = initialCostPlanDraft({
      plannedQuantity: 40,
      holdingDays: 25,
      crabType: 'FatteningMudCrab',
      costPlan: {
        items: [
          { category: 'Seed', unit: 'kg', quantity: 12, unitPrice: 350_000, basis: 'Khoảng 250 – 350g/con (~300g) × 40 con' },
          { category: 'Feed', unit: 'kg', quantity: 15, unitPrice: 35_000, basis: null },
          { category: 'Utilities', unit: 'vụ', quantity: 1, unitPrice: 1_000_000, basis: null },
        ],
      },
    })
    assert.equal(autoSavedDraft.seedBracketId, '250-350')
    assert.equal(autoSavedDraft.seedPricePerKg, 350_000)
    assert.equal(autoSavedDraft.feedManual, false)
    assert.equal(autoSavedDraft.utilitiesManual, false)
  })
})
