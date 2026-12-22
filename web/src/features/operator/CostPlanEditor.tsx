import { useId, useState, type ReactNode } from 'react'
import { Info } from '../../shared/ui/icons'
import { DecimalInput, Field, MoneyInput, NumberInput, OpNote, OpPanel, TextArea, formatVnd } from '../../shared/ui/console'
import { inputWeightBracketsForCrabType } from './rasBatchModel'
import { DISCOUNT_ROUND_DAYS, type CostPlanMetrics, type RasCostPlanDraft } from './costPlanLogic'

export function InfoTip({
  label,
  text,
  align = 'center',
}: {
  label: string
  text: ReactNode
  align?: 'center' | 'start' | 'end'
}) {
  const [open, setOpen] = useState(false)
  const tipId = useId()
  return (
    <span
      className={`bf-info${align === 'start' ? ' bf-info--start' : align === 'end' ? ' bf-info--end' : ''}${open ? ' is-open' : ''}`}
      onMouseLeave={() => setOpen(false)}
    >
      <button
        type="button"
        className="op-help bf-info__btn"
        aria-label={label}
        aria-expanded={open}
        aria-describedby={tipId}
        onClick={(e) => {
          e.preventDefault()
          e.stopPropagation()
          setOpen((v) => !v)
        }}
      >
        <Info size={14} />
      </button>
      <span id={tipId} role="tooltip" className="bf-info__tip">{text}</span>
    </span>
  )
}

/** Nguồn của mức thức ăn mỗi ngày; liên kết mở đúng trang, kèm cụm từ để tìm nhanh. */
const FEED_SOURCES = [
  {
    name: 'FAO, sổ tay nuôi cua (Technical Paper 567), mục 9.3.3, trang 61',
    range: '7–10% khối lượng cua mỗi ngày',
    href: 'https://www.fao.org/docrep/015/ba0110e/ba0110e.pdf#page=81',
    find: 'percent of their total body weight',
  },
  {
    name: 'Giáo trình Nguyên lý và kỹ thuật nuôi cua biển, PGS.TS. Trần Ngọc Hải, Đại học Cần Thơ, mục 4.2.3, trang 101',
    range: '5–10% khối lượng thân mỗi ngày',
    href: 'https://sdmd2045.ctu.edu.vn/images/maic/books/8%20-%20Nguy%C3%AAn%20l%C3%BD%20v%C3%A0%20k%E1%BB%B9%20thu%E1%BA%ADt%20nu%C3%B4i%20cua%20bi%E1%BB%83n.pdf#page=115',
    find: 'từ 5-10% khối lượng thân',
  },
]

function FeedSourceTip({ pctPerDay }: { pctPerDay: number }) {
  return (
    <InfoTip
      align="start"
      label="Giải thích cách tính tiền thức ăn"
      text={
        <>
          Máy gợi ý số kg thức ăn{pctPerDay > 0 && ` bằng ${pctPerDay.toLocaleString('vi-VN')}% khối lượng cua mỗi ngày`} (các ngày bán đầu tính 50% duy trì). Bạn có thể bấm “Sửa số kg” để chỉnh theo thực tế trại. Tham khảo:
          {FEED_SOURCES.map((s) => (
            <span key={s.href} className="bf-source">
              <a href={s.href} target="_blank" rel="noreferrer">{s.name}</a>
              <span>{s.range}. Mở tài liệu, bấm Ctrl+F và tìm: “{s.find}”</span>
            </span>
          ))}
          Nuôi hộp RAS kín thường ít hao hơn ao đìa (2–5% mồi tươi hoặc ít hơn nếu dùng viên ẩm).
        </>
      }
    />
  )
}

