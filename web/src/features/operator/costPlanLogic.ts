import type { CostPlanRequest } from '../../shared/api/api.gen'
import {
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
  /** Giá dự kiến của 1 kg thức ăn tươi. Số kg và tiền do máy tính. */
  feedPricePerKg: number | null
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


  // Lô cũ chỉ lưu tổng tiền thức ăn thì không suy ra được giá 1 kg: để trống cho người nuôi nhập.
  const feed = saved.find((i) => i.category === 'Feed' && i.unit.trim().toLowerCase() === 'kg')
  const utilities = saved.filter((i) => i.category === 'Utilities')
  const sum = (rows: typeof saved) => rows.reduce((n, i) => n + roundAmount(i.quantity, i.unitPrice), 0) || null
  const basis = (rows: typeof saved) =>
    rows.find((i) => i.basis?.trim() && !/^(Tự tính |Định mức )/.test(i.basis))?.basis?.trim() ?? ''

  return {
    seedBracketId,
    seedPricePerKg,
    feedPricePerKg: feed && feed.unitPrice > 0 ? Math.round(feed.unitPrice) : null,
    utilitiesAmount: sum(utilities),
    utilitiesBasis: basis(utilities),
  }
}

export function restoreCostDraft(
  saved: Partial<RasCostPlanDraft> & {
    feedManual?: boolean
    feedUnitPrice?: number | null
    utilitiesManual?: boolean
  },
  crabType?: string | null,
): RasCostPlanDraft {
  return {
    seedBracketId: inputWeightBracketById(saved.seedBracketId, crabType).id,
    seedPricePerKg: saved.seedPricePerKg ?? null,
    feedPricePerKg: saved.feedPricePerKg ?? (saved.feedManual ? saved.feedUnitPrice ?? null : null),
    utilitiesAmount: saved.utilitiesManual === false ? null : saved.utilitiesAmount ?? null,
    utilitiesBasis: saved.utilitiesBasis ?? '',
  }
}

const fmt = (amount: number) => amount.toLocaleString('vi-VN')

/** Giá tối đa lấy từ cấu hình của Quản trị, không ghi cứng ở đây. */
function feedPriceError(price: number | null, amount: number, norms: CostNormConfig | null): string | undefined {
  if (!norms) return 'Chưa tải được mức giá thức ăn cho phép. Tải lại trang rồi thử lại.'
  if (!price) return 'Nhập giá một kg thức ăn.'
  if (price > norms.feedUnitPriceHardMaxVnd) {
    return `Giá ${fmt(price)} đ/kg cao hơn mức tối đa ${fmt(norms.feedUnitPriceHardMaxVnd)} đ/kg. Kiểm tra xem có gõ dư số 0 không.`
  }
  if (amount > 0 && amount < MIN_EXPENSE_AMOUNT) {
    return `Giá ${fmt(price)} đ/kg quá thấp. Kiểm tra xem có gõ thiếu số 0 không.`
  }
  return undefined
}

