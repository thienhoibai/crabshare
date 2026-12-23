/** Số trên giấy chứng nhận hộ kinh doanh: bỏ khoảng trắng, chữ cái viết hoa. Khớp với VnTaxRules.NormalizeHouseholdRegNo ở backend. */
export function normalizeHouseholdRegNo(raw: string): string {
  return raw.replace(/\s/g, '').toUpperCase()
}

/** Ba dạng còn lưu hành: 12 chữ số (trùng CCCD chủ hộ), 10 chữ số, hoặc kiểu 61A8000214. Khớp với VnTaxRules.IsHouseholdRegNo ở backend. */
export function householdRegNoError(raw: string, taxCode: string): string | undefined {
  const regNo = normalizeHouseholdRegNo(raw)
  if (!regNo) return 'Vui lòng nhập số giấy chứng nhận đăng ký kinh doanh.'
  if (/^\d{12}$/.test(regNo)) return regNo === taxCode.trim() ? undefined : 'Số giấy chứng nhận 12 chữ số phải trùng với số CCCD của chủ hộ.'
  if (/^(?:\d{10}|\d{2}[A-Z]8\d{6})$/.test(regNo)) return undefined
  return 'Số giấy chứng nhận chưa đúng dạng. Nhập như trên giấy, ví dụ 61A8000214, hoặc 10 chữ số, hoặc 12 chữ số.'
}
