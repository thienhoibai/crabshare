/* Thẻ "Buổi thu hoạch" của người kiểm: nhận lịch, điểm danh có xác minh vị trí, tạm dừng/tiếp tục/bàn giao, báo sự cố và kết luận
   báo cáo cua chết của người nuôi.
   Nhận lịch và điểm danh mở ngay từ khi lô còn nuôi, không phụ thuộc điều kiện cân. */
import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import type {
  DeathVerdictRequest, GradingCheckInResult, HarvestCheckInRequest, HarvestIncidentView, HarvestPauseRequest, HarvestVisitView, QcTaskLocationResponse,
} from '../../shared/api/api.gen'
import {
  Field, OpBtn, OpConfirm, OpKv, OpMore, OpNote, OpPanel, Select, TextArea, errorMessage, formatDateTime, http, toast, useSend,
} from '../../shared/ui/console'
import { MapPin } from '../../shared/ui/icons'
import { IncidentList, isDeathReport, isOpenIncident } from '../../shared/harvest/IncidentList'
import { atTime, currentLocation, inspectorState, visitWhen } from '../../shared/harvest/visit'
import { MissingCrabDialog } from './MissingCrabDialog'
import { QcLocationCard } from './parts'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

const PAUSE_REASONS = [
  ['Break', 'Nghỉ ngắn'], ['Station', 'Sự cố trạm'], ['PowerCut', 'Mất điện'], ['Handover', 'Cần bàn giao'], ['Other', 'Khác'],
] as const

type Dialog = 'decline' | 'return' | 'verify' | 'pause' | 'site' | 'missing' | null

