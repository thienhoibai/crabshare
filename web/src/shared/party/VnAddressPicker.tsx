/* Bộ chọn địa chỉ 2 cấp Việt Nam sau sáp nhập (34 Tỉnh/Thành phố → Phường/Xã/Đặc khu + Số nhà/đường).
   Tự phân giải toạ độ (latitude, longitude) ở hậu trường để tính bán kính giao hàng (BR-084) mà người dùng không phải nhập tay. */
import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { ChevronDown, Search } from 'lucide-react'
import { Field, Input, OpNote, Select } from '../ui/console'
import './vnAddressPicker.css'
import './ward-picker.css'

export interface VnProvince {
  code: number
  name: string
  lat: number
  lng: number
  wards: string[]
}

export interface VnAddressValue {
  provinceName: string
  wardName: string
  streetLine: string
}

let cachedProvinces: VnProvince[] | null = null
let loadingProvinces: Promise<VnProvince[]> | null = null

export function loadVnProvinces(): Promise<VnProvince[]> {
  if (cachedProvinces) return Promise.resolve(cachedProvinces)
  if (!loadingProvinces) {
    // 19/2025/QĐ-TTg, cập nhật theo 30, 36, 39/2026/QH16 và 237, 388/NQ-UBTVQH16.
    loadingProvinces = fetch('/vn-admin-2026-12-01.json')
      .then((res) => {
        if (!res.ok) throw new Error('Failed to load the Vietnamese administrative directory')
        return res.json() as Promise<VnProvince[]>
      })
      .then((list) => {
        cachedProvinces = list
        return list
      })
      .catch(() => {
        loadingProvinces = null
        return []
      })
  }
  return loadingProvinces
}

function normalize(text: string) {
  return text.trim().toLowerCase()
}

const stripPrefix = (text: string) => text.replace(/^(?:tỉnh|thành phố|tp\.?)\s+/u, '')

const provinceNameCollator = new Intl.Collator('vi')
// Nghị quyết 202/2025/QH15. Tên dùng làm khóa theo danh mục địa chỉ hiện hành.
const formerProvinceNames: Record<string, string[]> = {
  'Tỉnh An Giang': ['Kiên Giang'],
  'Tỉnh Bắc Ninh': ['Bắc Giang'],
  'Tỉnh Cà Mau': ['Bạc Liêu'],
  'Tỉnh Đắk Lắk': ['Phú Yên'],
  'Tỉnh Đồng Tháp': ['Tiền Giang'],
  'Tỉnh Gia Lai': ['Bình Định'],
  'Tỉnh Hưng Yên': ['Thái Bình'],
  'Tỉnh Khánh Hòa': ['Ninh Thuận'],
  'Tỉnh Lâm Đồng': ['Bình Thuận', 'Đắk Nông'],
  'Tỉnh Lào Cai': ['Yên Bái'],
  'Tỉnh Ninh Bình': ['Hà Nam', 'Nam Định'],
  'Tỉnh Phú Thọ': ['Hòa Bình', 'Vĩnh Phúc'],
  'Tỉnh Quảng Ngãi': ['Kon Tum'],
  'Tỉnh Quảng Trị': ['Quảng Bình'],
  'Tỉnh Tây Ninh': ['Long An'],
  'Tỉnh Thái Nguyên': ['Bắc Kạn'],
  'Tỉnh Tuyên Quang': ['Hà Giang'],
  'Tỉnh Vĩnh Long': ['Bến Tre', 'Trà Vinh'],
  'Thành phố Cần Thơ': ['Hậu Giang', 'Sóc Trăng'],
  'Thành phố Đà Nẵng': ['Quảng Nam'],
  'Thành phố Đồng Nai': ['Bình Phước'],
  'Thành phố Hải Phòng': ['Hải Dương'],
  'Thành phố Hồ Chí Minh': ['Bà Rịa - Vũng Tàu', 'Bình Dương'],
}

export function vnWardLabel(province?: VnProvince): string {
  return province?.wards.some((ward) => ward.startsWith('Đặc khu '))
    ? 'Phường / Xã / Đặc khu'
    : 'Phường / Xã'
}

