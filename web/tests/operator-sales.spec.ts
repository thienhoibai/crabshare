/* Mục "Bán có hoá đơn" của Lô (/operator/batches/:code/sales): với Lô không có bên cam kết, cua dư tự lên trang mua sỉ theo giá đã khoá;
   người nuôi chỉ lập đơn phần dư thủ công sau khi biểu quyết thông qua (hoặc khi Lô thanh lý). */
import type { DecisionResponse, SellableCrab } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test } from './support/app'
import { CODE, batchOf, mockOperator, noDevReload } from './support/operator'

const crab: SellableCrab = {
  crabCode: 'C-000101', specCode: 'RC-L-G1', finalSize: 'L', finalGrade: 'G1', isSubstandard: false, weightG: 420, inventoryStatus: 'Graded', fixedPricePerKg: null,
}

const passedSurplusDecision: DecisionResponse = {
  decisionNo: 'DEC-2612-01', batchCode: CODE, kind: 'SurplusSale', proposal: 'Bán phần dư giá khác',
  status: 'Passed', openedAt: '2026-12-19T08:00:00+07:00', closesAt: '2026-12-20T08:00:00+07:00',
  eligibleCapital: 100_000_000, yesCapital: 80_000_000, noCapital: 0, yesPct: 80, noPct: 0,
  myChoice: null, canVote: false, decidedAt: '2026-12-20T08:00:00+07:00', extendedAt: null,
}

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/batches/${CODE}/sellable-crabs`, [crab])
  api.get(`/api/batches/${CODE}/direct-sales`, [])
  api.get(`/api/batches/${CODE}/decisions`, [])
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('lô không có bên cam kết: chưa biểu quyết thì cua dư lên trang mua sỉ, chưa lập đơn tay', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  await page.goto(`/operator/batches/${CODE}/sales`)
  await expect(page.getByText('Cua còn lại đang bán trên trang mua sỉ theo giá đã khoá. Đơn khách đặt nằm ở mục giao hàng của Lô.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Lập đơn có hoá đơn' })).toHaveCount(0)
})

test('lô không có bên cam kết: đã có biểu quyết bán phần dư thì lập được đơn có hoá đơn', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  api.get(`/api/batches/${CODE}/decisions`, [passedSurplusDecision])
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
  await dialog.getByLabel(/Giá mỗi kg/).fill('380000')
  await dialog.getByRole('button', { name: 'Lập đơn' }).click()
  await expect.poll(() => api.sent('POST', `/api/batches/${CODE}/invoiced-sales`).map((c) => c.body)).toEqual([
    { saleReason: 'Surplus', buyerName: 'Vựa Năm Căn', buyerPhone: null, crabCodes: ['C-000101'], pricePerKg: 380_000, sourceOrderNo: null },
  ])
})

test('Tổng quan chỉ hiện nút Bán có hoá đơn khi Lô có lý do lập đơn', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  await page.goto(`/operator/batches/${CODE}`)
  const next = page.locator('.op-panel').filter({ has: page.getByRole('heading', { name: 'Bán và giao hàng' }) })
  await expect(next.getByRole('link', { name: 'Giao hàng' })).toBeVisible()
  await expect.poll(() => api.sent('GET', `/api/batches/${CODE}/sellable-crabs`).length).toBeGreaterThan(0)
  await expect(next.getByRole('link', { name: 'Bán có hoá đơn' })).toHaveCount(0)

  api.get(`/api/batches/${CODE}/decisions`, [passedSurplusDecision])
  await page.reload()
  await expect(next.getByRole('link', { name: 'Bán có hoá đơn' })).toHaveAttribute('href', `/operator/batches/${CODE}/sales`)
})

test('cua loại 2: máy tính sẵn giá, trại không gõ được và không bán chung trong phần dư', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling', offtakeBuyer: null }))
  api.get(`/api/batches/${CODE}/sellable-crabs`, [{ ...crab, finalGrade: 'BELOW', isSubstandard: true, weightG: 400, fixedPricePerKg: 382_500 }])
  api.post(`/api/batches/${CODE}/invoiced-sales`, () => reply(422, { status: 422, detail: 'Dừng ở bài kiểm thử.' }))
  await page.goto(`/operator/batches/${CODE}/sales`)
  await page.getByRole('button', { name: 'Lập đơn có hoá đơn' }).click()
  const dialog = page.getByRole('dialog', { name: 'Lập đơn có hoá đơn' })
  await expect(dialog.getByRole('radio', { name: /Cua loại 2 và ngoài cỡ/ })).toBeChecked()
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
