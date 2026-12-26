/* /qc/site-visits/:assignmentId — Biên bản thăm trại giữa vụ (BR-233), lập ngay tại trại bằng điện thoại.
   POST /api/qc/site-visits/{assignmentId}/report (multipart: Latitude, Longitude, BoxCodes, CrabsSeen, MissingBoxCodes, Findings, LateReason, Photo).
   Vị trí lấy từ navigator.geolocation ngay khi mở trang; máy chủ chỉ nhận biên bản lập trong vòng 2 km quanh trại đã khai.
   Trang chỉ có một việc: ghi các hộp đã xem và số cua, nhận xét, chụp ảnh, gửi. Buổi thăm giữa vụ có sẵn các hộp hệ thống giao
   (requiredBoxCodes): ghi có cua hay không cho từng hộp, số cua tự tính. Việc khác thì tự bấm chọn hộp. Biên bản trước của Lô
   (GET /api/batches/{code}/site-visits) nằm trong phần gấp lại. */
import { useCallback, useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, LocateFixed, MapPin } from '../../shared/ui/icons'
import type { BatchProgressResponse, BoxStateResponse, QcTaskResponse, SiteVisitReportResponse } from '../../shared/api/api.gen'
import {
  Field, Input, NumberInput, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpHeading, OpKv, OpLoading, OpMore, OpNote, OpPanel, OpPhoto,
  QueryView, TextArea, formatDateTime, label, useGet, useSend,
} from '../../shared/ui/console'
import { demoTools } from '../../shared/demoTools'
import { QcLocationCard } from './parts'
import { isScheduledVisit, num, useBatchHead, useQcTasks, useTaskClock } from './qc'
import VisitScheduleCard from './VisitScheduleCard'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

type Geo =
  | { state: 'asking' | 'denied' | 'unavailable' | 'unsupported' | 'insecure' }
  | { state: 'ok'; lat: number; lng: number; accuracy: number; demo?: boolean }

/** Lý do không lấy được vị trí và việc cần làm, mỗi dòng một câu ngắn. */
const GEO_MESSAGE: Record<Exclude<Geo['state'], 'ok' | 'asking'>, string> = {
  denied: 'Trình duyệt đang chặn vị trí. Mở quyền Vị trí cho trang này rồi bấm Lấy lại.',
  unavailable: 'Chưa bắt được vị trí. Ra chỗ thoáng, bật định vị rồi bấm Lấy lại.',
  unsupported: 'Trình duyệt này không lấy được vị trí. Hãy dùng trình duyệt khác.',
  insecure: 'Trang phải mở bằng địa chỉ https mới lấy được vị trí.',
}

/** Vị trí hiện tại của máy. Hỏi ngay khi mở trang, hỏi lại khi bấm nút. */
function useGeo() {
  const [geo, setGeo] = useState<Geo>({ state: 'asking' })
  const ask = useCallback(() => {
    if (!('geolocation' in navigator)) return setGeo({ state: 'unsupported' })
    if (!window.isSecureContext) return setGeo({ state: 'insecure' })
    setGeo({ state: 'asking' })
    navigator.geolocation.getCurrentPosition(
      (p) => setGeo({ state: 'ok', lat: p.coords.latitude, lng: p.coords.longitude, accuracy: p.coords.accuracy }),
      (e) => setGeo({ state: e.code === e.PERMISSION_DENIED ? 'denied' : 'unavailable' }),
      { enableHighAccuracy: true, timeout: 20_000, maximumAge: 0 },
    )
  }, [])
  useEffect(() => { ask() }, [ask])
  const useDemo = useCallback((lat: number, lng: number) => setGeo({ state: 'ok', lat, lng, accuracy: 0, demo: true }), [])
  return { geo, ask, useDemo }
}

interface ReportBody { Latitude: string; Longitude: string; BoxCodes: string; CrabsSeen: number; MissingBoxCodes?: string; Findings: string; LateReason?: string; Photo: File }

