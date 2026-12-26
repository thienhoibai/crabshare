/* Thành phần bổ sung cho BR v1.5: form, tab, bảng, trạng thái tải, ảnh chụp, ảnh cần đăng nhập, hộp xác nhận.
   Cùng lớp op-* với ui.tsx. Ví dụ dùng ở cuối README.md cùng thư mục. */
import { createContext, useContext, useEffect, useId, useRef, useState, type AriaAttributes, type InputHTMLAttributes, type ReactNode, type SelectHTMLAttributes, type TextareaHTMLAttributes } from 'react'
import type { UseQueryResult } from '@tanstack/react-query'
import { Camera, Check, ImageOff, Inbox, RefreshCw, Warning } from '../icons'
import { errorMessage } from '../../api/http'
import { useBlobUrl } from '../../api/hooks'
import { formatVnd } from '../../lib/format'
import { Bar } from '../kit/kit'
import { ErrorNote, FormErrors, useFieldError } from './formErrors'
import { label as statusLabel, tone as statusTone, type StatusKind } from './status'
import { OpBadge, OpBtn, OpModal } from './ui'

/* ---------- form ---------- */

/** Ô nhập trong Field đang có lỗi thì tự gắn aria-invalid và trỏ tới câu báo, để trình đọc màn hình đọc được. */
const InvalidField = createContext<string | undefined>(undefined)

function useAria(own: { 'aria-invalid'?: AriaAttributes['aria-invalid']; 'aria-describedby'?: string }): AriaAttributes {
  const errorId = useContext(InvalidField)
  // Trang tự ghi false thì giữ nguyên false, chỉ đổi thành true khi ô đang có lỗi.
  return { 'aria-invalid': own['aria-invalid'] || (errorId ? true : own['aria-invalid']), 'aria-describedby': own['aria-describedby'] ?? errorId }
}

/** Nhãn + ô nhập + gợi ý hoặc lỗi. Bọc quanh Input, Select, TextArea, MoneyInput, OpPhoto.
    Có name (tên thuộc tính của DTO) thì lỗi máy chủ trả cho ô đó hiện ngay ở đây, khi form nằm trong FormErrors hoặc OpConfirm. */
export function Field({ label, hint, name, error: ownError, required, children, htmlFor, descriptionId, className = '' }: {
  label: ReactNode
  hint?: ReactNode
  name?: string
  /** Lỗi do trang tự kiểm tra; được ưu tiên hơn lỗi máy chủ. */
  error?: ReactNode
  required?: boolean
  children: ReactNode
  htmlFor?: string
  descriptionId?: string
  className?: string
}) {
  const box = useRef<HTMLDivElement & HTMLLabelElement>(null)
  const autoId = useId()
  const server = useFieldError(name, box)
  const error = ownError || server.message
  const noteId = descriptionId ?? (error ? autoId : undefined)
  const Wrapper = htmlFor ? 'div' : 'label'
  const title = <>{label}{required && <b className="op-danger" aria-hidden="true">*</b>}</>
  return (
    <Wrapper ref={box} className={`op-field ${error ? 'is-error' : ''} ${className}`} onChange={server.dismiss}>
      {htmlFor ? <label className="op-label" htmlFor={htmlFor}>{title}</label> : <span className="op-label">{title}</span>}
      <InvalidField.Provider value={error ? noteId : undefined}>{children}</InvalidField.Provider>
      {error ? <span id={noteId} className="op-field__error">{error}</span> : hint ? <span id={noteId} className="op-field__hint">{hint}</span> : null}
    </Wrapper>
  )
}

export function Input({ className = '', sm, ...props }: InputHTMLAttributes<HTMLInputElement> & { sm?: boolean }) {
  return <input className={`op-input ${sm ? 'op-input--sm' : ''} ${className}`} {...props} {...useAria(props)} />
}

