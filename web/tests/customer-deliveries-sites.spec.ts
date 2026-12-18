import { confirmDeliveryPin } from './support/deliveryPin'
/* Cổng khách hàng: chuyến giao của mọi đơn (/customer/deliveries) và địa điểm nhận hàng (/customer/sites). */
import type { PartySiteResponse, SiteRequest } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import { deliveriesAccepted, mockCustomer, orderDelivering, orderPending, ordersPage, shipmentToAccept, sites } from './support/customer'

for (const width of [390, 1195, 2193]) {
  test(`địa chỉ mua trực tiếp và bản đồ điểm nhận ở chiều rộng ${width}`, async ({ page, api }) => {
    await page.setViewportSize({ width, height: 1207 })
    mockCustomer(api)
    api.get('/api/customer/resales', [{ code: 'BANLAI', seq: 1, trancheId: 8, batchCode: orderPending.batchCode,
      title: 'Cua thịt Long Bình', count: 10, kg: 3.3, original: 1419000, total: 1135200, earliestDispatchDate: null }])
    api.get('/api/customer/resales/mine', [])
    await signIn(page, 'Customer')
    await page.goto('/customer/direct-sales')
    await page.getByRole('checkbox', { name: /Trọn gói 10 con/ }).check()
    const address = page.getByLabel('Địa chỉ nhận hàng', { exact: true })
    await expect(address).toHaveValue('11')
    await expect(page.getByText(sites[0].fullAddress, { exact: true })).toBeVisible()
    await address.selectOption('12')
    await expect(page.getByText(sites[1].fullAddress, { exact: true })).toBeVisible()
    await expect(page.getByLabel('Bản đồ điểm nhận')).toBeVisible()
    await page.getByRole('button', { name: 'Xem toàn Việt Nam' }).click()
    const map = page.getByLabel('Bản đồ điểm nhận')
    await expect(map.getByRole('button', { name: 'Quần đảo Hoàng Sa', exact: true })).toBeInViewport()
    await expect(map.getByRole('button', { name: 'Quần đảo Trường Sa', exact: true })).toBeInViewport()
    await page.getByRole('button', { name: 'Về điểm nhận' }).click()
    const fits = await page.locator('.resale-pack').evaluate(el => el.scrollWidth <= el.clientWidth + 1 && el.getBoundingClientRect().right <= innerWidth)
    expect(fits).toBe(true)
    await address.selectOption('13')
    await expect(map).toHaveCount(0)
    await expect(page.getByRole('button', { name: /Giữ gói và thanh toán/ })).toBeDisabled()
  })
}

const SHIP = shipmentToAccept.shipmentNo

async function open(page: Page, api: Api, path: string) {
  mockCustomer(api)
  await signIn(page, 'Customer')
  await page.goto(path)
}

