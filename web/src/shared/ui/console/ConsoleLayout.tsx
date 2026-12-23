/* Khung điều hành dùng chung cho mọi cổng: menu trái, thanh trên, thanh dưới và menu trượt trên di động.
   Dùng làm layout route: { element: <ConsoleLayout area="operator" />, children: [...] }. Trang con chỉ trả về nội dung. */
import { useEffect, useState, type ReactNode } from 'react'
import * as Dialog from '@radix-ui/react-dialog'
import { Outlet, useLocation } from 'react-router'
import { Bell, Menu, X } from '../icons'
import { useGet } from '../../api/hooks'
import { useAuthStore } from '../../auth/authStore'
import { readNoticesSeen } from '../../lib/noticesSeen'
import { AccountAvatarMenu } from '../AccountAvatarMenu'
import { PageTransition } from '../PageTransition'
import { Logo, Shell } from '../kit/kit'
import { AREAS, PROFILE_PATHS, type Area, type NavItem } from './nav'
import './console.css'
import './console-v15.css'
import './admin-design.css'
import './console-flat.css'
import '../../../features/investor/investorPages.css'

/** Mục menu khớp với đường dẫn hiện tại: tiền tố dài nhất (từ matches hoặc href) là đầu của đường dẫn. */
function activeHref(items: NavItem[], path: string): string | null {
  let bestHref: string | null = null
  let bestLen = -1
  for (const item of items) {
    const prefixes = item.matches ?? [item.href]
    for (const prefix of prefixes) {
      const match = path === prefix || path.startsWith(`${prefix}/`)
      if (match && prefix.length > bestLen) {
        bestLen = prefix.length
        bestHref = item.href
      }
    }
  }
  return bestHref
}

function NavLinks({ area, active, roles, badges, onPick }: {
  area: Area
  active: string | null
  roles: readonly string[]
  badges?: Record<string, number>
  onPick?: () => void
}) {
  return (
    <nav className="o2-nav" aria-label={AREAS[area].menuLabel}>
      {AREAS[area].groups.map((group) => {
        const items = group.items.filter((i) => !i.roles || i.roles.some((r) => roles.includes(r)))
        if (items.length === 0) return null
        return (
          <div key={group.label} className="contents">
            <p className="o2-nav__label">{group.label}</p>
            {items.map(({ href, icon: Icon, label }) => (
              <a key={href} href={href} className={active === href ? 'is-on' : ''} aria-current={active === href ? 'page' : undefined} onClick={onPick}>
                <Icon size={18} weight={active === href ? 'fill' : 'regular'} />
                <span className="o2-nav__text" title={label}>{label}</span>
                {badges?.[href] ? <span className="o2-count">{badges[href] > 99 ? '99+' : badges[href]}</span> : null}
              </a>
            ))}
          </div>
        )
      })}
    </nav>
  )
}