function normalizeSearch(text: string) {
  return normalize(text).normalize('NFD').replace(/\p{Diacritic}/gu, '').replaceAll('đ', 'd')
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

function highlightMatch(text: string, query: string): ReactNode {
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

export function findVnProvince(provinces: VnProvince[], rawProvince?: string | null): VnProvince | undefined {
  if (!rawProvince) return undefined
  const q = stripPrefix(normalize(rawProvince))
  return provinces.find((p) => {
    const full = normalize(p.name)
    return full === normalize(rawProvince) || stripPrefix(full) === q
  })
}

/** Tách địa chỉ cũ (addressLine + province) thành Tỉnh/Thành phố, Phường/Xã và số nhà/đường khi mở form sửa. */
export function parseVnAddress(provinces: VnProvince[], addressLine?: string | null, province?: string | null): VnAddressValue {
  let rawLine = (addressLine ?? '').trim()
  if (province === undefined) {
    const separator = rawLine.lastIndexOf(',')
    const suffix = separator >= 0 ? findVnProvince(provinces, rawLine.slice(separator + 1)) : undefined
    if (suffix) {
      province = suffix.name
      rawLine = rawLine.slice(0, separator).trim()
    }
  }
  const matched = findVnProvince(provinces, province)
  if (!matched) {
    return { provinceName: province?.trim() ?? '', wardName: '', streetLine: rawLine }
  }
  const separator = rawLine.lastIndexOf(',')
  const suffix = separator >= 0 ? normalize(rawLine.slice(separator + 1)) : ''
  const ward = matched.wards.find((name) => normalize(name) === suffix)
    ?? matched.wards.find((name) => suffix.startsWith('xã ') && name.startsWith('Phường ')
      && normalizeSearch(suffix.slice(3)) === normalizeSearch(name.slice('Phường '.length)))
  return {
    provinceName: matched.name,
    wardName: ward ?? '',
    streetLine: ward ? rawLine.slice(0, separator).trim() : rawLine,
  }
}

export function isVnAddressComplete(provinces: VnProvince[], value: VnAddressValue): boolean {
  return !!value.streetLine.trim() && !!findVnProvince(provinces, value.provinceName)?.wards.includes(value.wardName)
}

/** Ghép phần số nhà/đường và Phường/Xã thành addressLine lưu trong DB. */
export function composeVnAddress(streetLine: string, wardName: string): string {
  const s = streetLine.trim()
  const w = wardName.trim()
  if (!w) return s
  if (!s) return w
  return normalize(s).endsWith(normalize(w)) ? s : `${s}, ${w}`
}

async function geocodeNominatim(query: string): Promise<{ latitude: number; longitude: number } | null> {
  const controller = new AbortController()
  const timer = window.setTimeout(() => controller.abort(), 2500)
  try {
    const url = `https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&countrycodes=vn&q=${encodeURIComponent(query)}`
    const res = await fetch(url, { signal: controller.signal, headers: { Accept: 'application/json' } })
    if (!res.ok) return null
    const hits = (await res.json()) as Array<{ lat?: string; lon?: string }>
    const first = hits[0]
    if (!first?.lat || !first?.lon) return null
    const latitude = Number(Number(first.lat).toFixed(6))
    const longitude = Number(Number(first.lon).toFixed(6))
    if (Number.isNaN(latitude) || Number.isNaN(longitude)) return null
    return { latitude, longitude }
  } catch {
    return null
  } finally {
    window.clearTimeout(timer)
  }
}

/** Tự phân giải toạ độ ở hậu trường: ưu tiên geocode theo phường/xã + tỉnh; offline dùng ngay toạ độ tỉnh/thành chuẩn. */
export async function resolveVnCoordinates(
  provinces: VnProvince[],
  value: VnAddressValue,
  existing?: { latitude: number | null; longitude: number | null; addressLine: string; province: string | null },
): Promise<{ latitude: number | null; longitude: number | null }> {
  const nextLine = composeVnAddress(value.streetLine, value.wardName)
  const nextProvince = value.provinceName.trim()
  const matched = findVnProvince(provinces, nextProvince)
  const sameProvince =
    (existing?.province ?? '') === nextProvince ||
    (!!existing?.province && !!matched && findVnProvince(provinces, existing.province)?.code === matched.code)
  if (
    existing &&
    existing.latitude !== null &&
    existing.longitude !== null &&
    existing.addressLine === nextLine &&
    sameProvince
  ) {
    return { latitude: existing.latitude, longitude: existing.longitude }
  }

  if (nextProvince) {
    const specificQuery = [value.wardName, nextProvince, 'Việt Nam'].filter(Boolean).join(', ')
    const hit = await geocodeNominatim(specificQuery)
    if (hit) return hit
  }
  if (matched) {
    return { latitude: matched.lat, longitude: matched.lng }
  }
  return existing ? { latitude: existing.latitude, longitude: existing.longitude } : { latitude: null, longitude: null }
}

function SearchableCombobox({
  id,
  value,
  options,
  placeholder,
  searchPlaceholder,
  aliases,
  disabled,
  onChange,
  onBlur,
}: {
  id: string
  value: string
  options: string[]
  placeholder: string
  searchPlaceholder: string
  aliases?: Record<string, string[]>
  disabled?: boolean
  onChange: (next: string) => void
  onBlur?: () => void
}) {
  const listboxId = useId()
  const rootRef = useRef<HTMLDivElement>(null)
  const triggerRef = useRef<HTMLButtonElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)
  const listRef = useRef<HTMLUListElement>(null)
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [activeIndex, setActiveIndex] = useState(0)

  const searchQuery = normalizeSearch(query)
  const aliasQuery = searchQuery.replace(/^(?:tinh|thanh pho|tp\.?)\s+/u, '')
  const filtered = searchQuery
    ? options.filter((opt) => normalizeSearch(opt).includes(searchQuery)
        || aliases?.[opt]?.some((alias) => normalizeSearch(alias).includes(aliasQuery)))
    : options

  const closeMenu = (refocusTrigger: boolean) => {
    setOpen(false)
    setQuery('')
    if (refocusTrigger) triggerRef.current?.focus()
  }

  const openMenu = () => {
    if (disabled) return
    setOpen(true)
    setQuery('')
    const selectedIdx = value ? options.indexOf(value) : 0
    setActiveIndex(selectedIdx >= 0 ? selectedIdx : 0)
  }

  const pick = (opt: string) => {
    onChange(opt)
    closeMenu(true)
  }

  useEffect(() => {
    if (!open) return
    searchRef.current?.focus()
    const onPointerDown = (e: MouseEvent) => {
      if (!rootRef.current?.contains(e.target as Node)) {
        setOpen(false)
        setQuery('')
        onBlur?.()
      }
    }
    document.addEventListener('mousedown', onPointerDown)
    return () => document.removeEventListener('mousedown', onPointerDown)
  }, [open, onBlur])

  useEffect(() => {
    if (!open || filtered.length === 0) return
    const item = listRef.current?.children[activeIndex] as HTMLElement | undefined
    item?.scrollIntoView({ block: 'nearest' })
  }, [open, activeIndex, filtered.length])

  const onTriggerKeyDown = (e: KeyboardEvent<HTMLButtonElement>) => {
    if (disabled) return
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp' || e.key === 'Enter' || e.key === ' ') {
      e.preventDefault()
      openMenu()
    }
  }

  const onSearchKeyDown = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault()
      setActiveIndex((i) => (filtered.length ? Math.min(i + 1, filtered.length - 1) : 0))
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      setActiveIndex((i) => Math.max(i - 1, 0))
    } else if (e.key === 'Enter') {
      e.preventDefault()
      if (filtered[activeIndex]) pick(filtered[activeIndex])
    } else if (e.key === 'Escape') {
      e.preventDefault()
      closeMenu(true)
    } else if (e.key === 'Tab') {
      closeMenu(false)
      onBlur?.()
    }
  }

  return (
    <div className="vn-combo" ref={rootRef}>
      <button
        ref={triggerRef}
        id={id}
        type="button"
        role="combobox"
        aria-expanded={open}
        aria-haspopup="listbox"
        aria-controls={listboxId}
        disabled={disabled}
        className="vn-combo__trigger"
        onClick={() => (open ? closeMenu(false) : openMenu())}
        onKeyDown={onTriggerKeyDown}
        onBlur={() => { if (!open) onBlur?.() }}
      >
        <span className={`vn-combo__value ${value ? '' : 'vn-combo__placeholder'}`}>
          {value || placeholder}
        </span>
        <ChevronDown size={16} className="vn-combo__chevron" aria-hidden="true" />
      </button>

      {open && (
        <div className="vn-combo__menu">
          <div className="vn-combo__searchbox">
            <Search size={15} aria-hidden="true" />
            <input
              ref={searchRef}
              type="text"
              className="vn-combo__search"
              value={query}
              placeholder={searchPlaceholder}
              aria-label={searchPlaceholder}
              onChange={(e) => {
                setQuery(e.target.value)
                setActiveIndex(0)
              }}
              onKeyDown={onSearchKeyDown}
            />
          </div>
          <ul ref={listRef} id={listboxId} role="listbox" className="vn-combo__list">
            {filtered.length === 0 ? (
              <li className="vn-combo__empty">Không tìm thấy</li>
            ) : (
              filtered.map((opt, idx) => (
                <li
                  key={opt}
                  role="option"
                  aria-selected={opt === value}
                  className={`vn-combo__option ${idx === activeIndex ? 'is-active' : ''}`}
                  onMouseEnter={() => setActiveIndex(idx)}
                  onClick={() => pick(opt)}
                >
                  {highlightMatch(opt, query)}
                </li>
              ))
            )}
          </ul>
        </div>
      )}
    </div>
  )
}

