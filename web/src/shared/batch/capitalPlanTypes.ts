export type SeedPayoutMode = 'DirectToSupplier' | 'CreditReimburseOperator'

export interface CapitalPolicyResponse {
  policyId: number
  crabType: string
  minViableRatioMinPct: number
  minViableRatioDefaultPct: number
  minViableRatioMaxPct: number
  contingencyMaxPct: number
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
}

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
