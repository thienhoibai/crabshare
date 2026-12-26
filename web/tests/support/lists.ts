/* Giả lập các danh sách phân trang của máy chủ: lọc theo q và bộ lọc riêng, cắt theo page và pageSize, kèm số liệu của cả hàng đợi.
   Số liệu tổng (summary, statuses, waiting…) luôn tính trên mọi dòng, không theo bộ lọc, đúng như backend. */
import type {
  AdminFundingBatch, AdminFundingPage, AdminHarvestIncident, AdminPayableAdjustmentPage, AdminPayableAdjustmentQueueItem, AdminSettlementPage, AdminSettlementSummary,
  AdminSupplierPaymentPage, AdminSupplierPaymentQueueItem, AlertPage, AlertResponse, ClaimPage, ClaimResponse, ContractPage, ContractSummary,
  CustomerOrderPage, DevicePage, DeviceResponse, OperatorOrderPage, PaymentInstructionPage, PaymentInstructionResponse, PreorderResponse, SettlementSummary,
  StatusCount,
} from '../../src/shared/api/api.gen'
import type { DisbursementTranche } from '../../src/features/admin/finance/financeModel'
import type { Call } from './app'

type Rows<T> = T[] | (() => T[])
type Query = Record<string, string>
type Page<T> = { items: T[]; page: number; pageSize: number; total: number }

/** Một danh sách phân trang: `where` là bộ lọc riêng của danh sách, `extra` là số liệu của cả hàng đợi. */
export const listReply = <T, E extends object = object>(
  source: Rows<T>, { where = () => true, extra }: { where?: (row: T, query: Query) => boolean; extra?: (rows: T[], query: Query) => E } = {},
) => ({ query }: Pick<Call, 'query'>): Page<T> & E => {
  const rows = typeof source === 'function' ? source() : source
  const q = (query.q ?? '').toLowerCase()
  const page = Number(query.page ?? 1)
  const pageSize = Number(query.pageSize ?? 20)
  const hits = rows.filter((row) => where(row, query) && (!q || JSON.stringify(row).toLowerCase().includes(q)))
  return { items: hits.slice((page - 1) * pageSize, page * pageSize), page, pageSize, total: hits.length, ...(extra?.(rows, query) ?? ({} as E)) }
}

const sum = (values: number[]) => values.reduce((total, value) => total + value, 0)

const countBy = <T extends { status: string }>(rows: T[]): StatusCount[] =>
  [...new Set(rows.map((r) => r.status))].sort().map((status) => ({ status, count: rows.filter((r) => r.status === status).length }))

const any = (value: string | undefined, actual: string | null) => !value || actual === value

/* ---------- tiền ---------- */

/** GET /api/admin/tranches: không gửi status thì trả các mốc đang chờ xử lý, có status thì lọc đúng trạng thái đó. */
export const trancheListReply = (rows: Rows<DisbursementTranche>) => listReply(rows, {
  where: (t, { status }) => (status ? t.status === status : t.status === 'Requested' || t.status === 'NeedsExplanation'),
  extra: (all) => {
    const requested = all.filter((t) => t.status === 'Requested')
    return {
      summary: {
        requestedCount: requested.length, requestedAmount: sum(requested.map((t) => t.plannedAmount)),
        explanationCount: all.filter((t) => t.status === 'NeedsExplanation').length,
      },
    }
  },
})

/** Các loại lệnh chi do quyết toán lập ra; máy chủ chỉ trả các loại này khi lọc theo settlementId. */
const SETTLEMENT_TYPES = ['PlatformFee', 'Payout', 'Commission', 'SupplierPayout']

/** GET /api/admin/payment-instructions. */
export const instructionListReply = (rows: Rows<PaymentInstructionResponse>): (call: Pick<Call, 'query'>) => PaymentInstructionPage => listReply(rows, {
  where: (i, { type, status, batchCode, settlementId }) => (!settlementId || SETTLEMENT_TYPES.includes(i.type)) && any(type, i.type) && any(status, i.status) && any(batchCode, i.batchCode),
  extra: (all, { settlementId }) => {
    const waiting = all.filter((i) => i.status === 'Created')
    return {
      summary: { waitingCount: waiting.length, waitingAmount: sum(waiting.map((i) => i.amount)), failedCount: all.filter((i) => i.status === 'Failed').length },
      statuses: settlementId ? countBy(all.filter((i) => SETTLEMENT_TYPES.includes(i.type))) : [],
    }
  },
})

const SETTLEMENT_GROUPS: Record<string, string[]> = { Settling: ['AwaitingSettlement', 'Settling'], Selling: ['Selling', 'Liquidating'], Closed: ['Closed'] }

/** GET /api/admin/settlements. */
export const settlementListReply = (rows: Rows<AdminSettlementSummary>): (call: Pick<Call, 'query'>) => AdminSettlementPage => listReply(rows, {
  where: (s, { group }) => !group || SETTLEMENT_GROUPS[group].includes(s.batchStatus),
  extra: (all) => ({ settling: all.filter((s) => SETTLEMENT_GROUPS.Settling.includes(s.batchStatus)).length }),
})

