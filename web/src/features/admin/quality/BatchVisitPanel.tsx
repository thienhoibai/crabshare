/* Khối "Thăm trại giữa vụ" ở tab Kiểm phẩm của Lô: lịch hiện tại (kể cả khi chưa có biên bản), thao tác của Admin, lịch sử và biên bản.
   GET /api/admin/batches/{code}/mid-cycle-visit và GET /api/batches/{code}/site-visits. */
import { useState } from 'react'
import type { AdminVisitResponse, SiteVisitReportResponse } from '../../../shared/api/api.gen'
import { OpFacts, OpMore, OpNote, OpPanel, OpTable, QueryView, StatusBadge, formatDate, formatDateTime, label, useGet } from '../../../shared/ui/console'
import { shortCode } from '../../../shared/lib/shortCode'
import { ScheduleHistory } from './QcScheduleDetail'
import VisitActionDialog, { VisitActionButtons, type VisitTarget } from './VisitActionDialog'

function VisitStatus({ visit: v, onPick }: { visit: AdminVisitResponse; onPick: (target: VisitTarget) => void }) {
  const current = v.current
  const open = v.alerts.filter((a) => a.closedAt === null)
  return (
    <>
      <OpFacts items={[
        { label: 'Tình trạng', value: current ? <StatusBadge kind="qcScheduleState" value={current.state} /> : <StatusBadge kind="visitRound" value={v.state} /> },
        { label: 'Được thăm từ', value: v.eligibleAt ? formatDateTime(v.eligibleAt) : 'Chưa tính được' },
        { label: 'Lịch hẹn', value: current?.scheduledDate ? `${formatDate(current.scheduledDate)} · ${current.slotLabel}` : 'Chưa có' },
        { label: 'QC', value: current?.qcName ?? 'Chưa có' },
        ...(current?.responseStatus === 'Pending' && current.responseDueAt ? [{ label: 'Hạn trả lời', value: formatDateTime(current.responseDueAt), tone: 'warn' as const }] : []),
      ]} />
      {v.reasonText && <OpNote tone={v.state === 'NeedsAdmin' ? 'danger' : 'info'}>{v.reasonText}</OpNote>}
      {open.map((a) => <OpNote key={`${a.kind}-${a.openedAt}`} tone={a.level === 'Urgent' ? 'danger' : 'warn'}>{label('qcAlertLevel', a.level)} · {a.message}</OpNote>)}
      {v.state === 'NotDue' && <p className="rd-muted">Hệ thống bắt đầu mời QC từ 48 giờ trước thời điểm được thăm.</p>}
      <div className="op-actions">
        <VisitActionButtons batchCode={v.batchCode} actions={v.allowedActions} onPick={onPick} />
        <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/admin/qc-schedule?batch=${encodeURIComponent(v.batchCode)}`}>Xem lịch QC</a>
      </div>
      {v.handledByName && <small className="rd-muted">Xử lý gần nhất: {v.handledByName}, {formatDateTime(v.handledAt)}</small>}
      {v.history.length > 0 && <OpMore label="Các lượt phân QC" count={v.history.length}><ScheduleHistory rows={v.history} /></OpMore>}
    </>
  )
}

export default function BatchVisitPanel({ batchCode, active, qcName }: { batchCode: string; active: boolean; qcName: (userId: number) => string | null }) {
  const code = encodeURIComponent(batchCode)
  const visit = useGet<AdminVisitResponse>(active ? `/api/admin/batches/${code}/mid-cycle-visit` : null, undefined, { refetchInterval: 60_000 })
  const reports = useGet<SiteVisitReportResponse[]>(`/api/batches/${code}/site-visits`)
  const [acting, setActing] = useState<VisitTarget | null>(null)
  if (!active && (reports.data?.length ?? 0) === 0) return null
  return (
    <OpPanel region="Thăm trại giữa vụ" title="Thăm trại giữa vụ" subtitle="Biên bản thăm trại là bằng chứng của mốc giải ngân giữa vụ.">
      {active && <QueryView query={visit}>{(v) => <VisitStatus visit={v} onPick={setActing} />}</QueryView>}
      <QueryView query={reports}>
        {(rows) => (
          <OpTable
            rows={rows}
            rowKey={(r) => r.reportNo}
            empty="Chưa có biên bản thăm trại"
            columns={[
              { key: 'no', header: 'Biên bản', cell: (r) => <><b>{formatDateTime(r.visitedAt)}</b><br /><small className="op-mono rd-muted">{shortCode(r.reportNo)}</small></> },
              { key: 'qc', header: 'Người thăm', cell: (r) => qcName(r.qcUserId) },
              {
                key: 'seen', header: 'Đã xem',
                cell: (r) => <>{r.boxCodes.length} hộp, {r.crabsSeen} cua<br /><small className="rd-muted">{r.distanceToFarmM !== null ? `Cách trại ${r.distanceToFarmM} m · ` : ''}{r.boxCodes.join(', ')}</small></>,
              },
              { key: 'findings', header: 'Ghi nhận', cell: (r) => <>{r.findings}{r.lateReason && <><br /><small className="rd-muted">Nộp muộn: {r.lateReason}</small></>}</> },
              { key: 'outcome', header: 'Kết quả', cell: (r) => <StatusBadge kind="visitOutcome" value={r.visitOutcome} /> },
            ]}
          />
        )}
      </QueryView>
      {acting && <VisitActionDialog {...acting} onClose={() => setActing(null)} />}
    </OpPanel>
  )
}
