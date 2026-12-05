import { lazy, useCallback, useState } from 'react'
import { googleMapsKey } from './googleMaps'

const GoogleLocationMap = lazy(() => import('./GoogleLocationMap'))
const LeafletLocationMap = lazy(() => import('./LeafletLocationMap'))

export type MapPosition = { latitude: number; longitude: number }

export type LocationMapProps = {
  label: string
  disabled?: boolean
  readOnly?: boolean
  height?: number
  center: MapPosition
  initialZoom: number
  focusPoint: MapPosition | null
  wardView: boolean
  position: MapPosition | null
  onSelect: (position: MapPosition) => void
}

export default function LocationMap(props: LocationMapProps) {
  const [failed, setFailed] = useState(false)
  const fallback = useCallback(() => setFailed(true), [])
  if (googleMapsKey && !failed) return <GoogleLocationMap {...props} onFailure={fallback} />
  if (props.readOnly) return <LeafletLocationMap {...props} />
  const point = props.position ?? props.focusPoint
  const googleUrl = point
    ? 'https://www.google.com/maps/search/?api=1&hl=vi&query=' + encodeURIComponent([point.latitude, point.longitude].join(','))
    : 'https://www.google.com/maps/@?api=1&map_action=map&center=13%2C110&zoom=5&basemap=roadmap&hl=vi'
  return <>
    <small role={failed ? 'status' : undefined}>{failed ? 'Google Maps chưa khả dụng. ' : ''}Đang dùng bản đồ dự phòng để chọn ghim.</small>
    <a href={googleUrl} target="_blank" rel="noopener noreferrer">{point ? 'Xem vị trí trên Google Maps' : 'Xem Việt Nam trên Google Maps'}</a>
    <LeafletLocationMap {...props} />
  </>
}
