import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowRight, ArrowUpRight, CheckCircle, ChevronDown, Clock, MapPin, Plus, Save } from '../../shared/ui/icons'
import type {
  BatchRequest,
  BatchResponse,
  CostNormConfigResponse,
  CostPlanRequest,
  PartyResponse,
  PartySiteResponse,
  PartySummaryResponse,
  SpecResponse,
} from '../../shared/api/api.gen'
import QuickAddPartnerDialog from '../../shared/party/QuickAddPartnerDialog'
import { http } from '../../shared/api/http'
import { DEFAULT_DELIVERY_KM, radiusError } from '../../shared/lib/delivery'
import {
  DecimalInput,
  Field,
  Input,
  NumberInput,
  OpBtn,
  OpNote,
  OpPanel,
  QueryView,
  Select,
  errorMessage,
  toast,
  useGet,
} from '../../shared/ui/console'
import BatchOffersEditor, { prepareOffers, type OfferDrafts } from './BatchOffersEditor'
import CostPlanEditor from './CostPlanEditor'
import {
  restoreCostDraft,
  computeCostPlanMetrics,
  costPlanDraftToRequest,
  initialCostPlanDraft,
  type RasCostPlanDraft,
} from './costPlanLogic'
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
  computeRemunerationTiersPreview,
  crabTypeShortLabel,
  rasCycleBounds,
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
  costPlan: RasCostPlanDraft
  supplierPartyId: string
  supplierPriceValidUntil: string
  supplierAgreementNote: string
  offers: OfferDrafts
  deliveryRadiusKm: number | null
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
  return {
    dispatchSiteId: b?.dispatchSite ? String(b.dispatchSite.siteId) : '',
    crabType,
    title: b?.title ?? defaultBatchTitle(),
    plannedQuantity: b?.plannedQuantity ?? null,
    holdingDays: String(b?.holdingDays ?? bounds.defaultDays),
    costPlan,
    supplierPartyId: b?.supplierTerms?.supplierPartyId ? String(b.supplierTerms.supplierPartyId) : '',
    supplierPriceValidUntil: b?.supplierTerms?.priceValidUntil ?? '',
    supplierAgreementNote: b?.supplierTerms?.agreementNote ?? '',
    offers,
    deliveryRadiusKm: b?.deliveryRadiusKm ?? DEFAULT_DELIVERY_KM,
    survivalThresholdPct: b?.survivalThresholdPct ?? DEFAULT_SURVIVAL_THRESHOLD_PCT,
    baseRemunerationPct: b?.baseRemunerationPct ?? DEFAULT_BASE_REMUNERATION_PCT,
  }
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
        deliveryRadiusKm: restored.current.form.deliveryRadiusKm,
        supplierPartyId: restored.current.form.supplierPartyId ?? '',
        supplierPriceValidUntil: restored.current.form.supplierPriceValidUntil ?? '',
        supplierAgreementNote: restored.current.form.supplierAgreementNote ?? '',
        offers: Object.fromEntries(Object.entries(restored.current.form.offers).filter(([, row]) => row?.pricePerKg != null)),
        survivalThresholdPct: restored.current.form.survivalThresholdPct ?? base.survivalThresholdPct,
        baseRemunerationPct: restored.current.form.baseRemunerationPct ?? base.baseRemunerationPct,
        crabType: restoredCrabType,
        costPlan: restoreCostDraft(restored.current.form.costPlan),
      }
    }
    return base
  })
  const [daysTouched, setDaysTouched] = useState(false)
  const [termsOpen, setTermsOpen] = useState(false)
  const [attempted, setAttempted] = useState(false)
  const [savedAt, setSavedAt] = useState<string>(() => restored.current?.savedAt ?? '')
  const [proofFile, setProofFile] = useState<File | null>(null)
  const [addingSupplier, setAddingSupplier] = useState(false)
  const [extraSuppliers, setExtraSuppliers] = useState<PartyResponse[]>([])

  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const availableBoxes = useGet<FarmBoxPage>('/api/boxes', { status: 'Available', pageSize: 1 }, { retry: false })
  const specs = useGet<SpecResponse[]>('/api/specs', { crabType: f.crabType })
  const costNormsQuery = useGet<CostNormConfigResponse>('/api/batches/cost-norms', undefined, { retry: false })
  const suppliersQuery = useGet<PartySummaryResponse[]>('/api/parties/directory', { roleType: 'Supplier' }, { retry: false })
  const publicParams = useGet<Record<string, number>>('/api/parameters', undefined, { retry: false })
  const costNorms = costNormsQuery.data ?? DEFAULT_COST_NORM_CONFIG

  const saveAll = useMutation<BatchResponse, unknown, { batchBody: BatchRequest; costBody: CostPlanRequest; file: File | null }>({
    retry: false,
    mutationFn: async ({ batchBody, costBody, file }) => {
      const existingCode = createdCodeRef.current ?? batch?.batchCode ?? null
      const savedBatch = existingCode
        ? (await http.put<BatchResponse>(`/api/batches/${encodeURIComponent(existingCode)}`, batchBody)).data
        : (await http.post<BatchResponse>('/api/batches', batchBody)).data
      createdCodeRef.current = savedBatch.batchCode
      let latest = (
        await http.put<BatchResponse>(
          `/api/batches/${encodeURIComponent(savedBatch.batchCode)}/cost-plan`,
          costBody,
        )
      ).data
      if (file) {
        const form = new FormData()
        form.append('file', file)
        if (f.supplierPriceValidUntil) form.append('priceValidUntil', f.supplierPriceValidUntil)
        if (f.supplierAgreementNote.trim()) form.append('note', f.supplierAgreementNote.trim())
        latest = (
          await http.post<BatchResponse>(
            `/api/batches/${encodeURIComponent(savedBatch.batchCode)}/supplier-agreement-proof`,
            form,
          )
        ).data
      }
      return latest
    },
    onSuccess: (saved) => {
      setProofFile(null)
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
  const bounds = rasCycleBounds(f.crabType)
  const holdingDays = /^\d+$/.test(f.holdingDays) ? Number(f.holdingDays) : null
  const typeName = crabTypeShortLabel(f.crabType)
  const daysError = !f.holdingDays
    ? `Nhập số ngày nuôi ${typeName.toLowerCase()}, từ ${bounds.minDays} đến ${bounds.maxDays} ngày.`
    : holdingDays === null || holdingDays < bounds.minDays || holdingDays > bounds.maxDays
      ? `${typeName} nuôi từ ${bounds.minDays} đến ${bounds.maxDays} ngày. Nhập số nguyên, ví dụ ${bounds.defaultDays}.`
      : undefined
  const showDaysError = daysTouched || attempted
  const costMetrics = computeCostPlanMetrics(f.costPlan, f.plannedQuantity, daysError ? null : holdingDays, costNorms)
  const prices = prepareOffers(specs.data, f.offers)
  const deliveryError = f.deliveryRadiusKm == null ? 'Nhập bán kính giao hàng.' : radiusError(f.deliveryRadiusKm)
  const survivalInvalid = f.survivalThresholdPct == null || f.survivalThresholdPct < MIN_SURVIVAL_THRESHOLD_PCT ||
    f.survivalThresholdPct > MAX_SURVIVAL_THRESHOLD_PCT || f.survivalThresholdPct !== Number(f.survivalThresholdPct.toFixed(2))
  const remunInvalid = f.baseRemunerationPct == null || f.baseRemunerationPct < MIN_BASE_REMUNERATION_PCT ||
    f.baseRemunerationPct > MAX_BASE_REMUNERATION_PCT || f.baseRemunerationPct !== Number(f.baseRemunerationPct.toFixed(2))
  const tierPreview = computeRemunerationTiersPreview(f.survivalThresholdPct, f.baseRemunerationPct)
  const supplierOptions = [
    ...(suppliersQuery.data ?? []),
    ...extraSuppliers
      .filter((p) => !(suppliersQuery.data ?? []).some((s) => s.partyId === p.partyId))
      .map((p) => ({
        partyId: p.partyId,
        partyCode: p.partyCode,
        legalName: p.legalName,
        partyType: p.partyType,
        verificationStatus: p.verificationStatus,
        activeRoles: p.roles.filter((r) => r.status === 'Active').map((r) => r.roleType),
      })),
  ]
  const selectedSupplier = supplierOptions.find((s) => String(s.partyId) === f.supplierPartyId)
  const supplierRequired = (batch?.sourcingTermsVersion ?? 2) === 2
  const supplierError = supplierRequired && !f.supplierPartyId ? 'Chọn nhà cung cấp duy nhất cho Lô này.' : undefined
  const replacementHours = publicParams.data?.SupplierReplacementWindowHours ?? batch?.supplierTerms?.replacementWindowHours ?? 24
  const creditDays = publicParams.data?.SupplierCreditDays ?? batch?.supplierTerms?.creditDays ?? 7
  const hasUploadedAgreement = !!batch?.supplierTerms?.agreementDocId || !!proofFile

  const planInvalid = !f.title.trim() || !f.plannedQuantity || overBoxes || !!daysError
  const formInvalid = planInvalid || costMetrics.errors.length > 0 || !!supplierError || !specs.isSuccess || prices.invalid || !!deliveryError ||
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
      expectedGrade: null,
      expectedReceiptDate: null,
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
      offtakeBuyerPartyId: null,
      settlementBasis: 'StandardCost',
      supplierPartyId: f.supplierPartyId ? Number(f.supplierPartyId) : null,
      inputWeightBracketId: f.costPlan.seedBracketId,
      supplierPriceValidUntil: f.supplierPriceValidUntil || null,
      supplierAgreementNote: f.supplierAgreementNote.trim() || null,
      offers: prices.offers,
    }
    const costBody = costPlanDraftToRequest(f.costPlan, f.plannedQuantity)
    saveAll.mutate({ batchBody, costBody, file: proofFile })
  }

  const handleCrabTypeChange = (nextCrabType: string) => {
    if (nextCrabType === f.crabType) return
    setDaysTouched(false)
    const nextBounds = rasCycleBounds(nextCrabType)
    setF((old) => ({
      ...old,
      crabType: nextCrabType,
      holdingDays: String(nextBounds.defaultDays),
      offers: {},
    }))
  }

  const showLegacyOilRoe = f.crabType === 'OilRoeCrab' || batch?.crabType === 'OilRoeCrab'
  const crabTypeOptions = showLegacyOilRoe
    ? [...CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label })), { value: 'OilRoeCrab', label: 'Cua gạch dầu' }]
    : CA_MAU_CRAB_ARCHETYPES.map((a) => ({ value: a.value, label: a.label }))

  const site = dispatchSites.find((s) => String(s.siteId) === f.dispatchSiteId)
    ?? dispatchSites.find((s) => s.isDefault) ?? dispatchSites[0]
  const sections = [
    { id: 'plan', title: 'Kế hoạch nuôi', done: !planInvalid,
      detail: [typeName, f.plannedQuantity && `${f.plannedQuantity.toLocaleString('vi-VN')} con`, !daysError && `${holdingDays} ngày`].filter(Boolean).join(' · ') },
    { id: 'costs', title: 'Chi phí cả vụ', done: !costMetrics.errors.length,
      detail: `${[f.costPlan.seedPricePerKg, f.costPlan.feedAmount, f.costPlan.utilitiesAmount].filter(Boolean).length}/3 khoản chi` },
    { id: 'prices', title: 'Giá bán và giao hàng', done: !prices.invalid && !deliveryError,
      detail: prices.offers.length ? `${prices.offers.length} giá bán · ${f.deliveryRadiusKm ?? '—'} km` : 'Chưa nhập giá bán' },
    { id: 'share', title: 'Chia tiền lời', done: !survivalInvalid && !remunInvalid,
      detail: survivalInvalid || remunInvalid ? 'Kiểm tra tỷ lệ' : `Công nuôi tối đa ${tierPreview.fullOperatorPct.toLocaleString('vi-VN')}%` },
  ]

  return (
    <div className="bf-layout">
      <form id="bf-setup" ref={formRef} className="bf-main" onSubmit={submit} noValidate>
        <div id="plan">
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

            <div className="bf-pair">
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
              <Field
                label="Số cua nuôi"
                required
                error={
                  overBoxes ? (
                    <>
                      Tối đa {maxQuantity.toLocaleString('vi-VN')} con cho lô này.{' '}
                      <a className="op-link" href="/operator/boxes">
                        Xem sơ đồ hộp →
                      </a>
                    </>
                  ) : attempted && (!f.plannedQuantity || f.plannedQuantity < 1) ? (
                    'Nhập ít nhất 1 con.'
                  ) : undefined
                }
              >
                <NumberInput
                  min={1}
                  unit="con"
                  aria-label="Số cua nuôi"
                  placeholder="Số lượng"
                  value={f.plannedQuantity}
                  onChange={(v) => set('plannedQuantity', v)}
                />
              </Field>

              <Field label="Số ngày nuôi" required descriptionId="bf-days-help"
                hint={`${typeName} · ${bounds.minDays}–${bounds.maxDays} ngày`}
                error={showDaysError ? daysError : undefined}>
                <span className="op-affix">
                  <Input inputMode="numeric" aria-label="Số ngày nuôi" aria-describedby="bf-days-help"
                    aria-invalid={showDaysError && !!daysError}
                    value={f.holdingDays} placeholder={String(bounds.defaultDays)}
                    onFocus={(e) => e.target.select()}
                    onBlur={() => setDaysTouched(true)}
                    onChange={(e) => {
                      setDaysTouched(false)
                      set('holdingDays', e.target.value)
                    }} />
                  <span>ngày</span>
                </span>
              </Field>
            </div>
          </OpPanel>
        </div>

        <div id="costs">
          <CostPlanEditor
            value={f.costPlan}
            onChange={(next) => set('costPlan', next)}
            metrics={costMetrics}
            showMissing={attempted}
            seedExtra={supplierRequired ? (
              <div className="op-stack" style={{ marginTop: 12, paddingTop: 12, borderTop: '1px solid var(--line, #e6e1d6)' }}>
                <Field
                  label="Nhà cung cấp duy nhất"
                  required
                  error={attempted ? supplierError : undefined}
                  descriptionId="bf-supplier-error"
                  hint={selectedSupplier && selectedSupplier.verificationStatus !== 'Verified'
                    ? 'Nhà cung cấp mới chưa được Admin xác minh — cần Admin xác minh trước khi gửi duyệt.'
                    : 'Chỉ định 1 vựa cung cấp cho toàn bộ cua đầu vào của Lô.'}
                >
                  <div className="op-inline" style={{ alignItems: 'stretch', gap: 8 }}>
                    <Select
                      aria-label="Nhà cung cấp duy nhất"
                      value={f.supplierPartyId}
                      aria-invalid={attempted && !!supplierError}
                      aria-describedby={attempted && supplierError ? 'bf-supplier-error' : undefined}
                      onChange={(e) => set('supplierPartyId', e.target.value)}
                    >
                      <option value="">Chọn nhà cung cấp</option>
                      {supplierOptions.map((s) => (
                        <option key={s.partyId} value={String(s.partyId)}>
                          {s.legalName}{s.verificationStatus !== 'Verified' ? ' (chờ Admin xác minh)' : ''}
                        </option>
                      ))}
                    </Select>
                    <OpBtn type="button" variant="ghost" onClick={() => setAddingSupplier(true)}>
                      <Plus size={15} /> Đề nghị thêm vựa
                    </OpBtn>
                  </div>
                </Field>

                <div className="bf-pair">
                  <Field
                    label="Chứng từ thoả thuận vựa (PDF/Ảnh)"
                    hint={batch?.supplierTerms?.agreementDocId
                      ? 'Đã có chứng từ thoả thuận đã tải lên. Chọn tệp mới nếu muốn thay thế.'
                      : 'Tải bảng báo giá hoặc biên bản thoả thuận trước khi gửi duyệt.'}
                  >
                    <input
                      type="file"
                      accept=".pdf,image/*"
                      aria-label="Chứng từ thoả thuận vựa"
                      onChange={(e) => setProofFile(e.target.files?.[0] ?? null)}
                    />
                    {(proofFile || hasUploadedAgreement) && (
                      <small className="rd-muted" style={{ display: 'block', marginTop: 4 }}>
                        {proofFile
                          ? `Đã chọn tệp: ${proofFile.name}`
                          : 'Đã lưu chứng từ thoả thuận trên hệ thống.'}
                      </small>
                    )}
                  </Field>
                  <Field label="Hiệu lực báo giá tới ngày" hint="Để trống nếu không giới hạn ngày hiệu lực báo giá.">
                    <Input
                      type="date"
                      aria-label="Hiệu lực báo giá tới ngày"
                      value={f.supplierPriceValidUntil}
                      min={todayIso()}
                      onChange={(e) => set('supplierPriceValidUntil', e.target.value)}
                    />
                  </Field>
                </div>

                <Field label="Ghi chú thoả thuận với vựa">
                  <Input
                    value={f.supplierAgreementNote}
                    maxLength={300}
                    placeholder="Ví dụ: Giao tại trại Long Bình, bù đủ nếu thiếu đạt chuẩn"
                    onChange={(e) => set('supplierAgreementNote', e.target.value)}
                  />
                </Field>

                <OpNote tone="info">
                  Điều khoản mua nguồn: thời hạn giao bù <b>{replacementHours} giờ</b> · hạn công nợ vựa <b>{creditDays} ngày</b>.
                  {' '}Nếu tiền cân thực tế vượt ngân sách đầu vào đã khoá, hộ nuôi tự bù phần chênh lệch.
                </OpNote>
              </div>
            ) : undefined}
          />
          {addingSupplier && (
            <QuickAddPartnerDialog
              endpoint="/api/parties/external"
              roleType="Supplier"
              title="Đề nghị thêm nhà cung cấp"
              note="Nhà cung cấp mới sẽ ở trạng thái chờ Admin xác minh trước khi dùng để gửi duyệt Lô."
              onClose={() => setAddingSupplier(false)}
              onCreated={(party) => {
                setExtraSuppliers((prev) => [...prev, party])
                set('supplierPartyId', String(party.partyId))
              }}
            />
          )}
        </div>

        <div id="prices">
          <OpPanel title="Giá bán sỉ và giao hàng"
            lead="Nhập giá cho ít nhất một cỡ. Để trống cỡ bạn không bán.">
            <QueryView query={specs}>
              {() => <BatchOffersEditor key={f.crabType} prices={prices} value={f.offers}
                onChange={(next) => set('offers', next)} costPerCrab={costMetrics.costPerCrab} showMissing={attempted} />}
            </QueryView>
            <div className="bf-radius">
              <div>
                <label htmlFor="bf-radius">Bán kính giao hàng</label>
                <p>Giá bán đã gồm phí giao trong phạm vi này.</p>
              </div>
              <Field label="Bán kính giao hàng" className="bf-radius-field"
                error={attempted ? deliveryError : undefined} descriptionId="bf-radius-error">
                <NumberInput id="bf-radius" unit="km" value={f.deliveryRadiusKm} aria-label="Bán kính giao hàng"
                  aria-invalid={attempted && !!deliveryError} aria-describedby={attempted && deliveryError ? 'bf-radius-error' : undefined}
                  onChange={(v) => set('deliveryRadiusKm', v)} />
              </Field>
            </div>
          </OpPanel>
        </div>

        <div id="share">
          <OpPanel title="Chia tiền lời" lead="Tiền lời là tiền thực thu sau khi trừ phí nền tảng và chi phí chuẩn được duyệt. Nếu hòa vốn hoặc lỗ, người nuôi không nhận phần chia.">
            {!survivalInvalid && !remunInvalid && <table className="bf-shares">
              <thead><tr><th>Tỷ lệ cua sống</th><th>Người nuôi</th><th>Nhà đầu tư</th></tr></thead>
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
            <p className="bf-explain">Tỷ lệ sống tính trên số cua được cấp vốn và đạt kiểm tra đầu vào. Ví dụ, nhận 100 con và chết 15 con trong vụ thì tỷ lệ sống là 85%.</p>
            <button type="button" className="bf-adjust" aria-expanded={termsOpen}
              onClick={() => setTermsOpen(!termsOpen)}>
              {termsOpen ? 'Thu gọn' : 'Điều chỉnh tỷ lệ'} <ChevronDown size={16} />
            </button>
            {termsOpen && (
              <div className="bf-pair">
                <Field label="Tỷ lệ sống để nhận đủ công" required
                  error={survivalInvalid ? 'Nhập từ 75% đến 95%, tối đa 2 chữ số sau dấu phẩy.' : undefined}>
                  <DecimalInput unit="%" value={f.survivalThresholdPct} onChange={(v) => set('survivalThresholdPct', v)} />
                </Field>
                <Field label="Phần lời tối đa của người nuôi" required
                  error={remunInvalid ? 'Nhập từ 10% đến 30%, tối đa 2 chữ số sau dấu phẩy.' : undefined}>
                  <DecimalInput unit="%" value={f.baseRemunerationPct} onChange={(v) => set('baseRemunerationPct', v)} />
                </Field>
              </div>
            )}
          </OpPanel>
        </div>
      </form>

      <aside className="bf-rail">
        <nav className="bf-index" aria-label="Nội dung lô">
          <h2>Nội dung lô</h2>
          {sections.map(({ id, title, done, detail }, i) => (
            <button type="button" key={id}
              onClick={() => document.getElementById(id)?.scrollIntoView({ block: 'start' })}>
              {done ? <CheckCircle size={22} weight="fill" aria-label="Đã điền" /> : <span>{i + 1}</span>}
              <div><b>{title}</b><small>{detail}</small></div>
            </button>
          ))}
        </nav>
        {saveAll.isError && <OpNote tone="danger">{errorMessage(saveAll.error)}</OpNote>}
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
    </div>
  )
}
