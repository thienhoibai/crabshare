/* TỆP TỰ SINH từ OpenAPI của backend (node scripts/gen-api-types.mjs). Không sửa tay.
   Tiền là số nguyên đồng; ngày giờ là chuỗi ISO 8601. */
/* eslint-disable */

export interface AcceptanceResponse {
  status: string
  acceptedCrabs: number
  acceptedKg: number
  rejectedCrabs: number
  discrepancyReason: string | null
  operatorRecordedAt: string
  customerConfirmedAt: string | null
  goodsValue: number | null
  depositApplied: number | null
  balanceDue: number | null
  balanceDueAt: string | null
  balancePaidAt: string | null
  deliveryFee?: number | null
  autoConfirmAt?: string | null
  autoConfirmed?: boolean
  debtPayable?: boolean | null
  debtOffset?: number | null
}

export interface AccountProfileResponse {
  userId: number
  email: string
  fullName: string
  phone: string | null
  status: string
  hasPassword: boolean
  createdAt: string
  lastLoginAt: string | null
  partyCode: string | null
  roleGrants: RoleGrantResponse[]
  qcSummary?: QcProfileSummary | null
  reviewerSummary?: ReviewerProfileSummary | null
  adminSummary?: AdminProfileSummary | null
}

export interface AcknowledgeAlertRequest {
  responseNote: string
}

export interface AcknowledgeRiskRequest {
  riskDisclosureId?: number
  scrolledToEnd?: boolean
}

export interface AddressRequest {
  recipientName: string
  recipientPhone: string
  addressLine: string
  province: string
  isDefault?: boolean
}

export interface AddressResponse {
  addressId: number
  recipientName: string
  recipientPhone: string
  addressLine: string
  province: string
  isDefault: boolean
  createdAt: string
}

export interface AdminAccountDecisionRequest {
  reason: string
}

export interface AdminBatchRequest {
  batchMode: string
  operatorId?: number
  supplierPartyId?: number | null
  commissionPct?: number | null
  terms: BatchRequest
}

export interface AdminBatchResponse {
  batch: BatchResponse
  operatorName: string
  operatorStatus: string
  approvedAt: string | null
  approvedBy: number | null
  tranches: TrancheResponse[]
}

export interface AdminClaimDecisionRequest {
  accept?: boolean
  decision: string
  refundKg?: number | null
}

export interface AdminDashboardResponse {
  from: string
  to: string
  asOf: string
  confirmedCapital: number
  confirmedContributions: number
  totalUsers: number
  capitalByDay: CapitalDay[]
  batchesByStatus: StatusCount[]
  escalatedAlerts: number
  latestEscalatedAlerts: DashboardAlert[]
  ordersByStatus: StatusCount[]
  completedOrderRevenue: number
  payoutsByStatus: PayoutStatus[]
  succeededPayoutAmount: number
}

export interface AdminFundingBatch {
  batchCode: string
  title: string
  operatorName: string
  status: string
  stage: string
  minViableCapital: number
  targetCapital: number
  maxCapital: number
  confirmedCapital: number
  reservedCapital: number
  investorCount: number
  fundingOpenAt: string | null
  fundingDeadline: string | null
  capitalClosedAt: string | null
  totalConfirmedCapital: number | null
  refundCount: number
  refundOpenCount: number
}

export interface AdminFundingPage {
  items: AdminFundingBatch[]
  page: number
  pageSize: number
  total: number
  summary: AdminFundingSummary
}

export interface AdminFundingSummary {
  openCount: number
  awaitingCloseCount: number
  confirmedCapital: number
  refundOpenCount: number
}

export interface AdminHarvestIncident {
  incident: HarvestIncidentView
  batchTitle: string
  batchStatus: string
  qcName: string | null
  assignmentId: number | null
  scheduleVersion: number
  scheduledDate: string | null
  slotCode: string | null
  progress: HarvestProgress
  harvestStarted?: boolean
}

export interface AdminIdNumberRequest {
  idNumber: string
}

export interface AdminKycResponse {
  id: number
  userId: number
  fullName: string
  email: string
  checkType: string
  result: string
  providerReference: string | null
  consentAt: string | null
  checkedAt: string
  failureReason: string | null
  reviewedBy: number | null
  canApproveException: boolean
}

export interface AdminOperatorResponse {
  operatorId: number
  legalName: string
  taxCode: string
  businessRegNo: string | null
  farmAddress: string
  status: string
  approvedSlotCapacity: number
  submittedAt: string | null
  approvedAt: string | null
  approvedBy: number | null
  suspensionReason?: string | null
  appealReason?: string | null
  appealedAt?: string | null
  rejectionReason?: string | null
  partyType?: string | null
  hasFarmPhoto?: boolean
  partyId?: number | null
  farmLatitude?: number | null
  farmLongitude?: number | null
  farmPhotos?: OperatorFarmPhotoResponse[] | null
}

export interface AdminPayableAdjustmentPage {
  items: AdminPayableAdjustmentQueueItem[]
  page: number
  pageSize: number
  total: number
  pendingCount: number
}

export interface AdminPayableAdjustmentQueueItem {
  adjustmentId: number
  adjustmentNo: string
  payableId: number
  payableNo: string
  batchCode: string
  receiptNo: string
  supplierPartyId: number
  supplierName: string
  adjustmentKind: string
  amountVnd: number | null
  beforeDueDate: string | null
  afterDueDate: string | null
  reason: string
  reviewStatus: string
  reviewNote: string | null
  submittedByName: string
  rowVersion: number
  createdAt: string
  documentId: number | null
  documentUrl: string | null
}

export interface AdminProfileSummary {
  grantedAt: string
  auditActionsCount: number
  verifiedPartiesCount: number
  approvedOperatorsCount: number
}

export interface AdminQcInspectorRegionsResponse {
  qcUserId: number
  fullName: string
  email: string
  items: QcRegionItemResponse[]
}

export interface AdminQcRegionsListResponse {
  inspectors: AdminQcInspectorRegionsResponse[]
  catalog: VnProvinceInfo[]
}

export interface AdminReassignPoQcRequest {
  reason: string
  scheduledDate?: string | null
  scheduledSlotCode?: string | null
}

export interface AdminReceiptActionRequest {
  reason: string
}

export interface AdminReconcileDirectSaleRequest {
  action: string
  note: string
}

export interface AdminReopenShortageRequest {
  reason: string
  lateDeliveryDueAt?: string | null
}

export interface AdminRescheduleInitialDeliveryRequest {
  newExpectedDeliveryDate?: string
  scheduledSlotCode?: string | null
  reason: string
}

export interface AdminSettlementPage {
  items: AdminSettlementSummary[]
  page: number
  pageSize: number
  total: number
  settling: number
}

export interface AdminSettlementSummary {
  batchCode: string
  batchTitle: string
  operatorName: string
  batchStatus: string
  settlementId: number | null
  status: string | null
  revisionNo: number | null
  actualRevenue: number | null
  revenuePool: number | null
  feedbackDeadline: string | null
  openFeedback: number
  updatedAt: string | null
}

export interface AdminShortClosePoRequest {
  reason: string
}

export interface AdminSupplierPaymentPage {
  items: AdminSupplierPaymentQueueItem[]
  page: number
  pageSize: number
  total: number
  pendingCount: number
  pendingAmount: number
}

export interface AdminSupplierPaymentQueueItem {
  paymentId: number
  paymentNo: string
  payableId: number
  payableNo: string
  batchCode: string
  receiptNo: string
  poNo: string
  supplierPartyId: number
  supplierName: string
  payablePrincipalVnd: number
  payableRemainingVnd: number
  amountVnd: number
  paidAt: string
  paymentMethod: string
  paymentReference: string | null
  proofKind: string
  proofLabel: string
  isOperatorAdvance: boolean
  reviewStatus: string
  reviewNote: string | null
  submittedByName: string
  rowVersion: number
  createdAt: string
  documentId: number | null
  documentUrl: string | null
  note: string | null
  itemKind?: string
  allocations?: PaymentAllocationItem[] | null
}

export interface AdminUserDetailResponse {
  user: AdminUserResponse
  verifiedAt: string | null
  kycChecks: AdminKycResponse[]
}

export interface AdminUserResponse {
  userId: number
  fullName: string
  email: string
  phone: string | null
  status: string
  roles: string[]
  verificationStatus: string | null
  idNumberLast4: string | null
  createdAt: string
  lastLoginAt: string | null
}

export interface AdminVisitActionRequest {
  action: string
  version: number | null
  scheduledDate?: string | null
  scheduledSlotCode?: string | null
  qcUserId?: number | null
  reason?: string | null
}

export interface AdminVisitQcOption {
  qcUserId: number
  name: string
  outsideRegion: boolean
  available: boolean
  reason: string | null
}

export interface AdminVisitResponse {
  batchCode: string
  state: string
  reason: string | null
  reasonText: string | null
  version: number
  roundKey: string | null
  roundNo: number | null
  autoAssignOn: boolean
  halfCycleAt: string | null
  eligibleAt: string | null
  searchUntil: string | null
  siteName: string | null
  siteAddress: string | null
  requestReason: string | null
  handledByName: string | null
  handledAt: string | null
  current: QcScheduleItem | null
  history: QcScheduleItem[]
  alerts: VisitAlertResponse[]
  allowedActions: string[]
}

export interface AdminVisitSlotOption {
  slotCode: string
  label: string
  available: boolean
  reason: string | null
  urgent: boolean
  needsReason: boolean
  responseDueAt: string | null
  qcs: AdminVisitQcOption[]
}

export interface AiInferenceResponse {
  imageKind: string
  modelName: string
  modelVersion: string
  isSimulated: boolean
  status: string
  imageQuality: string | null
  carapaceLengthCm: number | null
  carapaceWidthCm: number | null
  carapaceAreaCm2: number | null
  edgeBandMm: number | null
  confidence: number | null
  errorReason: string | null
  createdAt: string
}

export interface AlertPage {
  items: AlertResponse[]
  page: number
  pageSize: number
  total: number
  statuses: StatusCount[]
}

export interface AlertResponse {
  id: number
  batchCode: string
  farmName: string
  type: string
  severity: string
  message: string
  raisedAt: string
  ackDeadline: string
  status: string
  acknowledgedAt: string | null
  acknowledgedBy: number | null
  responseNote: string | null
  escalatedAt: string | null
  resolutionNote?: string | null
  resolutionDecision?: string | null
  batchTitle?: string | null
}

export interface AllocationResponse {
  crabCode: string
  orderNo: string
  orderType: string
  trancheSeq: number | null
  lineSpecCode: string | null
  crabSpecCode: string | null
  isSubstitution: boolean
  status: string
  allocatedAt: string
  releasedAt: string | null
  releaseReason: string | null
  weightG: number | null
  slotCode: string | null
  inBox?: boolean
}

export interface AnswerFeedbackRequest {
  response: string
  unresolved?: boolean
}

export interface ApproveBatchRequest {
  fundingOpenAt?: string | null
  fundingDeadline?: string | null
  expectedReceiptDate?: string | null
  preorderDeadline?: string | null
}

export interface ApproveDecisionRequest {
  finalGrade?: string | null
  roeAssessment?: string | null
  sensoryNote?: string | null
  reason?: string | null
}

export interface ApproveKycExceptionRequest {
  idNumber: string
  reason: string
}

export interface ApproveOperatorRequest {
  approvedSlotCapacity: number | null
}

export interface ApproveScanRequest {
  confirmedBothSigned: boolean
}

export interface AssignBoxPositionRequest {
  rowCode: string
  rackNo?: number
  tierNo?: number
  columnNo?: number
  expectedLayoutVersion?: string | null
}

export interface AuditAnchorResponse {
  milestone: string
  occurredAt: string
  auditId: number
  rowHash: string
}

export interface AuditChainResult {
  isValid: boolean
  checkedRows: number
  brokenAuditId: number | null
  problem: string | null
}

export interface AuditLogPage {
  items: AuditLogRow[]
  page: number
  pageSize: number
  total: number
  throughAuditId: number
  chain: AuditChainResult | null
}

export interface AuditLogRow {
  auditId: number
  entityType: string
  entityId: number
  actionType: string
  oldValue: string | null
  newValue: string | null
  actorUserId: number | null
  occurredAt: string
  prevHash: string | null
  rowHash: string
}

export interface AuthResponse {
  accessToken: string
  expiresAt: string
  user: MeResponse
}

export interface AvailabilityResponse {
  batchCode: string
  acceptingPreorders: boolean
  sellableCrabs: number
  committedCrabs: number
  remainingCrabs: number
  specs: SpecAvailability[]
  minOrderCrabs: number
  depositRatePct: number
  holdMinutes: number
  earliestDeliveryDate?: string | null
  farTrancheMinVnd?: number
  allowLocalRemainder?: boolean
  maxOfftakePct?: number
}

export interface BalancePaymentResponse {
  paymentRequestId: number
  referenceCode: string
  amount: number
  qrContent: string
  expiresAt: string
  accountNo: string
  status: string
}

export interface BatchCloseOutcome {
  batchCode: string
  outcome: string
  confirmedCapital: number
  investorCount: number
  refundCount: number
}

export interface BatchGradingSummary {
  batchCode: string
  batchStatus: string
  crabType: string
  ruleSetVersion: number | null
  received: number
  notMeasured: number
  draft: number
  hold: number
  approved: number
  rejected: number
  substandard: number
  bySpec: SpecCount[]
  assignedQcUserId: number | null
  hasHolding: boolean
  qcStage?: string
  qcArrivedAt?: string | null
  verifying?: number
  lost?: number
}

export interface BatchProgressResponse {
  batchCode: string
  status: string
  crabsAlive: number
  daysRaised: number | null
  isParticipant: boolean
  deadCrabs: number | null
  restockedCrabs: number | null
  gradedCrabs: number | null
  deliveredOrSoldCrabs: number | null
  stockedAt?: string | null
  midCycleEligibleAt?: string | null
  lostCrabs?: number | null
}

export interface BatchRequest {
  title: string
  crabType: string
  plannedQuantity?: number
  hasHolding?: boolean
  holdingDays?: number | null
  restockCutoffDays?: number | null
  sourcingLeadDays?: number | null
  expectedAvgWeightG?: number | null
  inputAvgWeightG?: number | null
  expectedGrade?: string | null
  saleDays?: number
  farTrancheMinVnd?: number | null
  allowLocalRemainder?: boolean | null
  deliveryRadiusKm?: number
  dispatchSiteId?: number | null
  expectedReceiptDate?: string | null
  fundingDeadline?: string | null
  minPlannedQuantity?: number | null
  seedPayoutMode?: string | null
  minViableCapital?: number | null
  minViableBasis?: string | null
  minPreorderRatioPct?: number | null
  survivalThresholdPct?: number | null
  baseRemunerationPct?: number | null
  remunerationTiers?: RemunerationTierRequest[]
  floorPricePerKg?: number | null
  grade2DiscountPct?: number | null
  offtakeBuyerPartyId?: number | null
  supplierPartyId?: number | null
  supplierName?: string | null
  supplierPhone?: string | null
  settlementBasis?: string
  inputWeightBracketId?: string | null
  supplierPriceValidUntil?: string | null
  supplierAgreementNote?: string | null
  offers?: OfferRequest[]
}

export interface BatchResponse {
  batchCode: string
  batchMode: string
  status: string
  title: string
  crabType: string
  operatorId: number
  executor: PartyRefResponse | null
  plannedQuantity: number
  fundedQuantity: number | null
  hasHolding: boolean
  holdingDays: number | null
  restockCutoffDays: number
  expectedAvgWeightG: number | null
  expectedGrade: string | null
  saleDays: number | null
  deliveryRadiusKm: number | null
  dispatchSite: SiteRefResponse | null
  expectedReceiptDate: string | null
  targetCapital: number
  minViableCapital: number
  minViableBasis: string | null
  minContribution: number
  survivalThresholdPct: number | null
  baseRemunerationPct: number | null
  remunerationTiers: RemunerationTierResponse[]
  floorPricePerKg: number | null
  offtakeBuyer: PartyRefResponse | null
  settlementBasis: string
  platformFeeRatePct: number | null
  offers: OfferResponse[]
  costPlan: CostPlanResponse | null
  fundingOpenAt: string | null
  fundingDeadline: string | null
  preorderDeadline: string | null
  rejectionReason: string | null
  cancelReason: string | null
  canEdit: boolean
  canSubmit: boolean
  canCancel: boolean
  farTrancheMinVnd: number
  allowLocalRemainder: boolean
  minPreorderRatioPct: number | null
  sourcingLeadDays?: number
  plannedSupplier?: SupplierRefResponse | null
  sourcingPolicy?: string
  allowRestock?: boolean
  sourcingTermsVersion?: number
  supplierTerms?: SupplierTermsSummaryResponse | null
  minPlannedQuantity?: number | null
  contingencyBudgetVnd?: number
  seedPayoutMode?: string | null
  capitalPlanSummary?: CapitalPlanSummaryResponse | null
  grade2DiscountPct?: number | null
  reviewIssues?: BatchReviewIssue[] | null
}

