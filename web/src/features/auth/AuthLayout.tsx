import { useId, type ReactNode } from 'react'
import { ArrowLeft } from '../../shared/ui/icons'
import { Link } from 'react-router'
import { SiteFooter } from '../../shared/layout/SiteShell'
import { Logo, Shell } from '../../shared/ui/kit/kit'
import './auth.css'
import '../../shared/ui/responsive.css'

/** Khung đăng nhập / đăng ký: cột trái giới thiệu (ảnh thật, vài dòng, ghi chú vai trò), cột phải là biểu mẫu. */
export default function AuthLayout({
  mode,
  narrow,
  heading,
  note,
  children,
}: {
  mode: 'register' | 'login' | 'recover'
  narrow?: boolean
  heading?: string
  /** Ghi chú theo vai trò đang chọn, hiện ở cột trái trên màn hình rộng. */
  note?: string
  children: ReactNode
}) {
  const titleId = useId()
  const isNarrow = narrow ?? mode !== 'register'
  const title = heading ?? (mode === 'register' ? 'Đăng ký' : 'Chào mừng trở lại')

  return (
    <Shell theme="light" className="auth-shell">
      <div className="auth-stage">
        <header className="auth-top">
          <Logo />
          <Link className="auth-home" to="/"><ArrowLeft size={16} aria-hidden="true" /> Về trang chủ</Link>
        </header>
        <main className="auth-layout">
          <section className="auth-content" data-mode={mode === 'register' ? 'register' : 'login'} data-narrow={isNarrow || undefined} aria-labelledby={titleId}>
            <nav className="auth-modes" aria-label="Đăng ký và đăng nhập">
              {mode === 'register' ? <span aria-current="page">Đăng ký</span> : <Link to="/register">Đăng ký</Link>}
              {mode === 'login' ? <span aria-current="page">Đăng nhập</span> : <Link to="/login">Đăng nhập</Link>}
            </nav>
            <h1 className="auth-heading rd-h2" id={titleId}>{title}</h1>
            {children}
          </section>
          <div className="auth-aside">
            <strong className="auth-title">Nuôi cua trong hộp</strong>
            <figure className="auth-photo">
              <img src="/landing/cua-bien-small.webp" alt="" width={800} height={450} fetchPriority="high" />
            </figure>
            <div className="auth-caption">
              <span>Hệ thống lọc nước tuần hoàn (RAS)</span>
              {mode !== 'register' && (
                <ul>
                  <li>Theo dõi nhật ký nuôi theo từng lô</li>
                  <li>Xem chi phí và kết quả quyết toán của lô</li>
                </ul>
              )}
            </div>
            {note && <p className="auth-note" aria-live="polite">{note}</p>}
          </div>
        </main>
      </div>
      <SiteFooter />
    </Shell>
  )
}
