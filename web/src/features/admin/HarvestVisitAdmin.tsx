/* Buổi kiểm thu hoạch trên trang một Lô: xem lịch và tiến độ, đổi người, dời lịch, tạm khoá buổi kiểm. Lệnh đổi mang theo phân công
   và phiên bản lịch đang thấy, nên thao tác trên dữ liệu cũ bị máy chủ từ chối. */
import { useState } from 'react'
import type {
  HarvestPauseRequest, HarvestReplaceQcRequest, HarvestRescheduleRequest, HarvestVisitView, QcInspectorResponse,
} from '../../shared/api/api.gen'
import { Field, Input, OpBtn, OpConfirm, OpKv, OpNote, OpPanel, Select, TextArea, formatDateTime, useGet, useSend } from '../../shared/ui/console'
import { atTime, inspectorState, useHarvestVisit, visitWhen } from '../../shared/harvest/visit'
import { HarvestIncidentsPanel } from './HarvestIncidents'
import { LotName } from '../../shared/lots/lots'

const SLOTS = [['S06_08', '06:00–08:00'], ['S08_10', '08:00–10:00'], ['S10_12', '10:00–12:00'], ['S14_16', '14:00–16:00'], ['S16_18', '16:00–18:00']] as const

export function HarvestVisitAdmin({ batchCode, onAssign }: { batchCode: string; onAssign: () => void }) {
  const visit = useHarvestVisit(batchCode)
  const [dialog, setDialog] = useState<{ mode: 'replace' | 'reschedule' | 'pause'; view: HarvestVisitView } | null>(null)
  const v = visit.data?.applies ? visit.data : undefined
  if (!v || (!v.scheduledDate && v.incidents.length === 0)) return null

  const [state, tone] = inspectorState(v)
  const p = v.progress
  const live = v.batchStatus === 'InProduction' || v.batchStatus === 'Harvesting' || v.batchStatus === 'Liquidating'
  return (
    <>
      <OpPanel title="Người kiểm thu hoạch">
        <OpKv items={[
          { label: 'Lịch hẹn', value: visitWhen(v) },
          { label: 'Điểm hẹn', value: v.siteName },
          { label: 'Người kiểm', value: v.qcName ?? 'Chưa phân' },
          { label: 'Trạng thái', value: <span className={`op-${tone}`}>{state}</span> },
          { label: 'Bắt đầu thu hoạch', value: v.harvestStartedAt ? formatDateTime(v.harvestStartedAt) : 'Chưa' },
          { label: 'Tiến độ', value: `Đã chốt ${p.decided}/${p.total} · chưa cân ${p.notMeasured} · chờ duyệt ${p.awaitingReview}` },
        ]} />
        {v.paused && <OpNote tone="warn">Buổi kiểm đang tạm dừng{v.pauseNote ? ` · ${v.pauseNote}` : ''}.</OpNote>}
        {v.waitUntil && !v.arrivedToday && <OpNote tone="info">Đang chờ người kiểm đã phân, kiểm tra lại lúc {atTime(v.waitUntil)}.</OpNote>}
        {live && (
          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
            {v.assignmentId === null
              ? <OpBtn sm onClick={onAssign}>Phân công người kiểm</OpBtn>
              : <OpBtn sm variant="outline" onClick={() => setDialog({ mode: 'replace', view: v })}>Đổi người kiểm</OpBtn>}
            {!v.harvestStartedAt && <OpBtn sm variant="outline" onClick={() => setDialog({ mode: 'reschedule', view: v })}>Dời lịch</OpBtn>}
            {v.canPause && <OpBtn sm variant="ghost" onClick={() => setDialog({ mode: 'pause', view: v })}>Tạm khoá buổi kiểm</OpBtn>}
          </div>
        )}
      </OpPanel>
      <HarvestIncidentsPanel batchCode={batchCode} />
      {dialog && <VisitDialog {...dialog} onClose={() => setDialog(null)} />}
    </>
  )
}

function VisitDialog({ mode, view: v, onClose }: { mode: 'replace' | 'reschedule' | 'pause'; view: HarvestVisitView; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const [qc, setQc] = useState('')
  const [date, setDate] = useState('')
  const [slot, setSlot] = useState('S08_10')
  const pool = useGet<QcInspectorResponse[]>(mode === 'pause' ? null : '/api/admin/qc-inspectors')
  const base = `/api/admin/batches/${encodeURIComponent(v.batchCode)}`
  const options = { quietError: true, onSuccess: onClose }
  const replace = useSend<HarvestVisitView, HarvestReplaceQcRequest>('post', `${base}/grading-qc/replace`, { ...options, success: 'Đã đổi người kiểm.' })
  const move = useSend<HarvestVisitView, HarvestRescheduleRequest>('post', `${base}/harvest-visit/reschedule`, { ...options, success: 'Đã dời lịch.' })
  const pause = useSend<HarvestVisitView, HarvestPauseRequest>('post', `${base}/grading/pause`, { ...options, success: 'Đã tạm khoá buổi kiểm.' })
  const active = mode === 'replace' ? replace : mode === 'reschedule' ? move : pause
  const title = mode === 'replace' ? 'Đổi người kiểm' : mode === 'reschedule' ? 'Dời lịch người kiểm' : 'Tạm khoá buổi kiểm'
  const p = v.progress

  const send = () => {
    const text = reason.trim()
    const qcUserId = qc ? Number(qc) : null
    if (mode === 'replace') replace.mutate({ expectedAssignmentId: v.assignmentId!, qcUserId, reason: text })
    else if (mode === 'reschedule') move.mutate({ date, slotCode: slot || null, reason: text, scheduleVersion: v.scheduleVersion, qcUserId })
    else pause.mutate({ reason: 'Other', note: text })
  }

  return (
    <OpConfirm
      title={title}
      sub={<><LotName code={v.batchCode} /> · {visitWhen(v)}</>}
      confirmLabel={title}
      pending={active.isPending}
      error={active.error}
      disabled={!reason.trim() || mode === 'reschedule' && !date}
      onConfirm={send}
      onClose={onClose}
    >
      {mode === 'replace' && (
        <OpNote tone="info">
          Đã chốt {p.decided}/{p.total}, còn {p.notMeasured} con chưa cân và {p.awaitingReview} con chờ duyệt. Kết quả đã chốt giữ nguyên;
          người mới phải nhận lịch và điểm danh lại.
        </OpNote>
      )}
      {mode === 'reschedule' && (
        <>
          <Field name="date" label="Ngày mới" required><Input type="date" value={date} onChange={(e) => setDate(e.target.value)} /></Field>
          <Field name="slotCode" label="Khung giờ">
            <Select value={slot} onChange={(e) => setSlot(e.target.value)}>
              <option value="">Điều phối khẩn, không theo khung</option>
              {SLOTS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
            </Select>
          </Field>
        </>
      )}
      {mode !== 'pause' && (
        <Field name="qcUserId" label="Người kiểm">
          <Select value={qc} onChange={(e) => setQc(e.target.value)}>
            <option value="">Hệ thống chọn người phù hợp</option>
            {(pool.data ?? []).map((q) => <option key={q.userId} value={q.userId}>{q.fullName}</option>)}
          </Select>
        </Field>
      )}
      <Field name={mode === 'pause' ? 'note' : 'reason'} label="Lý do" required><TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
    </OpConfirm>
  )
}
