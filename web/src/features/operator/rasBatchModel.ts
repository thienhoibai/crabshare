export type WizardStep = 'setup' | 'review'

export type InputWeightBracketId = '100-125' | '125-150' | '150-200' | '200-250' | '250-300' | '300-350'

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
  { id: '250-300', label: '250 – 300g', minG: 250, maxG: 300, midpointG: 275 },
  { id: '300-350', label: '300 – 350g', minG: 300, maxG: 350, midpointG: 325 },
]

const LEGACY_BRACKET_MAP: Record<string, InputWeightBracketId> = {
  '250-350': '250-300',
  '350-450': '300-350',
}

export const YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS: readonly InputWeightBracket[] = [
  { id: '100-125', label: '100 – 125g', minG: 100, maxG: 125, midpointG: 113 },
  { id: '125-150', label: '125 – 150g', minG: 125, maxG: 150, midpointG: 138 },
  { id: '150-200', label: '150 – 200g', minG: 150, maxG: 200, midpointG: 175 },
  { id: '200-250', label: '200 – 250g', minG: 200, maxG: 250, midpointG: 225 },
]

export const ALL_INPUT_WEIGHT_BRACKETS: readonly InputWeightBracket[] = [
  YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS[0],
  YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS[1],
  ...INPUT_WEIGHT_BRACKETS,
]

export function inputWeightBracketsForCrabType(crabType?: string | null): readonly InputWeightBracket[] {
  return crabType === 'YoungFemaleCrab' ? YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS : INPUT_WEIGHT_BRACKETS
}

export function defaultInputWeightBracketId(crabType?: string | null): InputWeightBracketId {
  return crabType === 'YoungFemaleCrab' ? '125-150' : DEFAULT_INPUT_WEIGHT_BRACKET_ID
}

export const MIN_MODE_P_QUANTITY = 10
export const MODE_P_MIN_VIABLE_RATIO_PCT = 80
export const MIN_FUNDING_WINDOW_DAYS = 7
export const DEFAULT_FUNDING_WINDOW_DAYS = 7
export const MAX_FUNDING_WINDOW_DAYS = 14

function formatIsoDmy(isoDate: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate)
  return m ? `${m[3]}/${m[2]}/${m[1]}` : isoDate
}

export function addDaysIso(isoDate: string, days: number): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(isoDate)
  if (!m) return isoDate
  const d = new Date(Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]) + days))
  return d.toISOString().slice(0, 10)
}

export function isoToVnDate(isoDateTime?: string | null): string {
  if (!isoDateTime) return ''
  const parsed = new Date(isoDateTime)
  if (Number.isNaN(parsed.getTime())) return ''
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(parsed)
}

export function fundingDeadlineDateToIso(isoDate: string): string {
  return `${isoDate}T23:59:00+07:00`
}

export function validateFundingDeadlineDate(isoDate: string, todayIso: string): string | undefined {
  if (!isoDate) return 'Chọn hạn góp vốn cho lô.'
  if (!/^\d{4}-\d{2}-\d{2}$/.test(isoDate)) return 'Ngày hạn góp vốn không hợp lệ.'
  const minDate = addDaysIso(todayIso, MIN_FUNDING_WINDOW_DAYS)
  const maxDate = addDaysIso(todayIso, MAX_FUNDING_WINDOW_DAYS)
  if (isoDate < minDate) {
    return `Hạn góp vốn phải từ ${MIN_FUNDING_WINDOW_DAYS} ngày tới trở đi. Chọn từ ${formatIsoDmy(minDate)} đến ${formatIsoDmy(maxDate)}.`
  }
  if (isoDate > maxDate) {
    return `Hạn góp vốn tối đa trong vòng ${MAX_FUNDING_WINDOW_DAYS} ngày tới (đến ${formatIsoDmy(maxDate)}).`
  }
  return undefined
}

/** Số con tối thiểu để mở lô P (mặc định 80% sản lượng, làm tròn lên nguyên con, khớp BatchService.ApplyCostTotals). */
export function minViableCrabsFor(plannedQuantity: number, ratioPct: number = MODE_P_MIN_VIABLE_RATIO_PCT): number {
  if (!Number.isFinite(plannedQuantity) || plannedQuantity <= 0) return 0
  const pct = Math.min(100, Math.max(1, Math.round(ratioPct)))
  return Math.floor((Math.trunc(plannedQuantity) * pct + 99) / 100)
}

export type OutputSizeStatus = 'plausible' | 'warn_borderline_low' | 'warn_high_jump' | 'blocked_smaller'

export interface OutputSizeAssessment {
  status: OutputSizeStatus
  message?: string
}

/**
 * Đối chiếu cỡ cua đầu ra (GradeRuleSet bảng 3.2) với cỡ cua đầu vào đã chọn:
 * - Chặn cứng nếu cận trên cỡ đầu ra <= cận dưới cỡ đầu vào (nuôi cua không thể xuống ký).
 * - Cảnh báo nhẹ nếu cỡ đầu ra chỉ chạm đáy khoảng đầu vào hoặc nhảy vượt 1,5x cận trên đầu vào trong 1 vụ ngắn.
 */
