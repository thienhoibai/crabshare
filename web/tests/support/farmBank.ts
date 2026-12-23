/* Tài khoản nhận giải ngân trong hồ sơ đăng ký trại (/register-operator, /operator/register). */
import type { PayoutAccountRequest, PayoutProfileResponse } from '../../src/shared/api/api.gen'
import type { Api, Page } from './app'

export const BANK_INPUT = { bankCode: 'VCB', accountNo: '0071000123456' }

/** Máy chủ giả giữ tài khoản đã lưu; truyền `savedHolder` khi hồ sơ đã có sẵn tài khoản khớp tên. */
export function mockFarmBank(api: Api, savedHolder?: string) {
  const profileOf = (input: PayoutAccountRequest | null): PayoutProfileResponse => ({
    ownerType: 'Operator', expectedHolderName: input?.accountHolderName ?? '',
    account: input && { payoutAccountId: 31, ...input, nameMatchStatus: 'Matched', status: 'Pending', updatedAt: '2026-12-20T06:00:00Z' },
  })
  let profile = profileOf(savedHolder ? { ...BANK_INPUT, accountHolderName: savedHolder } : null)
  api.get('/api/me/payout-account', () => profile)
  api.put('/api/me/payout-account', (call) => (profile = profileOf(call.body as PayoutAccountRequest)))
}

export async function fillFarmBank(page: Page) {
  const bank = page.getByRole('combobox', { name: 'Ngân hàng' })
  await bank.fill('vietcom')
  await page.getByRole('option', { name: /^Vietcombank/ }).click()
  await page.getByLabel('Số tài khoản').fill(BANK_INPUT.accountNo)
}