test.describe('/customer/deliveries', () => {
  test('khi không có việc cần xử lý thì mở ngay chuyến giao sắp tới', async ({ page, api }) => {
    mockCustomer(api)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, {
      ...deliveriesAccepted,
      shipments: [{ ...shipmentToAccept, status: 'Scheduled', dispatchedAt: null, acceptance: null }],
    })
    await signIn(page, 'Customer')
    await page.goto('/customer/deliveries')
    await expect(page.getByRole('tab', { name: /Đang giao/ })).toHaveAttribute('aria-selected', 'true')
    await expect(page.getByText('Đã lên lịch, chưa xuất')).toBeVisible()
  })

  test('yêu cầu cân lại cập nhật khi nhà hàng đang mở trang giao hàng', async ({ page, api }) => {
    mockCustomer(api)
    let disputed = false
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, () => ({
      ...deliveriesAccepted,
      shipments: [{ ...shipmentToAccept, status: 'Dispatched', acceptance: null, reviews: [{
        stage: 'Receipt', status: disputed ? 'Disputed' : 'Pending', submittedAt: '2026-12-05T15:00:00Z',
        replyAt: disputed ? '2026-12-05T16:00:00Z' : null, replyNote: disputed ? 'Kiểm tra cân rổ' : null,
        shortagePct: null, supportAmount: 0, refundDeposit: 0, receipt: null, dispatch: null,
      }] }],
    }))
    await signIn(page, 'Customer')
    await page.goto('/customer/deliveries')
    await expect(page.getByText('Đã gửi biên bản · Chờ trại phản hồi')).toBeVisible()
    disputed = true
    await expect(page.getByRole('tab', { name: /Cần xử lý/ })).toHaveAttribute('aria-selected', 'true', { timeout: 15000 })
    const row = page.getByRole('link', { name: new RegExp(SHIP) })
    await expect(row).toContainText('Trại yêu cầu cân lại')
    await expect(row).toContainText('Kiểm tra cân rổ')
    await row.click()
    await page.getByRole('button', { name: 'Ghi lại số cân' }).click()
    await expect(page.getByRole('heading', { name: 'Ghi nhận hàng thực nhận' })).toBeVisible()
  })

  test('chuyến chờ nghiệm thu nằm ở mục cần xử lý và dẫn thẳng tới chuyến đó trong đơn', async ({ page, api }) => {
    await open(page, api, '/customer/deliveries')
    await expect(page.getByRole('heading', { name: 'Giao hàng và nghiệm thu' })).toBeVisible()
    await expect(page.getByRole('tab', { name: /Cần xử lý/ })).toHaveAttribute('aria-selected', 'true')

    const row = page.getByRole('link', { name: new RegExp(`Chuyến ${SHIP}`) })
    await expect(row).toHaveAttribute('href', `/customer/orders/${orderDelivering.orderNo}#shipment-${SHIP}`)
    await expect(row).toContainText(`Chuyến ${SHIP} · đợt 1`)
    await expect(row).toContainText('Chờ bạn xác nhận nghiệm thu')
    await expect(row).toContainText('Đang giao')
    await expect(row).toContainText('29 con · 10,1 kg')
    // Đơn chờ cọc chưa tới bước giao nên không hỏi chuyến giao của nó.
    expect(api.sent('GET', /\/deliveries$/).map((c) => c.path)).toEqual([`/api/preorders/${orderDelivering.orderNo}/deliveries`])

    await page.getByRole('tab', { name: /Đang giao/ }).click()
    await expect(page.getByText('Không có chuyến nào đang giao')).toBeVisible()
    await page.getByRole('tab', { name: 'Đã nghiệm thu' }).click()
    await expect(page.getByText('Chưa có chuyến nào đã nghiệm thu')).toBeVisible()
  })

  test('chuyến đã nghiệm thu còn nợ thì báo số tiền còn phải trả', async ({ page, api }) => {
    mockCustomer(api)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, deliveriesAccepted)
    await signIn(page, 'Customer')
    await page.goto('/customer/deliveries')
    const row = page.getByRole('link', { name: new RegExp(`Chuyến ${SHIP}`) })
    await expect(row).toContainText('Chờ trả phần còn lại')
    await expect(row).toContainText(`Còn phải trả ${vnd(1_368_000)}`)
    await expect(row).toContainText('Đã nghiệm thu')
  })

  test('chưa có đơn nào tới bước giao hàng thì dẫn về danh sách đơn', async ({ page, api }) => {
    mockCustomer(api)
    api.get('/api/preorders', ordersPage([orderPending]))
    await signIn(page, 'Customer')
    await page.goto('/customer/deliveries')
    await expect(page.getByText('Chưa có đơn nào tới bước giao hàng')).toBeVisible()
    await expect(page.getByRole('main').getByRole('link', { name: 'Xem đơn của tôi' })).toHaveAttribute('href', '/customer')
    expect(api.sent('GET', /\/deliveries$/)).toEqual([])
  })
})

