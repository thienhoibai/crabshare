import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { computeCostPlanMetrics, costPerCrabParts, costPlanDraftToRequest, initialCostPlanDraft, restoreCostDraft } from './costPlanLogic.ts'
import type { RasCostPlanDraft } from './costPlanLogic.ts'
import {
  addDaysIso,
  assessOutputSizeForInput,
  inputWeightBracketById,
  validateFundingDeadlineDate,
  type CostNormConfig,
} from './rasBatchModel.ts'

/** Giá trị máy chủ trả ở /api/batches/cost-norms (V099). */
const norms: CostNormConfig = {
  feedPctMinPerDay: 2, feedPctDefaultPerDay: 4.5, feedPctMaxPerDay: 8, feedPctHardCapPerDay: 15,
  feedUnitPriceRefVnd: 35_000, feedUnitPriceHardMaxVnd: 70_000,
  utilitiesRateDefaultVnd: 350, utilitiesRateHardMaxVnd: 5_000,
  deviationYellowPct: 20, deviationRedPct: 40, saleDays: 14, investorSaleDays: 7,
}
const metricsOf = (d: RasCostPlanDraft, qty = 40, days: number | null = 25, n: CostNormConfig | null = norms) => computeCostPlanMetrics(d, qty, days, n)

const empty = initialCostPlanDraft(null)
const draft = { ...empty, seedPricePerKg: 320_000, seedTolerancePct: 5, feedPricePerKg: 30_000, utilitiesAmount: 448_000 }

