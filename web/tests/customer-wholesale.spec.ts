/* Mua sỉ cua dư: trang Mua trực tiếp (/customer/direct-sales) chỉ chọn số con theo từng Lô;
   nơi nhận, giờ nhận và đặt cọc nằm ở bước chốt đơn (/customer/direct-sales/wholesale/:batchCode). */
import type { PreorderResponse, WholesaleLot } from '../src/shared/api/api.gen'
import { expect, signIn, test } from './support/app'
import { buyer, mockCustomer, noDeliveries, orderPending } from './support/customer'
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
  receiveOpenHour: 7,
  receiveCloseHour: 20,
  receiveMinuteStep: 30,
  items: [
    { specCode: 'RC-M-G1', specName: 'Cua gạch size M có gạch', size: 'M', isGrade2: false, available: 15, averageWeightG: 320, pricePerKg: 625_000 },
    { specCode: 'RC-M-BELOW', specName: 'Cua gạch size M · Loại 2', size: 'M', isGrade2: true, available: 3, averageWeightG: 300, pricePerKg: 500_000 },
  ],
}
const secondLot: WholesaleLot = {
  ...wholesaleLot,
  batchCode: 'CS-2612-WF6',
  title: 'Cua gạch Năm Căn WF6',
  available: 30,
  items: [{ specCode: 'RC-L-G1', specName: 'Cua gạch size L có gạch', size: 'L', isGrade2: false, available: 30, averageWeightG: 350, pricePerKg: 640_000 }],
}
const CHECKOUT = '/customer/direct-sales/wholesale/CS-2612-WF4?lines=RC-M-G1:15,RC-M-BELOW:3'

