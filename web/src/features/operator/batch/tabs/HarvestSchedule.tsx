/* Lịch thu hoạch của Lô lưu nuôi (GET /api/batches/{code}/harvest-window):
   - Hộp xác nhận "Bắt đầu thu hoạch": chặn khi chưa đủ số ngày nuôi tối thiểu; sớm hơn ngưỡng cho phép thì chọn lý do và chụp ảnh cua tại hộp.
   - Khung "Xin gia hạn": người nuôi xin thêm ngày (mỗi Lô được duyệt một lần), Admin duyệt ở /admin/holding-extensions. */
import { useState, type ReactNode } from 'react'
import type { BoxStateResponse } from '../../../../shared/api/api.gen'
import {
  Field, NumberInput, OpBadge, OpBtn, OpConfirm, OpNote, OpPanel, OpPhoto, Select, TextArea, formatDate, http, useGet, useSend,
} from '../../../../shared/ui/console'
import { useAction, usePhotoUpload } from '../../opA'
import { enc } from '../../sales/common'
import { shortCode } from '../../../../shared/lib/shortCode'
import { LotName } from '../../../../shared/lots/lots'

export type HoldingExtension = {
  id: number; batchCode: string; batchTitle: string; status: 'Pending' | 'Approved' | 'Rejected'; days: number; reasonCode: string; reason: string
  previousEndDate: string; newEndDate: string; requestedAt: string; decidedAt: string | null; decisionNote: string | null
}

export type HarvestWindow = {
  stockedOn: string; dueDate: string; earliestDate: string; maxDate: string; minDays: number; maxDays: number
  toleranceDays: number; escalateDays: number; daysToDue: number; tooEarly: boolean; requiresReason: boolean
  canRequestExtension: boolean; maxExtensionDays: number; extension: HoldingExtension | null; earlyHarvestReason: string | null
}

const EARLY_REASONS = [
  ['SizeReached', 'Cua đã đạt cỡ'],
  ['WaterIncident', 'Sự cố nước hoặc hộp nuôi'],
  ['Disease', 'Dấu hiệu bệnh'],
  ['GoodPrice', 'Giá bán đang tốt'],
  ['Other', 'Lý do khác'],
] as const

const EXTENSION_REASONS = [
  ['Undersized', 'Cua chưa đạt cỡ'],
  ['Molting', 'Cua đang lột hoặc vỏ chưa chắc'],
  ['BuyerSchedule', 'Chờ lịch nhận hàng của bên mua'],
  ['Other', 'Lý do khác'],
] as const

export const extensionTone = { Pending: 'warn', Approved: 'ok', Rejected: 'danger' } as const
export const extensionLabel = { Pending: 'Chờ Admin duyệt', Approved: 'Đã duyệt', Rejected: 'Bị từ chối' } as const

/** Một dòng tóm tắt ngày đến hạn: còn bao nhiêu ngày, đến hạn hôm nay hay đã quá hạn. */
export function dueText(w: HarvestWindow) {
  if (w.daysToDue > 0) return `Còn ${w.daysToDue} ngày tới hạn thu hoạch (${formatDate(w.dueDate)})`
  if (w.daysToDue === 0) return `Đến hạn thu hoạch hôm nay (${formatDate(w.dueDate)})`
  return `Quá hạn thu hoạch ${-w.daysToDue} ngày (đến hạn ${formatDate(w.dueDate)})`
}

export function useHarvestWindow(code: string, enabled: boolean) {
  return useGet<HarvestWindow>(enabled ? `/api/batches/${enc(code)}/harvest-window` : null, undefined, { retry: false })
}

