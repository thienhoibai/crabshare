import { useEffect, useRef, useState, type ReactNode } from 'react'
import { circleMarker, divIcon, map, marker, type Map as LeafletMap, type LeafletMouseEvent } from 'leaflet'
import 'leaflet/dist/leaflet.css'
import { addVietnamAddressMap } from './vietnamAddressMap'
import { PinMapFoot } from './PinMapFoot'
import './address-pin-picker.css'

import type { LocationMapProps } from './LocationMap'

const PIN = divIcon({
  className: 'pin-map__pin',
  iconSize: [32, 40],
  iconAnchor: [16, 39],
  html: '<svg viewBox="0 0 32 40" aria-hidden="true"><path d="M16 1.5C8 1.5 2 7.5 2 15.3c0 9.7 14 23.2 14 23.2s14-13.5 14-23.2C30 7.5 24 1.5 16 1.5Z"/><circle cx="16" cy="15" r="5"/></svg>',
})

export default function LeafletLocationMap({ label, readOnly = false, height = 320, disabled, center, initialZoom, focusPoint, wardView, position, onSelect, returnLabel = 'Về vị trí trại', hideNationwide, link }: Omit<LocationMapProps, 'onSelect'> & {
  onSelect?: LocationMapProps['onSelect']; returnLabel?: string; hideNationwide?: boolean; link?: ReactNode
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
    const pin = position && !readOnly
      ? marker([point.latitude, point.longitude], { icon: PIN, interactive: false, keyboard: false })
      : circleMarker([point.latitude, point.longitude], { radius: 9, interactive: false,
        dashArray: position ? undefined : '4 4', fillOpacity: position ? 0.6 : 0.12 })
    pin.addTo(leaflet)
    return () => { pin.remove() }
  }, [position, readOnly, focusPoint, wardView, latitude, longitude, initialZoom])

  const canvas = <div ref={container} tabIndex={0} aria-label={label} style={{ height, isolation: 'isolate' }} />
  const showNationwide = () => instance.current?.fitBounds([[6.8, 102], [23.4, 117.4]], { padding: [16, 16] })

  if (!readOnly) return (
    <>
      <div className="pin-map__canvas">
        {canvas}
        {zoom >= 16 && <span className={`pin-map__aim ${position ? 'is-pinned' : ''}`} aria-hidden="true" />}
      </div>
      <PinMapFoot pinned={!!position} ready={zoom >= 16} disabled={disabled} onNationwide={showNationwide} onPin={() => {
        const centerPoint = instance.current?.getCenter().wrap()
        if (centerPoint) onSelect?.({ latitude: centerPoint.lat, longitude: centerPoint.lng })
      }}>{link}</PinMapFoot>
    </>
  )

  return (
    <>
      {canvas}
      {(position || !hideNationwide) && (
        <div className="pin-map__foot pin-map__foot--view">
          {position && <button type="button" onClick={() => instance.current?.setView([position.latitude, position.longitude], initialZoom)}>{returnLabel}</button>}
          {!hideNationwide && <button type="button" onClick={showNationwide}>Xem toàn Việt Nam</button>}
        </div>
      )}
    </>
  )
}
