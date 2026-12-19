import { useId, useState } from 'react'
import { Info } from '../../shared/ui/icons'
import { DateInput, Field, MoneyInput, NumberInput, OpPanel, TextArea, formatVnd } from '../../shared/ui/console'
import { MODE_P_MIN_VIABLE_RATIO_PCT, inputWeightBracketsForCrabType } from './rasBatchModel'
import type { CostPlanMetrics, RasCostPlanDraft } from './costPlanLogic'

export function InfoTip({
  label,
  text,
  align = 'center',
}: {
  label: string
  text: string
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
  showMissing: boolean
}) {
  const [touched, setTouched] = useState({ seed: false, feed: false, utilities: false })
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })
  const seedError = showMissing || touched.seed ? metrics.seedError : undefined
  const brackets = inputWeightBracketsForCrabType(crabType)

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
          <span>Tiền mua cua{metrics.totalSeedKg > 0 && ` · ${metrics.totalSeedKg.toLocaleString('vi-VN')} kg`}</span>
          <strong>{metrics.seedAmount > 0 && !metrics.seedError ? formatVnd(metrics.seedAmount) : '—'}</strong>
        </div>
      </div>

      <div className="bf-pair bf-running">
        {(['feed', 'utilities'] as const).map((key) => {
          const name = key === 'feed' ? 'Thức ăn cả vụ' : 'Điện, nước RAS cả vụ'
          const inputId = `bf-${key}-amount`
          const amount = `${key}Amount` as const
          const basis = `${key}Basis` as const
          const check = metrics[key]
          const show = showMissing || touched[key]
          const error = show ? check.error : undefined
          const basisError = showMissing ? check.basisError : undefined
          return (
            <div key={key} className="bf-expense">
              {key === 'feed' ? (
                <div className={`op-field ${error ? 'is-error' : ''}`}>
                  <div className="bf-field-head">
                    <label className="op-label" htmlFor={inputId}>
                      {name}
                      <b className="op-danger" aria-hidden="true">*</b>
                    </label>
                    <InfoTip
                      label="Giải thích định mức thức ăn"
                      text="Tổng tiền thức ăn (cá tạp, ốc, thức ăn viên RAS...) dự kiến cho toàn bộ đàn cua trong cả số ngày nuôi. Hệ thống đối chiếu với định mức chuẩn (~5% khối lượng đàn/ngày × 35.000 đ/kg); nếu lệch nhiều bạn chỉ cần ghi ngắn lý do hoặc báo giá. Tối thiểu 1.000 đ."
                    />
                  </div>
                  <MoneyInput id={inputId} aria-label={name} placeholder="Nhập số tiền (tối thiểu 1.000)" value={value[amount]}
                    onChange={(v) => patch({ [amount]: v })} onBlur={() => setTouched({ ...touched, [key]: true })}
                    aria-invalid={!!error} aria-describedby={error ? key + '-error' : undefined} />
                  {error && <span id={key + '-error'} className="op-field__error">{error}</span>}
                </div>
              ) : (
                <Field htmlFor={inputId} label={name} required error={error} descriptionId={key + '-error'}>
                  <MoneyInput id={inputId} aria-label={name} placeholder="Nhập số tiền (tối thiểu 1.000)" value={value[amount]}
                    onChange={(v) => patch({ [amount]: v })} onBlur={() => setTouched({ ...touched, [key]: true })}
                    aria-invalid={!!error} aria-describedby={error ? key + '-error' : undefined} />
                </Field>
              )}
              {((show && check.note) || value[basis]) && (
                <Field label={key === 'feed' ? 'Lý do điều chỉnh tiền thức ăn' : 'Lý do điều chỉnh tiền điện, nước'}
                  required={!!check.note} descriptionId={basis + '-error'} error={basisError}>
                  {check.note && <span className="bf-warning">{check.note}</span>}
                  <TextArea value={value[basis]} rows={2} maxLength={300} placeholder="Ghi lý do hoặc báo giá"
                    aria-invalid={!!basisError} aria-describedby={basisError ? basis + '-error' : undefined}
                    onChange={(e) => patch({ [basis]: e.target.value })} />
                </Field>
              )}
            </div>
          )
        })}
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
              text="Đủ 100% vốn mục tiêu có thể bấm mở lô sớm. Tới hạn nếu đạt vốn tối thiểu (80%) hệ thống tự chạy lô; không đủ sẽ tự huỷ và hoàn 100% tiền."
            />
          </div>
          <DateInput
            id="bf-funding-deadline"
            aria-label="Hạn góp vốn"
            value={fundingDeadlineDate}
            min={minFundingDate}
            max={maxFundingDate}
            aria-invalid={!!fundingDeadlineError}
            aria-describedby={fundingDeadlineError ? 'bf-funding-deadline-error' : undefined}
            onChange={onFundingDeadlineChange}
          />
          {fundingDeadlineError && (
            <span id="bf-funding-deadline-error" className="op-field__error">
              {fundingDeadlineError}
            </span>
          )}
        </div>
      </div>
    </OpPanel>
  )
}
