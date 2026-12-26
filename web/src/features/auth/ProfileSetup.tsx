import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useNavigate, useSearchParams } from 'react-router'
import {
  Check, ContactRound, MapPin, Package, QrCode, ScanLine, ShieldCheck,
} from '../../shared/ui/icons'
import type {
  KycStatusResponse, PartyDocumentResponse, PartyResponse, PartySiteResponse, SiteRequest, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import { resolveNextPathFor, useAuthStore } from '../../shared/auth/authStore'
import { partyTypeOfTaxCode, taxCodeError } from '../../shared/lib/vnBusinessReg'
import { AddressPinPicker, searchAddressOnEnter } from '../../shared/party/AddressPinPicker'
import type { MapPosition } from '../../shared/party/LocationMap'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinces, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import {
  ErrorNote, FormErrors, AccountAvatarMenu, Field, Input, OpBtn, OpLoading, OpNote, OpSkeleton, QueryView, http, toFormData, toast, useGet, useSend,
} from '../../shared/ui/console'
import { Logo, Shell } from '../../shared/ui/kit/kit'
import KycVerification from '../accounts/KycVerification'
import PayoutAccountForm from '../accounts/PayoutAccountForm'
import { CertificateField, latestCertificate, prepareCertificate } from '../operator/RegistrationUploads'
import { refreshSession } from './authApi'
import PartyVerificationGuide from './PartyVerificationGuide'
import '../operator/operatorRegistration.css'
import './profile-setup.css'

const INVESTOR_TITLES = ['Thông tin cá nhân', 'Xác minh danh tính eKYC', 'Tài khoản nhận tiền']

const cleanPhone = (value: string) => value.trim().replace(/[ ().-]/g, '')
const isValidVnPhone = (value: string) => /^(?:0|\+84)[1-9][0-9]{8,9}$/.test(cleanPhone(value))

/** Biểu mẫu đăng ký đã thu họ tên và số điện thoại nên vào thẳng bước eKYC; hồ sơ còn thiếu mới dừng ở bước thông tin cá nhân. */
const firstInvestorStep = (party: PartyResponse) => (party.legalName.trim() && isValidVnPhone(party.phone ?? '') ? 1 : 0)

function FieldHelp({ title, children }: { title: string; children: ReactNode }) {
  return <aside className="setup-field-help"><h3>{title}</h3>{children}</aside>
}

function StepMarker({ completed }: { completed: boolean }) {
  return completed ? <Check size={14} weight="bold" aria-hidden="true" /> : null
}

const CUSTOMER_FIELD_IDS = {
  legalName: 'customer-legal-name',
  taxCode: 'customer-tax-code',
  representative: 'customer-representative',
  phone: 'customer-phone',
  province: 'setup-province',
  ward: 'setup-ward',
  street: 'setup-street',
  pin: 'setup-delivery-pin',
  certificate: 'customer-certificate',
} as const

/** Hồ sơ khách mua sỉ: hộ kinh doanh hoặc doanh nghiệp, gửi giấy chứng nhận để Admin duyệt như hồ sơ chủ trại. Bị từ chối thì sửa và gửi lại ở đây. */
function CustomerWizard({ party }: { party: PartyResponse }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const user = useAuthStore((s) => s.user)!
  const provinces = useVnProvinces()

  const existingSite = party.sites.find((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active' && s.isDefault)
    ?? party.sites.find((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active')

  const [legalName, setLegalName] = useState(party.legalName && party.legalName !== user.fullName ? party.legalName : '')
  const [taxCode, setTaxCode] = useState(party.registrationNo ?? '')
  const [representative, setRepresentative] = useState(party.representative ?? user.fullName ?? '')
  const [phone, setPhone] = useState(party.phone ?? user.phone ?? '')
  const [certFile, setCertFile] = useState<File | null>(null)
  const [certError, setCertError] = useState<string>()
  const [certProcessing, setCertProcessing] = useState(false)
  const [address, setAddress] = useState<VnAddressValue>(() =>
    existingSite ? parseVnAddress(provinces, existingSite.addressLine, existingSite.province) : { provinceName: '', wardName: '', streetLine: '' },
  )
  const [touchedAddress, setTouchedAddress] = useState(false)
  const [pin, setPin] = useState<MapPosition | null>(() =>
    existingSite?.deliveryPinConfirmed && existingSite.latitude != null && existingSite.longitude != null
      ? { latitude: existingSite.latitude, longitude: existingSite.longitude }
      : null,
  )
  const [createdSiteId, setCreatedSiteId] = useState<number | null>(existingSite?.siteId ?? null)
  const [attempted, setAttempted] = useState(false)
  const [submitError, setSubmitError] = useState<unknown>(null)
  const [sending, setSending] = useState(false)
  const existingCert = latestCertificate(useGet<PartyDocumentResponse[]>('/api/me/party/documents', undefined, { retry: false }).data)
  const detectedType = partyTypeOfTaxCode(taxCode)

  useEffect(() => {
    if (!existingSite || touchedAddress || provinces.length === 0) return
    setAddress(parseVnAddress(provinces, existingSite.addressLine, existingSite.province))
  }, [provinces, existingSite, touchedAddress])

  const createSite = useSend<PartySiteResponse, SiteRequest>('post', '/api/me/sites', { quietError: true })
  const updateSite = useSend<PartySiteResponse, SiteRequest>('put', `/api/me/sites/${createdSiteId ?? 0}`, { quietError: true })
  const saveParty = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { quietError: true })

  const matchedProvince = findVnProvince(provinces, address.provinceName)
  const addressReady = isVnAddressComplete(provinces, address)
  const center = { latitude: matchedProvince?.lat ?? 16.05, longitude: matchedProvince?.lng ?? 108.2 }

  const errors = {
    legalName: legalName.trim() ? '' : 'Vui lòng nhập tên hộ kinh doanh hoặc doanh nghiệp.',
    taxCode: taxCodeError(taxCode, legalName) ?? '',
    representative: representative.trim() ? '' : 'Vui lòng nhập tên chủ hộ hoặc người đại diện.',
    phone: !phone.trim() ? 'Vui lòng nhập số điện thoại liên hệ.' : isValidVnPhone(phone) ? '' : 'Số điện thoại không hợp lệ (VD: 0901234567 hoặc +84901234567).',
    province: address.provinceName.trim() ? '' : 'Chọn Tỉnh / Thành phố.',
    ward: address.wardName.trim() ? '' : 'Chọn Phường / Xã.',
    street: address.streetLine.trim() ? '' : 'Nhập số nhà, tên đường hoặc ấp/khóm.',
    pin: pin ? '' : 'Hãy xác nhận ghim vị trí giao hàng trên bản đồ.',
    certificate: certFile || existingCert ? '' : 'Vui lòng chọn ảnh hoặc PDF giấy chứng nhận đăng ký kinh doanh.',
  }

  const shownErr = (key: keyof typeof errors) => (attempted ? errors[key] : '')

  async function pickCertificate(selected: File) {
    setCertProcessing(true)
    const { file, error } = await prepareCertificate(selected)
    if (file) setCertFile(file)
    setCertError(error)
    setCertProcessing(false)
  }

  async function handleComplete(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitError(null)
    const firstInvalid = (Object.keys(CUSTOMER_FIELD_IDS) as (keyof typeof errors)[]).find((key) => errors[key])
    if (firstInvalid || !pin || !detectedType) {
      setAttempted(true)
      requestAnimationFrame(() => document.getElementById(CUSTOMER_FIELD_IDS[firstInvalid ?? 'pin'])?.focus())
      return
    }

    const storeName = legalName.trim()
    const contactName = (representative.trim() || user.fullName).trim() || null
    const sitePayload: SiteRequest = {
      siteType: 'DeliveryAddress',
      name: storeName.slice(0, 150),
      addressLine: composeVnAddress(address.streetLine, address.wardName),
      province: address.provinceName.trim() || null,
      latitude: Number(pin.latitude.toFixed(6)),
      longitude: Number(pin.longitude.toFixed(6)),
      deliveryPinConfirmed: true,
      contactName,
      contactPhone: cleanPhone(phone),
      isDefault: true,
    }

    const profile: UpdatePartyRequest = {
      legalName: storeName,
      partyType: detectedType,
      registrationNo: taxCode.trim(),
      representative: contactName,
      phone: cleanPhone(phone),
      completeCustomerProfile: false,
      customerType: null,
    }

    setSending(true)
    try {
      if (createdSiteId) {
        await updateSite.mutateAsync(sitePayload)
      } else {
        const created = await createSite.mutateAsync(sitePayload)
        setCreatedSiteId(created.siteId)
      }

      if (certFile) {
        // Máy chủ chỉ nhận giấy tờ của hộ kinh doanh, doanh nghiệp nên phải lưu loại đơn vị trước khi gửi giấy.
        await saveParty.mutateAsync(profile)
        await http.post('/api/me/party/documents', toFormData({ DocType: 'BusinessRegistration', Note: '', File: certFile }), { timeout: 120_000 })
        setCertFile(null)
        await queryClient.invalidateQueries({ queryKey: ['/api/me/party/documents'] })
      }
      await saveParty.mutateAsync({ ...profile, completeCustomerProfile: true })

      await refreshSession()
      await queryClient.invalidateQueries({ queryKey: ['/api/me/party'] })
      await queryClient.invalidateQueries({ queryKey: ['/api/me/sites'] })
      toast('Đã gửi hồ sơ mua sỉ. Admin sẽ kiểm tra và duyệt.')
      navigate('/customer/direct-sales', { replace: true })
    } catch (err) {
      setSubmitError(err)
    } finally {
      setSending(false)
    }
  }

  return (
    <div className="setup-single">
      <section className="setup-card">
        <h2>Thông tin đơn vị mua</h2>
        <p className="setup-card__lead">
          Điền đúng như trên giấy chứng nhận đăng ký. Trong lúc chờ Admin duyệt, bạn vẫn xem được các lô cua đang bán.
        </p>
        {party.verificationStatus === 'Rejected' && (
          <OpNote tone="danger">Hồ sơ bị từ chối{party.rejectReason ? `: ${party.rejectReason}` : ''}. Sửa lại rồi gửi để Admin duyệt tiếp.</OpNote>
        )}

        <form className="op-form" onSubmit={(e) => void handleComplete(e)} onKeyDown={searchAddressOnEnter} noValidate><FormErrors error={submitError}>
          <Field name="legalName"
            label="Tên hộ kinh doanh / doanh nghiệp"
            required
            htmlFor="customer-legal-name"
            error={shownErr('legalName') ? <span role="alert">{shownErr('legalName')}</span> : undefined}
            descriptionId="customer-legal-name-desc"
          >
            <Input
              id="customer-legal-name"
              value={legalName}
              maxLength={200}
              placeholder="Ví dụ: Hộ kinh doanh Quán Hải Sản Cô Ba"
              aria-invalid={shownErr('legalName') ? true : undefined}
              aria-describedby={shownErr('legalName') ? 'customer-legal-name-desc' : undefined}
              onChange={(e) => setLegalName(e.target.value)}
            />
          </Field>

          <Field name="registrationNo"
            label="Mã số thuế hoặc số CCCD chủ hộ"
            required
            htmlFor="customer-tax-code"
            hint={detectedType && !errors.taxCode
              ? <span className="op-reg__type"><Check size={14} aria-hidden="true" />Loại hình: {detectedType === 'Company' ? 'Doanh nghiệp' : 'Hộ kinh doanh'}</span>
              : 'Hộ kinh doanh nhập 12 số CCCD của chủ hộ. Doanh nghiệp nhập 10 số mã số thuế.'}
            error={shownErr('taxCode') ? <span role="alert">{shownErr('taxCode')}</span> : undefined}
            descriptionId="customer-tax-code-desc"
          >
            <Input
              id="customer-tax-code"
              className="setup-tabular"
              value={taxCode}
              inputMode="numeric"
              maxLength={12}
              placeholder="Ví dụ: 096182000103"
              aria-invalid={shownErr('taxCode') ? true : undefined}
              aria-describedby="customer-tax-code-desc"
              onChange={(e) => setTaxCode(e.target.value.replace(/\D/g, ''))}
            />
          </Field>

          <div className="op-form__row">
            <Field name="representative"
              label="Chủ hộ / Người đại diện"
              required
              htmlFor="customer-representative"
              error={shownErr('representative') ? <span role="alert">{shownErr('representative')}</span> : undefined}
              descriptionId="customer-representative-desc"
            >
              <Input
                id="customer-representative"
                value={representative}
                maxLength={150}
                autoComplete="name"
                aria-invalid={shownErr('representative') ? true : undefined}
                aria-describedby={shownErr('representative') ? 'customer-representative-desc' : undefined}
                onChange={(e) => setRepresentative(e.target.value)}
              />
            </Field>

            <Field name="phone"
              label="Số điện thoại liên hệ"
              required
              htmlFor="customer-phone"
              hint="Admin gọi số này khi xét duyệt, trại gọi khi giao hàng."
              error={shownErr('phone') ? <span role="alert">{shownErr('phone')}</span> : undefined}
              descriptionId="customer-phone-desc"
            >
              <Input
                id="customer-phone"
                className="setup-tabular"
                type="tel"
                inputMode="tel"
                autoComplete="tel"
                maxLength={15}
                placeholder="0901234567"
                value={phone}
                aria-invalid={shownErr('phone') ? true : undefined}
                aria-describedby="customer-phone-desc"
                onChange={(e) => setPhone(e.target.value)}
              />
            </Field>
          </div>

          <hr className="setup-divider" />
          <h3 className="setup-section-title">Địa chỉ & ghim giao hàng</h3>

          <VnAddressPicker
            searchableWard
            provinces={provinces}
            value={address}
            ids={{ province: 'setup-province', ward: 'setup-ward', street: 'setup-street' }}
            errors={{
              province: shownErr('province') || undefined,
              ward: shownErr('ward') || undefined,
              street: shownErr('street') || undefined,
            }}
            onChange={(next) => {
              setTouchedAddress(true)
              setAddress(next)
              setPin(null)
            }}
          />

          {addressReady ? (
            <AddressPinPicker
              kind="delivery"
              id="setup-delivery-pin"
              streetLine={address.streetLine}
              locality={[address.wardName, address.provinceName].filter(Boolean).join(', ')}
              center={center}
              initialZoom={matchedProvince ? 10 : 6}
              position={pin}
              onSelect={setPin}
              error={shownErr('pin') || undefined}
            />
          ) : (
            <div id="setup-delivery-pin" tabIndex={-1} className="setup-pin-placeholder">
              <p>Chọn đủ Tỉnh/Thành phố, Phường/Xã và điền số nhà, tên đường để mở bản đồ ghim vị trí nhận hàng.</p>
              {shownErr('pin') && <p role="alert" className="op-field__error">{shownErr('pin')}</p>}
            </div>
          )}

          <hr className="setup-divider" />
          <div className="op-form__row">
            <PartyVerificationGuide type={detectedType ?? 'Household'} />
            <CertificateField
              id="customer-certificate"
              file={certFile}
              existing={existingCert}
              error={certError ?? (shownErr('certificate') || undefined)}
              disabled={sending}
              processing={certProcessing}
              onPick={(file) => void pickCertificate(file)}
              onRemove={() => setCertFile(null)}
            />
          </div>

          <ErrorNote error={submitError} />

          <div className="setup-actions">
            <OpBtn type="submit" disabled={sending || certProcessing}>{sending ? 'Đang gửi…' : 'Gửi hồ sơ duyệt'}</OpBtn>
          </div>
        </FormErrors></form>
      </section>

      <aside className="setup-card setup-party-guide">
        <div className="setup-guide-heading">
          <MapPin size={22} aria-hidden="true" />
          <div>
            <span>Lọc lô theo bán kính</span>
            <h3>Ghim đúng điểm nhận cua sống</h3>
          </div>
        </div>
        <p>Hệ thống dùng toạ độ ghim này để lọc các lô cua đang mở trong bán kính giao hàng và tự động chọn làm địa chỉ mặc định khi bạn mua cua.</p>
        <ul>
          <li>Admin đối chiếu tên và mã số thuế với giấy chứng nhận. Hồ sơ được duyệt thì bạn đặt mua được.</li>
          <li>Bấm <b>Tìm địa chỉ trên bản đồ</b> rồi chạm đúng vị trí nhận hàng để xác nhận ghim.</li>
          <li>Cần thêm chi nhánh nhận hàng? Cập nhật bất cứ lúc nào trong mục <b>Hồ sơ</b>.</li>
        </ul>
        <div className="setup-guardrail-box">
          <span className="setup-guardrail-box__title">
            <ShieldCheck size={18} aria-hidden="true" /> Quy định đặt sỉ khi vào cổng
          </span>
          <div className="setup-guardrail-box__items">
            <span className="setup-guardrail-box__item">
              <Package size={16} aria-hidden="true" /> Áp dụng số lượng đặt tối thiểu (MOQ) theo từng lô
            </span>
            <span className="setup-guardrail-box__item">
              <QrCode size={16} aria-hidden="true" /> Đặt cọc qua VietQR theo quy định từng lô
            </span>
          </div>
        </div>
      </aside>
    </div>
  )
}

function InvestorWizard({
  party,
  step,
  onStepChange,
  onPartyUpdated,
}: {
  party: PartyResponse
  step: number
  onStepChange: (step: number) => void
  onPartyUpdated: (party: PartyResponse) => void
}) {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const queryClient = useQueryClient()
  const user = useAuthStore((s) => s.user)!
  const exitPath = resolveNextPathFor(user, params.get('next'))
  const backToBatch = /^\/(?:investor\/contribute|batches)\/./.test(exitPath)
  const [legalName, setLegalName] = useState(party.legalName || user.fullName)
  const [phone, setPhone] = useState(party.phone ?? user.phone ?? '')
  const [attempted, setAttempted] = useState(false)
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { quietError: true })
  const kyc = useGet<KycStatusResponse>(step >= 1 ? '/api/me/kyc' : null)

  const nameError = !legalName.trim() ? 'Vui lòng nhập họ và tên theo CCCD.' : ''
  const phoneError = !phone.trim()
    ? 'Vui lòng nhập số điện thoại liên hệ.'
    : isValidVnPhone(phone)
      ? ''
      : 'Số điện thoại không hợp lệ (VD: 0901234567).'

  async function savePersonalStep(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (nameError || phoneError) {
      setAttempted(true)
      return
    }
    const updated = await save.mutateAsync({
      legalName: legalName.trim(),
      partyType: 'Individual',
      registrationNo: null,
      representative: null,
      phone: cleanPhone(phone),
    })
    onPartyUpdated(updated)
    await refreshSession()
    queryClient.setQueryData(['/api/me/party', undefined], updated)
    onStepChange(1)
  }

  const kycVerified = kyc.data?.verificationStatus === 'Verified'

  return (
    <>
      <p className="setup-sr-only" aria-live="polite">
        Bước {step + 1} trên {INVESTOR_TITLES.length}: {INVESTOR_TITLES[step]}
      </p>
      <ol className="setup-steps">
        {INVESTOR_TITLES.map((title, i) => {
          const completed = i < step
          const active = i === step
          const locked = i > step
          return (
            <li key={title} aria-current={active ? 'step' : undefined}>
              <span className="setup-marker" aria-label={completed ? 'Đã hoàn tất bước' : undefined}>
                {completed ? <StepMarker completed /> : i + 1}
              </span>
              <section className="setup-card" data-locked={locked || undefined} aria-disabled={locked || undefined}>
                <h2>{title}</h2>

                {locked && (
                  <fieldset disabled className="setup-preview">
                    <legend>{i === 1 ? 'Xác minh thẻ CCCD cá nhân' : 'Đăng ký tài khoản ngân hàng cá nhân'}</legend>
                    <Field label={i === 1 ? 'Đối tượng đầu tư' : 'Chủ tài khoản nhận tiền'} htmlFor={`inv-preview-${i}`}>
                      <Input id={`inv-preview-${i}`} value={i === 1 ? 'Nhà đầu tư cá nhân (eKYC CCCD)' : legalName} readOnly />
                    </Field>
                  </fieldset>
                )}

                {completed && (
                  <div className="setup-summary-row">
                    <span>Cá nhân: <b>{legalName}</b></span>
                    <span className="setup-tabular">{phone}</span>
                  </div>
                )}

                {active && i === 0 && (
                  <form className="op-form" onSubmit={(e) => void savePersonalStep(e)} noValidate><FormErrors error={save.error}>
                    <div className="setup-field">
                      <FieldHelp title="Nhà đầu tư cá nhân">
                        <p>CrabShare chỉ hỗ trợ Nhà đầu tư cá nhân. Họ và tên cần khớp chính xác thẻ CCCD và tên chủ tài khoản ngân hàng nhận quyết toán.</p>
                      </FieldHelp>
                      <Field name="legalName"
                        label="Họ và tên theo CCCD"
                        required
                        htmlFor="investor-legal-name"
                        error={attempted && nameError ? <span role="alert">{nameError}</span> : undefined}
                        descriptionId="investor-legal-name-desc"
                      >
                        <Input
                          id="investor-legal-name"
                          value={legalName}
                          maxLength={200}
                          autoComplete="name"
                          aria-invalid={attempted && nameError ? true : undefined}
                          aria-describedby={attempted && nameError ? 'investor-legal-name-desc' : undefined}
                          onChange={(e) => setLegalName(e.target.value)}
                        />
                      </Field>
                    </div>
                    <div className="op-form__row">
                      <Field label="Email tài khoản" htmlFor="investor-email">
                        <Input id="investor-email" value={user.email} readOnly />
                      </Field>
                      <Field name="phone"
                        label="Số điện thoại liên hệ"
                        required
                        htmlFor="investor-phone"
                        error={attempted && phoneError ? <span role="alert">{phoneError}</span> : undefined}
                        descriptionId="investor-phone-desc"
                      >
                        <Input
                          id="investor-phone"
                          className="setup-tabular"
                          type="tel"
                          inputMode="tel"
                          autoComplete="tel"
                          maxLength={15}
                          value={phone}
                          aria-invalid={attempted && phoneError ? true : undefined}
                          aria-describedby={attempted && phoneError ? 'investor-phone-desc' : undefined}
                          onChange={(e) => setPhone(e.target.value)}
                        />
                      </Field>
                    </div>
                    <ErrorNote error={save.error} />
                    <div className="setup-actions">
                      <OpBtn type="submit" disabled={save.isPending}>{save.isPending ? 'Đang lưu…' : 'Lưu & tiếp tục'}</OpBtn>
                    </div>
                  </FormErrors></form>
                )}

                {active && i === 1 && (
                  <div className="op-stack">
                    <KycVerification />
                    <div className="setup-actions">
                      <OpBtn type="button" variant="ghost" onClick={() => onStepChange(0)}>Quay lại</OpBtn>
                      <OpBtn type="button" variant="ghost" onClick={() => navigate(exitPath, { replace: true })}>{backToBatch ? 'Làm sau, về lô đang xem' : 'Làm sau, vào cổng'}</OpBtn>
                      <OpBtn type="button" disabled={!kycVerified} onClick={() => onStepChange(2)}>Tiếp tục</OpBtn>
                    </div>
                  </div>
                )}

                {active && i === 2 && (
                  <div className="op-stack">
                    <PayoutAccountForm owner="Investor" />
                    <div className="setup-actions">
                      <OpBtn type="button" variant="ghost" onClick={() => onStepChange(1)}>Quay lại</OpBtn>
                      <OpBtn type="button" onClick={() => navigate(exitPath, { replace: true })}>{backToBatch ? 'Hoàn tất & về lô đang xem' : 'Hoàn tất & vào cổng Nhà đầu tư'}</OpBtn>
                    </div>
                  </div>
                )}
              </section>

              {active && i === 1 && (
                <aside className="setup-card setup-party-guide">
                  <div className="setup-guide-heading">
                    <ContactRound size={22} aria-hidden="true" />
                    <div>
                      <span>Cá nhân</span>
                      <h3>Hướng dẫn xác minh thẻ căn cước</h3>
                    </div>
                  </div>
                  <p>Nhà đầu tư cá nhân cần xác minh CCCD đạt trước khi giữ chỗ góp vốn và đăng ký tài khoản nhận chi trả.</p>
                  <figure className="setup-guide-figure">
                    <div className="setup-guide-art" aria-hidden="true">
                      <div className="setup-guide-paper">
                        <ContactRound />
                        <div><b>Thẻ căn cước</b><i /><i /><i /></div>
                      </div>
                      <ScanLine className="setup-guide-scan" />
                    </div>
                    <figcaption>Minh họa thẻ căn cước</figcaption>
                  </figure>
                  <ul>
                    <li>Chuẩn bị bản gốc thẻ căn cước gắn chip và chụp ở nơi đủ sáng.</li>
                    <li>Chụp hai mặt thẻ và ảnh khuôn mặt theo hướng dẫn trên màn hình hoặc ứng dụng CrabShare.</li>
                  </ul>
                </aside>
              )}
            </li>
          )
        })}
      </ol>
    </>
  )
}

export default function ProfileSetup() {
  const user = useAuthStore((s) => s.user)
  const party = useGet<PartyResponse>('/api/me/party')
  const isInvestor = !!user?.roles.includes('Investor')
  const [investorStep, setInvestorStep] = useState<number | null>(null)
  const [resolvedParty, setResolvedParty] = useState<PartyResponse | null>(null)

  useEffect(() => {
    if (party.data) setResolvedParty(party.data)
  }, [party.data])

  const currentParty = party.data ?? resolvedParty

  return (
    <Shell theme="light">
      <div className="setup-workspace">
        <header className="setup-header">
          <div className="setup-header-inner">
            <Logo />
            <h1>{isInvestor ? 'Hoàn thiện hồ sơ Nhà đầu tư' : 'Hồ sơ khách hàng mua sỉ'}</h1>
            <AccountAvatarMenu tone="light" />
          </div>
        </header>
        <main className="profile-setup">
          {currentParty ? (
            isInvestor ? (
              <InvestorWizard
                key={currentParty.partyId}
                party={currentParty}
                step={investorStep ?? firstInvestorStep(currentParty)}
                onStepChange={setInvestorStep}
                onPartyUpdated={setResolvedParty}
              />
            ) : (
              <CustomerWizard key={currentParty.partyId} party={currentParty} />
            )
          ) : party.isPending ? (
            <div className="op-stack">
              <OpLoading label="Đang tải hồ sơ tài khoản…" />
              <OpSkeleton variant="form" rows={4} />
            </div>
          ) : (
            <QueryView query={party}>
              {(p) => (
                isInvestor ? (
                  <InvestorWizard
                    key={p.partyId}
                    party={p}
                    step={investorStep ?? firstInvestorStep(p)}
                    onStepChange={setInvestorStep}
                    onPartyUpdated={setResolvedParty}
                  />
                ) : (
                  <CustomerWizard key={p.partyId} party={p} />
                )
              )}
            </QueryView>
          )}
        </main>
      </div>
    </Shell>
  )
}
