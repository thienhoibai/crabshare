/* Bước 1 tinh gọn — Thiết lập Lô P nuôi RAS trên 1 trang gọn gồm 4 khối:
   1. Kế hoạch nuôi (combobox Loại cua, Tên Lô, Số con, Số ngày nuôi).
   2. Chi phí sản xuất (chọn khoảng cân đầu vào + giá mua đ/kg; thức ăn & điện nước tự tính có nút Sửa).
   3. Bảng giá bán sỉ theo cỡ cua (2 cột gọn: Cỡ cua -> Giá đ/kg).
   4. Điều khoản mặc định (thu gọn 1 dòng tóm tắt, bấm Chỉnh sửa mới bung; bỏ hoàn toàn Căn cứ vốn tối thiểu). */
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowRight, Clock, Save } from '../../shared/ui/icons'
import type {
  BatchRequest,
  BatchResponse,
  CostNormConfigResponse,
  CostPlanRequest,
  PartySiteResponse,
  SpecResponse,
} from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import { DEFAULT_DELIVERY_KM, radiusError } from '../../shared/lib/delivery'
import {
  DecimalInput,
  Field,
  Input,
  NumberInput,
  OpAside,
  OpBtn,
  OpDl,
  OpNote,
  OpPanel,
  Select,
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
  DEFAULT_COST_NORM_CONFIG,
  DEFAULT_SURVIVAL_THRESHOLD_PCT,
  MAX_BASE_REMUNERATION_PCT,
  MAX_SURVIVAL_THRESHOLD_PCT,
  MIN_BASE_REMUNERATION_PCT,
  MIN_SURVIVAL_THRESHOLD_PCT,
  computeMinViableFromPct,
  computeRemunerationTiersPreview,
  crabTypeShortLabel,
  rasCycleBounds,
} from './rasBatchModel'

const ALLOWED_NEW_CRAB_TYPES = new Set<string>(CA_MAU_CRAB_ARCHETYPES.map((a) => a.value))

const MIN_CAPITAL_CHIPS = [70, 80, 90, 100] as const
const RADIUS_CHIPS = [50, 100, 150, 200] as const
const SURVIVAL_CHIPS = [80, 85, 90] as const
const REMUNERATION_CHIPS = [15, 20, 25] as const

function currentMonthVn(): number {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(todayIso())
  return m ? Number(m[2]) : new Date().getMonth() + 1
}

function defaultBatchTitle(): string {
  return `Lô cua nuôi — đợt tháng ${currentMonthVn()}`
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
  offers: OfferDrafts
  deliveryRadiusKm: number | null
  saleDays: number | null
  survivalThresholdPct: number | null
  baseRemunerationPct: number | null
}

type StoredDraft = {
  form: FormState
  savedAt: string
}

const draftKeyFor = (batch: BatchResponse | null) =>
  batch ? `crabshare:batch-ras-v3-draft:${batch.batchCode}` : 'crabshare:batch-ras-v3-draft:new'

