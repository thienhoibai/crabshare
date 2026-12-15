import { useState } from 'react'
import type { OfferRequest, SpecResponse } from '../../shared/api/api.gen'
import { NumberInput, OpEmpty, OpNote, formatVnd } from '../../shared/ui/console'

export type OfferDrafts = Record<string, { pricePerKg: number | null }>

function weightRange(s: SpecResponse) {
  const { weightFromG: from, weightToG: to, weightBoundary: boundary } = s
  if (from == null) return ''
  const lower = boundary === 'UpperInclusive' || boundary === 'BothExclusive' ? 'Trên ' : 'Từ '
  const upper = boundary === 'UpperInclusive' || boundary === 'BothInclusive' ? 'đến' : 'đến dưới'
  return `${lower}${from}${to == null ? '' : ` ${upper} ${to}`} g`
}

export function prepareOffers(specs: SpecResponse[] | undefined, drafts: OfferDrafts) {
  const rows = []
  const offers: OfferRequest[] = []
  const codes = new Set<string>()
  let previous: { size: string; price: number } | undefined
  for (const size of ['M', 'L', 'XL', 'OUT']) {
    const candidates = specs?.filter((s) => s.sizeCode === size) ?? []
    const saved = candidates.find((s) => drafts[s.specCode])
    const spec = saved ?? candidates.find((s) => s.gradeCode === 'G1') ?? candidates.find((s) => s.gradeCode === 'SPECIAL')
    if (!spec || (size === 'OUT' && !saved)) continue
    const price = drafts[spec.specCode]?.pricePerKg ?? null
    let error
    if (price !== null) {
      if (!Number.isInteger(price) || price < 50_000 || price > 5_000_000) {
        error = 'Nhập từ 50.000 đến 5.000.000 đ/kg.'
      } else if (size !== 'OUT' && previous && price < previous.price) {
        error = `Giá cỡ ${size} phải bằng hoặc cao hơn cỡ ${previous.size} (${formatVnd(previous.price)}/kg).`
      }
      if (!error) previous = { size, price }
    }
    // Giữ nguyên các hạng đã lưu trong lô cũ cho tới khi người nuôi sửa giá của cỡ đó.
    for (const { specCode } of candidates) {
      codes.add(specCode)
      const pricePerKg = drafts[specCode]?.pricePerKg
      if (pricePerKg != null) offers.push({ specCode, pricePerKg })
    }
    rows.push({ spec, size, candidates, price, error })
  }
  const outdated = specs && Object.keys(drafts).some((code) => !codes.has(code))
  const error = outdated ? 'Có cỡ đã ngừng bán. Xoá giá cũ để tiếp tục.'
    : !rows.some((row) => row.size !== 'OUT' && row.price !== null) ? 'Nhập giá cho ít nhất một cỡ cua.'
    : undefined
  return { rows, offers, error, outdated, codes, invalid: !!error || rows.some((row) => row.error) }
}

export default function BatchOffersEditor({ prices, value, onChange, costPerCrab, showMissing }: {
  prices: ReturnType<typeof prepareOffers>
  value: OfferDrafts
  onChange: (next: OfferDrafts) => void
  costPerCrab: number
  showMissing: boolean
}) {
  const [blurred, setBlurred] = useState<string[]>([])
  const { rows, error, outdated, codes } = prices
  if (!rows.length) return <OpEmpty title="Chưa có cỡ cua để bán" />
  return (
    <div className="bf-offers">
      {rows.map(({ spec, size, candidates, price, error: rowError }, index) => {
        const code = spec.specCode
        const show = showMissing || blurred.includes(code)
        const issue = (show && rowError) || (showMissing && !outdated && index === 0 && error)
        const weight = spec.conversionWeightG
        const below = show && !issue && price && weight && costPerCrab > 0 && price * weight < costPerCrab * 1000
        return (
          <div key={code} className={`bf-size-row${issue ? ' is-error' : ''}`}>
            <label htmlFor={code}><b>{size}</b>{weightRange(spec)}</label>
            <NumberInput id={code} value={price} unit="đ/kg" placeholder="Nhập giá"
              aria-label={`Giá bán cỡ ${size}`} aria-invalid={!!issue}
              aria-describedby={issue || below ? code + '-note' : undefined}
              onBlur={() => { if (!blurred.includes(code)) setBlurred([...blurred, code]) }}
              onChange={(v) => {
                const next = { ...value }
                for (const c of candidates) delete next[c.specCode]
                if (v !== null) next[code] = { pricePerKg: v }
                onChange(next)
              }} />
            {issue ? <span id={code + '-note'} className="op-field__error">{issue}</span>
              : below ? <span id={code + '-note'} className="bf-warning">
                  Giá quy đổi thấp hơn chi phí nuôi. Cần ít nhất {formatVnd(Math.ceil(costPerCrab * 1000 / weight))}/kg để bù chi phí, chưa tính phí nền tảng.
                </span> : null}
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
