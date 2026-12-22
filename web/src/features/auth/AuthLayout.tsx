import { useId, type ReactNode } from 'react'
import { ArrowLeft, NotebookPen, ReceiptText } from '../../shared/ui/icons'
import { Link, useSearchParams } from 'react-router'
import { SiteFooter } from '../../shared/layout/SiteShell'
import { Logo, Shell } from '../../shared/ui/kit/kit'
import './auth.css'

/** Các bước của vai trò đang đăng ký, hiện ở cột trái trên màn hình rộng. */
export interface AuthSteps {
  title: string
  items: readonly string[]
}

/** Khung đăng nhập / đăng ký: từ 960px có cột trái (tiêu đề, ảnh, các bước), cột phải là biểu mẫu; hẹp hơn chỉ còn biểu mẫu. */
export default function AuthLayout({
  mode,
  heading,
  lead,
  steps,
  children,
}: {
  mode: 'register' | 'login' | 'recover'
  heading?: string
  lead?: string
  steps?: AuthSteps
  children: ReactNode
}) {
  const titleId = useId()
  const [params] = useSearchParams()
  const next = params.get('next')
  const title = heading ?? (mode === 'register' ? 'Đăng ký' : 'Chào mừng trở lại')
  const withNext = (path: string) => (next ? `${path}?next=${encodeURIComponent(next)}` : path)

  return (
    <Shell theme="light" className="auth-shell">
      <div className="auth-stage">
        <header className="auth-top">
          <Logo />
          <Link className="auth-home" to="/"><ArrowLeft size={16} aria-hidden="true" /> Về trang chủ</Link>
        </header>
        <main className="auth-layout">
          <section className="auth-content" data-narrow={mode !== 'register' || undefined} aria-labelledby={titleId}>
            <nav className="auth-modes" aria-label="Đăng ký và đăng nhập">
              {mode === 'register' ? <span aria-current="page">Đăng ký</span> : <Link to={withNext('/register')}>Đăng ký</Link>}
              {mode === 'login' ? <span aria-current="page">Đăng nhập</span> : <Link to={withNext('/login')}>Đăng nhập</Link>}
            </nav>
            <h1 className="auth-heading rd-h2" id={titleId}>{title}</h1>
            {lead && <p className="auth-sublead">{lead}</p>}
            {children}
          </section>
          <div className="auth-aside">
            <p className="auth-title"><span>Góp vốn. Nuôi cua.</span> <span>Chia từng đồng.</span></p>
            <figure className="auth-photo">
              <img src="/landing/cua-bien-small.webp" alt="" width={800} height={450} fetchPriority="high" />
            </figure>
            {steps ? (
              <div className="auth-steps">
                <p>{steps.title}</p>
                <ol>{steps.items.map((item) => <li key={item}>{item}</li>)}</ol>
              </div>
            ) : (
              <ul className="auth-points">
                <li><NotebookPen size={20} aria-hidden="true" /> Theo dõi nhật ký nuôi theo từng lô</li>
                <li><ReceiptText size={20} aria-hidden="true" /> Xem chi phí và kết quả quyết toán của lô</li>
              </ul>
            )}
          </div>
        </main>
      </div>
      <SiteFooter />
    </Shell>
  )
}