/** Các hộp hệ thống giao: mỗi hộp một dòng, ghi có cua hay không. */
function RequiredBoxes({ codes, recheck, eligibleCount, marks, onMark }: {
  codes: string[]
  recheck: string[]
  eligibleCount?: number | null
  marks: Record<string, boolean>
  onMark: (code: string, hasCrab: boolean) => void
}) {
  const checked = codes.filter((code) => code in marks).length
  const subtitle = eligibleCount !== null && eligibleCount !== undefined
    ? `Lô có ${eligibleCount} hộp đang nuôi cua sống. Hệ thống chọn 20%, làm tròn lên, tối thiểu 5 hộp. Nếu có dưới 5 hộp thì kiểm hết.`
    : 'Hệ thống chọn sẵn các hộp này. Mở từng hộp rồi ghi có cua hay không.'
  return (
    <OpPanel title={`Đã kiểm ${checked}/${codes.length} hộp`}>
      <p className="rd-muted" style={{ marginTop: 0, marginBottom: 12, fontSize: 13 }}>{subtitle}</p>
      <div className="op-stack">
        {codes.map((code) => (
          <div key={code} className="op-between" role="group" aria-label={`Hộp ${code}`}>
            <span className="op-inline">
              <b className="op-mono">{code}</b>
              {recheck.includes(code) && <OpBadge tone="warn">Kiểm lại</OpBadge>}
            </span>
            <span className="op-inline">
              {([[true, 'Có cua'], [false, 'Không có']] as const).map(([hasCrab, text]) => (
                <OpBtn
                  key={text}
                  type="button"
                  sm
                  variant={marks[code] !== hasCrab ? 'ghost' : hasCrab ? 'selected' : 'danger'}
                  aria-pressed={marks[code] === hasCrab}
                  onClick={() => onMark(code, hasCrab)}
                >
                  {text}
                </OpBtn>
              ))}
            </span>
          </div>
        ))}
      </div>
    </OpPanel>
  )
}

