import { useEffect, useId, useRef, useState, type ButtonHTMLAttributes, type CSSProperties, type KeyboardEvent as ReactKeyboardEvent, type ReactNode } from 'react'
import * as Dialog from '@radix-ui/react-dialog'
import { AlertTriangle, CheckCircle2, ChevronRight, Info, X } from '../icons'
import { IMG, small } from '../kit/images'
import type { Tone } from './status'
import './console.css'
import './console-v15.css'

/** Ảnh minh hoạ theo loại cua (chuỗi tiếng Việt hoặc mã crab_type). */
export function crabImg(type: string, w = 240) {
  const t = type.toLowerCase()
  const src = t.includes('gạch') || t.includes('roe') ? IMG.gach
    : t.includes('lột') || t.includes('soft') ? IMG.hop
      : t.includes('cốm') ? IMG.com
        : IMG.thit
  return small(src, w)
}

export type { Tone }

/** Màu chấm theo tone, dùng cho style inline (--tone). */
export const toneVar: Record<Tone, string> = {
  ok: 'var(--ok)',
  warn: 'var(--warn)',
  info: 'var(--info)',
  mute: 'var(--faint)',
  gold: 'var(--accent)',
  danger: 'var(--danger)',
}

export function OpHeading({
  eyebrow,
  title,
  description,
  action,
  crumb,
}: {
  eyebrow?: ReactNode
  title: ReactNode
  description?: ReactNode
  action?: ReactNode
  crumb?: ReactNode
}) {
  return (
    <header className="op-heading">
      <div>
        {crumb}
        {eyebrow && <p className="op-heading__context">{eyebrow}</p>}
        <h1 className="rd-h2">{title}</h1>
        {description && <p className="rd-muted">{description}</p>}
      </div>
      {action && <div className="op-actions">{action}</div>}
    </header>
  )
}

/**
 * Thẻ nội dung. Để trang gọn, `subtitle` là lời giải thích xem khi cần: nó nằm sau nút (i) cạnh tiêu đề, bấm mới hiện.
 * Câu nào người dùng bắt buộc phải thấy ngay thì truyền `lead` (một câu ngắn, dùng rất ít).
 */
export function OpPanel({
  title,
  titleMark,
  titleExtra,
  subtitle,
  lead,
  action,
  children,
  accent = false,
  dark = false,
  className = '',
  region,
}: {
  title?: string
  /** Số liệu chính làm nổi ngay trong tiêu đề, ví dụ số con khách đặt. */
  titleMark?: ReactNode
  /** Nội dung phụ ngay cạnh tiêu đề (ví dụ nút (i) giải thích). */
  titleExtra?: ReactNode
  subtitle?: string
  lead?: ReactNode
  action?: ReactNode
  children: ReactNode
  accent?: boolean
  dark?: boolean
  className?: string
  /** Tên vùng cho trình đọc màn hình, dùng cho khối cần tìm tới nhanh. */
  region?: string
}) {
  const [help, setHelp] = useState(false)
  return (
    <section aria-label={region} className={`op-panel ${accent ? 'op-panel--accent' : ''} ${dark ? 'op-panel--dark' : ''} ${className}`}>
      {(title || action) && (
        <div className="op-panel__head">
          <div>
            {title && (
              <h2 className="rd-h3 op-panel__title">
                {title}
                {titleMark && <mark className="op-panel__mark">{titleMark}</mark>}
                {titleExtra}
                {subtitle && (
                  <button type="button" className={`op-help ${help ? 'is-on' : ''}`} aria-expanded={help} aria-label={`Giải thích: ${title}`} onClick={() => setHelp(!help)}>
                    <Info size={15} />
                  </button>
                )}
              </h2>
            )}
            {lead && <p>{lead}</p>}
            {subtitle && (help || !title) && <p className="op-panel__help">{subtitle}</p>}
          </div>
          {action}
        </div>
      )}
      {children}
    </section>
  )
}

/** Phần gấp lại "Xem thêm": chi tiết phụ, lịch sử, số liệu ít khi cần. Mặc định đóng. */
/** Nút (i) nhỏ: rê chuột, chạm hoặc chuyển phím tới thì hiện lời giải thích. */
export function InfoTip({
  label,
  text,
  align = 'center',
}: {
  label: string
  text: ReactNode
  align?: 'center' | 'start' | 'end'
}) {
  const [open, setOpen] = useState(false)
  const tipId = useId()
  return (
    <span
      className={`bf-info${align === 'start' ? ' bf-info--start' : align === 'end' ? ' bf-info--end' : ''}${open ? ' is-open' : ''}`}
      onMouseLeave={() => setOpen(false)}
    >
      <button
        type="button"
        className="op-help bf-info__btn"
        aria-label={label}
        aria-expanded={open}
        aria-describedby={tipId}
        onClick={(e) => {
          e.preventDefault()
          e.stopPropagation()
          setOpen((v) => !v)
        }}
      >
        <Info size={14} />
      </button>
      <span id={tipId} role="tooltip" className="bf-info__tip">{text}</span>
    </span>
  )
}

