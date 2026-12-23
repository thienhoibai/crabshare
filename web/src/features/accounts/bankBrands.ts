/* Logo và màu nhận diện của từng ngân hàng, chỉ để người dùng nhận ra ngân hàng mình chọn.
   Logo lấy từ bộ vnlogos 0.11.0, giữ nguyên bản; quyền nhãn hiệu thuộc từng ngân hàng.
   Màu lấy từ logo, chỉnh đậm hơn ở vài ngân hàng để số tài khoản in màu này trên nền trắng vẫn dễ đọc. */
export interface BankBrand {
  logo: string
  color: string
}

const brand = (file: string, color: string): BankBrand => ({ logo: `/banks/${file}`, color })

/** Khoá là mã ngân hàng trong VN_BANKS. */
export const BANK_BRANDS: Readonly<Record<string, BankBrand>> = {
  VCB: brand('vcb.svg', '#00502c'),
  BIDV: brand('bidv.svg', '#075652'),
  ICB: brand('icb.svg', '#006095'),
  VBA: brand('vba.svg', '#ae1c3f'),
  TCB: brand('tcb.svg', '#d9161e'),
  MB: brand('mb.svg', '#141ed2'),
  ACB: brand('acb.svg', '#0038a8'),
  VPB: brand('vpb.svg', '#00833b'),
  TPB: brand('tpb.svg', '#573380'),
  STB: brand('stb.svg', '#01619e'),
  HDB: brand('hdb.svg', '#be1128'),
  VIB: brand('vib.svg', '#0066b3'),
  SHB: brand('shb.png', '#2e2d78'),
  OCB: brand('ocb.svg', '#00803e'),
  MSB: brand('msb.svg', '#d9161e'),
  LPB: brand('lpb.png', '#6e361a'),
  SEAB: brand('seab.svg', '#d6171f'),
  EIB: brand('eib.svg', '#005d98'),
  NAB: brand('nab.svg', '#0072bc'),
  BAB: brand('bab.svg', '#8a4e80'),
  ABB: brand('abb.png', '#007a7d'),
  VAB: brand('vab.svg', '#1e4485'),
  BVB: brand('bvb.svg', '#2b3278'),
  KLB: brand('klb.svg', '#1d74ab'),
  PGB: brand('pgb.svg', '#293474'),
  SCB: brand('scb.png', '#002aa9'),
  NCB: brand('ncb.svg', '#222257'),
  CAKE: brand('cake.png', '#cc2277'),
  UBANK: brand('ubank.svg', '#946200'),
  TIMO: brand('timo.svg', '#374895'),
}
