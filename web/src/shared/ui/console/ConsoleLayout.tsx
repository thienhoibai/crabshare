/* Khung điều hành dùng chung cho mọi cổng: menu trái, thanh trên, thanh dưới và menu trượt trên di động.
   Dùng làm layout route: { element: <ConsoleLayout area="operator" />, children: [...] }. Trang con chỉ trả về nội dung. */
import { useEffect, useState, type ReactNode } from 'react'
import { Outlet, useLocation } from 'react-router'
import { ArrowLeftRight, Bell, LogOut, Menu, X } from '../icons'
import { useGet } from '../../api/hooks'
import { useAuthStore } from '../../auth/authStore'
import { Logo, Shell } from '../kit/kit'
import { AREAS, areasFor, type Area, type NavItem } from './nav'
import './console.css'
import './console-v15.css'
import './admin-design.css'
import '../../../features/investor/investorPages.css'

const initials = (name: string) =>
  name.split(/\s+/).filter(Boolean).slice(-2).map((w) => w[0]).join('').toUpperCase() || 'CS'

const PROFILE_PATHS: Record<Area, string> = {
  customer: '/khach/ho-so',
  investor: '/nha-dau-tu/ho-so',
  operator: '/operator/profile',
  qc: '/qc/ho-so',
  admin: '/admin/profile',
}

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
    <nav className="o2-nav" aria-label={`Menu ${AREAS[area].title}`}>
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

  const isAdmin = area === 'admin' && roles.includes('PlatformAdmin') && !(pathname === '/admin/evidence' || pathname.startsWith('/admin/evidence/'))
  const escalated = useGet<{ totalCount: number }>(isAdmin ? '/api/admin/alerts?Status=Escalated' : null, { PageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const open = useGet<{ totalCount: number }>(isAdmin ? '/api/admin/alerts?Status=Open' : null, { PageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const submittedFarms = useGet<{ total: number }>(isAdmin ? '/api/admin/operators' : null, { status: 'Submitted', pageSize: 1 }, { refetchInterval: 30_000, retry: false })
  const pendingParties = useGet<{ total: number }>(isAdmin ? '/api/admin/parties' : null, { verificationStatus: 'Pending', pageSize: 1 }, { refetchInterval: 30_000, retry: false })

  if (area === 'operator') {
    const operatorDashboard = pathname.replace(/\/+$/, '') === home
    const count = (operatorAlerts.data ?? []).filter((a) => a.status === 'Open' || a.status === 'Escalated').length
    return !operatorDashboard && bellHref && count > 0 ? { [bellHref]: count } : undefined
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

/** Tên hộ nuôi ở thẻ đầu menu của cổng người nuôi. */
function OperatorCard() {
  const me = useGet<{ legalName?: string | null; memberRole?: string | null; status?: string | null }>('/api/operators/me', undefined, { retry: false })
  const name = me.isPending ? 'Đang tải hồ sơ…' : me.data?.legalName ?? 'Chưa có hồ sơ hộ nuôi'
  const role = me.data ? (me.data.memberRole === 'Owner' ? 'Chủ hộ nuôi' : 'Nhân viên hộ nuôi') : 'Người nuôi'
  return (
    <div className="o2-farm">
      <small>Hồ sơ hộ nuôi</small>
      <b>{name}</b>
      <span>{role}</span>
    </div>
  )
}

export default function ConsoleLayout({ area, children }: { area: Area; children?: ReactNode }) {
  const config = AREAS[area]
  const customer = area === 'customer'
  const location = useLocation()
  const user = useAuthStore((s) => s.user)
  const logout = useAuthStore((s) => s.logout)
  const [menuOpen, setMenuOpen] = useState(false)

  useEffect(() => { setMenuOpen(false) }, [location.pathname])

  const roles = user?.roles ?? []
  const name = user?.fullName ?? config.title
  const allItems = config.groups.flatMap((g) => g.items).filter((i) => !i.roles || i.roles.some((r) => roles.includes(r)))
  const profileHref = PROFILE_PATHS[area]
  const navPath = customer && location.pathname.startsWith('/khach/dat-truoc/') ? '/khach/lo'
    : area === 'investor' && location.pathname.startsWith('/nha-dau-tu/gop-von/') ? '/nha-dau-tu/lo' : location.pathname
  const onStandaloneAccount =
    (customer && (navPath === profileHref || navPath === config.bell))
    || ((area === 'qc' || area === 'admin') && navPath === profileHref)
  const active = onStandaloneAccount ? null : activeHref(allItems, navPath)
  const tabs = allItems.filter((i) => i.tab).slice(0, 4)
  const others = areasFor(roles).filter((a) => a !== area)
  const signOut = () => { logout(); window.location.href = '/' }

  const badges = useNavBadges(area, roles, location.pathname, config.home, config.bell)

  const bell = (area === 'customer' || area === 'investor') && config.bell ? (
    <a href={config.bell} className="rd-iconbtn o2-bell" aria-label="Cảnh báo và thông báo"
      aria-current={location.pathname === config.bell ? 'page' : undefined}><Bell size={18} weight={location.pathname === config.bell ? 'fill' : 'regular'} aria-hidden="true" /></a>
  ) : null
  const avatar = (
    <a className="rd-avatar o2-account-link" href={profileHref} aria-label="Hồ sơ người dùng" title="Hồ sơ người dùng"
      aria-current={location.pathname === profileHref ? 'page' : undefined}>{initials(name)}</a>
  )
  const card = area === 'operator' ? <OperatorCard /> : (
    <div className="o2-farm">
      <small>Cổng</small>
      <b>{config.title}</b>
      <span>{user?.email}</span>
    </div>
  )
  const identity = (
    <a
      href={profileHref}
      className={`o2-me o2-me--link ${location.pathname === profileHref ? 'is-on' : ''}`}
      aria-current={location.pathname === profileHref ? 'page' : undefined}
      title="Mở hồ sơ và bảo mật tài khoản"
    >
      {area !== 'operator' && <span className="rd-avatar">{initials(name)}</span>}
      <span><b className="truncate">{name}</b><small>{config.title}</small></span>
    </a>
  )
  const switcher = others.length > 0 && (
    <div className="op-todo">
      {others.map((a) => (
        <a key={a} href={AREAS[a].home}>
          <ArrowLeftRight size={16} />
          <span><small>Chuyển sang cổng</small><b>{AREAS[a].title}</b></span>
        </a>
      ))}
    </div>
  )

  return (
    <Shell theme="light" className="o2-shell">
      <div className={`o2 o2--${area}`}>
        <aside className="o2-side">
          <Logo href={config.home} />
          {!customer && card}
          <NavLinks area={area} active={active} roles={roles} badges={badges} />
          <div className="o2-side__foot">
            {switcher}
            {!customer && identity}
            <button type="button" className="o2-out" onClick={signOut}><LogOut size={16} /> Đăng xuất</button>
          </div>
        </aside>

        <header className="o2-mhead">
          <Logo href={config.home} />
          <div className="o2-top__right">{bell}{avatar}</div>
        </header>

        <main className="o2-main">
          <div className="o2-top">
            <p className="o2-top__where">{config.title} · <b>{new Date().toLocaleDateString('vi-VN', { weekday: 'long', day: '2-digit', month: '2-digit', year: area === 'operator' ? 'numeric' : undefined, timeZone: 'Asia/Ho_Chi_Minh' })}</b></p>
            <div className="o2-top__right">
              {bell}
              {avatar}
            </div>
          </div>
          {children ?? <Outlet />}
        </main>

        <nav className="o2-tabbar" aria-label="Điều hướng nhanh">
          {tabs.map(({ href, icon: Icon, label, short }) => (
            <a key={href} href={href} className={`o2-tab ${active === href ? 'is-on' : ''}`} aria-current={active === href ? 'page' : undefined}><Icon size={20} weight={active === href ? 'fill' : 'regular'} />{short ?? label}</a>
          ))}
          <button type="button" className={`o2-tab ${menuOpen ? 'is-on' : ''}`} onClick={() => setMenuOpen(true)}><Menu size={20} weight={menuOpen ? 'bold' : 'regular'} />Menu</button>
        </nav>

        {menuOpen && (
          <div className="o2-sheet" role="dialog" aria-modal="true" aria-label="Menu">
            <div className="o2-sheet__scrim" onClick={() => setMenuOpen(false)} />
            <div className="o2-sheet__panel">
              <div className="o2-sheet__head">
                {customer ? <b>Menu khách hàng</b> : identity}
                <button type="button" className="rd-iconbtn" onClick={() => setMenuOpen(false)} aria-label="Đóng"><X size={18} /></button>
              </div>
              <NavLinks area={area} active={active} roles={roles} badges={badges} onPick={() => setMenuOpen(false)} />
              {switcher}
              <button type="button" className="o2-out" onClick={signOut}><LogOut size={16} /> Đăng xuất</button>
            </div>
          </div>
        )}
      </div>
    </Shell>
  )
}
