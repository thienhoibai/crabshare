/* /admin/profile — Hồ sơ quản trị và thẩm định bằng chứng (dùng chung cho PlatformAdmin và EvidenceReviewer).
   Hiển thị 3 trụ cột phù hợp vai trò: Thông tin tài khoản, Quyền hạn & hoạt động điều hành/thẩm định, và Bảo mật & phiên. */
import { Handshake, KeyRound, ScanEye, ScrollText, ShieldCheck, Sprout, UserRound } from '../../shared/ui/icons'
import type { AccountProfileResponse } from '../../shared/api/api.gen'
import type { Role } from '../../shared/auth/authStore'
import {
  OpFacts, OpHeading, OpNote, OpPanel, OpTable, QueryView, StatusBadge,
  formatDateTime, useGet,
} from '../../shared/ui/console'
import {
  AccountInfoPanel, IndependenceChecklist, PortalRoleSwitcher, ProfileHero, ROLE_META, RoleBadges, SecuritySessionsPanel,
} from '../accounts/ProfileShared'
import { ProfileShell, type ProfilePillar } from '../accounts/ProfileShell'

const REVIEWER_PRINCIPLES = [
  'Hàng đợi thẩm định tự động ẩn mọi Lô mà người thẩm định đang có phần vốn góp hoặc khoản góp đã xác nhận.',
  'Mọi phán quyết (Chấp nhận, Yêu cầu bổ sung, Từ chối) đều ghi nhận kèm ghi chú vào chuỗi nhật ký kiểm toán không thể sửa xoá.',
]

