/* Kế hoạch chi phí và mốc giải ngân của một Lô nháp (PUT /api/batches/{code}/cost-plan, BR-030…036, BR-145, BR-146).
   Hệ thống tự tính Chi phí chuẩn mỗi con (làm tròn lên) và vốn mục tiêu; người nuôi không nhập hai số này.
   Bắt buộc có khoản dự phòng hao hụt do Lô chịu. Không gửi mốc thì hệ thống tạo mốc mặc định: nhận cua xong, giữa vụ, quyết toán. */
import { useRef, useState } from 'react'
import { ArrowRight, Plus, Save, Trash2 } from '../../shared/ui/icons'
import type { BatchResponse, CostItemRequest, CostPlanRequest, MilestoneRequest } from '../../shared/api/api.gen'
import {
  Checkbox, DecimalInput, Field, Input, Money, MoneyInput, OpBtn, OpDl, OpFacts, OpMore, OpNote, OpPanel, Select, errorMessage, formatVnd, options, useSend,
} from '../../shared/ui/console'
import { costBearerLabel, milestoneKindLabel } from './opA'

type ItemDraft = { id: number; category: string; description: string; quantity: number | null; unit: string; unitPrice: number | null; basis: string; costBearer: string }
type StoneDraft = { id: number; kind: string; name: string; pct: number | null; unlockCondition: string }

let nextId = 1
const newItem = (category: string, description = '', unit = ''): ItemDraft => ({
  id: nextId++,
  category,
  description,
  quantity: category === 'MortalityReserve' ? 1 : null,
  unit: category === 'MortalityReserve' ? (unit || 'khoản') : unit,
  unitPrice: null,
  basis: '',
  costBearer: 'Batch',
})
const newStone = (kind: string, name: string): StoneDraft => ({ id: nextId++, kind, name, pct: null, unlockCondition: '' })

const isReserve = (i: Pick<ItemDraft, 'category'>) => i.category === 'MortalityReserve'
const amountOf = (i: ItemDraft) => (isReserve(i) ? Math.round(i.unitPrice ?? 0) : Math.round((i.quantity ?? 0) * (i.unitPrice ?? 0)))
const BEARERS = ['Batch', 'Executor', 'Supplier']
const KINDS = ['Receipt', 'MidCycle', 'Custom', 'Settlement']
const RESERVE_PCTS = [5, 10, 15]

function initialItems(batch: BatchResponse): ItemDraft[] {
  const saved = batch.costPlan?.items ?? []
  // Lô mới: gợi ý sẵn ba khoản thường gặp, có khoản dự phòng hao hụt bắt buộc.
  if (saved.length === 0) return [newItem('Seed', 'Cua đầu vào', 'con'), newItem('Feed', 'Thức ăn', 'kg'), newItem('MortalityReserve', 'Dự phòng hao hụt', 'khoản')]
  return saved.map((i) => {
    if (i.category === 'MortalityReserve') {
      const total = Math.round(i.quantity * i.unitPrice)
      return {
        id: nextId++,
        category: i.category,
        description: i.description,
        quantity: 1,
        unit: 'khoản',
        unitPrice: total > 0 ? total : null,
        basis: i.basis ?? '',
        costBearer: i.costBearer ?? 'Batch',
      }
    }
    return {
      id: nextId++, category: i.category, description: i.description, quantity: i.quantity, unit: i.unit, unitPrice: i.unitPrice, basis: i.basis ?? '', costBearer: i.costBearer ?? 'Batch',
    }
  })
}

