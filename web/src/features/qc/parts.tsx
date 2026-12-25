/* Mảnh giao diện nhỏ dùng chung trong cổng Nhân viên kiểm phẩm. */
import { useEffect, useState, type ReactNode } from 'react'
import { Check, ExternalLink, MapPin } from '../../shared/ui/icons'
import type { BatchGradingSummary, QcTaskLocationResponse } from '../../shared/api/api.gen'
import { OpEmpty, OpFacts, OpKv, OpNote, StatusBadge } from '../../shared/ui/console'

/**
 * Nhóm lựa chọn có nhãn (bọc RadioCards). Không dùng <label> bao ngoài như Field,
 * để bấm vào nhãn hay dòng gợi ý không tự chọn ô đầu tiên khi thao tác vội ở trại.
 */
export function Group({ title, hint, required, source, children }: { title: string; hint?: string; required?: boolean; source?: ReactNode; children: ReactNode }) {
  return (
    <div className="op-field" role="group" aria-label={title}>
      <span className="op-label">{title}{required && <b className="op-danger" aria-hidden="true">*</b>}{source}</span>
      {children}
      {hint && <span className="op-field__hint">{hint}</span>}
    </div>
  )
}

/** Địa điểm trại/trạm kiểm phẩm và người liên hệ cho đúng nhiệm vụ đang phân cho QC. */
export function QcLocationCard({ location, kind, scheduled = false, heading = true }: {
  location?: QcTaskLocationResponse | null
  kind?: string
  /** Lần thăm đã hẹn giờ và báo chủ hộ, nên không còn là kiểm tra đột xuất. */
  scheduled?: boolean
  heading?: boolean
}) {
  if (!location || (!location.siteName && !location.address && location.latitude == null && !location.contactName && !location.contactPhone)) {
    return null
  }
  const mapsUrl = location.latitude != null && location.longitude != null
    ? `https://www.google.com/maps/search/?api=1&query=${location.latitude},${location.longitude}`
    : location.address
      ? `https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(location.address)}`
      : null
  const telHref = location.contactPhone ? `tel:${location.contactPhone.replace(/[^\d+]/g, '')}` : null

  return (
    <div className="op-stack" style={{ gap: 10 }}>
      {heading && <h2 className="rd-h3">Địa điểm &amp; liên hệ</h2>}
      <OpKv items={[
        { label: 'Cơ sở', value: location.siteName },
        { label: 'Địa chỉ', value: location.address },
        { label: 'Người liên hệ', value: location.contactName },
        {
          label: 'Điện thoại',
          value: location.contactPhone && telHref
            ? <a className="op-link" href={telHref}>{location.contactPhone}</a>
            : location.contactPhone,
        },
      ]} />
      {mapsUrl && (
        <a className="rd-btn rd-btn--ghost rd-btn--sm" href={mapsUrl} target="_blank" rel="noopener noreferrer">
          <MapPin size={15} /> Chỉ đường Google Maps <ExternalLink size={14} />
        </a>
      )}
      {kind === 'SiteVisit' && (
        <OpNote tone="info">
          {scheduled
            ? 'Lập biên bản ngay tại trại: hệ thống kiểm GPS trong bán kính 2 km.'
            : 'Chỉ xác nhận khi đã đến gần trại, để việc kiểm tra là đột xuất (hệ thống kiểm GPS trong bán kính 2 km).'}
        </OpNote>
      )}
    </div>
  )
}

/** Khi nội dung thẻ vừa đổi, nút chính mới chờ một nhịp để cú nhấn đúp vào nút cũ không rơi vào nút mới. */
export function useArmed(ms = 600) {
  const [armed, setArmed] = useState(false)
  useEffect(() => {
    const timer = window.setTimeout(() => setArmed(true), ms)
    return () => window.clearTimeout(timer)
  }, [ms])
  return armed
}

/** Kết quả khi không còn con nào phải phân hạng. Trạng thái lô lấy từ máy chủ, web không tự suy ra lô đã mở bán. */
export function BatchOutcome({ summary: s }: { summary: BatchGradingSummary }) {
  const verifying = s.verifying ?? 0
  const lost = s.lost ?? 0
  return (
    <>
      {verifying > 0
        ? <OpNote tone="warn">Còn {verifying} con chờ kết luận hộp trống hoặc cua chết nên lô chưa hoàn tất. Đã chốt {s.approved + s.rejected} con.</OpNote>
        : <OpEmpty title="Đã phân hạng hết cua hiện có" icon={<Check size={26} />} />}
      <OpFacts items={[
        { label: 'Đã duyệt', value: s.approved, tone: 'ok' },
        { label: 'Loại bỏ', value: s.rejected, tone: s.rejected > 0 ? 'danger' : undefined },
        ...(lost > 0 ? [{ label: 'Thất thoát', value: lost, tone: 'danger' as const }] : []),
        { label: 'Trạng thái lô', value: <StatusBadge kind="batch" value={s.batchStatus} /> },
      ]} />
    </>
  )
}
