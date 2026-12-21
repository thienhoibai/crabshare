import { useId, useState, type ReactNode } from 'react'
import { Info } from '../../shared/ui/icons'
import { DateInput, Field, MoneyInput, NumberInput, OpNote, OpPanel, TextArea, formatVnd, isoToDmy } from '../../shared/ui/console'
import {
  MAX_FUNDING_WINDOW_DAYS,
  MIN_FUNDING_WINDOW_DAYS,
  MODE_P_MIN_VIABLE_RATIO_PCT,
  inputWeightBracketsForCrabType,
} from './rasBatchModel'
import { DISCOUNT_ROUND_DAYS, type CostPlanMetrics, type RasCostPlanDraft } from './costPlanLogic'

export function InfoTip({
  label,
  text,
  align = 'center',
}: {
  label: string
  text: ReactNode
  align?: 'center' | 'start'
}) {
  const [open, setOpen] = useState(false)
  const tipId = useId()
  return (
    <span
      className={`bf-info${align === 'start' ? ' bf-info--start' : ''}${open ? ' is-open' : ''}`}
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
          Máy tính số kg thức ăn tươi{pctPerDay > 0 && ` bằng ${pctPerDay.toLocaleString('vi-VN')}% khối lượng cua mỗi ngày`}. Mức này do Quản trị đặt, dựa vào:
          {FEED_SOURCES.map((s) => (
            <span key={s.href} className="bf-source">
              <a href={s.href} target="_blank" rel="noreferrer">{s.name}</a>
              <span>{s.range}. Mở tài liệu, bấm Ctrl+F và tìm: “{s.find}”</span>
            </span>
          ))}
          Áp dụng cho thức ăn tươi như cá tạp, ốc.
        </>
      }
    />
  )
}

