/* /dang-ky-ho-nuoi, /operator/register — Hồ sơ hộ nuôi (UC04):
   Gộp hồ sơ xét duyệt, thông tin đối tác dùng chung (BR-001/003/005/013), giấy tờ ĐKKD và ảnh cơ sở vật chất vào một luồng duy nhất.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit, POST /api/operators/me/farm-photo,
   GET/PUT /api/me/party, GET/POST /api/me/party/documents. */
import { useEffect, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Camera, Check, FileText, FileUp, Send } from 'lucide-react'
import type {
  OperatorProfileRequest, OperatorResponse, PartyDocumentResponse, PartyResponse, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpHeading, OpLoading, OpNote, OpPanel, StatusBadge,
  errorMessage, http, label, toFormData, toast, useGet, useSend,
} from '../../shared/ui/console'
import { refreshSession } from '../auth/authApi'
import {
  composeVnAddress, findVnProvince, parseVnAddress, useVnProvinces, vnWardLabel, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { httpStatus } from './opA'
import RelatedParties from './RelatedParties'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorRegistration.css'

type FormErrors = Partial<Record<
  'legalName' | 'taxCode' | 'businessRegNo' | 'representative' | 'province' | 'ward' | 'street' | 'businessCert' | 'farmPhoto',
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

function PreparationGuide() {
  return (
    <details className="op-prep">
      <summary className="op-prep__title">Bạn cần chuẩn bị</summary>
      <ul className="op-prep__grid">
        <li className="op-prep__item">
          <b>CCCD / Mã số thuế</b>
          <span>12 chữ số CCCD (cá nhân, chủ hộ) hoặc MST 10 số kèm số &amp; giấy ĐKKD (hộ kinh doanh / doanh nghiệp).</span>
        </li>
        <li className="op-prep__item">
          <b>Địa chỉ cơ sở nuôi</b>
          <span>Tỉnh/Thành phố, Phường/Xã và địa chỉ chi tiết của cơ sở nuôi chính (Cơ sở 1).</span>
        </li>
        <li className="op-prep__item">
          <b>Ảnh cơ sở vật chất</b>
          <span>Ảnh chụp rõ dàn nuôi và hộp nuôi có đánh số (JPG, PNG hoặc WebP, tối đa 5 MB).</span>
        </li>
        <li className="op-prep__item">
          <b>Thời gian duyệt</b>
          <span>Quản trị viên xét duyệt hồ sơ trong vòng 1–2 ngày làm việc.</span>
        </li>
      </ul>
    </details>
  )
}

function PartySummaryStrip({ party, showRejectReason }: { party: PartyResponse; showRejectReason: boolean }) {
  return (
    <div className="op-party-summary">
      <div className="op-inline">
        <OpBadge>{party.partyCode}</OpBadge>
        <StatusBadge kind="verification" value={party.verificationStatus} />
        {party.roles.map((r) => (
          <OpBadge key={r.roleType} tone={r.status === 'Active' ? 'ok' : r.status === 'Pending' ? 'warn' : 'mute'}>
            {label('roleType', r.roleType)} · {label('partyRole', r.status)}
          </OpBadge>
        ))}
      </div>
      {showRejectReason && party.rejectReason && (
        <OpNote tone="danger">Bị từ chối xác minh đối tác: {party.rejectReason}</OpNote>
      )}
    </div>
  )
}

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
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
  const [farmPhotoFile, setFarmPhotoFile] = useState<File | null>(null)
  const [businessCertFile, setBusinessCertFile] = useState<File | null>(null)
  const [photoVersion, setPhotoVersion] = useState(0)
  const [confirming, setConfirming] = useState(false)
  const canEdit = !app || app.canEdit
  const canUploadFarmPhoto = canEdit && (!app || app.memberRole === 'Owner')

  const documents = useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, {
    enabled: !individual,
    retry: false,
  })
  const existingCert = documents.data?.find((d) => d.docType === 'BusinessRegistration') ?? null
  const farmPhotoPreview = useObjectUrl(farmPhotoFile)
  const businessCertPreview = useObjectUrl(businessCertFile)

  const save = useMutation<
    { saved: OperatorResponse; hasPhoto: boolean },
    unknown,
    {
      partyType: string
      profile: OperatorProfileRequest
      representative: string
      phone: string
      farmPhoto: File | null
      businessCert: File | null
      intent: 'draft' | 'submit'
    }
  >({
    retry: false,
    mutationFn: async ({ partyType: nextType, profile, representative, phone, farmPhoto, businessCert }) => {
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
        profile.farmAddress !== app.farmAddress

      const saved = !app
        ? (await http.post<OperatorResponse>('/api/operators', profile)).data
        : operatorChanged
          ? (await http.put<OperatorResponse>('/api/operators/me', profile)).data
          : app

      if (!app) {
        await refreshSession().catch(() => {})
      }

      if (org && businessCert) {
        await http.post<PartyDocumentResponse>(
          '/api/me/party/documents',
          toFormData({ DocType: 'BusinessRegistration', Note: '', File: businessCert }),
        )
      }

      if (farmPhoto) {
        await http.post('/api/operators/me/farm-photo', toFormData({ File: farmPhoto }))
      }

      return { saved, hasPhoto: saved.hasFarmPhoto || Boolean(farmPhoto) }
    },
    onSuccess: ({ saved, hasPhoto }, { intent, farmPhoto, businessCert }) => {
      if (farmPhoto) {
        setFarmPhotoFile(null)
        setPhotoVersion((v) => v + 1)
      }
      if (businessCert) {
        setBusinessCertFile(null)
      }
      if (intent === 'submit' && saved.canSubmit && hasPhoto) {
        setConfirming(true)
      } else {
        toast(app ? 'Đã lưu hồ sơ nháp.' : 'Đã lưu hồ sơ nháp.')
      }
    },
    onSettled: () => { void queryClient.invalidateQueries() },
  })

  const submit = useSend<OperatorResponse, void>('post', '/api/operators/me/submit', {
    success: 'Đã gửi hồ sơ xét duyệt.',
    onSuccess: () => setConfirming(false),
    quietError: true,
  })

  const registration = individual ? null : f.businessRegNo.trim()
  const partyDirty =
    partyType !== party.partyType ||
    f.legalName.trim() !== party.legalName ||
    (individual ? null : f.businessRegNo.trim() || null) !== (party.registrationNo ?? null) ||
    (!individual && f.representative.trim() !== (party.representative ?? '')) ||
    (f.phone.trim() || null) !== (party.phone ?? null)

  const operatorDirty =
    !app ||
    f.legalName.trim() !== app.legalName ||
    f.taxCode.trim() !== app.taxCode ||
    registration !== (app.businessRegNo ?? null) ||
    farmAddress.trim() !== app.farmAddress

  const dirty = partyDirty || operatorDirty || Boolean(farmPhotoFile) || Boolean(businessCertFile)

  const taxCodeError = (val: string) => {
    const clean = val.trim()
    if (company) return /^[0-9]{10}$/.test(clean) ? undefined : 'Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.'
    if (individual) return /^[0-9]{12}$/.test(clean) ? undefined : 'Số CCCD phải gồm đúng 12 chữ số.'
    return /^[0-9]{12}$/.test(clean) ? undefined : 'Số định danh của chủ hộ phải gồm đúng 12 chữ số.'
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
      if (!individual && !existingCert && !businessCertFile) {
        next.businessCert = 'Vui lòng tải giấy chứng nhận đăng ký kinh doanh trước khi gửi xét duyệt.'
      }
      if (!app?.hasFarmPhoto && !farmPhotoFile) {
        next.farmPhoto = 'Vui lòng tải ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.'
      }
    }

    setErrors(next)
    const order: (keyof FormErrors)[] = [
      'legalName', 'taxCode', 'businessRegNo', 'representative', 'province', 'ward', 'street', 'businessCert', 'farmPhoto',
    ]
    const firstKey = order.find((k) => next[k])
    return { valid: !firstKey, firstErrorId: firstKey ? FIELD_IDS[firstKey] : undefined }
  }

  const buildProfile = (): OperatorProfileRequest => ({
    legalName: f.legalName.trim(),
    taxCode: f.taxCode.trim(),
    businessRegNo: registration,
    farmAddress: farmAddress.trim(),
  })

  const handleSaveDraft = () => {
    if (!canEdit) return
    const { valid, firstErrorId } = validateAll('draft')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    save.mutate({
      partyType,
      profile: buildProfile(),
      representative: f.representative,
      phone: f.phone,
      farmPhoto: farmPhotoFile,
      businessCert: businessCertFile,
      intent: 'draft',
    })
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!canEdit) return
    const { valid, firstErrorId } = validateAll('submit')
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    if (dirty) {
      save.mutate({
        partyType,
        profile: buildProfile(),
        representative: f.representative,
        phone: f.phone,
        farmPhoto: farmPhotoFile,
        businessCert: businessCertFile,
        intent: 'submit',
      })
      return
    }
    if (app?.canSubmit) setConfirming(true)
  }

  const busy = save.isPending || submit.isPending

  return (
    <>
      {canEdit && <PreparationGuide />}
      <form className="op-form" onSubmit={handleSubmit} noValidate>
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
          <Field label="Số điện thoại liên hệ" htmlFor={FIELD_IDS.phone} hint="Dùng để Admin và hệ thống liên hệ khi xét duyệt hồ sơ.">
            <Input
              id={FIELD_IDS.phone}
              type="tel"
              inputMode="tel"
              value={f.phone}
              maxLength={15}
              disabled={!canEdit}
              onChange={(e) => setF((old) => ({ ...old, phone: e.target.value }))}
            />
          </Field>
        </div>

        {canEdit ? (
          <VnAddressPicker
            searchable
            value={address}
            onChange={(next) => {
              setEditedAddress(next)
              setErrors((prev) => ({
                ...prev,
                province: next.provinceName ? undefined : prev.province,
                ward: next.wardName ? undefined : prev.ward,
                street: next.streetLine.trim() ? undefined : prev.street,
              }))
            }}
            provinces={provinces}
            streetLabel="Địa chỉ cơ sở nuôi chính (Cơ sở 1)"
            streetHint="Chỉ nhập số nhà và tên đường, hoặc tên ấp, khóm nếu cơ sở không có số nhà và tên đường."
            streetPlaceholder="Ví dụ: Số 12 đường Hùng Vương hoặc Ấp Kinh Tắc"
            errors={{ province: errors.province, ward: errors.ward, street: errors.street }}
            ids={{ province: FIELD_IDS.province, ward: FIELD_IDS.ward, street: FIELD_IDS.street }}
          />
        ) : (
          <Field label="Địa chỉ cơ sở nuôi chính (Cơ sở 1)"><Input value={farmAddress} readOnly /></Field>
        )}

        <p className="op-reg__subnote">Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau và gửi ảnh xác minh cho từng cơ sở.</p>

        {!individual && (
          <Field
            label="Giấy chứng nhận đăng ký kinh doanh"
            required
            htmlFor={FIELD_IDS.businessCert}
            error={errors.businessCert}
            hint="Ảnh chụp hoặc bản PDF giấy chứng nhận đăng ký hộ kinh doanh / doanh nghiệp (tối đa 5 MB)."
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
          label="Ảnh dàn nuôi và hộp có số"
          required
          htmlFor={FIELD_IDS.farmPhoto}
          error={errors.farmPhoto}
          hint="Chụp rõ dàn nuôi và số trên hộp nuôi tại cơ sở. JPG, PNG hoặc WebP, tối đa 5 MB."
        >
          {app?.hasFarmPhoto && !farmPhotoFile && (
            <div className="op-reg__uploaded">
              <AuthImage key={photoVersion} path="/api/operators/me/farm-photo" alt="Ảnh cơ sở nuôi đã gửi" />
            </div>
          )}
          {canUploadFarmPhoto && (
            <label className={`op-photo ${farmPhotoFile ? 'has-file' : ''}`}>
              <input
                id={FIELD_IDS.farmPhoto}
                type="file"
                accept="image/jpeg,image/png,image/webp"
                capture="environment"
                disabled={busy}
                onChange={(event) => {
                  const file = event.currentTarget.files?.[0] ?? null
                  if (file) {
                    setFarmPhotoFile(file)
                    setErrors((prev) => ({ ...prev, farmPhoto: undefined }))
                  }
                  event.currentTarget.value = ''
                }}
              />
              {farmPhotoPreview && farmPhotoFile ? (
                <>
                  <img src={farmPhotoPreview} alt="Ảnh cơ sở nuôi đã chọn" />
                  <span className="op-photo__bar"><span>{farmPhotoFile.name}</span><span>Bấm để thay ảnh</span></span>
                </>
              ) : (
                <>
                  <Camera size={24} aria-hidden="true" />
                  <b>{app?.hasFarmPhoto ? 'Chọn ảnh mới để thay thế' : 'Chụp hoặc chọn ảnh dàn nuôi và hộp có số'}</b>
                  <small>JPG, PNG hoặc WebP · tối đa 5 MB</small>
                </>
              )}
            </label>
          )}
        </Field>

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
          pending={submit.isPending}
          error={submit.error}
          onConfirm={() => submit.mutate()}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">Hồ sơ khoá lại cho tới khi Admin có kết quả.</p>
        </OpConfirm>
      )}
    </>
  )
}

