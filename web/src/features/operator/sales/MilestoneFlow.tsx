/* Các mốc giải ngân của một Lô xếp thành chuỗi bước: mốc đã chi, mốc kế tiếp kèm điều còn thiếu, và nút xin giải ngân (BR-144, BR-145).
   Dùng ở trang /operator/disbursements và ở mục "Giải ngân và quyết toán" của trang làm việc Lô. */
import { useState } from 'react'
import { HandCoins } from '../../../shared/ui/icons'
import { Field, Money, OpBtn, OpConfirm, OpFlow, TextArea, formatDate, formatDateTime, formatVnd, label, plainText, useSend, type FlowStep } from '../../../shared/ui/console'
import { batchHref, dueText, enc, operatorAmount, type MilestoneTranche } from './common'
import { LotName } from '../../../shared/lots/lots'

const DONE = ['Released']
const DEAD = ['Blocked', 'Stopped']

/** Mốc kế tiếp cần làm: mốc đầu tiên chưa giải ngân và chưa bị dừng. */
export const nextMilestone = (rows: MilestoneTranche[]) => rows.find((t) => !DONE.includes(t.status) && !DEAD.includes(t.status))

/** Mốc đang có việc cho người nuôi: xin được ngay hoặc phải giải trình. */
export const needsAction = (t: MilestoneTranche) => t.canRequest || t.status === 'NeedsExplanation'

function instructionLabel(status: string | null | undefined): string {
  switch (status) {
    case 'Created': return 'Đã duyệt, chờ chuyển'
    case 'Sent': return 'Đang chờ xác nhận chuyển tiền'
    case 'Failed': return 'Chuyển thất bại, cần xử lý'
    case 'Cancelled': return 'Lệnh chi đã huỷ'
    case 'Succeeded': return 'Đã chuyển tiền'
    default: return 'Cần đối soát lệnh chi'
  }
}

function step(t: MilestoneTranche, isNext: boolean, name?: string): FlowStep {
  const resolvedName = t.paysSupplierDirectly && t.milestoneKind === 'Receipt' ? 'Đợt 1 · Thức ăn, điện nước đầu vụ' : name ?? t.milestoneName ?? undefined
  const heading = resolvedName?.startsWith('Đợt ') ? resolvedName : `Mốc ${t.trancheNo}${resolvedName ? ` · ${resolvedName}` : ''}`
  const title = `${heading} · ${formatVnd(operatorAmount(t))}`
  if (t.status === 'Released') {
    return { title, sub: `Đã duyệt ${formatDate(t.releasedAt)} · ${instructionLabel(t.instructionStatus)}`, state: 'done' }
  }
  if (DEAD.includes(t.status)) return { title, sub: t.blockedReason ? plainText(t.blockedReason) : label('tranche', t.status), state: 'bad' }
  if (t.status === 'Requested') return { title, sub: 'Chờ Admin duyệt', state: 'now' }
  if (t.status === 'NeedsExplanation') {
    if (t.explanationExpired) {
      return { title, sub: `Đã quá hạn giải trình 72 giờ (${formatDateTime(t.explanationDeadline)}) · Chờ Admin xử lý`, state: 'bad' }
    }
    const due = dueText(t.explanationDeadline)
    return { title, sub: `Cần giải trình trước ${formatDateTime(t.explanationDeadline)}${due ? ` (${due.text})` : ''}${t.blockedReason ? `. ${plainText(t.blockedReason)}` : ''}`, state: 'bad' }
  }
  if (!isNext) {
    return {
      title,
      sub: t.milestoneKind === 'MidCycle' && t.midCycleEligibleAt ? `Mở giữa vụ từ ${formatDateTime(t.midCycleEligibleAt)}` : undefined,
      state: 'todo',
    }
  }
  // Đã thu hoạch mà hồ sơ còn vướng thì mốc không tự trôi qua: Admin kết luận theo những gì đã có.
  const note = t.conclusion ? ' Không bổ sung được thì Admin kết luận theo hồ sơ.'
    : t.milestoneKind === 'MidCycle' && t.midCycleEligibleAt ? ` · Mở từ ${formatDateTime(t.midCycleEligibleAt)}` : ''
  return { title, sub: t.canRequest ? 'Đủ điều kiện xin giải ngân' : `Còn thiếu: ${t.blockedReason ? plainText(t.blockedReason) : t.unlockCondition}${note}`, state: 'now' }
}

