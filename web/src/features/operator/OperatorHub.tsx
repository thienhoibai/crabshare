/* Thanh chuyển mục con cho các nhóm gom gọn của cổng Người nuôi:
   Cần xử lý (Cảnh báo · Bằng chứng · Khiếu nại), Giao hàng (Lịch giao · Đơn đặt trước),
   Tài chính (Giải ngân · Hợp đồng · Quyết toán) và Hồ sơ & Cài đặt (Hồ sơ · Tài khoản nhận tiền · Đối tác). */
import type { ReactNode } from 'react'
import { useLocation } from 'react-router'

export type OperatorHubKey = 'actions' | 'deliveries' | 'finance' | 'settings'

interface HubTab {
  href: string
  label: string
}

const HUBS: Record<OperatorHubKey, { ariaLabel: string; tabs: HubTab[] }> = {
  actions: {
    ariaLabel: 'Các mục cần xử lý',
    tabs: [
      { href: '/operator/alerts', label: 'Cảnh báo' },
      { href: '/operator/evidence', label: 'Bằng chứng' },
      { href: '/operator/claims', label: 'Khiếu nại, trả hàng' },
    ],
  },
  deliveries: {
    ariaLabel: 'Giao hàng và đặt trước',
    tabs: [
      { href: '/operator/deliveries', label: 'Lịch giao hàng' },
      { href: '/operator/preorders', label: 'Đơn đặt trước' },
    ],
  },
  finance: {
    ariaLabel: 'Tài chính hộ nuôi',
    tabs: [
      { href: '/operator/disbursements', label: 'Giải ngân theo mốc' },
      { href: '/operator/contract', label: 'Hợp đồng góp vốn' },
      { href: '/operator/settlement', label: 'Quyết toán' },
    ],
  },
  settings: {
    ariaLabel: 'Hồ sơ và cài đặt',
    tabs: [
      { href: '/operator/register', label: 'Hồ sơ hộ nuôi' },
      { href: '/operator/profile', label: 'Tài khoản & bảo mật' },
      { href: '/operator/payout-account', label: 'Tài khoản nhận tiền' },
      { href: '/operator/partners', label: 'Nhà cung cấp, bên thu mua' },
      { href: '/operator/members', label: 'Nhân viên' },
    ],
  },
}

export function OperatorHub({ hub, children }: { hub: OperatorHubKey; children: ReactNode }) {
  const { pathname } = useLocation()
  const { ariaLabel, tabs } = HUBS[hub]
  return (
    <>
      <nav className="op-tabs op-tabs--wrap" aria-label={ariaLabel} style={{ marginBottom: 16 }}>
        {tabs.map((tab) => {
          const active = pathname === tab.href || pathname.startsWith(`${tab.href}/`)
          return (
            <a key={tab.href} href={tab.href} className={active ? 'is-on' : ''} aria-current={active ? 'page' : undefined}>
              {tab.label}
            </a>
          )
        })}
      </nav>
      {children}
    </>
  )
}
