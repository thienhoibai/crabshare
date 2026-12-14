/* Logic thuần cho kế hoạch chi phí Lô P RAS:
   - Cua đầu vào: chọn 1 trong 4 khoảng cân (lấy mức giữa) × giá mua đ/kg.
   - Thức ăn cả vụ: tự tính theo định mức từ DB (mặc định 5% khối lượng đàn/ngày × 35.000 đ/kg), có thể bấm Sửa ghi đè.
   - Điện, nước RAS: tự tính theo định mức từ DB (mặc định 1.000 đ/hộp/ngày), có thể bấm Sửa ghi đè.
   - Khi Sửa lệch định mức chuẩn (Vàng/Đỏ), bắt buộc nhập căn cứ giải trình (Basis); vượt trần sinh học/vật lý bị chặn cứng. */
import type { CostItemRequest, CostPlanRequest } from '../../shared/api/api.gen'
import {
  DEFAULT_COST_NORM_CONFIG,
  DEFAULT_INPUT_WEIGHT_BRACKET_ID,
  computeAutoFeed,
  computeAutoUtilities,
  computeDefaultMilestones,
  inputWeightBracketById,
  nearestInputWeightBracket,
  type CostNormConfig,
  type InputWeightBracketId,
  type RasCostItem,
  type RasMilestonePreview,
} from './rasBatchModel.ts'

export type CostDraftLevel = 'ok' | 'warning' | 'highRisk' | 'blocked'

export interface CostDraftEvaluation {
  level: CostDraftLevel
  deviationPct: number | null
  referenceLabel: string
  message: string
  requiresBasis: boolean
}

export interface RasCostPlanDraft {
  seedBracketId: InputWeightBracketId
  seedPricePerKg: number | null
  feedManual: boolean
  feedQuantityKg: number | null
  feedUnitPrice: number | null
  feedBasis: string
  utilitiesManual: boolean
  utilitiesAmount: number | null
  utilitiesBasis: string
}

