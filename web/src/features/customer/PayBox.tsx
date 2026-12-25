/* Khung chuyển khoản VietQR của cổng khách hàng: tiền cọc đặt trước và phần còn lại sau nghiệm thu.
   Hỏi lại GET /api/payment-requests/{id} 3 giây một lần khi còn chờ; tiền về thì tải lại mọi dữ liệu và gọi onPaid. */
import { useEffect, useRef } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { usePaymentRequest, type PaymentStatus } from '../../shared/payments/paymentsApi'
import { SimulatePaymentButton } from '../../shared/payments/SimulatePaymentButton'
import { OpNote, formatVnd } from '../../shared/ui/console'
import { VietQrBox, type VietQrInfo } from '../../shared/payments/VietQrBox'

export interface PayStart extends VietQrInfo {
  paymentRequestId: number
  status: string
}

/** @param dueAt hạn khách phải trả khi mã chuyển khoản còn dùng được lâu hơn hạn đó. */
export function PayBox({ start, onPaid, dueAt }: { start: PayStart; onPaid?: () => void; dueAt?: string | null }) {
  const queryClient = useQueryClient()
  const live = usePaymentRequest(start.paymentRequestId)
  const payment: VietQrInfo = live.data ?? start
  const status = (live.data?.status ?? start.status) as PaymentStatus
  const told = useRef(false)

  useEffect(() => {
    if (status !== 'Paid' || told.current) return
    told.current = true
    void queryClient.invalidateQueries()
    onPaid?.()
  }, [status, queryClient, onPaid])

  return (
    <div className="op-stack" style={{ gap: 10 }}>
      {status === 'Pending' && !!live.data?.wrongAmountReceived && (
        <OpNote tone="danger">
          Bạn đã chuyển {formatVnd(live.data.wrongAmountReceived)}, chưa đúng số tiền cọc. Khoản này đang chờ hoàn lại cho bạn.
          Hãy chuyển lại đúng <b>{formatVnd(payment.amount)}</b> để giữ đơn.
        </OpNote>
      )}
      <VietQrBox payment={payment} status={status} manualLabel="Chuyển khoản thủ công" dueAt={dueAt} onExpire={() => void queryClient.invalidateQueries()} />
      {status === 'Pending' && <SimulatePaymentButton payment={{ paymentRequestId: start.paymentRequestId, referenceCode: payment.referenceCode }} />}
    </div>
  )
}
