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
  // Chưa có khoá Google Maps hoặc Google lỗi thì tự dùng bản đồ mở; người dùng không cần biết, chỉ cần liên kết để đối chiếu.
  return <LeafletLocationMap {...props} link={point && (
    <a href={'https://www.google.com/maps/search/?api=1&hl=vi&query=' + encodeURIComponent([point.latitude, point.longitude].join(','))}
      target="_blank" rel="noopener noreferrer">Mở Google Maps</a>
  )} />
}