export interface CostPlanMetrics {
  seedBracketLabel: string
  seedMidpointG: number
  totalSeedKg: number
  perCrabSeed: number
  seedAmount: number
  feedQuantityKg: number
  feedUnitPrice: number
  feedAmount: number
  feedAssessment: CostDraftEvaluation
  utilitiesAmount: number
  utilitiesAssessment: CostDraftEvaluation
  batchTotal: number
  costPerCrab: number
  targetCapital: number
  milestones: RasMilestonePreview[]
  missing: string[]
  errors: string[]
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
export const MIN_COST_BASIS_LENGTH = 8

const round3 = (n: number) => Math.round(n * 1000) / 1000
const round1 = (n: number) => Math.round(n * 10) / 10
const fmtInt = (n: number) => new Intl.NumberFormat('vi-VN').format(Math.round(n))

function worstDraftLevel(a: CostDraftLevel, b: CostDraftLevel): CostDraftLevel {
  const rank: Record<CostDraftLevel, number> = { ok: 0, warning: 1, highRisk: 2, blocked: 3 }
  return rank[a] >= rank[b] ? a : b
}

export function evaluateFeedDraft(
  quantityKg: number,
  unitPrice: number,
  totalSeedKg: number,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): CostDraftEvaluation {
  const days = holdingDays && holdingDays > 0 ? holdingDays : 0
  const autoKg =
    totalSeedKg > 0 && days > 0
      ? Math.max(1, round1(totalSeedKg * (norms.feedPctDefaultPerDay / 100) * days))
      : 0
  const refLabel =
    autoKg > 0
      ? `Chuẩn ${norms.feedPctMinPerDay}–${norms.feedPctMaxPerDay}%/ngày (~${autoKg} kg) · ${fmtInt(norms.feedUnitPriceRefVnd)} đ/kg`
      : `Chuẩn ${norms.feedPctMinPerDay}–${norms.feedPctMaxPerDay}%/ngày · ${fmtInt(norms.feedUnitPriceRefVnd)} đ/kg`

  if (quantityKg <= 0 || unitPrice <= 0 || totalSeedKg <= 0 || days <= 0) {
    return {
      level: 'ok',
      deviationPct: null,
      referenceLabel: refLabel,
      message: 'Đang chờ số lượng và ngày nuôi hợp lệ.',
      requiresBasis: false,
    }
  }

  const amount = roundAmount(quantityKg, unitPrice)
  const autoAmount = roundAmount(autoKg, Math.round(norms.feedUnitPriceRefVnd))
  const devAmountPct = autoAmount > 0 ? round1(((amount - autoAmount) * 100) / autoAmount) : 0
  const dailyPct = (quantityKg / (totalSeedKg * days)) * 100
  const minKg = totalSeedKg * (norms.feedPctMinPerDay / 100) * days
  const maxKg = totalSeedKg * (norms.feedPctMaxPerDay / 100) * days
  const hardCapKg = Math.max(1, totalSeedKg * (norms.feedPctHardCapPerDay / 100) * days)

  if (quantityKg > hardCapKg + 0.05) {
    return {
      level: 'blocked',
      deviationPct: devAmountPct,
      referenceLabel: refLabel,
      message: `Lượng thức ăn ${round1(quantityKg)} kg (${round1(dailyPct)}%/ngày) là quá nhiều cho đàn cua — tối đa chỉ cho phép ${round1(hardCapKg)} kg cả vụ (${norms.feedPctHardCapPerDay}% khối lượng đàn/ngày) để tránh dư thừa làm ô nhiễm nước RAS.`,
      requiresBasis: false,
    }
  }
  if (unitPrice > norms.feedUnitPriceHardMaxVnd) {
    return {
      level: 'blocked',
      deviationPct: devAmountPct,
      referenceLabel: refLabel,
      message: `Đơn giá thức ăn (${fmtInt(unitPrice)} đ/kg) vượt trần tối đa ${fmtInt(norms.feedUnitPriceHardMaxVnd)} đ/kg.`,
      requiresBasis: false,
    }
  }

  let qtyLevel: CostDraftLevel = 'ok'
  let qtyMsg: string | null = null
  if (Math.abs(quantityKg - autoKg) > 0.1) {
    if (quantityKg > maxKg + 0.05) {
      const midHigh = norms.feedPctMaxPerDay + (norms.feedPctHardCapPerDay - norms.feedPctMaxPerDay) * 0.5
      qtyLevel = dailyPct >= midHigh ? 'highRisk' : 'warning'
      qtyMsg = `khẩu phần ${round1(dailyPct)}%/ngày vượt chuẩn tối đa ${norms.feedPctMaxPerDay}%/ngày`
    } else if (quantityKg < minKg - 0.05 && minKg >= 1) {
      qtyLevel = dailyPct < norms.feedPctMinPerDay * 0.5 ? 'highRisk' : 'warning'
      qtyMsg = `khẩu phần ${round1(dailyPct)}%/ngày thấp hơn tối thiểu ${norms.feedPctMinPerDay}%/ngày`
    }
  }

  const priceDevPct =
    norms.feedUnitPriceRefVnd > 0
      ? ((unitPrice - norms.feedUnitPriceRefVnd) * 100) / norms.feedUnitPriceRefVnd
      : 0
  let priceLevel: CostDraftLevel = 'ok'
  let priceMsg: string | null = null
  if (priceDevPct > norms.deviationRedPct) {
    priceLevel = 'highRisk'
    priceMsg = `đơn giá ${fmtInt(unitPrice)} đ/kg cao hơn tham chiếu +${round1(priceDevPct)}%`
  } else if (priceDevPct > norms.deviationYellowPct) {
    priceLevel = 'warning'
    priceMsg = `đơn giá ${fmtInt(unitPrice)} đ/kg cao hơn tham chiếu +${round1(priceDevPct)}%`
  } else if (priceDevPct < -50) {
    priceLevel = 'warning'
    priceMsg = `đơn giá ${fmtInt(unitPrice)} đ/kg thấp bất thường (${round1(priceDevPct)}%)`
  }

  const level = worstDraftLevel(qtyLevel, priceLevel)
  const reasons = [qtyMsg, priceMsg].filter((s): s is string => Boolean(s))
  return {
    level,
    deviationPct: devAmountPct,
    referenceLabel: refLabel,
    message:
      reasons.length > 0
        ? reasons.join('; ')
        : `Khẩu phần ${round1(dailyPct)}%/ngày · nằm trong định mức chuẩn`,
    requiresBasis: level === 'warning' || level === 'highRisk',
  }
}

export function evaluateUtilitiesDraft(
  amount: number,
  plannedQuantity: number | null,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): CostDraftEvaluation {
  const qty = plannedQuantity && plannedQuantity > 0 ? plannedQuantity : 0
  const days = holdingDays && holdingDays > 0 ? holdingDays : 0
  const boxDays = qty * days
  const refLabel =
    boxDays > 0
      ? `Chuẩn ${fmtInt(norms.utilitiesRateDefaultVnd)} đ/hộp/ngày (~${fmtInt(norms.utilitiesRateDefaultVnd * boxDays)} đ)`
      : `Chuẩn ${fmtInt(norms.utilitiesRateDefaultVnd)} đ/hộp/ngày`

  if (amount <= 0 || boxDays <= 0) {
    return {
      level: 'ok',
      deviationPct: null,
      referenceLabel: refLabel,
      message: 'Đang chờ số con và ngày nuôi hợp lệ.',
      requiresBasis: false,
    }
  }

  const rate = amount / boxDays
  const devPct =
    norms.utilitiesRateDefaultVnd > 0
      ? round1(((rate - norms.utilitiesRateDefaultVnd) * 100) / norms.utilitiesRateDefaultVnd)
      : 0

  if (rate > norms.utilitiesRateHardMaxVnd) {
    return {
      level: 'blocked',
      deviationPct: devPct,
      referenceLabel: refLabel,
      message: `Chi phí điện, nước quy đổi (${fmtInt(rate)} đ/hộp/ngày) vượt trần cho phép ${fmtInt(norms.utilitiesRateHardMaxVnd)} đ/hộp/ngày.`,
      requiresBasis: false,
    }
  }

  let level: CostDraftLevel = 'ok'
  let message = `Quy đổi ${fmtInt(rate)} đ/hộp/ngày · nằm trong định mức chuẩn`
  if (devPct > norms.deviationRedPct) {
    level = 'highRisk'
    message = `Quy đổi ${fmtInt(rate)} đ/hộp/ngày, cao hơn định mức +${devPct}%`
  } else if (devPct > norms.deviationYellowPct) {
    level = 'warning'
    message = `Quy đổi ${fmtInt(rate)} đ/hộp/ngày, cao hơn định mức +${devPct}%`
  } else if (devPct < -50) {
    level = 'warning'
    message = `Quy đổi ${fmtInt(rate)} đ/hộp/ngày, thấp bất thường (${devPct}%)`
  }

  return {
    level,
    deviationPct: devPct,
    referenceLabel: refLabel,
    message,
    requiresBasis: level === 'warning' || level === 'highRisk',
  }
}

/** Nhân số lượng (tối đa 3 chữ số thập phân) × đơn giá nguyên đồng, làm tròn AwayFromZero khớp C# BatchService.Amount. */
const roundAmount = (quantity: number, unitPrice: number): number => {
  if (quantity <= 0 || unitPrice <= 0) return 0
  const milliQty = BigInt(Math.round(quantity * 1000))
  const price = BigInt(Math.round(unitPrice))
  return Number((milliQty * price + 500n) / 1000n)
}

export function initialCostPlanDraft(
  batch: SavedBatchCostSnapshot | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): RasCostPlanDraft {
  const saved = batch?.costPlan?.items ?? []

  if (saved.length === 0) {
    return {
      seedBracketId: DEFAULT_INPUT_WEIGHT_BRACKET_ID,
      seedPricePerKg: null,
      feedManual: false,
      feedQuantityKg: null,
      feedUnitPrice: null,
      feedBasis: '',
      utilitiesManual: false,
      utilitiesAmount: null,
      utilitiesBasis: '',
    }
  }

  const planned = batch?.plannedQuantity ?? 0
  const holdingDays = batch?.holdingDays ?? null
  const seed = saved.find((i) => i.category === 'Seed')
  let seedBracketId: InputWeightBracketId = DEFAULT_INPUT_WEIGHT_BRACKET_ID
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
      seedBracketId = nearestInputWeightBracket(avgWeightG).id
      seedPricePerKg = seed.unitPrice > 0 ? Math.round(seed.unitPrice) : null
    } else {
      const fallbackG = batch?.crabType === 'YoungFemaleCrab' ? 175 : 225
      const bracket = nearestInputWeightBracket(parsedG ?? fallbackG)
      seedBracketId = bracket.id
      seedPricePerKg =
        seed.unitPrice > 0 ? Math.round((seed.unitPrice * 1000) / bracket.midpointG) : null
    }
  }

  const bracket = inputWeightBracketById(seedBracketId)
  const autoFeed = computeAutoFeed(planned, bracket.midpointG, holdingDays, norms)
  const feed = saved.find((i) => i.category === 'Feed')
  const feedMatchesAuto =
    feed !== undefined &&
    autoFeed.quantityKg > 0 &&
    Math.abs(feed.quantity - autoFeed.quantityKg) < 0.05 &&
    Math.round(feed.unitPrice) === autoFeed.unitPrice

  const autoUtil = computeAutoUtilities(planned, holdingDays, norms)
  const utilItems = saved.filter((i) => i.category === 'Utilities')
  const legacyOpsItems =
    utilItems.length > 0
      ? utilItems
      : saved.filter((i) => i.category === 'Labour' || i.category === 'Other')
  const utilitiesSum = legacyOpsItems.reduce((sum, i) => sum + Math.round(i.quantity * i.unitPrice), 0)
  const utilitiesMatchesAuto = autoUtil.amount > 0 && utilitiesSum === autoUtil.amount
  const utilBasis = utilItems.find((i) => i.basis && i.basis.trim().length > 0)?.basis?.trim() ?? ''
  const isDefaultUtilBasis = utilBasis.startsWith('Định mức ')

  return {
    seedBracketId,
    seedPricePerKg,
    feedManual: Boolean(feed) && !feedMatchesAuto,
    feedQuantityKg: feed?.quantity ?? null,
    feedUnitPrice: feed ? Math.round(feed.unitPrice) : null,
    feedBasis: feed?.basis?.trim() ?? '',
    utilitiesManual: utilitiesSum > 0 && !utilitiesMatchesAuto,
    utilitiesAmount: utilitiesSum > 0 ? utilitiesSum : null,
    utilitiesBasis: isDefaultUtilBasis ? '' : utilBasis,
  }
}

