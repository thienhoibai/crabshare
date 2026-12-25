import { getBrowserPosition } from '../../shared/party/addressSearch'
/* Phần dùng chung của nhóm trang A cổng người nuôi (hồ sơ, tạo Lô, nguồn cua, lưu nuôi, nhật ký, thiết bị):
   nhãn cho các mã chưa có trong status.ts, kiểu của endpoint chưa có trong api.gen.ts, gửi ảnh chụp tại hộp. */
import { useRef } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import type { BatchResponse, EvidenceResponse, PartySiteResponse } from '../../shared/api/api.gen'
import { errorMessage, formatDate, http, toFormData, toast, type Tone } from '../../shared/ui/console'

/** BR-121: trần thả bù dự kiến từ kế hoạch chi phí đã khóa trước khi có đợt lưu nuôi. Lô CreditA1 trả 0 (không thả bù). */
export function plannedMaxRestock(
  batch: Pick<BatchResponse, 'hasHolding' | 'plannedQuantity' | 'costPlan' | 'sourcingPolicy' | 'allowRestock'>,
): number | null {
  if (batch.sourcingPolicy === 'CreditA1' || batch.allowRestock === false) return 0
  if (!batch.hasHolding || batch.costPlan?.status !== 'Locked' || batch.plannedQuantity <= 0) return null
  const items = batch.costPlan.items ?? []
  const seed = items.filter((i) => i.category === 'Seed').reduce((sum, i) => sum + i.amount, 0)
  if (seed <= 0) return null
  const reserve = items
    .filter((i) => i.category === 'MortalityReserve' && (!i.costBearer || i.costBearer === 'Batch'))
    .reduce((sum, i) => sum + i.amount, 0)
  return Math.trunc(reserve / (seed / batch.plannedQuantity))
}

/* ---------- nhãn bổ sung ---------- */

const text = (map: Record<string, string>) => (code: string | null | undefined) => (code ? map[code] ?? code : '')

/** Sự kiện tồn của một con cua (inventory_event.event_type). */
export const crabEventLabel = text({
  Received: 'Nhận vào tồn',
  Boxed: 'Xếp vào hộp',
  Moved: 'Chuyển hộp',
  Died: 'Chết',
  Molted: 'Lột xác',
  AbnormalFeeding: 'Ăn khác thường',
  Inspected: 'Kiểm tra',
  Graded: 'Phân hạng',
  Destroyed: 'Loại bỏ',
  Allocated: 'Phân bổ cho đơn',
  Released: 'Nhả phân bổ',
  Shipped: 'Xuất hàng',
  Delivered: 'Đã giao',
  Returned: 'Trả về tồn',
  Sold: 'Đã bán',
  Lost: 'Thất thoát',
})

export const crabEventTone = (code: string): Tone =>
  code === 'Died' || code === 'Destroyed' || code === 'Lost' ? 'danger' : code === 'AbnormalFeeding' ? 'warn' : code === 'Molted' || code === 'Moved' ? 'info' : 'mute'

/** Sự kiện người nuôi tự ghi được (POST /api/crab-units/{code}/events). */
export const RECORDABLE_EVENTS = [
  { value: 'Inspected', label: 'Kiểm tra' },
  { value: 'Molted', label: 'Lột xác' },
  { value: 'AbnormalFeeding', label: 'Ăn khác thường' },
  { value: 'Died', label: 'Chết', hint: 'Cần ảnh hộp' },
] as const
export type RecordableEvent = (typeof RECORDABLE_EVENTS)[number]['value']

export const boxReasonLabel = text({ Stock: 'Thả ban đầu', Restock: 'Thả bù', Move: 'Chuyển hộp' })
export const leaveReasonLabel = text({ Moved: 'Chuyển hộp', Died: 'Cua chết', Harvested: 'Thu hoạch', Lost: 'Thất thoát' })
export const holdingStatusLabel = text({ Active: 'Đang lưu nuôi', Harvesting: 'Đang thu hoạch', Ended: 'Đã kết thúc', Closed: 'Đã kết thúc' })
/** Con cua đang bị khoá để chờ kết luận: người kiểm xem báo cáo cua chết, Quản trị viên xem hộp trống. */
export const pendingCheckLabel = text({ DeathReport: 'Chờ QC xác nhận', MissingCrab: 'Chờ xác minh hộp trống' })
/** Đang có buổi kiểm thu hoạch thì báo chết chỉ gửi người kiểm, chưa ghi vào tồn. */
export const recordedText = (crab: { pendingCheck?: string | null }, done: string) =>
  crab.pendingCheck === 'DeathReport' ? 'Đã gửi báo cáo. Chờ QC xác nhận.' : done
