/* Chi phí sản xuất Lô P RAS tinh gọn:
   1. Cua đầu vào: chọn 1 trong 4 khoảng cân (150–200g, 200–250g, 250–350g, 350–450g) + giá mua đ/kg.
   2. Thức ăn cả vụ: hệ thống tự tính theo định mức từ DB, có nút Sửa khi cần; lệch chuẩn bắt buộc nhập căn cứ.
   3. Điện, nước RAS: hệ thống tự tính theo định mức từ DB, có nút Sửa khi cần; lệch chuẩn bắt buộc nhập căn cứ. */
import { DecimalInput, Field, MoneyInput, OpBadge, OpPanel, TextArea, formatVnd, type Tone } from '../../shared/ui/console'
import {
  DEFAULT_COST_NORM_CONFIG,
  INPUT_WEIGHT_BRACKETS,
  type CostNormConfig,
} from './rasBatchModel'
import {
  MAX_SEED_PER_CRAB,
  MIN_COST_BASIS_LENGTH,
  MIN_SEED_PER_CRAB,
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type CostDraftEvaluation,
  type CostDraftLevel,
  type CostPlanMetrics,
  type RasCostPlanDraft,
} from './costPlanLogic'

export {
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type CostPlanMetrics,
  type RasCostPlanDraft,
}

