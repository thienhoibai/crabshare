/* /dang-ky-ho-nuoi, /operator/register — Hồ sơ hộ nuôi (UC04):
   Gộp hồ sơ xét duyệt, thông tin đối tác dùng chung (BR-001/003/005/013), giấy tờ ĐKKD, vị trí bản đồ và nhiều ảnh cơ sở vật chất (1–5 ảnh) vào một luồng duy nhất.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit,
   POST/DELETE /api/operators/me/farm-photos, GET/PUT /api/me/party, GET/POST /api/me/party/documents. */
import { useEffect, useMemo, useState, type FormEvent } from 'react'
import { Navigate, useLocation, useNavigate } from 'react-router'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Camera, Check, FileText, FileUp, Send, X } from '../../shared/ui/icons'
import type {
  OperatorFarmPhotoResponse, OperatorProfileRequest, OperatorResponse, PartyDocumentResponse, PartyResponse, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpFlow, OpHeading, OpKv, OpLoading, OpNote, OpPanel, StatusBadge,
  errorMessage, formatDateTime, http, label, toFormData, toast, useGet,
} from '../../shared/ui/console'
import { refreshSession } from '../auth/authApi'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinces, vnWardLabel, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import type { MapPosition } from '../../shared/party/LocationMap'
import { AddressPinPicker, searchAddressOnEnter } from '../../shared/party/AddressPinPicker'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { httpStatus } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorRegistration.css'

const MAX_FARM_PHOTOS = 5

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

