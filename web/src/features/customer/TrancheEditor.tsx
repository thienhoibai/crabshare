/* Chia một đơn đặt trước thành các đợt giao (BR-234). Dùng khi đặt (POST /api/preorders, trường tranches)
   và khi sửa trước lúc Lô chuyển sang bán và giao (PUT /api/preorders/{orderNo}/tranches).
   Quy tắc của API: mỗi đợt một ngày đến hạn từ hôm nay (giờ Việt Nam) và không trước ngày nhận cua dự kiến của Lô; mỗi đợt có ít nhất một dòng;
   tổng các đợt của một quy cách bằng đúng số lượng đã đặt, cùng đơn vị với dòng đơn (con hoặc kg). */
import { Plus, Trash2 } from '../../shared/ui/icons'
import type { TrancheRequest } from '../../shared/api/api.gen'
import { DecimalInput, Field, Input, NumberInput, OpBadge, OpBtn, formatDate, formatVnd } from '../../shared/ui/console'
import { fmtKg } from './customerData'

export interface SplitLine {
  specCode: string
  pricePerKg: number
  conversionWeightG: number
  specName: string
  mode: string
  /** Số lượng đã đặt của dòng, theo đơn vị của dòng (con hoặc kg). */
  qty: number
}

export interface TrancheDraft {
  receiveTime?: string
  dueDate: string
  /** Số lượng của từng quy cách trong đợt này; null là không giao quy cách đó ở đợt này. */
  qty: Record<string, number | null>
}

const grams = (n: number) => Math.round(n * 1000)
const show = (line: SplitLine, n: number) => (line.mode === 'ByKg' ? fmtKg(n) : `${n} con`)
const sumOf = (line: SplitLine, tranches: TrancheDraft[]) => tranches.reduce((sum, t) => sum + grams(t.qty[line.specCode] ?? 0), 0) / 1000

/** Hai đợt đầu tiên gợi ý: chia đôi từng dòng, đợt sau nhận phần lẻ. */
export function startSplit(lines: SplitLine[], firstDate: string): TrancheDraft[] {
  const half = (l: SplitLine) => (l.mode === 'ByKg' ? Math.round((l.qty / 2) * 1000) / 1000 : Math.floor(l.qty / 2))
  const first: TrancheDraft = { dueDate: firstDate, qty: Object.fromEntries(lines.map((l) => [l.specCode, half(l) || null])) }
  const second: TrancheDraft = { dueDate: '', qty: Object.fromEntries(lines.map((l) => [l.specCode, (grams(l.qty) - grams(half(l))) / 1000 || null])) }
  return [first, second]
}

const localDay = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })

export function earliestDeliveryDate(receipt?: string | null) {
  const today = localDay.format(new Date())
  return receipt && receipt > today ? receipt : today
}

/** Câu báo lỗi đầu tiên của bản chia, hoặc null khi gửi được. */
export function splitProblem(lines: SplitLine[], tranches: TrancheDraft[], minDate: string, minimum = 0): string | null {
  if (tranches.length === 0) return 'Cần ít nhất một đợt giao.'
  for (const [i, t] of tranches.entries()) {
    if (minimum > 0) {
      const value = lines.reduce((sum, line) => {
        const qty = t.qty[line.specCode] ?? 0
        const weightG = line.mode === 'ByKg' ? grams(qty) : qty * line.conversionWeightG
        return sum + Math.round(weightG * line.pricePerKg / 1000)
      }, 0)
      if (value < minimum) return `Đợt ${i + 1} có ${formatVnd(value)} tiền cua, cần ít nhất ${formatVnd(minimum)}. Hãy tăng số lượng hoặc gộp đợt giao.`
    }
    if (!t.dueDate) return `Chọn ngày đến hạn cho đợt ${i + 1}.`
    if (t.dueDate < minDate) return `Đợt ${i + 1}: hãy chọn ngày giao từ ${formatDate(minDate)} trở đi.`
    if (!lines.some((l) => (t.qty[l.specCode] ?? 0) > 0)) return `Đợt ${i + 1} chưa có quy cách nào. Nhập số lượng hoặc xoá đợt.`
  }
  for (const l of lines) {
    if (grams(sumOf(l, tranches)) !== grams(l.qty)) return `Tổng các đợt của ${l.specName} phải bằng đúng ${show(l, l.qty)}.`
  }
  return null
}

