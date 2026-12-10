/* Khối 2 Bước 1 (Mắt xích 5a → 5c): Dự toán Chi phí trực tiếp của Lô P nuôi RAS.
   - 5a: Cua giống đầu vào (SL khoá = Số hộp đưa vào nuôi; đơn giá 10.000–1.000.000 đ/con; có công cụ nhẩm từ đ/kg × g/con).
   - 5b: Thức ăn & chế phẩm sinh học cả vụ (kg × đ/kg, có gợi ý định mức theo Số hộp × Số ngày nuôi).
   - 5c: Quỹ dự phòng hao hụt thả bù theo % đàn (chip 5% · 10% · 15% · 20%, mặc định 10%, tự động co giãn theo 5a).
   - Khoản chi trực tiếp khác: giữ nguyên category gốc (Utilities/Labour) khi sửa Lô NeedsRevision nhưng ẩn dropdown Nhóm & Bên chịu. */
import { useState } from 'react'
import { Plus, Trash2 } from '../../shared/ui/icons'
import type { BatchResponse, CostItemRequest, CostPlanRequest } from '../../shared/api/api.gen'
import { DecimalInput, Field, Input, MoneyInput, NumberInput, OpBtn, OpNote, OpPanel, formatVnd } from '../../shared/ui/console'
import {
  computeDefaultMilestones,
  computeReserveFromPct,
  type RasCostItem,
  type RasMilestonePreview,
} from './rasBatchModel'

export interface ExtraCostItemDraft {
  id: number
  category: string
  description: string
  amount: number | null
  basis: string
}

export interface RasCostPlanDraft {
  seedUnitPrice: number | null
  feedQuantityKg: number | null
  feedUnitPrice: number | null
  reservePct: number | null
  extras: ExtraCostItemDraft[]
}

export interface CostPlanMetrics {
  seedAmount: number
  feedAmount: number
  reserveCrabs: number
  reserveAmount: number
  extrasTotal: number
  directNonReserveTotal: number
  batchTotal: number
  costPerCrab: number
  targetCapital: number
  milestones: RasMilestonePreview[]
  hasMidCycleCost: boolean
  missing: string[]
  errors: string[]
}

const RESERVE_CHIPS = [5, 10, 15, 20]
const MIN_SEED_PRICE = 10_000
const MAX_SEED_PRICE = 1_000_000

let nextExtraId = 1

export function initialCostPlanDraft(batch: BatchResponse | null): RasCostPlanDraft {
  const saved = batch?.costPlan?.items ?? []
  if (saved.length === 0) {
    return {
      seedUnitPrice: null,
      feedQuantityKg: null,
      feedUnitPrice: null,
      reservePct: 10,
      extras: [],
    }
  }

  const seed = saved.find((i) => i.category === 'Seed')
  const feed = saved.find((i) => i.category === 'Feed')
  const reserveItems = saved.filter((i) => i.category === 'MortalityReserve')
  const reserveTotal = reserveItems.reduce((sum, i) => sum + Math.round(i.quantity * i.unitPrice), 0)
  const planned = batch?.plannedQuantity ?? 0
  const seedTotal = planned > 0 && seed?.unitPrice ? planned * seed.unitPrice : 0
  const derivedReservePct =
    seedTotal > 0 && reserveTotal > 0
      ? Math.max(5, Math.min(30, Math.round((reserveTotal / seedTotal) * 100)))
      : 10

  const extras: ExtraCostItemDraft[] = saved
    .filter((i) => i !== seed && i !== feed && i.category !== 'MortalityReserve')
    .map((i) => ({
      id: nextExtraId++,
      category: i.category,
      description: i.description,
      amount: Math.round(i.quantity * i.unitPrice) || null,
      basis: i.basis ?? '',
    }))

  return {
    seedUnitPrice: seed?.unitPrice ?? null,
    feedQuantityKg: feed?.quantity ?? null,
    feedUnitPrice: feed?.unitPrice ?? null,
    reservePct: derivedReservePct,
    extras,
  }
}