export function Select({ className = '', sm, children, ...props }: SelectHTMLAttributes<HTMLSelectElement> & { sm?: boolean }) {
  return <select className={`op-select ${sm ? 'op-select--sm' : ''} ${className}`} {...props} {...useAria(props)}>{children}</select>
}

export function TextArea({ className = '', rows = 3, ...props }: TextareaHTMLAttributes<HTMLTextAreaElement>) {
  return <textarea className={`op-textarea ${className}`} rows={rows} {...props} {...useAria(props)} />
}

const digits = (text: string) => text.replace(/\D/g, '')

/** Ô nhập số nguyên có dấu chấm ngăn hàng nghìn và đơn vị ở cuối (mặc định "đ"). value = null khi để trống. */
export function NumberInput({ value, onChange, unit, min, max, className = '', sm, ...props }: Omit<InputHTMLAttributes<HTMLInputElement>, 'value' | 'onChange' | 'min' | 'max'> & {
  value: number | null
  onChange: (value: number | null) => void
  unit?: string
  min?: number
  max?: number
  sm?: boolean
}) {
  const aria = useAria(props)
  const shown = value === null || Number.isNaN(value) ? '' : new Intl.NumberFormat('vi-VN').format(value)
  const input = (
    <input
      className={`op-input ${sm ? 'op-input--sm' : ''} ${className}`}
      inputMode="numeric"
      value={shown}
      onChange={(e) => {
        const raw = digits(e.target.value)
        if (!raw) return onChange(null)
        const n = Number(raw)
        if (min !== undefined && min >= 1 && n === 0) return onChange(null)
        onChange(max !== undefined ? Math.min(n, max) : n)
      }}
      {...props}
      {...aria}
    />
  )
  return unit ? <span className="op-affix">{input}<span>{unit}</span></span> : input
}

/** Ô nhập tiền là số nguyên đồng. */
export function MoneyInput(props: Omit<Parameters<typeof NumberInput>[0], 'unit'>) {
  return <NumberInput unit="đ" {...props} />
}

