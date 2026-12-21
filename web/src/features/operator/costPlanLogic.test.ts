import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { computeCostPlanMetrics, costPlanDraftToRequest, initialCostPlanDraft, restoreCostDraft } from './costPlanLogic.ts'
import type { RasCostPlanDraft } from './costPlanLogic.ts'
import {
  addDaysIso,
  assessOutputSizeForInput,
  inputWeightBracketById,
  validateFundingDeadlineDate,
  type CostNormConfig,
} from './rasBatchModel.ts'

/** Giá trị máy chủ trả ở /api/batches/cost-norms (V092). */
const norms: CostNormConfig = {
  feedPctMinPerDay: 5, feedPctDefaultPerDay: 7, feedPctMaxPerDay: 10, feedPctHardCapPerDay: 15,
  feedUnitPriceRefVnd: 35_000, feedUnitPriceHardMaxVnd: 70_000,
  utilitiesRateDefaultVnd: 1_000, utilitiesRateHardMaxVnd: 5_000,
  deviationYellowPct: 20, deviationRedPct: 40, saleDays: 14, investorSaleDays: 7,
}
const metricsOf = (d: RasCostPlanDraft, qty = 40, days = 25, n: CostNormConfig | null = norms) => computeCostPlanMetrics(d, qty, days, n)

const empty = initialCostPlanDraft(null)
const draft = { ...empty, seedPricePerKg: 320_000, feedPricePerKg: 30_000, utilitiesAmount: 1_280_000 }

