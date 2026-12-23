/* /operator/profile — Hồ sơ tài khoản người đại diện và tổng quan trạng thái sẵn sàng của hộ nuôi.
   Gom 3 thẻ sẵn sàng (cơ sở nuôi, tài khoản nhận tiền, đối tác nguồn/thu mua) + 4 trụ cột hồ sơ & bảo mật
   (PUT /api/auth/profile, POST /api/auth/change-password). */
import { Building, ChevronRight, Handshake, Landmark, ShieldCheck, UserRound } from '../../shared/ui/icons'
import type { AccountProfileResponse, OperatorResponse, PartyResponse, PayoutProfileResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  OpBadge, OpHeading, OpKv, OpNote, OpPanel, QueryView, StatusBadge,
  formatDateTime, label, tone, useGet,
} from '../../shared/ui/console'
import {
  AccountInfoPanel, PortalRoleSwitcher, ProfileHero, SecuritySessionsPanel, maskAccountNo,
} from '../accounts/ProfileShared'
import { ProfileShell, type ProfilePillar } from '../accounts/ProfileShell'
import { httpStatus } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'

export default function OperatorProfilePage() {
  const user = useAuthStore((s) => s.user)
  const authProfile = useGet<AccountProfileResponse>('/api/auth/profile')
  const operator = useGet<OperatorResponse>('/api/operators/me', undefined, { retry: false })
  const party = useGet<PartyResponse>('/api/me/party', undefined, { retry: false })
  const payout = useGet<PayoutProfileResponse>('/api/me/payout-account', { ownerType: 'Operator' }, { retry: false })

  const app = operator.isError && httpStatus(operator.error) === 404 ? null : operator.data ?? null
  const farmPhotos = app?.farmPhotos?.length ?? (app?.hasFarmPhoto ? 1 : 0)
  const payoutAcc = payout.data?.account
  // Máy chủ chỉ nhận tài khoản khi hồ sơ hộ nuôi đã được duyệt.
  const payoutLocked = !payoutAcc && !!app && app.status !== 'Approved' && app.status !== 'Suspended'
  const isCompany = party.data?.partyType === 'Company'
  const partyTypeLabel = party.data ? (isCompany ? 'Doanh nghiệp' : 'Hộ kinh doanh') : null

  return (
    <>
      <OpHeading
        eyebrow="Hồ sơ và cài đặt"
        title="Tài khoản và tổng quan hộ nuôi"
        description="Người đại diện, bảo mật đăng nhập và mức sẵn sàng vận hành của trại."
      />

      <QueryView query={authProfile}>
        {(profile) => {
          const pillars: ProfilePillar[] = [
            {
              id: 'thong-tin-tai-khoan',
              label: 'Thông tin tài khoản',
              icon: UserRound,
              content: <AccountInfoPanel profile={profile} fallbackPhone={user?.phone} />,
            },
            {
              id: 'xac-minh-ho-so',
              label: 'Hồ sơ & pháp lý trại',
              icon: Building,
              content: (
                <OpPanel
                  title="Tư cách đại diện và pháp lý hộ nuôi"
                  action={<a className="op-link" href="/operator/register">{app?.canEdit ? 'Chỉnh sửa hồ sơ' : 'Xem hồ sơ trại'}</a>}
                >
                  <OpKv items={[
                    { label: 'Vai trò tại trại', value: app?.memberRole === 'Owner' ? 'Chủ hộ nuôi / Đại diện pháp lý' : 'Đại diện hộ nuôi' },
                    ...(partyTypeLabel ? [{ label: 'Loại hình hộ nuôi', value: partyTypeLabel }] : []),
                    ...(app ? [{
                      label: isCompany ? 'Mã số thuế / Mã số doanh nghiệp (10 số)' : 'Mã số thuế / Số CCCD chủ hộ (12 số)',
                      value: <span className="op-mono">{app.taxCode}</span>,
                    }] : []),
                    ...(app && !isCompany ? [{
                      label: 'Số Giấy chứng nhận ĐKHKD',
                      value: <span className="op-mono">{app.businessRegNo ?? '—'}</span>,
                    }] : []),
                    ...(user?.phone || profile.phone ? [{ label: 'Điện thoại đăng nhập', value: profile.phone ?? user?.phone }] : []),
                  ]} />
                  {party.data && party.data.roles.length > 0 && (
                    <div className="op-inline">
                      {party.data.roles.map((r) => (
                        <OpBadge key={r.roleType} tone={tone('partyRole', r.status)}>
                          {label('roleType', r.roleType)} · {label('partyRole', r.status)}
                        </OpBadge>
                      ))}
                    </div>
                  )}
                  <OpNote tone="info">
                    Mỗi hộ nuôi hoạt động dưới một tài khoản đại diện duy nhất (Hộ kinh doanh hoặc Doanh nghiệp) để bảo đảm trách nhiệm pháp lý và đối soát giải ngân.
                  </OpNote>
                </OpPanel>
              ),
            },
            {
              id: 'thanh-toan-dia-chi',
              label: 'Thanh toán & đối tác',
              icon: Landmark,
              content: (
                <OpPanel
                  title="Tài khoản nhận giải ngân và chuỗi đối tác"
                  action={payoutLocked ? undefined : <a className="op-link" href="/operator/payout-account">Quản lý ngân hàng</a>}
                >
                  {payoutAcc ? (
                    <OpKv items={[
                      { label: 'Ngân hàng', value: payoutAcc.bankCode },
                      { label: 'Số tài khoản', value: <span className="op-mono">{maskAccountNo(payoutAcc.accountNo)}</span> },
                      { label: 'Chủ tài khoản', value: payoutAcc.accountHolderName },
                      {
                        label: 'Đối chiếu tên pháp lý',
                        value: (
                          <OpBadge tone={payoutAcc.nameMatchStatus === 'Matched' && payoutAcc.status === 'Active' ? 'ok' : 'warn'}>
                            {payoutAcc.nameMatchStatus === 'Matched' ? 'Khớp tên pháp lý' : 'Cần kiểm tra'}
                          </OpBadge>
                        ),
                      },
                    ]} />
                  ) : payoutLocked ? (
                    <OpNote tone="info">Khai tài khoản nhận giải ngân được sau khi hồ sơ hộ nuôi được duyệt.</OpNote>
                  ) : (
                    <OpNote tone="info">
                      Chưa khai báo tài khoản nhận giải ngân. <a className="op-link" href="/operator/payout-account">Khai báo tài khoản ngân hàng</a> khớp tên pháp lý theo Thông tư 25/2025/TT-NHNN.
                    </OpNote>
                  )}
                  <div className="op-todo">
                    <a href="/operator/partners">
                      <Handshake size={18} aria-hidden="true" />
                      <span>
                        <b>Nhà cung cấp cua nguồn &amp; bên thu mua</b>
                        <small>Quản lý danh sách đối tác đầu vào và cam kết thu mua cho các Lô</small>
                      </span>
                      <ChevronRight size={17} aria-hidden="true" />
                    </a>
                  </div>
                </OpPanel>
              ),
            },
            {
              id: 'bao-mat',
              label: 'Bảo mật & phiên',
              icon: ShieldCheck,
              content: <SecuritySessionsPanel profile={profile} />,
            },
          ]

          return (
            <ProfileShell
              mode="stacked"
              banner={app?.status === 'Suspended' ? <SuspendedOperatorBanner operator={app} /> : null}
              hero={(
                <ProfileHero
                  name={app?.legalName ?? profile.fullName}
                  subtitle={`${profile.fullName} · ${profile.email}`}
                  badges={(
                    <>
                      {app ? <StatusBadge kind="operator" value={app.status} /> : <OpBadge tone="warn">Chưa lập hồ sơ trại</OpBadge>}
                      {party.data && <StatusBadge kind="verification" value={party.data.verificationStatus} />}
                      <OpBadge tone="ok">Đại diện hộ nuôi</OpBadge>
                    </>
                  )}
                  meta={[
                    ...(profile.partyCode ? [{ label: 'Mã đối tác', value: <span className="op-mono">{profile.partyCode}</span> }] : []),
                    ...(partyTypeLabel ? [{ label: 'Loại hình', value: partyTypeLabel }] : []),
                    ...(app?.taxCode ? [{
                      label: isCompany ? 'MST / MSDN (10 số)' : 'MST / CCCD chủ hộ (12 số)',
                      value: <span className="op-mono">{app.taxCode}</span>,
                    }] : []),
                    ...(!isCompany && app?.businessRegNo ? [{ label: 'Số ĐKHKD', value: <span className="op-mono">{app.businessRegNo}</span> }] : []),
                    ...(profile.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
                  ]}
                />
              )}
              readiness={(
                <div className="pf-readiness" aria-label="Trạng thái sẵn sàng của hộ nuôi">
                  <a className="pf-step" href="/operator/register">
                    <span className="pf-step__head">
                      <span>Hồ sơ cơ sở nuôi</span>
                      {app
                        ? <StatusBadge kind="operator" value={app.status} />
                        : <OpBadge tone="warn">Chưa nộp</OpBadge>}
                    </span>
                    <span className="pf-step__sub">
                      {app
                        ? `${app.farmAddress} · ${app.farmLatitude != null && app.farmLongitude != null ? 'Đã ghim bản đồ' : 'Chưa ghim bản đồ'} · ${farmPhotos} ảnh trại`
                        : 'Hoàn thiện hồ sơ pháp lý (Hộ kinh doanh hoặc Doanh nghiệp), ghim vị trí trại chính và ảnh dàn hộp để Admin xét duyệt.'}
                    </span>
                    <span className="pf-step__cta">{app?.canEdit ? 'Chỉnh sửa hồ sơ hộ nuôi' : 'Xem hồ sơ hộ nuôi'} <ChevronRight size={15} aria-hidden="true" /></span>
                  </a>

                  {payoutLocked ? (
                    <div className="pf-step">
                      <span className="pf-step__head">
                        <span>Tài khoản nhận giải ngân</span>
                        <OpBadge tone="info">Chờ duyệt hồ sơ</OpBadge>
                      </span>
                      <span className="pf-step__sub">Khai được sau khi hồ sơ hộ nuôi được duyệt. Tên chủ tài khoản phải khớp {app?.legalName}.</span>
                    </div>
                  ) : (
                    <a className="pf-step" href="/operator/payout-account">
                      <span className="pf-step__head">
                        <span>Tài khoản nhận giải ngân</span>
                        {payoutAcc
                          ? (
                            <OpBadge tone={payoutAcc.nameMatchStatus === 'Matched' && payoutAcc.status === 'Active' ? 'ok' : 'warn'}>
                              {payoutAcc.nameMatchStatus === 'Matched' ? 'Khớp tên pháp lý' : 'Cần kiểm tra'}
                            </OpBadge>
                          )
                          : <OpBadge tone="warn">Chưa khai báo</OpBadge>}
                      </span>
                      <span className="pf-step__sub">
                        {payoutAcc
                          ? `${payoutAcc.bankCode} · ${maskAccountNo(payoutAcc.accountNo)} · ${payoutAcc.accountHolderName}`
                          : 'Khai báo tài khoản ngân hàng khớp tên pháp lý của Hộ kinh doanh / Doanh nghiệp (Thông tư 25/2025/TT-NHNN).'}
                      </span>
                      <span className="pf-step__cta">Quản lý ngân hàng <ChevronRight size={15} aria-hidden="true" /></span>
                    </a>
                  )}

                  <a className="pf-step" href="/operator/partners">
                    <span className="pf-step__head">
                      <span>Chuỗi cung ứng &amp; đối tác</span>
                      <OpBadge tone="info">Nguồn &amp; thu mua</OpBadge>
                    </span>
                    <span className="pf-step__sub">Đăng ký nhà cung cấp cua nguồn và bên cam kết thu mua để sử dụng khi tạo Lô.</span>
                    <span className="pf-step__cta">Mở danh sách đối tác <ChevronRight size={15} aria-hidden="true" /></span>
                  </a>
                </div>
              )}
              pillars={pillars}
              railExtra={<PortalRoleSwitcher currentArea="operator" />}
            />
          )
        }}
      </QueryView>
    </>
  )
}
