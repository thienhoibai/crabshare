/* Khung của các trang công khai: thanh trên dùng chung với Trang chủ, thân trang, chân trang.
   Thay cho SiteChrome cũ. Không ghi chứng nhận hay lời hứa về lợi nhuận (BR-219). */
import './public-flat.css'
import type { ReactNode } from 'react'
import { useLocation } from 'react-router'
import { PageTransition } from '../ui/PageTransition'
import { Logo, Shell } from '../ui/kit/kit'
import PublicHeader, { AccountMenu, PUBLIC_NAV_LINKS } from './PublicHeader'
import '../ui/console/console.css'
import '../ui/console/console-v15.css'
import '../ui/responsive.css'

export { AccountMenu }

export function SiteFooter() {
  return (
    <footer className="op-foot">
      <div className="op-foot__row">
        <Logo />
        <nav aria-label="Liên kết cuối trang">
          {PUBLIC_NAV_LINKS.map((l) => <a key={l.href} href={l.href}>{l.label}</a>)}
          <a href="/login">Đăng nhập</a>
        </nav>
      </div>
      <p>Đồ án SEP490 · FA26SE229. Góp vốn có rủi ro, nền tảng không cam kết kết quả tài chính.</p>
    </footer>
  )
}

/** Khung trang công khai. narrow: thân trang hẹp cho bài đọc và form. bare: không bọc thân trang (trang tự dàn). */
export default function SiteShell({ children, narrow = false, bare = false, className }: { children: ReactNode; narrow?: boolean; bare?: boolean; className?: string }) {
  const { pathname } = useLocation()
  return (
    <Shell theme="mix" className={['public-masthead', 'pub-flat', className].filter(Boolean).join(' ')}>
      <PublicHeader variant="sticky" />
      {bare ? (
        <PageTransition key={pathname}>{children}</PageTransition>
      ) : (
        <main className={`op-page ${narrow ? 'op-page--narrow' : ''}`}>
          <PageTransition key={pathname} className="grid gap-[inherit] content-start min-w-0">
            {children}
          </PageTransition>
        </main>
      )}
      <SiteFooter />
    </Shell>
  )
}