export function computeCostPlanMetrics(
  draft: RasCostPlanDraft,
  plannedQuantity: number | null,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): CostPlanMetrics {
  const qty = plannedQuantity && plannedQuantity > 0 ? plannedQuantity : 0
  const bracket = inputWeightBracketById(draft.seedBracketId)
  const seedPricePerKg = draft.seedPricePerKg && draft.seedPricePerKg > 0 ? Math.round(draft.seedPricePerKg) : 0

  const totalSeedKg = qty > 0 ? round3((qty * bracket.midpointG) / 1000) : 0
  const seedAmount = roundAmount(totalSeedKg, seedPricePerKg)
  const perCrabSeed =
    qty > 0 && seedAmount > 0
      ? Math.floor(seedAmount / qty)
      : seedPricePerKg > 0
        ? Math.round((bracket.midpointG * seedPricePerKg) / 1000)
        : 0

  const autoFeed = computeAutoFeed(plannedQuantity, bracket.midpointG, holdingDays, norms)
  const feedQuantityKg = draft.feedManual
    ? draft.feedQuantityKg && draft.feedQuantityKg > 0
      ? round3(draft.feedQuantityKg)
      : 0
    : autoFeed.quantityKg
  const feedUnitPrice = draft.feedManual
    ? draft.feedUnitPrice && draft.feedUnitPrice > 0
      ? Math.round(draft.feedUnitPrice)
      : 0
    : autoFeed.unitPrice
  const feedAmount = roundAmount(feedQuantityKg, feedUnitPrice)
  const feedAssessment = evaluateFeedDraft(feedQuantityKg, feedUnitPrice, totalSeedKg, holdingDays, norms)

  const autoUtil = computeAutoUtilities(plannedQuantity, holdingDays, norms)
  const utilitiesAmount = draft.utilitiesManual
    ? draft.utilitiesAmount && draft.utilitiesAmount > 0
      ? Math.round(draft.utilitiesAmount)
      : 0
    : autoUtil.amount
  const utilitiesAssessment = evaluateUtilitiesDraft(utilitiesAmount, plannedQuantity, holdingDays, norms)

  const batchTotal = seedAmount + feedAmount + utilitiesAmount
  const costPerCrab = qty > 0 && batchTotal > 0 ? Math.ceil(batchTotal / qty) : 0
  const targetCapital = costPerCrab * qty

  const rasItems: RasCostItem[] = []
  if (seedAmount > 0) rasItems.push({ category: 'Seed', amount: seedAmount })
  if (feedAmount > 0) rasItems.push({ category: 'Feed', amount: feedAmount })
  if (utilitiesAmount > 0) rasItems.push({ category: 'Utilities', amount: utilitiesAmount })

  const milestones = computeDefaultMilestones(rasItems, batchTotal)

  const missing: string[] = []
  const errors: string[] = []

  if (!draft.seedPricePerKg || draft.seedPricePerKg <= 0) {
    missing.push('Giá mua cua đầu vào')
  } else if (perCrabSeed < MIN_SEED_PER_CRAB) {
    const minPricePerKg = Math.ceil((MIN_SEED_PER_CRAB * 1000) / bracket.midpointG)
    errors.push(
      `Giá ${fmtInt(seedPricePerKg)} đ/kg (tương đương ${fmtInt(perCrabSeed)} đ/con với cỡ ~${bracket.midpointG}g) thấp hơn mức tối thiểu 10.000 đ/con — cần nhập từ ${fmtInt(minPricePerKg)} đ/kg trở lên`,
    )
  } else if (perCrabSeed > MAX_SEED_PER_CRAB) {
    const maxPricePerKg = Math.floor((MAX_SEED_PER_CRAB * 1000) / bracket.midpointG)
    errors.push(
      `Giá ${fmtInt(seedPricePerKg)} đ/kg (tương đương ${fmtInt(perCrabSeed)} đ/con với cỡ ~${bracket.midpointG}g) vượt mức tối đa 1.000.000 đ/con — tối đa ${fmtInt(maxPricePerKg)} đ/kg`,
    )
  }

  if (draft.feedManual) {
    if (draft.feedQuantityKg === null || draft.feedQuantityKg <= 0) {
      missing.push('Số lượng thức ăn cả vụ')
    } else if (round3(draft.feedQuantityKg) < 0.001) {
      errors.push('Số lượng thức ăn phải tối thiểu 0,001 kg')
    }
    if (!draft.feedUnitPrice || draft.feedUnitPrice <= 0) {
      missing.push('Đơn giá thức ăn')
    }
    if (feedAssessment.level === 'blocked') {
      errors.push(feedAssessment.message)
    } else if (feedAssessment.requiresBasis) {
      const basisLen = draft.feedBasis.trim().length
      if (basisLen === 0) missing.push('Căn cứ giải trình thức ăn')
      else if (basisLen < MIN_COST_BASIS_LENGTH) {
        errors.push(`Căn cứ giải trình thức ăn phải tối thiểu ${MIN_COST_BASIS_LENGTH} ký tự`)
      }
    }
  }

  if (draft.utilitiesManual) {
    if (!draft.utilitiesAmount || draft.utilitiesAmount <= 0) {
      missing.push('Chi phí điện, nước cả vụ')
    } else if (utilitiesAssessment.level === 'blocked') {
      errors.push(utilitiesAssessment.message)
    } else if (utilitiesAssessment.requiresBasis) {
      const basisLen = draft.utilitiesBasis.trim().length
      if (basisLen === 0) missing.push('Căn cứ giải trình điện, nước')
      else if (basisLen < MIN_COST_BASIS_LENGTH) {
        errors.push(`Căn cứ giải trình điện, nước phải tối thiểu ${MIN_COST_BASIS_LENGTH} ký tự`)
      }
    }
  }

  return {
    seedBracketLabel: bracket.label,
    seedMidpointG: bracket.midpointG,
    totalSeedKg,
    perCrabSeed,
    seedAmount,
    feedQuantityKg,
    feedUnitPrice,
    feedAmount,
    feedAssessment,
    utilitiesAmount,
    utilitiesAssessment,
    batchTotal,
    costPerCrab,
    targetCapital,
    milestones,
    missing,
    errors,
  }
}

