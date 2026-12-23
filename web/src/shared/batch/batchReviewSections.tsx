/* Các phần của Lô mà Admin đánh dấu sai khi trả về. Admin chọn phần và ghi góp ý; người nuôi thấy đúng phần đó tô đỏ. */
import type { BatchReviewIssue } from '../api/api.gen'
import { ArrowRight } from '../ui/icons'
import { Checkbox, Field, OpNote, TextArea } from '../ui/console'
import './batchReviewSections.css'

/** `anchor` là id của khối tương ứng trong form tạo Lô; mục "Khác" không gắn với khối nào. */
export const BATCH_SECTIONS: { key: string; label: string; hint: string; anchor?: string }[] = [
  { key: 'Plan', label: 'Kế hoạch nuôi', hint: 'Số cua, số ngày nuôi, hạn góp vốn, nơi cung cấp cua', anchor: 'plan' },
  { key: 'Costs', label: 'Chi phí', hint: 'Giá cua đầu vào, thức ăn, điện nước', anchor: 'costs' },
  { key: 'Prices', label: 'Giá bán', hint: 'Giá theo cỡ, giảm giá cua loại 2, bán kính giao', anchor: 'prices' },
  { key: 'Share', label: 'Chia lời', hint: 'Tỷ lệ sống và phần lời của người nuôi', anchor: 'share' },
  { key: 'Other', label: 'Vấn đề khác', hint: 'Điều không nằm trong bốn phần trên' },
]
const sectionOf = (key: string) => BATCH_SECTIONS.find((s) => s.key === key) ?? BATCH_SECTIONS[4]

export const reviewIssuesReady = (issues: BatchReviewIssue[]) => issues.length > 0 && issues.every((i) => i.note.trim())

export function BatchSectionPicker({ value, onChange }: { value: BatchReviewIssue[]; onChange: (next: BatchReviewIssue[]) => void }) {
  return (
    <fieldset className="brs-picker">
      <legend className="op-label">Lô sai ở phần nào?<b className="op-danger" aria-hidden="true">*</b></legend>
      {BATCH_SECTIONS.map((s) => {
        const issue = value.find((i) => i.section === s.key)
        return (
          <div key={s.key} className={issue ? 'is-on' : undefined}>
            <Checkbox checked={!!issue} onChange={(on) => onChange(on ? [...value, { section: s.key, note: '' }] : value.filter((i) => i !== issue))}>
              <b>{s.label}</b>
              <small>{s.hint}</small>
            </Checkbox>
            {issue && (
              <Field label={`Góp ý phần ${s.label.toLowerCase()}`} required hint={`${issue.note.length} / 300 ký tự`}>
                <TextArea rows={2} value={issue.note} maxLength={300} autoFocus
                  placeholder="Nói rõ số nào sai và cần sửa thành thế nào"
                  onChange={(e) => onChange(value.map((i) => (i === issue ? { ...i, note: e.target.value } : i)))} />
              </Field>
            )}
          </div>
        )
      })}
    </fieldset>
  )
}

/** Góp ý của Admin. Lô bị trả về trước khi có góp ý từng phần thì chỉ có một câu lý do. */
export function BatchReviewFeedback({ issues, reason, lead, onJump }: {
  issues?: BatchReviewIssue[] | null
  reason?: string | null
  lead: string
  onJump?: (anchor: string) => void
}) {
  if (!issues?.length) return reason ? <OpNote tone="danger"><b>{lead}:</b> {reason}</OpNote> : null
  return (
    <OpNote tone="danger" className="brs-feedback">
      <b>{lead} ở {issues.length} phần</b>
      <ul>
        {issues.map((i) => {
          const { label, anchor } = sectionOf(i.section)
          return (
            <li key={i.section}>
              {onJump && anchor
                ? <button type="button" onClick={() => onJump(anchor)}>{label} <ArrowRight size={14} aria-hidden="true" /></button>
                : <b>{label}</b>}
              <span>{i.note}</span>
            </li>
          )
        })}
      </ul>
    </OpNote>
  )
}
