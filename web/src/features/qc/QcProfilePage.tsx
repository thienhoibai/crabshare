/* /qc/ho-so — Hồ sơ Nhân viên kiểm phẩm: thông tin định danh trong pool kiểm phẩm, chỉ số chất lượng công việc,
   nguyên tắc độc lập khi phân công ngẫu nhiên và bảo mật tài khoản (GET/PUT /api/auth/profile, POST /api/auth/change-password). */
import { ClipboardCheck, ClipboardList, KeyRound, ScrollText, UserRound } from '../../shared/ui/icons'
import type { AccountProfileResponse } from '../../shared/api/api.gen'
import {
  OpBadge, OpFacts, OpHeading, OpKv, OpPanel, QueryView, StatusBadge,
  formatDate, formatDateTime, useGet,
} from '../../shared/ui/console'
import {
  AccountInfoPanel, IndependenceChecklist, PortalRoleSwitcher, ProfileHero, SecuritySessionsPanel,
} from '../accounts/ProfileShared'
import { ProfileShell, type ProfilePillar } from '../accounts/ProfileShell'
import { useQcTasks } from './qc'

const QC_PRINCIPLES = [
  'Hệ thống phân việc ngẫu nhiên từ pool kiểm phẩm cho từng buổi kiểm đầu vào, duyệt phân hạng và thăm trại giữa vụ; người nuôi, nhà đầu tư và khách mua không được chọn người kiểm.',
  'Các Lô mà kiểm phẩm viên hoặc đối tác liên kết tham gia làm người nuôi, nhà cung cấp hoặc nhà đầu tư được tự động loại trừ để tránh xung đột lợi ích.',
  'Mọi trường hợp giữ lại kiểm thêm đều được phân ngẫu nhiên cho một kiểm phẩm viên thứ hai xác nhận độc lập.',
]

export default function QcProfilePage() {
  const profileQuery = useGet<AccountProfileResponse>('/api/auth/profile')
  const tasks = useQcTasks()

  return (
    <>
      <OpHeading
        eyebrow="Nhân viên kiểm phẩm"
        title="Hồ sơ kiểm phẩm và bảo mật"
        description="Thông tin định danh trong pool kiểm phẩm, thống kê chất lượng công việc và bảo mật tài khoản."
      />

      <QueryView query={profileQuery}>
        {(profile) => {
          const qc = profile.qcSummary
          const pendingCount = tasks.data ? tasks.data.length : (qc?.pendingTasksCount ?? 0)

          const pillars: ProfilePillar[] = [
            {
              id: 'thong-tin-tai-khoan',
              label: 'Thông tin tài khoản',
              icon: UserRound,
              content: <AccountInfoPanel profile={profile} />,
            },
            {
              id: 'xac-minh-ho-so',
              label: 'Kiểm phẩm & độc lập',
              icon: ClipboardCheck,
              badge: pendingCount > 0 ? pendingCount : undefined,
              content: (
                <div className="op-stack">
                  <OpPanel
                    title="Hiệu suất và độ tin cậy kiểm phẩm"
                    subtitle="Số liệu tổng hợp trực tiếp từ các phiếu kiểm đầu vào, quyết định phân hạng đã duyệt và biên bản thăm trại."
                  >
                    <OpFacts items={[
                      {
                        label: 'Việc đang chờ',
                        value: <a href="/qc">{pendingCount}</a>,
                        tone: pendingCount > 0 ? 'warn' : 'ok',
                      },
                      {
                        label: 'Cua đã kiểm đầu vào',
                        value: qc?.incomingInspectedCrabsCount ?? 0,
                      },
                      {
                        label: 'Cua đã duyệt phân hạng',
                        value: qc?.approvedCrabsCount ?? 0,
                        tone: 'ok',
                      },
                      {
                        label: 'Biên bản thăm trại',
                        value: qc?.completedSiteVisitsCount ?? 0,
                        tone: 'info',
                      },
                      {
                        label: 'Khiếu nại được chấp nhận',
                        value: qc?.acceptedClaimsCount ?? 0,
                        tone: (qc?.acceptedClaimsCount ?? 0) > 0 ? 'danger' : 'ok',
                      },
                    ]} />
                    <IndependenceChecklist items={QC_PRINCIPLES} />
                  </OpPanel>

                  <OpPanel title="Thông tin cấp quyền">
                    <OpKv items={[
                      ...(qc ? [{ label: 'Ngày cấp quyền QC', value: formatDateTime(qc.grantedAt) }] : []),
                      { label: 'Ngày tạo tài khoản', value: formatDateTime(profile.createdAt) },
                      ...(profile.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
                    ]} />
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

          return (
            <ProfileShell
              mode="stacked"
              hero={(
                <ProfileHero
                  name={profile.fullName}
                  subtitle={profile.email}
                  badges={(
                    <>
                      <OpBadge tone="ok">Trong pool kiểm phẩm</OpBadge>
                      <StatusBadge kind="user" value={profile.status} />
                    </>
                  )}
                  meta={[
                    ...(qc ? [{ label: 'Vào pool từ', value: formatDate(qc.grantedAt) }] : []),
                    ...(profile.partyCode ? [{ label: 'Mã đối tác đối chiếu xung đột', value: <span className="op-mono">{profile.partyCode}</span> }] : []),
                    ...(profile.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
                  ]}
                />
              )}
              pillars={pillars}
              railExtra={(
                <>
                  <div className="pf-aside-group">
                    <p className="pf-aside-title">Lối tắt nghiệp vụ</p>
                    <div className="op-todo">
                      <a href="/qc">
                        <ClipboardList size={18} aria-hidden="true" />
                        <span>
                          <b>Tất cả việc được giao</b>
                          <small>{pendingCount > 0 ? `${pendingCount} việc đang chờ xử lý` : 'Hiện không có việc tồn đọng'}</small>
                        </span>
                      </a>
                      <a href="/qc/chuan">
                        <ScrollText size={18} aria-hidden="true" />
                        <span>
                          <b>Tra cứu chuẩn phân hạng</b>
                          <small>Ngưỡng size, chỉ số C và điều kiện cảm quan</small>
                        </span>
                      </a>
                    </div>
                  </div>
                  <PortalRoleSwitcher currentArea="qc" />
                </>
              )}
            />
          )
        }}
      </QueryView>
    </>
  )
}
