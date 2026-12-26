import { replaceSize } from '../../shared/api/useSizeName'

type LotCount = { available: number; minOrderCrabs: number; lastPackCrabs?: number }

/** Lô còn từ mức này trở xuống (Admin đặt) thì phần còn lại là gói cuối, bán nguyên gói. */
export const isLastPack = (lot: LotCount) => lot.available > 0 && lot.available <= Math.max(lot.minOrderCrabs - 1, lot.lastPackCrabs ?? 0)

/** Số con đặt được: từ mức tối thiểu, để lại bao nhiêu cũng được; gói cuối thì mua cả gói. Trả câu giải thích, null khi hợp lệ. Máy chủ kiểm tra lại cùng luật. */
export function quantityProblem(crabs: number, lot: LotCount): string | null {
  if (crabs > lot.available) return `Lô chỉ còn ${lot.available} con.`
  if (crabs === lot.available) return null
  if (isLastPack(lot)) return `Lô chỉ còn gói cuối ${lot.available} con, bán nguyên gói.`
  return crabs < lot.minOrderCrabs ? `Mỗi đơn tối thiểu ${lot.minOrderCrabs} con.` : null
}

export interface WholesaleChoice { specCode: string; crabs: number }

/** Gợi ý chia đôi đơn: số con từng loại của đợt 1, tổng đợt 1 bằng nửa đơn (làm tròn xuống). Phần còn lại là đợt 2. */
export function halfSplit(lines: WholesaleChoice[]): Record<string, number> {
  let seen = 0
  return Object.fromEntries(lines.map(l => {
    const before = Math.floor(seen / 2)
    seen += l.crabs
    return [l.specCode, Math.floor(seen / 2) - before]
  }))
}

/** Đường dẫn sang bước chốt đơn: số con từng loại đi theo địa chỉ để tải lại trang vẫn giữ nguyên lựa chọn. */
export const wholesaleHref = (batchCode: string, lines: WholesaleChoice[]) =>
  `/customer/direct-sales/wholesale/${encodeURIComponent(batchCode)}?lines=${lines.map(l => `${encodeURIComponent(l.specCode)}:${l.crabs}`).join(',')}`

/** Đọc lại số con từng loại từ đường dẫn; bỏ dòng sai định dạng hoặc không dương. */
export function parseWholesaleLines(text: string | null): WholesaleChoice[] {
  return (text ?? '').split(',').flatMap(part => {
    const at = part.lastIndexOf(':')
    const crabs = Number(part.slice(at + 1))
    return at > 0 && Number.isInteger(crabs) && crabs > 0 ? [{ specCode: decodeURIComponent(part.slice(0, at)), crabs }] : []
  })
}

/**
 * Tên loại cua hiển thị cho khách: thay chữ cỡ (M, L, XL…) bằng khoảng cân, ví dụ
 * "Cua thịt size L chắc thịt" → "Cua thịt 300–<350 g chắc thịt". Chưa có khoảng cân thì giữ tên gốc.
 */
export function wholesaleItemName(name: string, size: string, sizeName: (size: string) => string): string {
  const range = sizeName(size)
  if (!range || /^size /i.test(range)) return name
  return replaceSize(name, range)
}
