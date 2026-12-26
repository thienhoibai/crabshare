/* Vì sao lúc này không góp được ở Lô có trần mỗi người. Câu chữ trùng với câu máy chủ trả khi từ chối giữ chỗ (FundingService).
   Riêng retryTime dùng cho mọi Lô. */
import type { FundingBatchResponse } from '../../../shared/api/api.gen'
import { formatVnd } from '../../../shared/ui/console'

/** "09:31 ngày 05/03/2099", giờ Việt Nam, làm tròn lên phút để người quay lại đúng giờ này không bị từ chối lần nữa. */
export function retryTime(iso: string) {
  const at = new Date(Math.ceil(Date.parse(iso) / 60_000) * 60_000)
  const part = (options: Intl.DateTimeFormatOptions) =>
    new Intl.DateTimeFormat('vi-VN', { ...options, timeZone: 'Asia/Ho_Chi_Minh' }).format(at)
  return `${part({ hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })} ngày ${part({ day: '2-digit', month: '2-digit', year: 'numeric' })}`
}

/** Trần riêng của người này: còn được góp bao nhiêu, sau khi trừ phần đã góp và đang giữ (<paramref name="mine"/>; null khi chưa tải được). */
export function ownLimitMessage(maxPerInvestor: number, mine: number | null) {
  const limit = `Mỗi nhà đầu tư góp tối đa ${formatVnd(maxPerInvestor)} ở lô này`
  return mine === null ? limit : `${limit}. Bạn còn được góp ${formatVnd(Math.max(0, maxPerInvestor - mine))}`
}

/** Lô còn chỗ nhưng người khác đang giữ: chưa trả tiền (hết giờ thì nhả chỗ), hoặc đã trả tiền và chờ người nuôi ký. */
export const waitsForPlace = (f: FundingBatchResponse) => f.amountBlock === 'WaitingForHolds' || f.amountBlock === 'WaitingForSignatures'

export function amountBlockMessage(f: FundingBatchResponse, mine: number | null) {
  if (f.amountBlock === 'WaitingForHolds') {
    return `Phần còn trống của lô đang được người khác giữ chỗ.${f.waitUntil ? ` Thử lại sau ${retryTime(f.waitUntil)}.` : ''}`
  }
  if (f.amountBlock === 'WaitingForSignatures') {
    return `Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước.${f.waitUntil ? ` Xem lại sau ${retryTime(f.waitUntil)}.` : ''}`
  }
  if (f.amountBlock === 'InvestorLimit' && f.maxPerInvestor !== null) {
    return `${ownLimitMessage(f.maxPerInvestor, mine)}${mine !== null && f.maxPerInvestor > mine ? ', thấp hơn mức góp ít nhất của lô.' : '.'}`
  }
  return 'Lô đã nhận đủ vốn tối đa.'
}