/** onRefused: máy chủ không nhận biên bản. Có thể một hộp vừa trống nên danh sách hộp đã đổi; tải lại việc để thấy hộp thay thế. */
function VisitForm({ task, onDone, onRefused }: { task: QcTaskResponse; onDone: (report: SiteVisitReportResponse) => void; onRefused: () => void }) {
  const required = task.requiredBoxCodes ?? []
  const eligibleCount = task.eligibleLiveBoxCount ?? null
  const isSampled = eligibleCount !== null || required.length > 0
  const noEligibleBoxes = isSampled && required.length === 0
  const assigned = required.length > 0
  const boxes = useGet<BoxStateResponse[]>(isSampled ? null : `/api/batches/${encodeURIComponent(task.batchCode)}/boxes`, undefined, { retry: false })
  const { geo, ask, useDemo } = useGeo()
  const farmLat = task.location?.latitude ?? null
  const farmLng = task.location?.longitude ?? null
  const canUseDemoLocation = demoTools && farmLat !== null && farmLng !== null
  const [picked, setPicked] = useState<string[]>([])
  const [typed, setTyped] = useState('')
  const [counted, setCounted] = useState<number | null>(null)
  const [marks, setMarks] = useState<Record<string, boolean>>({})
  const [findings, setFindings] = useState('')
  const [lateReason, setLateReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const [confirming, setConfirming] = useState(false)
  const send = useSend<SiteVisitReportResponse, ReportBody>('post', `/api/qc/site-visits/${task.assignmentId}/report`, {
    form: true,
    quietError: true,
    success: (res) => `Đã lập biên bản ${shortCode(res.reportNo)}.`,
    onSuccess: onDone,
  })

  const hasGrid = (boxes.data?.length ?? 0) > 0
  const codes = assigned ? required : hasGrid ? picked : [...new Set(typed.split(',').map((c) => c.trim()).filter(Boolean))]
  const boxCodes = codes.join(',')
  const unmarked = required.filter((code) => !(code in marks)).length
  const noCrab = required.filter((code) => marks[code] === false)
  const crabsSeen = assigned ? required.length - unmarked - noCrab.length : counted
  // DTO nhận chuỗi mã hộp dài 4 đến 4000 ký tự.
  const boxesOk = boxCodes.length >= 4 && boxCodes.length <= 4000
  const missing = [
    noEligibleBoxes && 'không còn hộp đủ điều kiện',
    geo.state !== 'ok' && 'vị trí',
    !noEligibleBoxes && !boxesOk && (boxCodes.length > 4000 ? 'bớt hộp' : 'hộp đã xem'),
    unmarked > 0 && `${unmarked} hộp chưa ghi`,
    !noEligibleBoxes && crabsSeen === null && 'số cua',
    findings.trim().length < 3 && 'nhận xét',
    task.lateReasonRequired && !lateReason.trim() && 'lý do nộp muộn',
    !photo && 'ảnh',
  ].filter(Boolean)
  const toggle = (code: string) => setPicked((old) => (old.includes(code) ? old.filter((c) => c !== code) : [...old, code]))

  return (
    <>
      {noEligibleBoxes ? (
        <OpPanel title="Hộp phải kiểm">
          <OpNote tone="warn">Không còn hộp đang nuôi đủ điều kiện kiểm. Liên hệ Admin để xử lý ngoại lệ.</OpNote>
        </OpPanel>
      ) : assigned ? (
        <RequiredBoxes codes={required} recheck={task.recheckBoxCodes ?? []} eligibleCount={eligibleCount} marks={marks} onMark={(code, hasCrab) => setMarks((old) => ({ ...old, [code]: hasCrab }))} />
      ) : <OpPanel title={hasGrid ? `Hộp đã xem · ${picked.length}` : 'Hộp đã xem'}>
        {boxes.isPending ? <OpLoading /> : hasGrid ? (
          <div className="op-boxes">
            {boxes.data?.map((b) => (
              <button
                key={b.slotCode}
                type="button"
                aria-pressed={picked.includes(b.slotCode)}
                className={`${b.crabCode ? 'is-occupied' : 'is-empty'} ${picked.includes(b.slotCode) ? 'is-on' : ''}`}
                onClick={() => toggle(b.slotCode)}
              >
                {b.slotCode}
              </button>
            ))}
          </div>
        ) : (
          <Field label="Mã hộp" hint="Cách nhau bằng dấu phẩy">
            <Input value={typed} maxLength={4000} onChange={(e) => setTyped(e.target.value)} />
          </Field>
        )}
      </OpPanel>}

      <OpPanel title="Ghi nhận" subtitle="Biên bản phải lập ngay tại trại, cách trại không quá 2 km.">
        <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (missing.length === 0) setConfirming(true) }} noValidate>
          {!isSampled && (
            <Field name="crabsSeen" label="Số cua đã thấy" required>
              <NumberInput value={counted} onChange={setCounted} unit="con" max={100000} />
            </Field>
          )}
          <Field name="findings" label="Nhận xét" required>
            <TextArea rows={3} maxLength={1000} value={findings} onChange={(e) => setFindings(e.target.value)} />
          </Field>
          {task.lateReasonRequired && (
            <Field name="lateReason" label="Lý do nộp muộn" required hint="Đã quá khung giờ hẹn, lý do được ghi vào biên bản">
              <TextArea rows={2} maxLength={300} value={lateReason} onChange={(e) => setLateReason(e.target.value)} />
            </Field>
          )}
          <Field name="photo" label="Ảnh tại trại" required>
            <OpPhoto value={photo} onChange={setPhoto} />
          </Field>
          <div className="op-between">
            {geo.state === 'asking' ? <OpBadge>Đang lấy vị trí…</OpBadge>
              : geo.state === 'ok' ? <OpBadge tone="ok">{geo.demo ? 'Đang dùng tọa độ trại (Demo)' : `Đã có vị trí · sai số ${num(geo.accuracy, 0)} m`}</OpBadge>
                : <OpBadge tone="danger">Chưa có vị trí</OpBadge>}
            <span className="op-inline">
              <OpBtn type="button" variant="ghost" sm disabled={geo.state === 'asking'} onClick={ask}><LocateFixed size={15} /> Lấy lại</OpBtn>
              {canUseDemoLocation && (
                <OpBtn type="button" variant="ghost" sm onClick={() => useDemo(farmLat, farmLng)}>
                  <MapPin size={15} /> Dùng tọa độ trại (Demo)
                </OpBtn>
              )}
            </span>
          </div>
          {geo.state !== 'ok' && geo.state !== 'asking' && <OpNote tone="danger">{GEO_MESSAGE[geo.state]}</OpNote>}
          <OpBtn type="submit" full className="rd-btn--lg" disabled={missing.length > 0}>
            <MapPin size={18} /> {missing.length > 0 ? `Còn thiếu: ${missing.join(', ')}` : 'Lập biên bản'}
          </OpBtn>
        </form>
      </OpPanel>

      {confirming && geo.state === 'ok' && photo && crabsSeen !== null && (
        <OpConfirm
          title="Gửi biên bản thăm trại"
          sub="Gửi rồi không sửa được."
          confirmLabel="Gửi biên bản"
          pending={send.isPending}
          error={send.error}
          onConfirm={() => send.mutate({
            Latitude: geo.lat.toFixed(6), Longitude: geo.lng.toFixed(6), BoxCodes: boxCodes, CrabsSeen: crabsSeen,
            MissingBoxCodes: noCrab.length > 0 ? noCrab.join(',') : undefined, Findings: findings.trim(), LateReason: lateReason.trim() || undefined, Photo: photo,
          }, { onError: onRefused })}
          onClose={() => { send.reset(); setConfirming(false) }}
        >
          <OpFacts items={[
            { label: 'Hộp đã xem', value: codes.length },
            { label: 'Cua đã thấy', value: `${crabsSeen} con` },
            ...(noCrab.length > 0 ? [{ label: 'Không thấy cua', value: noCrab.join(', '), tone: 'danger' as const }] : []),
          ]} />
        </OpConfirm>
      )}
    </>
  )
}

