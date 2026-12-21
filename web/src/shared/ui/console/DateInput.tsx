/* Ô chọn ngày định dạng dd/mm/yyyy kèm lịch tiếng Việt. Giá trị trao đổi vẫn là ISO YYYY-MM-DD. */
import { useEffect, useRef, useState } from 'react'
import * as Popover from '@radix-ui/react-popover'
import { Calendar, ChevronLeft, ChevronRight } from '../icons'

const WEEKDAYS = ['T2', 'T3', 'T4', 'T5', 'T6', 'T7', 'CN']
const MONTHS = [
  'Tháng 1', 'Tháng 2', 'Tháng 3', 'Tháng 4', 'Tháng 5', 'Tháng 6',
  'Tháng 7', 'Tháng 8', 'Tháng 9', 'Tháng 10', 'Tháng 11', 'Tháng 12',
]

function pad(n: number) {
  return String(n).padStart(2, '0')
}

export function isoToDmy(iso: string): string {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (!m) return ''
  return `${m[3]}/${m[2]}/${m[1]}`
}

function parseIso(iso: string): { y: number; m: number; d: number } | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(iso)
  if (!match) return null
  const y = Number(match[1])
  const m = Number(match[2])
  const d = Number(match[3])
  const dt = new Date(y, m - 1, d)
  if (dt.getFullYear() !== y || dt.getMonth() !== m - 1 || dt.getDate() !== d) return null
  return { y, m, d }
}

function parseDmy(text: string): string | null {
  const match = /^(\d{2})\/(\d{2})\/(\d{4})$/.exec(text.trim())
  if (!match) return null
  const d = Number(match[1])
  const m = Number(match[2])
  const y = Number(match[3])
  if (y < 1900 || y > 2100 || m < 1 || m > 12 || d < 1 || d > 31) return null
  const dt = new Date(y, m - 1, d)
  if (dt.getFullYear() !== y || dt.getMonth() !== m - 1 || dt.getDate() !== d) return null
  return `${y}-${pad(m)}-${pad(d)}`
}

function todayVnIso(): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date())
}

function formatTyping(raw: string): string {
  const digits = raw.replace(/\D/g, '').slice(0, 8)
  if (digits.length <= 2) return digits
  if (digits.length <= 4) return `${digits.slice(0, 2)}/${digits.slice(2)}`
  return `${digits.slice(0, 2)}/${digits.slice(2, 4)}/${digits.slice(4)}`
}

function buildCalendarDays(year: number, monthIndex: number) {
  const first = new Date(year, monthIndex, 1)
  // Thứ 2 = 0 … Chủ nhật = 6
  const startOffset = (first.getDay() + 6) % 7
  const daysInMonth = new Date(year, monthIndex + 1, 0).getDate()
  const prevMonthDays = new Date(year, monthIndex, 0).getDate()
  const cells: { iso: string; day: number; outside: boolean }[] = []

  for (let i = startOffset - 1; i >= 0; i--) {
    const d = prevMonthDays - i
    const dt = new Date(year, monthIndex - 1, d)
    cells.push({
      iso: `${dt.getFullYear()}-${pad(dt.getMonth() + 1)}-${pad(dt.getDate())}`,
      day: d,
      outside: true,
    })
  }
  for (let d = 1; d <= daysInMonth; d++) {
    cells.push({
      iso: `${year}-${pad(monthIndex + 1)}-${pad(d)}`,
      day: d,
      outside: false,
    })
  }
  const trailing = cells.length <= 35 ? 35 - cells.length : 42 - cells.length
  for (let d = 1; d <= trailing; d++) {
    const dt = new Date(year, monthIndex + 1, d)
    cells.push({
      iso: `${dt.getFullYear()}-${pad(dt.getMonth() + 1)}-${pad(dt.getDate())}`,
      day: d,
      outside: true,
    })
  }
  return cells
}