function readLocalDraft(key: string): StoredDraft | null {
  try {
    const raw = window.localStorage.getItem(key)
    if (!raw) return null
    const parsed = JSON.parse(raw) as Partial<StoredDraft>
    if (
      !parsed ||
      typeof parsed !== 'object' ||
      !parsed.form ||
      !parsed.form.costPlan ||
      typeof parsed.form.title !== 'string' ||
      !parsed.form.offers ||
      typeof parsed.form.offers !== 'object' ||
      Array.isArray(parsed.form.offers)
    ) {
      return null
    }
    return {
      form: parsed.form as FormState,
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

  return {
    dispatchSiteId: b?.dispatchSite ? String(b.dispatchSite.siteId) : '',
    crabType,
    title: b?.title ?? defaultBatchTitle(),
    plannedQuantity: b?.plannedQuantity ?? null,
    holdingDays: b?.holdingDays ?? bounds.defaultDays,
    sourcingLeadDays: b?.sourcingLeadDays ?? 3,
    costPlan,
    minCapitalPct: derivedMinCapitalPct,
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
  onSaved,
  onReadyChange,
}: {
  batch: BatchResponse | null
  operatorName?: string | null
  onSaved: (saved: BatchResponse) => void
  onReadyChange?: (ready: boolean) => void
}) {
  const queryClient = useQueryClient()
  const formRef = useRef<HTMLFormElement | null>(null)
  const storageKey = draftKeyFor(batch)
  const restored = useRef<StoredDraft | null>(batch ? null : readLocalDraft(storageKey))
  const createdCodeRef = useRef<string | null>(batch?.batchCode ?? null)

  const [f, setF] = useState<FormState>(() => {
    const base = initial(batch)
    if (!batch && restored.current) {
      const restoredCrabType = ALLOWED_NEW_CRAB_TYPES.has(restored.current.form.crabType)
        ? restored.current.form.crabType
        : 'FatteningMudCrab'
      return {
        ...base,
        ...restored.current.form,
        crabType: restoredCrabType,
        costPlan: { ...base.costPlan, ...restored.current.form.costPlan },
      }
    }
    return base
  })
  const [termsOpen, setTermsOpen] = useState(false)
  const [attempted, setAttempted] = useState(false)
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const availableBoxes = useGet<FarmBoxPage>('/api/boxes', { status: 'Available', pageSize: 1 }, { retry: false })
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType: f.crabType })
  const costNormsQuery = useGet<CostNormConfigResponse>('/api/batches/cost-norms', undefined, { retry: false })
  const costNorms = costNormsQuery.data ?? DEFAULT_COST_NORM_CONFIG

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
        window.localStorage.setItem(storageKey, JSON.stringify({ form: f, savedAt: time }))
        setSavedAt(time)
      } catch {
        // bỏ qua nếu trình duyệt chặn localStorage
      }
    }, 600)
    return () => window.clearTimeout(timer)
  }, [f, storageKey])

  const saveDraftNow = () => {
    const time = nowTimeVn()
    try {
      window.localStorage.setItem(storageKey, JSON.stringify({ form: f, savedAt: time }))
      setSavedAt(time)
      toast(`Đã lưu nháp lúc ${time}`)
    } catch {
      toast('Không lưu được bản nháp trên trình duyệt này.', 'danger')
    }
  }

  // Tính toán kế hoạch, chi phí, giá bán và điều khoản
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

  const costMetrics = computeCostPlanMetrics(f.costPlan, f.plannedQuantity, f.holdingDays, costNorms)
  const minCapitalPctInvalid =
    f.minCapitalPct !== null && (f.minCapitalPct < 50 || f.minCapitalPct > 100)
  const minViable = computeMinViableFromPct(
    f.plannedQuantity ?? 0,
    costMetrics.costPerCrab,
    f.minCapitalPct ?? 0,
  )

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

  // Kiểm tra thiếu / lỗi toàn bộ Bước 1
  const missing: string[] = []
  const errors: string[] = []

  if (!f.title.trim()) missing.push('Tên Lô')
  if (!f.plannedQuantity || f.plannedQuantity < 1) missing.push('Số con đưa vào nuôi')
  if (overBoxes) errors.push(`Số con vượt quá ${freeBoxes} hộp trống`)
  if (!f.holdingDays) missing.push('Số ngày nuôi')
  else if (holdingInvalid)
    errors.push(`Số ngày nuôi phải từ ${bounds.minDays} đến ${bounds.maxDays} ngày`)

  missing.push(...costMetrics.missing)
  errors.push(...costMetrics.errors)
  missing.push(...offerCheck.missing)
  errors.push(...offerCheck.errors)

  // Kiểm tra các trường trong khối Điều khoản mặc định (để tự mở nếu có lỗi)
  const termsMissing: string[] = []
  const termsErrors: string[] = []
  if (f.minCapitalPct === null) termsMissing.push('Tỷ lệ vốn tối thiểu mở Lô')
  else if (minCapitalPctInvalid) termsErrors.push('Tỷ lệ vốn tối thiểu phải từ 50% đến 100%')
  if (!f.deliveryRadiusKm) termsMissing.push('Bán kính giao sỉ tối đa')
  else if (radiusError(f.deliveryRadiusKm)) termsErrors.push(radiusError(f.deliveryRadiusKm)!)
  if (!f.sourcingLeadDays) termsMissing.push('Thời gian chuẩn bị bắt cua')
  else if (leadDaysInvalid) termsErrors.push('Thời gian chuẩn bị bắt cua phải từ 1 đến 15 ngày')
  if (!f.saleDays || f.saleDays <= 0) termsMissing.push('Số ngày bán sau thu hoạch')
  if (f.survivalThresholdPct === null) termsMissing.push('Tỷ lệ cua sống cam kết')
  else if (survivalInvalid)
    termsErrors.push(
      `Tỷ lệ cua sống cam kết phải từ ${MIN_SURVIVAL_THRESHOLD_PCT}% đến ${MAX_SURVIVAL_THRESHOLD_PCT}%`,
    )
  if (f.baseRemunerationPct === null) termsMissing.push('Phần chia công nuôi từ tiền lời')
  else if (remunInvalid)
    termsErrors.push(
      `Phần chia công nuôi phải từ ${MIN_BASE_REMUNERATION_PCT}% đến ${MAX_BASE_REMUNERATION_PCT}%`,
    )

  missing.push(...termsMissing)
  errors.push(...termsErrors)

  const formInvalid = missing.length > 0 || errors.length > 0
  const hasTermsIssue = termsMissing.length > 0 || termsErrors.length > 0

  useEffect(() => {
    onReadyChange?.(!formInvalid)
  }, [formInvalid, onReadyChange])

  const feedbackText = (() => {
    if (errors.length > 0 && attempted && missing.length > 0) {
      return `${errors[0]} · Còn thiếu: ${missing.join(', ')}`
    }
    if (errors.length > 0) return errors.join(' · ')
    if (attempted && missing.length > 0) {
      return `Còn thiếu: ${missing.join(', ')}`
    }
    return ''
  })()
  const hasHardError = errors.length > 0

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

  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (formInvalid || !offersReq || !f.plannedQuantity) {
      setAttempted(true)
      if (hasTermsIssue) setTermsOpen(true)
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
      dispatchSiteId:
        f.dispatchSiteId && dispatchSites.some((s) => String(s.siteId) === f.dispatchSiteId)
          ? Number(f.dispatchSiteId)
          : dispatchSites.length === 1
            ? dispatchSites[0].siteId
            : null,
      minViableCapital: minViable.minViableCapital,
      minViableBasis: null,
      survivalThresholdPct: f.survivalThresholdPct,
      minPreorderRatioPct: 0,
      baseRemunerationPct: f.baseRemunerationPct,
      remunerationTiers: [],
      floorPricePerKg: null,
      offtakeBuyerPartyId: null,
      settlementBasis: 'StandardCost',
      offers: offersReq,
    }
    const costBody = costPlanDraftToRequest(f.costPlan, f.plannedQuantity, f.holdingDays, costNorms)
    saveAll.mutate({ batchBody, costBody })
  }

  const handleCrabTypeChange = (nextCrabType: string) => {
    if (nextCrabType === f.crabType) return
    const nextBounds = rasCycleBounds(nextCrabType)
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      holdingDays: nextBounds.defaultDays,
      offers: {},
    }))
  }

  const showLegacyOilRoe = f.crabType === 'OilRoeCrab' || batch?.crabType === 'OilRoeCrab'
  const crabTypeOptions = showLegacyOilRoe
    ? [...CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label })), { value: 'OilRoeCrab', label: 'Cua gạch dầu' }]
    : CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label }))

  const activeSiteName =
    (f.dispatchSiteId
      ? dispatchSites.find((s) => String(s.siteId) === f.dispatchSiteId)?.name
      : dispatchSites[0]?.name) ?? 'Trại chính'

  return (
    <div className="bf-layout">
      <form ref={formRef} className="bf-main" onSubmit={submit} noValidate>
        {/* Khối 1: Kế hoạch nuôi */}
        <OpPanel title="Kế hoạch nuôi">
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

            <div className="bf-plan-title-row">
              <Field label="Loại cua" required>
                <Select
                  aria-label="Loại cua"
                  value={f.crabType}
                  onChange={(e) => handleCrabTypeChange(e.target.value)}
                >
                  {crabTypeOptions.map((opt) => (
                    <option key={opt.value} value={opt.value}>
                      {opt.label}
                    </option>
                  ))}
                </Select>
              </Field>

              <Field
                label="Tên Lô"
                required
                error={attempted && !f.title.trim() ? 'Nhập tên Lô' : undefined}
              >
                <Input
                  value={f.title}
                  maxLength={200}
                  onChange={(e) => set('title', e.target.value)}
                  placeholder="Lô cua nuôi — đợt tháng 12"
                />
              </Field>
            </div>

            <div className="bf-plan-metrics-row">
              <Field
                label="Số con đưa vào nuôi"
                required
                error={
                  overBoxes ? (
                    <>
                      Vượt quá {freeBoxes} hộp trống.{' '}
                      <a className="op-link" href="/operator/boxes">
                        Xem sơ đồ hộp →
                      </a>
                    </>
                  ) : attempted && (!f.plannedQuantity || f.plannedQuantity < 1) ? (
                    'Nhập số con đưa vào nuôi (tối thiểu 1 con)'
                  ) : undefined
                }
              >
                <NumberInput
                  min={1}
                  max={100000}
                  unit="con"
                  placeholder="40"
                  value={f.plannedQuantity}
                  onChange={(v) => set('plannedQuantity', v)}
                />
              </Field>

              <Field
                label="Số ngày nuôi"
                required
                error={
                  holdingInvalid
                    ? `Từ ${bounds.minDays} đến ${bounds.maxDays} ngày`
                    : attempted && !f.holdingDays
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
            </div>
          </div>
        </OpPanel>

        {/* Khối 2: Chi phí sản xuất */}
        <CostPlanEditor
          plannedQuantity={f.plannedQuantity}
          holdingDays={f.holdingDays}
          value={f.costPlan}
          onChange={(next) => set('costPlan', next)}
          metrics={costMetrics}
          norms={costNorms}
          showMissing={attempted}
        />

        {/* Khối 3: Bảng giá bán sỉ theo cỡ cua */}
        <OpPanel title="Bảng giá bán sỉ theo cỡ cua">
          <BatchOffersEditor
            crabType={f.crabType}
            value={f.offers}
            onChange={(next) => set('offers', next)}
            costPerCrab={costMetrics.costPerCrab}
          />
        </OpPanel>

        {/* Khối 4: Điều khoản mặc định (thu gọn) */}
        <OpPanel title="Điều khoản mặc định">
          <div className="op-form">
            <div className="bf-terms-collapsed">
              <span className="bf-terms-collapsed__text rd-num">
                Vốn tối thiểu <b>{f.minCapitalPct ?? 80}%</b> · Giao <b>{f.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM} km</b>{' '}
                · Sống <b>{f.survivalThresholdPct ?? DEFAULT_SURVIVAL_THRESHOLD_PCT}%</b> · Công nuôi{' '}
                <b>{f.baseRemunerationPct ?? DEFAULT_BASE_REMUNERATION_PCT}%</b> · Chuẩn bị{' '}
                <b>{f.sourcingLeadDays ?? 3} ngày</b> · Bán <b>{f.saleDays ?? 14} ngày</b>
              </span>
              <button
                type="button"
                className="bf-inline-toggle"
                aria-expanded={termsOpen}
                onClick={() => setTermsOpen((open) => !open)}
              >
                {termsOpen ? 'Thu gọn' : 'Chỉnh sửa'}
              </button>
            </div>

            {termsOpen && (
              <div className="bf-terms-body">
                <Field
                  label="Tỷ lệ vốn tối thiểu mở Lô (% tổng vốn gọi)"
                  htmlFor="bf-min-capital-pct"
                  required
                  error={
                    minCapitalPctInvalid
                      ? 'Tỷ lệ vốn tối thiểu phải từ 50% đến 100%'
                      : attempted && f.minCapitalPct === null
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

                <div className="op-form__row">
                  <Field
                    label="Bán kính giao sỉ tối đa (km)"
                    htmlFor="bf-delivery-radius"
                    required
                    error={
                      radiusError(f.deliveryRadiusKm) ??
                      (attempted && !f.deliveryRadiusKm ? 'Nhập bán kính giao sỉ tối đa' : undefined)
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
                    label="Thời gian chuẩn bị bắt cua sau chốt vốn"
                    required
                    error={
                      leadDaysInvalid
                        ? 'Từ 1 đến 15 ngày'
                        : attempted && !f.sourcingLeadDays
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

                <div className="op-form__row">
                  <Field
                    label="Số ngày bán sau thu hoạch"
                    required
                    error={
                      attempted && (!f.saleDays || f.saleDays <= 0)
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

                  {autoFloor ? (
                    <div className="bf-auto-floor-chip rd-num">
                      Giá sàn tự khoá 85%: <b>{formatVnd(autoFloor)}/kg</b>
                    </div>
                  ) : null}
                </div>

                <div className="op-form__row">
                  <Field
                    label="Tỷ lệ cua sống cam kết (%)"
                    htmlFor="bf-survival-pct"
                    required
                    error={
                      survivalInvalid
                        ? `Tỷ lệ cua sống cam kết phải từ ${MIN_SURVIVAL_THRESHOLD_PCT}% đến ${MAX_SURVIVAL_THRESHOLD_PCT}%`
                        : attempted && f.survivalThresholdPct === null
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
                    error={
                      remunInvalid
                        ? `Phần chia công nuôi phải từ ${MIN_BASE_REMUNERATION_PCT}% đến ${MAX_BASE_REMUNERATION_PCT}%`
                        : attempted && f.baseRemunerationPct === null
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
                      Chủ trại <b>{tierPreview.fullOperatorPct}%</b> · Nhà đầu tư{' '}
                      <b>{tierPreview.fullInvestorPct}%</b>
                    </span>
                  </div>
                  <div className="bf-tier-col">
                    <span className="bf-tier-col__range">
                      Từ 70% đến dưới {tierPreview.thresholdPct}%
                    </span>
                    <span className="bf-tier-col__share">
                      Chủ trại <b>{tierPreview.halfOperatorPct}%</b> · Nhà đầu tư{' '}
                      <b>{tierPreview.halfInvestorPct}%</b>
                    </span>
                  </div>
                  <div className="bf-tier-col is-floor">
                    <span className="bf-tier-col__range">Sống dưới 70%</span>
                    <span className="bf-tier-col__share">
                      Chủ trại <b>0%</b>
                    </span>
                  </div>
                </div>
              </div>
            )}
          </div>
        </OpPanel>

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
            <OpBtn type="button" variant="ghost" onClick={saveDraftNow}>
              <Save size={15} /> Lưu nháp
            </OpBtn>
            <OpBtn type="submit" disabled={saveAll.isPending}>
              {saveAll.isPending ? 'Đang lưu…' : 'Tiếp tục'}{' '}
              {!saveAll.isPending && <ArrowRight size={16} />}
            </OpBtn>
          </div>
        </div>
      </form>

      {/* Cột phải Tóm tắt lô đồng bộ tức thì */}
      <OpAside className="bf-summary">
        <div className="bf-summary__head">
          <b className="bf-summary__title">{f.title.trim() || 'Chưa đặt tên Lô'}</b>
          <span className="bf-summary__sub">{crabTypeShortLabel(f.crabType)} · Nuôi hộp RAS</span>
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
                  <span className="bf-summary__val-muted">—</span>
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
      </OpAside>
    </div>
  )
}