export function OpMore({ label = 'Xem thêm', children, defaultOpen = false, count }: { label?: string; children: ReactNode; defaultOpen?: boolean; count?: number }) {
  return (
    <details className="op-more" open={defaultOpen}>
      <summary><ChevronRight size={16} />{label}{count ? <i>{count}</i> : null}</summary>
      <div className="op-more__body">{children}</div>
    </details>
  )
}

export function OpBadge({ children, tone = 'mute' }: { children: ReactNode; tone?: Tone }) {
  return <span className={`op-badge op-badge--${tone}`}><i />{children}</span>
}

export function OpBack({ href, children }: { href: string; children: ReactNode }) {
  return <a className="op-back" href={href}>{children}</a>
}

export function OpNote({ children, tone = '', className = '' }: { children: ReactNode; tone?: '' | 'danger' | 'warn' | 'info' | 'ok'; className?: string }) {
  const isWarn = tone === 'warn' || /\bwarn\b/.test(className)
  const Icon = tone === 'danger' || isWarn ? AlertTriangle : tone === 'ok' ? CheckCircle2 : Info
  return (
    <div className={`op-note ${tone} ${className}`.trim()}>
      <Icon size={18} />
      <div>{children}</div>
    </div>
  )
}

const BTN: Record<string, string> = {
  primary: 'rd-btn--primary',
  ink: 'rd-btn--dark',
  selected: 'op-btn--selected',
  ghost: 'rd-btn--ghost',
  outline: 'rd-btn--ghost',
  danger: 'op-btn--danger',
}

export function OpBtn({
  variant = 'primary',
  full,
  sm,
  className = '',
  ...props
}: ButtonHTMLAttributes<HTMLButtonElement> & { variant?: 'primary' | 'ink' | 'selected' | 'ghost' | 'outline' | 'danger'; full?: boolean; sm?: boolean }) {
  return (
    <button
      className={`rd-btn ${BTN[variant]} ${full ? 'rd-btn--block' : ''} ${sm ? 'rd-btn--sm' : ''} ${className}`}
      {...props}
    />
  )
}

/** Thẻ số liệu lớn nền tối. */
export function OpStat({ label, value, unit, sub, children, className = '' }: {
  label: string
  value: ReactNode
  unit?: string
  sub?: ReactNode
  children?: ReactNode
  className?: string
}) {
  return (
    <section className={`op-hero ${className}`}>
      <small>{label}</small>
      <b>{value}{unit && <em>{unit}</em>}</b>
      {sub && <p className="op-hero__sub">{sub}</p>}
      {children}
    </section>
  )
}

/** Thanh chia phần + chú thích bên trong OpStat. */
export function OpSplit({ parts }: { parts: { label: string; value: number; display: string; tone: string }[] }) {
  const shown = parts.filter((p) => p.value > 0)
  return (
    <>
      <span className="op-hero__split">{shown.map((p) => <i key={p.label} style={{ flex: p.value, background: p.tone }} title={p.label} />)}</span>
      <ul className="op-hero__legend">{shown.map((p) => <li key={p.label}><i style={{ background: p.tone }} />{p.label}<b>{p.display}</b></li>)}</ul>
    </>
  )
}

export type Fact = { label: string; value: ReactNode; labelExtra?: ReactNode; tone?: 'ok' | 'danger' | 'warn' | 'info' }