export const eventSourceLabel = text({ App: 'Người nuôi ghi', Qc: 'Nhân viên kiểm phẩm', Device: 'Thiết bị', System: 'Hệ thống' })

export const milestoneKindLabel = text({ Receipt: 'Nhận cua xong', MidCycle: 'Giữa vụ', Settlement: 'Quyết toán', Custom: 'Mốc riêng' })
export const costBearerLabel = text({ Batch: 'Lô chịu', Executor: 'Người nuôi tự chịu', Supplier: 'Nhà cung cấp chịu' })
export const settlementBasisLabel = text({ StandardCost: 'Theo Chi phí chuẩn', ActualCost: 'Theo chi phí thực tế' })
export const costPlanStatusLabel = text({ Draft: 'Bản nháp', Submitted: 'Đã gửi duyệt', Approved: 'Đã duyệt', Locked: 'Đã khoá', Superseded: 'Bản cũ' })

export const scopeTypeLabel = text({ Rack: 'Dàn', QcStation: 'Trạm kiểm phẩm', Holding: 'Đợt lưu nuôi', Slot: 'Hộp', Site: 'Địa điểm' })
export const calibrationKinds = [
  { value: 'scale', label: 'Cân (quả cân chuẩn)' },
  { value: 'camera', label: 'Camera' },
  { value: 'tof', label: 'Cảm biến khoảng cách' },
  { value: 'ph', label: 'Đầu dò pH (dung dịch chuẩn)' },
  { value: 'ec', label: 'Đầu dò độ mặn (dung dịch chuẩn)' },
  { value: 'position', label: 'Vị trí camera chạy dàn' },
] as const

export const logSourceLabel = text({ Manual: 'Ghi tay', FarmApi: 'Phần mềm của trại', Device: 'Thiết bị' })
export const plausibilityLabel = text({ Ok: 'Bình thường', OutOfRange: 'Ngoài khoảng đã đặt', Inconsistent: 'Không nhất quán' })
export const verdictLabel = text({ Pass: 'Đạt', Fail: 'Không đạt', NeedMoreEvidence: 'Cần bổ sung' })

export const paymentReviewStatusLabel = text({
  PendingReview: 'Chờ kiểm tra',
  Verified: 'Đã xác nhận',
  Approved: 'Đã duyệt',
  Rejected: 'Đã từ chối',
  Cancelled: 'Đã huỷ',
})
export const proofKindLabel = text({
  OperatorBankSlip: 'Uỷ nhiệm chi / CK',
  OperatorCashReceipt: 'Phiếu chi tiền mặt',
  SupplierSignedConfirmation: 'Xác nhận của vựa',
})
export const docKindLabel = text({
  HandoverReceipt: 'Biên nhận bàn giao',
  SupplierConfirmation: 'Xác nhận từ vựa',
  AdjustmentProof: 'Chứng từ điều chỉnh',
  PriceQuote: 'Báo giá đầu vào',
})
export const adjustmentKindLabel = text({
  DueDateExtension: 'Gia hạn hạn trả',
  CreditNoteReduction: 'Giảm trừ công nợ',
  PaymentReversal: 'Đảo giao dịch trả',
  Dispute: 'Tranh chấp công nợ',
})
export const exceptionStatusLabel = text({
  PendingReview: 'Chờ duyệt ngoại lệ',
  Approved: 'Đã duyệt ngoại lệ',
  Rejected: 'Từ chối ngoại lệ',
})

/** Lô đã kết thúc: không còn việc gì cho người nuôi. */
export const isEnded = (status: string) => status === 'Closed' || status === 'Cancelled' || status === 'Rejected'

/* ---------- kiểu của endpoint trả IActionResult ---------- */

/** GET /api/boxes (Features/Boxes/BoxDtos.cs). */
export interface FarmBox {
  slotCode: string
  status: string
  rowCode: string | null
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
  batchCode: string | null
  latestEvidence: { id: number; receivedAt: string; reviewStatus: string } | null
}
export interface FarmBoxPage { items: FarmBox[]; page: number; pageSize: number; total: number }

/** GET /api/operator/tranches: chỉ lấy các trường trang tổng quan cần (trang giải ngân thuộc nhóm B). */
export interface OperatorTrancheBrief { trancheId: number; batchCode: string; trancheNo: number; plannedAmount: number; canRequest: boolean }

