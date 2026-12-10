/* Khung chuẩn hoá trang Hồ sơ & Bảo mật theo mô hình SaaS/Fintech/B2B:
   - mode="stacked" (Customer, Operator, Admin, QC): banner định danh + thẻ sẵn sàng + điều hướng neo dính bên trái
     và toàn bộ trụ cột hiển thị đồng thời bên phải (không ẩn nút/tiêu đề khi mở trang).
   - mode="tabs" (Investor): banner định danh + thẻ sẵn sàng + 4 tab OpTabs giữ nguyên ?tab= và truy vấn lười. */
import { useEffect, useState, type ReactNode } from 'react'
import { useLocation } from 'react-router'
import { OpTabs, type TabItem } from '../../shared/ui/console'
import type { AppIcon } from '../../shared/ui/icons'
import './profile.css'

export interface ProfilePillar {
  id: string
  label: string
  icon?: AppIcon
  badge?: ReactNode
  content: ReactNode
}

type BaseShellProps = {
  hero: ReactNode
  banner?: ReactNode
  readiness?: ReactNode
}

type StackedShellProps = BaseShellProps & {
  mode: 'stacked'
  pillars: ProfilePillar[]
  railExtra?: ReactNode
  navLabel?: string
}

type TabbedShellProps<T extends string> = BaseShellProps & {
  mode: 'tabs'
  tabs: readonly TabItem<T>[]
  activeTab: T
  onTabChange: (tab: T) => void
  tabsLabel?: string
  children: ReactNode
}

export type ProfileShellProps<T extends string = string> = StackedShellProps | TabbedShellProps<T>

function prefersReducedMotion(): boolean {
  return typeof window !== 'undefined' && window.matchMedia('(prefers-reduced-motion: reduce)').matches
}

function StackedProfileLayout({
  hero,
  banner,
  readiness,
  pillars,
  railExtra,
  navLabel = 'Các mục hồ sơ',
}: StackedShellProps) {
  const { search, hash } = useLocation()
  const [selectedId, setSelectedId] = useState<string>(() => {
    const querySection = new URLSearchParams(search).get('section')
    const hashId = hash.replace(/^#/, '')
    const target = querySection || hashId
    return pillars.some((p) => p.id === target) ? target : (pillars[0]?.id ?? '')
  })

  const pillarKey = pillars.map((p) => p.id).join('|')
  const activeId = pillars.some((p) => p.id === selectedId) ? selectedId : (pillars[0]?.id ?? '')

  useEffect(() => {
    const ids = pillarKey ? pillarKey.split('|') : []
    const querySection = new URLSearchParams(search).get('section')
    const hashId = hash.replace(/^#/, '')
    const target = querySection || hashId
    if (!target || !ids.includes(target)) return
    setSelectedId(target)
    const el = document.getElementById(target)
    if (el) {
      el.scrollIntoView({ behavior: prefersReducedMotion() ? 'auto' : 'smooth', block: 'start' })
    }
  }, [search, hash, pillarKey])

  useEffect(() => {
    const ids = pillarKey ? pillarKey.split('|') : []
    if (typeof IntersectionObserver === 'undefined' || ids.length === 0) return
    const elements = ids
      .map((id) => document.getElementById(id))
      .filter((el): el is HTMLElement => el !== null)
    if (elements.length === 0) return

    const observer = new IntersectionObserver(
      (entries) => {
        const visible = entries
          .filter((entry) => entry.isIntersecting)
          .sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top)
        if (visible[0]?.target.id) {
          setSelectedId(visible[0].target.id)
        }
      },
      { rootMargin: '-18% 0px -62% 0px', threshold: 0 },
    )

    for (const el of elements) observer.observe(el)
    return () => observer.disconnect()
  }, [pillarKey])

  const jumpTo = (id: string) => {
    setSelectedId(id)
    const el = document.getElementById(id)
    if (el) {
      el.scrollIntoView({ behavior: prefersReducedMotion() ? 'auto' : 'smooth', block: 'start' })
    }
  }

  return (
    <div className="op-stack">
      {banner}
      {hero}
      {readiness}
      <div className="pf-shell">
        <aside className="pf-rail">
          <nav className="pf-nav" aria-label={navLabel}>
            <p className="pf-nav__label">{navLabel}</p>
            {pillars.map((pillar) => {
              const Icon = pillar.icon
              const isActive = activeId === pillar.id
              return (
                <button
                  key={pillar.id}
                  type="button"
                  className={`pf-nav__item ${isActive ? 'is-active' : ''}`}
                  aria-current={isActive ? 'location' : undefined}
                  onClick={() => jumpTo(pillar.id)}
                >
                  {Icon && <Icon size={17} weight={isActive ? 'fill' : 'regular'} aria-hidden="true" />}
                  <span>{pillar.label}</span>
                  {pillar.badge !== undefined && pillar.badge !== null && (
                    <span className="pf-nav__badge">{pillar.badge}</span>
                  )}
                </button>
              )
            })}
          </nav>
          {railExtra && <div className="pf-rail__extra">{railExtra}</div>}
        </aside>

        <div className="pf-content">
          {pillars.map((pillar) => (
            <div key={pillar.id} id={pillar.id} className="pf-pillar">
              {pillar.content}
            </div>
          ))}
        </div>
      </div>
    </div>
  )
}

export function ProfileShell<T extends string = string>(props: ProfileShellProps<T>) {
  if (props.mode === 'stacked') {
    return <StackedProfileLayout {...props} />
  }

  return (
    <div className="op-stack">
      {props.banner}
      {props.hero}
      {props.readiness}
      <OpTabs<T>
        items={props.tabs}
        value={props.activeTab}
        onChange={props.onTabChange}
        label={props.tabsLabel}
      />
      <div className="pf-tab-panel">{props.children}</div>
    </div>
  )
}

export default ProfileShell
