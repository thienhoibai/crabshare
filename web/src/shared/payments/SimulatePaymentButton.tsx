/* Nút "Giả lập đã chuyển khoản" (TH-06): công cụ demo (shared/demoTools.ts), gọi POST /api/dev/payments/simulate
   để backend đi đúng luồng webhook như ngân hàng báo có. Bản build không bật công cụ demo thì không render gì.
   Máy chủ đã bật cổng VNPay thì cũng ẩn: người trả tiền trả thật trên VNPay sandbox, không còn bấm giả lập. */
import { FlaskConical } from '../ui/icons'
import { errorMessage } from '../api/http'
import { demoTools } from '../demoTools'
import { usePaymentMethods, useSimulatePayment, type PaymentRequest } from './paymentsApi'
import './vietqr.css'

export function SimulatePaymentButton({ payment }: { payment: Pick<PaymentRequest, 'paymentRequestId' | 'referenceCode'> }) {
  const simulate = useSimulatePayment()
  const methods = usePaymentMethods()
  if (!demoTools || methods.isPending || methods.data?.vnPay) return null
  return (
    <>
      <button type="button" className="rd-btn rd-btn--ghost rd-btn--sm vq-sim" disabled={simulate.isPending}
        title="Công cụ demo: giả lập ngân hàng báo có đúng số tiền cho mã này"
        onClick={() => simulate.mutate({ paymentRequestId: payment.paymentRequestId, referenceCode: payment.referenceCode })}>
        <FlaskConical size={14} /> {simulate.isPending ? 'Đang giả lập…' : 'Giả lập đã chuyển khoản'}
      </button>
      {simulate.isError && <p className="vq-sim__error">{errorMessage(simulate.error)}</p>}
    </>
  )
}
