import { useEffect, useRef, useState } from 'react'
import { circleMarker, map, type Map as LeafletMap, type LeafletMouseEvent } from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { addVietnamAddressMap } from './vietnamAddressMap'
import { OpBtn } from '../ui/console'

import type { LocationMapProps } from './LocationMap'

export default function LeafletLocationMap({ label, readOnly = false, height = 320, disabled, center, initialZoom, focusPoint, wardView, position, onSelect, returnLabel = 'Về vị trí trại', hideNationwide }: Omit<LocationMapProps, 'onSelect'> & {
  onSelect?: LocationMapProps['onSelect']; returnLabel?: string; hideNationwide?: boolean
}) {
  const container = useRef<HTMLDivElement>(null)
  const instance = useRef<LeafletMap | null>(null)
  const [zoom, setZoom] = useState(initialZoom)
  const { latitude, longitude } = center

  useEffect(() => {
    if (!container.current) return
    const leaflet = map(container.current, { minZoom: 2, maxZoom: 19, maxBounds: [[-85, -180], [85, 180]] })
      .setView([latitude, longitude], initialZoom)
    instance.current = leaflet
    setZoom(leaflet.getZoom())
    leaflet.on('zoomend', () => setZoom(leaflet.getZoom()))
    const disposeBase = addVietnamAddressMap(leaflet)
    return () => {
      disposeBase()
      leaflet.remove()
      instance.current = null
    }
  }, [latitude, longitude, initialZoom])

  useEffect(() => {
    const leaflet = instance.current
    if (!leaflet || disabled || readOnly) return
    const choose = ({ latlng }: LeafletMouseEvent) => {
      if (leaflet.getZoom() < 16) { leaflet.setView(latlng, 16); return }
      onSelect?.({ latitude: latlng.lat, longitude: latlng.wrap().lng })
    }
    leaflet.on('click', choose)
    return () => { leaflet.off('click', choose) }
  }, [disabled, readOnly, onSelect, latitude, longitude, initialZoom])

  useEffect(() => {
    if (focusPoint) instance.current?.setView([focusPoint.latitude, focusPoint.longitude], wardView ? 14 : 17)
  }, [focusPoint, wardView, latitude, longitude, initialZoom])

  useEffect(() => {
    const leaflet = instance.current
    const point = position ?? (wardView ? null : focusPoint)
    if (!point || !leaflet) return
    const marker = circleMarker([point.latitude, point.longitude], { radius: 9, interactive: false,
      dashArray: position ? undefined : '4 4', fillOpacity: position ? 0.6 : 0.12 }).addTo(leaflet)
    return () => { marker.remove() }
  }, [position, focusPoint, wardView, latitude, longitude, initialZoom])

  return (
    <>
      <div ref={container} tabIndex={0} aria-label={label} style={{ height, isolation: 'isolate' }} />
      {!hideNationwide && <OpBtn type="button" variant="ghost" onClick={() => instance.current?.fitBounds([[6.8, 102], [23.4, 117.4]], { padding: [16, 16] })}>Xem toàn Việt Nam</OpBtn>}
      {readOnly && position && <OpBtn type="button" variant="ghost" onClick={() => instance.current?.setView([position.latitude, position.longitude], initialZoom)}>{returnLabel}</OpBtn>}
      {!readOnly && <>
        {zoom < 16 && <small>Chạm để phóng to, rồi đặt ghim đúng vị trí.</small>}
        <OpBtn type="button" variant="ghost" disabled={disabled || zoom < 16} onClick={() => {
          const centerPoint = instance.current?.getCenter().wrap()
          if (centerPoint) onSelect?.({ latitude: centerPoint.lat, longitude: centerPoint.lng })
        }}>Ghim tại tâm bản đồ</OpBtn>
      </>}
    </>
  )
}