/** Đếm số việc chờ cho chuông và menu của cổng Người nuôi / Quản trị. */
function useNavBadges(area: Area, roles: readonly string[], pathname: string, home: string, bellHref?: string): Record<string, number> | undefined {
  const me = useGet<{ status?: string | null }>(area === 'operator' ? '/api/operators/me' : null, undefined, { retry: false })
  const canOperate = area === 'operator' && (me.data?.status === 'Approved' || me.data?.status === 'Suspended')
  const operatorAlerts = useGet<{ status: string }[]>(canOperate ? '/api/operators/me/alerts' : null, undefined, { refetchInterval: 30_000, retry: false })
  // Đang mở trang thông báo thì coi như đã xem, không đếm nữa.
  const userId = useAuthStore((s) => s.user?.userId)
  const notices = useGet<{ total: number }>(canOperate && pathname !== bellHref ? '/api/operators/me/notifications' : null,
    { after: readNoticesSeen(userId), pageSize: 1 }, { refetchInterval: 60_000, retry: false })

  const isAdmin = area === 'admin' && roles.includes('PlatformAdmin') && !(pathname === '/admin/evidence' || pathname.startsWith('/admin/evidence/'))
  const escalated = useGet<{ totalCount: number }>(isAdmin ? '/api/admin/alerts?Status=Escalated' : null, { PageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const open = useGet<{ totalCount: number }>(isAdmin ? '/api/admin/alerts?Status=Open' : null, { PageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const submittedFarms = useGet<{ total: number }>(isAdmin ? '/api/admin/operators' : null, { status: 'Submitted', pageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const pendingParties = useGet<{ total: number }>(isAdmin ? '/api/admin/parties' : null, { verificationStatus: 'Pending', pageSize: 1 }, { refetchInterval: 30_000, retry: false })

  if (area === 'operator') {
    const operatorDashboard = pathname.replace(/\/+$/, '') === home
    const count = (operatorAlerts.data ?? []).filter((a) => a.status === 'Open' || a.status === 'Escalated').length
    return {
      ...(!operatorDashboard && count > 0 && { '/operator/alerts': count }),
      ...(bellHref && pathname !== bellHref && notices.data?.total && { [bellHref]: notices.data.total }),
    }
  }
  if (isAdmin) {
    const map: Record<string, number> = {}
    const alerts = (escalated.data?.totalCount ?? 0) + (open.data?.totalCount ?? 0)
    if (bellHref && alerts > 0) map[bellHref] = alerts
    if ((submittedFarms.data?.total ?? 0) > 0) map['/admin/operators'] = submittedFarms.data!.total
    if ((pendingParties.data?.total ?? 0) > 0) map['/admin/parties'] = pendingParties.data!.total
    return Object.keys(map).length > 0 ? map : undefined
  }
  return undefined
}

/** Trang của người nuôi mở từ menu avatar hoặc chuông, không thuộc mục nào của menu trái. */
const OPERATOR_ACCOUNT_PATHS = ['/operator/profile', '/operator/register', '/operator/payout-account', '/operator/notifications']

/** Tên hộ nuôi ở thẻ đầu menu của cổng người nuôi; bấm vào thì mở hồ sơ hộ nuôi. */
function OperatorCard({ current }: { current: boolean }) {
  const me = useGet<{ legalName?: string | null; memberRole?: string | null; status?: string | null }>('/api/operators/me', undefined, { retry: false })
  const name = me.isPending ? 'Đang tải hồ sơ…' : me.data?.legalName ?? 'Chưa có hồ sơ hộ nuôi'
  const role = me.data ? (me.data.memberRole === 'Owner' ? 'Chủ hộ nuôi' : 'Nhân viên hộ nuôi') : 'Người nuôi'
  return (
    <a className="o2-farm" href="/operator/register" aria-current={current ? 'page' : undefined}>
      <small>Hồ sơ hộ nuôi</small>
      <b>{name}</b>
      <span>{role}</span>
    </a>
  )
}

export default function ConsoleLayout({ area, children }: { area: Area; children?: ReactNode }) {
  const config = AREAS[area]
  const customer = area === 'customer'
  const location = useLocation()
  const user = useAuthStore((s) => s.user)
  const [menuOpen, setMenuOpen] = useState(false)
  const [drawerHost, setDrawerHost] = useState<HTMLDivElement | null>(null)

  useEffect(() => { setMenuOpen(false) }, [location.pathname])

  const roles = user?.roles ?? []
  const allItems = config.groups.flatMap((g) => g.items).filter((i) => !i.roles || i.roles.some((r) => roles.includes(r)))
  const profileHref = PROFILE_PATHS[area]
  const navPath = area === 'investor' && location.pathname.startsWith('/investor/contribute/') ? '/investor/batches' : location.pathname
  const onStandaloneAccount =
    (customer && (navPath === profileHref || navPath === config.bell))
    || ((area === 'qc' || area === 'admin') && navPath === profileHref)
    || (area === 'operator' && OPERATOR_ACCOUNT_PATHS.includes(navPath))
  const active = onStandaloneAccount ? null : activeHref(allItems, navPath)
  const tabs = allItems.filter((i) => i.tab).slice(0, 4)

  const badges = useNavBadges(area, roles, location.pathname, config.home, config.bell)

  const unread = area === 'operator' && config.bell ? badges?.[config.bell] : undefined
  const bell = (area === 'customer' || area === 'investor' || area === 'operator') && config.bell ? (
    <a href={config.bell} className="rd-iconbtn o2-bell" aria-label={area !== 'operator' ? 'Cảnh báo và thông báo' : unread ? `Thông báo, ${unread} mới` : 'Thông báo'}
      aria-current={location.pathname === config.bell ? 'page' : undefined}><Bell size={18} weight={location.pathname === config.bell ? 'fill' : 'regular'} aria-hidden="true" />{unread ? <span className="o2-bell__count" aria-hidden="true">{unread > 99 ? '99+' : unread}</span> : null}</a>
  ) : null
  const card = area === 'operator' ? <OperatorCard current={navPath === '/operator/register'} /> : (
    <div className="o2-farm">
      <small>Cổng</small>
      <b>{config.title}</b>
      <span>{user?.email}</span>
    </div>
  )

  return (
    <Shell theme="light" className="o2-shell">
      <div className={`o2 o2--${area}`}>
        <aside className="o2-side">
          <Logo href={config.home} />
          {!customer && card}
          <NavLinks area={area} active={active} roles={roles} badges={badges} />
        </aside>

        <header className="o2-mhead">
          <Logo href={config.home} />
          <div className="o2-top__right">
            {bell}
            <AccountAvatarMenu area={area} tone="light" compact />
          </div>
        </header>

        <main className="o2-main">
          <div className="o2-top">
            <p className="o2-top__where">{config.title} · <b>{new Date().toLocaleDateString('vi-VN', { weekday: 'long', day: '2-digit', month: '2-digit', year: area === 'operator' ? 'numeric' : undefined, timeZone: 'Asia/Ho_Chi_Minh' })}</b></p>
            <div className="o2-top__right">
              {bell}
              <AccountAvatarMenu area={area} tone="light" />
            </div>
          </div>
          <PageTransition key={location.pathname} className="grid gap-[inherit] content-start min-w-0">
            {children ?? <Outlet />}
          </PageTransition>
        </main>

        <nav className="o2-tabbar" aria-label="Điều hướng nhanh">
          {tabs.map(({ href, icon: Icon, label, short }) => (
            <a key={href} href={href} className={`o2-tab ${active === href ? 'is-on' : ''}`} aria-current={active === href ? 'page' : undefined}><Icon size={20} weight={active === href ? 'fill' : 'regular'} />{short ?? label}</a>
          ))}
          <button type="button" className={`o2-tab ${menuOpen ? 'is-on' : ''}`} aria-expanded={menuOpen} onClick={() => setMenuOpen(true)}><Menu size={20} weight={menuOpen ? 'bold' : 'regular'} />Menu</button>
        </nav>
      </div>

      <div ref={setDrawerHost} />
      <Dialog.Root open={menuOpen} onOpenChange={setMenuOpen}>
        <Dialog.Portal container={drawerHost ?? undefined}>
          <Dialog.Overlay
            className="op-modal__scrim"
            style={{ zIndex: 'var(--z-drawer, 60)' }}
          />
          <Dialog.Content
            className="o2-sheet__panel"
            style={{ position: 'fixed', zIndex: 'calc(var(--z-drawer, 60) + 1)' }}
            aria-describedby={undefined}
          >
            <div className="o2-sheet__head">
              <Dialog.Title className="rd-h3" style={{ fontSize: '16px', fontWeight: 700 }}>
                {config.menuLabel}
              </Dialog.Title>
              <Dialog.Close asChild>
                <button type="button" className="rd-iconbtn" aria-label="Đóng">
                  <X size={18} />
                </button>
              </Dialog.Close>
            </div>
            <NavLinks area={area} active={active} roles={roles} badges={badges} onPick={() => setMenuOpen(false)} />
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>
    </Shell>
  )
}