/** Biên bản trước của Lô, gấp lại; không có thì không hiện. */
function PastReports({ batchCode }: { batchCode: string }) {
  const reports = useGet<SiteVisitReportResponse[]>(`/api/batches/${encodeURIComponent(batchCode)}/site-visits`, undefined, { retry: false })
  if (!reports.data || reports.data.length === 0) return null
  return (
    <OpMore label="Biên bản trước" count={reports.data.length}>
      {[...reports.data].reverse().map((r) => (
        <article key={r.reportNo} className="qc-version">
          <div className="op-between">
            <b>{formatDateTime(r.visitedAt)}</b>
            <span className="op-inline" style={{ gap: 6 }}>
              {r.visitOutcome && <OpBadge tone={r.visitOutcome === 'Anomaly' ? 'danger' : 'ok'}>{label('visitOutcome', r.visitOutcome)}</OpBadge>}
              <small className="rd-muted">{r.boxCodes.length} hộp · {r.crabsSeen} con</small>
            </span>
          </div>
          {r.visitPurpose && <small className="rd-muted">{label('visitPurpose', r.visitPurpose)}</small>}
          <p>{r.findings}</p>
        </article>
      ))}
    </OpMore>
  )
}

export default function SiteVisitReportPage() {
  const { assignmentId = '' } = useParams()
  const tasks = useQcTasks()
  const [done, setDone] = useState<SiteVisitReportResponse | null>(null)
  const task = tasks.data?.find((t) => t.kind === 'SiteVisit' && String(t.assignmentId) === assignmentId)
  useTaskClock(task?.slotStartsAt, task?.slotEndsAt)
  const batchCode = done?.batchCode ?? task?.batchCode ?? null
  const head = useBatchHead(batchCode)
  const progress = useGet<BatchProgressResponse>(batchCode ? `/api/batches/${encodeURIComponent(batchCode)}/progress` : null, undefined, { retry: false })
  const back = <OpBack href="/qc/site-visits"><ArrowLeft size={16} /> Thăm trại giữa vụ</OpBack>

  if (done)
    return (
      <>
        <OpHeading crumb={back} eyebrow={<LotName code={done.batchCode} />} title="Đã lập biên bản" />
        <OpPanel
          title={`Biên bản ${shortCode(done.reportNo)}`}
          accent
          action={done.visitOutcome ? <OpBadge tone={done.visitOutcome === 'Anomaly' ? 'danger' : 'ok'}>{label('visitOutcome', done.visitOutcome)}</OpBadge> : undefined}
        >
          <OpFacts items={[
            { label: 'Cách trại', value: done.distanceToFarmM === null ? '—' : `${num(done.distanceToFarmM, 0)} m`, tone: 'ok' },
            { label: 'Hộp đã xem', value: done.boxCodes.length },
            { label: 'Cua đã thấy', value: `${done.crabsSeen} con`, tone: done.crabsSeen === 0 ? 'danger' : undefined },
          ]} />
          <a className="rd-btn rd-btn--primary rd-btn--block" href="/qc">Về danh sách việc</a>
        </OpPanel>
      </>
    )

  return (
    <QueryView query={tasks}>
      {() => (!task ? (
        <>
          <OpHeading crumb={back} eyebrow="Thăm trại giữa vụ" title="Không có việc này" />
          <OpEmpty title="Việc này đã xong hoặc không phân cho bạn" />
        </>
      ) : (
        <>
          <OpHeading crumb={back} eyebrow="Thăm trại" title={<LotName code={task.batchCode} title={head.data?.title} bare />} />
          <div className="op-split">
            <div>
              {/* Việc cũ không có canSubmit: giữ cách làm trước đây, vào thẳng biên bản. */}
              {task.canSubmit === false
                ? <VisitScheduleCard task={task} showReportLink={false} />
                : <VisitForm task={task} onDone={setDone} onRefused={() => void tasks.refetch()} />}
            </div>
            <OpAside>
              <QcLocationCard location={task.location} kind="SiteVisit" scheduled={isScheduledVisit(task)} />
              <OpKv items={[
                { label: 'Người nuôi', value: head.data?.executorName },
                { label: 'Loại cua', value: head.data ? label('crabType', head.data.crabType) : null },
                { label: 'Cua đang nuôi theo sổ', value: progress.data ? `${progress.data.crabsAlive} con` : null },
                { label: 'Số ngày nuôi', value: progress.data?.daysRaised },
              ]} />
              <PastReports batchCode={task.batchCode} />
            </OpAside>
          </div>
        </>
      ))}
    </QueryView>
  )
}
