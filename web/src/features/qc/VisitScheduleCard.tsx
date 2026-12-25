/* Thẻ một lần thăm trại giữa vụ có lịch hẹn: ngày, khung, địa điểm, hạn trả lời, và các nút nhận, từ chối, báo bận, lập biên bản.
   POST /api/qc/site-visits/{assignmentId}/response. Nút nào hiện do máy chủ quyết định (canRespond, canWithdraw, canSubmit). */
import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Check, MapPin, X } from '../../shared/ui/icons'
import type { QcTaskResponse, SiteVisitDecisionRequest, SiteVisitDecisionResponse } from '../../shared/api/api.gen'
import {
  Field, OpBadge, OpBtn, OpConfirm, OpNote, RadioCards, StatusBadge, TextArea, errorMessage, formatDate, formatDateTime, useSend,
} from '../../shared/ui/console'
import { useBatchHead, useTaskClock } from './qc'

type Refusal = 'Decline' | 'Withdraw'
type DeclineScope = 'Slot' | 'Visit'

export default function VisitScheduleCard({ task, showReportLink = true }: { task: QcTaskResponse; showReportLink?: boolean }) {
  const queryClient = useQueryClient()
  const head = useBatchHead(task.batchCode)
  const nowMs = useTaskClock(task.responseDueAt, task.slotStartsAt, task.slotEndsAt)
  const [refusing, setRefusing] = useState<Refusal | null>(null)
  const [scope, setScope] = useState<DeclineScope>('Slot')
  const [reason, setReason] = useState('')
  const reload = () => void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
  const close = () => { setRefusing(null); setReason(''); setScope('Slot'); send.reset() }
  const send = useSend<SiteVisitDecisionResponse, SiteVisitDecisionRequest>('post', `/api/qc/site-visits/${task.assignmentId}/response`, {
    quietError: true,
    success: (_, body) => (body.decision === 'Accept' ? `Đã nhận lịch thăm trại Lô ${task.batchCode}.`
      : body.decision === 'Decline' ? `Đã từ chối lịch thăm trại Lô ${task.batchCode}.` : `Đã báo bận lịch thăm trại Lô ${task.batchCode}.`),
    onSuccess: close,
  })
  const answer = (body: Omit<SiteVisitDecisionRequest, 'scheduleVersion'>) => send.mutate({ ...body, scheduleVersion: task.scheduleVersion ?? null }, { onError: reload })

  const accepted = task.responseStatus === 'Accepted'
  const expired = !accepted && (!task.canRespond || (!!task.responseDueAt && nowMs >= Date.parse(task.responseDueAt)))
  const slot = `${formatDate(task.scheduledDate)} · ${task.scheduledSlotLabel ?? ''}`
  const place = [task.location?.siteName, task.location?.address].filter(Boolean).join(' · ')

  return (
    <article className="op-panel" aria-label={`Lịch thăm trại Lô ${task.batchCode}`}>
      <div className="op-stack" style={{ gap: 6 }}>
        <div className="op-inline">
          <b className="op-mono">{task.batchCode}</b>
          <StatusBadge kind="qcScheduleState" value={accepted ? 'Accepted' : 'Pending'} />
          {!accepted && (task.attemptNo ?? 1) > 1 && <OpBadge tone="info">Phân lại</OpBadge>}
        </div>
        {head.data && <span>{head.data.title}</span>}
        <b>{slot}</b>
        {place && <small className="rd-muted">{place}</small>}
        {!accepted && task.responseDueAt && <small className={expired ? 'op-danger' : 'rd-muted'}>Hạn trả lời {formatDateTime(task.responseDueAt)}</small>}
        {task.blockedReason && (accepted || expired) && <OpNote tone={expired ? 'warn' : 'info'}>{task.blockedReason}</OpNote>}
        {send.isError && !refusing && <OpNote tone="danger">{errorMessage(send.error)}</OpNote>}
      </div>
      <div className="op-actions">
        {!accepted && !expired && (
          <>
            <OpBtn type="button" disabled={send.isPending} onClick={() => answer({ decision: 'Accept' })}><Check size={16} /> Nhận lịch</OpBtn>
            <OpBtn type="button" variant="ghost" disabled={send.isPending} onClick={() => { send.reset(); setRefusing('Decline') }}><X size={16} /> Từ chối</OpBtn>
          </>
        )}
        {accepted && showReportLink && task.canSubmit && <a className="rd-btn rd-btn--primary" href={`/qc/site-visits/${task.assignmentId}`}><MapPin size={16} /> Lập biên bản</a>}
        {accepted && task.canWithdraw && <OpBtn type="button" variant="ghost" disabled={send.isPending} onClick={() => { send.reset(); setRefusing('Withdraw') }}>Báo bận</OpBtn>}
      </div>

      {refusing && (
        <OpConfirm
          title={refusing === 'Decline' ? 'Từ chối lịch thăm trại' : 'Báo bận lịch đã nhận'}
          sub={`Lô ${task.batchCode} · ${slot}`}
          confirmLabel={refusing === 'Decline' ? 'Từ chối' : 'Báo bận'}
          variant="danger"
          pending={send.isPending}
          error={send.error}
          disabled={!reason.trim()}
          onConfirm={() => answer({ decision: refusing, declineScope: scope, reason: reason.trim() })}
          onClose={close}
        >
          {refusing === 'Withdraw' && <OpNote tone="warn">Bạn đã nhận lịch này nên chủ hộ sẽ được báo huỷ. Hệ thống tìm QC khác ngay sau khi bạn gửi.</OpNote>}
          <div className="op-field" role="group" aria-label="Phạm vi">
            <RadioCards
              value={scope}
              onChange={setScope}
              options={[
                { value: 'Slot', label: 'Bận khung giờ này', hint: 'Hệ thống vẫn có thể mời bạn ở khung khác của cùng lần thăm' },
                { value: 'Visit', label: 'Không nhận lần thăm này', hint: 'Hệ thống không mời lại bạn cho lần thăm này' },
              ]}
            />
          </div>
          <Field label="Lý do" required>
            <TextArea rows={2} maxLength={300} value={reason} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </article>
  )
}
