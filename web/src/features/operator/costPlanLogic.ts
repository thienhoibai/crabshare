import type { CostPlanRequest } from '../../shared/api/api.gen'
import {
  DEFAULT_COST_NORM_CONFIG,
  defaultInputWeightBracketId,
  inputWeightBracketById,
  minViableCrabsFor,
  nearestInputWeightBracket,
  type CostNormConfig,
  type InputWeightBracketId,
} from './rasBatchModel.ts'

export interface RasCostPlanDraft {
  seedBracketId: InputWeightBracketId
  seedPricePerKg: number | null
  feedAmount: number | null
  feedBasis: string
  utilitiesAmount: number | null
  utilitiesBasis: string
}

export interface SavedBatchCostSnapshot {
  plannedQuantity: number
  holdingDays: number | null
  crabType: string
  costPlan: {
    items: readonly {
      category: string
      unit: string
      quantity: number
      unitPrice: number
      basis: string | null
    }[]
  } | null
}

export const MIN_SEED_PER_CRAB = 10_000
export const MAX_SEED_PER_CRAB = 1_000_000
export const MIN_EXPENSE_AMOUNT = 1_000
export const MIN_COST_BASIS_LENGTH = 8

/** Nhân số lượng (tối đa 3 chữ số thập phân) × đơn giá nguyên đồng, làm tròn AwayFromZero khớp C# BatchService.Amount. */
const roundAmount = (quantity: number, unitPrice: number): number => {
  if (quantity <= 0 || unitPrice <= 0) return 0
  const milliQty = BigInt(Math.round(quantity * 1000))
  const price = BigInt(Math.round(unitPrice))
  return Number((milliQty * price + 500n) / 1000n)
}

export function initialCostPlanDraft(batch: SavedBatchCostSnapshot | null): RasCostPlanDraft {
  const saved = batch?.costPlan?.items ?? []
  const planned = batch?.plannedQuantity ?? 0
  const crabType = batch?.crabType ?? null
  const seed = saved.find((i) => i.category === 'Seed')
  let seedBracketId: InputWeightBracketId = defaultInputWeightBracketId(crabType)
  let seedPricePerKg: number | null = null

  if (seed) {
    const unit = seed.unit.trim().toLowerCase()
    const parsedMidpoint = seed.basis ? /~(\d+)\s*g/i.exec(seed.basis) : null
    const parsedLegacyWeight = seed.basis ? /(\d+)\s*g\/con/i.exec(seed.basis) : null
    const parsedG = parsedMidpoint
      ? Number(parsedMidpoint[1])
      : parsedLegacyWeight
        ? Number(parsedLegacyWeight[1])
        : null

    if (unit === 'kg') {
      const avgWeightG =
        parsedG ?? (planned > 0 && seed.quantity > 0 ? Math.round((seed.quantity * 1000) / planned) : null)
      seedBracketId = nearestInputWeightBracket(avgWeightG, crabType).id
      seedPricePerKg = seed.unitPrice > 0 ? Math.round(seed.unitPrice) : null
    } else {
      const fallbackG = crabType === 'YoungFemaleCrab' ? 138 : 225
      const bracket = nearestInputWeightBracket(parsedG ?? fallbackG, crabType)
      seedBracketId = bracket.id
      seedPricePerKg =
        seed.unitPrice > 0 ? Math.round((seed.unitPrice * 1000) / bracket.midpointG) : null
    }
  }


  const feed = saved.filter((i) => i.category === 'Feed')
  const utilities = saved.filter((i) => i.category === 'Utilities')
  const sum = (rows: typeof saved) => rows.reduce((n, i) => n + roundAmount(i.quantity, i.unitPrice), 0) || null
  const basis = (rows: typeof saved) =>
    rows.find((i) => i.basis?.trim() && !/^(Tự tính |Định mức )/.test(i.basis))?.basis?.trim() ?? ''

  return {
    seedBracketId,
    seedPricePerKg,
    feedAmount: sum(feed),
    feedBasis: basis(feed),
    utilitiesAmount: sum(utilities),
    utilitiesBasis: basis(utilities),
  }
}

export function restoreCostDraft(
  saved: Partial<RasCostPlanDraft> & {
    feedManual?: boolean
    feedQuantityKg?: number | null
    feedUnitPrice?: number | null
    utilitiesManual?: boolean
  },
  crabType?: string | null,
): RasCostPlanDraft {
  return {
    seedBracketId: inputWeightBracketById(saved.seedBracketId, crabType).id,
    seedPricePerKg: saved.seedPricePerKg ?? null,
    feedAmount: saved.feedAmount ?? (saved.feedManual && saved.feedQuantityKg && saved.feedUnitPrice
      ? roundAmount(saved.feedQuantityKg, saved.feedUnitPrice) : null),
    feedBasis: saved.feedBasis ?? '',
    utilitiesAmount: saved.utilitiesManual === false ? null : saved.utilitiesAmount ?? null,
    utilitiesBasis: saved.utilitiesBasis ?? '',
  }
}

const fmt = (amount: number) => amount.toLocaleString('vi-VN')

