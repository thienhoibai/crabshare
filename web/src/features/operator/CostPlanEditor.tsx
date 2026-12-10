/* Khối 2 Bước 1: Chi phí sản xuất trực tiếp của Lô P nuôi RAS (3 dòng sổ cái cố định — không lồng thẻ, không quỹ thả bù):
   1. Cua đầu vào (tính trực tiếp theo cỡ g/con × đ/kg, hiển thị tổng kg mua và đơn giá quy đổi mỗi con).
   2. Thức ăn cả vụ (kg × đ/kg, có gợi ý mồi tươi ~5% khối lượng thân/ngày).
   3. Chi phí vận hành RAS (điện, nước 24/7) với 3 mức định mức theo hộp/ngày.
   Kết quả: Chi phí chuẩn mỗi con, Tổng vốn gọi (100%) và thanh 2 đợt giải ngân vốn lưu động công bằng. */
import type { BatchResponse, CostItemRequest, CostPlanRequest } from '../../shared/api/api.gen'
import { DecimalInput, Field, MoneyInput, NumberInput, OpPanel, formatVnd } from '../../shared/ui/console'
import {
  computeDefaultMilestones,
  crabArchetypeMeta,
  type RasCostItem,
  type RasMilestonePreview,
} from './rasBatchModel'

export interface RasCostPlanDraft {
  seedAvgWeightG: number | null
  seedPricePerKg: number | null
  feedQuantityKg: number | null
  feedUnitPrice: number | null
  utilitiesAmount: number | null
  utilitiesRatePerBoxDay: number | null
}

export interface CostPlanMetrics {
  totalSeedKg: number
  perCrabSeed: number
  seedAmount: number
  feedAmount: number
  utilitiesAmount: number
  batchTotal: number
  costPerCrab: number
  targetCapital: number
  milestones: RasMilestonePreview[]
  missing: string[]
  errors: string[]
}

const MIN_SEED_WEIGHT_G = 80
const MAX_SEED_WEIGHT_G = 1200
const MIN_SEED_PER_CRAB = 10_000
const MAX_SEED_PER_CRAB = 1_000_000

const SEED_WEIGHT_CHIPS_DEFAULT = [
  { weightG: 200, label: '~200g (5 con/kg)' },
  { weightG: 250, label: '~250g (4 con/kg)' },
  { weightG: 330, label: '~330g (3 con/kg)' },
] as const

const SEED_WEIGHT_CHIPS_YOUNG_FEMALE = [
  { weightG: 160, label: '~160g (6 con/kg)' },
  { weightG: 200, label: '~200g (5 con/kg)' },
  { weightG: 250, label: '~250g (4 con/kg)' },
] as const

const UTILITIES_RATE_CHIPS = [500, 1_000, 1_500] as const

const round3 = (n: number) => Math.round(n * 1000) / 1000
const fmtNum = (n: number) => new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 3 }).format(n)

export function initialCostPlanDraft(
  batch: BatchResponse | null,
  crabType = 'FatteningMudCrab',
): RasCostPlanDraft {
  const effectiveCrabType = batch?.crabType ?? crabType
  const defaultWeightG = crabArchetypeMeta(effectiveCrabType).defaultInputWeightG
  const saved = batch?.costPlan?.items ?? []

  if (saved.length === 0) {
    return {
      seedAvgWeightG: defaultWeightG,
      seedPricePerKg: null,
      feedQuantityKg: null,
      feedUnitPrice: null,
      utilitiesAmount: null,
      utilitiesRatePerBoxDay: null,
    }
  }

  const planned = batch?.plannedQuantity ?? 0
  const seed = saved.find((i) => i.category === 'Seed')
  let seedAvgWeightG: number | null = defaultWeightG
  let seedPricePerKg: number | null = null

  if (seed) {
    const unit = seed.unit.trim().toLowerCase()
    const parsedBasisWeight = seed.basis ? /(\d+)\s*g\/con/i.exec(seed.basis) : null
    if (unit === 'kg') {
      seedAvgWeightG = parsedBasisWeight
        ? Number(parsedBasisWeight[1])
        : planned > 0 && seed.quantity > 0
          ? Math.round((seed.quantity * 1000) / planned)
          : defaultWeightG
      seedPricePerKg = seed.unitPrice > 0 ? Math.round(seed.unitPrice) : null
    } else {
      // Tương thích ngược với bản nháp cũ lưu theo đơn vị 'con': dùng mốc ước số chẵn của 1000g (200g hoặc 250g) để bảo toàn tuyệt đối thành tiền đồng.
      const exactDivisorWeight = parsedBasisWeight
        ? Number(parsedBasisWeight[1])
        : effectiveCrabType === 'YoungFemaleCrab'
          ? 200
          : 250
      seedAvgWeightG = exactDivisorWeight
      seedPricePerKg =
        seed.unitPrice > 0 && exactDivisorWeight > 0
          ? Math.round((seed.unitPrice * 1000) / exactDivisorWeight)
          : null
    }
  }

  const feed = saved.find((i) => i.category === 'Feed')
  const utilItems = saved.filter((i) => i.category === 'Utilities')
  const legacyOpsItems =
    utilItems.length > 0
      ? utilItems
      : saved.filter((i) => i.category === 'Labour' || i.category === 'Other')
  const utilitiesSum = legacyOpsItems.reduce((sum, i) => sum + Math.round(i.quantity * i.unitPrice), 0)

  return {
    seedAvgWeightG,
    seedPricePerKg,
    feedQuantityKg: feed?.quantity ?? null,
    feedUnitPrice: feed?.unitPrice ?? null,
    utilitiesAmount: utilitiesSum > 0 ? utilitiesSum : null,
    utilitiesRatePerBoxDay: null,
  }
}