/** Ô nhập số thập phân (kg, °C, pH). Giữ chuỗi người dùng gõ, trả số qua onChange (null khi trống hoặc chưa hợp lệ). */
export function DecimalInput({ value, onChange, unit, className = '', sm, ...props }: Omit<InputHTMLAttributes<HTMLInputElement>, 'value' | 'onChange'> & {
  value: number | null
  onChange: (value: number | null) => void
  unit?: string
  sm?: boolean
}) {
  const aria = useAria(props)
  const [text, setText] = useState(value === null ? '' : String(value).replace('.', ','))
  useEffect(() => {
    const parsed = text === '' ? null : Number(text.replace(',', '.'))
    if (parsed !== value && !(Number.isNaN(parsed) && value === null)) setText(value === null ? '' : String(value).replace('.', ','))
    // chỉ đồng bộ khi giá trị bên ngoài đổi
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [value])
  const input = (
    <input
      className={`op-input ${sm ? 'op-input--sm' : ''} ${className}`}
      inputMode="decimal"
      value={text}
      onChange={(e) => {
        const next = e.target.value.replace(/[^\d.,-]/g, '')
        setText(next)
        const n = next === '' ? null : Number(next.replace(',', '.'))
        onChange(n === null || Number.isNaN(n) ? null : n)
      }}
      {...props}
      {...aria}
    />
  )
  return unit ? <span className="op-affix">{input}<span>{unit}</span></span> : input
}

/** Nhóm lựa chọn dạng thẻ (một trong nhiều). */
export function RadioCards<T extends string>({ name, value, onChange, onOptionHover, options }: {
  name?: string
  value: T | null
  onChange: (value: T) => void
  onOptionHover?: (value: T | null) => void
  options: { value: T; label: string; hint?: string; disabled?: boolean }[]
}) {
  const auto = useId()
  return (
    <div
      className="op-radio"
      role="radiogroup"
      onPointerLeave={(e) => { if (e.pointerType === 'mouse') onOptionHover?.(null) }}
    >
      {options.map((o) => {
        const checked = value === o.value
        return (
          <label
            key={o.value}
            className={checked ? 'is-checked' : undefined}
            onPointerEnter={(e) => { if (e.pointerType === 'mouse') onOptionHover?.(o.value) }}
            onPointerLeave={(e) => { if (e.pointerType === 'mouse') onOptionHover?.(null) }}
          >
            <input
              type="radio"
              name={name ?? auto}
              checked={checked}
              disabled={o.disabled}
              onChange={() => onChange(o.value)}
              onFocus={() => onOptionHover?.(o.value)}
              onBlur={() => onOptionHover?.(null)}
            />
            <span className="op-radio__mark" aria-hidden="true">
              {checked && <Check size={13} strokeWidth={3} />}
            </span>
            <span className="op-radio__body">
              <b>{o.label}</b>
              {o.hint && <small>{o.hint}</small>}
            </span>
          </label>
        )
      })}
    </div>
  )
}

/** Ô đánh dấu có nhãn. */
export function Checkbox({ checked, onChange, children, ...props }: {
  checked: boolean; onChange: (v: boolean) => void; children: ReactNode
} & Pick<InputHTMLAttributes<HTMLInputElement>, 'name' | 'disabled' | 'required' | 'aria-describedby' | 'aria-invalid'>) {
  return (
    <label className="op-check">
      <input {...props} type="checkbox" checked={checked} onChange={(e) => onChange(e.target.checked)} />
      <span>{children}</span>
    </label>
  )
}

/**
 * Ảnh chụp trong app. Trên điện thoại mở thẳng camera sau; trên máy tính mở hộp chọn tệp ảnh.
 * Các quy tắc BR yêu cầu ảnh chụp tại chỗ (ảnh hộp, ảnh cua chết, ảnh kiểm phẩm) dùng thành phần này.
 */
export function OpPhoto({ value, onChange, label = 'Chụp ảnh', hint, capture = 'environment' }: {
  value: File | null
  onChange: (file: File | null) => void
  label?: string
  hint?: string
  /** Camera mở trên điện thoại: sau (mặc định) hoặc trước (ảnh chân dung khi xác minh danh tính). */
  capture?: 'environment' | 'user'
}) {
  const [preview, setPreview] = useState('')
  useEffect(() => {
    if (!value) return setPreview('')
    const url = URL.createObjectURL(value)
    setPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [value])
  return (
    <span className={`op-photo ${value ? 'has-file' : ''}`}>
      <input type="file" accept="image/*" capture={capture} aria-label={label} onChange={(e) => onChange(e.target.files?.[0] ?? null)} />
      {preview ? (
        <>
          <img src={preview} alt="Ảnh vừa chụp" />
          <span className="op-photo__bar"><span>{value?.name}</span><span>Bấm để chụp lại</span></span>
        </>
      ) : (
        <>
          <Camera size={24} />
          <b>{label}</b>
          {hint && <small>{hint}</small>}
        </>
      )}
    </span>
  )
}

/* ---------- tab ---------- */

export type TabItem<T extends string> = { key: T; label: string; count?: number }

export function OpTabs<T extends string>({ items, value, onChange, label = 'Chuyển mục' }: { items: readonly TabItem<T>[]; value: T; onChange: (key: T) => void; label?: string }) {
  return (
    <div className="op-tabs" role="tablist" aria-label={label}>
      {items.map((t) => (
        <button key={t.key} type="button" role="tab" aria-selected={value === t.key} className={value === t.key ? 'is-on' : ''} onClick={() => onChange(t.key)}>
          {t.label}{t.count ? <i>{t.count}</i> : null}
        </button>
      ))}
    </div>
  )
}

/* ---------- trạng thái tải ---------- */

export type SkeletonVariant = 'panel' | 'card' | 'table' | 'form' | 'hero'

/** Khung xương tải dữ liệu có hiệu ứng shimmer nhẹ trên nền giấy ấm. */
export function OpSkeleton({ variant = 'panel', rows = 3, className = '' }: {
  variant?: SkeletonVariant
  rows?: number
  className?: string
}) {
  const count = Math.max(1, rows)
  if (variant === 'hero') {
    return (
      <div className={`op-skel-box op-skel-box--hero ${className}`} aria-hidden="true">
        <span className="op-skeleton op-skel-line is-sm" />
        <span className="op-skeleton op-skel-line is-hero" />
        <span className="op-skeleton op-skel-line is-md" />
      </div>
    )
  }
  if (variant === 'card') {
    return (
      <div className={`op-skel-box op-skel-box--card ${className}`} aria-hidden="true">
        <span className="op-skeleton op-skel-media" />
        <span className="op-skeleton op-skel-line is-lg" />
        <span className="op-skeleton op-skel-line is-md" />
        <span className="op-skeleton op-skel-line is-sm" />
      </div>
    )
  }
  if (variant === 'table') {
    return (
      <div className={`op-skel-box ${className}`} aria-hidden="true">
        <span className="op-skeleton op-skel-line is-full" />
        {Array.from({ length: count }, (_, i) => (
          <div key={i} className="op-skel-row">
            <span className="op-skeleton op-skel-line is-md" />
            <span className="op-skeleton op-skel-line is-sm" />
            <span className="op-skeleton op-skel-line is-xs" />
          </div>
        ))}
      </div>
    )
  }
  if (variant === 'form') {
    return (
      <div className={`op-skel-box ${className}`} aria-hidden="true">
        {Array.from({ length: count }, (_, i) => (
          <div key={i} className="op-skel-field">
            <span className="op-skeleton op-skel-line is-xs" />
            <span className="op-skeleton op-skel-input" />
          </div>
        ))}
        <span className="op-skeleton op-skel-btn" />
      </div>
    )
  }
  return (
    <div className={`op-skel-box ${className}`} aria-hidden="true">
      <span className="op-skeleton op-skel-line is-md" />
      {Array.from({ length: count }, (_, i) => (
        <span key={i} className={`op-skeleton op-skel-line ${i === count - 1 ? 'is-lg' : 'is-full'}`} />
      ))}
    </div>
  )
}

/** Màn chờ toàn trang dùng cho React Suspense khi tải lười route. */
export function RouteWait({ label = 'Đang tải…' }: { label?: string }) {
  return (
    <div className="cs-route-wait" role="status">
      <div className="cs-route-wait__card">
        <span className="op-spin" aria-hidden="true" />
        <span>{label}</span>
      </div>
    </div>
  )
}

export function OpLoading({ label = 'Đang tải…' }: { label?: string }) {
  return (
    <div className="op-state op-loading" role="status">
      <span className="op-spin" aria-hidden="true" />
      <span>{label}</span>
    </div>
  )
}

export function OpError({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  return (
    <div className="op-state" role="alert">
      <b>Không tải được dữ liệu</b>
      <span>{errorMessage(error)}</span>
      {onRetry && <OpBtn variant="ghost" sm onClick={onRetry}><RefreshCw size={15} /> Thử lại</OpBtn>}
    </div>
  )
}

/** Đang hiện tạm dữ liệu của trang hoặc bộ lọc trước (QueryView đặt). */
const Stale = createContext(false)

/** Trạng thái trống. Dữ liệu cũ trống không nói gì về bộ lọc vừa chọn, nên khi còn chờ máy chủ thì báo đang tải. */
export function OpEmpty({ title, children, icon }: { title: string; children?: ReactNode; icon?: ReactNode }) {
  if (useContext(Stale)) return <OpLoading />
  return (
    <div className="op-empty">
      {icon ?? <Inbox size={30} />}
      <b>{title}</b>
      {children && <span>{children}</span>}
    </div>
  )
}

/**
 * Hiện vòng quay khi đang tải, lỗi kèm nút thử lại, hoặc nội dung khi đã có dữ liệu.
 * Đang chờ trang khác của cùng danh sách thì nội dung cũ mờ đi và không bấm được (op-busy).
 * <QueryView query={batches} empty="Chưa có Lô nào">{(rows) => ...}</QueryView>
 */
export function QueryView<T>({ query, children, empty, emptyHint }: {
  query: UseQueryResult<T>
  children: (data: T) => ReactNode
  /** Tiêu đề khi dữ liệu là mảng rỗng. */
  empty?: string
  emptyHint?: ReactNode
}) {
  if (query.isPending) return <OpLoading />
  if (query.isError) return <OpError error={query.error} onRetry={() => void query.refetch()} />
  if (empty && Array.isArray(query.data) && query.data.length === 0) return <OpEmpty title={empty}>{emptyHint}</OpEmpty>
  return (
    <Stale.Provider value={query.isPlaceholderData}>
      {query.isPlaceholderData && <span className="op-busy" aria-hidden="true" />}{children(query.data)}
    </Stale.Provider>
  )
}

/* ---------- bảng ---------- */

export type Column<T> = {
  key: string
  header: ReactNode
  cell: (row: T, index: number) => ReactNode
  /** Căn phải cho cột số. */
  num?: boolean
  width?: number | string
}

export function OpTable<T>({ columns, rows, rowKey, empty = 'Chưa có dữ liệu', onRowClick, foot }: {
  columns: Column<T>[]
  rows: T[]
  rowKey: (row: T, index: number) => string | number
  empty?: string
  onRowClick?: (row: T) => void
  foot?: ReactNode
}) {
  if (rows.length === 0) return <OpEmpty title={empty} />
  return (
    <div className="op-tablewrap">
      <table className="op-table">
        <thead>
          <tr>{columns.map((c) => <th key={c.key} className={c.num ? 'is-num' : ''} style={c.width ? { width: c.width } : undefined}>{c.header}</th>)}</tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={rowKey(row, i)} onClick={onRowClick ? () => onRowClick(row) : undefined} style={onRowClick ? { cursor: 'pointer' } : undefined}>
              {columns.map((c) => <td key={c.key} className={c.num ? 'is-num' : ''}>{c.cell(row, i)}</td>)}
            </tr>
          ))}
        </tbody>
        {foot && <tfoot>{foot}</tfoot>}
      </table>
    </div>
  )
}

