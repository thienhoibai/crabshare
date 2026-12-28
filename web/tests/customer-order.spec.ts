/* Cổng khách hàng: danh sách đơn (/customer) và chi tiết một đơn (/customer/orders/:orderNo) với đặt cọc, nghiệm thu, từ chối nhận, huỷ đơn. */
import { shortCode } from '../src/shared/lib/shortCode'
import type { CancelPreorderRequest, PreorderResponse, RefuseDeliveryRequest, ShipmentResponse, SplitTranchesRequest } from '../src/shared/api/api.gen'
import { aside, dateFromNow, daysFromNow, expect, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import {
  deliveriesAccepted, deliveriesToAccept, mockCustomer, orderDelivering, orderPending, shipmentAccepted, shipmentHeld, shipmentToAccept,
} from './support/customer'
import { customerOrderListReply } from './support/lists'
import { trace } from './support/public'

const SHIP = shipmentToAccept.shipmentNo

test('khách xem mã cua, hạng và tổng cân theo chuyến trên phiếu đối chiếu', async ({ page, api }) => {
  mockCustomer(api)
  const prefix = shipmentToAccept.lines[0].specCode.replace(/-(M|L|XL)-.*$/, '')
  api.get('/api/specs', [{ specCode: `${prefix}-M-G1`, name: 'Cua size M', sizeCode: 'M', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' }])
  api.get(`/api/shipments/${SHIP}/weight-report`, {
    crabs: [{ crabCode: 'CUA-350', lineId: shipmentToAccept.lines[0].lineId, size: 'M', grade: 'G1', weightG: 350, measuredAt: shipmentToAccept.dispatchedAt, source: 'Trạm cân' }],
    reweighs: [], lines: shipmentToAccept.lines, dispatchedAt: shipmentToAccept.dispatchedAt, receiptAt: null,
  })
  await signIn(page, 'Customer')
  await page.goto(`/customer/orders/${orderDelivering.orderNo}`, { waitUntil: 'domcontentloaded' })
  await page.getByRole('button', { name: 'Xem phiếu đối chiếu cân' }).click()
  await page.getByText('Cân lúc phân hạng · 1 con · 0,35 kg đã ghi').click()
  await expect(page.getByText('CUA-350', { exact: true })).toBeVisible()
  await expect(page.getByText('300–<350 g · Đạt', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Tải Excel' })).toBeEnabled()
})

test('hết cua để giao: khách thấy tiền chờ hoàn rồi tiền đã hoàn', async ({ page, api }) => {
  mockCustomer(api)
  const order = { ...orderDelivering, status: 'Refunded' }
  const path = `/api/preorders/${order.orderNo}`
  const details = { ...deliveriesToAccept, status: order.status, batchHasNoStock: true, shipments: [] }
  api.get(path, order)
  api.get(`${path}/deliveries`, { ...details, refundPending: order.depositAmount })
  await signIn(page, 'Customer')
  await page.goto(`/customer/orders/${order.orderNo}`)
  await expect(page.getByText('Chờ hoàn tiền', { exact: true })).toBeVisible()
  await expect(page.getByText('Tiền chờ hoàn', { exact: true })).toBeVisible()
  api.get(`${path}/deliveries`, { ...details, refundPaid: order.depositAmount })
  await page.reload()
  await expect(page.getByText('Tiền đã hoàn', { exact: true })).toBeVisible()
  await expect(page.getByText('Tiền chờ hoàn', { exact: true })).toHaveCount(0)
})
const panel = (page: Page, title: string | RegExp) => page.locator('section', { has: page.getByRole('heading', { name: title }) })

async function open(page: Page, api: Api, path: string) {
  mockCustomer(api)
  await signIn(page, 'Customer')
  await page.goto(path)
}

test.describe('/customer', () => {
  test('phân biệt mua trực tiếp, tiền cọc và trạng thái xử lý', async ({ page, api }) => {
    mockCustomer(api)
    const direct = { ...orderDelivering, isPrepaidResale: true, depositAmount: 0, resalePaymentStatus: 'Paid' }
    const paid = { ...direct, orderNo: 'ML-PAID', status: 'Confirmed' }
    const pending = { ...direct, orderNo: 'ML-PENDING', status: 'PendingPayment', resalePaymentStatus: 'Pending', holdExpiresAt: dateFromNow(1) }
    const done = { ...direct, orderNo: 'ML-DONE', status: 'Completed' }
    const closed = { ...direct, orderNo: 'ML-EXPIRED', status: 'Cancelled', resalePaymentStatus: 'Expired' }
    api.get('/api/preorders', customerOrderListReply([orderDelivering, pending, paid, done, closed]))
    api.get('/api/preorders/ML-PAID/deliveries', { ...deliveriesToAccept, shipments: [] })
    await signIn(page, 'Customer')
    await page.goto('/customer')
    const row = (orderNo: string) => page.getByRole('link', { name: new RegExp('Xem đơn ' + shortCode(orderNo)) })
    await expect(row(orderDelivering.orderNo)).toContainText('Bao tiêu')
    await expect(row(orderDelivering.orderNo)).toContainText('Đã cọc')
    await expect(row(pending.orderNo)).toContainText('Chờ thanh toán')
    await expect(row(paid.orderNo)).toContainText('Mua trực tiếp')
    await expect(row(paid.orderNo)).toContainText('Chờ trại giao')
    await expect(row(paid.orderNo)).toContainText('Đã thanh toán')
    await expect(row(paid.orderNo)).not.toContainText('cọc')
    await expect(row(done.orderNo)).toHaveCount(0)
    await page.getByRole('tab', { name: /Đã xong/ }).click()
    await expect(row(done.orderNo)).toContainText('Hoàn tất')
    await expect(row(done.orderNo)).toContainText('Đã thanh toán')
    await expect(row(closed.orderNo)).toContainText('Hết hạn thanh toán')
    await expect(row(paid.orderNo)).toHaveCount(0)
  })

  test('hạn huỷ tự khoá đúng 12 giờ trước khi xuất, kể cả đang mở xác nhận', async ({ page, api }) => {
    const now = new Date('2026-12-07T06:59:00+07:00')
    await page.clock.setFixedTime(now)
    mockCustomer(api)
    const path = `/api/preorders/${orderDelivering.orderNo}`
    api.get(path, { ...orderDelivering, status: 'Confirmed', cancellationClosesAt: '2026-12-07T07:00:00+07:00',
      cancellationDepositLoss: 150_000 })
    api.get(path + '/deliveries', { ...deliveriesToAccept, shipments: [] })
    await signIn(page, 'Customer')
    await page.goto(`/customer/orders/${orderDelivering.orderNo}`)
    const cancel = aside(page).getByRole('button', { name: 'Huỷ đơn' })
    await cancel.click()
    const dialog = page.getByRole('dialog')
    await expect(dialog).toContainText(`Huỷ đơn sẽ mất phần cọc còn lại ${vnd(150_000)}.`)
    await page.clock.setFixedTime(new Date(now.getTime() + 60_000))
    await expect(dialog.getByRole('button', { name: 'Huỷ đơn và chịu mất cọc' })).toBeDisabled()
    await expect(dialog).toContainText('Đã hết hạn huỷ')
    await page.keyboard.press('Escape')
    await expect(cancel).toBeDisabled()
    expect(api.sent('POST', path + '/cancel')).toHaveLength(0)
  })

  test('sau khi huỷ hiển thị đúng số tiền cọc đã mất', async ({ page, api }) => {
    mockCustomer(api)
    const path = `/api/preorders/${orderDelivering.orderNo}`
    const order = { ...orderDelivering, status: 'Confirmed', cancellationDepositLoss: 150_000 }
    const cancelled = { ...order, status: 'Forfeited', cancelReason: 'Khách huỷ đơn' }
    let done = false
    api.get(path, () => done ? cancelled : order)
    api.get(path + '/deliveries', { ...deliveriesToAccept, shipments: [] })
    api.post(path + '/cancel', () => { done = true; return cancelled })
    await signIn(page, 'Customer')
    await page.goto(`/customer/orders/${order.orderNo}`)
    await aside(page).getByRole('button', { name: 'Huỷ đơn' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Huỷ đơn và chịu mất cọc' }).click()
    await expect(page.getByRole('status').filter({ hasText: `Tiền cọc đã mất: ${vnd(150_000)}` })).toBeVisible()
    await expect(page.getByText(`Đơn đã mất cọc ${vnd(150_000)}.`, { exact: false })).toBeVisible()
  })

  /** Khách đã nhận hàng, còn thiếu 1.368.000 đ và quá hạn trả: đơn mất cọc, mã cũ bị huỷ. */
  const inDebt: PreorderResponse = { ...orderDelivering, status: 'Forfeited', cancellationDepositLoss: 0, cancelReason: 'Quá hạn trả phần còn lại', unpaidDebt: 1_368_000 }
  const debtTrip: ShipmentResponse = {
    ...shipmentAccepted, acceptance: { ...shipmentAccepted.acceptance!, balanceDueAt: daysFromNow(-1), debtPayable: true },
    balance: { ...shipmentAccepted.balance!, expiresAt: daysFromNow(-1), status: 'Cancelled' },
  }

  test('quá hạn trả sau khi đã nhận hàng: nói số còn nợ, lấy mã mới rồi trả được', async ({ page, api }) => {
    mockCustomer(api)
    const path = `/api/preorders/${inDebt.orderNo}`
    const code = { ...debtTrip.balance!, paymentRequestId: 92, referenceCode: 'CSNOMOI', qrContent: 'VIETQR|SANDBOX|CSNOMOI|1368000', expiresAt: daysFromNow(1), status: 'Pending' }
    let [order, trip, paid] = [inDebt, debtTrip, false]
    api.get(path, () => order)
    api.get(path + '/deliveries', () => ({ ...deliveriesAccepted, status: order.status, shipments: [trip] }))
    api.get('/api/payment-requests/92', () => ({ ...code, status: paid ? 'Paid' : 'Pending' }))
    api.post(`/api/shipments/${SHIP}/debt-payment`, () => { trip = { ...trip, balance: code }; return trip })
    await signIn(page, 'Customer')
    await page.goto(`/customer/orders/${inDebt.orderNo}`)
    const card = panel(page, `Trả nợ · ${SHIP}`)
    await expect(page.getByText(`Đã quá hạn trả. Bạn còn nợ ${vnd(1_368_000)}.`)).toHaveCount(1)
    await expect(card).toContainText(`Còn nợ${vnd(1_368_000)}`)
    await expect(page.locator('header.op-heading')).toContainText('Còn nợ')
    await expect(page.getByText('mất cọc', { exact: false })).toHaveCount(0)
    await expect(page.getByText('Sắp hết hạn trả', { exact: false })).toHaveCount(0)
    await expect(card).not.toContainText(debtTrip.balance!.referenceCode)

    await card.getByRole('button', { name: 'Lấy mã để trả nợ' }).click()
    await expect(card.locator('.vq-info__ref')).toHaveText('CSNOMOI')
    await expect(card.getByRole('button', { name: 'Lấy mã để trả nợ' })).toHaveCount(0)
    expect(api.writes()).toEqual([`POST /api/shipments/${SHIP}/debt-payment`])

    // Tiền về: hết nợ, đơn vẫn đóng.
    trip = { ...trip, acceptance: { ...trip.acceptance!, balancePaidAt: daysFromNow(0), debtPayable: null }, balance: { ...code, status: 'Paid' } }
    order = { ...order, unpaidDebt: null }
    paid = true
    await expect(page.getByText('Bạn đã trả đủ tiền của phần cua đã nhận. Đơn vẫn đóng vì trả quá hạn.')).toBeVisible()
    await expect(card).toHaveCount(0)
    await expect(page.locator('header.op-heading')).toContainText('Đã trả nợ')
    await expect(page.getByText('mất cọc', { exact: false })).toHaveCount(0)
  })

  test('vừa quá hạn: chờ máy chủ đóng đơn rồi mới hiện nút lấy mã; Lô công bố quyết toán thì hết nhận', async ({ page, api }) => {
    mockCustomer(api)
    const path = `/api/preorders/${inDebt.orderNo}`
    const state = (debtPayable: boolean | null): ShipmentResponse => ({ ...debtTrip, acceptance: { ...debtTrip.acceptance!, debtPayable } })
    let trip = state(null)
    api.get(path, () => (trip.acceptance!.debtPayable === null ? orderDelivering : inDebt))
    api.get(path + '/deliveries', () => ({ ...deliveriesAccepted, shipments: [trip] }))
    await signIn(page, 'Customer')
    await page.goto(`/customer/orders/${inDebt.orderNo}`)
    const card = panel(page, `Trả nợ · ${SHIP}`)
    await expect(card).toContainText('Mã chuyển khoản cũ đã hết hạn')
    await expect(card.getByRole('button', { name: 'Lấy mã để trả nợ' })).toHaveCount(0)
    trip = state(true)
    await expect(card.getByRole('button', { name: 'Lấy mã để trả nợ' })).toBeVisible({ timeout: 8_000 })
    trip = state(false)
    await page.reload()
    await expect(card).toContainText('Lô đã công bố quyết toán nên không nhận trả nợ trên web nữa. Liên hệ Admin để trả khoản này.')
    trip = { ...state(false), acceptance: { ...state(false).acceptance!, debtOffset: 1_368_000 } }
    await page.reload()
    await expect(card).toContainText(`${vnd(1_368_000)} tiền cua bạn còn nợ được trừ vào tiền chia của bạn ở Lô này.`)
    await expect(card.getByRole('button', { name: 'Lấy mã để trả nợ' })).toHaveCount(0)
    expect(api.writes()).toEqual([])
  })

  test('đơn còn nợ nằm ở mục đang xử lý và đứng trong việc cần làm', async ({ page, api }) => {
    mockCustomer(api)
    const settled = { ...inDebt, orderNo: 'PO2611000040', unpaidDebt: null, tranches: inDebt.tranches.map((t) => ({ ...t, status: 'Completed' })) }
    api.get('/api/preorders', customerOrderListReply([inDebt, settled]))
    api.get(`/api/preorders/${inDebt.orderNo}/deliveries`, { ...deliveriesAccepted, shipments: [debtTrip] })
    await signIn(page, 'Customer')
    await page.goto('/customer')
    const task = panel(page, 'Việc cần làm').getByRole('link', { name: `Trả nợ chuyến ${SHIP}` })
    await expect(task).toHaveAttribute('href', `/customer/orders/${inDebt.orderNo}#shipment-${SHIP}`)
    await expect(task).toContainText(`${vnd(1_368_000)}, đã quá hạn`)
    await expect(page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(inDebt.orderNo)}`) })).toContainText(`Còn nợ${vnd(1_368_000)}`)
    // Trả xong thì sang mục đã xong; cọc đã trừ vào tiền hàng nên không ghi là mất.
    await expect(page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(settled.orderNo)}`) })).toHaveCount(0)
    await page.getByRole('tab', { name: /Đã xong/ }).click()
    const done = page.getByRole('link', { name: `Xem đơn ${shortCode(settled.orderNo)}, Đã trả nợ` })
    await expect(done.locator('dl')).toContainText(`Tiền cọc${vnd(settled.depositAmount)}`)
    await expect(done.locator('dl')).toContainText('Lịch giaoĐã giao')
  })

  test('đọc được trạng thái và đợt giao của đơn trên điện thoại mà không cần cuộn ngang', async ({ page, api }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await open(page, api, '/customer')
    const order = page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(orderDelivering.orderNo)}`) })
    await expect(order).toContainText('Đang giao theo đợt')
    await expect(order).toContainText('Giao đợt 1')
    const geometry = await order.evaluate((element) => ({ width: element.clientWidth, content: element.scrollWidth }))
    expect(geometry.content).toBeLessThanOrEqual(geometry.width + 1)
    await expect(page.getByRole('main').locator('.op-tablewrap')).toHaveCount(0)
  })

  test('chuông của khách hàng hiện việc cần làm và đọc đúng thời hạn giữ đơn', async ({ page, api }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    mockCustomer(api)
    api.get('/api/preorders', customerOrderListReply([{ ...orderPending, holdExpiresAt: '2000-01-01T00:00:00Z' }, orderDelivering]))
    await signIn(page, 'Customer')
    await page.goto('/customer/notifications')
    await expect(page.getByRole('heading', { name: 'Thông báo', exact: true })).toBeVisible()
    await expect(page.getByRole('link', { name: `Nghiệm thu chuyến ${SHIP}` })).toHaveAttribute('href', `/customer/orders/${orderDelivering.orderNo}#shipment-${SHIP}`)
    await expect(page.getByRole('link', { name: `Đặt cọc đơn ${shortCode(orderPending.orderNo)}` })).toHaveCount(0)
    const header = await page.getByRole('banner').boundingBox()
    expect(header!.height).toBeLessThan(76)
    expect(api.sent('GET', '/api/me/notifications')).toEqual([])
    await page.goto('/customer')
    await expect(page.getByRole('link', { name: `Xem đơn ${shortCode(orderPending.orderNo)}, Hết hạn đặt cọc` })).toBeVisible()
  })

  test('đầu trang là việc cần làm, bên dưới là các đơn đang chạy', async ({ page, api }) => {
    await open(page, api, '/customer')
    await expect(page.getByRole('heading', { name: 'Đơn của tôi' })).toBeVisible()

    const todo = panel(page, 'Việc cần làm')
    const pay = todo.getByRole('link', { name: `Đặt cọc đơn ${shortCode(orderPending.orderNo)}` })
    await expect(pay).toHaveAttribute('href', `/customer/orders/${orderPending.orderNo}#deposit`)
    await expect(pay).toContainText(vnd(2_685_600))
    const accept = todo.getByRole('link', { name: `Nghiệm thu chuyến ${SHIP}` })
    await expect(accept).toHaveAttribute('href', `/customer/orders/${orderDelivering.orderNo}#shipment-${SHIP}`)
    await expect(accept).toContainText(`Đơn ${shortCode(orderDelivering.orderNo)}, đợt 1`)

    await expect(page.getByRole('tab', { name: /Đang xử lý/ })).toHaveAttribute('aria-selected', 'true')

    // Dòng đầu mỗi đơn là hàng đã mua và số lượng đúng như khách đặt (theo con hoặc theo kg); mã Lô, mã đơn để dòng nhỏ.
    const pending = page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(orderPending.orderNo)}`) })
    const goods = pending.locator('.customer-order-row__goods li')
    await expect(goods).toHaveText(['Cua gạch L hạng A30 con', 'Cua gạch M hạng A5 kg'])
    await expect(pending).toContainText(`Lô ${orderPending.batchTitle}`)
    await expect(pending).toContainText(`Giao tới ${orderPending.deliveryAddress}`)
    await expect(pending).toContainText(`Mã đơn ${shortCode(orderPending.orderNo)}`)
    await expect(pending).not.toContainText(orderPending.batchCode)
    await expect(pending).toContainText(`Tạm tính${vnd(8_952_000)}`)
    await expect(pending).toContainText('Cần chuyển cọc')
    await expect(pending).toContainText('Chờ đặt cọc')
    await expect(pending).toContainText('Giao đợt 1')
    const delivering = page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(orderDelivering.orderNo)}`) })
    await expect(delivering.locator('.customer-order-row__goods li')).toHaveText(['Cua thịt L hạng A60 con'])
    await expect(delivering).toContainText('Đã cọc')
    await expect(delivering).toContainText('Giao đợt 1')
    await expect(delivering).toContainText('Đã xuất hàng')
    await expect(delivering).toContainText('Đang giao theo đợt')
    // Chỉ một nhãn trạng thái mỗi đơn, tiền cọc và đợt giao đọc bằng chữ.
    await expect(delivering.locator('.op-badge')).toHaveCount(1)

    expect(api.sent('GET', '/api/preorders').map((c) => c.query).sort((a, b) => Number(a.pageSize) - Number(b.pageSize))).toEqual([
      { state: 'Open', page: '1', pageSize: '20' },
      { state: 'Open', page: '1', pageSize: '100' },
    ])
    // Chỉ đơn đã tới giai đoạn giao mới cần hỏi chuyến giao.
    expect(api.sent('GET', /\/deliveries$/).map((c) => c.path)).toEqual([`/api/preorders/${orderDelivering.orderNo}/deliveries`])

    await page.getByRole('tab', { name: /Đã xong/ }).click()
    await expect(page.getByText('Không có đơn nào ở mục này')).toBeVisible()

    await accept.click()
    await expect(page).toHaveURL(new RegExp(`/customer/orders/${orderDelivering.orderNo}#shipment-${SHIP}$`))
    await expect(page.getByRole('heading', { name: `Nghiệm thu chuyến ${SHIP}` })).toBeVisible()
  })

  test('chưa có đơn nào thì dẫn tới cua đang bán', async ({ page, api }) => {
    mockCustomer(api)
    api.get('/api/preorders', customerOrderListReply([]))
    await signIn(page, 'Customer')
    await page.goto('/customer')
    await expect(page.getByText('Bạn chưa có đơn hàng nào')).toBeVisible()
    await expect(page.getByRole('main').getByRole('link', { name: 'Xem cua đang bán' })).toHaveAttribute('href', '/customer/direct-sales')
  })
})