function WardPicker({ id, label, error, disabled, wards, selected, onChange, onBlur }: {
  id: string; label: string; error?: string; disabled: boolean; wards: string[]; selected: string
  onChange: (ward: string) => void; onBlur?: () => void
}) {
  const listId = useId()
  const input = useRef<HTMLInputElement>(null)
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState<string | null>(null)
  const [active, setActive] = useState(-1)
  const search = normalizeSearch(query ?? '')
  const matches = search ? wards.filter(ward => normalizeSearch(ward).includes(search)) : wards
  const optionId = (index: number) => `${listId}-${index}`

  useEffect(() => {
    if (open && active >= 0) document.getElementById(`${listId}-${active}`)?.scrollIntoView({ block: 'nearest' })
  }, [open, active, listId])

  function close() {
    setOpen(false)
    setQuery(null)
    setActive(-1)
  }
  function choose(ward: string) {
    onChange(ward)
    close()
  }
  return <Field label={label} htmlFor={id} required error={error} descriptionId={`${id}-error`}>
    <div className="ward-picker" onBlur={e => { if (!e.currentTarget.contains(e.relatedTarget)) { close(); onBlur?.() } }}>
      <input ref={input} id={id} className="op-input" aria-invalid={!!error} aria-describedby={error ? `${id}-error` : undefined} role="combobox" autoComplete="off"
        aria-autocomplete="list" aria-expanded={open} aria-controls={open ? listId : undefined}
        aria-activedescendant={open && active >= 0 ? optionId(active) : undefined}
        disabled={disabled} value={query ?? selected}
        placeholder={!disabled ? 'Gõ tên hoặc chọn phường/xã' : 'Chọn tỉnh/thành phố trước'}
        onFocus={e => { e.target.select(); setOpen(true) }} onClick={() => setOpen(true)}
        onChange={e => {
          const text = e.target.value
          setQuery(text)
          setActive(-1)
          setOpen(true)
          if (selected) onChange('')
        }}
        onKeyDown={e => {
          if (e.nativeEvent.isComposing) return
          if (e.key === 'Escape' && open) { e.preventDefault(); e.stopPropagation(); close() }
          if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault()
            setOpen(true)
            setActive(i => !matches.length ? -1 : e.key === 'ArrowDown' ? Math.min(i + 1, matches.length - 1) : i < 0 ? matches.length - 1 : Math.max(0, i - 1))
          }
          if (e.key === 'Enter' && open) {
            e.preventDefault()
            const ward = matches[active] ?? (matches.length === 1 ? matches[0] : undefined)
            if (ward) choose(ward)
          }
        }} />
      <button type="button" className="ward-picker__toggle" tabIndex={-1} disabled={disabled} aria-label="Mở danh sách phường/xã"
        onMouseDown={e => e.preventDefault()} onClick={() => { if (open) close(); else { input.current?.focus(); setOpen(true) } }}>
        <ChevronDown size={18} aria-hidden="true" />
      </button>
      {open && <div className="ward-picker__popup">
        <ul id={listId} role="listbox" aria-label="Phường/xã trong tỉnh">
          {matches.map((ward, i) => <li key={ward} id={optionId(i)} role="option" aria-selected={ward === selected}
            className={active === i ? 'is-active' : ''} onMouseDown={e => e.preventDefault()} onClick={() => choose(ward)}>{highlightMatch(ward, query ?? '')}</li>)}
        </ul>
        {!matches.length && <p role="status">Không tìm thấy phường/xã phù hợp.</p>}
      </div>}
    </div>
  </Field>
}