/* ---------- mảnh hiển thị ---------- */

/** Chip trạng thái có nhãn tiếng Việt lấy từ status.ts. */
export function StatusBadge({ kind, value }: { kind: StatusKind; value: string | null | undefined }) {
  if (!value) return null
  return <OpBadge tone={statusTone(kind, value)}>{statusLabel(kind, value)}</OpBadge>
}

/** Số tiền nguyên đồng; null thì hiện gạch. */
export function Money({ value }: { value: number | null | undefined }) {
  return <span className="rd-num">{value === null || value === undefined ? '—' : formatVnd(value)}</span>
}

export type KvItem = { label: string; value: ReactNode }

/** Lưới nhãn và giá trị không viền, cho phần thông tin chung của một hồ sơ. */
export function OpKv({ items }: { items: KvItem[] }) {
  return (
    <dl className="op-kv">
      {items.map((i) => <div key={i.label}><dt>{i.label}</dt><dd>{i.value === null || i.value === undefined || i.value === '' ? '—' : i.value}</dd></div>)}
    </dl>
  )
}

/** Danh sách hai cột nhãn trái, số phải; dòng total in đậm có gạch trên. */
export function OpDl({ items }: { items: (KvItem & { total?: boolean })[] }) {
  return (
    <dl className="op-dl">
      {items.map((i) => (
        <div key={i.label} className="contents">
          <dt className={i.total ? 'is-total' : ''}>{i.label}</dt>
          <dd className={i.total ? 'is-total' : ''}>{i.value}</dd>
        </div>
      ))}
    </dl>
  )
}