/* ---------- tiện ích ---------- */

/** Mã HTTP của một lỗi gọi API (0 khi không phải lỗi HTTP). */
export const httpStatus = (error: unknown) => (axios.isAxiosError(error) ? error.response?.status ?? 0 : 0)

/** Ngày hôm nay theo giờ Việt Nam, dạng YYYY-MM-DD cho ô nhập ngày. */
export const todayIso = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date())

/** Ngày cách hôm nay N ngày về trước theo giờ Việt Nam, dạng YYYY-MM-DD. */
export const daysAgoIso = (days: number) =>
  new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(Date.now() - days * 86_400_000))

/** Ngày cách hôm nay N ngày về sau theo giờ Việt Nam, dạng YYYY-MM-DD. */
export const daysFromTodayIso = (days: number) =>
  new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(Date.now() + days * 86_400_000))

const VN = 'Asia/Ho_Chi_Minh'
const part = (iso: string | null | undefined, options: Intl.DateTimeFormatOptions) => {
  const d = iso ? new Date(iso) : null
  return d && !isNaN(d.getTime()) ? new Intl.DateTimeFormat('vi-VN', { ...options, timeZone: VN }).format(d) : ''
}
/** Ngày và tháng "05/11" cho nhãn trục biểu đồ. */
export const dayMonth = (iso: string | null | undefined) => part(iso, { day: '2-digit', month: '2-digit' })
/** Giờ và phút "09:30" theo giờ Việt Nam. */
export const hourMinute = (iso: string | null | undefined) => part(iso, { hour: '2-digit', minute: '2-digit', hour12: false })

export const num = (value: number | null | undefined, unit = '') => (value === null || value === undefined ? '—' : `${new Intl.NumberFormat('vi-VN').format(value)}${unit}`)

/** Vài ngày đầu của một danh sách ngày: "21/12/2026, 22/12/2026 và 5 ngày khác". */
export const dayList = (days: readonly string[], max = 7) =>
  days.slice(0, max).map((d) => formatDate(d)).join(', ') + (days.length > max ? ` và ${days.length - max} ngày khác` : '')

/** Vị trí hộp trên dàn: "Dàn 2 · tầng 1 · cột 3". */
export const boxPlace = (b: { rackNo: number | null; tierNo: number | null; columnNo: number | null }) =>
  [b.rackNo ? `Dàn ${b.rackNo}` : '', b.tierNo ? `tầng ${b.tierNo}` : '', b.columnNo ? `cột ${b.columnNo}` : ''].filter(Boolean).join(' · ')

/* ---------- ảnh chụp tại hộp ---------- */

/** Lỗi phát sinh ở trình duyệt (chưa bật định vị, chưa chọn ảnh), có câu thông báo riêng. */
export class LocalError extends Error {}

/** Câu báo lỗi cho cả lỗi của API và lỗi ở trình duyệt. */
export const actionError = (error: unknown) => (error instanceof LocalError ? error.message : errorMessage(error))

async function farmSitePosition(): Promise<{ latitude: number; longitude: number } | null> {
  try {
    const sites = (await http.get<PartySiteResponse[]>('/api/me/sites')).data
    const site =
      sites.find((s) => s.siteType === 'Farm' && s.latitude !== null && s.longitude !== null)
      ?? sites.find((s) => s.latitude !== null && s.longitude !== null)
    if (site && site.latitude !== null && site.longitude !== null) {
      return { latitude: site.latitude, longitude: site.longitude }
    }
  } catch {
    // Bỏ qua nếu không đọc được toạ độ trại.
  }
  return null
}

function isPermissionDenied(err: unknown): boolean {
  return typeof err === 'object' && err !== null && 'code' in err && (err as GeolocationPositionError).code === 1
}

async function currentPosition(): Promise<{ latitude: number; longitude: number }> {
  const hasGeo = 'geolocation' in navigator
  let lastErr: unknown = null
  if (hasGeo) {
    try {
      return await getBrowserPosition({ enableHighAccuracy: true, timeout: 6_000, maximumAge: 60_000 })
    } catch (err) {
      lastErr = err
      if (!isPermissionDenied(err)) {
        try {
          return await getBrowserPosition({ enableHighAccuracy: false, timeout: 8_000, maximumAge: 300_000 })
        } catch (retryErr) {
          lastErr = retryErr
        }
      }
    }
  }
  const fallback = await farmSitePosition()
  if (fallback) return fallback
  if (!hasGeo) {
    throw new LocalError('Trình duyệt này không có định vị nên không gửi được ảnh chụp tại hộp.')
  }
  if (isPermissionDenied(lastErr)) {
    throw new LocalError('Cần cho phép định vị. Ảnh chụp tại hộp phải kèm vị trí lúc chụp.')
  }
  throw new LocalError('Không lấy được toạ độ từ trình duyệt (mất tín hiệu định vị hoặc quá thời gian). Hãy thử lại hoặc thiết lập toạ độ trại.')
}

