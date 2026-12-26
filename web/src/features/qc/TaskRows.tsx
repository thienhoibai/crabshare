/* Hàng việc dùng chung cho trang /qc và ba trang danh sách theo loại việc. Mỗi hàng dẫn tới đúng trang làm việc:
   lịch hẹn trước giao → nhận/từ chối lịch trên PO, kiểm đầu vào → phiếu nhận, duyệt phân hạng → hàng chờ Lô, thăm trại → biên bản. */
import { useState, type ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Check, ClipboardCheck, MapPin, Ruler, ShieldCheck, TimerOff, X } from '../../shared/ui/icons'
import type { BatchGradingSummary, QcScheduleRespondResponse, QcTaskResponse, RespondQcScheduleRequest } from '../../shared/api/api.gen'
import {
  Field, OpBadge, OpBtn, OpConfirm, OpEmpty, OpError, OpHeading, OpLoading, OpMeter, OpNote, OpPanel, OpRow, QueryView,
  StatusBadge, TextArea, errorMessage, formatDate, formatDateTime, label, toast, useGet, http,
} from '../../shared/ui/console'
import { isPoScheduleTask, isScheduledVisit, newestFirst, receiptHref, useBatchHead, useIncomingReceipts, useQcTasks, useTaskClock, type ReceiptTask } from './qc'
import { demoTools } from '../../shared/demoTools'
import VisitScheduleCard from './VisitScheduleCard'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

