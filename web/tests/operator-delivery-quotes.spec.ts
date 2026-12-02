import { expect, reply, signIn, test } from './support/app'
import { CODE, mockOperator, noDevReload } from './support/operator'

test('trại xem số lượng từng đợt và báo phí riêng cho một địa chỉ', async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  const quote = {
    quoteId: 501, batchCode: CODE, deliverySiteId: 12, deliveryAddress: 'Chi nhánh A, Cà Mau',
    latitude: 9.282, longitude: 105.625, distanceKm: 85, status: 'Requested',
    expiresAt: null, terms: null, fees: null, totalDeliveryFee: null, orderId: null,
    lines: [{ specCode: 'FAT-L-SPECIAL', mode: 'ByCount', qtyCrabs: 20 }],
    tranches: [
      { seq: 1, dueDate: '2027-01-05', lines: [{ specCode: 'FAT-L-SPECIAL', qtyCrabs: 12 }] },
      { seq: 2, dueDate: '2027-01-12', lines: [{ specCode: 'FAT-L-SPECIAL', qtyCrabs: 8 }] },
    ],
  }
  let requested = true
  api.get('/api/operators/me/preorder-delivery-quotes', () => requested ? [quote] : [])
  api.post('/api/operators/me/preorder-delivery-quotes/501/decision', () => {
    requested = false
    return reply(200, { ...quote, status: 'Offered' })
  })
  await signIn(page, 'OperatorMember')
  await page.goto('/operator/preorders')
  await page.getByRole('button', { name: 'Báo phí', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('Chi nhánh A, Cà Mau')
  await expect(dialog).toContainText('FAT-L-SPECIAL: 12 con')
  await expect(dialog).toContainText('FAT-L-SPECIAL: 8 con')
  await dialog.getByLabel('Điều kiện giao xa').fill('Nhận tại bến, đóng thùng giữ ẩm')
  await expect(dialog.getByRole('button', { name: 'Gửi điều kiện & phụ phí' })).toBeDisabled()
  await dialog.locator('input').nth(0).fill('150000')
  await dialog.locator('input').nth(1).fill('100000')
  await dialog.getByRole('button', { name: 'Gửi điều kiện & phụ phí', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', '/api/operators/me/preorder-delivery-quotes/501/decision')[0].body).toEqual({
    accept: true, terms: 'Nhận tại bến, đóng thùng giữ ẩm',
    fees: [{ seq: 1, deliveryFee: 150000 }, { seq: 2, deliveryFee: 100000 }],
  })
})