test.describe('/customer/orders/:orderNo', () => {
  test('xác nhận nghiệm thu: xác nhận xong có mã QR, trả đủ thì trại mới giao cua và có hoá đơn đợt', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    let state = deliveriesToAccept
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, () => state)
    api.post(`/api/shipments/${SHIP}/acceptance/confirm`, () => {
      state = { ...deliveriesAccepted, shipments: [shipmentHeld], invoices: [], returnWindowEndsAt: null }
      return shipmentHeld
    })

    await expect(page.getByRole('heading', { name: `Đơn ${shortCode(orderDelivering.orderNo)}` })).toBeVisible()
    await expect(page.getByText(/· Lô Cua thịt Ngọc Hiển đợt 2$/)).toBeVisible()
    await expect(page.getByRole('link', { name: 'Xem Lô T-2611-02' })).toHaveAttribute('href', '/batches/T-2611-02')
    await expect(page.locator('header.op-heading')).toContainText('Đang giao theo đợt')

    const todo = panel(page, `Nghiệm thu chuyến ${SHIP}`)
    await expect(todo).toContainText('Đợt 1')
    await expect(todo).toContainText('Nghiệm thu29 con · 10,1 kg')
    await expect(todo).toContainText('Từ chối1 con')
    await expect(todo).toContainText(`Tiền hàng${vnd(3_636_000)}`)
    await expect(todo).toContainText('Chênh lệch: Một con yếu khi nhận')
    // Số liệu cân hai lần gấp lại, mở ra mới thấy.
    await todo.getByText('Số liệu cân').click()
    const weights = todo.getByRole('row', { name: /Cua thịt L hạng A/ })
    await expect(weights).toContainText('30 con · 10,6 kg')
    await expect(weights).toContainText('hao hụt 0,2 kg')
    await expect(weights).toContainText('từ chối 1 con')

    const facts = page.locator('main dl.op-facts').last()
    await expect(facts).toContainText('Số lượng60 con')
    await expect(facts).toContainText(`Giá trị ước tính${vnd(7_560_000)}`)
    await expect(facts).toContainText(`Tiền cọc 30%${vnd(2_268_000)}`)
    await expect(facts).toContainText(`Cọc còn để trừ tiền hàng${vnd(2_268_000)}`)

    const tranches = panel(page, 'Đợt giao')
    await expect(tranches.getByRole('row', { name: /Đợt 1/ })).toContainText('Đã xuất hàng')
    await expect(tranches.getByRole('row', { name: /Đợt 2/ })).toContainText('Đã lên lịch')
    // Đơn đang giao: không còn chia lại đợt, không còn tự huỷ.
    await expect(tranches.getByRole('button', { name: 'Chia lại' })).toHaveCount(0)
    await expect(aside(page).getByRole('button', { name: 'Huỷ đơn' })).toHaveCount(0)

    // QR gắn theo đơn: dẫn tới trang truy xuất của đơn.
    await expect(aside(page).getByRole('link', { name: /QR truy xuất của đơn/ })).toHaveAttribute('href', `/trace/${trace.traceCode}`)
    await expect(aside(page).getByRole('img', { name: `Mã QR truy xuất của đơn ${shortCode(orderDelivering.orderNo)}` })).toBeVisible()
    await expect(aside(page)).toContainText('Nhà hàng Biển Xanh, 12 Lê Lợi, Quận 1')
    await expect(aside(page)).toContainText('298 km')

    await todo.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()
    const dialog = page.getByRole('dialog', { name: `Xác nhận nghiệm thu chuyến ${SHIP}` })
    await expect(dialog).toContainText('Nghiệm thu29 con · 10,1 kg')
    await expect(dialog).toContainText(`Tiền hàng${vnd(3_636_000)}`)
    await expect(dialog).toContainText(`Trừ vào tiền cọc${vnd(2_268_000)}`)
    await expect(dialog).toContainText(`Còn phải trả${vnd(1_368_000)}`)
    expect(api.writes()).toEqual([])
    await dialog.getByRole('button', { name: 'Xác nhận nghiệm thu' }).click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã xác nhận nghiệm thu.' })).toBeVisible()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `/api/shipments/${SHIP}/acceptance/confirm`).map((c) => c.body)).toEqual([null])
    expect(api.writes()).toEqual([`POST /api/shipments/${SHIP}/acceptance/confirm`])

    const balance = panel(page, `Trả tiền để nhận cua · ${SHIP}`)
    await expect(balance).toContainText('Chờ trả tiền')
    await expect(balance).toContainText('Trại giữ cua cho tới khi nhận đủ tiền.')
    await expect(balance.getByRole('timer')).toHaveText(/Trả trong \d\d:\d\d/)
    await expect(balance.getByRole('button', { name: /Trả cả chuyến|Từ chối nhận/ })).toHaveCount(0)
    await expect(page.getByRole('tab', { name: /Hoá đơn/ })).toHaveCount(0)
    await expect(balance).toContainText(`Tiền hàng (10,1 kg)${vnd(3_636_000)}`)
    await expect(balance).toContainText(`Tiền cọc đã trừ${vnd(2_268_000)}`)
    await expect(balance).toContainText(`Còn phải trả${vnd(1_368_000)}`)
    await expect(balance.getByRole('img', { name: `Mã VietQR chuyển ${vnd(1_368_000)}, nội dung CSB7Q2K9` })).toBeVisible()
    await expect(page.locator('main dl.op-facts').last()).toContainText(`Cọc còn để trừ tiền hàng${vnd(0)}`)

    // Quá hạn mà trại còn đứng chờ: mã vẫn dùng được, trả xong là nhận cua.
    state = { ...state, shipments: [{ ...shipmentHeld, acceptance: { ...shipmentHeld.acceptance!, balanceDueAt: daysFromNow(-0.001) } }] }
    await expect(balance).toContainText('Trại còn chờ thì bạn vẫn trả được ngay bây giờ.', { timeout: 10_000 })
    await expect(balance.getByRole('img', { name: /Mã VietQR/ })).toBeVisible()
    const paidAt = daysFromNow(0)
    state = { ...deliveriesAccepted, shipments: [{ ...shipmentHeld, status: 'Accepted', deliveredAt: paidAt, returnWindowEndsAt: daysFromNow(1), acceptance: { ...shipmentHeld.acceptance!, balancePaidAt: paidAt } }] }
    await expect(page.getByText('Đã nhận đủ tiền. Trại giao cua cho bạn ngay bây giờ.')).toBeVisible({ timeout: 10_000 })

    await page.getByRole('tab', { name: /Hoá đơn/ }).click()
    const invoice = panel(page, 'Hoá đơn').getByRole('row', { name: /INV-2611-0007/ })
    await expect(invoice).toContainText('Đợt 1')
    await expect(invoice).toContainText('Trại cua Tư Bền')
    await expect(invoice).toContainText(vnd(3_636_000))
    await expect(invoice).toContainText('Còn hiệu lực')
    await expect(page.getByRole('tab', { name: 'Khiếu nại' })).toBeVisible()
  })

  const arrived = { ...shipmentToAccept, arrivedAt: dateFromNow(0) + 'T01:00:00Z', acceptance: null,
    lines: shipmentToAccept.lines.map((l) => ({ ...l, dispatchedCrabs: 3, dispatchedKg: 1.05, receivedCrabs: null, receivedKg: null, acceptedCrabs: null, acceptedKg: null, rejectedCrabs: null, transportLossKg: null, goodsValue: null })) }
  const RECEIPT = `/api/shipments/${SHIP}/buyer-receipt`

  test('đơn chia đợt: chuyến này chỉ trừ phần cọc của mình, không trừ hết cọc của cả đơn', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, { ...deliveriesToAccept, depositAmount: 100_000, shipments: [{ ...arrived, depositShare: 40_000 }] })
    await page.reload()
    const form = page.getByRole('form', { name: 'Nhập số cân nhận hàng' })
    await form.getByLabel(/Số kg vừa cân/).fill('1')
    await expect(form.locator('.op-dl')).toContainText(`Trừ tiền cọc${vnd(40_000)}`)
    await expect(form.locator('.op-dl')).toContainText(`Còn phải trả${vnd(320_000)}`)
  })

  test('xe đã tới: khách chỉ nhập số kg, thấy ngay tiền giảm và số còn phải trả', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, { ...deliveriesToAccept, depositAmount: 100_000, shipments: [arrived] })
    api.post(RECEIPT, arrived)
    await page.reload()
    const form = page.getByRole('form', { name: 'Nhập số cân nhận hàng' })
    const kg = form.getByLabel(/Số kg vừa cân/)
    await expect(kg).toHaveValue('') // không điền sẵn số trại xuất
    await kg.fill('12')
    await expect(form.getByText(/12 kg nhiều hơn số trại đã xuất 1,05 kg/)).toBeVisible()
    await expect(form.getByRole('button', { name: 'Gửi số cân cho trại' })).toBeDisabled()
    await kg.fill('1')
    await expect(form.locator('.op-dl')).toHaveText(['Tiền hàng theo số vừa cân', vnd(360_000), 'Giảm so với lúc xuất', vnd(18_000), 'Trừ tiền cọc', vnd(100_000), 'Còn phải trả', vnd(260_000)].join(''))
    await form.getByRole('button', { name: 'Gửi số cân cho trại' }).click()
    await expect.poll(() => api.sent('POST', RECEIPT).map((c) => c.body)).toEqual([{ refuseTranche: false, receipt: {
      lines: [{ lineId: 71, receivedCrabs: 3, receivedKg: 1, acceptedCrabs: 3, acceptedKg: 1 }], rejectedCrabCodes: [], missingCrabCodes: [], discrepancyReason: null } }])
  })

  test('có con chết hoặc thiếu: đánh dấu từng con, số con tự tính', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, { ...deliveriesToAccept, shipments: [arrived] })
    api.get(`/api/shipments/${SHIP}/weight-report`, { reweighs: [], lines: arrived.lines, dispatchedAt: arrived.dispatchedAt, receiptAt: null,
      crabs: ['C1', 'C2', 'C3'].map((crabCode) => ({ crabCode, lineId: 71, size: 'L', grade: 'G1', weightG: 350, measuredAt: null, source: 'Trạm cân' })) })
    api.post(RECEIPT, arrived)
    await page.reload()
    const form = page.getByRole('form', { name: 'Nhập số cân nhận hàng' })
    const submit = form.getByRole('button', { name: 'Gửi số cân cho trại' })
    await form.getByLabel('Có con thiếu, chết hoặc muốn trả lại').check()
    await form.getByLabel('C1 Trả lại').check()
    await form.getByLabel('C2 Thiếu').check()
    await form.getByLabel(/Số kg vừa cân.*2 con/).fill('0,7')
    await expect(submit).toBeDisabled()
    await form.getByLabel(/Số kg của 1 con bạn nhận/).fill('0,35')
    await form.getByLabel('Lý do').fill('Một con chết, một con không thấy')
    await submit.click()
    await expect.poll(() => api.sent('POST', RECEIPT).map((c) => c.body)).toEqual([{ refuseTranche: false, receipt: {
      lines: [{ lineId: 71, receivedCrabs: 2, receivedKg: 0.7, acceptedCrabs: 1, acceptedKg: 0.35 }], rejectedCrabCodes: ['C1'], missingCrabCodes: ['C2'],
      discrepancyReason: 'Một con chết, một con không thấy' } }])
  })

  test('trả cả chuyến vì lỗi của trại: chọn lỗi, mô tả rồi gửi, báo trước là được hoàn cọc', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, { ...deliveriesToAccept, shipments: [arrived] })
    api.post(RECEIPT, arrived)
    await page.reload()
    await page.getByRole('button', { name: 'Trả cả chuyến vì lỗi của trại' }).click()
    const dialog = page.getByRole('dialog', { name: 'Trả cả chuyến vì lỗi của trại' })
    await expect(dialog).toContainText('bạn được hoàn tiền cọc')
    const send = dialog.getByRole('button', { name: 'Gửi yêu cầu trả hàng' })
    await expect(send).toBeDisabled()
    await dialog.getByText('Sai loại', { exact: true }).click()
    await dialog.getByLabel('Mô tả').fill('Đặt cua 300 g, nhận cua 250 g')
    await send.click()
    await expect.poll(() => api.sent('POST', RECEIPT).map((c) => c.body)).toEqual([{ refuseTranche: true, receipt: {
      lines: [{ lineId: 71, receivedCrabs: 3, receivedKg: 1.05, acceptedCrabs: 0, acceptedKg: 0 }], rejectedCrabCodes: null, discrepancyReason: 'Sai loại: Đặt cua 300 g, nhận cua 250 g' } }])
  })

  test('quản trị viên không cho trả hàng: khách nhập số cân để nhận, hoặc bỏ hàng và mất cọc', async ({ page, api }) => {
    const review = (status: string, extra = {}) => ({ stage: 'Receipt', status, submittedAt: '2026-12-05T15:00:00Z', replyAt: null, replyNote: null, shortagePct: null,
      supportAmount: 0, refundDeposit: 0, dispatch: null, receipt: { refuseTranche: true, receipt: { lines: [], discrepancyReason: 'Cua chết: 2 con' } }, ...extra })
    let reviews = [review('Escalated')]
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, () => ({ ...deliveriesToAccept, shipments: [{ ...arrived, reviews }] }))
    await page.reload()
    await expect(page.getByText(/Quản trị viên sẽ xem xét và quyết định có hoàn cọc hay không/)).toBeVisible()
    await expect(page.getByRole('form', { name: 'Nhập số cân nhận hàng' })).toHaveCount(0)
    reviews = [review('ReturnDenied', { replyNote: 'Cua còn sống khi giao', repliedByAdmin: true })]
    await page.reload()
    await expect(page.getByText('Trả lời của quản trị viên: Cua còn sống khi giao')).toBeVisible()
    await expect(page.getByRole('form', { name: 'Nhập số cân nhận hàng' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Trả cả chuyến vì lỗi của trại' })).toHaveCount(0)
    await page.getByRole('button', { name: 'Không nhận hàng, chịu mất cọc' }).click()
    await expect(page.getByRole('dialog', { name: /Từ chối nhận chuyến/ })).toContainText('Bạn mất tiền cọc')
  })

  test('từ chối nhận hàng phải có lý do và báo trước là mất cọc', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderDelivering.orderNo}`)
    let refused = false
    const refusedShipment = { ...shipmentToAccept, status: 'Refused', acceptance: { ...shipmentToAccept.acceptance!, status: 'Refused' } }
    const forfeited: PreorderResponse = { ...orderDelivering, status: 'Forfeited', cancelReason: 'Khách từ chối nhận chuyến 1.' }
    api.get(`/api/preorders/${orderDelivering.orderNo}`, () => (refused ? forfeited : orderDelivering))
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, () => (refused ? { ...deliveriesToAccept, status: 'Forfeited', shipments: [refusedShipment] } : deliveriesToAccept))
    api.post(`/api/shipments/${SHIP}/acceptance/refuse`, () => {
      refused = true
      return refusedShipment
    })

    await panel(page, `Nghiệm thu chuyến ${SHIP}`).getByRole('button', { name: 'Từ chối nhận vì đổi kế hoạch' }).click()
    const dialog = page.getByRole('dialog', { name: `Từ chối nhận chuyến ${SHIP}` })
    await expect(dialog).toContainText(`Bạn mất tiền cọc chưa dùng (${vnd(2_268_000)}). Các đợt chưa giao bị huỷ. Không rút lại được.`)
    const confirm = dialog.getByRole('button', { name: 'Từ chối và chịu mất cọc' })
    await expect(confirm).toBeDisabled()
    await dialog.getByLabel('Lý do từ chối').fill('ok')
    await expect(confirm).toBeDisabled()
    await dialog.getByLabel('Lý do từ chối').fill('  Cua yếu, không đạt hạng đã đặt  ')
    await confirm.click()

    const body: RefuseDeliveryRequest = { reason: 'Cua yếu, không đạt hạng đã đặt' }
    await expect(page.getByRole('status').filter({ hasText: 'Đã ghi nhận từ chối nhận hàng.' })).toBeVisible()
    expect(api.sent('POST', `/api/shipments/${SHIP}/acceptance/refuse`).map((c) => c.body)).toEqual([body])
    expect(api.writes()).toEqual([`POST /api/shipments/${SHIP}/acceptance/refuse`])
    await expect(page.getByText('Đơn đã mất cọc. Khách từ chối nhận chuyến 1.')).toBeVisible()
    await expect(page.locator('header.op-heading')).toContainText('Mất cọc')
    await expect(page.getByRole('button', { name: 'Xác nhận nghiệm thu' })).toHaveCount(0)
  })

  test('đơn chờ cọc hiện mã QR đặt cọc; huỷ đơn báo đúng hậu quả và hiện lỗi của máy chủ ngay trong hộp thoại', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderPending.orderNo}`)
    let attempts = 0
    const cancelled: PreorderResponse = { ...orderPending, status: 'Cancelled', deposit: null, holdExpiresAt: null, cancelReason: 'Đổi kế hoạch nhập hàng' }
    api.get(`/api/preorders/${orderPending.orderNo}`, () => (attempts >= 2 ? cancelled : orderPending))
    api.post(`/api/preorders/${orderPending.orderNo}/cancel`, () => (++attempts === 1 ? reply(409, { status: 409, detail: 'Đơn đang được xử lý, thử lại sau.' }) : cancelled))

    await expect(page.locator('header.op-heading')).toContainText('Chờ đặt cọc')
    const pay = panel(page, 'Chuyển cọc để giữ đơn')
    await expect(pay.getByRole('img', { name: `Mã VietQR chuyển ${vnd(2_685_600)}, nội dung CSD4M8T2` })).toBeVisible()
    await expect(page.locator('main dl.op-facts').last()).toContainText('Giữ đơn tới')

    await aside(page).getByRole('button', { name: 'Huỷ đơn' }).click()
    const dialog = page.getByRole('dialog', { name: `Huỷ đơn ${shortCode(orderPending.orderNo)}` })
    await expect(dialog).toContainText('Đơn chưa cọc nên huỷ không mất gì.')
    await dialog.getByRole('button', { name: 'Huỷ đơn' }).click()
    await expect(dialog).toContainText('Đơn đang được xử lý, thử lại sau.')

    await dialog.getByLabel('Lý do huỷ').fill('Đổi kế hoạch nhập hàng')
    await dialog.getByRole('button', { name: 'Huỷ đơn' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã ghi nhận huỷ đơn.' })).toBeVisible()
    const bodies: CancelPreorderRequest[] = [{ reason: null }, { reason: 'Đổi kế hoạch nhập hàng' }]
    expect(api.sent('POST', `/api/preorders/${orderPending.orderNo}/cancel`).map((c) => c.body)).toEqual(bodies)

    await expect(page.locator('header.op-heading')).toContainText('Đã huỷ')
    await expect(page.getByText('Lý do đóng đơn: Đổi kế hoạch nhập hàng')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toHaveCount(0)
    await expect(aside(page).getByRole('button', { name: 'Huỷ đơn' })).toHaveCount(0)
  })

  test('huỷ đơn đã cọc khi Lô chưa mở: báo hoàn đủ cọc trước và sau khi huỷ', async ({ page, api }) => {
    const deposited: PreorderResponse = { ...orderPending, status: 'Deposited', deposit: null, holdExpiresAt: null }
    const refunded: PreorderResponse = { ...deposited, status: 'Refunded', cancelReason: 'Khách huỷ đơn' }
    let done = false
    await open(page, api, `/customer/orders/${orderPending.orderNo}`)
    api.get(`/api/preorders/${orderPending.orderNo}`, () => (done ? refunded : deposited))
    api.post(`/api/preorders/${orderPending.orderNo}/cancel`, () => { done = true; return refunded })
    await page.reload()
    await aside(page).getByRole('button', { name: 'Huỷ đơn' }).click()
    const dialog = page.getByRole('dialog', { name: `Huỷ đơn ${shortCode(orderPending.orderNo)}` })
    await expect(dialog).toContainText(`Lô chưa mở nên bạn được hoàn đủ tiền cọc ${vnd(orderPending.depositAmount)}.`)
    await dialog.getByRole('button', { name: 'Huỷ đơn và nhận lại cọc' }).click()
    await expect(page.getByRole('status').filter({ hasText: `Tiền cọc ${vnd(orderPending.depositAmount)} đang chờ hoàn lại cho bạn.` })).toBeVisible()
  })

  test('đơn hết hạn mà đã chuyển sai số tiền cọc: trang đơn nói rõ tiền đang chờ hoàn', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderPending.orderNo}`)
    api.get(`/api/preorders/${orderPending.orderNo}`, { ...orderPending, status: 'Cancelled', deposit: null, holdExpiresAt: null,
      cancelReason: 'Hết thời gian giữ đơn mà chưa cọc', wrongDepositReceived: 2_600_000 })
    await page.reload()
    await expect(page.getByText(`Bạn đã chuyển ${vnd(2_600_000)}, chưa đúng số tiền cọc ${vnd(orderPending.depositAmount)}.`)).toContainText('đang chờ hoàn lại cho bạn')
  })

  test('chia lại đợt giao khi Lô chưa bán: tổng các đợt phải khớp số đã đặt', async ({ page, api }) => {
    await open(page, api, `/customer/orders/${orderPending.orderNo}`)
    api.put(`/api/preorders/${orderPending.orderNo}/tranches`, orderPending)

    await panel(page, 'Đợt giao').getByRole('button', { name: 'Chia lại' }).click()
    const dialog = page.getByRole('dialog', { name: 'Chia lại đợt giao' })
    const save = dialog.getByRole('button', { name: 'Lưu các đợt giao' })
    const firstDate = dialog.getByLabel('Ngày đến hạn giao')
    await expect(firstDate).toHaveValue(orderPending.tranches[0].dueDate)
    await firstDate.fill(dateFromNow(-1))
    await expect(save).toBeDisabled()
    await expect(dialog).toContainText('hãy chọn ngày giao từ')
    await firstDate.fill(orderPending.tranches[0].dueDate)
    await expect(dialog.getByLabel('Cua gạch L hạng A')).toHaveValue('30')
    await expect(dialog.getByLabel('Cua gạch M hạng A')).toHaveValue('5')

    await dialog.getByLabel('Cua gạch L hạng A').fill('10')
    await expect(dialog).toContainText('Tổng các đợt của Cua gạch L hạng A phải bằng đúng')
    await expect(save).toBeDisabled()

    await dialog.getByRole('button', { name: 'Thêm đợt' }).click()
    await dialog.getByLabel('Ngày đến hạn giao').nth(1).fill(dateFromNow(28))
    await dialog.getByLabel('Cua gạch L hạng A').nth(1).fill('20')
    await save.click()

    const body: SplitTranchesRequest = {
      tranches: [
        { seq: 1, dueDate: orderPending.tranches[0].dueDate, lines: [{ specCode: 'RC-L-A', qtyCrabs: 10 }, { specCode: 'RC-M-A', qtyKg: 5 }] },
        { seq: 2, dueDate: dateFromNow(28), lines: [{ specCode: 'RC-L-A', qtyCrabs: 20 }] },
      ],
    }
    await expect(page.getByRole('status').filter({ hasText: 'Đã lưu các đợt giao.' })).toBeVisible()
    expect(api.sent('PUT', `/api/preorders/${orderPending.orderNo}/tranches`).map((c) => c.body)).toEqual([body])
    await expect(dialog).toHaveCount(0)
  })

  test('đơn giao xa đã xác nhận cam kết thì ẩn lý do Cua yếu trong hộp thoại khiếu nại', async ({ page, api }) => {
    mockCustomer(api)
    const commitment = 'Cam kết giao xa v1: Tôi hiểu cua giao xa sẽ không còn chất lượng như lúc thu hoạch và có thể yếu đi khi vận chuyển.'
    const deliveredFar: PreorderResponse = {
      ...orderDelivering,
      status: 'Delivered',
      deliveryDistanceKm: 85.2,
      outsideRadius: true,
      deliveryTerms: commitment,
    }
    api.get(`/api/preorders/${orderDelivering.orderNo}`, deliveredFar)
    api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, { ...deliveriesAccepted, status: 'Delivered' })
    await signIn(page, 'Customer')
    await page.goto(`/customer/orders/${orderDelivering.orderNo}#claims`)

    await expect(page.getByText('Đơn giao xa (85,2 km):')).toBeVisible()
    await expect(page.getByText(commitment)).toBeVisible()

    await panel(page, 'Khiếu nại, trả hàng').getByRole('button', { name: 'Gửi khiếu nại' }).click()
    const dialog = page.getByRole('dialog', { name: 'Gửi khiếu nại' })
    await expect(dialog).toContainText('Bạn đã xác nhận cam kết giao xa nên không chọn được lý do cua yếu.')
    const issue = dialog.getByLabel('Vấn đề')
    await expect(issue.locator('option', { hasText: 'Cua chết' })).toHaveCount(1)
    await expect(issue.locator('option', { hasText: 'Cua yếu' })).toHaveCount(0)
  })
})