export function computeCostPlanMetrics(draft: RasCostPlanDraft, plannedQuantity: number | null): CostPlanMetrics {
  const qty = plannedQuantity && plannedQuantity > 0 ? plannedQuantity : 0
  const weightG = draft.seedAvgWeightG && draft.seedAvgWeightG > 0 ? Math.round(draft.seedAvgWeightG) : 0
  const seedPricePerKg = draft.seedPricePerKg && draft.seedPricePerKg > 0 ? Math.round(draft.seedPricePerKg) : 0

  const totalSeedKg = qty > 0 && weightG > 0 ? round3((qty * weightG) / 1000) : 0
  const seedAmount = totalSeedKg > 0 && seedPricePerKg > 0 ? Math.round(totalSeedKg * seedPricePerKg) : 0
  const perCrabSeed =
    qty > 0 && seedAmount > 0
      ? Math.floor(seedAmount / qty)
      : weightG > 0 && seedPricePerKg > 0
        ? Math.round((weightG * seedPricePerKg) / 1000)
        : 0

  const feedQty = draft.feedQuantityKg && draft.feedQuantityKg > 0 ? round3(draft.feedQuantityKg) : 0
  const feedPrice = draft.feedUnitPrice && draft.feedUnitPrice > 0 ? Math.round(draft.feedUnitPrice) : 0
  const feedAmount = feedQty > 0 && feedPrice > 0 ? Math.round(feedQty * feedPrice) : 0

  const utilitiesAmount = draft.utilitiesAmount && draft.utilitiesAmount > 0 ? Math.round(draft.utilitiesAmount) : 0

  const batchTotal = seedAmount + feedAmount + utilitiesAmount
  const costPerCrab = qty > 0 && batchTotal > 0 ? Math.ceil(batchTotal / qty) : 0
  const targetCapital = costPerCrab * qty

  const rasItems: RasCostItem[] = []
  if (seedAmount > 0) rasItems.push({ category: 'Seed', amount: seedAmount })
  if (feedAmount > 0) rasItems.push({ category: 'Feed', amount: feedAmount })
  if (utilitiesAmount > 0) rasItems.push({ category: 'Utilities', amount: utilitiesAmount })

  const milestones = computeDefaultMilestones(rasItems, batchTotal)

  const missing: string[] = []
  const errors: string[] = []

  if (!draft.seedAvgWeightG || draft.seedAvgWeightG <= 0) {
    missing.push('Cỡ cua đầu vào bình quân')
  } else if (draft.seedAvgWeightG < MIN_SEED_WEIGHT_G || draft.seedAvgWeightG > MAX_SEED_WEIGHT_G) {
    errors.push('Cỡ cua đầu vào bình quân phải từ 80 đến 1.200 g/con')
  }

  if (!draft.seedPricePerKg || draft.seedPricePerKg <= 0) {
    missing.push('Giá mua cua đầu vào')
  } else if (
    draft.seedAvgWeightG &&
    draft.seedAvgWeightG >= MIN_SEED_WEIGHT_G &&
    draft.seedAvgWeightG <= MAX_SEED_WEIGHT_G &&
    (perCrabSeed < MIN_SEED_PER_CRAB || perCrabSeed > MAX_SEED_PER_CRAB)
  ) {
    errors.push('Chi phí cua đầu vào quy đổi mỗi con phải từ 10.000 đến 1.000.000 đ/con')
  }

  if (!draft.feedQuantityKg || draft.feedQuantityKg <= 0) {
    missing.push('Số lượng thức ăn cả vụ')
  }
  if (!draft.feedUnitPrice || draft.feedUnitPrice <= 0) {
    missing.push('Đơn giá thức ăn')
  }
  if (!draft.utilitiesAmount || draft.utilitiesAmount <= 0) {
    missing.push('Chi phí điện, nước cả vụ')
  }

  return {
    totalSeedKg,
    perCrabSeed,
    seedAmount,
    feedAmount,
    utilitiesAmount,
    batchTotal,
    costPerCrab,
    targetCapital,
    milestones,
    missing,
    errors,
  }
}