/** GET /api/admin/funding/batches. */
export const fundingListReply = (rows: Rows<AdminFundingBatch>): (call: Pick<Call, 'query'>) => AdminFundingPage => listReply(rows, {
  where: (b, { stage }) => any(stage, b.stage),
  extra: (all) => ({
    summary: {
      openCount: all.filter((b) => b.stage === 'Open').length,
      awaitingCloseCount: all.filter((b) => b.stage === 'AwaitingClose').length,
      confirmedCapital: sum(all.filter((b) => b.stage !== 'Cancelled').map((b) => b.confirmedCapital)),
      refundOpenCount: sum(all.map((b) => b.refundOpenCount)),
    },
  }),
})

/** Hàng chờ kiểm của Quản trị: không gửi status thì chỉ trả hồ sơ chờ kiểm, All là mọi trạng thái. */
export const inReviewStatus = (row: { reviewStatus: string }, { status }: Query) => status === 'All' || row.reviewStatus === (status ?? 'PendingReview')

/** GET /api/admin/supplier-payments. */
export const supplierPaymentListReply = (rows: Rows<AdminSupplierPaymentQueueItem>): (call: Pick<Call, 'query'>) => AdminSupplierPaymentPage => listReply(rows, {
  where: inReviewStatus,
  extra: (all) => {
    const pending = all.filter((p) => p.reviewStatus === 'PendingReview')
    return { pendingCount: pending.length, pendingAmount: sum(pending.map((p) => p.amountVnd)) }
  },
})

/** GET /api/admin/supplier-adjustments. */
export const adjustmentListReply = (rows: Rows<AdminPayableAdjustmentQueueItem>): (call: Pick<Call, 'query'>) => AdminPayableAdjustmentPage => listReply(rows, {
  where: inReviewStatus,
  extra: (all) => ({ pendingCount: all.filter((a) => a.reviewStatus === 'PendingReview').length }),
})

/* ---------- khiếu nại, cảnh báo, thiết bị, hợp đồng, đơn ---------- */

const overdue = (c: ClaimResponse) => c.status === 'Open' && Date.parse(c.responseDueAt) < Date.now()
const CLAIM_GROUPS: Record<string, (c: ClaimResponse) => boolean> = {
  Waiting: (c) => c.status === 'Escalated' || overdue(c),
  Running: (c) => (c.status === 'Open' && !overdue(c)) || c.status === 'OperatorAccepted' || c.status === 'OperatorRejected',
  Answered: (c) => c.status === 'OperatorAccepted' || c.status === 'OperatorRejected',
  Closed: (c) => c.status === 'Accepted' || c.status === 'Rejected',
}

/** GET /api/admin/claims và /api/operators/me/claims/paged. */
export const claimListReply = (rows: Rows<ClaimResponse>): (call: Pick<Call, 'query'>) => ClaimPage => listReply(rows, {
  where: (c, { status, group }) => any(status, c.status) && (!group || CLAIM_GROUPS[group](c)),
  extra: (all) => ({ waiting: all.filter(CLAIM_GROUPS.Waiting).length, running: all.filter(CLAIM_GROUPS.Running).length, statuses: countBy(all) }),
})

/** Dòng hợp đồng của dữ liệu test: ghi `group` thì giả lập trả đúng nhóm đó, không ghi thì suy từ trạng thái. */
export type ContractRow = Omit<ContractSummary, 'group'> & { group?: string | null }

/** Điền `group` như máy chủ trả cho `me`. Suy từ trạng thái chỉ đúng khi khoản góp còn giữ chỗ và hợp đồng ký số;
    hết giờ giữ chỗ hoặc bản quét chờ Admin thì dữ liệu test phải ghi sẵn `group`.
    Lô cũ: bản chưa ai ký chờ cả hai bên. Lô ký trước trả sau (nhận ra nhờ nextSigner của bản chưa ai ký, hoặc awaitingPayment): chờ nhà đầu tư ký và trả xong mới tới người nuôi. */
export const withGroup = (c: ContractRow, me: 'Operator' | 'Investor'): ContractSummary => {
  if (c.group !== undefined) return { ...c, group: c.group }
  const awaitingInvestor = c.awaitingPayment || (c.status === 'Draft' && c.nextSigner === 'Investor')
  const awaitingMe = awaitingInvestor ? me === 'Investor' : c.status === 'Draft' || c.status === (me === 'Operator' ? 'InvestorSigned' : 'OperatorSigned')
  return { ...c, group: c.status === 'FullySigned' ? 'Done' : c.status === 'Void' ? null : awaitingMe ? 'AwaitingMe' : 'AwaitingOther' }
}

/** GET /api/operator/contracts/paged và /api/me/contracts/paged: `me` là Bên đang xem. */
export const contractListReply = (rows: Rows<ContractRow>, me: 'Operator' | 'Investor'): (call: Pick<Call, 'query'>) => ContractPage =>
  listReply(() => (typeof rows === 'function' ? rows() : rows).map((c) => withGroup(c, me)), {
    where: (c, { group }) => any(group, c.group),
    extra: (all) => ({
      awaitingMe: all.filter((c) => c.group === 'AwaitingMe').length, awaitingOther: all.filter((c) => c.group === 'AwaitingOther').length, statuses: countBy(all),
    }),
  })