export function assessOutputSizeForInput(
  spec: {
    sizeCode: string
    weightFromG?: number | null
    weightToG?: number | null
    weightBoundary?: string | null
  },
  bracket: InputWeightBracket,
): OutputSizeAssessment {
  if (spec.sizeCode === 'OUT') return { status: 'plausible' }
  const { weightFromG: from, weightToG: to, weightBoundary: boundary } = spec
  const inclusiveUpper = boundary === 'UpperInclusive' || boundary === 'BothInclusive'

  if (to != null && (inclusiveUpper ? to < bracket.minG : to <= bracket.minG)) {
    return {
      status: 'blocked_smaller',
      message: `Nhỏ hơn cỡ cua đầu vào (${bracket.label}). Cua sau nuôi không thể giảm ký về khoảng này.`,
    }
  }
  if (from != null && from > bracket.maxG * 1.5) {
    return {
      status: 'warn_high_jump',
      message: `Cua đầu vào ${bracket.label} khó đạt từ ${from} g trong một vụ nuôi ngắn.`,
    }
  }
  return { status: 'plausible' }
}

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
  /** Số ngày bán của mỗi lô. */
  saleDays: number
  /** Số ngày bán đầu mà vốn góp trả thức ăn và điện nước; từ ngày kế tiếp người nuôi tự trả. */
  investorSaleDays: number
}

export const DEFAULT_INPUT_WEIGHT_BRACKET_ID: InputWeightBracketId = '200-250'

export function inputWeightBracketById(
  id: string | null | undefined,
  crabType?: string | null,
): InputWeightBracket {
  const normalizedId = id ? (LEGACY_BRACKET_MAP[id] ?? id) : id
  const list = crabType ? inputWeightBracketsForCrabType(crabType) : ALL_INPUT_WEIGHT_BRACKETS
  const fallbackId = defaultInputWeightBracketId(crabType)
  return (
    list.find((b) => b.id === normalizedId) ??
    ALL_INPUT_WEIGHT_BRACKETS.find((b) => b.id === fallbackId) ??
    INPUT_WEIGHT_BRACKETS.find((b) => b.id === DEFAULT_INPUT_WEIGHT_BRACKET_ID)!
  )
}

/** Số kg lấy mức giữa của khoảng cỡ, nên có thể lệch nửa khoảng: cỡ 200 – 250g là ±11%. */
export const seedWeightTolerancePct = ({ minG, maxG, midpointG }: Pick<InputWeightBracket, 'minG' | 'maxG' | 'midpointG'>): number =>
  Math.round(((maxG - minG) * 50) / midpointG)

export function nearestInputWeightBracket(
  weightG: number | null | undefined,
  crabType?: string | null,
): InputWeightBracket {
  const list = inputWeightBracketsForCrabType(crabType)
  if (!weightG || weightG <= 0) return inputWeightBracketById(defaultInputWeightBracketId(crabType), crabType)
  let best = list[0]
  let bestDiff = Math.abs(best.midpointG - weightG)
  for (let i = 1; i < list.length; i++) {
    const candidate = list[i]
    const diff = Math.abs(candidate.midpointG - weightG)
    if (diff < bestDiff) {
      best = candidate
      bestDiff = diff
    }
  }
  return best
}

export interface RasCycleBounds {
  defaultDays: number
  minDays: number
  maxDays: number
}

export interface CaMauCrabArchetype extends RasCycleBounds {
  value: 'FatteningMudCrab' | 'RoeCrab' | 'YoungFemaleCrab'
  label: string
  defaultInputWeightG: number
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
    defaultDays: 25,
    minDays: 15,
    maxDays: 45,
    defaultInputWeightG: 250,
  },
  {
    value: 'RoeCrab',
    label: 'Cua gạch',
    defaultDays: 22,
    minDays: 12,
    maxDays: 35,
    defaultInputWeightG: 250,
  },
  {
    value: 'YoungFemaleCrab',
    label: 'Cua cốm',
    defaultDays: 18,
    minDays: 12,
    maxDays: 35,
    defaultInputWeightG: 160,
  },
]

const LEGACY_OIL_ROE_META = {
  label: 'Cua gạch dầu',
  defaultDays: 22,
  minDays: 12,
  maxDays: 35,
  defaultInputWeightG: 200,
}

export function crabArchetypeMeta(crabType: string): {
  label: string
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

  // BatchService.BuildTiers dùng decimal.Round(..., 2), làm tròn về số chẵn nếu ở đúng giữa.
  const hundredths = Math.round(r * 100)
  const halfR = (hundredths % 4 === 1 ? Math.floor(hundredths / 2) : Math.round(hundredths / 2)) / 100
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

/** Ánh xạ query ?step= / ?buoc= cũ sang luồng 2 bước mới (setup → review). */
export function normalizeLegacyBatchStep(step: string | null): WizardStep {
  if (
    step === 'review' ||
    step === 'gui-duyet' ||
    step === 'disbursement' ||
    step === 'giai-ngan' ||
    step === 'von' ||
    step === 'ke-hoach-von'
  ) {
    return 'review'
  }
  return 'setup'
}
