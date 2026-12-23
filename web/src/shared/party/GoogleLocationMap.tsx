import { useEffect, useRef, useState } from 'react'
import type { LocationMapProps, MapPosition } from './LocationMap'
import { loadGoogleMap } from './googleMaps'
import { PinMapFoot } from './PinMapFoot'

const latLng = (p: MapPosition) => ({ lat: p.latitude, lng: p.longitude })

export default function GoogleLocationMap({ label, readOnly = false, height = 320, center, initialZoom, focusPoint, wardView, position,
  disabled, onSelect, onFailure }: LocationMapProps & { onFailure: () => void }) {
  const container = useRef<HTMLDivElement>(null)
  const [map, setMap] = useState<google.maps.Map | null>(null)
  const [zoom, setZoom] = useState(initialZoom)
  const initial = useRef({ center: latLng(center), zoom: initialZoom })

  useEffect(() => {
    let active = true
    const auth = window as Window & { gm_authFailure?: () => void }
    const previous = auth.gm_authFailure
    const fail = () => { previous?.(); if (active) onFailure() }
    auth.gm_authFailure = fail
    let instance: google.maps.Map | undefined
    loadGoogleMap().then(({ Map }) => {
      if (!active || !container.current) return
      instance = new Map(container.current, { ...initial.current, minZoom: 2, maxZoom: 19,
        mapTypeControl: false, streetViewControl: false, clickableIcons: false })
      setMap(instance)
    }).catch(() => { if (active) onFailure() })
    return () => {
      active = false
      if (auth.gm_authFailure === fail) auth.gm_authFailure = previous
      if (instance) google.maps.event.clearInstanceListeners(instance)
    }
  }, [onFailure])

  useEffect(() => {
    if (!map) return
    map.setCenter({ lat: center.latitude, lng: center.longitude })
    map.setZoom(initialZoom)
  }, [map, center.latitude, center.longitude, initialZoom])

  useEffect(() => {
    if (!map || !focusPoint) return
    map.setCenter(latLng(focusPoint))
    map.setZoom(wardView ? 14 : 17)
  }, [map, focusPoint, wardView, center.latitude, center.longitude, initialZoom])

  useEffect(() => {
    if (!map) return
    const zoomChanged = map.addListener('zoom_changed', () => setZoom(map.getZoom() ?? initialZoom))
    setZoom(map.getZoom() ?? initialZoom)
    const click = map.addListener('click', (event: google.maps.MapMouseEvent) => {
      if (readOnly || disabled || !event.latLng) return
      if ((map.getZoom() ?? 0) < 16) {
        map.setCenter(event.latLng)
        map.setZoom(16)
      } else onSelect({ latitude: event.latLng.lat(), longitude: event.latLng.lng() })
    })
    return () => { zoomChanged.remove(); click.remove() }
  }, [map, onSelect, disabled, readOnly, initialZoom])

  useEffect(() => {
    const point = position ?? (wardView ? null : focusPoint)
    if (!map || !point) return
    const marker = new google.maps.Marker({ map, position: latLng(point), clickable: false, opacity: position ? 1 : 0.6 })
    return () => marker.setMap(null)
  }, [map, position, focusPoint, wardView])

  const canvas = <div ref={container} aria-label={label} style={{ height, isolation: 'isolate' }} />
  if (readOnly) return canvas
  return (
    <>
      <div className="pin-map__canvas">
        {canvas}
        {map && zoom >= 16 && <span className={`pin-map__aim ${position ? 'is-pinned' : ''}`} aria-hidden="true" />}
      </div>
      <PinMapFoot pinned={!!position} ready={!!map && zoom >= 16} disabled={disabled}
        onNationwide={() => map?.fitBounds({ south: 6.8, west: 102, north: 23.4, east: 117.4 }, 16)}
        onPin={() => {
          const point = map?.getCenter()
          if (point) onSelect({ latitude: point.lat(), longitude: point.lng() })
        }} />
    </>
  )
}
