/* Đối chiếu mã số thuế của hộ nuôi với dữ liệu Thuế (GET /api/admin/operators/{id}/tax-check). Kết quả chỉ để tham khảo,
   không tự duyệt hay từ chối hồ sơ. Chưa nối dịch vụ tra cứu thì còn lối mở trang của Tổng cục Thuế để tra tay. */
import { Copy, ExternalLink, RefreshCw, ShieldCheck } from '../../shared/ui/icons'
import type { TaxCheckResponse } from '../../shared/api/api.gen'
import { OpBadge, OpBtn, OpKv, errorMessage, toast, useGet, type Tone } from '../../shared/ui/console'
import './taxCheckCard.css'

const TAX_SITE = 'https://tracuunnt.gdt.gov.vn/tcnnt/mstdn.jsp'

function verdict(r: TaxCheckResponse): [text: string, tone: Tone] {
  if (r.status === 'NotFound') return ['Không có trong dữ liệu Thuế', 'danger']
  if (r.status !== 'Found') return ['Chưa tra được', 'mute']
  if (r.active === false) return ['Đã ngừng hoạt động', 'danger']
  if (r.nameMatches === false) return ['Tên khác hồ sơ', 'warn']
  return ['Khớp dữ liệu Thuế', 'ok']
}

export default function TaxCheckCard({ operatorId, taxCode, legalName }: { operatorId: number; taxCode: string; legalName: string }) {
  const check = useGet<TaxCheckResponse>(`/api/admin/operators/${operatorId}/tax-check`, undefined, { retry: false, staleTime: 5 * 60_000 })
  const r = check.data
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(taxCode)
      toast('Đã chép mã số.')
    } catch {
      toast('Trình duyệt không cho chép tự động. Bôi đen mã rồi chép tay.', 'danger')
    }
  }
  return (
    <section className="tax-check" aria-label="Đối chiếu dữ liệu Thuế" aria-busy={check.isFetching}>
      <header>
        <ShieldCheck size={20} aria-hidden="true" />
        <b>Đối chiếu dữ liệu Thuế</b>
        {check.isFetching ? <OpBadge>Đang tra…</OpBadge> : r && <OpBadge tone={verdict(r)[1]}>{verdict(r)[0]}</OpBadge>}
        {r?.simulated && <OpBadge tone="info">Dữ liệu mô phỏng</OpBadge>}
      </header>

      {!check.isFetching && r?.status === 'Found' && (
        <OpKv
          items={[
            { label: 'Tên đăng ký thuế', value: r.registeredName },
            { label: 'Trạng thái', value: r.registryStatus ?? (r.active ? 'Đang hoạt động' : null) },
            { label: 'Cơ quan thuế', value: r.taxDepartment },
            { label: 'Địa chỉ đăng ký', value: r.address },
          ]}
        />
      )}
      {!check.isFetching && r?.status === 'Found' && r.nameMatches === false && <p className="op-danger">Hồ sơ khai tên “{legalName}”. Kiểm tra lại giấy chứng nhận trước khi duyệt.</p>}
      {!check.isFetching && r?.status === 'NotFound' && <p>Không có người nộp thuế nào mang mã {taxCode}. Hộ mới đăng ký có thể chưa kịp lên dữ liệu.</p>}
      {!check.isFetching && r?.status === 'Unavailable' && <p>Dịch vụ tra cứu không trả lời. Thử lại sau hoặc tra tay bên dưới.</p>}
      {!check.isFetching && r?.status === 'Disabled' && <p>Chưa nối dịch vụ tra cứu tự động. Chép mã rồi tra trên trang của Thuế.</p>}
      {check.isError && !check.isFetching && <p className="op-danger">{errorMessage(check.error)}</p>}

      <div className="op-inline">
        <OpBtn sm variant="ghost" onClick={() => void copy()}><Copy size={15} /> Chép mã số</OpBtn>
        <a className="rd-btn rd-btn--ghost rd-btn--sm" href={TAX_SITE} target="_blank" rel="noreferrer"><ExternalLink size={15} /> Mở trang tra cứu Thuế</a>
        {(check.isError || (r && r.status !== 'Disabled')) && (
          <OpBtn sm variant="ghost" disabled={check.isFetching} onClick={() => void check.refetch()}><RefreshCw size={15} /> Tra lại</OpBtn>
        )}
      </div>
    </section>
  )
}