export function costPlanDraftToRequest(
  draft: RasCostPlanDraft,
  plannedQuantity: number,
  holdingDays?: number | null,
): CostPlanRequest {
  const avgWeightG = Math.round(draft.seedAvgWeightG ?? 250)
  const totalSeedKg = round3((plannedQuantity * avgWeightG) / 1000)
  const seedPricePerKg = Math.round(draft.seedPricePerKg ?? 0)
  const utilitiesAmount = Math.round(draft.utilitiesAmount ?? 0)

  const items: CostItemRequest[] = [
    {
      category: 'Seed',
      description: 'Cua đầu vào',
      quantity: totalSeedKg,
      unit: 'kg',
      unitPrice: seedPricePerKg,
      basis: `Khoảng ${avgWeightG} g/con × ${plannedQuantity} con`,
      costBearer: 'Batch',
    },
    {
      category: 'Feed',
      description: 'Thức ăn cả vụ',
      quantity: round3(draft.feedQuantityKg ?? 0),
      unit: 'kg',
      unitPrice: Math.round(draft.feedUnitPrice ?? 0),
      basis: null,
      costBearer: 'Batch',
    },
    {
      category: 'Utilities',
      description: 'Chi phí vận hành RAS (điện, nước)',
      quantity: 1,
      unit: 'vụ',
      unitPrice: utilitiesAmount,
      basis:
        draft.utilitiesRatePerBoxDay && holdingDays && holdingDays > 0
          ? `Định mức ${formatVnd(draft.utilitiesRatePerBoxDay)}/hộp/ngày × ${plannedQuantity} hộp × ${holdingDays} ngày`
          : `Vận hành tuần hoàn điện, nước RAS cho ${plannedQuantity} hộp`,
      costBearer: 'Batch',
    },
  ]

  return { items, milestones: null }
}