export function costPlanDraftToRequest(
  draft: RasCostPlanDraft,
  plannedQuantity: number,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): CostPlanRequest {
  const bracket = inputWeightBracketById(draft.seedBracketId)
  const metrics = computeCostPlanMetrics(draft, plannedQuantity, holdingDays, norms)
  const seedPricePerKg = Math.round(draft.seedPricePerKg ?? 0)
  const autoUtil = computeAutoUtilities(plannedQuantity, holdingDays, norms)
  const feedBasis = draft.feedManual
    ? draft.feedBasis.trim() || null
    : holdingDays && holdingDays > 0
      ? `Tự tính ${norms.feedPctDefaultPerDay}% khối lượng/ngày × ${holdingDays} ngày`
      : null
  const utilitiesBasis = draft.utilitiesManual
    ? draft.utilitiesBasis.trim() || `Vận hành tuần hoàn điện, nước RAS cho ${plannedQuantity} hộp`
    : holdingDays && holdingDays > 0
      ? `Định mức ${fmtInt(autoUtil.ratePerBoxDay)} đ/hộp/ngày × ${plannedQuantity} hộp × ${holdingDays} ngày`
      : `Vận hành tuần hoàn điện, nước RAS cho ${plannedQuantity} hộp`

  const items: CostItemRequest[] = [
    {
      category: 'Seed',
      description: 'Cua đầu vào',
      quantity: metrics.totalSeedKg,
      unit: 'kg',
      unitPrice: seedPricePerKg,
      basis: `Khoảng ${bracket.label}/con (~${bracket.midpointG}g) × ${plannedQuantity} con`,
      costBearer: 'Batch',
    },
    {
      category: 'Feed',
      description: 'Thức ăn cả vụ',
      quantity: metrics.feedQuantityKg,
      unit: 'kg',
      unitPrice: metrics.feedUnitPrice,
      basis: feedBasis,
      costBearer: 'Batch',
    },
    {
      category: 'Utilities',
      description: 'Chi phí vận hành RAS (điện, nước)',
      quantity: 1,
      unit: 'vụ',
      unitPrice: metrics.utilitiesAmount,
      basis: utilitiesBasis,
      costBearer: 'Batch',
    },
  ]

  return { items, milestones: null }
}