export function computeCostPlanMetrics(draft: RasCostPlanDraft, plannedQuantity: number | null): CostPlanMetrics {
  const qty = plannedQuantity && plannedQuantity > 0 ? plannedQuantity : 0
  const seedPrice = draft.seedUnitPrice && draft.seedUnitPrice > 0 ? Math.round(draft.seedUnitPrice) : 0
  const seedAmount = qty > 0 && seedPrice > 0 ? Math.round(qty * seedPrice) : 0

  const feedQty = draft.feedQuantityKg && draft.feedQuantityKg > 0 ? draft.feedQuantityKg : 0
  const feedPrice = draft.feedUnitPrice && draft.feedUnitPrice > 0 ? Math.round(draft.feedUnitPrice) : 0
  const feedAmount = feedQty > 0 && feedPrice > 0 ? Math.round(feedQty * feedPrice) : 0

  const reservePct = draft.reservePct ?? 0
  const { reserveCrabs, reserveAmount } = computeReserveFromPct(qty, seedPrice, reservePct)

  const extrasTotal = draft.extras.reduce((sum, x) => sum + (x.amount && x.amount > 0 ? Math.round(x.amount) : 0), 0)
  const directNonReserveTotal = seedAmount + feedAmount + extrasTotal
  const batchTotal = directNonReserveTotal + reserveAmount

  const costPerCrab = qty > 0 && batchTotal > 0 ? Math.ceil(batchTotal / qty) : 0
  const targetCapital = costPerCrab * qty

  const rasItems: RasCostItem[] = []
  if (seedAmount > 0) rasItems.push({ category: 'Seed', amount: seedAmount })
  if (feedAmount > 0) rasItems.push({ category: 'Feed', amount: feedAmount })
  for (const extra of draft.extras) {
    if (extra.amount && extra.amount > 0) {
      rasItems.push({ category: extra.category, amount: Math.round(extra.amount) })
    }
  }
  if (reserveAmount > 0) rasItems.push({ category: 'MortalityReserve', amount: reserveAmount })

  const milestones = computeDefaultMilestones(rasItems, batchTotal)
  const hasMidCycleExtra = draft.extras.some(
    (x) => (x.category === 'Utilities' || x.category === 'Labour') && x.amount !== null && x.amount > 0,
  )
  const hasMidCycleCost = feedAmount > 0 || hasMidCycleExtra

  const missing: string[] = []
  const errors: string[] = []

  if (!draft.seedUnitPrice) {
    missing.push('Đơn giá cua giống')
  } else if (draft.seedUnitPrice < MIN_SEED_PRICE || draft.seedUnitPrice > MAX_SEED_PRICE) {
    errors.push('Đơn giá cua giống phải từ 10.000 đến 1.000.000 đ/con')
  }

  const feedPartial = (draft.feedQuantityKg !== null && draft.feedQuantityKg > 0) !== (draft.feedUnitPrice !== null && draft.feedUnitPrice > 0)
  if (feedPartial) {
    missing.push('Đủ số lượng và đơn giá thức ăn')
  } else if (!hasMidCycleCost) {
    missing.push('Chi phí thức ăn cả vụ')
  }

  if (draft.reservePct === null) {
    missing.push('Tỷ lệ dự phòng hao hụt')
  } else if (draft.reservePct < 5 || draft.reservePct > 30) {
    errors.push('Tỷ lệ dự phòng hao hụt phải từ 5% đến 30% đàn')
  } else if (directNonReserveTotal > 0 && reserveAmount > Math.round(directNonReserveTotal * 0.5)) {
    errors.push('Quỹ dự phòng không được vượt quá 50% tổng chi phí trực tiếp')
  }

  if (draft.extras.some((x) => !x.description.trim() || !x.amount || x.amount <= 0)) {
    missing.push('Mô tả và số tiền khoản chi khác')
  }

  return {
    seedAmount,
    feedAmount,
    reserveCrabs,
    reserveAmount,
    extrasTotal,
    directNonReserveTotal,
    batchTotal,
    costPerCrab,
    targetCapital,
    milestones,
    hasMidCycleCost,
    missing,
    errors,
  }
}

