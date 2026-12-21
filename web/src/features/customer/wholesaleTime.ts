/* Giờ nhận của đơn mua sỉ: tính theo giờ Việt Nam, chỉ trong khung giờ nhận và theo bước phút do Admin cấu hình (đi kèm từng Lô). */
const VN_OFFSET = 7 * 3600000
export const pad = (n: number) => String(n).padStart(2, '0')

export interface ReceiveParts { date: string; hour: number; minute: number }
/** Khung giờ nhận lấy từ API: mở từ giờ nào, đóng lúc mấy giờ (mốc cuối chỉ nhận đúng giờ tròn), mỗi bao nhiêu phút một mốc. */
export interface ReceiveWindow { openHour: number; closeHour: number; step: number }

export const vietnamMs = ({ date, hour, minute }: ReceiveParts) => Date.parse(`${date}T${pad(hour)}:${pad(minute)}:00+07:00`)
export const vietnamIso = ({ date, hour, minute }: ReceiveParts) => `${date}T${pad(hour)}:${pad(minute)}:00+07:00`
export const holdText = (minutes: number) => minutes % 60 === 0 ? `${minutes / 60} giờ` : `${minutes} phút`

/** Các giờ có thể chọn trong ngày. */
export const receiveHours = (w: ReceiveWindow) => Array.from({ length: w.closeHour - w.openHour + 1 }, (_, i) => w.openHour + i)
/** Các phút có thể chọn trong một giờ: mốc đóng cửa chỉ có phút 00. */
export const receiveMinutes = (w: ReceiveWindow, hour: number) =>
  hour >= w.closeHour ? [0] : Array.from({ length: Math.ceil(60 / w.step) }, (_, i) => i * w.step).filter(m => m < 60)

const dateOf = (ms: number) => new Date(ms + VN_OFFSET).toISOString().slice(0, 10)

/** Mốc nhận hợp lệ gần nhất không sớm hơn `at`; ngoài khung giờ thì chuyển sang giờ mở cửa của ngày kế tiếp. */
export const firstReceiveSlot = (at: number, w: ReceiveWindow): ReceiveParts => {
  const day = dateOf(at)
  for (let offset = 0; offset < 3; offset++) {
    const date = dateOf(Date.parse(`${day}T00:00:00+07:00`) + offset * 86400000)
    for (const hour of receiveHours(w)) for (const minute of receiveMinutes(w, hour)) {
      if (vietnamMs({ date, hour, minute }) >= at) return { date, hour, minute }
    }
  }
  return { date: day, hour: w.openHour, minute: 0 }
}

/** Mốc này có chọn được không: không sớm hơn giờ nhận sớm nhất. */
export const receiveAllowed = (parts: ReceiveParts, earliest: number) => vietnamMs(parts) >= earliest

/** Giờ chọn được khi đã có ngày: nếu cả giờ không còn mốc nào hợp lệ thì tắt cả giờ. */
export const hourAllowed = (date: string, hour: number, w: ReceiveWindow, earliest: number) =>
  receiveMinutes(w, hour).some(minute => receiveAllowed({ date, hour, minute }, earliest))
