/* /customer/profile — Hồ sơ khách hàng B2B (GET, PUT /api/me/party): thông tin tài khoản, đơn vị mua sỉ,
   tuỳ chọn mã số thuế VAT, điểm nhận hàng có ghim bản đồ (DeliveryAddress) và bảo mật đăng nhập.
   Đọc tài khoản từ useAuthStore — không gọi GET /api/auth/profile khi mở trang. */
import { useState } from 'react'
import { KeyRound, Lock, MapPin, Pencil, Plus, ShieldCheck, Store, UserRound } from '../../shared/ui/icons'
import type { PartyResponse, PartySiteResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  Field, Input, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpModal, OpMore, OpNote, OpPanel, OpTable, QueryView, Select, StatusBadge,
  formatDate, label, options, tone, useGet, useSend,
} from '../../shared/ui/console'
import { AccountEditModal, ChangePasswordModal, PortalRoleSwitcher, ProfileHero } from '../accounts/ProfileShared'
import { ProfileShell, type ProfilePillar } from '../accounts/ProfileShell'
import { BuyerApprovalNote } from './BuyerApproval'
import { SiteForm } from './SiteForm'

const is10DigitTax = (value: string) => /^[0-9]{10}$/.test(value.trim())
const is12DigitTax = (value: string) => /^[0-9]{12}$/.test(value.trim())

