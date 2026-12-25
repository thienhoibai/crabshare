/* /operator/alerts — Cảnh báo của trại (GET /api/operators/me/alerts/paged) và ghi cách xử lý trước hạn phản hồi
   (POST /api/alerts/{id}/acknowledge). Phản hồi trễ hạn thì cảnh báo vẫn chuyển cho Admin theo dõi. */
import { useState } from 'react'
import { AlertTriangle, BellRing } from '../../shared/ui/icons'
import type { AcknowledgeAlertRequest, AlertPage, AlertResponse } from '../../shared/api/api.gen'
import CareLogDialog from './CareLogDialog'
import {
  DateRange, Field, OpBtn, OpConfirm, OpEmpty, OpHeading, OpIcon, OpPanel, OpTabs, Pager, QueryView, SearchBox, Select, StatusBadge, TextArea, countOf, formatDateTime, label, options, tone,
  useGet, useSend, useUrlFilters,
} from '../../shared/ui/console'
import { LotName } from '../../shared/lots/lots'

type Filter = 'todo' | 'Acknowledged' | 'Resolved' | 'all'
/** Nhóm cảnh báo gửi máy chủ của từng mục; Open gồm cả cảnh báo đã chuyển cấp. */
const GROUPS: Record<Filter, string> = { todo: 'Open', Acknowledged: 'Acknowledged', Resolved: 'Resolved', all: '' }
const isOpen = (a: AlertResponse) => a.status === 'Open' || a.status === 'Escalated'
const needsReply = (a: AlertResponse) => isOpen(a) && !a.acknowledgedAt
const isLate = (a: AlertResponse) => new Date(a.ackDeadline).getTime() < Date.now()
const vnDate = (iso: string | number) => new Date(new Date(iso).getTime() + 7 * 3600_000).toISOString().slice(0, 10)
// Thiếu nhật ký của ngày đã qua, chưa đóng: ghi bù được. Ngày hôm nay thì ghi nhật ký bình thường.
const canBackfill = (a: AlertResponse) => a.type === 'DataSilence' && isOpen(a) && vnDate(a.raisedAt) < vnDate(Date.now())

export function AcknowledgeDialog({ alert, onClose }: { alert: AlertResponse; onClose: () => void }) {
  const [note, setNote] = useState('')
  const acknowledge = useSend<AlertResponse, AcknowledgeAlertRequest>('post', `/api/alerts/${alert.id}/acknowledge`, { success: 'Đã ghi cách xử lý.', onSuccess: onClose, quietError: true })
  return (
    <OpConfirm
      title={label('alertType', alert.type)}
      sub={alert.message}
      confirmLabel="Gửi"
      pending={acknowledge.isPending}
      error={acknowledge.error}
      disabled={!note.trim()}
      onClose={onClose}
      onConfirm={() => acknowledge.mutate({ responseNote: note.trim() })}
    >
      <Field name="responseNote" label="Đã xử lý thế nào" required>
        <TextArea rows={3} value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} autoFocus />
      </Field>
      {isLate(alert) && <p className="rd-muted">Đã quá hạn phản hồi nên Admin vẫn theo dõi cảnh báo này.</p>}
    </OpConfirm>
  )
}

export default function OperatorAlerts() {
  const filters = useUrlFilters()
  const filter: Filter = filters.get('tab') in GROUPS ? filters.get('tab') as Filter : 'todo'
  const q = filters.get('q')
  const type = filters.get('type')
  const severity = filters.get('severity')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || type || severity || from || to)
  const [selected, setSelected] = useState<AlertResponse | null>(null)
  const [backfill, setBackfill] = useState<AlertResponse | null>(null)
  const alerts = useGet<AlertPage>('/api/operators/me/alerts/paged', { group: GROUPS[filter], q, type, severity, from, to, page: filters.page, pageSize: 20 }, { refetchInterval: 30_000 })
  // Chỉ cảnh báo đầu tiên cần phản hồi có nút chính, để màn hình có một việc nổi bật.
  const firstToReply = alerts.data?.items.find(needsReply)?.id

  return (
    <>
      <OpHeading eyebrow="Vận hành" title="Cảnh báo" />
      <OpTabs<Filter>
        value={filter}
        onChange={(key) => filters.set({ tab: key === 'todo' ? null : key })}
        items={[
          { key: 'todo', label: 'Đang mở', count: alerts.data && countOf(alerts.data.statuses, 'Open', 'Escalated') },
          { key: 'Acknowledged', label: 'Đã ghi nhận' },
          { key: 'Resolved', label: 'Đã xử lý' },
          { key: 'all', label: 'Tất cả' },
        ]}
      />

      <div className="op-toolbar">
        <SearchBox label="Tìm cảnh báo" placeholder="Tên Lô hoặc nội dung cảnh báo" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select aria-label="Loại cảnh báo" value={type} onChange={(e) => filters.set({ type: e.target.value })}>
          <option value="">Mọi loại cảnh báo</option>
          {options('alertType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Mức độ" value={severity} onChange={(e) => filters.set({ severity: e.target.value })}>
          <option value="">Mọi mức độ</option>
          {options('severity').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <DateRange label="Ngày phát sinh" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, type: null, severity: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>

      <QueryView query={alerts}>
        {({ items, page, pageSize, total }) => items.length === 0 ? <OpEmpty title={filtered ? 'Không có cảnh báo nào khớp' : filter === 'todo' ? 'Không có cảnh báo đang mở' : 'Không có cảnh báo nào ở mục này'} icon={<BellRing size={30} />} /> : (
          <OpPanel className="op-list">
            {items.map((a) => (
              <article key={a.id} className="op-row op-row--alert">
                <OpIcon tone={tone('severity', a.severity)} round><AlertTriangle size={20} /></OpIcon>
                <span className="op-stack" style={{ gap: 6 }}>
                  <span className="op-inline">
                    <b>{label('alertType', a.type)}</b>
                    <StatusBadge kind="severity" value={a.severity} />
                    {a.status !== 'Open' && <StatusBadge kind="alert" value={a.status} />}
                  </span>
                  <span className="rd-muted">{a.message}</span>
                  <small className={needsReply(a) && isLate(a) ? 'op-danger' : 'rd-muted'}>
                    <a className="op-link" href={`/operator/batches/${encodeURIComponent(a.batchCode)}`}><LotName code={a.batchCode} /></a>
                    {` · phát lúc ${formatDateTime(a.raisedAt)}`}
                    {needsReply(a) && ` · hạn phản hồi ${formatDateTime(a.ackDeadline)}`}
                  </small>
                  {a.responseNote && <span>Đã xử lý: {a.responseNote}</span>}
                  {a.resolutionNote && <span>Admin: {a.resolutionNote}</span>}
                </span>
                <span className="op-inline">
                  {canBackfill(a) && <OpBtn sm variant="primary" onClick={() => setBackfill(a)}>Ghi bù nhật ký</OpBtn>}
                  {needsReply(a) && <OpBtn sm variant={a.id === firstToReply && !canBackfill(a) ? 'primary' : 'ghost'} onClick={() => setSelected(a)}>Ghi cách xử lý</OpBtn>}
                </span>
              </article>
            ))}
            <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
          </OpPanel>
        )}
      </QueryView>

      {selected && <AcknowledgeDialog alert={selected} onClose={() => setSelected(null)} />}
      {backfill && <CareLogDialog batchCode={backfill.batchCode} logDate={vnDate(backfill.raisedAt)} onClose={() => { setBackfill(null); void alerts.refetch() }} />}
    </>
  )
}
