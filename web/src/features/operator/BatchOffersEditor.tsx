/* Bước 2 — Khối 1: Bảng giá bán sỉ theo cỡ cua Cà Mau (Size -> Số tiền đ/kg).
   - Gom các SKU của cùng một cỡ cân thương phẩm (M, L, XL; ẩn OUT trên Lô mới trừ khi bản nháp cũ đã chọn) thành 1 dòng cố định mỗi cỡ.
   - Ưu tiên chọn SKU đại diện cho mỗi cỡ: (1) SKU đã lưu trong offers, (2) G1, (3) SPECIAL, (4) SKU đầu tiên của cỡ đó.
   - Ô nhập Giá bán (đ/kg) đứng cố định tại chỗ (gõ giá tự động tích chọn dòng, không giật chiều cao),
     kèm huy hiệu đối chiếu cỡ cua đầu vào và kiểm tra doanh thu ước tính mỗi con so với Chi phí chuẩn mỗi con. */
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { Checkbox, MoneyInput, OpBadge, OpBtn, OpEmpty, OpNote, QueryView, formatVnd, useGet } from '../../shared/ui/console'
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

function parseRefFloorPrice(refText: string): number | null {
  const digits = refText.replace(/\D/g, '')
  if (!digits) return null
  const val = Number(digits)
  return val >= MIN_OFFER_PRICE && val <= MAX_OFFER_PRICE ? val : null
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
  plannedQuantity,
  seedAvgWeightG,
}: {
  crabType: string
  value: OfferDrafts
  onChange: (next: OfferDrafts) => void
  costPerCrab: number
  plannedQuantity: number | null
  seedAvgWeightG: number | null
}) {
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType })
  const rawList = specs.data ?? []

  const toggleSize = (row: DeduplicatedSizeRow, on: boolean) => {
    const next: OfferDrafts = { ...value }
    for (const c of row.candidates) delete next[c.specCode]
    if (on) {
      const mid =
        row.repSpec.refMinPricePerKg && row.repSpec.refMaxPricePerKg
          ? Math.round((row.repSpec.refMinPricePerKg + row.repSpec.refMaxPricePerKg) / 2 / 1000) * 1000
          : null
      next[row.repSpec.specCode] = { pricePerKg: mid }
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

  const fillRefPrices = (sizeRows: DeduplicatedSizeRow[]) => {
    const hasSelected = Object.keys(value).length > 0
    const next: OfferDrafts = { ...value }
    const targets = hasSelected
      ? sizeRows.filter((r) => r.candidates.some((c) => Boolean(value[c.specCode])))
      : sizeRows.filter((r) => r.sizeCode !== 'OUT')

    for (const r of targets) {
      for (const c of r.candidates) {
        if (c.specCode !== r.repSpec.specCode) delete next[c.specCode]
      }
      const refPrice =
        r.repSpec.refMinPricePerKg && r.repSpec.refMaxPricePerKg
          ? Math.round((r.repSpec.refMinPricePerKg + r.repSpec.refMaxPricePerKg) / 2 / 1000) * 1000
          : parseRefFloorPrice(r.meta.refText)
      if (refPrice) {
        next[r.repSpec.specCode] = { pricePerKg: refPrice }
      }
    }
    onChange(next)
  }

  return (
    <QueryView query={specs}>
      {(list) => {
        const sizeRows = deduplicateSpecsBySize(list, crabType, value)
        if (sizeRows.length === 0) {
          return <OpEmpty title="Nhóm cua này chưa có cỡ thương phẩm nào" />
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
            <div className="bf-offers__toolbar">
              {costPerCrab > 0 ? (
                <div className="bf-offers__cost-ref">
                  <span>Chi phí chuẩn mỗi con (Bước 1):</span>
                  <b className="rd-num">{formatVnd(costPerCrab)}</b>
                </div>
              ) : (
                <span className="rd-muted" style={{ fontSize: 13 }}>
                  Chọn các cỡ cua sẽ bán sỉ và nhập đơn giá mỗi kg.
                </span>
              )}
              <OpBtn type="button" variant="ghost" sm onClick={() => fillRefPrices(sizeRows)}>
                Điền nhanh giá chợ tham khảo
              </OpBtn>
            </div>

            <div className="bf-size-ledger">
              {sizeRows.map((r) => {
                const entry = value[r.repSpec.specCode]
                const isSelected = Boolean(entry)
                const price = entry?.pricePerKg ?? null
                const priceOutOfRange =
                  price !== null && price > 0 && (price < MIN_OFFER_PRICE || price > MAX_OFFER_PRICE)
                const estPerCrab =
                  price !== null && price > 0 ? Math.round((price * r.meta.stdWeightG) / 1000) : null
                const isBelowCost = costPerCrab > 0 && estPerCrab !== null && estPerCrab < costPerCrab

                const refDisplay =
                  r.repSpec.refMinPricePerKg && r.repSpec.refMaxPricePerKg
                    ? `${formatVnd(r.repSpec.refMinPricePerKg)} – ${formatVnd(r.repSpec.refMaxPricePerKg)}/kg`
                    : r.meta.refText

                const smallerThanInput =
                  isSelected &&
                  seedAvgWeightG !== null &&
                  seedAvgWeightG > 0 &&
                  r.meta.stdWeightG < seedAvgWeightG * 0.85
                const matchesInput =
                  !smallerThanInput &&
                  seedAvgWeightG !== null &&
                  seedAvgWeightG > 0 &&
                  r.meta.stdWeightG >= seedAvgWeightG * 0.9

                return (
                  <div key={r.sizeCode} className={`bf-size-row${isSelected ? ' is-on' : ''}`}>
                    <div className="bf-size-row__info">
                      <div className="bf-size-row__title-line">
                        <Checkbox checked={isSelected} onChange={(on) => toggleSize(r, on)}>
                          <b className="bf-size-row__name">{r.meta.title}</b>
                        </Checkbox>
                        {smallerThanInput && (
                          <OpBadge tone="warn">Nhỏ hơn cua đầu vào (~{seedAvgWeightG}g)</OpBadge>
                        )}
                        {matchesInput && <OpBadge tone="info">Phù hợp cỡ đầu vào</OpBadge>}
                      </div>
                      <div className="bf-size-row__meta rd-num">
                        Khung cân {r.meta.weightLabel} · Giá chợ tham khảo: {refDisplay}
                      </div>
                    </div>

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

                    <div className="bf-size-row__check">
                      {estPerCrab !== null ? (
                        isBelowCost ? (
                          <OpBadge tone="danger">
                            ~{formatVnd(estPerCrab)}/con · Thấp hơn vốn ({formatVnd(costPerCrab)})
                          </OpBadge>
                        ) : (
                          <OpBadge tone="ok">~{formatVnd(estPerCrab)}/con</OpBadge>
                        )
                      ) : (
                        <span className="rd-muted" style={{ fontSize: 12.5 }}>
                          ~{r.meta.stdWeightG}g/con
                        </span>
                      )}
                    </div>
                  </div>
                )
              })}
            </div>

            <p className="bf-shared-pool-note">
              Các cỡ đang chọn dùng chung giỏ tối đa{' '}
              <b>
                {plannedQuantity && plannedQuantity > 0
                  ? new Intl.NumberFormat('vi-VN').format(plannedQuantity)
                  : '…'}{' '}
                con
              </b>{' '}
              của Lô (thu hoạch cân thực tế cỡ nào giao cỡ đó, không cộng dồn số con).
            </p>

            {errors.length > 0 && <OpNote tone="danger">{errors[0]}</OpNote>}

            {belowCostRows.length > 0 && (
              <OpNote tone="warn">
                Cỡ <b>{belowCostRows.map((r) => r.meta.title).join(', ')}</b> đang có doanh thu ước tính mỗi con thấp hơn
                Chi phí chuẩn mỗi con (<b>{formatVnd(costPerCrab)}</b>). Vui lòng kiểm tra lại đơn giá để tránh lỗ vốn trên từng con bán ra.
              </OpNote>
            )}
          </>
        )
      }}
    </QueryView>
  )
}
