/* Khung chuyển khoản VietQR dùng chung: góp vốn (TH-05), đơn hàng (NH-06), cọc bao tiêu.
   TL-10 §6.1: cạnh mã QR chỉ có số tiền, nội dung chuyển khoản và hạn; số tài khoản nằm sau một bước "chuyển khoản
   thủ công" kèm cảnh báo, vì chuyển tay sai nội dung thì tiền không tự khớp được. Hết hạn thì ẩn mã để không ai quét mã cũ. */
import { useEffect, useId, useRef, useState } from 'react'
import { QRCodeSVG } from 'qrcode.react'
import { Ban, Check, Clock, Copy, CreditCard, ScanLine, TriangleAlert } from '../ui/icons'
import { errorMessage } from '../api/http'
import { formatDateTime, formatVnd } from '../lib/format'
import { useCountdown } from '../ui/kit/kit'
import { usePaymentMethods, useVnPayCheckout, type PaymentStatus } from './paymentsApi'
import './vietqr.css'
import { LotName } from '../lots/lots'

/** Vừa với cả PaymentRequest (API thanh toán) lẫn OrderPayment của trang xác nhận đơn hàng. */
export interface VietQrInfo {
  referenceCode: string
  amount: number
  qrContent: string | null
  expiresAt: string
  accountNo: string
  providerName?: string
  batchCode?: string
}

/**
 * @param status trạng thái mới nhất của yêu cầu (hỏi lại bằng usePaymentRequest); mặc định Pending.
 * @param onExpire gọi một lần khi hết hạn — đồng hồ về 0 hoặc máy chủ báo Expired trước (đồng hồ máy lệch) —
 *   để trang tải lại giữ chỗ.
 * @param dueAt hạn phải trả khi ngắn hơn hạn của mã: đồng hồ đếm theo hạn này, qua hạn mã vẫn dùng được.
 */
export function VietQrBox({ payment, status = 'Pending', onExpire, manualLabel, dueAt }: {
  payment: VietQrInfo; status?: PaymentStatus; onExpire?: () => void; manualLabel?: string; dueAt?: string | null
}) {
  const until = Date.parse(payment.expiresAt)
  const cd = useCountdown(status === 'Pending' ? until : null)
  const due = useCountdown(status === 'Pending' && dueAt ? Date.parse(dueAt) : null)
  const timer = !dueAt ? { label: 'Mã hết hạn sau', text: cd.text } : due.left > 0 ? { label: 'Trả trong', text: due.text } : { label: 'Đã quá hạn trả,', text: 'mã vẫn dùng được' }
  const timedOut = status === 'Pending' && cd.left <= 0
  const ended = timedOut || status === 'Expired'
  const notified = useRef(false)
  const methods = usePaymentMethods()

  useEffect(() => {
    if (ended && !notified.current) {
      notified.current = true
      onExpire?.()
    }
  }, [ended, onExpire])

  if (status === 'Paid') {
    return (
      <div className="vq vq--state vq--done" role="status">
        <span className="vq-state__icon"><Check size={26} /></span>
        <b>Đã nhận {formatVnd(payment.amount)}</b>
        <small className="op-mono">Mã đối chiếu {payment.referenceCode}</small>
      </div>
    )
  }
  if (status === 'Cancelled') {
    return (
      <div className="vq vq--state vq--off" role="status">
        <span className="vq-state__icon"><Ban size={24} /></span>
        <b>Mã chuyển khoản đã huỷ</b>
        <p>Đừng chuyển tiền theo mã {payment.referenceCode} nữa.</p>
      </div>
    )
  }
  if (status === 'Expired' || timedOut || !payment.qrContent) {
    return (
      <div className="vq vq--state vq--off" role="status">
        <span className="vq-state__icon"><Clock size={24} /></span>
        <b>Mã QR đã hết hạn lúc {formatDateTime(payment.expiresAt)}</b>
        <p>Đừng chuyển theo mã này nữa. Lỡ chuyển thì tiền sẽ được hoàn.</p>
      </div>
    )
  }

  // Máy chủ đã bật cổng VNPay: trả tiền trên cổng VNPay (thẻ, tài khoản ngân hàng, VNPAY-QR) thay cho mã QR thử nghiệm
  if (methods.data?.vnPay) return <VnPayPanel payment={payment} timer={timer} />

  // Nội dung QR của FakePaymentGateway: không phải mã ngân hàng thật
  const sandbox = payment.qrContent.startsWith('VIETQR|SANDBOX|')
  return (
    <div className="vq">
      <div className="vq-code">
        <QRCodeSVG value={payment.qrContent} size={208} level="M" marginSize={2} className="vq-code__svg"
          title={`Mã VietQR chuyển ${formatVnd(payment.amount)}, nội dung ${payment.referenceCode}`} />
        {sandbox && <small className="vq-code__tag">Thử nghiệm</small>}
      </div>
      <div className="vq-info">
        <p className="vq-info__label">Số tiền</p>
        <p className="vq-info__amount">{formatVnd(payment.amount)}</p>
        <p className="vq-info__label">Nội dung chuyển khoản</p>
        <p className="vq-info__ref">{payment.referenceCode}</p>
        <p className="vq-timer" role="timer" aria-live="off"><Clock size={14} /> {timer.label} <b>{timer.text}</b></p>
        <p className="rd-note"><ScanLine size={14} /> {sandbox ? 'Mã thử nghiệm, không chuyển tiền thật.' : 'Quét bằng app ngân hàng, số tiền và nội dung đã điền sẵn.'}</p>
      </div>
      <ManualTransfer payment={payment} label={manualLabel} />
    </div>
  )
}

