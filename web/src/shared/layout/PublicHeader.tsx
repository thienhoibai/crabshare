/* Thanh đầu trang công khai dùng chung cho Trang chủ và các trang ngoài (SiteShell). */
import { useEffect, useState } from 'react'
import { useLocation } from 'react-router'
import { useAuthStore } from '../auth/authStore'
import { AccountAvatarMenu } from '../ui/AccountAvatarMenu'
import './public-header.css'

export const PUBLIC_NAV_LINKS = [
  { href: '/batches', label: 'Lô đang mở' },
  { href: '/grading-standards', label: 'Chuẩn phân hạng' },
  { href: '/#faq', label: 'Cẩm nang' },
] as const

export { AccountAvatarMenu as AccountMenu }

export default function PublicHeader({ variant = 'sticky' }: { variant?: 'overlay' | 'sticky' }) {
  const { pathname, hash } = useLocation()
  const [scrolled, setScrolled] = useState(false)
  const signedIn = useAuthStore((s) => !!s.user)
  // Mục nằm trong trang giới thiệu: người đã đăng nhập không vào trang đó nữa.
  const links = PUBLIC_NAV_LINKS.filter((link) => !signedIn || !link.href.startsWith('/#'))

  useEffect(() => {
    const update = () => setScrolled(window.scrollY > 12)
    update()
    window.addEventListener('scroll', update, { passive: true })
    return () => window.removeEventListener('scroll', update)
  }, [])

  const isActive = (href: string) => {
    if (href.startsWith('/#')) return pathname === '/' && (hash === href.slice(1) || hash === '#profit-sharing' || hash === '#chia')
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
          {links.map((link) => (
            <a key={link.href} href={link.href} aria-current={isActive(link.href) ? 'page' : undefined}>
              {link.label}
            </a>
          ))}
        </nav>
        <div className="pub-nav__acts">
          <AccountAvatarMenu tone="dark" onRegistrationPage={pathname === '/register-operator'} />
        </div>
      </div>
    </header>
  )
}
