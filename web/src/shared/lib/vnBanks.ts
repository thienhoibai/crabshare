export interface VnBank {
  code: string
  shortName: string
  fullName: string
}

/** Danh sách ngân hàng hỗ trợ chuẩn NAPAS/VietQR (khớp allowlist backend PaymentProfileDtos.VnBanks). */
export const VN_BANKS: readonly VnBank[] = [
  { code: 'VCB', shortName: 'Vietcombank', fullName: 'Ngân hàng TMCP Ngoại thương Việt Nam' },
  { code: 'BIDV', shortName: 'BIDV', fullName: 'Ngân hàng TMCP Đầu tư và Phát triển Việt Nam' },
  { code: 'ICB', shortName: 'VietinBank', fullName: 'Ngân hàng TMCP Công thương Việt Nam' },
  { code: 'VBA', shortName: 'Agribank', fullName: 'Ngân hàng Nông nghiệp và Phát triển Nông thôn Việt Nam' },
  { code: 'TCB', shortName: 'Techcombank', fullName: 'Ngân hàng TMCP Kỹ thương Việt Nam' },
  { code: 'MB', shortName: 'MB Bank', fullName: 'Ngân hàng TMCP Quân đội' },
  { code: 'ACB', shortName: 'ACB', fullName: 'Ngân hàng TMCP Á Châu' },
  { code: 'VPB', shortName: 'VPBank', fullName: 'Ngân hàng TMCP Việt Nam Thịnh Vượng' },
  { code: 'TPB', shortName: 'TPBank', fullName: 'Ngân hàng TMCP Tiên Phong' },
  { code: 'STB', shortName: 'Sacombank', fullName: 'Ngân hàng TMCP Sài Gòn Thương Tín' },
  { code: 'HDB', shortName: 'HDBank', fullName: 'Ngân hàng TMCP Phát triển TP. Hồ Chí Minh' },
  { code: 'VIB', shortName: 'VIB', fullName: 'Ngân hàng TMCP Quốc tế Việt Nam' },
  { code: 'SHB', shortName: 'SHB', fullName: 'Ngân hàng TMCP Sài Gòn - Hà Nội' },
  { code: 'OCB', shortName: 'OCB', fullName: 'Ngân hàng TMCP Phương Đông' },
  { code: 'MSB', shortName: 'MSB', fullName: 'Ngân hàng TMCP Hàng Hải Việt Nam' },
  { code: 'LPB', shortName: 'LPBank', fullName: 'Ngân hàng TMCP Lộc Phát Việt Nam' },
  { code: 'SEAB', shortName: 'SeABank', fullName: 'Ngân hàng TMCP Đông Nam Á' },
  { code: 'EIB', shortName: 'Eximbank', fullName: 'Ngân hàng TMCP Xuất Nhập khẩu Việt Nam' },
  { code: 'NAB', shortName: 'Nam A Bank', fullName: 'Ngân hàng TMCP Nam Á' },
  { code: 'BAB', shortName: 'Bac A Bank', fullName: 'Ngân hàng TMCP Bắc Á' },
  { code: 'ABB', shortName: 'ABBank', fullName: 'Ngân hàng TMCP An Bình' },
  { code: 'VAB', shortName: 'VietABank', fullName: 'Ngân hàng TMCP Việt Á' },
  { code: 'BVB', shortName: 'BVBank', fullName: 'Ngân hàng TMCP Bản Việt' },
  { code: 'KLB', shortName: 'KienlongBank', fullName: 'Ngân hàng TMCP Kiên Long' },
  { code: 'PGB', shortName: 'PGBank', fullName: 'Ngân hàng TMCP Thịnh vượng và Phát triển' },
  { code: 'SCB', shortName: 'SCB', fullName: 'Ngân hàng TMCP Sài Gòn' },
  { code: 'NCB', shortName: 'NCB', fullName: 'Ngân hàng TMCP Quốc Dân' },
  { code: 'CAKE', shortName: 'Cake by VPBank', fullName: 'Ngân hàng số Cake by VPBank' },
  { code: 'UBANK', shortName: 'Ubank by VPBank', fullName: 'Ngân hàng số Ubank by VPBank' },
  { code: 'TIMO', shortName: 'Timo by BVBank', fullName: 'Ngân hàng số Timo by BVBank' },
] as const

const VN_BANK_ALIASES: Record<string, string> = {
  CTG: 'ICB',
  AGRIBANK: 'VBA',
  MBBANK: 'MB',
}

const SUPPORTED_BANK_CODE_SET = new Set<string>([
  ...VN_BANKS.map((b) => b.code),
  ...Object.keys(VN_BANK_ALIASES),
])

export function normalizeVnBankCode(code: string | null | undefined): string {
  const upper = (code ?? '').trim().toUpperCase()
  if (!upper) return ''
  return VN_BANK_ALIASES[upper] ?? upper
}

export function isSupportedVnBankCode(code: string | null | undefined): boolean {
  const upper = (code ?? '').trim().toUpperCase()
  return upper.length > 0 && SUPPORTED_BANK_CODE_SET.has(upper)
}
