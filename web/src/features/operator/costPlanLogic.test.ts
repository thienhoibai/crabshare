import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './costPlanLogic.ts'

describe('costPlanLogic', () => {
  it('computes Seed from weight bracket midpoint and auto-computes Feed and Utilities', () => {
    const draft: RasCostPlanDraft = {
      seedBracketId: '200-250', // midpoint 225g
      seedPricePerKg: 320_000,
      feedManual: false,
      feedQuantityKg: null,
      feedUnitPrice: null,
      utilitiesManual: false,
      utilitiesAmount: null,
    }
    const m = computeCostPlanMetrics(draft, 40, 25)
    assert.equal(m.seedMidpointG, 225)
    assert.equal(m.totalSeedKg, 9)
    assert.equal(m.seedAmount, 2_880_000)
    assert.equal(m.perCrabSeed, 72_000)
    assert.equal(m.feedQuantityKg, 11.3)
    assert.equal(m.feedUnitPrice, 35_000)
    assert.equal(m.feedAmount, 395_500)
    assert.equal(m.utilitiesAmount, 1_000_000)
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
        basis: null,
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
      feedQuantityKg: 50,
      feedUnitPrice: 30_000,
      utilitiesManual: false,
      utilitiesAmount: null,
    }
    const m1 = computeCostPlanMetrics(manualFeedDraft, 40, 25)
    assert.equal(m1.feedAmount, 1_500_000)
    assert.equal(m1.utilitiesAmount, 1_000_000)

    const m2 = computeCostPlanMetrics(manualFeedDraft, 60, 25)
    assert.equal(m2.feedAmount, 1_500_000) // manual override untouched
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
        utilitiesManual: false,
        utilitiesAmount: null,
      },
      40,
      25,
    )
    assert.ok(tooCheap.errors.some((e) => e.includes('10.000 đến 1.000.000')))

    const missingManual = computeCostPlanMetrics(
      {
        seedBracketId: '200-250',
        seedPricePerKg: 320_000,
        feedManual: true,
        feedQuantityKg: null,
        feedUnitPrice: 30_000,
        utilitiesManual: true,
        utilitiesAmount: null,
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
        utilitiesManual: false,
        utilitiesAmount: null,
      },
      40,
      25,
    )
    assert.ok(subMilliFeed.errors.some((e) => e.includes('0,001 kg')))
  })

  it('rounds milli-unit money exactly like C# decimal AwayFromZero (no IEEE-754 1-VND drift)', () => {
    const m = computeCostPlanMetrics(
      {
        seedBracketId: '150-200', // 0.175 kg for 1 crab
        seedPricePerKg: 81_940, // 0.175 * 81940 = 14339.5 exact (IEEE-754 gives 14339.499999999998)
        feedManual: false,
        feedQuantityKg: null,
        feedUnitPrice: null,
        utilitiesManual: false,
        utilitiesAmount: null,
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
