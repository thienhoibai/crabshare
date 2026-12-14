/* Mô hình nghiệp vụ thuần cho luồng soạn Lô P nuôi RAS 2 bước (tinh gọn):
   - Bước 1 (thiet-lap): Thiết lập Lô (kế hoạch nuôi, khoảng cân cua đầu vào, thức ăn & điện nước tự tính, giá bán sỉ theo cỡ, điều khoản mặc định).
   - Bước 2 (gui-duyet): Xem trước hợp đồng điện tử & gửi Admin duyệt.
   - Giải ngân vốn lưu động 2 đợt công bằng (Đợt 1: 100% cua đầu vào + 50% vận hành; Đợt 2: 50% vận hành còn lại).
   - Chia công nuôi 3 bậc bảo vệ vốn nhà đầu tư (< 70%: 0%, 70% – < T%: R/2%, T% – 100%: R%). */

export type WizardStep = 'thiet-lap' | 'gui-duyet'

export type InputWeightBracketId = '150-200' | '200-250' | '250-350' | '350-450'

export interface InputWeightBracket {
  id: InputWeightBracketId
  label: string
  minG: number
  maxG: number
  midpointG: number
}

export const INPUT_WEIGHT_BRACKETS: readonly InputWeightBracket[] = [
  { id: '150-200', label: '150 – 200g', minG: 150, maxG: 200, midpointG: 175 },
  { id: '200-250', label: '200 – 250g', minG: 200, maxG: 250, midpointG: 225 },
  { id: '250-350', label: '250 – 350g', minG: 250, maxG: 350, midpointG: 300 },
  { id: '350-450', label: '350 – 450g', minG: 350, maxG: 450, midpointG: 400 },
]

export interface CostNormConfig {
  feedPctMinPerDay: number
  feedPctDefaultPerDay: number
  feedPctMaxPerDay: number
  feedPctHardCapPerDay: number
  feedUnitPriceRefVnd: number
  feedUnitPriceHardMaxVnd: number
  utilitiesRateDefaultVnd: number
  utilitiesRateHardMaxVnd: number
  deviationYellowPct: number
  deviationRedPct: number
}

export const DEFAULT_INPUT_WEIGHT_BRACKET_ID: InputWeightBracketId = '200-250'
export const AUTO_FEED_BODY_WEIGHT_PCT_PER_DAY = 0.05
export const DEFAULT_FEED_UNIT_PRICE_VND = 35_000
export const DEFAULT_UTILITIES_RATE_PER_BOX_DAY = 1_000

export const DEFAULT_COST_NORM_CONFIG: CostNormConfig = {
  feedPctMinPerDay: 3,
  feedPctDefaultPerDay: 5,
  feedPctMaxPerDay: 8,
  feedPctHardCapPerDay: 10,
  feedUnitPriceRefVnd: DEFAULT_FEED_UNIT_PRICE_VND,
  feedUnitPriceHardMaxVnd: 120_000,
  utilitiesRateDefaultVnd: DEFAULT_UTILITIES_RATE_PER_BOX_DAY,
  utilitiesRateHardMaxVnd: 5_000,
  deviationYellowPct: 20,
  deviationRedPct: 40,
}

export function inputWeightBracketById(id: string | null | undefined): InputWeightBracket {
  return (
    INPUT_WEIGHT_BRACKETS.find((b) => b.id === id) ??
    INPUT_WEIGHT_BRACKETS.find((b) => b.id === DEFAULT_INPUT_WEIGHT_BRACKET_ID)!
  )
}

export function nearestInputWeightBracket(weightG: number | null | undefined): InputWeightBracket {
  if (!weightG || weightG <= 0) return inputWeightBracketById(DEFAULT_INPUT_WEIGHT_BRACKET_ID)
  let best = INPUT_WEIGHT_BRACKETS[0]
  let bestDiff = Math.abs(best.midpointG - weightG)
  for (let i = 1; i < INPUT_WEIGHT_BRACKETS.length; i++) {
    const candidate = INPUT_WEIGHT_BRACKETS[i]
    const diff = Math.abs(candidate.midpointG - weightG)
    if (diff < bestDiff) {
      best = candidate
      bestDiff = diff
    }
  }
  return best
}

