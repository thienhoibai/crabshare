/* Menu tài khoản thống nhất ở góc trên bên phải cho mọi trang đã đăng nhập (Public, Console, Setup).
   Đọc hoàn toàn từ useAuthStore — không gọi thêm API nền. */
import { useCallback, useState } from 'react'
import * as DropdownMenu from '@radix-ui/react-dropdown-menu'
import { useLocation } from 'react-router'
import { homePathFor, profilePathFor, useAuthStore, type Me, type Role } from '../auth/authStore'
import { cn } from '../lib/cn'
import { AREAS, PROFILE_PATHS, areasFor, type Area } from './console/nav'
import {
  ArrowLeftRight,
  Building,
  ChevronDown,
  Home,
  Landmark,
  LogOut,
  MapPin,
  ShieldCheck,
  Sprout,
  UserRound,
} from './icons'

export interface AccountAvatarMenuProps {
  area?: Area
  onRegistrationPage?: boolean
  tone?: 'dark' | 'light'
  showPortalSwitch?: boolean
  compact?: boolean
}

const ROLE_LABELS: Record<Role, string> = {
  PlatformAdmin: 'Quản trị nền tảng',
  EvidenceReviewer: 'Thẩm định bằng chứng',
  QcInspector: 'Nhân viên kiểm phẩm',
  OperatorMember: 'Người nuôi',
  Investor: 'Nhà đầu tư',
  Customer: 'Khách hàng',
}

const ROLE_PRIORITY: Role[] = [
  'PlatformAdmin',
  'EvidenceReviewer',
  'QcInspector',
  'OperatorMember',
  'Investor',
  'Customer',
]

function initials(name: string): string {
  return (
    name
      .split(/\s+/)
      .filter(Boolean)
      .slice(-2)
      .map((w) => w[0])
      .join('')
      .toUpperCase() || 'CS'
  )
}

function shortDisplayName(name: string): string {
  const parts = name.split(/\s+/).filter(Boolean)
  if (parts.length <= 2) return parts.join(' ') || 'Tài khoản'
  return parts.slice(-2).join(' ')
}

function activeRoleLabel(user: Me, area?: Area): string {
  if (area) {
    if (area === 'admin' && !user.roles.includes('PlatformAdmin') && user.roles.includes('EvidenceReviewer')) {
      return ROLE_LABELS.EvidenceReviewer
    }
    return AREAS[area].title
  }
  const primary = ROLE_PRIORITY.find((r) => user.roles.includes(r))
  return primary ? ROLE_LABELS[primary] : 'Thành viên'
}

