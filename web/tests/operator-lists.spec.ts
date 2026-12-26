/* Hai danh sách của cổng người nuôi: Lô của tôi (/operator/batches) và Giao hàng ở mọi Lô (/operator/deliveries). */
import type { OperatorResponse } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test } from './support/app'
import { operatorOrderListReply } from './support/lists'
import {
  CODE, SHIPMENT_NO, batch, batchDraft, batchFunding, batchOf, batchRaising, batches, farm, mockOperator, noDevReload, orderDone, orderScheduled, orderToShip, trancheScheduled,
  trancheToShip, vnDay,
} from './support/operator'

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('danh sách đơn đặt trước mở đúng đơn và giữ nguyên bộ lọc khi đóng', async ({ page, api }) => {
  const first = { ...orderToShip, placedAt: '2026-12-02T06:45:00Z', deliveryDistanceKm: 85.2, outsideRadius: true,
    deliveryFeeTotal: 80000, deliveryTerms: 'Giao xe lạnh', tranches: [
      { ...orderToShip.tranches[0], deliveryFee: 30000 },
      { ...orderToShip.tranches[0], trancheId: 9100, seq: 2, deliveryFee: 50000 },
    ] }
  const other = { ...orderScheduled, deliveryDistanceKm: null, deliveryAddress: 'Điểm nhận B', status: 'Cancelled', cancelReason: 'Hết thời gian giữ đơn' }
  api.get('/api/operators/me/preorders', operatorOrderListReply([first, other]))
  await page.goto('/operator/preorders')
  const row = page.getByRole('row').filter({ hasText: first.orderNo })
  await expect(row).toContainText('13:45')
  await expect(row).toContainText('Cách trại ≈ 85,2 km')
  await row.getByText('Cách trại', { exact: false }).click()
  const detail = page.getByRole('dialog', { name: `Đơn ${first.orderNo}` })
  await expect(detail).toContainText(first.deliveryAddress)
  await expect(detail).toContainText('Bán kính từ trại tới nơi nhận85,2 km')
  await expect(detail).toContainText('Tổng phụ phí giao xa đã chốt80.000 đ')
  await expect(detail).toContainText('Giao xe lạnh')
  await expect(detail.getByRole('row').filter({ hasText: 'Đợt 2' })).toContainText('50.000 đ')
  await expect(detail.getByRole('link', { name: /Mở mục giao hàng/ })).toHaveAttribute('href', `/operator/batches/${CODE}/deliveries`)
  await page.keyboard.press('Escape')
  const filter = page.getByRole('combobox', { name: 'Lọc theo trạng thái đơn' })
  await filter.selectOption('Cancelled')
  const cancelled = page.getByRole('button', { name: other.orderNo, exact: true })
  await cancelled.press('Enter')
  const second = page.getByRole('dialog', { name: `Đơn ${other.orderNo}` })
  await expect(second).toContainText(other.deliveryAddress)
  await expect(second).toContainText('Bán kính từ trại tới nơi nhậnChưa ghi nhận')
  await expect(second).toContainText(other.cancelReason)
  await second.getByRole('button', { name: 'Đóng' }).click()
  await expect(filter).toHaveValue('Cancelled')
  await expect(page).toHaveURL(/\/operator\/preorders\?status=Cancelled$/)
  expect(api.writes()).toEqual([])
})

