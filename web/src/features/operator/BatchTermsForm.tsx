import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, ArrowRight, ArrowUpRight, CheckCircle, ChevronDown, Clock, MapPin, Save } from '../../shared/ui/icons'
import type {
  BatchRequest,
  BatchResponse,
  CostNormConfigResponse,
  CostPlanRequest,
  PartySiteResponse,
  SpecResponse,
} from '../../shared/api/api.gen'
import { http } from '../../shared/api/http'
import { DEFAULT_DELIVERY_KM, MAX_DELIVERY_KM, MIN_DELIVERY_KM, radiusError } from '../../shared/lib/delivery'
import {
  formatVnPhone,
  normalizeSupplierName,
  normalizeVnPhone,
  validateSupplierName,
  validateVnPhone,
} from '../../shared/lib/vnPhone'
import {
  ErrorNote,
  FormErrors,
  DateInput,
  DecimalInput,
  Field,
  Input,
  NumberInput,
  OpBtn,
  OpNote,
  OpPanel,
  QueryView,
  SelectMenu,
  formatVnd,
  isoToDmy,
  toast,
  useGet,
  InfoTip,
} from '../../shared/ui/console'
import { grade2Price } from '../../shared/batch/grade2Price'
import BatchOffersEditor, { prepareOffers, type OfferDrafts } from './BatchOffersEditor'
import CostPlanEditor from './CostPlanEditor'
import CrabCostCard from './CrabCostCard'
import {
  restoreCostDraft,
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './costPlanLogic'
import { crabsNeededToSplit, fundingLimits } from './fundingSplit'
import { todayIso, type FarmBoxPage } from './opA'
import {
  CA_MAU_CRAB_ARCHETYPES,
  DEFAULT_BASE_REMUNERATION_PCT,
  DEFAULT_FUNDING_WINDOW_DAYS,
  DEFAULT_SURVIVAL_THRESHOLD_PCT,
  MAX_BASE_REMUNERATION_PCT,
  MAX_FUNDING_WINDOW_DAYS,
  MAX_SURVIVAL_THRESHOLD_PCT,
  MIN_BASE_REMUNERATION_PCT,
  MIN_FUNDING_WINDOW_DAYS,
  MIN_MODE_P_QUANTITY,
  MIN_SURVIVAL_THRESHOLD_PCT,
  MODE_P_MIN_VIABLE_RATIO_PCT,
  addDaysIso,
  assessOutputSizeForInput,
  computeRemunerationTiersPreview,
  crabTypeShortLabel,
  defaultInputWeightBracketId,
  fundingDeadlineDateToIso,
  inputWeightBracketById,
  isoToVnDate,
  rasCycleBounds,
  validateFundingDeadlineDate,
} from './rasBatchModel'

const ALLOWED_NEW_CRAB_TYPES = new Set<string>(CA_MAU_CRAB_ARCHETYPES.map((a) => a.value))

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
  holdingDays: string
  supplierPartyId: number | null
  supplierName: string
  supplierPhone: string
  fundingDeadlineDate: string
  costPlan: RasCostPlanDraft
  offers: OfferDrafts
  deliveryRadiusKm: number | null
  /** null: chưa sửa, dùng mức điền sẵn của nền tảng. */
  grade2DiscountPct: number | null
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
  const defaultDeadlineDate = addDaysIso(todayIso(), DEFAULT_FUNDING_WINDOW_DAYS)
  return {
    dispatchSiteId: b?.dispatchSite ? String(b.dispatchSite.siteId) : '',
    crabType,
    title: b?.title ?? defaultBatchTitle(),
    plannedQuantity: b?.plannedQuantity ?? null,
    holdingDays: String(b?.holdingDays ?? bounds.defaultDays),
    supplierPartyId: b?.plannedSupplier?.partyId ?? null,
    supplierName: b?.plannedSupplier?.legalName ?? '',
    supplierPhone: b?.plannedSupplier?.phone ? formatVnPhone(b.plannedSupplier.phone) : '',
    fundingDeadlineDate: b?.fundingDeadline ? isoToVnDate(b.fundingDeadline) || defaultDeadlineDate : defaultDeadlineDate,
    costPlan,
    offers,
    deliveryRadiusKm: b?.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
    grade2DiscountPct: b?.grade2DiscountPct ?? null,
    survivalThresholdPct: b?.survivalThresholdPct ?? DEFAULT_SURVIVAL_THRESHOLD_PCT,
    baseRemunerationPct: b?.baseRemunerationPct ?? DEFAULT_BASE_REMUNERATION_PCT,
  }
}

function SectionFlag({ note }: { note?: string }) {
  return note ? <p className="bf-flag"><AlertTriangle size={17} aria-hidden="true" /><span><b>Admin góp ý:</b> {note}</span></p> : null
}

