/* Mục "Bán có hoá đơn" của Lô (/operator/batches/:code/sales): bán cua đạt chuẩn còn dư khi Lô không có bên cam kết thu mua. */
import type { SellableCrab } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test } from './support/app'
import { CODE, batchOf, mockOperator, noDevReload } from './support/operator'

const crab: SellableCrab = {
  crabCode: 'C-000101', specCode: 'RC-L-G1', finalSize: 'L', finalGrade: 'G1', isSubstandard: false, weightG: 420, inventoryStatus: 'Graded', fixedPricePerKg: null,
}

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/batches/${CODE}/sellable-crabs`, [crab])
  api.get(`/api/batches/${CODE}/direct-sales`, [])
  api.get(`/api/batches/${CODE}/decisions`, [])
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('lô không có bên cam kết: bán được cua dư, giá dưới giá sàn thì phải biểu quyết trước', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  api.post(`/api/batches/${CODE}/invoiced-sales`, () => reply(422, { status: 422, detail: 'Dừng ở bài kiểm thử.' }))
  await page.goto(`/operator/batches/${CODE}/sales`)
  await page.getByRole('button', { name: 'Lập đơn có hoá đơn' }).click()
  const dialog = page.getByRole('dialog', { name: 'Lập đơn có hoá đơn' })
  await expect(dialog.getByRole('radio', { name: /Phần dư/ })).toBeChecked()
  await dialog.getByRole('checkbox', { name: /C-000101/ }).check()
  await dialog.getByLabel('Bên mua', { exact: false }).first().fill('Vựa Năm Căn')
  // Số kg lấy từ lần cân phân hạng, trại không gõ được.
  await expect(dialog.getByLabel(/Khối lượng bán/)).toHaveAttribute('readonly', '')
  await expect(dialog.getByLabel(/Khối lượng bán/)).toHaveValue(/0,42/)
  const price = dialog.getByLabel(/Giá mỗi kg/)
  const confirm = dialog.getByRole('button', { name: 'Lập đơn' })

  await price.fill('300000')
  await expect(dialog.getByText(/cần nhà đầu tư biểu quyết trước/)).toBeVisible()
  await expect(confirm).toBeDisabled()
  await price.fill('380000')
  await confirm.click()
  await expect.poll(() => api.sent('POST', `/api/batches/${CODE}/invoiced-sales`).map((c) => c.body)).toEqual([
    { saleReason: 'Surplus', buyerName: 'Vựa Năm Căn', buyerPhone: null, crabCodes: ['C-000101'], pricePerKg: 380_000, sourceOrderNo: null },
  ])
})

test('cua loại 2: máy tính sẵn giá, trại không gõ được và không bán chung trong phần dư', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  api.get(`/api/batches/${CODE}/sellable-crabs`, [{ ...crab, finalGrade: 'BELOW', isSubstandard: true, weightG: 400, fixedPricePerKg: 382_500 }])
  api.post(`/api/batches/${CODE}/invoiced-sales`, () => reply(422, { status: 422, detail: 'Dừng ở bài kiểm thử.' }))
  await page.goto(`/operator/batches/${CODE}/sales`)
  await page.getByRole('button', { name: 'Lập đơn có hoá đơn' }).click()
  const dialog = page.getByRole('dialog', { name: 'Lập đơn có hoá đơn' })
  await expect(dialog.getByRole('radio', { name: /Cua dưới chuẩn/ })).toBeChecked()
  await expect(dialog.getByRole('radio', { name: /Phần dư/ })).toBeDisabled()
  await dialog.getByRole('checkbox', { name: /C-000101/ }).check()
  await dialog.getByLabel('Bên mua', { exact: false }).first().fill('Vựa Năm Căn')
  await expect(dialog.getByLabel(/Giá mỗi kg/)).toHaveAttribute('readonly', '')
  await expect(dialog.getByLabel(/Giá mỗi kg/)).toHaveValue(/382.500/)
  await expect(dialog.getByText(/153.000/)).toBeVisible()
  await dialog.getByRole('button', { name: 'Lập đơn' }).click()
  await expect.poll(() => api.sent('POST', `/api/batches/${CODE}/invoiced-sales`).map((c) => (c.body as { pricePerKg: number | null }).pricePerKg)).toEqual([null])
})

test('lô còn bên cam kết: chưa từ chối thì chưa bán phần dư', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling' }))
  await page.goto(`/operator/batches/${CODE}/sales`)
  await expect(page.getByRole('button', { name: /Đơn hàng cuối cho/ })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Lập đơn có hoá đơn' })).toHaveCount(0)
})
