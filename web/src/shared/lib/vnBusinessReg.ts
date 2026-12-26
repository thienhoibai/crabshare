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

/** 12 số là CCCD chủ hộ (hộ kinh doanh), 10 số là mã số doanh nghiệp (Luật 108/2025/QH15, Thông tư 90/2026/TT-BTC). */
export function partyTypeOfTaxCode(taxCode: string): 'Household' | 'Company' | null {
  const clean = taxCode.trim()
  if (/^[0-9]{12}$/.test(clean)) return 'Household'
  if (/^[0-9]{10}$/.test(clean)) return 'Company'
  return null
}

export function taxCodeError(taxCode: string, legalName: string): string | undefined {
  const type = partyTypeOfTaxCode(taxCode)
  if (!type) return 'Nhập 12 số CCCD của chủ hộ, hoặc 10 số mã số thuế của doanh nghiệp.'
  // Hộ kinh doanh trước 2026 có mã số thuế 10 số; để lọt thì hồ sơ bị nhận nhầm thành doanh nghiệp.
  if (type === 'Company' && /^\s*(hộ kinh doanh|hkd)(\s|$)/iu.test(legalName.normalize('NFC')))
    return 'Hộ kinh doanh dùng 12 số CCCD của chủ hộ, không dùng mã số thuế 10 số cũ.'
  return undefined
}
