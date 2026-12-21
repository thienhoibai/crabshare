import { useState } from 'react'
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { NumberInput, OpEmpty, OpNote, formatVnd } from '../../shared/ui/console'
import { assessOutputSizeForInput, type InputWeightBracket, type OutputSizeAssessment } from './rasBatchModel'

export type OfferDrafts = Record<string, { pricePerKg: number | null }>

function weightRange(s: SpecResponse) {
  const { weightFromG: from, weightToG: to, weightBoundary: boundary } = s
  if (from == null) return s.sizeCode === 'OUT' ? 'Ngoài chuẩn' : ''
  const lower = boundary === 'UpperInclusive' || boundary === 'BothExclusive' ? 'Trên ' : 'Từ '
  const upper = boundary === 'UpperInclusive' || boundary === 'BothInclusive' ? 'đến' : 'đến dưới'
  return to == null ? `${lower}${from} g trở lên` : `${lower}${from} ${upper} ${to} g`
}

export function prepareOffers(
  specs: SpecResponse[] | undefined,
  drafts: OfferDrafts,
  inputBracket?: InputWeightBracket,
) {
  const rows: {
    spec: SpecResponse
    size: string
    label: string
    candidates: SpecResponse[]
    price: number | null
    error?: string
    compatibility: OutputSizeAssessment
  }[] = []
  const offers: OfferRequest[] = []
  const codes = new Set<string>()
  let previous: { label: string; price: number } | undefined
  for (const size of ['M', 'L', 'XL', 'XXL', 'OUT']) {
    const candidates = specs?.filter((s) => s.sizeCode === size) ?? []
    const saved = candidates.find((s) => drafts[s.specCode])
    const spec = saved ?? candidates.find((s) => s.gradeCode === 'G1') ?? candidates.find((s) => s.gradeCode === 'SPECIAL')
    // Chỉ ẩn cỡ M nhỏ hơn 250 g (vd: bản nháp cũ) và OUT khỏi form tạo lô mới; hiện mốc 250–<300 g cho Cua thịt.
    if (!spec) continue
    const hideSmallM = size === 'M' && (spec.weightFromG == null || spec.weightFromG < 250)
    if ((hideSmallM || size === 'OUT') && !saved) continue
    const rangeLabel = weightRange(spec) || (size === 'OUT' ? 'Ngoài chuẩn' : spec.name)
    const compatibility: OutputSizeAssessment = inputBracket
      ? assessOutputSizeForInput(spec, inputBracket)
      : { status: 'plausible' }
    const blocked = compatibility.status === 'blocked_smaller'
    const price = drafts[spec.specCode]?.pricePerKg ?? null
    let error: string | undefined
    if (price !== null) {
      if (blocked && inputBracket) {
        error = `Khoảng ${rangeLabel} nhỏ hơn cỡ cua đầu vào (${inputBracket.label}). Xoá giá mức này hoặc chọn lại cỡ đầu vào.`
      } else if (!Number.isInteger(price) || price < 50_000 || price > 5_000_000) {
        error = 'Nhập từ 50.000 đến 5.000.000 đ/kg.'
      } else if (size !== 'OUT' && previous && price < previous.price) {
        error = `Giá mức ${rangeLabel} phải bằng hoặc cao hơn mức ${previous.label} (${formatVnd(previous.price)}/kg).`
      }
      if (!error && !blocked) previous = { label: rangeLabel, price }
    }
    // Giữ nguyên các hạng đã lưu trong lô cũ cho tới khi người nuôi sửa giá của khoảng cân đó.
    for (const { specCode } of candidates) {
      codes.add(specCode)
      const pricePerKg = drafts[specCode]?.pricePerKg
      if (pricePerKg != null && !blocked) offers.push({ specCode, pricePerKg })
    }
    rows.push({ spec, size, label: rangeLabel, candidates, price, error, compatibility })
  }
  const outdated = specs && Object.keys(drafts).some((code) => !codes.has(code))
  const hasEligiblePrice = rows.some((row) => row.size !== 'OUT' && row.compatibility.status !== 'blocked_smaller' && row.price !== null)
  const firstEligibleIdx = rows.findIndex((row) => row.size !== 'OUT' && row.compatibility.status !== 'blocked_smaller')
  const error = outdated ? 'Có mức giá đã ngừng bán. Xoá giá cũ để tiếp tục.'
    : !hasEligiblePrice ? 'Nhập giá cho ít nhất một khoảng khối lượng phù hợp.'
    : undefined
  return {
    rows,
    offers,
    error,
    outdated,
    codes,
    firstEligibleIdx: firstEligibleIdx >= 0 ? firstEligibleIdx : 0,
    invalid: !!error || rows.some((row) => !!row.error),
  }
}

