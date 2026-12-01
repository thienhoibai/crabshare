import { useEffect, useRef } from 'react'
import { circleMarker, map, tileLayer, type Map as LeafletMap } from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { OpBtn } from '../../shared/ui/console'

export type FarmPosition = { latitude: number; longitude: number }

export default function FarmLocationMap({ center, initialZoom, devicePosition, position, onSelect }: {
  center: FarmPosition
  initialZoom: number
  devicePosition: FarmPosition | null
  position: FarmPosition | null
  onSelect: (position: FarmPosition) => void
}) {
  const container = useRef<HTMLDivElement>(null)
  const instance = useRef<LeafletMap | null>(null)
  const { latitude, longitude } = center

  useEffect(() => {
    if (!container.current) return
    const leaflet = map(container.current, { maxBounds: [[-85, -180], [85, 180]] })
      .setView([latitude, longitude], initialZoom)
    instance.current = leaflet
    tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
      maxZoom: 19,
      noWrap: true,
      attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>',
    }).addTo(leaflet)
    leaflet.on('click', ({ latlng }) => onSelect({ latitude: latlng.lat, longitude: latlng.wrap().lng }))
    return () => {
      leaflet.remove()
      instance.current = null
    }
  }, [latitude, longitude, initialZoom, onSelect])

  useEffect(() => {
    if (devicePosition) instance.current?.setView([devicePosition.latitude, devicePosition.longitude], 17)
  }, [devicePosition, latitude, longitude, initialZoom])

  useEffect(() => {
    const leaflet = instance.current
    if (!position || !leaflet) return
    const marker = circleMarker([position.latitude, position.longitude], { radius: 9, interactive: false }).addTo(leaflet)
    return () => { marker.remove() }
  }, [position, latitude, longitude, initialZoom])

  return (
    <>
      <div ref={container} tabIndex={0} aria-label="Bản đồ vị trí trại" style={{ height: 320, isolation: 'isolate' }} />
      <OpBtn type="button" variant="ghost" onClick={() => {
        const centerPoint = instance.current?.getCenter().wrap()
        if (centerPoint) onSelect({ latitude: centerPoint.lat, longitude: centerPoint.lng })
      }}>Ghim tại tâm bản đồ</OpBtn>
    </>
  )
}