test.describe('Lô của tôi', () => {
  const URL = '/operator/batches'
  const LIST = '/api/operators/me/batches'

  test('mỗi Lô một dòng: loại cua, số con, phương thức, giai đoạn, trạng thái; bấm dòng mở trang làm việc', async ({ page, api }) => {
    await page.goto(URL)
    await expect(page.getByRole('heading', { name: 'Lô của tôi', level: 1 })).toBeVisible()
    await expect(page.getByRole('link', { name: 'Tạo Lô P' })).toHaveAttribute('href', '/operator/batches/new')

    const row = (title: string) => page.getByRole('link').filter({ hasText: title })
    await expect(row(batch.title)).toContainText('Lô P · góp vốn')
    // Lô đã chốt vốn hiện số con được cấp vốn thay cho số con kế hoạch.
    await expect(row(batch.title)).toContainText('Cua gạch, 560 con, nuôi 30 ngày')
    await expect(row(batch.title)).toContainText('Đang thu hoạch & phân hạng')
    await expect(row(batch.title).getByRole('img', { name: 'Giai đoạn 3/4: Nuôi & thu hoạch' })).toBeVisible()
    await expect(row(batchRaising.title)).toContainText('Lô T · thương mại')
    await expect(row(batchRaising.title)).toContainText('400 con, nuôi 21 ngày')
    await expect(row(batchRaising.title)).toContainText('Đang lưu nuôi')
    await expect(row(batchFunding.title)).toContainText(`Hạn góp vốn ${vnDay(batchFunding.fundingDeadline!)}`)
    await expect(row(batchFunding.title)).toContainText(`Nhận cua ${vnDay(batchFunding.expectedReceiptDate!)}`)
    await expect(row(batchDraft.title)).toContainText('Bản nháp')
    await expect(row(batchDraft.title).getByRole('img', { name: 'Giai đoạn 1/4: Chuẩn bị' })).toBeVisible()
    // Mã Lô chỉ nằm trong đường dẫn, không hiện cho người nuôi đọc.
    for (const b of batches) await expect(page.getByRole('main')).not.toContainText(b.batchCode)
    expect(api.sent('GET', LIST).map((c) => c.query)).toEqual([{ page: '1', pageSize: '20' }])

    await row(batch.title).click()
    await expect(page).toHaveURL(new RegExp(`/operator/batches/${CODE}$`))
    await expect(page.getByRole('heading', { name: batch.title, level: 1 })).toBeVisible()
  })

  test('Lô đã đóng, đã huỷ và Lô thử nghiệm: giai đoạn đúng thực tế, không hiện mã hay chữ viết tắt', async ({ page, api }) => {
    const lots = [
      batchOf({ batchCode: 'B-3f612f3f612f3f612f', status: 'Closed', title: 'Lô đã đóng' }),
      batchOf({ batchCode: 'B-3f801e3f801e3f801e', status: 'Cancelled', title: 'Lô đã huỷ' }),
      batchOf({ batchCode: 'GT-7K2M9QXA', status: 'GradingTest', batchMode: 'X', title: 'Lô thử phân hạng', hasHolding: false, holdingDays: null, expectedReceiptDate: null }),
    ]
    api.get(LIST, { items: lots, page: 1, pageSize: 20, total: lots.length })
    await page.goto(URL)
    const row = (title: string) => page.getByRole('link').filter({ hasText: title })
    await expect(row('Lô đã đóng').getByRole('img', { name: 'Đã qua cả 4 giai đoạn' })).toBeVisible()
    // Lô huỷ không nhận cua nữa nên không ghi ngày nhận.
    await expect(row('Lô đã huỷ')).not.toContainText('Nhận cua')
    await expect(row('Lô đã huỷ').getByRole('img', { name: /giai đoạn/i })).toHaveCount(0)
    await expect(row('Lô thử phân hạng')).toContainText('Lô thử nghiệm')
    await expect(row('Lô thử phân hạng').getByRole('img', { name: /giai đoạn/i })).toHaveCount(0)
    for (const b of lots) await expect(page.getByRole('main')).not.toContainText(b.batchCode)
    await expect(page.getByRole('main')).not.toContainText('Lô X')
  })

  test('điện thoại: danh sách vừa màn hình, dùng được ô tìm và bộ lọc phương thức', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 812 })
    await page.goto(URL)
    await expect(page.getByText(batch.title)).toBeVisible()
    for (const part of [page.getByLabel('Tìm Lô'), page.getByLabel('Lọc theo phương thức'), page.getByRole('link').filter({ hasText: batch.title })]) {
      const box = (await part.boundingBox())!
      expect(box.x).toBeGreaterThanOrEqual(0)
      expect(box.x + box.width).toBeLessThanOrEqual(375)
    }
  })

  test('lọc theo giai đoạn và phương thức do máy chủ làm', async ({ page, api }) => {
    await page.goto(URL)
    await page.getByRole('tablist', { name: 'Lọc theo giai đoạn' }).getByRole('tab', { name: 'Gọi vốn & mua nguồn' }).click()
    await expect(page.getByText(batchFunding.title)).toBeVisible()
    await expect(page.getByText(batch.title)).toHaveCount(0)
    await page.getByLabel('Lọc theo phương thức').selectOption({ label: 'Lô T · thương mại' })
    await expect(page.getByText('Không có Lô nào khớp bộ lọc')).toBeVisible()
    // Đang lọc thì không gợi ý tạo Lô đầu tiên.
    await expect(page.getByRole('link', { name: 'Tạo Lô P đầu tiên' })).toHaveCount(0)
    expect(api.sent('GET', LIST).map((c) => c.query)).toEqual([
      { page: '1', pageSize: '20' },
      { phase: 'Funding', page: '1', pageSize: '20' },
      { phase: 'Funding', batchMode: 'T', page: '1', pageSize: '20' },
    ])
  })

  test('hộ nuôi chưa có Lô thì gợi ý tạo Lô P đầu tiên', async ({ page, api }) => {
    api.get(LIST, { items: [], page: 1, pageSize: 20, total: 0 })
    await page.goto(URL)
    await expect(page.getByText('Chưa có Lô nào')).toBeVisible()
    await expect(page.getByRole('link', { name: 'Tạo Lô P đầu tiên' })).toHaveAttribute('href', '/operator/batches/new')
  })

  test('Lô bị trả về có nhắc Admin yêu cầu sửa; danh sách dài thì chuyển trang ở máy chủ', async ({ page, api }) => {
    api.get(LIST, (call) => {
      const pageNo = Number(call.query.page)
      const items = pageNo === 1 ? [batchOf({ status: 'NeedsRevision', rejectionReason: 'Thiếu bên thu mua' })] : [batchOf({ batchCode: 'P-2609-01', title: 'Lô ở trang hai', status: 'Closed' })]
      return { items, page: pageNo, pageSize: 20, total: 21 }
    })
    await page.goto(URL)
    await expect(page.getByRole('link').filter({ hasText: batch.title })).toContainText('Cần sửa lạiAdmin yêu cầu sửa')
    await expect(page.getByText('1–20 trong 21 Lô')).toBeVisible()
    await page.getByRole('button', { name: 'Trang sau' }).click()
    await expect(page.getByText('Lô ở trang hai')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Trang sau' })).toBeDisabled()
    expect(api.sent('GET', LIST).at(-1)!.query).toEqual({ page: '2', pageSize: '20' })
  })

  test('không tải được danh sách thì báo lỗi của máy chủ và thử lại được', async ({ page, api }) => {
    let failing = true
    api.get(LIST, () => (failing ? reply(403, { status: 403, detail: 'Hồ sơ hộ nuôi đang bị tạm dừng.' }) : { items: batches, page: 1, pageSize: 20, total: batches.length }))
    await page.goto(URL)
    const error = page.getByRole('alert').filter({ hasText: 'Không tải được dữ liệu' })
    await expect(error).toContainText('Hồ sơ hộ nuôi đang bị tạm dừng.')
    failing = false
    await error.getByRole('button', { name: 'Thử lại' }).click()
    await expect(page.getByText(batch.title)).toBeVisible()
  })
})

