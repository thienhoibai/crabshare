import { importLibrary, setOptions } from '@googlemaps/js-api-loader'

export const googleMapsKey = import.meta.env.VITE_GOOGLE_MAPS_API_KEY?.trim()
if (googleMapsKey) setOptions({ key: googleMapsKey, language: 'vi', region: 'VN', v: 'quarterly' })

export async function loadGoogleMap() {
  const [maps] = await Promise.all([importLibrary('maps'), importLibrary('marker')])
  return maps
}
