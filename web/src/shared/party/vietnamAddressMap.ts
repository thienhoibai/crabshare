import { geoJSON, tooltip, type Map as LeafletMap, type LatLngTuple, tileLayer } from 'leaflet'
import islandGeometry from './vietnam-island-geometry.json'
import 'maplibre-gl/dist/maplibre-gl.css'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?worker&url'
import type { ExpressionSpecification, StyleSpecification } from 'maplibre-gl'

// Representative label positions. The rectangles only select map labels, not administrative boundaries.
const archipelagos = [
  { name: 'Quần đảo Hoàng Sa', point: [16.5, 112.1] as LatLngTuple, extent: [111, 15.7, 113, 17.3] },
  { name: 'Quần đảo Trường Sa', point: [9.8, 114.3] as LatLngTuple, extent: [111.45, 6.8, 117.4, 12.1] },
]

// Label anchors in WGS84. Land and reef outlines come from a separate physical dataset.
const islandLabels: { name: string; point: LatLngTuple; minZoom: number; maxZoom?: number }[] = [
  ...archipelagos.map(group => ({ ...group, minZoom: 3, maxZoom: 8 })),
  { name: 'Đảo Phú Quốc', point: [10.23, 103.99], minZoom: 3 },
  { name: 'Đảo Bạch Long Vĩ', point: [20.13, 107.73], minZoom: 6 },
  { name: 'Đảo Cát Bà', point: [20.8, 106.99], minZoom: 7 },
  { name: 'Đảo Cồn Cỏ', point: [17.16, 107.34], minZoom: 6 },
  { name: 'Đảo Lý Sơn', point: [15.38, 109.12], minZoom: 6 },
  { name: 'Đảo Phú Quý', point: [10.52, 108.94], minZoom: 6 },
  { name: 'Đảo Côn Sơn', point: [8.69, 106.6], minZoom: 6 },
  { name: 'Đảo Thổ Chu', point: [9.31, 103.49], minZoom: 7 },
  { name: 'Đảo Phú Lâm', point: [16.833, 112.337], minZoom: 7 },
  { name: 'Đảo Hoàng Sa', point: [16.538, 111.606], minZoom: 9 },
  { name: 'Đảo Trường Sa', point: [8.644, 111.92], minZoom: 6 },
  { name: 'Đảo Song Tử Tây', point: [11.429, 114.33], minZoom: 7 },
  { name: 'Đảo Nam Yết', point: [10.18, 114.368], minZoom: 9 },
  { name: 'Đảo Sơn Ca', point: [10.376, 114.48], minZoom: 9 },
]

function addressMapStyle(style: StyleSpecification) {
  // For address picking, draw ordinary land borders beneath the opaque water fill.
  // This also masks offshore segments whose source features lack a maritime flag.
  const landBorders = style.layers.filter(layer => layer.type === 'line' &&
    layer['source-layer'] === 'boundary' && ['boundary_2', 'boundary_3'].includes(layer.id))
  style.layers = style.layers.filter(layer => !('source-layer' in layer && layer['source-layer'] === 'boundary'))
  const water = style.layers.findIndex(layer => layer.type === 'fill' && layer.id === 'water')
  if (water >= 0) style.layers.splice(water, 0, ...landBorders)

  const area: GeoJSON.MultiPolygon = {
    type: 'MultiPolygon',
    coordinates: archipelagos.map(({ extent: [w, s, e, n] }) => [[[w, s], [e, s], [e, n], [w, n], [w, s]]]),
  }
  for (const layer of style.layers) {
    if (layer.type !== 'symbol' || !layer.layout?.['text-field']) continue
    if (!['place', 'water_name', 'poi'].includes(layer['source-layer'] ?? '')) continue
    const original = layer.layout['text-field']
    const vietnamese: ExpressionSpecification = ['coalesce', ['get', 'name:vi'], ['get', 'name_vi'], '']
    // Resolve known sea names before the regional fallback, including tiles with only a local name.
    const label = ['case', ['within', area],
      ['match', vietnamese, ['Quần đảo Hoàng Sa', 'Hoàng Sa', 'Quần đảo Trường Sa', 'Trường Sa'], '', vietnamese],
      ['case', ['!=', vietnamese, ''], vietnamese, original]] as ExpressionSpecification
    layer.layout['text-field'] = layer['source-layer'] === 'water_name'
      ? ['match', ['downcase', ['coalesce', ['get', 'name:en'], ['get', 'name_en'], ['get', 'name'], '']],
        ['gulf of tonkin', 'tonkin gulf', 'beibu gulf', '北部湾', '北部灣', '北部湾 vịnh bắc bộ', 'vịnh bắc bộ'], 'Vịnh Bắc Bộ',
        ['south china sea', '南海', 'biển đông'], 'Biển Đông',
        ['gulf of thailand', 'gulf of siam', 'vịnh thái lan'], 'Vịnh Thái Lan', label]
      : label
  }
  return style
}

