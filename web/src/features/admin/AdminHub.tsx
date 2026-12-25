/* Thanh chuyển mục con cho các nhóm gom gọn của cổng Quản trị:
   Đối tác & Tài khoản, Lô & Gọi vốn, Chất lượng & Thiết bị, Cảnh báo & Khiếu nại, Tiền & Quyết toán, Hệ thống. */
import type { ReactNode } from 'react'
import { useLocation } from 'react-router'
import type { QcScheduleResponse } from '../../shared/api/api.gen'
import { countQcAttention } from '../../shared/qc/attention'
import { useGet } from '../../shared/ui/console'

export type AdminHubKey = 'parties' | 'batches' | 'quality' | 'queue' | 'finance' | 'system'

interface HubTab {
  href: string
  label: string
}

const HUBS: Record<AdminHubKey, { ariaLabel: string; tabs: HubTab[] }> = {
  parties: {
    ariaLabel: 'Đối tác và tài khoản',
    tabs: [
      { href: '/admin/parties', label: 'Đối tác' },
      { href: '/admin/operators', label: 'Hộ nuôi' },
      { href: '/admin/users', label: 'Người dùng và eKYC' },
      { href: '/admin/qc', label: 'Nhân viên kiểm phẩm' },
    ],
  },
  batches: {
    ariaLabel: 'Lô và gọi vốn',
    tabs: [
      { href: '/admin/batches', label: 'Duyệt và tạo Lô' },
      { href: '/admin/funding', label: 'Gọi vốn' },
    ],
  },
  quality: {
    ariaLabel: 'Chất lượng và thiết bị',
    tabs: [
      { href: '/admin/grading', label: 'Bộ quy tắc phân hạng' },
      { href: '/admin/devices', label: 'Thiết bị' },
      { href: '/admin/qc-schedule', label: 'Lịch QC' },
    ],
  },
  queue: {
    ariaLabel: 'Cảnh báo và khiếu nại',
    tabs: [
      { href: '/admin/alerts', label: 'Cảnh báo' },
      { href: '/admin/claims', label: 'Khiếu nại chờ quyết định' },
      { href: '/admin/holding-extensions', label: 'Gia hạn lưu nuôi' },
    ],
  },
  finance: {
    ariaLabel: 'Tiền và quyết toán',
    tabs: [
      { href: '/admin/tranches', label: 'Duyệt giải ngân' },
      { href: '/admin/supplier-payments', label: 'Chứng từ trả vựa' },
      { href: '/admin/intake-exceptions', label: 'Ngoại lệ thả cua' },
      { href: '/admin/finance', label: 'Lệnh chi và đối soát' },
      { href: '/admin/settlements', label: 'Quyết toán' },
    ],
  },
  system: {
    ariaLabel: 'Cấu hình và kiểm toán hệ thống',
    tabs: [
      { href: '/admin/parameters', label: 'Tham số nền tảng' },
      { href: '/admin/capital-policies', label: 'Chính sách giải ngân' },
      { href: '/admin/audit-log', label: 'Nhật ký kiểm toán' },
    ],
  },
}

export function AdminHub({ hub, children }: { hub: AdminHubKey; children: ReactNode }) {
  const { pathname } = useLocation()
  const { ariaLabel, tabs } = HUBS[hub]
  const isPartiesHub = hub === 'parties'
  const pendingParties = useGet<{ total: number }>(isPartiesHub ? '/api/admin/parties' : null, { verificationStatus: 'Pending', pageSize: 1 })
  const pendingFarms = useGet<{ total: number }>(isPartiesHub ? '/api/admin/operators' : null, { status: 'Submitted', pageSize: 1 })
  const failedKyc = useGet<{ total: number }>(isPartiesHub ? '/api/admin/kyc-checks' : null, { pageSize: 1 })

  const qcSchedule = useGet<QcScheduleResponse>(hub === 'quality' ? '/api/admin/qc-schedule' : null, { pageSize: 1 }, { refetchInterval: 60_000, retry: false })

  const counts: Record<string, number | undefined> = isPartiesHub
    ? {
        '/admin/parties': pendingParties.data?.total,
        '/admin/operators': pendingFarms.data?.total,
        '/admin/users': failedKyc.data?.total,
      }
    : { '/admin/qc-schedule': countQcAttention(qcSchedule.data) }

  return (
    <>
      <nav className="op-tabs op-tabs--wrap" aria-label={ariaLabel} style={{ marginBottom: 16 }}>
        {tabs.map((tab) => {
          const active = pathname === tab.href || pathname.startsWith(`${tab.href}/`)
          const count = counts[tab.href] ?? 0
          return (
            <a key={tab.href} href={tab.href} className={active ? 'is-on' : ''} aria-current={active ? 'page' : undefined}>
              {tab.label}
              {count > 0 && <i>{count > 99 ? '99+' : count}</i>}
            </a>
          )
        })}
      </nav>
      {children}
    </>
  )
}
