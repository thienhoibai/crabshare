import { lazy, Suspense, useCallback, useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { getBrowserPosition, searchVnAddress } from './addressSearch'
import type { MapPosition } from './LocationMap'
import { OpBtn } from '../ui/console'
import './address-pin-picker.css'

const LocationMap = lazy(() => import('./LocationMap'))

export function searchAddressOnEnter(event: KeyboardEvent<HTMLFormElement>) {
  if (event.key !== 'Enter' || event.nativeEvent.isComposing || !(event.target instanceof HTMLInputElement)
    || event.target.autocomplete !== 'street-address') return
  event.preventDefault()
  const search = event.currentTarget.elements.namedItem('searchAddressOnMap')
  if (search instanceof HTMLButtonElement) search.click()
}

export function AddressPinPicker({ kind, id, streetLine, locality, center, initialZoom, position, onSelect, disabled, error }: {
  kind: 'farm' | 'delivery'
  id?: string
  disabled?: boolean
  error?: string
  streetLine: string
  locality: string
  center: MapPosition
  initialZoom: number
  position: MapPosition | null
  onSelect: (point: MapPosition | null) => void
}) {
  const farm = kind === 'farm'
  const target = farm ? 'vị trí cơ sở nuôi' : 'cổng nhận hàng'
  const [focus, setFocus] = useState<MapPosition | null>(null)
  const [wardView, setWardView] = useState(false)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const pending = useRef<AbortController | null>(null)
  useEffect(() => () => pending.current?.abort(), [])
  const confirm = useCallback((point: MapPosition) => {
    pending.current?.abort()
    setBusy(false)
    setMessage('')
    setFocus(null)
    onSelect({ latitude: Number(point.latitude.toFixed(6)), longitude: Number(point.longitude.toFixed(6)) })
  }, [onSelect])

  async function locate(useGps: boolean) {
    pending.current?.abort()
    const request = new AbortController()
    pending.current = request
    onSelect(null)
    setFocus(null)
    setBusy(true)
    setMessage('')
    try {
      const hit = useGps ? null : await searchVnAddress(streetLine, locality, request.signal)
      const point = useGps ? await getBrowserPosition({ enableHighAccuracy: true, maximumAge: 0, timeout: 8000 }) : hit?.location
      if (request.signal.aborted) return
      if (!point) {
        setMessage('Chưa tìm thấy địa chỉ trong khu vực đã chọn. Kiểm tra phường và tên đường, hoặc chạm bản đồ để tự đặt ghim.')
        return
      }
      setWardView(hit?.precision === 'ward')
      setFocus(point)
      setMessage(hit?.precision === 'ward'
        ? `Chưa tìm thấy đường hoặc số nhà. Bản đồ đang hiển thị khu vực ${hit.label}. Phóng to và chạm đúng ${target}.`
        : hit?.precision === 'street'
        ? `Tìm thấy đường, chưa xác định đúng số nhà. ${hit.label}. Chạm đúng ${target} để xác nhận.`
        : 'Kiểm tra vị trí rồi chạm bản đồ hoặc ghim tại tâm để xác nhận.')
    } catch {
      if (!request.signal.aborted) setMessage(useGps ? 'Thiết bị chưa chia sẻ vị trí. Hãy đặt ghim trên bản đồ.'
        : 'Chưa kết nối được dịch vụ tìm địa chỉ. Hãy thử lại hoặc tự đặt ghim trên bản đồ.')
    } finally {
      if (!request.signal.aborted) setBusy(false)
    }
  }
  return <fieldset id={id} tabIndex={id ? -1 : undefined} disabled={disabled}
    className="op-subform address-pin-picker" aria-invalid={!!error} aria-describedby={error && id ? `${id}-error` : undefined}>
    <legend>{farm ? 'Vị trí cơ sở nuôi trên bản đồ' : 'Vị trí nhận hàng'}</legend>
    <p>Nhập số nhà và tên đường, sau đó nhấn Enter hoặc bấm “Tìm địa chỉ trên bản đồ”. Ghim đúng {target} để tính khoảng cách giao.</p>
    <div className="op-inline">
      <OpBtn type="button" name="searchAddressOnMap" variant="ghost" disabled={busy} onClick={() => void locate(false)}>Tìm địa chỉ trên bản đồ</OpBtn>
      {'geolocation' in navigator && <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => void locate(true)}>Dùng vị trí hiện tại</OpBtn>}
    </div>
    <p role="status" aria-live="polite">{busy ? 'Đang tìm vị trí…' : message}</p>
    <Suspense fallback={<div className="op-state op-loading app-pin-map__placeholder"><span className="op-spin" aria-hidden="true" /><span>Đang tải bản đồ…</span></div>}>
      <LocationMap label={farm ? 'Bản đồ vị trí trại' : 'Bản đồ điểm nhận'} disabled={disabled}
        center={center} initialZoom={initialZoom} focusPoint={focus} wardView={wardView} position={position} onSelect={confirm} />
    </Suspense>
    <small>{farm
      ? position ? 'Đã xác nhận ghim vị trí cơ sở nuôi.' : 'Chưa xác nhận ghim vị trí cơ sở nuôi.'
      : position ? 'Đã chọn ghim điểm nhận.' : 'Chưa xác nhận ghim điểm nhận.'}</small>
    {error && <p id={id ? `${id}-error` : undefined} className="op-field__error">{error}</p>}
  </fieldset>
}
