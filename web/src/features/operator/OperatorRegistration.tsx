/* /register-operator, /operator/register — Hồ sơ hộ nuôi (UC04):
   Gộp hồ sơ xét duyệt, thông tin đối tác dùng chung (BR-001/003/005/013), giấy tờ ĐKKD, vị trí bản đồ và nhiều ảnh cơ sở vật chất (1–5 ảnh) vào một luồng duy nhất.
   Hỗ trợ đúng 2 loại hình: Hộ kinh doanh (Household) và Doanh nghiệp (Company) theo quy định VN 2026.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit,
   POST/DELETE /api/operators/me/farm-photos, GET/PUT /api/me/party, GET/POST /api/me/party/documents. */
import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import axios from 'axios'
import { Building2, Camera, Check, FileText, FileUp, Landmark, Send, Store, X } from '../../shared/ui/icons'
import type {
  OperatorFarmPhotoResponse, OperatorProfileRequest, OperatorResponse, PartyDocumentResponse, PartyResponse, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import type { ApiProblem } from '../../shared/api/http'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpFlow, OpHeading, OpKv, OpLoading, OpNote, OpPanel, StatusBadge,
  errorMessage, formatDateTime, http, toFormData, toast, useGet,
} from '../../shared/ui/console'
import { refreshSession } from '../auth/authApi'
import PartyVerificationGuide, { type OperatorGuideType } from '../auth/PartyVerificationGuide'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinceDirectory, vnWardLabel, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { sectionLabels, type OperatorSection } from '../../shared/party/operatorSections'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import type { MapPosition } from '../../shared/party/LocationMap'
import { AddressPinPicker, searchAddressOnEnter } from '../../shared/party/AddressPinPicker'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { httpStatus } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorRegistration.css'

const MAX_FARM_PHOTOS = 5

type LocalOperatorDraft = {
  partyType: OperatorGuideType
  legalName: string
  taxCode: string
  businessRegNo: string
  representative: string
  phone: string
  address: VnAddressValue | null
  farmPin: MapPosition | null
}

function localDraftKey(partyId: number) {
  return `crabshare:operator-reg-draft:${partyId}`
}

function readLocalDraft(partyId: number): LocalOperatorDraft | null {
  try {
    const raw = window.localStorage.getItem(localDraftKey(partyId))
    return raw ? (JSON.parse(raw) as LocalOperatorDraft) : null
  } catch {
    return null
  }
}

function writeLocalDraft(partyId: number, draft: LocalOperatorDraft) {
  try {
    window.localStorage.setItem(localDraftKey(partyId), JSON.stringify(draft))
  } catch {
    // Bỏ qua khi trình duyệt không hỗ trợ hoặc chặn localStorage.
  }
}

function clearLocalDraft(partyId: number) {
  try {
    window.localStorage.removeItem(localDraftKey(partyId))
  } catch {
    // Bỏ qua khi trình duyệt không hỗ trợ hoặc chặn localStorage.
  }
}

type FormErrors = Partial<Record<
  'legalName' | 'taxCode' | 'businessRegNo' | 'representative' | 'phone' | 'province' | 'ward' | 'street' | 'location' | 'businessCert' | 'farmPhoto',
  string
>>

const FIELD_IDS = {
  legalName: 'op-reg-legal-name',
  taxCode: 'op-reg-tax-code',
  businessRegNo: 'op-reg-business-reg',
  representative: 'op-reg-representative',
  phone: 'op-reg-phone',
  province: 'op-reg-province',
  ward: 'op-reg-ward',
  street: 'op-reg-street',
  location: 'op-reg-farm-location',
  businessCert: 'op-reg-business-cert',
  farmPhoto: 'op-reg-farm-photo',
} as const

const PARTY_TYPE_CHOICES: Array<{
  value: OperatorGuideType
  label: string
  summary: string
  description: string
  icon: typeof Store
}> = [
  {
    value: 'Household',
    label: 'Hộ kinh doanh',
    summary: '12 chữ số CCCD chủ hộ + Giấy ĐKHKD',
    description: 'Theo Luật 108/2025/QH15 & Thông tư 90/2026/TT-BTC, Hộ kinh doanh dùng số CCCD 12 chữ số của chủ hộ làm mã số thuế, kèm số và ảnh Giấy chứng nhận đăng ký hộ kinh doanh.',
    icon: Store,
  },
  {
    value: 'Company',
    label: 'Doanh nghiệp',
    summary: '10 chữ số MST (trùng MSDN)',
    description: 'Doanh nghiệp dùng mã số thuế 10 chữ số (trùng mã số doanh nghiệp — không cần nhập lặp lại) và Giấy chứng nhận đăng ký doanh nghiệp.',
    icon: Building2,
  },
]

function normalizeOperatorPartyType(partyType: string | null | undefined): OperatorGuideType {
  return partyType === 'Company' ? 'Company' : 'Household'
}

function apiErrorCode(err: unknown): string | undefined {
  return axios.isAxiosError<ApiProblem>(err) ? err.response?.data?.code : undefined
}

function isPdf(file: File) {
  return file.type === 'application/pdf' || file.name.toLowerCase().endsWith('.pdf')
}

function useObjectUrl(file: File | null) {
  const [url, setUrl] = useState('')
  useEffect(() => {
    if (!file || isPdf(file)) {
      setUrl('')
      return
    }
    const next = URL.createObjectURL(file)
    setUrl(next)
    return () => URL.revokeObjectURL(next)
  }, [file])
  return url
}

function useObjectUrls(files: File[]) {
  const urls = useMemo(() => files.map((file) => URL.createObjectURL(file)), [files])
  useEffect(() => () => { urls.forEach((u) => URL.revokeObjectURL(u)) }, [urls])
  return urls
}

function PartySummaryStrip({
  party,
  showPartyCode,
  showRejectReason,
}: {
  party: PartyResponse
  showPartyCode: boolean
  showRejectReason: boolean
}) {
  if (!showPartyCode && !(showRejectReason && party.rejectReason)) return null
  return (
    <div className="op-party-summary">
      {showPartyCode && (
        <p className="op-reg__party-code">
          Mã đối tác: <span className="op-mono">{party.partyCode}</span>
        </p>
      )}
      {showRejectReason && party.rejectReason && (
        <OpNote tone="danger">Bị từ chối xác minh đối tác: {party.rejectReason}</OpNote>
      )}
    </div>
  )
}