export default function BatchTermsForm({
  batch,
  operatorName,
  onSaved,
}: {
  batch: BatchResponse | null
  operatorName?: string | null
  onSaved: (saved: BatchResponse) => void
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
        title: restored.current.form.title,
        dispatchSiteId: restored.current.form.dispatchSiteId ?? '',
        plannedQuantity: restored.current.form.plannedQuantity,
        holdingDays: String(restored.current.form.holdingDays ?? ''),
        supplierPartyId: typeof restored.current.form.supplierPartyId === 'number' ? restored.current.form.supplierPartyId : null,
        supplierName: typeof restored.current.form.supplierName === 'string' ? restored.current.form.supplierName : '',
        supplierPhone: typeof restored.current.form.supplierPhone === 'string' ? restored.current.form.supplierPhone : '',
        fundingDeadlineDate:
          typeof restored.current.form.fundingDeadlineDate === 'string' && restored.current.form.fundingDeadlineDate
            ? restored.current.form.fundingDeadlineDate
            : base.fundingDeadlineDate,
        deliveryRadiusKm: restored.current.form.deliveryRadiusKm,
        grade2DiscountPct: restored.current.form.grade2DiscountPct ?? null,
        offers: Object.fromEntries(Object.entries(restored.current.form.offers).filter(([, row]) => row?.pricePerKg != null)),
        survivalThresholdPct: restored.current.form.survivalThresholdPct ?? base.survivalThresholdPct,
        baseRemunerationPct: restored.current.form.baseRemunerationPct ?? base.baseRemunerationPct,
        crabType: restoredCrabType,
        costPlan: restoreCostDraft(restored.current.form.costPlan, restoredCrabType),
      }
    }
    return base
  })
  const [grade2Cleared, setGrade2Cleared] = useState(false)
  const [qtyTouched, setQtyTouched] = useState(false)
  const [daysTouched, setDaysTouched] = useState(false)
  const [radiusTouched, setRadiusTouched] = useState(false)
  const [fundingDeadlineTouched, setFundingDeadlineTouched] = useState(false)
  const [supplierTouched, setSupplierTouched] = useState({ name: false, phone: false })
  const [termsOpen, setTermsOpen] = useState(false)
  const [attempted, setAttempted] = useState(false)
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const availableBoxes = useGet<FarmBoxPage>('/api/boxes', { status: 'Available', pageSize: 1 }, { retry: false })
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType: f.crabType })
  const params = useGet<Record<string, number>>('/api/parameters', undefined, { retry: false })
  const costNormsQuery = useGet<CostNormConfigResponse>('/api/batches/cost-norms', undefined, { retry: false })
  // Không có mức dự phòng ghi cứng: chưa đọc được cấu hình của Quản trị thì chưa cho lưu dự toán.
  const costNorms = costNormsQuery.data ?? null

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
      queryClient.setQueryData([`/api/operators/me/batches/${encodeURIComponent(saved.batchCode)}`, undefined], saved)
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
  const maxQuantity = Math.min(100_000, freeBoxes ?? 100_000)
  const overBoxes = f.plannedQuantity !== null && f.plannedQuantity > maxQuantity
  const tooFewCrabs = f.plannedQuantity !== null && f.plannedQuantity < MIN_MODE_P_QUANTITY
  const bounds = rasCycleBounds(f.crabType)
  const holdingDays = /^\d+$/.test(f.holdingDays) ? Number(f.holdingDays) : null
  const typeName = crabTypeShortLabel(f.crabType)
  const daysError = !f.holdingDays
    ? `Nhập số ngày nuôi ${typeName.toLowerCase()}, từ ${bounds.minDays} đến ${bounds.maxDays} ngày.`
    : holdingDays === null || holdingDays < bounds.minDays || holdingDays > bounds.maxDays
      ? `${typeName} nuôi từ ${bounds.minDays} đến ${bounds.maxDays} ngày. Nhập số nguyên, ví dụ ${bounds.defaultDays}.`
      : undefined
  const showDaysError = daysTouched || attempted
  const supplierNameError = validateSupplierName(f.supplierName)
  const supplierPhoneError = validateVnPhone(f.supplierPhone)
  const normalizedSupplierPhone = normalizeVnPhone(f.supplierPhone)
  const showSupplierNameError = supplierTouched.name || attempted ? supplierNameError : undefined
  const showSupplierPhoneError = supplierTouched.phone || attempted ? supplierPhoneError : undefined
  const today = todayIso()
  const minFundingDate = addDaysIso(today, MIN_FUNDING_WINDOW_DAYS)
  const maxFundingDate = addDaysIso(today, MAX_FUNDING_WINDOW_DAYS)
  const fundingDeadlineError = validateFundingDeadlineDate(f.fundingDeadlineDate, today)
  const showFundingDeadlineError = fundingDeadlineTouched || attempted ? fundingDeadlineError : undefined
  const costMetrics = computeCostPlanMetrics(f.costPlan, f.plannedQuantity, daysError ? null : holdingDays, costNorms)
  const fundingSplit = fundingLimits(costMetrics.targetCapital, costMetrics.minViableCapital, params.data)
  const crabsNeeded = fundingSplit && !fundingSplit.splittable && f.plannedQuantity
    ? crabsNeededToSplit(f.plannedQuantity, (crabs) => computeCostPlanMetrics(f.costPlan, crabs, holdingDays, costNorms), params.data) : null
  const prices = prepareOffers(specs.data, f.offers, costMetrics.inputBracket)
  const deliveryError = f.deliveryRadiusKm == null
    ? `Nhập bán kính giao từ ${MIN_DELIVERY_KM} đến ${MAX_DELIVERY_KM} km.`
    : radiusError(f.deliveryRadiusKm)
  const showDeliveryError = radiusTouched || attempted ? deliveryError : undefined
  const grade2Min = params.data?.Grade2DiscountMinPct ?? 10
  const grade2Max = params.data?.Grade2DiscountMaxPct ?? 20
  const grade2Pct = grade2Cleared ? null : f.grade2DiscountPct ?? params.data?.Grade2DiscountDefaultPct ?? 15
  const grade2Error = grade2Pct == null || grade2Pct < grade2Min || grade2Pct > grade2Max || grade2Pct !== Number(grade2Pct.toFixed(2))
    ? `Nhập từ ${grade2Min}% đến ${grade2Max}%, tối đa 2 chữ số sau dấu phẩy.` : undefined
  const survivalInvalid = f.survivalThresholdPct == null || f.survivalThresholdPct < MIN_SURVIVAL_THRESHOLD_PCT ||
    f.survivalThresholdPct > MAX_SURVIVAL_THRESHOLD_PCT || f.survivalThresholdPct !== Number(f.survivalThresholdPct.toFixed(2))
  const remunInvalid = f.baseRemunerationPct == null || f.baseRemunerationPct < MIN_BASE_REMUNERATION_PCT ||
    f.baseRemunerationPct > MAX_BASE_REMUNERATION_PCT || f.baseRemunerationPct !== Number(f.baseRemunerationPct.toFixed(2))
  const tierPreview = computeRemunerationTiersPreview(f.survivalThresholdPct, f.baseRemunerationPct)
  const planInvalid = !f.title.trim() || !f.plannedQuantity || tooFewCrabs || overBoxes || !!daysError || !!supplierNameError || !!supplierPhoneError
  const formInvalid = planInvalid || costMetrics.errors.length > 0 || !!fundingDeadlineError || !specs.isSuccess || prices.invalid || !!deliveryError || !!grade2Error ||
    survivalInvalid || remunInvalid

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
    if (formInvalid || !f.plannedQuantity || !holdingDays || saveAll.isPending) {
      setAttempted(true)
      if (survivalInvalid || remunInvalid) setTermsOpen(true)
      focusFirstInvalid()
      return
    }

    const batchBody: BatchRequest = {
      title: f.title.trim(),
      crabType: f.crabType,
      plannedQuantity: f.plannedQuantity,
      hasHolding: true,
      holdingDays,
      expectedAvgWeightG: null,
      inputAvgWeightG: costMetrics.inputBracket.midpointG,
      inputWeightBracketId: costMetrics.inputBracket.id,
      expectedGrade: null,
      expectedReceiptDate: null,
      fundingDeadline: fundingDeadlineDateToIso(f.fundingDeadlineDate),
      deliveryRadiusKm: f.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
      dispatchSiteId:
        f.dispatchSiteId && dispatchSites.some((s) => String(s.siteId) === f.dispatchSiteId)
          ? Number(f.dispatchSiteId)
          : dispatchSites.length === 1
            ? dispatchSites[0].siteId
            : null,
      survivalThresholdPct: f.survivalThresholdPct,
      minPreorderRatioPct: 0,
      baseRemunerationPct: f.baseRemunerationPct,
      remunerationTiers: [],
      floorPricePerKg: null,
      grade2DiscountPct: grade2Pct,
      offtakeBuyerPartyId: null,
      supplierPartyId: f.supplierPartyId ?? null,
      supplierName: normalizeSupplierName(f.supplierName),
      supplierPhone: normalizedSupplierPhone,
      settlementBasis: 'StandardCost',
      offers: prices.offers,
    }
    const costBody = costPlanDraftToRequest(f.costPlan, f.plannedQuantity, costMetrics.feed.kg)
    saveAll.mutate({ batchBody, costBody })
  }

  const handleCrabTypeChange = (nextCrabType: string) => {
    if (nextCrabType === f.crabType) return
    setDaysTouched(false)
    const nextBounds = rasCycleBounds(nextCrabType)
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      holdingDays: String(nextBounds.defaultDays),
      costPlan: { ...old.costPlan, seedBracketId: defaultInputWeightBracketId(nextCrabType) },
      offers: {},
    }))
  }

  const handleCostPlanChange = (nextCostPlan: RasCostPlanDraft) => {
    setF((old) => {
      if (nextCostPlan.seedBracketId === old.costPlan.seedBracketId) {
        return { ...old, costPlan: nextCostPlan }
      }
      const nextBracket = inputWeightBracketById(nextCostPlan.seedBracketId, old.crabType)
      const specMap = new Map((specs.data ?? []).map((s) => [s.specCode, s]))
      const prunedOffers: OfferDrafts = {}
      for (const [code, row] of Object.entries(old.offers)) {
        const spec = specMap.get(code)
        if (spec && assessOutputSizeForInput(spec, nextBracket).status === 'blocked_smaller') continue
        prunedOffers[code] = row
      }
      return { ...old, costPlan: nextCostPlan, offers: prunedOffers }
    })
  }

  const showLegacyOilRoe = f.crabType === 'OilRoeCrab' || batch?.crabType === 'OilRoeCrab'
  const crabTypeOptions = showLegacyOilRoe
    ? [
        ...CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label })),
        { value: 'OilRoeCrab', label: 'Cua gạch dầu' },
      ]
    : CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label }))

  const site = dispatchSites.find((s) => String(s.siteId) === f.dispatchSiteId)
    ?? dispatchSites.find((s) => s.isDefault) ?? dispatchSites[0]
  // Góp ý của Admin chỉ còn khi Lô bị trả về; gửi duyệt lại thì máy chủ tự xoá.
  const flags = new Map((batch?.reviewIssues ?? []).map((i) => [i.section, i.note]))
  const sections = [
    { id: 'plan', key: 'Plan', title: 'Kế hoạch nuôi', done: !planInvalid && !fundingDeadlineError },
    { id: 'costs', key: 'Costs', title: 'Chi phí cả vụ', done: !costMetrics.errors.length },
    { id: 'prices', key: 'Prices', title: 'Giá bán & giao hàng', done: !prices.invalid && !deliveryError },
    { id: 'share', key: 'Share', title: 'Chia tiền lời', done: !survivalInvalid && !remunInvalid },
  ]

  return (
    <div className="bf-body">
      <nav className="bf-jump" aria-label="Nội dung lô">
        {sections.map(({ id, key, title, done }, i) => (
          <button
            type="button"
            key={id}
            className={flags.has(key) ? 'is-flagged' : done ? 'is-done' : ''}
            onClick={() => document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' })}
          >
            {flags.has(key) ? <AlertTriangle size={16} weight="fill" aria-label="Admin yêu cầu sửa" /> : done ? <CheckCircle size={16} weight="fill" aria-label="Đã điền" /> : <span>{i + 1}</span>}
            {title}
          </button>
        ))}
      </nav>
      <div className="bf-layout"><FormErrors error={saveAll.error}>
      <form id="bf-setup" ref={formRef} className="bf-main" onSubmit={submit} noValidate>
        <div id="plan" className={flags.has('Plan') ? 'is-flagged' : undefined}>
          <SectionFlag note={flags.get('Plan')} />
          <OpPanel title="Kế hoạch nuôi">
            <div className="bf-site">
              <MapPin size={22} />
              <div>
                <b>{site?.name ?? 'Trại chính'}</b>
                <span>{operatorName}</span>
              </div>
              <a href={freeBoxes === 0 ? '/operator/boxes?wizard=1' : '/operator/boxes'}>
                {freeBoxes === null ? 'Xem hộp nuôi' : freeBoxes === 0 ? 'Thêm hộp nuôi' : `${freeBoxes.toLocaleString('vi-VN')} hộp trống`}
                <ArrowUpRight size={15} />
              </a>
            </div>

            {dispatchSites.length >= 2 && (
              <Field name="dispatchSiteId" label="Trại nuôi" required>
                <SelectMenu
                  aria-label="Trại nuôi"
                  value={f.dispatchSiteId}
                  onChange={(v) => set('dispatchSiteId', v)}
                  options={[
                    { value: '', label: 'Trại chính mặc định' },
                    ...dispatchSites.map((s) => ({
                      value: String(s.siteId),
                      label: s.name,
                      sub: s.latitude === null ? 'Chưa có toạ độ' : undefined,
                      disabled: s.latitude === null,
                    })),
                  ]}
                />
              </Field>
            )}

            {sites.isSuccess &&
              !dispatchSites.some((site) => site.latitude != null && site.longitude != null) && (
                <OpNote tone="info">
                  <a className="op-link" href="/register-operator#primary-farm-location">
                    Xác nhận vị trí trại chính
                  </a>{' '}
                  để tính khoảng cách giao hàng cho Lô.
                </OpNote>
              )}

            <div className="bf-pair">
              <Field name="crabType" htmlFor="bf-crab-type" label="Loại cua" required>
                <SelectMenu
                  id="bf-crab-type"
                  aria-label="Loại cua"
                  value={f.crabType}
                  onChange={handleCrabTypeChange}
                  options={crabTypeOptions}
                />
              </Field>

              <Field name="title"
                label="Tên lô"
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

            <div className="bf-pair bf-counts">
              <div className={`op-field ${overBoxes || ((qtyTouched || attempted) && (!f.plannedQuantity || tooFewCrabs)) ? 'is-error' : ''}`}>
                <div className="bf-field-head">
                  <label className="op-label" htmlFor="bf-qty">
                    Số cua nuôi
                    <b className="op-danger" aria-hidden="true">*</b>
                  </label>
                  <InfoTip
                    align="start"
                    label="Giải thích số cua nuôi"
                    text={
                      freeBoxes !== null && freeBoxes >= MIN_MODE_P_QUANTITY
                        ? `Từ ${MIN_MODE_P_QUANTITY} đến ${maxQuantity.toLocaleString('vi-VN')} con (theo số hộp trống hiện có của trại).`
                        : `Tối thiểu ${MIN_MODE_P_QUANTITY} con cho một lô.`
                    }
                  />
                </div>
                <NumberInput
                  id="bf-qty"
                  min={1}
                  unit="con"
                  aria-label="Số cua nuôi"
                  aria-invalid={overBoxes || ((qtyTouched || attempted) && (!f.plannedQuantity || tooFewCrabs))}
                  aria-describedby={overBoxes || ((qtyTouched || attempted) && (!f.plannedQuantity || tooFewCrabs)) ? 'bf-qty-error' : undefined}
                  placeholder="Số lượng"
                  value={f.plannedQuantity}
                  onBlur={() => setQtyTouched(true)}
                  onChange={(v) => set('plannedQuantity', v)}
                />
                {overBoxes ? (
                  <span id="bf-qty-error" className="op-field__error">
                    Tối đa {maxQuantity.toLocaleString('vi-VN')} con cho lô này.{' '}
                    <a className="op-link" href="/operator/boxes">
                      Xem sơ đồ hộp →
                    </a>
                  </span>
                ) : (qtyTouched || attempted) && (!f.plannedQuantity || tooFewCrabs) ? (
                  <span id="bf-qty-error" className="op-field__error">
                    {!f.plannedQuantity
                      ? `Nhập số cua nuôi (tối thiểu ${MIN_MODE_P_QUANTITY} con).`
                      : `Số cua nuôi tối thiểu là ${MIN_MODE_P_QUANTITY} con cho một lô.`}
                  </span>
                ) : null}
              </div>

              <div className={`op-field ${showDaysError && daysError ? 'is-error' : ''}`}>
                <div className="bf-field-head">
                  <label className="op-label" htmlFor="bf-days">
                    Số ngày nuôi
                    <b className="op-danger" aria-hidden="true">*</b>
                  </label>
                  <InfoTip
                    align="start"
                    label="Giải thích số ngày nuôi"
                    text={`${typeName} · từ ${bounds.minDays} đến ${bounds.maxDays} ngày (mặc định ${bounds.defaultDays} ngày).`}
                  />
                </div>
                <span className="op-affix">
                  <Input
                    id="bf-days"
                    inputMode="numeric"
                    aria-label="Số ngày nuôi"
                    aria-invalid={showDaysError && !!daysError}
                    aria-describedby={showDaysError && daysError ? 'bf-days-error' : undefined}
                    value={f.holdingDays}
                    placeholder={String(bounds.defaultDays)}
                    onFocus={(e) => e.target.select()}
                    onBlur={() => setDaysTouched(true)}
                    onChange={(e) => {
                      setDaysTouched(false)
                      set('holdingDays', e.target.value)
                    }}
                  />
                  <span>ngày</span>
                </span>
                {showDaysError && daysError && (
                  <span id="bf-days-error" className="op-field__error">{daysError}</span>
                )}
              </div>
            </div>
            <div className="bf-funding-deadline">
              <div className={`op-field ${showFundingDeadlineError ? 'is-error' : ''}`}>
                <div className="bf-field-head">
                  <label className="op-label" htmlFor="bf-funding-deadline">
                    Hạn góp vốn
                    <b className="op-danger" aria-hidden="true">*</b>
                  </label>
                  <InfoTip
                    align="start"
                    label="Giải thích hạn góp vốn"
                    text={`Chọn từ ${isoToDmy(minFundingDate)} đến ${isoToDmy(maxFundingDate)} (${MIN_FUNDING_WINDOW_DAYS}–${MAX_FUNDING_WINDOW_DAYS} ngày tới). Đủ 100% vốn mục tiêu có thể bấm mở lô sớm; tới hạn nếu đạt vốn tối thiểu (80%) hệ thống tự chạy lô, không đủ sẽ tự huỷ và hoàn 100% tiền.`}
                  />
                </div>
                <DateInput
                  id="bf-funding-deadline"
                  aria-label="Hạn góp vốn"
                  value={f.fundingDeadlineDate}
                  min={minFundingDate}
                  max={maxFundingDate}
                  aria-invalid={!!showFundingDeadlineError}
                  aria-describedby={showFundingDeadlineError ? 'bf-funding-deadline-error' : 'bf-funding-deadline-hint'}
                  onChange={(isoDate) => {
                    setFundingDeadlineTouched(true)
                    set('fundingDeadlineDate', isoDate)
                  }}
                />
                {showFundingDeadlineError ? (
                  <span id="bf-funding-deadline-error" className="op-field__error">
                    {showFundingDeadlineError}
                  </span>
                ) : (
                  <span id="bf-funding-deadline-hint" className="op-field__hint">
                    Từ {isoToDmy(minFundingDate)} đến {isoToDmy(maxFundingDate)} ({MIN_FUNDING_WINDOW_DAYS}–{MAX_FUNDING_WINDOW_DAYS} ngày tới)
                  </span>
                )}
              </div>
            </div>
            <div className="bf-supplier">
              <div className="bf-supplier__head">
                <span className="bf-supplier__title">Nhà cung cấp cua đầu vào</span>
                <InfoTip
                  align="start"
                  label="Giải thích thông tin nhà cung cấp cua đầu vào"
                  text="Khai tên vựa hoặc cơ sở bán cua đầu vào và số điện thoại liên hệ để truy xuất nguồn gốc."
                />
              </div>
              <div className="bf-pair">
                <Field name="supplierName" label="Tên nơi cung cấp cua" required error={showSupplierNameError} descriptionId="bf-supplier-name-error">
                  <Input
                    aria-label="Tên nơi cung cấp cua"
                    value={f.supplierName}
                    maxLength={200}
                    placeholder="VD: Vựa Hải Sản Ông Giàu (Thủ Đức), Chợ đầu mối Thủ Đức"
                    aria-invalid={!!showSupplierNameError}
                    aria-describedby={showSupplierNameError ? 'bf-supplier-name-error' : undefined}
                    onBlur={() => setSupplierTouched((t) => ({ ...t, name: true }))}
                    onChange={(e) => {
                      const nextName = e.target.value
                      setF((old) => ({ ...old, supplierName: nextName, supplierPartyId: null }))
                    }}
                  />
                </Field>
                <Field name="supplierPhone" label="Số điện thoại nhà cung cấp" required error={showSupplierPhoneError} descriptionId="bf-supplier-phone-error">
                  <Input
                    type="tel"
                    inputMode="tel"
                    aria-label="Số điện thoại nhà cung cấp"
                    value={f.supplierPhone}
                    maxLength={15}
                    placeholder="VD: 0912 345 xxx"
                    aria-invalid={!!showSupplierPhoneError}
                    aria-describedby={showSupplierPhoneError ? 'bf-supplier-phone-error' : undefined}
                    onBlur={() => {
                      setSupplierTouched((t) => ({ ...t, phone: true }))
                      setF((old) => ({ ...old, supplierPhone: formatVnPhone(old.supplierPhone) }))
                    }}
                    onChange={(e) => {
                      const nextPhone = e.target.value
                      setF((old) => ({ ...old, supplierPhone: nextPhone, supplierPartyId: null }))
                    }}
                  />
                </Field>
              </div>
            </div>
          </OpPanel>
        </div>

        <div id="costs" className={flags.has('Costs') ? 'is-flagged' : undefined}>
          <SectionFlag note={flags.get('Costs')} />
          <CostPlanEditor
            crabType={f.crabType}
            value={f.costPlan}
            onChange={handleCostPlanChange}
            metrics={costMetrics}
            investorSaleDays={costNorms?.investorSaleDays ?? 0}
            showMissing={attempted}
          />
        </div>

        <div id="prices" className={flags.has('Prices') ? 'is-flagged' : undefined}>
          <SectionFlag note={flags.get('Prices')} />
          <OpPanel
            title="Giá bán sỉ và giao hàng"
            titleExtra={
              <InfoTip
                align="start"
                label="Giải thích cách nhập giá bán sỉ"
                text={`Nhập giá cho ít nhất một khoảng khối lượng phù hợp với cua đầu vào ${costMetrics.inputBracket.label}. Để trống khoảng bạn không bán.`}
              />
            }
          >
            <QueryView query={specs}>
              {() => <BatchOffersEditor key={f.crabType} prices={prices} value={f.offers}
                onChange={(next) => set('offers', next)} costPerCrab={costMetrics.costPerCrab}
                inputBracket={costMetrics.inputBracket} showMissing={attempted} />}
            </QueryView>
            <div className="bf-radius">
              <div className="bf-field-head">
                <label htmlFor="bf-grade2">Giảm giá cua loại 2</label>
                <InfoTip
                  align="start"
                  label="Giải thích giảm giá cua loại 2"
                  text="Cua loại 2 là cua duyệt bán nhưng chưa đủ thịt hoặc gạch. Giá bằng giá cua Đạt cùng khoảng cân trừ tỷ lệ này. Nhà đầu tư thấy mức giảm trước khi góp vốn và bạn không đổi được lúc bán."
                />
              </div>
              <Field name="grade2DiscountPct" label="Giảm giá cua loại 2" className="bf-radius-field" error={grade2Error} descriptionId="bf-grade2-error"
                hint={!grade2Error && grade2Pct != null && prices.offers[0]?.pricePerKg
                  ? `Cua Đạt ${formatVnd(prices.offers[0].pricePerKg)}/kg thì cua loại 2 bán ${formatVnd(grade2Price(prices.offers[0].pricePerKg, grade2Pct))}/kg` : undefined}>
                <DecimalInput id="bf-grade2" unit="%" value={grade2Pct} aria-label="Giảm giá cua loại 2"
                  aria-invalid={!!grade2Error} aria-describedby="bf-grade2-error"
                  onChange={(v) => { setGrade2Cleared(v == null); set('grade2DiscountPct', v) }} />
              </Field>
            </div>
            <div className="bf-radius">
              <div className="bf-field-head">
                <label htmlFor="bf-radius">Bán kính giao hàng</label>
                <InfoTip
                  align="start"
                  label="Giải thích bán kính giao hàng"
                  text={`Từ ${MIN_DELIVERY_KM} đến ${MAX_DELIVERY_KM} km. Giá bán đã gồm phí giao trong phạm vi này.`}
                />
              </div>
              <Field name="deliveryRadiusKm" label="Bán kính giao hàng" className="bf-radius-field"
                error={showDeliveryError} descriptionId="bf-radius-error">
                <NumberInput id="bf-radius" unit="km" value={f.deliveryRadiusKm} aria-label="Bán kính giao hàng"
                  aria-invalid={!!showDeliveryError} aria-describedby={showDeliveryError ? 'bf-radius-error' : undefined}
                  onBlur={() => setRadiusTouched(true)}
                  onChange={(v) => set('deliveryRadiusKm', v)} />
              </Field>
            </div>
          </OpPanel>
        </div>

        <div id="share" className={flags.has('Share') ? 'is-flagged' : undefined}>
          <SectionFlag note={flags.get('Share')} />
          <OpPanel
            title="Chia tiền lời"
            titleExtra={
              <InfoTip
                align="start"
                label="Giải thích cách tính tiền lời"
                text="Tiền lời là tiền thực thu sau khi trừ phí nền tảng và chi phí chuẩn được duyệt. Nếu hòa vốn hoặc lỗ, người nuôi không nhận phần chia."
              />
            }
          >
            {!survivalInvalid && !remunInvalid && <table className="bf-shares">
              <thead>
                <tr>
                  <th>
                    <span className="bf-label-with-tip">
                      Tỷ lệ cua sống
                      <InfoTip
                        align="start"
                        label="Giải thích cách tính tỷ lệ sống"
                        text="Tỷ lệ sống tính trên số cua được cấp vốn và đạt kiểm tra đầu vào. Ví dụ, nhận 100 con và chết 15 con trong vụ thì tỷ lệ sống là 85%."
                      />
                    </span>
                  </th>
                  <th>Người nuôi</th>
                  <th>Nhà đầu tư</th>
                </tr>
              </thead>
              <tbody>
                {tierPreview.tiers.slice().reverse().map((tier) => (
                  <tr key={tier.key}>
                    <th scope="row">{tier.key === 'full' ? `Từ ${tier.fromPct.toLocaleString('vi-VN')}%`
                      : tier.key === 'half' ? `${tier.fromPct}% đến dưới ${tier.toPct.toLocaleString('vi-VN')}%` : `Dưới ${tier.toPct}%`}</th>
                    <td>{tier.operatorPct.toLocaleString('vi-VN')}%</td>
                    <td>{tier.investorPct.toLocaleString('vi-VN')}%</td>
                  </tr>
                ))}
              </tbody>
            </table>}
            <button type="button" className="bf-adjust" aria-expanded={termsOpen}
              onClick={() => setTermsOpen(!termsOpen)}>
              {termsOpen ? 'Thu gọn' : 'Điều chỉnh tỷ lệ'} <ChevronDown size={16} />
            </button>
            {termsOpen && (
              <div className="bf-pair">
                <Field name="survivalThresholdPct" label="Tỷ lệ sống để nhận đủ công" required
                  error={survivalInvalid ? 'Nhập từ 75% đến 95%, tối đa 2 chữ số sau dấu phẩy.' : undefined}>
                  <DecimalInput unit="%" value={f.survivalThresholdPct} onChange={(v) => set('survivalThresholdPct', v)} />
                </Field>
                <Field name="baseRemunerationPct" label="Phần lời tối đa của người nuôi" required
                  error={remunInvalid ? 'Nhập từ 10% đến 30%, tối đa 2 chữ số sau dấu phẩy.' : undefined}>
                  <DecimalInput unit="%" value={f.baseRemunerationPct} onChange={(v) => set('baseRemunerationPct', v)} />
                </Field>
              </div>
            )}
          </OpPanel>
        </div>
      </form>

      <aside className="bf-rail">
        <CrabCostCard metrics={costMetrics} quantity={f.plannedQuantity ?? 0} holdingDays={daysError ? 0 : holdingDays ?? 0} />
        <div className="bf-capital-rail" aria-label="Dự kiến vốn gọi của lô">
          <div className="bf-rail-hero">
            <span className="bf-label-with-tip">
              Vốn tối đa / mục tiêu (100%)
              <InfoTip
                align="end"
                label="Giải thích cách tính vốn tối đa"
                text="Bằng chi phí chuẩn mỗi con (tổng 3 khoản chi ÷ số cua nuôi, làm tròn lên tới đồng) nhân với tổng số cua nuôi. Hệ thống khoá trần tại mức này để lô không gọi thừa vốn."
              />
            </span>
            <strong>{costMetrics.targetCapital > 0 ? formatVnd(costMetrics.targetCapital) : '—'}</strong>
            <small>
              {costMetrics.targetCapital > 0 && f.plannedQuantity
                ? `${f.plannedQuantity.toLocaleString('vi-VN')} con · ${formatVnd(costMetrics.costPerCrab)}/con`
                : 'Tự tính từ tổng chi phí cả vụ'}
            </small>
          </div>

          <div className="bf-rail-min">
            <span className="bf-label-with-tip">
              Vốn tối thiểu mở lô ({MODE_P_MIN_VIABLE_RATIO_PCT}%)
              <InfoTip
                align="end"
                label="Giải thích cách tính vốn tối thiểu"
                text="Bằng 80% số cua nuôi (làm tròn lên nguyên con) nhân với chi phí chuẩn mỗi con. Trước hạn gọi vốn, lô phải đạt ít nhất mức này mới bắt đầu nuôi; nếu không đủ hệ thống tự hoàn 100% tiền cho nhà đầu tư."
              />
            </span>
            <strong>{costMetrics.minViableCapital > 0 ? formatVnd(costMetrics.minViableCapital) : '—'}</strong>
            <small>
              {costMetrics.minViableCapital > 0
                ? `Từ ${costMetrics.minViableCrabs.toLocaleString('vi-VN')} con · đạt mức này lô mới mở`
                : 'Tự tính khi nhập đủ số cua và chi phí'}
            </small>
            {fundingSplit && !fundingSplit.splittable && (
              <p className="bf-warning" role="status">
                Lô quá nhỏ để chia cho nhiều nhà đầu tư nên chưa gửi duyệt được.
                {crabsNeeded && ` Với giá đang nhập cần từ ${crabsNeeded.toLocaleString('vi-VN')} con.`}
              </p>
            )}
          </div>
        </div>
        <ErrorNote error={saveAll.error} />
        <div className="bf-sticky" role="region" aria-label="Thanh hành động">
          <span className="bf-status" role="status">
            {attempted && formInvalid ? <button type="button" onClick={focusFirstInvalid}>Kiểm tra mục còn thiếu</button>
              : savedAt ? <><Clock size={15} /> Đã lưu nháp lúc {savedAt}</> : 'Bản nháp trên thiết bị này'}
          </span>
          <OpBtn type="button" variant="ghost" onClick={saveDraftNow}><Save size={16} /> Lưu nháp</OpBtn>
          <OpBtn type="submit" form="bf-setup" disabled={saveAll.isPending}>
            {saveAll.isPending ? 'Đang lưu…' : 'Tiếp tục'} <ArrowRight size={16} />
          </OpBtn>
        </div>
      </aside>
      </FormErrors></div>
    </div>
  )
}
