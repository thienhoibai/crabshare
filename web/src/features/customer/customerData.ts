/* Phần dùng chung của cổng khách hàng: truy vấn đơn và chuyến giao, cách đọc số lượng, trạng thái cọc,
   và ghi nhớ trên máy những mã mà API chưa có danh sách (mã khiếu nại, đánh giá đã gửi). */
import { useQueries } from '@tanstack/react-query'
import type {
  CustomerOrderPage,
  OrderDeliveriesResponse, OrderRatingResponse, PreorderLineResponse, PreorderResponse, ShipmentResponse, TrancheResponse,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { http, useGet } from '../../shared/ui/console'

/** Đường dẫn trang chi tiết đơn, kèm neo tới một mục (deposit, tranches, shipment-<mã chuyến>, invoices, claims, rating). */
/** Các trang đơn dùng chung cho hai cổng: nhà đầu tư xem đơn bao tiêu trong cổng của mình, không sang giao diện khách hàng. */
export const inInvestorPortal = () => window.location.pathname.startsWith('/investor')
export const ordersHref = () => (inInvestorPortal() ? '/investor/portfolio' : '/customer')
export const ordersTitle = () => (inInvestorPortal() ? 'Lô tôi đã góp' : 'Đơn của tôi')
export const orderHref = (orderNo: string, section?: string) =>
  `${inInvestorPortal() ? '/investor/offtake/orders' : '/customer/orders'}/${encodeURIComponent(orderNo)}${section ? `#${section}` : ''}`

const kgFormat = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 })

/** "12,5 kg"; null thì hiện gạch. */
export const fmtKg = (kg: number | null | undefined) => (kg === null || kg === undefined ? '—' : `${kgFormat.format(kg)} kg`)

/** "312,5 km". */
export const fmtKm = (km: number) => `${kgFormat.format(km)} km`

/** Số lượng của một dòng theo đúng đơn vị khách đã đặt. */
export const lineQty = (l: Pick<PreorderLineResponse, 'mode' | 'qtyCrabs' | 'qtyKg'>) => (l.mode === 'ByKg' ? fmtKg(l.qtyKg) : `${l.qtyCrabs ?? 0} con`)

/** Đơn có thể đã có chuyến giao cần khách theo dõi. */
export const DELIVERY_ORDER = ['Confirmed', 'Delivering', 'Delivered']

/** Khách còn tự huỷ được (BR-096, BR-097). */
export const CANCELLABLE = ['PendingDeposit', 'Deposited', 'Confirmed']

/** Hết thời gian giữ đơn, khách không thể chuyển cọc theo mã cũ (BR-090). */
export const depositHoldExpired = (order: Pick<PreorderResponse, 'status' | 'holdExpiresAt'>, now = Date.now()) =>
  order.status === 'PendingDeposit' && !!order.holdExpiresAt && Date.parse(order.holdExpiresAt) <= now

/** Mã trạng thái cọc (kind "deposit") suy ra từ trạng thái đơn; đơn huỷ khi chưa cọc thì không có. */
export function depositState(order: Pick<PreorderResponse, 'status'>): string | null {
  switch (order.status) {
    case 'PendingDeposit': return 'Pending'
    case 'Deposited': case 'CancelRequested': case 'Confirmed': case 'Delivering': return 'Held'
    case 'Delivered': case 'Completed': return 'Applied'
    case 'Forfeited': return 'Forfeited'
    case 'Refunded': return 'Refunded'
    default: return null
  }
}

export function resaleHoldExpired(order: PreorderResponse) {
  return order.isPrepaidResale && order.status === 'PendingPayment' && !!order.holdExpiresAt && Date.parse(order.holdExpiresAt) <= Date.now()
}

export function resalePaymentLabel(order: PreorderResponse) {
  switch (order.resalePaymentStatus) {
    case 'Paid': return 'Đã thanh toán'
    case 'Expired': return 'Hết hạn thanh toán'
    case 'Cancelled': return 'Đã huỷ thanh toán'
    case 'Pending': return resaleHoldExpired(order) ? 'Chờ đối soát' : 'Chờ thanh toán'
    default: return 'Chưa có thông tin thanh toán'
  }
}

