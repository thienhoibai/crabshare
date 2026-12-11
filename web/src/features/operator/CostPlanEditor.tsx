/* Chi phí sản xuất Lô P RAS tinh gọn:
   1. Cua đầu vào: chọn 1 trong 4 khoảng cân (150–200g, 200–250g, 250–350g, 350–450g) + giá mua đ/kg.
   2. Thức ăn cả vụ: hệ thống tự tính (5% khối lượng/ngày × 35.000 đ/kg), có nút Sửa khi cần.
   3. Điện, nước RAS: hệ thống tự tính (1.000 đ/hộp/ngày), có nút Sửa khi cần.
   Không có dòng giải thích tĩnh dưới ô nhập. */
import { DecimalInput, Field, MoneyInput, OpPanel, formatVnd } from '../../shared/ui/console'
import {
  DEFAULT_FEED_UNIT_PRICE_VND,
  DEFAULT_UTILITIES_RATE_PER_BOX_DAY,
  INPUT_WEIGHT_BRACKETS,
} from './rasBatchModel'
import {
  MAX_SEED_PER_CRAB,
  MIN_SEED_PER_CRAB,
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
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

export default function CostPlanEditor({
  plannedQuantity,
  holdingDays,
  value,
  onChange,
  metrics,
  showMissing = false,
}: {
  plannedQuantity: number | null
  holdingDays: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
  showMissing?: boolean
}) {
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })

  const seedPerCrabInvalid =
    value.seedPricePerKg !== null &&
    value.seedPricePerKg > 0 &&
    (metrics.perCrabSeed < MIN_SEED_PER_CRAB || metrics.perCrabSeed > MAX_SEED_PER_CRAB)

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
              error={
                seedPerCrabInvalid
                  ? 'Chi phí cua đầu vào quy đổi mỗi con phải từ 10.000 đến 1.000.000 đ/con'
                  : showMissing && (!value.seedPricePerKg || value.seedPricePerKg <= 0)
                    ? 'Nhập giá mua cua đầu vào'
                    : undefined
              }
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
                      feedUnitPrice: metrics.feedUnitPrice > 0 ? metrics.feedUnitPrice : DEFAULT_FEED_UNIT_PRICE_VND,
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
                      patch({ feedManual: false, feedQuantityKg: null, feedUnitPrice: null })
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
                    placeholder="35.000"
                  />
                </Field>
              </div>
            </>
          )}
        </div>

        {/* Dòng 3: Điện, nước RAS (tự tính mặc định 1.000 đ/hộp/ngày, bấm Sửa để chỉnh) */}
        <div className="bf-ledger-row">
          {!value.utilitiesManual ? (
            <div className="bf-auto-cost-row">
              <div className="bf-auto-cost-row__main">
                <b className="bf-ledger-row__title">Điện, nước RAS</b>
                <span className="bf-auto-cost-row__meta rd-num">
                  {hasPlanNumbers
                    ? `Tự tính · ${fmtNum(DEFAULT_UTILITIES_RATE_PER_BOX_DAY)} đ/hộp/ngày`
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
                    onClick={() => patch({ utilitiesManual: false, utilitiesAmount: null })}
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
