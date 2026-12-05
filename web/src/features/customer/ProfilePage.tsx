/* /khach/ho-so — Hồ sơ khách hàng B2B (GET, PUT /api/me/party): thông tin pháp lý đối tác, giấy tờ, điểm nhận hàng có ghim bản đồ,
   cùng cập nhật tài khoản và đổi mật khẩu (PUT /api/auth/profile, POST /api/auth/change-password). */
import { useState } from 'react'
import { KeyRound, MapPin, Pencil, UserRound } from '../../shared/ui/icons'
import type { PartyResponse, UpdatePartyRequest } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { PartyDocuments } from '../../shared/party/PartyDocuments'
import {
  Field, Input, OpAside, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpMore, OpNote, OpPanel, OpTable, QueryView, Select, StatusBadge,
  formatDate, label, options, tone, useGet, useSend,
} from '../../shared/ui/console'
import { AccountEditModal, ChangePasswordModal, PortalRoleSwitcher, ProfileHero } from '../accounts/ProfileShared'

export function EditForm({ party, onClose }: { party: PartyResponse; onClose: () => void }) {
  const [legalName, setLegalName] = useState(party.legalName)
  const [partyType, setPartyType] = useState(party.partyType)
  const [registrationNo, setRegistrationNo] = useState(party.registrationNo ?? '')
  const [representative, setRepresentative] = useState(party.representative ?? '')
  const [phone, setPhone] = useState(party.phone ?? '')
  const save = useSend<PartyResponse, UpdatePartyRequest>('put', '/api/me/party', { success: 'Đã lưu hồ sơ.', quietError: true, onSuccess: onClose })

  const organisation = partyType !== 'Individual'
  const legalChanged = legalName.trim() !== party.legalName || partyType !== party.partyType || (registrationNo.trim() || null) !== party.registrationNo
  const invalid = !legalName.trim() || (organisation && !representative.trim())

  return (
    <OpConfirm wide title="Sửa hồ sơ" confirmLabel="Lưu hồ sơ" pending={save.isPending} error={save.error} disabled={invalid} onClose={onClose}
      onConfirm={() => save.mutate({
        legalName: legalName.trim(), partyType, registrationNo: registrationNo.trim() || null, representative: representative.trim() || null, phone: phone.trim() || null,
      })}>
      <div className="op-form__row">
        <Field label="Tên pháp lý" required>
          <Input value={legalName} maxLength={200} onChange={(e) => setLegalName(e.target.value)} />
        </Field>
        <Field label="Số điện thoại">
          <Input type="tel" inputMode="tel" value={phone} maxLength={15} onChange={(e) => setPhone(e.target.value)} />
        </Field>
      </div>
      <div className="op-form__row">
        <Field label="Loại đối tác">
          <Select value={partyType} onChange={(e) => setPartyType(e.target.value)}>
            {options('partyType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          </Select>
        </Field>
        {organisation && (
          <Field label="Người đại diện" required>
            <Input value={representative} maxLength={150} onChange={(e) => setRepresentative(e.target.value)} />
          </Field>
        )}
        <Field label="Mã số thuế, số đăng ký">
          <Input value={registrationNo} maxLength={30} onChange={(e) => setRegistrationNo(e.target.value)} />
        </Field>
      </div>
      {legalChanged && party.verificationStatus === 'Verified' && <OpNote tone="danger">Đổi thông tin pháp lý thì hồ sơ phải chờ xác minh lại.</OpNote>}
    </OpConfirm>
  )
}

export default function ProfilePage() {
  const user = useAuthStore((s) => s.user)
  const party = useGet<PartyResponse>('/api/me/party')
  const [editing, setEditing] = useState(false)
  const [editingAccount, setEditingAccount] = useState(false)
  const [changingPassword, setChangingPassword] = useState(false)

  return (
    <>
      <OpHeading
        eyebrow="Khách hàng B2B"
        title="Hồ sơ"
        description="Thông tin pháp lý mua sỉ, địa điểm nhận hàng và bảo mật tài khoản đăng nhập."
        action={party.data ? <OpBtn onClick={() => setEditing(true)}><Pencil size={17} /> Sửa hồ sơ</OpBtn> : undefined}
      />
      <QueryView query={party}>
        {(p) => {
          const deliverySites = p.sites.filter((s) => s.siteType === 'DeliveryAddress' && s.status === 'Active')
          const pinnedCount = deliverySites.filter((s) => s.deliveryPinConfirmed).length
          return (
            <div className="op-stack">
              <ProfileHero
                name={user?.fullName ?? p.legalName}
                subtitle={user?.email}
                badges={(
                  <>
                    <StatusBadge kind="verification" value={p.verificationStatus} />
                    <OpBadge tone="info">{label('partyType', p.partyType)}</OpBadge>
                  </>
                )}
                meta={[
                  { label: 'Mã đối tác', value: <span className="op-mono">{p.partyCode}</span> },
                  { label: 'Điểm nhận hàng', value: `${deliverySites.length} địa điểm (${pinnedCount} đã ghim bản đồ)` },
                ]}
              />

              <div className="op-split">
                <div>
                  <OpPanel title={p.legalName} action={<StatusBadge kind="verification" value={p.verificationStatus} />}>
                    {p.verificationStatus === 'Rejected' && p.rejectReason && <OpNote tone="danger">Bị từ chối xác minh: {p.rejectReason}</OpNote>}
                    <OpKv items={[
                      { label: 'Loại đối tác', value: label('partyType', p.partyType) },
                      { label: 'Số điện thoại', value: p.phone ?? 'Chưa cập nhật' },
                      ...(p.partyType !== 'Individual' ? [{ label: 'Người đại diện', value: p.representative }] : []),
                      ...(p.registrationNo ? [{ label: 'Mã số thuế, số đăng ký', value: p.registrationNo }] : []),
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

                  <PartyDocuments party={p} />

                  <OpPanel
                    title="Địa điểm nhận hàng"
                    action={<a className="op-link" href="/khach/dia-diem">Quản lý địa điểm</a>}
                  >
                    {deliverySites.length === 0 ? (
                      <OpNote tone="info">
                        Chưa có địa điểm nhận hàng nào. <a className="op-link" href="/khach/dia-diem">Thêm địa điểm và ghim bản đồ</a> để tìm các Lô trong bán kính giao hàng.
                      </OpNote>
                    ) : (
                      <ul className="pf-list">
                        {deliverySites.slice(0, 4).map((site) => (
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
                            </div>
                          </li>
                        ))}
                      </ul>
                    )}
                  </OpPanel>
                </div>

                <OpAside>
                  <div className="pf-aside-group">
                    <p className="pf-aside-title">Tài khoản đăng nhập</p>
                    <OpKv items={[
                      { label: 'Họ tên', value: user?.fullName },
                      { label: 'Email đăng nhập', value: user?.email },
                      { label: 'Số điện thoại', value: user?.phone ?? p.phone ?? 'Chưa cập nhật' },
                    ]} />
                    <div className="op-actions">
                      <OpBtn sm variant="ghost" onClick={() => setEditingAccount(true)}><UserRound size={15} /> Cập nhật tài khoản</OpBtn>
                      <OpBtn sm variant="ghost" onClick={() => setChangingPassword(true)}><KeyRound size={15} /> Đổi mật khẩu</OpBtn>
                    </div>
                  </div>

                  <div className="pf-aside-group">
                    <p className="pf-aside-title">Giao nhận B2B</p>
                    <a className="op-tile" href="/khach/dia-diem">
                      <MapPin size={20} />
                      <span>
                        <b>{deliverySites.length} địa điểm nhận hàng</b>
                        <small>{pinnedCount} địa điểm đã ghim toạ độ giao</small>
                      </span>
                    </a>
                    {user?.roles.includes('Investor') && (
                      <a className="op-link" href="/nha-dau-tu/ho-so">Xác minh danh tính ở cổng nhà đầu tư</a>
                    )}
                  </div>

                  <PortalRoleSwitcher currentArea="customer" />
                </OpAside>
              </div>
            </div>
          )
        }}
      </QueryView>
      {editing && party.data && <EditForm party={party.data} onClose={() => setEditing(false)} />}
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
