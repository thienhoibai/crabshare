import { useEffect, useRef, useState } from 'react'
import { circleMarker, map, tileLayer, type Map as LeafletMap } from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { OpBtn } from '../ui/console'

export type MapPosition = { latitude: number; longitude: number }

export default function LocationMap({ center, initialZoom, focusPoint, position, onSelect }: {
  center: MapPosition
  initialZoom: number
  focusPoint: MapPosition | null
  position: MapPosition | null
  onSelect: (position: MapPosition) => void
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
      if (leaflet.getZoom() < 16) { leaflet.setView(latlng, 16); return }
      onSelect({ latitude: latlng.lat, longitude: latlng.wrap().lng })
    })
    return () => {
      leaflet.remove()
      instance.current = null
    }
  }, [latitude, longitude, initialZoom, onSelect])

  useEffect(() => {
    if (focusPoint) instance.current?.setView([focusPoint.latitude, focusPoint.longitude], 17)
  }, [focusPoint, latitude, longitude, initialZoom])

  useEffect(() => {
    const leaflet = instance.current
    if (!position || !leaflet) return
    const marker = circleMarker([position.latitude, position.longitude], { radius: 9, interactive: false }).addTo(leaflet)
    return () => { marker.remove() }
  }, [position, latitude, longitude, initialZoom])

  return (
    <>
      <div ref={container} tabIndex={0} aria-label="Bản đồ điểm nhận" style={{ height: 320, isolation: 'isolate' }} />
      {zoom < 16 && <small>Chạm để phóng to khu vực giao, rồi đặt ghim tại điểm nhận.</small>}
      <OpBtn type="button" variant="ghost" disabled={zoom < 16} onClick={() => {
        const centerPoint = instance.current?.getCenter().wrap()
        if (centerPoint) onSelect({ latitude: centerPoint.lat, longitude: centerPoint.lng })
      }}>Ghim tại tâm bản đồ</OpBtn>
    </>
  )
}
