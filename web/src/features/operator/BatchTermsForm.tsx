/* Điều khoản của một Lô P nháp (BatchRequest, BR-018…055): POST /api/batches khi tạo, PUT /api/batches/{code} khi sửa.
   Form chia hai bước ngắn dùng chung một trạng thái: "Lô" (thông tin và lưu nuôi) rồi "Giá và vốn" (chào giá, giá sàn, vốn, thù lao).
   Ô ít dùng có sẵn giá trị mặc định và nằm trong khối gấp. Vốn mục tiêu do hệ thống tính ở bước chi phí; hạn gọi vốn do Admin đặt khi duyệt. */
import { DEFAULT_DELIVERY_KM, radiusError, radiusHint } from '../../shared/lib/delivery'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { ArrowLeft, ArrowRight, Clock, Plus, Save, Trash2 } from '../../shared/ui/icons'
import type { BatchRequest, BatchResponse, PartyResponse, PartySiteResponse, PartySummaryResponse } from '../../shared/api/api.gen'
import QuickAddPartnerDialog from '../../shared/party/QuickAddPartnerDialog'
import {
  DateInput, DecimalInput, Field, Input, MoneyInput, NumberInput, OpAside, OpBtn, OpDl, OpMore, OpNote, OpPanel, RadioCards, Select, TextArea,
  errorMessage, formatVnd, isoToDmy, label, toast, useGet, useSend,
} from '../../shared/ui/console'
import BatchOffersEditor, { offersToRequest, type OfferDrafts } from './BatchOffersEditor'
import { todayIso, type FarmBoxPage } from './opA'

export type TermsPart = 'lo' | 'gia'
const CRAB_TYPES = ['FatteningMudCrab', 'RoeCrab', 'YoungFemaleCrab', 'OilRoeCrab']
type Tier = { id: number; from: number | null; to: number | null; rate: number | null }
let tierId = 1

function addDaysIso(iso: string, days: number): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (!m) return ''
  const dt = new Date(Date.UTC(Number(m[1]), Number(m[2]) - 1, Number(m[3]) + days))
  const y = dt.getUTCFullYear()
  const mo = String(dt.getUTCMonth() + 1).padStart(2, '0')
  const d = String(dt.getUTCDate()).padStart(2, '0')
  return `${y}-${mo}-${d}`
}

function monthOfIso(iso: string): number {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (m) return Number(m[2])
  const t = /^(\d{4})-(\d{2})-(\d{2})$/.exec(todayIso())
  return t ? Number(t[2]) : new Date().getMonth() + 1
}

function defaultBatchTitle(crabType: string, receiptIso: string): string {
  return `${label('crabType', crabType)} — đợt tháng ${monthOfIso(receiptIso)}`
}

function nowTimeVn(): string {
  return new Intl.DateTimeFormat('vi-VN', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    timeZone: 'Asia/Ho_Chi_Minh',
  }).format(new Date())
}

type FormState = {
  title: string
  crabType: string
  plannedQuantity: number | null
  hasHolding: boolean
  holdingDays: number | null
  restockCutoffDays: number | null
  expectedAvgWeightG: number | null
  expectedGrade: string
  saleDays: number | null
  deliveryRadiusKm: number | null
  dispatchSiteId: string
  expectedReceiptDate: string
  minViableCapital: number | null
  minViableBasis: string
  survivalThresholdPct: number | null
  minPreorderRatioPct: number | null
  baseRemunerationPct: number | null
  floorPricePerKg: number | null
  offtakeBuyerPartyId: string
  settlementBasis: string
  offers: OfferDrafts
}

type StoredDraft = {
  form: FormState
  titleTouched: boolean
  savedAt: string
}

const draftKeyFor = (batch: BatchResponse | null) =>
  batch ? `crabshare:batch-draft:${batch.batchCode}` : 'crabshare:batch-draft:new'

function readLocalDraft(key: string): StoredDraft | null {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<StoredDraft>
    if (!parsed || typeof parsed !== 'object' || !parsed.form) return null
    return {
      form: parsed.form as FormState,
      titleTouched: Boolean(parsed.titleTouched),
      savedAt: typeof parsed.savedAt === 'string' ? parsed.savedAt : '',
    }
  } catch {
    return null
  }
}

