/* Soạn Lô P theo thứ tự nhân quả 9 mắt xích (Bước 1: Kế hoạch & Chi phí 1→6; Bước 2: Giá bán & Chia lãi 7→9).
   Quản lý state thống nhất (bao gồm bảng dự toán chi phí), tự lưu nháp localStorage sau 600ms,
   và nối tuần tự POST/PUT /api/batches + PUT /api/batches/{code}/cost-plan khi chuyển sang Bước 3 (Hợp đồng & Gửi duyệt). */
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, Clock, Plus, Save } from '../../shared/ui/icons'
import type {
  BatchRequest,
  BatchResponse,
  CostPlanRequest,
  PartyResponse,
  PartySiteResponse,
  PartySummaryResponse,
  SpecResponse,
} from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import { DEFAULT_DELIVERY_KM, radiusError, radiusHint } from '../../shared/lib/delivery'
import QuickAddPartnerDialog from '../../shared/party/QuickAddPartnerDialog'
import {
  DecimalInput, Field, Input, MoneyInput, NumberInput, OpAside, OpBtn, OpDl, OpNote, OpPanel, Select, TextArea,
  errorMessage, formatVnd, label, toast, useGet,
} from '../../shared/ui/console'
import BatchOffersEditor, { offersToRequest, validateOffers, type OfferDrafts } from './BatchOffersEditor'
import CostPlanEditor, {
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './CostPlanEditor'
import { todayIso, type FarmBoxPage } from './opA'
import { computeMinViableFromPct, rasCycleBounds } from './rasBatchModel'

export type TermsPart = 'ke-hoach' | 'gia-ban'

const CRAB_TYPES = ['FatteningMudCrab', 'RoeCrab', 'YoungFemaleCrab', 'OilRoeCrab']
const MIN_CAPITAL_CHIPS = [70, 80, 90, 100]
const FLOOR_PCT_CHIPS = [80, 85, 90, 100]
const RADIUS_CHIPS = [50, 100, 150, 200]
const PREORDER_CHIPS = [20, 30, 50]

function currentMonthVn(): number {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(todayIso())
  return m ? Number(m[2]) : new Date().getMonth() + 1
}

function defaultBatchTitle(crabType: string): string {
  return `${label('crabType', crabType)} — đợt tháng ${currentMonthVn()}`
}

function nowTimeVn(): string {
  return new Intl.DateTimeFormat('vi-VN', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    timeZone: 'Asia/Ho_Chi_Minh',
  }).format(new Date())
}

const halfRate = (rate: number | null) => (rate === null ? null : Math.round(rate * 50) / 100)

type FormState = {
  dispatchSiteId: string
  crabType: string
  title: string
  plannedQuantity: number | null
  holdingDays: number | null
  sourcingLeadDays: number | null
  costPlan: RasCostPlanDraft
  minCapitalPct: number | null
  minViableBasis: string
  offers: OfferDrafts
  offtakeBuyerPartyId: string
  floorPricePct: number | null
  floorPricePerKg: number | null
  deliveryRadiusKm: number | null
  saleDays: number | null
  minPreorderRatioPct: number | null
  survivalThresholdPct: number | null
  baseRemunerationPct: number | null
}

type StoredDraft = {
  form: FormState
  titleTouched: boolean
  basisTouched: boolean
  floorManual: boolean
  savedAt: string
}

const draftKeyFor = (batch: BatchResponse | null) =>
  batch ? `crabshare:batch-ras-draft:${batch.batchCode}` : 'crabshare:batch-ras-draft:new'

function readLocalDraft(key: string): StoredDraft | null {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<StoredDraft>
    if (!parsed || typeof parsed !== 'object' || !parsed.form || !parsed.form.costPlan) return null
    return {
      form: parsed.form as FormState,
      titleTouched: Boolean(parsed.titleTouched),
      basisTouched: Boolean(parsed.basisTouched),
      floorManual: Boolean(parsed.floorManual),
      savedAt: typeof parsed.savedAt === 'string' ? parsed.savedAt : '',
    }
  } catch {
    return null
  }
}

function initial(b: BatchResponse | null): FormState {
  const crabType = b?.crabType ?? 'FatteningMudCrab'
  const bounds = rasCycleBounds(crabType)
  const offers: OfferDrafts = {}
  b?.offers.forEach((o) => {
    offers[o.specCode] = { pricePerKg: o.pricePerKg }
  })

  const costPlan = initialCostPlanDraft(b)
  const derivedMinCapitalPct = (() => {
    if (!b || !b.targetCapital || b.targetCapital <= 0 || !b.minViableCapital) return 80
    const raw = Math.round((b.minViableCapital / b.targetCapital) * 100)
    return Math.max(50, Math.min(100, raw))
  })()

  const minOffer = b && b.offers.length > 0 ? Math.min(...b.offers.map((o) => o.pricePerKg)) : null
  const derivedFloorPct =
    b?.floorPricePerKg && minOffer && minOffer > 0
      ? Math.max(1, Math.min(100, Math.round((b.floorPricePerKg / minOffer) * 100)))
      : 85

  return {
    dispatchSiteId: b?.dispatchSite ? String(b.dispatchSite.siteId) : '',
    crabType,
    title: b?.title ?? defaultBatchTitle(crabType),
    plannedQuantity: b?.plannedQuantity ?? null,
    holdingDays: b?.holdingDays ?? bounds.defaultDays,
    sourcingLeadDays: b?.sourcingLeadDays ?? 3,
    costPlan,
    minCapitalPct: derivedMinCapitalPct,
    minViableBasis: b?.minViableBasis ?? '',
    offers,
    offtakeBuyerPartyId: b?.offtakeBuyer ? String(b.offtakeBuyer.partyId) : '',
    floorPricePct: derivedFloorPct,
    floorPricePerKg: b?.floorPricePerKg ?? null,
    deliveryRadiusKm: b?.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
    saleDays: b?.saleDays ?? 14,
    minPreorderRatioPct: b ? (b.minPreorderRatioPct ?? 30) : 30,
    survivalThresholdPct: b?.survivalThresholdPct ?? 85,
    baseRemunerationPct: b?.baseRemunerationPct ?? 20,
  }
}