/** Tự tính thức ăn cả vụ theo định mức từ DB (mặc định 5% khối lượng thân/ngày × số ngày nuôi × 35.000 đ/kg, tối thiểu 1 kg). */
export function computeAutoFeed(
  plannedQuantity: number | null,
  midpointG: number,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): { quantityKg: number; unitPrice: number; amount: number } {
  const unitPrice = Math.round(norms.feedUnitPriceRefVnd)
  if (!plannedQuantity || plannedQuantity <= 0 || !midpointG || midpointG <= 0 || !holdingDays || holdingDays <= 0) {
    return { quantityKg: 0, unitPrice, amount: 0 }
  }
  const pct = norms.feedPctDefaultPerDay / 100
  const rawKg = (plannedQuantity * midpointG * pct * holdingDays) / 1000
  const quantityKg = Math.max(1, Math.round(rawKg * 10) / 10)
  const amount = Math.round(quantityKg * unitPrice)
  return { quantityKg, unitPrice, amount }
}

/** Tự tính điện, nước RAS theo định mức từ DB (mặc định 1.000 đ/hộp/ngày × số con × số ngày nuôi). */
export function computeAutoUtilities(
  plannedQuantity: number | null,
  holdingDays: number | null,
  norms: CostNormConfig = DEFAULT_COST_NORM_CONFIG,
): { ratePerBoxDay: number; amount: number } {
  const ratePerBoxDay = Math.round(norms.utilitiesRateDefaultVnd)
  if (!plannedQuantity || plannedQuantity <= 0 || !holdingDays || holdingDays <= 0) {
    return { ratePerBoxDay, amount: 0 }
  }
  return {
    ratePerBoxDay,
    amount: Math.round(plannedQuantity * holdingDays * ratePerBoxDay),
  }
}

export interface RasCycleBounds {
  defaultDays: number
  minDays: number
  maxDays: number
}

export interface CaMauCrabArchetype extends RasCycleBounds {
  value: 'FatteningMudCrab' | 'RoeCrab' | 'YoungFemaleCrab'
  label: string
  sub: string
  defaultInputWeightG: number
}

export interface CaMauSizeMeta {
  title: string
  weightLabel: string
  refText: string
  stdWeightG: number
}

export interface RasCostItem {
  category: string
  amount: number
  costBearer?: string
}

export interface RasMilestonePreview {
  kind: 'Receipt' | 'MidCycle' | 'Settlement'
  name: string
  pct: number
  amount: number
}

export interface RemunerationTierPreviewItem {
  key: 'floor' | 'half' | 'full'
  fromPct: number
  toPct: number
  label: string
  operatorPct: number
  investorPct: number
}

export interface RemunerationTiersPreview {
  thresholdPct: number
  hardFloorPct: number
  fullOperatorPct: number
  fullInvestorPct: number
  halfOperatorPct: number
  halfInvestorPct: number
  tiers: RemunerationTierPreviewItem[]
}

export const MIN_SURVIVAL_THRESHOLD_PCT = 75
export const MAX_SURVIVAL_THRESHOLD_PCT = 95
export const DEFAULT_SURVIVAL_THRESHOLD_PCT = 85

export const MIN_BASE_REMUNERATION_PCT = 10
export const MAX_BASE_REMUNERATION_PCT = 30
export const DEFAULT_BASE_REMUNERATION_PCT = 20
export const SURVIVAL_HARD_FLOOR_PCT = 70

export const CA_MAU_CRAB_ARCHETYPES: readonly CaMauCrabArchetype[] = [
  {
    value: 'FatteningMudCrab',
    label: 'Cua thịt',
    sub: 'Vỗ béo cua Y / cua ốp',
    defaultDays: 25,
    minDays: 15,
    maxDays: 45,
    defaultInputWeightG: 250,
  },
  {
    value: 'RoeCrab',
    label: 'Cua gạch',
    sub: 'Nuôi đầy gạch son',
    defaultDays: 22,
    minDays: 12,
    maxDays: 35,
    defaultInputWeightG: 250,
  },
  {
    value: 'YoungFemaleCrab',
    label: 'Cua cốm',
    sub: 'Canh cua hai da',
    defaultDays: 18,
    minDays: 12,
    maxDays: 35,
    defaultInputWeightG: 160,
  },
]

