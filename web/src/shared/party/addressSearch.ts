import type { MapPosition } from './LocationMap'

type Hit = {
  lat: string
  lon: string
  name?: string
  category?: string
  display_name?: string
  address?: { house_number?: string; road?: string; pedestrian?: string; footway?: string; path?: string; suburb?: string; quarter?: string }
}

async function lookup(query: string, signal: AbortSignal) {
  const params = new URLSearchParams({ q: query, format: 'jsonv2', countrycodes: 'vn', addressdetails: '1', limit: '5', 'accept-language': 'vi' })
  const response = await fetch(`https://nominatim.openstreetmap.org/search?${params}`, { signal, headers: { Accept: 'application/json' } })
  if (!response.ok) throw new Error('Map search unavailable')
  return await response.json() as Hit[]
}

function point(hit: Hit): MapPosition | null {
  const latitude = Number(hit.lat), longitude = Number(hit.lon)
  return hit.lat && hit.lon && Number.isFinite(latitude) && Math.abs(latitude) <= 90 && Number.isFinite(longitude) && Math.abs(longitude) <= 180
    ? { latitude, longitude } : null
}

export async function geocodeNominatim(query: string) {
  try {
    const [first] = await lookup(query, AbortSignal.timeout(2500))
    return first ? point(first) : null
  } catch {
    return null
  }
}

const roadKey = (text: string) => text.toLocaleLowerCase('vi').normalize('NFD').replace(/\p{Diacritic}/gu, '')
  .replaceAll('đ', 'd').replace(/^(?:duong\s+)?(?:so\s+)?/, '').replace(/[^a-z0-9]/g, '')
const wardKey = (text: string) => roadKey(text.replace(/^(phường|xã|đặc khu)\s+/iu, ''))

export async function searchVnAddress(streetLine: string, locality: string, signal: AbortSignal) {
  // Tách “Số 40, đường 6A” hoặc “9/2, Đào Trinh Nhất”, giữ nguyên số hẻm.
  const street = streetLine.trim()
  const parts = /^(?:số\s+)?(\d+[a-z]?(?:[/-]\d+[a-z]?)*)(?:\s*,\s*|\s+)(.+)$/iu.exec(street)
  const house = parts?.[1]
  const road = parts?.[2]?.trim() ?? street
  const queries = (house ? [`${house} ${road}`, road] : [road]).map(line => ({
    query: [line, locality, 'Việt Nam'].filter(Boolean).join(', '), wardOnly: false,
  }))
  const selectedWard = locality.split(',')[0].trim()
  if (/^(phường|xã|đặc khu)\s/iu.test(selectedWard)) queries.push({ query: locality + ', Việt Nam', wardOnly: true })
  for (const [i, { query, wardOnly }] of queries.entries()) {
    if (i > 0) {
      // Giãn hai lần gọi của cùng một lượt tìm trên dịch vụ Nominatim công cộng.
      await new Promise(resolve => window.setTimeout(resolve, 1100))
      signal.throwIfAborted()
    }
    const hits = await lookup(query, AbortSignal.any([signal, AbortSignal.timeout(8000)]))
    for (const hit of hits) {
      const location = point(hit)
      if (!location) continue
      if (wardOnly) {
        if ((hit.category === 'boundary' || hit.category === 'place') && wardKey(hit.name ?? '') === wardKey(selectedWard))
          return { location, precision: 'ward' as const, label: selectedWard }
        continue
      }
      const streetName = hit.address?.road || hit.address?.pedestrian || hit.address?.footway || hit.address?.path || (hit.category === 'highway' ? hit.name : '')
      if (!streetName || roadKey(streetName) !== roadKey(road)) continue
      const resultWard = [hit.address?.suburb, hit.address?.quarter].find(part => part && /^(phường|xã|đặc khu)\s/iu.test(part))
      if (resultWard && /^(phường|xã|đặc khu)\s/iu.test(selectedWard) && roadKey(resultWard) !== roadKey(selectedWard)) continue
      const exactHouse = !!house && hit.address?.house_number?.toLowerCase() === house.toLowerCase()
      return { location, precision: exactHouse ? 'house' as const : 'street' as const, label: hit.display_name || streetName }
    }
  }
  return null
}

export function getBrowserPosition(options: PositionOptions): Promise<MapPosition> {
  return new Promise((resolve, reject) => {
    navigator.geolocation.getCurrentPosition(
      (p) => resolve({ latitude: p.coords.latitude, longitude: p.coords.longitude }),
      (err) => reject(err),
      options,
    )
  })
}
