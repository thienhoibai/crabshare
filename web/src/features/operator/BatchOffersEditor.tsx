/* Bảng giá bán sỉ theo cỡ cua (tinh gọn 2 cột: Cỡ cua -> Giá bán đ/kg):
   - Gom các SKU của cùng cỡ thương phẩm (M, L, XL; ẩn OUT trừ khi bản nháp cũ đã chọn) thành 1 dòng cố định mỗi cỡ.
   - Ưu tiên chọn SKU đại diện: (1) SKU đã lưu trong offers, (2) G1, (3) SPECIAL, (4) SKU đầu tiên.
   - Bỏ nút điền nhanh giá chợ, badge cỡ đầu vào, dòng khung cân/giá tham khảo và cột ước lượng g/con. */
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { Checkbox, MoneyInput, OpEmpty, OpNote, QueryView, formatVnd, useGet } from '../../shared/ui/console'
import { caMauSizeMeta, type CaMauSizeMeta } from './rasBatchModel'

export const MIN_OFFER_PRICE = 50_000
export const MAX_OFFER_PRICE = 5_000_000

const SIZE_ORDER = ['M', 'L', 'XL', 'OUT'] as const
const SIZE_RANK: Record<string, number> = { OUT: 0, M: 1, L: 2, XL: 3 }
const GRADE_RANK: Record<string, number> = { BELOW: 0, G1: 1, SPECIAL: 2 }

export type OfferDraft = { pricePerKg: number | null }
export type OfferDrafts = Record<string, OfferDraft>

interface DeduplicatedSizeRow {
  sizeCode: string
  repSpec: SpecResponse
  candidates: SpecResponse[]
  meta: CaMauSizeMeta
}

export function deduplicateSpecsBySize(
  list: SpecResponse[],
  crabType: string,
  drafts: OfferDrafts,
): DeduplicatedSizeRow[] {
  const rows: DeduplicatedSizeRow[] = []
  for (const sizeCode of SIZE_ORDER) {
    const candidates = list.filter((s) => s.sizeCode.trim().toUpperCase() === sizeCode)
    if (candidates.length === 0) continue
    if (sizeCode === 'OUT' && !candidates.some((s) => Boolean(drafts[s.specCode]))) continue

    const repSpec =
      candidates.find((s) => Boolean(drafts[s.specCode])) ??
      candidates.find((s) => s.gradeCode.trim().toUpperCase() === 'G1') ??
      candidates.find((s) => s.gradeCode.trim().toUpperCase() === 'SPECIAL') ??
      candidates[0]

    rows.push({
      sizeCode,
      repSpec,
      candidates,
      meta: caMauSizeMeta(crabType, sizeCode),
    })
  }
  return rows
}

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