function InvestorRoleConflictBanner() {
  return (
    <div role="alert">
      <OpNote tone="danger">
        <b>Tài khoản Nhà đầu tư không thể đăng ký làm Chủ trại.</b> Theo quy định tách bạch pháp nhân và dòng tiền
        (Thông tư 25/2025/TT-NHNN), tài khoản Nhà đầu tư cá nhân và tài khoản Chủ trại (Hộ kinh doanh / Doanh nghiệp)
        phải là hai tài khoản riêng biệt. Vui lòng{' '}
        <a className="op-link" href="/investor">quay lại Cổng nhà đầu tư</a>{' '}
        hoặc đăng xuất để đăng ký tài khoản riêng cho trại nuôi.
      </OpNote>
    </div>
  )
}

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
  const location = useLocation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const userFullName = useAuthStore((s) => s.user?.fullName)
  const [localDraft] = useState<LocalOperatorDraft | null>(() => (!app || app.canEdit ? readLocalDraft(party.partyId) : null))
  const [partyType, setPartyType] = useState<OperatorGuideType>(() => localDraft?.partyType ?? normalizeOperatorPartyType(party.partyType))
  const company = partyType === 'Company'
  const [f, setF] = useState({
    legalName: localDraft?.legalName || app?.legalName || '',
    taxCode: localDraft?.taxCode || app?.taxCode || '',
    businessRegNo: localDraft?.businessRegNo || app?.businessRegNo || '',
    representative: localDraft?.representative || party.representative || userFullName || '',
    phone: localDraft?.phone || party.phone || '',
  })
  const [errors, setErrors] = useState<FormErrors>({})
  const { provinces, isPending: provincesPending } = useVnProvinceDirectory()
  const [editedAddress, setEditedAddress] = useState<VnAddressValue | null>(() => localDraft?.address ?? null)
  const address = editedAddress ?? parseVnAddress(provinces, app?.farmAddress)
  const farmAddress = editedAddress
    ? [composeVnAddress(address.streetLine, address.wardName), address.provinceName].filter(Boolean).join(', ')
    : app?.farmAddress ?? ''
  const initialPin: MapPosition | null =
    localDraft?.farmPin ?? (
      app?.farmLatitude != null && app?.farmLongitude != null
        ? { latitude: app.farmLatitude, longitude: app.farmLongitude }
        : null
    )
  const [farmPin, setFarmPin] = useState<MapPosition | null>(initialPin)
  const [pendingPhotos, setPendingPhotos] = useState<File[]>([])
  const [businessCertFile, setBusinessCertFile] = useState<File | null>(null)
  const [confirming, setConfirming] = useState(false)
  const [redirecting, setRedirecting] = useState(false)
  const [stepError, setStepError] = useState<string | null>(null)
  const inFlightRef = useRef(false)
  const canEdit = !app || app.canEdit
  // Hồ sơ bị từ chối: chỉ mở các phần Admin góp ý. Không ghi phần nào thì mở hết.
  const rejectedSections = app?.status === 'Rejected' ? app.rejectedSections ?? [] : []
  const sectionOpen = (key: OperatorSection) => canEdit && (rejectedSections.length === 0 || rejectedSections.includes(key))
  const canEditLegal = sectionOpen('Legal')
  const canEditDocuments = sectionOpen('Documents')
  const canEditLocation = sectionOpen('Location')
  const canUploadFarmPhoto = sectionOpen('Photos') && (!app || app.memberRole === 'Owner')

  const existingPhotos: OperatorFarmPhotoResponse[] = app?.farmPhotos ?? []
  const legacyOnlyPhoto = Boolean(app?.hasFarmPhoto && existingPhotos.length === 0)
  const totalPhotoCount = existingPhotos.length + (legacyOnlyPhoto ? 1 : 0) + pendingPhotos.length

  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    retry: false,
  })
  const existingCert = documents.data?.find((d) => d.docType === 'BusinessRegistration') ?? null
  const pendingPhotoUrls = useObjectUrls(pendingPhotos)
  const businessCertPreview = useObjectUrl(businessCertFile)

  const province = findVnProvince(provinces, address.provinceName)
  const addressReady = editedAddress
    ? isVnAddressComplete(provinces, address)
    : Boolean(app?.farmAddress?.trim()) && !provincesPending
  const mapCenter: MapPosition =
    !editedAddress && initialPin
      ? initialPin
      : { latitude: province?.lat ?? 16.05, longitude: province?.lng ?? 108.2 }

  const deletePhoto = useMutation({
    mutationFn: async (photoId: number) => {
      await http.delete(`/api/operators/me/farm-photos/${photoId}`)
    },
    onSuccess: () => {
      toast('Đã xóa ảnh cơ sở nuôi.')
      void queryClient.invalidateQueries({ queryKey: ['/api/operators/me'] })
    },
    onError: (err) => toast(errorMessage(err)),
  })

  type PersistPayload = {
    partyType: OperatorGuideType
    profile: OperatorProfileRequest
    representative: string
    phone: string
    farmPhotos: File[]
    businessCert: File | null
  }

  const persistDraftAsync = async ({ partyType: nextType, profile, representative, phone, farmPhotos, businessCert }: PersistPayload) => {
    setStepError(null)
    const currentParty = queryClient.getQueryData<PartyResponse>(['/api/me/party', undefined]) ?? party
    const currentApp = queryClient.getQueryData<OperatorResponse>(['/api/operators/me', undefined]) ?? app
    const nextRegNo = profile.taxCode.trim() || null
    const nextRep = representative.trim() || userFullName?.trim() || profile.legalName
    const nextPhone = phone.trim() || null

    const partyChanged = canEditLegal && (
      nextType !== currentParty.partyType ||
      profile.legalName !== currentParty.legalName ||
      nextRegNo !== (currentParty.registrationNo ?? null) ||
      nextRep !== (currentParty.representative ?? null) ||
      nextPhone !== (currentParty.phone ?? null)
    )

    if (partyChanged) {
      const updatedParty = (await http.put<PartyResponse>('/api/me/party', {
        legalName: profile.legalName,
        partyType: nextType,
        registrationNo: nextRegNo,
        representative: nextRep,
        phone: nextPhone,
      } satisfies UpdatePartyRequest)).data
      queryClient.setQueryData(['/api/me/party', undefined], updatedParty)
    }

    const operatorChanged =
      !currentApp ||
      nextType !== currentParty.partyType ||
      profile.legalName !== currentApp.legalName ||
      profile.taxCode !== currentApp.taxCode ||
      (profile.businessRegNo ?? null) !== (currentApp.businessRegNo ?? null) ||
      profile.farmAddress !== currentApp.farmAddress ||
      (profile.farmLatitude ?? null) !== (currentApp.farmLatitude ?? null) ||
      (profile.farmLongitude ?? null) !== (currentApp.farmLongitude ?? null)

    const saved = !currentApp
      ? (await http.post<OperatorResponse>('/api/operators', profile)).data
      : operatorChanged
        ? (await http.put<OperatorResponse>('/api/operators/me', profile)).data
        : currentApp

    if (!currentApp || !useAuthStore.getState().user?.roles.includes('OperatorMember')) {
      await refreshSession().catch(() => {})
    }

    queryClient.setQueryData(['/api/operators/me', undefined], saved)

    if (businessCert) {
      try {
        await http.post<PartyDocumentResponse>(
          '/api/me/party/documents',
          toFormData({ DocType: 'BusinessRegistration', Note: '', File: businessCert }),
        )
        setBusinessCertFile(null)
      } catch (err) {
        const docLabel = nextType === 'Company'
          ? 'Giấy chứng nhận đăng ký doanh nghiệp'
          : 'Giấy chứng nhận đăng ký hộ kinh doanh'
        const msg = `${docLabel}: ${errorMessage(err)}`
        setErrors((prev) => ({ ...prev, businessCert: msg }))
        setStepError(msg)
        throw err
      }
    }

    for (const file of farmPhotos) {
      try {
        await http.post('/api/operators/me/farm-photos', toFormData({ File: file }))
        setPendingPhotos((prev) => prev.filter((item) => item !== file))
      } catch (err) {
        const msg = `Ảnh dàn nuôi "${file.name}": ${errorMessage(err)}`
        setErrors((prev) => ({ ...prev, farmPhoto: msg }))
        setStepError(msg)
        throw err
      }
    }

    return saved
  }

  const save = useMutation<OperatorResponse, unknown, PersistPayload>({
    retry: false,
    mutationFn: persistDraftAsync,
    onSuccess: (_saved, { farmPhotos, businessCert }) => {
      if (farmPhotos.length > 0) setPendingPhotos([])
      if (businessCert) setBusinessCertFile(null)
      clearLocalDraft(party.partyId)
      toast('Đã lưu hồ sơ nháp.')
    },
    onSettled: () => {
      inFlightRef.current = false
      void queryClient.invalidateQueries()
    },
  })

  const submitApplication = useMutation<OperatorResponse, unknown, PersistPayload>({
    retry: false,
    mutationFn: async (payload) => {
      await persistDraftAsync(payload)
      const submitted = (await http.post<OperatorResponse>('/api/operators/me/submit')).data
      if (!useAuthStore.getState().user?.roles.includes('OperatorMember')) {
        await refreshSession().catch(() => {})
      }
      return submitted
    },
    onSuccess: (submitted, { farmPhotos, businessCert }) => {
      if (farmPhotos.length > 0) setPendingPhotos([])
      if (businessCert) setBusinessCertFile(null)
      clearLocalDraft(party.partyId)
      const goingToPortal = location.pathname === '/register-operator'
      if (goingToPortal) setRedirecting(true)
      setConfirming(false)
      queryClient.setQueryData(['/api/operators/me', undefined], submitted)
      void queryClient.invalidateQueries()
      toast('Đã gửi hồ sơ xét duyệt.')
      if (goingToPortal) {
        navigate('/operator', { replace: true })
      }
    },
    onError: () => {
      inFlightRef.current = false
    },
    onSettled: (_data, error) => {
      if (error || location.pathname !== '/register-operator') {
        inFlightRef.current = false
      }
      void queryClient.invalidateQueries()
    },
  })

  const taxCodeError = (val: string, targetType: OperatorGuideType = partyType) => {
    const clean = val.trim()
    if (targetType === 'Company') {
      return /^[0-9]{10}$/.test(clean) ? undefined : 'Mã số thuế / mã số doanh nghiệp phải gồm đúng 10 chữ số.'
    }
    return /^[0-9]{12}$/.test(clean) ? undefined : 'Mã số thuế / số CCCD chủ hộ phải gồm đúng 12 chữ số.'
  }

  const phoneError = (val: string) => {
    const clean = val.trim()
    if (!clean) return 'Vui lòng nhập số điện thoại liên hệ.'
    const normalized = clean.replace(/[ ().-]/g, '')
    if (!/^(?:0|\+84)[1-9][0-9]{8,9}$/.test(normalized)) {
      return 'Nhập số điện thoại Việt Nam hợp lệ (VD: 0901234567 hoặc +84901234567).'
    }
    return undefined
  }

  const scrollToField = (id: string) => {
    const el = document.getElementById(id)
    if (!el) return
    const reduced = typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
    el.scrollIntoView({ behavior: reduced ? 'auto' : 'smooth', block: 'center' })
    el.focus({ preventScroll: true })
  }

  const validateAll = (intent: 'draft' | 'submit'): { valid: boolean; firstErrorId?: string } => {
    const next: FormErrors = {}
    if (!f.legalName.trim()) {
      next.legalName = company ? 'Vui lòng nhập tên doanh nghiệp.' : 'Vui lòng nhập tên hộ kinh doanh.'
    }
    const taxErr = taxCodeError(f.taxCode)
    if (taxErr) next.taxCode = taxErr
    if (!company && !f.businessRegNo.trim()) {
      next.businessRegNo = 'Vui lòng nhập số Giấy chứng nhận đăng ký hộ kinh doanh.'
    }
    if (!f.representative.trim()) {
      next.representative = 'Vui lòng nhập họ tên người đại diện.'
    }
    const pErr = phoneError(f.phone)
    if (pErr) next.phone = pErr

    const matchedProvince = findVnProvince(provinces, address.provinceName)
    if (canEditLocation && (editedAddress || !farmAddress.trim())) {
      if (!matchedProvince) {
        next.province = 'Vui lòng chọn Tỉnh / Thành phố.'
      } else if (!matchedProvince.wards.includes(address.wardName)) {
        next.ward = `Vui lòng chọn ${vnWardLabel(matchedProvince)}.`
      }
      if (!address.streetLine.trim()) {
        next.street = 'Vui lòng nhập địa chỉ cơ sở nuôi chính.'
      }
    }
    if (!next.street && farmAddress.length > 300) {
      next.street = 'Địa chỉ cơ sở nuôi tối đa 300 ký tự.'
    }
    if (intent === 'submit') {
      if (!farmPin) {
        next.location = 'Vui lòng xác nhận ghim vị trí cơ sở nuôi trên bản đồ trước khi gửi xét duyệt.'
      }
      if (!existingCert && !businessCertFile) {
        next.businessCert = company
          ? 'Vui lòng tải Giấy chứng nhận đăng ký doanh nghiệp trước khi gửi xét duyệt.'
          : 'Vui lòng tải Giấy chứng nhận đăng ký hộ kinh doanh trước khi gửi xét duyệt.'
      }
      if (totalPhotoCount === 0) {
        next.farmPhoto = 'Vui lòng tải ít nhất 1 ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.'
      }
    }

    if (!canEditLegal) for (const key of ['legalName', 'taxCode', 'businessRegNo', 'representative', 'phone'] as const) delete next[key]
    setErrors(next)
    const order: (keyof FormErrors)[] = [
      'legalName', 'taxCode', 'businessRegNo', 'representative', 'phone', 'province', 'ward', 'street', 'location', 'businessCert', 'farmPhoto',
    ]
    const firstKey = order.find((k) => next[k])
    return { valid: !firstKey, firstErrorId: firstKey ? FIELD_IDS[firstKey] : undefined }
  }

  const buildProfile = (): OperatorProfileRequest => {
    const cleanTax = f.taxCode.trim()
    const legal = app && !canEditLegal
      ? { partyType: normalizeOperatorPartyType(party.partyType), legalName: app.legalName, taxCode: app.taxCode, businessRegNo: app.businessRegNo }
      : { partyType, legalName: f.legalName.trim(), taxCode: cleanTax, businessRegNo: company ? cleanTax : f.businessRegNo.trim() }
    const place = app && !canEditLocation
      ? { farmAddress: app.farmAddress, farmLatitude: app.farmLatitude, farmLongitude: app.farmLongitude }
      : {
          farmAddress: farmAddress.trim(),
          farmLatitude: farmPin ? Number(farmPin.latitude.toFixed(6)) : null,
          farmLongitude: farmPin ? Number(farmPin.longitude.toFixed(6)) : null,
        }
    return { ...legal, ...place }
  }

  const currentPayload = (): PersistPayload => ({
    partyType,
    profile: buildProfile(),
    representative: f.representative,
    phone: f.phone,
    farmPhotos: pendingPhotos,
    businessCert: businessCertFile,
  })

  const submitting = submitApplication.isPending || redirecting
  const busy = save.isPending || submitting || deletePhoto.isPending

  const handleSaveDraft = () => {
    if (!canEdit || busy || inFlightRef.current) return
    const { valid, firstErrorId } = validateAll('draft')
    if (!valid) {
      writeLocalDraft(party.partyId, {
        partyType,
        legalName: f.legalName,
        taxCode: f.taxCode,
        businessRegNo: f.businessRegNo,
        representative: f.representative,
        phone: f.phone,
        address: editedAddress,
        farmPin,
      })
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    inFlightRef.current = true
    save.mutate(currentPayload())
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!canEdit || busy || inFlightRef.current) return
    const { valid, firstErrorId } = validateAll('submit')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    submitApplication.reset()
    setStepError(null)
    setConfirming(true)
  }

  const handleConfirmSubmit = () => {
    if (!canEdit || busy || inFlightRef.current) return
    inFlightRef.current = true
    submitApplication.mutate(currentPayload())
  }

  const handleSelectFarmPhotos = (files: FileList | null) => {
    if (!files || files.length === 0) return
    const remaining = MAX_FARM_PHOTOS - totalPhotoCount
    if (remaining <= 0) {
      setErrors((prev) => ({ ...prev, farmPhoto: `Chỉ được tải tối đa ${MAX_FARM_PHOTOS} ảnh cơ sở nuôi.` }))
      return
    }
    const chosen = Array.from(files).slice(0, remaining)
    const oversized = chosen.find((file) => file.size > 5 * 1024 * 1024)
    if (oversized) {
      setErrors((prev) => ({ ...prev, farmPhoto: `Ảnh "${oversized.name}" vượt quá 5 MB.` }))
      return
    }
    if (files.length > remaining) {
      toast(`Chỉ thêm được tối đa ${MAX_FARM_PHOTOS} ảnh cơ sở nuôi.`)
    }
    setPendingPhotos((prev) => [...prev, ...chosen])
    setErrors((prev) => ({ ...prev, farmPhoto: undefined }))
  }

  const mutationError = save.isError ? save.error : submitApplication.isError ? submitApplication.error : null
  const errorCode = apiErrorCode(mutationError)
  const isRoleConflict = errorCode === 'operator.investor_role_conflict' || errorCode === 'party.investor_must_be_individual'

  return (
    <>
      <form
        className="op-form"
        onSubmit={handleSubmit}
        noValidate
        onKeyDown={searchAddressOnEnter}
      >
        <div className="op-field">
          <span className="op-label" id="op-reg-party-type-label">Loại hình hộ nuôi</span>
          <div className="op-party-types" role="radiogroup" aria-labelledby="op-reg-party-type-label">
            {PARTY_TYPE_CHOICES.map((choice) => {
              const selected = partyType === choice.value
              const disabled = !canEditLegal || busy
              const Icon = choice.icon
              return (
                <label
                  key={choice.value}
                  className={`op-party-types__card ${selected ? 'is-selected' : ''} ${disabled ? 'is-disabled' : ''}`}
                >
                  <input
                    type="radio"
                    name="operator-party-type"
                    value={choice.value}
                    checked={selected}
                    aria-labelledby={`op-reg-type-${choice.value}-label`}
                    disabled={disabled}
                    onChange={() => {
                      const nextType = choice.value
                      setPartyType(nextType)
                      setF((old) => ({
                        ...old,
                        taxCode: nextType === 'Company' ? old.taxCode.slice(0, 10) : old.taxCode,
                      }))
                      setErrors((prev) => ({
                        ...prev,
                        taxCode: undefined,
                        businessRegNo: undefined,
                        representative: undefined,
                        businessCert: undefined,
                        legalName: undefined,
                      }))
                    }}
                  />
                  <span className="op-party-types__card-body">
                    <Icon size={20} className="op-party-types__card-icon" aria-hidden="true" />
                    <span className="op-party-types__card-text">
                      <span id={`op-reg-type-${choice.value}-label`} className="op-party-types__card-title">
                        {choice.label}
                        {selected && <Check size={15} aria-hidden="true" />}
                      </span>
                      <span className="op-party-types__card-sub">{choice.summary}</span>
                    </span>
                  </span>
                </label>
              )
            })}
          </div>
          <span className="op-field__hint">{PARTY_TYPE_CHOICES.find((choice) => choice.value === partyType)?.description}</span>
        </div>

        <div className="op-form__row">
          <Field
            label={company ? 'Tên doanh nghiệp' : 'Tên hộ kinh doanh'}
            required
            htmlFor={FIELD_IDS.legalName}
            error={errors.legalName ? <span role="alert">{errors.legalName}</span> : undefined}
            hint={canEdit
              ? 'Nhập đúng tên pháp lý trên Giấy chứng nhận đăng ký. Tên chủ tài khoản nhận giải ngân phải khớp tên này (Thông tư 25/2025/TT-NHNN).'
              : undefined}
            descriptionId="op-reg-legal-name-description"
          >
            <Input
              id={FIELD_IDS.legalName}
              value={f.legalName}
              placeholder={company ? 'Ví dụ: Công ty TNHH Thủy sản Năm Căn' : 'Ví dụ: Hộ kinh doanh Trại cua Năm Căn'}
              aria-invalid={Boolean(errors.legalName) || undefined}
              aria-describedby={errors.legalName || canEdit ? 'op-reg-legal-name-description' : undefined}
              maxLength={200}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, legalName: val }))
                if (errors.legalName && val.trim()) setErrors((prev) => ({ ...prev, legalName: undefined }))
              }}
            />
          </Field>

          <Field
            label={company ? 'Mã số thuế / Mã số doanh nghiệp (10 chữ số)' : 'Mã số thuế / Số CCCD chủ hộ (12 chữ số)'}
            required
            htmlFor={FIELD_IDS.taxCode}
            error={errors.taxCode ? <span role="alert">{errors.taxCode}</span> : undefined}
            hint={
              company
                ? 'Mã số doanh nghiệp trùng với mã số thuế 10 chữ số — không cần nhập lặp lại.'
                : 'Theo Luật 108/2025/QH15 & Thông tư 90/2026/TT-BTC, mã số thuế hộ kinh doanh là số CCCD 12 chữ số của chủ hộ. Được bảo mật, chỉ Quản trị viên xét duyệt được xem.'
            }
            descriptionId="op-reg-tax-code-description"
          >
            <Input
              id={FIELD_IDS.taxCode}
              value={f.taxCode}
              placeholder={company ? 'Ví dụ: 2001240101' : 'Ví dụ: 096182000103'}
              aria-invalid={Boolean(errors.taxCode) || undefined}
              aria-describedby="op-reg-tax-code-description"
              maxLength={company ? 10 : 12}
              inputMode="numeric"
              disabled={!canEditLegal}
              onChange={(e) => {
                const digitsOnly = e.target.value.replace(/\D/g, '').slice(0, company ? 10 : 12)
                setF((old) => ({ ...old, taxCode: digitsOnly }))
                if (errors.taxCode && !taxCodeError(digitsOnly)) {
                  setErrors((prev) => ({ ...prev, taxCode: undefined }))
                }
              }}
              onBlur={() => {
                if (!canEdit) return
                const err = taxCodeError(f.taxCode)
                setErrors((prev) => ({ ...prev, taxCode: err }))
              }}
            />
          </Field>
        </div>

        <div className="op-form__row">
          {!company && (
            <Field
              label="Số Giấy chứng nhận đăng ký hộ kinh doanh"
              required
              htmlFor={FIELD_IDS.businessRegNo}
              error={errors.businessRegNo ? <span role="alert">{errors.businessRegNo}</span> : undefined}
              descriptionId="op-reg-business-reg-description"
            >
              <Input
                id={FIELD_IDS.businessRegNo}
                value={f.businessRegNo}
                placeholder="Ví dụ: 61A8000214"
                aria-invalid={Boolean(errors.businessRegNo) || undefined}
                aria-describedby={errors.businessRegNo ? 'op-reg-business-reg-description' : undefined}
                maxLength={30}
                disabled={!canEditLegal}
                onChange={(e) => {
                  const val = e.target.value
                  setF((old) => ({ ...old, businessRegNo: val }))
                  if (errors.businessRegNo && val.trim()) setErrors((prev) => ({ ...prev, businessRegNo: undefined }))
                }}
              />
            </Field>
          )}
          <Field
            label={company ? 'Người đại diện theo pháp luật' : 'Chủ hộ / Người đại diện'}
            required
            htmlFor={FIELD_IDS.representative}
            error={errors.representative ? <span role="alert">{errors.representative}</span> : undefined}
            descriptionId="op-reg-representative-description"
          >
            <Input
              id={FIELD_IDS.representative}
              value={f.representative}
              aria-invalid={Boolean(errors.representative) || undefined}
              aria-describedby={errors.representative ? 'op-reg-representative-description' : undefined}
              maxLength={150}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, representative: val }))
                if (errors.representative && val.trim()) setErrors((prev) => ({ ...prev, representative: undefined }))
              }}
            />
          </Field>

          <Field
            label="Số điện thoại liên hệ"
            required
            htmlFor={FIELD_IDS.phone}
            error={errors.phone ? <span role="alert">{errors.phone}</span> : undefined}
            hint="Dùng để Admin và hệ thống liên hệ khi xét duyệt hồ sơ."
            descriptionId="op-reg-phone-description"
          >
            <Input
              id={FIELD_IDS.phone}
              type="tel"
              inputMode="tel"
              required
              value={f.phone}
              aria-invalid={Boolean(errors.phone) || undefined}
              aria-describedby="op-reg-phone-description"
              maxLength={15}
              disabled={!canEditLegal}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, phone: val }))
                if (errors.phone && !phoneError(val)) setErrors((prev) => ({ ...prev, phone: undefined }))
              }}
            />
          </Field>
        </div>

        {canEditLocation ? (
          <>
            <VnAddressPicker
              searchable
              value={address}
              onChange={(next) => {
                setEditedAddress(next)
                setFarmPin(null)
                setErrors((prev) => ({
                  ...prev,
                  province: next.provinceName ? undefined : prev.province,
                  ward: next.wardName ? undefined : prev.ward,
                  street: next.streetLine.trim() ? undefined : prev.street,
                  location: undefined,
                }))
              }}
              provinces={provinces}
              streetLabel="Địa chỉ cơ sở nuôi chính (Cơ sở 1)"
              streetPlaceholder="Ví dụ: Số 12 đường Hùng Vương hoặc Ấp Kinh Tắc"
              errors={{ province: errors.province, ward: errors.ward, street: errors.street }}
              ids={{ province: FIELD_IDS.province, ward: FIELD_IDS.ward, street: FIELD_IDS.street }}
            />
            {addressReady && (
              <AddressPinPicker
                kind="farm"
                key={farmAddress}
                id={FIELD_IDS.location}
                streetLine={address.streetLine}
                locality={[address.wardName, address.provinceName].filter(Boolean).join(', ')}
                center={mapCenter}
                initialZoom={!editedAddress && initialPin ? 16 : province ? 10 : 6}
                position={farmPin}
                disabled={busy}
                error={errors.location}
                onSelect={(pt) => {
                  setFarmPin(pt)
                  if (pt) setErrors((prev) => ({ ...prev, location: undefined }))
                }}
              />
            )}
          </>
        ) : (
          <Field label="Địa chỉ cơ sở nuôi chính (Cơ sở 1)" htmlFor="op-reg-readonly-address">
            <Input id="op-reg-readonly-address" value={farmAddress} readOnly />
          </Field>
        )}

        <div className="op-reg__dossier">
          <PartyVerificationGuide mode="operator" activeType={partyType} />

          <Field
            label={company ? 'Giấy chứng nhận đăng ký doanh nghiệp' : 'Giấy chứng nhận đăng ký hộ kinh doanh'}
            required
            htmlFor={FIELD_IDS.businessCert}
            error={errors.businessCert ? <span role="alert">{errors.businessCert}</span> : undefined}
            hint={
              company
                ? 'Ảnh chụp hoặc bản PDF Giấy chứng nhận đăng ký doanh nghiệp (tối đa 5 MB). Được mã hóa lưu trữ riêng tư, chỉ Quản trị viên xét duyệt được xem.'
                : 'Ảnh chụp hoặc bản PDF Giấy chứng nhận đăng ký hộ kinh doanh (tối đa 5 MB). Được mã hóa lưu trữ riêng tư, chỉ Quản trị viên xét duyệt được xem.'
            }
            descriptionId="op-reg-business-cert-description"
          >
            {existingCert && !businessCertFile && (
              <div className="op-reg__uploaded">
                <PartyDocumentFile document={existingCert} path={`/api/me/party/documents/${existingCert.documentId}/file`} />
                <span className="op-field__hint">Đã tải giấy chứng nhận đăng ký.</span>
              </div>
            )}
            {canEditDocuments && (
              <label className={`op-photo ${businessCertFile ? 'has-file' : ''}`}>
                <input
                  id={FIELD_IDS.businessCert}
                  type="file"
                  accept="image/jpeg,image/png,image/webp,application/pdf,.jpg,.jpeg,.png,.webp,.pdf"
                  aria-invalid={Boolean(errors.businessCert) || undefined}
                  aria-describedby="op-reg-business-cert-description"
                  disabled={busy}
                  onChange={(event) => {
                    const selected = event.currentTarget.files?.[0] ?? null
                    if (selected) {
                      const normalized = isPdf(selected) && selected.type !== 'application/pdf'
                        ? new File([selected], selected.name, { type: 'application/pdf' })
                        : selected
                      setBusinessCertFile(normalized)
                      setErrors((prev) => ({ ...prev, businessCert: undefined }))
                    }
                    event.currentTarget.value = ''
                  }}
                />
                {businessCertPreview && businessCertFile ? (
                  <>
                    <img src={businessCertPreview} alt="Giấy chứng nhận ĐKKD đã chọn" />
                    <span className="op-photo__bar"><span>{businessCertFile.name}</span><span>Bấm để thay tệp</span></span>
                  </>
                ) : businessCertFile ? (
                  <span className="op-reg__file-preview">
                    <FileText size={26} aria-hidden="true" />
                    <b>{businessCertFile.name}</b>
                    <small>Bấm để thay tệp</small>
                  </span>
                ) : (
                  <>
                    <FileUp size={24} aria-hidden="true" />
                    <b>{existingCert ? 'Tải bản thay thế giấy chứng nhận ĐKKD' : 'Chọn ảnh hoặc PDF giấy chứng nhận ĐKKD'}</b>
                    <small>JPG, PNG, WebP hoặc PDF · tối đa 5 MB</small>
                  </>
                )}
              </label>
            )}
          </Field>
        </div>

        <Field
          label={`Ảnh dàn nuôi và hộp có số (${totalPhotoCount}/${MAX_FARM_PHOTOS})`}
          required
          htmlFor={FIELD_IDS.farmPhoto}
          error={errors.farmPhoto ? <span role="alert">{errors.farmPhoto}</span> : undefined}
          hint={`Tối thiểu 1 ảnh, tối đa ${MAX_FARM_PHOTOS} ảnh (nên có ảnh toàn cảnh dàn nuôi và ảnh cận cảnh số trên hộp). JPG, PNG hoặc WebP, tối đa 5 MB/ảnh.`}
          descriptionId="op-reg-farm-photo-description"
        >
          {totalPhotoCount > 0 && (
            <div className="op-photo-grid">
              {legacyOnlyPhoto && (
                <div className="op-photo-grid__item">
                  <AuthImage path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
                </div>
              )}
              {existingPhotos.map((photo, index) => (
                <div key={photo.photoId} className="op-photo-grid__item">
                  <AuthImage path={`/api/operators/me/farm-photos/${photo.photoId}`} alt={`Ảnh cơ sở nuôi ${index + 1}`} />
                  {canUploadFarmPhoto && (
                    <button
                      type="button"
                      className="op-photo-grid__remove"
                      aria-label={`Xóa ảnh ${index + 1}`}
                      disabled={busy}
                      onClick={() => deletePhoto.mutate(photo.photoId)}
                    >
                      <X size={16} aria-hidden="true" />
                    </button>
                  )}
                </div>
              ))}
              {pendingPhotos.map((file, index) => (
                <div key={`${file.name}-${file.size}-${index}`} className="op-photo-grid__item is-pending">
                  <img src={pendingPhotoUrls[index]} alt={`Ảnh cơ sở nuôi chờ lưu ${index + 1}`} />
                  <span className="op-photo-grid__tag">Chờ lưu</span>
                  {canUploadFarmPhoto && (
                    <button
                      type="button"
                      className="op-photo-grid__remove"
                      aria-label={`Bỏ ảnh ${file.name}`}
                      disabled={busy}
                      onClick={() => setPendingPhotos((prev) => prev.filter((_, i) => i !== index))}
                    >
                      <X size={16} aria-hidden="true" />
                    </button>
                  )}
                </div>
              ))}
            </div>
          )}

          {canUploadFarmPhoto && totalPhotoCount < MAX_FARM_PHOTOS && (
            <label className="op-photo">
              <input
                id={FIELD_IDS.farmPhoto}
                type="file"
                multiple
                accept="image/jpeg,image/png,image/webp"
                aria-invalid={Boolean(errors.farmPhoto) || undefined}
                aria-describedby="op-reg-farm-photo-description"
                disabled={busy}
                onChange={(event) => {
                  handleSelectFarmPhotos(event.currentTarget.files)
                  event.currentTarget.value = ''
                }}
              />
              <Camera size={24} aria-hidden="true" />
              <b>{totalPhotoCount > 0 ? 'Thêm ảnh dàn nuôi và hộp có số' : 'Chụp hoặc chọn ảnh dàn nuôi và hộp có số'}</b>
              <small>Chọn nhiều ảnh cùng lúc · tối đa {MAX_FARM_PHOTOS} ảnh · mỗi ảnh tối đa 5 MB</small>
            </label>
          )}
        </Field>

        <OpNote tone="info">
          <span className="op-inline">
            <Landmark size={16} aria-hidden="true" />
            <span>
              <b>Lưu ý tài khoản nhận giải ngân (Thông tư 25/2025/TT-NHNN):</b> Sau khi hồ sơ được duyệt,
              tên chủ tài khoản ngân hàng nhận tiền bắt buộc phải khớp đúng tên pháp lý của{' '}
              <b>{company ? 'Doanh nghiệp' : 'Hộ kinh doanh'}</b> đã đăng ký ở trên (không dùng tên cá nhân khác).
            </span>
          </span>
        </OpNote>

        <p className="op-reg__subnote">
          Lưu ý: Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
        </p>

        {isRoleConflict ? (
          <InvestorRoleConflictBanner />
        ) : mutationError != null ? (
          <div role="alert">
            <OpNote tone="danger">{stepError ?? errorMessage(mutationError)}</OpNote>
          </div>
        ) : null}

        {canEdit && (
          <div className="op-formfoot">
            <OpBtn type="button" variant="ghost" disabled={busy} onClick={handleSaveDraft}>
              {save.isPending ? (
                <><span className="op-spin op-spin--btn" aria-hidden="true" /> Đang lưu…</>
              ) : (
                'Lưu nháp'
              )}
            </OpBtn>
            <OpBtn type="submit" variant="primary" disabled={busy}>
              {submitting ? (
                <><span className="op-spin op-spin--btn" aria-hidden="true" /> Đang gửi hồ sơ…</>
              ) : (
                <><Send size={16} /> {app?.status === 'Rejected' ? 'Gửi lại hồ sơ' : 'Gửi hồ sơ xét duyệt'}</>
              )}
            </OpBtn>
          </div>
        )}
      </form>
      {/* OpConfirm tự render <form>, phải đặt ngoài <form> của ApplicationForm để tránh nested form. */}
      {confirming && (
        <OpConfirm
          title="Gửi hồ sơ xét duyệt"
          sub={f.legalName.trim() || app?.legalName || ''}
          confirmLabel="Gửi"
          pending={submitApplication.isPending}
          error={stepError ? undefined : submitApplication.error}
          onConfirm={handleConfirmSubmit}
          onClose={() => { if (!submitApplication.isPending) setConfirming(false) }}
        >
          <p className="rd-muted">
            Hồ sơ khoá lại cho tới khi Admin có kết quả. Sau khi gửi, bạn sẽ được chuyển vào Cổng người nuôi để theo dõi tiến trình xét duyệt.
          </p>
          {submitApplication.isPending && (
            <OpNote tone="info">
              <span className="op-inline" role="status" aria-live="polite">
                <span className="op-spin op-spin--btn" aria-hidden="true" />
                <span>Đang tải giấy tờ, ảnh cơ sở nuôi và gửi hồ sơ xét duyệt…</span>
              </span>
            </OpNote>
          )}
          {stepError && <OpNote tone="danger">{stepError}</OpNote>}
        </OpConfirm>
      )}
    </>
  )
}