export function HarvestVisitCard({ view: v, location, unsaved = false }: {
  view: HarvestVisitView
  location?: QcTaskLocationResponse | null
  /** Đang có số đo chưa gửi: cảnh báo trước khi tạm dừng. */
  unsaved?: boolean
}) {
  const queryClient = useQueryClient()
  const code = encodeURIComponent(v.batchCode)
  const [dialog, setDialog] = useState<Dialog>(null)
  const [reason, setReason] = useState('')
  const [pauseReason, setPauseReason] = useState<HarvestPauseRequest['reason']>('Break')
  const [siteKind, setSiteKind] = useState<'SiteNotReady' | 'FarmerAbsent'>('SiteNotReady')
  const [checkInError, setCheckInError] = useState<string | null>(null)
  const open = (next: Dialog) => { setReason(''); setDialog(next) }
  const close = () => setDialog(null)

  const respond = useSend<HarvestVisitView, { action: 'Accept' | 'Decline' | 'Return'; reason?: string; scheduleVersion: number }>(
    'post', `/api/qc/harvest-assignments/${v.assignmentId}/respond`,
    // scheduleVersion: máy chủ từ chối nếu lịch vừa đổi, để không nhận một giờ hẹn chưa nhìn thấy.
    { quietError: true, success: (_, b) => (b.action === 'Accept' ? 'Đã nhận lịch.' : 'Đã gửi.'), onSuccess: close },
  )
  const pause = useSend<HarvestVisitView, HarvestPauseRequest>('post', `/api/qc/batches/${code}/grading/pause`,
    { quietError: true, success: 'Đã tạm dừng buổi kiểm.', onSuccess: close })
  const resume = useSend<HarvestVisitView, void>('post', `/api/qc/batches/${code}/grading/resume`, { success: 'Đã tiếp tục buổi kiểm.' })
  const report = useSend<unknown, { kind: string; note: string }>('post', `/api/batches/${code}/harvest-incidents`,
    { quietError: true, success: 'Đã báo Quản trị viên.', onSuccess: close })

  /** Lấy vị trí một lần rồi gửi. Vị trí không đạt: hiện lý do, cho thử lại hoặc xin Admin xác minh. */
  const checkIn = useMutation<GradingCheckInResult, unknown, { verify: boolean; note?: string }>({
    mutationFn: async ({ verify, note }) => {
      const sample = await currentLocation()
      const body: HarvestCheckInRequest = {
        assignmentId: v.assignmentId, scheduleVersion: v.scheduleVersion, ...(sample ?? {}), requestVerification: verify, note: note || null,
      }
      return (await http.post<GradingCheckInResult>(`/api/qc/batches/${code}/grading/check-in`, body)).data
    },
    onSuccess: (result) => {
      setCheckInError(null)
      close()
      toast(result.status === 'CheckedIn' ? 'Đã điểm danh tại trại.' : 'Đã gửi Admin xác minh vị trí. Chưa tính là có mặt.',
        result.status === 'CheckedIn' ? undefined : 'info')
      void queryClient.invalidateQueries()
    },
    onError: (error) => {
      setCheckInError(errorMessage(error))
      close()
      void queryClient.invalidateQueries()
    },
  })

  const [state, tone] = inspectorState(v)
  const openIncidents = v.incidents.filter(isOpenIncident)
  const returned = openIncidents.some((i) => i.kind === 'QcUnavailable')
  const handover = v.paused && openIncidents.some((i) => i.kind === 'Handover')
  const p = v.progress

  return (
    <OpPanel accent title="Buổi thu hoạch">
      <OpKv items={[
        { label: 'Lịch hẹn', value: visitWhen(v) },
        { label: 'Điểm hẹn', value: v.siteName ?? 'Chưa xác định' },
        { label: 'Trạng thái của bạn', value: <span className={`op-${tone}`}>{state}</span> },
        { label: 'Thu hoạch', value: v.harvestStartedAt ? `Đã bắt đầu lúc ${formatDateTime(v.harvestStartedAt)}` : 'Người nuôi chưa bắt đầu' },
      ]} />
      {location && <QcLocationCard location={location} kind="GradingSession" heading={false} />}

      {v.canRespond && (
        <>
          {v.responseDueAt && <OpNote tone="warn">Trả lời trước {formatDateTime(v.responseDueAt)}.</OpNote>}
          <div className="qc-acts">
            <OpBtn disabled={respond.isPending} onClick={() => respond.mutate({ action: 'Accept', scheduleVersion: v.scheduleVersion })}>Nhận lịch</OpBtn>
            <OpBtn variant="ghost" disabled={respond.isPending} onClick={() => open('decline')}>Từ chối</OpBtn>
          </div>
        </>
      )}
      {respond.isError && !dialog && <OpNote tone="danger">{errorMessage(respond.error)}</OpNote>}

      {returned && <OpNote tone="warn">Bạn đã xin trả lịch. Chờ Quản trị viên điều phối.</OpNote>}
      {v.verificationPending && <OpNote tone="info">Đang chờ Quản trị viên xác minh vị trí. Chưa tính là đã điểm danh.</OpNote>}
      {!v.arrivedToday && v.responseStatus === 'Accepted' && !v.canCheckIn && v.checkInOpensAt && !v.harvestStartedAt && (
        v.endsAt && new Date(v.endsAt).getTime() < Date.now()
          ? <OpNote tone="warn">Đã quá khung giờ hẹn. Liên hệ Quản trị viên để đổi lịch.</OpNote>
          : <OpNote tone="info">Điểm danh mở từ {atTime(v.checkInOpensAt)}, chỉ trong ngày hẹn.</OpNote>
      )}
      {v.canCheckIn && (
        <>
          {checkInError && <OpNote tone="danger">{checkInError}</OpNote>}
          <div className="qc-acts">
            <OpBtn disabled={checkIn.isPending} onClick={() => checkIn.mutate({ verify: false })}>
              <MapPin size={17} /> {checkIn.isPending ? 'Đang lấy vị trí…' : checkInError ? 'Thử lại' : 'Tôi đã có mặt tại trại'}
            </OpBtn>
            {checkInError && !v.verificationPending && (
              <OpBtn variant="ghost" disabled={checkIn.isPending} onClick={() => open('verify')}>Yêu cầu Admin xác minh</OpBtn>
            )}
          </div>
        </>
      )}
      {v.arrivedToday && !v.harvestStartedAt && <OpNote tone="info">Đã ghi nhận bạn có mặt. Chờ người nuôi bấm Bắt đầu thu hoạch.</OpNote>}

      {v.paused && (
        <>
          <OpNote tone="warn">
            Buổi kiểm đang tạm dừng{v.pauseReason ? ` · ${PAUSE_REASONS.find(([k]) => k === v.pauseReason)?.[1] ?? v.pauseReason}` : ''}
            {v.pauseNote ? ` · ${v.pauseNote}` : ''}. Chưa mở lượt, lưu số hay duyệt được.
            {handover && !v.canResume ? ' Đang chờ Quản trị viên điều phối.' : ''}
          </OpNote>
          {v.canResume && (
            <>
              <p className="rd-muted">
                Đối chiếu trước khi tiếp tục: đã chốt {p.decided}/{p.total} · chưa cân {p.notMeasured} · chờ duyệt {p.awaitingReview}
                {p.awaitingSecondQc > 0 ? ` · chờ người kiểm thứ hai ${p.awaitingSecondQc}` : ''}{p.verifying > 0 ? ` · chờ xác minh ${p.verifying}` : ''}.
              </p>
              <div className="qc-acts"><OpBtn disabled={resume.isPending} onClick={() => resume.mutate()}>Tiếp tục buổi kiểm</OpBtn></div>
            </>
          )}
        </>
      )}

      {(v.canPause || v.canReportSiteIssue || v.canReportMissingCrab || (v.responseStatus === 'Accepted' && !v.arrivedToday && !v.harvestStartedAt && !returned)) && (
        <OpMore label="Sự cố và tạm dừng">
          <div className="qc-acts">
            {v.canPause && <OpBtn variant="ghost" onClick={() => { setPauseReason('Break'); open('pause') }}>Tạm dừng</OpBtn>}
            {v.canReportMissingCrab && <OpBtn variant="ghost" onClick={() => open('missing')}>Báo không tìm thấy cua</OpBtn>}
            {v.canReportSiteIssue && <OpBtn variant="ghost" onClick={() => open('site')}>Báo sự cố tại trại</OpBtn>}
            {v.responseStatus === 'Accepted' && !v.arrivedToday && !v.harvestStartedAt && !returned && (
              <OpBtn variant="ghost" onClick={() => open('return')}>Xin trả lịch</OpBtn>
            )}
          </div>
        </OpMore>
      )}
      {openIncidents.length > 0 && (
        <IncidentList incidents={openIncidents} actions={(i) => (isDeathReport(i) && v.canDecide ? <DeathVerdict incident={i} /> : null)} />
      )}

      {(dialog === 'decline' || dialog === 'return') && (
        <OpConfirm
          title={dialog === 'decline' ? 'Từ chối lịch kiểm' : 'Xin trả lịch đã nhận'}
          sub={<><LotName code={v.batchCode} /> · {visitWhen(v)}</>}
          confirmLabel={dialog === 'decline' ? 'Từ chối lịch' : 'Gửi yêu cầu'}
          variant="danger"
          pending={respond.isPending}
          error={respond.error}
          disabled={!reason.trim()}
          onConfirm={() => respond.mutate({ action: dialog === 'decline' ? 'Decline' : 'Return', reason: reason.trim(), scheduleVersion: v.scheduleVersion })}
          onClose={() => { respond.reset(); close() }}
        >
          {dialog === 'return' && <OpNote tone="info">Lịch vẫn là của bạn cho tới khi Quản trị viên đổi người.</OpNote>}
          <Field label="Lý do" required>
            <TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
      {dialog === 'verify' && (
        <OpConfirm
          title="Yêu cầu Admin xác minh"
          sub={<LotName code={v.batchCode} />}
          confirmLabel="Gửi yêu cầu"
          pending={checkIn.isPending}
          onConfirm={() => checkIn.mutate({ verify: true, note: reason.trim() })}
          onClose={close}
        >
          <p className="rd-muted">Vị trí hiện tại (nếu lấy được) được gửi kèm. Chưa tính là có mặt cho tới khi Admin chấp nhận.</p>
          <Field label="Ghi chú cho Admin"><TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        </OpConfirm>
      )}
      {dialog === 'pause' && (
        <OpConfirm
          title="Tạm dừng buổi kiểm"
          sub={<LotName code={v.batchCode} />}
          confirmLabel="Tạm dừng"
          pending={pause.isPending}
          error={pause.error}
          disabled={pauseReason === 'Other' && !reason.trim()}
          onConfirm={() => pause.mutate({ reason: pauseReason, note: reason.trim() || null })}
          onClose={() => { pause.reset(); close() }}
        >
          {unsaved && <OpNote tone="warn">Số vừa nhập chưa gửi. Tạm dừng thì số đó không được lưu.</OpNote>}
          <Field label="Lý do" required>
            <Select value={pauseReason} onChange={(e) => setPauseReason(e.target.value)}>
              {PAUSE_REASONS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
            </Select>
          </Field>
          {pauseReason === 'Handover' && <OpNote tone="info">Quản trị viên được báo để đổi người. Bạn không tự tiếp tục được.</OpNote>}
          <Field label="Mô tả" required={pauseReason === 'Other'}>
            <TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
      {dialog === 'site' && (
        <OpConfirm
          title="Báo sự cố tại trại"
          sub={<LotName code={v.batchCode} />}
          confirmLabel="Gửi báo cáo"
          pending={report.isPending}
          error={report.error}
          disabled={!reason.trim()}
          onConfirm={() => report.mutate({ kind: siteKind, note: reason.trim() })}
          onClose={() => { report.reset(); close() }}
        >
          <Field label="Tình trạng" required>
            <Select value={siteKind} onChange={(e) => setSiteKind(e.target.value as typeof siteKind)}>
              <option value="SiteNotReady">Trại chưa sẵn sàng</option>
              <option value="FarmerAbsent">Người nuôi vắng mặt</option>
            </Select>
          </Field>
          <Field label="Mô tả" required><TextArea rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} /></Field>
        </OpConfirm>
      )}
      {dialog === 'missing' && <MissingCrabDialog batchCode={v.batchCode} onClose={close} />}
    </OpPanel>
  )
}

/** Người nuôi báo cua chết: người kiểm xem con cua rồi xác nhận, hoặc bác kèm điều đã thấy. */
function DeathVerdict({ incident: i }: { incident: HarvestIncidentView }) {
  const [verdict, setVerdict] = useState<'confirm' | 'refuse' | null>(null)
  const [note, setNote] = useState('')
  const send = useSend<HarvestIncidentView, DeathVerdictRequest>('post', `/api/qc/harvest-incidents/${i.id}/death`, {
    quietError: true, success: (_, b) => (b.confirmed ? 'Đã ghi nhận cua chết.' : 'Đã báo người nuôi giữ cua để kiểm tiếp.'), onSuccess: () => setVerdict(null),
  })
  const sub = [i.crabCode && `Con ${shortCode(i.crabCode)}`, i.slotCode && `Hộp ${i.slotCode}`].filter(Boolean).join(' · ')
  const close = () => { send.reset(); setVerdict(null) }
  return (
    <>
      <div className="qc-acts">
        <OpBtn variant="danger" onClick={() => setVerdict('confirm')}>Xác nhận cua chết</OpBtn>
        <OpBtn variant="ghost" onClick={() => { setNote(''); setVerdict('refuse') }}>Không xác nhận</OpBtn>
      </div>
      {verdict === 'confirm' && (
        <OpConfirm title="Xác nhận cua chết" sub={sub} confirmLabel="Xác nhận cua chết" variant="danger" pending={send.isPending} error={send.error}
          onConfirm={() => send.mutate({ confirmed: true, note: null })} onClose={close}>
          <p>Con này ra khỏi tồn và hộp được trống. Không hoàn tác được.</p>
        </OpConfirm>
      )}
      {verdict === 'refuse' && (
        <OpConfirm title="Không xác nhận cua chết" sub={sub} confirmLabel="Không xác nhận" pending={send.isPending} error={send.error} disabled={!note.trim()}
          onConfirm={() => send.mutate({ confirmed: false, note: note.trim() })} onClose={close}>
          <OpNote tone="info">Con cua trở lại bước kiểm trước đó. Hộp trống thì ghi rõ ở đây rồi dùng Báo không tìm thấy cua.</OpNote>
          <Field label="Điều bạn thấy ở hộp" required>
            <TextArea rows={2} maxLength={500} value={note} onChange={(e) => setNote(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </>
  )
}