export function OpFacts({ items }: { items: Fact[] }) {
  return (
    <dl className="op-facts">
      {items.map((f) => (
        <div key={f.label} className={f.tone ? `is-${f.tone}` : ''}>
          <dt>{f.labelExtra ? <><span>{f.label}</span>{f.labelExtra}</> : f.label}</dt>
          <dd>{f.value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Một hàng danh sách: ảnh/icon · tên · phần giữa · phần cuối · mũi tên. */
export function OpRow({ href, onClick, media, title, sub, mid, end }: {
  href?: string
  onClick?: () => void
  media: ReactNode
  title: ReactNode
  sub?: ReactNode
  mid?: ReactNode
  end?: ReactNode
}) {
  const body = (
    <>
      <span className="op-row__media">{typeof media === 'string' ? <img src={media} alt="" loading="lazy" /> : media}</span>
      <span className="op-row__name"><b>{title}</b>{sub && <small>{sub}</small>}</span>
      <span className="op-row__mid">{mid}</span>
      <span className="op-row__end">{end}</span>
      <ChevronRight size={18} />
    </>
  )
  return href
    ? <a className="op-row" href={href}>{body}</a>
    : <button type="button" className="op-row" onClick={onClick}>{body}</button>
}

export type Todo = { title: string; sub: string; href: string; tone?: Tone }

export function OpTodo({ items }: { items: Todo[] }) {
  return (
    <div className="op-todo">
      {items.map((t) => (
        <a key={t.title} href={t.href}>
          <span className="op-dot" style={{ '--tone': toneVar[t.tone ?? 'gold'] } as CSSProperties} />
          <span><b>{t.title}</b><small>{t.sub}</small></span>
          <ChevronRight size={18} />
        </a>
      ))}
    </div>
  )
}

export function OpAside({ children, className = '' }: { children: ReactNode; className?: string }) {
  return <aside className={`op-aside ${className}`}>{children}</aside>
}

export function OpModal({ title, sub, onClose, closeDisabled = false, children, wide = false }: { title: ReactNode; sub?: ReactNode; onClose: () => void; closeDisabled?: boolean; children: ReactNode; wide?: boolean }) {
  const contentRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const prev = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    return () => { document.body.style.overflow = prev }
  }, [])

  const trapFocus = (e: ReactKeyboardEvent<HTMLDivElement>) => {
    if (e.key !== 'Tab' || !contentRef.current) return
    const focusables = Array.from(
      contentRef.current.querySelectorAll<HTMLElement>(
        'a[href], button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), [tabindex]:not([tabindex="-1"])',
      ),
    ).filter((el) => el.offsetParent !== null || el === document.activeElement)
    if (focusables.length === 0) {
      e.preventDefault()
      return
    }
    const first = focusables[0]
    const last = focusables[focusables.length - 1]
    const active = document.activeElement
    if (e.shiftKey) {
      if (active === first || !contentRef.current.contains(active)) {
        e.preventDefault()
        last.focus()
      }
    } else if (active === last || !contentRef.current.contains(active)) {
      e.preventDefault()
      first.focus()
    }
  }

  return (
    <Dialog.Root open modal={false} onOpenChange={(nextOpen) => { if (!nextOpen && !closeDisabled) onClose() }}>
      <Dialog.Portal>
        <div
          className="op-modal__scrim"
          data-state="open"
          aria-hidden="true"
          onClick={() => { if (!closeDisabled) onClose() }}
        />
        <Dialog.Content
          ref={contentRef}
          className={`op-modal__box ${wide ? 'op-modal__box--wide' : ''}`}
          aria-modal="true"
          {...(!sub ? { 'aria-describedby': undefined } : {})}
          onKeyDown={trapFocus}
          onEscapeKeyDown={(e) => {
            if (closeDisabled || (e.target instanceof Element && e.target.closest('[aria-expanded="true"]'))) {
              e.preventDefault()
            }
          }}
          onPointerDownOutside={(e) => { if (closeDisabled) e.preventDefault() }}
          onInteractOutside={(e) => { if (closeDisabled) e.preventDefault() }}
        >
          <div className="op-modal__head">
            <div>
              <Dialog.Title className="rd-h3">{title}</Dialog.Title>
              {sub ? <Dialog.Description asChild><small>{sub}</small></Dialog.Description> : null}
            </div>
            <button type="button" className="rd-iconbtn" disabled={closeDisabled} onClick={onClose} aria-label="Đóng"><X size={18} /></button>
          </div>
          {children}
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}

export function OpIcon({ children, tone = 'gold', round = false }: { children: ReactNode; tone?: Tone; round?: boolean }) {
  return <span className={`op-icon ${round ? 'op-icon--round' : ''}`} style={{ '--tone': toneVar[tone] } as CSSProperties}>{children}</span>
}

/** Thanh 5 bước vòng đời lô. */
export function OpSteps({ step, total = 5 }: { step: number; total?: number }) {
  return <span className="op-steps" style={{ gridTemplateColumns: `repeat(${total}, 1fr)` }}>{Array.from({ length: total }, (_, i) => <i key={i} className={i < step ? 'is-on' : ''} />)}</span>
}
