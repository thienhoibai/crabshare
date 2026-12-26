/** Tiền cua trả thẳng nhà cung cấp (V117): trạng thái dùng chung cho trang hộ nuôi và trang Admin. */
import type { Tone } from '../ui/console'

export const SUPPLIER_PAYOUT_STATUS: Record<string, [label: string, tone: Tone]> = {
  WaitingIntake: ['Chờ QC nhận đủ cua', 'mute'],
  Ready: ['Chờ Admin chuyển tiền', 'warn'],
  Blocked: ['Chưa chuyển được', 'warn'],
  Sending: ['Đang chờ ngân hàng', 'info'],
  Failed: ['Ngân hàng từ chối', 'danger'],
  Paid: ['Đã trả nhà cung cấp', 'ok'],
  NothingDue: ['Không còn khoản phải trả', 'ok'],
  Stopped: ['Đang đối soát dừng mua', 'warn'],
}

/** Lô trả tiền cua thẳng cho nhà cung cấp; Lô cũ hoàn tiền qua hộ nuôi. */
export const paysSupplierDirectly = (batch: { seedPayoutMode?: string | null }) => batch.seedPayoutMode === 'DirectToSupplier'
