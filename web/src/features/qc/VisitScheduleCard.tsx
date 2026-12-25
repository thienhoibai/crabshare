/* Thẻ một lần thăm trại giữa vụ có lịch hẹn: ngày, khung, địa điểm, hạn trả lời, và các nút nhận, từ chối (khi canDecline), lập biên bản.
   POST /api/qc/site-visits/{assignmentId}/response. Lịch đã nhận không thể tự rút; gặp sự cố liên hệ Admin để điều phối. */
import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Check, MapPin, X } from '../../shared/ui/icons'
import type { QcTaskResponse, SiteVisitDecisionRequest, SiteVisitDecisionResponse } from '../../shared/api/api.gen'
import {
  Field, OpBadge, OpBtn, OpConfirm, OpNote, RadioCards, StatusBadge, TextArea, errorMessage, formatDate, formatDateTime, useSend,
} from '../../shared/ui/console'
import { useBatchHead, useTaskClock } from './qc'

type DeclineScope = 'Slot' | 'Visit'

export default function VisitScheduleCard({ task, showReportLink = true }: { task: QcTaskResponse; showReportLink?: boolean }) {
  const queryClient = useQueryClient()
  const head = useBatchHead(task.batchCode)
  const nowMs = useTaskClock(task.responseDueAt, task.slotStartsAt, task.slotEndsAt)
  const [declining, setDeclining] = useState(false)
  const [scope, setScope] = useState<DeclineScope>('Slot')
  const [reason, setReason] = useState('')
  const reload = () => void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
  const close = () => { setDeclining(false); setReason(''); setScope('Slot'); send.reset() }
  const send = useSend<SiteVisitDecisionResponse, SiteVisitDecisionRequest>('post', `/api/qc/site-visits/${task.assignmentId}/response`, {
    quietError: true,
    success: (_, body) => (body.decision === 'Accept' ? `Đã nhận lịch thăm trại Lô ${task.batchCode}.` : `Đã từ chối lịch thăm trại Lô ${task.batchCode}.`),
    onSuccess: () => { close(); reload() },
  })
  const answer = (body: Omit<SiteVisitDecisionRequest, 'scheduleVersion'>) => send.mutate({ ...body, scheduleVersion: task.scheduleVersion ?? null }, { onError: reload })

  const accepted = task.responseStatus === 'Accepted'
  const expired = !accepted && (!task.canRespond || (!!task.responseDueAt && nowMs >= Date.parse(task.responseDueAt)))
  const canDecline = !accepted && !expired && task.canDecline === true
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
        {accepted && !task.canSubmit && <small className="rd-muted">Nếu có sự cố, liên hệ Admin để điều phối.</small>}
        {send.isError && !declining && <OpNote tone="danger">{errorMessage(send.error)}</OpNote>}
      </div>
      <div className="op-actions">
        {!accepted && !expired && (
          <>
            <OpBtn type="button" disabled={send.isPending} onClick={() => answer({ decision: 'Accept' })}><Check size={16} /> Nhận lịch</OpBtn>
            {canDecline && (
              <OpBtn type="button" variant="ghost" disabled={send.isPending} onClick={() => { send.reset(); setDeclining(true) }}><X size={16} /> Từ chối</OpBtn>
            )}
          </>
        )}
        {accepted && showReportLink && task.canSubmit && <a className="rd-btn rd-btn--primary" href={`/qc/site-visits/${task.assignmentId}`}><MapPin size={16} /> Lập biên bản</a>}
      </div>

      {declining && (
        <OpConfirm
          title="Từ chối lịch thăm trại"
          sub={`Lô ${task.batchCode} · ${slot}`}
          confirmLabel="Từ chối"
          variant="danger"
          pending={send.isPending}
          error={send.error}
          disabled={!reason.trim()}
          onConfirm={() => answer({ decision: 'Decline', declineScope: scope, reason: reason.trim() })}
          onClose={close}
        >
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
