/* /operator/profile — Hồ sơ tài khoản người đại diện và tổng quan trạng thái sẵn sàng của hộ nuôi.
   Gom 3 thẻ sẵn sàng (cơ sở nuôi, tài khoản nhận tiền, đối tác nguồn/thu mua) + quản lý tài khoản & bảo mật (PUT /api/auth/profile, POST /api/auth/change-password). */
import { ChevronRight } from '../../shared/ui/icons'
import type { AccountProfileResponse, OperatorResponse, PartyResponse, PayoutProfileResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  OpAside, OpBadge, OpHeading, OpKv, OpNote, QueryView, StatusBadge,
  formatDateTime, label, tone, useGet,
} from '../../shared/ui/console'
import { AccountSecuritySection, PortalRoleSwitcher, ProfileHero, maskAccountNo } from '../accounts/ProfileShared'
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

  return (
    <>
      <OpHeading
        eyebrow="Hồ sơ và cài đặt"
        title="Tài khoản và tổng quan hộ nuôi"
        description="Quản lý thông tin người đại diện, bảo mật đăng nhập và trạng thái sẵn sàng vận hành của trại."
      />

      {app?.status === 'Suspended' && <SuspendedOperatorBanner operator={app} />}

      <QueryView query={authProfile}>
        {(profile) => (
          <div className="op-stack">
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
                ...(app?.taxCode ? [{ label: 'Mã định danh / MST', value: <span className="op-mono">{app.taxCode}</span> }] : []),
                ...(profile.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
              ]}
            />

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
                    : 'Hoàn thiện hồ sơ pháp lý, ghim vị trí trại chính và ảnh dàn hộp để Admin xét duyệt.'}
                </span>
                <span className="pf-step__cta">Xem hồ sơ hộ nuôi <ChevronRight size={15} /></span>
              </a>

              <a className="pf-step" href="/operator/payout-account">
                <span className="pf-step__head">
                  <span>Tài khoản nhận giải ngân</span>
                  {payoutAcc
                    ? <OpBadge tone={payoutAcc.nameMatchStatus === 'Matched' && payoutAcc.status === 'Active' ? 'ok' : 'warn'}>
                      {payoutAcc.nameMatchStatus === 'Matched' ? 'Khớp tên pháp lý' : 'Cần kiểm tra'}
                    </OpBadge>
                    : <OpBadge tone="warn">Chưa khai báo</OpBadge>}
                </span>
                <span className="pf-step__sub">
                  {payoutAcc
                    ? `${payoutAcc.bankCode} · ${maskAccountNo(payoutAcc.accountNo)} · ${payoutAcc.accountHolderName}`
                    : 'Khai báo tài khoản ngân hàng trùng tên pháp lý để nhận giải ngân mốc và quyết toán.'}
                </span>
                <span className="pf-step__cta">Quản lý ngân hàng <ChevronRight size={15} /></span>
              </a>

              <a className="pf-step" href="/operator/partners">
                <span className="pf-step__head">
                  <span>Chuỗi cung ứng & đối tác</span>
                  <OpBadge tone="info">Nguồn & thu mua</OpBadge>
                </span>
                <span className="pf-step__sub">Đăng ký nhà cung cấp cua nguồn và bên cam kết thu mua để sử dụng khi tạo Lô.</span>
                <span className="pf-step__cta">Mở danh sách đối tác <ChevronRight size={15} /></span>
              </a>
            </div>

            <div className="op-split">
              <div>
                <AccountSecuritySection profile={profile} />
              </div>

              <OpAside>
                <div className="pf-aside-group">
                  <p className="pf-aside-title">Tư cách đại diện</p>
                  <OpKv items={[
                    { label: 'Vai trò tại trại', value: app?.memberRole === 'Owner' ? 'Chủ hộ nuôi / Đại diện pháp lý' : 'Đại diện hộ nuôi' },
                    ...(party.data ? [{ label: 'Loại hình', value: label('partyType', party.data.partyType) }] : []),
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
                    Mỗi hộ nuôi hoạt động dưới một tài khoản đại diện duy nhất để bảo đảm trách nhiệm pháp lý và đối soát giải ngân.
                  </OpNote>
                </div>

                <PortalRoleSwitcher currentArea="operator" />
              </OpAside>
            </div>
          </div>
        )}
      </QueryView>
    </>
  )
}
