/* Soạn Lô P nuôi RAS v2 theo 2 bước dữ liệu + 1 bước xem hợp đồng & gửi duyệt:
   - Bước 1 (ke-hoach): Kế hoạch nuôi RAS (3 nhóm cua Cà Mau, số con, ngày nuôi, ngày chuẩn bị bắt cua)
     + Sổ cái 3 khoản chi phí sản xuất trực tiếp (giải ngân 2 đợt) + Điều kiện vốn tối thiểu mở Lô.
   - Bước 2 (gia-ban): Bảng giá bán sỉ theo cỡ cua (Size -> Số tiền đ/kg) + Giao hàng & Bảo vệ giá sàn 85%
     + Cam kết sống (75–95%) & Chia công nuôi 3 bậc (<70% -> 0%). */
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, Clock, Save } from '../../shared/ui/icons'
import type {
  BatchRequest,
  BatchResponse,
  CostPlanRequest,
  PartySiteResponse,
  SpecResponse,
} from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import { DEFAULT_DELIVERY_KM, radiusError, radiusHint } from '../../shared/lib/delivery'
import {
  DecimalInput,
  Field,
  Input,
  NumberInput,
  OpAside,
  OpBtn,
  OpDl,
  OpMore,
  OpNote,
  OpPanel,
  Select,
  TextArea,
  errorMessage,
  formatVnd,
  toast,
  useGet,
} from '../../shared/ui/console'
import BatchOffersEditor, { offersToRequest, validateOffers, type OfferDrafts } from './BatchOffersEditor'
import CostPlanEditor, {
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './CostPlanEditor'
import { todayIso, type FarmBoxPage } from './opA'
import {
  CA_MAU_CRAB_ARCHETYPES,
   DEFAULT_BASE_REMUNERATION_PCT,
  DEFAULT_SURVIVAL_THRESHOLD_PCT,
  MAX_BASE_REMUNERATION_PCT,
  MAX_SURVIVAL_THRESHOLD_PCT,
  MIN_BASE_REMUNERATION_PCT,
  MIN_SURVIVAL_THRESHOLD_PCT,
  computeMinViableFromPct,
  computeRemunerationTiersPreview,
  crabArchetypeMeta,
  crabTypeShortLabel,
  rasCycleBounds,
} from './rasBatchModel'

export type TermsPart = 'ke-hoach' | 'gia-ban'

const MIN_CAPITAL_CHIPS = [70, 80, 90, 100] as const
const RADIUS_CHIPS = [50, 100, 150, 200] as const
const SURVIVAL_CHIPS = [80, 85, 90] as const
const REMUNERATION_CHIPS = [15, 20, 25] as const

function currentMonthVn(): number {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(todayIso())
  return m ? Number(m[2]) : new Date().getMonth() + 1
}

function defaultBatchTitle(crabType: string): string {
  return `${crabTypeShortLabel(crabType)} — đợt tháng ${currentMonthVn()}`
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
  deliveryRadiusKm: number | null
  saleDays: number | null
  survivalThresholdPct: number | null
  baseRemunerationPct: number | null
}

type StoredDraft = {
  form: FormState
  titleTouched: boolean
  basisTouched: boolean
  seedWeightTouched: boolean
  savedAt: string
}

const draftKeyFor = (batch: BatchResponse | null) =>
  batch ? `crabshare:batch-ras-v2-draft:${batch.batchCode}` : 'crabshare:batch-ras-v2-draft:new'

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
      seedWeightTouched: Boolean(parsed.seedWeightTouched),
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

  const costPlan = initialCostPlanDraft(b, crabType)
  const derivedMinCapitalPct = (() => {
    if (!b || !b.targetCapital || b.targetCapital <= 0 || !b.minViableCapital) return 80
    const raw = Math.round((b.minViableCapital / b.targetCapital) * 100)
    return Math.max(50, Math.min(100, raw))
  })()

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
    deliveryRadiusKm: b?.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
    saleDays: b?.saleDays ?? 14,
    survivalThresholdPct: b?.survivalThresholdPct ?? DEFAULT_SURVIVAL_THRESHOLD_PCT,
    baseRemunerationPct: b?.baseRemunerationPct ?? DEFAULT_BASE_REMUNERATION_PCT,
  }
}

