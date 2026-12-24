/* Buổi kiểm thu hoạch của Lô lưu nuôi (GET /api/batches/{code}/harvest-visit): lịch, người kiểm, điểm danh, tạm dừng, sự cố.
   Máy chủ trả sẵn quyền thao tác (canRespond, canCheckIn, …); web chỉ hiện đúng nút, không tự suy quy tắc. */
import type { HarvestVisitView } from '../api/api.gen'
import { useGet } from '../api/hooks'

export const harvestVisitPath = (code: string) => `/api/batches/${encodeURIComponent(code)}/harvest-visit`

export function useHarvestVisit(code: string, enabled = true) {
  return useGet<HarvestVisitView>(enabled ? harvestVisitPath(code) : null, undefined, { refetchInterval: 15_000, retry: false })
}

const vnTime = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' })
const vnDay = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', day: '2-digit', month: '2-digit', year: 'numeric' })

export const atTime = (iso: string) => vnTime.format(new Date(iso))

/** "08:00–10:00 · 29/09/2026", hoặc điều phối khẩn khi buổi không gắn khung giờ. */
export function visitWhen(v: Pick<HarvestVisitView, 'scheduledDate' | 'slotLabel'>) {
  if (!v.scheduledDate) return 'Chưa xếp lịch'
  const day = vnDay.format(new Date(`${v.scheduledDate}T00:00:00+07:00`))
  return v.slotLabel ? `${v.slotLabel} · ${day}` : `Điều phối khẩn · ${day}`
}

/** Trạng thái người kiểm, dùng cho cả người nuôi, người kiểm và Admin. */
export function inspectorState(v: HarvestVisitView): [text: string, tone: 'ok' | 'warn' | 'info' | 'danger'] {
  if (v.arrivedToday) return [`Đã có mặt lúc ${atTime(v.arrivedAt!)}`, 'ok']
  if (v.verificationPending) return ['Chờ Admin xác minh vị trí', 'warn']
  if (v.assignmentId === null) return ['Chưa phân được người kiểm', 'danger']
  if (v.responseStatus === 'Accepted') return ['Đã nhận lịch, chưa điểm danh', 'info']
  return ['Chờ người kiểm nhận lịch', 'warn']
}

export interface LocationSample {
  latitude: number
  longitude: number
  accuracyM: number
  sampledAt: string
}

/** Lấy vị trí đúng một lần khi người dùng bấm; không theo dõi liên tục. null khi bị từ chối quyền, không hỗ trợ hoặc lỗi. */
export function currentLocation(): Promise<LocationSample | null> {
  if (!('geolocation' in navigator)) return Promise.resolve(null)
  return new Promise((resolve) => navigator.geolocation.getCurrentPosition(
    ({ coords, timestamp }) => resolve({
      latitude: Number(coords.latitude.toFixed(6)),
      longitude: Number(coords.longitude.toFixed(6)),
      accuracyM: Math.round(coords.accuracy),
      sampledAt: new Date(timestamp).toISOString(),
    }),
    () => resolve(null),
    { enableHighAccuracy: true, maximumAge: 0, timeout: 15_000 },
  ))
}