export interface BatchReviewIssue {
  section: string
  note: string
}

export interface BatchSupplierPayablesResponse {
  batchCode: string
  settlementBasis: string
  sourcingPolicy: string
  reminderDays: number
  totalPrincipalVnd: number
  totalVerifiedPaidVnd: number
  totalPendingPaidVnd: number
  totalRemainingVnd: number
  overdueCount: number
  dueSoonCount: number
  missingHandoverDocCount: number
  suppliers: SupplierPayableGroupResponse[]
  sourcingTermsVersion?: number
  seedBudgetVnd?: number
  netPayableVnd?: number
  approvedReductionVnd?: number
  operatorOverageVnd?: number
  underBudgetVnd?: number
  isProvisional?: boolean
  payablePolicyVersion?: number
  groupKey?: string | null
  dueDateStatus?: string | null
  intakeFinalizedAt?: string | null
  commonOriginalDueDate?: string | null
  commonEffectiveDueDate?: string | null
  totalReportableRemainingVnd?: number
  totalOverpaidVnd?: number
  canReportPayment?: boolean
  canRequestExtension?: boolean
  blockedReason?: string | null
  paymentReports?: SupplierPaymentReportResponse[] | null
  paysSupplierDirectly?: boolean
  platformPayVnd?: number
}

export interface BoxEvidenceResponse {
  id: number
  receivedAt: string
  reviewStatus: string
}

export interface BoxFindResponse {
  box: BoxLocationResponse | null
}

export interface BoxHistoryResponse {
  slotCode: string
  assignedAt: string
  leftAt: string | null
  reason: string
  leaveReason: string | null
  evidenceId: number | null
}

export interface BoxLayoutItemResponse {
  slotId: number
  slotCode: string | null
  status: string
  phase: string
  rowCode: string | null
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
  batchCode: string | null
  crabCode: string | null
  crabCondition: string | null
  crabWeightG: number | null
  assignedAt: string | null
  deadCrabCode: string | null
  latestEvidence: BoxEvidenceResponse | null
  rackName?: string | null
}

export interface BoxLayoutResponse {
  approvedSlotCapacity: number
  layoutVersion: string
  stats: BoxLayoutStats
  items: BoxLayoutItemResponse[]
}

export interface BoxLayoutStats {
  total: number
  numbered: number
  unnumbered: number
  occupied: number
  available: number
  maintenance: number
  deadWaitingRestock: number
  harvested: number
}

export interface BoxLocationResponse {
  slotId: number
  slotCode: string
  phase: string
  rowCode: string | null
  rackNo: number
  isLoose: boolean
}

export interface BoxRackIndexResponse {
  approvedSlotCapacity: number
  layoutVersion: string
  nextSlotNumber: number
  usableBoxes: number
  stats: BoxLayoutStats
  racks: BoxRackSummary[]
}

export interface BoxRackResponse {
  rowCode: string | null
  rackNo: number
  isLoose: boolean
  items: BoxLayoutItemResponse[]
}

export interface BoxRackSummary {
  rowCode: string | null
  rackNo: number
  isLoose: boolean
  rackName: string | null
  tiers: number
  columns: number
  total: number
  numbered: number
  occupied: number
  usable: number
  phases: Record<string, number>
}

export interface BoxRangeRequest {
  from?: number
  to?: number
  width?: number
  rowCode?: string | null
  rackNo?: number | null
  columnsPerTier?: number | null
}

export interface BoxRequest {
  crabCode: string
  slotCode: string
  evidenceId?: number | null
  deviceImageId?: number | null
  replacesCrabCode?: string | null
}

export interface BoxStateResponse {
  slotCode: string
  slotStatus: string
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
  crabCode: string | null
  crabCondition: string | null
  assignedAt: string | null
  rowCode?: string | null
  evidenceId?: number | null
  crabStatus?: string | null
}

export interface BulkBoxItemPatch {
  slotId?: number
  updateSlotCode?: boolean
  slotCode?: string | null
  status?: string | null
}

export interface BulkUpdateBoxesRequest {
  expectedLayoutVersion?: string | null
  confirmOccupiedRename?: boolean
  updates: BulkBoxItemPatch[]
}

export interface BulkUpdateBoxesResponse {
  updated: number
  layoutVersion: string
}

export interface BuyerReceiptRequest {
  receipt: ReceiptRequest
  refuseTranche?: boolean
}

export interface CalculateSettlementRequest {
  taxWithholdingPct?: number
}

export interface CalibrationMessage {
  messageId?: string
  deviceCode: string
  kind: string
  performedAt?: string | null
  details?: JsonElement | null
}

export interface CancelBatchRequest {
  reason: string
}

export interface CancelDirectSaleRequest {
  reason: string
}

export interface CancelPreorderRequest {
  reason?: string | null
}

export interface CancelTrancheRequest {
  reason: string
}

export interface CapitalConfirmationResponse {
  closedAt: string
  confirmedCapital: number
  amount: number
  sharePct: number
  fundedQuantity: number | null
  oddRefund: number
}

export interface CapitalDay {
  date: string
  amount: number
  count: number
}

export interface CapitalPlanSummaryResponse {
  policyId: number
  minPlannedQuantity: number
  plannedQuantity: number
  seedPayoutMode: string
  opsM1SharePct: number
  contingencyAmountVnd: number
  targetScenario: CapitalScenarioSummary
  minViableScenario: CapitalScenarioSummary
  disbursementRules: DisbursementRuleSummaryResponse[]
  sourcingPlans: SourcingPlanResponse[]
  warnings: CapitalPlanWarningResponse[]
  offtakeDepositRule: string
  operatorSkinInGameNote: string
  feedPlan?: FeedPlanSummaryResponse | null
  seedPlan?: SeedPlanSummaryResponse | null
}

export interface CapitalPlanWarningResponse {
  code: string
  level: string
  message: string
}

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

export interface CapitalScenarioSummary {
  crabs: number
  totalCapital: number
  seedAmount: number
  feedAmount: number
  utilitiesAmount: number
  contingencyAmount: number
  costPerCrab: number
}

export interface CaptureRequestResponse {
  id: number
  batchCode: string
  slotCode: string
  requestedAt: string
  dueAt: string
  status: string
  fulfilledAt: string | null
}

export interface CastVoteRequest {
  choice: string
}

export interface ChangePasswordRequest {
  currentPassword?: string | null
  newPassword: string
}

export interface ClaimPage {
  items: ClaimResponse[]
  page: number
  pageSize: number
  total: number
  waiting: number
  running: number
  statuses: StatusCount[]
}

export interface ClaimResponse {
  claimNo: string
  orderNo: string
  shipmentNo: string
  specCode: string
  claimType: string
  issueType: string
  affectedCrabs: number | null
  affectedKg: number | null
  description: string
  status: string
  responseDueAt: string
  operatorResponse: string | null
  operatorRespondedAt: string | null
  customerAgreed: boolean | null
  adminDecision: string | null
  decidedAt: string | null
  refundKg: number | null
  refundAmount: number | null
  createdAt: string
}

export interface CompleteReceiptRequest {
  adjustedDeliveredCount?: number | null
  discrepancyReason?: string | null
  confirmedDeliveredCount?: number | null
  shortDeliveryReason?: string | null
}

export interface ConcurrentBatchUtilitiesResponse {
  batchCode: string
  title: string
  status: string
  plannedQuantity: number
  startDate: string
  endDate: string
  dailyUtilitiesVnd: number
  ratePerBoxDayVnd: number
}

export interface ConfirmProcurementOrderRequest {
  delayReason?: string | null
  termsVersion?: number
  idempotencyKey?: string | null
  scheduledSlotCode?: string | null
  siteId?: number | null
}

export interface ConfirmStockingPhotoRequest {
  evidenceId?: number | null
  deviceImageId?: number | null
  reason?: string | null
}

export interface ContractPage {
  items: ContractSummary[]
  page: number
  pageSize: number
  total: number
  awaitingMe: number
  awaitingOther: number
  statuses: StatusCount[]
}

export interface ContractPreviewContentResponse {
  batchCode: string
  contractNo: string
  templateVersion: string
  generatedAt: string
  operatorName: string
  investorPlaceholder: string
  legalNotice: string
  templateMarkdown: string
  values: Record<string, string>
  investorPendingKeys: string[]
}

export interface ContractResponse {
  contractId: number
  contractNo: string
  status: string
  signingMethod: string
  batchCode: string
  batchTitle: string
  operatorName: string
  investorName: string
  contributionId: number
  amount: number
  contributionStatus: string
  templateVersion: string
  draftHash: string
  currentHash: string
  finalHash: string | null
  fullySignedAt: string | null
  createdAt: string
  signatures: ContractSignatureResponse[]
  nextSigner: string | null
  canSign: boolean
  awaitingPayment: boolean
  operatorSignDueAt: string | null
  canWithdraw: boolean
  legalNotice: string
  capitalConfirmation?: CapitalConfirmationResponse | null
}

export interface ContractSignatureResponse {
  role: string
  order: number
  signerName: string
  signedAt: string
  signedHash: string
  providerReference: string | null
}

export interface ContractSummary {
  contractId: number
  contractNo: string
  status: string
  signingMethod: string
  batchCode: string
  batchTitle: string
  investorName: string
  amount: number
  contributionStatus: string
  group: string | null
  nextSigner: string | null
  awaitingPayment: boolean
  createdAt: string
  fullySignedAt: string | null
}

export interface ContributionResponse {
  contributionId: number
  batchCode: string
  batchTitle: string
  amount: number
  status: string
  reservedAt: string
  expiresAt: string
  confirmedAt: string | null
  paid: boolean
  investorSigned: boolean
  paidAt: string | null
  operatorSignDueAt: string | null
  canWithdraw: boolean
}

export interface CostActualRequest {
  costItemId?: number
  amount?: number
  incurredOn?: string
  documentEvidenceId?: number | null
  documentRef?: string | null
  note?: string | null
}

export interface CostItemAssessmentResponse {
  level: string
  deviationPct: number | null
  referenceLabel: string | null
  message: string | null
  requiresBasis: boolean
}

export interface CostItemRequest {
  category: string
  description: string
  quantity?: number
  unit: string
  unitPrice?: number
  basis?: string | null
  costBearer?: string
}

export interface CostItemResponse {
  costItemId: number
  category: string
  description: string
  quantity: number
  unit: string
  unitPrice: number
  amount: number
  basis: string | null
  costBearer: string | null
  actualAmount: number
  assessment?: CostItemAssessmentResponse | null
}

export interface CostNormConfigResponse {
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
  saleDays: number
  investorSaleDays: number
}

export interface CostPlanAssessmentResponse {
  overallLevel: string
  warningCount: number
  highRiskCount: number
  summary: string | null
  farmUtilitiesOverlap?: FarmUtilitiesOverlapResponse | null
}

export interface CostPlanRequest {
  items: CostItemRequest[]
  milestones?: MilestoneRequest[] | null
  inputWeightBracketId?: string | null
  seedWeightTolerancePct?: number | null
  contingencyAmountVnd?: number | null
  seedPayoutMode?: string | null
  sourcingPlans?: SourcingPlanRequest[] | null
}

export interface CostPlanResponse {
  versionNo: number
  status: string
  total: number
  costPerCrab: number
  lockedTotal: number
  items: CostItemResponse[]
  milestones: MilestoneResponse[]
  lockedAt: string | null
  assessment?: CostPlanAssessmentResponse | null
  seedWeightTolerancePct?: number | null
}

export interface CrabEventRequest {
  eventType: string
  evidenceId?: number | null
  note?: string | null
  occurredAt?: string | null
}

export interface CrabUnitResponse {
  crabCode: string
  batchCode: string
  lotCode: string | null
  originRegion: string | null
  harvestedOn: string | null
  species: string
  sex: string
  maturity: string
  receivedWeightG: number | null
  condition: string
  inventoryStatus: string
  currentSlotCode: string | null
  replacesCrabCode: string | null
  receivedAt: string
  boxes: BoxHistoryResponse[]
  events: InventoryEventResponse[]
  gradeAiTag?: string | null
  gradeAiPrefix?: string | null
  supplierName?: string | null
  originNeedsReview?: boolean
}

export interface CreateBoxRequest {
  slotCode: string
  rowCode?: string | null
  rackNo?: number | null
  tierNo?: number | null
  columnNo?: number | null
}

export interface CreateIntakeExceptionRequest {
  evidenceId?: number | null
  reason: string
}

export interface CreateRuleSetRequest {
  crabType: string
  nearThresholdPct?: number | null
  effectiveFrom?: string | null
  note?: string | null
  rules?: GradeRuleRequest[] | null
}

export interface CreateShipmentRequest {
  scheduledAt: string | null
  transportCondition?: string | null
  allowSubstitution?: boolean
}

export interface CustomerOrderPage {
  items: PreorderResponse[]
  page: number
  pageSize: number
  total: number
  open: number
  closed: number
}

export interface CustomerReplyRequest {
  agree?: boolean
}

export interface DashboardAlert {
  id: number
  batchCode: string
  farmName: string
  severity: string
  message: string
  raisedAt: string
}

export interface DashboardLog {
  id: number
  batchCode: string
  date: string
  ph: number | null
  waterTempC: number | null
  salinityPpt: number | null
  feedKg: number | null
}

export interface DecisionBatchFacts {
  title: string
  status: string
  crabType: string
  investorCount: number
  totalCapital: number
  myCapital: number | null
  totalCrabs: number
  soldCrabs: number
  deadCrabs: number
  unsold: UnsoldCrabGroup[]
  sellingStartedAt: string | null
  salesCloseAt: string | null
  adminReviewHours: number
  lostCrabs?: number
  discountPct?: number
  discountDays?: number
}

export interface DecisionResponse {
  decisionNo: string
  batchCode: string
  kind: string
  proposal: string
  status: string
  openedAt: string
  closesAt: string
  eligibleCapital: number
  yesCapital: number
  noCapital: number
  yesPct: number
  noPct: number
  myChoice: string | null
  canVote: boolean
  decidedAt: string | null
  extendedAt: string | null
  scopeVersion?: number | null
  scopeSummaryJson?: string | null
  source?: string | null
  triggerThresholdPct?: number | null
  closeReason?: string | null
  survival?: SurvivalVoteView | null
  yesVoters?: number
  noVoters?: number
  facts?: DecisionBatchFacts | null
}

export interface DeliveryAreaResponse {
  distanceKm: number | null
  deliveryRadiusKm: number
  hasCoordinates: boolean
  longDistance: boolean
  exceedsDeliveryLimit: boolean
  dispatchSiteName: string
  dispatchAddress: string
  dispatchLatitude: number
  dispatchLongitude: number
  commitment: string
  exactDistanceKm?: number | null
}

export interface DeliveryBasis {
  originName: string
  originAddress: string
  originLat: number
  originLng: number
  destinationAddress: string
  destinationLat: number
  destinationLng: number
  distanceKm: number
  pricing: string
  quoteId?: number | null
  fees?: Record<string, number> | null
  farTrancheMinVnd?: number
  localRemainderOrder?: boolean
}

export interface DepositPaymentResponse {
  paymentRequestId: number
  referenceCode: string
  amount: number
  qrContent: string
  expiresAt: string
  batchAccountNo: string
  status: string
}

export interface DeviceCommandRequest {
  commandType: string
  boxCode?: string | null
  reason?: string | null
}

export interface DeviceCommandResponse {
  commandId: number
  commandType: string
  boxCode: string | null
  createdAt: string
}

export interface DeviceImageResponse {
  deviceImageId: number
  slotCode: string
  crabCode: string | null
  capturedAt: string
  receivedAt: string
  crabDetected: boolean | null
  detectionConfidence: number | null
  deviceCode: string
  runId: string | null
}