const LEGACY_OIL_ROE_META = {
  label: 'Cua gạch dầu',
  sub: 'Nuôi cua gạch dầu',
  defaultDays: 22,
  minDays: 12,
  maxDays: 35,
  defaultInputWeightG: 200,
}

export function crabArchetypeMeta(crabType: string): {
  label: string
  sub: string
  defaultDays: number
  minDays: number
  maxDays: number
  defaultInputWeightG: number
} {
  const found = CA_MAU_CRAB_ARCHETYPES.find((a) => a.value === crabType)
  if (found) return found
  if (crabType === 'OilRoeCrab') return LEGACY_OIL_ROE_META
  return CA_MAU_CRAB_ARCHETYPES[0]
}

export function crabTypeShortLabel(crabType: string): string {
  const found = CA_MAU_CRAB_ARCHETYPES.find((a) => a.value === crabType)
  if (found) return found.label
  if (crabType === 'OilRoeCrab') return 'Cua gạch dầu'
  return crabType
}

/** Khung ngày nuôi sinh học RAS theo nhóm cua Cà Mau (khớp BatchService.cs). */
export function rasCycleBounds(crabType: string): RasCycleBounds {
  const meta = crabArchetypeMeta(crabType)
  return { defaultDays: meta.defaultDays, minDays: meta.minDays, maxDays: meta.maxDays }
}

const CA_MAU_SIZE_TABLE: Record<string, Record<string, CaMauSizeMeta>> = {
  FatteningMudCrab: {
    M: { title: 'Cỡ ~250g (4 con/kg)', weightLabel: '220 – 290g/con', refText: 'Từ 360.000 đ/kg', stdWeightG: 250 },
    L: { title: 'Cỡ 300 – 400g/con', weightLabel: '300 – 400g/con', refText: 'Từ 420.000 đ/kg', stdWeightG: 350 },
    XL: { title: 'Cỡ 450 – 650g+/con', weightLabel: 'Từ 450g/con trở lên', refText: 'Từ 540.000 đ/kg', stdWeightG: 500 },
    OUT: { title: 'Ngoài cỡ chuẩn', weightLabel: 'Dưới 220g/con', refText: 'Theo giá thoả thuận', stdWeightG: 175 },
  },
  RoeCrab: {
    M: { title: 'Cỡ ~250g (4 con/kg)', weightLabel: '200 – 270g/con', refText: 'Từ 600.000 đ/kg', stdWeightG: 225 },
    L: { title: 'Cỡ ~330g (3 con/kg)', weightLabel: '280 – 380g/con', refText: 'Từ 650.000 đ/kg', stdWeightG: 330 },
    XL: { title: 'Cỡ 450g+ (2 con/kg)', weightLabel: 'Từ 400g/con trở lên', refText: 'Từ 750.000 đ/kg', stdWeightG: 450 },
    OUT: { title: 'Ngoài cỡ chuẩn', weightLabel: 'Dưới 200g/con', refText: 'Theo giá thoả thuận', stdWeightG: 175 },
  },
  YoungFemaleCrab: {
    M: { title: 'Cỡ 130 – 160g (6–8 con/kg)', weightLabel: '130 – 160g/con', refText: 'Từ 700.000 đ/kg', stdWeightG: 145 },
    L: { title: 'Cỡ 170 – 230g (4–6 con/kg)', weightLabel: '170 – 230g/con', refText: 'Từ 800.000 đ/kg', stdWeightG: 200 },
    XL: { title: 'Cỡ 250g+ (2–4 con/kg)', weightLabel: 'Từ 250g/con trở lên', refText: 'Từ 950.000 đ/kg', stdWeightG: 280 },
    OUT: { title: 'Ngoài cỡ chuẩn', weightLabel: 'Dưới 130g/con', refText: 'Theo giá thoả thuận', stdWeightG: 100 },
  },
  OilRoeCrab: {
    M: { title: 'Cỡ 160 – 200g/con', weightLabel: '160 – 200g/con', refText: 'Từ 480.000 đ/kg', stdWeightG: 175 },
    L: { title: 'Cỡ 220 – 280g/con', weightLabel: '220 – 280g/con', refText: 'Từ 560.000 đ/kg', stdWeightG: 250 },
    XL: { title: 'Cỡ 300g+/con', weightLabel: 'Từ 300g/con trở lên', refText: 'Từ 650.000 đ/kg', stdWeightG: 350 },
    OUT: { title: 'Ngoài cỡ chuẩn', weightLabel: 'Dưới 160g/con', refText: 'Theo giá thoả thuận', stdWeightG: 125 },
  },
}