export default function CostPlanEditor({
  crabType,
  plannedQuantity,
  value,
  onChange,
  metrics,
  fundingDeadlineDate,
  fundingDeadlineError,
  minFundingDate,
  maxFundingDate,
  onFundingDeadlineChange,
  investorSaleDays,
  showMissing,
}: {
  crabType: string
  plannedQuantity: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
  fundingDeadlineDate: string
  fundingDeadlineError?: string
  minFundingDate: string
  maxFundingDate: string
  onFundingDeadlineChange: (isoDate: string) => void
  investorSaleDays: number
  showMissing: boolean
}) {
  const [touched, setTouched] = useState({ seed: false, feed: false, utilities: false })
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })
  const seedError = showMissing || touched.seed ? metrics.seedError : undefined
  const brackets = inputWeightBracketsForCrabType(crabType)
  const { feed, operatorOwnCost: own } = metrics
  const feedError = showMissing || touched.feed ? feed.error : undefined
  const showUtilities = showMissing || touched.utilities
  const utilitiesError = showUtilities ? metrics.utilities.error : undefined
  const utilitiesBasisError = showMissing ? metrics.utilities.basisError : undefined
  const daysText = `${feed.days} ngày${investorSaleDays > 0 ? ` (${feed.days - investorSaleDays} ngày nuôi và ${investorSaleDays} ngày bán đầu)` : ''}`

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
            <span>Tiền thức ăn{feed.kg > 0 && ` · ước tính ${feed.kg.toLocaleString('vi-VN')} kg`}</span>
            <strong>{feed.amount > 0 && !feed.error ? formatVnd(feed.amount) : '—'}</strong>
            {feed.kg > 0 && (
              <small>
                {feed.pctPerDay.toLocaleString('vi-VN')}% khối lượng cua mỗi ngày × {daysText}
                {feed.perCrabPerDay > 0 && !feed.error && `. Khoảng ${feed.perCrabPerDay.toLocaleString('vi-VN')} đ/con/ngày`}
              </small>
            )}
          </div>
        </div>

        <div className="bf-pair">
          <div className="bf-expense">
            <Field htmlFor="bf-utilities-amount" label="Điện, nước RAS cả vụ" required error={utilitiesError} descriptionId="utilities-error"
              hint={feed.days > 0 ? `Tính cho ${daysText}` : undefined}>
              <MoneyInput id="bf-utilities-amount" aria-label="Điện, nước RAS cả vụ" placeholder="Nhập số tiền (tối thiểu 1.000)"
                value={value.utilitiesAmount} onChange={(utilitiesAmount) => patch({ utilitiesAmount })}
                onBlur={() => setTouched({ ...touched, utilities: true })}
                aria-invalid={!!utilitiesError} aria-describedby={utilitiesError ? 'utilities-error' : undefined} />
            </Field>
          </div>
          {((showUtilities && metrics.utilities.note) || value.utilitiesBasis) && (
            <Field label="Lý do điều chỉnh tiền điện, nước" required={!!metrics.utilities.note}
              descriptionId="utilitiesBasis-error" error={utilitiesBasisError}>
              {metrics.utilities.note && <span className="bf-warning">{metrics.utilities.note}</span>}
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

      <div className="bf-capital-summary" aria-label="Dự kiến vốn gọi của lô">
        <div className="bf-capital-card">
          <span className="bf-label-with-tip">
            Vốn tối thiểu mở lô ({MODE_P_MIN_VIABLE_RATIO_PCT}%)
            <InfoTip
              label="Giải thích cách tính vốn tối thiểu"
              text="Bằng 80% số cua nuôi (làm tròn lên nguyên con) nhân với chi phí chuẩn mỗi con. Trước hạn gọi vốn, lô phải đạt ít nhất mức này mới bắt đầu nuôi; nếu không đủ hệ thống tự hoàn 100% tiền cho nhà đầu tư."
            />
          </span>
          <strong>{metrics.minViableCapital > 0 ? formatVnd(metrics.minViableCapital) : '—'}</strong>
          <small>
            {metrics.minViableCapital > 0
              ? `Từ ${metrics.minViableCrabs.toLocaleString('vi-VN')} con · đạt mức này lô mới mở`
              : 'Tự tính khi nhập đủ số cua và chi phí'}
          </small>
        </div>
        <div className="bf-capital-card is-max">
          <span className="bf-label-with-tip">
            Vốn tối đa / mục tiêu (100%)
            <InfoTip
              label="Giải thích cách tính vốn tối đa"
              text="Bằng chi phí chuẩn mỗi con (tổng 3 khoản chi ÷ số cua nuôi, làm tròn lên tới đồng) nhân với tổng số cua nuôi. Hệ thống khoá trần tại mức này để lô không gọi thừa vốn."
            />
          </span>
          <strong>{metrics.targetCapital > 0 ? formatVnd(metrics.targetCapital) : '—'}</strong>
          <small>
            {metrics.targetCapital > 0 && plannedQuantity
              ? `${plannedQuantity.toLocaleString('vi-VN')} con · ${formatVnd(metrics.costPerCrab)}/con`
              : 'Tự tính từ tổng chi phí cả vụ'}
          </small>
        </div>
      </div>

      <div className="bf-funding-deadline">
        <div className={`op-field ${fundingDeadlineError ? 'is-error' : ''}`}>
          <div className="bf-field-head">
            <label className="op-label" htmlFor="bf-funding-deadline">
              Hạn góp vốn
              <b className="op-danger" aria-hidden="true">*</b>
            </label>
            <InfoTip
              align="start"
              label="Giải thích hạn góp vốn"
              text={`Chọn từ ${isoToDmy(minFundingDate)} đến ${isoToDmy(maxFundingDate)} (${MIN_FUNDING_WINDOW_DAYS}–${MAX_FUNDING_WINDOW_DAYS} ngày tới). Đủ 100% vốn mục tiêu có thể bấm mở lô sớm; tới hạn nếu đạt vốn tối thiểu (80%) hệ thống tự chạy lô, không đủ sẽ tự huỷ và hoàn 100% tiền.`}
            />
          </div>
          <DateInput
            id="bf-funding-deadline"
            aria-label="Hạn góp vốn"
            value={fundingDeadlineDate}
            min={minFundingDate}
            max={maxFundingDate}
            aria-invalid={!!fundingDeadlineError}
            aria-describedby={fundingDeadlineError ? 'bf-funding-deadline-error' : 'bf-funding-deadline-hint'}
            onChange={onFundingDeadlineChange}
          />
          {fundingDeadlineError ? (
            <span id="bf-funding-deadline-error" className="op-field__error">
              {fundingDeadlineError}
            </span>
          ) : (
            <span id="bf-funding-deadline-hint" className="op-field__hint">
              Từ {isoToDmy(minFundingDate)} đến {isoToDmy(maxFundingDate)} ({MIN_FUNDING_WINDOW_DAYS}–{MAX_FUNDING_WINDOW_DAYS} ngày tới)
            </span>
          )}
        </div>
      </div>
    </OpPanel>
  )
}