/** Trả qua cổng VNPay: bấm nút thì trình duyệt sang VNPay; trả xong VNPay đưa khách về trang kết quả (/payments/vnpay). */
function VnPayPanel({ payment, timer }: { payment: VietQrInfo; timer: { label: string; text: string } }) {
  const checkout = useVnPayCheckout()
  return (
    <div className="vq vq--vnpay">
      <div className="vq-info">
        <p className="vq-info__label">Số tiền</p>
        <p className="vq-info__amount">{formatVnd(payment.amount)}</p>
        <p className="vq-info__label">Mã thanh toán</p>
        <p className="vq-info__ref">{payment.referenceCode}</p>
        <p className="vq-timer" role="timer" aria-live="off"><Clock size={14} /> {timer.label} <b>{timer.text}</b></p>
      </div>
      <div className="vq-pay">
        <button type="button" className="rd-btn rd-btn--primary" disabled={checkout.isPending || checkout.isSuccess}
          onClick={() => checkout.mutate(payment.referenceCode)}>
          <CreditCard size={17} /> {checkout.isPending || checkout.isSuccess ? 'Đang chuyển sang VNPay…' : 'Thanh toán qua VNPay'}
        </button>
        <p className="rd-note">Trả bằng thẻ ATM, tài khoản ngân hàng hoặc quét VNPAY-QR trên cổng VNPay.</p>
        {checkout.isError && <p className="vq-sim__error" role="alert">{errorMessage(checkout.error)}</p>}
      </div>
    </div>
  )
}

function ManualTransfer({ payment, label = 'Không quét được mã? Chuyển khoản thủ công' }: { payment: VietQrInfo; label?: string }) {
  const [open, setOpen] = useState(false)
  const panel = useId()
  return (
    <div className="vq-manual">
      <button type="button" className="vq-manual__toggle" aria-expanded={open} aria-controls={panel} onClick={() => setOpen(!open)}>
        {label}
      </button>
      <div id={panel} className="vq-manual__body" hidden={!open}>
        <p className="vq-warn"><TriangleAlert size={16} />
          <span>Ghi <b>đúng</b> nội dung <b>{payment.referenceCode}</b> và đúng số tiền, nếu không tiền sẽ không tự khớp.</span>
        </p>
        <dl className="vq-manual__list">
          {payment.providerName && <><dt>Đơn vị giữ tài khoản</dt><dd>{payment.providerName}</dd></>}
          {payment.batchCode && <><dt>Tài khoản của</dt><dd><LotName code={payment.batchCode} /></dd></>}
          <dt>Số tài khoản</dt><dd><CopyText value={payment.accountNo} label="số tài khoản" /></dd>
          <dt>Số tiền</dt><dd><CopyText value={String(payment.amount)} display={formatVnd(payment.amount)} label="số tiền" /></dd>
          <dt>Nội dung</dt><dd><CopyText value={payment.referenceCode} label="nội dung chuyển khoản" /></dd>
        </dl>
      </div>
    </div>
  )
}

function CopyText({ value, display = value, label }: { value: string; display?: string; label: string }) {
  const [copied, setCopied] = useState(false)
  const copy = () => {
    void navigator.clipboard?.writeText(value).then(() => {
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1500)
    })
  }
  return (
    <span className="vq-copy">
      <b className="op-mono">{display}</b>
      <button type="button" className="rd-iconbtn" onClick={copy} aria-label={`Sao chép ${label}`}>
        {copied ? <Check size={14} /> : <Copy size={14} />}
      </button>
    </span>
  )
}