test.describe('Giao hàng ở mọi Lô', () => {
  const URL = '/operator/deliveries'

  test('mở từng đợt để xem giờ Việt Nam, điểm nhận, cam kết giao xa và phụ phí đơn cũ', async ({ page, api }) => {
    await page.clock.setFixedTime(new Date('2026-12-02T07:00:00Z'))
    const order = { ...trancheToShip, promisedAt: '2026-12-02T08:30:00Z', placedAt: '2026-12-02T06:45:34Z', deliveryDistanceKm: 35, currentDeliveryRadiusKm: 150 }
    const longDistance = {
      ...order, orderNo: 'OD-CAMKET', trancheId: 9100, deliveryDistanceKm: 85.2, outsideRadius: true,
      orderDeliveryFeeTotal: null, deliveryFee: null,
      deliveryTerms: 'Cam kết giao xa v1: Tôi hiểu cua giao xa có thể yếu đi khi vận chuyển.',
    }
    const quoted = { ...order, orderNo: 'OD-BAOPHI', outsideRadius: true, currentDeliveryRadiusKm: 200,
      orderDeliveryFeeTotal: 150000, deliveryTerms: 'Giao bằng xe lạnh' }
    api.get(`/api/batches/${CODE}/delivery-tranches`, [order, longDistance,
      { ...quoted, trancheId: 9101, seq: 1, deliveryFee: 0 },
      { ...quoted, trancheId: 9102, seq: 2, deliveryFee: 150000 }])
    await page.goto(URL)
    const row = page.getByRole('row').filter({ hasText: order.orderNo })
    await expect(row).toContainText('13:45')
    const appointment = row.getByText(/Hẹn giao đến người mua:.*15:30/)
    await expect(row.getByText('Sắp giao hôm nay')).toHaveClass(/os-timing--today/)
    const reminder = row.getByText('Kiểm tra khả năng giao đúng hẹn')
    for (const width of [1280, 390]) {
      await page.setViewportSize({ width, height: 850 })
      await expect(appointment).toBeVisible()
      await expect(reminder).toBeVisible()
      const headingBox = (await appointment.boundingBox())!
      expect((await reminder.boundingBox())!.y).toBeGreaterThanOrEqual(headingBox.y + headingBox.height - 1)
    }
    await page.clock.setFixedTime(new Date('2026-12-02T18:30:00Z'))
    await expect(row.getByText('Đã quá hẹn 10 giờ')).toHaveClass(/os-timing--late/)
    await expect(row.getByText('Sắp giao hôm nay')).toHaveCount(0)
    await expect(reminder).toHaveCount(0)
    await page.setViewportSize({ width: 1280, height: 850 })
    await row.getByRole('cell').filter({ hasText: order.recipientName }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText(order.deliveryAddress)
    await expect(dialog).toContainText('35 km')
    await expect(dialog).toContainText('150 km')
    await expect(dialog.locator('dt').filter({ hasText: 'Phụ phí giao xa đợt này' })).toHaveCount(0)
    await dialog.getByRole('button', { name: 'Đóng' }).click()

    await page.getByRole('button', { name: 'Xem đơn OD-CAMKET, đợt 1' }).press('Enter')
    await expect(dialog).toContainText('85,2 km')
    await expect(dialog.locator('dt').filter({ hasText: 'Cam kết giao xa của khách' }).locator('+ dd')).toHaveText(longDistance.deliveryTerms)
    await expect(dialog.locator('dt').filter({ hasText: 'Phụ phí giao xa đợt này' })).toHaveCount(0)
    await dialog.getByRole('button', { name: 'Đóng' }).click()

    for (const [seq, fee] of [[1, '0 đ'], [2, '150.000 đ']] as const) {
      await page.getByRole('button', { name: `Xem đơn OD-BAOPHI, đợt ${seq}` }).press('Enter')
      await expect(dialog.locator('dt').filter({ hasText: 'Phụ phí giao xa đợt này' }).locator('+ dd')).toHaveText(fee)
      await expect(dialog).toContainText('Tổng phụ phí đã chốt cả đơn150.000 đ')
      await expect(dialog).toContainText(quoted.deliveryTerms)
      await dialog.getByRole('button', { name: 'Đóng' }).click()
    }
    expect(api.writes()).toEqual([])
  })

  test('gộp mọi đợt giao của các Lô đã mở, đợt còn việc ở trên, đợt đã giao xong vẫn thấy ngay', async ({ page, api }) => {
    await page.goto(URL)
    await expect(page.getByRole('heading', { name: 'Giao hàng', level: 1 })).toBeVisible()
    const filter = page.getByRole('tablist', { name: 'Lọc đợt giao' })
    await expect(filter.getByRole('tab')).toHaveText(['Tất cả3', 'Cần lập chuyến1', 'Chờ xuất1', 'Đang giao', 'Đã nghiệm thu1'])
    await expect(filter.getByRole('tab', { name: /^Tất cả/ })).toHaveAttribute('aria-selected', 'true')
    // Đợt còn việc xếp theo hẹn gần nhất, đợt đã giao xong ở dưới cùng.
    await expect(page.locator('tbody tr')).toHaveText([new RegExp(orderScheduled.orderNo), new RegExp(orderToShip.orderNo), new RegExp(orderDone.orderNo)])

    const row = (orderNo: string) => page.getByRole('row').filter({ hasText: orderNo })
    await filter.getByRole('tab', { name: /^Cần lập chuyến/ }).click()
    await expect(row(orderToShip.orderNo)).toContainText(trancheToShip.recipientName)
    await expect(row(orderToShip.orderNo).getByRole('link', { name: `Lô ${CODE}` })).toHaveAttribute('href', `/operator/batches/${CODE}/deliveries`)
    await expect(row(orderToShip.orderNo).getByRole('button', { name: 'Lập chuyến' })).toBeVisible()
    await expect(row(orderScheduled.orderNo)).toHaveCount(0)

    await filter.getByRole('tab', { name: /^Chờ xuất/ }).click()
    await expect(row(orderScheduled.orderNo)).toContainText(trancheScheduled.recipientName)
    await expect(row(orderScheduled.orderNo).getByRole('link', { name: 'Cân xuất giao' })).toHaveAttribute('href', `/operator/deliveries/${SHIPMENT_NO}`)

    await filter.getByRole('tab', { name: /^Đang giao/ }).click()
    await expect(page.getByText('Không có chuyến nào đang giao')).toBeVisible()

    // Đang ở mục khác mà gõ tìm thì vẫn ra đơn đã giao xong: theo mã chuyến, mã đơn, tên không dấu, số điện thoại không cách.
    const search = page.getByRole('searchbox', { name: 'Tìm đợt giao' })
    for (const text of ['SH-2611-0027', orderDone.orderNo.toLowerCase(), 'bep co ba', '0977555666']) {
      await search.fill(text)
      await expect(page.locator('tbody tr')).toHaveText([new RegExp(orderDone.orderNo)])
    }
    await search.fill('không có đơn này')
    await expect(page.getByText('Không tìm thấy đợt giao phù hợp')).toBeVisible()
    await search.fill('')
    await expect(page.locator('tbody tr')).toHaveCount(3)

    // Chỉ hỏi đợt giao của Lô đã mở; Lô nháp không được hỏi.
    const asked = api.sent('GET', /\/delivery-tranches$/).map((c) => c.path).sort()
    expect(asked).toEqual([batch, batchFunding, batchRaising].map((b) => `/api/batches/${b.batchCode}/delivery-tranches`).sort())
    expect(api.writes()).toEqual([])
  })

  test('mục không có việc thì báo trống', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/delivery-tranches`, [trancheScheduled])
    await page.goto(URL)
    const filter = page.getByRole('tablist', { name: 'Lọc đợt giao' })
    await expect(page.getByRole('row').filter({ hasText: orderScheduled.orderNo })).toBeVisible()
    await filter.getByRole('tab', { name: /^Cần lập chuyến/ }).click()
    await expect(page.getByText('Không có đợt nào chờ lập chuyến')).toBeVisible()
  })

  test('nhân viên hộ nuôi được nhắc chỉ chủ hộ lập chuyến và xuất hàng', async ({ page, api }) => {
    await page.goto(URL)
    await expect(page.getByRole('row').filter({ hasText: orderToShip.orderNo })).toBeVisible()
    await expect(page.getByText('Chỉ chủ hộ nuôi lập chuyến và xuất hàng.')).toHaveCount(0)

    const staff: OperatorResponse = { ...farm, memberRole: 'Staff' }
    api.get('/api/operators/me', staff)
    await page.reload()
    await expect(page.getByText('Chỉ chủ hộ nuôi lập chuyến và xuất hàng.')).toBeVisible()
    await expect(page.getByText('Nhân viên hộ nuôi')).toBeVisible()
  })

  test('chưa có đợt giao nào thì chỉ dẫn khi nào mới có', async ({ page, api }) => {
    api.get(/\/delivery-tranches$/, [])
    await page.goto(URL)
    await expect(page.getByText('Chưa có đợt giao nào')).toBeVisible()
    await expect(page.getByText('Đợt giao có khi Lô đã mở và đơn đặt trước được xác nhận.')).toBeVisible()
    await expect(page.getByRole('tablist', { name: 'Lọc đợt giao' })).toHaveCount(0)
  })

  test('một Lô không tải được đợt giao thì báo lỗi, thử lại thì hiện đủ', async ({ page, api }) => {
    let failing = true
    api.get(`/api/batches/${batchRaising.batchCode}/delivery-tranches`, () => (failing ? reply(500, { status: 500, detail: 'Máy chủ đang bận, thử lại sau.' }) : []))
    await page.goto(URL)
    const error = page.getByRole('alert').filter({ hasText: 'Không tải được dữ liệu' })
    await expect(error).toContainText('Máy chủ đang bận, thử lại sau.')
    failing = false
    await error.getByRole('button', { name: 'Thử lại' }).click()
    await expect(page.getByRole('row').filter({ hasText: orderToShip.orderNo })).toBeVisible()
  })
})