/** Kiểm tra các ràng buộc chào giá Mode P: ít nhất 1 cỡ thương phẩm, giá 50k–5M, cỡ lớn không rẻ hơn cỡ nhỏ. */
export function validateOffers(
  drafts: OfferDrafts,
  specs: SpecResponse[] | undefined,
  crabType?: string,
): { missing: string[]; errors: string[] } {
  const entries = Object.entries(drafts)
  const missing: string[] = []
  const errors: string[] = []

  if (entries.length === 0) {
    missing.push('Cỡ cua chào bán')
    return { missing, errors }
  }

  if (entries.some(([, o]) => !o.pricePerKg || o.pricePerKg <= 0)) {
    missing.push('Giá bán mỗi kg cho cỡ cua đã chọn')
  }

  const outOfRange = entries.find(
    ([, o]) =>
      o.pricePerKg !== null &&
      o.pricePerKg > 0 &&
      (o.pricePerKg < MIN_OFFER_PRICE || o.pricePerKg > MAX_OFFER_PRICE),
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
      errors.push('Cần chọn ít nhất một cỡ cua thương phẩm')
    }

    const priced = selectedSpecs.filter(
      (x): x is { spec: SpecResponse; price: number } => x.price !== null && x.price > 0,
    )
    for (const a of priced) {
      for (const b of priced) {
        const sRankA = SIZE_RANK[a.spec.sizeCode.toUpperCase()] ?? 0
        const sRankB = SIZE_RANK[b.spec.sizeCode.toUpperCase()] ?? 0
        const gRankA = GRADE_RANK[a.spec.gradeCode.toUpperCase()] ?? 0
        const gRankB = GRADE_RANK[b.spec.gradeCode.toUpperCase()] ?? 0
        const largerSize = sRankA > sRankB
        const sameSizeHigherGrade = sRankA === sRankB && gRankA > gRankB
        if ((largerSize || sameSizeHigherGrade) && a.price < b.price) {
          const titleA = caMauSizeMeta(crabType ?? a.spec.crabType, a.spec.sizeCode).title
          const titleB = caMauSizeMeta(crabType ?? b.spec.crabType, b.spec.sizeCode).title
          errors.push(`Giá ${titleA} không được thấp hơn giá ${titleB}`)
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
  costPerCrab: number
}) {
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType })
  const rawList = specs.data ?? []

  const toggleSize = (row: DeduplicatedSizeRow, on: boolean) => {
    const next: OfferDrafts = { ...value }
    for (const c of row.candidates) delete next[c.specCode]
    if (on) {
      next[row.repSpec.specCode] = { pricePerKg: null }
    }
    onChange(next)
  }

  const patchSizePrice = (row: DeduplicatedSizeRow, pricePerKg: number | null) => {
    const wasSelected = row.candidates.some((c) => Boolean(value[c.specCode]))
    const next: OfferDrafts = { ...value }
    for (const c of row.candidates) {
      if (c.specCode !== row.repSpec.specCode) delete next[c.specCode]
    }
    if (wasSelected || (pricePerKg !== null && pricePerKg > 0)) {
      next[row.repSpec.specCode] = { pricePerKg }
    }
    onChange(next)
  }

  return (
    <QueryView query={specs}>
      {(list) => {
        const sizeRows = deduplicateSpecsBySize(list, crabType, value)
        if (sizeRows.length === 0) {
          return <OpEmpty title="Chưa có cỡ thương phẩm nào" />
        }

        const { errors } = validateOffers(value, rawList, crabType)
        const belowCostRows = sizeRows.filter((r) => {
          const entry = value[r.repSpec.specCode]
          if (!entry?.pricePerKg || entry.pricePerKg <= 0 || costPerCrab <= 0) return false
          const estPerCrab = Math.round((entry.pricePerKg * r.meta.stdWeightG) / 1000)
          return estPerCrab < costPerCrab
        })

        return (
          <>
            <div className="bf-size-ledger">
              {sizeRows.map((r) => {
                const entry = value[r.repSpec.specCode]
                const isSelected = Boolean(entry)
                const price = entry?.pricePerKg ?? null
                const priceOutOfRange =
                  price !== null && price > 0 && (price < MIN_OFFER_PRICE || price > MAX_OFFER_PRICE)

                return (
                  <div key={r.sizeCode} className={`bf-size-row${isSelected ? ' is-on' : ''}`}>
                    <Checkbox checked={isSelected} onChange={(on) => toggleSize(r, on)}>
                      <b className="bf-size-row__name">{r.meta.title}</b>
                    </Checkbox>

                    <div className="bf-size-row__input">
                      <MoneyInput
                        sm
                        min={1}
                        value={price}
                        onChange={(v) => patchSizePrice(r, v)}
                        placeholder="Nhập giá đ/kg"
                        aria-label={`Giá bán mỗi kg của ${r.meta.title}`}
                        aria-invalid={priceOutOfRange || undefined}
                      />
                    </div>
                  </div>
                )
              })}
            </div>

            {errors.length > 0 && <OpNote tone="danger">{errors[0]}</OpNote>}

            {belowCostRows.length > 0 && (
              <OpNote tone="warn">
                <b>{belowCostRows.map((r) => r.meta.title).join(', ')}</b> đang có giá quy đổi thấp hơn
                Chi phí chuẩn mỗi con (<b>{formatVnd(costPerCrab)}</b>).
              </OpNote>
            )}
          </>
        )
      }}
    </QueryView>
  )
}
