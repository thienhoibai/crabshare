/* Bảng chào giá theo quy cách của một Lô (BR-043): chọn quy cách từ GET /api/specs?crabType=, khai giá mỗi kg,
   khối lượng quy đổi mỗi con và số con chào bán. Cùng size thì hạng cao hơn không rẻ hơn; cùng hạng thì size lớn hơn không rẻ hơn. */
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { Checkbox, Field, MoneyInput, NumberInput, OpEmpty, OpNote, QueryView, formatVnd, useGet } from '../../shared/ui/console'

const refRange = (s: { refMinPricePerKg?: number | null; refMaxPricePerKg?: number | null; refMapePct?: number | null }) =>
  s.refMinPricePerKg && s.refMaxPricePerKg
    ? `${formatVnd(s.refMinPricePerKg)} – ${formatVnd(s.refMaxPricePerKg)}${s.refMapePct != null ? ` · MAPE ${String(s.refMapePct).replace('.', ',')}%` : ''}`
    : 'Chưa có giá tham khảo'

export type OfferDraft = { pricePerKg: number | null; conversionWeightG: number | null; offeredQuantity: number | null }
export type OfferDrafts = Record<string, OfferDraft>

/** Gom các dòng đã chọn và đã điền đủ thành body gửi API; trả null khi còn dòng thiếu số. */
export function offersToRequest(drafts: OfferDrafts): OfferRequest[] | null {
  const rows = Object.entries(drafts)
  if (rows.some(([, o]) => !o.pricePerKg || !o.conversionWeightG || !o.offeredQuantity)) return null
  return rows.map(([specCode, o]) => ({ specCode, pricePerKg: o.pricePerKg!, conversionWeightG: o.conversionWeightG!, offeredQuantity: o.offeredQuantity! }))
}

export default function BatchOffersEditor({ crabType, value, onChange, expectedWeightG }: {
  crabType: string
  value: OfferDrafts
  onChange: (next: OfferDrafts) => void
  /** Khối lượng trung bình dự kiến của Lô, điền sẵn vào ô quy đổi khi chọn một quy cách. */
  expectedWeightG: number | null
}) {
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType })
  const offered = Object.values(value).reduce((sum, o) => sum + (o.offeredQuantity ?? 0), 0)

  const toggle = (spec: SpecResponse, on: boolean) => {
    const next = { ...value }
    if (on) next[spec.specCode] = { pricePerKg: null, conversionWeightG: expectedWeightG, offeredQuantity: null }
    else delete next[spec.specCode]
    onChange(next)
  }
  const patch = (code: string, part: Partial<OfferDraft>) => onChange({ ...value, [code]: { ...value[code], ...part } })

  return (
    <QueryView query={specs}>
      {(rows) => rows.length === 0 ? <OpEmpty title="Loại cua này chưa có quy cách nào" /> : (
        <>
          <OpNote tone="info">Khoảng giá tham khảo theo mùa vụ từ dữ liệu giá lịch sử (kèm sai số MAPE), chỉ để đối chiếu và lưu vết cùng chào giá; không phải cam kết giá bán hay kết quả tài chính.</OpNote>
          <div className="bf-offers">
            {rows.map((s) => {
              const o = value[s.specCode]
              return (
                <div key={s.specCode} className={`bf-offer${o ? ' bf-offer--on' : ''}`}>
                  <div className="bf-offer__head">
                    <Checkbox checked={!!o} onChange={(on) => toggle(s, on)}>
                      <b className="bf-offer__name">{s.name}</b>
                    </Checkbox>
                    <small className="bf-offer__ref rd-muted rd-num">Tham khảo: {refRange(s)}</small>
                  </div>
                  {o && (
                    <div className="bf-offer__fields">
                      <Field label="Giá mỗi kg">
                        <MoneyInput sm value={o.pricePerKg} onChange={(v) => patch(s.specCode, { pricePerKg: v })} aria-label={`Giá mỗi kg của ${s.name}`} />
                      </Field>
                      <Field label="Mỗi con">
                        <NumberInput sm unit="g" max={5000} value={o.conversionWeightG} onChange={(v) => patch(s.specCode, { conversionWeightG: v })} aria-label={`Khối lượng quy đổi mỗi con của ${s.name}`} />
                      </Field>
                      <Field label="Số con">
                        <NumberInput sm unit="con" max={100000} value={o.offeredQuantity} onChange={(v) => patch(s.specCode, { offeredQuantity: v })} aria-label={`Số con chào bán của ${s.name}`} />
                      </Field>
                    </div>
                  )}
                </div>
              )
            })}
            <div className="bf-offers__foot">
              <span>Tổng số con chào bán</span>
              <b className="rd-num">{offered} con</b>
            </div>
          </div>
        </>
      )}
    </QueryView>
  )
}