function initial(b: BatchResponse | null): FormState {
  const offers: OfferDrafts = {}
  b?.offers.forEach((o) => { offers[o.specCode] = { pricePerKg: o.pricePerKg, conversionWeightG: o.conversionWeightG, offeredQuantity: o.offeredQuantity } })
  const crabType = b?.crabType ?? 'FatteningMudCrab'
  const expectedReceiptDate = b?.expectedReceiptDate ?? ''
  return {
    title: b?.title ?? defaultBatchTitle(crabType, expectedReceiptDate),
    crabType,
    plannedQuantity: b?.plannedQuantity ?? null,
    hasHolding: b?.hasHolding ?? true,
    holdingDays: b?.holdingDays ?? 30,
    restockCutoffDays: b?.restockCutoffDays ?? 15,
    expectedAvgWeightG: b?.expectedAvgWeightG ?? null,
    expectedGrade: b?.expectedGrade ?? '',
    saleDays: b?.saleDays ?? 14,
    deliveryRadiusKm: b?.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
    dispatchSiteId: b?.dispatchSite ? String(b.dispatchSite.siteId) : '',
    expectedReceiptDate,
    minViableCapital: b && b.minViableCapital > 1 ? b.minViableCapital : null,
    minViableBasis: b?.minViableBasis ?? '',
    survivalThresholdPct: b?.survivalThresholdPct ?? 85,
    minPreorderRatioPct: b ? b.minPreorderRatioPct ?? null : 30,
    baseRemunerationPct: b?.baseRemunerationPct ?? null,
    floorPricePerKg: b?.floorPricePerKg ?? null,
    offtakeBuyerPartyId: b?.offtakeBuyer ? String(b.offtakeBuyer.partyId) : '',
    settlementBasis: b?.settlementBasis ?? 'StandardCost',
    offers,
  }
}

/** Bậc thù lao đã lưu có đúng là bộ mặc định (dưới ngưỡng nhận một nửa, từ ngưỡng nhận đủ) hay do người nuôi tự khai. */
function hasDefaultTiers(b: BatchResponse) {
  const t = b.remunerationTiers
  const threshold = b.survivalThresholdPct
  const base = b.baseRemunerationPct
  if (t.length === 0 || threshold === null || base === null) return true
  if (threshold <= 0) return t.length === 1
  return t.length === 2 && t[0].survivalToPct === threshold && t[1].ratePct === base && Math.abs(t[0].ratePct - base / 2) < 0.006
}

const half = (rate: number | null) => (rate === null ? null : Math.round(rate * 50) / 100)