export function AccountAvatarMenu({
  area,
  onRegistrationPage = false,
  tone = 'light',
  showPortalSwitch = true,
  compact = false,
}: AccountAvatarMenuProps) {
  const user = useAuthStore((s) => s.user)
  const logout = useAuthStore((s) => s.logout)
  const { pathname } = useLocation()
  const [portalContainer, setPortalContainer] = useState<HTMLElement | undefined>(undefined)

  const setHostRef = useCallback((node: HTMLDivElement | null) => {
    if (!node) return
    const target = (node.closest('.pub-nav, .o2, .rd') as HTMLElement | null) ?? node
    setPortalContainer(target)
  }, [])

  if (!user) {
    return (
      <div className={cn('pub-acct', tone === 'light' && 'pub-acct--light')}>
        <a className="pub-nav__login" href="/login">Đăng nhập</a>
        <a className="pub-nav__cta" href="/register">Đăng ký</a>
      </div>
    )
  }

  const permittedAreas = areasFor(user.roles)
  // Ngoài các cổng: cổng của vai trò đang hiện là "Trang của tôi", chỉ những cổng còn lại mới là chuyển cổng.
  const home = homePathFor(user)
  const currentArea = area ?? permittedAreas.find((a) => home === AREAS[a].home || home.startsWith(`${AREAS[a].home}/`))
  const portalItems = showPortalSwitch ? permittedAreas.filter((a) => a !== currentArea) : []
  const showHome = !area && pathname !== home && (!!currentArea || permittedAreas.length === 0)
  const profileHref = area ? PROFILE_PATHS[area] : profilePathFor(user)
  const roleLabel = activeRoleLabel(user, area)

  const showCustomerShortcuts = user.roles.includes('Customer') && (!area || area === 'customer')
  const showInvestorShortcuts = user.roles.includes('Investor') && (!area || area === 'investor')
  const showOperatorShortcuts = user.roles.includes('OperatorMember') && (!area || area === 'operator')
  const canRegisterOperator =
    !area &&
    !user.roles.includes('OperatorMember') &&
    !user.roles.includes('Investor') &&
    !user.roles.includes('QcInspector') &&
    !user.roles.includes('PlatformAdmin') &&
    !user.roles.includes('EvidenceReviewer')

  return (
    <div ref={setHostRef} className={cn('cs-acct', tone === 'dark' ? 'cs-acct--dark' : 'cs-acct--light')}>
      <DropdownMenu.Root modal={false}>
        <DropdownMenu.Trigger asChild>
          <button
            type="button"
            className={cn(
              'cs-acct__trigger',
              compact && 'cs-acct__trigger--compact',
              onRegistrationPage && 'cs-acct__trigger--current',
            )}
            aria-label="Tài khoản và hồ sơ người dùng"
            aria-haspopup="menu"
          >
            <span className="cs-acct__avatar" aria-hidden="true">
              {initials(user.fullName)}
              <i className="cs-acct__dot" />
            </span>
            {!compact && (
              <span className="cs-acct__meta">
                <span className="cs-acct__name">{area ? (user.fullName || 'Tài khoản') : shortDisplayName(user.fullName)}</span>
                <span className="cs-acct__role">{roleLabel}</span>
              </span>
            )}
            <ChevronDown size={14} className="cs-acct__chev" aria-hidden="true" />
          </button>
        </DropdownMenu.Trigger>

        <DropdownMenu.Portal container={portalContainer}>
          <DropdownMenu.Content
            className="cs-acct__menu"
            align="end"
            sideOffset={10}
            collisionPadding={12}
          >
            <div className="cs-acct__who">
              <div className="cs-acct__who-row">
                <b>{user.fullName}</b>
                <span className="cs-acct__badge">{roleLabel}</span>
              </div>
              <small>{user.email}</small>
              {user.phone && <small className="op-mono">{user.phone}</small>}
            </div>

            <DropdownMenu.Separator className="cs-acct__sep" />

            <DropdownMenu.Item asChild>
              <a
                className="cs-acct__item"
                href={profileHref}
                aria-current={pathname === profileHref ? 'page' : undefined}
              >
                <UserRound size={16} aria-hidden="true" />
                <span>Hồ sơ cá nhân &amp; bảo mật</span>
              </a>
            </DropdownMenu.Item>

            {showCustomerShortcuts && (
              <DropdownMenu.Item asChild>
                <a
                  className="cs-acct__item"
                  href="/customer/sites"
                  aria-current={pathname === '/customer/sites' ? 'page' : undefined}
                >
                  <MapPin size={16} aria-hidden="true" />
                  <span>Địa điểm nhận hàng</span>
                </a>
              </DropdownMenu.Item>
            )}

            {showInvestorShortcuts && (
              <DropdownMenu.Item asChild>
                <a className="cs-acct__item" href="/investor/profile?tab=verification">
                  <ShieldCheck size={16} aria-hidden="true" />
                  <span>Xác minh eKYC &amp; ngân hàng</span>
                </a>
              </DropdownMenu.Item>
            )}

            {showOperatorShortcuts && (
              <>
                <DropdownMenu.Item asChild>
                  <a
                    className="cs-acct__item"
                    href="/operator/register"
                    aria-current={pathname === '/operator/register' ? 'page' : undefined}
                  >
                    <Building size={16} aria-hidden="true" />
                    <span>Hồ sơ cơ sở nuôi</span>
                  </a>
                </DropdownMenu.Item>
                <DropdownMenu.Item asChild>
                  <a
                    className="cs-acct__item"
                    href="/operator/payout-account"
                    aria-current={pathname === '/operator/payout-account' ? 'page' : undefined}
                  >
                    <Landmark size={16} aria-hidden="true" />
                    <span>Tài khoản nhận tiền</span>
                  </a>
                </DropdownMenu.Item>
              </>
            )}

            {(portalItems.length > 0 || showHome || canRegisterOperator) && (
              <>
                <DropdownMenu.Separator className="cs-acct__sep" />
                {showHome && (
                  <DropdownMenu.Item asChild>
                    <a className="cs-acct__item" href={home}>
                      <Home size={16} aria-hidden="true" />
                      <span>Trang của tôi</span>
                    </a>
                  </DropdownMenu.Item>
                )}
                {portalItems.map((a) => {
                  const isReviewerOnly =
                    a === 'admin' && !user.roles.includes('PlatformAdmin') && user.roles.includes('EvidenceReviewer')
                  const href = isReviewerOnly ? '/admin/evidence' : AREAS[a].home
                  const portalLabel = isReviewerOnly
                    ? 'Cổng thẩm định bằng chứng'
                    : `Cổng ${AREAS[a].title.toLowerCase()}`
                  return (
                    <DropdownMenu.Item key={a} asChild>
                      <a className="cs-acct__item" href={href}>
                        <ArrowLeftRight size={16} aria-hidden="true" />
                        <span>{portalLabel}</span>
                      </a>
                    </DropdownMenu.Item>
                  )
                })}
                {canRegisterOperator && (
                  <DropdownMenu.Item asChild>
                    <a
                      className="cs-acct__item"
                      href="/register-operator"
                      aria-current={onRegistrationPage ? 'page' : undefined}
                    >
                      <Sprout size={16} aria-hidden="true" />
                      <span>Đăng ký làm người nuôi</span>
                    </a>
                  </DropdownMenu.Item>
                )}
              </>
            )}

            <DropdownMenu.Separator className="cs-acct__sep" />

            <DropdownMenu.Item
              className="cs-acct__item cs-acct__item--danger"
              onSelect={() => {
                logout()
                window.location.href = '/'
              }}
            >
              <LogOut size={16} aria-hidden="true" />
              <span>Đăng xuất</span>
            </DropdownMenu.Item>
          </DropdownMenu.Content>
        </DropdownMenu.Portal>
      </DropdownMenu.Root>
    </div>
  )
}

export default AccountAvatarMenu