export default function BatchOffersEditor({ prices, value, onChange, costPerCrab, inputBracket, showMissing }: {
  prices: ReturnType<typeof prepareOffers>
  value: OfferDrafts
  onChange: (next: OfferDrafts) => void
  costPerCrab: number
  inputBracket: InputWeightBracket
  showMissing: boolean
}) {
  const [blurred, setBlurred] = useState<string[]>([])
  const { rows, error, outdated, codes, firstEligibleIdx } = prices
  if (!rows.length) return <OpEmpty title="Chưa có khoảng khối lượng cua để bán" />
  return (
    <div className="bf-offers">
      {rows.map(({ spec, label: rangeLabel, candidates, price, error: rowError, compatibility }, index) => {
        const code = spec.specCode
        const blocked = compatibility.status === 'blocked_smaller'
        const disabled = blocked && price === null
        const show = showMissing || blurred.includes(code) || (blocked && price !== null)
        const issue = (show && rowError) || (showMissing && !outdated && index === firstEligibleIdx && error)
        const weight = spec.conversionWeightG
        const below = show && !issue && !blocked && price && weight && costPerCrab > 0 && price * weight < costPerCrab * 1000
        const sizeWarn = !issue && !blocked && price !== null && (compatibility.status === 'warn_borderline_low' || compatibility.status === 'warn_high_jump')
          ? compatibility.message
          : undefined
        const clearRow = () => {
          const next = { ...value }
          for (const c of candidates) delete next[c.specCode]
          onChange(next)
        }
        return (
          <div key={code} className={`bf-size-row${issue ? ' is-error' : ''}${disabled ? ' is-unavailable' : ''}`}>
            <label htmlFor={code}><b>{rangeLabel}</b></label>
            <NumberInput id={code} value={price} unit="đ/kg"
              disabled={disabled}
              placeholder={disabled ? 'Không áp dụng' : 'Nhập giá'}
              aria-label={`Giá bán mức ${rangeLabel}`} aria-invalid={!!issue}
              aria-describedby={issue || below || sizeWarn || disabled ? code + '-note' : undefined}
              onBlur={() => { if (!blurred.includes(code)) setBlurred([...blurred, code]) }}
              onChange={(v) => {
                const next = { ...value }
                for (const c of candidates) delete next[c.specCode]
                if (v !== null) next[code] = { pricePerKg: v }
                onChange(next)
              }} />
            {disabled ? (
              <span id={code + '-note'} className="bf-size-blocked">
                Nhỏ hơn cỡ cua đầu vào ({inputBracket.label}) — cua sau nuôi không giảm ký về khoảng này.
              </span>
            ) : issue ? (
              <span id={code + '-note'} className="op-field__error">
                {issue}
                {blocked && price !== null && (
                  <>
                    {' '}
                    <button type="button" className="op-link" onClick={clearRow}>
                      Xoá giá mức này
                    </button>
                  </>
                )}
              </span>
            ) : (below || sizeWarn) ? (
              <span id={code + '-note'} className="bf-warning">
                {below && `Giá quy đổi thấp hơn chi phí nuôi. Cần ít nhất ${formatVnd(Math.ceil(costPerCrab * 1000 / weight!))}/kg để bù chi phí, chưa tính phí nền tảng.`}
                {below && sizeWarn ? ' ' : ''}
                {sizeWarn}
              </span>
            ) : null}
          </div>
        )
      })}
      {outdated && <OpNote tone="warn">{error}{' '}
        <button type="button" className="op-link"
          onClick={() => onChange(Object.fromEntries(Object.entries(value).filter(([code]) => codes.has(code))))}>
          Xoá giá đã ngừng bán
        </button>
      </OpNote>}
    </div>
  )
}
