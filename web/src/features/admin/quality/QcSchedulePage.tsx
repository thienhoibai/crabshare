/* /admin/qc-schedule — Lịch của mọi việc QC (GET /api/admin/qc-schedule) và các việc Admin phải xử lý.
   Khối "Cần xử lý" không phụ thuộc ngày hay bộ lọc đang xem. Bộ lọc nằm trên địa chỉ trang, nên đường dẫn trong thông báo
   (?batch=…) mở đúng Lô. Việc kiểm đầu vào vẫn thao tác ở trang Lô. */
import { useState } from 'react'
import { ChevronLeft, ChevronRight, Search } from '../../../shared/ui/icons'
import type { QcInspectorResponse, QcScheduleAttention, QcScheduleItem, QcScheduleResponse } from '../../../shared/api/api.gen'
import { needsAction } from '../../../shared/qc/attention'
import {
  DateInput, Input, OpBadge, OpBtn, OpEmpty, OpFacts, OpHeading, OpMore, OpNote, OpPanel, OpTable, OpTabs, Pager, QueryView, Select, StatusBadge,
  formatDate, formatDateTime, label, options, useGet, useUrlFilters,
} from '../../../shared/ui/console'
import { LotName, useLotNames } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'
import { vnDate } from '../adminPartA'
import QcScheduleDetail, { batchQcHref, respondsToInvite } from './QcScheduleDetail'
import { Cell } from './shared'
import VisitActionDialog, { VisitActionButtons, type VisitTarget } from './VisitActionDialog'

type View = 'day' | 'week' | 'wide'
const PAGE_SIZE = 25
/** Khoảng rộng: 6 tuần trước và sau, nằm trong giới hạn 92 ngày của máy chủ. */
const WIDE_DAYS = 42

const addDays = (iso: string, days: number) => new Date(Date.parse(`${iso}T00:00:00Z`) + days * 86_400_000).toISOString().slice(0, 10)
const mondayOf = (iso: string) => addDays(iso, -((new Date(`${iso}T00:00:00Z`).getUTCDay() + 6) % 7))

function rangeOf(view: View, date: string) {
  if (view === 'day') return { from: date, to: date }
  if (view === 'week') return { from: mondayOf(date), to: addDays(mondayOf(date), 6) }
  return { from: addDays(date, -WIDE_DAYS), to: addDays(date, WIDE_DAYS) }
}

function Incident({ row, onPick }: { row: QcScheduleAttention; onPick: (target: VisitTarget) => void }) {
  return (
    <li>
      <div className="ab-cell">
        <span className="op-inline">
          <StatusBadge kind="qcAlertLevel" value={row.level} />
          <b>{label('qcAttention', row.kind)}</b>
          <span><LotName code={row.batchCode} /></span>
          {row.siteName && <span>{row.siteName}</span>}
        </span>
        <span>{row.message}</span>
        <small>
          {[
            row.targetCode && `Mã việc ${shortCode(row.targetCode)}`,
            row.eligibleAt && `Mốc thăm trại ${formatDateTime(row.eligibleAt)}`,
            row.qcName && `QC: ${row.qcName}`,
            row.responseDueAt && `Hạn trả lời ${formatDateTime(row.responseDueAt)}`,
          ].filter(Boolean).join(' · ')}
        </small>
      </div>
      <div className="op-inline">
        <VisitActionButtons batchCode={row.batchCode} actions={row.allowedActions} onPick={onPick} />
        <a className="rd-btn rd-btn--ghost rd-btn--sm" href={batchQcHref(row.batchCode)}>Mở Lô</a>
      </div>
    </li>
  )
}

function AttentionPanel({ rows, batch, onPick }: { rows: QcScheduleAttention[]; batch: string; onPick: (target: VisitTarget) => void }) {
  // Mở từ thông báo của một Lô: đưa việc của Lô đó lên đầu, thứ tự còn lại giữ như máy chủ trả.
  const ofBatch = (row: QcScheduleAttention) => (batch && row.batchCode === batch ? 0 : 1)
  const sorted = [...rows].sort((a, b) => ofBatch(a) - ofBatch(b))
  const todo = sorted.filter(needsAction)
  const noSlot = sorted.filter((r) => !needsAction(r))
  const list = (items: QcScheduleAttention[]) => (
    <ul className="ab-incidents">
      {items.map((r) => <Incident key={`${r.kind}-${r.batchCode}-${r.assignmentId ?? r.roundKey ?? r.targetCode}`} row={r} onPick={onPick} />)}
    </ul>
  )
  return (
    <OpPanel region="Cần xử lý" title={todo.length > 0 ? `Cần xử lý · ${todo.length}` : 'Cần xử lý'} accent={todo.length > 0}>
      {todo.length > 0 ? list(todo) : <OpEmpty title="Không có việc nào cần xử lý" />}
      {noSlot.length > 0 && <OpMore label="Chưa có khung giờ" count={noSlot.length}>{list(noSlot)}</OpMore>}
    </OpPanel>
  )
}