describe('Chi phí cả vụ', () => {
  it('starts blank and requires all three costs', () => {
    assert.equal(empty.feedPricePerKg, null)
    assert.equal(empty.utilitiesAmount, null)
    assert.equal(metricsOf(empty).errors.length, 3)
    assert.equal(metricsOf({ ...draft, feedPricePerKg: null }).feed.error, 'Nhập giá một kg thức ăn.')
    assert.ok(metricsOf({ ...draft, utilitiesAmount: 999 }).utilities.error?.includes('1.000'))
    assert.ok(metricsOf({ ...draft, feedPricePerKg: 3 }).feed.error?.includes('thiếu số 0'))
  })

  it('computes feed kg, money and per-crab cost from the price of one kg', () => {
    // 100 con × 225 g = 22,5 kg; 7% × (30 + 7) ngày = 58,275 → 58,3 kg × 30.000 đ
    const { feed } = metricsOf(draft, 100, 30)
    assert.deepEqual([feed.kg, feed.days, feed.amount, feed.perCrabPerDay, feed.error], [58.3, 37, 1_749_000, 473, undefined])
    assert.equal(metricsOf(draft, 100, 30, { ...norms, feedPctDefaultPerDay: 10, investorSaleDays: 0 }).feed.kg, 67.5)
  })

  it('takes the maximum feed price from configuration and says why it blocks', () => {
    assert.equal(metricsOf({ ...draft, feedPricePerKg: 70_000 }).feed.error, undefined)
    assert.equal(metricsOf({ ...draft, feedPricePerKg: 300_000 }).feed.error,
      'Giá 300.000 đ/kg cao hơn mức tối đa 70.000 đ/kg. Kiểm tra xem có gõ dư số 0 không.')
    assert.ok(metricsOf({ ...draft, feedPricePerKg: 46_000 }, 40, 25, { ...norms, feedUnitPriceHardMaxVnd: 45_000 }).feed.error?.includes('45.000 đ/kg'))
    // Chưa đọc được cấu hình thì không đoán mức nào cả.
    const unknown = metricsOf(draft, 40, 25, null)
    assert.ok(unknown.feed.error?.startsWith('Chưa tải được'))
    assert.equal(unknown.targetCapital, 0)
  })

  it('tells the farmer what the selling days after the funded ones cost', () => {
    const own = metricsOf({ ...draft, utilitiesAmount: 3_700_000 }, 100, 30).operatorOwnCost
    assert.deepEqual(own, { fromDay: 8, days: 7, feed: 331_000, utilities: 700_000, total: 1_031_000, withDiscountRound: 2_062_000 })
    assert.equal(metricsOf(empty).operatorOwnCost, null)
    assert.equal(metricsOf(draft, 40, 25, { ...norms, investorSaleDays: 14 }).operatorOwnCost, null)
  })

  it('keeps exact amounts and min/max batch capital through save/edit round trip', () => {
    const metrics = metricsOf(draft)
    // 2.880.000 cua + 20,2 kg × 30.000 + 1.280.000 điện nước = 4.766.000 đ ÷ 40 con
    assert.equal(metrics.rawTotal, 4_766_000)
    assert.equal(metrics.costPerCrab, 119_150)
    assert.equal(metrics.targetCapital, 4_766_000)
    assert.equal(metrics.minViableCrabs, 32)
    assert.equal(metrics.minViableCapital, 3_812_800)
    assert.deepEqual(metrics.errors, [])
    for (const qty of [40, 60]) {
      const changed = { ...draft, seedBracketId: '250-350' as const }
      const feedKg = metricsOf(changed, qty).feed.kg
      const plan = costPlanDraftToRequest(changed, qty, feedKg)
      assert.equal(plan.milestones, null)
      assert.deepEqual(plan.items.slice(1).map((i) => [i.quantity, i.unit, i.unitPrice]),
        [[feedKg, 'kg', 30_000], [1, 'vụ', 1_280_000]])
      const items = plan.items.map((i) => ({ ...i, quantity: i.quantity!, unitPrice: i.unitPrice!, basis: i.basis ?? null }))
      const restored = initialCostPlanDraft({ plannedQuantity: qty, holdingDays: 30, crabType: 'RoeCrab', costPlan: { items } })
      assert.deepEqual(restored, changed)
    }
  })

  it('checks whole-season utilities caps, reference amounts and explanations like the API', () => {
    assert.ok(metricsOf({ ...draft, utilitiesAmount: 6_400_001 }).utilities.error?.includes('6.400.000'))
    const warning = { ...draft, utilitiesAmount: 1_900_000, utilitiesBasis: 'ngắn' }
    const warningMetrics = metricsOf(warning)
    assert.equal(warningMetrics.errors.length, 1)
    // Vốn tối thiểu / tối đa vẫn phải hiện ngay cả khi có cảnh báo lệch định mức điện nước chưa ghi lý do.
    assert.ok(warningMetrics.costPerCrab > 0)
    assert.ok(warningMetrics.targetCapital > 0)
    assert.ok(warningMetrics.minViableCapital > 0)
    assert.deepEqual(metricsOf({ ...warning, utilitiesBasis: 'Chi phí máy làm lạnh' }).errors, [])
    for (const utilitiesAmount of [640_000, 1_536_000]) {
      assert.deepEqual(metricsOf({ ...draft, utilitiesAmount }).errors, [])
    }
    assert.equal(metricsOf({ ...draft, utilitiesAmount: 1_540_000 }).errors.length, 1)
  })

  it('validates seed costs and rounds fractional kg to the đồng', () => {
    const small = { ...draft, seedBracketId: '150-200' as const, seedPricePerKg: 81_940 }
    assert.equal(metricsOf(small, 1, 15).seedAmount, 14_340)
    assert.ok(metricsOf({ ...small, seedPricePerKg: 40_000 }).seedError?.includes('57.143'))
  })

  it('restores the feed price from drafts and saved plans, and leaves it blank for old total-amount plans', () => {
    assert.equal(restoreCostDraft({ feedManual: false, feedUnitPrice: 45_000 }).feedPricePerKg, null)
    assert.equal(restoreCostDraft({ feedManual: true, feedUnitPrice: 45_000 }).feedPricePerKg, 45_000)
    assert.equal(restoreCostDraft({ feedPricePerKg: 28_000 }).feedPricePerKg, 28_000)
    const saved = (feed: { unit: string; quantity: number; unitPrice: number }) => initialCostPlanDraft({
      plannedQuantity: 600, holdingDays: 30, crabType: 'FatteningMudCrab',
      costPlan: { items: [
        { category: 'Seed', unit: 'con', quantity: 600, unitPrice: 220_000, basis: null },
        { category: 'Feed', basis: null, ...feed },
        { category: 'Utilities', unit: 'vụ', quantity: 1, unitPrice: 12_000_000, basis: 'Theo hóa đơn tháng 12' },
      ] },
    })
    const restored = saved({ unit: 'kg', quantity: 1200, unitPrice: 30_000 })
    assert.equal(restored.seedPricePerKg, Math.round((220_000 * 1000) / 225))
    assert.equal(restored.feedPricePerKg, 30_000)
    assert.equal(restored.utilitiesAmount, 12_000_000)
    assert.equal(restored.utilitiesBasis, 'Theo hóa đơn tháng 12')
    assert.equal(saved({ unit: 'vụ', quantity: 1, unitPrice: 36_000_000 }).feedPricePerKg, null)
  })

  it('hard-blocks output size brackets whose exclusive upper bound is at or below input midpoint', () => {
    const sizeM = { sizeCode: 'M', weightFromG: 250, weightToG: 300, weightBoundary: 'LowerInclusive' }
    const sizeXL = { sizeCode: 'XL', weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive' }
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('150-200')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('200-250')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('250-350')).status, 'blocked_smaller')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('350-450')).status, 'blocked_smaller')
    assert.equal(assessOutputSizeForInput(sizeXL, inputWeightBracketById('250-350')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeXL, inputWeightBracketById('350-450')).status, 'blocked_smaller')
  })

  it('validates funding deadline within 1 to 60 days from today', () => {
    const today = '2026-12-21'
    assert.equal(validateFundingDeadlineDate('', today), 'Chọn hạn góp vốn cho lô.')
    assert.equal(validateFundingDeadlineDate('31/02/2026', today), 'Ngày hạn góp vốn không hợp lệ.')
    assert.ok(validateFundingDeadlineDate(today, today)?.includes('Hạn góp vốn phải từ ngày mai trở đi.'))
    assert.equal(validateFundingDeadlineDate(addDaysIso(today, 1), today), undefined)
    assert.equal(validateFundingDeadlineDate(addDaysIso(today, 60), today), undefined)
    assert.ok(validateFundingDeadlineDate(addDaysIso(today, 61), today)?.includes('60 ngày tới'))
  })
})
