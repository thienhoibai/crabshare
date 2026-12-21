/* Menu chọn thả xuống theo ngôn ngữ thiết kế CrabShare (dựng trên Radix Popover giống DateInput). */
import { useEffect, useRef, useState, type KeyboardEvent as ReactKeyboardEvent } from 'react'
import * as Popover from '@radix-ui/react-popover'
import { Check, ChevronDown } from '../icons'

export interface SelectMenuOption {
  value: string
  label: string
  sub?: string
  disabled?: boolean
}

export interface SelectMenuProps {
  value: string
  onChange: (value: string) => void
  options: readonly SelectMenuOption[]
  placeholder?: string
  disabled?: boolean
  id?: string
  sm?: boolean
  className?: string
  'aria-label'?: string
  'aria-invalid'?: boolean
  'aria-describedby'?: string
}

export function SelectMenu({
  value,
  onChange,
  options,
  placeholder = 'Chọn…',
  disabled,
  id,
  sm,
  className = '',
  'aria-label': ariaLabel,
  'aria-invalid': ariaInvalid,
  'aria-describedby': ariaDescribedBy,
}: SelectMenuProps) {
  const triggerRef = useRef<HTMLButtonElement>(null)
  const listRef = useRef<HTMLDivElement>(null)
  const [open, setOpen] = useState(false)
  const [portalContainer, setPortalContainer] = useState<HTMLElement | undefined>(undefined)
  const [activeIndex, setActiveIndex] = useState<number>(-1)

  const selected = options.find((o) => o.value === value)
  const enabledIndexes = options
    .map((o, idx) => (o.disabled ? -1 : idx))
    .filter((idx) => idx >= 0)

  const handleOpenChange = (nextOpen: boolean) => {
    if (nextOpen) {
      if (disabled) return
      const dialogHost = triggerRef.current?.closest('[role="dialog"]') as HTMLElement | null
      setPortalContainer(dialogHost ?? undefined)
      const selectedIdx = options.findIndex((o) => o.value === value && !o.disabled)
      setActiveIndex(selectedIdx >= 0 ? selectedIdx : (enabledIndexes[0] ?? -1))
    }
    setOpen(nextOpen)
  }

  useEffect(() => {
    if (!open || activeIndex < 0) return
    const optEl = listRef.current?.querySelector<HTMLButtonElement>(`[data-opt-index="${activeIndex}"]`)
    optEl?.scrollIntoView({ block: 'nearest' })
  }, [open, activeIndex])

  const commit = (idx: number) => {
    const opt = options[idx]
    if (!opt || opt.disabled) return
    onChange(opt.value)
    setOpen(false)
    triggerRef.current?.focus()
  }

  const moveActive = (delta: 1 | -1) => {
    if (!enabledIndexes.length) return
    const pos = enabledIndexes.indexOf(activeIndex)
    if (pos < 0) {
      setActiveIndex(delta === 1 ? enabledIndexes[0] : enabledIndexes[enabledIndexes.length - 1])
      return
    }
    const nextPos = (pos + delta + enabledIndexes.length) % enabledIndexes.length
    setActiveIndex(enabledIndexes[nextPos])
  }

  const handleKeyDown = (e: ReactKeyboardEvent<HTMLElement>) => {
    if (!open) {
      if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
        e.preventDefault()
        handleOpenChange(true)
      }
      return
    }
    if (e.key === 'ArrowDown') {
      e.preventDefault()
      moveActive(1)
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      moveActive(-1)
    } else if (e.key === 'Enter' || e.key === ' ') {
      if (activeIndex >= 0) {
        e.preventDefault()
        commit(activeIndex)
      }
    } else if (e.key === 'Escape') {
      e.preventDefault()
      setOpen(false)
      triggerRef.current?.focus()
    }
  }

  return (
    <Popover.Root open={open} onOpenChange={handleOpenChange}>
      <Popover.Trigger asChild>
        <button
          ref={triggerRef}
          id={id}
          type="button"
          role="combobox"
          disabled={disabled}
          aria-expanded={open}
          aria-haspopup="listbox"
          aria-label={ariaLabel}
          aria-invalid={ariaInvalid}
          aria-describedby={ariaDescribedBy}
          onKeyDown={handleKeyDown}
          className={`op-select-btn ${sm ? 'op-select-btn--sm' : ''} ${open ? 'is-open' : ''} ${className}`.trim()}
        >
          <span className={`op-select-btn__text ${selected ? '' : 'is-placeholder'}`}>
            {selected ? selected.label : placeholder}
          </span>
          <ChevronDown size={16} className="op-select-btn__chev" />
        </button>
      </Popover.Trigger>

      <Popover.Portal container={portalContainer}>
        <Popover.Content
          className="op-select-pop"
          align="start"
          sideOffset={6}
          collisionPadding={12}
          onKeyDown={handleKeyDown}
        >
          <div
            ref={listRef}
            role="listbox"
            aria-label={ariaLabel}
            className="op-select-list"
          >
            {options.map((opt, idx) => {
              const isSelected = opt.value === value
              const isActive = idx === activeIndex
              return (
                <button
                  key={opt.value}
                  type="button"
                  role="option"
                  data-opt-index={idx}
                  disabled={opt.disabled}
                  aria-selected={isSelected}
                  className={`op-select-opt${isSelected ? ' is-selected' : ''}${isActive ? ' is-active' : ''}`}
                  onMouseEnter={() => {
                    if (!opt.disabled) setActiveIndex(idx)
                  }}
                  onClick={() => commit(idx)}
                >
                  <span className="op-select-opt__body">
                    <b>{opt.label}</b>
                    {opt.sub && <small>{opt.sub}</small>}
                  </span>
                  {isSelected && <Check size={16} weight="bold" className="op-select-opt__check" />}
                </button>
              )
            })}
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  )
}
