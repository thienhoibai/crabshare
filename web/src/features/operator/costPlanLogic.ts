/* Logic thuần cho kế hoạch chi phí Lô P RAS:
   - Cua đầu vào: chọn 1 trong 4 khoảng cân (lấy mức giữa) × giá mua đ/kg.
   - Thức ăn cả vụ: tự tính 5% khối lượng đàn/ngày × 35.000 đ/kg (cho phép bấm Sửa ghi đè).
   - Điện, nước RAS: tự tính 1.000 đ/hộp/ngày (cho phép bấm Sửa ghi đè). */
import type { CostItemRequest, CostPlanRequest } from '../../shared/api/api.gen'
import {
  DEFAULT_INPUT_WEIGHT_BRACKET_ID,
  computeAutoFeed,
  computeAutoUtilities,
  computeDefaultMilestones,
  inputWeightBracketById,
  nearestInputWeightBracket,
  type InputWeightBracketId,
  type RasCostItem,
  type RasMilestonePreview,
} from './rasBatchModel.ts'

export interface RasCostPlanDraft {
  seedBracketId: InputWeightBracketId
  seedPricePerKg: number | null
  feedManual: boolean
  feedQuantityKg: number | null
  feedUnitPrice: number | null
  utilitiesManual: boolean
  utilitiesAmount: number | null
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
  utilitiesAmount: number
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

const round3 = (n: number) => Math.round(n * 1000) / 1000
const fmtInt = (n: number) => new Intl.NumberFormat('vi-VN').format(Math.round(n))

/** Nhân số lượng (tối đa 3 chữ số thập phân) × đơn giá nguyên đồng, làm tròn AwayFromZero khớp C# BatchService.Amount. */
const roundAmount = (quantity: number, unitPrice: number): number => {
  if (quantity <= 0 || unitPrice <= 0) return 0
  const milliQty = BigInt(Math.round(quantity * 1000))
  const price = BigInt(Math.round(unitPrice))
  return Number((milliQty * price + 500n) / 1000n)
}

export function initialCostPlanDraft(batch: SavedBatchCostSnapshot | null): RasCostPlanDraft {
  const saved = batch?.costPlan?.items ?? []

  if (saved.length === 0) {
    return {
      seedBracketId: DEFAULT_INPUT_WEIGHT_BRACKET_ID,
      seedPricePerKg: null,
      feedManual: false,
      feedQuantityKg: null,
      feedUnitPrice: null,
      utilitiesManual: false,
      utilitiesAmount: null,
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
  const autoFeed = computeAutoFeed(planned, bracket.midpointG, holdingDays)
  const feed = saved.find((i) => i.category === 'Feed')
  const feedMatchesAuto =
    feed !== undefined &&
    autoFeed.quantityKg > 0 &&
    Math.abs(feed.quantity - autoFeed.quantityKg) < 0.05 &&
    Math.round(feed.unitPrice) === autoFeed.unitPrice

  const autoUtil = computeAutoUtilities(planned, holdingDays)
  const utilItems = saved.filter((i) => i.category === 'Utilities')
  const legacyOpsItems =
    utilItems.length > 0
      ? utilItems
      : saved.filter((i) => i.category === 'Labour' || i.category === 'Other')
  const utilitiesSum = legacyOpsItems.reduce((sum, i) => sum + Math.round(i.quantity * i.unitPrice), 0)
  const utilitiesMatchesAuto = autoUtil.amount > 0 && utilitiesSum === autoUtil.amount

  return {
    seedBracketId,
    seedPricePerKg,
    feedManual: Boolean(feed) && !feedMatchesAuto,
    feedQuantityKg: feed?.quantity ?? null,
    feedUnitPrice: feed ? Math.round(feed.unitPrice) : null,
    utilitiesManual: utilitiesSum > 0 && !utilitiesMatchesAuto,
    utilitiesAmount: utilitiesSum > 0 ? utilitiesSum : null,
  }
}

export function computeCostPlanMetrics(
  draft: RasCostPlanDraft,
  plannedQuantity: number | null,
  holdingDays: number | null,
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

  const autoFeed = computeAutoFeed(plannedQuantity, bracket.midpointG, holdingDays)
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

  const autoUtil = computeAutoUtilities(plannedQuantity, holdingDays)
  const utilitiesAmount = draft.utilitiesManual
    ? draft.utilitiesAmount && draft.utilitiesAmount > 0
      ? Math.round(draft.utilitiesAmount)
      : 0
    : autoUtil.amount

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
  } else if (perCrabSeed < MIN_SEED_PER_CRAB || perCrabSeed > MAX_SEED_PER_CRAB) {
    errors.push('Chi phí cua đầu vào quy đổi mỗi con phải từ 10.000 đến 1.000.000 đ/con')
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
  }

  if (draft.utilitiesManual && (!draft.utilitiesAmount || draft.utilitiesAmount <= 0)) {
    missing.push('Chi phí điện, nước cả vụ')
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
    utilitiesAmount,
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
): CostPlanRequest {
  const bracket = inputWeightBracketById(draft.seedBracketId)
  const metrics = computeCostPlanMetrics(draft, plannedQuantity, holdingDays)
  const seedPricePerKg = Math.round(draft.seedPricePerKg ?? 0)
  const autoUtil = computeAutoUtilities(plannedQuantity, holdingDays)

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
      basis: null,
      costBearer: 'Batch',
    },
    {
      category: 'Utilities',
      description: 'Chi phí vận hành RAS (điện, nước)',
      quantity: 1,
      unit: 'vụ',
      unitPrice: metrics.utilitiesAmount,
      basis:
        !draft.utilitiesManual && holdingDays && holdingDays > 0
          ? `Định mức ${fmtInt(autoUtil.ratePerBoxDay)} đ/hộp/ngày × ${plannedQuantity} hộp × ${holdingDays} ngày`
          : `Vận hành tuần hoàn điện, nước RAS cho ${plannedQuantity} hộp`,
      costBearer: 'Batch',
    },
  ]

  return { items, milestones: null }
}
