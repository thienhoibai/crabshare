import { lazy, Suspense, useCallback, useEffect, useRef, useState } from 'react'
import { searchVnAddress } from '../../shared/party/addressSearch'
import { OpBtn } from '../../shared/ui/console'
import type { FarmPosition } from './FarmLocationMap'
import { getBrowserPosition } from './opA'

const FarmLocationMap = lazy(() => import('./FarmLocationMap'))

export default function FarmLocationPin({
  id,
  streetLine,
  locality,
  center,
  initialZoom,
  position,
  onSelect,
  disabled,
  error,
}: {
  id?: string
  streetLine: string
  locality: string
  center: FarmPosition
  initialZoom: number
  position: FarmPosition | null
  onSelect: (point: FarmPosition | null) => void
  disabled?: boolean
  error?: string
}) {
  const [focus, setFocus] = useState<{ point: FarmPosition; precision: 'device' | 'house' | 'street' | 'ward' } | null>(null)
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const pending = useRef<AbortController | null>(null)
  useEffect(() => () => pending.current?.abort(), [])

  const confirm = useCallback((point: FarmPosition) => {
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
    setBusy(true)
    setMessage('')
    try {
      if (useGps) {
        const point = await getBrowserPosition({ enableHighAccuracy: true, maximumAge: 0, timeout: 8000 })
        if (request.signal.aborted) return
        setFocus({ point, precision: 'device' })
        confirm(point)
        return
      }
      const hit = await searchVnAddress(streetLine, locality, request.signal)
      if (request.signal.aborted) return
      if (!hit) {
        setMessage('Chưa tìm thấy địa chỉ trong khu vực đã chọn. Kiểm tra phường/xã và tên đường, hoặc chạm bản đồ để tự đặt ghim.')
        return
      }
      onSelect(null)
      setFocus({ point: hit.location, precision: hit.precision })
      setMessage(
        hit.precision === 'ward'
          ? `Chưa tìm thấy đường hoặc số nhà. Bản đồ đang hiển thị khu vực ${hit.label}. Phóng to và chạm đúng vị trí cơ sở nuôi.`
          : hit.precision === 'street'
            ? `Tìm thấy đường, chưa xác định đúng số nhà (${hit.label}). Chạm đúng vị trí cơ sở nuôi để xác nhận.`
            : 'Kiểm tra vị trí tìm được rồi chạm bản đồ hoặc bấm “Ghim tại tâm bản đồ” để xác nhận.',
      )
    } catch {
      if (!request.signal.aborted) {
        setMessage(
          useGps
            ? 'Thiết bị chưa chia sẻ được vị trí. Hãy chạm bản đồ để tự đặt ghim.'
            : 'Chưa kết nối được dịch vụ tìm địa chỉ. Hãy thử lại hoặc tự đặt ghim trên bản đồ.',
        )
      }
    } finally {
      if (!request.signal.aborted) setBusy(false)
    }
  }

  return (
    <fieldset id={id} tabIndex={-1} className={`op-subform op-farm-pin ${error ? 'is-error' : ''}`}>
      <legend>
        Vị trí cơ sở nuôi trên bản đồ <span className="op-req" aria-hidden="true">*</span>
      </legend>
      <p className="op-field__hint">
        Nhấn Enter ở ô địa chỉ hoặc bấm “Tìm địa chỉ trên bản đồ”, sau đó chạm đúng vị trí cơ sở nuôi để hệ thống tính khoảng cách giao hàng.
      </p>
      <div className="op-inline">
        <OpBtn type="button" name="searchFarmAddress" variant="ghost" disabled={busy || disabled} onClick={() => void locate(false)}>
          Tìm địa chỉ trên bản đồ
        </OpBtn>
        {'geolocation' in navigator && (
          <OpBtn type="button" variant="ghost" disabled={busy || disabled} onClick={() => void locate(true)}>
            Dùng vị trí hiện tại
          </OpBtn>
        )}
      </div>
      {(busy || message) && (
        <p className="op-field__hint" role="status" aria-live="polite">
          {busy ? 'Đang tìm vị trí…' : message}
        </p>
      )}
      <Suspense fallback={<p role="status">Đang tải bản đồ…</p>}>
        <FarmLocationMap center={center} initialZoom={initialZoom} focus={focus} position={position} onSelect={confirm} />
      </Suspense>
      <small className="op-farm-pin__status">
        {position ? 'Đã xác nhận ghim vị trí cơ sở nuôi.' : 'Chưa xác nhận ghim vị trí cơ sở nuôi.'}
      </small>
      {error && <p className="op-field__error">{error}</p>}
    </fieldset>
  )
}