test('giờ chốt lại sau thu hoạch: nhà đầu tư chọn giờ khác, không có nút huỷ lấy lại cọc', async ({ page, api }) => {
  mockCustomer(api)
  const base = { ...orderDelivering, status: 'Confirmed' as const }
  const proposedAt = daysFromNow(2), first = base.tranches[0]
  let order: PreorderResponse = { ...base, tranches: [{ ...first, status: 'Allocated', proposedAt, scheduleVersion: '7d1c1f0e-0000-4000-8000-000000000001', scheduleReason: 'Thu hoạch muộn', scheduleReplyDueAt: daysFromNow(1) }] }
  const path = `/api/delivery-tranches/${first.trancheId}/schedule/reply`
  api.get(`/api/preorders/${base.orderNo}`, () => order)
  api.get(`/api/preorders/${base.orderNo}/deliveries`, { ...deliveriesToAccept, status: 'Confirmed', shipments: [] })
  api.post(path, () => { order = { ...order, tranches: [{ ...first, status: 'Allocated' }] }; return null })
  await signIn(page, 'Customer')
  await page.goto(`/customer/orders/${base.orderNo}`)
  await expect(page.getByText('không trả lời thì trại giao theo giờ này')).toBeVisible()
  await expect(page.getByRole('button', { name: /nhận lại cọc/ })).toHaveCount(0)
  await page.getByRole('button', { name: 'Chọn giờ khác' }).click()
  const dialog = page.getByRole('dialog', { name: 'Chọn giờ nhận đợt 1' })
  const confirm = dialog.getByRole('button', { name: 'Chốt giờ này' })
  await expect(confirm).toBeDisabled()
  const day = new Date(Date.parse(proposedAt) + 31 * 3600_000).toISOString().slice(0, 10)
  await dialog.locator('input[type=date]').fill(day)
  await dialog.getByLabel('Giờ nhận').selectOption('09:30')
  await confirm.click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã chốt giờ nhận và báo cho trại.' })).toBeVisible()
  expect(api.sent('POST', path).map((c) => c.body)).toEqual([{ accept: false, version: '7d1c1f0e-0000-4000-8000-000000000001', chosenAt: `${day}T09:30:00+07:00` }])
})