/**
 * Gửi ảnh chụp tại hộp (POST /api/evidence, multipart) rồi trả mã bằng chứng để gắn vào thao tác xếp hộp, thả bù hay báo cua chết.
 * API yêu cầu giờ chụp và toạ độ; giờ chụp lấy từ tệp ảnh, toạ độ lấy từ định vị của máy.
 */
export async function uploadBoxPhoto(input: {
  batchCode: string
  slotCode?: string | null
  image: File | null
  captureRequestId?: number
  boxing?: boolean
  remoteIntake?: boolean
  mortality?: boolean
  retake?: boolean
  goodsReceiptNo?: string | null
  crabCode?: string | null
  parentEvidenceId?: number | null
}): Promise<EvidenceResponse> {
  if (!input.image) throw new LocalError(input.remoteIntake ? 'Chưa có ảnh chụp kiểm đầu vào.' : input.retake ? 'Chưa có ảnh chụp lại.' : 'Chưa có ảnh chụp hộp.')
  const position = await currentPosition()
  const capturedAt = new Date(Math.min(input.image.lastModified || Date.now(), Date.now())).toISOString()
  const slotEventType = input.retake
    ? 'Retake'
    : input.mortality
      ? 'Mortality'
      : input.remoteIntake
        ? 'RemoteIntake'
        : input.boxing
          ? 'Boxed'
          : undefined
  const form = toFormData({
    BatchCode: input.batchCode,
    SlotCode: input.slotCode || undefined,
    CapturedAt: capturedAt,
    Latitude: position.latitude.toFixed(6),
    Longitude: position.longitude.toFixed(6),
    CaptureRequestId: input.captureRequestId,
    SlotEventType: slotEventType,
    GoodsReceiptNo: input.goodsReceiptNo || undefined,
    CrabCode: input.crabCode || undefined,
    ParentEvidenceId: input.parentEvidenceId,
    Image: input.image,
  })
  return (await http.post<EvidenceResponse>('/api/evidence', form)).data
}

/**
 * Gửi ảnh hộp và nhớ mã bằng chứng của ảnh vừa gửi. Khi bước ghi tiếp theo lỗi và người dùng bấm lại với cùng ảnh, cùng hộp,
 * ảnh không bị gửi lần hai (ảnh trùng sẽ bị hệ thống gắn cờ).
 */
export function usePhotoUpload() {
  const last = useRef<{ key: string; id: number } | null>(null)
  return async (input: {
    batchCode: string
    slotCode?: string | null
    image: File | null
    boxing?: boolean
    remoteIntake?: boolean
    mortality?: boolean
    retake?: boolean
    goodsReceiptNo?: string | null
    crabCode?: string | null
    parentEvidenceId?: number | null
  }): Promise<number> => {
    const f = input.image
    const mode = input.retake ? 'K' : input.mortality ? 'M' : input.remoteIntake ? 'R' : 'B'
    const key = f ? `${input.batchCode}|${input.slotCode ?? 'remote'}|${mode}|${input.goodsReceiptNo ?? ''}|${input.crabCode ?? ''}|${f.name}|${f.size}|${f.lastModified}` : ''
    if (f && last.current?.key === key) return last.current.id
    const evidence = await uploadBoxPhoto(input)
    last.current = { key, id: evidence.id }
    return evidence.id
  }
}

/** Một thao tác ghi gồm nhiều lần gọi nối tiếp (gửi ảnh rồi ghi sự kiện). Thành công thì tải lại mọi truy vấn. */
export function useAction<TRes, TBody = void>(run: (body: TBody) => Promise<TRes>, options: { success?: string | ((res: TRes) => string); onSuccess?: (res: TRes) => void } = {}) {
  const queryClient = useQueryClient()
  return useMutation<TRes, unknown, TBody>({
    retry: false,
    mutationFn: run,
    onSuccess: (res) => {
      void queryClient.invalidateQueries()
      if (options.success) toast(typeof options.success === 'function' ? options.success(res) : options.success)
      options.onSuccess?.(res)
    },
  })
}