const fmtNum = (n: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(n)

const LEVEL_META: Record<CostDraftLevel, { label: string; tone: Tone }> = {
  ok: { label: 'Hợp lệ', tone: 'ok' },
  warning: { label: 'Cần giải trình', tone: 'warn' },
  highRisk: { label: 'Rủi ro cao', tone: 'danger' },
  blocked: { label: 'Vượt trần cho phép', tone: 'danger' },
}

function CostAssessmentBanner({ evaluation }: { evaluation: CostDraftEvaluation }) {
  const meta = LEVEL_META[evaluation.level]
  const devText =
    evaluation.deviationPct !== null && evaluation.deviationPct !== 0
      ? ` (${evaluation.deviationPct > 0 ? '+' : ''}${fmtNum(evaluation.deviationPct)}%)`
      : ''
  return (
    <div className={`bf-norm-eval is-${evaluation.level}`}>
      <div className="bf-norm-eval__head">
        <OpBadge tone={meta.tone}>
          {meta.label}
          {devText}
        </OpBadge>
        <span className="bf-norm-eval__ref rd-muted">{evaluation.referenceLabel}</span>
      </div>
      <p className="bf-norm-eval__msg">{evaluation.message}</p>
    </div>
  )
}

function basisFieldError(evaluation: CostDraftEvaluation, basis: string, showMissing: boolean): string | undefined {
  if (!evaluation.requiresBasis) return undefined
  const len = basis.trim().length
  if (len === 0) return showMissing ? 'Khoản lệch định mức bắt buộc nhập căn cứ giải trình' : undefined
  if (len < MIN_COST_BASIS_LENGTH) return `Căn cứ giải trình tối thiểu ${MIN_COST_BASIS_LENGTH} ký tự`
  return undefined
}

export default function CostPlanEditor({
  plannedQuantity,
  holdingDays,
  value,
  onChange,
  metrics,
  norms = DEFAULT_COST_NORM_CONFIG,
  showMissing = false,
}: {
  plannedQuantity: number | null
  holdingDays: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
  norms?: CostNormConfig
  showMissing?: boolean
}) {
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })

  const seedPerCrabInvalid =
    value.seedPricePerKg !== null &&
    value.seedPricePerKg > 0 &&
    (metrics.perCrabSeed < MIN_SEED_PER_CRAB || metrics.perCrabSeed > MAX_SEED_PER_CRAB)

  const seedErrorMsg = (() => {
    if (showMissing && (!value.seedPricePerKg || value.seedPricePerKg <= 0)) return 'Nhập giá mua cua đầu vào'
    if (!seedPerCrabInvalid || !value.seedPricePerKg) return undefined
    const midpointG = metrics.seedMidpointG || 225
    if (metrics.perCrabSeed < MIN_SEED_PER_CRAB) {
      const minKg = Math.ceil((MIN_SEED_PER_CRAB * 1000) / midpointG)
      return `Giá ${fmtNum(value.seedPricePerKg)} đ/kg (≈ ${fmtNum(metrics.perCrabSeed)} đ/con) thấp hơn mức tối thiểu 10.000 đ/con — cần nhập từ ${fmtNum(minKg)} đ/kg trở lên`
    }
    const maxKg = Math.floor((MAX_SEED_PER_CRAB * 1000) / midpointG)
    return `Giá ${fmtNum(value.seedPricePerKg)} đ/kg (≈ ${fmtNum(metrics.perCrabSeed)} đ/con) vượt mức tối đa 1.000.000 đ/con — tối đa ${fmtNum(maxKg)} đ/kg`
  })()

  const hasPlanNumbers = Boolean(plannedQuantity && plannedQuantity > 0 && holdingDays && holdingDays > 0)

  const m1 = metrics.milestones.find((m) => m.kind === 'Receipt') ?? {
    kind: 'Receipt' as const,
    name: 'Đợt 1 · Nhận cua & đầu vụ',
    pct: 0,
    amount: 0,
  }
  const m2 = metrics.milestones.find((m) => m.kind === 'MidCycle') ?? {
    kind: 'MidCycle' as const,
    name: 'Đợt 2 · Giữa vụ',
    pct: 0,
    amount: 0,
  }

  return (
    <OpPanel title="Chi phí sản xuất">
      <div className="bf-cost-ledger">
        {/* Dòng 1: Cua đầu vào (chọn khoảng cân + nhập đ/kg) */}
        <div className="bf-ledger-row">
          <div className="bf-ledger-row__head">
            <b className="bf-ledger-row__title">Cua đầu vào</b>
            <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.seedAmount)}</span>
          </div>

          <div className="bf-chips" role="radiogroup" aria-label="Khoảng cỡ cua đầu vào">
            {INPUT_WEIGHT_BRACKETS.map((bracket) => {
              const isSelected = value.seedBracketId === bracket.id
              return (
                <button
                  key={bracket.id}
                  type="button"
                  role="radio"
                  aria-checked={isSelected}
                  className={`bf-chip${isSelected ? ' is-on' : ''}`}
                  onClick={() => patch({ seedBracketId: bracket.id })}
                >
                  {bracket.label}
                </button>
              )
            })}
          </div>

          <div className="bf-seed-price-row">
            <Field
              label="Giá mua cua đầu vào (đ/kg)"
              required
              error={seedErrorMsg}
            >
              <MoneyInput
                aria-label="Giá mua cua đầu vào"
                placeholder="320.000"
                value={value.seedPricePerKg}
                onChange={(v) => patch({ seedPricePerKg: v })}
              />
            </Field>

            {plannedQuantity && plannedQuantity > 0 && metrics.totalSeedKg > 0 && metrics.perCrabSeed > 0 ? (
              <div className="bf-seed-computed rd-num">
                <b>{fmtNum(metrics.totalSeedKg)} kg</b>
                {' · '}
                {formatVnd(metrics.perCrabSeed)}/con
              </div>
            ) : null}
          </div>
        </div>

        {/* Dòng 2: Thức ăn cả vụ (tự tính mặc định, bấm Sửa để chỉnh) */}
        <div className="bf-ledger-row">
          {!value.feedManual ? (
            <div className="bf-auto-cost-row">
              <div className="bf-auto-cost-row__main">
                <b className="bf-ledger-row__title">Thức ăn cả vụ</b>
                <span className="bf-auto-cost-row__meta rd-num">
                  {hasPlanNumbers && metrics.feedQuantityKg > 0
                    ? `Tự tính · ${fmtNum(metrics.feedQuantityKg)} kg × ${formatVnd(metrics.feedUnitPrice)}/kg`
                    : 'Tự tính'}
                </span>
              </div>
              <div className="bf-auto-cost-row__right">
                <button
                  type="button"
                  className="bf-inline-toggle"
                  onClick={() =>
                    patch({
                      feedManual: true,
                      feedQuantityKg: metrics.feedQuantityKg > 0 ? metrics.feedQuantityKg : null,
                      feedUnitPrice: metrics.feedUnitPrice > 0 ? metrics.feedUnitPrice : Math.round(norms.feedUnitPriceRefVnd),
                    })
                  }
                >
                  Sửa
                </button>
                <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.feedAmount)}</span>
              </div>
            </div>
          ) : (
            <>
              <div className="bf-ledger-row__head">
                <div className="bf-auto-cost-row__main">
                  <b className="bf-ledger-row__title">Thức ăn cả vụ</b>
                  <button
                    type="button"
                    className="bf-inline-toggle"
                    onClick={() =>
                      patch({ feedManual: false, feedQuantityKg: null, feedUnitPrice: null, feedBasis: '' })
                    }
                  >
                    Dùng tự tính
                  </button>
                </div>
                <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.feedAmount)}</span>
              </div>

              <div className="op-form__row">
                <Field
                  label="Số lượng thức ăn cả vụ"
                  required
                  error={
                    value.feedQuantityKg !== null &&
                    value.feedQuantityKg > 0 &&
                    Math.round(value.feedQuantityKg * 1000) / 1000 < 0.001
                      ? 'Số lượng thức ăn phải tối thiểu 0,001 kg'
                      : showMissing && (!value.feedQuantityKg || value.feedQuantityKg <= 0)
                        ? 'Nhập số lượng thức ăn cả vụ'
                        : undefined
                  }
                >
                  <DecimalInput
                    unit="kg"
                    aria-label="Số lượng thức ăn cả vụ"
                    value={value.feedQuantityKg}
                    onChange={(v) => patch({ feedQuantityKg: v })}
                    placeholder="25"
                  />
                </Field>

                <Field
                  label="Đơn giá thức ăn (đ/kg)"
                  required
                  error={
                    showMissing && (!value.feedUnitPrice || value.feedUnitPrice <= 0)
                      ? 'Nhập đơn giá thức ăn'
                      : undefined
                  }
                >
                  <MoneyInput
                    aria-label="Đơn giá thức ăn"
                    value={value.feedUnitPrice}
                    onChange={(v) => patch({ feedUnitPrice: v })}
                    placeholder={fmtNum(norms.feedUnitPriceRefVnd)}
                  />
                </Field>
              </div>

              {hasPlanNumbers && metrics.feedQuantityKg > 0 && metrics.feedUnitPrice > 0 && (
                <CostAssessmentBanner evaluation={metrics.feedAssessment} />
              )}

              {(metrics.feedAssessment.requiresBasis || value.feedBasis.trim().length > 0) && (
                <Field
                  label="Căn cứ giải trình thức ăn"
                  required={metrics.feedAssessment.requiresBasis}
                  hint={`Ghi rõ loại thức ăn, báo giá vựa hoặc lý do điều chỉnh (${value.feedBasis.trim().length}/300)`}
                  error={basisFieldError(metrics.feedAssessment, value.feedBasis, showMissing)}
                >
                  <TextArea
                    rows={2}
                    maxLength={300}
                    aria-label="Căn cứ giải trình thức ăn"
                    placeholder="Ví dụ: Mùa mưa cá tạp tăng giá, báo giá vựa Năm Căn 48.000 đ/kg ngày 14/12"
                    value={value.feedBasis}
                    onChange={(e) => patch({ feedBasis: e.target.value })}
                  />
                </Field>
              )}
            </>
          )}
        </div>

        {/* Dòng 3: Điện, nước RAS (tự tính mặc định từ DB, bấm Sửa để chỉnh) */}
        <div className="bf-ledger-row">
          {!value.utilitiesManual ? (
            <div className="bf-auto-cost-row">
              <div className="bf-auto-cost-row__main">
                <b className="bf-ledger-row__title">Điện, nước RAS</b>
                <span className="bf-auto-cost-row__meta rd-num">
                  {hasPlanNumbers
                    ? `Tự tính · ${fmtNum(norms.utilitiesRateDefaultVnd)} đ/hộp/ngày`
                    : 'Tự tính'}
                </span>
              </div>
              <div className="bf-auto-cost-row__right">
                <button
                  type="button"
                  className="bf-inline-toggle"
                  onClick={() =>
                    patch({
                      utilitiesManual: true,
                      utilitiesAmount: metrics.utilitiesAmount > 0 ? metrics.utilitiesAmount : null,
                    })
                  }
                >
                  Sửa
                </button>
                <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.utilitiesAmount)}</span>
              </div>
            </div>
          ) : (
            <>
              <div className="bf-ledger-row__head">
                <div className="bf-auto-cost-row__main">
                  <b className="bf-ledger-row__title">Điện, nước RAS</b>
                  <button
                    type="button"
                    className="bf-inline-toggle"
                    onClick={() => patch({ utilitiesManual: false, utilitiesAmount: null, utilitiesBasis: '' })}
                  >
                    Dùng tự tính
                  </button>
                </div>
                <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.utilitiesAmount)}</span>
              </div>

              <div className="op-form__row">
                <Field
                  label="Chi phí điện, nước cả vụ"
                  required
                  error={
                    showMissing && (!value.utilitiesAmount || value.utilitiesAmount <= 0)
                      ? 'Nhập chi phí điện, nước cả vụ'
                      : undefined
                  }
                >
                  <MoneyInput
                    min={1}
                    aria-label="Chi phí điện, nước cả vụ"
                    placeholder="1.000.000"
                    value={value.utilitiesAmount}
                    onChange={(v) => patch({ utilitiesAmount: v })}
                  />
                </Field>
              </div>

              {hasPlanNumbers && metrics.utilitiesAmount > 0 && (
                <CostAssessmentBanner evaluation={metrics.utilitiesAssessment} />
              )}

              {(metrics.utilitiesAssessment.requiresBasis || value.utilitiesBasis.trim().length > 0) && (
                <Field
                  label="Căn cứ giải trình điện, nước"
                  required={metrics.utilitiesAssessment.requiresBasis}
                  hint={`Theo BR-081, chỉ tính phần điện nước của số hộp thuộc Lô này — không phân bổ chi phí của hộp trống hoặc Lô khác (${value.utilitiesBasis.trim().length}/300)`}
                  error={basisFieldError(metrics.utilitiesAssessment, value.utilitiesBasis, showMissing)}
                >
                  <TextArea
                    rows={2}
                    maxLength={300}
                    aria-label="Căn cứ giải trình điện, nước"
                    placeholder="Ví dụ: Chạy 2 bơm 750W + máy lạnh làm mát mùa nắng theo hóa đơn EVN tháng 11"
                    value={value.utilitiesBasis}
                    onChange={(e) => patch({ utilitiesBasis: e.target.value })}
                  />
                </Field>
              )}
            </>
          )}
        </div>

        {/* Dải tổng kết dự toán & 2 đợt giải ngân */}
        <div className="bf-budget-result">
          <div className="bf-budget-result__kpis">
            <div>
              <span className="bf-budget-result__label">Chi phí chuẩn mỗi con</span>
              <b className="bf-budget-result__val rd-num">
                {metrics.costPerCrab > 0 ? formatVnd(metrics.costPerCrab) : '—'}
              </b>
            </div>
            <div>
              <span className="bf-budget-result__label">Tổng vốn gọi (100%)</span>
              <b className="bf-budget-result__val rd-num">
                {metrics.targetCapital > 0 ? formatVnd(metrics.targetCapital) : '—'}
              </b>
            </div>
          </div>

          <div className="bf-milestones-preview">
            <span className="bf-budget-result__label">Giải ngân 2 đợt</span>
            <div className="bf-milestones-bar" role="img" aria-label="Tỷ lệ 2 đợt giải ngân vốn lưu động">
              {metrics.milestones.map((m) => (
                <div
                  key={m.kind}
                  className={`bf-milestones-bar__seg is-${m.kind.toLowerCase()}`}
                  style={{ width: `${Math.max(0, m.pct)}%` }}
                  title={`${m.name}: ${m.pct}% (${formatVnd(m.amount)})`}
                />
              ))}
            </div>
            <div className="bf-milestones-stages">
              <div className="bf-milestones-stage">
                <div className="bf-milestones-stage__head">
                  <span className="bf-milestones-dot is-receipt" aria-hidden="true" />
                  <b>
                    {m1.name} ({m1.pct}% — <span className="rd-num">{formatVnd(m1.amount)}</span>)
                  </b>
                </div>
              </div>
              <div className="bf-milestones-stage">
                <div className="bf-milestones-stage__head">
                  <span className="bf-milestones-dot is-midcycle" aria-hidden="true" />
                  <b>
                    {m2.name} ({m2.pct}% — <span className="rd-num">{formatVnd(m2.amount)}</span>)
                  </b>
                </div>
              </div>
            </div>
          </div>
        </div>
      </div>
    </OpPanel>
  )
}
