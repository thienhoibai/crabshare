import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import { geocodeNominatim } from '../../shared/party/VnAddressPicker'
import type { MapPosition } from '../../shared/party/LocationMap'
import { OpBtn } from '../../shared/ui/console'
import { getBrowserPosition } from '../operator/opA'

const LocationMap = lazy(() => import('../../shared/party/LocationMap'))

export function DeliveryPin({ address, center, initialZoom, position, onSelect }: {
  address: string
  center: MapPosition
  initialZoom: number
  position: MapPosition | null
  onSelect: (point: MapPosition | null) => void
}) {
  const [focus, setFocus] = useState<MapPosition | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const mounted = useRef(false)
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])

  async function locate(useGps: boolean) {
    onSelect(null)
    setBusy(true)
    setMessage('')
    try {
      const point = useGps
        ? await getBrowserPosition({ enableHighAccuracy: true, maximumAge: 0, timeout: 8000 })
        : await geocodeNominatim(address + ', Việt Nam')
      if (!mounted.current) return
      if (point) setFocus(point)
      setMessage(point ? 'Kiểm tra vị trí rồi chạm bản đồ hoặc ghim tại tâm để xác nhận.' : 'Chưa tìm thấy địa chỉ. Hãy đặt ghim trên bản đồ.')
    } catch {
      if (mounted.current) setMessage('Thiết bị chưa chia sẻ vị trí. Hãy đặt ghim trên bản đồ.')
    } finally {
      if (mounted.current) setBusy(false)
    }
  }
  return <fieldset className="op-subform op-stack">
    <legend>Vị trí nhận hàng</legend>
    <p>Ghim đúng cổng nhận hàng để trại tính khoảng cách giao.</p>
    <div className="op-inline">
      <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => void locate(false)}>Tìm địa chỉ trên bản đồ</OpBtn>
      {'geolocation' in navigator && <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => void locate(true)}>Dùng vị trí hiện tại</OpBtn>}
    </div>
    <Suspense fallback={<p>Đang tải bản đồ…</p>}>
      <LocationMap center={center} initialZoom={initialZoom} focusPoint={focus} position={position} onSelect={onSelect} />
    </Suspense>
    <p role="status" aria-live="polite">{busy ? 'Đang tìm vị trí…' : message}</p>
    <small>{position ? 'Đã chọn ghim điểm nhận.' : 'Chưa xác nhận ghim điểm nhận.'}</small>
  </fieldset>
}
