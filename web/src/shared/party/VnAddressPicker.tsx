/* Bộ chọn địa chỉ 2 cấp Việt Nam sau sáp nhập (34 Tỉnh/Thành phố → Phường/Xã/Đặc khu + Số nhà/đường).
   Tự phân giải toạ độ (latitude, longitude) ở hậu trường để tính bán kính giao hàng (BR-084) mà người dùng không phải nhập tay. */
import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { ChevronDown, Search } from 'lucide-react'
import { Field, Input, OpNote, Select } from '../ui/console'
import './vnAddressPicker.css'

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
  disabled,
  onChange,
  onBlur,
}: {
  id: string
  value: string
  options: string[]
  placeholder: string
  searchPlaceholder: string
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

  const filtered = query.trim()
    ? options.filter((opt) => normalizeSearch(opt).includes(normalizeSearch(query)))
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
                  onMouseDown={(e) => {
                    e.preventDefault()
                    pick(opt)
                  }}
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

export function VnAddressPicker({
  value,
  onChange,
  provinces,
  streetPlaceholder = 'Ví dụ: Số 12 đường Hùng Vương hoặc Ấp Kinh Tắc',
  streetLabel = 'Số nhà, đường / ấp, khóm',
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
  const legacyProvince = !!value.provinceName && !matchedProvince
  const provinceOptions = legacyProvince
    ? [value.provinceName, ...provinces.map((p) => p.name)]
    : provinces.map((p) => p.name)
  const wardOptions = value.wardName && !wards.includes(value.wardName)
    ? [value.wardName, ...wards]
    : wards

  return (
    <>
      {provinces.length === 0 && <OpNote>Đang tải danh mục địa chỉ. Nếu danh sách chưa hiện, hãy tải lại trang.</OpNote>}
      <div className="op-form__row">
        <Field label="Tỉnh / Thành phố" required htmlFor={searchable ? provinceId : undefined} error={errors?.province}>
          {searchable ? (
            <SearchableCombobox
              id={provinceId}
              value={matchedProvince?.name ?? value.provinceName}
              options={provinceOptions}
              placeholder="Chọn Tỉnh / Thành phố"
              searchPlaceholder="Tìm tỉnh, thành phố (VD: Cà Mau, Quảng Ninh)"
              onChange={(nextProvince) => onChange({ ...value, provinceName: nextProvince, wardName: '' })}
              onBlur={() => onFieldBlur?.('province')}
            />
          ) : (
            <Select
              value={matchedProvince?.name ?? value.provinceName}
              onChange={(e) => onChange({ ...value, provinceName: e.target.value, wardName: '' })}
            >
              <option value="">Chọn Tỉnh / Thành phố</option>
              {legacyProvince && <option value={value.provinceName}>{value.provinceName}</option>}
              {provinces.map((p) => <option key={p.code} value={p.name}>{p.name}</option>)}
            </Select>
          )}
        </Field>

        <Field label="Phường / Xã / Đặc khu" required htmlFor={searchable ? wardId : undefined} error={errors?.ward}>
          {searchable ? (
            <SearchableCombobox
              id={wardId}
              value={value.wardName}
              options={wardOptions}
              placeholder="Chọn Phường / Xã"
              searchPlaceholder="Tìm phường, xã (VD: Thủ Đức, Năm Căn)"
              disabled={!matchedProvince}
              onChange={(nextWard) => onChange({ ...value, wardName: nextWard })}
              onBlur={() => onFieldBlur?.('ward')}
            />
          ) : (
            <Select
              value={value.wardName}
              disabled={!matchedProvince}
              onChange={(e) => onChange({ ...value, wardName: e.target.value })}
            >
              <option value="">Chọn Phường / Xã</option>
              {wardOptions.map((w) => <option key={w} value={w}>{w}</option>)}
            </Select>
          )}
        </Field>
      </div>

      <Field label={streetLabel} required htmlFor={streetId} error={errors?.street}>
        <Input
          id={streetId}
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