export interface DevicePage {
  items: DeviceResponse[]
  page: number
  pageSize: number
  total: number
  summary: DeviceSummary
}

export interface DeviceRegisteredResponse {
  device: DeviceResponse
  deviceKey: string
  pairingCode?: string | null
  pairingCodeExpiresAt?: string | null
}

export interface DeviceResponse {
  deviceCode: string
  deviceType: string
  operatorId: number | null
  scopeType: string
  scope: string
  source: string
  status: string
  firmwareVersion: string | null
  lastSeenAt: string | null
  lastCalibratedAt: string | null
  calibrationPeriodDays: number
  calibrationDue: boolean
  queueLength: number | null
  keyPrefix: string
  autoScanEnabled?: boolean
  autoScanTimes?: string[] | null
  autoScanLastTriggeredAt?: string | null
  borrowed?: boolean
  usesSharedSessions?: boolean
  hardwareTiers?: number | null
  hardwareColumns?: number | null
  pairingCodeExpiresAt?: string | null
  pairedAt?: string | null
  operatorName?: string | null
}

export interface DeviceSummary {
  inUse: number
  active: number
  pendingPairing: number
  offline: number
  calibrationDue: number
}

export interface DirectSaleResponse {
  orderNo: string
  orderType: string
  saleReason: string | null
  status: string
  buyerName: string
  crabs: number
  kg: number
  pricePerKg: number
  totalAmount: number
  invoiceNo: string | null
  payment: BalancePaymentResponse | null
  placedAt: string
  completedAt: string | null
  decisionId?: number | null
  reconciliationStatus?: string | null
  deliveryEvidenceId?: number | null
  weighingEvidenceId?: number | null
  priceVarianceNote?: string | null
  deliveredRecordedAt?: string | null
}

export interface DisbursementRuleSummaryResponse {
  code: string
  title: string
  costBehavior: string
  targetAmount: number
  minViableAmount: number
  beneficiaryLabel: string
  drawdownMode: string
  drawdownModeLabel: string
  evidenceRequirements: string[]
  protectionNote: string
  unusedFundsRule: string
}

export interface DispatchLineRequest {
  lineId?: number
  dispatchedCrabs?: number
  dispatchedKg?: number
}

export interface DispatchRequest {
  lines: DispatchLineRequest[]
  transportCondition?: string | null
}

export interface DispatchWeightRange {
  gradedKg: number
  minKg: number
  maxKg: number
  tolerancePct: number
}

export interface DistributionCrab {
  crabCode: string
  size: string | null
  grade: string | null
  weightG: number
  pricePerKg: number
  value: number
}

export interface DistributionMethodRequest {
  method: string
  siteId?: number | null
  recipientName?: string | null
  recipientPhone?: string | null
}

export interface DistributionMiss {
  at: string
  scheduledAt: string
  photoUri: string
  photoSha256: string
}

export interface DistributionNotReceivedRequest {
  note: string
}

export interface DistributionPlan {
  splitAt: string
  proposeBy: string
  handoverAt?: string | null
  proposedAt?: string | null
  rescheduleBy?: string | null
  rescheduledAt?: string | null
  values?: Record<string, number> | null
  handedAt?: string | null
  handoverPhotoUri?: string | null
  handoverPhotoSha256?: string | null
  receiveBy?: string | null
  receivedAt?: string | null
  autoReceived?: boolean
  notReceivedAt?: string | null
  notReceivedNote?: string | null
  misses?: DistributionMiss[] | null
  forfeitedAt?: string | null
  method?: string
  methodChosenAt?: string | null
  upheldAt?: string | null
  compensation?: number | null
  topUpBy?: string | null
  movedAt?: string | null
}

export interface DistributionResponse {
  orderNo: string
  batchCode: string
  batchTitle: string
  investorId: number
  investorName: string
  status: string
  crabs: number
  kg: number
  value: number
  targetValue: number
  plan: DistributionPlan
  canPropose: boolean
  canReschedule: boolean
  canHandOver: boolean
  items: DistributionCrab[]
  canReportMissed?: boolean
  canConfirmReceived?: boolean
  canReportNotReceived?: boolean
  topUp?: DistributionTopUp | null
  canChooseMethod?: boolean
  recipientName?: string
  recipientPhone?: string
  address?: string
  siteId?: number | null
  distanceKm?: number | null
  compensation?: DistributionTopUp | null
}

export interface DistributionTimeRequest {
  handoverAt: string
}

export interface DistributionTopUp {
  paymentRequestId: number
  amount: number
  status: string
  referenceCode: string
}

export interface EnvironmentDay {
  date: string
  ph: number | null
  waterTempC: number | null
}

export interface EscalatedReturnResponse {
  shipmentNo: string
  orderNo: string
  batchCode: string
  farmName: string
  customerName: string
  customerPhone: string
  reason: string | null
  crabs: number
  kg: number
  depositAmount: number
  submittedAt: string
}

export interface EvidenceDetectionResponse {
  crabDetected: boolean | null
  confidence: number | null
  modelVersion: string
}

export interface EvidenceExplanationRequest {
  text: string
}

export interface EvidenceReplacement {
  id: number
  reviewStatus: string
  riskScore: number | null
  capturedAt: string | null
  receivedAt: string
  crabDetected: boolean | null
}

export interface EvidenceResponse {
  id: number
  batchCode: string
  slotCode: string | null
  capturedAt: string
  receivedAt: string
  latitude: number
  longitude: number
  sha256: string
  perceptualHash: string
  riskScore: number
  reviewStatus: string
  duplicateMatch: string
  detection: EvidenceDetectionResponse
  captureRequestId: number | null
  captureRequestStatus: string | null
}

export interface EvidenceVerdictRequest {
  verdict: string
  note: string
}

export interface ExcludedCrabOutcome {
  crabCode: string
  outcome: string
  note?: string | null
}

export interface ExploreBatchResponse {
  batchCode: string
  batchMode: string
  status: string
  title: string
  crabType: string
  executorName: string
  plannedQuantity: number
  fundedQuantity: number | null
  hasHolding: boolean
  holdingDays: number | null
  saleDays: number | null
  expectedAvgWeightG: number | null
  expectedGrade: string | null
  expectedReceiptDate: string | null
  deliveryRadiusKm: number | null
  distanceKm: number | null
  standardCostTotal: number
  standardCostPerCrab: number | null
  offers: ExploreOffer[]
  floorPricePerKg: number | null
  offtakeBuyerName: string | null
  platformFeeRatePct: number | null
  settlementBasis: string
  targetCapital: number
  confirmedCapital: number
  reservedCapital: number
  remainingCapital: number
  investorCount: number
  minContribution: number
  sellableCrabs: number
  depositedPreorderCrabs: number
  preorderRatioPct: number
  fundingOpenAt: string | null
  fundingDeadline: string | null
  preorderDeadline: string | null
  costByCategory: ExploreCostCategory[] | null
  publicFarm?: PublicFarmProfile | null
  minOrderCrabs?: number | null
  depositPct?: number | null
  minViableCapital?: number | null
  survivalThresholdPct?: number | null
  baseRemunerationPct?: number | null
  peerMedianCostPerCrab?: number | null
  peerBatchCount?: number
  costNotes?: ExploreCostNote[] | null
  capitalPlanSummary?: CapitalPlanSummaryResponse | null
  grade2DiscountPct?: number | null
}

export interface ExploreCostCategory {
  category: string
  amount: number
}

export interface ExploreCostNote {
  category: string
  description: string
  level: string
  deviationPct: number | null
  basis: string | null
  message: string | null
}

export interface ExploreOffer {
  specCode: string
  specName: string
  sizeCode: string
  gradeCode: string
  pricePerKg: number
  conversionWeightG: number
  offeredQuantity: number
}

export interface ExternalPartyRequest {
  legalName: string
  partyType: string
  registrationNo?: string | null
  representative?: string | null
  phone: string
  roleType: string
  site?: SiteRequest | null
}

export interface FarmDashboardBatch {
  batchCode: string
  title: string
  status: string
  aliveCount: number
  expectedOutputKg: number
  openAlerts: number
  loggedToday: boolean
}

export interface FarmUtilitiesOverlapResponse {
  level: string
  totalFarmBoxes: number
  combinedBoxes: number
  combinedDailyUtilitiesVnd: number
  farmDailyReferenceVnd: number
  farmDailyHardCapVnd: number
  deviationPct: number | null
  message: string | null
  concurrentBatches: ConcurrentBatchUtilitiesResponse[]
}

export interface FarmVisitResponse {
  state: string
  scheduledDate: string | null
  slotLabel: string | null
  startsAt: string | null
  endsAt: string | null
  siteName: string | null
  siteAddress: string | null
  qcName: string | null
}

export interface FeedPlanSummaryResponse {
  quantityKg: number
  unitPriceVnd: number
  perCrabPerDayVnd: number
  dailyPct: number
  fundedDays: number
  investorSaleDays: number
  peerMedianPriceVnd: number | null
  peerBatchCount: number
  estimateTolerancePct: number
}

export interface ForgotPasswordRequest {
  email: string
}

export interface ForgotPasswordResponse {
  message: string
}

export interface FundingBatchResponse {
  batchCode: string
  title: string
  crabType: string
  status: string
  operatorName: string
  minContribution: number
  minViableCapital: number
  targetCapital: number
  maxCapital: number
  confirmedCapital: number
  reservedCapital: number
  remainingCapacity: number
  investorCount: number
  fundingOpenAt: string | null
  fundingDeadline: string | null
  isOpen: boolean
  reservationMinutes: number
  me: FundingEligibility
  myActiveReservation: ContributionResponse | null
  maxPerInvestor: number | null
  myMin: number
  myMax: number
  amountBlock: string | null
  waitUntil: string | null
  signFirst: boolean
  reserveBlockedUntil?: string | null
}

export interface FundingBatchSummary {
  batchCode: string
  title: string
  crabType: string
  operatorName: string
  minContribution: number
  targetCapital: number
  maxCapital: number
  confirmedCapital: number
  remainingCapacity: number
  fundingDeadline: string | null
}

export interface FundingCloseResult {
  expiredReservations: number
  batches: BatchCloseOutcome[]
}

export interface FundingEligibility {
  kycVerified: boolean
  riskAcknowledged: boolean
  legalDossierVerified?: boolean | null
  blockedByOperatorRole?: boolean
}

export interface GoodsReceiptRequest {
  lotCode?: string | null
  originRegion?: string | null
  harvestedOn?: string
  declaredSpecies?: string | null
  declaredCount?: number
  declaredWeightKg?: number | null
  siteId?: number | null
  inspectionMode?: string
  receivedAt?: string | null
  handoverRef?: string | null
  note?: string | null
  idempotencyKey?: string | null
  cancelExistingOnSiteSchedule?: boolean
}

export interface GoodsReceiptResponse {
  receiptNo: string
  poNo: string
  lotCode: string
  originRegion: string
  harvestedOn: string
  declaredCount: number
  declaredWeightKg: number | null
  receivedAt: string
  status: string
  acceptedCount: number
  rejectedCount: number
  acceptedWeightG: number
  qcUserId: number | null
  completedAt: string | null
  inspectionMode?: string
  remoteSubmittedAt?: string | null
  remoteReviewDueAt?: string | null
  remoteReviewNote?: string | null
  supplierPartyId?: number
  supplierName?: string
  originNeedsReview?: boolean
  declaredSpecies?: string
  replacementDeliveredCount?: number
  uninspectedCount?: number
  closeReason?: string | null
  handoverRef?: string | null
  acceptedWeightExactG?: number
  payableId?: number | null
  payableNo?: string | null
  payablePrincipalVnd?: number | null
  isReplacementDelivery?: boolean
  verifiedDeliveredAt?: string | null
  deliveryTimeliness?: string | null
  remoteFlagReason?: string | null
  remoteFlagAt?: string | null
  remoteSubmissionVersion?: number
  remoteListLockedAt?: string | null
  remoteFlagSiteVisitAssignmentId?: number | null
  shortDeliveryConfirmedCount?: number | null
  shortDeliveryReason?: string | null
}

export interface GradeAiLabel {
  crabCode: string
  crabNumber: number
}

export interface GradeAiLabelsRequest {
  prefix: string
  labels: GradeAiLabel[]
}

export interface GradeAiLabelsResponse {
  prefix: string
  assigned: number
}

export interface GradeDecisionResponse {
  decisionNo: string
  batchCode: string
  crabCode: string
  sessionNo: string
  ruleSetVersion: number
  versionNo: number
  status: string
  isCurrent: boolean
  weightG: number | null
  carapaceLengthCm: number | null
  cIndex: number | null
  edgeBandMm: number | null
  proposedSize: string | null
  proposedCLevel: string | null
  proposedSensory: string | null
  proposedGrade: string | null
  holdReasons: string[]
  finalSize: string | null
  finalGrade: string | null
  specCode: string | null
  isSubstandard: boolean
  liveStatus: string | null
  foodSafety: string | null
  roeAssessment: string | null
  sensoryNote: string | null
  reason: string | null
  hasPhoto: boolean
  decidedBy: number | null
  decidedAt: string | null
  heldBy: number | null
  secondQcId: number | null
  secondConfirmedAt: string | null
  createdAt: string
  crabUnitId: number
  cPassMark?: number | null
  boxCode?: string | null
}

export interface GradeRuleRequest {
  ruleKind: string
  metric: string
  lowerBound?: number | null
  upperBound?: number | null
  unit: string
  resultLabel: string
  boundary?: string
  sortOrder?: number
  note?: string | null
}

export interface GradeRuleResponse {
  id: number
  ruleKind: string
  metric: string
  lowerBound: number | null
  upperBound: number | null
  unit: string
  resultLabel: string
  boundary: string
  sortOrder: number
  note: string | null
}

export interface GradeRuleSetResponse {
  id: number
  crabType: string
  versionNo: number
  status: string
  effectiveFrom: string
  nearThresholdPct: number
  note: string | null
  approvedAt: string | null
  rules: GradeRuleResponse[]
}

export interface GradingCheckInResult {
  batchCode: string
  arrivedAt: string | null
  status: string
  distanceM: number | null
  incidentId: number | null
}

export interface GradingStandardResponse {
  standardCode: string
  revision: string
  issuer: string
  scope: string
  effectiveFrom: string
  note: string | null
  ruleSets: GradeRuleSetResponse[]
}

export interface GrantQcRequest {
  userId?: number
}

export interface HarvestCheckInRequest {
  assignmentId?: number | null
  scheduleVersion?: number | null
  latitude?: number | null
  longitude?: number | null
  accuracyM?: number | null
  sampledAt?: string | null
  requestVerification?: boolean
  note?: string | null
}

export interface HarvestIncidentView {
  id: number
  batchCode: string
  kind: string
  kindLabel: string
  status: string
  severity: string
  openedAt: string
  dueAt: string | null
  overdue: boolean
  acknowledgedAt: string | null
  reporterRole: string
  note: string | null
  crabCode: string | null
  slotCode: string | null
  hasPhoto: boolean
  explanationChoice: string | null
  explanationNote: string | null
  hasExplanationPhoto: boolean
  explainedAt: string | null
  explanationDueAt: string | null
  resolution: string | null
  resolutionNote: string | null
  cause: string | null
  resolvedAt: string | null
  requestedDate: string | null
  requestedSlotCode: string | null
  assignmentId: number | null
  scheduleVersion: number
  location: HarvestLocationInfo | null
}

export interface HarvestLocationInfo {
  latitude: number | null
  longitude: number | null
  accuracyM: number | null
  distanceM: number | null
  reason: string | null
}

export interface HarvestNoticeResponse {
  batchCode: string
  kind: string
  originalDueDate: string | null
  dueDate: string | null
  days: number
  reason: string | null
}

export interface HarvestPauseRequest {
  reason: string
  note?: string | null
}

export interface HarvestProgress {
  total: number
  decided: number
  awaitingReview: number
  awaitingSecondQc: number
  notMeasured: number
  measuring: number
  verifying: number
  lost: number
}

export interface HarvestReplaceQcRequest {
  expectedAssignmentId?: number
  qcUserId?: number | null
  reason: string
}

export interface HarvestReportRequest {
  kind: string
  note?: string | null
  requestedDate?: string | null
  requestedSlotCode?: string | null
}

export interface HarvestRescheduleRequest {
  date?: string
  slotCode?: string | null
  reason: string
  scheduleVersion?: number | null
  siteId?: number | null
  qcUserId?: number | null
}