/** GET /api/operator/settlements/paged và /api/me/settlements/paged. */
export const settlementSummaryListReply = (rows: Rows<SettlementSummary>) => listReply(rows, { where: (s, { batchCode }) => any(batchCode, s.batchCode) })

const HOLDING_ORDER = ['Deposited', 'Confirmed', 'Delivering']

/** GET /api/operators/me/preorders: số liệu theo Lô đang chọn, không theo trạng thái và từ khoá. */
export const operatorOrderListReply = (rows: Rows<PreorderResponse>): (call: Pick<Call, 'query'>) => OperatorOrderPage => listReply(rows, {
  where: (o, { batchCode, status }) => any(batchCode, o.batchCode) && any(status, o.status),
  extra: (all, { batchCode }) => {
    const mine = all.filter((o) => any(batchCode, o.batchCode))
    const holding = mine.filter((o) => HOLDING_ORDER.includes(o.status))
    return {
      summary: {
        orderCount: mine.length, holdingCount: holding.length, holdingCrabs: sum(holding.map((o) => o.convertedCrabs)),
        holdingValue: sum(holding.map((o) => o.estimatedValue)),
      },
    }
  },
})

const OPEN_STATUSES = ['PendingPayment', 'Paid', 'PendingDeposit', 'Deposited', 'Confirmed', 'Delivering', 'Delivered', 'CancelRequested']
/** Đơn còn phải xử lý: đơn đã đóng nhưng còn nợ tiền hàng vẫn tính, gói mua trực tiếp hết giờ giữ chỗ thì không. */
const isOpenOrder = (o: PreorderResponse) => !!o.unpaidDebt || (OPEN_STATUSES.includes(o.status)
  && !(o.isPrepaidResale && o.status === 'PendingPayment' && !!o.holdExpiresAt && Date.parse(o.holdExpiresAt) <= Date.now()))

/** GET /api/preorders: số đơn đang xử lý và đã xong tính theo Lô đang chọn, không theo state và từ khoá. */
export const customerOrderListReply = (rows: Rows<PreorderResponse>): (call: Pick<Call, 'query'>) => CustomerOrderPage => listReply(rows, {
  where: (o, { batchCode, state }) => any(batchCode, o.batchCode) && (!state || isOpenOrder(o) === (state === 'Open')),
  extra: (all, { batchCode }) => {
    const mine = all.filter((o) => any(batchCode, o.batchCode))
    const open = mine.filter(isOpenOrder).length
    return { open, closed: mine.length - open }
  },
})

const ALERT_GROUPS: Record<string, string[]> = { Open: ['Open', 'Escalated'], Acknowledged: ['Acknowledged'], Resolved: ['Resolved'] }

/** GET /api/operators/me/alerts/paged. */
export const operatorAlertListReply = (rows: Rows<AlertResponse>): (call: Pick<Call, 'query'>) => AlertPage => listReply(rows, {
  where: (a, { group }) => !group || ALERT_GROUPS[group].includes(a.status),
  extra: (all) => ({ statuses: countBy(all) }),
})

/** GET /api/admin/devices. */
export const deviceListReply = (rows: Rows<DeviceResponse>): (call: Pick<Call, 'query'>) => DevicePage => listReply(rows, {
  where: (d, { operatorId, type, status }) => (!operatorId || String(d.operatorId) === operatorId) && any(type, d.deviceType) && any(status, d.status),
  extra: (all) => ({
    summary: {
      inUse: all.filter((d) => d.status !== 'Removed').length,
      active: all.filter((d) => d.status === 'Active').length,
      pendingPairing: all.filter((d) => d.status === 'PendingPairing').length,
      offline: all.filter((d) => d.status === 'Offline').length,
      calibrationDue: all.filter((d) => d.calibrationDue && d.status !== 'Removed' && d.status !== 'PendingPairing').length,
    },
  }),
})

const INCIDENT_FILTERS: Record<string, (x: AdminHarvestIncident) => boolean> = {
  late: (x) => x.incident.kind === 'QcNoShow',
  gps: (x) => x.incident.kind === 'LocationCheck',
  handover: (x) => ['Handover', 'Interruption'].includes(x.incident.kind),
  missing: (x) => x.incident.kind === 'MissingCrab',
  lost: (x) => ['Lost', 'FoundAfterLost'].includes(x.incident.resolution ?? ''),
}

/** GET /api/admin/harvest-incidents: ngoài mục lost, máy chủ chỉ trả sự cố đang mở. */
export const incidentListReply = (rows: Rows<AdminHarvestIncident>) => listReply(rows, {
  where: (x, { filter }) => (filter === 'lost' || ['Open', 'AwaitingDeathRecord'].includes(x.incident.status)) && (INCIDENT_FILTERS[filter ?? '']?.(x) ?? true),
})
