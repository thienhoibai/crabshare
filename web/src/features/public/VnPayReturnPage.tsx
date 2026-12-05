/* Trang VNPay đưa khách về sau khi trả tiền (vnp_ReturnUrl = /thanh-toan/vnpay).
   Gửi nguyên các tham số vnp_* cho máy chủ kiểm chữ ký và ghi nhận, rồi báo kết quả và đưa khách quay lại chỗ đang làm dở. */
import { useQuery } from '@tanstack/react-query'
import { CircleCheck, CircleX, Clock } from '../../shared/ui/icons'
import SiteShell from '../../shared/layout/SiteShell'
import { http } from '../../shared/api/http'
import { VNPAY_BACK_KEY, type VnPayReturn } from '../../shared/payments/paymentsApi'
import { OpEmpty, OpLoading, formatVnd } from '../../shared/ui/console'

export default function VnPayReturnPage() {
  const search = window.location.search
  const fromVnPay = search.includes('vnp_')
  const result = useQuery({
    queryKey: ['payments', 'vnpay-return', search],
    queryFn: async () => (await http.get<VnPayReturn>(`/api/payments/vnpay/return${search}`)).data,
    enabled: fromVnPay,
    retry: 1,
    staleTime: Infinity,
  })
  const stored = sessionStorage.getItem(VNPAY_BACK_KEY) || '/'
  // Vừa trả xong một khoản góp vốn thì việc kế tiếp là ký hợp đồng: mở thẳng bước đó của trang góp vốn.
  const back = result.data?.paid && stored.startsWith('/nha-dau-tu/gop-von/') && !stored.includes('buoc=')
    ? `${stored}${stored.includes('?') ? '&' : '?'}buoc=hop-dong`
    : stored
  const backLink = <a className="rd-btn rd-btn--primary" href={back} style={{ marginTop: 18 }}>Quay lại trang đang làm</a>

  if (!fromVnPay) {
    return (
      <SiteShell narrow>
        <OpEmpty title="Không có kết quả thanh toán nào để hiển thị">{backLink}</OpEmpty>
      </SiteShell>
    )
  }
  if (result.isPending) return <SiteShell narrow><OpLoading label="Đang kiểm tra kết quả thanh toán…" /></SiteShell>
  if (result.isError) {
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

  const r = result.data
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
