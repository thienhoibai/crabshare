/* /investor/profile — Bốn mục (?tab=): xác minh danh tính eKYC cá nhân, tài khoản nhận tiền, hồ sơ đối tác, tài khoản & bảo mật.
   Nhà đầu tư chỉ hỗ trợ Cá nhân (eKYC CCCD). Đổi thông tin pháp lý đã xác minh thì cần xác minh lại.
   GET /api/auth/profile chỉ được gọi lười khi mở tab Tài khoản & bảo mật. */
import { useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router'
import { ChevronRight } from '../../shared/ui/icons'
import type { KycStatusResponse, PartyResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import KycVerification from '../accounts/KycVerification'
import PayoutAccountForm from '../accounts/PayoutAccountForm'
import { AccountSecuritySection, PortalRoleSwitcher, ProfileHero } from '../accounts/ProfileShared'
import { ProfileShell } from '../accounts/ProfileShell'
import {
  ErrorNote, FormErrors, Field, Input, OpAside, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpLoading, OpMore, OpNote, OpPanel, OpSkeleton, QueryView, StatusBadge,
  label, useGet, useSend,
} from '../../shared/ui/console'

type Tab = 'verification' | 'payout' | 'party' | 'security'
const TABS: { key: Tab; label: string }[] = [
  { key: 'verification', label: 'Xác minh danh tính' },
  { key: 'payout', label: 'Tài khoản nhận tiền' },
  { key: 'party', label: 'Hồ sơ đối tác' },
  { key: 'security', label: 'Tài khoản & bảo mật' },
]

const LEGACY_PROFILE_TABS: Record<string, Tab> = {
  'xac-minh': 'verification',
  'tai-khoan': 'payout',
  'ho-so': 'party',
  'bao-mat': 'security',
}

const clean = (text: string) => text.trim() || null

function PartyForm({ party }: { party: PartyResponse }) {
  const [legalName, setLegalName] = useState(party.legalName)
  const [registrationNo, setRegistrationNo] = useState(party.registrationNo ?? '')
  const [phone, setPhone] = useState(party.phone ?? '')
  const [confirming, setConfirming] = useState(false)
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', {
    success: 'Đã lưu hồ sơ.',
    quietError: true,
    onSuccess: () => setConfirming(false),
  })

  const body: UpdatePartyRequest = {
    legalName: legalName.trim(),
    partyType: 'Individual',
    registrationNo: clean(registrationNo),
    representative: party.representative,
    phone: clean(phone),
  }
  const legalChanged = body.legalName !== party.legalName || body.registrationNo !== (party.registrationNo ?? null)
  const valid = body.legalName.length > 0
  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (!valid || save.isPending) return
    save.reset()
    if (legalChanged && party.verificationStatus === 'Verified') setConfirming(true)
    else save.mutate(body)
  }

  return (
    <>
      <div className="op-inline">
        <span>Hồ sơ nhà đầu tư cá nhân</span>
        <StatusBadge kind="verification" value={party.verificationStatus} />
        {party.roles.map((r) => <OpBadge key={r.roleType}>{label('roleType', r.roleType)}</OpBadge>)}
      </div>
      {party.rejectReason && <OpNote tone="danger">Hồ sơ bị từ chối: {party.rejectReason}</OpNote>}

      <form className="op-form" onSubmit={submit}><FormErrors error={save.error}>
        <Field name="legalName" label="Họ và tên pháp lý (theo CCCD)" required>
          <Input value={legalName} maxLength={200} onChange={(e) => setLegalName(e.target.value)} />
        </Field>
        <OpMore label="Tuỳ chọn thêm">
          <div className="op-form__row">
            <Field name="phone" label="Số điện thoại">
              <Input value={phone} maxLength={15} inputMode="tel" autoComplete="tel" onChange={(e) => setPhone(e.target.value)} />
            </Field>
            <Field name="registrationNo" label="Số CCCD / Mã số thuế cá nhân" hint="12 chữ số định danh cá nhân (tùy chọn).">
              <Input value={registrationNo} maxLength={12} inputMode="numeric" onChange={(e) => setRegistrationNo(e.target.value)} />
            </Field>
          </div>
          <OpKv items={[
            { label: 'Loại đối tác', value: 'Nhà đầu tư cá nhân' },
            { label: 'Mã đối tác', value: <span className="op-mono">{party.partyCode}</span> },
          ]} />
        </OpMore>
        {!confirming && <ErrorNote error={save.error} />}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!valid || save.isPending}>{save.isPending ? 'Đang lưu…' : 'Lưu hồ sơ'}</OpBtn>
        </div>
      </FormErrors></form>

      {confirming && (
        <OpConfirm
          title="Đổi thông tin pháp lý"
          confirmLabel="Lưu và xác minh lại"
          pending={save.isPending}
          error={save.error}
          onConfirm={() => save.mutate(body)}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">Hồ sơ đã xác minh. Lưu thay đổi sẽ phải xác minh danh tính lại.</p>
        </OpConfirm>
      )}
    </>
  )
}