export default function BatchTermsForm({
  batch,
  operatorName,
  part,
  onPart,
  onSaved,
  onStep1ReadyChange,
}: {
  batch: BatchResponse | null
  operatorName?: string | null
  part: TermsPart
  onPart: (next: TermsPart) => void
  onSaved: (saved: BatchResponse) => void
  onStep1ReadyChange?: (ready: boolean) => void
}) {
  const queryClient = useQueryClient()
  const formRef = useRef<HTMLFormElement | null>(null)
  const storageKey = draftKeyFor(batch)
  const restored = useRef<StoredDraft | null>(batch ? null : readLocalDraft(storageKey))
  const createdCodeRef = useRef<string | null>(batch?.batchCode ?? null)

  const [f, setF] = useState<FormState>(() => {
    const base = initial(batch)
    if (!batch && restored.current) {
      return {
        ...base,
        ...restored.current.form,
        costPlan: { ...base.costPlan, ...restored.current.form.costPlan },
      }
    }
    return base
  })
  const [titleTouched, setTitleTouched] = useState<boolean>(
    () => Boolean(batch) || Boolean(restored.current?.titleTouched),
  )
  const [basisTouched, setBasisTouched] = useState<boolean>(
    () => Boolean(batch?.minViableBasis) || Boolean(restored.current?.basisTouched),
  )
  const [seedWeightTouched, setSeedWeightTouched] = useState<boolean>(
    () => Boolean(batch?.costPlan?.items?.length) || Boolean(restored.current?.seedWeightTouched),
  )
  const [attemptedStep1, setAttemptedStep1] = useState(false)
  const [attemptedStep2, setAttemptedStep2] = useState(false)
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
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
        await http.put<BatchResponse>(
          `/api/batches/${encodeURIComponent(savedBatch.batchCode)}/cost-plan`,
          costBody,
        )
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

  const set = <K extends keyof FormState>(key: K, value: FormState[K]) =>
    setF((old) => ({ ...old, [key]: value }))

  // Đồng bộ tự động chi phí điện, nước khi chủ trại đang chọn chip định mức theo hộp/ngày và đổi số con / số ngày nuôi.
  useEffect(() => {
    const rate = f.costPlan.utilitiesRatePerBoxDay
    if (!rate || !f.plannedQuantity || f.plannedQuantity <= 0 || !f.holdingDays || f.holdingDays <= 0) return
    const nextUtilities = f.plannedQuantity * f.holdingDays * rate
    if (f.costPlan.utilitiesAmount !== nextUtilities) {
      setF((old) => ({
        ...old,
        costPlan: { ...old.costPlan, utilitiesAmount: nextUtilities },
      }))
    }
  }, [f.plannedQuantity, f.holdingDays, f.costPlan.utilitiesRatePerBoxDay, f.costPlan.utilitiesAmount])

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
          JSON.stringify({ form: f, titleTouched, basisTouched, seedWeightTouched, savedAt: time }),
        )
        setSavedAt(time)
      } catch {
        // bỏ qua nếu trình duyệt chặn localStorage
      }
    }, 600)
    return () => window.clearTimeout(timer)
  }, [f, titleTouched, basisTouched, seedWeightTouched, storageKey])

  const saveDraftNow = () => {
    const time = nowTimeVn()
    try {
      window.localStorage.setItem(
        storageKey,
        JSON.stringify({ form: f, titleTouched, basisTouched, seedWeightTouched, savedAt: time }),
      )
      setSavedAt(time)
      toast(`Đã lưu nháp lúc ${time}`)
    } catch {
      toast('Không lưu được bản nháp trên trình duyệt này.', 'danger')
    }
  }

  // Tính toán Bước 1
  const dispatchSites = (sites.data ?? []).filter(
    (s) => s.status === 'Active' && (s.siteType === 'Farm' || s.siteType === 'Warehouse'),
  )
  const freeBoxes = availableBoxes.data?.total ?? null
  const overBoxes = freeBoxes !== null && f.plannedQuantity !== null && f.plannedQuantity > freeBoxes
  const bounds = rasCycleBounds(f.crabType)
  const holdingInvalid =
    f.holdingDays !== null && (f.holdingDays < bounds.minDays || f.holdingDays > bounds.maxDays)
  const leadDaysInvalid =
    f.sourcingLeadDays !== null && (f.sourcingLeadDays < 1 || f.sourcingLeadDays > 15)

  const costMetrics = computeCostPlanMetrics(f.costPlan, f.plannedQuantity)
  const minCapitalPctInvalid =
    f.minCapitalPct !== null && (f.minCapitalPct < 50 || f.minCapitalPct > 100)
  const minViable = computeMinViableFromPct(
    f.plannedQuantity ?? 0,
    costMetrics.costPerCrab,
    f.minCapitalPct ?? 0,
  )
  const effectiveMinViableBasis = basisTouched
    ? f.minViableBasis
    : minViable.autoBasis || f.minViableBasis

  // Tính toán Bước 2
  const offersReq = offersToRequest(f.offers)
  const offerCheck = validateOffers(f.offers, specs.data, f.crabType)
  const selectedSpecCount = Object.keys(f.offers).length
  const pricedValues = Object.values(f.offers)
    .map((o) => o.pricePerKg)
    .filter((v): v is number => v !== null && v > 0)
  const minOfferPrice = pricedValues.length > 0 ? Math.min(...pricedValues) : null
  const autoFloor =
    minOfferPrice !== null
      ? Math.min(minOfferPrice, Math.max(50_000, Math.round((minOfferPrice * 0.85) / 1000) * 1000))
      : null

  const survivalInvalid =
    f.survivalThresholdPct !== null &&
    (f.survivalThresholdPct < MIN_SURVIVAL_THRESHOLD_PCT ||
      f.survivalThresholdPct > MAX_SURVIVAL_THRESHOLD_PCT)
  const remunInvalid =
    f.baseRemunerationPct !== null &&
    (f.baseRemunerationPct < MIN_BASE_REMUNERATION_PCT ||
      f.baseRemunerationPct > MAX_BASE_REMUNERATION_PCT)
  const tierPreview = computeRemunerationTiersPreview(f.survivalThresholdPct, f.baseRemunerationPct)

  // Kiểm tra thiếu / lỗi Bước 1
  const missingStep1: string[] = []
  const errorsStep1: string[] = []
  if (!f.title.trim()) missingStep1.push('Tên Lô')
  if (!f.plannedQuantity || f.plannedQuantity < 1) missingStep1.push('Số con đưa vào nuôi')
  if (overBoxes) errorsStep1.push(`Số con vượt quá ${freeBoxes} hộp trống`)
  if (!f.holdingDays) missingStep1.push('Số ngày nuôi')
  else if (holdingInvalid)
    errorsStep1.push(`Số ngày nuôi phải từ ${bounds.minDays} đến ${bounds.maxDays} ngày`)
  if (!f.sourcingLeadDays) missingStep1.push('Thời gian chuẩn bị bắt cua')
  else if (leadDaysInvalid)
    errorsStep1.push('Thời gian chuẩn bị bắt cua phải từ 1 đến 15 ngày')
  missingStep1.push(...costMetrics.missing)
  errorsStep1.push(...costMetrics.errors)
  if (f.minCapitalPct === null) missingStep1.push('Tỷ lệ vốn tối thiểu mở Lô')
  else if (minCapitalPctInvalid) errorsStep1.push('Tỷ lệ vốn tối thiểu phải từ 50% đến 100%')
  if (!effectiveMinViableBasis.trim() && minViable.minViableCapital > 0)
    missingStep1.push('Ghi chú căn cứ vốn tối thiểu')

  const step1Invalid = missingStep1.length > 0 || errorsStep1.length > 0

  useEffect(() => {
    onStep1ReadyChange?.(!step1Invalid)
  }, [step1Invalid, onStep1ReadyChange])

  // Kiểm tra thiếu / lỗi Bước 2
  const missingStep2: string[] = [...offerCheck.missing]
  const errorsStep2: string[] = [...offerCheck.errors]
  if (!f.deliveryRadiusKm) missingStep2.push('Bán kính giao sỉ tối đa')
  else if (radiusError(f.deliveryRadiusKm)) errorsStep2.push(radiusError(f.deliveryRadiusKm)!)
  if (!f.saleDays || f.saleDays <= 0) missingStep2.push('Số ngày bán sau thu hoạch')
  if (f.survivalThresholdPct === null) missingStep2.push('Tỷ lệ cua sống cam kết')
  else if (survivalInvalid)
    errorsStep2.push(
      `Tỷ lệ cua sống cam kết phải từ ${MIN_SURVIVAL_THRESHOLD_PCT}% đến ${MAX_SURVIVAL_THRESHOLD_PCT}%`,
    )
  if (f.baseRemunerationPct === null) missingStep2.push('Phần chia công nuôi từ tiền lời')
  else if (remunInvalid)
    errorsStep2.push(
      `Phần chia công nuôi phải từ ${MIN_BASE_REMUNERATION_PCT}% đến ${MAX_BASE_REMUNERATION_PCT}%`,
    )

  const step2Invalid = missingStep2.length > 0 || errorsStep2.length > 0

  const currentAttempted = part === 'ke-hoach' ? attemptedStep1 : attemptedStep2
  const currentErrors = part === 'ke-hoach' ? errorsStep1 : errorsStep2
  const currentMissing = part === 'ke-hoach' ? missingStep1 : missingStep2

  const feedbackText = (() => {
    if (currentErrors.length > 0 && currentAttempted && currentMissing.length > 0) {
      return `${currentErrors[0]} · Còn thiếu: ${currentMissing.join(', ')}`
    }
    if (currentErrors.length > 0) return currentErrors.join(' · ')
    if (currentAttempted && currentMissing.length > 0) {
      return `Còn thiếu: ${currentMissing.join(', ')}`
    }
    return ''
  })()
  const hasHardError = currentErrors.length > 0

  const focusFirstInvalid = () => {
    window.requestAnimationFrame(() => {
      const root = formRef.current
      if (!root) return
      const target = root.querySelector<HTMLElement>(
        '.op-field.is-error input, .op-field.is-error select, .op-field.is-error textarea, [aria-invalid="true"]',
      )
      if (target) {
        target.scrollIntoView({ behavior: 'smooth', block: 'center' })
        target.focus({ preventScroll: true })
      }
    })
  }

  const handleCrabTypeChange = (nextCrabType: string) => {
    if (nextCrabType === f.crabType) return
    const nextMeta = crabArchetypeMeta(nextCrabType)
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      holdingDays: nextMeta.defaultDays,
      title: titleTouched ? old.title : defaultBatchTitle(nextCrabType),
      costPlan: {
        ...old.costPlan,
        seedAvgWeightG: seedWeightTouched ? old.costPlan.seedAvgWeightG : nextMeta.defaultInputWeightG,
      },
      offers: {},
    }))
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (part === 'ke-hoach') {
      if (step1Invalid) {
        setAttemptedStep1(true)
        focusFirstInvalid()
        return
      }
      onPart('gia-ban')
      window.scrollTo({ top: 0, behavior: 'smooth' })
      return
    }
    if (step1Invalid) {
      setAttemptedStep1(true)
      onPart('ke-hoach')
      focusFirstInvalid()
      return
    }
    if (step2Invalid || !offersReq || !f.plannedQuantity) {
      setAttemptedStep2(true)
      focusFirstInvalid()
      return
    }

    const batchBody: BatchRequest = {
      title: f.title.trim(),
      crabType: f.crabType,
      plannedQuantity: f.plannedQuantity,
      hasHolding: true,
      holdingDays: f.holdingDays,
      restockCutoffDays: f.holdingDays ? Math.max(1, Math.floor(f.holdingDays / 2)) : 12,
      sourcingLeadDays: f.sourcingLeadDays ?? 3,
      expectedAvgWeightG: null,
      expectedGrade: null,
      expectedReceiptDate: null,
      saleDays: f.saleDays ?? 14,
      deliveryRadiusKm: f.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
      dispatchSiteId: f.dispatchSiteId
        ? Number(f.dispatchSiteId)
        : dispatchSites.length === 1
          ? dispatchSites[0].siteId
          : null,
      minViableCapital: minViable.minViableCapital,
      minViableBasis: effectiveMinViableBasis.trim(),
      survivalThresholdPct: f.survivalThresholdPct,
      minPreorderRatioPct: 0,
      baseRemunerationPct: f.baseRemunerationPct,
      remunerationTiers: [],
      floorPricePerKg: null,
      offtakeBuyerPartyId: null,
      settlementBasis: 'StandardCost',
      offers: offersReq,
    }
    const costBody = costPlanDraftToRequest(f.costPlan, f.plannedQuantity, f.holdingDays)
    saveAll.mutate({ batchBody, costBody })
  }

  const showLegacyOilRoe = f.crabType === 'OilRoeCrab' || batch?.crabType === 'OilRoeCrab'
  const archetypeOptions = showLegacyOilRoe
    ? [
        ...CA_MAU_CRAB_ARCHETYPES,
        {
          value: 'OilRoeCrab' as const,
          label: 'Cua gạch dầu',
          sub: 'Nuôi cua gạch dầu',
          defaultDays: 22,
          minDays: 12,
          maxDays: 35,
          defaultInputWeightG: 200,
        },
      ]
    : CA_MAU_CRAB_ARCHETYPES

  const activeSiteName =
    (f.dispatchSiteId
      ? dispatchSites.find((s) => String(s.siteId) === f.dispatchSiteId)?.name
      : dispatchSites[0]?.name) ?? 'Trại chính'

  return (
    <div className="bf-layout">
      <form ref={formRef} className="bf-main" onSubmit={submit} noValidate>
        {part === 'ke-hoach' ? (
          <>
            {/* Khối 1: Kế hoạch nuôi RAS */}
            <OpPanel
              title="Kế hoạch nuôi RAS"
              lead={
                <span className="bf-required-note">
                  Các trường có <b className="op-danger">*</b> là bắt buộc.
                </span>
              }
            >
              <div className="op-form">
                <div className="bf-site-badge">
                  <span>
                    {operatorName ? (
                      <>
                        <b>{operatorName}</b>
                        {' · '}
                      </>
                    ) : null}
                    <b>{activeSiteName}</b>
                    {' · '}
                    {freeBoxes !== null ? (
                      <>
                        đang trống <b>{new Intl.NumberFormat('vi-VN').format(freeBoxes)}</b> hộp
                      </>
                    ) : (
                      'đang kiểm tra số hộp trống…'
                    )}
                  </span>
                  <a className="op-link" href={freeBoxes === 0 ? '/operator/boxes?wizard=1' : '/operator/boxes'}>
                    {freeBoxes === 0 ? 'Dựng kệ / thêm hộp →' : 'Xem sơ đồ hộp →'}
                  </a>
                </div>

                {dispatchSites.length >= 2 && (
                  <Field label="Trại nuôi" required>
                    <Select value={f.dispatchSiteId} onChange={(e) => set('dispatchSiteId', e.target.value)}>
                      <option value="">Trại chính mặc định</option>
                      {dispatchSites.map((s) => (
                        <option key={s.siteId} value={s.siteId} disabled={s.latitude === null}>
                          {s.name}
                          {s.latitude === null ? ' (chưa có toạ độ)' : ''}
                        </option>
                      ))}
                    </Select>
                  </Field>
                )}

                {sites.isSuccess &&
                  !dispatchSites.some((site) => site.latitude != null && site.longitude != null) && (
                    <OpNote tone="info">
                      <a className="op-link" href="/dang-ky-ho-nuoi#vi-tri-trai-chinh">
                        Xác nhận vị trí trại chính
                      </a>{' '}
                      để tính khoảng cách giao hàng cho Lô.
                    </OpNote>
                  )}

                {/* Nhóm cua Cà Mau */}
                <div className="op-field">
                  <span className="op-label">
                    Nhóm cua<b className="op-danger" aria-hidden="true">*</b>
                  </span>
                  <div
                    className={`bf-archetypes${archetypeOptions.length > 3 ? ' bf-archetypes--4' : ''}`}
                    role="radiogroup"
                    aria-label="Nhóm cua"
                  >
                    {archetypeOptions.map((arch) => {
                      const isSelected = f.crabType === arch.value
                      return (
                        <button
                          key={arch.value}
                          type="button"
                          role="radio"
                          aria-checked={isSelected}
                          className={`bf-archetype${isSelected ? ' is-on' : ''}`}
                          onClick={() => handleCrabTypeChange(arch.value)}
                        >
                          <span className="bf-archetype__top">
                            <span className="bf-archetype__name">{arch.label}</span>
                            <span className="bf-archetype__days">{arch.defaultDays} ngày</span>
                          </span>
                          <span className="bf-archetype__sub">{arch.sub}</span>
                        </button>
                      )
                    })}
                  </div>
                </div>

                {/* Tên Lô */}
                <Field
                  label="Tên Lô"
                  required
                  error={attemptedStep1 && !f.title.trim() ? 'Nhập tên Lô' : undefined}
                >
                  <Input
                    value={f.title}
                    maxLength={200}
                    onChange={(e) => {
                      setTitleTouched(true)
                      set('title', e.target.value)
                    }}
                    placeholder="ví dụ: Cua thịt — đợt tháng 12"
                  />
                </Field>

                {/* Hàng 3 cột: Số con đưa vào nuôi · Số ngày nuôi · Thời gian chuẩn bị bắt cua */}
                <div className="bf-plan-metrics-row">
                  <Field
                    label="Số con đưa vào nuôi"
                    required
                    hint={
                      freeBoxes !== null && !overBoxes ? (
                        <>
                          Mỗi con 1 hộp · trống{' '}
                          <b>{new Intl.NumberFormat('vi-VN').format(freeBoxes)}</b> hộp
                        </>
                      ) : undefined
                    }
                    error={
                      overBoxes ? (
                        <>
                          Vượt quá {freeBoxes} hộp trống.{' '}
                          <a className="op-link" href="/operator/boxes">
                            Xem sơ đồ hộp →
                          </a>
                        </>
                      ) : attemptedStep1 && (!f.plannedQuantity || f.plannedQuantity < 1) ? (
                        'Nhập số con đưa vào nuôi (tối thiểu 1 con)'
                      ) : undefined
                    }
                  >
                    <NumberInput
                      min={1}
                      max={100000}
                      unit="con"
                      placeholder="ví dụ 40"
                      value={f.plannedQuantity}
                      onChange={(v) => set('plannedQuantity', v)}
                    />
                  </Field>

                  <Field
                    label="Số ngày nuôi"
                    required
                    hint={!holdingInvalid ? `Khung ${bounds.minDays}–${bounds.maxDays} ngày` : undefined}
                    error={
                      holdingInvalid
                        ? `Từ ${bounds.minDays} đến ${bounds.maxDays} ngày`
                        : attemptedStep1 && !f.holdingDays
                          ? 'Nhập số ngày nuôi'
                          : undefined
                    }
                  >
                    <NumberInput
                      min={1}
                      max={bounds.maxDays}
                      unit="ngày"
                      placeholder={String(bounds.defaultDays)}
                      value={f.holdingDays}
                      onChange={(v) => set('holdingDays', v)}
                    />
                  </Field>

                  <Field
                    label="Thời gian chuẩn bị bắt cua sau chốt vốn"
                    required
                    hint={!leadDaysInvalid ? 'Từ 1 đến 15 ngày (mặc định 3)' : undefined}
                    error={
                      leadDaysInvalid
                        ? 'Từ 1 đến 15 ngày'
                        : attemptedStep1 && !f.sourcingLeadDays
                          ? 'Nhập số ngày chuẩn bị bắt cua'
                          : undefined
                    }
                  >
                    <NumberInput
                      min={1}
                      max={15}
                      unit="ngày"
                      placeholder="3"
                      value={f.sourcingLeadDays}
                      onChange={(v) => set('sourcingLeadDays', v)}
                    />
                  </Field>
                </div>
              </div>
            </OpPanel>

            {/* Khối 2: Chi phí sản xuất trực tiếp */}
            <CostPlanEditor
              crabType={f.crabType}
              plannedQuantity={f.plannedQuantity}
              holdingDays={f.holdingDays}
              value={f.costPlan}
              onChange={(next) => set('costPlan', next)}
              onSeedWeightTouched={() => setSeedWeightTouched(true)}
              metrics={costMetrics}
              showMissing={attemptedStep1}
            />

            {/* Khối 3: Điều kiện vốn tối thiểu mở Lô */}
            <OpPanel
              title="Điều kiện vốn tối thiểu mở Lô"
              subtitle="Mốc vốn tối thiểu để mở vụ nuôi; đạt 100% vốn gọi trước hạn được mở Lô sớm ngay."
            >
              <div className="op-form">
                <Field
                  label="Tỷ lệ vốn tối thiểu mở Lô (% tổng vốn gọi)"
                  htmlFor="bf-min-capital-pct"
                  required
                  error={
                    minCapitalPctInvalid
                      ? 'Tỷ lệ vốn tối thiểu phải từ 50% đến 100%'
                      : attemptedStep1 && f.minCapitalPct === null
                        ? 'Chọn tỷ lệ vốn tối thiểu mở Lô'
                        : undefined
                  }
                >
                  <div className="bf-chips-row">
                    <div className="bf-chips" role="group" aria-label="Chọn tỷ lệ vốn tối thiểu mở Lô">
                      {MIN_CAPITAL_CHIPS.map((pct) => {
                        const isSelected = f.minCapitalPct === pct
                        return (
                          <button
                            key={pct}
                            type="button"
                            className={`bf-chip${isSelected ? ' is-on' : ''}`}
                            aria-pressed={isSelected}
                            onClick={() => set('minCapitalPct', pct)}
                          >
                            {pct}%
                          </button>
                        )
                      })}
                    </div>
                    <div className="bf-chips-input">
                      <DecimalInput
                        id="bf-min-capital-pct"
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
                    Tối thiểu{' '}
                    <b>
                      {minViable.minViableCrabs}/{f.plannedQuantity} con
                    </b>{' '}
                    = <b className="rd-num">{formatVnd(minViable.minViableCapital)}</b> · Đạt mốc này Lô
                    mở vụ (vẫn nhận tiếp tới 100%, đủ 100% được mở Lô sớm ngay).
                  </p>
                ) : (
                  <p className="bf-derived-note rd-muted">
                    Nhập số con và chi phí sản xuất ở trên để tự tính mức vốn tối thiểu mở Lô.
                  </p>
                )}

                <OpMore label="Ghi chú căn cứ (tuỳ chọn)">
                  <Field label="Căn cứ vốn tối thiểu">
                    <TextArea
                      rows={2}
                      maxLength={300}
                      value={effectiveMinViableBasis}
                      onChange={(e) => {
                        setBasisTouched(true)
                        set('minViableBasis', e.target.value)
                      }}
                      placeholder="Hệ thống tự điền theo số con tối thiểu của hệ thống RAS"
                    />
                  </Field>
                </OpMore>
              </div>
            </OpPanel>
          </>
        ) : (
          <>
            {/* Khối 1 Bước 2: Bảng giá bán sỉ theo cỡ cua */}
            <OpPanel
              title="Bảng giá bán sỉ theo cỡ cua"
              subtitle="Chọn các cỡ cua thương phẩm nhận đặt mua sỉ và nhập đơn giá mỗi kg."
              lead={
                <span className="bf-required-note">
                  Các trường có <b className="op-danger">*</b> là bắt buộc.
                </span>
              }
            >
              <BatchOffersEditor
                crabType={f.crabType}
                value={f.offers}
                onChange={(next) => set('offers', next)}
                costPerCrab={costMetrics.costPerCrab}
                plannedQuantity={f.plannedQuantity}
                seedAvgWeightG={f.costPlan.seedAvgWeightG}
              />
            </OpPanel>

            {/* Khối 2 Bước 2: Giao hàng & Bảo vệ giá bán cuối vụ */}
            <OpPanel
              title="Giao hàng &amp; Bảo vệ giá bán cuối vụ"
              subtitle="Phạm vi giao cua sống và quy tắc khoá giá sàn tự động để bảo vệ doanh thu của Lô."
            >
              <div className="op-form">
                <p className="bf-policy-band">
                  Khách sỉ được đặt mua xuyên suốt lúc cua đang nuôi. Cua dư cuối vụ trại tự bán sỉ qua
                  nền tảng (tự khoá giá sàn chống bán tháo ở mức 85% giá niêm yết
                  {autoFloor ? ` = ${formatVnd(autoFloor)}/kg` : ''}).
                </p>

                <div className="op-form__row">
                  <Field
                    label="Bán kính giao sỉ tối đa (km)"
                    htmlFor="bf-delivery-radius"
                    required
                    hint={radiusError(f.deliveryRadiusKm) ? undefined : radiusHint}
                    error={
                      radiusError(f.deliveryRadiusKm) ??
                      (attemptedStep2 && !f.deliveryRadiusKm ? 'Nhập bán kính giao sỉ tối đa' : undefined)
                    }
                  >
                    <div className="bf-chips-row">
                      <div className="bf-chips" role="group" aria-label="Chọn bán kính giao">
                        {RADIUS_CHIPS.map((km) => {
                          const isSelected = f.deliveryRadiusKm === km
                          return (
                            <button
                              key={km}
                              type="button"
                              className={`bf-chip${isSelected ? ' is-on' : ''}`}
                              aria-pressed={isSelected}
                              onClick={() => set('deliveryRadiusKm', km)}
                            >
                              {km} km
                            </button>
                          )
                        })}
                      </div>
                      <div className="bf-chips-input">
                        <NumberInput
                          id="bf-delivery-radius"
                          sm
                          min={1}
                          max={300}
                          unit="km"
                          value={f.deliveryRadiusKm}
                          onChange={(v) => set('deliveryRadiusKm', v)}
                          aria-label="Bán kính giao sỉ tối đa (km)"
                        />
                      </div>
                    </div>
                  </Field>

                  <Field
                    label="Số ngày bán sau thu hoạch"
                    required
                    hint="Mặc định 14 ngày"
                    error={
                      attemptedStep2 && (!f.saleDays || f.saleDays <= 0)
                        ? 'Nhập số ngày bán sau thu hoạch'
                        : undefined
                    }
                  >
                    <NumberInput
                      min={1}
                      max={180}
                      unit="ngày"
                      placeholder="14"
                      value={f.saleDays}
                      onChange={(v) => set('saleDays', v)}
                    />
                  </Field>
                </div>
              </div>
            </OpPanel>

            {/* Khối 3 Bước 2: Cam kết sống & Chia công nuôi */}
            <OpPanel
              title="Cam kết sống &amp; Chia công nuôi"
              subtitle="Chia từ phần lời thực tế (Quỹ doanh thu sau khi trừ chi phí chuẩn và phí nền tảng); bảo vệ vốn Nhà đầu tư khi tỷ lệ sống dưới 70%."
            >
              <div className="op-form">
                <div className="op-form__row">
                  <Field
                    label="Tỷ lệ cua sống cam kết (%)"
                    htmlFor="bf-survival-pct"
                    required
                    hint={
                      !survivalInvalid
                        ? `Khung ${MIN_SURVIVAL_THRESHOLD_PCT}% – ${MAX_SURVIVAL_THRESHOLD_PCT}% (mặc định ${DEFAULT_SURVIVAL_THRESHOLD_PCT}%)`
                        : undefined
                    }
                    error={
                      survivalInvalid
                        ? `Tỷ lệ cua sống cam kết phải từ ${MIN_SURVIVAL_THRESHOLD_PCT}% đến ${MAX_SURVIVAL_THRESHOLD_PCT}%`
                        : attemptedStep2 && f.survivalThresholdPct === null
                          ? 'Nhập tỷ lệ cua sống cam kết'
                          : undefined
                    }
                  >
                    <div className="bf-chips-row">
                      <div className="bf-chips" role="group" aria-label="Chọn tỷ lệ cua sống cam kết">
                        {SURVIVAL_CHIPS.map((pct) => {
                          const isSelected = f.survivalThresholdPct === pct
                          return (
                            <button
                              key={pct}
                              type="button"
                              className={`bf-chip${isSelected ? ' is-on' : ''}`}
                              aria-pressed={isSelected}
                              onClick={() => set('survivalThresholdPct', pct)}
                            >
                              {pct}%
                            </button>
                          )
                        })}
                      </div>
                      <div className="bf-chips-input">
                        <DecimalInput
                          id="bf-survival-pct"
                          sm
                          unit="%"
                          value={f.survivalThresholdPct}
                          onChange={(v) => set('survivalThresholdPct', v)}
                          placeholder={String(DEFAULT_SURVIVAL_THRESHOLD_PCT)}
                          aria-label="Tỷ lệ cua sống cam kết (%)"
                        />
                      </div>
                    </div>
                  </Field>

                  <Field
                    label="Phần chia công nuôi từ tiền lời (%)"
                    htmlFor="bf-remun-pct"
                    required
                    hint={
                      !remunInvalid
                        ? `Khung ${MIN_BASE_REMUNERATION_PCT}% – ${MAX_BASE_REMUNERATION_PCT}% (mặc định ${DEFAULT_BASE_REMUNERATION_PCT}%)`
                        : undefined
                    }
                    error={
                      remunInvalid
                        ? `Phần chia công nuôi phải từ ${MIN_BASE_REMUNERATION_PCT}% đến ${MAX_BASE_REMUNERATION_PCT}%`
                        : attemptedStep2 && f.baseRemunerationPct === null
                          ? 'Nhập phần chia công nuôi'
                          : undefined
                    }
                  >
                    <div className="bf-chips-row">
                      <div className="bf-chips" role="group" aria-label="Chọn phần chia công nuôi">
                        {REMUNERATION_CHIPS.map((pct) => {
                          const isSelected = f.baseRemunerationPct === pct
                          return (
                            <button
                              key={pct}
                              type="button"
                              className={`bf-chip${isSelected ? ' is-on' : ''}`}
                              aria-pressed={isSelected}
                              onClick={() => set('baseRemunerationPct', pct)}
                            >
                              {pct}%
                            </button>
                          )
                        })}
                      </div>
                      <div className="bf-chips-input">
                        <DecimalInput
                          id="bf-remun-pct"
                          sm
                          unit="%"
                          value={f.baseRemunerationPct}
                          onChange={(v) => set('baseRemunerationPct', v)}
                          placeholder={String(DEFAULT_BASE_REMUNERATION_PCT)}
                          aria-label="Phần chia công nuôi từ tiền lời (%)"
                        />
                      </div>
                    </div>
                  </Field>
                </div>

                <div className="bf-tier-grid" role="group" aria-label="Ba mức chia công nuôi theo tỷ lệ cua sống">
                  <div className="bf-tier-col is-full">
                    <span className="bf-tier-col__range">
                      Đạt từ {tierPreview.thresholdPct}% đến 100%
                    </span>
                    <span className="bf-tier-col__share">
                      Chủ trại nhận <b>{tierPreview.fullOperatorPct}%</b> · Nhà đầu tư{' '}
                      <b>{tierPreview.fullInvestorPct}%</b>
                    </span>
                  </div>
                  <div className="bf-tier-col">
                    <span className="bf-tier-col__range">
                      Từ 70% đến dưới {tierPreview.thresholdPct}%
                    </span>
                    <span className="bf-tier-col__share">
                      Chủ trại giảm còn <b>{tierPreview.halfOperatorPct}%</b> · Nhà đầu tư{' '}
                      <b>{tierPreview.halfInvestorPct}%</b>
                    </span>
                  </div>
                  <div className="bf-tier-col is-floor">
                    <span className="bf-tier-col__range">Sống dưới 70%</span>
                    <span className="bf-tier-col__share">
                      Chủ trại <b>0%</b> <span>(ưu tiên bảo vệ vốn Nhà đầu tư)</span>
                    </span>
                  </div>
                </div>
              </div>
            </OpPanel>
          </>
        )}

        {saveAll.isError && <OpNote tone="danger">{errorMessage(saveAll.error)}</OpNote>}

        <div className="bf-sticky" role="region" aria-label="Thanh hành động">
          <div className="bf-sticky__meta">
            {feedbackText && (
              <span className={`bf-sticky__missing ${hasHardError ? 'is-error' : ''}`}>
                {feedbackText}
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
              <OpBtn type="submit">
                Tiếp tục <ArrowRight size={16} />
              </OpBtn>
            ) : (
              <OpBtn type="submit" disabled={saveAll.isPending}>
                {saveAll.isPending ? 'Đang lưu…' : 'Tiếp tục'}{' '}
                {!saveAll.isPending && <ArrowRight size={16} />}
              </OpBtn>
            )}
          </div>
        </div>
      </form>

      {/* Cột phải Tóm tắt lô đồng bộ tức thì */}
      <OpAside className="bf-summary">
        <div className="bf-summary__head">
          <b className="bf-summary__title">{f.title.trim() || 'Chưa đặt tên Lô'}</b>
          <span className="bf-summary__sub">
            {crabTypeShortLabel(f.crabType)} · Nuôi hộp RAS
          </span>
        </div>

        <OpDl
          items={[
            {
              label: 'Số con đưa vào nuôi',
              value: f.plannedQuantity ? (
                <span className={overBoxes ? 'bf-summary__val-danger' : 'bf-summary__val-ok'}>
                  {new Intl.NumberFormat('vi-VN').format(f.plannedQuantity)}
                  {freeBoxes !== null
                    ? ` / ${new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp`
                    : ' con'}
                </span>
              ) : freeBoxes !== null ? (
                <span className="bf-summary__val-muted">
                  0 / {new Intl.NumberFormat('vi-VN').format(freeBoxes)} hộp
                </span>
              ) : (
                '—'
              ),
            },
            {
              label: 'Thời gian nuôi',
              value: f.holdingDays ? `${f.holdingDays} ngày` : '—',
            },
            {
              label: 'Chuẩn bị bắt cua',
              value: f.sourcingLeadDays ? `${f.sourcingLeadDays} ngày sau chốt vốn` : '—',
            },
          ]}
        />

        <div className="bf-summary__divider" />

        <OpDl
          items={[
            {
              label: 'Chi phí chuẩn mỗi con',
              value:
                costMetrics.costPerCrab > 0 ? (
                  formatVnd(costMetrics.costPerCrab)
                ) : (
                  <span className="bf-summary__val-muted">Chưa đủ chi phí</span>
                ),
            },
            {
              label: 'Vốn tối thiểu mở Lô',
              value:
                minViable.minViableCapital > 0
                  ? `${formatVnd(minViable.minViableCapital)} (${f.minCapitalPct ?? 0}%)`
                  : '—',
            },
            {
              label: 'Tổng vốn gọi (100%)',
              value:
                costMetrics.targetCapital > 0 ? (
                  formatVnd(costMetrics.targetCapital)
                ) : (
                  <span className="bf-summary__val-muted">—</span>
                ),
              total: true,
            },
          ]}
        />

        {(part === 'gia-ban' || selectedSpecCount > 0) && (
          <>
            <div className="bf-summary__divider" />
            <OpDl
              items={[
                {
                  label: 'Cỡ cua chào bán',
                  value: selectedSpecCount > 0 ? `${selectedSpecCount} cỡ` : '—',
                },
                {
                  label: 'Giá sàn bảo vệ (85%)',
                  value: autoFloor ? `${formatVnd(autoFloor)}/kg` : '—',
                },
                ...(f.survivalThresholdPct !== null && f.baseRemunerationPct !== null
                  ? [
                      {
                        label: 'Cam kết sống / Công nuôi',
                        value: `${f.survivalThresholdPct}% · ${f.baseRemunerationPct}%`,
                      },
                    ]
                  : []),
              ]}
            />
          </>
        )}
      </OpAside>
    </div>
  )
}