export function costPlanDraftToRequest(draft: RasCostPlanDraft, plannedQuantity: number): CostPlanRequest {
  const seedPrice = Math.round(draft.seedUnitPrice ?? 0)
  const { reserveCrabs, reserveAmount } = computeReserveFromPct(plannedQuantity, seedPrice, draft.reservePct ?? 10)
  const items: CostItemRequest[] = [
    {
      category: 'Seed',
      description: 'Cua giống đầu vào',
      quantity: plannedQuantity,
      unit: 'con',
      unitPrice: seedPrice,
      basis: `Đơn giá ${formatVnd(seedPrice)}/con × ${plannedQuantity} hộp RAS`,
      costBearer: 'Batch',
    },
  ]

  if (draft.feedQuantityKg && draft.feedQuantityKg > 0 && draft.feedUnitPrice && draft.feedUnitPrice > 0) {
    items.push({
      category: 'Feed',
      description: 'Thức ăn & chế phẩm sinh học cả vụ',
      quantity: draft.feedQuantityKg,
      unit: 'kg',
      unitPrice: Math.round(draft.feedUnitPrice),
      basis: null,
      costBearer: 'Batch',
    })
  }

  for (const extra of draft.extras) {
    if (extra.description.trim() && extra.amount && extra.amount > 0) {
      items.push({
        category: extra.category || 'Other',
        description: extra.description.trim(),
        quantity: 1,
        unit: 'khoản',
        unitPrice: Math.round(extra.amount),
        basis: extra.basis.trim() || null,
        costBearer: 'Batch',
      })
    }
  }

  items.push({
    category: 'MortalityReserve',
    description: 'Quỹ dự phòng hao hụt thả bù',
    quantity: 1,
    unit: 'khoản',
    unitPrice: reserveAmount,
    basis: `Dự phòng ${draft.reservePct ?? 10}% đàn (${reserveCrabs} con × ${formatVnd(seedPrice)})`,
    costBearer: 'Batch',
  })

  return { items, milestones: null }
}