describe('Chi phí cả vụ', () => {
  it('starts blank and requires all three costs and the weight tolerance', () => {
    assert.equal(empty.feedPricePerKg, null)
    assert.equal(empty.feedKgOverride, null)
    assert.equal(empty.utilitiesAmount, null)
    assert.equal(empty.seedTolerancePct, null)
    assert.equal(metricsOf(empty).errors.length, 4)
    assert.equal(metricsOf({ ...draft, feedPricePerKg: null }).feed.error, 'Nhập giá một kg thức ăn.')
    assert.ok(metricsOf({ ...draft, utilitiesAmount: 999 }).utilities.error?.includes('1.000'))
    assert.ok(metricsOf({ ...draft, feedPricePerKg: 3 }).feed.error?.includes('thiếu số 0'))
  })

  it('splits the cost of one crab into three parts that add up exactly', () => {
    for (const [d, qty, days] of [[draft, 40, 25], [draft, 33, 30], [{ ...draft, utilitiesAmount: 1_000 }, 2_000, 30], [{ ...draft, seedPricePerKg: 123_457 }, 7, 19]] as const) {
      const m = metricsOf(d, qty, days)
      const parts = costPerCrabParts(m, qty)
      assert.ok(m.costPerCrab > 0)
      assert.equal(parts.seed + parts.feed + parts.utilities, m.costPerCrab)
      assert.ok(Object.values(parts).every((n) => n >= 0))
    }
    // Số ngày nuôi sai thì chưa biết tiền thức ăn: không được báo tổng thiếu khoản này.
    const noDays = metricsOf(draft, 40, null)
    assert.equal(noDays.costPerCrab, 0)
    assert.equal(noDays.targetCapital, 0)
    // Mới nhập giá cua thì đã thấy phần tiền cua, chưa có tổng.
    const partial = metricsOf({ ...empty, seedPricePerKg: 320_000 })
    assert.equal(partial.costPerCrab, 0)
    assert.deepEqual(costPerCrabParts(partial, 40), { seed: 72_000, feed: 0, utilities: 0 })
    assert.deepEqual(costPerCrabParts(partial, 0), { seed: 0, feed: 0, utilities: 0 })
  })

  it('computes feed kg, money and per-crab cost from effective feed days and supports custom kg override', () => {
    // 100 con × 225 g = 22,5 kg; 4,5% × (30 + 50% × 7 = 33,5) ngày = 33,91875 → 33,9 kg × 30.000 đ
    const { feed } = metricsOf(draft, 100, 30)
    assert.deepEqual([feed.kg, feed.effectiveDays, feed.amount, feed.perCrabPerDay, feed.error], [33.9, 33.5, 1_017_000, 304, undefined])
    assert.equal(metricsOf(draft, 100, 30, { ...norms, feedPctDefaultPerDay: 10, investorSaleDays: 0 }).feed.kg, 67.5)
    // Tự chỉnh số kg trong trần sinh học thì giữ nguyên; vượt trần thì chặn.
    const custom = metricsOf({ ...draft, feedKgOverride: 15 }, 100, 30)
    assert.equal(custom.feed.kg, 15)
    assert.equal(custom.feed.isCustomKg, true)
    assert.equal(custom.feed.kgError, undefined)
    assert.ok(metricsOf({ ...draft, feedKgOverride: 120 }, 100, 30).feed.kgError?.includes('kg cả vụ'))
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
    assert.deepEqual(own, { fromDay: 8, days: 7, feed: 213_000, utilities: 700_000, total: 913_000, withDiscountRound: 1_825_000 })
    assert.equal(metricsOf(empty).operatorOwnCost, null)
    assert.equal(metricsOf(draft, 40, 25, { ...norms, investorSaleDays: 14 }).operatorOwnCost, null)
  })

  it('keeps exact amounts and min/max batch capital through save/edit round trip', () => {
    const metrics = metricsOf(draft)
    // 2.880.000 cua + 11,5 kg × 30.000 + 448.000 điện nước = 3.673.000 đ ÷ 40 con
    assert.equal(metrics.rawTotal, 3_673_000)
    assert.equal(metrics.costPerCrab, 91_825)
    assert.equal(metrics.targetCapital, 3_673_000)
    assert.equal(metrics.minViableCrabs, 32)
    assert.equal(metrics.minViableCapital, 2_938_400)
    assert.deepEqual(metrics.errors, [])
    for (const qty of [40, 60]) {
      const changed = { ...draft, seedBracketId: '250-300' as const }
      const feedKg = metricsOf(changed, qty).feed.kg
      const plan = costPlanDraftToRequest(changed, qty, feedKg)
      assert.equal(plan.milestones, null)
      assert.equal(plan.inputWeightBracketId, '250-300')
      assert.deepEqual(plan.items.slice(1).map((i) => [i.quantity, i.unit, i.unitPrice]),
        [[feedKg, 'kg', 30_000], [1, 'vụ', 448_000]])
      const items = plan.items.map((i) => ({ ...i, quantity: i.quantity!, unitPrice: i.unitPrice!, basis: i.basis ?? null }))
      const restored = initialCostPlanDraft({ plannedQuantity: qty, holdingDays: 30, crabType: 'RoeCrab', costPlan: { items, seedWeightTolerancePct: plan.seedWeightTolerancePct } })
      assert.deepEqual(restored, changed)
    }
  })

  it('checks whole-season utilities caps, reference amounts and explanations like the API', () => {
    assert.ok(metricsOf({ ...draft, utilitiesAmount: 6_400_001 }).utilities.error?.includes('6.400.000'))
    const warning = { ...draft, utilitiesAmount: 600_000, utilitiesBasis: 'ngắn' }
    const warningMetrics = metricsOf(warning)
    assert.equal(warningMetrics.errors.length, 1)
    // Vốn tối thiểu / tối đa vẫn phải hiện ngay cả khi có cảnh báo lệch định mức điện nước chưa ghi lý do.
    assert.ok(warningMetrics.costPerCrab > 0)
    assert.ok(warningMetrics.targetCapital > 0)
    assert.ok(warningMetrics.minViableCapital > 0)
    assert.deepEqual(metricsOf({ ...warning, utilitiesBasis: 'Chi phí máy làm lạnh' }).errors, [])
    for (const utilitiesAmount of [224_000, 537_000]) {
      assert.deepEqual(metricsOf({ ...draft, utilitiesAmount }).errors, [])
    }
    const lowUtil = metricsOf({ ...draft, utilitiesAmount: 200_000 })
    assert.deepEqual(lowUtil.errors, [])
    assert.equal(lowUtil.utilities.requiresBasis, false)
    assert.ok(lowUtil.utilities.note?.includes('Thấp hơn mức tham chiếu'))
    const highUtil = metricsOf({ ...draft, utilitiesAmount: 540_000 })
    assert.equal(highUtil.errors.length, 1)
    assert.equal(highUtil.utilities.requiresBasis, true)
    assert.equal(metricsOf(empty).utilities.reference, 448_000)
  })

  it('uses only the weight tolerance typed by the farmer', () => {
    // 50 con cỡ 200 – 250g: ước tính 11,25 kg, người nuôi khai ±8%.
    const of = (seedTolerancePct: number | null) =>
      metricsOf({ ...draft, seedBracketId: '200-250' as const, seedPricePerKg: 200_000, seedTolerancePct }, 50, 25)
    const typed = of(8)
    assert.equal(typed.totalSeedKg, 11.25)
    assert.deepEqual(typed.seedRange, { tolerancePct: 8, minKg: 10.35, maxKg: 12.15, minAmount: 2_070_000, maxAmount: 2_430_000 })
    assert.equal(typed.feed.tolerancePct, 20)
    // Chưa nhập thì máy không tự điền, chỉ báo thiếu; vốn gọi vẫn tính được vì không phụ thuộc sai số.
    const blank = of(null)
    assert.equal(blank.seedRange, null)
    assert.deepEqual(blank.errors, ['Nhập sai số khối lượng cua.'])
    assert.equal(blank.targetCapital, typed.targetCapital)
    for (const bad of [0, -5, 50.1, 7.25]) {
      assert.deepEqual([of(bad).seedRange, of(bad).seedToleranceError], [null, 'Nhập từ 0,1% đến 50%, tối đa một chữ số lẻ.'])
    }
    assert.equal(of(50).seedToleranceError, undefined)
    assert.equal(of(8.3).seedToleranceError, undefined)
    assert.equal(restoreCostDraft({ seedTolerancePct: 8 }).seedTolerancePct, 8)
    assert.equal(restoreCostDraft({}).seedTolerancePct, null)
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

  it('hard-blocks output size brackets whose exclusive upper bound is at or below input minG', () => {
    const sizeM = { sizeCode: 'M', weightFromG: 250, weightToG: 300, weightBoundary: 'LowerInclusive' }
    const sizeL = { sizeCode: 'L', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' }
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('150-200')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('200-250')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('250-300')).status, 'plausible')
    assert.equal(assessOutputSizeForInput(sizeM, inputWeightBracketById('300-350')).status, 'blocked_smaller')
    assert.equal(assessOutputSizeForInput(sizeL, inputWeightBracketById('300-350')).status, 'plausible')
  })

  it('validates funding deadline within 7 to 14 days from today', () => {
    const today = '2026-12-21'
    assert.equal(validateFundingDeadlineDate('', today), 'Chọn hạn góp vốn cho lô.')
    assert.equal(validateFundingDeadlineDate('31/02/2026', today), 'Ngày hạn góp vốn không hợp lệ.')
    assert.ok(validateFundingDeadlineDate(today, today)?.includes('Hạn góp vốn phải từ 7 ngày tới trở đi.'))
    assert.equal(validateFundingDeadlineDate(addDaysIso(today, 7), today), undefined)
    assert.equal(validateFundingDeadlineDate(addDaysIso(today, 14), today), undefined)
    assert.ok(validateFundingDeadlineDate(addDaysIso(today, 15), today)?.includes('14 ngày tới'))
  })
})
