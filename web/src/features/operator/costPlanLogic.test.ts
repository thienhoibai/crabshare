import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { computeCostPlanMetrics, costPlanDraftToRequest, initialCostPlanDraft, restoreCostDraft } from './costPlanLogic.ts'
import { DEFAULT_COST_NORM_CONFIG } from './rasBatchModel.ts'

const empty = initialCostPlanDraft(null)
const draft = { ...empty, seedPricePerKg: 320_000, feedAmount: 395_501, utilitiesAmount: 1_000_003 }

describe('Chi phí cả vụ', () => {
  it('starts blank and requires all three costs', () => {
    assert.equal(empty.feedAmount, null)
    assert.equal(empty.utilitiesAmount, null)
    assert.equal(computeCostPlanMetrics(empty, 40, 25).errors.length, 3)
    assert.equal(computeCostPlanMetrics({ ...draft, feedAmount: 0 }, 40, 25).errors.length, 1)
  })

  it('keeps exact amounts through a change of quantity, weight or days and a save/edit round trip', () => {
    const metrics = computeCostPlanMetrics(draft, 40, 25)
    assert.equal(metrics.totalSeedKg, 9)
    assert.equal(metrics.seedAmount, 2_880_000)
    assert.equal(metrics.costPerCrab, 106_888)
    assert.deepEqual(metrics.errors, [])
    for (const qty of [40, 60]) {
      const changed = { ...draft, seedBracketId: '250-350' as const }
      const plan = costPlanDraftToRequest(changed, qty)
      assert.equal(plan.milestones, null)
      assert.deepEqual(plan.items.slice(1).map((i) => [i.quantity, i.unit, i.unitPrice]),
        [[1, 'vụ', 395_501], [1, 'vụ', 1_000_003]])
      const items = plan.items.map((i) => ({ ...i, quantity: i.quantity!, unitPrice: i.unitPrice!, basis: i.basis ?? null }))
      const restored = initialCostPlanDraft({ plannedQuantity: qty, holdingDays: 30, crabType: 'RoeCrab', costPlan: { items } })
      assert.deepEqual(restored, changed)
    }
  })

  it('checks whole-season caps, reference amounts and explanations like the API', () => {
    const blocked = computeCostPlanMetrics({ ...draft, feedAmount: 2_700_001, utilitiesAmount: 5_000_001 }, 40, 25)
    assert.ok(blocked.feed.error?.includes('2.700.000'))
    assert.ok(blocked.utilities.error?.includes('5.000.000'))
    const warning = { ...draft, feedAmount: 500_000, utilitiesAmount: 1_500_000, feedBasis: 'ngắn' }
    assert.equal(computeCostPlanMetrics(warning, 40, 25).errors.length, 2)
    const explained = { ...warning, feedBasis: 'Giá cá tươi tăng', utilitiesBasis: 'Chi phí máy làm lạnh' }
    assert.deepEqual(computeCostPlanMetrics(explained, 40, 25).errors, [])
    assert.equal(costPlanDraftToRequest(explained, 40).items[1].basis, explained.feedBasis)
    assert.equal(computeCostPlanMetrics(draft, 40, 25, { ...DEFAULT_COST_NORM_CONFIG, feedUnitPriceRefVnd: 80_000 }).errors.length, 1)
    for (const utilitiesAmount of [500_000, 1_200_000, 1_200_500]) {
      assert.deepEqual(computeCostPlanMetrics({ ...draft, utilitiesAmount }, 40, 25).errors, [])
    }
    assert.equal(computeCostPlanMetrics({ ...draft, utilitiesAmount: 1_200_501 }, 40, 25).errors.length, 1)
  })

  it('validates seed costs and rounds fractional kg to the đồng', () => {
    const small = { ...draft, seedBracketId: '150-200' as const, seedPricePerKg: 81_940 }
    assert.equal(computeCostPlanMetrics(small, 1, 15).seedAmount, 14_340)
    assert.ok(computeCostPlanMetrics({ ...small, seedPricePerKg: 40_000 }, 40, 25).seedError?.includes('57.143'))
  })

  it('restores only manual entries from old browser drafts and totals from saved plans', () => {
    assert.equal(restoreCostDraft({ feedManual: false, feedQuantityKg: 12, feedUnitPrice: 45_000 }).feedAmount, null)
    assert.equal(restoreCostDraft({ feedManual: true, feedQuantityKg: 12, feedUnitPrice: 45_000 }).feedAmount, 540_000)
    const restored = initialCostPlanDraft({
      plannedQuantity: 600, holdingDays: 30, crabType: 'FatteningMudCrab',
      supplierTerms: { inputWeightBracketId: '150-200' },
      costPlan: { items: [
        { category: 'Seed', unit: 'con', quantity: 600, unitPrice: 220_000, basis: null },
        { category: 'Feed', unit: 'kg', quantity: 1200, unitPrice: 30_000, basis: 'Tự tính 5%' },
        { category: 'Utilities', unit: 'vụ', quantity: 1, unitPrice: 12_000_000, basis: 'Theo hóa đơn tháng 12' },
      ] },
    })
    assert.equal(restored.seedBracketId, '150-200')
    assert.equal(restored.seedPricePerKg, Math.round((220_000 * 1000) / 175))
    assert.equal(restored.feedAmount, 36_000_000)
    assert.equal(restored.feedBasis, '')
    assert.equal(restored.utilitiesAmount, 12_000_000)
    assert.equal(restored.utilitiesBasis, 'Theo hóa đơn tháng 12')
    assert.equal(costPlanDraftToRequest(draft, 40).inputWeightBracketId, '200-250')
  })
})