export default function AdminProfilePage() {
  const profileQuery = useGet<AccountProfileResponse>('/api/auth/profile')

  return (
    <>
      <OpHeading
        eyebrow="Tài khoản nội bộ"
        title="Hồ sơ quản trị và bảo mật"
        description="Quyền hạn hệ thống, thống kê hoạt động điều hành hoặc thẩm định và thiết lập bảo mật tài khoản đặc quyền."
      />

      <QueryView query={profileQuery}>
        {(profile) => {
          const roles = profile.roleGrants.map((g) => g.roleCode)
          const isAdmin = roles.includes('PlatformAdmin')
          const isReviewer = roles.includes('EvidenceReviewer')

          const pillars: ProfilePillar[] = [
            {
              id: 'thong-tin-tai-khoan',
              label: 'Thông tin tài khoản',
              icon: UserRound,
              content: (
                <AccountInfoPanel
                  profile={profile}
                  note={(
                    <OpNote tone="info">
                      Tài khoản quản trị và thẩm định không tự động liên kết Google và luôn yêu cầu xác thực mật khẩu trực tiếp.
                    </OpNote>
                  )}
                />
              ),
            },
            {
              id: 'xac-minh-ho-so',
              label: isAdmin ? 'Điều hành & quyền hạn' : 'Thẩm định & quyền hạn',
              icon: ShieldCheck,
              badge: profile.roleGrants.length,
              content: (
                <div className="op-stack">
                  {isAdmin && profile.adminSummary && (
                    <OpPanel
                      title="Phạm vi điều hành và nhật ký kiểm toán"
                      subtitle="Thống kê các thao tác phê duyệt và kiểm toán được ghi nhận dưới tài khoản quản trị này."
                    >
                      <OpFacts items={[
                        { label: 'Thao tác kiểm toán đã ghi', value: profile.adminSummary.auditActionsCount, tone: 'info' },
                        { label: 'Đối tác đã xác minh', value: profile.adminSummary.verifiedPartiesCount, tone: 'ok' },
                        { label: 'Hộ nuôi đã duyệt', value: profile.adminSummary.approvedOperatorsCount, tone: 'ok' },
                      ]} />
                      <div className="op-todo">
                        <a href="/admin/operators">
                          <Sprout size={18} aria-hidden="true" />
                          <span><b>Duyệt hồ sơ hộ nuôi</b><small>Thẩm định hồ sơ trại, mã định danh và ảnh cơ sở nuôi</small></span>
                        </a>
                        <a href="/admin/parties">
                          <Handshake size={18} aria-hidden="true" />
                          <span><b>Đối tác &amp; Tài khoản</b><small>Xác minh hồ sơ pháp lý và quản trị vai trò đối tác</small></span>
                        </a>
                        <a href="/admin/audit-log">
                          <ScrollText size={18} aria-hidden="true" />
                          <span><b>Nhật ký kiểm toán</b><small>Tra cứu chuỗi băm toàn vẹn cho tiền, hợp đồng và phê duyệt</small></span>
                        </a>
                      </div>
                    </OpPanel>
                  )}

                  {isReviewer && profile.reviewerSummary && (
                    <OpPanel
                      title="Hoạt động thẩm định bằng chứng"
                      action={<a className="op-link" href="/admin/evidence">Mở hàng đợi thẩm định</a>}
                    >
                      <OpFacts items={[
                        {
                          label: 'Hàng đợi cần thẩm định',
                          value: <a href="/admin/evidence">{profile.reviewerSummary.pendingFlaggedCount}</a>,
                          tone: profile.reviewerSummary.pendingFlaggedCount > 0 ? 'warn' : 'ok',
                        },
                        { label: 'Tổng bằng chứng đã xét', value: profile.reviewerSummary.reviewedTotalCount },
                        { label: 'Chấp nhận', value: profile.reviewerSummary.passCount, tone: 'ok' },
                        { label: 'Yêu cầu bổ sung', value: profile.reviewerSummary.needMoreEvidenceCount, tone: 'warn' },
                        { label: 'Từ chối', value: profile.reviewerSummary.failCount, tone: profile.reviewerSummary.failCount > 0 ? 'danger' : undefined },
                      ]} />
                      <IndependenceChecklist items={REVIEWER_PRINCIPLES} />
                    </OpPanel>
                  )}

                  <OpPanel title="Quyền hạn đã cấp">
                    <OpTable
                      rows={profile.roleGrants}
                      rowKey={(r) => r.roleCode}
                      empty="Chưa có quyền nào"
                      columns={[
                        {
                          key: 'role',
                          header: 'Vai trò',
                          cell: (r) => <b>{ROLE_META[r.roleCode as Role]?.label ?? r.roleCode}</b>,
                        },
                        {
                          key: 'at',
                          header: 'Cấp lúc',
                          cell: (r) => formatDateTime(r.grantedAt),
                        },
                      ]}
                    />
                  </OpPanel>
                </div>
              ),
            },
            {
              id: 'bao-mat',
              label: 'Bảo mật & phiên',
              icon: KeyRound,
              content: <SecuritySessionsPanel profile={profile} />,
            },
          ]

          const railExtra = (
            <>
              {isReviewer && !isAdmin && (
                <div className="pf-aside-group">
                  <p className="pf-aside-title">Không gian làm việc</p>
                  <a className="op-tile" href="/admin/evidence">
                    <ScanEye size={20} aria-hidden="true" />
                    <span>
                      <b>Hàng đợi thẩm định bằng chứng</b>
                      <small>{profile.reviewerSummary?.pendingFlaggedCount ?? 0} mục đang chờ kết luận</small>
                    </span>
                  </a>
                </div>
              )}
              <PortalRoleSwitcher currentArea="admin" />
            </>
          )

          return (
            <ProfileShell
              mode="stacked"
              hero={(
                <ProfileHero
                  name={profile.fullName}
                  subtitle={profile.email}
                  badges={(
                    <>
                      <RoleBadges roles={roles} />
                      <StatusBadge kind="user" value={profile.status} />
                    </>
                  )}
                  meta={[
                    ...(profile.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
                    { label: 'Chính sách bảo mật', value: 'Khoá tự liên kết Google cho tài khoản đặc quyền' },
                  ]}
                />
              )}
              pillars={pillars}
              railExtra={isReviewer && !isAdmin ? railExtra : <PortalRoleSwitcher currentArea="admin" />}
            />
          )
        }}
      </QueryView>
    </>
  )
}
