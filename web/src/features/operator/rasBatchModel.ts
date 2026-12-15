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

/** Ánh xạ query ?buoc= cũ (lo, chi-phi, ke-hoach, gia, gia-ban, gui-duyet) sang luồng 2 bước mới. */
export function normalizeLegacyBatchStep(buoc: string | null): WizardStep {
  if (buoc === 'gui-duyet') return 'gui-duyet'
  return 'thiet-lap'
}
