/* Thanh đầu trang công khai dùng chung cho Trang chủ và các trang ngoài (SiteShell). */
import { useEffect, useRef, useState } from 'react'
import { useLocation } from 'react-router'
import { ChevronDown, LogOut, UserRound } from 'lucide-react'
import { homePathFor, profilePathFor, useAuthStore } from '../auth/authStore'
import { AREAS, areasFor } from '../ui/console/nav'
import './public-header.css'

export const PUBLIC_NAV_LINKS = [
  { href: '/lo', label: 'Lô đang mở' },
  { href: '/chuan-phan-hang', label: 'Chuẩn phân hạng' },
  { href: '/#hoi-dap', label: 'Cẩm nang' },
] as const

export function AccountMenu({
  onRegistrationPage = false,
  tone = 'dark',
}: {
  onRegistrationPage?: boolean
  tone?: 'dark' | 'light'
}) {
  const user = useAuthStore((s) => s.user)
  const logout = useAuthStore((s) => s.logout)
  const [open, setOpen] = useState(false)
  const host = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (!open) return
    const close = (e: MouseEvent) => { if (!host.current?.contains(e.target as Node)) setOpen(false) }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    window.addEventListener('mousedown', close)
    window.addEventListener('keydown', key)
    return () => { window.removeEventListener('mousedown', close); window.removeEventListener('keydown', key) }
  }, [open])

  if (!user) {
    return (
      <div className={`pub-acct${tone === 'light' ? ' pub-acct--light' : ''}`}>
        <a className="pub-nav__login" href="/dang-nhap">Đăng nhập</a>
        <a className="pub-nav__cta" href="/dang-ky">Đăng ký</a>
      </div>
    )
  }

  const areas = areasFor(user.roles)
  return (
    <div className={`pub-acct${tone === 'light' ? ' pub-acct--light' : ''}`} ref={host}>
      <button
        type="button"
        className={`pub-acct__trigger${onRegistrationPage ? ' pub-acct__trigger--current' : ''}`}
        aria-expanded={open}
        aria-haspopup="menu"
        onClick={() => setOpen(!open)}
      >
        <UserRound size={15} aria-hidden="true" />
        <span>{user.fullName.split(/\s+/).slice(-1)[0]}</span>
        <ChevronDown size={15} aria-hidden="true" />
      </button>
      {open && (
        <div className="pub-acct__menu" role="menu">
          <div className="pub-acct__who">
            <b>{user.fullName}</b>
            <small>{user.email}</small>
          </div>
          {areas.length === 0 && <a role="menuitem" href={homePathFor(user)}>Trang của tôi</a>}
          {areas.map((a) => (
            <a key={a} role="menuitem" href={AREAS[a].home}>Cổng {AREAS[a].title.toLowerCase()}</a>
          ))}
          {(onRegistrationPage || !user.roles.includes('OperatorMember')) && (
            <a role="menuitem" href="/dang-ky-ho-nuoi" aria-current={onRegistrationPage ? 'page' : undefined}>
              Đăng ký làm người nuôi
            </a>
          )}
          <a role="menuitem" href={profilePathFor(user)}>Hồ sơ và tài khoản</a>
          <button type="button" role="menuitem" onClick={() => { logout(); window.location.href = '/' }}>
            <LogOut size={15} aria-hidden="true" /> Đăng xuất
          </button>
        </div>
      )}
    </div>
  )
}

export default function PublicHeader({ variant = 'sticky' }: { variant?: 'overlay' | 'sticky' }) {
  const { pathname, hash } = useLocation()
  const [scrolled, setScrolled] = useState(false)

  useEffect(() => {
    if (variant !== 'overlay') return
    const update = () => setScrolled(window.scrollY > 12)
    update()
    window.addEventListener('scroll', update, { passive: true })
    return () => window.removeEventListener('scroll', update)
  }, [variant])

  const isActive = (href: string) => {
    if (href.startsWith('/#')) return pathname === '/' && (hash === href.slice(1) || hash === '#chia')
    return pathname === href || pathname.startsWith(`${href}/`)
  }

  const cls = [
    'pub-nav',
    variant === 'overlay' ? 'pub-nav--overlay' : 'pub-nav--sticky',
    scrolled ? 'is-scrolled' : '',
  ].filter(Boolean).join(' ')

  return (
    <header className={cls}>
      <div className="pub-nav__in">
        <a className="pub-logo" href="/" aria-label="CrabShare, về trang chủ">
          <img className="pub-logo__img" src="/crabshare-mark.png" width={36} height={30} alt="" />
          <span>CrabShare</span>
        </a>
        <nav className="pub-nav__links" aria-label="Điều hướng chính">
          {PUBLIC_NAV_LINKS.map((link) => (
            <a key={link.href} href={link.href} aria-current={isActive(link.href) ? 'page' : undefined}>
              {link.label}
            </a>
          ))}
        </nav>
        <div className="pub-nav__acts">
          <AccountMenu onRegistrationPage={pathname === '/dang-ky-ho-nuoi'} />
        </div>
      </div>
    </header>
  )
}
