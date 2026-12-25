/* Phần dùng chung của mọi danh sách phân trang: bộ lọc trên thanh địa chỉ, ô tìm kiếm và thanh chuyển trang.
   Máy chủ lọc và cắt trang; trang chỉ gửi q, page, pageSize và bộ lọc riêng. */
import { useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router'
import { ChevronLeft, ChevronRight } from '../icons'
import type { StatusCount } from '../../api/api.gen'
import { DateInput } from './DateInput'
import { Input } from './parts'

const SEARCH_DELAY_MS = 300

/** Bộ lọc và số trang giữ trên thanh địa chỉ: tải lại, gửi đường dẫn cho người khác vẫn đúng danh sách. Đổi bộ lọc thì về trang 1. */
export function useUrlFilters() {
  const [params, setParams] = useSearchParams()
  const get = (key: string) => params.get(key) ?? ''
  const page = Math.max(1, Math.trunc(Number(params.get('page'))) || 1)
  const set = (patch: Record<string, string | number | null>) => {
    // Đọc thẳng thanh địa chỉ: đổi hai bộ lọc sát nhau thì params của lần vẽ trước chưa có bộ lọc vừa đổi.
    const next = new URLSearchParams(window.location.search)
    if (!('page' in patch)) next.delete('page')
    for (const [key, value] of Object.entries(patch)) {
      if (value === null || value === '' || (key === 'page' && value === 1)) next.delete(key)
      else next.set(key, String(value))
    }
    setParams(next, { replace: true })
  }
  return { get, page, set }
}

/** Số dòng ở các trạng thái cho trước, lấy từ `statuses` máy chủ trả kèm (tính trên cả danh sách). Không nêu trạng thái thì đếm tất cả. */
export const countOf = (counts: StatusCount[], ...statuses: string[]) =>
  counts.reduce((n, c) => n + (statuses.length === 0 || statuses.includes(c.status) ? c.count : 0), 0)

/**
 * Ô tìm kiếm của một danh sách, đặt trong op-toolbar. Ngừng gõ 300 ms thì báo từ khoá (đã bỏ khoảng trắng hai đầu), Enter thì báo ngay.
 * `value` là từ khoá đang áp dụng; bên ngoài đổi nó (bỏ lọc, mở đường dẫn khác) thì ô hiện theo.
 */
export function SearchBox({ value, onSearch, label, placeholder }: {
  value: string
  onSearch: (term: string) => void
  /** Tên đọc cho trình đọc màn hình, ví dụ "Tìm Lô". */
  label: string
  placeholder?: string
}) {
  const [draft, setDraft] = useState(value)
  const applied = useRef(value)
  const report = useRef(onSearch)
  useEffect(() => { report.current = onSearch })
  useEffect(() => {
    if (value === applied.current) return
    applied.current = value
    setDraft(value)
  }, [value])

  const search = (text: string) => {
    const term = text.trim()
    if (term === applied.current) return
    applied.current = term
    report.current(term)
  }
  useEffect(() => {
    const timer = window.setTimeout(() => search(draft), SEARCH_DELAY_MS)
    return () => window.clearTimeout(timer)
  }, [draft])

  return (
    <Input
      className="op-toolbar__grow"
      type="search"
      aria-label={label}
      placeholder={placeholder}
      maxLength={100}
      value={draft}
      onChange={(e) => setDraft(e.target.value)}
      onKeyDown={(e) => {
        if (e.key !== 'Enter') return
        e.preventDefault()
        search(draft)
      }}
    />
  )
}

const isDay = (text: string) => text === '' || /^\d{4}-\d{2}-\d{2}$/.test(text)

/**
 * Khoảng ngày của một danh sách (tính cả hai đầu, giờ Việt Nam), đặt trong op-toolbar. `label` nói đang lọc theo ngày nào, ví dụ "Ngày gửi".
 * Ngày sai hoặc khoảng ngược thì báo lỗi tại chỗ và giữ nguyên bộ lọc đang áp dụng.
 */
export function DateRange({ label, from, to, onChange }: {
  label: string
  from: string
  to: string
  onChange: (range: { from: string; to: string }) => void
}) {
  const [draft, setDraft] = useState({ from, to })
  useEffect(() => setDraft({ from, to }), [from, to])

  const problem = (range: typeof draft) =>
    !isDay(range.from) || !isDay(range.to) ? 'Ngày không đúng, nhập dạng ngày/tháng/năm'
      : range.from && range.to && range.from > range.to ? 'Từ ngày phải trước hoặc trùng đến ngày'
        : null
  const change = (patch: Partial<typeof draft>) => {
    const next = { ...draft, ...patch }
    setDraft(next)
    if (!problem(next) && (next.from !== from || next.to !== to)) onChange(next)
  }
  const error = problem(draft)

  return (
    <div className="op-dates" role="group" aria-label={label}>
      <span>{label}</span>
      <DateInput aria-label="Từ ngày" placeholder="Từ ngày" value={draft.from} aria-invalid={!!error} onChange={(day) => change({ from: day })} />
      <DateInput aria-label="Đến ngày" placeholder="Đến ngày" value={draft.to} aria-invalid={!!error} onChange={(day) => change({ to: day })} />
      {error && <small className="op-field__error" role="alert">{error}</small>}
    </div>
  )
}

/** Thanh chuyển trang theo PagedResult của backend (page bắt đầu từ 1). Có `unit` thì ghi khoảng dòng đang xem: "1–20 trong 45 Lô". */
export function Pager({ page, pageSize, total, unit, onChange }: { page: number; pageSize: number; total: number; unit?: string; onChange: (page: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize))
  if (total <= pageSize && page <= 1) return null
  const count = new Intl.NumberFormat('vi-VN').format(total)
  return (
    <nav className="op-pager" aria-label="Chuyển trang">
      <span>{unit ? `${Math.min((page - 1) * pageSize + 1, total)}–${Math.min(page * pageSize, total)} trong ${count} ${unit}` : `Trang ${page} / ${pages} · ${count} dòng`}</span>
      <div>
        <button type="button" className="rd-iconbtn" aria-label="Trang trước" disabled={page <= 1} onClick={() => onChange(page - 1)}><ChevronLeft size={18} /></button>
        {unit && `Trang ${page}`}
        <button type="button" className="rd-iconbtn" aria-label="Trang sau" disabled={page >= pages} onClick={() => onChange(page + 1)}><ChevronRight size={18} /></button>
      </div>
    </nav>
  )
}