export function VnAddressPicker({
  value,
  onChange,
  provinces,
  streetPlaceholder = 'Ví dụ: Số 12 đường Hùng Vương hoặc Ấp Kinh Tắc',
  streetLabel = 'Số nhà, đường / ấp, khóm',
  streetHint,
  searchable = false,
  errors,
  ids,
  onFieldBlur,
}: {
  value: VnAddressValue
  onChange: (next: VnAddressValue) => void
  provinces: VnProvince[]
  streetPlaceholder?: string
  streetLabel?: string
  streetHint?: string
  searchable?: boolean
  errors?: { province?: string; ward?: string; street?: string }
  ids?: { province?: string; ward?: string; street?: string }
  onFieldBlur?: (field: 'province' | 'ward' | 'street') => void
}) {
  const autoProvinceId = useId()
  const autoWardId = useId()
  const autoStreetId = useId()
  const provinceId = ids?.province ?? autoProvinceId
  const wardId = ids?.ward ?? autoWardId
  const streetId = ids?.street ?? autoStreetId

  const matchedProvince = findVnProvince(provinces, value.provinceName)
  const wards = matchedProvince?.wards ?? []
  const wardLabel = vnWardLabel(matchedProvince)
  const legacyProvince = !!value.provinceName && !matchedProvince
  const sortedProvinces = provinces.map((p) => p.name)
    .sort((a, b) => provinceNameCollator.compare(stripPrefix(normalize(a)), stripPrefix(normalize(b))))
  const provinceOptions = legacyProvince
    ? [value.provinceName, ...sortedProvinces]
    : sortedProvinces
  const wardOptions = value.wardName && !wards.includes(value.wardName)
    ? [value.wardName, ...wards]
    : wards

  return (
    <>
      {provinces.length === 0 && <OpNote>Đang tải danh mục địa chỉ. Nếu danh sách chưa hiện, hãy tải lại trang.</OpNote>}
      <div className="op-form__row">
        <Field label="Tỉnh / Thành phố" required htmlFor={provinceId} error={errors?.province}>
          {searchable ? (
            <SearchableCombobox
              id={provinceId}
              value={matchedProvince?.name ?? value.provinceName}
              options={provinceOptions}
              aliases={formerProvinceNames}
              placeholder="Chọn Tỉnh / Thành phố"
              searchPlaceholder="Tìm tỉnh, thành phố (VD: Cà Mau, Quảng Ninh)"
              onChange={(nextProvince) => {
                if (nextProvince !== (matchedProvince?.name ?? value.provinceName)) {
                  onChange({ ...value, provinceName: nextProvince, wardName: '' })
                }
              }}
              onBlur={() => onFieldBlur?.('province')}
            />
          ) : (
            <Select
              id={provinceId}
              value={matchedProvince?.name ?? value.provinceName}
              onChange={(e) => onChange({ ...value, provinceName: e.target.value, wardName: '' })}
            >
              <option value="" disabled hidden>Chọn Tỉnh / Thành phố</option>
              {provinceOptions.map((name) => <option key={name} value={name}>{name}</option>)}
            </Select>
          )}
        </Field>

        {searchable ? (
          <WardPicker
            key={matchedProvince?.code}
            id={wardId}
            label={wardLabel}
            error={errors?.ward}
            disabled={!matchedProvince}
            wards={wardOptions}
            selected={value.wardName}
            onChange={(wardName) => onChange({ ...value, wardName })}
            onBlur={() => onFieldBlur?.('ward')}
          />
        ) : (
          <Field label={wardLabel} required htmlFor={wardId} error={errors?.ward}>
            <Select
              id={wardId}
              value={value.wardName}
              disabled={!matchedProvince}
              onChange={(e) => onChange({ ...value, wardName: e.target.value })}
            >
              <option value="" disabled hidden>Chọn {wardLabel}</option>
              {wardOptions.map((w) => <option key={w} value={w}>{w}</option>)}
            </Select>
          </Field>
        )}
      </div>

      <Field label={streetLabel} required htmlFor={streetId} error={errors?.street} hint={streetHint} descriptionId={`${streetId}-description`}>
        <Input
          id={streetId}
          aria-describedby={streetHint || errors?.street ? `${streetId}-description` : undefined}
          value={value.streetLine}
          maxLength={220}
          autoComplete="street-address"
          placeholder={streetPlaceholder}
          onChange={(e) => onChange({ ...value, streetLine: e.target.value })}
          onBlur={() => onFieldBlur?.('street')}
        />
      </Field>
    </>
  )
}

export function useVnProvinces() {
  const [provinces, setProvinces] = useState<VnProvince[]>(cachedProvinces ?? [])
  useEffect(() => {
    if (cachedProvinces) return
    let active = true
    void loadVnProvinces().then((list) => {
      if (active) setProvinces(list)
    })
    return () => { active = false }
  }, [])
  return provinces
}