/** Nơi người nuôi tự gỡ được điều đang chặn mốc; các lý do khác chờ Admin hoặc kiểm phẩm. */
function fixLink(t: MilestoneTranche | undefined): { href: string; text: string } | null {
  if (t?.blockerCode === 'tranche.evidence_flagged') return { href: '/operator/evidence', text: 'Xử lý bằng chứng bị gắn cờ' }
  if (t?.blockerCode === 'tranche.missing_box_photos') return { href: batchHref(t.batchCode, 'holding'), text: 'Thêm ảnh hộp ở tab Lưu nuôi' }
  if (t?.blockerCode === 'tranche.missing_logs') return { href: batchHref(t.batchCode, 'logs'), text: 'Xem ngày thiếu ở tab Nhật ký' }
  return null
}

export function MilestoneFlow({ rows, owner, names }: {
  rows: MilestoneTranche[]
  /** Chỉ chủ hộ nuôi xin giải ngân được. */
  owner: boolean
  /** Tên mốc theo số thứ tự, lấy từ kế hoạch chi phí của Lô (nếu có). */
  names?: Record<number, string>
}) {
  const [target, setTarget] = useState<MilestoneTranche | null>(null)
  const [explanationNote, setExplanationNote] = useState('')
  const request = useSend<MilestoneTranche, { explanationNote?: string } | undefined>(
    'post',
    () => (target ? `/api/batches/${enc(target.batchCode)}/tranches/${target.trancheNo}/request` : ''),
    {
      success: (t) => `Đã gửi yêu cầu giải ngân mốc ${t.trancheNo}.`,
      quietError: true,
      onSuccess: () => { setTarget(null); setExplanationNote('') },
    },
  )
  const next = nextMilestone(rows)
  const ready = rows.find((t) => t.canRequest)
  const fix = fixLink(next)
  const needsNote = target?.status === 'NeedsExplanation'
  const noteText = explanationNote.trim()

  return (
    <>
      <OpFlow steps={rows.map((t) => step(t, t === next, names?.[t.trancheNo]))} />
      {fix && <a className="op-link" href={fix.href}>{fix.text}</a>}
      {ready && (owner
        ? <div><OpBtn onClick={() => { request.reset(); setExplanationNote(''); setTarget(ready) }}><HandCoins size={17} /> {ready.status === 'NeedsExplanation' ? 'Xin lại' : 'Xin giải ngân'} mốc {ready.trancheNo}</OpBtn></div>
        : <small className="rd-muted">Chủ hộ nuôi mới gửi được yêu cầu giải ngân.</small>)}

      {target && (
        <OpConfirm
          title={needsNote ? `Gửi giải trình & xin lại mốc ${target.trancheNo}` : `Xin giải ngân mốc ${target.trancheNo}`}
          sub={<LotName code={target.batchCode} />}
          confirmLabel="Gửi yêu cầu"
          pending={request.isPending}
          error={request.error}
          disabled={!!needsNote && noteText.length < 1}
          onConfirm={() => request.mutate(needsNote ? { explanationNote: noteText } : undefined)}
          onClose={() => setTarget(null)}
        >
          <p>Gửi Admin duyệt chi <b><Money value={operatorAmount(target)} /></b> về tài khoản nhận tiền của hộ nuôi.</p>
          {needsNote && (
            <Field label="Nội dung giải trình bổ sung" required hint="Nêu rõ bằng chứng hoặc thông tin mới sau lần Admin yêu cầu.">
              <TextArea rows={3} maxLength={1000} value={explanationNote} onChange={(e) => setExplanationNote(e.target.value)} />
            </Field>
          )}
        </OpConfirm>
      )}
    </>
  )
}
