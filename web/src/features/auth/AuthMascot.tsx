import { useEffect, useRef } from 'react'
import AuthCrabArt, { CRAB_IMAGE } from './AuthCrabArt'

type AuthMode = 'login' | 'register'

const GREETING: Record<AuthMode, string> = {
  login: 'Chào bạn! Đăng nhập nhé',
  register: 'Cùng tham gia CrabShare nhé!',
}

/**
 * Cua đi trên dòng chữ ở trang đăng nhập và nghiêng theo con trỏ ở trang đăng ký.
 */
export default function AuthMascot({ mode, speech }: { mode: AuthMode; speech?: string }) {
  const rootRef = useRef<HTMLDivElement>(null)
  const text = speech ?? GREETING[mode]

  useEffect(() => {
    const el = rootRef.current
    if (!el || mode === 'login') return
    const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)')
    const canHover = window.matchMedia('(hover: hover) and (pointer: fine)')
    if (reducedMotion.matches || !canHover.matches) return

    let targetX = 0
    let targetY = 0
    let currentX = 0
    let currentY = 0
    let frameId = 0

    const tick = () => {
      currentX += (targetX - currentX) * 0.12
      currentY += (targetY - currentY) * 0.12
      el.style.setProperty('--mx', currentX.toFixed(4))
      el.style.setProperty('--my', currentY.toFixed(4))

      if (Math.abs(targetX - currentX) > 0.001 || Math.abs(targetY - currentY) > 0.001) {
        frameId = window.requestAnimationFrame(tick)
      } else {
        frameId = 0
      }
    }

    const schedule = () => {
      if (!frameId) frameId = window.requestAnimationFrame(tick)
    }

    const onPointerMove = (event: PointerEvent) => {
      const rect = el.getBoundingClientRect()
      const cx = rect.left + rect.width / 2
      const cy = rect.top + rect.height / 2
      const maxDistX = Math.max(window.innerWidth * 0.45, 280)
      const maxDistY = Math.max(window.innerHeight * 0.45, 240)
      targetX = Math.max(-1, Math.min(1, (event.clientX - cx) / maxDistX))
      targetY = Math.max(-1, Math.min(1, (event.clientY - cy) / maxDistY))
      schedule()
    }

    const onReset = () => {
      targetX = 0
      targetY = 0
      schedule()
    }

    window.addEventListener('pointermove', onPointerMove, { passive: true })
    document.addEventListener('mouseleave', onReset)
    window.addEventListener('blur', onReset)

    return () => {
      window.removeEventListener('pointermove', onPointerMove)
      document.removeEventListener('mouseleave', onReset)
      window.removeEventListener('blur', onReset)
      if (frameId) window.cancelAnimationFrame(frameId)
      el.style.setProperty('--mx', '0')
      el.style.setProperty('--my', '0')
    }
  }, [mode])

  return (
    <div ref={rootRef} className={`auth-mascot auth-mascot--${mode}`}>
      {mode === 'register' && (
        <>
          <div className="auth-mascot__halo" aria-hidden="true" />
          <div className="auth-mascot__shadow" aria-hidden="true" />
        </>
      )}
      <div className="auth-mascot__stage">
        <div className="auth-mascot__figure" aria-hidden="true">
          {mode === 'login' ? <AuthCrabArt /> : (
            <img
              className="auth-mascot__art"
              src={CRAB_IMAGE}
              width={640}
              height={498}
              alt=""
              decoding="async"
              fetchPriority="high"
              draggable={false}
            />
          )}
        </div>
        <div
          className="auth-mascot__bubble"
          key={mode}
          aria-live={mode === 'register' ? 'polite' : undefined}
          aria-hidden={mode === 'login' ? true : undefined}
        >
          <span key={text} className="auth-mascot__text">{text}</span>
        </div>
      </div>
    </div>
  )
}