export function addVietnamAddressMap(map: LeafletMap) {
  const controller = new AbortController()
  const outlines = geoJSON(islandGeometry as GeoJSON.FeatureCollection, {
    interactive: false,
    attribution: '<a href="https://www.naturalearthdata.com/">Natural Earth</a>',
    style: feature => feature?.properties.kind === 'reef'
      ? { className: 'vn-reef', color: '#43a5b8', weight: 2, opacity: 0.9, fill: false }
      : { className: 'vn-island-land', color: '#39817a', weight: 1.8, fillColor: '#e8e5c7', fillOpacity: 1 },
  })
  let imageFocus: LatLngTuple | undefined
  const labels = islandLabels.map(({ name, point, minZoom, maxZoom }) => {
    const link = document.createElement('button')
    link.type = 'button'
    link.textContent = name
    link.title = 'Phóng tới ' + name
    link.onclick = event => {
      event.stopPropagation()
      const group = archipelagos.find(item => item.name === name)
      if (group) {
        const [w, s, e, n] = group.extent
        // The archipelago label is in open water. Frame its islands instead of zooming into that point.
        map.fitBounds([[s, w], [n, e]], { padding: [12, 12], maxZoom: 8 })
      } else {
        imageFocus = point
        map.setView(point, name === 'Đảo Phú Quốc' ? 10 : 14, { animate: false })
        updateIslands()
      }
    }
    return { minZoom, maxZoom: maxZoom ?? 19,
      layer: tooltip({ permanent: true, direction: 'bottom', offset: [0, 2], interactive: false,
        className: 'vn-archipelago' }).setLatLng(point).setContent(link) }
  })
  const imagery = tileLayer('https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}', {
    maxZoom: 19, maxNativeZoom: 18, noWrap: true, zIndex: 350, attribution: 'Imagery © Esri and contributors',
  })
  let imageryOnly = false
  function updateIslands() {
    const zoom = map.getZoom(), center = map.getCenter()
    const offshore = archipelagos.some(({ extent: [w, s, e, n] }) =>
      center.lng >= w && center.lng <= e && center.lat >= s && center.lat <= n)
    if (zoom < 10 || (imageFocus && !map.getBounds().contains(imageFocus))) imageFocus = undefined
    if (imageryOnly || (zoom >= 10 && (offshore || imageFocus))) imagery.addTo(map)
    else imagery.remove()
    if (zoom >= 3 && zoom < 10) outlines.addTo(map)
    else outlines.remove()
    for (const { layer, minZoom, maxZoom } of labels) {
      if (zoom >= minZoom && zoom <= maxZoom && map.getBounds().pad(0.15).contains(layer.getLatLng()!)) layer.addTo(map)
      else layer.remove()
    }
  }
  updateIslands()
  map.on('zoomend moveend', updateIslands)

  async function addBase() {
    try {
      const [response, { maplibreGL }, { setWorkerUrl }] = await Promise.all([
        fetch('https://tiles.openfreemap.org/styles/liberty', { signal: controller.signal }),
        import('@maplibre/maplibre-gl-leaflet'),
        import('maplibre-gl'),
      ])
      if (!response.ok) throw new Error('Map style unavailable')
      const style: StyleSpecification = await response.json()
      if (controller.signal.aborted) return
      const check = document.createElement('canvas').getContext('webgl2')
      if (!check) throw new Error('WebGL unavailable')
      check.getExtension('WEBGL_lose_context')?.loseContext()
      setWorkerUrl(workerUrl)
      maplibreGL({ style: addressMapStyle(style), interactive: false, attributionControl: false }).addTo(map)
      map.attributionControl.addAttribution('<a href="https://openfreemap.org/">OpenFreeMap</a> · <a href="https://openmaptiles.org/">OpenMapTiles</a> · © <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a>')
    } catch {
      if (controller.signal.aborted) return
      // Imagery has no baked-in place names. Leaflet can still pick a pin without WebGL.
      imageryOnly = true
      updateIslands()
    }
  }
  void addBase()
  return () => { controller.abort(); map.off('zoomend moveend', updateIslands) }
}
