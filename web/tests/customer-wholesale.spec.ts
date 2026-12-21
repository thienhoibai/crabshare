/* Trang Mua trực tiếp (/customer/direct-sales): khung "Cua sỉ theo Lô" — hiển thị cua Đạt & loại 2,
   chặn đặt để lại dưới mức tối thiểu, mua hết để đặt cọc và trạng thái trống khi không có Lô dư. */
import type { PreorderResponse, WholesaleLot } from '../src/shared/api/api.gen'
import { expect, signIn, test } from './support/app'
import { mockCustomer, noDeliveries, orderPending } from './support/customer'
import { noDevReload } from './support/operator'

const wholesaleLot: WholesaleLot = {
  batchCode: 'CS-2612-WF4',
  title: 'Cua gạch Năm Căn WF4',
  crabType: 'Roe',
  available: 18,
  minOrderCrabs: 10,
  depositRatePct: 20,
  holdMinutes: 120,
  earliestReceiveAt: new Date(Date.now() + 6 * 3600_000).toISOString(),
  items: [
    { specCode: 'RC-M-G1', specName: 'Cua gạch M đạt', size: 'M', isGrade2: false, available: 15, averageWeightG: 320, pricePerKg: 625_000 },
    { specCode: 'RC-M-BELOW', specName: 'Cua gạch M loại 2', size: 'M', isGrade2: true, available: 3, averageWeightG: 300, pricePerKg: 500_000 },
  ],
}

test.beforeEach(async ({ page, api }) => {
  mockCustomer(api)
  api.get('/api/customer/resales', [])
  api.get('/api/customer/resales/mine', [])
  api.get('/api/wholesale', [wholesaleLot])
  await noDevReload(page)
  await signIn(page, 'Customer')
})

test('hiển thị lô cua sỉ có cả loại 2, chặn đơn để lại dưới mức tối thiểu và cho mua hết để đặt cọc', async ({ page, api }) => {
  const createdOrder: PreorderResponse = {
    ...orderPending,
    orderNo: 'WS26120001',
    batchCode: wholesaleLot.batchCode,
    batchTitle: wholesaleLot.title,
    isWholesale: true,
    depositRatePct: 20,
  }
  api.post('/api/wholesale/orders', createdOrder)
  api.get('/api/preorders/WS26120001', createdOrder)
  api.get('/api/preorders/WS26120001/deliveries', noDeliveries(createdOrder))

  await page.goto('/customer/direct-sales')
  await expect(page.getByRole('heading', { name: 'Mua trực tiếp' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Cua sỉ theo Lô' })).toBeVisible()
  await expect(page.getByRole('heading', { name: wholesaleLot.title })).toBeVisible()
  await expect(page.getByText('Loại 2', { exact: true })).toBeVisible()

  await page.getByLabel('Số con Cua gạch M đạt').fill('15')
  const alert = page.getByRole('alert')
  await expect(alert).toContainText('để lại 3 con lẻ không bán được')
  await expect(alert).toContainText('Bạn cần mua hết 18 con')
  await expect(page.getByRole('button', { name: /Đặt mua/ })).toBeDisabled()

  await page.getByRole('button', { name: 'Mua hết 18 con' }).click()
  await expect(page.getByRole('alert')).toHaveCount(0)
  await expect(page.getByText(/Tạm tính 18 con/)).toBeVisible()
  await expect(page.getByText(/Cua được giữ 2 giờ để bạn chuyển cọc 20%/)).toBeVisible()

  const submit = page.getByRole('button', { name: /Đặt mua · cọc/ })
  await expect(submit).toBeEnabled()
  await submit.click()

  await expect.poll(() => api.sent('POST', '/api/wholesale/orders').map((c) => {
    const body = c.body as Record<string, unknown>
    return { batchCode: body.batchCode, deliverySiteId: body.deliverySiteId, acceptFreshnessRisk: body.acceptFreshnessRisk, lines: body.lines }
  })).toEqual([
    {
      batchCode: 'CS-2612-WF4',
      deliverySiteId: 11,
      acceptFreshnessRisk: false,
      lines: [
        { specCode: 'RC-M-G1', crabs: 15 },
        { specCode: 'RC-M-BELOW', crabs: 3 },
      ],
    },
  ])
  await expect(page).toHaveURL(/\/customer\/orders\/WS26120001#deposit$/)
})

test('khi không có lô cua dư thì hiện trạng thái trống ở khung cua sỉ', async ({ page, api }) => {
  api.get('/api/wholesale', [])
  await page.goto('/customer/direct-sales')
  await expect(page.getByText('Chưa có Lô nào còn cua để mua sỉ')).toBeVisible()
})

test('giờ nhận: không chọn được giờ trước mốc sớm nhất và phút đi theo bước 10', async ({ page, api }) => {
  api.get('/api/wholesale', [{ ...wholesaleLot, earliestReceiveAt: '2026-12-22T09:20:00+07:00' }])
  await page.goto('/customer/direct-sales')
  await page.getByLabel('Số con Cua gạch M đạt').fill('10')

  await expect(page.getByLabel('Ngày nhận')).toHaveValue('2026-12-22')
  await expect(page.getByLabel('Giờ', { exact: true })).toHaveValue('9')
  const minutes = page.getByLabel('Phút', { exact: true }).locator('option')
  await expect(minutes).toHaveText(['00', '10', '20', '30', '40', '50'])
  await expect(minutes.nth(0)).toHaveAttribute('disabled')
  await expect(minutes.nth(1)).toHaveAttribute('disabled')
  await expect(minutes.nth(2)).not.toHaveAttribute('disabled')
  await expect(page.getByLabel('Giờ', { exact: true }).locator('option').nth(6)).toHaveAttribute('disabled')

  await page.getByLabel('Ngày nhận').fill('2026-12-21')
  await expect(page.getByText(/Giờ nhận sớm nhất là/)).toBeVisible()
  await expect(page.getByRole('button', { name: /Đặt mua/ })).toBeDisabled()
})
