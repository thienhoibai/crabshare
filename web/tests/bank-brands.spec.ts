import { existsSync } from 'node:fs'
import { expect, test } from '@playwright/test'
import { BANK_BRANDS } from '../src/features/accounts/bankBrands'
import { VN_BANKS } from '../src/shared/lib/vnBanks'

const luminance = (hex: string) => {
  const [r, g, b] = [1, 3, 5].map((at) => {
    const channel = parseInt(hex.slice(at, at + 2), 16) / 255
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4
  })
  return 0.2126 * r + 0.7152 * g + 0.0722 * b
}
const contrast = (a: string, b: string) => {
  const [dark, light] = [luminance(a), luminance(b)].sort((x, y) => x - y)
  return (light + 0.05) / (dark + 0.05)
}

test('mỗi ngân hàng hỗ trợ đều có logo và màu đọc rõ trên nền trắng', () => {
  expect(Object.keys(BANK_BRANDS).sort()).toEqual(VN_BANKS.map((bank) => bank.code).sort())
  for (const { code } of VN_BANKS) {
    const { logo, color } = BANK_BRANDS[code]
    expect(existsSync(new URL(`../public${logo}`, import.meta.url)), `${code}: thiếu ${logo}`).toBe(true)
    expect(contrast(color, '#ffffff'), `${code}: số màu ${color} trên nền trắng khó đọc`).toBeGreaterThanOrEqual(4.5)
  }
})