/** Đổi bản chia thành body của API; thứ tự đợt theo ngày đến hạn. */
/** Các đợt theo thứ tự gửi lên máy chủ: đợt đến hạn sớm đứng trước. */
const inSendOrder = (tranches: TrancheDraft[]) => [...tranches].sort((a, b) => a.dueDate.localeCompare(b.dueDate))

export function toTrancheRequests(lines: SplitLine[], tranches: TrancheDraft[]): TrancheRequest[] {
  return inSendOrder(tranches)
    .map((t, i) => ({
      seq: i + 1,
      dueDate: t.dueDate,
      ...(t.receiveTime ? { receiveTime: t.receiveTime + ':00' } : {}),
      lines: lines
        .filter((l) => (t.qty[l.specCode] ?? 0) > 0)
        .map((l) => {
          const n = t.qty[l.specCode] ?? 0
          return l.mode === 'ByKg' ? { specCode: l.specCode, qtyKg: grams(n) / 1000 } : { specCode: l.specCode, qtyCrabs: n }
        }),
    }))
}

export function TrancheEditor({ lines, value, onChange, minDate, minimum = 0 }: {
  lines: SplitLine[]
  value: TrancheDraft[]
  onChange: (next: TrancheDraft[]) => void
  minDate: string
  minimum?: number
}) {
  // Máy chủ báo lỗi theo thứ tự gửi, có thể khác thứ tự đang hiện.
  const sent = inSendOrder(value)
  const patch = (index: number, change: Partial<TrancheDraft>) => onChange(value.map((t, i) => (i === index ? { ...t, ...change } : t)))
  return (
    <div className="op-stack" style={{ gap: 12 }}>
      {value.map((t, i) => (
        <div key={i} className="op-subform">
          <div className="is-wide op-between">
            <b>Đợt {i + 1}</b>
            {value.length > 1 && (
              <OpBtn type="button" variant="ghost" sm onClick={() => onChange(value.filter((_, j) => j !== i))}><Trash2 size={15} /> Xoá đợt</OpBtn>
            )}
          </div>
          <Field name={`tranches[${sent.indexOf(t)}].dueDate`} label="Ngày đến hạn giao" required>
            <Input type="date" sm value={t.dueDate} min={minDate} onChange={(e) => patch(i, { dueDate: e.target.value })} />
          </Field>
          <Field name={`tranches[${sent.indexOf(t)}].receiveTime`} label="Giờ nhận (giờ Việt Nam)">
            <Input type="time" sm value={t.receiveTime ?? '10:00'} onChange={e => patch(i, { receiveTime: e.target.value || '10:00' })} />
          </Field>
          {lines.map((l) => (
            <Field key={l.specCode} label={l.specName}>
              {l.mode === 'ByKg' ? (
                <DecimalInput sm unit="kg" value={t.qty[l.specCode] ?? null} onChange={(n) => patch(i, { qty: { ...t.qty, [l.specCode]: n } })} />
              ) : (
                <NumberInput sm unit="con" value={t.qty[l.specCode] ?? null} onChange={(n) => patch(i, { qty: { ...t.qty, [l.specCode]: n } })} />
              )}
            </Field>
          ))}
        </div>
      ))}
      <div className="op-between">
        <div className="op-inline">
          {lines.map((l) => {
            const done = sumOf(l, value)
            const ok = grams(done) === grams(l.qty)
            return <OpBadge key={l.specCode} tone={ok ? 'ok' : 'warn'}>{l.specName}: đã chia {show(l, done)} / {show(l, l.qty)}</OpBadge>
          })}
        </div>
        {minimum > 0 && value.length > 1 && <OpBtn type="button" variant="ghost" sm onClick={() => onChange([{
          ...value[0], dueDate: value[0].dueDate || minDate,
          qty: Object.fromEntries(lines.map(line => [line.specCode, line.qty])),
        }])}>Gộp thành một đợt</OpBtn>}
        <OpBtn type="button" variant="ghost" sm onClick={() => onChange([...value, { dueDate: '', qty: {} }])}><Plus size={15} /> Thêm đợt</OpBtn>
      </div>
    </div>
  )
}
