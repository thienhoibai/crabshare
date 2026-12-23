/** Tên in trên thẻ ngân hàng: viết hoa, không dấu, một khoảng trắng giữa các chữ. */
export function plainLegalName(name: string): string {
  return name.trim().replaceAll('đ', 'd').replaceAll('Đ', 'D').normalize('NFD').replace(/\p{Mn}/gu, '').toUpperCase().replace(/\s+/g, ' ')
}

/** Cùng cách so tên với LegalNames.Match ở backend; kết quả chính thức vẫn do máy chủ trả. */
export function sameLegalName(expected: string, actual: string): boolean {
  return !!expected.trim() && plainLegalName(expected) === plainLegalName(actual)
}
