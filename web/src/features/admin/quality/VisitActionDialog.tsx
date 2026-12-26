/* Thao tác của Admin trên lịch thăm trại giữa vụ: bố trí, tìm lại, đổi lịch, thu hồi, yêu cầu kiểm lại.
   Hộp thoại tự đọc tình trạng mới nhất (GET …/mid-cycle-visit) rồi gửi kèm phiên bản; máy chủ trả 409 thì tải lại
   và giữ nguyên những gì đã nhập. Admin chọn khung giờ và lý do, hệ thống bốc QC ngẫu nhiên; khi việc đã chuyển
   cho Admin thì từng khung có thêm danh sách QC để mời đích danh, kể cả người ngoài địa bàn. */
import { useState } from 'react'
import type { AdminVisitActionRequest, AdminVisitResponse, AdminVisitSlotOption } from '../../../shared/api/api.gen'
import {
  DateInput, Field, OpBtn, OpConfirm, OpError, OpKv, OpLoading, OpNote, RadioCards, Select, formatDate, formatDateTime, useGet, useSend,
} from '../../../shared/ui/console'
import { useLotNames } from '../../../shared/lots/lots'
import { ReasonField, vnDate } from '../adminPartA'

export type VisitAction = 'Arrange' | 'Retry' | 'Reschedule' | 'Revoke' | 'Recheck'
export interface VisitTarget { batchCode: string; action: VisitAction }

const RANDOM_QC = 'Hệ thống bốc ngẫu nhiên một QC đủ điều kiện và trống lịch ở khung này. Lịch chỉ chốt khi QC nhận.'

const ACTIONS: Record<VisitAction, { button: string; title: string; confirm: string; impact: string; done: string; variant?: 'primary' | 'danger' }> = {
  Arrange: { button: 'Bố trí QC', title: 'Bố trí QC thăm trại', confirm: 'Bố trí', impact: RANDOM_QC, done: 'Đã gửi lời mời cho QC' },
  Retry: {
    button: 'Tìm lại', title: 'Tìm lại QC', confirm: 'Tìm lại', done: 'Hệ thống đang tìm lại QC',
    impact: 'Hệ thống tìm lại từ đầu trong các khung còn hạn, kể cả những QC đã từ chối hoặc quá hạn trả lời trong vòng này.',
  },
  Reschedule: { button: 'Đổi lịch', title: 'Đổi lịch thăm trại', confirm: 'Đổi lịch', impact: RANDOM_QC, done: 'Đã đổi lịch, đang chờ QC nhận' },
  Revoke: {
    button: 'Thu hồi', title: 'Thu hồi lịch thăm trại', confirm: 'Thu hồi', done: 'Đã thu hồi lịch', variant: 'danger',
    impact: 'Sau khi thu hồi, hệ thống không tự mời lại. Lô chờ bạn bấm Bố trí QC hoặc Tìm lại.',
  },
  Recheck: {
    button: 'Yêu cầu kiểm lại', title: 'Yêu cầu kiểm lại', confirm: 'Yêu cầu kiểm lại', done: 'Đã mở vòng kiểm lại',
    impact: 'Mở một vòng thăm mới. Biên bản bất thường vẫn được giữ, và mốc giải ngân giữa vụ chờ biên bản của vòng mới.',
  },
}

const isAction = (value: string): value is VisitAction => value in ACTIONS

/** Các nút hợp lệ với tình trạng hiện tại, theo đúng danh sách máy chủ trả. */
export function VisitActionButtons({ batchCode, actions, onPick }: { batchCode: string; actions: readonly string[]; onPick: (target: VisitTarget) => void }) {
  return (
    <>
      {actions.filter(isAction).map((action, i) => (
        <OpBtn key={action} type="button" sm variant={action === 'Revoke' ? 'danger' : i === 0 ? 'primary' : 'ghost'} onClick={() => onPick({ batchCode, action })}>
          {ACTIONS[action].button}
        </OpBtn>
      ))}
    </>
  )
}

const vnDayOf = (iso: string) => new Date(Date.parse(iso) + 7 * 3_600_000).toISOString().slice(0, 10)

/** Khung hết người để bốc ngẫu nhiên vẫn chọn được nếu còn QC mời đích danh được. */
const canPick = (slot: AdminVisitSlotOption) => slot.available || slot.qcs.some((q) => q.available)

function slotHint(slot: AdminVisitSlotOption) {
  if (!canPick(slot)) return slot.reason ?? 'Không chọn được'
  return [
    slot.available ? null : `${slot.reason}, cần chọn người`,
    slot.responseDueAt ? `QC phải trả lời trước ${formatDateTime(slot.responseDueAt)}` : null,
    slot.urgent ? 'Bố trí khẩn' : null,
    slot.needsReason ? 'Quá hạn tự tìm, cần lý do' : null,
  ].filter(Boolean).join(' · ')
}

