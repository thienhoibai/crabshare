/* Sự cố buổi kiểm thu hoạch (GET /api/admin/harvest-incidents, POST …/{id}/resolve): máy chủ lọc theo việc cần làm, tìm và chia
   trang; xem số đã chốt và phần còn lại trước khi đổi người, xử lý đúng thao tác của từng loại. Máy chủ từ chối thao tác trên dữ liệu đã cũ. */
import { useState } from 'react'
import type { AdminHarvestIncident, HarvestResolveRequest, PagedResultOfAdminHarvestIncident, QcInspectorResponse } from '../../shared/api/api.gen'
import {
  Field, Input, OpBtn, OpConfirm, OpEmpty, OpKv, OpNote, OpPanel, OpTabs, Pager, QueryView, SearchBox, Select, TextArea, formatDateTime, useGet, useSend,
} from '../../shared/ui/console'
import { IncidentList, isOpenIncident } from '../../shared/harvest/IncidentList'
import { visitWhen } from '../../shared/harvest/visit'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

type Filter = 'open' | 'today' | 'unconfirmed' | 'late' | 'gps' | 'handover' | 'missing' | 'overdue' | 'lost'

const today = () => new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date())

const FILTERS: [Filter, string][] = [
  ['open', 'Đang mở'], ['today', 'Hôm nay'], ['unconfirmed', 'Chưa xác nhận'], ['late', 'Trễ'], ['gps', 'Chờ vị trí'],
  ['handover', 'Chờ bàn giao'], ['missing', 'Thiếu cua'], ['overdue', 'Quá hạn'], ['lost', 'Đã ghi mất'],
]

type Action = 'Approve' | 'Reject' | 'Wait' | 'Replace' | 'Reschedule' | 'Dismiss' | 'Found' | 'RequestInfo' | 'ConfirmLost' | 'RecordDeath' | 'FoundAfterLost'

const ACTION: Record<Action, string> = {
  Approve: 'Chấp nhận có mặt', Reject: 'Không chấp nhận', Wait: 'Chờ người cũ', Replace: 'Đổi người kiểm', Reschedule: 'Đổi lịch',
  Dismiss: 'Đóng sự cố', Found: 'Đã tìm thấy', RequestInfo: 'Yêu cầu bổ sung', ConfirmLost: 'Xác nhận thất thoát',
  RecordDeath: 'Chuyển ghi nhận chết', FoundAfterLost: 'Tìm thấy sau khi ghi mất',
}

const BY_KIND: Record<string, Action[]> = {
  NoConfirmedQc: ['Replace', 'Reschedule'],
  QcNoShow: ['Wait', 'Replace', 'Reschedule'],
  QcUnavailable: ['Replace', 'Reschedule'],
  LocationCheck: ['Approve', 'Reject', 'Replace', 'Reschedule'],
  SiteNotReady: ['Reschedule', 'Dismiss'],
  FarmerAbsent: ['Reschedule', 'Dismiss'],
  Interruption: ['Replace', 'Reschedule', 'Dismiss'],
  Handover: ['Replace', 'Dismiss'],
  RescheduleRequest: ['Reschedule', 'Dismiss'],
  VisitMissed: ['Reschedule'],
  MissingCrab: ['Found', 'RequestInfo', 'ConfirmLost', 'RecordDeath'],
}

const actionsOf = (x: AdminHarvestIncident): Action[] => {
  const i = x.incident
  if (!isOpenIncident(i)) return i.kind === 'MissingCrab' && i.resolution === 'Lost' ? ['FoundAfterLost'] : []
  if (i.status === 'AwaitingDeathRecord') return ['Found']
  // Buổi đã bắt đầu thì máy chủ không cho đổi lịch.
  return (BY_KIND[i.kind] ?? []).filter((a) => a !== 'Reschedule' || !x.harvestStarted)
}

