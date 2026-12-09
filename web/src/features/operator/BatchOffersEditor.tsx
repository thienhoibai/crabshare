/* Mắt xích 7 (Bước 2): Bảng giá bán sỉ theo quy cách (BR-043).
   Chủ trại chỉ chọn quy cách thuộc Loại cua và nhập duy nhất Giá bán mỗi kg (50.000–5.000.000 đ/kg);
   khối lượng quy đổi và sản lượng chào bán do hệ thống tự suy ra từ chuẩn kích cỡ và Số hộp đưa vào nuôi. */
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { Checkbox, Field, MoneyInput, OpBtn, OpEmpty, OpNote, QueryView, formatVnd, useGet } from '../../shared/ui/console'
import { standardSizeWeightG } from './rasBatchModel'

export const MIN_OFFER_PRICE = 50_000
export const MAX_OFFER_PRICE = 5_000_000

const SIZE_RANK: Record<string, number> = { OUT: 0, M: 1, L: 2, XL: 3 }
const GRADE_RANK: Record<string, number> = { BELOW: 0, G1: 1, SPECIAL: 2 }

const refRange = (s: { refMinPricePerKg?: number | null; refMaxPricePerKg?: number | null; refMapePct?: number | null }) =>
  s.refMinPricePerKg && s.refMaxPricePerKg
    ? `${formatVnd(s.refMinPricePerKg)} – ${formatVnd(s.refMaxPricePerKg)}${s.refMapePct != null ? ` · MAPE ${String(s.refMapePct).replace('.', ',')}%` : ''}`
    : 'Chưa có giá tham khảo'

export type OfferDraft = { pricePerKg: number | null }
export type OfferDrafts = Record<string, OfferDraft>

/** Gom các dòng đã chọn và đã điền giá hợp lệ thành body gửi API Mode P; trả null khi còn dòng thiếu giá. */
export function offersToRequest(drafts: OfferDrafts): OfferRequest[] | null {
  const rows = Object.entries(drafts)
  if (rows.length === 0) return null
  if (rows.some(([, o]) => !o.pricePerKg || o.pricePerKg <= 0)) return null
  return rows.map(([specCode, o]) => ({
    specCode,
    pricePerKg: Math.round(o.pricePerKg!),
  }))
}

/** Kiểm tra các ràng buộc chào giá Mode P: ít nhất 1 quy cách thương phẩm, giá 50k–5M, đúng thứ tự Size/Hạng (BR-043). */
export function validateOffers(
  drafts: OfferDrafts,
  specs: SpecResponse[] | undefined,
): { missing: string[]; errors: string[] } {
  const entries = Object.entries(drafts)
  const missing: string[] = []
  const errors: string[] = []

  if (entries.length === 0) {
    missing.push('Quy cách chào bán')
    return { missing, errors }
  }

  if (entries.some(([, o]) => !o.pricePerKg || o.pricePerKg <= 0)) {
    missing.push('Giá bán mỗi kg cho mọi quy cách đã chọn')
  }

  const outOfRange = entries.find(
    ([, o]) => o.pricePerKg !== null && o.pricePerKg > 0 && (o.pricePerKg < MIN_OFFER_PRICE || o.pricePerKg > MAX_OFFER_PRICE),
  )
  if (outOfRange) {
    errors.push('Giá bán mỗi kg phải từ 50.000 đến 5.000.000 đ/kg')
  }

  if (specs && specs.length > 0) {
    const specByCode = new Map(specs.map((s) => [s.specCode, s]))
    const selectedSpecs = entries
      .map(([code, o]) => ({ spec: specByCode.get(code), price: o.pricePerKg }))
      .filter((x): x is { spec: SpecResponse; price: number | null } => Boolean(x.spec))

    if (selectedSpecs.length > 0 && !selectedSpecs.some((x) => x.spec.sizeCode.toUpperCase() !== 'OUT')) {
      errors.push('Cần chọn ít nhất một quy cách thương phẩm (cỡ M, L hoặc XL)')
    }

    const priced = selectedSpecs.filter((x): x is { spec: SpecResponse; price: number } => x.price !== null && x.price > 0)
    for (const a of priced) {
      for (const b of priced) {
        const sRankA = SIZE_RANK[a.spec.sizeCode.toUpperCase()] ?? 0
        const sRankB = SIZE_RANK[b.spec.sizeCode.toUpperCase()] ?? 0
        const gRankA = GRADE_RANK[a.spec.gradeCode.toUpperCase()] ?? 0
        const gRankB = GRADE_RANK[b.spec.gradeCode.toUpperCase()] ?? 0
        const sameSizeHigherGrade = sRankA === sRankB && gRankA > gRankB
        const sameGradeLargerSize = gRankA === gRankB && sRankA > sRankB
        if ((sameSizeHigherGrade || sameGradeLargerSize) && a.price < b.price) {
          errors.push(`Giá ${a.spec.name} không được thấp hơn giá ${b.spec.name}`)
          return { missing, errors }
        }
      }
    }
  }

  return { missing, errors }
}