/** Thông tin cỡ bán sỉ theo bảng giá thị trường Cà Mau. */
export function caMauSizeMeta(crabType: string, sizeCode: string): CaMauSizeMeta {
  const code = sizeCode.trim().toUpperCase()
  const byType = CA_MAU_SIZE_TABLE[crabType] ?? CA_MAU_SIZE_TABLE.FatteningMudCrab
  return (
    byType[code] ??
    CA_MAU_SIZE_TABLE.FatteningMudCrab[code] ?? {
      title: `Cỡ ${code}`,
      weightLabel: 'Theo quy cách chuẩn',
      refText: 'Theo giá thị trường',
      stdWeightG: 300,
    }
  )
}

/** Khối lượng quy đổi tham chiếu (gram/con) cho từng cỡ cua. */
export function standardSizeWeightG(crabType: string, sizeCode: string): number {
  return caMauSizeMeta(crabType, sizeCode).stdWeightG
}

/** Vốn tối thiểu mở Lô theo % Vốn mục tiêu, làm tròn theo số con nguyên. */
export function computeMinViableFromPct(
  plannedQuantity: number,
  costPerCrab: number,
  minCapitalPct: number,
): { minViableCrabs: number; minViableCapital: number } {
  if (plannedQuantity <= 0 || costPerCrab <= 0 || minCapitalPct <= 0) {
    return { minViableCrabs: 0, minViableCapital: 0 }
  }
  const clampedPct = Math.max(1, Math.min(100, minCapitalPct))
  const minViableCrabs = Math.max(1, Math.min(plannedQuantity, Math.ceil((clampedPct * plannedQuantity) / 100)))
  const minViableCapital = Math.round(minViableCrabs * costPerCrab)
  return { minViableCrabs, minViableCapital }
}

/**
 * Chia 2 đợt giải ngân vốn lưu động công bằng cho Lô P RAS không có quỹ dự phòng hao hụt
 * (khớp 100% với BatchService.DefaultMilestones):
 * - Đợt 1 = 100% Cua đầu vào + 50% (Thức ăn + Điện, nước)
 * - Đợt 2 = 50% (Thức ăn + Điện, nước) còn lại
 * Lô cũ còn khoản MortalityReserve vẫn giữ tương thích 3 mốc.
 */
export function computeDefaultMilestones(items: RasCostItem[], total: number): RasMilestonePreview[] {
  const batchItems = items.filter((i) => !i.costBearer || i.costBearer === 'Batch')
  const effectiveTotal = total > 0 ? total : batchItems.reduce((sum, i) => sum + Math.max(0, Math.round(i.amount)), 0)
  if (effectiveTotal <= 0) {
    return [
      { kind: 'Receipt', name: 'Đợt 1 · Nhận cua & đầu vụ', pct: 0, amount: 0 },
      { kind: 'MidCycle', name: 'Đợt 2 · Giữa vụ', pct: 0, amount: 0 },
    ]
  }

  const sumBy = (categories: string[]) =>
    batchItems
      .filter((i) => categories.includes(i.category))
      .reduce((sum, i) => sum + Math.max(0, Math.round(i.amount)), 0)

  const seedAndInit = sumBy(['Seed', 'Other'])
  const opsAmount = sumBy(['Feed', 'Utilities', 'Labour'])
  const reserveAmount = Math.max(0, effectiveTotal - seedAndInit - opsAmount)

  if (reserveAmount <= 0) {
    if (seedAndInit > 0 && opsAmount > 0) {
      const m1Amount = seedAndInit + Math.floor(opsAmount / 2)
      const m1Pct = Math.min(99, Math.max(1, Math.round(((m1Amount * 100) / effectiveTotal) * 100) / 100))
      const m2Pct = Math.round((100 - m1Pct) * 100) / 100
      const m2Amount = Math.max(0, effectiveTotal - m1Amount)
      return [
        { kind: 'Receipt', name: 'Đợt 1 · Nhận cua & đầu vụ', pct: m1Pct, amount: m1Amount },
        { kind: 'MidCycle', name: 'Đợt 2 · Giữa vụ', pct: m2Pct, amount: m2Amount },
      ]
    }
    if (seedAndInit > 0) {
      return [{ kind: 'Receipt', name: 'Đợt 1 · Nhận cua & đầu vụ', pct: 100, amount: effectiveTotal }]
    }
    return [{ kind: 'MidCycle', name: 'Đợt 2 · Giữa vụ', pct: 100, amount: effectiveTotal }]
  }

  // Tương thích ngược cho Lô cũ có MortalityReserve
  const pctOf = (part: number) => Math.floor(((part * 100) / effectiveTotal) * 100) / 100
  const result: RasMilestonePreview[] = []
  if (seedAndInit > 0) {
    result.push({ kind: 'Receipt', name: 'Nhận cua xong', pct: pctOf(seedAndInit), amount: seedAndInit })
  }
  if (opsAmount > 0) {
    result.push({ kind: 'MidCycle', name: 'Giữa vụ', pct: pctOf(opsAmount), amount: opsAmount })
  }
  const usedPct = result.reduce((sum, m) => sum + m.pct, 0)
  const restPct = Math.round((100 - usedPct) * 100) / 100
  const usedAmount = result.reduce((sum, m) => sum + m.amount, 0)
  const restAmount = Math.max(0, effectiveTotal - usedAmount)

  if (restPct > 0) {
    result.push({ kind: 'Settlement', name: 'Quyết toán', pct: restPct, amount: restAmount })
  } else if (result.length > 0) {
    result[result.length - 1].pct = Math.round((result[result.length - 1].pct + restPct) * 100) / 100
  }
  return result
}