export interface HarvestResolveRequest {
  action: string
  note?: string | null
  cause?: string | null
  expectedArrivalAt?: string | null
  recheckAt?: string | null
  qcUserId?: number | null
  date?: string | null
  slotCode?: string | null
  siteId?: number | null
  expectedAssignmentId?: number | null
  followUpAt?: string | null
}

export interface HarvestRespondRequest {
  action: string
  reason?: string | null
  scheduleVersion?: number | null
}

export interface HarvestVisitView {
  batchCode: string
  batchStatus: string
  applies: boolean
  scheduledDate: string | null
  slotCode: string | null
  slotLabel: string | null
  startsAt: string | null
  endsAt: string | null
  siteName: string | null
  scheduleVersion: number
  assignmentId: number | null
  qcName: string | null
  responseStatus: string | null
  responseDueAt: string | null
  arrivedAt: string | null
  arrivalMethod: string | null
  arrivedToday: boolean
  verificationPending: boolean
  harvestStartedAt: string | null
  paused: boolean
  pauseReason: string | null
  pauseNote: string | null
  pausedAt: string | null
  waitUntil: string | null
  canRespond: boolean
  canCheckIn: boolean
  checkInOpensAt: string | null
  canStartHarvest: boolean
  startBlockedReason: string | null
  canMeasure: boolean
  canDecide: boolean
  canPause: boolean
  canResume: boolean
  canReportQcMissing: boolean
  canReportInterruption: boolean
  canRequestReschedule: boolean
  canReportMissingCrab: boolean
  canReportSiteIssue: boolean
  progress: HarvestProgress
  incidents: HarvestIncidentView[]
}

export interface HarvestWindowResponse {
  stockedOn: string
  dueDate: string
  earliestDate: string
  maxDate: string
  minDays: number
  maxDays: number
  toleranceDays: number
  escalateDays: number
  daysToDue: number
  tooEarly: boolean
  requiresReason: boolean
  canRequestExtension: boolean
  maxExtensionDays: number
  extension: HoldingExtensionResponse | null
  earlyHarvestReason: string | null
}

export interface HeartbeatMessage {
  deviceCode: string
  firmwareVersion?: string | null
  status?: string | null
  lastCalibratedAt?: string | null
  queueLength?: number | null
}

export interface HeartbeatResponse {
  serverTime: string
  status: string
  lastCalibratedAt: string | null
  calibrationDue: boolean
  layout?: RailCameraLayoutDto | null
}

export interface HoldDecisionRequest {
  reason: string
}

export interface HoldingExtensionDecisionRequest {
  approve?: boolean
  note?: string | null
}

export interface HoldingExtensionRequest {
  days?: number
  reasonCode: string
  reasonNote?: string | null
}

export interface HoldingExtensionResponse {
  id: number
  batchCode: string
  batchTitle: string
  status: string
  days: number
  reasonCode: string
  reason: string
  previousEndDate: string
  newEndDate: string
  requestedAt: string
  decidedAt: string | null
  decisionNote: string | null
}

export interface HoldingResponse {
  holdingCode: string
  batchCode: string
  method: string
  stockedAt: string
  expectedEndDate: string
  actualEndAt: string | null
  status: string
  boxed: number
  dead: number
  restocked: number
  maxRestock: number
  received: number
  allowRestock?: boolean
}

export type IFormFile = File

export interface InboxItem {
  id: number
  category: string | null
  title: string
  body: string
  link: string | null
  tone: string
  at: string
  read: boolean
}

export interface InboxPage {
  items: InboxItem[]
  hasMore: boolean
}

export interface InboxPulse {
  latestId: number
  unread: number
}

export interface InboxReadRequest {
  id: number | null
  upTo: number | null
}

export interface IncomingAssessmentResponse {
  sessionNo: string
  crabTag: string
  crabNumber: number
  status: string
  weightG: number | null
  carapaceLengthCm: number | null
  cIndex: number | null
  proposedSize: string | null
  proposedGrade: string | null
  holdReasons: string[]
  hasWhiteImage: boolean
  hasRedImage: boolean
  isDemo: boolean
  capturedAt: string | null
  reviewAction: string | null
  reviewedGrade: string | null
  roeAssessment: string | null
  reviewReason: string | null
  roeSign?: boolean | null
}

export interface IncomingAssessmentsResponse {
  current: IncomingAssessmentResponse | null
  reviewed: IncomingAssessmentResponse[]
}

export interface IncomingInspectionRequest {
  species: string
  sex?: string | null
  maturity?: string | null
  speciesOk?: boolean
  alive?: boolean
  healthy?: boolean
  twoClaws?: boolean
  foodSafe?: boolean
  weightG?: number | null
  tareWeightG?: number | null
  replacesInspectionId?: number | null
  rejectionDisposition?: string | null
  weightReadingToken?: string | null
  intakeEvidenceId?: number | null
  externalScaleReason?: string | null
  assessmentSessionNo?: string | null
  assessmentDecision?: string | null
  manualGrade?: string | null
  roeAssessment?: string | null
  assessmentReason?: string | null
  note?: string | null
}

export interface IncomingWeightResponse {
  weightG: number
  stationCode: string | null
  capturedAt: string
  isDemo: boolean
  crabNumber: number
  weightReadingToken: string
}

export interface IngestAccepted {
  status: string
  sessionNo?: string | null
  id?: number | null
}

export interface InspectionResponse {
  inspectionNo: string
  conclusion: string
  rejectReason: string | null
  crabCode: string | null
  weightG: number
  intakeEvidenceId?: number | null
  hasGradeAiWeight?: boolean
  crabInventoryStatus?: string | null
  slotCode?: string | null
  boxEvidenceId?: number | null
  intakeLatitude?: number | null
  intakeLongitude?: number | null
  intakeCrabDetected?: boolean | null
  intakeCapturedAt?: string | null
  receiptCompleted?: boolean
  weightSource?: string | null
  tareWeightG?: number | null
  replacesInspectionId?: number | null
  rejectionDisposition?: string | null
  inspectionId?: number
  externalScaleReason?: string | null
}

export interface IntakeExceptionResponse {
  exceptionId: number
  exceptionNo: string
  batchCode: string
  crabCode: string
  receiptNo: string
  receivedAt: string
  diedAt: string
  evidenceId: number
  reason: string
  reviewStatus: string
  reviewNote: string | null
  submittedBy: number
  submittedByName: string
  reviewedBy: number | null
  reviewedByName: string | null
  reviewedAt: string | null
  rowVersion: number
  createdAt: string
}

export interface InventoryEventResponse {
  eventType: string
  occurredAt: string
  slotCode: string | null
  weightG: number | null
  reason: string | null
  source: string
  evidenceId: number | null
}

export interface InvestorNotification {
  id: string
  type: string
  title: string
  body: string
  at: string
  batchCode: string
  canOpenPortfolio: boolean
  amount: number | null
}

export interface InvoiceResponse {
  invoiceNo: string
  trancheSeq: number | null
  amount: number
  sellerName: string
  buyerName: string
  status: string
  issuedAt: string
  deliveryFee?: number | null
}

export type JsonElement = unknown

export interface KycCheckResponse {
  id: number
  checkType: string
  result: string
  providerReference: string | null
  consentAt: string | null
  checkedAt: string
  failureReason: string | null
}

export interface KycHandoffClaimRequest {
  token: string
}

export interface KycHandoffCreatedResponse {
  id: number
  token: string
  expiresAt: string
}

export interface KycHandoffStatusResponse {
  id: number
  status: string
  expiresAt: string
  claimedAt: string | null
}

export interface KycStatusResponse {
  verificationStatus: string
  verifiedAt: string | null
  lastCheck: KycCheckResponse | null
  needsIdNumber: boolean
}

export interface LoginRequest {
  email: string
  password: string
}

export interface LotNameResponse {
  code: string
  title: string
}

export interface ManualCalibrationRequest {
  kind: string
  performedAt?: string | null
  errorG?: number | null
  note?: string | null
}

export interface MatchContributionOption {
  contributionId: number
  investorName: string
  amount: number
  reservedAt: string
  expiresAt: string
}

export interface MatchContributionRequest {
  contributionId?: number
  note: string
}

export interface MatchedContributionResponse {
  investorName: string
  amount: number
  confirmed: boolean
}

export interface MatchedOrderResponse {
  orderNo: string
  settlementId: number | null
}

export interface MatchOrderOption {
  orderNo: string
  totalAmount: number
  matchedAmount: number
}

export interface MatchOrderRequest {
  orderNo: string
}

export interface MeasurementValueResponse {
  metric: string
  value: number
  unit: string
  method: string
  confidence: number | null
  verificationStatus: string
  recordedAt: string
}

export interface MeasurementValuesRequest {
  weightG?: number | null
  carapaceLengthCm?: number | null
  carapaceWidthCm?: number | null
  edgeBandMm?: number | null
  expectedDecisionNo?: string | null
  expectedVersionNo?: number | null
}

export interface MeResponse {
  userId: number
  email: string
  fullName: string
  phone: string | null
  status: string
  roles: string[]
  operatorId: number | null
  customerProfileRequired?: boolean
  operatorOnboardingPending?: boolean
}

export interface MilestoneRequest {
  no?: number
  kind: string
  name: string
  pct?: number
  unlockCondition?: string | null
}

export interface MilestoneResponse {
  no: number
  kind: string
  name: string
  pct: number
  unlockCondition: string
  plannedAmount: number | null
}

export interface MoneyFigures {
  contributed: number
  disbursed: number
  heldInAccount: number
}

export interface MoneySummaryResponse {
  batchCode: string
  batch: MoneyFigures
  mine: MoneyFigures | null
  note: string
  salesReceived?: number
}

export interface MoveRequest {
  slotCode: string
  evidenceId?: number | null
  reason?: string | null
}

export interface NotificationPage {
  items: InvestorNotification[]
  page: number
  pageSize: number
  total: number
  asOf: string
}

export interface OfferRequest {
  specCode: string
  pricePerKg?: number
  conversionWeightG?: number | null
  offeredQuantity?: number | null
}

export interface OfferResponse {
  offerId: number
  specCode: string
  specName: string
  sizeCode: string
  gradeCode: string
  pricePerKg: number
  conversionWeightG: number
  offeredQuantity: number
  refMinPricePerKg?: number | null
  refMaxPricePerKg?: number | null
  refMapePct?: number | null
}

export interface OpenSessionRequest {
  crabCode?: string | null
  batchCode?: string | null
  gradeAiPrefix?: string | null
  crabNumber?: number | null
  stationCode?: string | null
  procedure?: string
}

export interface OpenSessionResponse {
  sessionNo: string
  crabTag: string
  openedAt: string
  batchCode: string
  bindingVersion?: number
}

export interface OperatorDashboardResponse {
  from: string
  to: string
  asOf: string
  farmName: string
  selectedBatchCode: string | null
  batches: FarmDashboardBatch[]
  aliveCount: number
  openAlerts: number
  pendingCaptureRequests: number
  logsDueToday: number
  ordersToPack: number
  ordersToShip: number
  environmentByDay: EnvironmentDay[]
  recentLogs: DashboardLog[]
}

export interface OperatorDecisionRequest {
  reason: string
  taxIdentifierMismatch?: boolean
  sections?: string[] | null
}

export interface OperatorEvidenceItem {
  id: number
  batchCode: string
  slotCode: string | null
  mediaType: string
  reviewStatus: string
  riskScore: number | null
  capturedAt: string | null
  receivedAt: string
  latitude: number | null
  longitude: number | null
  explanation: string | null
  explainedAt: string | null
  latestReview: OperatorEvidenceReview | null
  canExplain: boolean
  canReplace: boolean
  replacesEvidenceId: number | null
  replacements: EvidenceReplacement[]
}

export interface OperatorEvidenceReview {
  verdict: string
  note: string | null
  reviewedAt: string
}

export interface OperatorFarmPhotoResponse {
  photoId: number
  createdAt: string
}

export interface OperatorMemberResponse {
  userId: number
  fullName: string
  email: string
  memberRole: string
  joinedAt: string
}

export interface OperatorOrderPage {
  items: PreorderResponse[]
  page: number
  pageSize: number
  total: number
  summary: OperatorOrderSummary
}

export interface OperatorOrderSummary {
  orderCount: number
  holdingCount: number
  holdingCrabs: number
  holdingValue: number
}

export interface OperatorProfileRequest {
  legalName: string
  taxCode: string
  businessRegNo?: string | null
  farmAddress: string
  farmLatitude?: number | null
  farmLongitude?: number | null
  partyType?: string | null
}

export interface OperatorResponse {
  operatorId: number
  legalName: string
  taxCode: string
  businessRegNo: string | null
  farmAddress: string
  status: string
  submittedAt: string | null
  memberRole: string
  canEdit: boolean
  canSubmit: boolean
  suspensionReason?: string | null
  appealReason?: string | null
  appealedAt?: string | null
  rejectionReason?: string | null
  hasFarmPhoto?: boolean
  farmLatitude?: number | null
  farmLongitude?: number | null
  farmPhotos?: OperatorFarmPhotoResponse[] | null
  rejectedSections?: string[] | null
}

export interface OperatorRestrictionItem {
  restrictionId: number
  operatorId: number
  batchCode: string
  poNo: string
  status: string
  faultCategory: string
  reason: string
  evidenceId: number | null
  decidedBy: number
  decidedAt: string
  reviewedBy: number | null
  reviewedAt: string | null
  reviewNote: string | null
}

export interface OperatorRestrictionReviewRequest {
  decision: string
  reason: string
}

export interface OrderDeliveriesResponse {
  orderNo: string
  status: string
  depositAmount: number
  depositApplied: number
  traceCode: string | null
  shipments: ShipmentResponse[]
  invoices: InvoiceResponse[]
  returnWindowEndsAt: string | null
  outsideRadius?: boolean
  deliveryTerms?: string | null
  deliveryFeeTotal?: number | null
  batchHasNoStock?: boolean
  refundPending?: number
  refundPaid?: number
  wrongDepositReceived?: number
  cancelRequested?: boolean
}

export interface OrderRatingResponse {
  orderNo: string
  stars: number
  comment: string | null
  createdAt: string
}

export interface OrderTraceResponse {
  traceCode: string
  batchCode: string
  batchTitle: string
  crabType: string
  farmName: string
  sourceLots: TraceSourceLot[]
  lines: TraceLine[]
  deliveries: string[]
  standardNote: string
}

export interface OverdueCrabReturnResponse {
  shipmentNo: string
  orderNo: string
  batchCode: string
  farmName: string
  crabs: number
  hasPhoto: boolean
  dueAt: string
}

export interface OverviewCost {
  category: string
  planned: number
  actual: number
}

export interface OverviewFunding {
  openedAt: string | null
  closedAt: string | null
  target: number
  raised: number
  shares: OverviewShare[]
}

export interface OverviewGrade {
  name: string
  below: boolean
  crabs: number
  kg: number
}

export interface OverviewRaising {
  stockedAt: string | null
  harvestedAt: string | null
  crabs: number
  alive: number
  dead: number
  logDays: number
  feedKg: number
  avgInG: number | null
  avgOutG: number | null
  lost?: number
}

export interface OverviewRevenue {
  source: string
  amount: number
}

export interface OverviewSale {
  kind: string
  mine: boolean
  orderNo: string | null
  status: string
  crabs: number
  kg: number
  amount: number
  delivered: boolean
  placedAt: string
  deliveredAt: string | null
}

export interface OverviewShare {
  ratio: number
  mine: boolean
}

export interface OverviewSourcing {
  orderedOn: string
  receivedAt: string | null
  origin: string | null
  orderedCrabs: number
  acceptedCrabs: number
  rejectedCrabs: number
  acceptedKg: number
}