/** Thanh tiến độ có nhãn và số ở trên. held: phần đang giữ chỗ, vẽ xanh nối sau value và có một dòng chú thích dưới thanh. */
export function OpMeter({ label, value, max, display, tone, held }: {
  label: string; value: number; max: number; display?: ReactNode; tone?: string; held?: { value: number; text: ReactNode }
}) {
  const heldValue = held && held.value > 0 ? held.value : 0
  return (
    <div className="op-meter">
      <div className="op-meter__top"><span>{label}</span><b>{display ?? `${value} / ${max}`}</b></div>
      <Bar value={value} max={max > 0 ? max : 1} tone={tone} held={heldValue} />
      {heldValue > 0 && <div className="op-meter__held"><i aria-hidden="true" /><span>{held!.text}</span></div>}
    </div>
  )
}

/** Thanh gọi vốn của một Lô: phần cam là vốn đã góp, phần xanh là chỗ đang có người giữ.
    Giống ghế đang giữ ở rạp: chưa chuyển khoản nhưng người khác không góp vào phần đó; hết hạn giữ chỗ thì mở lại. */
export function OpFundingMeter({ label, confirmed, reserved = 0, target }: { label: string; confirmed: number; reserved?: number; target: number }) {
  return (
    <OpMeter label={label} value={confirmed} max={target} display={`${formatVnd(confirmed)} / ${formatVnd(target)}`}
      held={{ value: reserved, text: <>Đang giữ chỗ <b>{formatVnd(reserved)}</b></> }} />
  )
}

