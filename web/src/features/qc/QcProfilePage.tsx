/* /qc/profile — Hồ sơ Nhân viên kiểm phẩm: thông tin định danh trong pool kiểm phẩm, chỉ số chất lượng công việc,
   nguyên tắc độc lập khi phân công ngẫu nhiên và bảo mật tài khoản (GET/PUT /api/auth/profile, POST /api/auth/change-password). */
import { useEffect, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ClipboardCheck, ClipboardList, KeyRound, MapPin, ScrollText, UserRound } from '../../shared/ui/icons'
import type { AccountProfileResponse, QcRegionsSelfResponse, SetQcRegionsRequest } from '../../shared/api/api.gen'
import {
  OpBadge, OpBtn, OpError, OpFacts, OpHeading, OpKv, OpNote, OpPanel, QueryView, StatusBadge,
  formatDate, formatDateTime, http, toast, useGet,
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
              id: 'dia-ban-kiem',
              label: 'Địa bàn kiểm thực địa',
              icon: MapPin,
              content: <QcOperatingRegionsPanel />,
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
                      <a href="/qc/standards">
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

function QcOperatingRegionsPanel() {
  const queryClient = useQueryClient()
  const regionsQuery = useGet<QcRegionsSelfResponse>('/api/qc/regions')
  const [selected, setSelected] = useState<string[]>([])
  const [dirty, setDirty] = useState(false)

  useEffect(() => {
    if (regionsQuery.data && !dirty) {
      setSelected(regionsQuery.data.items.map((i) => i.provinceCode))
    }
  }, [regionsQuery.data, dirty])

  const save = useMutation({
    mutationFn: async (provinces: string[]) => {
      const body: SetQcRegionsRequest = { provinces }
      return (await http.put<QcRegionsSelfResponse>('/api/qc/regions', body)).data
    },
    onSuccess: () => {
      setDirty(false)
      toast('Đã cập nhật khai báo tỉnh/thành phụ trách.')
      void queryClient.invalidateQueries({ queryKey: ['/api/qc/regions'] })
    },
  })

  return (
    <OpPanel
      title="Tỉnh/thành phụ trách kiểm thực địa"
      subtitle="Khai báo khu vực bạn nhận lịch kiểm trực tiếp tại trại; Admin duyệt trước khi dùng để phân lịch khi bật lọc địa bàn."
    >
      <QueryView query={regionsQuery}>
        {(data) => {
          const byCode = new Map(data.items.map((i) => [i.provinceCode, i]))
          const toggle = (code: string) => {
            setDirty(true)
            setSelected((prev) => prev.includes(code) ? prev.filter((c) => c !== code) : [...prev, code])
          }
          return (
            <div className="op-stack">
              {data.items.length === 0 ? (
                <OpNote tone="info">Bạn chưa khai báo tỉnh/thành nào cho việc kiểm đầu vào trực tiếp tại trại.</OpNote>
              ) : (
                <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
                  {data.items.map((item) => (
                    <span key={item.provinceCode} className="op-inline" style={{ gap: 6 }}>
                      <b>{item.provinceName}</b>
                      <StatusBadge kind="qcRegionStatus" value={item.approvalStatus} />
                    </span>
                  ))}
                </div>
              )}
              <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(210px, 1fr))', gap: 8 }}>
                {data.catalog.map((prov) => {
                  const checked = selected.includes(prov.code)
                  const existing = byCode.get(prov.code)
                  return (
                    <label
                      key={prov.code}
                      className="op-panel"
                      style={{ padding: '8px 10px', display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8, cursor: 'pointer' }}
                    >
                      <span className="op-inline" style={{ gap: 8 }}>
                        <input
                          type="checkbox"
                          checked={checked}
                          onChange={() => toggle(prov.code)}
                        />
                        <span>{prov.name}</span>
                      </span>
                      {existing && <StatusBadge kind="qcRegionStatus" value={existing.approvalStatus} />}
                    </label>
                  )
                })}
              </div>
              {save.isError && <OpError error={save.error} />}
              <div className="op-inline">
                <OpBtn
                  type="button"
                  disabled={save.isPending || (!dirty && selected.length === data.items.length)}
                  onClick={() => save.mutate(selected)}
                >
                  {save.isPending ? 'Đang lưu…' : 'Lưu khai báo địa bàn'}
                </OpBtn>
              </div>
            </div>
          )
        }}
      </QueryView>
    </OpPanel>
  )
}