/** Nằm trong trang khác nên giữ bộ lọc tại chỗ, không ghi lên đường dẫn của trang đó. */
export function HarvestIncidentsPanel({ batchCode }: { batchCode?: string }) {
  const [{ filter, q, page }, setView] = useState({ filter: 'open' as Filter, q: '', page: 1 })
  const [acting, setActing] = useState<{ item: AdminHarvestIncident; action: Action } | null>(null)
  const list = useGet<PagedResultOfAdminHarvestIncident>('/api/admin/harvest-incidents',
    { filter, batchCode, q, page, pageSize: 20 }, { refetchInterval: 20_000 })
  const acknowledge = useSend<unknown, { id: number; action: 'Acknowledge' }>('post', (b) => `/api/admin/harvest-incidents/${b.id}/resolve`, { success: 'Đã nhận xử lý.' })

  return (
    <OpPanel title="Sự cố buổi thu hoạch">
      <OpTabs<Filter> items={FILTERS.map(([key, text]) => ({ key, label: text }))} value={filter} onChange={(key) => setView((v) => ({ ...v, filter: key, page: 1 }))} label="Lọc sự cố" />
      {/* Một Lô chỉ có vài sự cố nên không cần ô tìm. */}
      {!batchCode && (
        <div className="op-toolbar">
          <SearchBox label="Tìm sự cố" placeholder="Tên Lô hoặc người kiểm" value={q} onSearch={(term) => setView((v) => ({ ...v, q: term, page: 1 }))} />
        </div>
      )}
      <QueryView query={list}>
        {(data) => (
          <>
            {data.items.length === 0 && <OpEmpty title={q ? 'Không có sự cố nào khớp' : 'Không có sự cố nào trong mục này'} />}
            <div className="op-stack" style={{ gap: 14 }}>
              {data.items.map((x) => {
                const p = x.progress
                const loc = x.incident.location
                return (
                  <div key={x.incident.id} className="op-panel op-stack" style={{ padding: 14, gap: 8 }}>
                    <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
                      <a className="op-link" href={`/admin/batches/${x.incident.batchCode}`}><b><LotName code={x.incident.batchCode} /></b></a>
                      <span>{x.batchTitle}</span>
                    </div>
                    <small className="rd-muted">
                      {visitWhen({ scheduledDate: x.scheduledDate, slotLabel: x.slotCode ? x.slotCode.replace(/^S(\d\d)_(\d\d)$/, '$1:00–$2:00') : null })}
                      {' · '}{x.qcName ? `Người kiểm: ${x.qcName}` : 'Chưa có người kiểm'}
                      {' · '}đã chốt {p.decided}/{p.total}, chưa cân {p.notMeasured}, chờ duyệt {p.awaitingReview}
                      {p.awaitingSecondQc > 0 ? `, chờ người thứ hai ${p.awaitingSecondQc}` : ''}
                      {p.verifying > 0 ? `, chờ xác minh ${p.verifying}` : ''}{p.lost > 0 ? `, thất thoát ${p.lost}` : ''}
                    </small>
                    <IncidentList incidents={[x.incident]} />
                    {loc && (
                      <OpKv items={[
                        { label: 'Cách điểm hẹn', value: loc.distanceM != null ? `${loc.distanceM.toLocaleString('vi-VN')} m` : 'Không tính được' },
                        { label: 'Sai số', value: loc.accuracyM != null ? `${loc.accuracyM} m` : null },
                        {
                          label: 'Vị trí gửi lên',
                          value: loc.latitude != null && loc.longitude != null
                            ? <a className="op-link" target="_blank" rel="noopener noreferrer"
                              href={`https://www.google.com/maps/search/?api=1&query=${loc.latitude},${loc.longitude}`}>Xem bản đồ</a>
                            : 'Không có',
                        },
                      ]} />
                    )}
                    <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
                      {isOpenIncident(x.incident) && !x.incident.acknowledgedAt && (
                        <OpBtn sm variant="ghost" disabled={acknowledge.isPending} onClick={() => acknowledge.mutate({ id: x.incident.id, action: 'Acknowledge' })}>Nhận xử lý</OpBtn>
                      )}
                      {x.incident.acknowledgedAt && <small className="rd-muted">Đã nhận xử lý {formatDateTime(x.incident.acknowledgedAt)}</small>}
                      {actionsOf(x).map((action) => (
                        <OpBtn key={action} sm variant={action === 'ConfirmLost' || action === 'Reject' ? 'danger' : 'outline'}
                          onClick={() => setActing({ item: x, action })}>{ACTION[action]}</OpBtn>
                      ))}
                    </div>
                  </div>
                )
              })}
            </div>
            <Pager page={data.page} pageSize={data.pageSize} total={data.total} onChange={(to) => setView((v) => ({ ...v, page: to }))} />
          </>
        )}
      </QueryView>
      {acting && <ResolveDialog {...acting} onClose={() => setActing(null)} />}
    </OpPanel>
  )
}

const SLOTS = [['S06_08', '06:00–08:00'], ['S08_10', '08:00–10:00'], ['S10_12', '10:00–12:00'], ['S14_16', '14:00–16:00'], ['S16_18', '16:00–18:00']] as const

/** Giá trị ô datetime-local là giờ Việt Nam. */
const fromLocal = (value: string) => (value ? new Date(`${value}:00+07:00`).toISOString() : null)

