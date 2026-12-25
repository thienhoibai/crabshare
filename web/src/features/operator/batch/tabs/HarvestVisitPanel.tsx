/* Phần người kiểm trong thẻ Thu hoạch của người nuôi: lịch hẹn, trạng thái, điều còn thiếu để bắt đầu, báo sự cố và giải trình
   hộp trống. Người nuôi không phải nhập lại lịch; chỉ bấm khi có việc cần làm. */
import { useState } from 'react'
import type { HarvestIncidentView, HarvestReportRequest, HarvestVisitView } from '../../../../shared/api/api.gen'
import {
  DateInput, Field, OpBtn, OpConfirm, OpKv, OpNote, OpPhoto, Select, TextArea, useSend,
} from '../../../../shared/ui/console'
import { EXPLANATION, IncidentList, isOpenIncident } from '../../../../shared/harvest/IncidentList'
import { atTime, inspectorState, visitWhen } from '../../../../shared/harvest/visit'
import { enc } from '../../sales/common'
import { shortCode } from '../../../../shared/lib/shortCode'
import { LotName } from '../../../../shared/lots/lots'

const SLOTS = [['S06_08', '06:00–08:00'], ['S08_10', '08:00–10:00'], ['S10_12', '10:00–12:00'], ['S14_16', '14:00–16:00'], ['S16_18', '16:00–18:00']] as const

export function HarvestVisitPanel({ view: v }: { view: HarvestVisitView }) {
  const [reporting, setReporting] = useState<'Interruption' | 'RescheduleRequest' | null>(null)
  const [explaining, setExplaining] = useState<HarvestIncidentView | null>(null)
  const path = `/api/batches/${enc(v.batchCode)}/harvest-incidents`
  const noShow = useSend<unknown, HarvestReportRequest>('post', path, { success: 'Đã báo Quản trị viên.' })
  const [state, tone] = inspectorState(v)
  const open = v.incidents.filter(isOpenIncident)
  const past = v.incidents.filter((i) => !isOpenIncident(i) && i.kind === 'MissingCrab')

  return (
    <div className="op-stack" style={{ gap: 12 }}>
      <OpKv items={[
        { label: 'Lịch hẹn người kiểm', value: visitWhen(v) },
        { label: 'Điểm hẹn', value: v.siteName ?? 'Chưa xác định' },
        { label: 'Người kiểm', value: v.qcName ?? 'Chưa có' },
        { label: 'Trạng thái', value: <span className={`op-${tone}`}>{state}</span> },
      ]} />
      {v.startBlockedReason && <OpNote tone="info">{v.startBlockedReason}</OpNote>}
      {v.waitUntil && !v.arrivedToday && <OpNote tone="info">Quản trị viên đang chờ người kiểm đã phân, sẽ kiểm tra lại lúc {atTime(v.waitUntil)}.</OpNote>}
      {v.paused && <OpNote tone="warn">Buổi kiểm đang tạm dừng{v.pauseNote ? ` · ${v.pauseNote}` : ''}. Chờ người kiểm tiếp tục hoặc được đổi người.</OpNote>}
      {(v.canReportQcMissing || v.canReportInterruption || v.canRequestReschedule) && (
        <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
          {v.canReportQcMissing && (
            <OpBtn sm variant="danger" disabled={noShow.isPending} onClick={() => noShow.mutate({ kind: 'QcNoShow' })}>Báo người kiểm chưa đến</OpBtn>
          )}
          {v.canReportInterruption && <OpBtn sm variant="ghost" onClick={() => setReporting('Interruption')}>Báo gián đoạn buổi kiểm</OpBtn>}
          {v.canRequestReschedule && <OpBtn sm variant="ghost" onClick={() => setReporting('RescheduleRequest')}>Xin đổi lịch</OpBtn>}
        </div>
      )}
      {(open.length > 0 || past.length > 0) && (
        <IncidentList incidents={[...open, ...past]} actions={(i) => (
          i.kind === 'MissingCrab' && i.status === 'Open' ? (
            <div><OpBtn sm onClick={() => setExplaining(i)}>{i.explanationChoice ? 'Bổ sung giải trình' : 'Giải trình'}</OpBtn></div>
          ) : null
        )} />
      )}
      {reporting && <ReportDialog path={path} kind={reporting} code={v.batchCode} onClose={() => setReporting(null)} />}
      {explaining && <ExplainDialog incident={explaining} onClose={() => setExplaining(null)} />}
    </div>
  )
}

function ReportDialog({ path, kind, code, onClose }: { path: string; kind: 'Interruption' | 'RescheduleRequest'; code: string; onClose: () => void }) {
  const [note, setNote] = useState('')
  const [date, setDate] = useState('')
  const [slot, setSlot] = useState('')
  const reschedule = kind === 'RescheduleRequest'
  const send = useSend<unknown, HarvestReportRequest>('post', path, { quietError: true, success: 'Đã gửi Quản trị viên.', onSuccess: onClose })
  return (
    <OpConfirm
      title={reschedule ? 'Xin đổi lịch người kiểm' : 'Báo gián đoạn buổi kiểm'}
      sub={<LotName code={code} />}
      confirmLabel="Gửi"
      pending={send.isPending}
      error={send.error}
      disabled={reschedule && !note.trim()}
      onConfirm={() => send.mutate({ kind, note: note.trim() || null, requestedDate: date || null, requestedSlotCode: slot || null })}
      onClose={onClose}
    >
      {reschedule && (
        <>
          <OpNote tone="info">Lịch hiện tại vẫn giữ cho tới khi Quản trị viên chốt lịch mới. Đổi giờ kiểm không đổi hạn nuôi.</OpNote>
          <Field name="requestedDate" label="Ngày đề nghị"><DateInput value={date} onChange={setDate} /></Field>
          <Field name="requestedSlotCode" label="Khung giờ đề nghị">
            <Select value={slot} onChange={(e) => setSlot(e.target.value)}>
              <option value="">Khung nào cũng được</option>
              {SLOTS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
            </Select>
          </Field>
        </>
      )}
      <Field name="note" label={reschedule ? 'Lý do' : 'Mô tả'} required={reschedule}>
        <TextArea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

function ExplainDialog({ incident, onClose }: { incident: HarvestIncidentView; onClose: () => void }) {
  const [choice, setChoice] = useState('')
  const [note, setNote] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const send = useSend<HarvestIncidentView, { choice: string; note: string | null; photo: File | null }>(
    'post', `/api/harvest-incidents/${incident.id}/explanation`, { form: true, quietError: true, success: 'Đã gửi giải trình.', onSuccess: onClose })
  return (
    <OpConfirm
      title="Giải trình hộp trống"
      sub={`${incident.slotCode ? `Hộp ${incident.slotCode} · ` : ''}${shortCode(incident.crabCode) ?? ''}`}
      confirmLabel="Gửi giải trình"
      pending={send.isPending}
      error={send.error}
      disabled={!choice || (choice === 'Other' && !note.trim())}
      onConfirm={() => send.mutate({ choice, note: note.trim() || null, photo })}
      onClose={onClose}
    >
      <Field name="choice" label="Tình hình" required>
        <Select value={choice} onChange={(e) => setChoice(e.target.value)}>
          <option value="">Chọn</option>
          {Object.entries(EXPLANATION).map(([value, text]) => <option key={value} value={value}>{text}</option>)}
        </Select>
      </Field>
      <Field name="note" label="Ghi chú" required={choice === 'Other'}>
        <TextArea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
      </Field>
      <OpPhoto value={photo} onChange={setPhoto} label="Ảnh kèm theo (không bắt buộc)" />
    </OpConfirm>
  )
}