export const customerOrderStatus = (order: PreorderResponse) =>
  order.unpaidDebt ? 'Còn nợ' :
    // Cọc đã trừ hết vào tiền hàng: đơn đóng vì trả quá hạn, không phải mất cọc.
    order.status === 'Forfeited' && order.cancellationDepositLoss === 0 ? 'Đã trả nợ' :
      order.isPrepaidResale && order.status === 'Confirmed' ? 'Chờ trại giao' :
        resaleHoldExpired(order) ? 'Hết thời gian giữ gói' : null

/** Đợt giao sắp tới: đợt chưa hoàn tất có thứ tự nhỏ nhất. */
export const nextTranche = (order: Pick<PreorderResponse, 'tranches'>): TrancheResponse | undefined =>
  [...order.tranches].sort((a, b) => a.seq - b.seq).find((t) => ['Planned', 'Allocated', 'Dispatched', 'Accepted'].includes(t.status))

/** Chuyến giao đang ở bước nào đối với khách. */
export type ShipmentStage = 'weigh' | 'accept' | 'pay' | 'reweigh' | 'awaitFarm' | 'transit' | 'scheduled' | 'done' | 'closed'

/** Bước khách phải tự làm: nhập số cân, xác nhận biên bản, cân lại hoặc trả tiền. */
export const needsBuyer = (s: ShipmentResponse) => ['weigh', 'accept', 'pay', 'reweigh'].includes(shipmentStage(s))

/** Đã chốt số cân mà khách chưa trả đủ: trại còn giữ cua, trả xong mới giao. Đơn cũ đã giao rồi thì chuyến là Accepted. */
export const awaitingHandover = (s: ShipmentResponse) =>
  s.status === 'Dispatched' && s.acceptance?.status === 'Confirmed' && (s.acceptance.balanceDue ?? 0) > 0 && !s.acceptance.balancePaidAt

/** Tiền dự kiến trả khi nhận, theo số kg trại đã xuất. */
export const expectedPayment = (s: ShipmentResponse, credit: number) =>
  Math.max(0, s.lines.reduce((sum, l) => sum + Math.round((l.dispatchedKg ?? 0) * l.pricePerKg), 0) - credit)

export function shipmentStage(s: ShipmentResponse): ShipmentStage {
  if (s.status === 'Dispatched') {
    if (awaitingHandover(s)) return 'pay'
    const receipt = s.reviews?.find(r => r.stage === 'Receipt')
    if (receipt?.status === 'Disputed' || receipt?.status === 'ReturnDenied') return 'reweigh'
    if (receipt?.status === 'Pending' || receipt?.status === 'Escalated') return 'awaitFarm'
    if (s.acceptance?.status === 'Pending') return 'accept'
    return s.arrivedAt ? 'weigh' : 'transit'
  }
  if (s.status === 'Scheduled') return 'scheduled'
  if (s.status === 'Accepted') {
    const a = s.acceptance
    return a?.status === 'Confirmed' && (a.balanceDue ?? 0) > 0 && !a.balancePaidAt ? 'pay' : 'done'
  }
  return 'closed'
}

/** Chuyến đã nhận mà quá hạn trả phần còn lại. debtPayable có giá trị là đơn đã đóng vì quá hạn. */
export const balanceOverdue = (s: ShipmentResponse) => shipmentStage(s) === 'pay' && !awaitingHandover(s)
  && (s.acceptance?.debtPayable != null || (!!s.acceptance?.balanceDueAt && Date.parse(s.acceptance.balanceDueAt) <= Date.now()))

/** Chuyến đã nghiệm thu và còn trong hạn đổi trả (BR-172). */
export const inReturnWindow = (s: ShipmentResponse) =>
  s.status === 'Accepted' && !!s.returnWindowEndsAt && Date.parse(s.returnWindowEndsAt) > Date.now()

/** Đơn của tôi, mới nhất trước (GET /api/preorders); máy chủ lọc theo mục, Lô, từ khoá và ngày đặt. Người vừa là nhà đầu tư vừa là khách
    thì cổng nhà đầu tư chỉ hiện đơn bao tiêu, cổng khách hàng chỉ hiện đơn mua sỉ và mua trực tiếp. */