test.beforeEach(async ({ page, api }) => {
  mockCustomer(api)
  api.get('/api/customer/resales', [])
  api.get('/api/customer/resales/mine', [])
  api.get('/api/wholesale', [wholesaleLot])
  api.get('/api/specs', [
    { specCode: 'RC-M-G1', sizeCode: 'M', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' },
    { specCode: 'RC-L-G1', sizeCode: 'L', weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive' },
  ])
  await noDevReload(page)
  await signIn(page, 'Customer')
})

test('danh sách: mỗi Lô là một thẻ riêng, chỉ chọn số con; để lại vài con vẫn mua được, dưới mức tối thiểu thì chặn, rồi sang bước chốt đơn', async ({ page, api }) => {
  api.get('/api/wholesale', [wholesaleLot, secondLot])
  await page.goto('/customer/direct-sales')
  await expect(page.getByRole('heading', { name: 'Cua sỉ theo Lô' })).toBeVisible()
  const lot = page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF4' })
  await expect(page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF6' })).toBeVisible()
  await expect(lot.getByRole('heading', { name: wholesaleLot.title })).toBeVisible()
  await expect(lot.getByText('Loại 2', { exact: true })).toBeVisible()
  // Khách chỉ thấy khoảng cân, không thấy chữ cỡ M/L/XL.
  await expect(lot.getByText('Cua gạch 300–<350 g có gạch')).toBeVisible()
  await expect(page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF6' }).getByText('Cua gạch 350–<400 g có gạch')).toBeVisible()
  await expect(page.getByText(/size [MLX]/i)).toHaveCount(0)
  // Nơi nhận, giờ nhận chưa xuất hiện ở trang danh sách.
  await expect(page.getByLabel('Ngày nhận')).toHaveCount(0)
  await expect(page.getByLabel('Địa chỉ nhận hàng', { exact: true })).toHaveCount(0)

  await lot.getByLabel('Số con Cua gạch 300–<350 g có gạch').fill('15')
  await expect(lot.getByRole('alert')).toHaveCount(0)
  await expect(lot.getByRole('button', { name: /Tiếp tục/ })).toBeEnabled()
  await lot.getByLabel('Số con Cua gạch 300–<350 g có gạch').fill('9')
  await expect(lot.getByRole('alert')).toContainText('Mỗi đơn tối thiểu 10 con')
  await expect(lot.getByRole('button', { name: /Tiếp tục/ })).toBeDisabled()

  await lot.getByRole('button', { name: 'Mua hết 18 con' }).click()
  await expect(lot.getByRole('alert')).toHaveCount(0)
  await expect(lot.getByText(/Đã chọn 18 con/)).toBeVisible()
  await lot.getByRole('button', { name: /Tiếp tục/ }).click()
  await expect(page).toHaveURL(/\/customer\/direct-sales\/wholesale\/CS-2612-WF4\?lines=RC-M-G1:15,RC-M-BELOW:3$/)
  await expect(page.getByRole('heading', { name: 'Đặt mua cua sỉ' })).toBeVisible()
})

test('danh sách: Lô còn từ mức Admin đặt trở xuống thì bán nguyên gói cuối, không nhập số con', async ({ page, api }) => {
  api.get('/api/wholesale', [{ ...wholesaleLot, lastPackCrabs: 18 }, { ...secondLot, lastPackCrabs: 18 }])
  await page.goto('/customer/direct-sales')
  const lot = page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF4' })
  await expect(lot.getByText('Gói cuối 18 con, bán nguyên gói')).toBeVisible()
  await expect(lot.getByRole('spinbutton')).toHaveCount(0)
  // Đúng mức 18 con đã thành gói; Lô kia còn 30 con thì khách vẫn chọn số con.
  const second = page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF6' })
  await expect(second.getByText('Mỗi đơn từ 10 con')).toBeVisible()
  await expect(second.getByRole('spinbutton')).toHaveCount(1)
  await lot.getByRole('button', { name: 'Chọn gói cuối 18 con' }).click()
  await lot.getByRole('button', { name: /Tiếp tục/ }).click()
  await expect(page).toHaveURL(/lines=RC-M-G1:15,RC-M-BELOW:3$/)
  await expect(page.getByText('Tổng 18 con')).toBeVisible()
  // Đường dẫn cũ còn giữ số con lẻ của gói thì được báo rõ.
  await page.goto('/customer/direct-sales/wholesale/CS-2612-WF4?lines=RC-M-G1:10')
  await expect(page.getByRole('alert')).toContainText('Lô chỉ còn gói cuối 18 con, bán nguyên gói.')
})

test('danh sách: chọn ở Lô khác thì phần đã chọn ở Lô trước biến mất', async ({ page, api }) => {
  api.get('/api/wholesale', [wholesaleLot, secondLot])
  await page.goto('/customer/direct-sales')
  const first = page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF4' })
  const second = page.getByRole('region', { name: 'Lô Cua gạch Năm Căn WF6' })
  await first.getByRole('button', { name: 'Mua hết 18 con' }).click()
  await expect(first.getByText(/Đã chọn 18 con/)).toBeVisible()
  await second.getByRole('button', { name: /^Mua hết \d+ con$/ }).click()
  await expect(second.getByText(/Đã chọn/)).toBeVisible()
  await expect(first.getByText(/Đã chọn/)).toHaveCount(0)
  await expect(first.getByRole('button', { name: /Tiếp tục/ })).toHaveCount(0)
})

test('chốt đơn: xem lại số con, chọn nơi và giờ nhận rồi đặt cọc', async ({ page, api }) => {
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

  await page.goto(CHECKOUT)
  await expect(page.getByRole('heading', { name: 'Đặt mua cua sỉ' })).toBeVisible()
  await expect(page.getByText('Tổng 18 con')).toBeVisible()
  await expect(page.getByText(/Cọc 20%/)).toBeVisible()
  await expect(page.getByText(/Cua được giữ 2 giờ/)).toBeVisible()

  const submit = page.getByRole('button', { name: /Đặt mua · cọc/ })
  await expect(submit).toBeEnabled()
  await submit.click()

  await expect.poll(() => api.sent('POST', '/api/wholesale/orders').map((c) => {
    const body = c.body as Record<string, unknown>
    return { batchCode: body.batchCode, deliverySiteId: body.deliverySiteId, receiveAtValid: /^\d{4}-\d\d-\d\dT\d\d:\d\d:00\+07:00$/.test(String(body.receiveAt)), acceptFreshnessRisk: body.acceptFreshnessRisk, lines: body.lines }
  })).toEqual([
    {
      batchCode: 'CS-2612-WF4',
      deliverySiteId: 11,
      receiveAtValid: true,
      acceptFreshnessRisk: false,
      lines: [
        { specCode: 'RC-M-G1', crabs: 15 },
        { specCode: 'RC-M-BELOW', crabs: 3 },
      ],
    },
  ])
  await expect(page).toHaveURL(/\/customer\/orders\/WS26120001#deposit$/)
})

test('hồ sơ chờ duyệt hoặc bị từ chối thì xem được Lô nhưng chưa đặt mua được, duyệt xong thì đặt được', async ({ page, api }) => {
  const order = page.getByRole('button', { name: /^Đặt mua · cọc/ })
  api.get('/api/me/party', { ...buyer, verificationStatus: 'Pending', canBuyWholesale: false })
  await page.goto(CHECKOUT)
  await expect(page.getByText('Hồ sơ mua sỉ đang chờ Admin duyệt.')).toBeVisible()
  await expect(order).toBeDisabled()

  api.get('/api/me/party', { ...buyer, verificationStatus: 'Rejected', rejectReason: 'Ảnh giấy chứng nhận bị mờ', canBuyWholesale: false })
  await page.goto('/customer/direct-sales')
  await expect(page.getByText('Hồ sơ mua sỉ bị từ chối: Ảnh giấy chứng nhận bị mờ.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sửa và gửi lại hồ sơ' })).toHaveAttribute('href', '/profile-setup')

  api.get('/api/me/party', buyer)
  await page.goto(CHECKOUT)
  await expect(order).toBeEnabled()
  await expect(page.getByText(/^Hồ sơ mua sỉ/)).toHaveCount(0)
})

test('chốt đơn: chia 2 đợt giao, mỗi đợt một giờ nhận và đủ số con tối thiểu', async ({ page, api }) => {
  const order: PreorderResponse = { ...orderPending, orderNo: 'WS26120002', batchCode: secondLot.batchCode, isWholesale: true }
  api.get('/api/wholesale', [{ ...secondLot, maxDeliveries: 2, earliestReceiveAt: '2026-12-22T09:20:00+07:00', maxReceiveAt: '2026-12-24T04:20:00+07:00' }])
  api.post('/api/wholesale/orders', order)
  api.get('/api/preorders/WS26120002', order)
  api.get('/api/preorders/WS26120002/deliveries', noDeliveries(order))
  await page.goto('/customer/direct-sales/wholesale/CS-2612-WF6?lines=RC-L-G1:30')
  await expect(page.getByRole('group', { name: 'Giờ nhận đợt 2' })).toHaveCount(0)
  await page.getByLabel('Chia 2 đợt giao').check()
  const count = page.getByLabel('Đợt 1 Cua gạch 350–<400 g có gạch')
  await expect(count).toHaveValue('15')
  const submit = page.getByRole('button', { name: /Đặt mua · cọc/ })
  await count.fill('25')
  await expect(page.getByRole('alert')).toContainText('Đợt 2 có 5 con. Mỗi đợt cần ít nhất 10 con.')
  await expect(submit).toBeDisabled()
  await count.fill('20')
  await expect(page.getByRole('heading', { name: 'Đợt 2 · 10 con' })).toBeVisible()
  // Đợt 2 không chọn được giờ trước đợt 1.
  const second = page.getByRole('group', { name: 'Giờ nhận đợt 2' })
  await second.getByLabel('Ngày nhận').fill('2026-12-22')
  await expect(second.getByLabel('Giờ', { exact: true })).toHaveValue('10')
  await second.getByLabel('Giờ', { exact: true }).selectOption('15')
  await submit.click()
  await expect.poll(() => api.sent('POST', '/api/wholesale/orders').map(c => (c.body as Record<string, unknown>).deliveries)).toEqual([[
    { receiveAt: '2026-12-22T09:30:00+07:00', lines: [{ specCode: 'RC-L-G1', crabs: 20 }] },
    { receiveAt: '2026-12-22T15:00:00+07:00', lines: [{ specCode: 'RC-L-G1', crabs: 10 }] },
  ]])
})

test('chốt đơn: đơn chưa đủ 20 con thì không chia được đợt', async ({ page, api }) => {
  api.get('/api/wholesale', [{ ...wholesaleLot, maxDeliveries: 2 }])
  await page.goto(CHECKOUT)
  await expect(page.getByText('Đơn từ 20 con mới chia được 2 đợt giao')).toBeVisible()
  await expect(page.getByLabel('Chia 2 đợt giao')).toHaveCount(0)
})

test('chốt đơn: số con không hợp lệ thì báo và không cho chọn nơi nhận', async ({ page }) => {
  await page.goto('/customer/direct-sales/wholesale/CS-2612-WF4?lines=RC-M-G1:9')
  await expect(page.getByRole('alert')).toContainText('Mỗi đơn tối thiểu 10 con')
  await expect(page.getByLabel('Ngày nhận')).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Đặt mua/ })).toHaveCount(0)
})

test('chốt đơn: Lô đã hết cua thì báo và dẫn về danh sách', async ({ page, api }) => {
  api.get('/api/wholesale', [])
  await page.goto(CHECKOUT)
  await expect(page.getByText('Lô này không còn cua để mua sỉ')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Xem các Lô khác' })).toBeVisible()
})

test('khi không có lô cua dư thì hiện trạng thái trống ở khung cua sỉ', async ({ page, api }) => {
  api.get('/api/wholesale', [])
  await page.goto('/customer/direct-sales')
  await expect(page.getByText('Chưa có Lô nào còn cua để mua sỉ')).toBeVisible()
})

test('giờ nhận: chỉ hiện giờ 7 đến 20, phút 00 hoặc 30, mốc trước giờ sớm nhất bị tắt', async ({ page, api }) => {
  api.get('/api/wholesale', [{ ...wholesaleLot, earliestReceiveAt: '2026-12-22T09:20:00+07:00' }])
  await page.goto(CHECKOUT)

  await expect(page.getByLabel('Ngày nhận')).toHaveValue('2026-12-22')
  await expect(page.getByLabel('Giờ', { exact: true })).toHaveValue('9')
  const hours = page.getByLabel('Giờ', { exact: true }).locator('option')
  await expect(hours).toHaveText(['07', '08', '09', '10', '11', '12', '13', '14', '15', '16', '17', '18', '19', '20'])
  await expect(hours.nth(0)).toHaveAttribute('disabled')
  await expect(hours.nth(1)).toHaveAttribute('disabled')
  await expect(hours.nth(2)).not.toHaveAttribute('disabled')
  const minutes = page.getByLabel('Phút', { exact: true }).locator('option')
  await expect(minutes).toHaveText(['00', '30'])
  await expect(minutes.nth(0)).toHaveAttribute('disabled')
  await expect(minutes.nth(1)).not.toHaveAttribute('disabled')

  await page.getByLabel('Giờ', { exact: true }).selectOption('20')
  await expect(page.getByLabel('Phút', { exact: true }).locator('option')).toHaveText(['00'])

  await page.getByLabel('Ngày nhận').fill('2026-12-21')
  await expect(page.getByLabel('Ngày nhận')).toHaveValue('2026-12-22')
  await expect(page.getByRole('button', { name: /Đặt mua/ })).toBeEnabled()
})

test('chốt đơn: thêm địa chỉ nhận mới ngay tại trang, không cần rời trang', async ({ page, api }) => {
  api.get('/api/wholesale', [wholesaleLot])
  await page.goto(CHECKOUT)
  await expect(page.getByRole('link', { name: 'Quản lý địa chỉ nhận' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Xem toàn Việt Nam' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Thêm địa chỉ mới' }).click()
  await expect(page.getByRole('heading', { name: 'Thêm địa chỉ nhận hàng' })).toBeVisible()
})