function OperatorReadOnlyDossier({ app, party }: { app: OperatorResponse; party: PartyResponse }) {
  const company = party.partyType === 'Company'
  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    retry: false,
  })
  const cert = documents.data?.find((d) => d.docType === 'BusinessRegistration') ?? null
  const photos = app.farmPhotos ?? []
  const legacyOnlyPhoto = Boolean(app.hasFarmPhoto && photos.length === 0)
  const photoCount = photos.length + (legacyOnlyPhoto ? 1 : 0)
  const hasCoords = app.farmLatitude != null && app.farmLongitude != null

  return (
    <div className="op-stack">
      {app.status === 'Submitted' && (
        <OpFlow
          steps={[
            {
              title: 'Đã nộp hồ sơ pháp lý & minh chứng cơ sở nuôi',
              sub: app.submittedAt ? `Gửi lúc ${formatDateTime(app.submittedAt)}` : 'Thông tin đã khoá để đối chiếu',
              state: 'done',
            },
            {
              title: 'Quản trị viên thẩm định hồ sơ',
              sub: 'Đối chiếu giấy chứng nhận ĐKKD, vị trí bản đồ và ảnh dàn hộp có số. Trang tự động cập nhật khi có kết quả.',
              state: 'now',
            },
            {
              title: 'Mở khoá vận hành: Đánh số hộp & Tạo Lô P',
              sub: 'Mở ngay sau khi Quản trị viên phê duyệt',
              state: 'todo',
            },
          ]}
        />
      )}

      <OpKv
        items={[
          { label: 'Loại hình hộ nuôi', value: company ? 'Doanh nghiệp' : 'Hộ kinh doanh' },
          { label: company ? 'Tên doanh nghiệp' : 'Tên hộ kinh doanh', value: app.legalName },
          {
            label: company ? 'Mã số thuế / Mã số doanh nghiệp (10 chữ số)' : 'Mã số thuế / Số CCCD chủ hộ (12 chữ số)',
            value: <span className="op-mono">{app.taxCode}</span>,
          },
          ...(!company ? [
            { label: 'Số Giấy chứng nhận đăng ký hộ kinh doanh', value: <span className="op-mono">{app.businessRegNo ?? '—'}</span> },
          ] : []),
          { label: company ? 'Người đại diện theo pháp luật' : 'Chủ hộ / Người đại diện', value: party.representative ?? '—' },
          { label: 'Số điện thoại liên hệ', value: party.phone ?? '—' },
          { label: 'Địa chỉ cơ sở nuôi chính (Cơ sở 1)', value: app.farmAddress },
          {
            label: 'Tọa độ cơ sở nuôi',
            value: hasCoords
              ? <span className="op-mono">{app.farmLatitude!.toFixed(6)}, {app.farmLongitude!.toFixed(6)}</span>
              : 'Chưa xác nhận ghim',
          },
        ]}
      />

      {cert && (
        <div className="op-reg__uploaded">
          <span className="op-label">{company ? 'Giấy chứng nhận đăng ký doanh nghiệp' : 'Giấy chứng nhận đăng ký hộ kinh doanh'}</span>
          <PartyDocumentFile document={cert} path={`/api/me/party/documents/${cert.documentId}/file`} />
          <span className="op-field__hint">Lưu trữ bảo mật nội bộ, chỉ chủ hồ sơ và Quản trị viên xét duyệt được xem.</span>
        </div>
      )}

      {photoCount > 0 && (
        <div className="op-field">
          <span className="op-label">Ảnh dàn nuôi và hộp có số ({photoCount})</span>
          <div className="op-photo-grid">
            {legacyOnlyPhoto && (
              <div className="op-photo-grid__item">
                <AuthImage path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
              </div>
            )}
            {photos.map((photo, index) => (
              <div key={photo.photoId} className="op-photo-grid__item">
                <AuthImage path={`/api/operators/me/farm-photos/${photo.photoId}`} alt={`Ảnh cơ sở nuôi ${index + 1}`} />
              </div>
            ))}
          </div>
        </div>
      )}

      <p className="op-reg__subnote">
        Lưu ý: Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
      </p>
    </div>
  )
}