export function useMyOrders(filter: { state?: 'Open' | 'Closed' | ''; batchCode?: string; q?: string; from?: string; to?: string; page?: number; pageSize?: number }) {
  const investor = useAuthStore((s) => !!s.user?.roles.includes('Investor'))
  const kind = inInvestorPortal() ? 'Offtake' : investor ? 'Direct' : undefined
  return useGet<CustomerOrderPage>('/api/preorders', { page: 1, pageSize: 20, ...filter, ...(kind ? { kind } : {}) }, {
    refetchInterval: q => q.state.data?.items.some(o => o.isPrepaidResale && o.status === 'PendingPayment') ? 5000 : false,
  })
}

/** Mọi đơn đang xử lý, để dựng việc cần làm và danh sách chuyến giao. */
export const useOpenOrders = (batchCode?: string) => useMyOrders({ state: 'Open', batchCode, pageSize: 100 })

const deliveriesUrl = (orderNo: string) => `/api/preorders/${encodeURIComponent(orderNo)}/deliveries`

/** Chuyến giao, nghiệm thu và hoá đơn của một đơn. Vừa quá hạn trả thì hỏi lại tới khi máy chủ đóng đơn và cho lấy mã trả nợ. */
const refreshActiveDeliveries = (q: { state: { data?: OrderDeliveriesResponse } }) =>
  q.state.data?.shipments.some(s => s.status === 'Dispatched' || s.status === 'Scheduled' || (balanceOverdue(s) && s.acceptance?.debtPayable == null)) ? 5000 : false

export const useOrderDeliveries = (orderNo: string | null) => useGet<OrderDeliveriesResponse>(orderNo ? deliveriesUrl(orderNo) : null, undefined, { refetchInterval: refreshActiveDeliveries })

/** Chuyến giao của nhiều đơn một lúc; dùng chung bộ nhớ đệm với useOrderDeliveries. */
export function useDeliveriesOf(orderNos: string[]) {
  return useQueries({
    queries: orderNos.map((no) => ({
      queryKey: [deliveriesUrl(no), undefined],
      refetchInterval: refreshActiveDeliveries,
      queryFn: async ({ signal }: { signal: AbortSignal }) => (await http.get<OrderDeliveriesResponse>(deliveriesUrl(no), { signal })).data,
    })),
  })
}

/* ---------- ghi nhớ trên máy ----------
   API chưa có danh sách khiếu nại của khách và chưa trả lại đánh giá đã gửi, nên trang nhớ mã khiếu nại và đánh giá
   vừa gửi trong localStorage của trình duyệt này. Dữ liệu thật vẫn lấy từ API theo mã. */

const read = <T,>(key: string, fallback: T): T => {
  try {
    const raw = window.localStorage.getItem(key)
    return raw ? (JSON.parse(raw) as T) : fallback
  } catch {
    return fallback
  }
}

const write = (key: string, value: unknown) => {
  try {
    window.localStorage.setItem(key, JSON.stringify(value))
  } catch {
    /* trình duyệt chặn lưu: bỏ qua, trang vẫn chạy trong phiên này */
  }
}

const claimKey = (userId: number) => `crabshare-claims-${userId}`
const ratingKey = (userId: number) => `crabshare-ratings-${userId}`

export const rememberedClaims = (userId: number, orderNo: string): string[] => read<Record<string, string[]>>(claimKey(userId), {})[orderNo] ?? []

export function rememberClaim(userId: number, orderNo: string, claimNo: string): string[] {
  const all = read<Record<string, string[]>>(claimKey(userId), {})
  const list = [...new Set([...(all[orderNo] ?? []), claimNo])]
  write(claimKey(userId), { ...all, [orderNo]: list })
  return list
}

export const rememberedRating = (userId: number, orderNo: string): OrderRatingResponse | null =>
  read<Record<string, OrderRatingResponse>>(ratingKey(userId), {})[orderNo] ?? null

export function rememberRating(userId: number, rating: OrderRatingResponse) {
  write(ratingKey(userId), { ...read<Record<string, OrderRatingResponse>>(ratingKey(userId), {}), [rating.orderNo]: rating })
}
