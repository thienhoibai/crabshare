/* /nha-dau-tu/ho-so — Bốn mục (?tab=): xác minh danh tính eKYC, tài khoản nhận tiền, hồ sơ đối tác, tài khoản & bảo mật.
   Chưa xác minh thì mở sẵn mục xác minh (cá nhân) hoặc hồ sơ đối tác (tổ chức). Đổi thông tin pháp lý đã xác minh thì cần xác minh lại. */
import { useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router'
import { ChevronRight } from '../../shared/ui/icons'
import type { KycStatusResponse, PartyResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import KycVerification from '../accounts/KycVerification'
import PayoutAccountForm from '../accounts/PayoutAccountForm'
import { AccountSecuritySection, PortalRoleSwitcher, ProfileHero } from '../accounts/ProfileShared'
import { PartyDocuments } from '../../shared/party/PartyDocuments'
import {
  Field, Input, OpAside, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpLoading, OpMore, OpNote, OpPanel, OpTabs, QueryView, Select, StatusBadge,
  errorMessage, label, options, useGet, useSend,
} from '../../shared/ui/console'

type Tab = 'xac-minh' | 'tai-khoan' | 'ho-so' | 'bao-mat'
const TABS: { key: Tab; label: string }[] = [
  { key: 'xac-minh', label: 'Xác minh danh tính' },
  { key: 'tai-khoan', label: 'Tài khoản nhận tiền' },
  { key: 'ho-so', label: 'Hồ sơ đối tác' },
  { key: 'bao-mat', label: 'Tài khoản & bảo mật' },
]

const clean = (text: string) => text.trim() || null

function PartyForm({ party }: { party: PartyResponse }) {
  const [legalName, setLegalName] = useState(party.legalName)
  const [partyType, setPartyType] = useState(party.partyType)
  const [registrationNo, setRegistrationNo] = useState(party.registrationNo ?? '')
  const [representative, setRepresentative] = useState(party.representative ?? '')
  const [phone, setPhone] = useState(party.phone ?? '')
  const [confirming, setConfirming] = useState(false)
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', {
    success: 'Đã lưu hồ sơ.',
    quietError: true,
    onSuccess: () => setConfirming(false),
  })

  const organisation = partyType !== 'Individual'
  const dossierStatus = organisation && party.verificationStatus === 'Verified' && party.legalDossierVerified === false
    ? 'Pending' : party.verificationStatus
  const body: UpdatePartyRequest = { legalName: legalName.trim(), partyType, registrationNo: clean(registrationNo), representative: clean(representative), phone: clean(phone) }
  const legalChanged = body.legalName !== party.legalName || partyType !== party.partyType || body.registrationNo !== (party.registrationNo ?? null)
  const valid = body.legalName.length > 0 && (!organisation || !!body.representative)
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
        <span>{organisation ? 'Hồ sơ pháp lý' : 'Hồ sơ đối tác'}</span>
        <StatusBadge kind="verification" value={dossierStatus} />
        {party.roles.map((r) => <OpBadge key={r.roleType}>{label('roleType', r.roleType)}</OpBadge>)}
      </div>
      {party.rejectReason && <OpNote tone="danger">Hồ sơ bị từ chối: {party.rejectReason}</OpNote>}

      <form className="op-form" onSubmit={submit}>
        <div className="op-form__row">
          <Field label="Tên pháp lý" required>
            <Input value={legalName} maxLength={200} onChange={(e) => setLegalName(e.target.value)} />
          </Field>
          <Field label="Loại đối tác">
            <Select value={partyType} onChange={(e) => setPartyType(e.target.value)}>
              {options('partyType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
            </Select>
          </Field>
        </div>
        {organisation && (
          <Field label="Người đại diện" required>
            <Input value={representative} maxLength={150} onChange={(e) => setRepresentative(e.target.value)} />
          </Field>
        )}
        <OpMore label="Tuỳ chọn thêm">
          <div className="op-form__row">
            <Field label="Số điện thoại">
              <Input value={phone} maxLength={15} inputMode="tel" autoComplete="tel" onChange={(e) => setPhone(e.target.value)} />
            </Field>
            <Field label="Mã số thuế hoặc số đăng ký">
              <Input value={registrationNo} maxLength={30} onChange={(e) => setRegistrationNo(e.target.value)} />
            </Field>
            {!organisation && (
              <Field label="Người đại diện">
                <Input value={representative} maxLength={150} onChange={(e) => setRepresentative(e.target.value)} />
              </Field>
            )}
          </div>
          <OpKv items={[{ label: 'Mã đối tác', value: <span className="op-mono">{party.partyCode}</span> }]} />
        </OpMore>
        {save.isError && !confirming && <OpNote tone="danger">{errorMessage(save.error)}</OpNote>}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!valid || save.isPending}>{save.isPending ? 'Đang lưu…' : 'Lưu hồ sơ'}</OpBtn>
        </div>
      </form>

      {confirming && (
        <OpConfirm
          title="Đổi thông tin pháp lý"
          confirmLabel="Lưu và xác minh lại"
          pending={save.isPending}
          error={save.error}
          onConfirm={() => save.mutate(body)}
          onClose={() => setConfirming(false)}
        >
          <p className="rd-muted">Hồ sơ đang ở trạng thái đã xác minh. Sau khi lưu, hồ sơ phải chờ Admin xác minh lại.</p>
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
  const organization = Boolean(party.data && party.data.partyType !== 'Individual')
  const identityTitle = organization ? 'Danh tính người đại diện' : 'Xác minh danh tính'
  const tabs = TABS.map((item) => item.key === 'xac-minh' ? { ...item, label: identityTitle } : item)
  const asked = TABS.find((t) => t.key === params.get('tab'))?.key
  // Chưa chọn mục: tổ chức chưa duyệt hồ sơ vào Hồ sơ đối tác, cá nhân chưa eKYC vào Xác minh, đã xác minh vào Tài khoản nhận tiền.
  const tab = asked ?? (organization && !party.data?.legalDossierVerified
    ? 'ho-so' : kyc.data && kyc.data.verificationStatus !== 'Verified' && !organization ? 'xac-minh' : 'tai-khoan')

  const selectTab = (key: Tab) => setParams({ tab: key }, { replace: true })

  if (!asked && (kyc.isPending || party.isPending)) return <><OpHeading title="Hồ sơ và xác minh" /><OpLoading /></>

  const identityReady = organization ? Boolean(party.data?.legalDossierVerified) : kyc.data?.verificationStatus === 'Verified'
  const identityStepTab: Tab = organization ? 'ho-so' : 'xac-minh'

  return (
    <>
      <OpHeading
        eyebrow="Nhà đầu tư"
        title="Hồ sơ và xác minh"
        description="Hoàn thiện xác minh danh tính, tài khoản ngân hàng chính chủ và bảo mật đăng nhập trước khi góp vốn."
      />

      {user && (
        <ProfileHero
          name={party.data?.legalName ?? user.fullName}
          subtitle={user.email}
          badges={(
            <>
              <OpBadge tone={identityReady ? 'ok' : 'warn'}>{identityReady ? 'Đủ điều kiện góp vốn' : 'Cần hoàn tất xác minh'}</OpBadge>
              {party.data && <OpBadge tone="gold">{label('partyType', party.data.partyType)}</OpBadge>}
            </>
          )}
          meta={[
            ...(party.data?.partyCode ? [{ label: 'Mã đối tác', value: <span className="op-mono">{party.data.partyCode}</span> }] : []),
            ...(kyc.data ? [{ label: 'eKYC', value: label('verification', kyc.data.verificationStatus) }] : []),
          ]}
        />
      )}

      <div className="pf-readiness" aria-label="Tiến độ sẵn sàng góp vốn">
        <button type="button" className="pf-step" onClick={() => selectTab(identityStepTab)}>
          <span className="pf-step__head">
            <span>1. {organization ? 'Hồ sơ pháp lý tổ chức' : 'Xác minh danh tính eKYC'}</span>
            <OpBadge tone={identityReady ? 'ok' : 'warn'}>{identityReady ? 'Đã đạt' : 'Cần làm'}</OpBadge>
          </span>
          <span className="pf-step__sub">
            {organization ? 'Nộp giấy tờ pháp lý để Admin đối chiếu trước khi giữ chỗ góp vốn.' : 'Bắt buộc hoàn tất eKYC trước khi giữ chỗ và ký hợp đồng góp vốn.'}
          </span>
          <span className="pf-step__cta">Mở mục này <ChevronRight size={15} /></span>
        </button>

        <button type="button" className="pf-step" onClick={() => selectTab('tai-khoan')}>
          <span className="pf-step__head">
            <span>2. Tài khoản nhận tiền</span>
            <OpBadge tone="info">Quyết toán</OpBadge>
          </span>
          <span className="pf-step__sub">Tên chủ tài khoản ngân hàng phải khớp tên pháp lý đã xác minh để nhận chi trả và hoàn tiền.</span>
          <span className="pf-step__cta">Kiểm tra ngân hàng <ChevronRight size={15} /></span>
        </button>

        <button type="button" className="pf-step" onClick={() => selectTab('bao-mat')}>
          <span className="pf-step__head">
            <span>3. Tài khoản & bảo mật</span>
            <OpBadge tone="mute">Bảo mật</OpBadge>
          </span>
          <span className="pf-step__sub">Cập nhật họ tên, số điện thoại liên hệ và đổi mật khẩu đăng nhập an toàn.</span>
          <span className="pf-step__cta">Mở bảo mật <ChevronRight size={15} /></span>
        </button>
      </div>

      <OpTabs<Tab> items={tabs} value={tab} onChange={selectTab} label="Các mục của hồ sơ" />

      {tab === 'xac-minh' && (
        <OpPanel title={identityTitle}>
          {organization && <OpNote>Hồ sơ pháp lý của tổ chức được Admin duyệt tại mục Hồ sơ đối tác.</OpNote>}
          <KycVerification />
        </OpPanel>
      )}
      {tab === 'tai-khoan' && <OpPanel title="Tài khoản nhận tiền"><PayoutAccountForm owner="Investor" /></OpPanel>}
      {tab === 'ho-so' && (
        <>
          <OpPanel title="Hồ sơ đối tác">
            <QueryView query={party}>{(p) => <PartyForm key={`${p.partyId}-${p.legalName}-${p.verificationStatus}`} party={p} />}</QueryView>
          </OpPanel>
          {party.data && <PartyDocuments party={party.data} />}
        </>
      )}
      {tab === 'bao-mat' && (
        <div className="op-split">
          <div>
            <AccountSecuritySection fetchProfile />
          </div>
          <OpAside>
            <PortalRoleSwitcher currentArea="investor" />
          </OpAside>
        </div>
      )}
    </>
  )
}
