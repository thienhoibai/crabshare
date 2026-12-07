import { useId, useLayoutEffect, useRef, type ReactNode } from 'react'
import { ArrowLeft } from '../../shared/ui/icons'
import { Link } from 'react-router'
import { SiteFooter } from '../../shared/layout/SiteShell'
import { Logo, Shell } from '../../shared/ui/kit/kit'
import AuthMascot from './AuthMascot'
import './auth.css'

export default function AuthLayout({ mode, heading, mascotSpeech, children }: { mode: 'register' | 'login' | 'recover'; heading?: string; mascotSpeech?: string; children: ReactNode }) {
  const titleId = useId()
  const captionTitleRef = useRef<HTMLElement>(null)
  const registering = mode === 'register'
  const layoutMode = registering ? 'register' : 'login'
  const title = heading ?? (registering ? 'Đăng ký' : 'Chào mừng trở lại')

  useLayoutEffect(() => {
    const heading = captionTitleRef.current
    const track = heading?.parentElement
    const page = heading?.closest('.auth-shell--login')
    if (registering || !heading || !track || !page) return

    const text = document.createRange()
    text.selectNodeContents(heading)
    const updateTrack = () => {
      const firstLine = text.getClientRects().item(0)
      if (firstLine) track.style.setProperty('--auth-crab-line-width', `${firstLine.width}px`)

      const pageBounds = page.getBoundingClientRect()
      const headingTop = heading.getBoundingClientRect().top
      track.style.setProperty('--auth-crab-drop-entry', `${pageBounds.top - headingTop}px`)
      track.style.setProperty('--auth-crab-drop-exit', `${pageBounds.bottom - headingTop}px`)
    }

    updateTrack()
    const observer = new ResizeObserver(updateTrack)
    observer.observe(track)
    observer.observe(page)
    document.fonts.addEventListener('loadingdone', updateTrack)
    return () => {
      observer.disconnect()
      document.fonts.removeEventListener('loadingdone', updateTrack)
    }
  }, [registering])

  return (
    <Shell theme="dark" className={registering ? 'auth-shell' : 'auth-shell auth-shell--login'}>
      <div className="auth-stage">
        <div className="auth-backdrop" aria-hidden="true">
          <img src="/minhbach/crab-ras.webp" width={1122} height={1402} alt="" fetchPriority="high" />
        </div>
        <header className="auth-top">
          <Logo />
          <Link className="auth-home" to="/"><ArrowLeft size={16} aria-hidden="true" /> Về trang chủ</Link>
        </header>
        <main className="auth-layout">
          <section className="auth-content" data-mode={layoutMode} aria-labelledby={titleId}>
            <nav className="auth-modes" aria-label="Đăng ký và đăng nhập">
              {mode === 'register' ? <span aria-current="page">Đăng ký</span> : <Link to="/dang-ky">Đăng ký</Link>}
              {mode === 'login' ? <span aria-current="page">Đăng nhập</span> : <Link to="/dang-nhap">Đăng nhập</Link>}
            </nav>
            <h1 className="auth-heading rd-h2" id={titleId}>{title}</h1>
            {children}
          </section>
          <div className="auth-aside" data-mode={layoutMode}>
            {registering && <AuthMascot mode="register" speech={mascotSpeech} />}
            <div className="auth-caption">
              <div className="auth-caption__title">
                {!registering && <AuthMascot mode="login" />}
                <strong ref={captionTitleRef}>Nuôi cua trong hộp</strong>
              </div>
              <span>Hệ thống lọc nước tuần hoàn (RAS)</span>
              {!registering && (
                <ul>
                  <li>Theo dõi nhật ký nuôi theo từng lô</li>
                  <li>Xem chi phí và kết quả quyết toán của lô</li>
                </ul>
              )}
            </div>
          </div>
        </main>
      </div>
      <SiteFooter />
    </Shell>
  )
}
