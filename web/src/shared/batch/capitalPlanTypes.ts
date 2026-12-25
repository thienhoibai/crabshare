export type SeedPayoutMode = 'DirectToSupplier' | 'CreditReimburseOperator'

export interface CapitalPolicyResponse {
  policyId: number
  crabType: string
  minViableRatioMinPct: number
  minViableRatioDefaultPct: number
  minViableRatioMaxPct: number
  opsM1SharePct: number
  allowDirectSupplierPayout: boolean
  allowCreditReimbursePayout: boolean
  maxSourcingLots: number
  feedPctDefaultPerDay: number
  feedPctHardCapPerDay: number
  feedUnitPriceRefVnd: number
  feedUnitPriceHardMaxVnd: number
  utilitiesRateDefaultVnd: number
  utilitiesRateHardMaxVnd: number
  effectiveFrom: string
}

export interface SourcingPlanItem {
  sequenceNo: number
  supplierPartyId: number | null
  supplierName: string
  supplierPhone: string
  inputWeightBracketId: string
  plannedQuantity: number
  plannedWeightKg: number
  unitPricePerKg: number
  plannedAmountVnd: number
  expectedOffsetDays: number
  payoutMode: SeedPayoutMode | string
  note: string | null
}

export interface CapitalScenarioSummary {
  crabs: number
  totalCapital: number
  seedAmount: number
  feedAmount: number
  utilitiesAmount: number
  contingencyAmount: number
  costPerCrab: number
}

export interface DisbursementRuleSummary {
  code: string
  title: string
  costBehavior: 'Fixed' | 'Variable' | 'Mixed' | 'Conditional' | string
  targetAmount: number
  minViableAmount: number
  beneficiaryLabel: string
  drawdownMode: string
  drawdownModeLabel: string
  evidenceRequirements: string[]
  protectionNote: string
  unusedFundsRule: string
}

export interface CapitalPlanWarning {
  code: string
  level: 'Info' | 'Warning' | 'Danger' | string
  message: string
}

/** Chỉ có ở lô nhập giá thức ăn theo kg; lô cũ nhập tổng tiền thì không có. */
export interface FeedPlanSummary {
  quantityKg: number
  unitPriceVnd: number
  perCrabPerDayVnd: number
  dailyPct: number
  fundedDays: number
  investorSaleDays: number
  peerMedianPriceVnd: number | null
  peerBatchCount: number
  /** Sai số của số kg thức ăn ước tính, tính bằng %. */
  estimateTolerancePct: number
}

/** Chỉ có ở lô mà người nuôi đã khai sai số khối lượng cua. */
export interface SeedPlanSummary {
  quantityKg: number
  unitPriceVnd: number
  tolerancePct: number
}

export interface CapitalPlanSummaryResponse {
  policyId: number
  minPlannedQuantity: number
  plannedQuantity: number
  seedPayoutMode: SeedPayoutMode | string
  opsM1SharePct: number
  contingencyAmountVnd: number
  targetScenario: CapitalScenarioSummary
  minViableScenario: CapitalScenarioSummary
  disbursementRules: DisbursementRuleSummary[]
  sourcingPlans: SourcingPlanItem[]
  warnings: CapitalPlanWarning[]
  offtakeDepositRule: string
  operatorSkinInGameNote: string
  feedPlan?: FeedPlanSummary | null
  seedPlan?: SeedPlanSummary | null
}

/** Dưới số lô này thì giá giữa chưa đáng tin nên không hiện (khớp CostNormEvaluator.MinFeedPricePeers). */
export const MIN_FEED_PRICE_PEERS = 5

export const PAYOUT_MODE_LABEL: Record<string, string> = {
  DirectToSupplier: 'Trả thẳng Nhà cung cấp (sau QC)',
  CreditReimburseOperator: 'Hoàn ứng / Mua chịu theo đợt QC',
}

export const COST_BEHAVIOR_LABEL: Record<string, string> = {
  Fixed: 'Cố định',
  Variable: 'Biến đổi',
  Mixed: 'Cố định + biến đổi',
  Conditional: 'Khoá dự phòng',
}