/** Cột phản hồi: hạn trả lời khi còn chờ, thời điểm trả lời khi đã có. */
function reply(row: QcScheduleItem) {
  if (!respondsToInvite(row)) return '—'
  if (row.responseStatus === 'Pending') return row.responseDueAt ? `Hạn ${formatDateTime(row.responseDueAt)}` : 'Chờ trả lời'
  return <Cell main={label('scheduleResponse', row.responseStatus)} sub={row.respondedAt ? formatDateTime(row.respondedAt) : null} />
}

export default function QcSchedulePage() {
  const filters = useUrlFilters()
  const batch = filters.get('batch')
  const lots = useLotNames(!!batch)
  // Đường dẫn trong thông báo mang mã Lô; ô tìm hiện tên của Lô đó.
  const batchName = batch && lots.name(batch)
  const site = filters.get('site')
  const picked = filters.get('view')
  // Tìm theo Lô mà chưa chọn khoảng ngày thì xem rộng, vì lịch của Lô hiếm khi rơi đúng hôm nay.
  const view: View = picked === 'day' || picked === 'week' || picked === 'wide' ? picked : batch ? 'wide' : 'day'
  const date = /^\d{4}-\d{2}-\d{2}$/.test(filters.get('date')) ? filters.get('date') : vnDate()
  const range = rangeOf(view, date)
  const filtered = ['batch', 'site', 'qc', 'kind', 'state'].some((key) => filters.get(key))

  const schedule = useGet<QcScheduleResponse>('/api/admin/qc-schedule', {
    ...range, batch, site, qcUserId: filters.get('qc'), kind: filters.get('kind'), state: filters.get('state'), page: filters.page, pageSize: PAGE_SIZE,
  }, { refetchInterval: 60_000 })
  const inspectors = useGet<QcInspectorResponse[]>('/api/admin/qc-inspectors')
  const [viewing, setViewing] = useState<QcScheduleItem | null>(null)
  const [acting, setActing] = useState<VisitTarget | null>(null)
  const act = (target: VisitTarget) => { setViewing(null); setActing(target) }
  const step = view === 'week' ? { days: 7, unit: 'Tuần' } : { days: 1, unit: 'Ngày' }

  return (
    <>
      <OpHeading eyebrow="Chất lượng" title="Lịch QC" />
      <QueryView query={schedule}>
        {(data) => (
          <>
            {!data.autoAssignOn && (
              <OpNote tone="warn">
                Tự động phân QC đang tắt. Hệ thống vẫn nhắc khi tới kỳ, nhưng Admin phải tự bố trí từng lịch. <a href="/admin/parameters">Mở tham số nền tảng</a>
              </OpNote>
            )}
            <AttentionPanel rows={data.attention} batch={batch} onPick={act} />
          </>
        )}
      </QueryView>

      <div className="op-toolbar">
        <OpTabs
          label="Khoảng ngày"
          value={view}
          onChange={(next) => filters.set({ view: next })}
          items={[{ key: 'day', label: 'Ngày' }, { key: 'week', label: 'Tuần' }, { key: 'wide', label: '6 tuần trước và sau' }]}
        />
        {view !== 'wide' && (
          <span className="op-inline">
            <button type="button" className="rd-iconbtn" aria-label={`${step.unit} trước`} onClick={() => filters.set({ view, date: addDays(date, -step.days) })}><ChevronLeft size={18} /></button>
            <DateInput value={date} onChange={(next) => next && filters.set({ view, date: next })} aria-label="Ngày xem" />
            <button type="button" className="rd-iconbtn" aria-label={`${step.unit} sau`} onClick={() => filters.set({ view, date: addDays(date, step.days) })}><ChevronRight size={18} /></button>
          </span>
        )}
        {date !== vnDate() && <OpBtn type="button" sm variant="ghost" onClick={() => filters.set({ date: null })}>Hôm nay</OpBtn>}
      </div>

      <form
        className="op-toolbar"
        onSubmit={(e) => {
          e.preventDefault()
          const form = new FormData(e.currentTarget)
          filters.set({ batch: String(form.get('batch')).trim(), site: String(form.get('site')).trim() })
        }}
      >
        <Input key={`batch-${batchName}`} name="batch" type="search" aria-label="Tên Lô" placeholder="Tên Lô" maxLength={100} defaultValue={batchName} />
        <Input key={`site-${site}`} name="site" type="search" aria-label="Tên trại" placeholder="Tên trại" maxLength={100} defaultValue={site} />
        <button type="submit" className="rd-iconbtn" aria-label="Tìm"><Search size={17} /></button>
        <Select aria-label="Nhân viên QC" value={filters.get('qc')} onChange={(e) => filters.set({ qc: e.target.value })}>
          <option value="">Mọi QC</option>
          {(inspectors.data ?? []).map((q) => <option key={q.userId} value={q.userId}>{q.fullName}</option>)}
        </Select>
        <Select aria-label="Loại việc" value={filters.get('kind')} onChange={(e) => filters.set({ kind: e.target.value })}>
          <option value="">Mọi loại việc</option>
          {options('qcKind').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Tình trạng" value={filters.get('state')} onChange={(e) => filters.set({ state: e.target.value })}>
          <option value="">Mọi tình trạng</option>
          {options('qcScheduleState').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        {filtered && <OpBtn type="button" sm variant="ghost" onClick={() => filters.set({ batch: null, site: null, qc: null, kind: null, state: null })}>Bỏ lọc</OpBtn>}
      </form>

      <QueryView query={schedule}>
        {(data) => {
          const t = data.totals
          return (
            <OpPanel
              title={filters.get('state') === 'NoSlot' ? 'Việc chưa có khung giờ'
                : data.from === data.to ? `Lịch ngày ${formatDate(data.from)}` : `Lịch từ ${formatDate(data.from)} đến ${formatDate(data.to)}`}
            >
              <OpFacts items={[
                { label: 'Tổng số việc', value: t.total },
                { label: 'Chờ xác nhận', value: t.pending, tone: t.pending ? 'warn' : undefined },
                { label: 'Đã nhận lịch', value: t.accepted },
                { label: 'Đang kiểm', value: t.inProgress },
                { label: 'Quá giờ', value: t.overdue, tone: t.overdue ? 'danger' : undefined },
                { label: 'Hoàn tất', value: t.completed },
                { label: 'Có bất thường', value: t.anomaly, tone: t.anomaly ? 'danger' : undefined },
              ]} />
              {t.proposed > 0 && <OpNote tone="info">{t.proposed} đề nghị đổi lịch đang chờ QC trả lời, chưa tính vào tổng vì lịch cũ vẫn giữ.</OpNote>}
              <OpTable
                rows={data.items}
                rowKey={(r) => r.assignmentId}
                empty={filtered ? 'Không có việc nào khớp bộ lọc' : 'Không có lịch nào trong khoảng này'}
                columns={[
                  { key: 'slot', header: 'Ngày và khung', cell: (r) => (r.scheduledDate ? <Cell main={formatDate(r.scheduledDate)} sub={r.slotLabel} /> : <span className="rd-muted">Chưa có khung giờ</span>) },
                  { key: 'batch', header: 'Lô', cell: (r) => <Cell main={<a href={batchQcHref(r.batchCode)}><LotName code={r.batchCode} bare /></a>} sub={r.targetCode && `Mã việc ${shortCode(r.targetCode)}`} /> },
                  { key: 'site', header: 'Trại', cell: (r) => r.siteName ?? '—' },
                  { key: 'kind', header: 'Loại việc', cell: (r) => <Cell main={label('qcKind', r.kind)} sub={r.purpose && r.purpose !== 'MidCycle' ? label('schedulePurpose', r.purpose) : null} /> },
                  { key: 'qc', header: 'QC', cell: (r) => r.qcName },
                  { key: 'reply', header: 'Phản hồi', cell: reply },
                  { key: 'state', header: 'Tiến độ', cell: (r) => (r.state === 'NoSlot' ? <OpBadge>Đã giao</OpBadge> : <StatusBadge kind="qcScheduleState" value={r.state} />) },
                  { key: 'action', header: '', cell: (r) => <OpBtn sm variant="ghost" onClick={() => setViewing(r)}>Chi tiết</OpBtn> },
                ]}
              />
              <Pager page={data.page} pageSize={data.pageSize} total={data.total} onChange={(page) => filters.set({ page })} />
            </OpPanel>
          )
        }}
      </QueryView>


      {viewing && <QcScheduleDetail item={viewing} onClose={() => setViewing(null)} onAction={act} />}
      {acting && <VisitActionDialog {...acting} onClose={() => setActing(null)} />}
    </>
  )
}
