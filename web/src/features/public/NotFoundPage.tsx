import { ArrowLeft, Search } from '../../shared/ui/icons'
import SiteShell from '../../shared/layout/SiteShell'
import { OpEmpty } from '../../shared/ui/console'

export default function NotFoundPage() {
  return (
    <SiteShell narrow>
      <OpEmpty title="Không tìm thấy trang này" icon={<Search size={30} />}>
        Đường dẫn có thể đã đổi sau khi cập nhật.
        <div className="op-inline" style={{ justifyContent: 'center', marginTop: 10 }}>
          <a className="rd-btn rd-btn--primary rd-btn--sm" href="/batches">Xem các Lô đang mở</a>
          <a className="rd-btn rd-btn--ghost rd-btn--sm" href="/"><ArrowLeft size={15} /> Về trang chủ</a>
        </div>
      </OpEmpty>
    </SiteShell>
  )
}
