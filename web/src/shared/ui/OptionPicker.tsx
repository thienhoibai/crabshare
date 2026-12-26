/* Ô chọn có gõ để tìm (không cần dấu): phường/xã, ngân hàng. Gõ đúng mã hoặc đúng tên rồi rời ô là chọn luôn. */
import { useEffect, useId, useRef, useState, type ReactNode } from 'react'
import { ChevronDown } from './icons'
import { Field, useDismissError } from './console'
import './option-picker.css'

export interface PickerOption {
  value: string
  label: string
  /** Dòng phụ dưới tên, cũng tìm được. */
  detail?: string
}

export function normalizeSearch(text: string) {
  return text.trim().toLowerCase().normalize('NFD').replace(/\p{Diacritic}/gu, '').replaceAll('đ', 'd')
}

function buildSearchMap(text: string): { norm: string; toOrig: number[] } {
  let norm = ''
  const toOrig: number[] = []
  for (let i = 0; i < text.length; i++) {
    const folded = text[i]
      .toLowerCase()
      .normalize('NFD')
      .replace(/\p{Diacritic}/gu, '')
      .replaceAll('đ', 'd')
    for (let k = 0; k < folded.length; k++) {
      norm += folded[k]
      toOrig.push(i)
    }
  }
  return { norm, toOrig }
}

export function highlightMatch(text: string, query: string): ReactNode {
  const q = normalizeSearch(query)
  if (!q) return text
  const { norm, toOrig } = buildSearchMap(text)
  const idx = norm.indexOf(q)
  if (idx < 0) return text
  const start = toOrig[idx]
  const end = toOrig[idx + q.length - 1] + 1
  return (
    <>
      {text.slice(0, start)}
      <strong>{text.slice(start, end)}</strong>
      {text.slice(end)}
    </>
  )
}

export function OptionPicker({ id, name, label, error, hint, disabled, options, selected, placeholder, noun, onChange, onBlur }: {
  id: string
  label: string
  error?: string
  hint?: ReactNode
  disabled?: boolean
  options: readonly PickerOption[]
  selected: string
  placeholder: string
  /** Tên thuộc tính của DTO, để lỗi máy chủ hiện đúng ô này. */
  name?: string
  /** Tên loại đang chọn, viết thường: "phường/xã", "ngân hàng". */
  noun: string
  onChange: (value: string) => void
  onBlur?: () => void
}) {
  const dismissError = useDismissError()
  const listId = useId()
  const input = useRef<HTMLInputElement>(null)
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState<string | null>(null)
  const [active, setActive] = useState(-1)
  const search = normalizeSearch(query ?? '')
  const isExact = (option: PickerOption) => normalizeSearch(option.value) === search || normalizeSearch(option.label) === search
  const exact = search ? options.find(isExact) : undefined
  const found = search ? options.filter((option) => normalizeSearch(`${option.label} ${option.value} ${option.detail ?? ''}`).includes(search)) : options
  const matches = exact ? [exact, ...found.filter((option) => option !== exact)] : found
  const optionId = (index: number) => `${listId}-${index}`
  const described = error || hint ? `${id}-error` : undefined

  useEffect(() => {
    if (open && active >= 0) document.getElementById(`${listId}-${active}`)?.scrollIntoView({ block: 'nearest' })
  }, [open, active, listId])

  function close() {
    setOpen(false)
    setQuery(null)
    setActive(-1)
  }
  function choose(value: string) {
    onChange(value)
    dismissError(name)
    close()
  }
  return <Field name={name} label={label} htmlFor={id} required error={error} hint={hint} descriptionId={`${id}-error`}>
    <div className="option-picker" onBlur={(e) => {
      if (e.currentTarget.contains(e.relatedTarget)) return
      if (exact) choose(exact.value)
      else close()
      onBlur?.()
    }}>
      <input ref={input} id={id} className="op-input" aria-invalid={!!error} aria-describedby={described} role="combobox" autoComplete="off"
        aria-autocomplete="list" aria-expanded={open} aria-controls={open ? listId : undefined}
        aria-activedescendant={open && active >= 0 ? optionId(active) : undefined}
        disabled={disabled} value={query ?? options.find((option) => option.value === selected)?.label ?? selected}
        placeholder={placeholder}
        onFocus={(e) => { e.target.select(); setOpen(true) }} onClick={() => setOpen(true)}
        onChange={(e) => {
          const text = e.target.value
          setQuery(text)
          setActive(-1)
          setOpen(true)
          if (selected) onChange('')
        }}
        onKeyDown={(e) => {
          if (e.nativeEvent.isComposing) return
          if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); e.nativeEvent.stopPropagation(); close() }
          if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault()
            setOpen(true)
            setActive((i) => !matches.length ? -1 : e.key === 'ArrowDown' ? Math.min(i + 1, matches.length - 1) : i < 0 ? matches.length - 1 : Math.max(0, i - 1))
          }
          if (e.key === 'Enter' && open) {
            e.preventDefault()
            const option = matches[active] ?? exact ?? (matches.length === 1 ? matches[0] : undefined)
            if (option) choose(option.value)
          }
        }} />
      <button type="button" className="option-picker__toggle" tabIndex={-1} disabled={disabled} aria-label={`Mở danh sách ${noun}`}
        onMouseDown={(e) => e.preventDefault()} onClick={() => { if (open) close(); else { input.current?.focus(); setOpen(true) } }}>
        <ChevronDown size={18} aria-hidden="true" />
      </button>
      {open && <div className="option-picker__popup">
        <ul id={listId} role="listbox" aria-label={`Danh sách ${noun}`}>
          {matches.map((option, i) => <li key={option.value} id={optionId(i)} role="option" aria-selected={option.value === selected}
            className={active === i ? 'is-active' : ''} onMouseDown={(e) => e.preventDefault()} onClick={() => choose(option.value)}>
            {highlightMatch(option.label, query ?? '')}
            {option.detail && <small>{highlightMatch(option.detail, query ?? '')}</small>}
          </li>)}
        </ul>
        {!matches.length && <p role="status">Không tìm thấy {noun} phù hợp.</p>}
      </div>}
    </div>
  </Field>
}