export default function BatchTermsForm({ batch, part, onPart, onSaved, onLotReadyChange }: {
  batch: BatchResponse | null
  part: TermsPart
  onPart: (next: TermsPart) => void
  onSaved: (saved: BatchResponse) => void
  onLotReadyChange?: (ready: boolean) => void
}) {
  const storageKey = draftKeyFor(batch)
  const restored = useRef<StoredDraft | null>(batch ? null : readLocalDraft(storageKey))

  const [f, setF] = useState<FormState>(() => {
    const base = initial(batch)
    if (!batch && restored.current) {
      return { ...base, ...restored.current.form }
    }
    return base
  })
  const [titleTouched, setTitleTouched] = useState<boolean>(() => Boolean(batch) || Boolean(restored.current?.titleTouched))
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')
  const [customTiers, setCustomTiers] = useState(() => !!batch && !hasDefaultTiers(batch))
  const [tiers, setTiers] = useState<Tier[]>(() => (batch?.remunerationTiers ?? []).map((t) => ({ id: tierId++, from: t.survivalFromPct, to: t.survivalToPct, rate: t.ratePct })))
  const [addingBuyer, setAddingBuyer] = useState(false)
  const [createdBuyers, setCreatedBuyers] = useState<PartyResponse[]>([])

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const buyers = useGet<PartySummaryResponse[]>('/api/parties/directory', { roleType: 'OfftakeBuyer' })
  const availableBoxes = useGet<FarmBoxPage>('/api/boxes', { status: 'Available', pageSize: 1 }, { retry: false })
  const save = useSend<BatchResponse, BatchRequest>(batch ? 'put' : 'post', batch ? `/api/batches/${encodeURIComponent(batch.batchCode)}` : '/api/batches', {
    success: batch ? 'Đã lưu Lô.' : 'Đã tạo Lô nháp.',
    onSuccess: (saved) => {
      try { window.localStorage.removeItem(storageKey) } catch { /* bỏ qua */ }
      onSaved(saved)
    },
    quietError: true,
  })

  const set = <K extends keyof FormState>(key: K, value: FormState[K]) => setF((old) => ({ ...old, [key]: value }))
  const patchTier = (id: number, change: Partial<Tier>) => setTiers((old) => old.map((x) => (x.id === id ? { ...x, ...change } : x)))

  // Tự động lưu nháp cục bộ sau khi người dùng ngừng gõ 600ms.
  const didMount = useRef(false)
  useEffect(() => {
    if (!didMount.current) {
      didMount.current = true
      return
    }
    const timer = window.setTimeout(() => {
      const time = nowTimeVn()
      try {
        window.localStorage.setItem(storageKey, JSON.stringify({ form: f, titleTouched, savedAt: time }))
        setSavedAt(time)
      } catch {
        // Bỏ qua nếu trình duyệt chặn localStorage
      }
    }, 600)
    return () => window.clearTimeout(timer)
  }, [f, titleTouched, storageKey])

  const saveDraftNow = () => {
    const time = nowTimeVn()
    try {
      window.localStorage.setItem(storageKey, JSON.stringify({ form: f, titleTouched, savedAt: time }))
      setSavedAt(time)
      toast(`Đã lưu nháp lúc ${time}`)
    } catch {
      toast('Không lưu được bản nháp trên trình duyệt này.', 'danger')
    }
  }

  const today = todayIso()
  const tomorrow = addDaysIso(today, 1)
  const dispatchSites = (sites.data ?? []).filter((s) => s.status === 'Active' && (s.siteType === 'Farm' || s.siteType === 'Warehouse'))
  const freeBoxes = availableBoxes.data?.total ?? null
  const overBoxes = f.hasHolding && freeBoxes !== null && f.plannedQuantity !== null && f.plannedQuantity > freeBoxes
  const weightTooLow = f.expectedAvgWeightG !== null && f.expectedAvgWeightG < 50
  const receiptDateInvalid = Boolean(f.expectedReceiptDate) && f.expectedReceiptDate <= today

  const offers = offersToRequest(f.offers)
  const offeredCount = Object.values(f.offers).reduce((sum, o) => sum + (o.offeredQuantity ?? 0), 0)
  const selectedSpecCount = Object.keys(f.offers).length
  const minOffer = offers && offers.length ? Math.min(...offers.map((o) => o.pricePerKg ?? 0)) : null
  const base = f.baseRemunerationPct
  const threshold = f.survivalThresholdPct

  // Danh sách các mục còn thiếu / sai để hiện rõ cạnh nút hành động.
  const missingLotLabels: string[] = []
  const lotErrors: string[] = []
  if (!f.title.trim()) missingLotLabels.push('Tên Lô')
  if (!f.plannedQuantity) missingLotLabels.push('Số con')
  if (overBoxes) lotErrors.push(`Số con vượt quá ${freeBoxes} hộp trống`)
  if (!f.expectedAvgWeightG) missingLotLabels.push('Khối lượng trung bình')
  else if (weightTooLow) lotErrors.push('Khối lượng trung bình phải từ 50 g')
  if (!f.expectedReceiptDate) missingLotLabels.push('Ngày nhận cua')
  else if (receiptDateInvalid) lotErrors.push('Ngày nhận cua phải sau hôm nay')
  if (f.hasHolding && !f.holdingDays) missingLotLabels.push('Số ngày nuôi')
  if (!f.saleDays) missingLotLabels.push('Số ngày bán')
  if (!f.deliveryRadiusKm) missingLotLabels.push('Bán kính giao')
  else if (radiusError(f.deliveryRadiusKm)) lotErrors.push(radiusError(f.deliveryRadiusKm)!)

  const lotInvalid = missingLotLabels.length > 0 || lotErrors.length > 0

  useEffect(() => {
    onLotReadyChange?.(!lotInvalid)
  }, [lotInvalid, onLotReadyChange])

  const missingPriceLabels: string[] = []
  const priceErrors: string[] = []
  if (!offers || offers.length === 0) missingPriceLabels.push('Quy cách chào bán')
  if (!f.floorPricePerKg) missingPriceLabels.push('Giá sàn')
  else if (minOffer !== null && f.floorPricePerKg > minOffer) priceErrors.push(`Giá sàn không cao hơn ${formatVnd(minOffer)}`)
  if (!f.offtakeBuyerPartyId) missingPriceLabels.push('Bên thu mua')
  if (!f.minViableCapital) missingPriceLabels.push('Vốn tối thiểu')
  if (!f.minViableBasis.trim()) missingPriceLabels.push('Căn cứ vốn tối thiểu')
  if (f.minPreorderRatioPct == null) missingPriceLabels.push('Tỷ lệ cọc tối thiểu')
  else if (f.minPreorderRatioPct > 100) priceErrors.push('Tỷ lệ cọc tối thiểu không quá 100%')
  if (threshold === null || base === null) missingPriceLabels.push('Ngưỡng sống & thù lao')
  if (customTiers && tiers.some((t) => t.from === null || t.to === null || t.rate === null)) missingPriceLabels.push('Các bậc thù lao')

  const priceInvalid = missingPriceLabels.length > 0 || priceErrors.length > 0

  const missingSummaryText = (() => {
    const errs = part === 'lo' ? lotErrors : priceErrors
    const miss = part === 'lo' ? missingLotLabels : missingPriceLabels
    if (errs.length > 0 && miss.length > 0) return `${errs[0]} · Còn thiếu: ${miss.join(', ')}`
    if (errs.length > 0) return errs.join(' · ')
    if (miss.length > 0) return `Còn thiếu: ${miss.join(', ')}`
    return ''
  })()
  const hasHardError = (part === 'lo' ? lotErrors : priceErrors).length > 0

  const expectedHarvestIso =
    f.expectedReceiptDate && !receiptDateInvalid && f.hasHolding && f.holdingDays
      ? addDaysIso(f.expectedReceiptDate, f.holdingDays)
      : ''

  const estimatedTotalKg =
    f.plannedQuantity && f.expectedAvgWeightG
      ? Math.round((f.plannedQuantity * f.expectedAvgWeightG) / 100) / 10
      : null

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (part === 'lo') { if (!lotInvalid) onPart('gia'); return }
    if (lotInvalid) return onPart('lo')
    if (priceInvalid || !offers) return
    save.mutate({
      title: f.title.trim(), crabType: f.crabType, plannedQuantity: f.plannedQuantity ?? 0, hasHolding: f.hasHolding,
      holdingDays: f.hasHolding ? f.holdingDays : null, restockCutoffDays: f.hasHolding ? f.restockCutoffDays : null,
      expectedAvgWeightG: f.expectedAvgWeightG ?? 0, expectedGrade: f.expectedGrade.trim() || null, saleDays: f.saleDays ?? 14,
      deliveryRadiusKm: f.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM, dispatchSiteId: f.dispatchSiteId ? Number(f.dispatchSiteId) : null,
      expectedReceiptDate: f.expectedReceiptDate, minViableCapital: f.minViableCapital, minViableBasis: f.minViableBasis.trim(),
      survivalThresholdPct: threshold, minPreorderRatioPct: f.minPreorderRatioPct, baseRemunerationPct: base,
      remunerationTiers: customTiers ? tiers.map((t) => ({ survivalFromPct: t.from ?? 0, survivalToPct: t.to ?? 0, ratePct: t.rate ?? 0 })) : [],
      floorPricePerKg: f.floorPricePerKg ?? 0, offtakeBuyerPartyId: Number(f.offtakeBuyerPartyId), settlementBasis: f.settlementBasis, offers,
    })
  }

  const handleCrabTypeChange = (nextCrabType: string) => {
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      offers: {},
      title: titleTouched ? old.title : defaultBatchTitle(nextCrabType, old.expectedReceiptDate),
    }))
  }

  const handleReceiptDateChange = (nextIso: string) => {
    setF((old) => ({
      ...old,
      expectedReceiptDate: nextIso,
      title: titleTouched ? old.title : defaultBatchTitle(old.crabType, nextIso),
    }))
  }

  const moreLabel = f.hasHolding
    ? 'Tuỳ chọn thêm (số ngày bán, hạn thả bù, hạng dự kiến, nơi xuất hàng, quyết toán)'
    : 'Tuỳ chọn thêm (số ngày bán, hạng dự kiến, nơi xuất hàng, quyết toán)'

  return (
    <div className="bf-layout">
      <form className="bf-main" onSubmit={submit} noValidate>
        {part === 'lo' ? (
          <OpPanel
            title="Thông tin Lô"
            lead={<span className="bf-required-note">Các trường có <b className="op-danger">*</b> là bắt buộc.</span>}
          >
            <div className="op-form">
              <Field label="Tên Lô" required>
                <Input
                  value={f.title}
                  maxLength={200}
                  onChange={(e) => {
                    setTitleTouched(true)
                    set('title', e.target.value)
                  }}
                  placeholder="ví dụ: Cua thịt vỗ béo — đợt tháng 12"
                />
              </Field>

              <Field label="Loại cua" required>
                <Select value={f.crabType} onChange={(e) => handleCrabTypeChange(e.target.value)}>
                  {CRAB_TYPES.map((c) => <option key={c} value={c}>{label('crabType', c)}</option>)}
                </Select>
              </Field>

              <Field label="Hình thức nuôi" required>
                <RadioCards<'yes' | 'no'>
                  value={f.hasHolding ? 'yes' : 'no'}
                  onChange={(v) => set('hasHolding', v === 'yes')}
                  options={[
                    { value: 'yes', label: 'Có lưu nuôi', hint: 'Nuôi từng con trong hộp RAS tại trại (mỗi con 1 hộp)' },
                    { value: 'no', label: 'Không lưu nuôi', hint: 'Mua về, kiểm phẩm rồi giao luôn, không dùng hộp' },
                  ]}
                />
              </Field>

              <div className="op-form__row">
                <Field
                  label="Số con"
                  required
                  hint={
                    f.hasHolding && freeBoxes !== null ? (
                      <>
                        Trại còn <b>{freeBoxes}</b> hộp trống ·{' '}
                        <a className="op-link" href={freeBoxes === 0 ? '/operator/boxes?wizard=1' : '/operator/boxes'}>
                          {freeBoxes === 0 ? 'Dựng kệ / thêm hộp nuôi →' : 'Xem sơ đồ hộp →'}
                        </a>
                      </>
                    ) : undefined
                  }
                  error={
                    overBoxes ? (
                      <>
                        Vượt quá {freeBoxes} hộp trống của trại.{' '}
                        <a className="op-link" href="/operator/boxes">Xem sơ đồ hộp →</a>
                      </>
                    ) : undefined
                  }
                >
                  <NumberInput
                    unit="con"
                    max={100000}
                    placeholder="ví dụ 200"
                    value={f.plannedQuantity}
                    onChange={(v) => set('plannedQuantity', v)}
                  />
                </Field>

                <Field
                  label="Khối lượng trung bình"
                  required
                  error={weightTooLow ? 'Khối lượng trung bình phải từ 50 g trở lên' : undefined}
                >
                  <NumberInput
                    unit="g"
                    max={5000}
                    placeholder="ví dụ 250"
                    value={f.expectedAvgWeightG}
                    onChange={(v) => set('expectedAvgWeightG', v)}
                  />
                </Field>
              </div>

              <div className="op-form__row">
                <Field
                  label="Ngày nhận cua dự kiến"
                  required
                  hint={!receiptDateInvalid ? 'Định dạng dd/mm/yyyy, sau hôm nay' : undefined}
                  error={receiptDateInvalid ? 'Ngày nhận cua phải sau hôm nay' : undefined}
                >
                  <DateInput
                    min={tomorrow}
                    value={f.expectedReceiptDate}
                    onChange={handleReceiptDateChange}
                    aria-label="Ngày nhận cua dự kiến"
                  />
                </Field>

                {f.hasHolding && (
                  <Field label="Số ngày nuôi" required hint="Số ngày nuôi: mặc định 30">
                    <NumberInput
                      unit="ngày"
                      max={365}
                      placeholder="30"
                      value={f.holdingDays}
                      onChange={(v) => set('holdingDays', v)}
                    />
                  </Field>
                )}
              </div>

              <Field label="Bán kính giao tối đa" required hint={radiusError(f.deliveryRadiusKm) ? undefined : radiusHint} error={radiusError(f.deliveryRadiusKm)}>
                <NumberInput unit="km" max={1000} placeholder={String(DEFAULT_DELIVERY_KM)} value={f.deliveryRadiusKm} onChange={(v) => set('deliveryRadiusKm', v)} />
              </Field>

              <OpMore label={moreLabel}>
                <div className="op-form__row">
                  <Field label="Số ngày bán">
                    <NumberInput unit="ngày" max={180} value={f.saleDays} onChange={(v) => set('saleDays', v)} />
                  </Field>
                  {f.hasHolding && (
                    <Field label="Hạn thả bù" hint="Tính từ ngày thả đầu tiên">
                      <NumberInput unit="ngày" max={365} value={f.restockCutoffDays} onChange={(v) => set('restockCutoffDays', v)} />
                    </Field>
                  )}
                </div>
                <div className="op-form__row">
                  <Field label="Hạng dự kiến">
                    <Input value={f.expectedGrade} maxLength={50} onChange={(e) => set('expectedGrade', e.target.value)} placeholder="Đặc cấp, Cấp 1" />
                  </Field>
                  <Field label="Nơi xuất hàng">
                    <Select value={f.dispatchSiteId} onChange={(e) => set('dispatchSiteId', e.target.value)}>
                      <option value="">Trại mặc định</option>
                      {dispatchSites.map((s) => <option key={s.siteId} value={s.siteId} disabled={s.latitude === null}>{s.name}{s.latitude === null ? ' (chưa có toạ độ)' : ''}</option>)}
                    </Select>
                  </Field>
                  <Field label="Cơ sở quyết toán">
                    <Select value={f.settlementBasis} onChange={(e) => set('settlementBasis', e.target.value)}>
                      <option value="StandardCost">Theo Chi phí chuẩn</option>
                      <option value="ActualCost">Theo chi phí thực tế</option>
                    </Select>
                  </Field>
                </div>
                {sites.isSuccess && !dispatchSites.some((site) => site.latitude != null && site.longitude != null) && (
                  <OpNote tone="info">
                    <a className="op-link" href="/dang-ky-ho-nuoi#vi-tri-trai-chinh">Xác nhận vị trí trại chính</a>
                    {' '}để tính khoảng cách giao hàng cho lô.
                  </OpNote>
                )}
              </OpMore>
            </div>
          </OpPanel>
        ) : (
          <>
            <OpPanel
              title="Giá bán"
              subtitle="Chọn quy cách sẽ bán rồi điền giá, khối lượng mỗi con và số con."
              lead={<span className="bf-required-note">Các trường có <b className="op-danger">*</b> là bắt buộc.</span>}
            >
              <BatchOffersEditor crabType={f.crabType} value={f.offers} onChange={(next) => set('offers', next)} expectedWeightG={f.expectedAvgWeightG} />
              <div className="op-form__row">
                <Field label="Giá sàn mỗi kg" required hint="Không cao hơn giá chào thấp nhất">
                  <MoneyInput value={f.floorPricePerKg} onChange={(v) => set('floorPricePerKg', v)} />
                </Field>
                <div className="op-field">
                  <label className="op-label" htmlFor="bf-offtake-buyer">Bên cam kết thu mua <b className="op-danger">*</b></label>
                  <div className="bf-select-add">
                    <Select id="bf-offtake-buyer" value={f.offtakeBuyerPartyId} onChange={(e) => set('offtakeBuyerPartyId', e.target.value)}>
                      <option value="">Chọn đối tác</option>
                      {batch?.offtakeBuyer && !(buyers.data ?? []).some((p) => p.partyId === batch.offtakeBuyer?.partyId) && !createdBuyers.some((p) => p.partyId === batch.offtakeBuyer?.partyId) && (
                        <option value={batch.offtakeBuyer.partyId}>{batch.offtakeBuyer.legalName}</option>
                      )}
                      {createdBuyers.filter((c) => !(buyers.data ?? []).some((p) => p.partyId === c.partyId)).map((c) => (
                        <option key={c.partyId} value={c.partyId}>{c.legalName}</option>
                      ))}
                      {(buyers.data ?? []).map((p) => <option key={p.partyId} value={p.partyId}>{p.legalName}</option>)}
                    </Select>
                    <OpBtn type="button" variant="ghost" onClick={() => setAddingBuyer(true)} aria-label="Thêm đối tác thu mua" title="Thêm bên cam kết thu mua">
                      <Plus size={16} /> Thêm
                    </OpBtn>
                  </div>
                </div>
              </div>
              {buyers.data?.length === 0 && createdBuyers.length === 0 && (
                <OpNote tone="info">Chưa có bên cam kết thu mua nào. Bấm nút <b>+ Thêm</b> ở trên để tạo và chọn ngay.</OpNote>
              )}
            </OpPanel>

            <OpPanel title="Vốn và thù lao" subtitle="Vốn mục tiêu tính ở bước chi phí. Hạn gọi vốn do Admin đặt khi duyệt.">
              <div className="op-form">
                <div className="op-form__row">
                  <Field label="Vốn tối thiểu khả thi" required>
                    <MoneyInput value={f.minViableCapital} onChange={(v) => set('minViableCapital', v)} />
                  </Field>
                  <Field label="Tỷ lệ cọc tối thiểu" required hint="Cọc đặt trước / số con được góp">
                    <DecimalInput unit="%" value={f.minPreorderRatioPct} onChange={(v) => set('minPreorderRatioPct', v)} />
                  </Field>
                  <Field label="Ngưỡng tỷ lệ sống" required>
                    <DecimalInput unit="%" value={f.survivalThresholdPct} onChange={(v) => set('survivalThresholdPct', v)} />
                  </Field>
                  <Field label="Thù lao khi đạt ngưỡng" required>
                    <DecimalInput unit="%" value={f.baseRemunerationPct} onChange={(v) => set('baseRemunerationPct', v)} />
                  </Field>
                </div>
                <Field label="Căn cứ của vốn tối thiểu" required>
                  <TextArea rows={2} maxLength={300} value={f.minViableBasis} onChange={(e) => set('minViableBasis', e.target.value)} placeholder="Đủ nuôi 120 con, quy mô nhỏ nhất còn bù được chi phí cố định" />
                </Field>
                <OpMore label={customTiers ? 'Bậc thù lao tự khai' : `Bậc thù lao: dưới ngưỡng ${half(base) ?? '…'}%, đạt ngưỡng ${base ?? '…'}%`} defaultOpen={customTiers}>
                  {!customTiers ? (
                    <div className="op-inline">
                      <OpBtn type="button" variant="ghost" sm onClick={() => {
                        setCustomTiers(true)
                        if (tiers.length === 0) setTiers([{ id: tierId++, from: 0, to: threshold, rate: half(base) }, { id: tierId++, from: threshold, to: 100, rate: base }])
                      }}>Tự khai các bậc</OpBtn>
                    </div>
                  ) : (
                    <>
                      {tiers.map((t, index) => (
                        <div key={t.id} className="op-subform">
                          <Field label={`Bậc ${index + 1}: sống từ`}><DecimalInput sm unit="%" value={t.from} onChange={(v) => patchTier(t.id, { from: v })} /></Field>
                          <Field label="Đến dưới"><DecimalInput sm unit="%" value={t.to} onChange={(v) => patchTier(t.id, { to: v })} /></Field>
                          <Field label="Thù lao"><DecimalInput sm unit="%" value={t.rate} onChange={(v) => patchTier(t.id, { rate: v })} /></Field>
                          <OpBtn type="button" variant="ghost" sm disabled={tiers.length <= 1} onClick={() => setTiers((old) => old.filter((x) => x.id !== t.id))} aria-label={`Xoá bậc ${index + 1}`}><Trash2 size={14} /></OpBtn>
                        </div>
                      ))}
                      <div className="op-inline">
                        <OpBtn type="button" variant="ghost" sm onClick={() => setTiers((old) => [...old, { id: tierId++, from: old[old.length - 1]?.to ?? 0, to: 100, rate: base }])}><Plus size={15} /> Thêm bậc</OpBtn>
                        <OpBtn type="button" variant="ghost" sm onClick={() => setCustomTiers(false)}>Dùng bậc mặc định</OpBtn>
                      </div>
                    </>
                  )}
                </OpMore>
              </div>
            </OpPanel>
          </>
        )}

        {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}

        <div className="bf-sticky" role="region" aria-label="Thanh hành động">
          <div className="bf-sticky__meta">
            {missingSummaryText && (
              <span className={`bf-sticky__missing ${hasHardError ? 'is-error' : ''}`}>
                {missingSummaryText}
              </span>
            )}
            {savedAt && (
              <span className="bf-sticky__saved">
                <Clock size={12} aria-hidden="true" />
                Đã lưu nháp lúc {savedAt}
              </span>
            )}
          </div>
          <div className="bf-sticky__actions">
            {part === 'gia' && (
              <OpBtn type="button" variant="ghost" onClick={() => onPart('lo')}>
                <ArrowLeft size={16} /> Quay lại
              </OpBtn>
            )}
            <OpBtn type="button" variant="ghost" onClick={saveDraftNow}>
              <Save size={15} /> Lưu nháp
            </OpBtn>
            {part === 'lo' ? (
              <OpBtn type="submit" disabled={lotInvalid}>
                Tiếp tục <ArrowRight size={16} />
              </OpBtn>
            ) : (
              <OpBtn type="submit" disabled={priceInvalid || save.isPending}>
                {save.isPending ? 'Đang lưu…' : 'Tiếp tục'} {!save.isPending && <ArrowRight size={16} />}
              </OpBtn>
            )}
          </div>
        </div>
      </form>
      {addingBuyer && (
        <QuickAddPartnerDialog
          endpoint="/api/parties/external"
          roleType="OfftakeBuyer"
          onClose={() => setAddingBuyer(false)}
          onCreated={(party) => {
            setCreatedBuyers((old) => (old.some((p) => p.partyId === party.partyId) ? old : [...old, party]))
            set('offtakeBuyerPartyId', String(party.partyId))
          }}
        />
      )}

      <OpAside className="bf-summary">
        <div className="bf-summary__head">
          <span className="bf-summary__eyebrow">Tóm tắt lô</span>
          <b className="bf-summary__title">{f.title.trim() || 'Chưa đặt tên Lô'}</b>
          <span className="bf-summary__sub">{label('crabType', f.crabType)}</span>
        </div>

        <OpDl items={[
          {
            label: 'Hình thức',
            value: f.hasHolding ? `Có lưu nuôi${f.holdingDays ? ` (${f.holdingDays} ngày)` : ''}` : 'Không lưu nuôi',
          },
          {
            label: 'Số con',
            value: f.plannedQuantity ? `${new Intl.NumberFormat('vi-VN').format(f.plannedQuantity)} con` : '—',
          },
          {
            label: 'Hộp sẽ chiếm',
            value: !f.hasHolding ? (
              <span className="bf-summary__val-muted">Không dùng hộp</span>
            ) : f.plannedQuantity ? (
              <span className={overBoxes ? 'bf-summary__val-danger' : 'bf-summary__val-ok'}>
                {new Intl.NumberFormat('vi-VN').format(f.plannedQuantity)}
                {freeBoxes !== null ? ` / ${new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp` : ' hộp'}
              </span>
            ) : freeBoxes !== null ? (
              <span className="bf-summary__val-muted">0 / {new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp</span>
            ) : '—',
          },
          {
            label: 'Khối lượng dự kiến',
            value: f.expectedAvgWeightG
              ? `${new Intl.NumberFormat('vi-VN').format(f.expectedAvgWeightG)} g/con${estimatedTotalKg !== null ? ` (~${new Intl.NumberFormat('vi-VN').format(estimatedTotalKg)} kg)` : ''}`
              : '—',
          },
          {
            label: 'Ngày nhận cua',
            value: f.expectedReceiptDate ? isoToDmy(f.expectedReceiptDate) : '—',
          },
          {
            label: 'Thu hoạch dự kiến',
            value: !f.hasHolding
              ? (f.expectedReceiptDate ? isoToDmy(f.expectedReceiptDate) : '—')
              : (expectedHarvestIso ? isoToDmy(expectedHarvestIso) : '—'),
          },
          {
            label: 'Bán kính giao',
            value: f.deliveryRadiusKm ? `${f.deliveryRadiusKm} km` : '—',
          },
        ]} />

        <div className="bf-summary__divider" />

        <OpDl items={[
          ...(part === 'gia' || selectedSpecCount > 0 ? [{
            label: 'Quy cách chào bán',
            value: selectedSpecCount > 0 ? `${selectedSpecCount} quy cách · ${offeredCount} con` : '—',
          }] : []),
          ...(f.floorPricePerKg ? [{
            label: 'Giá sàn / kg',
            value: formatVnd(f.floorPricePerKg),
          }] : []),
          {
            label: 'Chi phí chuẩn mỗi con',
            value: batch?.costPlan
              ? formatVnd(batch.costPlan.costPerCrab)
              : <span className="bf-summary__val-muted">Tính ở bước 3</span>,
          },
          {
            label: 'Vốn mục tiêu',
            value: batch?.costPlan
              ? formatVnd(batch.targetCapital)
              : <span className="bf-summary__val-muted">Tính ở bước 3</span>,
            total: true,
          },
        ]} />
      </OpAside>
    </div>
  )
}