export default function CostPlanEditor({
  plannedQuantity,
  holdingDays,
  value,
  onChange,
  metrics,
}: {
  plannedQuantity: number | null
  holdingDays: number | null
  value: RasCostPlanDraft
  onChange: (next: RasCostPlanDraft) => void
  metrics: CostPlanMetrics
}) {
  const [showSeedCalc, setShowSeedCalc] = useState(false)
  const [calcPricePerKg, setCalcPricePerKg] = useState<number | null>(null)
  const [calcWeightG, setCalcWeightG] = useState<number | null>(200)

  const patch = (part: Partial<RasCostPlanDraft>) => onChange({ ...value, ...part })
  const patchExtra = (id: number, part: Partial<ExtraCostItemDraft>) =>
    patch({ extras: value.extras.map((x) => (x.id === id ? { ...x, ...part } : x)) })

  const calcUnitPrice =
    calcPricePerKg && calcPricePerKg > 0 && calcWeightG && calcWeightG > 0
      ? Math.round((calcPricePerKg * calcWeightG) / 1000)
      : null

  const suggestedFeedKg =
    plannedQuantity && plannedQuantity > 0 && holdingDays && holdingDays > 0
      ? Math.max(1, Math.ceil((plannedQuantity * holdingDays * 10) / 1000))
      : null

  const seedOutOfRange =
    value.seedUnitPrice !== null && (value.seedUnitPrice < MIN_SEED_PRICE || value.seedUnitPrice > MAX_SEED_PRICE)
  const reserveOutOfRange =
    value.reservePct !== null && (value.reservePct < 5 || value.reservePct > 30)
  const reserveTooHigh =
    metrics.directNonReserveTotal > 0 && metrics.reserveAmount > Math.round(metrics.directNonReserveTotal * 0.5)

  return (
    <OpPanel
      title="Dự toán Chi phí trực tiếp của Lô"
      subtitle="Mọi khoản chi trực tiếp do Lô chịu; hệ thống tự tính Chi phí chuẩn mỗi con và 3 mốc giải ngân."
    >
      <div className="bf-cost-stack">
        {/* 5a — Cua giống đầu vào */}
        <div className="bf-cost-card">
          <div className="bf-cost-card__head">
            <div>
              <b className="bf-cost-card__title">5a. Cua giống đầu vào</b>
              <p className="bf-cost-card__sub">
                Số lượng khoá bằng Số hộp đưa vào nuôi:{' '}
                <b>{plannedQuantity ? `${new Intl.NumberFormat('vi-VN').format(plannedQuantity)} con` : 'chưa nhập'}</b>
              </p>
            </div>
            <span className="bf-cost-card__total rd-num">{formatVnd(metrics.seedAmount)}</span>
          </div>

          <div className="op-form__row">
            <Field
              label="Đơn giá cua giống mỗi con"
              required
              hint={!seedOutOfRange ? 'Từ 10.000 đến 1.000.000 đ/con' : undefined}
              error={seedOutOfRange ? 'Đơn giá cua giống phải từ 10.000 đến 1.000.000 đ/con' : undefined}
            >
              <MoneyInput
                value={value.seedUnitPrice}
                onChange={(v) => patch({ seedUnitPrice: v })}
                placeholder="ví dụ 180.000"
              />
            </Field>
            <div className="bf-cost-calc-toggle">
              <OpBtn type="button" variant="ghost" sm onClick={() => setShowSeedCalc((v) => !v)}>
                {showSeedCalc ? 'Ẩn máy tính nhẩm' : 'Nhẩm nhanh từ đ/kg × g/con'}
              </OpBtn>
            </div>
          </div>

          {showSeedCalc && (
            <div className="bf-cost-calc">
              <Field label="Giá mua cua giống (đ/kg)">
                <MoneyInput sm value={calcPricePerKg} onChange={setCalcPricePerKg} placeholder="ví dụ 450.000" />
              </Field>
              <Field label="Cỡ giống đầu vào (g/con)">
                <NumberInput sm unit="g" max={2000} value={calcWeightG} onChange={setCalcWeightG} placeholder="200" />
              </Field>
              <div className="bf-cost-calc__apply">
                <OpBtn
                  type="button"
                  sm
                  disabled={!calcUnitPrice}
                  onClick={() => {
                    if (calcUnitPrice) {
                      patch({ seedUnitPrice: calcUnitPrice })
                      setShowSeedCalc(false)
                    }
                  }}
                >
                  Áp dụng {calcUnitPrice ? `${formatVnd(calcUnitPrice)}/con` : ''}
                </OpBtn>
              </div>
            </div>
          )}
        </div>

        {/* 5b — Thức ăn & chế phẩm sinh học cả vụ */}
        <div className="bf-cost-card">
          <div className="bf-cost-card__head">
            <div>
              <b className="bf-cost-card__title">5b. Thức ăn &amp; chế phẩm sinh học cả vụ</b>
              <p className="bf-cost-card__sub">
                {suggestedFeedKg ? (
                  <>
                    Gợi ý định mức RAS (~10 g/con/ngày): khoảng <b>{suggestedFeedKg} kg</b> cho {plannedQuantity} con × {holdingDays} ngày.
                    {!value.feedQuantityKg && (
                      <>
                        {' '}
                        <button
                          type="button"
                          className="bf-inline-link"
                          onClick={() => patch({ feedQuantityKg: suggestedFeedKg })}
                        >
                          Điền {suggestedFeedKg} kg
                        </button>
                      </>
                    )}
                  </>
                ) : (
                  'Nhập tổng lượng thức ăn (kg) và đơn giá cho cả vụ nuôi.'
                )}
              </p>
            </div>
            <span className="bf-cost-card__total rd-num">{formatVnd(metrics.feedAmount)}</span>
          </div>

          <div className="op-form__row">
            <Field label="Số lượng thức ăn cả vụ" required={!metrics.hasMidCycleCost}>
              <DecimalInput
                unit="kg"
                value={value.feedQuantityKg}
                onChange={(v) => patch({ feedQuantityKg: v })}
                placeholder={suggestedFeedKg ? String(suggestedFeedKg) : 'ví dụ 30'}
              />
            </Field>
            <Field label="Đơn giá thức ăn" required={!metrics.hasMidCycleCost}>
              <MoneyInput
                value={value.feedUnitPrice}
                onChange={(v) => patch({ feedUnitPrice: v })}
                placeholder="ví dụ 65.000"
              />
            </Field>
          </div>
        </div>

        {/* 5c — Quỹ dự phòng hao hụt thả bù (% đàn) */}
        <div className="bf-cost-card">
          <div className="bf-cost-card__head">
            <div>
              <b className="bf-cost-card__title">5c. Quỹ dự phòng hao hụt thả bù (% đàn)</b>
              <p className="bf-cost-card__sub">
                Tự tính theo số con thả bù tối thiểu 1 con × Đơn giá cua giống (5a).
              </p>
            </div>
            <span className="bf-cost-card__total rd-num">{formatVnd(metrics.reserveAmount)}</span>
          </div>

          <div className="bf-chips-row">
            <div className="bf-chips" role="group" aria-label="Chọn tỷ lệ dự phòng thả bù">
              {RESERVE_CHIPS.map((pct) => (
                <button
                  key={pct}
                  type="button"
                  className={`bf-chip${value.reservePct === pct ? ' is-on' : ''}`}
                  onClick={() => patch({ reservePct: pct })}
                >
                  {pct}% đàn
                </button>
              ))}
            </div>
            <div className="bf-chips-input">
              <DecimalInput
                sm
                unit="%"
                value={value.reservePct}
                onChange={(v) => patch({ reservePct: v })}
                aria-label="Tỷ lệ dự phòng hao hụt (%)"
              />
            </div>
          </div>

          {metrics.reserveCrabs > 0 && value.seedUnitPrice ? (
            <p className="bf-derived-note">
              Đủ thả bù <b>{metrics.reserveCrabs} con</b> × {formatVnd(value.seedUnitPrice)} = <b>{formatVnd(metrics.reserveAmount)}</b>
            </p>
          ) : (
            <p className="bf-derived-note rd-muted">Nhập Số hộp (mục 4) và Đơn giá cua giống (5a) để tính số tiền dự phòng.</p>
          )}

          {reserveOutOfRange && <OpNote tone="danger">Tỷ lệ dự phòng hao hụt phải nằm trong khoảng 5% đến 30% đàn.</OpNote>}
          {reserveTooHigh && <OpNote tone="danger">Quỹ dự phòng hao hụt không được vượt quá 50% tổng chi phí trực tiếp.</OpNote>}
        </div>

        {/* Khoản chi trực tiếp khác (tuỳ chọn, ẩn Nhóm & Bên chịu) */}
        {value.extras.length > 0 && (
          <div className="bf-cost-extras">
            {value.extras.map((extra, idx) => (
              <div key={extra.id} className="bf-cost-extra-row">
                <Field label={`Khoản chi trực tiếp khác #${idx + 1}`}>
                  <Input
                    sm
                    value={extra.description}
                    maxLength={200}
                    onChange={(e) => patchExtra(extra.id, { description: e.target.value })}
                    placeholder="Ví dụ: Chế phẩm xử lý nước, muối khoáng"
                  />
                </Field>
                <Field label="Số tiền (đ)">
                  <MoneyInput
                    sm
                    value={extra.amount}
                    onChange={(v) => patchExtra(extra.id, { amount: v })}
                    placeholder="ví dụ 500.000"
                  />
                </Field>
                <OpBtn
                  type="button"
                  variant="ghost"
                  sm
                  onClick={() => patch({ extras: value.extras.filter((x) => x.id !== extra.id) })}
                  aria-label={`Xoá khoản chi khác ${idx + 1}`}
                >
                  <Trash2 size={14} />
                </OpBtn>
              </div>
            ))}
          </div>
        )}

        <div>
          <OpBtn
            type="button"
            variant="ghost"
            sm
            onClick={() =>
              patch({
                extras: [
                  ...value.extras,
                  { id: nextExtraId++, category: 'Other', description: '', amount: null, basis: '' },
                ],
              })
            }
          >
            <Plus size={15} /> Thêm khoản chi trực tiếp khác
          </OpBtn>
        </div>

        {/* Thanh Kết quả Dự toán & 3 Mốc Giải ngân Tự động (Read-only) */}
        <div className="bf-budget-result">
          <div className="bf-budget-result__kpis">
            <div>
              <span className="bf-budget-result__label">Chi phí chuẩn mỗi con</span>
              <b className="bf-budget-result__val rd-num">{metrics.costPerCrab > 0 ? formatVnd(metrics.costPerCrab) : '—'}</b>
            </div>
            <div>
              <span className="bf-budget-result__label">Tổng Vốn mục tiêu</span>
              <b className="bf-budget-result__val rd-num">{metrics.targetCapital > 0 ? formatVnd(metrics.targetCapital) : '—'}</b>
            </div>
          </div>

          <div className="bf-milestones-preview">
            <span className="bf-budget-result__label">3 mốc giải ngân tự động</span>
            <div className="bf-milestones-bar" role="img" aria-label="Tỷ lệ 3 mốc giải ngân tự động">
              {metrics.milestones.map((m) => (
                <div
                  key={m.kind}
                  className={`bf-milestones-bar__seg is-${m.kind.toLowerCase()}`}
                  style={{ width: `${Math.max(0, m.pct)}%` }}
                  title={`${m.name}: ${m.pct}% (${formatVnd(m.amount)})`}
                />
              ))}
            </div>
            <div className="bf-milestones-legend">
              {metrics.milestones.map((m, idx) => (
                <div key={m.kind} className="bf-milestones-legend__item">
                  <span className={`bf-milestones-dot is-${m.kind.toLowerCase()}`} aria-hidden="true" />
                  <span>
                    Mốc {idx + 1} · {m.name}: <b>{m.pct}%</b> ({formatVnd(m.amount)})
                  </span>
                </div>
              ))}
            </div>
          </div>
        </div>
      </div>
    </OpPanel>
  )
}
