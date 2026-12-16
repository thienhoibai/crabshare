import { useState } from 'react'
import { Field, MoneyInput, NumberInput, OpPanel, TextArea, formatVnd } from '../../shared/ui/console'
import { MODE_P_MIN_VIABLE_RATIO_PCT, inputWeightBracketsForCrabType } from './rasBatchModel'
import type { CostPlanMetrics, RasCostPlanDraft } from './costPlanLogic'

export default function CostPlanEditor({ crabType, plannedQuantity, value, onChange, metrics, showMissing }: {
  crabType: string
  plannedQuantity: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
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
          const amount = `${key}Amount` as const
          const basis = `${key}Basis` as const
          const check = metrics[key]
          const show = showMissing || touched[key]
          const error = show ? check.error : undefined
          const basisError = showMissing ? check.basisError : undefined
          return (
            <div key={key} className="bf-expense">
              <Field label={name} required error={error} descriptionId={key + '-error'}>
                <MoneyInput aria-label={name} placeholder="Nhập số tiền (tối thiểu 1.000)" value={value[amount]}
                  onChange={(v) => patch({ [amount]: v })} onBlur={() => setTouched({ ...touched, [key]: true })}
                  aria-invalid={!!error} aria-describedby={error ? key + '-error' : undefined} />
              </Field>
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
          <span>Vốn tối thiểu mở lô ({MODE_P_MIN_VIABLE_RATIO_PCT}%)</span>
          <strong>{metrics.minViableCapital > 0 ? formatVnd(metrics.minViableCapital) : '—'}</strong>
          <small>
            {metrics.minViableCapital > 0
              ? `Từ ${metrics.minViableCrabs.toLocaleString('vi-VN')} con · đạt mức này lô mới mở`
              : 'Tự tính khi nhập đủ số cua và chi phí'}
          </small>
        </div>
        <div className="bf-capital-card is-max">
          <span>Vốn tối đa / mục tiêu (100%)</span>
          <strong>{metrics.targetCapital > 0 ? formatVnd(metrics.targetCapital) : '—'}</strong>
          <small>
            {metrics.targetCapital > 0 && plannedQuantity
              ? `${plannedQuantity.toLocaleString('vi-VN')} con · ${formatVnd(metrics.costPerCrab)}/con`
              : 'Tự tính từ tổng chi phí cả vụ'}
          </small>
        </div>
      </div>
    </OpPanel>
  )
}