/** Hộp xác nhận bắt đầu thu hoạch, có kiểm tra lịch thu hoạch. */
export function StartHarvestDialog({ code, window: w, liquidating = false, onClose }: {
  code: string
  window: HarvestWindow | undefined
  /** Lô đang thanh lý sớm: không có lịch nuôi để đối chiếu. */
  liquidating?: boolean
  onClose: () => void
}) {
  const [reasonCode, setReasonCode] = useState('')
  const [reasonNote, setReasonNote] = useState('')
  const [slotCode, setSlotCode] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const needReason = !!w?.requiresReason
  const boxes = useGet<BoxStateResponse[]>(needReason ? `/api/batches/${enc(code)}/boxes` : null)
  const occupied = (boxes.data ?? []).filter((b) => b.crabCode)
  const upload = usePhotoUpload()
  const start = useAction(async () => {
    let evidenceId: number | null = null
    if (needReason) evidenceId = await upload({ batchCode: code, slotCode: slotCode || occupied[0]?.slotCode, image: photo })
    return (await http.post<{ status: string }>(`/api/batches/${enc(code)}/start-harvest`,
      needReason ? { reasonCode, reasonNote: reasonNote.trim() || null, evidenceId } : {})).data
  }, { success: 'Đã bắt đầu thu hoạch.', onSuccess: onClose })

  const missing = needReason && (!reasonCode || (reasonCode === 'Other' && !reasonNote.trim()) || !photo || occupied.length === 0)
  return (
    <OpConfirm
      title="Bắt đầu thu hoạch"
      sub={<LotName code={code} />}
      confirmLabel="Bắt đầu thu hoạch"
      pending={start.isPending}
      error={start.error}
      disabled={!liquidating && (!w || w.tooEarly || missing)}
      onConfirm={() => start.mutate()}
      onClose={onClose}
      wide={needReason}
    >
      {w && (w.tooEarly ? (
        <OpNote tone="danger">
          Lô phải nuôi tối thiểu {w.minDays} ngày, thu hoạch được từ {formatDate(w.earliestDate)}. Nếu cua có bệnh hoặc gặp sự cố,
          hãy đề nghị thanh lý sớm để nhà đầu tư biểu quyết.
        </OpNote>
      ) : needReason ? (
        <>
          <OpNote tone="warn">
            Sớm {w.daysToDue} ngày so với ngày đến hạn {formatDate(w.dueDate)}. Admin, nhà đầu tư và khách đặt trước sẽ được báo kèm lý do của bạn.
          </OpNote>
          <Field name="reasonCode" label="Lý do thu hoạch sớm" required>
            <Select value={reasonCode} onChange={(e) => setReasonCode(e.target.value)}>
              <option value="">Chọn lý do</option>
              {EARLY_REASONS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
            </Select>
          </Field>
          <Field name="reasonNote" label="Ghi chú" required={reasonCode === 'Other'}>
            <TextArea rows={2} value={reasonNote} maxLength={300} onChange={(e) => setReasonNote(e.target.value)} />
          </Field>
          <Field label="Hộp chụp ảnh" hint="Chụp cua trong một hộp của Lô làm bằng chứng.">
            <Select value={slotCode || occupied[0]?.slotCode || ''} onChange={(e) => setSlotCode(e.target.value)}>
              {occupied.map((b) => <option key={b.slotCode} value={b.slotCode}>{b.slotCode} · {shortCode(b.crabCode)}</option>)}
            </Select>
          </Field>
          <OpPhoto value={photo} onChange={setPhoto} label="Chụp ảnh cua tại hộp" />
        </>
      ) : (
        <p>
          {w.daysToDue > 0 ? `Sớm ${w.daysToDue} ngày so với dự kiến (${formatDate(w.dueDate)}), trong mức cho phép. ` : ''}
          Lô chuyển sang thu hoạch & phân hạng và không quay lại được. Người kiểm phẩm đã có mặt sẽ cân từng con.
        </p>
      ))}
      {liquidating && <p>Lô đang thanh lý sớm giữ nguyên trạng thái. Người kiểm phẩm đã có mặt sẽ cân từng con.</p>}
    </OpConfirm>
  )
}

/** Khung lịch thu hoạch trong tab Thu hoạch khi Lô đang lưu nuôi: ngày đến hạn, đề nghị gia hạn. */
export function HarvestSchedulePanel({ code, window: w, action, children }: { code: string; window: HarvestWindow; action?: ReactNode; children?: ReactNode }) {
  const [asking, setAsking] = useState(false)
  const overdue = w.daysToDue < 0
  const ext = w.extension
  return (
    <OpPanel accent title="Thu hoạch" action={action}>
      <OpNote tone={overdue ? 'danger' : w.daysToDue === 0 ? 'warn' : 'info'}>
        {dueText(w)}. Thả cua ngày {formatDate(w.stockedOn)}; thu hoạch được từ {formatDate(w.earliestDate)}, chậm nhất {formatDate(w.maxDate)} ({w.maxDays} ngày nuôi).
        {overdue && ` Quá ${w.escalateDays} ngày thì Admin, nhà đầu tư và khách đặt trước được báo. Chi phí vận hành của những ngày quá hạn không có gia hạn được duyệt do hộ nuôi chịu, không trừ vào lô.`}
      </OpNote>
      {ext && (
        <p className="op-inline">
          <OpBadge tone={extensionTone[ext.status]}>{extensionLabel[ext.status]}</OpBadge>
          <span>
            Gia hạn {ext.days} ngày đến {formatDate(ext.newEndDate)} · {ext.reason}
            {ext.decisionNote ? ` · Admin: ${ext.decisionNote}` : ''}
          </span>
        </p>
      )}
      {w.canRequestExtension && <div><OpBtn variant="ghost" onClick={() => setAsking(true)}>Xin gia hạn</OpBtn></div>}
      {asking && <ExtensionDialog code={code} window={w} onClose={() => setAsking(false)} />}
      {children}
    </OpPanel>
  )
}

function ExtensionDialog({ code, window: w, onClose }: { code: string; window: HarvestWindow; onClose: () => void }) {
  const [days, setDays] = useState<number | null>(Math.min(5, w.maxExtensionDays))
  const [reasonCode, setReasonCode] = useState('')
  const [reasonNote, setReasonNote] = useState('')
  const send = useSend<HoldingExtension, { days: number; reasonCode: string; reasonNote: string | null }>('post', `/api/batches/${enc(code)}/holding/extension`, {
    success: 'Đã gửi đề nghị gia hạn cho Admin.', quietError: true, onSuccess: onClose,
  })
  const daysError = days !== null && (days < 1 || days > w.maxExtensionDays) ? `Gia hạn từ 1 đến ${w.maxExtensionDays} ngày.` : undefined
  const newDue = days && !daysError ? new Date(new Date(w.dueDate).getTime() + days * 86_400_000).toISOString().slice(0, 10) : null
  return (
    <OpConfirm
      title="Xin gia hạn lưu nuôi"
      sub={<LotName code={code} />}
      confirmLabel="Gửi đề nghị"
      pending={send.isPending}
      error={send.error}
      disabled={!days || !!daysError || !reasonCode || (reasonCode === 'Other' && !reasonNote.trim())}
      onConfirm={() => send.mutate({ days: days!, reasonCode, reasonNote: reasonNote.trim() || null })}
      onClose={onClose}
    >
      <p className="rd-muted">Mỗi Lô được gia hạn một lần, tổng số ngày nuôi không quá {w.maxDays} ngày. Admin duyệt; khi được duyệt, nhà đầu tư và khách đặt trước được báo ngày mới.</p>
      <Field name="days" label="Số ngày thêm" required error={daysError} hint={newDue ? `Ngày đến hạn mới: ${formatDate(newDue)}` : undefined}>
        <NumberInput value={days} onChange={setDays} unit="ngày" min={1} max={w.maxExtensionDays} />
      </Field>
      <Field name="reasonCode" label="Lý do" required>
        <Select value={reasonCode} onChange={(e) => setReasonCode(e.target.value)}>
          <option value="">Chọn lý do</option>
          {EXTENSION_REASONS.map(([value, text]) => <option key={value} value={value}>{text}</option>)}
        </Select>
      </Field>
      <Field name="reasonNote" label="Ghi chú" required={reasonCode === 'Other'}>
        <TextArea rows={2} value={reasonNote} maxLength={300} onChange={(e) => setReasonNote(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}