export default function BatchOffersEditor({
  crabType,
  value,
  onChange,
  costPerCrab,
}: {
  crabType: string
  value: OfferDrafts
  onChange: (next: OfferDrafts) => void
  /** Chi phí chuẩn mỗi con từ Bước 1, hiển thị làm điểm tựa đối chiếu đơn giá. */
  costPerCrab: number
}) {
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType })
  const rows = specs.data ?? []

  const toggle = (spec: SpecResponse, on: boolean) => {
    const next = { ...value }
    if (on) {
      const mid =
        spec.refMinPricePerKg && spec.refMaxPricePerKg
          ? Math.round((spec.refMinPricePerKg + spec.refMaxPricePerKg) / 2 / 1000) * 1000
          : null
      next[spec.specCode] = { pricePerKg: mid }
    } else {
      delete next[spec.specCode]
    }
    onChange(next)
  }

  const patchPrice = (code: string, pricePerKg: number | null) =>
    onChange({ ...value, [code]: { pricePerKg } })

  const fillRefPrices = (list: SpecResponse[]) => {
    const hasSelected = Object.keys(value).length > 0
    const next: OfferDrafts = { ...value }
    const targets = hasSelected
      ? list.filter((s) => Boolean(value[s.specCode]))
      : list.filter((s) => s.sizeCode.toUpperCase() !== 'OUT')

    for (const s of targets) {
      if (s.refMinPricePerKg && s.refMaxPricePerKg) {
        const mid = Math.round((s.refMinPricePerKg + s.refMaxPricePerKg) / 2 / 1000) * 1000
        next[s.specCode] = { pricePerKg: mid }
      }
    }
    onChange(next)
  }

  const pricedEntries = rows
    .filter((s) => value[s.specCode]?.pricePerKg && (value[s.specCode].pricePerKg ?? 0) > 0)
    .map((s) => {
      const price = value[s.specCode].pricePerKg!
      const stdWeightG = standardSizeWeightG(crabType, s.sizeCode)
      return { spec: s, price, perCrabEquiv: Math.round((price * stdWeightG) / 1000) }
    })

  const maxPerCrabEquiv = pricedEntries.length > 0 ? Math.max(...pricedEntries.map((x) => x.perCrabEquiv)) : null
  const belowCostWarn = costPerCrab > 0 && maxPerCrabEquiv !== null && maxPerCrabEquiv < costPerCrab
  const { errors } = validateOffers(value, rows)
  const hasAnyRef = rows.some((s) => s.refMinPricePerKg && s.refMaxPricePerKg)

  return (
    <QueryView query={specs}>
      {(list) =>
        list.length === 0 ? (
          <OpEmpty title="Loại cua này chưa có quy cách nào" />
        ) : (
          <>
            <div className="bf-offers__toolbar">
              {costPerCrab > 0 && (
                <div className="bf-offers__cost-ref">
                  <span>Chi phí chuẩn mỗi con (Bước 1):</span>
                  <b className="rd-num">{formatVnd(costPerCrab)}</b>
                </div>
              )}
              {hasAnyRef && (
                <OpBtn type="button" variant="ghost" sm onClick={() => fillRefPrices(list)}>
                  Điền nhanh giá tham khảo
                </OpBtn>
              )}
            </div>

            <OpNote tone="info">
              Khoảng giá tham khảo theo mùa vụ từ dữ liệu giá lịch sử (kèm sai số MAPE), chỉ để đối chiếu và lưu vết cùng chào giá; không phải cam kết giá bán hay kết quả tài chính.
            </OpNote>

            <div className="bf-offers">
              {list.map((s) => {
                const o = value[s.specCode]
                const stdWeightG = standardSizeWeightG(crabType, s.sizeCode)
                const priceInvalid =
                  o?.pricePerKg !== null &&
                  o?.pricePerKg !== undefined &&
                  o.pricePerKg > 0 &&
                  (o.pricePerKg < MIN_OFFER_PRICE || o.pricePerKg > MAX_OFFER_PRICE)
                return (
                  <div key={s.specCode} className={`bf-offer${o ? ' bf-offer--on' : ''}`}>
                    <div className="bf-offer__head">
                      <Checkbox checked={!!o} onChange={(on) => toggle(s, on)}>
                        <b className="bf-offer__name">{s.name}</b>
                      </Checkbox>
                      <small className="bf-offer__ref rd-muted rd-num">
                        Chuẩn ~{stdWeightG} g/con · Tham khảo: {refRange(s)}
                      </small>
                    </div>
                    {o && (
                      <div className="bf-offer__fields bf-offer__fields--single">
                        <Field
                          label="Giá bán mỗi kg (đ)"
                          error={priceInvalid ? 'Giá bán phải từ 50.000 đến 5.000.000 đ/kg' : undefined}
                        >
                          <MoneyInput
                            sm
                            value={o.pricePerKg}
                            onChange={(v) => patchPrice(s.specCode, v)}
                            placeholder="ví dụ 550.000"
                            aria-label={`Giá bán mỗi kg của ${s.name}`}
                          />
                        </Field>
                      </div>
                    )}
                  </div>
                )
              })}
            </div>

            {errors.length > 0 && <OpNote tone="danger">{errors[0]}</OpNote>}

            {belowCostWarn && (
              <OpNote className="warn">
                Kiểm tra lại đơn giá: mức giá bán mỗi kg cao nhất đang nhập quy đổi theo khối lượng chuẩn của quy cách ({formatVnd(maxPerCrabEquiv!)}) đang thấp hơn Chi phí chuẩn mỗi con ({formatVnd(costPerCrab)}). Vui lòng rà soát để tránh nhập nhầm đơn vị hoặc thiếu chữ số.
              </OpNote>
            )}
          </>
        )
      }
    </QueryView>
  )
}
