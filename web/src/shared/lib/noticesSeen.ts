/* Mốc xem thông báo gần nhất của người nuôi, lưu trên thiết bị này. Dùng giờ máy chủ (asOf) để không lệch theo đồng hồ của máy. */
const key = (userId: number) => `crabshare.operator-notices-seen.${userId}`

export function readNoticesSeen(userId: number | undefined): string | undefined {
  try {
    return userId === undefined ? undefined : localStorage.getItem(key(userId)) ?? undefined
  } catch {
    return undefined
  }
}

export function markNoticesSeen(userId: number | undefined, asOf: string) {
  try {
    if (userId !== undefined) localStorage.setItem(key(userId), asOf)
  } catch {
    // Trình duyệt chặn lưu trữ: chuông vẫn đếm lại từ đầu, không mất thông báo nào.
  }
}
