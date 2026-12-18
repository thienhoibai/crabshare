import { useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import {
  Building2, Check, ContactRound, MapPin, Package, QrCode, ScanLine, ShieldCheck, Store, UserRound,
} from '../../shared/ui/icons'
import type {
  KycStatusResponse, PartyResponse, PartySiteResponse, SiteRequest, UpdatePartyRequest,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { AddressPinPicker, searchAddressOnEnter } from '../../shared/party/AddressPinPicker'
import type { MapPosition } from '../../shared/party/LocationMap'
import {
  composeVnAddress, findVnProvince, isVnAddressComplete, parseVnAddress, useVnProvinces, VnAddressPicker, type VnAddressValue,
} from '../../shared/party/VnAddressPicker'
import {
  AccountAvatarMenu, Field, Input, OpBtn, OpLoading, OpNote, OpSkeleton, QueryView, Select, errorMessage, options, toast, useGet, useSend,
} from '../../shared/ui/console'
import { Logo, Shell } from '../../shared/ui/kit/kit'
import KycVerification from '../accounts/KycVerification'
import PayoutAccountForm from '../accounts/PayoutAccountForm'
import { refreshSession } from './authApi'
import './profile-setup.css'

type BuyerSegment = 'Individual' | 'Household' | 'Company'

const BUYER_SEGMENTS: { value: BuyerSegment; label: string; hint: string; icon: typeof Store; nameLabel: string; namePlaceholder: string }[] = [
  {
    value: 'Individual',
    label: 'Quán ăn / Tiểu thương (Cá nhân)',
    hint: 'Cá nhân đứng tên đặt mua sỉ cho quán ăn, sạp chợ',
    icon: UserRound,
    nameLabel: 'Tên quán ăn / sạp / đơn vị mua',
    namePlaceholder: 'VD: Quán Hải Sản Cô Ba',
  },
  {
    value: 'Household',
    label: 'Hộ kinh doanh',
    hint: 'Hộ kinh doanh cá thể, vựa cua, đại lý gia đình',
    icon: Store,
    nameLabel: 'Tên hộ kinh doanh / vựa cua',
    namePlaceholder: 'VD: Hộ kinh doanh Vựa Cua Biển Xanh',
  },
  {
    value: 'Company',
    label: 'Doanh nghiệp',
    hint: 'Công ty, chuỗi nhà hàng, bếp trung tâm',
    icon: Building2,
    nameLabel: 'Tên doanh nghiệp / nhà hàng',
    namePlaceholder: 'VD: Công ty TNHH Hải Sản Miền Nam',
  },
]

const CUSTOMER_TITLES = ['Thông tin đơn vị mua', 'Địa chỉ & ghim giao hàng']
const INVESTOR_TITLES = ['Thông tin cá nhân', 'Xác minh danh tính eKYC', 'Tài khoản nhận tiền']

const cleanPhone = (value: string) => value.trim().replace(/[ ().-]/g, '')
const isValidVnPhone = (value: string) => /^(?:0|\+84)[1-9][0-9]{8,9}$/.test(cleanPhone(value))
const is10DigitTax = (value: string) => /^[0-9]{10}$/.test(value.trim())
const is12DigitTax = (value: string) => /^[0-9]{12}$/.test(value.trim())

function FieldHelp({ title, children }: { title: string; children: ReactNode }) {
  return <aside className="setup-field-help"><h3>{title}</h3>{children}</aside>
}

function StepMarker({ completed }: { completed: boolean }) {
  return completed ? <Check size={14} weight="bold" aria-hidden="true" /> : null
}

function CustomerWizard({ party }: { party: PartyResponse }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const user = useAuthStore((s) => s.user)!
  const provinces = useVnProvinces()

  const initialSegment: BuyerSegment = party.partyType === 'Company'
    ? 'Company'
    : party.partyType === 'Household'
      ? 'Household'
      : 'Household'

  const existingSite = party.sites.find((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active' && s.isDefault)
    ?? party.sites.find((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active')

  const [step, setStep] = useState(0)
  const [partyType, setPartyType] = useState<BuyerSegment>(initialSegment)
  const [legalName, setLegalName] = useState(party.legalName && party.legalName !== user.fullName ? party.legalName : '')
  const [customerType, setCustomerType] = useState('')
  const [representative, setRepresentative] = useState(party.representative ?? user.fullName ?? '')
  const [phone, setPhone] = useState(party.phone ?? user.phone ?? '')
  const [taxCode, setTaxCode] = useState(party.registrationNo ?? '')
  const [attemptedStep1, setAttemptedStep1] = useState(false)

  const [siteName, setSiteName] = useState(existingSite?.name || 'Điểm giao chính')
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
  const [attemptedStep2, setAttemptedStep2] = useState(false)
  const [submitError, setSubmitError] = useState('')

  useEffect(() => {
    if (!existingSite || touchedAddress || provinces.length === 0) return
    setAddress(parseVnAddress(provinces, existingSite.addressLine, existingSite.province))
  }, [provinces, existingSite, touchedAddress])

  const createSite = useSend<PartySiteResponse, SiteRequest>('post', '/api/me/sites', { quietError: true })
  const updateSite = useSend<PartySiteResponse, SiteRequest>('put', `/api/me/sites/${createdSiteId ?? 0}`, { quietError: true })
  const saveParty = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { quietError: true })
  const busy = createSite.isPending || updateSite.isPending || saveParty.isPending

  const segmentMeta = BUYER_SEGMENTS.find((s) => s.value === partyType) ?? BUYER_SEGMENTS[1]
  const trimmedTax = taxCode.trim()
  const taxError = !trimmedTax
    ? ''
    : partyType === 'Company'
      ? (is10DigitTax(trimmedTax) ? '' : 'Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.')
      : (is12DigitTax(trimmedTax) ? '' : 'Mã số thuế hộ kinh doanh / cá nhân theo quy định 2026 là số định danh cá nhân gồm 12 chữ số.')

  const step1Errors = {
    legalName: legalName.trim() ? '' : 'Vui lòng nhập tên cửa hàng, quán ăn hoặc doanh nghiệp.',
    representative: partyType !== 'Individual' && !representative.trim() ? 'Vui lòng nhập tên người liên hệ / đại diện.' : '',
    phone: !phone.trim() ? 'Vui lòng nhập số điện thoại liên hệ.' : isValidVnPhone(phone) ? '' : 'Số điện thoại không hợp lệ (VD: 0901234567 hoặc +84901234567).',
    taxCode: taxError,
  }

  const matchedProvince = findVnProvince(provinces, address.provinceName)
  const addressReady = isVnAddressComplete(provinces, address)
  const center = { latitude: matchedProvince?.lat ?? 16.05, longitude: matchedProvince?.lng ?? 108.2 }

  const step2Errors = {
    siteName: siteName.trim() ? '' : 'Vui lòng nhập tên điểm giao hàng.',
    province: address.provinceName.trim() ? '' : 'Chọn Tỉnh / Thành phố.',
    ward: address.wardName.trim() ? '' : 'Chọn Phường / Xã.',
    street: address.streetLine.trim() ? '' : 'Nhập số nhà, tên đường hoặc ấp/khóm.',
    pin: pin ? '' : 'Hãy xác nhận ghim vị trí giao hàng trên bản đồ.',
  }

  const shownErr1 = (key: keyof typeof step1Errors) => (attemptedStep1 ? step1Errors[key] : '')
  const shownErr2 = (key: keyof typeof step2Errors) => (attemptedStep2 ? step2Errors[key] : '')

  function goToStep2() {
    setSubmitError('')
    if (step1Errors.legalName || step1Errors.representative || step1Errors.phone || step1Errors.taxCode) {
      setAttemptedStep1(true)
      const firstId = step1Errors.legalName
        ? 'customer-legal-name'
        : step1Errors.representative
          ? 'customer-representative'
          : step1Errors.phone
            ? 'customer-phone'
            : 'customer-tax-code'
      requestAnimationFrame(() => document.getElementById(firstId)?.focus())
      return
    }
    setStep(1)
  }

  async function handleComplete(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setSubmitError('')
    if (step2Errors.siteName || step2Errors.province || step2Errors.ward || step2Errors.street || step2Errors.pin || !pin) {
      setAttemptedStep2(true)
      const firstId = step2Errors.siteName
        ? 'customer-site-name'
        : step2Errors.province
          ? 'setup-province'
          : step2Errors.ward
            ? 'setup-ward'
            : step2Errors.street
              ? 'setup-street'
              : 'setup-delivery-pin'
      requestAnimationFrame(() => document.getElementById(firstId)?.focus())
      return
    }

    const contactName = (representative.trim() || user.fullName).trim() || null
    const sitePayload: SiteRequest = {
      siteType: 'DeliveryAddress',
      name: siteName.trim(),
      addressLine: composeVnAddress(address.streetLine, address.wardName),
      province: address.provinceName.trim() || null,
      latitude: Number(pin.latitude.toFixed(6)),
      longitude: Number(pin.longitude.toFixed(6)),
      deliveryPinConfirmed: true,
      contactName,
      contactPhone: cleanPhone(phone),
      isDefault: true,
    }

    try {
      if (createdSiteId) {
        await updateSite.mutateAsync(sitePayload)
      } else {
        const created = await createSite.mutateAsync(sitePayload)
        setCreatedSiteId(created.siteId)
      }

      await saveParty.mutateAsync({
        legalName: legalName.trim(),
        partyType,
        registrationNo: trimmedTax || null,
        representative: representative.trim() || (partyType === 'Individual' ? user.fullName : null),
        phone: cleanPhone(phone),
        completeCustomerProfile: true,
        customerType: customerType || null,
      })

      await refreshSession()
      await queryClient.invalidateQueries({ queryKey: ['/api/me/party'] })
      await queryClient.invalidateQueries({ queryKey: ['/api/me/sites'] })
      toast('Đã hoàn tất thiết lập tài khoản mua sỉ.')
      navigate('/customer/batches', { replace: true })
    } catch (err) {
      setSubmitError(errorMessage(err))
    }
  }

  return (
    <>
      <p className="setup-sr-only" aria-live="polite">
        Bước {step + 1} trên {CUSTOMER_TITLES.length}: {CUSTOMER_TITLES[step]}
      </p>
      <ol className="setup-steps">
        {CUSTOMER_TITLES.map((title, i) => {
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
                    <legend>Bước tiếp theo sau khi nhập thông tin đơn vị mua</legend>
                    <Field label="Tên điểm nhận hàng" htmlFor="preview-site-name">
                      <Input id="preview-site-name" value={siteName} readOnly />
                    </Field>
                    <Field label="Địa chỉ và ghim giao hàng" htmlFor="preview-site-address">
                      <Input id="preview-site-address" value="Chọn Tỉnh/Thành phố, Phường/Xã và ghim vị trí trên bản đồ" readOnly />
                    </Field>
                  </fieldset>
                )}

                {completed && (
                  <div className="setup-summary-row">
                    <span><b>{segmentMeta.label}</b> · {legalName}</span>
                    <span className="setup-tabular">{phone}</span>
                    {trimmedTax && <span className="setup-tabular">MST: {trimmedTax}</span>}
                  </div>
                )}

                {active && i === 0 && (
                  <form className="op-form" onSubmit={(e) => { e.preventDefault(); goToStep2() }} noValidate>
                    <div className="setup-field">
                      <FieldHelp title="Hoàn tất trong 1 phút">
                        <p>Không cần xác minh eKYC hay tải giấy phép kinh doanh. Bạn có thể vào xem các lô mở đặt trước ngay sau bước ghim địa chỉ.</p>
                      </FieldHelp>

                      <fieldset className="setup-segment-fieldset">
                        <legend>Bạn mua sỉ dưới hình thức nào?</legend>
                        <div className="setup-segment-grid" role="radiogroup" aria-label="Hình thức đơn vị mua">
                          {BUYER_SEGMENTS.map((seg) => {
                            const Icon = seg.icon
                            const checked = partyType === seg.value
                            return (
                              <label key={seg.value} className="setup-segment-card">
                                <input
                                  type="radio"
                                  name="customer-party-type"
                                  value={seg.value}
                                  checked={checked}
                                  onChange={() => setPartyType(seg.value)}
                                />
                                <span className="setup-segment-card__icon" aria-hidden="true">
                                  <Icon size={20} />
                                </span>
                                <span className="setup-segment-card__body">
                                  <b>{seg.label}</b>
                                  <small>{seg.hint}</small>
                                </span>
                              </label>
                            )
                          })}
                        </div>
                      </fieldset>
                    </div>

                    <div className="op-form__row">
                      <Field
                        label={segmentMeta.nameLabel}
                        required
                        htmlFor="customer-legal-name"
                        error={shownErr1('legalName') ? <span role="alert">{shownErr1('legalName')}</span> : undefined}
                        descriptionId="customer-legal-name-desc"
                      >
                        <Input
                          id="customer-legal-name"
                          value={legalName}
                          maxLength={200}
                          placeholder={segmentMeta.namePlaceholder}
                          aria-invalid={shownErr1('legalName') ? true : undefined}
                          aria-describedby={shownErr1('legalName') ? 'customer-legal-name-desc' : undefined}
                          onChange={(e) => setLegalName(e.target.value)}
                        />
                      </Field>

                      <Field
                        label="Phân loại mua sỉ (không bắt buộc)"
                        htmlFor="customer-type"
                        hint="Giúp người nuôi chuẩn bị quy cách phù hợp."
                      >
                        <Select id="customer-type" value={customerType} onChange={(e) => setCustomerType(e.target.value)}>
                          <option value="">Chọn loại hình (không bắt buộc)</option>
                          {options('customerType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                        </Select>
                      </Field>
                    </div>

                    <div className="op-form__row">
                      <Field
                        label={partyType === 'Individual' ? 'Tên người liên hệ' : 'Người đại diện / liên hệ'}
                        required={partyType !== 'Individual'}
                        htmlFor="customer-representative"
                        error={shownErr1('representative') ? <span role="alert">{shownErr1('representative')}</span> : undefined}
                        descriptionId="customer-representative-desc"
                      >
                        <Input
                          id="customer-representative"
                          value={representative}
                          maxLength={150}
                          autoComplete="name"
                          aria-invalid={shownErr1('representative') ? true : undefined}
                          aria-describedby={shownErr1('representative') ? 'customer-representative-desc' : undefined}
                          onChange={(e) => setRepresentative(e.target.value)}
                        />
                      </Field>

                      <Field
                        label="Số điện thoại liên hệ"
                        required
                        htmlFor="customer-phone"
                        hint="Dùng cho thông báo giao nhận và đối soát VietQR."
                        error={shownErr1('phone') ? <span role="alert">{shownErr1('phone')}</span> : undefined}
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
                          aria-invalid={shownErr1('phone') ? true : undefined}
                          aria-describedby="customer-phone-desc"
                          onChange={(e) => setPhone(e.target.value)}
                        />
                      </Field>
                    </div>

                    <Field
                      label="Mã số thuế nhận hóa đơn VAT (không bắt buộc — có thể bổ sung sau)"
                      htmlFor="customer-tax-code"
                      hint={partyType === 'Company'
                        ? 'Doanh nghiệp nhập 10 chữ số nếu cần xuất hóa đơn VAT.'
                        : 'Hộ kinh doanh / cá nhân nhập 12 chữ số (CCCD) theo quy định 2026 nếu cần xuất hóa đơn.'}
                      error={shownErr1('taxCode') ? <span role="alert">{shownErr1('taxCode')}</span> : undefined}
                      descriptionId="customer-tax-code-desc"
                    >
                      <Input
                        id="customer-tax-code"
                        className="setup-tabular"
                        inputMode="numeric"
                        maxLength={12}
                        placeholder={partyType === 'Company' ? 'VD: 0312345678 (10 chữ số)' : 'VD: 079095001234 (12 chữ số)'}
                        value={taxCode}
                        aria-invalid={shownErr1('taxCode') ? true : undefined}
                        aria-describedby="customer-tax-code-desc"
                        onChange={(e) => setTaxCode(e.target.value.replace(/\D/g, ''))}
                      />
                    </Field>

                    <div className="setup-actions">
                      <OpBtn type="submit">Tiếp tục</OpBtn>
                    </div>
                  </form>
                )}

                {active && i === 1 && (
                  <form className="op-form" onSubmit={(e) => void handleComplete(e)} onKeyDown={searchAddressOnEnter} noValidate>
                    <div className="setup-summary-row">
                      <span>Người nhận mặc định: <b>{representative.trim() || user.fullName}</b></span>
                      <span className="setup-tabular">{cleanPhone(phone)}</span>
                    </div>

                    <Field
                      label="Tên điểm giao hàng"
                      required
                      htmlFor="customer-site-name"
                      error={shownErr2('siteName') ? <span role="alert">{shownErr2('siteName')}</span> : undefined}
                      descriptionId="customer-site-name-desc"
                    >
                      <Input
                        id="customer-site-name"
                        value={siteName}
                        maxLength={150}
                        placeholder="Điểm giao chính"
                        aria-invalid={shownErr2('siteName') ? true : undefined}
                        aria-describedby={shownErr2('siteName') ? 'customer-site-name-desc' : undefined}
                        onChange={(e) => setSiteName(e.target.value)}
                      />
                    </Field>

                    <VnAddressPicker
                      searchableWard
                      provinces={provinces}
                      value={address}
                      ids={{ province: 'setup-province', ward: 'setup-ward', street: 'setup-street' }}
                      errors={{
                        province: shownErr2('province') || undefined,
                        ward: shownErr2('ward') || undefined,
                        street: shownErr2('street') || undefined,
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
                        error={shownErr2('pin') || undefined}
                      />
                    ) : (
                      <div id="setup-delivery-pin" tabIndex={-1} className="setup-pin-placeholder">
                        <p>Chọn đủ Tỉnh/Thành phố, Phường/Xã và điền số nhà, tên đường để mở bản đồ ghim vị trí nhận hàng.</p>
                        {shownErr2('pin') && <p role="alert" className="op-field__error">{shownErr2('pin')}</p>}
                      </div>
                    )}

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

                    {submitError && <div role="alert"><OpNote tone="danger">{submitError}</OpNote></div>}

                    <div className="setup-actions">
                      <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => setStep(0)}>Quay lại</OpBtn>
                      <OpBtn type="submit" disabled={busy}>{busy ? 'Đang lưu…' : 'Hoàn tất & vào xem lô'}</OpBtn>
                    </div>
                  </form>
                )}
              </section>

              {active && i === 1 && (
                <aside className="setup-card setup-party-guide">
                  <div className="setup-guide-heading">
                    <MapPin size={22} aria-hidden="true" />
                    <div>
                      <span>Lọc lô theo bán kính</span>
                      <h3>Ghim chính xác cổng nhận hàng</h3>
                    </div>
                  </div>
                  <p>Hệ thống dùng toạ độ ghim này để lọc các lô nuôi trong bán kính giao hàng và tự động chọn làm địa chỉ mặc định khi bạn đặt trước.</p>
                  <ul>
                    <li>Bấm <b>Tìm địa chỉ trên bản đồ</b> rồi chạm đúng vị trí nhận hàng để xác nhận ghim.</li>
                    <li>Bạn có thể thêm nhiều chi nhánh / kho khác trong mục <b>Địa điểm nhận hàng</b> sau khi vào cổng.</li>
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
  const queryClient = useQueryClient()
  const user = useAuthStore((s) => s.user)!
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
                  <form className="op-form" onSubmit={(e) => void savePersonalStep(e)} noValidate>
                    <div className="setup-field">
                      <FieldHelp title="Nhà đầu tư cá nhân">
                        <p>CrabShare chỉ hỗ trợ Nhà đầu tư cá nhân. Họ và tên cần khớp chính xác thẻ CCCD và tên chủ tài khoản ngân hàng nhận quyết toán.</p>
                      </FieldHelp>
                      <Field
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
                      <Field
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
                    {save.isError && <div role="alert"><OpNote tone="danger">{errorMessage(save.error)}</OpNote></div>}
                    <div className="setup-actions">
                      <OpBtn type="submit" disabled={save.isPending}>{save.isPending ? 'Đang lưu…' : 'Lưu & tiếp tục'}</OpBtn>
                    </div>
                  </form>
                )}

                {active && i === 1 && (
                  <div className="op-stack">
                    <KycVerification />
                    <div className="setup-actions">
                      <OpBtn type="button" variant="ghost" onClick={() => onStepChange(0)}>Quay lại</OpBtn>
                      <OpBtn type="button" variant="ghost" onClick={() => navigate('/investor', { replace: true })}>Làm sau, vào cổng</OpBtn>
                      <OpBtn type="button" disabled={!kycVerified} onClick={() => onStepChange(2)}>Tiếp tục</OpBtn>
                    </div>
                  </div>
                )}

                {active && i === 2 && (
                  <div className="op-stack">
                    <PayoutAccountForm owner="Investor" />
                    <div className="setup-actions">
                      <OpBtn type="button" variant="ghost" onClick={() => onStepChange(1)}>Quay lại</OpBtn>
                      <OpBtn type="button" onClick={() => navigate('/investor', { replace: true })}>Hoàn tất & vào cổng Nhà đầu tư</OpBtn>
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
  const [investorStep, setInvestorStep] = useState(0)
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
            <h1>{isInvestor ? 'Hoàn thiện hồ sơ Nhà đầu tư' : 'Thiết lập tài khoản mua sỉ B2B'}</h1>
            <AccountAvatarMenu tone="light" />
          </div>
        </header>
        <main className="profile-setup">
          {currentParty ? (
            isInvestor ? (
              <InvestorWizard
                key={currentParty.partyId}
                party={currentParty}
                step={investorStep}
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
                    step={investorStep}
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