export type FlowStep = { title: ReactNode; sub?: ReactNode; state?: 'done' | 'now' | 'bad' | 'todo'; onClick?: () => void }

/** Các bước xếp dọc có chấm trạng thái (điều kiện quyết toán, tiến trình đơn, mốc giải ngân). */
export function OpFlow({ steps }: { steps: FlowStep[] }) {
  return (
    <ol className="op-flow">
      {steps.map((s, i) => {
        const cls = [s.state && s.state !== 'todo' ? `is-${s.state}` : '', s.onClick ? 'is-clickable' : ''].filter(Boolean).join(' ')
        return (
          <li key={i} className={cls} onClick={s.onClick}>
            <span className="op-flow__dot">
              {s.state === 'done'
                ? <><span className="sr-only">✓</span><Check size={14} weight="bold" aria-hidden="true" /></>
                : s.state === 'bad'
                  ? <><span className="sr-only">!</span><Warning size={14} weight="bold" aria-hidden="true" /></>
                  : i + 1}
            </span>
            <div>
              {s.onClick ? (
                <button type="button" className="op-flow__btn" onClick={(e) => { e.stopPropagation(); s.onClick?.() }}>
                  <b>{s.title}</b>
                  {s.sub && <small>{s.sub}</small>}
                </button>
              ) : (
                <><b>{s.title}</b>{s.sub && <small>{s.sub}</small>}</>
              )}
            </div>
          </li>
        )
      })}
    </ol>
  )
}

/** Thẻ trong lưới .op-cards: ảnh, chip, tên, mô tả, chân thẻ. */
export function OpCard({ href, onClick, image, badge, title, sub, children, foot }: {
  href?: string
  onClick?: () => void
  image?: string
  badge?: ReactNode
  title: ReactNode
  sub?: ReactNode
  children?: ReactNode
  foot?: ReactNode
}) {
  const body = (
    <>
      {image && <span className="op-card__media"><img src={image} alt="" loading="lazy" />{badge}</span>}
      <span className="op-card__body">
        {!image && badge}
        <b className="op-card__title">{title}</b>
        {sub && <span className="op-card__sub">{sub}</span>}
        {children}
        {foot && <span className="op-card__foot">{foot}</span>}
      </span>
    </>
  )
  if (href) return <a className="op-card" href={href}>{body}</a>
  if (onClick) return <button type="button" className="op-card" onClick={onClick}>{body}</button>
  return <div className="op-card">{body}</div>
}

