const VN_MOBILE_RE = /^0(?:3[2-9]|5[25689]|7[06-9]|8[1-9]|9[0-46-9])\d{7}$/
const VN_LANDLINE_RE = /^02\d{8,9}$/
const ALLOWED_PHONE_CHARS_RE = /^[0-9+\s.()-]+$/

/**
 * Chuẩn hoá số điện thoại Việt Nam về dạng quốc gia bắt đầu bằng 0 (vd: 0912345678, 02903812345).
 * Khớp với PhoneNumbers.TryNormalizeVietnam ở backend.
 */
export function normalizeVnPhone(raw: string): string | null {
  const typed = raw.trim()
  if (!typed || !ALLOWED_PHONE_CHARS_RE.test(typed)) return null
  if (typed.indexOf('+', 1) >= 0) return null
  const digits = typed.replace(/\D/g, '')
  const national =
    typed.startsWith('+') && digits.startsWith('84')
      ? `0${digits.slice(2)}`
      : digits.startsWith('84') && (digits.length === 11 || digits.length === 12)
        ? `0${digits.slice(2)}`
        : digits.startsWith('0')
          ? digits
          : null
  if (!national) return null
  if (!VN_MOBILE_RE.test(national) && !VN_LANDLINE_RE.test(national)) return null
  return national
}

/** Hiển thị gọn SĐT Việt Nam (0912 345 678) khi rời ô; giữ nguyên chuỗi nếu chưa hợp lệ để người dùng dễ sửa. */
export function formatVnPhone(raw: string): string {
  const normalized = normalizeVnPhone(raw)
  if (!normalized) return raw.trim()
  if (normalized.length === 10 && !normalized.startsWith('02')) {
    return `${normalized.slice(0, 4)} ${normalized.slice(4, 7)} ${normalized.slice(7)}`
  }
  if (normalized.length === 11 && normalized.startsWith('02')) {
    return `${normalized.slice(0, 4)} ${normalized.slice(4, 7)} ${normalized.slice(7)}`
  }
  return `${normalized.slice(0, 3)} ${normalized.slice(3, 6)} ${normalized.slice(6)}`
}

export function validateVnPhone(raw: string, requiredMessage = 'Nhập số điện thoại nhà cung cấp.'): string | undefined {
  if (!raw.trim()) return requiredMessage
  if (!normalizeVnPhone(raw)) {
    return 'Nhập số điện thoại Việt Nam hợp lệ (10 số di động đầu 03, 05, 07, 08, 09 hoặc máy bàn đầu 02).'
  }
  return undefined
}

export function normalizeSupplierName(raw: string): string {
  return raw.trim().replace(/\s+/g, ' ')
}

export function validateSupplierName(raw: string): string | undefined {
  const name = normalizeSupplierName(raw)
  if (!name) return 'Nhập tên nơi cung cấp cua.'
  if (name.length < 2) return 'Tên nhà cung cấp cần ít nhất 2 ký tự.'
  if (name.length > 200) return 'Tên nhà cung cấp tối đa 200 ký tự.'
  if (!/\p{L}/u.test(name)) return 'Tên nhà cung cấp phải có chữ cái, không chỉ gồm số hoặc ký tự đặc biệt.'
  return undefined
}