export interface PagedResultOfAdminBatchResponse {
  items: AdminBatchResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfAdminHarvestIncident {
  items: AdminHarvestIncident[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfAdminKycResponse {
  items: AdminKycResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfAdminOperatorResponse {
  items: AdminOperatorResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfAdminUserResponse {
  items: AdminUserResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfAlertResponse {
  items: AlertResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfBatchResponse {
  items: BatchResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfBoxRackResponse {
  items: BoxRackResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfCaptureRequestResponse {
  items: CaptureRequestResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfContractSummary {
  items: ContractSummary[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfDeviceImageResponse {
  items: DeviceImageResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfExploreBatchResponse {
  items: ExploreBatchResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfHoldingExtensionResponse {
  items: HoldingExtensionResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfIntakeExceptionResponse {
  items: IntakeExceptionResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfOperatorEvidenceItem {
  items: OperatorEvidenceItem[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfPartySummaryResponse {
  items: PartySummaryResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfProductionBatchResponse {
  items: ProductionBatchResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfProductionLogResponse {
  items: ProductionLogResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfReviewEvidenceSummary {
  items: ReviewEvidenceSummary[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfSessionResponse {
  items: SessionResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfSettlementSummary {
  items: SettlementSummary[]
  page: number
  pageSize: number
  total: number
}

export interface PagedResultOfUnmatchedTransactionResponse {
  items: UnmatchedTransactionResponse[]
  page: number
  pageSize: number
  total: number
}

export interface PairingCodeIssuedResponse {
  device: DeviceResponse
  pairingCode: string
  expiresAt: string
}

export interface PairRailCameraRequest {
  rackCode: string
  pairingCode: string
}

export interface ParameterChangeRequest {
  key: string
  value?: number
  effectiveFrom?: string
  note?: string | null
}

export interface ParameterValueResponse {
  key: string
  label: string
  value: number
  effectiveFrom: string
  note: string | null
}

export interface PartnerRoleResponse {
  roleType: string
  status: string
  validFrom: string
  validTo: string | null
  note: string | null
}

export interface PartyAccountResponse {
  userId: number
  email: string
  fullName: string
  phone: string | null
  status: string
  roles: string[]
  investorVerification: string | null
  ekycResult: string | null
  ekycCheckedAt: string | null
  ekycFailureReason: string | null
}

export interface PartyDecisionRequest {
  reason?: string | null
  sections?: string[] | null
}

export interface PartyDocumentResponse {
  documentId: number
  docType: string
  contentType: string
  note: string | null
  uploadedAt: string
}

export interface PartyDossierResponse {
  accounts: PartyAccountResponse[]
  documents: PartyDocumentResponse[]
  operator?: AdminOperatorResponse | null
}

export interface PartyRefResponse {
  partyId: number
  partyCode: string
  legalName: string
}

export interface PartyResponse {
  partyId: number
  partyCode: string
  legalName: string
  partyType: string
  registrationNo: string | null
  representative: string | null
  phone: string | null
  verificationStatus: string
  rejectReason: string | null
  isPlatform: boolean
  roles: PartnerRoleResponse[]
  sites: PartySiteResponse[]
  legalDossierVerified?: boolean
  canBuyWholesale?: boolean | null
}

export interface PartySiteResponse {
  siteId: number
  siteCode: string
  siteType: string
  name: string
  addressLine: string
  province: string | null
  latitude: number | null
  longitude: number | null
  contactName: string | null
  contactPhone: string | null
  isDefault: boolean
  status: string
  fullAddress: string
  deliveryPinConfirmed: boolean
}

export interface PartySummaryResponse {
  partyId: number
  partyCode: string
  legalName: string
  partyType: string
  verificationStatus: string
  activeRoles: string[]
  pendingRoles?: string[] | null
  phone?: string | null
}

export interface PayableAdjustmentResponse {
  adjustmentId: number
  adjustmentNo: string
  adjustmentKind: string
  amountVnd: number | null
  beforeDueDate: string | null
  afterDueDate: string | null
  reason: string
  reviewStatus: string
  reviewNote: string | null
  submittedBy: number
  submittedByName: string
  reviewedBy: number | null
  reviewedByName: string | null
  reviewedAt: string | null
  rowVersion: number
  createdAt: string
  documentId: number | null
  documentUrl: string | null
}

export interface PayableInspectionUnitResponse {
  inspectionNo: string
  conclusion: string
  rejectReason: string | null
  crabCode: string | null
  weightG: number
  tareWeightG: number | null
  weightSource: string | null
  replacesInspectionId: number | null
  inspectedAt: string
}

export interface PaymentAllocationItem {
  paymentId: number
  payableId: number
  payableNo: string
  receiptNo: string
  amountVnd: number
}

export interface PaymentInstructionPage {
  items: PaymentInstructionResponse[]
  page: number
  pageSize: number
  total: number
  summary: PaymentInstructionSummary
  statuses: StatusCount[]
}

export interface PaymentInstructionResponse {
  instructionId: number
  type: string
  amount: number
  status: string
  batchCode: string
  beneficiary: string | null
  contributionId: number | null
  orderId: number | null
  trancheId: number | null
  trancheNo: number | null
  settlementLineId: number | null
  note: string | null
  createdAt: string
  sentAt: string | null
  completedAt: string | null
}

export interface PaymentInstructionSummary {
  waitingCount: number
  waitingAmount: number
  failedCount: number
}

export interface PaymentMethodsResponse {
  vnPay: boolean
}

export interface PaymentRequestResponse {
  paymentRequestId: number
  purpose: string
  status: string
  batchCode: string
  referenceCode: string
  amount: number
  qrContent: string | null
  expiresAt: string
  providerName: string
  accountNo: string
  wrongAmountReceived?: number | null
}

export interface PayoutAccountRequest {
  bankCode: string
  accountNo: string
  accountHolderName: string
}

export interface PayoutAccountResponse {
  payoutAccountId: number
  bankCode: string
  accountNo: string
  accountHolderName: string
  nameMatchStatus: string
  status: string
  updatedAt: string
}

export interface PayoutProfileResponse {
  ownerType: string
  expectedHolderName: string
  account: PayoutAccountResponse | null
  recipientVerified?: boolean
  verificationMethod?: string
}

export interface PayoutStatus {
  status: string
  count: number
  amount: number
}

export interface PayoutWebhookResult {
  outcome: string
  instructionId: number | null
  instructionStatus: string | null
  transactionId: number | null
}

export interface PortfolioBatch {
  code: string
  title: string
  operatorName: string
  crabType: string
  status: string
  targetCapital: number
  raisedCapital: number
  minContribution: number
  cycleDays: number
  seedQuantity: number
  fundingDeadline: string | null
  stockedAt: string | null
  expectedHarvestDate: string | null
  dayOfCycle: number | null
  aliveCount: number | null
  openAlerts: number
}

export interface PortfolioContribution {
  id: number
  amount: number
  status: string
  reservedAt: string
  confirmedAt: string | null
  contractNo: string | null
  contractStatus: string | null
  fullySignedAt: string | null
}

export interface PortfolioDetail {
  position: PortfolioItem
  contributions: PortfolioContribution[]
  timeline: PortfolioTimelineEvent[]
  latestProduction: PortfolioProduction | null
  procurement?: PortfolioProcurementSummary | null
}

export interface PortfolioItem {
  batch: PortfolioBatch
  confirmedAmount: number
  capitalRatio: number | null
  capitalBasis: string
  lastConfirmedAt: string | null
  settlement: PortfolioSettlement | null
  offtake?: PortfolioOfftake | null
}

export interface PortfolioOfftake {
  crabs: number
  myCrabs: number
}

export interface PortfolioOverview {
  funding: OverviewFunding
  sourcing: OverviewSourcing | null
  raising: OverviewRaising
  grades: OverviewGrade[]
  ungraded: number
  sales: OverviewSale[]
  costs: OverviewCost[]
  revenue: OverviewRevenue[]
}

export interface PortfolioPage {
  items: PortfolioItem[]
  page: number
  pageSize: number
  total: number
  summary: PortfolioSummary
}

export interface PortfolioProcurementSummary {
  waitingFor: string | null
  caseStatus: string | null
  effectiveDeliveryDueAt: string | null
  expectedDeliveryDate: string | null
  publicMessage: string
  capitalCollected: number
  capitalRefunded: number
  capitalRemaining: number
  capitalRefundStatus: string
  depositCollected: number
  depositRefunded: number
  depositRemaining: number
  depositRefundStatus: string
}

export interface PortfolioProduction {
  logDate: string
  ph: number | null
  waterTempC: number | null
  salinityPpt: number | null
  feedKg: number | null
  source: string
  plausibilityFlag: string
  verifiedAt: string | null
}

export interface PortfolioSettlement {
  status: string
  capitalReturn: number
  profitShare: number
  taxWithheld: number
  netPayout: number
  inKindQtyKg: number
}

export interface PortfolioSummary {
  totalConfirmedAmount: number
  activeConfirmedAmount: number
  totalBatches: number
  activeBatches: number
  approvedNetPayout: number
}

export interface PortfolioTimelineEvent {
  type: string
  label: string
  at: string
}

export interface PreorderLineRequest {
  specCode: string
  mode: string
  qtyCrabs?: number | null
  qtyKg?: number | null
  minGrade?: string | null
}

export interface PreorderLineResponse {
  lineId: number
  specCode: string
  specName: string
  mode: string
  qtyCrabs: number | null
  qtyKg: number | null
  convertedCrabs: number
  pricePerKg: number
  conversionWeightG: number
  minGrade: string | null
  estimatedKg: number
  estimatedValue: number
}

export interface PreorderRequest {
  recipientName?: string | null
  recipientPhone?: string | null
  backupRecipientPhone?: string | null
  customerType?: string | null
  batchCode: string
  deliverySiteId?: number
  lines: PreorderLineRequest[]
  tranches?: TrancheRequest[] | null
  acceptFreshnessRisk?: boolean
}

export interface PreorderResponse {
  orderNo: string
  batchCode: string
  batchMode: string
  status: string
  estimatedValue: number
  depositRatePct: number
  depositAmount: number
  convertedCrabs: number
  placedAt: string
  holdExpiresAt: string | null
  depositedAt: string | null
  confirmedAt: string | null
  deliveryAddress: string
  deliveryDistanceKm: number | null
  lines: PreorderLineResponse[]
  tranches: TrancheResponse[]
  deposit: DepositPaymentResponse | null
  cancelReason: string | null
  outsideRadius?: boolean
  deliveryTerms?: string | null
  deliveryFeeTotal?: number | null
  recipientName?: string | null
  recipientPhone?: string | null
  backupRecipientPhone?: string | null
  deliveryBasis?: DeliveryBasis | null
  earliestDeliveryDate?: string | null
  batchTitle?: string | null
  isPrepaidResale?: boolean
  cancellationClosesAt?: string | null
  cancellationDepositLoss?: number | null
  resalePaymentStatus?: string | null
  wrongDepositReceived?: number | null
  isWholesale?: boolean
  unpaidDebt?: number | null
}

export interface ProcurementCaseDetailDto {
  summary: ProcurementCaseSummaryDto
  evaluation: ProcurementEvaluation
  termsHistory: ProcurementTermsHistoryItem[]
  restrictions: OperatorRestrictionItem[]
  reconciliationPreview: ProcurementReconciliationPreview | null
}

export interface ProcurementCaseRequest {
  kind: string
  reason: string
  version: number
  supplierId?: number | null
  pricePerKg?: number | null
  validUntil?: string | null
  evidenceId?: number | null
  acceptOverrun?: boolean
  extend?: boolean
  creditDays?: number | null
  replacementWindowHours?: number | null
  minWeightG?: number | null
  maxWeightG?: number | null
  idempotencyKey?: string | null
}

export interface ProcurementCaseSummaryDto {
  batchCode: string
  poNo: string
  procurementCaseStatus: string | null
  procurementCaseAt: string | null
  procurementReviewDueAt: string | null
  procurementEscalatedAt: string | null
  procurementCaseOwnerId: number | null
  procurementBlockedReason: string | null
  procurementRequest: string | null
  scheduleDueAt: string | null
  schedulingOverdueAt: string | null
  originalInitialDeliveryDueAt: string | null
  initialDeliveryDueAt: string | null
  extensionLimitAt: string | null
  firstDeliveryEvidenceAt: string | null
  caseVersion: number
  supplierChangedAt: string | null
  extensionApprovedAt: string | null
  farmRestricted: boolean
  waitingFor: string
  allowedActions: string[]
  blockedReasons: string[]
}

export interface ProcurementDecision {
  action: string
  version: number
  reason: string
  evidenceId?: number | null
  faultCategory?: string | null
  expectedReconciliationVersion?: number | null
  idempotencyKey?: string | null
}

export interface ProcurementEvaluation {
  serverNow: string
  scheduleDueAt: string | null
  schedulingOverdueAt: string | null
  originalInitialDeliveryDueAt: string | null
  effectiveDeliveryDueAt: string | null
  extensionLimitAt: string | null
  reviewDueAt: string | null
  escalateAt: string | null
  fallbackAt: string | null
  scheduleOverdue: boolean
  deliveryOverdue: boolean
  extensionUsed: boolean
  supplierChangeUsed: boolean
  caseStatus: string | null
  waitingFor: string
  allowedActions: string[]
  blockedReasons: string[]
  version: number
}

export interface ProcurementOrderRequest {
  supplierPartyId?: number
  orderedOn?: string
  agreedSpec?: string | null
  quantity?: number
  unitPrice?: number | null
  expectedDeliveryDate?: string | null
  creditDays?: number | null
  agreementRef?: string | null
  paymentTerms?: string | null
  minWeightG?: number | null
  maxWeightG?: number | null
  priceVarianceReason?: string | null
}

export interface ProcurementOrderResponse {
  poNo: string
  batchCode: string
  supplierPartyId: number
  supplierName: string
  orderedOn: string
  agreedSpec: string
  quantity: number
  unitPrice: number
  status: string
  receivedCount: number
  expectedDeliveryDate?: string | null
  creditDays?: number | null
  agreementRef?: string | null
  paymentTerms?: string | null
  plannedUnitPrice?: number | null
  priceVarianceReason?: string | null
  minWeightG?: number | null
  maxWeightG?: number | null
  isShortClosed?: boolean
  pendingCount?: number
  plannedPriceConvertedFromPerCrab?: boolean
  sourcingTermsVersion?: number
  termsVersionNo?: number | null
  replacementWindowHours?: number | null
  shortageStartedAt?: string | null
  replacementDueAt?: string | null
  shortageIncidentStatus?: string | null
  shortageIncidentNote?: string | null
  shortageCount?: number
  scheduledDate?: string | null
  scheduledSlotCode?: string | null
  scheduledSlotLabel?: string | null
  scheduleVersion?: number
  scheduleStatus?: string | null
  schedulePurpose?: string | null
  scheduledQcResponseStatus?: string | null
  scheduledQcUserId?: number | null
  scheduleSiteName?: string | null
  scheduleSiteAddress?: string | null
  scheduleIncidentNote?: string | null
  scheduleIncidentAt?: string | null
  availableToReceiveCount?: number
  lastOriginRegion?: string | null
  pendingScheduleDate?: string | null
  pendingScheduleSlotCode?: string | null
  pendingScheduleSlotLabel?: string | null
  pendingScheduleStatus?: string | null
  pendingScheduleExpiresAt?: string | null
  pendingScheduleReason?: string | null
  operatorRescheduleCount?: number
  scheduleArrivedAt?: string | null
  lateDeliveryDueAt?: string | null
  creationSource?: string | null
  scheduleConfirmedAt?: string | null
  scheduleResponseDueAt?: string | null
  scheduleAttemptNo?: number | null
  scheduleMaxAutoAttempts?: number | null
  scheduleWaitingReason?: string | null
  scheduleWaitingDetail?: string | null
  scheduleRoundKey?: string | null
  priceValidUntil?: string | null
  canReconfirmPrice?: boolean
  effectiveReplacementDueAt?: string | null
  isReplacementOverdue?: boolean
  acceptedCount?: number
  pendingQcCount?: number
  remainingToDeliverCount?: number
  isInitialDeliveryDateExpired?: boolean
  originalExpectedDeliveryDate?: string | null
  checkInAvailableFrom?: string | null
  scheduleExpiresAt?: string | null
  scheduleDueAt?: string | null
  initialDeliveryDueAt?: string | null
  extensionLimitAt?: string | null
  procurementCaseStatus?: string | null
  caseVersion?: number
  serverNow?: string | null
  originalInitialDeliveryDueAt?: string | null
  schedulingOverdueAt?: string | null
  firstDeliveryEvidenceAt?: string | null
  reviewDueAt?: string | null
  extensionUsed?: boolean
  supplierChangeUsed?: boolean
  waitingFor?: string | null
  allowedActions?: string[] | null
  blockedReasons?: string[] | null
  procurementRequest?: string | null
  farmRestricted?: boolean
}

export interface ProcurementReconciliationPreview {
  batchCode: string
  poNo: string
  reconciliationVersion: number
  canApproveRefunds: boolean
  totalCollectedA: number
  totalRefundedB: number
  totalInFlightC: number
  totalCanCreateMore: number
  obligations: ProcurementRefundObligationRow[]
  blockers: string[]
}

export interface ProcurementRefundObligationRow {
  obligationKind: string
  sourceRecordId: number
  beneficiaryUserId: number
  collectedA: number
  refundedConfirmedB: number
  inFlightC: number
  remainingToReceive: number
  canCreateMore: number
  hasVerifiedPayoutAccount: boolean
}

export interface ProcurementSupplementRequest {
  action: string
  reason: string
  version: number
  evidenceId?: number | null
  idempotencyKey?: string | null
}

export interface ProcurementTermsHistoryItem {
  termsVersionNo: number
  supplierPartyId: number
  supplierName: string
  unitPrice: number
  creditDays: number
  replacementWindowHours: number
  minWeightG: number | null
  maxWeightG: number | null
  priceValidUntil: string | null
  agreementDocId: number | null
  reason: string | null
  effectiveAt: string
  isActive: boolean
}

export interface ProductionBatchResponse {
  batchCode: string
  title: string
  crabType: string
  status: string
  cycleDays: number
  seedQuantity: number
  aliveCount: number
  dayOfCycle: number | null
  latestLog: ProductionLogResponse | null
  loggedToday: boolean
  canRecord: boolean
  businessDate: string
}

export interface ProductionLogPreviewResponse {
  batchCode: string
  logDate: string
  canRecord: boolean
  alreadyLogged: boolean
  existingLog: ProductionLogResponse | null
  plannedFeedKg: number | null
  feedPhase: string | null
  feedPlanNote: string | null
  ph: WaterMetricPreview
  waterTempC: WaterMetricPreview
  salinityPpt: WaterMetricPreview
}

export interface ProductionLogRequest {
  ph?: number | null
  waterTempC?: number | null
  salinityPpt?: number | null
  feedKg?: number | null
  feedMode?: string | null
  phReadingId?: number | null
  waterTempReadingId?: number | null
  salinityReadingId?: number | null
  note?: string | null
  logDate?: string | null
}

export interface ProductionLogResponse {
  id: number
  batchCode: string
  logDate: string
  ph: number | null
  waterTempC: number | null
  salinityPpt: number | null
  feedKg: number | null
  note: string | null
  source: string
  plausibilityFlag: string
  recordedBy: number | null
  createdAt: string
  thresholdVersion: number | null
  thresholdsApplied: ProductionThresholdResponse | null
}

export interface ProductionThresholdRequest {
  expectedVersionNo: number
  phMin: number | null
  phMax: number | null
  waterTempMinC: number | null
  waterTempMaxC: number | null
  salinityMinPpt: number | null
  salinityMaxPpt: number | null
}

export interface ProductionThresholdResponse {
  id: number
  versionNo: number
  phMin: number
  phMax: number
  waterTempMinC: number
  waterTempMaxC: number
  salinityMinPpt: number
  salinityMaxPpt: number
  createdBy: number
  createdAt: string
}

export interface ProductionThresholdState {
  businessDate: string
  canConfigure: boolean
  canRecord: boolean
  current: ProductionThresholdResponse | null
}

export interface ProposeDecisionRequest {
  kind: string
  proposal: string
  votingHours?: number
  incidentAlertId?: number | null
  incidentEvidenceId?: number | null
  idempotencyKey?: string | null
}

export interface ProposeSettlementRequest {
  feedbackDays?: number
}

export interface PublicFarmProfile {
  id: string
  name: string
  commune: string | null
  district: string | null
  province: string | null
  latitude: number | null
  longitude: number | null
  photoUrl: string | null
  rackCount: number | null
  boxCount: number | null
  liveCrabCount: number | null
  completedBatchCount: number | null
  ratingAverage: number | null
  ratingCount: number | null
  ownerName?: string | null
  deliveredKg?: number | null
  ownerPhotoUrl?: string | null
  address?: string | null
}

export interface PublishCapitalPolicyRequest {
  crabType: string
  minViableRatioMinPct?: number
  minViableRatioDefaultPct?: number
  minViableRatioMaxPct?: number
  opsM1SharePct?: number
  allowDirectSupplierPayout?: boolean
  allowCreditReimbursePayout?: boolean
  maxSourcingLots?: number
  feedPctDefaultPerDay?: number
  feedPctHardCapPerDay?: number
  feedUnitPriceRefVnd?: number
  feedUnitPriceHardMaxVnd?: number
  utilitiesRateDefaultVnd?: number
  utilitiesRateHardMaxVnd?: number
  effectiveFrom?: string | null
}

export interface QcInspectorResponse {
  userId: number
  fullName: string
  email: string
  partyCode: string | null
  grantedAt: string
  approvedCount: number
  acceptedClaimCount: number
}

export interface QcProfileSummary {
  grantedAt: string
  pendingTasksCount: number
  incomingInspectedCrabsCount: number
  approvedCrabsCount: number
  acceptedClaimsCount: number
  completedSiteVisitsCount: number
}

export interface QcRegionItemResponse {
  qcInspectorRegionId: number
  provinceCode: string
  provinceName: string
  approvalStatus: string
  submittedAt: string
  reviewedAt?: string | null
  reviewNote?: string | null
}

export interface QcRegionsSelfResponse {
  qcUserId: number
  items: QcRegionItemResponse[]
  catalog: VnProvinceInfo[]
}

export interface QcScheduleAttention {
  kind: string
  level: string
  batchCode: string
  message: string
  eligibleAt: string | null
  openedAt: string | null
  siteName: string | null
  assignmentId: number | null
  assignmentKind: string | null
  qcName: string | null
  responseDueAt: string | null
  roundKey: string | null
  targetCode: string | null
  allowedActions: string[]
}

export interface QcScheduleCheckInResponse {
  assignmentId: number
  poNo: string
  arrivedAt: string
}

export interface QcScheduleDetail {
  item: QcScheduleItem
  history: QcScheduleItem[]
  visit: AdminVisitResponse | null
}

export interface QcScheduleItem {
  assignmentId: number
  batchCode: string
  kind: string
  purpose: string | null
  targetType: string
  targetCode: string | null
  state: string
  scheduledDate: string | null
  slotCode: string | null
  slotLabel: string | null
  startsAt: string | null
  endsAt: string | null
  siteName: string | null
  siteAddress: string | null
  qcUserId: number
  qcName: string
  status: string
  responseStatus: string | null
  responseDueAt: string | null
  respondedAt: string | null
  attemptNo: number | null
  source: string | null
  assignedAt: string
  completedAt: string | null
  reason: string | null
  roundKey: string | null
  reportNo: string | null
}

export interface QcScheduleRespondResponse {
  assignmentId: number
  poNo: string
  decision: string
  scheduleVersion: number
  scheduleStatus: string
}

export interface QcScheduleResponse {
  from: string
  to: string
  autoAssignOn: boolean
  totals: QcScheduleTotals
  attention: QcScheduleAttention[]
  items: QcScheduleItem[]
  page: number
  pageSize: number
  total: number
}

export interface QcScheduleSlotOptionResponse {
  slotCode: string
  label: string
  available: boolean
  unavailableReason?: string | null
}

export interface QcScheduleTotals {
  total: number
  pending: number
  accepted: number
  inProgress: number
  overdue: number
  noSlot: number
  proposed: number
  completed: number
  anomaly: number
}

export interface QcTaskLocationResponse {
  siteName: string | null
  siteType: string | null
  address: string | null
  latitude: number | null
  longitude: number | null
  contactName: string | null
  contactPhone: string | null
}

export interface QcTaskResponse {
  assignmentId: number
  kind: string
  batchCode: string
  targetType: string
  targetId: number
  assignedAt: string
  location?: QcTaskLocationResponse | null
  poNo?: string | null
  receiptNo?: string | null
  scheduledDate?: string | null
  scheduledSlotCode?: string | null
  scheduledSlotLabel?: string | null
  scheduleVersion?: number | null
  schedulePurpose?: string | null
  responseStatus?: string | null
  expectedCount?: number | null
  supplierName?: string | null
  inspectionMode?: string | null
  arrivedAt?: string | null
  previousScheduledDate?: string | null
  previousScheduledSlotLabel?: string | null
  rescheduleReason?: string | null
  expiresAt?: string | null
  responseDueAt?: string | null
  attemptNo?: number | null
  maxAutoAttempts?: number | null
  checkInAvailableFrom?: string | null
  scheduleExpiresAt?: string | null
  requiredBoxCodes?: string[] | null
  recheckBoxCodes?: string[] | null
  slotStartsAt?: string | null
  slotEndsAt?: string | null
  canRespond?: boolean | null
  canWithdraw?: boolean | null
  canSubmit?: boolean | null
  lateReasonRequired?: boolean | null
  blockedReason?: string | null
  canDecline?: boolean | null
  eligibleLiveBoxCount?: number | null
}

export interface RailCameraLayoutDto {
  rackCode: string
  tiers: number
  columns: number
  boxMap: string[][]
}

export interface RateOrderRequest {
  stars?: number
  comment?: string | null
}

export interface ReadinessCondition {
  no: number
  code: string
  description: string
  met: boolean
  pending: number
}

export interface ReceiptCancelRequest {
  reason?: string | null
}

export interface ReceiptLineRequest {
  grossKg?: number | null
  tareKg?: number | null
  lineId?: number
  receivedCrabs?: number
  receivedKg?: number
  acceptedCrabs?: number
  acceptedKg?: number
}

export interface ReceiptRequest {
  lines: ReceiptLineRequest[]
  rejectedCrabCodes?: string[] | null
  missingCrabCodes?: string[] | null
  discrepancyReason?: string | null
}

export interface ReconcileSeedRecoveryRequest {
  providerTransactionId?: number | null
  authorizedOffsetVnd?: number | null
  note?: string | null
}

export interface RefundedTransactionResponse {
  instructionId: number
  amount: number
}

export interface RefundTransactionRequest {
  note: string
}

export interface RefuseDeliveryRequest {
  reason: string
}

export interface RegisterDeviceRequest {
  deviceCode: string
  deviceType: string
  operatorId?: number | null
  slotCode?: string | null
  rackCode?: string | null
  hardwareTiers?: number | null
  hardwareColumns?: number | null
  batchCode?: string | null
  siteId?: number | null
  source?: string
  calibrationPeriodDays?: number | null
  cameraHeightMm?: number | null
}

export interface RegisterRequest {
  email: string
  password: string
  fullName: string
  phone: string
  role?: SelfRegisterRole
  partyType?: string
  legalName?: string | null
  registrationNo?: string | null
  customerType?: string | null
}

export interface RejectBatchRequest {
  reason?: string | null
  issues?: BatchReviewIssue[] | null
}

export interface RelatedPartyRequest {
  fullName: string
  relation: string
  idNumber: string
  linkedPartyCode?: string | null
}

export interface RelatedPartyResponse {
  relatedPartyId: number
  fullName: string
  relation: string
  idNumberLast4: string
  linkedPartyCode: string | null
}

export interface RemeasureSessionRequest {
  stationCode: string
}

export interface RemoteIntakeCrabRequest {
  species: string
  sex?: string | null
  maturity?: string | null
  speciesOk?: boolean
  alive?: boolean
  healthy?: boolean
  twoClaws?: boolean
  foodSafe?: boolean
  weightG?: number | null
  tareWeightG?: number | null
  weightReadingToken?: string | null
  intakeEvidenceId?: number | null
  slotCode?: string | null
  boxEvidenceId?: number | null
  deviceImageId?: number | null
  replacesCrabCode?: string | null
  note?: string | null
}

export interface RemoteIntakeQuotaResponse {
  eligible: boolean
  blockedReason: string | null
  fundedQuantity: number
  minOnSiteRequired: number
  onSiteAccepted: number
  minOnSitePct: number
  maxPerReceipt: number
  batchRemoteCap: number
  remoteUsed: number
  remoteRemaining: number
  slaHours: number
}

export interface RemoteReceiptReviewRequest {
  decision: string
  note?: string | null
  slotCodes?: string[] | null
}

export interface RemoveBoxesRequest {
  slotIds: number[]
  expectedLayoutVersion?: string | null
}

export interface RemoveBoxesResponse {
  removed: number
  layoutVersion: string
}

export interface RemunerationTierRequest {
  survivalFromPct?: number
  survivalToPct?: number
  ratePct?: number
}

export interface RemunerationTierResponse {
  tierNo: number
  survivalFromPct: number
  survivalToPct: number
  ratePct: number
}

export interface RenameRackRequest {
  rowCode: string
  rackNo?: number
  rackName?: string | null
  expectedLayoutVersion?: string | null
}

export interface ReplacementBatch {
  batchCode: string
  title: string
  distanceKm: number
  siteId: number
}

export interface ReplaceRulesRequest {
  rules: GradeRuleRequest[]
  nearThresholdPct?: number | null
  note?: string | null
}

export interface ReportScheduleIncidentRequest {
  incidentKind: string
  reason: string
  evidenceId?: number | null
}

export interface ResalePack {
  code: string
  trancheId: number
  seq: number
  batchCode: string
  title: string
  count: number
  kg: number
  original: number
  total: number
  earliestDispatchDate: string | null
}

export interface ResalePurchase {
  siteId: number
  acceptFreshnessRisk: boolean
  expectedTotal: number
  packages: ResaleSelection[] | null
}

export interface ResaleReceipt {
  orderNo: string
  status: string
  total: number
  address: string
  pendingRefund: number
  paidRefund: number
  payment: PaymentRequestResponse
  hasTranches: boolean
  sourceCode: string | null
}

export interface ResaleSelection {
  trancheId: number
  receiveAt: string | null
}

export interface ReserveContributionRequest {
  amount?: number
  pct?: number | null
}

export interface ResetPasswordRequest {
  token: string
  newPassword: string
}

export interface ResizeRackRequest {
  rowCode: string
  rackNo?: number
  tiersPerRack?: number
  columnsPerTier?: number
  rackName?: string | null
  autoNumber?: WizardAutoNumberRequest | null
  expectedLayoutVersion?: string | null
}

export interface ResolveAlertRequest {
  note: string
  decision?: string | null
}

export interface ResolveExcludedCrabsRequest {
  crabs: ExcludedCrabOutcome[]
}

export interface ResolveShortageIncidentRequest {
  decision: string
  reason: string
  lateDeliveryDueAt?: string | null
}

export interface ResolveSurplusCaseRequest {
  note: string
}

export interface RespondClaimRequest {
  accept?: boolean
  response: string
  refundKg?: number | null
}

export interface RespondQcScheduleRequest {
  decision: string
  scheduleVersion?: number
  reason?: string | null
}

export interface ReturnDecisionRequest {
  accept?: boolean
  decision: string
}

export interface ReviewDecision {
  id: number
  reviewerId: number
  reviewerName: string
  verdict: string
  note: string | null
  reviewedAt: string
}

export interface ReviewDetection {
  modelVersion: string
  crabDetected: boolean | null
  confidence: number | null
  bboxJson: string | null
  detectedAt: string
}

export interface ReviewerProfileSummary {
  grantedAt: string
  pendingFlaggedCount: number
  reviewedTotalCount: number
  passCount: number
  needMoreEvidenceCount: number
  failCount: number
}

export interface ReviewEvidenceDetail {
  evidence: ReviewEvidenceSummary
  source: string
  capturedAt: string | null
  latitude: number | null
  longitude: number | null
  sha256: string
  perceptualHash: string | null
  explanation: string | null
  explainedAt: string | null
  detections: ReviewDetection[]
  reviews: ReviewDecision[]
  canReview: boolean
  replacesEvidenceId: number | null
  replacements: EvidenceReplacement[]
}

export interface ReviewEvidenceSummary {
  id: number
  batchCode: string
  batchTitle: string
  farmName: string
  slotCode: string | null
  mediaType: string
  reviewStatus: string
  riskScore: number | null
  receivedAt: string
}

export interface ReviewIntakeExceptionRequest {
  decision: string
  note?: string | null
  rowVersion?: number | null
}

export interface ReviewPayableAdjustmentRequest {
  decision: string
  note?: string | null
  rowVersion?: number | null
}

export interface ReviewQcRegionsRequest {
  approve?: boolean
  provinceCodes?: string[] | null
  note?: string | null
}

export interface ReviewSupplierPaymentRequest {
  decision: string
  note?: string | null
  rowVersion?: number | null
}

export interface ReweighRequest {
  crabCode: string
  netG?: number
  source: string
  requestId?: string
}

export interface ReweighResult {
  crabCode: string
  netG: number
  measuredAt: string
  source: string
}

export interface RiskAcknowledgementResponse {
  riskDisclosureId: number
  versionCode: string
  acknowledgedAt: string
}

export interface RiskDisclosureResponse {
  riskDisclosureId: number
  versionCode: string
  effectiveFrom: string
  contentHash: string
  content: string
  acknowledgedAt: string | null
}

export interface RoleChangeRequest {
  roleType: string
  status: string
  note?: string | null
}

export interface RoleGrantResponse {
  roleCode: string
  grantedAt: string
}

export interface ScaleEvidenceUploadResponse {
  evidenceId: number
  sha256: string
  capturedAt: string
}

export interface ScheduleChangeRequest {
  proposedAt: string
  reason: string
}

export interface ScheduleProcurementOrderRequest {
  scheduledDate?: string
  scheduledSlotCode: string
  siteId?: number | null
  expectedScheduleVersion?: number | null
  reasonCode?: string | null
  reason?: string | null
  delayReason?: string | null
  idempotencyKey?: string | null
}

export interface ScheduleReplyRequest {
  version: string
  accept: boolean
  chosenAt?: string | null
}

export interface ScheduleSlotsResponse {
  date: string
  slots: QcScheduleSlotOptionResponse[]
  recommendedSlotCode: string | null
  replacementDueAt?: string | null
  priceValidUntil?: string | null
}

export interface SeedPlanSummaryResponse {
  quantityKg: number
  unitPriceVnd: number
  tolerancePct: number
}

export type SelfRegisterRole = "Customer" | "Investor" | "Operator"

export interface SellableCrab {
  crabCode: string
  specCode: string | null
  finalSize: string
  finalGrade: string
  isSubstandard: boolean
  weightG: number | null
  inventoryStatus: string
  fixedPricePerKg?: number | null
}

export interface SellingPermissionSummary {
  canOfftake: boolean
  canWholesale: boolean
  salesCloseAt: string | null
  blockedReason: string | null
  discountEndsAt?: string | null
  discountPct?: number | null
}

export interface SessionMeasurementsResponse {
  session: SessionResponse
  values: MeasurementValueResponse[]
  inferences: AiInferenceResponse[]
  decision: GradeDecisionResponse | null
}

export interface SessionResponse {
  sessionNo: string
  batchCode: string
  crabCode: string
  procedure: string
  stationCode: string | null
  status: string
  openedAt: string
  capturedAt: string | null
  receivedAt: string | null
  weightG: number | null
  tofMm: number | null
  cameraHeightMm: number | null
  hasWhiteImage: boolean
  hasRedImage: boolean
  failReason: string | null
  gradeAiTag?: string | null
  roeSign?: boolean | null
}

export interface SetQcRegionsRequest {
  provinces?: string[]
  note?: string | null
}

export interface SettlementBreakdown {
  mode: string
  basis: string
  preOrderRevenue: number
  invoicedSaleRevenue: number
  forfeitedDeposits: number
  finalOrderRevenue: number
  platformFeeRatePct: number
  platformFee: number
  standardCostDeductible: number
  actualCostTotal: number
  excludedFaultCost: number
  disbursedTotal: number
  undisbursedCost: number
  customerRefunds: number
  receivedCount: number
  deadCount: number
  survivalRatePct: number | null
  commissionPct: number | null
  commissionAmount: number
  supplierPayout: number
  isLiquidation: boolean
  collectedDeliveryFees?: number
  seedBudgetVnd?: number | null
  actualSeedObligationVnd?: number | null
  seedSavingsVnd?: number
  seedOverageVnd?: number
  baseStandardCostDeductible?: number | null
  seedRecoveryRequiredVnd?: number
  seedRecoveryOffsetVnd?: number
  seedRecoveryPaidVnd?: number
  seedRecoveryOutstandingVnd?: number
  reconciliationStatus?: string | null
  lostCount?: number
  lostFoundCount?: number
}

export interface SettlementCostDocument {
  description: string
  category: string
  reference: string
  incurredOn: string
  amount: number
}

export interface SettlementFeedbackRequest {
  content: string
}

export interface SettlementFeedbackResponse {
  feedbackId: number
  authorName: string
  content: string
  status: string
  response: string | null
  createdAt: string
  respondedAt: string | null
  isMine: boolean
}

export interface SettlementLineResponse {
  settlementLineId: number
  investorId: number
  investorName: string
  capitalReturn: number
  profitShare: number
  taxWithheld: number
  netPayout: number
  isMine: boolean
  payoutStatus: string | null
  debtOffset?: number
  distributionOffset?: number
  inKindKg?: number
}

export interface SettlementPlannedCost {
  description: string
  category: string
  amount: number
}

export interface SettlementPurchaseSource {
  poNo: string
  acceptedWeightG: number
  unitPrice: number
  amount?: number
}

export interface SettlementReadinessResponse {
  batchCode: string
  batchStatus: string
  ready: boolean
  conditions: ReadinessCondition[]
  unpaidDebts?: UnpaidDebtSummary | null
}

export interface SettlementResponse {
  settlementId: number
  batchCode: string
  batchTitle: string
  operatorName: string
  batchStatus: string
  status: string
  revisionNo: number
  orderRevenue: number
  forfeitedDeposits: number
  complaintRefunds: number
  actualRevenue: number
  lockedStandardCost: number
  revenuePool: number
  operatorSharePct: number
  operatorRemuneration: number
  distributable: number
  depreciationAmount: number
  taxTotal: number
  uncoveredLoss: number
  reconciliationDifference: number
  totalCapital: number
  totalNetPayout: number
  investorCount: number
  proposedAt: string | null
  feedbackDeadline: string | null
  approvedAt: string | null
  createdAt: string
  updatedAt: string
  lines: SettlementLineResponse[]
  feedback: SettlementFeedbackResponse[]
  taxNotice: string
  auditAnchors: AuditAnchorResponse[]
  breakdown: SettlementBreakdown
}

export interface SettlementRevenueSource {
  sourceType: string
  orderNo: string
  amount: number
  recordedAt: string
  debtCollected?: boolean
  debtOffset?: boolean
}

export interface SettlementSourcesResponse {
  plannedQuantity: number
  fundedQuantity: number
  unitCost: number | null
  plannedCosts: SettlementPlannedCost[]
  documentedCosts: SettlementCostDocument[]
  revenue: SettlementRevenueSource[]
  purchases: SettlementPurchaseSource[]
}

export interface SettlementSummary {
  settlementId: number
  batchCode: string
  batchTitle: string
  status: string
  revisionNo: number
  revenuePool: number
  myNetPayout: number | null
  feedbackDeadline: string | null
  feedbackOpen: boolean
  openFeedback: number
}

export interface ShipmentLineResponse {
  lineId: number
  specCode: string
  pricePerKg: number
  dispatchedCrabs: number | null
  dispatchedKg: number | null
  receivedCrabs: number | null
  receivedKg: number | null
  acceptedCrabs: number | null
  acceptedKg: number | null
  rejectedCrabs: number | null
  transportLossKg: number | null
  goodsValue: number | null
  committedKg?: number | null
  committedCrabs?: number | null
  dispatchWeight?: DispatchWeightRange | null
}

export interface ShipmentReplyRequest {
  agree?: boolean
  cancel?: boolean
  note?: string | null
  submittedAt: string | null
}

export interface ShipmentResponse {
  shipmentNo: string
  orderNo: string
  trancheSeq: number
  status: string
  scheduledAt: string
  dispatchedAt: string | null
  deliveredAt: string | null
  returnWindowEndsAt: string | null
  transportCondition: string | null
  lines: ShipmentLineResponse[]
  acceptance: AcceptanceResponse | null
  balance: BalancePaymentResponse | null
  traceCode: string | null
  reviews?: ShipmentReviewDto[] | null
  unresolvedCrabCodes?: string[] | null
  transportLossAlertPct?: number
  arrivedAt?: string | null
  depositShare?: number | null
  hasArrivalPhoto?: boolean
  hasReturnPhoto?: boolean
  returnConfirmBy?: string | null
  buyerForfeited?: boolean
}

export interface ShipmentReviewDto {
  stage: string
  status: string
  submittedAt: string
  replyAt: string | null
  replyNote: string | null
  shortagePct: number | null
  supportAmount: number
  refundDeposit: number
  receipt: BuyerReceiptRequest | null
  dispatch: DispatchRequest | null
  replyDueAt?: string | null
  autoReplied?: boolean
  repliedByAdmin?: boolean
}

export interface ShipmentWeightReport {
  shipmentNo: string
  orderNo: string
  dispatchedAt: string | null
  receiptAt: string | null
  lines: ShipmentLineResponse[]
  crabs: WeighedCrab[]
  reweighs: ReweighResult[]
}

export interface ShortageRespondRequest {
  action: string
  version?: number
  note?: string | null
  idempotencyKey?: string | null
}

export interface ShortageResponseDto {
  shortageId: number
  batchCode: string
  orderNo: string
  trancheId: number
  trancheSeq: number
  lineId: number
  specCode: string
  specName: string
  version: number
  orderedCrabs: number
  allocatedCrabs: number
  missingCrabs: number
  estimatedRefundAccept: number
  estimatedRefundCancel: number
  status: string
  issuedAt: string
  expiresAt: string
  respondedAt: string | null
  note: string | null
  refundAmount: number
  refundInstructionId: number | null
}

export interface SimulatePaymentRequest {
  referenceCode: string
  amount?: number | null
}

export interface SiteRefResponse {
  siteId: number
  siteCode: string
  name: string
  addressLine: string
  latitude: number | null
  longitude: number | null
}

export interface SiteRequest {
  siteCode?: string | null
  siteType: string
  name: string
  addressLine: string
  province?: string | null
  latitude?: number | null
  longitude?: number | null
  contactName?: string | null
  contactPhone?: string | null
  isDefault?: boolean
  deliveryPinConfirmed?: boolean | null
}

export interface SiteVisitDecisionRequest {
  decision: string
  reason?: string | null
  declineScope?: string | null
  scheduleVersion: number | null
}

export interface SiteVisitDecisionResponse {
  assignmentId: number
  batchCode: string
  status: string
  responseStatus: string
  respondedAt: string | null
  scheduledDate: string
  scheduledSlotCode: string
  scheduledSlotLabel: string
  scheduleVersion: number
}

export interface SiteVisitReportResponse {
  reportNo: string
  batchCode: string
  qcUserId: number
  visitedAt: string
  latitude: number
  longitude: number
  distanceToFarmM: number | null
  boxCodes: string[]
  crabsSeen: number
  findings: string
  visitPurpose?: string
  visitOutcome?: string
  goodsReceiptId?: number | null
  missingBoxCodes?: string[] | null
  lateReason?: string | null
}

export interface SourcingConfirmPreviewResponse {
  termsVersion: number
  sourcingTermsVersion: number
  supplierPartyId: number | null
  supplierName: string | null
  supplierVerificationStatus: string | null
  fundedQuantity: number
  inputWeightBracketId: string | null
  minWeightG: number | null
  maxWeightG: number | null
  representativeWeightG: number | null
  pricePerKgVnd: number
  estimatedWeightKg: number
  seedBudgetVnd: number
  replacementWindowHours: number
  creditDays: number
  expectedDeliveryDate: string | null
  priceValidUntil: string | null
  canConfirm: boolean
  blockedReason: string | null
  existingPoNo: string | null
  receivingSiteId?: number | null
  receivingSiteName?: string | null
  receivingSiteAddress?: string | null
  availableSlots?: QcScheduleSlotOptionResponse[] | null
  recommendedSlotCode?: string | null
  canConfirmDeliverySchedule?: boolean
  canReconfirmPrice?: boolean
  existingPoStatus?: string | null
  scheduleVersion?: number
  scheduleStatus?: string | null
  waitingReason?: string | null
  waitingDetail?: string | null
  responseDueAt?: string | null
  attemptNo?: number | null
  maxAutoAttempts?: number | null
  regionFilterEnabled?: boolean
  siteProvinceCode?: string | null
  siteProvinceName?: string | null
  isInitialDeliveryDateExpired?: boolean
  canRecoverExpiredSchedule?: boolean
  scheduleRecoveryRequiresAdmin?: boolean
  originalExpectedDeliveryDate?: string | null
  scheduleDueAt?: string | null
  initialDeliveryDueAt?: string | null
  scheduleOverdue?: boolean
  serverNow?: string | null
  originalInitialDeliveryDueAt?: string | null
  extensionLimitAt?: string | null
  schedulingOverdueAt?: string | null
  reviewDueAt?: string | null
  extensionUsed?: boolean
  supplierChangeUsed?: boolean
  procurementCaseStatus?: string | null
  waitingFor?: string | null
  allowedActions?: string[] | null
  blockedReasons?: string[] | null
  caseVersion?: number
  seedWeightTolerancePct?: number | null
}

export interface SourcingPlanRequest {
  supplierPartyId?: number | null
  supplierName: string
  supplierPhone: string
  inputWeightBracketId: string
  plannedQuantity?: number
  unitPricePerKg?: number
  expectedOffsetDays?: number
  payoutMode: string
  note?: string | null
}

export interface SourcingPlanResponse {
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
  payoutMode: string
  note: string | null
}

export interface SpecAvailability {
  specCode: string
  specName: string
  pricePerKg: number
  conversionWeightG: number
  offeredQuantity: number
  committed: number
  remaining: number
}

export interface SpecCount {
  specCode: string
  size: string
  grade: string
  count: number
}

export interface SpecResponse {
  specId: number
  specCode: string
  crabType: string
  sizeCode: string
  gradeCode: string
  liveCondition: string
  name: string
  refMinPricePerKg?: number | null
  refMaxPricePerKg?: number | null
  refMapePct?: number | null
  weightFromG?: number | null
  weightToG?: number | null
  weightBoundary?: string | null
  conversionWeightG?: number | null
}

export interface SplitTranchesRequest {
  tranches: TrancheRequest[]
}

export interface StartHarvestRequest {
  reasonCode?: string | null
  reasonNote?: string | null
  evidenceId?: number | null
}

export interface StationGrantChange {
  enabled: boolean
}

export interface StationRuntimeResponse {
  receivedAt: string | null
  state: StationRuntimeState | null
  fresh: boolean
}

export interface StationRuntimeState {
  intakeReadyForNext?: boolean
  intakeLoadPresent?: boolean
  workId?: string | null
  finalIntakeReadingId?: string | null
  finalIntakeWeightG?: number | null
  hardwareOnline?: boolean
  connectionType?: string | null
  networkInterface?: string | null
  networkIp?: string | null
  networkSsid?: string | null
  busy?: boolean
  doorClosed?: boolean | null
  buttonPressed?: boolean | null
  calibrationValid?: boolean
  crabTag?: string | null
  sessionNo?: string | null
  phase: string
  note?: string | null
  rgb?: string | null
  blinking?: boolean
  whiteOn?: boolean
  redOn?: boolean
  weightG?: number | null
  instantG?: number | null
  rawSpreadG?: number | null
  filteredSpreadG?: number | null
  sampleCount?: number | null
  outlierCount?: number | null
  scaleStable?: boolean | null
  scaleReason?: string | null
  tofMm?: number | null
  cameraStatus?: string | null
  runId?: string | null
  runStatus?: string | null
  step?: string | null
  completed: string[]
  sensorError?: string | null
  webStartReady?: boolean
  startOutcome?: StationStartOutcome | null
  wifiConfigReady?: boolean
  wifiOutcome?: WifiOutcome | null
}

export interface StationStartOutcome {
  id: number
  accepted: boolean
  message: string | null
}

export interface StationStartStatus {
  id: number
  status: string
  expiresAt: string
  message: string | null
}

export interface StationWorkChange {
  expectedId: string | null
  mode: string | null
  reference: string | null
}

export interface StatusCount {
  status: string
  count: number
}

export interface SubmitBatchRequest {
  termsVersion?: number | null
  supplierTermsConfirmed?: boolean | null
  contractReadVersion?: string | null
}

export interface SubmitRemoteReceiptRequest {
  confirmedDeliveredCount?: number | null
  shortDeliveryReason?: string | null
  expectedSubmissionVersion?: number | null
}

export interface SupplierAccountResponse {
  partyId: number
  supplierName: string
  representative: string | null
  verified: SupplierAccountView | null
  proposed: SupplierAccountView | null
}

export interface SupplierAccountReviewRequest {
  payoutAccountId?: number
  note?: string | null
}

export interface SupplierAccountView {
  payoutAccountId: number
  bankCode: string
  accountNo: string
  accountHolderName: string
  state: string
  nameMatches: boolean
  reviewNote: string | null
  updatedAt: string
}

export interface SupplierDocumentResponse {
  documentId: number
  docKind: string
  contentType: string
  fileSizeBytes: number
  note: string | null
  uploadedAt: string
  uploadedByName: string
  fileUrl: string
}

export interface SupplierPayableDetailResponse {
  summary: SupplierPayableSummaryResponse
  priceVarianceReason: string | null
  verificationDisclaimer: string | null
  units: PayableInspectionUnitResponse[]
  payments: SupplierPaymentResponse[]
  adjustments: PayableAdjustmentResponse[]
  documents: SupplierDocumentResponse[]
  qcMinutesSnapshot?: string | null
}

export interface SupplierPayableGroupResponse {
  supplierPartyId: number
  supplierName: string
  receiptCount: number
  totalPrincipalVnd: number
  totalVerifiedPaidVnd: number
  totalPendingPaidVnd: number
  totalRemainingVnd: number
  overdueCount: number
  dueSoonCount: number
  payables: SupplierPayableSummaryResponse[]
  totalApprovedReductionVnd?: number
  totalNetPayableVnd?: number
  totalOverpaidVnd?: number
}

export interface SupplierPayableSummaryResponse {
  payableId: number
  payableNo: string
  batchCode: string
  poNo: string
  receiptNo: string
  lotCode: string
  supplierPartyId: number
  supplierName: string
  originRegion: string
  originNeedsReview: boolean
  acceptedCount: number
  acceptedWeightExactG: number
  unitPrice: number
  plannedUnitPrice: number | null
  principalAmountVnd: number
  approvedReductionVnd: number
  verifiedPaidVnd: number
  pendingPaidVnd: number
  remainingVnd: number
  reportableRemainingVnd: number
  creditDays: number
  completedAt: string
  originalDueDate: string | null
  effectiveDueDate: string | null
  status: string
  isOverdue: boolean
  isDueSoon: boolean
  hasHandoverDocs: boolean
  partnerReconciliationLabel: string
  supplierVerifiedHandover: boolean
  reconciliationFlag: string
  costActualId: number | null
  rowVersion: number
  agreementRef: string | null
  paymentTerms: string | null
  handoverRef: string | null
  netPayableVnd?: number
  overpaidVnd?: number
  isSettledByCreditNote?: boolean
  dueDateStatus?: string | null
  hasInternalQcMinutes?: boolean
  qcMinutesRef?: string | null
  hasSufficientIntakeEvidence?: boolean
}

export interface SupplierPaymentReportResponse {
  reportId: number
  paymentNo: string
  batchCode: string
  supplierPartyId: number
  supplierName: string
  amountVnd: number
  paidAt: string
  paymentMethod: string
  paymentReference: string | null
  proofKind: string
  proofLabel: string
  isOperatorAdvance: boolean
  reviewStatus: string
  reviewNote: string | null
  submittedBy: number
  submittedByName: string
  reviewedBy: number | null
  reviewedByName: string | null
  reviewedAt: string | null
  rowVersion: number
  createdAt: string
  documentId: number | null
  documentUrl: string | null
  note: string | null
  allocations: PaymentAllocationItem[]
}

export interface SupplierPaymentResponse {
  paymentId: number
  paymentNo: string
  amountVnd: number
  paidAt: string
  paymentMethod: string
  paymentReference: string | null
  proofKind: string
  proofLabel: string
  isOperatorAdvance: boolean
  reviewStatus: string
  reviewNote: string | null
  submittedBy: number
  submittedByName: string
  reviewedBy: number | null
  reviewedByName: string | null
  reviewedAt: string | null
  rowVersion: number
  createdAt: string
  documentId: number | null
  documentUrl: string | null
  note: string | null
  paymentReportId?: number | null
}

export interface SupplierPayoutPage {
  items: SupplierPayoutResponse[]
  page: number
  pageSize: number
  total: number
  waitingCount: number
}

export interface SupplierPayoutResponse {
  poNo: string | null
  batchCode: string
  batchTitle: string
  operatorName: string
  supplierPartyId: number | null
  supplierName: string | null
  status: string
  acceptedCount: number
  acceptedWeightKg: number
  netPayableVnd: number
  seedBudgetVnd: number
  amountVnd: number
  operatorOverageVnd: number
  underBudgetVnd: number
  intakeFinalizedAt: string | null
  dueAt: string | null
  isLate: boolean
  blockedReason: string | null
  bankCode: string | null
  accountNo: string | null
  accountHolderName: string | null
  instructionId: number | null
  paidAt: string | null
}

export interface SupplierRefResponse {
  partyId: number
  partyCode: string
  legalName: string
  phone: string | null
  verificationStatus: string
}

export interface SupplierTermsSummaryResponse {
  termsVersion: number
  supplierPartyId: number | null
  supplierName: string | null
  supplierVerificationStatus: string | null
  supplierRoleActive: boolean
  inputWeightBracketId: string | null
  inputMinWeightG: number | null
  inputMaxWeightG: number | null
  inputRepresentativeWeightG: number | null
  pricePerKgVnd: number | null
  plannedSeedBudgetVnd: number | null
  replacementWindowHours: number | null
  creditDays: number | null
  priceValidUntil: string | null
  agreementDocId: number | null
  agreementDocUrl: string | null
  agreementStatus: string | null
  agreementNote: string | null
  agreedAt: string | null
  verifiedAt: string | null
}

export interface SurplusAdminCaseResponse {
  batchCode: string
  batchTitle: string
  status: string
  caseStatus: string | null
  caseAt: string | null
  dueAt: string | null
  ownerId: number | null
  note: string | null
  decisionId: number | null
  unsoldApprovedCrabs: number
}

export interface SurvivalIncidentOption {
  kind: string
  id: number
  label: string
  at: string
}

export interface SurvivalStatusResponse {
  batchCode: string
  applies: boolean
  baseCount: number | null
  dead: number | null
  alive: number | null
  survivalPct: number | null
  thresholds: number[]
  passedThresholds: number[]
  nextThreshold: number | null
  openDecisionNo: string | null
  depleted: boolean
  canPropose: boolean
  proposeBlockedReason: string | null
  needsNewIncident: boolean
  incidents: SurvivalIncidentOption[]
  disbursementHold: string | null
}

export interface SurvivalVoteView {
  baseCount: number | null
  deadAtOpen: number | null
  deadLatest: number | null
  remainingDays: number | null
  disbursedCapital: number
  undisbursedCapital: number
  myCapital: number | null
  myWeightPct: number | null
}

export interface TaxCheckResponse {
  status: string
  simulated?: boolean
  registeredName?: string | null
  address?: string | null
  taxDepartment?: string | null
  registryStatus?: string | null
  active?: boolean | null
  nameMatches?: boolean | null
}

export interface TimelineAlert {
  type: string
  severity: string
  message: string
  status: string
  acknowledgedAt: string | null
  escalatedAt: string | null
}

export interface TimelineCrabEvent {
  eventType: string
  crabCode: string
  slotCode: string | null
  source: string
  reason: string | null
}

export interface TimelineDay {
  date: string
  items: TimelineItem[]
}

export interface TimelineEvidence {
  mediaType: string
  source: string
  slotCode: string | null
  reviewStatus: string
  fileUrl: string
}

export interface TimelineItem {
  id: string
  type: string
  sourceId: string
  businessDate: string
  occurredAt: string | null
  timeBasis: string
  productionLog?: TimelineLog | null
  slotEvent?: TimelineSlot | null
  evidence?: TimelineEvidence | null
  alert?: TimelineAlert | null
  crabEvent?: TimelineCrabEvent | null
}

export interface TimelineLog {
  ph: number | null
  waterTempC: number | null
  salinityPpt: number | null
  feedKg: number | null
  source: string
  plausibilityFlag: string
  note: string | null
}

export interface TimelinePage {
  batchCode: string
  timeZone: string
  groups: TimelineDay[]
  nextBefore: string | null
  hasMore: boolean
}

export interface TimelineSlot {
  eventType: string
  slotCode: string
  destinationSlotCode: string | null
  quantity: number
  note: string | null
}

export interface TraceLine {
  specCode: string
  specName: string
  crabs: number
}

export interface TraceSourceLot {
  originRegion: string | null
  harvestedOn: string | null
  species: string
  originNeedsReview?: boolean
}

export interface TrancheCancellationResponse {
  trancheId: number
  orderNo: string
  seq: number
  batchCode: string
  farmName: string
  customerName: string
  customerPhone: string
  crabs: number
  promisedAt: string | null
  reason: string
  depositRefund: number
  requestedAt: string
  readyCrabs?: number
}

export interface TrancheDecisionRequest {
  reason: string
}

export interface TrancheLineRequest {
  specCode: string
  qtyCrabs?: number | null
  qtyKg?: number | null
}

export interface TrancheLineResponse {
  specCode: string
  qtyCrabs: number | null
  qtyKg: number | null
  convertedCrabs: number
}

export interface TrancheLineStatus {
  lineId: number
  specCode: string
  orderedCrabs: number
  allocatedCrabs: number
  substitutedCrabs: number
  pricePerKg: number
}

export interface TranchePage {
  items: TrancheResponse[]
  page: number
  pageSize: number
  total: number
  summary: TrancheSummary
}

export interface TrancheRequest {
  seq?: number
  dueDate?: string
  receiveTime?: string | null
  lines: TrancheLineRequest[]
}

export interface TrancheRequestPayload {
  explanationNote?: string | null
  explanationEvidenceId?: number | null
}

export interface TrancheResponse {
  trancheId: number
  seq: number
  dueDate: string
  status: string
  lines: TrancheLineResponse[]
  deliveryFee?: number | null
  promisedAt?: string | null
  proposedAt?: string | null
  scheduleReason?: string | null
  scheduleVersion?: string | null
  scheduleRefund?: number | null
  lateFrom?: string | null
  canCancelLate?: boolean
  scheduleReplyDueAt?: string | null
}

export interface TrancheStatusResponse {
  trancheId: number
  orderNo: string
  orderStatus: string
  seq: number
  dueDate: string
  status: string
  recipientName: string
  recipientPhone: string
  deliveryAddress: string
  lines: TrancheLineStatus[]
  shipmentNo: string | null
  shipmentStatus: string | null
  placedAt: string
  deliveryDistanceKm: number | null
  currentDeliveryRadiusKm: number | null
  outsideRadius: boolean
  deliveryTerms: string | null
  deliveryFee: number | null
  orderDeliveryFeeTotal: number | null
  orderEstimatedValue: number
  orderDepositAmount: number | null
  promisedAt?: string | null
  proposedAt?: string | null
  scheduleReason?: string | null
  scheduleVersion?: string | null
  backupRecipientPhone?: string | null
  deliveryBasis?: DeliveryBasis | null
  receiveOpenHour?: number | null
  receiveCloseHour?: number | null
  receiveMinuteStep?: number | null
  shipmentArrivedAt?: string | null
  earliestDispatchAt?: string | null
  cancelRequestedAt?: string | null
  needsScheduleConfirmation?: boolean
  lateFrom?: string | null
  scheduleReplyDueAt?: string | null
}

export interface TrancheSummary {
  requestedCount: number
  requestedAmount: number
  explanationCount: number
}

export interface UnmatchedTransactionResponse {
  transactionId: number
  providerTxnId: string
  batchCode: string
  amount: number
  content: string | null
  matchStatus: string
  occurredAt: string
  receivedAt: string
  paymentRequestReference: string | null
  paymentRequestStatus: string | null
  paymentRequestAmount: number | null
}

export interface UnpaidDebtSummary {
  orders: number
  amount: number
  payable: boolean
  investorAmount?: number
}

export interface UnpairRailCameraRequest {
  hardwareTiers?: number | null
  hardwareColumns?: number | null
}

export interface UnsoldCrabGroup {
  sizeCode: string
  below: boolean
  crabs: number
  kg: number
  listPricePerKg: number | null
}

export interface UpdateAccountProfileRequest {
  fullName: string
  phone?: string | null
}

export interface UpdateBoxRequest {
  status: string
}

export interface UpdateDeviceScheduleRequest {
  enabled?: boolean
  times?: string[] | null
}

export interface UpdatePartyRequest {
  legalName: string
  partyType: string
  registrationNo?: string | null
  representative?: string | null
  phone?: string | null
  completeCustomerProfile?: boolean
  customerType?: string | null
}

export interface VerifyResetTokenResponse {
  maskedEmail: string
}

export interface VerifySupplierTermsRequest {
  note?: string | null
}

export interface VisitAlertResponse {
  kind: string
  level: string
  message: string
  openedAt: string
  urgentAt: string | null
  closedAt: string | null
  closeReason: string | null
}

export interface VnPayIpnResponse {
  RspCode: string
  Message: string
}

export interface VnPayReturnResponse {
  signatureValid: boolean
  paid: boolean
  outcome: string | null
  referenceCode: string | null
  paymentRequestId: number | null
  purpose: string | null
  amount: number | null
  message: string
}

export interface VnPayUrlRequest {
  referenceCode: string
}

export interface VnPayUrlResponse {
  paymentUrl: string
  txnRef: string
  expiresAt: string
}

export interface VnProvinceInfo {
  code: string
  name: string
}

export interface WaterMetricPreview {
  value: number | null
  locked: boolean
  readingId: number | null
  measuredAt: string | null
  deviceCode: string | null
  deviceSource: string | null
  quality: string | null
  missingReason: string | null
}

export interface WaterReadingMessage {
  messageId?: string
  deviceCode: string
  measuredAt?: string | null
  temperatureC?: number | null
  salinityPpt?: number | null
  ph?: number | null
  qualityFlag?: string | null
  lastCalibratedAt?: string | null
}

export interface WaterReadingResponse {
  measuredAt: string
  temperatureC: number | null
  salinityPpt: number | null
  ph: number | null
  quality: string
  deviceCode: string
  source?: string
}

export interface WebhookResult {
  outcome: string
  transactionId: number | null
  referenceCode: string | null
  paymentRequestId: number | null
  purpose: string | null
  refundInstructionId: number | null
}

export interface WeighedCrab {
  crabCode: string
  lineId: number
  size: string | null
  grade: string | null
  weightG: number | null
  measuredAt: string | null
  source: string
}

export interface WholesaleDelivery {
  receiveAt?: string
  lines: WholesaleOrderLine[]
}

export interface WholesaleItem {
  specCode: string
  specName: string
  size: string
  isGrade2: boolean
  available: number
  averageWeightG: number
  pricePerKg: number
}

export interface WholesaleLot {
  batchCode: string
  title: string
  crabType: string
  available: number
  minOrderCrabs: number
  depositRatePct: number
  holdMinutes: number
  earliestReceiveAt: string
  items: WholesaleItem[]
  receiveOpenHour: number
  receiveCloseHour: number
  receiveMinuteStep: number
  salesCloseAt?: string | null
  maxReceiveAt?: string | null
  maxDeliveries?: number
  discountEndsAt?: string | null
  discountPct?: number | null
  lastPackCrabs?: number
}

export interface WholesaleOrderLine {
  specCode: string
  crabs?: number
}

export interface WholesaleOrderRequest {
  batchCode: string
  lines: WholesaleOrderLine[]
  deliverySiteId?: number
  receiveAt?: string
  acceptFreshnessRisk?: boolean
  deliveries?: WholesaleDelivery[] | null
}

export interface WifiOutcome {
  id: number
  connected: boolean
  message: string | null
}

export interface WifiRequest {
  ssid: string
  password: string
}

export interface WifiStatus {
  id: number
  status: string
  message: string | null
}

export interface WizardAutoNumberRequest {
  startFrom?: number
  width?: number
  scope?: string
  order?: string
  horizontal?: string
  vertical?: string
  prefix?: string | null
}

export interface WizardBoxesRequest {
  mode: string
  rows: WizardRowRequest[]
  autoNumber?: WizardAutoNumberRequest | null
  expectedLayoutVersion?: string | null
}

export interface WizardBoxesResponse {
  created: number
  total: number
  layoutVersion: string
}

export interface WizardRowRequest {
  rowCode: string
  rackCount?: number
  startRackNo?: number
  tiersPerRack?: number
  columnsPerTier?: number
  rackName?: string | null
}

