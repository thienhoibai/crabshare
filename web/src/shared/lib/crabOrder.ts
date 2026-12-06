import type { CrabUnitResponse } from '../api/api.gen'

/**
 * Thứ tự 1-based (#1, #2, #3...) của từng con cua đạt theo thời điểm kiểm trong cùng một phiếu nhận (lotCode).
 * Tính trên toàn bộ danh sách cua của Lô (kể cả con đã xếp hộp) để số thứ tự không bị nhảy khi con trước đã vào hộp,
 * giúp màn hình QC (IncomingReceiptPage) và màn hình Xếp hộp của người nuôi (AssignBoxDialog) luôn khớp cùng một số.
 */
export function crabReceiptOrder(
  crabs: readonly Pick<CrabUnitResponse, 'crabCode' | 'lotCode' | 'receivedAt'>[],
): Map<string, number> {
  const byLot = new Map<string, Pick<CrabUnitResponse, 'crabCode' | 'lotCode' | 'receivedAt'>[]>()
  for (const c of crabs) {
    const key = c.lotCode || ''
    const list = byLot.get(key)
    if (list) list.push(c)
    else byLot.set(key, [c])
  }
  const order = new Map<string, number>()
  for (const list of byLot.values()) {
    const sorted = [...list].sort((a, b) => {
      const ta = Date.parse(a.receivedAt)
      const tb = Date.parse(b.receivedAt)
      if (Number.isNaN(ta) || Number.isNaN(tb)) return 0
      return ta - tb
    })
    sorted.forEach((c, idx) => order.set(c.crabCode, idx + 1))
  }
  return order
}