const PARTY_TYPE_CHOICES: Array<{ value: 'Individual' | 'Household' | 'Company'; label: string; description: string }> = [
  { value: 'Individual', label: 'Cá nhân', description: 'Dùng CCCD, không cần số đăng ký kinh doanh.' },
  { value: 'Household', label: 'Hộ kinh doanh', description: 'Dùng CCCD của chủ hộ, số ĐKKD và giấy chứng nhận đăng ký hộ kinh doanh.' },
  { value: 'Company', label: 'Doanh nghiệp / HTX', description: 'Dùng mã số thuế 10 số, số ĐKKD và giấy chứng nhận đăng ký doanh nghiệp.' },
]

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
          Mã đối tác: <span>{party.partyCode}</span>
        </p>
      )}
      {showRejectReason && party.rejectReason && (
        <OpNote tone="danger">Bị từ chối xác minh đối tác: {party.rejectReason}</OpNote>
      )}
    </div>
  )
}

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
  const location = useLocation()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const userFullName = useAuthStore((s) => s.user?.fullName)
  const [partyType, setPartyType] = useState(party.partyType)
  const individual = partyType === 'Individual'
  const company = partyType === 'Company'
  const [f, setF] = useState({
    legalName: app?.legalName ?? '',
    taxCode: app?.taxCode ?? '',
    businessRegNo: app?.businessRegNo ?? party.registrationNo ?? '',
    representative: party.representative ?? userFullName ?? '',
    phone: party.phone ?? '',
  })
  const [errors, setErrors] = useState<FormErrors>({})
  const provinces = useVnProvinces()
  const [editedAddress, setEditedAddress] = useState<VnAddressValue | null>(null)
  const address = editedAddress ?? parseVnAddress(provinces, app?.farmAddress)
  const farmAddress = editedAddress
    ? [composeVnAddress(address.streetLine, address.wardName), address.provinceName].filter(Boolean).join(', ')
    : app?.farmAddress ?? ''
  const initialPin: MapPosition | null =
    app?.farmLatitude != null && app?.farmLongitude != null
      ? { latitude: app.farmLatitude, longitude: app.farmLongitude }
      : null
  const [farmPin, setFarmPin] = useState<MapPosition | null>(initialPin)
  const [pendingPhotos, setPendingPhotos] = useState<File[]>([])
  const [businessCertFile, setBusinessCertFile] = useState<File | null>(null)
  const [confirming, setConfirming] = useState(false)
  const canEdit = !app || app.canEdit
  const canUploadFarmPhoto = canEdit && (!app || app.memberRole === 'Owner')

  const existingPhotos: OperatorFarmPhotoResponse[] = app?.farmPhotos ?? []
  const legacyOnlyPhoto = Boolean(app?.hasFarmPhoto && existingPhotos.length === 0)
  const totalPhotoCount = existingPhotos.length + (legacyOnlyPhoto ? 1 : 0) + pendingPhotos.length

  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    enabled: !individual,
    retry: false,
  })
  const existingCert = documents.data?.find((d) => d.docType === 'BusinessRegistration') ?? null
  const pendingPhotoUrls = useObjectUrls(pendingPhotos)
  const businessCertPreview = useObjectUrl(businessCertFile)

  const province = findVnProvince(provinces, address.provinceName)
  const addressReady = editedAddress
    ? isVnAddressComplete(provinces, address)
    : Boolean(app?.farmAddress?.trim())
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
    partyType: string
    profile: OperatorProfileRequest
    representative: string
    phone: string
    farmPhotos: File[]
    businessCert: File | null
  }

  const persistDraftAsync = async ({ partyType: nextType, profile, representative, phone, farmPhotos, businessCert }: PersistPayload) => {
    const org = nextType !== 'Individual'
    const nextRegNo = org ? profile.businessRegNo || null : null
    const nextRep = org ? representative.trim() || userFullName?.trim() || profile.legalName : representative.trim() || null
    const nextPhone = phone.trim() || null

    const partyChanged =
      nextType !== party.partyType ||
      profile.legalName !== party.legalName ||
      nextRegNo !== (party.registrationNo ?? null) ||
      nextRep !== (party.representative ?? null) ||
      nextPhone !== (party.phone ?? null)

    if (partyChanged) {
      await http.put<PartyResponse>('/api/me/party', {
        legalName: profile.legalName,
        partyType: nextType,
        registrationNo: nextRegNo,
        representative: nextRep,
        phone: nextPhone,
      } satisfies UpdatePartyRequest)
    }

    const operatorChanged =
      !app ||
      profile.legalName !== app.legalName ||
      profile.taxCode !== app.taxCode ||
      (profile.businessRegNo ?? null) !== (app.businessRegNo ?? null) ||
      profile.farmAddress !== app.farmAddress ||
      (profile.farmLatitude ?? null) !== (app.farmLatitude ?? null) ||
      (profile.farmLongitude ?? null) !== (app.farmLongitude ?? null)

    const saved = !app
      ? (await http.post<OperatorResponse>('/api/operators', profile)).data
      : operatorChanged
        ? (await http.put<OperatorResponse>('/api/operators/me', profile)).data
        : app

    if (!app || !useAuthStore.getState().user?.roles.includes('OperatorMember')) {
      await refreshSession().catch(() => {})
    }

    if (org && businessCert) {
      await http.post<PartyDocumentResponse>(
        '/api/me/party/documents',
        toFormData({ DocType: 'BusinessRegistration', Note: '', File: businessCert }),
      )
    }

    for (const file of farmPhotos) {
      await http.post('/api/operators/me/farm-photos', toFormData({ File: file }))
    }

    return saved
  }

  const save = useMutation<OperatorResponse, unknown, PersistPayload>({
    retry: false,
    mutationFn: persistDraftAsync,
    onSuccess: (_saved, { farmPhotos, businessCert }) => {
      if (farmPhotos.length > 0) setPendingPhotos([])
      if (businessCert) setBusinessCertFile(null)
      toast('Đã lưu hồ sơ nháp.')
    },
    onSettled: () => { void queryClient.invalidateQueries() },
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
      setConfirming(false)
      queryClient.setQueryData(['/api/operators/me', undefined], submitted)
      void queryClient.invalidateQueries()
      toast('Đã gửi hồ sơ xét duyệt.')
      if (location.pathname === '/dang-ky-ho-nuoi') {
        navigate('/operator', { replace: true })
      }
    },
  })

  const registration = individual ? null : f.businessRegNo.trim()

  const taxCodeError = (val: string) => {
    const clean = val.trim()
    if (company) return /^[0-9]{10}$/.test(clean) ? undefined : 'Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.'
    if (individual) return /^[0-9]{12}$/.test(clean) ? undefined : 'Số CCCD phải gồm đúng 12 chữ số.'
    return /^[0-9]{12}$/.test(clean) ? undefined : 'Số định danh của chủ hộ phải gồm đúng 12 chữ số.'
  }

  const phoneError = (val: string) => {
    const clean = val.trim()
    if (!clean) return 'Vui lòng nhập số điện thoại liên hệ.'
    const digits = clean.replace(/\D/g, '')
    if (!/^[\d\s+().-]{9,15}$/.test(clean) || digits.length < 9 || digits.length > 15) {
      return 'Nhập số điện thoại hợp lệ (9–15 chữ số).'
    }
    return undefined
  }

  const scrollToField = (id: string) => {
    const el = document.getElementById(id)
    if (!el) return
    el.scrollIntoView({ behavior: 'smooth', block: 'center' })
    el.focus({ preventScroll: true })
  }

  const validateAll = (intent: 'draft' | 'submit'): { valid: boolean; firstErrorId?: string } => {
    const next: FormErrors = {}
    if (!f.legalName.trim()) {
      next.legalName = individual ? 'Vui lòng nhập họ và tên theo CCCD.' : 'Vui lòng nhập tên hộ kinh doanh / doanh nghiệp.'
    }
    const taxErr = taxCodeError(f.taxCode)
    if (taxErr) next.taxCode = taxErr
    if (!individual && !f.businessRegNo.trim()) {
      next.businessRegNo = 'Vui lòng nhập số đăng ký kinh doanh.'
    }
    if (!individual && !f.representative.trim()) {
      next.representative = 'Vui lòng nhập họ tên người đại diện.'
    }
    const pErr = phoneError(f.phone)
    if (pErr) next.phone = pErr

    const matchedProvince = findVnProvince(provinces, address.provinceName)
    if (editedAddress || !farmAddress.trim()) {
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
      if (!individual && !existingCert && !businessCertFile) {
        next.businessCert = 'Vui lòng tải giấy chứng nhận đăng ký kinh doanh trước khi gửi xét duyệt.'
      }
      if (totalPhotoCount === 0) {
        next.farmPhoto = 'Vui lòng tải ít nhất 1 ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.'
      }
    }

    setErrors(next)
    const order: (keyof FormErrors)[] = [
      'legalName', 'taxCode', 'businessRegNo', 'representative', 'phone', 'province', 'ward', 'street', 'location', 'businessCert', 'farmPhoto',
    ]
    const firstKey = order.find((k) => next[k])
    return { valid: !firstKey, firstErrorId: firstKey ? FIELD_IDS[firstKey] : undefined }
  }

  const buildProfile = (): OperatorProfileRequest => ({
    legalName: f.legalName.trim(),
    taxCode: f.taxCode.trim(),
    businessRegNo: registration,
    farmAddress: farmAddress.trim(),
    farmLatitude: farmPin ? Number(farmPin.latitude.toFixed(6)) : null,
    farmLongitude: farmPin ? Number(farmPin.longitude.toFixed(6)) : null,
  })

  const currentPayload = (): PersistPayload => ({
    partyType,
    profile: buildProfile(),
    representative: f.representative,
    phone: f.phone,
    farmPhotos: pendingPhotos,
    businessCert: businessCertFile,
  })

  const handleSaveDraft = () => {
    if (!canEdit) return
    const { valid, firstErrorId } = validateAll('draft')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    save.mutate(currentPayload())
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!canEdit) return
    const { valid, firstErrorId } = validateAll('submit')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    submitApplication.reset()
    setConfirming(true)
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

  const busy = save.isPending || submitApplication.isPending || deletePhoto.isPending

  return (
    <>
      <form
        className="op-form"
        onSubmit={handleSubmit}
        noValidate
        onKeyDown={searchAddressOnEnter}
      >
        <div className="op-field">
          <span className="op-label" id="op-reg-party-type-label">Loại hình đối tác</span>
          <div className="op-party-types" role="radiogroup" aria-labelledby="op-reg-party-type-label">
            {PARTY_TYPE_CHOICES.map((choice) => {
              const selected = partyType === choice.value
              const disabled = !canEdit || busy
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
                      setPartyType(choice.value)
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
                  <span id={`op-reg-type-${choice.value}-label`}>
                    {selected && <Check size={16} aria-hidden="true" />}
                    {choice.label}
                  </span>
                </label>
              )
            })}
          </div>
          <span className="op-field__hint">{PARTY_TYPE_CHOICES.find((choice) => choice.value === partyType)?.description}</span>
        </div>

        <div className="op-form__row">
          <Field
            label={individual ? 'Họ và tên (theo CCCD)' : 'Tên hộ kinh doanh / doanh nghiệp'}
            required
            htmlFor={FIELD_IDS.legalName}
            error={errors.legalName}
            hint={canEdit
              ? individual
                ? 'Nhập đúng như trên CCCD và khớp tên chủ tài khoản nhận tiền.'
                : 'Khớp tên chủ tài khoản nhận tiền.'
              : undefined}
            descriptionId="op-reg-legal-name-description"
          >
            <Input
              id={FIELD_IDS.legalName}
              value={f.legalName}
              placeholder={individual ? 'Nguyễn Văn A' : undefined}
              aria-describedby={errors.legalName || canEdit ? 'op-reg-legal-name-description' : undefined}
              maxLength={200}
              disabled={!canEdit}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, legalName: val }))
                if (errors.legalName && val.trim()) setErrors((prev) => ({ ...prev, legalName: undefined }))
              }}
            />
          </Field>

          <Field
            label={company ? 'Mã số thuế doanh nghiệp' : individual ? 'Số CCCD' : 'Số định danh của chủ hộ'}
            required
            htmlFor={FIELD_IDS.taxCode}
            error={errors.taxCode}
            hint={
              individual
                ? 'Gồm 12 chữ số. Dùng để xác minh danh tính chủ cơ sở nuôi; được bảo mật và chỉ quản trị viên xét duyệt được xem.'
                : company
                  ? 'Nhập đúng 10 chữ số.'
                  : 'Gồm 12 chữ số của chủ hộ. Dùng để xác minh danh tính; được bảo mật và chỉ quản trị viên xét duyệt được xem.'
            }
          >
            <Input
              id={FIELD_IDS.taxCode}
              value={f.taxCode}
              placeholder={company ? undefined : 'Ví dụ 012345678901'}
              maxLength={company ? 10 : 12}
              inputMode="numeric"
              disabled={!canEdit}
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

        {!individual && (
          <div className="op-form__row">
            <Field label="Số đăng ký kinh doanh" required htmlFor={FIELD_IDS.businessRegNo} error={errors.businessRegNo}>
              <Input
                id={FIELD_IDS.businessRegNo}
                value={f.businessRegNo}
                maxLength={30}
                disabled={!canEdit}
                onChange={(e) => {
                  const val = e.target.value
                  setF((old) => ({ ...old, businessRegNo: val }))
                  if (errors.businessRegNo && val.trim()) setErrors((prev) => ({ ...prev, businessRegNo: undefined }))
                }}
              />
            </Field>
            <Field label="Người đại diện" required htmlFor={FIELD_IDS.representative} error={errors.representative}>
              <Input
                id={FIELD_IDS.representative}
                value={f.representative}
                maxLength={150}
                disabled={!canEdit}
                onChange={(e) => {
                  const val = e.target.value
                  setF((old) => ({ ...old, representative: val }))
                  if (errors.representative && val.trim()) setErrors((prev) => ({ ...prev, representative: undefined }))
                }}
              />
            </Field>
          </div>
        )}

        <div className="op-form__row">
          <Field
            label="Số điện thoại liên hệ"
            required
            htmlFor={FIELD_IDS.phone}
            error={errors.phone}
            hint="Dùng để Admin và hệ thống liên hệ khi xét duyệt hồ sơ."
          >
            <Input
              id={FIELD_IDS.phone}
              type="tel"
              inputMode="tel"
              required
              value={f.phone}
              maxLength={15}
              disabled={!canEdit}
              onChange={(e) => {
                const val = e.target.value
                setF((old) => ({ ...old, phone: val }))
                if (errors.phone && !phoneError(val)) setErrors((prev) => ({ ...prev, phone: undefined }))
              }}
            />
          </Field>
        </div>

        {canEdit ? (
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
              <AddressPinPicker kind="farm"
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
          <Field label="Địa chỉ cơ sở nuôi chính (Cơ sở 1)"><Input value={farmAddress} readOnly /></Field>
        )}

        {!individual && (
          <Field
            label="Giấy chứng nhận đăng ký kinh doanh"
            required
            htmlFor={FIELD_IDS.businessCert}
            error={errors.businessCert}
            hint="Ảnh chụp hoặc bản PDF giấy chứng nhận đăng ký hộ kinh doanh / doanh nghiệp (tối đa 5 MB). Được mã hóa lưu trữ riêng tư, chỉ Quản trị viên xét duyệt được xem và không công khai."
          >
            {existingCert && !businessCertFile && (
              <div className="op-reg__uploaded">
                <PartyDocumentFile document={existingCert} path={`/api/me/party/documents/${existingCert.documentId}/file`} />
                <span className="op-field__hint">Đã tải giấy chứng nhận đăng ký.</span>
              </div>
            )}
            {canEdit && (
              <label className={`op-photo ${businessCertFile ? 'has-file' : ''}`}>
                <input
                  id={FIELD_IDS.businessCert}
                  type="file"
                  accept="image/jpeg,image/png,image/webp,application/pdf,.jpg,.jpeg,.png,.webp,.pdf"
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
        )}

        <Field
          label={`Ảnh dàn nuôi và hộp có số (${totalPhotoCount}/${MAX_FARM_PHOTOS})`}
          required
          htmlFor={FIELD_IDS.farmPhoto}
          error={errors.farmPhoto}
          hint={`Tối thiểu 1 ảnh, tối đa ${MAX_FARM_PHOTOS} ảnh (nên có ảnh toàn cảnh dàn nuôi và ảnh cận cảnh số trên hộp). JPG, PNG hoặc WebP, tối đa 5 MB/ảnh.`}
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

        <p className="op-reg__subnote">
          Lưu ý: Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau khi được duyệt và gửi ảnh xác minh cho từng cơ sở.
        </p>

        {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}

        {canEdit && (
          <div className="op-formfoot">
            <OpBtn type="button" variant="ghost" disabled={busy} onClick={handleSaveDraft}>
              {save.isPending ? 'Đang lưu…' : 'Lưu nháp'}
            </OpBtn>
            <OpBtn type="submit" variant="primary" disabled={busy}>
              <Send size={16} /> Gửi hồ sơ xét duyệt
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
          error={submitApplication.error}
          onConfirm={() => submitApplication.mutate(currentPayload())}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">
            Hồ sơ khoá lại cho tới khi Admin có kết quả. Sau khi gửi, bạn sẽ được chuyển vào Cổng người nuôi để theo dõi tiến trình xét duyệt.
          </p>
        </OpConfirm>
      )}
    </>
  )
}