/** Bảng 3 bậc chia công nuôi theo tỷ lệ cua sống (khớp BatchService.BuildTiers: sàn cứng < 70% nhận 0%). */
export function computeRemunerationTiersPreview(
  survivalThresholdPct: number | null,
  baseRemunerationPct: number | null,
): RemunerationTiersPreview {
  const t =
    survivalThresholdPct !== null && !Number.isNaN(survivalThresholdPct)
      ? Math.min(MAX_SURVIVAL_THRESHOLD_PCT, Math.max(MIN_SURVIVAL_THRESHOLD_PCT, survivalThresholdPct))
      : DEFAULT_SURVIVAL_THRESHOLD_PCT
  const r =
    baseRemunerationPct !== null && !Number.isNaN(baseRemunerationPct)
      ? Math.min(MAX_BASE_REMUNERATION_PCT, Math.max(MIN_BASE_REMUNERATION_PCT, baseRemunerationPct))
      : DEFAULT_BASE_REMUNERATION_PCT

  const halfR = Math.round((r / 2) * 100) / 100
  const fullInvestorPct = Math.round((100 - r) * 100) / 100
  const halfInvestorPct = Math.round((100 - halfR) * 100) / 100

  return {
    thresholdPct: t,
    hardFloorPct: SURVIVAL_HARD_FLOOR_PCT,
    fullOperatorPct: r,
    fullInvestorPct,
    halfOperatorPct: halfR,
    halfInvestorPct,
    tiers: [
      {
        key: 'floor',
        fromPct: 0,
        toPct: SURVIVAL_HARD_FLOOR_PCT,
        label: `< ${SURVIVAL_HARD_FLOOR_PCT}%`,
        operatorPct: 0,
        investorPct: 100,
      },
      {
        key: 'half',
        fromPct: SURVIVAL_HARD_FLOOR_PCT,
        toPct: t,
        label: `${SURVIVAL_HARD_FLOOR_PCT}% – < ${t}%`,
        operatorPct: halfR,
        investorPct: halfInvestorPct,
      },
      {
        key: 'full',
        fromPct: t,
        toPct: 100,
        label: `${t}% – 100%`,
        operatorPct: r,
        investorPct: fullInvestorPct,
      },
    ],
  }
}

/** Ánh xạ query ?buoc= cũ (lo, chi-phi, ke-hoach, gia, gia-ban, gui-duyet) sang luồng 2 bước mới. */
export function normalizeLegacyBatchStep(buoc: string | null): WizardStep {
  if (buoc === 'gui-duyet') return 'gui-duyet'
  return 'thiet-lap'
}