// CostNormEvaluator so sánh tổng tiền theo vụ, làm tròn % lệch tới 1 chữ số (ToEven).
function assess(amount: number, reference: number, cap: number, basis: string, norms: CostNormConfig) {
  const error = amount <= 0 ? `Nhập số tiền từ ${fmt(MIN_EXPENSE_AMOUNT)} đ trở lên.`
    : amount < MIN_EXPENSE_AMOUNT ? `Nhập tối thiểu ${fmt(MIN_EXPENSE_AMOUNT)} đ.`
    : cap > 0 && amount > cap ? `Tối đa ${fmt(cap)} đ cho cả vụ.` : undefined
  if (error || !reference) return { error, note: undefined, basisError: undefined }
  const delta = Math.abs(amount - reference) * 1000
  const whole = Math.floor(delta / reference)
  const remainder = (delta % reference) * 2
  const rounded = whole + Number(remainder > reference || (remainder === reference && whole % 2 === 1))
  const pct = Math.sign(amount - reference) * rounded / 10
  const flagged = pct > norms.deviationYellowPct || pct > norms.deviationRedPct || pct < -50
  const note = flagged ? `Mức này ${pct > 0 ? 'cao' : 'thấp'} hơn mức tham chiếu ${fmt(reference)} đ.` : undefined
  const basisError = flagged && basis.trim().length < MIN_COST_BASIS_LENGTH
    ? `Ghi lý do với ít nhất ${MIN_COST_BASIS_LENGTH} ký tự.` : undefined
  return { error, note, basisError }
}

export function computeCostPlanMetrics(
  draft: RasCostPlanDraft,
  plannedQuantity: number | null,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
) {
  const qty = plannedQuantity ?? 0
  const bracket = inputWeightBracketById(draft.seedBracketId)
  const price = draft.seedPricePerKg ?? 0
  const grams = qty * bracket.midpointG
  const totalSeedKg = grams / 1000
  const seedAmount = roundAmount(totalSeedKg, price)
  const perCrab = qty ? Math.floor(seedAmount / qty) : roundAmount(bracket.midpointG / 1000, price)
  const seedError = !price ? 'Nhập giá mua cua đầu vào.'
    : perCrab < MIN_SEED_PER_CRAB ? `Nhập từ ${fmt(Math.ceil(MIN_SEED_PER_CRAB * 1000 / bracket.midpointG))} đ/kg cho cỡ này.`
    : perCrab > MAX_SEED_PER_CRAB ? `Nhập tối đa ${fmt(Math.floor(MAX_SEED_PER_CRAB * 1000 / bracket.midpointG))} đ/kg cho cỡ này.`
    : undefined

  const boxDays = qty * (holdingDays ?? 0)
  const gramDays = boxDays * bracket.midpointG
  const refKg = gramDays ? Math.max(1, Math.round(gramDays * norms.feedPctDefaultPerDay / 10000) / 10) : 0
  const maxKg = gramDays ? Math.max(1, gramDays * norms.feedPctHardCapPerDay / 100000) : 0
  const feedAmount = draft.feedAmount ?? 0
  const utilitiesAmount = draft.utilitiesAmount ?? 0
  const feed = assess(feedAmount, roundAmount(refKg, norms.feedUnitPriceRefVnd),
    Math.round(maxKg * norms.feedUnitPriceHardMaxVnd), draft.feedBasis, norms)
  const utilities = assess(utilitiesAmount, boxDays * norms.utilitiesRateDefaultVnd,
    boxDays * norms.utilitiesRateHardMaxVnd, draft.utilitiesBasis, norms)
  const errors = [seedError, feed.error, feed.basisError, utilities.error, utilities.basisError].filter(Boolean)
  const rawTotal = seedAmount + feedAmount + utilitiesAmount
  const costPerCrab = qty > 0 && !errors.length ? Math.ceil(rawTotal / qty) : 0
  const targetCapital = costPerCrab > 0 ? costPerCrab * qty : 0
  const minViableCrabs = qty > 0 ? minViableCrabsFor(qty) : 0
  const minViableCapital = costPerCrab > 0 ? minViableCrabs * costPerCrab : 0
  return {
    inputBracket: bracket,
    totalSeedKg,
    seedAmount,
    seedError,
    feed,
    utilities,
    rawTotal,
    costPerCrab,
    targetCapital,
    minViableCrabs,
    minViableCapital,
    errors,
  }
}

export type CostPlanMetrics = ReturnType<typeof computeCostPlanMetrics>

export function costPlanDraftToRequest(draft: RasCostPlanDraft, plannedQuantity: number): CostPlanRequest {
  const bracket = inputWeightBracketById(draft.seedBracketId)
  return {
    items: [
      {
        category: 'Seed', description: 'Cua đầu vào', quantity: plannedQuantity * bracket.midpointG / 1000,
        unit: 'kg', unitPrice: draft.seedPricePerKg ?? 0, costBearer: 'Batch',
        basis: `Khoảng ${bracket.label}/con (~${bracket.midpointG}g) × ${plannedQuantity} con`,
      },
      {
        category: 'Feed', description: 'Thức ăn cả vụ', quantity: 1, unit: 'vụ',
        unitPrice: draft.feedAmount ?? 0, basis: draft.feedBasis.trim() || null, costBearer: 'Batch',
      },
      {
        category: 'Utilities', description: 'Chi phí vận hành RAS (điện, nước)', quantity: 1, unit: 'vụ',
        unitPrice: draft.utilitiesAmount ?? 0, basis: draft.utilitiesBasis.trim() || null, costBearer: 'Batch',
      },
    ],
    milestones: null,
  }
}