// CostNormEvaluator so sánh tổng tiền theo vụ, làm tròn % lệch tới 1 chữ số (ToEven).
function assess(amount: number, reference: number, cap: number, basis: string, norms: CostNormConfig | null) {
  const error = amount <= 0 ? `Nhập số tiền từ ${fmt(MIN_EXPENSE_AMOUNT)} đ trở lên.`
    : amount < MIN_EXPENSE_AMOUNT ? `Nhập tối thiểu ${fmt(MIN_EXPENSE_AMOUNT)} đ.`
    : cap > 0 && amount > cap ? `Tối đa ${fmt(cap)} đ cho cả vụ.` : undefined
  if (error || !reference || !norms) return { error, note: undefined, basisError: undefined }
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
  norms: CostNormConfig | null,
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

  // Vốn góp trả thức ăn và điện nước cho số ngày nuôi cộng các ngày bán đầu (khớp CostNormEvaluator.FundedDays).
  const investorSaleDays = norms?.investorSaleDays ?? 0
  const fundedDays = norms && holdingDays ? holdingDays + investorSaleDays : 0
  const boxDays = qty * fundedDays
  const gramDays = boxDays * bracket.midpointG
  const feedPct = norms?.feedPctDefaultPerDay ?? 0
  const feedPrice = draft.feedPricePerKg ?? 0
  const feedKg = gramDays ? Math.max(1, Math.round(gramDays * feedPct / 10000) / 10) : 0
  const feedAmount = roundAmount(feedKg, feedPrice)
  const feed = {
    kg: feedKg,
    pctPerDay: feedPct,
    days: fundedDays,
    amount: feedAmount,
    perCrabPerDay: boxDays ? Math.round(feedAmount / boxDays) : 0,
    error: feedPriceError(draft.feedPricePerKg, feedAmount, norms),
  }
  const utilitiesAmount = draft.utilitiesAmount ?? 0
  const utilities = assess(utilitiesAmount, boxDays * (norms?.utilitiesRateDefaultVnd ?? 0),
    boxDays * (norms?.utilitiesRateHardMaxVnd ?? 0), draft.utilitiesBasis, norms)
  const errors = [seedError, feed.error, utilities.error, utilities.basisError].filter(Boolean)
  // Vẫn hiển thị vốn tối thiểu/tối đa ngay cả khi có cảnh báo lệch định mức điện nước chưa ghi lý do.
  const amountErrors = [seedError, feed.error, utilities.error].filter(Boolean)
  // Từ sau các ngày bán đầu tới hết hạn bán, người nuôi tự trả. Tính theo cả đàn vì chưa biết bán được bao nhiêu.
  const dailyRunning = fundedDays && !feed.error && !utilities.error ? (feedAmount + utilitiesAmount) / fundedDays : 0
  const ownDays = norms ? Math.max(0, norms.saleDays - investorSaleDays) : 0
  const operatorOwnCost = dailyRunning && ownDays ? {
    fromDay: investorSaleDays + 1,
    days: ownDays,
    feed: toThousand(feedAmount / fundedDays * ownDays),
    utilities: toThousand(utilitiesAmount / fundedDays * ownDays),
    total: toThousand(dailyRunning * ownDays),
    withDiscountRound: toThousand(dailyRunning * (ownDays + DISCOUNT_ROUND_DAYS)),
  } : null
  const rawTotal = seedAmount + feedAmount + utilitiesAmount
  const costPerCrab = qty > 0 && !amountErrors.length ? Math.ceil(rawTotal / qty) : 0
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
    operatorOwnCost,
    rawTotal,
    costPerCrab,
    targetCapital,
    minViableCrabs,
    minViableCapital,
    errors,
  }
}

/** Số ngày của đợt giảm giá sau hạn bán, do nhà đầu tư biểu quyết. */
export const DISCOUNT_ROUND_DAYS = 7
const toThousand = (amount: number) => Math.round(amount / 1000) * 1000

export type CostPlanMetrics = ReturnType<typeof computeCostPlanMetrics>

/** Máy chủ tự tính lại số kg thức ăn; gửi kèm để số liệu hai bên khớp nhau. */
export function costPlanDraftToRequest(draft: RasCostPlanDraft, plannedQuantity: number, feedKg: number): CostPlanRequest {
  const bracket = inputWeightBracketById(draft.seedBracketId)
  return {
    items: [
      {
        category: 'Seed', description: 'Cua đầu vào', quantity: plannedQuantity * bracket.midpointG / 1000,
        unit: 'kg', unitPrice: draft.seedPricePerKg ?? 0, costBearer: 'Batch',
        basis: `Khoảng ${bracket.label}/con (~${bracket.midpointG}g) × ${plannedQuantity} con`,
      },
      {
        category: 'Feed', description: 'Thức ăn cả vụ', quantity: feedKg, unit: 'kg',
        unitPrice: draft.feedPricePerKg ?? 0, basis: null, costBearer: 'Batch',
      },
      {
        category: 'Utilities', description: 'Chi phí vận hành RAS (điện, nước)', quantity: 1, unit: 'vụ',
        unitPrice: draft.utilitiesAmount ?? 0, basis: draft.utilitiesBasis.trim() || null, costBearer: 'Batch',
      },
    ],
    milestones: null,
  }
}