function OperatorReadOnlyDossier({ app, party }: { app: OperatorResponse; party: PartyResponse }) {
  const individual = party.partyType === 'Individual'
  const company = party.partyType === 'Company'
  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    enabled: !individual,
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
              sub: 'Đối chiếu giấy chứng nhận ĐKKD / CCCD, vị trí bản đồ và ảnh dàn hộp có số. Trang tự động cập nhật khi có kết quả.',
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
          { label: 'Loại hình đối tác', value: label('partyType', party.partyType) },
          { label: individual ? 'Họ và tên (theo CCCD)' : 'Tên hộ kinh doanh / doanh nghiệp', value: app.legalName },
          {
            label: company ? 'Mã số thuế doanh nghiệp' : individual ? 'Số CCCD' : 'Số định danh của chủ hộ',
            value: <span className="op-mono">{app.taxCode}</span>,
          },
          ...(!individual ? [
            { label: 'Số đăng ký kinh doanh', value: <span className="op-mono">{app.businessRegNo ?? party.registrationNo ?? '—'}</span> },
            { label: 'Người đại diện', value: party.representative ?? '—' },
          ] : []),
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

      {!individual && cert && (
        <div className="op-reg__uploaded">
          <span className="op-label">Giấy chứng nhận đăng ký kinh doanh</span>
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
  const none = application.isError && httpStatus(application.error) === 404
  const app = application.data ?? null

  useEffect(() => {
    if (app && !isMember) void refreshSession().catch(() => {})
  }, [app, isMember])

  if (location.pathname === '/dang-ky-ho-nuoi' && isMember && app && !app.canEdit) {
    return <Navigate to="/operator" replace />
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
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}
      {/* Tạm ẩn UI Bên liên quan (BR-008) theo chốt ngày 2026-12-03 vì dễ khai gian và khó kiểm soát; DB và logic chặn phía backend giữ nguyên. */}
    </div>
  )
}