/* ---------- ảnh cần đăng nhập ---------- */

/**
 * Ảnh lấy từ endpoint cần JWT (ảnh hộp, ảnh lượt đo, ảnh khiếu nại, ảnh quyết định phân hạng).
 * path là đường dẫn API, ví dụ `/api/device-images/12/file`. Bấm vào để xem lớn.
 */
export function AuthImage({ path, alt, square = false, zoom = true }: { path: string | null | undefined; alt: string; square?: boolean; zoom?: boolean }) {
  const { url, error, loading } = useBlobUrl(path)
  const cls = `op-thumb ${square ? 'op-thumb--square' : ''}`
  if (!path) return <span className={cls}><ImageOff size={20} /></span>
  if (loading) return <span className={cls}><span className="op-spin" /></span>
  if (error || !url) return <span className={cls}><span><ImageOff size={20} /><br />Không xem được ảnh</span></span>
  if (!zoom) return <span className={cls}><img src={url} alt={alt} /></span>
  return <ZoomImage src={url} alt={alt} className={cls} />
}

/** Ảnh có sẵn đường dẫn, bấm để xem lớn. */
export function ZoomImage({ src, alt, className }: { src: string; alt: string; className?: string }) {
  const [open, setOpen] = useState(false)
  return (
    <>
      <button type="button" className={className} onClick={() => setOpen(true)} aria-label={`Xem lớn: ${alt}`}><img src={src} alt={alt} /></button>
      {open && <OpModal title={alt} onClose={() => setOpen(false)} wide><img className="op-fullimg" src={src} alt={alt} /></OpModal>}
    </>
  )
}

/* ---------- hộp xác nhận ---------- */

/**
 * Hộp thoại xác nhận một thao tác ghi. children là phần form (lý do, số liệu). Lỗi của mutation hiện ngay trong hộp:
 * ô có <Field name="…"> thì hiện dưới ô đó, còn lại hiện ở khung báo.
 * <OpConfirm title="Từ chối Lô" confirmLabel="Từ chối" variant="danger" pending={m.isPending} error={m.error}
 *   disabled={!reason.trim()} onConfirm={() => m.mutate({ reason })} onClose={close}>…</OpConfirm>
 */
export function OpConfirm({ title, sub, children, confirmLabel = 'Xác nhận', cancelLabel = 'Đóng', variant = 'primary', pending, error, disabled, onConfirm, onClose, wide }: {
  title: ReactNode
  sub?: ReactNode
  children?: ReactNode
  confirmLabel?: string
  cancelLabel?: string
  variant?: 'primary' | 'ink' | 'danger'
  pending?: boolean
  error?: unknown
  disabled?: boolean
  onConfirm: () => void
  onClose: () => void
  wide?: boolean
}) {
  const submitLockRef = useRef(false)
  useEffect(() => {
    if (!pending) submitLockRef.current = false
  }, [pending])
  const handleClose = () => {
    if (!pending && !submitLockRef.current) onClose()
  }
  return (
    <OpModal title={title} sub={sub} onClose={handleClose} closeDisabled={Boolean(pending)} wide={wide}>
      <form
        className="op-form"
        onSubmit={(e) => {
          e.preventDefault()
          if (pending || disabled || submitLockRef.current) return
          submitLockRef.current = true
          window.setTimeout(() => { submitLockRef.current = false }, 0)
          onConfirm()
        }}
      >
        <FormErrors error={error}>
          {children}
          <ErrorNote error={error} />
        </FormErrors>
        <div className="op-modal__foot">
          <OpBtn type="button" variant="ghost" disabled={pending} onClick={handleClose}>{cancelLabel}</OpBtn>
          <OpBtn type="submit" variant={variant} disabled={pending || disabled}>
            {pending ? <><span className="op-spin op-spin--btn" aria-hidden="true" />Đang gửi…</> : confirmLabel}
          </OpBtn>
        </div>
      </form>
    </OpModal>
  )
}