export default function OperatorRegistration() {
  const application = useGet<OperatorResponse>('/api/operators/me', undefined, { retry: false })
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false })
  const isMember = useAuthStore((s) => !!s.user?.roles.includes('OperatorMember'))
  const none = application.isError && httpStatus(application.error) === 404
  const app = application.data ?? null

  useEffect(() => {
    if (app && !isMember) void refreshSession().catch(() => {})
  }, [app, isMember])

  return (
    <div className="op-reg">
      <OpHeading title="Hồ sơ hộ nuôi" />

      <OpPanel
        title="Hồ sơ xét duyệt"
        action={app ? <StatusBadge kind="operator" value={app.status} /> : none ? <OpBadge tone="info">Chưa tạo</OpBadge> : undefined}
      >
        {application.isPending ? <OpLoading /> : application.isError && !none ? <OpError error={application.error} onRetry={() => void application.refetch()} /> : (
          <>
            {party.data && <PartySummaryStrip party={party.data} showRejectReason={app?.status !== 'Rejected'} />}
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
            {party.data && (
              <ApplicationForm
                key={`${app?.operatorId ?? 'new'}-${app?.status}-${party.data.partyId}`}
                app={app}
                party={party.data}
              />
            )}
            {party.isError && <OpError error={party.error} onRetry={() => void party.refetch()} />}
          </>
        )}
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}

      {app && isMember && (
        <OpPanel title="Bên liên quan">
          <RelatedParties />
        </OpPanel>
      )}
    </div>
  )
}
