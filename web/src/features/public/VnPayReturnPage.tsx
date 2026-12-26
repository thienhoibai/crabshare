/* Trang VNPay đưa khách về sau khi trả tiền (vnp_ReturnUrl = /payments/vnpay).
   Gửi nguyên các tham số vnp_* cho máy chủ kiểm chữ ký và ghi nhận, rồi đưa khách thẳng về trang đang làm dở kèm thông báo:
   trả xong một khoản góp vốn thì mở bước hợp đồng của trang góp vốn; trả chưa xong thì về đúng trang cũ để trả lại.
   Chỉ dừng ở trang này khi không kiểm được kết quả, chữ ký sai, hoặc không biết khách đi từ trang nào. */
import { useEffect } from 'react'
import { useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { CircleCheck, CircleX, Clock } from '../../shared/ui/icons'
import SiteShell from '../../shared/layout/SiteShell'
import { http } from '../../shared/api/http'
import { VNPAY_BACK_KEY, type VnPayReturn } from '../../shared/payments/paymentsApi'
import { OpEmpty, OpLoading, formatVnd, toast } from '../../shared/ui/console'

/** Trả xong khoản góp vốn thì mở thẳng bước hợp đồng (thay bước đang mở, nếu có): Lô cũ việc kế tiếp là ký, Lô ký trước trả sau là chờ người nuôi ký. */
export function backAfterVnPay(stored: string, paid: boolean): string {
  if (!paid || !(stored.startsWith('/investor/contribute/') || stored.startsWith('/nha-dau-tu/gop-von/'))) return stored
  const [path, query = ''] = stored.split('?')
  const params = new URLSearchParams(query)
  params.set('step', 'contract')
  return `${path}?${params.toString()}`
}

export default function VnPayReturnPage() {
  const navigate = useNavigate()
  const search = window.location.search
  const fromVnPay = search.includes('vnp_')
  const result = useQuery({
    queryKey: ['payments', 'vnpay-return', search],
    queryFn: async () => (await http.get<VnPayReturn>(`/api/payments/vnpay/return${search}`)).data,
    enabled: fromVnPay,
    retry: 1,
    staleTime: Infinity,
  })
  const stored = sessionStorage.getItem(VNPAY_BACK_KEY)
  const r = result.data
  const back = backAfterVnPay(stored || '/', Boolean(r?.paid))
  const goesBack = Boolean(r && r.signatureValid && stored)

  useEffect(() => {
    if (!r || !goesBack) return
    if (r.paid) toast(r.amount !== null ? `Đã nhận ${formatVnd(r.amount)} qua VNPay.` : 'Thanh toán VNPay thành công.')
    else toast(r.message || 'Thanh toán VNPay chưa hoàn tất.', 'danger')
    sessionStorage.removeItem(VNPAY_BACK_KEY)
    navigate(back, { replace: true })
  }, [r, goesBack, back, navigate])

  const backLink = <a className="rd-btn rd-btn--primary" href={back} style={{ marginTop: 18 }}>Quay lại trang đang làm</a>

  if (!fromVnPay) {
    return (
      <SiteShell narrow>
        <OpEmpty title="Không có kết quả thanh toán nào để hiển thị">{backLink}</OpEmpty>
      </SiteShell>
    )
  }
  if (result.isPending || goesBack) return <SiteShell narrow><OpLoading label="Đang kiểm tra kết quả thanh toán…" /></SiteShell>
  if (result.isError || !r) {
    return (
      <SiteShell narrow>
        <OpEmpty title="Chưa kiểm tra được kết quả thanh toán" icon={<Clock size={28} />}>
          Nếu tiền đã bị trừ, hệ thống sẽ tự ghi nhận khi VNPay báo về. Bạn quay lại và xem trạng thái sau ít phút.
          <br />
          {backLink}
        </OpEmpty>
      </SiteShell>
    )
  }

  return (
    <SiteShell narrow>
      <OpEmpty
        title={r.paid ? 'Thanh toán thành công' : r.signatureValid ? 'Thanh toán chưa hoàn tất' : 'Không xác thực được kết quả'}
        icon={r.paid ? <CircleCheck size={28} /> : <CircleX size={28} />}
      >
        {r.message}
        {r.amount !== null && (
          <>
            <br />
            <b>{formatVnd(r.amount)}</b>{r.referenceCode ? ` · mã thanh toán ${r.referenceCode}` : ''}
          </>
        )}
        <br />
        {backLink}
      </OpEmpty>
    </SiteShell>
  )
}
