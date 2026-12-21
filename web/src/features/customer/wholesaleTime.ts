/* Giờ nhận của đơn mua sỉ: tính theo giờ Việt Nam, phút đi theo bước 10. */
export const MINUTES = [0, 10, 20, 30, 40, 50]
export const HOURS = Array.from({ length: 24 }, (_, h) => h)
const VN_OFFSET = 7 * 3600000
const MINUTE_STEP = 10 * 60000
export const pad = (n: number) => String(n).padStart(2, '0')

export interface ReceiveParts { date: string; hour: number; minute: number }

/** Ngày, giờ, phút theo giờ Việt Nam của mốc 10 phút gần nhất không sớm hơn `at`. */
export const vietnamParts = (at: number): ReceiveParts => {
  const d = new Date(Math.ceil(at / MINUTE_STEP) * MINUTE_STEP + VN_OFFSET)
  return { date: d.toISOString().slice(0, 10), hour: d.getUTCHours(), minute: d.getUTCMinutes() }
}
export const vietnamMs = ({ date, hour, minute }: ReceiveParts) => Date.parse(`${date}T${pad(hour)}:${pad(minute)}:00+07:00`)
export const vietnamIso = ({ date, hour, minute }: ReceiveParts) => `${date}T${pad(hour)}:${pad(minute)}:00+07:00`
export const holdText = (minutes: number) => minutes % 60 === 0 ? `${minutes / 60} giờ` : `${minutes} phút`
