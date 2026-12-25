/* Chi tiết một việc trên trang Lịch QC (GET /api/admin/qc-schedule/{assignmentId}): thông tin hiện tại, các lượt phân trước đó, đường dẫn tới Lô. */
import type { QcScheduleDetail as Detail, QcScheduleItem } from '../../../shared/api/api.gen'
import { OpKv, OpModal, OpNote, OpTable, QueryView, StatusBadge, formatDate, formatDateTime, label, useGet } from '../../../shared/ui/console'
import { useLotNames } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'
import { Cell } from './shared'
import { VisitActionButtons, type VisitTarget } from './VisitActionDialog'

export const batchQcHref = (batchCode: string) => `/admin/batches/${encodeURIComponent(batchCode)}?tab=qc`

/** Buổi cân cũ chưa có khung giờ không qua bước nhận lịch, nên không đọc thành "đã nhận lịch". */
export const respondsToInvite = (row: QcScheduleItem) => row.scheduledDate !== null && row.responseStatus !== null

/** Các lượt mời và phân lại của một việc, cũ trước. */
export function ScheduleHistory({ rows }: { rows: QcScheduleItem[] }) {
  return (
    <OpTable
      rows={rows}
      rowKey={(r) => r.assignmentId}
      columns={[
        { key: 'slot', header: 'Lịch', cell: (r) => <Cell main={r.scheduledDate ? formatDate(r.scheduledDate) : 'Chưa có khung giờ'} sub={r.slotLabel} /> },
        { key: 'qc', header: 'QC', cell: (r) => <Cell main={r.qcName} sub={[r.source && label('assignmentSource', r.source), r.attemptNo && `Lượt ${r.attemptNo}`].filter(Boolean).join(' · ')} /> },
        { key: 'reply', header: 'Phản hồi', cell: (r) => (respondsToInvite(r) ? <Cell main={<StatusBadge kind="scheduleResponse" value={r.responseStatus} />} sub={r.respondedAt ? formatDateTime(r.respondedAt) : null} /> : '—') },
        { key: 'state', header: 'Kết quả', cell: (r) => <Cell main={<StatusBadge kind="qcScheduleState" value={r.state} />} sub={r.reportNo && `Biên bản ${shortCode(r.reportNo)}`} /> },
        { key: 'reason', header: 'Lý do', cell: (r) => r.reason ?? '—' },
      ]}
    />
  )
}

export default function QcScheduleDetail({ item, onClose, onAction }: { item: QcScheduleItem; onClose: () => void; onAction: (target: VisitTarget) => void }) {
  const lots = useLotNames()
  const detail = useGet<Detail>(`/api/admin/qc-schedule/${item.assignmentId}`, undefined, { staleTime: 0 })
  return (
    <OpModal wide title={`${label('qcKind', item.kind)} · ${lots.lot(item.batchCode)}`} onClose={onClose}>
      <QueryView query={detail}>
        {({ item: row, history, visit }) => (
          <div className="op-stack">
            <OpKv items={[
              { label: 'Tình trạng', value: <StatusBadge kind="qcScheduleState" value={row.state} /> },
              { label: 'Lịch hẹn', value: row.scheduledDate ? `${formatDate(row.scheduledDate)} · ${row.slotLabel}` : 'Chưa có khung giờ' },
              { label: 'QC', value: row.qcName },
              { label: 'Trại', value: [row.siteName, row.siteAddress].filter(Boolean).join(' · ') },
              { label: 'Mã việc', value: row.targetCode && shortCode(row.targetCode) },
              { label: 'Hạn trả lời', value: row.responseStatus === 'Pending' && row.responseDueAt ? formatDateTime(row.responseDueAt) : null },
              { label: 'Giao lúc', value: formatDateTime(row.assignedAt) },
              { label: 'Hoàn tất lúc', value: row.completedAt ? formatDateTime(row.completedAt) : null },
              { label: 'Biên bản', value: row.reportNo ? <a href={batchQcHref(row.batchCode)}>{shortCode(row.reportNo)}</a> : null },
            ]} />
            {visit?.reasonText && <OpNote tone="warn">{visit.reasonText}</OpNote>}
            {visit?.requestReason && <OpNote tone="info">Lý do kiểm lại: {visit.requestReason}</OpNote>}
            <ScheduleHistory rows={history} />
            <div className="op-actions">
              {visit && <VisitActionButtons batchCode={row.batchCode} actions={visit.allowedActions} onPick={onAction} />}
              <a className="rd-btn rd-btn--ghost rd-btn--sm" href={batchQcHref(row.batchCode)}>Mở Lô</a>
            </div>
          </div>
        )}
      </QueryView>
    </OpModal>
  )
}