export default function OperatorRegistration() {
  const location = useLocation()
  const application = useGet<OperatorResponse>('/api/operators/me', undefined, {
    retry: false,
    refetchInterval: (query) => (query.state.data?.status === 'Submitted' ? 8_000 : false),
  })
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false })
  const isMember = useAuthStore((s) => !!s.user?.roles.includes('OperatorMember'))
  const isInvestor = useAuthStore((s) => !!s.user?.roles.includes('Investor'))
  const none = application.isError && httpStatus(application.error) === 404
  const app = application.data ?? null

  useEffect(() => {
    if (app && !isMember) void refreshSession().catch(() => {})
  }, [app, isMember])

  if (location.pathname === '/register-operator' && isMember && app && !app.canEdit) {
    return (
      <>
        <OpLoading label="Đang chuyển vào Cổng người nuôi…" />
        <Navigate to="/operator" replace />
      </>
    )
  }

  return (
    <div className="op-reg">
      <OpHeading title="Hồ sơ hộ nuôi" />

      <OpPanel
        title="Hồ sơ xét duyệt"
        action={app ? <StatusBadge kind="operator" value={app.status} /> : none ? <OpBadge tone="info">Chưa tạo</OpBadge> : undefined}
      >
        {application.isPending ? <OpLoading /> : application.isError && !none ? <OpError error={application.error} onRetry={() => void application.refetch()} /> : (
          <>
            {isInvestor && !app ? (
              <InvestorRoleConflictBanner />
            ) : (
              <>
                {party.data && (
                  <PartySummaryStrip
                    party={party.data}
                    showPartyCode={Boolean(app && app.status !== 'Draft')}
                    showRejectReason={app?.status !== 'Rejected'}
                  />
                )}
                {app?.status === 'Submitted' ? (
                  <OpNote tone="info">Hồ sơ đã gửi và đang chờ Admin xét duyệt. Sau khi được duyệt bạn có thể đánh số hộp và tạo Lô.</OpNote>
                ) : app?.status === 'Approved' ? (
                  <OpNote tone="ok">
                    Hồ sơ hộ nuôi đã được duyệt.{' '}
                    {isMember
                      ? <a className="op-link" href="/operator">Vào cổng người nuôi</a>
                      : <button type="button" className="op-link" onClick={() => void refreshSession()}>Mở cổng người nuôi</button>}
                  </OpNote>
                ) : app?.status === 'Rejected' ? (
                  <OpNote tone="danger">
                    <b>Hồ sơ bị từ chối:</b> {app.rejectionReason ?? party.data?.rejectReason ?? 'Vui lòng đối chiếu lại thông tin pháp lý và liên hệ Admin.'}
                    {app.rejectedSections?.length ? <><br />Phần cần sửa: <b>{sectionLabels(app.rejectedSections)}</b>. Sửa xong bấm Gửi lại hồ sơ.</> : null}
                  </OpNote>
                ) : app?.status === 'Suspended' ? (
                  <SuspendedOperatorBanner operator={app} />
                ) : null}
                {party.data && (!app || app.canEdit ? (
                  <ApplicationForm
                    key={`${party.data.partyId}-${app?.status === 'Rejected' ? 'rejected' : 'edit'}`}
                    app={app}
                    party={party.data}
                  />
                ) : (
                  <OperatorReadOnlyDossier app={app} party={party.data} />
                ))}
                {party.isError && <OpError error={party.error} onRetry={() => void party.refetch()} />}
              </>
            )}
          </>
        )}
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}
      {/* Tạm ẩn UI Bên liên quan (BR-008) theo chốt ngày 2026-12-03 vì dễ khai gian và khó kiểm soát; DB và logic chặn phía backend giữ nguyên. */}
    </div>
  )
}