export default function CostPlanEditor({
  crabType,
  plannedQuantity,
  holdingDays,
  value,
  onChange,
  onSeedWeightTouched,
  metrics,
  showMissing = false,
}: {
  crabType: string
  plannedQuantity: number | null
  holdingDays: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  onSeedWeightTouched?: () => void
  metrics: CostPlanMetrics
  showMissing?: boolean
}) {
  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })

  const weightChips =
    crabType === 'YoungFemaleCrab' ? SEED_WEIGHT_CHIPS_YOUNG_FEMALE : SEED_WEIGHT_CHIPS_DEFAULT

  const suggestedFeedKg =
    plannedQuantity && plannedQuantity > 0 && holdingDays && holdingDays > 0
      ? Math.max(1, Math.round((plannedQuantity * (value.seedAvgWeightG || 250) * 0.05 * holdingDays) / 1000))
      : null

  const seedWeightInvalid =
    value.seedAvgWeightG !== null &&
    (value.seedAvgWeightG < MIN_SEED_WEIGHT_G || value.seedAvgWeightG > MAX_SEED_WEIGHT_G)

  const seedPerCrabInvalid =
    !seedWeightInvalid &&
    value.seedAvgWeightG !== null &&
    value.seedPricePerKg !== null &&
    value.seedPricePerKg > 0 &&
    (metrics.perCrabSeed < MIN_SEED_PER_CRAB || metrics.perCrabSeed > MAX_SEED_PER_CRAB)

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
    <OpPanel
      title="Chi phí sản xuất trực tiếp"
      subtitle="Ba khoản chi trực tiếp cố định của vụ nuôi RAS; tiền vốn được giải ngân đủ 100% trong quá trình nuôi qua 2 đợt có kiểm định."
    >
      <div className="bf-cost-ledger">
        {/* Dòng 1: Cua đầu vào (theo kg) */}
        <div className="bf-ledger-row">
          <div className="bf-ledger-row__head">
            <div>
              <b className="bf-ledger-row__title">Cua đầu vào</b>
              <p className="bf-ledger-row__sub">
                Tính theo cỡ cân bình quân lúc bắt vào trại và giá mua mỗi kg tại vựa.
              </p>
            </div>
            <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.seedAmount)}</span>
          </div>

          <div className="bf-chips" role="group" aria-label="Chọn nhanh cỡ cua đầu vào">
            {weightChips.map((chip) => {
              const isSelected = value.seedAvgWeightG === chip.weightG
              return (
                <button
                  key={chip.weightG}
                  type="button"
                  className={`bf-chip${isSelected ? ' is-on' : ''}`}
                  aria-pressed={isSelected}
                  onClick={() => {
                    onSeedWeightTouched?.()
                    patch({ seedAvgWeightG: chip.weightG })
                  }}
                >
                  {chip.label}
                </button>
              )
            })}
          </div>

          <div className="op-form__row">
            <Field
              label="Cỡ cua đầu vào bình quân"
              required
              hint={!seedWeightInvalid ? 'Từ 80 đến 1.200 g/con' : undefined}
              error={
                seedWeightInvalid
                  ? 'Cỡ cua đầu vào bình quân phải từ 80 đến 1.200 g/con'
                  : showMissing && (!value.seedAvgWeightG || value.seedAvgWeightG <= 0)
                    ? 'Nhập cỡ cua đầu vào bình quân'
                    : undefined
              }
            >
              <NumberInput
                min={1}
                max={1200}
                unit="g/con"
                aria-label="Cỡ cua đầu vào bình quân"
                placeholder="250"
                value={value.seedAvgWeightG}
                onChange={(v) => {
                  onSeedWeightTouched?.()
                  patch({ seedAvgWeightG: v })
                }}
              />
            </Field>

            <Field
              label="Giá mua cua đầu vào (đ/kg)"
              required
              hint={!seedPerCrabInvalid ? 'Đơn giá mua tại vựa theo kg' : undefined}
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
                placeholder="ví dụ 320.000"
                value={value.seedPricePerKg}
                onChange={(v) => patch({ seedPricePerKg: v })}
              />
            </Field>
          </div>

          <p className="bf-derived-note rd-num">
            {plannedQuantity && plannedQuantity > 0 && metrics.totalSeedKg > 0 ? (
              <>
                Tổng lượng mua: <b>{fmtNum(metrics.totalSeedKg)} kg</b> ({fmtNum(plannedQuantity)} con)
                {metrics.perCrabSeed > 0 && (
                  <>
                    {' · '}~<b>{formatVnd(metrics.perCrabSeed)}/con</b>
                  </>
                )}
              </>
            ) : (
              <span className="rd-muted">
                Nhập số con đưa vào nuôi ở trên để tự tính tổng số kg cua cần bắt.
              </span>
            )}
          </p>
        </div>

        {/* Dòng 2: Thức ăn cả vụ */}
        <div className="bf-ledger-row">
          <div className="bf-ledger-row__head">
            <div>
              <b className="bf-ledger-row__title">Thức ăn cả vụ</b>
              <p className="bf-ledger-row__sub">
                Cá tạp, nghêu sò hoặc thức ăn mồi tươi ước tính cho trọn chu kỳ nuôi.
              </p>
            </div>
            <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.feedAmount)}</span>
          </div>

          {suggestedFeedKg !== null && (
            <div className="bf-chips-row">
              <button
                type="button"
                className={`bf-chip${value.feedQuantityKg === suggestedFeedKg ? ' is-on' : ''}`}
                aria-pressed={value.feedQuantityKg === suggestedFeedKg}
                onClick={() => patch({ feedQuantityKg: suggestedFeedKg })}
              >
                Gợi ý mồi tươi ~{fmtNum(suggestedFeedKg)} kg
              </button>
              <span className="bf-chip-caption rd-muted">
                (~5% khối lượng thân/ngày × {holdingDays} ngày)
              </span>
            </div>
          )}

          <div className="op-form__row">
            <Field
              label="Số lượng thức ăn cả vụ"
              required
              error={
                showMissing && (!value.feedQuantityKg || value.feedQuantityKg <= 0)
                  ? 'Nhập số lượng thức ăn cả vụ'
                  : undefined
              }
            >
              <DecimalInput
                unit="kg"
                aria-label="Số lượng thức ăn cả vụ"
                value={value.feedQuantityKg}
                onChange={(v) => patch({ feedQuantityKg: v !== null && v > 0 ? v : null })}
                placeholder={suggestedFeedKg ? String(suggestedFeedKg) : 'ví dụ 25'}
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
                placeholder="ví dụ 35.000"
              />
            </Field>
          </div>
        </div>

        {/* Dòng 3: Chi phí vận hành RAS (điện, nước 24/7) */}
        <div className="bf-ledger-row">
          <div className="bf-ledger-row__head">
            <div>
              <b className="bf-ledger-row__title">Chi phí vận hành RAS (điện, nước 24/7)</b>
              <p className="bf-ledger-row__sub">
                Điện chạy bơm tuần hoàn, lọc sinh học, sục khí và cấp bù nước mặn suốt vụ.
              </p>
            </div>
            <span className="bf-ledger-row__total rd-num">{formatVnd(metrics.utilitiesAmount)}</span>
          </div>

          <div className="bf-chips-row">
            <div className="bf-chips" role="group" aria-label="Chọn định mức điện, nước mỗi hộp mỗi ngày">
              {UTILITIES_RATE_CHIPS.map((rate) => {
                const computed =
                  plannedQuantity && plannedQuantity > 0 && holdingDays && holdingDays > 0
                    ? plannedQuantity * holdingDays * rate
                    : null
                const isSelected =
                  value.utilitiesRatePerBoxDay === rate ||
                  (computed !== null && value.utilitiesAmount === computed)
                return (
                  <button
                    key={rate}
                    type="button"
                    className={`bf-chip${isSelected ? ' is-on' : ''}`}
                    aria-pressed={isSelected}
                    disabled={computed === null}
                    onClick={() => {
                      if (computed !== null) {
                        patch({ utilitiesRatePerBoxDay: rate, utilitiesAmount: computed })
                      }
                    }}
                  >
                    {fmtNum(rate)} đ/hộp/ngày
                  </button>
                )
              })}
            </div>
          </div>

          <div className="op-form__row">
            <Field
              label="Chi phí điện, nước cả vụ"
              required
              hint={
                plannedQuantity && holdingDays
                  ? `Cho ${fmtNum(plannedQuantity)} hộp × ${holdingDays} ngày vận hành liên tục`
                  : 'Nhập số con và số ngày nuôi ở trên để bật gợi ý nhanh theo hộp/ngày'
              }
              error={
                showMissing && (!value.utilitiesAmount || value.utilitiesAmount <= 0)
                  ? 'Nhập chi phí điện, nước cả vụ'
                  : undefined
              }
            >
              <MoneyInput
                min={1}
                aria-label="Chi phí điện, nước cả vụ"
                placeholder="ví dụ 1.000.000"
                value={value.utilitiesAmount}
                onChange={(v) => patch({ utilitiesAmount: v, utilitiesRatePerBoxDay: null })}
              />
            </Field>
          </div>
        </div>

        {/* Dải kết quả dự toán & 2 đợt giải ngân công bằng */}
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
            <span className="bf-budget-result__label">Lịch giải ngân vốn lưu động 2 đợt (100% trong vụ nuôi)</span>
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
                <small>
                  100% tiền cua đầu vào + 50% thức ăn, điện nước (khi QC kiểm nhận thả hộp)
                </small>
              </div>
              <div className="bf-milestones-stage">
                <div className="bf-milestones-stage__head">
                  <span className="bf-milestones-dot is-midcycle" aria-hidden="true" />
                  <b>
                    {m2.name} ({m2.pct}% — <span className="rd-num">{formatVnd(m2.amount)}</span>)
                  </b>
                </div>
                <small>
                  50% thức ăn, điện nước còn lại (sau nhật ký + QC thăm trại)
                </small>
              </div>
            </div>
          </div>
        </div>
      </div>
    </OpPanel>
  )
}