export default function CostPlanEditor({ batch, onSaved }: { batch: BatchResponse; onSaved?: (saved: BatchResponse) => void }) {
  const [items, setItems] = useState<ItemDraft[]>(() => initialItems(batch))
  const saved = batch.costPlan?.milestones ?? []
  const [custom, setCustom] = useState(false)
  const [stones, setStones] = useState<StoneDraft[]>(() => saved.length
    ? saved.map((m) => ({ id: nextId++, kind: m.kind, name: m.name, pct: m.pct, unlockCondition: m.unlockCondition }))
    : [newStone('Receipt', 'Nhận cua xong'), newStone('MidCycle', 'Giữa vụ'), newStone('Settlement', 'Quyết toán')])
  const advanceAfterSave = useRef(false)
  const save = useSend<BatchResponse, CostPlanRequest>('put', `/api/batches/${encodeURIComponent(batch.batchCode)}/cost-plan`, {
    success: 'Đã lưu kế hoạch chi phí.',
    quietError: true,
    onSuccess: (next) => {
      if (advanceAfterSave.current) onSaved?.(next)
    },
  })

  const patch = (id: number, part: Partial<ItemDraft>) => setItems((old) => old.map((i) => (i.id === id ? { ...i, ...part } : i)))
  const changeCategory = (item: ItemDraft, category: string) => {
    if (category === 'MortalityReserve') {
      const currentAmount = amountOf(item)
      patch(item.id, {
        category,
        description: item.description.trim() || 'Dự phòng hao hụt',
        quantity: 1,
        unit: 'khoản',
        unitPrice: currentAmount > 0 ? currentAmount : item.unitPrice,
      })
    } else {
      patch(item.id, {
        category,
        unit: item.unit === 'khoản' ? '' : item.unit,
      })
    }
  }
  const patchStone = (id: number, part: Partial<StoneDraft>) => setStones((old) => old.map((s) => (s.id === id ? { ...s, ...part } : s)))

  const directBatchTotal = items.filter((i) => i.costBearer === 'Batch' && !isReserve(i)).reduce((sum, i) => sum + amountOf(i), 0)
  const batchTotal = items.filter((i) => i.costBearer === 'Batch').reduce((sum, i) => sum + amountOf(i), 0)
  const seedUnitPrice = items.find((i) => i.category === 'Seed' && i.unitPrice && i.unitPrice > 0)?.unitPrice ?? 0
  const perCrab = batch.plannedQuantity > 0 ? Math.ceil(batchTotal / batch.plannedQuantity) : 0
  const target = perCrab * batch.plannedQuantity
  const hasReserve = items.some((i) => isReserve(i) && i.costBearer === 'Batch' && amountOf(i) > 0)
  const complete = items.length > 0 && items.every((i) => (
    isReserve(i)
      ? Boolean(i.description.trim() && i.unitPrice !== null && i.unitPrice > 0)
      : Boolean(i.description.trim() && i.unit.trim() && i.quantity !== null && i.quantity > 0 && i.unitPrice !== null)
  ))
  const pctTotal = Number(stones.reduce((sum, s) => sum + (s.pct ?? 0), 0).toFixed(2))
  const stonesOk = !custom || (stones.length > 0 && stones.every((s) => s.name.trim() && s.pct !== null && s.pct > 0) && pctTotal === 100 && stones[stones.length - 1].kind === 'Settlement')
  const missing = [
    !complete && 'Điền đủ thông tin cho từng khoản chi',
    !hasReserve && 'Cần khoản dự phòng hao hụt do Lô chịu',
    custom && pctTotal !== 100 && `Tổng tỷ lệ các mốc đang là ${pctTotal}%, cần đủ 100%`,
    custom && stones[stones.length - 1]?.kind !== 'Settlement' && 'Mốc cuối phải là mốc quyết toán',
    custom && !stonesOk && 'Mỗi mốc cần tên và tỷ lệ',
  ].filter(Boolean) as string[]

  const submit = (advance: boolean) => {
    advanceAfterSave.current = advance
    const body: CostPlanRequest = {
      items: items.map<CostItemRequest>((i) => (
        isReserve(i)
          ? {
              category: i.category,
              description: i.description.trim(),
              quantity: 1,
              unit: i.unit.trim() || 'khoản',
              unitPrice: i.unitPrice ?? 0,
              basis: i.basis.trim() || null,
              costBearer: i.costBearer,
            }
          : {
              category: i.category,
              description: i.description.trim(),
              quantity: i.quantity ?? 0,
              unit: i.unit.trim(),
              unitPrice: i.unitPrice ?? 0,
              basis: i.basis.trim() || null,
              costBearer: i.costBearer,
            }
      )),
      milestones: custom
        ? stones.map<MilestoneRequest>((s) => ({ kind: s.kind, name: s.name.trim(), pct: s.pct ?? 0, unlockCondition: s.unlockCondition.trim() || null }))
        : null,
    }
    save.mutate(body)
  }

  return (
    <>
      <OpFacts items={[
        { label: 'Tổng Chi phí chuẩn', value: formatVnd(batchTotal) },
        { label: 'Mỗi con', value: formatVnd(perCrab) },
        { label: 'Vốn mục tiêu', value: formatVnd(target) },
      ]} />

      <OpPanel
        title="Các khoản chi phí"
        subtitle="Chi phí chuẩn mỗi con được làm tròn lên tới đồng. Khoản dự phòng hao hụt bắt buộc do Lô chịu."
        action={<OpBtn variant="ghost" sm onClick={() => setItems((old) => [...old, newItem('Other')])}><Plus size={15} /> Thêm khoản</OpBtn>}
      >
        {items.map((i, index) => {
          const reserve = isReserve(i)
          const reserveCrabs = reserve && seedUnitPrice > 0 && amountOf(i) > 0 ? Math.floor(amountOf(i) / seedUnitPrice) : 0
          return (
            <div key={i.id} className="op-subform">
              <Field label="Nhóm">
                <Select sm value={i.category} onChange={(e) => changeCategory(i, e.target.value)}>
                  {options('costCategory').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                </Select>
              </Field>
              <Field label="Mô tả">
                <Input sm value={i.description} maxLength={200} onChange={(e) => patch(i.id, { description: e.target.value })} />
              </Field>
              {reserve ? (
                <>
                  <Field label="Số tiền dự phòng">
                    <MoneyInput sm value={i.unitPrice} onChange={(v) => patch(i.id, { quantity: 1, unit: i.unit.trim() || 'khoản', unitPrice: v })} />
                  </Field>
                  <div className="bf-reserve-presets is-wide">
                    <span>Gợi ý theo chi phí trực tiếp:</span>
                    {RESERVE_PCTS.map((pct) => {
                      const suggested = Math.ceil((directBatchTotal * pct) / 100 / 1000) * 1000
                      return (
                        <OpBtn
                          key={pct}
                          type="button"
                          variant="ghost"
                          sm
                          disabled={directBatchTotal <= 0}
                          onClick={() => patch(i.id, { quantity: 1, unit: 'khoản', unitPrice: suggested })}
                        >
                          {pct}%
                        </OpBtn>
                      )
                    })}
                    {reserveCrabs > 0 && <span>· Ước tính đủ thả bù ≈ <b>{reserveCrabs} con</b></span>}
                  </div>
                </>
              ) : (
                <>
                  <Field label="Số lượng">
                    <DecimalInput sm value={i.quantity} onChange={(v) => patch(i.id, { quantity: v })} />
                  </Field>
                  <Field label="Đơn vị">
                    <Input sm value={i.unit} maxLength={20} onChange={(e) => patch(i.id, { unit: e.target.value })} placeholder="con, kg, tháng" />
                  </Field>
                  <Field label="Đơn giá">
                    <MoneyInput sm value={i.unitPrice} onChange={(v) => patch(i.id, { unitPrice: v })} />
                  </Field>
                </>
              )}
              <div className="op-between is-wide">
                <span>Thành tiền <b className="rd-num">{formatVnd(amountOf(i))}</b>{i.costBearer !== 'Batch' && <span className="rd-muted"> · {costBearerLabel(i.costBearer)}</span>}</span>
                <OpBtn variant="ghost" sm onClick={() => setItems((old) => old.filter((x) => x.id !== i.id))} disabled={items.length === 1} aria-label={`Xoá khoản ${index + 1}`}><Trash2 size={14} /></OpBtn>
              </div>
              <div className="is-wide">
                <OpMore label="Bên chịu, căn cứ">
                  <div className="op-form__row">
                    <Field label="Bên chịu chi phí">
                      <Select sm value={i.costBearer} onChange={(e) => patch(i.id, { costBearer: e.target.value })}>
                        {BEARERS.map((b) => <option key={b} value={b}>{costBearerLabel(b)}</option>)}
                      </Select>
                    </Field>
                    <Field label="Căn cứ">
                      <Input sm value={i.basis} maxLength={300} onChange={(e) => patch(i.id, { basis: e.target.value })} placeholder="Báo giá, định mức" />
                    </Field>
                  </div>
                </OpMore>
              </div>
            </div>
          )
        })}
      </OpPanel>

      <OpPanel title="Mốc giải ngân" subtitle="Để mặc định thì hệ thống chia ba mốc theo các khoản chi: nhận cua xong, giữa vụ, quyết toán.">
        {saved.length > 0 && !custom && (
          <OpDl items={saved.map((m) => ({ label: `Mốc ${m.no} · ${m.name} · ${m.pct}%`, value: <Money value={m.plannedAmount} /> }))} />
        )}
        <OpMore label="Tự khai mốc" defaultOpen={custom}>
          <Checkbox checked={custom} onChange={setCustom}>Dùng các mốc dưới đây thay cho mốc mặc định</Checkbox>
          {custom && (
            <>
              {stones.map((s, index) => (
                <div key={s.id} className="op-subform">
                  <Field label={`Mốc ${index + 1}`}>
                    <Select sm value={s.kind} onChange={(e) => patchStone(s.id, { kind: e.target.value })}>
                      {KINDS.map((k) => <option key={k} value={k}>{milestoneKindLabel(k)}</option>)}
                    </Select>
                  </Field>
                  <Field label="Tên mốc">
                    <Input sm value={s.name} maxLength={100} onChange={(e) => patchStone(s.id, { name: e.target.value })} />
                  </Field>
                  <Field label="Tỷ lệ">
                    <DecimalInput sm unit="%" value={s.pct} onChange={(v) => patchStone(s.id, { pct: v })} />
                  </Field>
                  <Field label="Điều kiện mở mốc" className="is-wide">
                    <Input sm value={s.unlockCondition} maxLength={300} onChange={(e) => patchStone(s.id, { unlockCondition: e.target.value })} placeholder="Để trống: theo loại mốc" />
                  </Field>
                  <div className="op-between is-wide">
                    <span>Khi đủ vốn <b className="rd-num">{formatVnd(Math.floor(((s.pct ?? 0) / 100) * target))}</b></span>
                    <OpBtn variant="ghost" sm onClick={() => setStones((old) => old.filter((x) => x.id !== s.id))} disabled={stones.length === 1} aria-label={`Xoá mốc ${index + 1}`}><Trash2 size={14} /></OpBtn>
                  </div>
                </div>
              ))}
              <div className="op-between">
                <OpBtn variant="ghost" sm onClick={() => setStones((old) => [...old.slice(0, -1), newStone('Custom', ''), ...old.slice(-1)])}><Plus size={15} /> Thêm mốc</OpBtn>
                <span className={pctTotal === 100 ? 'op-ok' : 'op-danger'}>Tổng <b>{pctTotal}%</b></span>
              </div>
            </>
          )}
        </OpMore>
      </OpPanel>

      {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
      <div className="op-formfoot">
        {missing.length > 0 && <span className="op-warn" style={{ fontSize: 14, marginRight: 'auto' }}>{missing[0]}</span>}
        <OpBtn type="button" variant="ghost" onClick={() => submit(false)} disabled={missing.length > 0 || save.isPending}>
          <Save size={15} /> Lưu nháp
        </OpBtn>
        <OpBtn type="button" onClick={() => submit(true)} disabled={missing.length > 0 || save.isPending}>
          {save.isPending ? 'Đang lưu…' : 'Tiếp tục'} {!save.isPending && <ArrowRight size={16} />}
        </OpBtn>
      </div>
    </>
  )
}
