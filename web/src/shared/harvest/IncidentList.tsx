/* Danh sách sự cố của một buổi thu hoạch: loại, trạng thái, hạn xử lý, ảnh bằng chứng và giải trình.
   Nút thao tác theo vai do nơi dùng truyền vào. */
import type { ReactNode } from 'react'
import type { HarvestIncidentView } from '../api/api.gen'
import { AuthImage, OpBadge, formatDateTime } from '../ui/console'
import { shortCode } from '../lib/shortCode'

const RESOLUTION: Record<string, string> = {
  Accepted: 'Đã có người nhận lịch', Arrived: 'Người kiểm đã đến', Approved: 'Đã chấp nhận vị trí', Rejected: 'Không chấp nhận vị trí',
  Replaced: 'Đã đổi người kiểm', Rescheduled: 'Đã đổi lịch', Resumed: 'Đã kiểm tiếp', Handled: 'Đã xử lý', Superseded: 'Không còn hiệu lực',
  Found: 'Đã tìm thấy cua', Lost: 'Xác nhận thất thoát', Dead: 'Cua đã chết', Refused: 'Không xác nhận cua chết',
  FoundAfterLost: 'Tìm thấy sau khi đã ghi mất, chờ đối soát',
}

export const EXPLANATION: Record<string, string> = {
  Found: 'Đã tìm thấy', MovedNotSynced: 'Có di chuyển chưa đồng bộ', NotFound: 'Chưa tìm thấy', Other: 'Khác',
}

export const isOpenIncident = (i: HarvestIncidentView) => i.status === 'Open' || i.status === 'AwaitingDeathRecord'
/** Người nuôi báo cua chết trong buổi kiểm: người kiểm kết luận, không phải Quản trị viên. */
export const isDeathReport = (i: HarvestIncidentView) => i.kind === 'DeathReport'

const openLabel = (i: HarvestIncidentView) =>
  i.overdue ? 'Quá hạn' : i.status === 'AwaitingDeathRecord' ? 'Chờ ghi nhận chết' : isDeathReport(i) ? 'Chờ QC xác nhận' : 'Đang xử lý'

export function IncidentList({ incidents, actions }: { incidents: HarvestIncidentView[]; actions?: (i: HarvestIncidentView) => ReactNode }) {
  return (
    <ul className="op-stack" style={{ gap: 12, listStyle: 'none', padding: 0, margin: 0 }}>
      {incidents.map((i) => {
        const open = isOpenIncident(i)
        const photo = (which: 'report' | 'explanation') => `/api/harvest-incidents/${i.id}/photo?which=${which}`
        return (
          <li key={i.id} className="op-stack" style={{ gap: 6 }} data-testid={`incident-${i.id}`}>
            <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
              <b>{i.kindLabel}{i.crabCode ? ` · ${shortCode(i.crabCode)}` : ''}{i.slotCode ? ` · hộp ${i.slotCode}` : ''}</b>
              {open
                ? <OpBadge tone={i.overdue || i.severity === 'Urgent' ? 'danger' : 'warn'}>{openLabel(i)}</OpBadge>
                : <OpBadge tone="mute">{RESOLUTION[i.resolution ?? ''] ?? 'Đã đóng'}</OpBadge>}
            </div>
            <small className="rd-muted">
              Mở lúc {formatDateTime(i.openedAt)}{open && i.dueAt ? ` · hạn xử lý ${formatDateTime(i.dueAt)}` : ''}
            </small>
            {i.note && <small>{i.note}</small>}
            {i.explanationChoice && (
              <small>Giải trình: {EXPLANATION[i.explanationChoice] ?? i.explanationChoice}{i.explanationNote ? ` · ${i.explanationNote}` : ''}</small>
            )}
            {i.resolutionNote && <small className="rd-muted">{isDeathReport(i) ? 'Người kiểm' : 'Quản trị viên'}: {i.resolutionNote}</small>}
            {(i.hasPhoto || i.hasExplanationPhoto) && (
              <div className="op-inline" style={{ gap: 8 }}>
                {i.hasPhoto && <AuthImage path={photo('report')} alt={`${isDeathReport(i) ? 'Ảnh cua chết' : 'Ảnh hộp trống'} ${shortCode(i.crabCode) ?? ''}`} square />}
                {i.hasExplanationPhoto && <AuthImage path={photo('explanation')} alt={`Ảnh giải trình ${shortCode(i.crabCode) ?? ''}`} square />}
              </div>
            )}
            {actions?.(i)}
          </li>
        )
      })}
    </ul>
  )
}