export default function CostPlanEditor({
  crabType,
  value,
  onChange,
  metrics,
  investorSaleDays,
  showMissing,
}: {
  crabType: string
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
  investorSaleDays: number
  showMissing: boolean
}) {
  const [touched, setTouched] = useState({ seed: false, feed: false, utilities: false })
  const [editingFeedKg, setEditingFeedKg] = useState(value.feedKgOverride != null)
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })
  const seedError = showMissing || touched.seed ? metrics.seedError : undefined
  const brackets = inputWeightBracketsForCrabType(crabType)
  const { feed, operatorOwnCost: own } = metrics
  const feedError = showMissing || touched.feed ? feed.error : undefined
  const showUtilities = showMissing || touched.utilities
  const utilitiesError = showUtilities ? metrics.utilities.error : undefined
  const utilitiesBasisError = showMissing ? metrics.utilities.basisError : undefined
  const daysText = `${feed.days} ngày${investorSaleDays > 0 ? ` (${feed.days - investorSaleDays} ngày nuôi và ${investorSaleDays} ngày bán đầu)` : ''}`
  const feedDaysText = `${feed.effectiveDays.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} ngày quy đổi`
  const chillerChip = 'Chạy máy làm mát (chiller) 24/7'
  const presetKg = (pct: number) =>
    feed.suggestedKg > 0 && feed.pctPerDay > 0
      ? Math.max(0.5, Math.round((feed.suggestedKg * pct / feed.pctPerDay) * 10) / 10)
      : null

  return (
    <OpPanel title="Chi phí cả vụ" className="bf-cost">
      <fieldset className="bf-brackets">
        <legend>Cỡ cua đầu vào <span>(g/con)</span></legend>
        <div role="radiogroup" aria-label="Khoảng cỡ cua đầu vào">
          {brackets.map(({ id, label }) => (
            <label key={id}>
              <input type="radio" name="bracket" value={id} checked={value.seedBracketId === id}
                aria-label={label} onChange={() => patch({ seedBracketId: id })} />
              <span>{label.replace('g', '')}</span>
            </label>
          ))}
        </div>
      </fieldset>

      <div className="bf-pair">
        <Field label="Giá mua cua đầu vào" required error={seedError} descriptionId="bf-seed-error">
          <NumberInput unit="đ/kg" aria-label="Giá mua cua đầu vào" placeholder="Nhập giá mua"
            value={value.seedPricePerKg} onChange={(seedPricePerKg) => patch({ seedPricePerKg })}
            aria-invalid={!!seedError} aria-describedby={seedError ? 'bf-seed-error' : undefined}
            onBlur={() => setTouched({ ...touched, seed: true })} />
        </Field>
        <div className="bf-seed-computed">
          <span>Tiền mua cua{metrics.totalSeedKg > 0 && ` · ước tính ${metrics.totalSeedKg.toLocaleString('vi-VN')} kg`}</span>
          <strong>{metrics.seedAmount > 0 && !metrics.seedError ? formatVnd(metrics.seedAmount) : '—'}</strong>
        </div>
      </div>

      <div className="bf-running">
        <div className="bf-pair">
          <div className={`op-field ${feedError ? 'is-error' : ''}`}>
            <div className="bf-field-head">
              <label className="op-label" htmlFor="bf-feed-price">
                Giá dự kiến 1 kg thức ăn tươi
                <b className="op-danger" aria-hidden="true">*</b>
              </label>
              <FeedSourceTip pctPerDay={feed.pctPerDay} />
            </div>
            <NumberInput id="bf-feed-price" unit="đ/kg" aria-label="Giá dự kiến 1 kg thức ăn tươi" placeholder="Cá tạp, ốc…"
              value={value.feedPricePerKg} onChange={(feedPricePerKg) => patch({ feedPricePerKg })}
              onBlur={() => setTouched({ ...touched, feed: true })}
              aria-invalid={!!feedError} aria-describedby={feedError ? 'bf-feed-error' : undefined} />
            {feedError && <span id="bf-feed-error" className="op-field__error">{feedError}</span>}
          </div>
          <div className="bf-seed-computed" aria-label="Tiền thức ăn máy tính">
            <span>
              Tiền thức ăn{feed.kg > 0 && ` · ${feed.isCustomKg ? 'tự chỉnh' : 'ước tính'} ${feed.kg.toLocaleString('vi-VN')} kg`}
              {feed.suggestedKg > 0 && !editingFeedKg && (
                <>
                  {' '}
                  <button type="button" className="op-link bf-ref-fill" onClick={() => setEditingFeedKg(true)}>
                    Sửa số kg
                  </button>
                </>
              )}
            </span>
            <strong>{feed.amount > 0 && !feed.error && !feed.kgError ? formatVnd(feed.amount) : '—'}</strong>
            {feed.kg > 0 && (
              <small>
                {feed.isCustomKg
                  ? `Gợi ý mặc định ${feed.suggestedKg.toLocaleString('vi-VN')} kg (${feed.pctPerDay.toLocaleString('vi-VN')}%/ngày × ${feedDaysText})`
                  : `${feed.pctPerDay.toLocaleString('vi-VN')}% khối lượng cua mỗi ngày × ${daysText}`}
                {feed.perCrabPerDay > 0 && !feed.error && !feed.kgError && `. Khoảng ${feed.perCrabPerDay.toLocaleString('vi-VN')} đ/con/ngày`}
              </small>
            )}
            {editingFeedKg && feed.suggestedKg > 0 && (
              <div className="bf-feed-override">
                <DecimalInput
                  unit="kg"
                  aria-label="Số kg thức ăn cả vụ"
                  value={value.feedKgOverride ?? feed.suggestedKg}
                  onChange={(v) => patch({ feedKgOverride: v })}
                />
                <div className="bf-reason-chips" role="group" aria-label="Chọn nhanh khẩu phần thức ăn">
                  <button type="button" onClick={() => patch({ feedKgOverride: null })}>
                    Mồi tươi gợi ý ({feed.suggestedKg.toLocaleString('vi-VN')} kg)
                  </button>
                  {presetKg(2) != null && (
                    <button type="button" onClick={() => patch({ feedKgOverride: presetKg(2) })}>
                      Viên / ít hơn (~2%: {presetKg(2)!.toLocaleString('vi-VN')} kg)
                    </button>
                  )}
                  <button type="button" onClick={() => { patch({ feedKgOverride: null }); setEditingFeedKg(false) }}>
                    Xong
                  </button>
                </div>
                {feed.kgError && <span className="op-field__error">{feed.kgError}</span>}
              </div>
            )}
          </div>
        </div>

        <div className="bf-expense">
          <Field htmlFor="bf-utilities-amount" label="Điện, nước RAS cả vụ" required error={utilitiesError} descriptionId="utilities-error"
            hint={feed.days > 0 ? (
              <>
                Tính cho {daysText}
                {metrics.utilities.reference > 0 && ` · Tham chiếu ${formatVnd(metrics.utilities.reference)}`}
              </>
            ) : undefined}>
            <MoneyInput id="bf-utilities-amount" aria-label="Điện, nước RAS cả vụ" placeholder="Nhập số tiền (tối thiểu 1.000)"
              value={value.utilitiesAmount} onChange={(utilitiesAmount) => patch({ utilitiesAmount })}
              onBlur={() => setTouched({ ...touched, utilities: true })}
              aria-invalid={!!utilitiesError} aria-describedby={utilitiesError ? 'utilities-error' : undefined} />
          </Field>
          {metrics.utilities.reference > 0 && (
            <div className="bf-reason-chips" role="group" aria-label="Chọn nhanh mức điện, nước RAS">
              <button
                type="button"
                className={value.utilitiesAmount === metrics.utilities.reference ? 'is-active' : ''}
                onClick={() => patch({
                  utilitiesAmount: metrics.utilities.reference,
                  utilitiesBasis: value.utilitiesBasis === chillerChip ? '' : value.utilitiesBasis,
                })}
              >
                RAS thường ({formatVnd(metrics.utilities.reference)})
              </button>
              <button
                type="button"
                className={value.utilitiesAmount === metrics.utilities.chillerReference ? 'is-active' : ''}
                onClick={() => patch({
                  utilitiesAmount: metrics.utilities.chillerReference,
                  utilitiesBasis: value.utilitiesBasis || chillerChip,
                })}
              >
                Có chiller ({formatVnd(metrics.utilities.chillerReference)})
              </button>
            </div>
          )}
          {showUtilities && metrics.utilities.note && !metrics.utilities.requiresBasis && (
            <span className="bf-warning">{metrics.utilities.note}</span>
          )}
          {((showUtilities && metrics.utilities.requiresBasis) || value.utilitiesBasis) && (
            <Field label="Giải trình chi phí điện, nước cao hơn tham chiếu" required={metrics.utilities.requiresBasis}
              descriptionId="utilitiesBasis-error" error={utilitiesBasisError}>
              {metrics.utilities.note && <span className="bf-warning">{metrics.utilities.note}</span>}
              <div className="bf-reason-chips" role="group" aria-label="Gợi ý lý do điều chỉnh điện, nước">
                {[
                  'Chạy máy làm mát (chiller) 24/7',
                  'Giá điện sản xuất / kinh doanh cao',
                  'Pha nước mặn và chạy lọc công suất lớn',
                ].map((chip) => (
                  <button
                    key={chip}
                    type="button"
                    className={value.utilitiesBasis === chip ? 'is-active' : ''}
                    onClick={() => patch({ utilitiesBasis: chip })}
                  >
                    {chip}
                  </button>
                ))}
              </div>
              <TextArea value={value.utilitiesBasis} rows={2} maxLength={300} placeholder="Ghi lý do hoặc báo giá"
                aria-invalid={!!utilitiesBasisError} aria-describedby={utilitiesBasisError ? 'utilitiesBasis-error' : undefined}
                onChange={(e) => patch({ utilitiesBasis: e.target.value })} />
            </Field>
          )}
        </div>

        {own && (
          <OpNote tone="info">
            Vốn góp trả thức ăn và điện, nước tới hết ngày bán thứ {own.fromDay - 1}. Từ ngày bán thứ {own.fromDay} bạn tự trả:
            khoảng <b>{formatVnd(own.total)}</b> cho {own.days} ngày ({formatVnd(own.feed)} thức ăn và {formatVnd(own.utilities)} điện,
            nước) nếu chưa bán được con nào. Nếu phải bán thêm {DISCOUNT_ROUND_DAYS} ngày giảm giá thì khoảng <b>{formatVnd(own.withDiscountRound)}</b>.
          </OpNote>
        )}
      </div>
    </OpPanel>
  )
}