test.describe('/customer/sites', () => {
  test('liệt kê địa điểm, đánh dấu mặc định và địa điểm thiếu toạ độ', async ({ page, api }) => {
    await open(page, api, '/customer/sites')
    await expect(page.getByRole('heading', { name: 'Địa điểm nhận hàng' })).toBeVisible()
    const cards = page.locator('main .op-card')
    await expect(cards).toHaveCount(3)
    await expect(cards.filter({ hasText: 'Nhà hàng Biển Xanh' })).toContainText('Mặc định')
    await expect(cards.filter({ hasText: 'Nhà hàng Biển Xanh' })).toContainText('12 Lê Lợi, Quận 1, TP. Hồ Chí Minh')
    await expect(cards.filter({ hasText: 'Kho Thủ Đức' })).toContainText('Chưa xác nhận vị trí')
    await expect(cards.filter({ hasText: 'Bếp trung tâm Quận 7' })).not.toContainText('Chưa xác nhận vị trí')
    expect(api.sent('GET', '/api/me/sites')[0].query).toEqual({ siteType: 'DeliveryAddress' })
  })

  test('thêm địa điểm chọn Tỉnh/Phường/Xã và xác nhận ghim trước khi lưu', async ({ page, api }) => {
    await open(page, api, '/customer/sites')
    const created: PartySiteResponse = {
      ...sites[1],
      siteId: 14,
      siteCode: 'DA-14',
      name: 'Quán Hải Sản Bờ Kè',
      addressLine: '3 Trường Sa, Phường Phú Nhuận',
      province: 'Thành phố Hồ Chí Minh',
    }
    api.post('/api/me/sites', () => reply(201, created))

    await page.getByRole('button', { name: 'Thêm địa điểm' }).click()
    const dialog = page.getByRole('dialog', { name: 'Thêm địa điểm nhận hàng' })
    await expect(dialog.getByLabel(/Toạ độ|Vĩ độ|Kinh độ/)).toHaveCount(0)

    const save = dialog.getByRole('button', { name: 'Thêm địa điểm' })
    await save.click()
    await expect(dialog).toContainText('Nhập tên địa điểm, chọn Tỉnh/Thành phố, Phường/Xã và điền số nhà, tên đường.')
    expect(api.writes()).toEqual([])

    await dialog.getByLabel('Tên địa điểm').fill('  Quán Hải Sản Bờ Kè ')
    await dialog.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
    await dialog.getByLabel(/^Phường \/ Xã \/ Đặc khu/).fill('Phường Phú Nhuận')
    await dialog.getByRole('option', { name: 'Phường Phú Nhuận', exact: true }).click()
    await dialog.getByLabel('Số nhà, đường / ấp, khóm').fill('3 Trường Sa')
    await dialog.getByLabel('Số điện thoại người nhận').fill('0909123456')
    await save.click()
    await expect(dialog.getByRole('alert')).toContainText('Hãy xác nhận ghim')
    expect(api.writes()).toEqual([])
    await confirmDeliveryPin(page, dialog)
    await save.click()

    const body: SiteRequest = {
      siteType: 'DeliveryAddress',
      name: 'Quán Hải Sản Bờ Kè',
      addressLine: '3 Trường Sa, Phường Phú Nhuận',
      province: 'Thành phố Hồ Chí Minh',
      deliveryPinConfirmed: true, latitude: 10.776889,
      longitude: 106.700897,
      contactName: null,
      contactPhone: '0909123456',
      isDefault: false,
    }
    await expect(page.getByRole('status').filter({ hasText: 'Đã thêm địa điểm nhận hàng.' })).toBeVisible()
    expect(api.sent('POST', '/api/me/sites').map((c) => c.body)).toEqual([body])
    await expect(dialog).toHaveCount(0)
  })

  test('sửa địa điểm gửi PUT theo mã địa điểm và giữ nguyên toạ độ cũ khi không đổi địa chỉ', async ({ page, api }) => {
    await open(page, api, '/customer/sites')
    api.put('/api/me/sites/12', { ...sites[1], name: 'Bếp trung tâm Quận 7 (cổng sau)' })
    await page.locator('main .op-card').filter({ hasText: 'Bếp trung tâm Quận 7' }).getByRole('button', { name: 'Sửa' }).click()
    const dialog = page.getByRole('dialog', { name: 'Sửa Bếp trung tâm Quận 7' })
    await expect(dialog.getByLabel('Tỉnh / Thành phố')).toHaveValue('Thành phố Hồ Chí Minh')
    await expect(dialog.getByLabel('Số nhà, đường / ấp, khóm')).toHaveValue('45 Nguyễn Thị Thập, Quận 7')
    await dialog.getByLabel('Tên địa điểm').fill('Bếp trung tâm Quận 7 (cổng sau)')
    await dialog.getByRole('button', { name: 'Lưu địa điểm' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã lưu địa điểm.' })).toBeVisible()
    const body: SiteRequest = {
      siteType: 'DeliveryAddress', name: 'Bếp trung tâm Quận 7 (cổng sau)', addressLine: '45 Nguyễn Thị Thập, Quận 7', province: 'TP. Hồ Chí Minh',
      deliveryPinConfirmed: true, latitude: 10.77, longitude: 106.7, contactName: null, contactPhone: '0901234567', isDefault: false,
    }
    expect(api.sent('PUT', '/api/me/sites/12').map((c) => c.body)).toEqual([body])
  })

  test('ngừng dùng một địa điểm phải xác nhận, rồi gửi DELETE', async ({ page, api }) => {
    await open(page, api, '/customer/sites')
    api.delete('/api/me/sites/13', () => reply(204))
    await page.locator('main .op-card').filter({ hasText: 'Kho Thủ Đức' }).getByRole('button', { name: 'Ngừng dùng' }).click()
    const dialog = page.getByRole('dialog', { name: 'Ngừng dùng Kho Thủ Đức' })
    await expect(dialog).toContainText('Đơn đã đặt vẫn giao tới địa chỉ ghi trên đơn.')
    expect(api.writes()).toEqual([])
    await dialog.getByRole('button', { name: 'Ngừng dùng địa điểm' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã ngừng dùng địa điểm.' })).toBeVisible()
    expect(api.writes()).toEqual(['DELETE /api/me/sites/13'])
  })
})