test('trại trễ hẹn: khách huỷ đợt nhận lại cọc, không còn nút huỷ đơn mất cọc', async ({ page, api }) => {
  mockCustomer(api)
  const base = { ...orderDelivering, status: 'Confirmed' as const }
  let order: PreorderResponse = { ...base, tranches: base.tranches.map((t, i) => ({ ...t, status: 'Allocated', canCancelLate: i === 0 })) }
  const late = `/api/delivery-tranches/${base.tranches[0].trancheId}/late-cancel`
  api.get(`/api/preorders/${base.orderNo}`, () => order)
  api.get(`/api/preorders/${base.orderNo}/deliveries`, { ...deliveriesToAccept, status: 'Confirmed', shipments: [] })
  api.post(late, () => (order = { ...order, tranches: order.tranches.map((t, i) => (i === 0 ? { ...t, status: 'Cancelled', canCancelLate: false } : t)) }))
  await signIn(page, 'Customer')
  await page.goto(`/customer/orders/${base.orderNo}`)
  await expect(page.getByText('Trại trễ hẹn đợt 1.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Huỷ đơn, mất cọc' })).toHaveCount(0)
  await page.getByRole('button', { name: 'Huỷ vì trại trễ, nhận lại cọc' }).click()
  const dialog = page.getByRole('dialog', { name: 'Huỷ đợt 1 vì trại trễ hẹn' })
  await expect(dialog.getByText('Đây là lỗi của trại nên bạn không mất cọc.')).toBeVisible()
  await dialog.getByRole('button', { name: 'Huỷ đợt, nhận lại cọc' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Tiền cọc của đợt đang chờ hoàn.' })).toBeVisible()
  await expect(page.getByText('Trại trễ hẹn đợt 1.')).toHaveCount(0)
  expect(api.sent('POST', late)).toHaveLength(1)
})

test('trại xin huỷ đợt, đang chờ Quản trị viên: khách được báo rõ và không có nút huỷ mất cọc', async ({ page, api }) => {
  mockCustomer(api)
  const base = { ...orderDelivering, status: 'Confirmed' as const }
  const withRequest = (at: string | null): PreorderResponse => ({ ...base, tranches: base.tranches.map((t, i) => ({ ...t, status: 'Allocated', farmCancelRequestedAt: i === 0 ? at : null })) })
  let order = withRequest(new Date().toISOString())
  api.get(`/api/preorders/${base.orderNo}`, () => order)
  api.get(`/api/preorders/${base.orderNo}/deliveries`, { ...deliveriesToAccept, status: 'Confirmed', shipments: [] })
  await signIn(page, 'Customer')
  await page.goto(`/customer/orders/${base.orderNo}`)
  await expect(page.getByText('Trại xin huỷ đợt 1.')).toBeVisible()
  await expect(page.getByText('Nếu được duyệt, bạn nhận lại đủ cọc của đợt này', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Huỷ đơn, mất cọc' })).toHaveCount(0)

  // Quản trị viên không duyệt: đơn trở lại bình thường, khách lại tự huỷ được.
  order = withRequest(null)
  await page.reload()
  await expect(page.getByRole('button', { name: 'Huỷ đơn, mất cọc' })).toBeVisible()
  await expect(page.getByText('Trại xin huỷ đợt 1.')).toHaveCount(0)
})
