/* Mã ngẫu nhiên do máy chủ sinh (con cua CU…, phiếu nhận GR…, đơn mua PO…, đơn hàng OD…): chữ loại + ít nhất 8 ký tự.
   Màn hình chỉ hiện 4 ký tự cuối: đủ để phân biệt vài dòng cạnh nhau và để đọc qua điện thoại; ô tìm kiếm vẫn ra với 4 ký tự này.
   Mã phải chép nguyên (nội dung chuyển khoản, số hợp đồng, mã truy xuất) thì không dùng hàm này. */
const RANDOM = /^(CU|PO|GR|LN|NL|HO|MS|GD|GT|QC|TT|CG|KN|QD|CN|DC|OD|BTT)[0-9A-HJKMNP-TV-Z]{8,12}$/
/* Số thứ tự cua ở trạm cân = mã Lô + số (P-2612-01-004); trong một Lô chỉ cần số cuối. */
const LOT_TAG = /^(?:[PTA]-\d{4}-\d{2,}|(?:B|GT)-[0-9A-Z]{8,})-(\d{3,})$/i

export function shortCode(code: string): string
export function shortCode(code: string | null | undefined): string | null | undefined
export function shortCode(code: string | null | undefined) {
  if (!code) return code
  const tag = LOT_TAG.exec(code)
  return tag ? `#${tag[1]}` : RANDOM.test(code) ? `#${code.slice(-4)}` : code
}

/** Tìm dòng theo mã người dùng gõ: nguyên mã, hoặc 4 ký tự cuối đang hiện trên màn hình (có hay không có dấu #) khi chỉ một dòng khớp. */
export function matchCode<T>(rows: readonly T[], typed: string, codeOf: (row: T) => string): T | null {
  const term = typed.trim().replace(/^#/, '').toUpperCase()
  if (!term) return null
  const exact = rows.find((r) => codeOf(r).toUpperCase() === term)
  if (exact || term.length < 4) return exact ?? null
  const ending = rows.filter((r) => codeOf(r).toUpperCase().endsWith(term))
  return ending.length === 1 ? ending[0] : null
}