export default function VisitActionDialog({ batchCode, action, onClose }: VisitTarget & { onClose: () => void }) {
  const text = ACTIONS[action]
  const lot = useLotNames().lot(batchCode)
  const base = `/api/admin/batches/${encodeURIComponent(batchCode)}/mid-cycle-visit`
  // Luôn hỏi lại khi mở hộp thoại: phiên bản đang nằm trong bộ nhớ đệm có thể đã cũ.
  const visit = useGet<AdminVisitResponse>(base, undefined, { staleTime: 0 })
  const v = visit.data
  const picksSlot = action === 'Arrange' || action === 'Reschedule'
  const [pickedDate, setPickedDate] = useState('')
  const [slotCode, setSlotCode] = useState<string | null>(null)
  const [qcUserId, setQcUserId] = useState('')
  const [reason, setReason] = useState('')
  const firstDay = v?.eligibleAt && vnDayOf(v.eligibleAt) > vnDate() ? vnDayOf(v.eligibleAt) : vnDate()
  const date = pickedDate || firstDay
  const slots = useGet<AdminVisitSlotOption[]>(picksSlot && v ? `${base}/slots` : null, { date }, { staleTime: 0 })
  const slot = slots.data?.find((s) => s.slotCode === slotCode && canPick(s))
  // Đổi khung thì giữ người đã chọn; người đó kín lịch thì báo tại chỗ, không lặng lẽ quay về bốc ngẫu nhiên.
  const named = slot?.qcs.find((q) => String(q.qcUserId) === qcUserId)
  const send = useSend<AdminVisitResponse, AdminVisitActionRequest>('post', `${base}/actions`, {
    quietError: true, success: `${text.done} · ${lot}.`, onSuccess: onClose,
  })

  const allowed = v?.allowedActions.includes(action) ?? false
  const needsReason = !['Arrange', 'Retry'].includes(action) || (slot?.needsReason ?? false) || !!named
  const ready = !!v && !visit.isFetching && allowed && (!picksSlot || (named ?? slot)?.available) && (!needsReason || reason.trim().length > 0)
  const current = v?.current
  const impact = named ? `Lời mời gửi riêng cho ${named.name}. Lịch chỉ chốt khi QC nhận.`
    : slot && !slot.available ? 'Hệ thống không còn QC để bốc ở khung này. Chọn người bạn muốn mời. Lịch chỉ chốt khi QC nhận.'
    : text.impact
  const refresh = () => { void visit.refetch(); if (picksSlot) void slots.refetch() }

  return (
    <OpConfirm
      title={text.title}
      sub={`${lot}${v?.siteName ? ` · ${v.siteName}` : ''}`}
      confirmLabel={text.confirm}
      variant={text.variant}
      pending={send.isPending}
      error={send.error}
      disabled={!ready}
      onClose={onClose}
      onConfirm={() => v && send.mutate({
        action, version: v.version, reason: reason.trim() || undefined,
        ...(picksSlot && slot ? { scheduledDate: date, scheduledSlotCode: slot.slotCode, qcUserId: named?.qcUserId } : {}),
      }, { onError: refresh })}
    >
      {visit.isPending ? <OpLoading /> : visit.isError ? <OpError error={visit.error} onRetry={() => void visit.refetch()} /> : v && (
        <>
          {!allowed && <OpNote tone="warn">Tình trạng lịch đã khác, không còn làm được thao tác này. Đóng hộp thoại để xem tình trạng mới.</OpNote>}
          <OpKv items={[
            { label: 'Được thăm từ', value: v.eligibleAt ? formatDateTime(v.eligibleAt) : null },
            ...(current ? [
              { label: 'QC đang giữ', value: `${current.qcName}${current.responseStatus === 'Pending' ? ' (chưa trả lời)' : ''}` },
              { label: 'Lịch đang có', value: current.scheduledDate ? `${formatDate(current.scheduledDate)} · ${current.slotLabel}` : 'Chưa có khung giờ' },
            ] : []),
          ]} />
          {v.reasonText && <OpNote tone="warn">{v.reasonText}</OpNote>}
          <OpNote tone="info">
            {impact}
            {current && (action === 'Reschedule' || action === 'Revoke' || action === 'Arrange') && (current.responseStatus === 'Accepted'
              ? ` ${current.qcName} và chủ hộ sẽ được báo huỷ lịch cũ.`
              : ` Lời mời đang gửi cho ${current.qcName} sẽ bị rút lại.`)}
          </OpNote>
          {picksSlot && (
            <>
              <Field name="scheduledDate" label="Ngày thăm" required>
                <DateInput value={date} min={firstDay} onChange={(next) => { setPickedDate(next); setSlotCode(null) }} aria-label="Ngày thăm" />
              </Field>
              <div className="op-field" role="group" aria-label="Khung giờ">
                <span className="op-label">Khung giờ<b className="op-danger" aria-hidden="true">*</b></span>
                {slots.isPending ? <OpLoading /> : slots.isError ? <OpError error={slots.error} onRetry={() => void slots.refetch()} /> : (
                  <RadioCards
                    value={slot ? slot.slotCode : null}
                    onChange={setSlotCode}
                    options={(slots.data ?? []).map((s) => ({ value: s.slotCode, label: s.label, hint: slotHint(s), disabled: !canPick(s) }))}
                  />
                )}
              </div>
              {slot && slot.qcs.length > 0 && (
                <Field name="qcUserId" label="QC thăm trại" required={!slot.available} error={named && !named.available && 'Người này không nhận được khung đang chọn.'}>
                  <Select value={named ? qcUserId : ''} onChange={(e) => setQcUserId(e.target.value)}>
                    <option value="">{slot.available ? 'Hệ thống bốc ngẫu nhiên' : 'Chọn một QC'}</option>
                    {slot.qcs.map((q) => (
                      <option key={q.qcUserId} value={q.qcUserId} disabled={!q.available}>
                        {[q.name, q.reason ?? (q.outsideRegion ? 'ngoài địa bàn' : null)].filter(Boolean).join(' · ')}
                      </option>
                    ))}
                  </Select>
                </Field>
              )}
            </>
          )}
          <ReasonField value={reason} onChange={setReason} required={needsReason} />
        </>
      )}
    </OpConfirm>
  )
}
