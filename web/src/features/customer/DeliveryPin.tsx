import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react'
import { searchDeliveryAddress } from '../../shared/party/addressSearch'
import type { MapPosition } from '../../shared/party/LocationMap'
import { OpBtn } from '../../shared/ui/console'
import { getBrowserPosition } from '../operator/opA'

const LocationMap = lazy(() => import('../../shared/party/LocationMap'))

export function DeliveryPin({ streetLine, locality, center, initialZoom, position, onSelect }: {
  streetLine: string
  locality: string
  center: MapPosition
  initialZoom: number
  position: MapPosition | null
  onSelect: (point: MapPosition | null) => void
}) {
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
    onSelect(point)
  }, [onSelect])

  async function locate(useGps: boolean) {
    pending.current?.abort()
    const request = new AbortController()
    pending.current = request
    setBusy(true)
    setMessage('')
    try {
      const hit = useGps ? null : await searchDeliveryAddress(streetLine, locality, request.signal)
      const point = useGps ? await getBrowserPosition({ enableHighAccuracy: true, maximumAge: 0, timeout: 8000 }) : hit?.location
      if (request.signal.aborted) return
      if (!point) {
        setMessage('Chưa tìm thấy địa chỉ trong khu vực đã chọn. Kiểm tra phường và tên đường, hoặc chạm bản đồ để tự đặt ghim.')
        return
      }
      onSelect(null)
      setWardView(hit?.precision === 'ward')
      setFocus(point)
      setMessage(hit?.precision === 'ward'
        ? `Chưa tìm thấy đường hoặc số nhà. Bản đồ đang hiển thị khu vực ${hit.label}. Phóng to và chạm đúng cổng nhận hàng.`
        : hit?.precision === 'street'
        ? `Tìm thấy đường, chưa xác định đúng số nhà. ${hit.label}. Chạm đúng cổng nhận hàng để xác nhận.`
        : 'Kiểm tra vị trí rồi chạm bản đồ hoặc ghim tại tâm để xác nhận.')
    } catch {
      if (!request.signal.aborted) setMessage(useGps ? 'Thiết bị chưa chia sẻ vị trí. Hãy đặt ghim trên bản đồ.'
        : 'Chưa kết nối được dịch vụ tìm địa chỉ. Hãy thử lại hoặc tự đặt ghim trên bản đồ.')
    } finally {
      if (!request.signal.aborted) setBusy(false)
    }
  }
  return <fieldset className="op-subform customer-delivery-pin">
    <legend>Vị trí nhận hàng</legend>
    <p>Nhập số nhà và tên đường, sau đó nhấn Enter hoặc bấm “Tìm địa chỉ trên bản đồ”. Ghim đúng cổng nhận hàng để trại tính khoảng cách giao.</p>
    <div className="op-inline">
      <OpBtn type="button" name="searchDeliveryAddress" variant="ghost" disabled={busy} onClick={() => void locate(false)}>Tìm địa chỉ trên bản đồ</OpBtn>
      {'geolocation' in navigator && <OpBtn type="button" variant="ghost" disabled={busy} onClick={() => void locate(true)}>Dùng vị trí hiện tại</OpBtn>}
    </div>
    <p role="status" aria-live="polite">{busy ? 'Đang tìm vị trí…' : message}</p>
    <Suspense fallback={<p>Đang tải bản đồ…</p>}>
      <LocationMap center={center} initialZoom={initialZoom} focusPoint={focus} wardView={wardView} position={position} onSelect={confirm} />
    </Suspense>
    <small>{position ? 'Đã chọn ghim điểm nhận.' : 'Chưa xác nhận ghim điểm nhận.'}</small>
  </fieldset>
}
