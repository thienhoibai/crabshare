import type { SettlementBreakdown } from '../api/api.gen'

/** Cua thất thoát không tính là chết nên hiện riêng; con tìm thấy lại sau kết luận còn phải đối soát. */
export const lostText = (b: SettlementBreakdown) =>
  `${b.lostCount ?? 0} con${b.lostFoundCount ? `, ${b.lostFoundCount} con đã tìm thấy lại, cần đối soát` : ''}`