export function DateInput({
  value,
  onChange,
  min,
  max,
  placeholder = 'dd/mm/yyyy',
  sm,
  disabled,
  id,
  className = '',
  'aria-label': ariaLabel,
  'aria-invalid': ariaInvalid,
  'aria-describedby': ariaDescribedBy,
}: {
  value: string
  onChange: (iso: string) => void
  min?: string
  max?: string
  placeholder?: string
  sm?: boolean
  disabled?: boolean
  id?: string
  className?: string
  'aria-label'?: string
  'aria-invalid'?: boolean
  'aria-describedby'?: string
}) {
  const rootRef = useRef<HTMLDivElement>(null)
  const [text, setText] = useState(() => isoToDmy(value))
  const [open, setOpen] = useState(false)
  const [portalContainer, setPortalContainer] = useState<HTMLElement | undefined>(undefined)
  const today = todayVnIso()

  const initialAnchor = parseIso(value) ?? parseIso(min ?? '') ?? parseIso(today)!
  const [viewYear, setViewYear] = useState(initialAnchor.y)
  const [viewMonth, setViewMonth] = useState(initialAnchor.m - 1)

  useEffect(() => {
    if (!value || parseIso(value)) {
      setText(isoToDmy(value))
    }
    const parsed = parseIso(value)
    if (parsed) {
      setViewYear(parsed.y)
      setViewMonth(parsed.m - 1)
    }
  }, [value])

  const minYm = parseIso(min ?? '')
  const maxYm = parseIso(max ?? '')
  const canPrevMonth = !minYm || viewYear > minYm.y || (viewYear === minYm.y && viewMonth > minYm.m - 1)
  const canNextMonth = !maxYm || viewYear < maxYm.y || (viewYear === maxYm.y && viewMonth < maxYm.m - 1)

  const isDisabledDay = (iso: string) => (min ? iso < min : false) || (max ? iso > max : false)

  const selectDay = (iso: string) => {
    if (isDisabledDay(iso)) return
    onChange(iso)
    setText(isoToDmy(iso))
    setOpen(false)
  }

  const shiftMonth = (delta: number) => {
    if ((delta < 0 && !canPrevMonth) || (delta > 0 && !canNextMonth)) return
    const dt = new Date(viewYear, viewMonth + delta, 1)
    setViewYear(dt.getFullYear())
    setViewMonth(dt.getMonth())
  }

  const handleOpenChange = (nextOpen: boolean) => {
    if (nextOpen) {
      if (disabled) return
      const anchor = parseIso(value) ?? parseIso(min ?? '') ?? parseIso(today)!
      setViewYear(anchor.y)
      setViewMonth(anchor.m - 1)
      const dialogHost = rootRef.current?.closest('[role="dialog"]') as HTMLElement | null
      setPortalContainer(dialogHost ?? undefined)
    }
    setOpen(nextOpen)
  }

  const cells = buildCalendarDays(viewYear, viewMonth)
  const todayAllowed = !isDisabledDay(today)

  return (
    <Popover.Root open={open} onOpenChange={handleOpenChange}>
      <Popover.Anchor asChild>
        <div ref={rootRef} className={`op-date ${className}`}>
          <input
            id={id}
            type="text"
            inputMode="numeric"
            autoComplete="off"
            disabled={disabled}
            aria-label={ariaLabel}
            aria-invalid={ariaInvalid}
            aria-describedby={ariaDescribedBy}
            placeholder={placeholder}
            className={`op-input op-date__input ${sm ? 'op-input--sm' : ''}`}
            value={text}
            onChange={(e) => {
              const next = formatTyping(e.target.value)
              setText(next)
              if (!next) {
                onChange('')
                return
              }
              const parsed = parseDmy(next)
              if (parsed) {
                onChange(parsed)
              } else if (next.length === 10) {
                onChange(next)
              }
            }}
            onBlur={() => {
              if (!text.trim()) {
                onChange('')
                return
              }
              const parsed = parseDmy(text)
              if (parsed) {
                onChange(parsed)
                setText(isoToDmy(parsed))
              } else {
                onChange(text.trim())
              }
            }}
          />
          <Popover.Trigger asChild>
            <button
              type="button"
              className="op-date__trigger"
              disabled={disabled}
              aria-label="Mở lịch chọn ngày"
              aria-expanded={open}
            >
              <Calendar size={17} />
            </button>
          </Popover.Trigger>
        </div>
      </Popover.Anchor>

      <Popover.Portal container={portalContainer}>
        <Popover.Content
          className="op-date__pop"
          role="dialog"
          aria-label="Chọn ngày"
          align="start"
          sideOffset={6}
          collisionPadding={12}
        >
          <div className="op-date__head">
            <button
              type="button"
              className="op-date__nav"
              disabled={!canPrevMonth}
              onClick={() => shiftMonth(-1)}
              aria-label="Tháng trước"
            >
              <ChevronLeft size={16} />
            </button>
            <b>{MONTHS[viewMonth]}, {viewYear}</b>
            <button
              type="button"
              className="op-date__nav"
              disabled={!canNextMonth}
              onClick={() => shiftMonth(1)}
              aria-label="Tháng sau"
            >
              <ChevronRight size={16} />
            </button>
          </div>
          <div className="op-date__grid op-date__weekdays" aria-hidden="true">
            {WEEKDAYS.map((w) => <span key={w}>{w}</span>)}
          </div>
          <div className="op-date__grid">
            {cells.map((c) => {
              const dis = isDisabledDay(c.iso)
              const selected = c.iso === value
              const isToday = c.iso === today
              return (
                <button
                  key={c.iso}
                  type="button"
                  disabled={dis}
                  className={[
                    'op-date__day',
                    c.outside ? 'is-out' : '',
                    selected ? 'is-selected' : '',
                    isToday ? 'is-today' : '',
                  ].filter(Boolean).join(' ')}
                  aria-pressed={selected}
                  onClick={() => selectDay(c.iso)}
                >
                  {c.day}
                </button>
              )
            })}
          </div>
          <div className="op-date__foot">
            <button type="button" className="op-date__act" onClick={() => { onChange(''); setText(''); setOpen(false) }}>
              Xoá
            </button>
            <button
              type="button"
              className="op-date__act op-date__act--primary"
              disabled={!todayAllowed}
              onClick={() => selectDay(today)}
            >
              Hôm nay
            </button>
          </div>
        </Popover.Content>
      </Popover.Portal>
    </Popover.Root>
  )
}
