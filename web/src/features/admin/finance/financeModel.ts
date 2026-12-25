/* Kiểu dữ liệu phần tiền của cổng quản trị mà api.gen.ts không sinh đúng.
   Backend có ba record cùng tên TrancheResponse (mốc giải ngân, đợt giao của đơn, mốc trong hồ sơ duyệt Lô); OpenAPI chỉ giữ một,
   nên mốc giải ngân của GET /api/admin/tranches được khai lại ở đây theo Features/Payments/DisbursementDtos.cs. */
import type { SettlementResponse, TranchePage } from '../../../shared/api/api.gen'

export interface ReceiptSupplierPayableLine {
  supplierPartyId: number
  supplierName: string
  principalVnd: number
  remainingVnd: number
}

export interface ReceiptMilestoneSummary {
  fundedQuantity: number
  acceptedCount: number
  stockPhotoCount: number
  approvedExceptionCount: number
  pendingExceptionCount: number
  missingEvidenceCount: number
  openReceiptCount: number
  supplierPayablesTotalVnd: number
  opsPartVnd: number
  supplierPayables: ReceiptSupplierPayableLine[]
  seedBudgetVnd?: number
  netPayableVnd?: number
  operatorOverageVnd?: number
  underBudgetVnd?: number
  plannedRemainingAfterSeedVnd?: number
  isProvisional?: boolean
}

/** Mốc giữa vụ đang vướng và chờ Admin kết luận theo hồ sơ. */
export interface TrancheConclusionCase {
  /** Chỗ vướng của hồ sơ mà kết luận đủ căn cứ sẽ xét. */
  issues: string[]
  /** Điều kiện ngoài hồ sơ chưa đạt: chỉ kết luận dừng hẳn được. */
  cannotAccept: string | null
  evidenceRequired: boolean
}

export interface TrancheHistoryStep {
  action: string
  at: string
  reason: string | null
  accepted: boolean | null
  byName: string | null
  /** Tệp chứng cứ của lần kết luận, chỉ Admin mở được. */
  fileUrl: string | null
}

export interface DisbursementTranche {
  trancheId: number
  batchCode: string
  batchTitle: string
  operatorName: string
  trancheNo: number
  plannedAmount: number
  /** Ngày dự kiến tới mốc, dạng yyyy-MM-dd. */
  plannedDate: string | null
  unlockCondition: string
  /** Planned, Requested, NeedsExplanation, Released, Blocked, Stopped. */
  status: string
  requestedAt: string | null
  explanationDeadline: string | null
  releasedAt: string | null
  canRequest: boolean
  /** Vì sao người nuôi chưa xin được mốc này (điều kiện mốc chưa đạt hoặc đang chờ duyệt). */
  blockedReason: string | null
  instructionId: number | null
  instructionStatus: string | null
  milestoneKind?: string | null
  milestoneName?: string | null
  stockedAt?: string | null
  midCycleEligibleAt?: string | null
  receiptSummary?: ReceiptMilestoneSummary | null
  blockerCode?: string | null
  blockerOwner?: string | null
  overduePayableVnd?: number | null
  overduePayableCount?: number | null
  hasPendingPayableProof?: boolean | null
  explanationRequestedAt?: string | null
  explanationSubmittedAt?: string | null
  explanationNote?: string | null
  explanationEvidenceId?: number | null
  explanationExpired?: boolean | null
  m1InstructionStatus?: string | null
  /** Lô trả tiền cua thẳng cho nhà cung cấp: lệnh chi của đợt chỉ gồm operatorAmount cho hộ nuôi. */
  paysSupplierDirectly?: boolean
  operatorAmount?: number
  /** Hồ sơ mốc giữa vụ chốt lúc gửi: giờ gửi đầu tiên, khoảng nhật ký và số hộp có ảnh. */
  dossier?: { version: number; submittedAt: string; journalFrom: string; journalTo: string; boxCount: number; source: string } | null
  conclusion?: TrancheConclusionCase | null
  history?: TrancheHistoryStep[]
}
export type DisbursementTranchePage = Omit<TranchePage, 'items'> & { items: DisbursementTranche[] }

/** Lệnh chi còn gửi được: mới lập hoặc lần gửi trước bị cổng thanh toán từ chối. */
export const canSend = (status: string) => status === 'Created' || status === 'Failed'

/** Lệnh chi đã gửi sang ngân hàng và đang chờ ngân hàng báo kết quả về. */
export const awaitingBank = (status: string | null | undefined) => status === 'Sent'

/** Chu kỳ tự tải lại (ms) khi còn lệnh chi đang chờ ngân hàng báo kết quả, để trạng thái tự đổi mà không phải tải lại trang. */
export const BANK_POLL_MS = 3000

export const sum = (values: number[]) => values.reduce((a, b) => a + b, 0)

/** Tiền người nuôi nhận khi duyệt bảng của Lô P: thù lao cộng phần Chi phí chuẩn chưa giải ngân, trừ lỗ vượt tổng vốn, cộng lại phụ phí giao hàng đã thu và trừ cấn trừ tiết kiệm mua cua được phép (BR-196, BR-207, 4B). */
export const operatorPayout = (s: SettlementResponse) => {
  if (s.breakdown.mode !== 'P') return 0
  const gross = s.operatorRemuneration + Math.max(0, s.breakdown.undisbursedCost - s.uncoveredLoss) + (s.breakdown.collectedDeliveryFees ?? 0)
  const offset = (s.breakdown as { seedRecoveryOffsetVnd?: number }).seedRecoveryOffsetVnd ?? 0
  return Math.max(0, gross - offset)
}

export const supplierPayout = (s: SettlementResponse) => s.breakdown.supplierPayout + (s.breakdown.collectedDeliveryFees ?? 0)

/** Tổng tiền phải chi khi duyệt, theo cách máy chủ đối chiếu với số dư tài khoản của Lô (BR-199, BR-205). Lô T không chi gì. */
export const requiredPayout = (s: SettlementResponse) =>
  s.breakdown.mode === 'P' ? s.totalNetPayout + operatorPayout(s) + s.breakdown.platformFee
    : s.breakdown.mode === 'A' ? s.breakdown.commissionAmount + supplierPayout(s)
      : 0

/** Bảng đã duyệt thì số liệu bị khoá (BR-206). */
export const isLocked = (status: string) => ['Approved', 'PaidOut', 'Closed'].includes(status)
