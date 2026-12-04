const farmDate = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' })
const farmFullDate = new Intl.DateTimeFormat('vi-VN', {
  weekday: 'long',
  day: '2-digit',
  month: '2-digit',
  year: 'numeric',
  timeZone: 'Asia/Ho_Chi_Minh',
})

export const farmDay = (timestamp: string | number) => farmDate.format(new Date(timestamp))
export const farmDayLabel = (timestamp: string | number) => {
  const formatted = farmFullDate.format(new Date(timestamp))
  return formatted.charAt(0).toUpperCase() + formatted.slice(1)
}
export const dayMs = 86_400_000
export const dayStart = (date: string) => Date.parse(`${date}T00:00:00+07:00`)