export default function BatchTermsForm({
  batch,
  part,
  onPart,
  onSaved,
  onStep1ReadyChange,
}: {
  batch: BatchResponse | null
  part: TermsPart
  onPart: (next: TermsPart) => void
  onSaved: (saved: BatchResponse) => void
  onStep1ReadyChange?: (ready: boolean) => void
}) {
  const queryClient = useQueryClient()
  const storageKey = draftKeyFor(batch)
  const restored = useRef<StoredDraft | null>(batch ? null : readLocalDraft(storageKey))
  const createdCodeRef = useRef<string | null>(batch?.batchCode ?? null)

  const [f, setF] = useState<FormState>(() => {
    const base = initial(batch)
    if (!batch && restored.current) {
      return { ...base, ...restored.current.form, costPlan: { ...base.costPlan, ...restored.current.form.costPlan } }
    }
    return base
  })
  const [titleTouched, setTitleTouched] = useState<boolean>(() => Boolean(batch) || Boolean(restored.current?.titleTouched))
  const [basisTouched, setBasisTouched] = useState<boolean>(() => Boolean(batch?.minViableBasis) || Boolean(restored.current?.basisTouched))
  const [floorManual, setFloorManual] = useState<boolean>(() => Boolean(batch?.floorPricePerKg) || Boolean(restored.current?.floorManual))
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')
  const [addingBuyer, setAddingBuyer] = useState(false)
  const [createdBuyers, setCreatedBuyers] = useState<PartyResponse[]>([])

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const buyers = useGet<PartySummaryResponse[]>('/api/parties/directory', { roleType: 'OfftakeBuyer' })
  const availableBoxes = useGet<FarmBoxPage>('/api/boxes', { status: 'Available', pageSize: 1 }, { retry: false })
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType: f.crabType })

  const saveAll = useMutation<BatchResponse, unknown, { batchBody: BatchRequest; costBody: CostPlanRequest }>({
    retry: false,
    mutationFn: async ({ batchBody, costBody }) => {
      const existingCode = createdCodeRef.current ?? batch?.batchCode ?? null
      const savedBatch = existingCode
        ? (await http.put<BatchResponse>(`/api/batches/${encodeURIComponent(existingCode)}`, batchBody)).data
        : (await http.post<BatchResponse>('/api/batches', batchBody)).data
      createdCodeRef.current = savedBatch.batchCode
      const withCost = (
        await http.put<BatchResponse>(`/api/batches/${encodeURIComponent(savedBatch.batchCode)}/cost-plan`, costBody)
      ).data
      return withCost
    },
    onSuccess: (saved) => {
      try {
        window.localStorage.removeItem(storageKey)
      } catch {
        // bỏ qua
      }
      void queryClient.invalidateQueries()
      toast(batch ? 'Đã lưu kế hoạch và dự toán chi phí.' : 'Đã tạo Lô nháp và lưu dự toán chi phí.')
      onSaved(saved)
    },
  })

  const set = <K extends keyof FormState>(key: K, value: FormState[K]) => setF((old) => ({ ...old, [key]: value }))

  // Tự động lưu nháp vào localStorage sau 600ms ngừng gõ.
  const didMount = useRef(false)
  useEffect(() => {
    if (!didMount.current) {
      didMount.current = true
      return
    }
    const timer = window.setTimeout(() => {
      const time = nowTimeVn()
      try {
        window.localStorage.setItem(
          storageKey,
          JSON.stringify({ form: f, titleTouched, basisTouched, floorManual, savedAt: time }),
        )
        setSavedAt(time)
      } catch {
        // bỏ qua nếu trình duyệt chặn localStorage
      }
    }, 600)
    return () => window.clearTimeout(timer)
  }, [f, titleTouched, basisTouched, floorManual, storageKey])

  const saveDraftNow = () => {
    const time = nowTimeVn()
    try {
      window.localStorage.setItem(
        storageKey,
        JSON.stringify({ form: f, titleTouched, basisTouched, floorManual, savedAt: time }),
      )
      setSavedAt(time)
      toast(`Đã lưu nháp lúc ${time}`)
    } catch {
      toast('Không lưu được bản nháp trên trình duyệt này.', 'danger')
    }
  }

  // Mắt xích 1 → 6: tính toán sống cho Bước 1
  const dispatchSites = (sites.data ?? []).filter((s) => s.status === 'Active' && (s.siteType === 'Farm' || s.siteType === 'Warehouse'))
  const freeBoxes = availableBoxes.data?.total ?? null
  const overBoxes = freeBoxes !== null && f.plannedQuantity !== null && f.plannedQuantity > freeBoxes
  const bounds = rasCycleBounds(f.crabType)
  const holdingInvalid = f.holdingDays !== null && (f.holdingDays < bounds.minDays || f.holdingDays > bounds.maxDays)
  const leadDaysInvalid = f.sourcingLeadDays !== null && (f.sourcingLeadDays < 1 || f.sourcingLeadDays > 14)

  const costMetrics = computeCostPlanMetrics(f.costPlan, f.plannedQuantity)
  const minCapitalPctInvalid = f.minCapitalPct !== null && (f.minCapitalPct < 50 || f.minCapitalPct > 100)
  const minViable = computeMinViableFromPct(
    f.plannedQuantity ?? 0,
    costMetrics.costPerCrab,
    f.minCapitalPct ?? 0,
  )
  const effectiveMinViableBasis = basisTouched ? f.minViableBasis : (minViable.autoBasis || f.minViableBasis)

  // Mắt xích 7 → 9: tính toán sống cho Bước 2
  const offersReq = offersToRequest(f.offers)
  const offerCheck = validateOffers(f.offers, specs.data)
  const selectedSpecCount = Object.keys(f.offers).length
  const pricedValues = Object.values(f.offers)
    .map((o) => o.pricePerKg)
    .filter((v): v is number => v !== null && v > 0)
  const minOfferPrice = pricedValues.length > 0 ? Math.min(...pricedValues) : null

  // Đồng bộ giá sàn theo % khi chưa nhập tay hoặc khi giá sàn hiện tại vượt minOfferPrice (Poka-Yoke BR-045).
  useEffect(() => {
    if (minOfferPrice === null) return
    setF((old) => {
      if (!floorManual && old.floorPricePct !== null && old.floorPricePct > 0) {
        const computed = Math.min(minOfferPrice, Math.round((minOfferPrice * old.floorPricePct) / 100 / 1000) * 1000)
        if (old.floorPricePerKg !== computed) {
          return { ...old, floorPricePerKg: computed }
        }
      } else if (old.floorPricePerKg !== null && old.floorPricePerKg > minOfferPrice) {
        return {
          ...old,
          floorPricePerKg: minOfferPrice,
          floorPricePct: 100,
        }
      }
      return old
    })
  }, [minOfferPrice, floorManual])

  const survivalInvalid =
    f.survivalThresholdPct !== null && (f.survivalThresholdPct < 60 || f.survivalThresholdPct > 95)
  const remunInvalid =
    f.baseRemunerationPct !== null && (f.baseRemunerationPct < 5 || f.baseRemunerationPct > 40)
  const preorderInvalid =
    f.minPreorderRatioPct !== null && (f.minPreorderRatioPct < 0 || f.minPreorderRatioPct > 100)
  const floorOverOffer =
    f.floorPricePerKg !== null && minOfferPrice !== null && f.floorPricePerKg > minOfferPrice

  // Kiểm tra thiếu / lỗi Bước 1
  const missingStep1: string[] = []
  const errorsStep1: string[] = []
  if (!f.title.trim()) missingStep1.push('Tên Lô')
  if (!f.plannedQuantity || f.plannedQuantity <= 0) missingStep1.push('Số hộp đưa vào nuôi')
  if (overBoxes) errorsStep1.push(`Số hộp vượt quá ${freeBoxes} hộp trống`)
  if (!f.holdingDays) missingStep1.push('Số ngày nuôi')
  else if (holdingInvalid) errorsStep1.push(`Số ngày nuôi phải từ ${bounds.minDays} đến ${bounds.maxDays} ngày`)
  if (!f.sourcingLeadDays) missingStep1.push('Thời gian chuẩn bị bắt giống')
  else if (leadDaysInvalid) errorsStep1.push('Thời gian chuẩn bị bắt giống phải từ 1 đến 14 ngày')
  missingStep1.push(...costMetrics.missing)
  errorsStep1.push(...costMetrics.errors)
  if (f.minCapitalPct === null) missingStep1.push('Tỷ lệ vốn tối thiểu mở Lô')
  else if (minCapitalPctInvalid) errorsStep1.push('Tỷ lệ vốn tối thiểu phải từ 50% đến 100%')
  if (!effectiveMinViableBasis.trim() && minViable.minViableCapital > 0) missingStep1.push('Căn cứ vốn tối thiểu')

  const step1Invalid = missingStep1.length > 0 || errorsStep1.length > 0

  useEffect(() => {
    onStep1ReadyChange?.(!step1Invalid)
  }, [step1Invalid, onStep1ReadyChange])

  // Kiểm tra thiếu / lỗi Bước 2
  const missingStep2: string[] = [...offerCheck.missing]
  const errorsStep2: string[] = [...offerCheck.errors]
  if (!f.offtakeBuyerPartyId) missingStep2.push('Bên cam kết thu mua')
  if (!f.floorPricePerKg || f.floorPricePerKg <= 0) missingStep2.push('Giá sàn thu mua cuối vụ')
  else if (floorOverOffer) errorsStep2.push(`Giá sàn không được cao hơn ${formatVnd(minOfferPrice!)}`)
  if (!f.deliveryRadiusKm) missingStep2.push('Bán kính giao')
  else if (radiusError(f.deliveryRadiusKm)) errorsStep2.push(radiusError(f.deliveryRadiusKm)!)
  if (!f.saleDays || f.saleDays <= 0) missingStep2.push('Số ngày bán')
  if (f.minPreorderRatioPct === null) missingStep2.push('Tỷ lệ đặt mua trước tối thiểu')
  else if (preorderInvalid) errorsStep2.push('Tỷ lệ đặt mua trước phải từ 0% đến 100%')
  if (f.survivalThresholdPct === null) missingStep2.push('Tỷ lệ cua sống cam kết')
  else if (survivalInvalid) errorsStep2.push('Tỷ lệ cua sống cam kết phải từ 60% đến 95%')
  if (f.baseRemunerationPct === null) missingStep2.push('Thù lao công nuôi')
  else if (remunInvalid) errorsStep2.push('Thù lao công nuôi phải từ 5% đến 40%')

  const step2Invalid = missingStep2.length > 0 || errorsStep2.length > 0

  const missingSummaryText = (() => {
    const errs = part === 'ke-hoach' ? errorsStep1 : errorsStep2
    const miss = part === 'ke-hoach' ? missingStep1 : missingStep2
    if (errs.length > 0 && miss.length > 0) return `${errs[0]} · Còn thiếu: ${miss.join(', ')}`
    if (errs.length > 0) return errs.join(' · ')
    if (miss.length > 0) return `Còn thiếu: ${miss.join(', ')}`
    return ''
  })()
  const hasHardError = (part === 'ke-hoach' ? errorsStep1 : errorsStep2).length > 0

  const handleCrabTypeChange = (nextCrabType: string) => {
    const nextBounds = rasCycleBounds(nextCrabType)
    setFloorManual(false)
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      holdingDays: nextBounds.defaultDays,
      title: titleTouched ? old.title : defaultBatchTitle(nextCrabType),
      offers: {},
      floorPricePerKg: null,
      floorPricePct: 85,
    }))
  }

  const handleFloorChip = (pct: number) => {
    setFloorManual(false)
    const computed =
      minOfferPrice !== null
        ? Math.min(minOfferPrice, Math.round((minOfferPrice * pct) / 100 / 1000) * 1000)
        : null
    setF((old) => ({ ...old, floorPricePct: pct, floorPricePerKg: computed }))
  }

  const handleFloorVndChange = (val: number | null) => {
    setFloorManual(true)
    const clamped = val !== null && minOfferPrice !== null && val > minOfferPrice ? minOfferPrice : val
    const derivedPct =
      clamped !== null && minOfferPrice && minOfferPrice > 0
        ? Math.max(1, Math.min(100, Math.round((clamped / minOfferPrice) * 100)))
        : null
    setF((old) => ({ ...old, floorPricePerKg: clamped, floorPricePct: derivedPct }))
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (part === 'ke-hoach') {
      if (!step1Invalid) onPart('gia-ban')
      return
    }
    if (step1Invalid) {
      onPart('ke-hoach')
      return
    }
    if (step2Invalid || !offersReq || !f.plannedQuantity) return

    const batchBody: BatchRequest = {
      title: f.title.trim(),
      crabType: f.crabType,
      plannedQuantity: f.plannedQuantity,
      hasHolding: true,
      holdingDays: f.holdingDays,
      restockCutoffDays: f.holdingDays ? Math.max(1, Math.floor(f.holdingDays / 2)) : 15,
      sourcingLeadDays: f.sourcingLeadDays ?? 3,
      expectedAvgWeightG: null,
      expectedGrade: null,
      expectedReceiptDate: null,
      saleDays: f.saleDays ?? 14,
      deliveryRadiusKm: f.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
      dispatchSiteId: f.dispatchSiteId ? Number(f.dispatchSiteId) : (dispatchSites.length === 1 ? dispatchSites[0].siteId : null),
      minViableCapital: minViable.minViableCapital,
      minViableBasis: effectiveMinViableBasis.trim(),
      survivalThresholdPct: f.survivalThresholdPct,
      minPreorderRatioPct: f.minPreorderRatioPct,
      baseRemunerationPct: f.baseRemunerationPct,
      remunerationTiers: [],
      floorPricePerKg: f.floorPricePerKg ?? 0,
      offtakeBuyerPartyId: Number(f.offtakeBuyerPartyId),
      settlementBasis: 'StandardCost',
      offers: offersReq,
    }
    const costBody = costPlanDraftToRequest(f.costPlan, f.plannedQuantity)
    saveAll.mutate({ batchBody, costBody })
  }

  return (
    <div className="bf-layout">
      <form className="bf-main" onSubmit={submit} noValidate>
        {part === 'ke-hoach' ? (
          <>
            {/* Khối 1: Quy mô nuôi RAS (Mắt xích 1 → 4) */}
            <OpPanel
              title="Quy mô nuôi RAS"
              lead={<span className="bf-required-note">Các trường có <b className="op-danger">*</b> là bắt buộc.</span>}
            >
              <div className="op-form">
                {/* Mắt xích 1: Trại nuôi */}
                {dispatchSites.length >= 2 ? (
                  <Field label="Trại nuôi" required>
                    <Select value={f.dispatchSiteId} onChange={(e) => set('dispatchSiteId', e.target.value)}>
                      <option value="">Trại chính mặc định</option>
                      {dispatchSites.map((s) => (
                        <option key={s.siteId} value={s.siteId} disabled={s.latitude === null}>
                          {s.name}{s.latitude === null ? ' (chưa có toạ độ)' : ''}
                        </option>
                      ))}
                    </Select>
                  </Field>
                ) : (
                  <div className="bf-site-badge">
                    <span>
                      <b>{dispatchSites[0]?.name ? `Trại chính (${dispatchSites[0].name})` : 'Trại chính'}</b>
                      {' · '}
                      {freeBoxes !== null ? (
                        <>đang trống <b>{new Intl.NumberFormat('vi-VN').format(freeBoxes)}</b> hộp</>
                      ) : (
                        'đang kiểm tra số hộp trống…'
                      )}
                    </span>
                    <a className="op-link" href={freeBoxes === 0 ? '/operator/boxes?wizard=1' : '/operator/boxes'}>
                      {freeBoxes === 0 ? 'Dựng kệ / thêm hộp →' : 'Xem sơ đồ hộp →'}
                    </a>
                  </div>
                )}

                {sites.isSuccess && !dispatchSites.some((site) => site.latitude != null && site.longitude != null) && (
                  <OpNote tone="info">
                    <a className="op-link" href="/dang-ky-ho-nuoi#vi-tri-trai-chinh">Xác nhận vị trí trại chính</a>
                    {' '}để tính khoảng cách giao hàng cho Lô.
                  </OpNote>
                )}

                {/* Mắt xích 2: Loại cua nuôi (trước Tên Lô) */}
                <Field label="Loại cua nuôi" required hint={`Chu kỳ RAS chuẩn: mặc định ${bounds.defaultDays} ngày (khung ${bounds.minDays}–${bounds.maxDays} ngày).`}>
                  <Select value={f.crabType} onChange={(e) => handleCrabTypeChange(e.target.value)}>
                    {CRAB_TYPES.map((c) => (
                      <option key={c} value={c}>{label('crabType', c)}</option>
                    ))}
                  </Select>
                </Field>

                {/* Mắt xích 3: Tên Lô */}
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

                {/* Mắt xích 4: Quy mô & Thời gian */}
                <div className="op-form__row">
                  <Field
                    label="Số hộp đưa vào nuôi"
                    required
                    hint={
                      freeBoxes !== null && !overBoxes ? (
                        <>Mỗi con 1 hộp RAS · còn <b>{new Intl.NumberFormat('vi-VN').format(freeBoxes)}</b> hộp trống</>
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
                      placeholder="ví dụ 40"
                      value={f.plannedQuantity}
                      onChange={(v) => set('plannedQuantity', v)}
                    />
                  </Field>

                  <Field
                    label="Số ngày nuôi"
                    required
                    hint={!holdingInvalid ? `Khung sinh học ${bounds.minDays}–${bounds.maxDays} ngày` : undefined}
                    error={holdingInvalid ? `Số ngày nuôi phải từ ${bounds.minDays} đến ${bounds.maxDays} ngày` : undefined}
                  >
                    <NumberInput
                      unit="ngày"
                      max={bounds.maxDays}
                      placeholder={String(bounds.defaultDays)}
                      value={f.holdingDays}
                      onChange={(v) => set('holdingDays', v)}
                    />
                  </Field>
                </div>

                <Field
                  label="Thời gian chuẩn bị bắt giống sau chốt vốn"
                  required
                  hint={!leadDaysInvalid ? 'Mặc định 3 ngày (1–14 ngày). Hệ thống tự cộng vào Hạn gọi vốn khi Admin duyệt để ra Ngày nhận cua dự kiến.' : undefined}
                  error={leadDaysInvalid ? 'Thời gian chuẩn bị bắt giống phải từ 1 đến 14 ngày' : undefined}
                >
                  <NumberInput
                    unit="ngày"
                    max={14}
                    placeholder="3"
                    value={f.sourcingLeadDays}
                    onChange={(v) => set('sourcingLeadDays', v)}
                  />
                </Field>
              </div>
            </OpPanel>

            {/* Khối 2: Bảng Dự toán Chi phí trực tiếp của Lô (Mắt xích 5a → 5c) */}
            <CostPlanEditor
              plannedQuantity={f.plannedQuantity}
              holdingDays={f.holdingDays}
              value={f.costPlan}
              onChange={(next) => set('costPlan', next)}
              metrics={costMetrics}
            />

            {/* Khối 3: Điều kiện Vốn mở vụ (Mắt xích 6) */}
            <OpPanel
              title="Điều kiện Vốn mở vụ"
              subtitle="Chọn tỷ lệ tối thiểu trên Tổng Vốn mục tiêu để Lô đủ điều kiện khởi chạy."
            >
              <div className="op-form">
                <Field
                  label="Tỷ lệ vốn tối thiểu mở Lô (% Vốn mục tiêu)"
                  required
                  error={minCapitalPctInvalid ? 'Tỷ lệ vốn tối thiểu phải từ 50% đến 100%' : undefined}
                >
                  <div className="bf-chips-row">
                    <div className="bf-chips" role="group" aria-label="Chọn tỷ lệ vốn tối thiểu mở Lô">
                      {MIN_CAPITAL_CHIPS.map((pct) => (
                        <button
                          key={pct}
                          type="button"
                          className={`bf-chip${f.minCapitalPct === pct ? ' is-on' : ''}`}
                          onClick={() => set('minCapitalPct', pct)}
                        >
                          {pct}%
                        </button>
                      ))}
                    </div>
                    <div className="bf-chips-input">
                      <DecimalInput
                        sm
                        unit="%"
                        value={f.minCapitalPct}
                        onChange={(v) => set('minCapitalPct', v)}
                        aria-label="Tỷ lệ vốn tối thiểu mở Lô (%)"
                      />
                    </div>
                  </div>
                </Field>

                {minViable.minViableCapital > 0 && f.plannedQuantity ? (
                  <p className="bf-derived-note">
                    Tương đương nuôi tối thiểu{' '}
                    <b>{minViable.minViableCrabs}/{f.plannedQuantity} con</b> ={' '}
                    <b className="rd-num">{formatVnd(minViable.minViableCapital)}</b>
                    {costMetrics.targetCapital > 0 && (
                      <span className="rd-muted"> (trên Vốn mục tiêu {formatVnd(costMetrics.targetCapital)})</span>
                    )}
                  </p>
                ) : (
                  <p className="bf-derived-note rd-muted">
                    Hoàn thành Số hộp và Dự toán chi phí ở trên để tính Vốn tối thiểu mở Lô.
                  </p>
                )}

                <Field label="Căn cứ vốn tối thiểu" required>
                  <TextArea
                    rows={2}
                    maxLength={300}
                    value={effectiveMinViableBasis}
                    onChange={(e) => {
                      setBasisTouched(true)
                      set('minViableBasis', e.target.value)
                    }}
                    placeholder="Hệ thống tự điền theo tỷ lệ % đàn đã chọn"
                  />
                </Field>
              </div>
            </OpPanel>
          </>
        ) : (
          <>
            {/* Khối 1 Bước 2: Bảng giá bán sỉ theo quy cách (Mắt xích 7) */}
            <OpPanel
              title="Bảng giá bán sỉ theo quy cách"
              subtitle="Chọn các quy cách thương phẩm sẽ chào bán và nhập giá mỗi kg."
              lead={<span className="bf-required-note">Các trường có <b className="op-danger">*</b> là bắt buộc.</span>}
            >
              <BatchOffersEditor
                crabType={f.crabType}
                value={f.offers}
                onChange={(next) => set('offers', next)}
                costPerCrab={costMetrics.costPerCrab}
              />
            </OpPanel>

            {/* Khối 2 Bước 2: Bảo vệ đầu ra & Điều kiện đặt trước (Mắt xích 8) */}
            <OpPanel
              title="Bảo vệ đầu ra &amp; Điều kiện đặt trước"
              subtitle="Cam kết thu mua vét lô và giá sàn bảo vệ dòng tiền cuối vụ."
            >
              <div className="op-form">
                <div className="op-field">
                  <label className="op-label" htmlFor="bf-offtake-buyer">
                    Bên cam kết thu mua vét lô <b className="op-danger">*</b>
                  </label>
                  <div className="bf-select-add">
                    <Select
                      id="bf-offtake-buyer"
                      value={f.offtakeBuyerPartyId}
                      onChange={(e) => set('offtakeBuyerPartyId', e.target.value)}
                    >
                      <option value="">Chọn đối tác thu mua</option>
                      {batch?.offtakeBuyer &&
                        !(buyers.data ?? []).some((p) => p.partyId === batch.offtakeBuyer?.partyId) &&
                        !createdBuyers.some((p) => p.partyId === batch.offtakeBuyer?.partyId) && (
                          <option value={batch.offtakeBuyer.partyId}>{batch.offtakeBuyer.legalName}</option>
                        )}
                      {createdBuyers
                        .filter((c) => !(buyers.data ?? []).some((p) => p.partyId === c.partyId))
                        .map((c) => (
                          <option key={c.partyId} value={c.partyId}>{c.legalName}</option>
                        ))}
                      {(buyers.data ?? []).map((p) => (
                        <option key={p.partyId} value={p.partyId}>{p.legalName}</option>
                      ))}
                    </Select>
                    <OpBtn
                      type="button"
                      variant="ghost"
                      onClick={() => setAddingBuyer(true)}
                      aria-label="Thêm đối tác thu mua"
                      title="Thêm bên cam kết thu mua"
                    >
                      <Plus size={16} /> Thêm
                    </OpBtn>
                  </div>
                </div>
                {buyers.data?.length === 0 && createdBuyers.length === 0 && (
                  <OpNote tone="info">Chưa có bên cam kết thu mua nào. Bấm nút <b>+ Thêm</b> ở trên để tạo và chọn ngay.</OpNote>
                )}

                <Field
                  label="Giá sàn thu mua cuối vụ (đ/kg)"
                  htmlFor="bf-floor-price"
                  required
                  hint={
                    minOfferPrice
                      ? `Không cao hơn giá chào thấp nhất (${formatVnd(minOfferPrice)}/kg)`
                      : 'Chọn quy cách và giá chào ở trên để gợi ý theo % giá chào thấp nhất'
                  }
                  error={floorOverOffer ? `Giá sàn không được cao hơn ${formatVnd(minOfferPrice!)}/kg` : undefined}
                >
                  <div className="bf-floor-control">
                    <div className="bf-chips" role="group" aria-label="Chọn giá sàn theo % giá chào thấp nhất">
                      {FLOOR_PCT_CHIPS.map((pct) => (
                        <button
                          key={pct}
                          type="button"
                          disabled={!minOfferPrice}
                          className={`bf-chip${!floorManual && f.floorPricePct === pct ? ' is-on' : ''}`}
                          onClick={() => handleFloorChip(pct)}
                        >
                          {pct}%
                        </button>
                      ))}
                    </div>
                    <MoneyInput
                      id="bf-floor-price"
                      value={f.floorPricePerKg}
                      onChange={handleFloorVndChange}
                      placeholder="ví dụ 450.000"
                    />
                  </div>
                </Field>

                <div className="op-form__row">
                  <Field
                    label="Bán kính giao sỉ tối đa"
                    required
                    hint={radiusError(f.deliveryRadiusKm) ? undefined : radiusHint}
                    error={radiusError(f.deliveryRadiusKm)}
                  >
                    <div className="bf-chips-row">
                      <div className="bf-chips" role="group" aria-label="Chọn bán kính giao">
                        {RADIUS_CHIPS.map((km) => (
                          <button
                            key={km}
                            type="button"
                            className={`bf-chip${f.deliveryRadiusKm === km ? ' is-on' : ''}`}
                            onClick={() => set('deliveryRadiusKm', km)}
                          >
                            {km} km
                          </button>
                        ))}
                      </div>
                      <div className="bf-chips-input">
                        <NumberInput
                          sm
                          unit="km"
                          max={300}
                          value={f.deliveryRadiusKm}
                          onChange={(v) => set('deliveryRadiusKm', v)}
                          aria-label="Bán kính giao sỉ tối đa (km)"
                        />
                      </div>
                    </div>
                  </Field>

                  <Field label="Số ngày bán sau thu hoạch" required hint="Mặc định 14 ngày">
                    <NumberInput
                      unit="ngày"
                      max={180}
                      placeholder="14"
                      value={f.saleDays}
                      onChange={(v) => set('saleDays', v)}
                    />
                  </Field>
                </div>

                <Field
                  label="Tỷ lệ đàn cần khách sỉ đặt mua trước để mở Lô (%)"
                  required
                  error={preorderInvalid ? 'Tỷ lệ đặt mua trước phải từ 0% đến 100%' : undefined}
                >
                  <div className="bf-chips-row">
                    <div className="bf-chips" role="group" aria-label="Chọn tỷ lệ đặt mua trước">
                      {PREORDER_CHIPS.map((pct) => (
                        <button
                          key={pct}
                          type="button"
                          className={`bf-chip${f.minPreorderRatioPct === pct ? ' is-on' : ''}`}
                          onClick={() => set('minPreorderRatioPct', pct)}
                        >
                          {pct}%
                        </button>
                      ))}
                    </div>
                    <div className="bf-chips-input">
                      <DecimalInput
                        sm
                        unit="%"
                        value={f.minPreorderRatioPct}
                        onChange={(v) => set('minPreorderRatioPct', v)}
                        aria-label="Tỷ lệ đàn cần đặt mua trước (%)"
                      />
                    </div>
                  </div>
                </Field>
              </div>
            </OpPanel>

            {/* Khối 3 Bước 2: Cam kết sống & Chia công nuôi (Mắt xích 9) */}
            <OpPanel
              title="Cam kết sống &amp; Chia công nuôi"
              subtitle="Hệ thống tự sinh 2 bậc thù lao chuẩn theo ngưỡng tỷ lệ sống bạn cam kết."
            >
              <div className="op-form">
                <div className="op-form__row">
                  <Field
                    label="Tỷ lệ cua sống cam kết (%)"
                    required
                    hint={!survivalInvalid ? 'Mặc định 85% (khung 60% – 95%)' : undefined}
                    error={survivalInvalid ? 'Tỷ lệ cua sống cam kết phải từ 60% đến 95%' : undefined}
                  >
                    <DecimalInput
                      unit="%"
                      value={f.survivalThresholdPct}
                      onChange={(v) => set('survivalThresholdPct', v)}
                      placeholder="85"
                    />
                  </Field>

                  <Field
                    label="Thù lao công nuôi từ Quỹ doanh thu (%)"
                    required
                    hint={!remunInvalid ? 'Mặc định 20% (khung 5% – 40%)' : undefined}
                    error={remunInvalid ? 'Thù lao công nuôi phải từ 5% đến 40%' : undefined}
                  >
                    <DecimalInput
                      unit="%"
                      value={f.baseRemunerationPct}
                      onChange={(v) => set('baseRemunerationPct', v)}
                      placeholder="20"
                    />
                  </Field>
                </div>

                <div className="bf-tier-summary">
                  Khi Lô có lãi (Quỹ doanh thu &gt; 0): Tỷ lệ sống đạt từ{' '}
                  <b>{f.survivalThresholdPct ?? '…'}%</b> trở lên nhận{' '}
                  <b>{f.baseRemunerationPct ?? '…'}%</b> Quỹ doanh thu; dưới{' '}
                  <b>{f.survivalThresholdPct ?? '…'}%</b> nhận{' '}
                  <b>{halfRate(f.baseRemunerationPct) ?? '…'}%</b> Quỹ doanh thu.
                </div>
              </div>
            </OpPanel>
          </>
        )}

        {saveAll.isError && <OpNote tone="danger">{errorMessage(saveAll.error)}</OpNote>}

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
            {part === 'gia-ban' && (
              <OpBtn type="button" variant="ghost" onClick={() => onPart('ke-hoach')}>
                <ArrowLeft size={16} /> Quay lại
              </OpBtn>
            )}
            <OpBtn type="button" variant="ghost" onClick={saveDraftNow}>
              <Save size={15} /> Lưu nháp
            </OpBtn>
            {part === 'ke-hoach' ? (
              <OpBtn type="submit" disabled={step1Invalid}>
                Tiếp tục <ArrowRight size={16} />
              </OpBtn>
            ) : (
              <OpBtn type="submit" disabled={step1Invalid || step2Invalid || saveAll.isPending}>
                {saveAll.isPending ? 'Đang lưu…' : 'Tiếp tục'} {!saveAll.isPending && <ArrowRight size={16} />}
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

      {/* Cột phải Tóm tắt lô đồng bộ tức thì từng phím bấm */}
      <OpAside className="bf-summary">
        <div className="bf-summary__head">
          <span className="bf-summary__eyebrow">Tóm tắt lô</span>
          <b className="bf-summary__title">{f.title.trim() || 'Chưa đặt tên Lô'}</b>
          <span className="bf-summary__sub">{label('crabType', f.crabType)} · Nuôi hộp RAS</span>
        </div>

        <OpDl
          items={[
            {
              label: 'Hộp đưa vào nuôi',
              value: f.plannedQuantity ? (
                <span className={overBoxes ? 'bf-summary__val-danger' : 'bf-summary__val-ok'}>
                  {new Intl.NumberFormat('vi-VN').format(f.plannedQuantity)}
                  {freeBoxes !== null ? ` / ${new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp` : ' hộp'}
                </span>
              ) : freeBoxes !== null ? (
                <span className="bf-summary__val-muted">0 / {new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp</span>
              ) : '—',
            },
            {
              label: 'Thời gian nuôi',
              value: f.holdingDays ? `${f.holdingDays} ngày` : '—',
            },
            {
              label: 'Chuẩn bị giống',
              value: f.sourcingLeadDays ? `Trong vòng ${f.sourcingLeadDays} ngày sau chốt vốn` : '—',
            },
            {
              label: 'Dự phòng thả bù',
              value: costMetrics.reserveAmount > 0
                ? `${f.costPlan.reservePct ?? 0}% (${costMetrics.reserveCrabs} con · ${formatVnd(costMetrics.reserveAmount)})`
                : '—',
            },
          ]}
        />

        <div className="bf-summary__divider" />

        <OpDl
          items={[
            {
              label: 'Chi phí chuẩn mỗi con',
              value: costMetrics.costPerCrab > 0 ? formatVnd(costMetrics.costPerCrab) : <span className="bf-summary__val-muted">Chưa đủ chi phí</span>,
            },
            {
              label: 'Vốn tối thiểu mở Lô',
              value: minViable.minViableCapital > 0
                ? `${formatVnd(minViable.minViableCapital)} (${f.minCapitalPct ?? 0}%)`
                : '—',
            },
            {
              label: 'Tổng Vốn mục tiêu',
              value: costMetrics.targetCapital > 0 ? formatVnd(costMetrics.targetCapital) : <span className="bf-summary__val-muted">—</span>,
              total: true,
            },
          ]}
        />

        {(part === 'gia-ban' || selectedSpecCount > 0 || f.floorPricePerKg) && (
          <>
            <div className="bf-summary__divider" />
            <OpDl
              items={[
                {
                  label: 'Quy cách chào bán',
                  value: selectedSpecCount > 0 ? `${selectedSpecCount} quy cách` : '—',
                },
                ...(f.floorPricePerKg ? [{
                  label: 'Giá sàn / kg',
                  value: formatVnd(f.floorPricePerKg),
                }] : []),
                ...(f.survivalThresholdPct !== null && f.baseRemunerationPct !== null ? [{
                  label: 'Cam kết sống / Thù lao',
                  value: `${f.survivalThresholdPct}% · ${f.baseRemunerationPct}%`,
                }] : []),
              ]}
            />
          </>
        )}
      </OpAside>
    </div>
  )
}
