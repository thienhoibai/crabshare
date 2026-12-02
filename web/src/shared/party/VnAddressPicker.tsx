/* Bộ chọn địa chỉ 2 cấp Việt Nam sau sáp nhập (34 Tỉnh/Thành phố → Phường/Xã/Đặc khu + Số nhà/đường).
   Danh mục dùng chung cho hồ sơ trại và địa điểm nhận hàng. */
import { useEffect, useId, useRef, useState } from 'react'
import { ChevronDown } from 'lucide-react'
import './ward-picker.css'
import { geocodeNominatim } from './addressSearch'
import { useQuery } from '@tanstack/react-query'
import { Field, Input, OpBtn, OpNote, Select } from '../ui/console'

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

const emptyProvinces: VnProvince[] = []

async function loadVnProvinces(): Promise<VnProvince[]> {
  const response = await fetch('/vn-admin-2026-12-01.json')
  if (!response.ok) throw new Error('Không tải được danh mục địa chỉ.')
  const list = await response.json() as VnProvince[]
  if (!Array.isArray(list) || !list.length) throw new Error('Danh mục địa chỉ trống.')
  return list
}

function useProvinceDirectory() {
  return useQuery({ queryKey: ['vn-admin-directory', '2026-12-01'], queryFn: loadVnProvinces, staleTime: Infinity, retry: false })
}

function normalize(text: string) {
  return text.trim().toLowerCase()
}

const stripPrefix = (text: string) => text.replace(/^(?:tỉnh|thành phố|tp\.?)\s+/u, '')

function normalizeSearch(text: string) {
  return normalize(text).normalize('NFD').replace(/\p{Diacritic}/gu, '').replaceAll('đ', 'd')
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

function WardPicker({ wards, selected, onChange }: { wards: string[]; selected: string; onChange: (ward: string) => void }) {
  const inputId = useId()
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
  return <Field label="Phường / Xã / Đặc khu" htmlFor={inputId} required={wards.length > 0}>
    <div className="ward-picker" onBlur={e => { if (!e.currentTarget.contains(e.relatedTarget)) close() }}>
      <input ref={input} id={inputId} className="op-input" role="combobox" autoComplete="off"
        aria-autocomplete="list" aria-expanded={open} aria-controls={open ? listId : undefined}
        aria-activedescendant={open && active >= 0 ? optionId(active) : undefined}
        disabled={!wards.length} value={query ?? selected}
        placeholder={wards.length ? 'Gõ tên hoặc chọn phường/xã' : 'Chọn tỉnh/thành phố trước'}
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
      <button type="button" className="ward-picker__toggle" tabIndex={-1} disabled={!wards.length} aria-label="Mở danh sách phường/xã"
        onMouseDown={e => e.preventDefault()} onClick={() => { if (open) close(); else { input.current?.focus(); setOpen(true) } }}>
        <ChevronDown size={18} aria-hidden="true" />
      </button>
      {open && <div className="ward-picker__popup">
        <ul id={listId} role="listbox" aria-label="Phường/xã trong tỉnh">
          {matches.map((ward, i) => <li key={ward} id={optionId(i)} role="option" aria-selected={ward === selected}
            className={active === i ? 'is-active' : ''} onMouseDown={e => e.preventDefault()} onClick={() => choose(ward)}>{ward}</li>)}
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
  streetPlaceholder = 'Số nhà, tên đường / ấp, khóm…',
  streetLabel = 'Số nhà, đường / ấp, khóm',
}: {
  value: VnAddressValue
  onChange: (next: VnAddressValue) => void
  provinces: VnProvince[]
  streetPlaceholder?: string
  streetLabel?: string
}) {
  const directory = useProvinceDirectory()
  const provinceId = useId()
  const matchedProvince = findVnProvince(provinces, value.provinceName)
  const legacyProvince = !!value.provinceName && !matchedProvince

  return (
    <>
      {provinces.length === 0 && (directory.isError ?
        <OpNote tone="danger">Chưa tải được danh mục địa chỉ. <OpBtn type="button" variant="ghost" sm onClick={() => void directory.refetch()}>Tải lại danh mục</OpBtn></OpNote>
        : <OpNote>Đang tải danh mục địa chỉ…</OpNote>)}
      <div className="op-form__row">
        <Field label="Tỉnh / Thành phố" htmlFor={provinceId} required>
          <Select id={provinceId}
            disabled={provinces.length === 0}
            value={matchedProvince?.name ?? value.provinceName}
            onChange={(e) => {
              onChange({ ...value, provinceName: e.target.value, wardName: '' })
            }}
          >
            <option value="">Chọn Tỉnh / Thành phố</option>
            {legacyProvince && <option value={value.provinceName}>{value.provinceName}</option>}
            {provinces.map((p) => <option key={p.code} value={p.name}>{p.name}</option>)}
          </Select>
        </Field>

        <WardPicker key={value.provinceName} wards={matchedProvince?.wards ?? []} selected={value.wardName}
          onChange={wardName => onChange({ ...value, wardName })} />
      </div>

      <Field label={streetLabel} required>
        <Input
          value={value.streetLine}
          maxLength={220}
          autoComplete="street-address"
          placeholder={streetPlaceholder}
          onChange={(e) => onChange({ ...value, streetLine: e.target.value })}
        />
      </Field>
    </>
  )
}

export function useVnProvinces() {
  return useProvinceDirectory().data ?? emptyProvinces
}
