/* /operator/register — Hồ sơ hộ nuôi (UC04): hồ sơ xét duyệt, địa điểm, hồ sơ đối tác, bên liên quan.
   GET/PUT /api/operators/me, POST /api/operators, POST /api/operators/me/submit, GET/PUT /api/me/party.
   Trang chỉ trả nội dung vì còn được dùng cho tài khoản đã đăng nhập nhưng chưa thuộc hộ nuôi nào. */
import { useEffect, useState, type FormEvent } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Check, Send } from 'lucide-react'
import type { OperatorProfileRequest, OperatorResponse, PartyResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Field, Input, OpBadge, OpBtn, OpConfirm, OpError, OpHeading, OpLoading, OpMore, OpNote, OpPanel, StatusBadge, errorMessage, http, label, toast, useGet,
  useSend,
} from '../../shared/ui/console'
import { refreshSession } from '../auth/authApi'
import {
  composeVnAddress, findVnProvince, parseVnAddress, useVnProvinces, vnWardLabel, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import { PartyDocuments } from '../../shared/party/PartyDocuments'
import PrimaryFarmLocation from './PrimaryFarmLocation'
import { httpStatus } from './opA'
import RelatedParties from './RelatedParties'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorRegistration.css'

type FormErrors = Partial<Record<'legalName' | 'taxCode' | 'businessRegNo' | 'province' | 'ward' | 'street' | 'farmPhoto', string>>

const FIELD_IDS = {
  legalName: 'op-reg-legal-name',
  taxCode: 'op-reg-tax-code',
  businessRegNo: 'op-reg-business-reg',
  province: 'op-reg-province',
  ward: 'op-reg-ward',
  street: 'op-reg-street',
  farmPhoto: 'op-reg-farm-photo',
} as const

const PARTY_TYPE_CHOICES: Array<{ value: 'Individual' | 'Household' | 'Company'; label: string; description: string }> = [
  { value: 'Individual', label: 'Cá nhân', description: 'Dùng CCCD, không cần số đăng ký kinh doanh.' },
  { value: 'Household', label: 'Hộ kinh doanh', description: 'Dùng CCCD của chủ hộ và số đăng ký kinh doanh.' },
  { value: 'Company', label: 'Doanh nghiệp / HTX', description: 'Dùng mã số thuế và số đăng ký kinh doanh.' },
]

function PreparationGuide() {
  return (
    <details className="op-prep">
      <summary className="op-prep__title">Bạn cần chuẩn bị</summary>
      <ul className="op-prep__grid">
        <li className="op-prep__item">
          <b>CCCD / Mã số thuế</b>
          <span>12 chữ số CCCD (cá nhân, chủ hộ) hoặc MST 10 số kèm số ĐKKD (doanh nghiệp / HTX).</span>
        </li>
        <li className="op-prep__item">
          <b>Địa chỉ cơ sở nuôi</b>
          <span>Tỉnh/Thành phố, Phường/Xã và địa chỉ chi tiết của cơ sở nuôi chính (Cơ sở 1).</span>
        </li>
        <li className="op-prep__item">
          <b>Ảnh xác minh</b>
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

function ApplicationForm({ app, party }: { app: OperatorResponse | null; party: PartyResponse }) {
  const queryClient = useQueryClient()
  const userFullName = useAuthStore((s) => s.user?.fullName)
  const [partyType, setPartyType] = useState(party.partyType)
  const individual = partyType === 'Individual'
  const company = partyType === 'Company'
  const [f, setF] = useState({
    legalName: app?.legalName ?? '', taxCode: app?.taxCode ?? '', businessRegNo: app?.businessRegNo ?? '',
  })
  const [errors, setErrors] = useState<FormErrors>({})
  const provinces = useVnProvinces()
  const [editedAddress, setEditedAddress] = useState<VnAddressValue | null>(null)
  const address = editedAddress ?? parseVnAddress(provinces, app?.farmAddress)
  const farmAddress = editedAddress
    ? [composeVnAddress(address.streetLine, address.wardName), address.provinceName].filter(Boolean).join(', ')
    : app?.farmAddress ?? ''
  const [confirming, setConfirming] = useState(false)
  const canEdit = !app || app.canEdit

  const save = useMutation<OperatorResponse, unknown, { partyType: string; profile: OperatorProfileRequest; intent: 'draft' | 'submit' }>({
    retry: false,
    mutationFn: async ({ partyType: nextType, profile }) => {
      if (nextType !== party.partyType) {
        const org = nextType !== 'Individual'
        await http.put<PartyResponse>('/api/me/party', {
          legalName: party.legalName,
          partyType: nextType,
          registrationNo: org ? party.registrationNo ?? null : null,
          representative: org ? party.representative?.trim() || userFullName?.trim() || party.legalName : party.representative ?? null,
          phone: party.phone ?? null,
        } satisfies UpdatePartyRequest)
      }
      const res = app
        ? await http.put<OperatorResponse>('/api/operators/me', profile)
        : await http.post<OperatorResponse>('/api/operators', profile)
      return res.data
    },
    onSuccess: (saved, { intent }) => {
      if (!app) {
        toast(intent === 'submit'
          ? 'Đã lưu hồ sơ nháp. Vui lòng tải ảnh dàn nuôi và hộp có số để hoàn tất gửi xét duyệt.'
          : 'Đã lưu hồ sơ nháp.')
        void refreshSession().catch(() => {})
      } else {
        toast(intent === 'draft' ? 'Đã lưu nháp.' : 'Đã lưu hồ sơ.')
        if (intent === 'submit' && saved.canSubmit && saved.hasFarmPhoto) setConfirming(true)
      }
    },
    onSettled: () => { void queryClient.invalidateQueries() },
  })
  const submit = useSend<OperatorResponse, void>('post', '/api/operators/me/submit', {
    success: 'Đã gửi hồ sơ xét duyệt.',
    onSuccess: () => setConfirming(false),
    quietError: true,
  })
  const upload = useSend<void, { File: File }>('post', '/api/operators/me/farm-photo', {
    form: true,
    quietError: true,
    success: 'Đã lưu ảnh trại.',
    onSuccess: () => setErrors((prev) => ({ ...prev, farmPhoto: undefined })),
  })

  const registration = individual ? null : f.businessRegNo.trim()
  const dirty = !app || partyType !== party.partyType || f.legalName !== app.legalName || f.taxCode !== app.taxCode ||
    registration !== (app.businessRegNo ?? null) || farmAddress !== app.farmAddress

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

  const validateAll = (): { valid: boolean; firstErrorId?: string } => {
    const next: FormErrors = {}
    if (!f.legalName.trim()) {
      next.legalName = individual ? 'Vui lòng nhập họ và tên theo CCCD.' : 'Vui lòng nhập tên hộ kinh doanh / doanh nghiệp.'
    }
    const taxErr = taxCodeError(f.taxCode)
    if (taxErr) next.taxCode = taxErr
    if (!individual && !f.businessRegNo.trim()) {
      next.businessRegNo = 'Vui lòng nhập số đăng ký kinh doanh.'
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

    setErrors(next)
    const order: (keyof FormErrors)[] = ['legalName', 'taxCode', 'businessRegNo', 'province', 'ward', 'street']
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
    const { valid, firstErrorId } = validateAll()
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    save.mutate({ partyType, profile: buildProfile(), intent: 'draft' })
  }

  const handleSubmit = (e: FormEvent) => {
    e.preventDefault()
    if (!canEdit) return
    const { valid, firstErrorId } = validateAll()
    if (!valid) {
      if (firstErrorId) scrollToField(firstErrorId)
      return
    }
    if (!app || dirty) {
      save.mutate({ partyType, profile: buildProfile(), intent: 'submit' })
      return
    }
    if (!app.hasFarmPhoto) {
      setErrors((prev) => ({ ...prev, farmPhoto: 'Vui lòng tải ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.' }))
      scrollToField(FIELD_IDS.farmPhoto)
      return
    }
    if (app.canSubmit) setConfirming(true)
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
                      setErrors((prev) => ({ ...prev, taxCode: undefined, businessRegNo: undefined, legalName: undefined }))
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
            hint={individual && canEdit ? 'Nhập đúng như trên CCCD.' : undefined}
            descriptionId="op-reg-legal-name-description"
          >
            <Input
              id={FIELD_IDS.legalName}
              value={f.legalName}
              placeholder={individual ? 'Nguyễn Văn A' : undefined}
              aria-describedby={errors.legalName || (individual && canEdit) ? 'op-reg-legal-name-description' : undefined}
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
          </div>
        )}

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
        {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}

        {app && (
          <Field
            label="Ảnh dàn nuôi và hộp có số"
            htmlFor={FIELD_IDS.farmPhoto}
            error={errors.farmPhoto}
            hint="Chụp rõ dàn nuôi và số trên hộp. JPG, PNG hoặc WebP, tối đa 5 MB."
          >
            {app.hasFarmPhoto && <AuthImage key={upload.submittedAt} path="/api/operators/me/farm-photo" alt="Ảnh trại đã gửi" />}
            {canEdit && app.memberRole === 'Owner' && (
              <input
                id={FIELD_IDS.farmPhoto}
                type="file"
                accept="image/jpeg,image/png,image/webp"
                capture="environment"
                disabled={upload.isPending}
                onChange={(event) => {
                  const file = event.currentTarget.files?.[0]
                  if (file) upload.mutate({ File: file })
                  event.currentTarget.value = ''
                }}
              />
            )}
            {upload.isError && <OpNote tone="danger">{errorMessage(upload.error)}</OpNote>}
          </Field>
        )}

        {canEdit && (
          <div className="op-formfoot">
            <OpBtn type="button" variant="ghost" disabled={busy} onClick={handleSaveDraft}>
              {save.isPending ? 'Đang lưu…' : 'Lưu nháp'}
            </OpBtn>
            <OpBtn type="submit" variant="primary" disabled={busy || upload.isPending}>
              <Send size={16} /> Gửi hồ sơ xét duyệt
            </OpBtn>
          </div>
        )}
      </form>
      {/* OpConfirm tự render <form>, phải đặt ngoài <form> của ApplicationForm để tránh nested form. */}
      {confirming && app && (
        <OpConfirm title="Gửi hồ sơ xét duyệt" sub={app.legalName} confirmLabel="Gửi" pending={submit.isPending} error={submit.error}
          onConfirm={() => submit.mutate()} onClose={() => setConfirming(false)}>
          <p className="rd-muted">Hồ sơ khoá lại cho tới khi Admin có kết quả.</p>
        </OpConfirm>
      )}
    </>
  )
}

function PartyForm({ party, canEditType }: { party: PartyResponse; canEditType: boolean }) {
  const [f, setF] = useState({
    legalName: party.legalName, registrationNo: party.registrationNo ?? '', representative: party.representative ?? '', phone: party.phone ?? '',
  })
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { success: 'Đã lưu hồ sơ đối tác.', quietError: true })
  const organisation = party.partyType !== 'Individual'
  const onSave = (e: FormEvent) => {
    e.preventDefault()
    save.mutate({
      legalName: f.legalName.trim(), partyType: party.partyType, registrationNo: organisation ? f.registrationNo.trim() || null : null,
      representative: f.representative.trim() || null, phone: f.phone.trim() || null,
    })
  }
  return (
    <form className="op-form" onSubmit={onSave}>
      <div className="op-inline">
        <OpBadge>{party.partyCode}</OpBadge>
        <StatusBadge kind="verification" value={party.verificationStatus} />
        {party.roles.map((r) => <OpBadge key={r.roleType} tone={r.status === 'Active' ? 'ok' : r.status === 'Pending' ? 'warn' : 'mute'}>{label('roleType', r.roleType)} · {label('partyRole', r.status)}</OpBadge>)}
      </div>
      {party.rejectReason && <OpNote tone="danger">Bị từ chối xác minh: {party.rejectReason}</OpNote>}
      <div className="op-form__row">
        <Field label="Tên pháp lý" required hint="Phải khớp tên chủ tài khoản nhận tiền">
          <Input value={f.legalName} maxLength={200} onChange={(e) => setF({ ...f, legalName: e.target.value })} />
        </Field>
        <Field label="Loại đối tác" hint={canEditType ? 'Chỉnh ở phần Hồ sơ xét duyệt phía trên.' : undefined}>
          <Input value={label('partyType', party.partyType)} readOnly />
        </Field>
      </div>
      <div className="op-form__row">
        {organisation && <Field label="Số đăng ký đối tác">
          <Input value={f.registrationNo} maxLength={30} onChange={(e) => setF({ ...f, registrationNo: e.target.value })} />
        </Field>}
        <Field label="Người đại diện" required={organisation}>
          <Input value={f.representative} maxLength={150} onChange={(e) => setF({ ...f, representative: e.target.value })} />
        </Field>
        <Field label="Điện thoại">
          <Input type="tel" inputMode="tel" value={f.phone} maxLength={15} onChange={(e) => setF({ ...f, phone: e.target.value })} />
        </Field>
      </div>
      {save.isError && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
      <div className="op-formfoot">
        <OpBtn type="submit" variant="ghost" disabled={!f.legalName.trim() || (organisation && !f.representative.trim()) || save.isPending}>
          {save.isPending ? 'Đang lưu…' : 'Lưu hồ sơ đối tác'}
        </OpBtn>
      </div>
    </form>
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
            {party.data && <ApplicationForm key={`${app?.operatorId ?? 'new'}-${app?.status}`}
              app={app} party={party.data} />}
            {party.isError && <OpError error={party.error} onRetry={() => void party.refetch()} />}
          </>
        )}
      </OpPanel>

      {app?.status === 'Approved' && app.memberRole === 'Owner' && <PrimaryFarmLocation application={app} />}

      {(party.data || app) && (
        <OpPanel title="Thông tin khác">
          {party.data && (
            <OpMore label="Hồ sơ đối tác">
              <PartyForm key={`${party.data.partyId}-${party.data.partyType}-${party.data.verificationStatus}`} party={party.data} canEditType={!app || app.canEdit} />
              <PartyDocuments party={party.data} />
            </OpMore>
          )}
          {app && <RelatedParties />}
        </OpPanel>
      )}
    </div>
  )
}
