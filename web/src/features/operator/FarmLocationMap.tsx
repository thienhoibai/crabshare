import { useEffect, useRef, useState } from 'react'
import { circleMarker, map, tileLayer, type Map as LeafletMap } from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { OpBtn } from '../../shared/ui/console'

export type FarmPosition = { latitude: number; longitude: number }

export default function FarmLocationMap({ center, initialZoom, focus, position, onSelect }: {
  center: FarmPosition
  initialZoom: number
  focus: { point: FarmPosition; precision: 'device' | 'house' | 'street' | 'ward' } | null
  position: FarmPosition | null
  onSelect: (position: FarmPosition) => void
}) {
  const container = useRef<HTMLDivElement>(null)
  const instance = useRef<LeafletMap | null>(null)
  const [zoom, setZoom] = useState(initialZoom)
  const { latitude, longitude } = center

  useEffect(() => {
    if (!container.current) return
    const leaflet = map(container.current, { maxBounds: [[-85, -180], [85, 180]] })
      .setView([latitude, longitude], initialZoom)
    instance.current = leaflet
    setZoom(leaflet.getZoom())
    leaflet.on('zoomend', () => setZoom(leaflet.getZoom()))
    tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      noWrap: true,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(leaflet)
    leaflet.on('click', ({ latlng }) => {
      if (leaflet.getZoom() < 16) {
        leaflet.setView(latlng, 16)
        return
      }
      onSelect({ latitude: latlng.lat, longitude: latlng.wrap().lng })
    })
    return () => {
      leaflet.remove()
      instance.current = null
    }
  }, [latitude, longitude, initialZoom, onSelect])

  useEffect(() => {
    if (focus) instance.current?.setView([focus.point.latitude, focus.point.longitude], focus.precision === 'ward' ? 14 : 17)
  }, [focus, latitude, longitude, initialZoom])

  useEffect(() => {
    const leaflet = instance.current
    const point = position ?? (focus?.precision === 'house' || focus?.precision === 'street' ? focus.point : null)
    if (!point || !leaflet) return
    const marker = circleMarker([point.latitude, point.longitude], {
      radius: 9, interactive: false, dashArray: position ? undefined : '4 4', fillOpacity: position ? 0.6 : 0.12,
    }).addTo(leaflet)
    return () => { marker.remove() }
  }, [position, focus, latitude, longitude, initialZoom])

  return (
    <>
      <div ref={container} tabIndex={0} aria-label="Bản đồ vị trí trại" style={{ height: 320, isolation: 'isolate' }} />
      {zoom < 16 && <small>Chạm bản đồ để phóng to khu vực trại, rồi đặt ghim.</small>}
      <OpBtn type="button" variant="ghost" disabled={zoom < 16} onClick={() => {
        const centerPoint = instance.current?.getCenter().wrap()
        if (centerPoint) onSelect({ latitude: centerPoint.lat, longitude: centerPoint.lng })
      }}>Ghim tại tâm bản đồ</OpBtn>
    </>
  )
}