function ResolveDialog({ item, action, onClose }: { item: AdminHarvestIncident; action: Action; onClose: () => void }) {
  const [note, setNote] = useState('')
  const [arrival, setArrival] = useState('')
  const [recheck, setRecheck] = useState('')
  const [followUp, setFollowUp] = useState('')
  const [date, setDate] = useState(item.incident.requestedDate ?? '')
  const [slot, setSlot] = useState(item.incident.requestedSlotCode ?? '')
  const [qc, setQc] = useState('')
  const [cause, setCause] = useState('')
  const pool = useGet<QcInspectorResponse[]>(action === 'Replace' || action === 'Reschedule' ? '/api/admin/qc-inspectors' : null)
  const send = useSend<unknown, HarvestResolveRequest>('post', `/api/admin/harvest-incidents/${item.incident.id}/resolve`,
    { quietError: true, success: 'Đã ghi kết quả xử lý.', onSuccess: onClose })

  const missing = !note.trim() || action === 'Wait' && (!arrival || !recheck) || action === 'RequestInfo' && !followUp || action === 'Reschedule' && !date

  return (
    <OpConfirm
      title={ACTION[action]}
      sub={<><LotName code={item.incident.batchCode} /> · {item.incident.kindLabel}{item.incident.crabCode ? ` · ${shortCode(item.incident.crabCode)}` : ''}</>}
      confirmLabel={ACTION[action]}
      variant={action === 'ConfirmLost' || action === 'Reject' ? 'danger' : 'primary'}
      pending={send.isPending}
      error={send.error}
      disabled={missing}
      onConfirm={() => send.mutate({
        action,
        note: note.trim(),
        cause: cause || null,
        expectedArrivalAt: fromLocal(arrival),
        recheckAt: fromLocal(recheck),
        followUpAt: fromLocal(followUp),
        date: action === 'Reschedule' ? date : null,
        slotCode: action === 'Reschedule' ? slot || null : null,
        qcUserId: qc ? Number(qc) : null,
        expectedAssignmentId: item.assignmentId,
      })}
      onClose={onClose}
    >
      {action === 'ConfirmLost' && <OpNote tone="danger">Con cua ra khỏi tồn với trạng thái thất thoát, không tính là chết hay bị loại. Không hoàn tác được.</OpNote>}
      {action === 'RecordDeath' && <OpNote tone="info">Người nuôi ghi nhận cua chết kèm bằng chứng. Sự cố đóng khi đã ghi.</OpNote>}
      {action === 'FoundAfterLost' && <OpNote tone="warn">Con cua không tự trở lại tồn bán. Việc này chuyển sang đối soát.</OpNote>}
      {action === 'Replace' && <OpNote tone="info">Người cũ mất quyền ngay. Người mới phải nhận lịch và điểm danh lại. Kết quả đã chốt giữ nguyên.</OpNote>}
      {action === 'Wait' && (
        <>
          <Field name="expectedArrivalAt" label="Dự kiến đến lúc" required><Input type="datetime-local" value={arrival} onChange={(e) => setArrival(e.target.value)} /></Field>
          <Field name="recheckAt" label="Kiểm tra lại lúc" required><Input type="datetime-local" value={recheck} onChange={(e) => setRecheck(e.target.value)} /></Field>
        </>
      )}
      {action === 'RequestInfo' && (
        <Field name="followUpAt" label="Hạn bổ sung" required><Input type="datetime-local" value={followUp} onChange={(e) => setFollowUp(e.target.value)} /></Field>
      )}
      {action === 'Reschedule' && (
        <>
          <Field name="date" label="Ngày mới" required><Input type="date" value={date} min={today()} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field name="slotCode" label="Khung giờ">
            <Select value={slot} onChange={(e) => setSlot(e.target.value)}>
              <option value="">Điều phối khẩn, không theo khung</option>
              {SLOTS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
            </Select>
          </Field>
        </>
      )}
      {(action === 'Replace' || action === 'Reschedule') && (
        <Field name="qcUserId" label="Người kiểm">
          <Select value={qc} onChange={(e) => setQc(e.target.value)}>
            <option value="">Hệ thống chọn người phù hợp</option>
            {(pool.data ?? []).map((q) => <option key={q.userId} value={q.userId}>{q.fullName}</option>)}
          </Select>
        </Field>
      )}
      {['Wait', 'Replace', 'Reschedule', 'Dismiss'].includes(action) && (
        <Field name="cause" label="Nguyên nhân">
          <Select value={cause} onChange={(e) => setCause(e.target.value)}>
            <option value="">Chưa xác định</option>
            <option value="Qc">Người kiểm</option>
            <option value="Farm">Trại</option>
            <option value="System">Hệ thống</option>
            <option value="ForceMajeure">Bất khả kháng</option>
          </Select>
        </Field>
      )}
      <Field name="note" label="Căn cứ xử lý" required><TextArea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} /></Field>
    </OpConfirm>
  )
}