export default function ProfilePage() {
  const user = useAuthStore((s) => s.user)
  const [params, setParams] = useSearchParams()
  const party = useGet<PartyResponse>('/api/me/party')
  const kyc = useGet<KycStatusResponse>('/api/me/kyc')
  const rawRequested = params.get('tab') ?? params.get('section')
  const requested = rawRequested ? (LEGACY_PROFILE_TABS[rawRequested] ?? rawRequested) : null
  const asked = TABS.find((t) => t.key === requested)?.key
  // Chưa chọn mục: cá nhân chưa eKYC vào Xác minh, đã xác minh vào Tài khoản nhận tiền.
  const tab: Tab = asked ?? (kyc.data && kyc.data.verificationStatus !== 'Verified' ? 'verification' : 'payout')

  const selectTab = (key: Tab) => setParams({ tab: key }, { replace: true })

  if (!asked && (kyc.isPending || party.isPending)) {
    return (
      <>
        <OpHeading title="Hồ sơ và xác minh" />
        <div className="pf-loading">
          <OpSkeleton variant="hero" />
          <OpSkeleton variant="panel" rows={3} />
          <OpLoading />
        </div>
      </>
    )
  }

  const identityReady = kyc.data?.verificationStatus === 'Verified'

  return (
    <>
      <OpHeading
        eyebrow="Nhà đầu tư cá nhân"
        title="Hồ sơ và xác minh"
        description="Hoàn tất xác minh CCCD, tài khoản ngân hàng chính chủ và bảo mật trước khi góp vốn."
      />

      <ProfileShell<Tab>
        mode="tabs"
        hero={user ? (
          <ProfileHero
            name={party.data?.legalName ?? user.fullName}
            subtitle={user.email}
            badges={(
              <>
                <OpBadge tone={identityReady ? 'ok' : 'warn'}>{identityReady ? 'Đủ điều kiện góp vốn' : 'Cần hoàn tất xác minh'}</OpBadge>
                <OpBadge tone="gold">Nhà đầu tư cá nhân</OpBadge>
              </>
            )}
            meta={[
              ...(party.data?.partyCode ? [{ label: 'Mã đối tác', value: <span className="op-mono">{party.data.partyCode}</span> }] : []),
              ...(kyc.data ? [{ label: 'eKYC', value: label('verification', kyc.data.verificationStatus) }] : []),
            ]}
          />
        ) : null}
        readiness={(
          <div className="pf-readiness" aria-label="Tiến độ sẵn sàng góp vốn">
            <button type="button" className="pf-step" onClick={() => selectTab('verification')}>
              <span className="pf-step__head">
                <span>1. Xác minh danh tính eKYC</span>
                <OpBadge tone={identityReady ? 'ok' : 'warn'}>{identityReady ? 'Đã đạt' : 'Cần làm'}</OpBadge>
              </span>
              <span className="pf-step__sub">
                Bắt buộc hoàn tất eKYC CCCD cá nhân trước khi giữ chỗ và ký hợp đồng góp vốn.
              </span>
              <span className="pf-step__cta">Mở mục này <ChevronRight size={15} aria-hidden="true" /></span>
            </button>

            <button type="button" className="pf-step" onClick={() => selectTab('payout')}>
              <span className="pf-step__head">
                <span>2. Tài khoản nhận tiền</span>
                <OpBadge tone="info">Quyết toán</OpBadge>
              </span>
              <span className="pf-step__sub">Tên chủ tài khoản ngân hàng cá nhân phải khớp họ tên CCCD đã xác minh để nhận chi trả và hoàn tiền.</span>
              <span className="pf-step__cta">Kiểm tra ngân hàng <ChevronRight size={15} aria-hidden="true" /></span>
            </button>

            <button type="button" className="pf-step" onClick={() => selectTab('security')}>
              <span className="pf-step__head">
                <span>3. Tài khoản &amp; bảo mật</span>
                <OpBadge tone="mute">Bảo mật</OpBadge>
              </span>
              <span className="pf-step__sub">Cập nhật họ tên, số điện thoại liên hệ và đổi mật khẩu đăng nhập an toàn.</span>
              <span className="pf-step__cta">Mở bảo mật <ChevronRight size={15} aria-hidden="true" /></span>
            </button>
          </div>
        )}
        tabs={TABS}
        activeTab={tab}
        onTabChange={selectTab}
        tabsLabel="Các mục của hồ sơ"
      >
        {tab === 'verification' && (
          <OpPanel title="Xác minh danh tính">
            <KycVerification />
          </OpPanel>
        )}
        {tab === 'payout' && (
          <OpPanel title="Tài khoản nhận tiền">
            <PayoutAccountForm owner="Investor" />
          </OpPanel>
        )}
        {tab === 'party' && (
          <OpPanel title="Hồ sơ đối tác">
            <QueryView query={party}>{(p) => <PartyForm key={`${p.partyId}-${p.legalName}-${p.verificationStatus}`} party={p} />}</QueryView>
          </OpPanel>
        )}
        {tab === 'security' && (
          <div className="op-split">
            <div>
              <AccountSecuritySection fetchProfile />
            </div>
            <OpAside>
              <PortalRoleSwitcher currentArea="investor" />
            </OpAside>
          </div>
        )}
      </ProfileShell>
    </>
  )
}