export function ScheduleRow({ task }: { task: QcTaskResponse }) {
  const queryClient = useQueryClient()
  const head = useBatchHead(task.batchCode)
  const [declining, setDeclining] = useState(false)
  const [reason, setReason] = useState('')
  const isReschedule = task.targetType === 'ProcurementOrderReschedule'
  const dueIso = task.responseDueAt ?? task.expiresAt ?? null
  const nowMs = useTaskClock(dueIso)
  const isExpired = Boolean(dueIso && nowMs >= new Date(dueIso).getTime())

  const respond = useMutation({
    mutationFn: async (body: RespondQcScheduleRequest) =>
      (await http.post<QcScheduleRespondResponse>(`/api/qc/assignments/${task.assignmentId}/respond`, body)).data,
    onSuccess: (res) => {
      setDeclining(false)
      setReason('')
      toast(res.decision === 'Accept'
        ? (isReschedule ? `Đã xác nhận lịch đổi mới cho đơn ${shortCode(res.poNo)}.` : `Đã nhận lịch kiểm đơn ${shortCode(res.poNo)}.`)
        : (isReschedule ? `Đã từ chối đề nghị đổi lịch đơn ${shortCode(res.poNo)}; lịch cũ vẫn giữ nguyên.` : `Đã từ chối lịch kiểm đơn ${shortCode(res.poNo)}; hệ thống đã chuyển bố trí QC khác.`))
      void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
    },
    onError: (err) => {
      const status = (err as { response?: { status?: number } })?.response?.status
      if (status === 409) {
        void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
      }
    },
  })
  const checkIn = useMutation({
    mutationFn: async (demo?: boolean) =>
      (await http.post(demo ? `/api/dev/qc/assignments/${task.assignmentId}/check-in-now` : `/api/qc/assignments/${task.assignmentId}/check-in`)).data,
    onSuccess: () => {
      toast(`Đã xác nhận có mặt tại trại cho đơn ${task.poNo ?? ''}.`)
      void queryClient.invalidateQueries({ queryKey: ['/api/qc/tasks'] })
    },
  })

  const slotSummary = [
    task.scheduledDate ? formatDate(task.scheduledDate) : null,
    task.scheduledSlotLabel ?? task.scheduledSlotCode ?? null,
    task.expectedCount ? `Dự kiến ${task.expectedCount} con` : null,
    task.schedulePurpose === 'Replacement' ? 'Kiểm giao bù tại trại' : 'Kiểm trực tiếp tại trại',
  ].filter(Boolean).join(' · ')
  const locSummary = [
    task.location?.siteName,
    task.location?.address,
    task.location?.contactName ? `${task.location.contactName}${task.location.contactPhone ? ` (${task.location.contactPhone})` : ''}` : null,
  ].filter(Boolean).join(' · ')
  const ver = task.scheduleVersion ?? 1

  return (
    <>
      <div className="op-panel" style={{ padding: 14, display: 'flex', gap: 12, justifyContent: 'space-between', flexWrap: 'wrap', alignItems: 'center' }}>
        <div className="op-stack" style={{ gap: 4, flex: '1 1 260px' }}>
          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
            <b className="op-mono">{isReschedule ? `Đề nghị đổi lịch · ${task.poNo ?? `PO #${task.targetId}`}` : (task.poNo ?? `PO #${task.targetId}`)}</b>
            <StatusBadge kind="scheduleResponse" value={isExpired && (task.responseStatus ?? 'Pending') === 'Pending' ? 'TimedOut' : (task.responseStatus ?? 'Pending')} />
            {!isReschedule && task.attemptNo != null && (
              <OpBadge tone="info">Lượt {task.attemptNo}/{task.maxAutoAttempts ?? 3}</OpBadge>
            )}
            {task.arrivedAt && <OpBadge tone="ok">Đã có mặt tại trại</OpBadge>}
            {task.supplierName && <span className="rd-muted">{task.supplierName}</span>}
          </div>
          <div>
            <LotName code={task.batchCode} title={head.data?.title} />
          </div>
          {dueIso && (task.responseStatus ?? 'Pending') === 'Pending' && (
            <small className={isExpired ? 'op-danger' : 'rd-muted'}>
              {isExpired
                ? `Đã quá hạn phản hồi lúc ${formatDateTime(dueIso)} — hệ thống đang chuyển người khác.`
                : `Hạn phản hồi trước ${formatDateTime(dueIso)}`}
            </small>
          )}
          {isReschedule && task.previousScheduledDate && (
            <small className="rd-muted">
              Lịch cũ: {formatDate(task.previousScheduledDate)} {task.previousScheduledSlotLabel ?? ''}
              {task.rescheduleReason ? ` · Lý do đổi: ${task.rescheduleReason}` : ''}
            </small>
          )}
          {slotSummary && <small><b>{isReschedule ? 'Đề nghị mới: ' : ''}</b>{slotSummary}</small>}
          {locSummary && <small className="rd-muted">{locSummary}</small>}
          {!isReschedule && task.responseStatus === 'Accepted' && !task.arrivedAt && (
            <small className="rd-muted">
              Đã giữ lịch kiểm — khi tới trại hãy bấm xác nhận có mặt để hộ nuôi mở phiếu kiểm.
              {task.checkInAvailableFrom ? ` Có mặt từ ${formatDateTime(task.checkInAvailableFrom)}` : ''}
              {task.expiresAt ? ` · Hạn ${formatDateTime(task.expiresAt)}.` : ''}
            </small>
          )}
          {(respond.isError || checkIn.isError) && !declining && (
            <OpNote tone="danger">{errorMessage(respond.error ?? checkIn.error)}</OpNote>
          )}
        </div>
        {(task.responseStatus ?? 'Pending') === 'Pending' ? (
          <div className="op-inline" style={{ gap: 8 }}>
            <OpBtn
              type="button"
              sm
              disabled={respond.isPending || isExpired}
              onClick={() => respond.mutate({ decision: 'Accept', scheduleVersion: ver })}
            >
              <Check size={14} /> {isReschedule ? 'Nhận lịch mới' : 'Nhận lịch'}
            </OpBtn>
            <OpBtn
              type="button"
              sm
              variant="outline"
              disabled={respond.isPending || isExpired}
              onClick={() => { respond.reset(); setDeclining(true) }}
            >
              <X size={14} /> Từ chối
            </OpBtn>
          </div>
        ) : !isReschedule && !task.arrivedAt && (
          <div className="op-inline" style={{ gap: 8 }}>
            <OpBtn
              type="button"
              sm
              disabled={checkIn.isPending}
              onClick={() => checkIn.mutate(false)}
            >
              <MapPin size={14} /> Xác nhận có mặt tại trại
            </OpBtn>
            {demoTools && task.checkInAvailableFrom && nowMs < new Date(task.checkInAvailableFrom).getTime() && (
              <OpBtn type="button" sm variant="outline" disabled={checkIn.isPending} onClick={() => checkIn.mutate(true)}>
                <TimerOff size={14} /> Có mặt ngay (demo)
              </OpBtn>
            )}
          </div>
        )}
      </div>

      {declining && (
        <OpConfirm
          title={isReschedule ? 'Từ chối đề nghị đổi lịch' : 'Từ chối lịch kiểm đầu vào'}
          sub={<><LotName code={task.batchCode} title={head.data?.title} />{slotSummary && ` · ${slotSummary}`}</>}
          confirmLabel="Xác nhận từ chối"
          variant="danger"
          pending={respond.isPending}
          error={respond.error}
          disabled={reason.trim().length < 3}
          onConfirm={() => respond.mutate({ decision: 'Decline', scheduleVersion: ver, reason: reason.trim() })}
          onClose={() => { setDeclining(false); respond.reset() }}
        >
          <OpNote tone="info">
            {isReschedule
              ? 'Từ chối đề nghị đổi lịch sẽ giữ nguyên lịch hẹn cũ cho đến khi hai bên xử lý.'
              : 'Hệ thống sẽ loại bạn khỏi khung giờ này trên đơn mua và tự phân công lại QC phù hợp khác.'}
          </OpNote>
          <Field label="Lý do từ chối lịch" required hint="Ít nhất 3 ký tự">
            <TextArea
              rows={2}
              maxLength={500}
              value={reason}
              onChange={(e) => setReason(e.target.value)}
              placeholder="Ví dụ: Trùng lịch công tác / không kịp di chuyển tới trại..."
            />
          </Field>
        </OpConfirm>
      )}
    </>
  )
}

function IncomingRow({ row }: { row: ReceiptTask }) {
  const { task, receipt } = row
  if (!receipt)
    return (
      <OpRow
        onClick={() => toast('Chưa tra được số phiếu của việc này. Tải lại trang.', 'info')}
        media={<ClipboardCheck size={24} />}
        title="Phiếu nhận hàng"
        sub={<LotName code={task.batchCode} />}
      />
    )
  const done = receipt.acceptedCount + receipt.rejectedCount
  const isRemote = receipt.inspectionMode === 'Remote'
  return (
    <OpRow
      href={receiptHref(receipt.receiptNo, task.batchCode)}
      media={<ClipboardCheck size={24} />}
      title={<>Phiếu {shortCode(receipt.receiptNo)} {isRemote && <OpBadge tone="info">Kiểm từ xa</OpBadge>}</>}
      sub={<LotName code={task.batchCode} />}
      mid={isRemote
        ? <StatusBadge kind="receipt" value={receipt.status} />
        : <OpMeter label="Đã kiểm" value={done} max={receipt.declaredCount} display={`${done} / ${receipt.declaredCount} con`} />}
      end={receipt.rejectedCount > 0 ? <OpBadge tone="danger">Loại {receipt.rejectedCount}</OpBadge> : null}
    />
  )
}

/** Buổi đo của một Lô, hoặc các con bị giữ lại của Lô đang chờ tôi xác nhận lần hai (count con). */
function GradingRow({ task, count }: { task: QcTaskResponse; count: number }) {
  const summary = useGet<BatchGradingSummary>(`/api/batches/${encodeURIComponent(task.batchCode)}/grading`)
  const head = useBatchHead(task.batchCode)
  const s = summary.data
  const second = task.kind === 'SecondReview'
  return (
    <OpRow
      href={`/qc/grading/${encodeURIComponent(task.batchCode)}`}
      media={second ? <ShieldCheck size={24} /> : <Ruler size={24} />}
      title={<LotName code={task.batchCode} title={head.data?.title} bare />}
      sub={!second && !task.arrivedAt && task.scheduledDate
        ? `Hẹn ${formatDate(task.scheduledDate)}${task.scheduledSlotLabel ? ` ${task.scheduledSlotLabel}` : ''}` : undefined}
      mid={s ? <small>{label('crabType', s.crabType)} · {s.notMeasured} chưa đo · {s.approved} đã duyệt</small> : null}
      end={second
        ? <OpBadge tone="danger">{count} con chờ xác nhận</OpBadge>
        : task.responseStatus === 'Pending' ? <OpBadge tone="danger">Chờ bạn nhận lịch</OpBadge>
        : !task.arrivedAt ? <OpBadge tone="warn">Chưa điểm danh</OpBadge>
        : s ? <OpBadge tone={s.draft + s.hold > 0 ? 'warn' : 'mute'}>{s.draft + s.hold} con chờ duyệt</OpBadge> : null}
    />
  )
}

function VisitRow({ task }: { task: QcTaskResponse }) {
  const head = useBatchHead(task.batchCode)
  const parts = [head.data?.executorName && `Người nuôi: ${head.data.executorName}`, task.location?.address].filter(Boolean)
  return (
    <OpRow
      href={`/qc/site-visits/${task.assignmentId}`}
      media={<MapPin size={24} />}
      title={<LotName code={task.batchCode} title={head.data?.title} bare />}
      mid={parts.length > 0 ? <small>{parts.join(' · ')}</small> : null}
    />
  )
}

/** Các nhóm việc theo loại, mới nhất trước. titles: hiện tên nhóm phía trên (trang /qc). */
export function TaskGroups({ tasks, kinds, titles = false }: { tasks: QcTaskResponse[]; kinds: readonly string[]; titles?: boolean }) {
  const wantsIncoming = kinds.includes('IncomingInspection')
  const scheduleTasks = wantsIncoming
    ? tasks.filter(isPoScheduleTask)
    : []
  // Lịch gần nhất trước: việc cần trả lời hoặc cần đi sớm nằm trên.
  const visits = kinds.includes('SiteVisit')
    ? tasks.filter(isScheduledVisit).sort((a, b) => Date.parse(a.slotStartsAt!) - Date.parse(b.slotStartsAt!))
    : []
  const receipts = useIncomingReceipts(wantsIncoming ? tasks : undefined)

  const rowsOf = (kind: string): ReactNode[] => {
    const list = newestFirst(tasks.filter((t) => t.kind === kind))
    if (kind === 'IncomingInspection') {
      const grList = list.filter((t) => !isPoScheduleTask(t))
      if (grList.length === 0) return []
      if (receipts.loading) return [<OpLoading key="wait" />]
      if (receipts.error) return [<OpError key="error" error={receipts.error} />]
      return [...receipts.rows].sort((a, b) => Date.parse(b.task.assignedAt) - Date.parse(a.task.assignedAt))
        .map((row) => <IncomingRow key={row.task.assignmentId} row={row} />)
    }
    if (kind === 'SecondReview') {
      // Mỗi con bị giữ lại là một việc; gom theo Lô vì cùng dẫn tới hàng chờ của Lô đó.
      const firstOfBatch = list.filter((t, i) => list.findIndex((x) => x.batchCode === t.batchCode) === i)
      return firstOfBatch.map((t) => <GradingRow key={t.assignmentId} task={t} count={list.filter((x) => x.batchCode === t.batchCode).length} />)
    }
    if (kind === 'GradingSession') return list.map((t) => <GradingRow key={t.assignmentId} task={t} count={1} />)
    if (kind === 'SiteVisit') return list.filter((t) => !isScheduledVisit(t)).map((t) => <VisitRow key={t.assignmentId} task={t} />)
    return []
  }

  return (
    <>
      {wantsIncoming && scheduleTasks.length > 0 && (
        <section key="IncomingSchedule" className="op-stack" style={{ gap: 8 }}>
          <p className="rd-eyebrow">Lịch kiểm đầu vào ({scheduleTasks.length})</p>
          <div className="op-stack">
            {scheduleTasks.map((t) => <ScheduleRow key={t.assignmentId} task={t} />)}
          </div>
        </section>
      )}
      {visits.length > 0 && (
        <section key="VisitSchedule" className="op-stack" style={{ gap: 8 }}>
          <p className="rd-eyebrow">Lịch thăm trại ({visits.length})</p>
          {visits.map((t) => <VisitScheduleCard key={t.assignmentId} task={t} />)}
        </section>
      )}
      {kinds.map((kind) => {
        const rows = rowsOf(kind)
        if (rows.length === 0) return null
        return (
          <section key={kind} className={titles ? 'qc-group' : undefined}>
            {titles && <p className="rd-eyebrow">{label('qcKind', kind)}</p>}
            <OpPanel className="op-list">{rows}</OpPanel>
          </section>
        )
      })}
    </>
  )
}

/** Trang danh sách của một loại việc: tiêu đề, các hàng việc, hoặc một câu khi chưa có việc. */
export function KindListPage({ kinds, title, empty, children }: {
  kinds: readonly string[]
  title: string
  empty: string
  /** Phần thêm bên dưới danh sách. */
  children?: ReactNode
}) {
  const tasks = useQcTasks()
  return (
    <>
      <OpHeading eyebrow="Việc được giao" title={title} />
      <QueryView query={tasks}>
        {(list) => (list.some((t) => kinds.includes(t.kind))
          ? <TaskGroups tasks={list} kinds={kinds} titles={kinds.length > 1} />
          : <OpEmpty title={empty} />)}
      </QueryView>
      {children}
    </>
  )
}