export function EditForm({ party, onClose }: { party: PartyResponse; onClose: () => void }) {
  const user = useAuthStore((s) => s.user)
  const isInvestor = !!user?.roles.includes('Investor')
  const isOperator = !!user?.roles.includes('OperatorMember')
  const crossRoleLocked = isInvestor || isOperator

  const [legalName, setLegalName] = useState(party.legalName)
  const [partyType, setPartyType] = useState(party.partyType)
  const [customerType, setCustomerType] = useState('')
  const [registrationNo, setRegistrationNo] = useState(party.registrationNo ?? '')
  const [representative, setRepresentative] = useState(party.representative ?? '')
  const [phone, setPhone] = useState(party.phone ?? user?.phone ?? '')
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', {
    success: 'Đã lưu hồ sơ mua sỉ.',
    quietError: true,
    onSuccess: onClose,
  })

  const effectivePartyType = crossRoleLocked ? party.partyType : partyType
  const organisation = effectivePartyType !== 'Individual'
  const trimmedTax = registrationNo.trim()
  // Hồ sơ đã khai mã số thuế thì không bỏ trống lại được; khách cũ chưa khai thì vẫn tuỳ chọn.
  const taxRequired = !!party.registrationNo
  const reviewAgain = party.verificationStatus === 'Verified' && !crossRoleLocked
    && (legalName.trim() !== party.legalName || effectivePartyType !== party.partyType || trimmedTax !== (party.registrationNo ?? ''))
  const taxError = crossRoleLocked || !trimmedTax
    ? (taxRequired && !crossRoleLocked ? 'Vui lòng nhập mã số thuế.' : '')
    : effectivePartyType === 'Company'
      ? (is10DigitTax(trimmedTax) ? '' : 'Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.')
      : (is12DigitTax(trimmedTax) ? '' : 'Mã số thuế hộ kinh doanh / cá nhân theo quy định 2026 là số định danh cá nhân gồm 12 chữ số.')
  const invalid = !legalName.trim() || (!crossRoleLocked && organisation && !representative.trim()) || !!taxError

  return (
    <OpConfirm
      wide
      title="Sửa thông tin đơn vị mua"
      confirmLabel="Lưu hồ sơ"
      pending={save.isPending}
      error={save.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => save.mutate({
        legalName: legalName.trim(),
        partyType: effectivePartyType,
        registrationNo: crossRoleLocked ? party.registrationNo : (trimmedTax || null),
        representative: crossRoleLocked ? party.representative : (representative.trim() || null),
        phone: phone.trim() || null,
        completeCustomerProfile: true,
        customerType: customerType || null,
      })}
    >
      {crossRoleLocked && (
        <OpNote tone="info">
          {isInvestor
            ? 'Loại đối tác pháp lý (Cá nhân) được quản lý theo hồ sơ Nhà đầu tư cá nhân. Bạn có thể cập nhật tên cửa hàng hiển thị khi mua sỉ và địa điểm nhận hàng.'
            : 'Loại đối tác pháp lý được quản lý theo hồ sơ Chủ trại. Bạn có thể cập nhật tên cửa hàng hiển thị khi mua sỉ và địa điểm nhận hàng.'}
        </OpNote>
      )}
      <div className="op-form__row">
        <Field name="legalName" label={crossRoleLocked ? 'Tên cửa hàng / đơn vị mua hiển thị' : 'Tên cửa hàng / đơn vị mua'} required>
          <Input value={legalName} maxLength={200} onChange={(e) => setLegalName(e.target.value)} />
        </Field>
        <Field name="customerType" label="Phân loại mua sỉ (không bắt buộc)">
          <Select value={customerType} onChange={(e) => setCustomerType(e.target.value)}>
            <option value="">Giữ nguyên / không chọn</option>
            {options('customerType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </Select>
        </Field>
      </div>
      <div className="op-form__row">
        {!crossRoleLocked && (
          <Field name="partyType" label="Hình thức đơn vị mua">
            <Select value={partyType} onChange={(e) => setPartyType(e.target.value)}>
              {options('customerPartyType').filter((o) => o.value !== 'Individual' || party.partyType === 'Individual').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
            </Select>
          </Field>
        )}
        <Field name="phone" label="Số điện thoại liên hệ">
          <Input type="tel" inputMode="tel" value={phone} maxLength={15} onChange={(e) => setPhone(e.target.value)} />
        </Field>
        {!crossRoleLocked && (
          <Field name="representative" label={organisation ? 'Người đại diện / liên hệ' : 'Người liên hệ'} required={organisation}>
            <Input value={representative} maxLength={150} onChange={(e) => setRepresentative(e.target.value)} />
          </Field>
        )}
      </div>
      {!crossRoleLocked && (
        <Field name="registrationNo"
          label={taxRequired ? 'Mã số thuế' : 'Mã số thuế (không bắt buộc)'}
          required={taxRequired}
          hint={effectivePartyType === 'Company'
            ? 'Doanh nghiệp nhập 10 chữ số.'
            : 'Hộ kinh doanh / cá nhân nhập 12 chữ số (CCCD) theo quy định 2026.'}
          error={taxError || undefined}
        >
          <Input
            value={registrationNo}
            inputMode="numeric"
            maxLength={12}
            placeholder={taxRequired ? undefined : 'Để trống nếu chưa cần xuất hóa đơn VAT'}
            onChange={(e) => setRegistrationNo(e.target.value.replace(/\D/g, ''))}
          />
        </Field>
      )}
      {reviewAgain && <OpNote tone="warn">Đổi tên, hình thức hoặc mã số thuế thì Admin phải duyệt lại, trong lúc chờ có thể chưa đặt mua được.</OpNote>}
    </OpConfirm>
  )
}

export default function ProfilePage() {
  const user = useAuthStore((s) => s.user)
  const party = useGet<PartyResponse>('/api/me/party')
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })
  const [editing, setEditing] = useState(false)
  const [editingSite, setEditingSite] = useState<PartySiteResponse | 'new' | null>(null)
  const [editingAccount, setEditingAccount] = useState(false)
  const [changingPassword, setChangingPassword] = useState(false)

  const isInvestor = !!user?.roles.includes('Investor')
  const isOperator = !!user?.roles.includes('OperatorMember')
  const crossRoleLocked = isInvestor || isOperator

  return (
    <>
      <OpHeading
        eyebrow="Khách hàng B2B"
        title="Hồ sơ"
        description="Thông tin đơn vị mua sỉ, địa điểm nhận hàng và bảo mật đăng nhập."
        action={party.data ? <OpBtn onClick={() => setEditing(true)}><Pencil size={17} aria-hidden="true" /> Sửa hồ sơ</OpBtn> : undefined}
      />
      <QueryView query={party}>
        {(p) => {
          const deliverySites = (sites.data ?? p.sites).filter((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active')
          const pinnedCount = deliverySites.filter((s) => s.deliveryPinConfirmed).length

          const pillars: ProfilePillar[] = [
            {
              id: 'thong-tin-tai-khoan',
              label: 'Thông tin tài khoản',
              icon: UserRound,
              content: (
                <OpPanel
                  title="Thông tin tài khoản đăng nhập"
                  action={(
                    <OpBtn sm variant="ghost" onClick={() => setEditingAccount(true)}>
                      <UserRound size={15} aria-hidden="true" /> Cập nhật tài khoản
                    </OpBtn>
                  )}
                >
                  <OpKv items={[
                    { label: 'Họ tên', value: user?.fullName },
                    { label: 'Email đăng nhập', value: user?.email },
                    { label: 'Số điện thoại', value: user?.phone ?? p.phone ?? 'Chưa cập nhật' },
                    { label: 'Trạng thái', value: <StatusBadge kind="user" value={user?.status ?? 'Active'} /> },
                  ]} />
                </OpPanel>
              ),
            },
            {
              id: 'xac-minh-ho-so',
              label: 'Hồ sơ đơn vị mua',
              icon: Store,
              content: (
                <OpPanel
                  title={p.legalName}
                  action={<OpBadge tone="info">{label('customerPartyType', p.partyType)}</OpBadge>}
                >
                  {p.canBuyWholesale === false && <BuyerApprovalNote party={p} />}
                  {crossRoleLocked && (
                    <OpNote tone="info">
                      {isInvestor
                        ? 'Tài khoản này đồng thời là Nhà đầu tư cá nhân nên loại đối tác pháp lý được giữ cố định là Cá nhân.'
                        : 'Tài khoản này đồng thời là Chủ trại nên loại đối tác pháp lý được giữ theo hồ sơ trại nuôi.'}
                    </OpNote>
                  )}
                  <OpKv items={[
                    { label: 'Hình thức mua sỉ', value: label('customerPartyType', p.partyType) },
                    { label: 'Số điện thoại', value: p.phone ?? user?.phone ?? 'Chưa cập nhật' },
                    ...(p.representative ? [{ label: p.partyType !== 'Individual' ? 'Người đại diện' : 'Người liên hệ', value: p.representative }] : []),
                    { label: 'Mã số thuế', value: p.registrationNo ? <span className="op-mono">{p.registrationNo}</span> : 'Chưa bổ sung (không bắt buộc)' },
                  ]} />
                  <div className="op-inline">
                    {p.roles.map((r) => (
                      <OpBadge key={r.roleType} tone={tone('partyRole', r.status)}>
                        {label('roleType', r.roleType)} · {label('partyRole', r.status)}
                      </OpBadge>
                    ))}
                  </div>
                  <OpMore label="Chi tiết vai trò và mã đối tác">
                    <OpKv items={[{ label: 'Mã đối tác', value: <span className="op-mono">{p.partyCode}</span> }]} />
                    <OpTable
                      rows={p.roles}
                      rowKey={(r) => r.roleType}
                      empty="Hồ sơ chưa có vai trò nào"
                      columns={[
                        { key: 'role', header: 'Vai trò', cell: (r) => label('roleType', r.roleType) },
                        { key: 'from', header: 'Hiệu lực', cell: (r) => `${formatDate(r.validFrom)}${r.validTo ? ` – ${formatDate(r.validTo)}` : ''}` },
                        { key: 'note', header: 'Ghi chú', cell: (r) => r.note ?? '—' },
                      ]}
                    />
                  </OpMore>
                </OpPanel>
              ),
            },
            {
              id: 'thanh-toan-dia-chi',
              label: 'Địa điểm nhận hàng',
              icon: MapPin,
              badge: deliverySites.length,
              content: (
                <OpPanel
                  title="Địa điểm nhận hàng"
                  action={(
                    <div className="op-actions">
                      <OpBtn sm variant="ghost" onClick={() => setEditingSite('new')}>
                        <Plus size={15} aria-hidden="true" /> Thêm địa điểm
                      </OpBtn>
                      <a className="op-link" href="/customer/sites">Quản lý địa điểm</a>
                    </div>
                  )}
                >
                  {deliverySites.length === 0 ? (
                    <OpNote tone="info">
                      Chưa có địa điểm nhận hàng nào. <a className="op-link" href="/customer/sites">Thêm địa điểm và ghim bản đồ</a> để lọc các Lô trong bán kính giao hàng.
                    </OpNote>
                  ) : (
                    <ul className="pf-list">
                      {deliverySites.slice(0, 6).map((site) => (
                        <li key={site.siteId} className="pf-list__item">
                          <div className="pf-list__main">
                            <b>{site.name}</b>
                            <small>{site.fullAddress}</small>
                          </div>
                          <div className="op-inline">
                            {site.isDefault && <OpBadge tone="gold">Mặc định</OpBadge>}
                            <OpBadge tone={site.deliveryPinConfirmed ? 'ok' : 'warn'}>
                              {site.deliveryPinConfirmed ? 'Đã ghim toạ độ' : 'Chưa ghim bản đồ'}
                            </OpBadge>
                            <OpBtn sm variant="ghost" onClick={() => setEditingSite(site)}>
                              <Pencil size={14} aria-hidden="true" /> Sửa
                            </OpBtn>
                          </div>
                        </li>
                      ))}
                    </ul>
                  )}
                </OpPanel>
              ),
            },
            {
              id: 'bao-mat',
              label: 'Bảo mật & phiên',
              icon: ShieldCheck,
              content: (
                <OpPanel
                  title="Mật khẩu và bảo mật phiên"
                  lead="Đổi mật khẩu sẽ đăng xuất các thiết bị khác, giữ nguyên phiên hiện tại."
                  action={(
                    <OpBtn sm variant="ghost" onClick={() => setChangingPassword(true)}>
                      <KeyRound size={15} aria-hidden="true" /> Đổi mật khẩu
                    </OpBtn>
                  )}
                >
                  <OpNote tone="info">
                    <span className="op-inline">
                      <Lock size={15} aria-hidden="true" />
                      Phiên làm việc trên trình duyệt tự đồng bộ giữa các tab đang mở và tự đăng xuất khi đóng trình duyệt.
                    </span>
                  </OpNote>
                </OpPanel>
              ),
            },
          ]

          return (
            <ProfileShell
              mode="stacked"
              hero={(
                <ProfileHero
                  name={user?.fullName ?? p.legalName}
                  subtitle={user?.email}
                  badges={(
                    <>
                      {p.canBuyWholesale === false
                        ? <OpBadge tone="warn">Chưa đặt mua được</OpBadge>
                        : <OpBadge tone="ok">Sẵn sàng đặt mua B2B</OpBadge>}
                      <OpBadge tone="info">{label('customerPartyType', p.partyType)}</OpBadge>
                    </>
                  )}
                  meta={[
                    { label: 'Mã đối tác', value: <span className="op-mono">{p.partyCode}</span> },
                    { label: 'Điểm nhận hàng', value: `${deliverySites.length} địa điểm (${pinnedCount} đã ghim bản đồ)` },
                  ]}
                />
              )}
              pillars={pillars}
              railExtra={(
                <>
                  <div className="pf-aside-group">
                    <p className="pf-aside-title">Giao nhận B2B</p>
                    <a className="op-tile" href="/customer/sites">
                      <MapPin size={20} aria-hidden="true" />
                      <span>
                        <b>{deliverySites.length} địa điểm nhận hàng</b>
                        <small>{pinnedCount} địa điểm đã ghim toạ độ giao</small>
                      </span>
                    </a>
                    {isInvestor && (
                      <a className="op-link" href="/investor/profile">Xác minh danh tính ở cổng nhà đầu tư</a>
                    )}
                  </div>

                  <PortalRoleSwitcher currentArea="customer" />
                </>
              )}
            />
          )
        }}
      </QueryView>
      {editing && party.data && <EditForm party={party.data} onClose={() => setEditing(false)} />}
      {editingSite && (
        <OpModal
          title={editingSite === 'new' ? 'Thêm địa điểm nhận hàng' : `Sửa ${editingSite.name}`}
          onClose={() => setEditingSite(null)}
          wide
        >
          <SiteForm
            site={editingSite === 'new' ? undefined : editingSite}
            onCancel={() => setEditingSite(null)}
            onDone={() => setEditingSite(null)}
          />
        </OpModal>
      )}
      {editingAccount && user && (
        <AccountEditModal
          initialName={user.fullName}
          initialPhone={user.phone}
          onClose={() => setEditingAccount(false)}
        />
      )}
      {changingPassword && <ChangePasswordModal onClose={() => setChangingPassword(false)} />}
    </>
  )
}
