/* /investor/offtake — nhà đầu tư đặt mua trước (bao tiêu) cua của Lô mình đã góp vốn, tới bước chuyển cọc qua VietQR. */
import { shortCode } from '../src/shared/lib/shortCode'
import { confirmDeliveryPin } from './support/deliveryPin'
/* /investor/offtake/:code — khách đặt trước theo quy cách ở một Lô, tới bước chuyển cọc qua VietQR. */
import type { PreorderRequest, SimulatePaymentRequest, WebhookResult } from '../src/shared/api/api.gen'
import { aside, dateFromNow, expect, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import { depositRequest, mockCustomer, noDeliveries, orderDeposited, orderPending, sites } from './support/customer'
import { detailRunning, overviewFunding, mockInvestor, party, portfolioItems, portfolioPage } from './support/investor'
import { availabilityP, batchP } from './support/public'

const URL = `/investor/offtake/${batchP.batchCode}`
const submit = (page: Page) => aside(page).getByRole('button', { name: 'Đặt bao tiêu' })

/** Nhà đầu tư đã góp vốn vào Lô đang gọi vốn. */
function mockOfftake(api: Api) {
  mockInvestor(api)
  mockCustomer(api)
  const item = portfolioItems[1]
  const mine = { ...item, confirmedAmount: 20_000_000, batch: { ...item.batch, code: batchP.batchCode, title: batchP.title, status: 'Funding' } }
  api.get('/api/investor/portfolio', portfolioPage([mine]))
  api.get(`/api/investor/portfolio/${batchP.batchCode}`, { ...detailRunning, position: mine })
  api.get(`/api/investor/portfolio/${batchP.batchCode}/overview`, overviewFunding)
}
const LOT_TAB = `/investor/portfolio/${batchP.batchCode}?tab=offtake`

test('giao xa cho phép chia đợt không bị chặn tiền tối thiểu và yêu cầu cam kết khi giao xa', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, {
    ...availabilityP, minOrderCrabs: 10,
    specs: [{ ...availabilityP.specs[0], pricePerKg: 400_000, conversionWeightG: 300 }],
  })
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, {
    distanceKm: 300, deliveryRadiusKm: 300, longDistance: true, hasCoordinates: true, exceedsDeliveryLimit: false,
  })
  await signIn(page, 'Investor')
  await page.goto(URL)
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('10')
  await expect(submit(page)).toBeEnabled()
  await page.getByRole('button', { name: 'Chia nhiều đợt giao' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.locator('input[type="date"]').nth(1).fill(dateFromNow(60))
  await expect(dialog.getByRole('button', { name: 'Lưu lịch giao' })).toBeEnabled()
  await dialog.getByRole('button', { name: 'Lưu lịch giao' }).click()
  await submit(page).click()
  await expect(page.getByRole('dialog', { name: 'Cam kết khi giao xa' })).toBeVisible()
})

test('phần lẻ cuối lô: máy chủ hạ mức tối thiểu còn 4 con thì phải mua đủ cả 4', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, {
    ...availabilityP, remainingCrabs: 4, minOrderCrabs: 4,
    specs: [{ ...availabilityP.specs[0], remaining: 4 }],
  })
  await signIn(page, 'Investor')
  await page.goto(URL)
  const count = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await count.fill('3')
  await expect(submit(page)).toBeDisabled()
  await expect(aside(page)).toContainText('Đơn tối thiểu 4 con, hiện có 3 con.')
  await count.fill('4')
  await expect(submit(page)).toBeEnabled()
})

test('chuyển sai số tiền cọc thì trang QR báo khoản đang chờ hoàn và số cần chuyển lại', async ({ page, api }) => {
  await open(page, api)
  api.post('/api/preorders', () => reply(201, orderPending))
  api.get(`/api/payment-requests/${depositRequest.paymentRequestId}`, { ...depositRequest, wrongAmountReceived: 2_600_000 })
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await submit(page).click()
  await expect(page.getByText(`Bạn đã chuyển ${vnd(2_600_000)}, chưa đúng số tiền cọc. Khoản này đang chờ hoàn lại cho bạn.`)).toBeVisible()
  await expect(page.getByText(`Hãy chuyển lại đúng ${vnd(depositRequest.amount)} để giữ đơn.`)).toBeVisible()
})

test('chưa phải phần lẻ cuối thì đơn dưới số con tối thiểu không đặt được', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, {
    ...availabilityP, remainingCrabs: 4, minOrderCrabs: 10,
    specs: [{ ...availabilityP.specs[0], remaining: 4 }],
  })
  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByText('Số lượng còn lại chưa đủ cho đơn tối thiểu 10 con.')).toBeVisible()
})

async function open(page: Page, api: Api) {
  mockOfftake(api)
  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Đặt bao tiêu', level: 1 })).toBeVisible()
}

test('Bao tiêu nằm trong trang Lô đã góp: không còn mục riêng ở menu, đặt rồi theo dõi đơn ngay trong Lô', async ({ page, api }) => {
  mockOfftake(api)
  await signIn(page, 'Investor')
  await page.goto('/investor')
  const menu = page.getByRole('navigation', { name: 'Menu Nhà đầu tư' })
  await expect(menu.getByRole('link', { name: 'Bao tiêu', exact: true })).toHaveCount(0)
  await expect(menu.getByRole('link', { name: 'Nhận hàng', exact: true })).toHaveCount(0)
  await page.goto(`/investor/portfolio/${batchP.batchCode}`)
  await page.getByRole('tab', { name: 'Bao tiêu' }).click()
  await expect(page).toHaveURL(/tab=offtake$/)
  await expect(page.getByText('Bao tiêu là tuỳ chọn')).toBeVisible()
  await expect(page.getByText('Còn đặt được')).toBeVisible()
  expect(api.sent('GET', '/api/preorders')[0].query).toMatchObject({ kind: 'Offtake' })
  await expect(page.getByRole('link', { name: new RegExp(shortCode(orderPending.orderNo)) }).first()).toHaveAttribute('href', new RegExp(`^/investor/offtake/orders/${orderPending.orderNo}`))

  await page.getByRole('link', { name: 'Đặt bao tiêu' }).click()
  await expect(page).toHaveURL(new RegExp(`${URL}$`))
  await expect(menu.getByRole('link', { name: 'Lô tôi đã góp' })).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('link', { name: `Về Lô ${batchP.title}` })).toHaveAttribute('href', LOT_TAB)
  await expect(page.getByText('Bạn đã góp 20.000.000 đ vào Lô này. Bao tiêu là tuỳ chọn.')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Quy cách và số lượng' })).toBeVisible()
  await expect(aside(page)).toContainText('Huỷ trước khi Lô mở thì được hoàn đủ cọc')
})

test('đường dẫn cũ /investor/offtake và /investor/deliveries đưa về danh sách Lô đã góp', async ({ page, api }) => {
  mockOfftake(api)
  await signIn(page, 'Investor')
  await page.goto('/investor/offtake')
  await expect(page).toHaveURL(/\/investor\/portfolio$/)
  await page.goto('/investor/deliveries')
  await expect(page).toHaveURL(/\/investor\/portfolio$/)
})

test('chưa góp vốn vào Lô nào thì mở thẳng form cũng không đặt được', async ({ page, api }) => {
  mockOfftake(api)
  api.get('/api/investor/portfolio', portfolioPage([]))
  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByText('Góp vốn vào Lô này trước, rồi bạn mới bao tiêu được cua của Lô.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Đặt bao tiêu' })).toHaveCount(0)
})

test('cổng khách hàng không còn phần đặt trước, đường dẫn cũ chuyển sang chỗ mới', async ({ page, api }) => {
  mockOfftake(api)
  api.get('/api/customer/resales', [])
  api.get('/api/customer/resales/mine', [])
  await signIn(page, 'Customer')
  await page.goto('/customer')
  const menu = page.getByRole('navigation', { name: 'Menu Khách hàng' })
  await expect(menu.getByRole('link', { name: 'Mua trực tiếp' })).toBeVisible()
  await expect(menu.getByText(/đặt trước/i)).toHaveCount(0)
  await page.goto('/customer/batches')
  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  await page.goto(`/customer/batches/${batchP.batchCode}`)
  await expect(page).toHaveURL(new RegExp(`/batches/${batchP.batchCode}$`))
})

test('trên điện thoại nhìn thấy nút đặt bao tiêu và nhập số lượng ngay dưới tên quy cách', async ({ page, api }) => {
  mockOfftake(api)
  await signIn(page, 'Investor')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(LOT_TAB)
  const action = page.getByRole('main').getByRole('link', { name: /^Đặt bao tiêu/ })
  await expect(action).toBeInViewport({ ratio: 1 })
  await action.click()
  await page.setViewportSize({ width: 320, height: 760 })
  const spec = page.getByRole('heading', { name: 'Cua gạch L hạng A', exact: true })
  const quantity = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await expect(spec).toBeVisible()
  const dispatch = aside(page).locator('details').filter({ has: page.locator('summary', { hasText: 'Giao từ' }) })
  await expect(dispatch).toHaveJSProperty('open', false)
  await dispatch.locator('summary').focus()
  await page.keyboard.press('Enter')
  await expect(dispatch.getByText(/Khoảng cách tính theo bán kính/)).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
  await dispatch.locator('summary').click()
  await expect(dispatch).toHaveJSProperty('open', false)
  await quantity.fill('30')
  expect((await quantity.boundingBox())!.y).toBeGreaterThan((await spec.boundingBox())!.y)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
})

test('cổng khách hàng mở hồ sơ và thông báo ở góc phải', async ({ page, api }) => {
  mockOfftake(api)
  api.get('/api/me/party', { ...party, legalName: 'Hồ sơ khách hàng thử' })
  await signIn(page, 'Customer')
  await page.goto('/customer')
  const menu = page.getByRole('navigation', { name: 'Menu Khách hàng' })
  await expect(menu.getByRole('link', { name: 'Hồ sơ', exact: true })).toHaveCount(0)
  await expect(menu.getByRole('link', { name: 'Thông báo', exact: true })).toHaveCount(0)
  await expect(page.locator('.o2-out')).toHaveCount(0)
  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await page.getByRole('menuitem', { name: /Hồ sơ cá nhân & bảo mật/ }).click()
  // Bấm avatar khi menu cũ chưa đóng hẳn thì menu vừa mở bị đóng theo.
  await expect(page.getByRole('menu')).toHaveCount(0)
  await expect(page).toHaveURL(/\/customer\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Hồ sơ khách hàng thử' })).toBeVisible()

  await page.setViewportSize({ width: 390, height: 844 })
  await expect(page.locator('.o2-out')).toHaveCount(0)
  const mobileAvatar = page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ })
  await expect(mobileAvatar).toBeVisible()
  await mobileAvatar.click()
  await expect(page.getByRole('menuitem', { name: /Hồ sơ cá nhân & bảo mật/ })).toBeVisible()
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Thông báo' }).click()
  await page.getByRole('link', { name: 'Cảnh báo và thông báo' }).click()
  await expect(page).toHaveURL(/\/customer\/notifications$/)
  await expect(page.getByRole('heading', { name: 'Thông báo', level: 1 })).toBeVisible()
})

test('đặt theo số con, chọn nơi nhận, gửi đơn, quét QR đặt cọc rồi sang trang đơn', { tag: '@smoke' }, async ({ page, api }) => {
  await open(page, api)
  let paid = false
  api.post('/api/preorders', () => reply(201, orderPending))
  api.get(`/api/payment-requests/${depositRequest.paymentRequestId}`, () => (paid ? { ...depositRequest, status: 'Paid', qrContent: null } : depositRequest))
  api.post('/api/dev/payments/simulate', (): WebhookResult => {
    paid = true
    return { outcome: 'Matched', transactionId: 5001, referenceCode: depositRequest.referenceCode, paymentRequestId: depositRequest.paymentRequestId, purpose: 'PreOrderDeposit', refundInstructionId: null }
  })
  api.get(`/api/preorders/${orderPending.orderNo}`, () => (paid ? orderDeposited : orderPending))
  api.get(`/api/preorders/${orderPending.orderNo}/deliveries`, noDeliveries(orderDeposited))

  await expect(page.getByText('Cua gạch', { exact: true })).toBeVisible()
  await expect(page.getByLabel('Bạn mua cho')).toHaveCount(0)
  await expect(page.getByLabel(/Đơn vị đặt/)).toHaveCount(0)
  await expect(page.getByText('Ước tính', { exact: true })).toHaveCount(0)

  const largeSpec = page.getByRole('group', { name: 'Cua gạch L hạng A', exact: true })
  const mediumSpec = page.getByRole('group', { name: 'Cua gạch M hạng A', exact: true })
  await expect(largeSpec).toContainText(`${vnd(520_000)} / kg · Khoảng 420 g/con · Tối đa 200 con`)
  // Chưa nhập gì: nút gửi khoá, không có câu báo lỗi nào.
  await expect(submit(page)).toBeDisabled()
  await expect(aside(page)).toContainText('Số lượng0 con')
  await expect(aside(page)).not.toContainText('0 kg')

  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(largeSpec).toContainText(vnd(6_552_000))
  await expect(largeSpec).toContainText('30 con')
  await expect(largeSpec).not.toContainText('12,6 kg')

  await page.getByLabel('Số con Cua gạch M hạng A', { exact: true }).fill('14')
  await expect(mediumSpec).toContainText(vnd(2_553_600))
  await expect(mediumSpec).toContainText('14 con')

  await expect(aside(page)).toContainText('Số lượng44 con')
  await expect(aside(page)).not.toContainText('kg')
  await expect(aside(page)).toContainText(`Tổng tạm tính${vnd(9_105_600)}`)
  await expect(aside(page)).toContainText(`Tiền cọc 30%${vnd(2_731_680)}`)
  await expect(aside(page)).toContainText('Đơn được giữ 30 phút để chuyển cọc.')

  const receiver = aside(page).getByRole('combobox', { name: 'Địa chỉ nhận hàng' })
  await expect(receiver).toHaveValue('11')
  await expect(receiver.locator('option')).toHaveCount(3)
  await receiver.selectOption('12')
  await expect(receiver).toHaveValue('12')
  await expect(aside(page).getByText(sites[1].fullAddress, { exact: true })).toBeVisible()
  await expect(aside(page).getByText('Giao tiêu chuẩn', { exact: true })).toBeVisible()

  await submit(page).click()
  const body: PreorderRequest = {
    batchCode: batchP.batchCode,
    recipientName: sites[1].name, recipientPhone: sites[1].contactPhone!,
    deliverySiteId: 12,
    lines: [{ specCode: 'RC-L-A', mode: 'ByCount', qtyCrabs: 30 }, { specCode: 'RC-M-A', mode: 'ByCount', qtyCrabs: 14 }],
    tranches: null,
  }
  await expect.poll(() => api.sent('POST', '/api/preorders').map((c) => c.body)).toEqual([body])
  expect(api.sent('GET', '/api/me/sites')[0].query).toEqual({ siteType: 'DeliveryAddress' })

  // Bước chuyển cọc: mã QR của đơn, số tiền, nội dung chuyển khoản.
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  await expect(page.getByText(`Đơn ${shortCode(orderPending.orderNo)}`)).toBeVisible()
  await expect(page.getByRole('img', { name: `Mã VietQR chuyển ${vnd(2_685_600)}, nội dung CSD4M8T2` })).toBeVisible()
  await expect(page.getByText('Nội dung chuyển khoản', { exact: true })).toBeVisible()
  await expect(page.getByText('CSD4M8T2', { exact: true }).first()).toBeVisible()
  await expect(page.getByText('Mã thử nghiệm, không chuyển tiền thật.')).toBeVisible()
  await expect(page.getByRole('timer')).toContainText('Mã hết hạn sau')
  await expect(aside(page)).toContainText(`Tiền cọc 30%${vnd(2_685_600)}`)
  await expect(aside(page).getByRole('link', { name: 'Xem đơn' })).toHaveAttribute('href', `/investor/offtake/orders/${orderPending.orderNo}`)
  // Số tài khoản nằm sau bước "chuyển khoản thủ công".
  await expect(page.getByText('9704000000456')).toBeHidden()
  await page.getByRole('button', { name: 'Chuyển khoản thủ công' }).click()
  await expect(page.getByText('9704000000456')).toBeVisible()
  await expect(page.locator('dd', { hasText: `Lô ${batchP.batchCode}` })).toBeVisible()

  // Tiền về (giả lập ngân hàng báo có): trang tự sang chi tiết đơn.
  await page.getByRole('button', { name: 'Giả lập đã chuyển khoản' }).click()
  const simulate: SimulatePaymentRequest = { referenceCode: 'CSD4M8T2' }
  await expect(page).toHaveURL(new RegExp(`/investor/offtake/orders/${orderPending.orderNo}$`))
  expect(api.sent('POST', '/api/dev/payments/simulate').map((c) => c.body)).toEqual([simulate])
  await expect(page.getByRole('status').filter({ hasText: 'Đã nhận tiền cọc.' })).toBeVisible()
  await expect(page.getByRole('heading', { name: `Đơn ${shortCode(orderPending.orderNo)}` })).toBeVisible()
  await expect(page.getByText('Đã đặt cọc', { exact: true })).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/preorders', 'POST /api/dev/payments/simulate'])
})

test('đơn dưới mức tối thiểu hoặc vượt số còn đặt được thì không gửi được', { tag: '@smoke' }, async ({ page, api }) => {
  await open(page, api)
  const count = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await count.fill('10')
  await expect(aside(page)).toContainText('Đơn tối thiểu 20 con, hiện có 10 con.')
  await expect(submit(page)).toBeDisabled()

  // Ô số con không cho nhập quá số còn lại của quy cách (200 con).
  await count.fill('250')
  await expect(count).toHaveValue('200')
  await expect(submit(page)).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('thêm địa chỉ mới có vị trí ngay trong lúc đặt trước và tiếp tục tới bước cọc', async ({ page, api }) => {
  mockOfftake(api)
  const address = { ...sites[2], deliveryPinConfirmed: true, fullAddress: '8 Võ Văn Ngân, Phường Thủ Đức, Thành phố Hồ Chí Minh', addressLine: '8 Võ Văn Ngân, Phường Thủ Đức', province: 'Thành phố Hồ Chí Minh', latitude: 10.776889, longitude: 106.700897 }
  let saved = false
  api.get('/api/me/sites', () => saved ? [sites[0], address] : [])
  api.post('/api/me/sites', () => {
    saved = true
    return reply(201, address)
  })
  api.post('/api/preorders', () => reply(201, { ...orderPending, deliveryAddress: address.addressLine, deliveryDistanceKm: 12.4 }))
  await signIn(page, 'Investor')
  await page.goto(URL)
  const count = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await count.fill('30')
  await expect(aside(page)).toContainText('Chọn hoặc thêm nơi nhận hàng.')
  await expect(submit(page)).toBeDisabled()
  await page.getByRole('button', { name: 'Thêm địa chỉ' }).click()
  const dialog = page.getByRole('dialog', { name: 'Thêm địa điểm nhận hàng' })
  await dialog.getByLabel('Tên địa điểm').fill(address.name)
  await dialog.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await dialog.getByLabel(/^Phường \/ Xã \/ Đặc khu/).fill('Phường Thủ Đức')
  await dialog.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await dialog.getByLabel('Số nhà, đường / ấp, khóm').fill('8 Võ Văn Ngân')
  await confirmDeliveryPin(page, dialog)
  await dialog.getByRole('button', { name: 'Thêm địa điểm' }).click()
  await expect(dialog).toBeHidden()
  expect(api.sent('POST', '/api/me/sites')[0].body).toMatchObject({
    addressLine: '8 Võ Văn Ngân, Phường Thủ Đức',
    province: 'Thành phố Hồ Chí Minh',
    latitude: 10.776889,
    longitude: 106.700897,
  })
  await expect(aside(page).getByRole('combobox', { name: 'Địa chỉ nhận hàng' })).toHaveValue('13')
  await expect(count).toHaveValue('30')
  await submit(page).click()
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  expect(api.sent('POST', '/api/preorders')[0].body).toMatchObject({ deliverySiteId: address.siteId })
})

test('địa chỉ cũ chỉ có tọa độ ước lượng bị chặn đặt trước cho tới khi bổ sung vị trí và vẫn giữ số lượng đã nhập', async ({ page, api }) => {
  mockOfftake(api)
  let dropOff = { ...sites[2], latitude: 10.776889, longitude: 106.700897, deliveryPinConfirmed: false }
  api.get('/api/me/sites', () => [dropOff])
  api.put('/api/me/sites/13', () => {
    dropOff = { ...dropOff, deliveryPinConfirmed: true, province: 'Thành phố Hồ Chí Minh', addressLine: '8 Võ Văn Ngân, Thủ Đức, Phường Thủ Đức', latitude: 10.776889, longitude: 106.700897 }
    return dropOff
  })
  await signIn(page, 'Investor')
  await page.goto(URL)
  const count = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await count.fill('30')
  await expect(aside(page)).toContainText('Xác nhận ghim điểm nhận trước khi đặt.')
  await expect(submit(page)).toBeDisabled()
  await page.getByRole('button', { name: 'Bổ sung vị trí cho Kho Thủ Đức' }).click()
  const dialog = page.getByRole('dialog', { name: 'Sửa Kho Thủ Đức' })
  await expect(dialog.getByLabel('Tỉnh / Thành phố')).toHaveValue('Thành phố Hồ Chí Minh')
  await dialog.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await dialog.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await confirmDeliveryPin(page, dialog)
  await dialog.getByRole('button', { name: 'Lưu địa điểm' }).click()
  await expect(dialog).toBeHidden()
  expect(api.sent('PUT', '/api/me/sites/13')[0].body).toMatchObject({
    province: 'Thành phố Hồ Chí Minh',
    latitude: 10.776889,
    longitude: 106.700897,
  })
  await expect(aside(page).getByRole('combobox', { name: 'Địa chỉ nhận hàng' })).toHaveValue('13')
  await expect(count).toHaveValue('30')
  await expect(submit(page)).toBeEnabled()
  await expect(page).toHaveURL(new RegExp(`${URL}$`))
})

test('chia hai đợt giao thì gửi kèm ngày và số lượng từng đợt', async ({ page, api }) => {
  await open(page, api)
  api.post('/api/preorders', () => reply(201, orderPending))
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await aside(page).getByRole('button', { name: 'Chia nhiều đợt giao' }).click()

  const split = page.getByRole('dialog', { name: 'Chia đợt giao' })
  // Gợi ý chia đôi: mỗi đợt 15 con; đợt đầu lấy ngày Lô dự kiến nhận cua, đợt sau chưa có ngày nên chưa gửi được.
  await expect(split.getByLabel('Ngày đến hạn giao').nth(0)).toHaveValue(batchP.expectedReceiptDate!)
  await expect(split.getByLabel('Cua gạch L hạng A').nth(0)).toHaveValue('15')
  await expect(split.getByLabel('Cua gạch L hạng A').nth(1)).toHaveValue('15')
  await expect(split).toContainText('Chọn ngày đến hạn cho đợt 2.')
  await expect(split.getByRole('button', { name: 'Lưu lịch giao' })).toBeDisabled()

  await split.getByLabel('Ngày đến hạn giao').nth(1).fill(dateFromNow(27))
  await split.getByLabel('Cua gạch L hạng A').nth(0).fill('10')
  await expect(split).toContainText('Tổng các đợt của Cua gạch L hạng A phải bằng đúng')
  await split.getByLabel('Cua gạch L hạng A').nth(1).fill('20')
  await split.getByRole('button', { name: 'Lưu lịch giao' }).click()
  await expect(aside(page)).toContainText('2 đợt cùng giao tới địa chỉ đã chọn.')
  await aside(page).getByRole('button', { name: 'Sửa lịch giao' }).click()
  await split.getByLabel('Cua gạch L hạng A').nth(0).fill('2')
  await split.getByRole('button', { name: 'Huỷ' }).click()
  await submit(page).click()

  const body: PreorderRequest = {
    batchCode: batchP.batchCode,
    recipientName: sites[0].name, recipientPhone: sites[0].contactPhone!,
    deliverySiteId: 11,
    lines: [{ specCode: 'RC-L-A', mode: 'ByCount', qtyCrabs: 30 }],
    tranches: [
      { seq: 1, dueDate: batchP.expectedReceiptDate!, lines: [{ specCode: 'RC-L-A', qtyCrabs: 10 }] },
      { seq: 2, dueDate: dateFromNow(27), lines: [{ specCode: 'RC-L-A', qtyCrabs: 20 }] },
    ],
  }
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  expect(api.sent('POST', '/api/preorders').map((c) => c.body)).toEqual([body])
})

test('giới hạn tổng Lô cập nhật realtime trên mọi quy cách khi chọn số con', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, {
    ...availabilityP,
    remainingCrabs: 15,
    minOrderCrabs: 1,
    specs: [
      { specCode: 'ROE-M-G1', specName: 'Cua gạch size M Cấp 1', pricePerKg: 500_000, conversionWeightG: 270, offeredQuantity: 70, committed: 58, remaining: 12 },
      { specCode: 'ROE-L-G1', specName: 'Cua gạch size L Cấp 1', pricePerKg: 580_000, conversionWeightG: 320, offeredQuantity: 120, committed: 105, remaining: 15 },
      { specCode: 'ROE-XL-SPECIAL', specName: 'Cua gạch size XL Đặc cấp', pricePerKg: 650_000, conversionWeightG: 370, offeredQuantity: 60, committed: 51, remaining: 9 },
    ],
  })
  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByText('Lô còn tối đa 15 con')).toBeVisible()
  await expect(page.getByText('Đã chọn 0/15 con (còn chọn thêm 15 con)')).toBeVisible()

  const mInput = page.getByLabel('Số con Cua gạch size M Cấp 1', { exact: true })
  const lInput = page.getByLabel('Số con Cua gạch size L Cấp 1', { exact: true })
  const xlInput = page.getByLabel('Số con Cua gạch size XL Đặc cấp', { exact: true })

  await mInput.fill('12')
  await expect(page.getByText('Đã chọn 12/15 con (còn chọn thêm 3 con)')).toBeVisible()
  // Các quy cách còn lại bị kẹp theo phần còn lại của tổng Lô (3 con), không bao giờ chọn được 12 + 15 + 9 = 36 con.
  await lInput.fill('15')
  await expect(lInput).toHaveValue('3')
  await expect(page.getByText('Đã chọn 15/15 con (đã đủ giới hạn Lô)')).toBeVisible()
  await expect(xlInput).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Tăng số con Cua gạch size L Cấp 1' })).toBeDisabled()
  await expect(submit(page)).toBeEnabled()

  // Dùng nút giảm 1 con trên size M -> size XL mở lại được tối đa 1 con.
  await page.getByRole('button', { name: 'Giảm số con Cua gạch size M Cấp 1' }).click()
  await expect(mInput).toHaveValue('11')
  await expect(xlInput).toBeEnabled()
  await page.getByRole('button', { name: 'Tăng số con Cua gạch size XL Đặc cấp' }).click()
  await expect(xlInput).toHaveValue('1')
  await expect(aside(page)).toContainText('Số lượng15 con')
})

test('máy chủ từ chối thì hiện lý do, không kèm số quy tắc, và vẫn ở lại trang', async ({ page, api }) => {
  await open(page, api)
  api.post('/api/preorders', () => reply(422, { status: 422, code: 'preorder.spec_sold_out', detail: 'Cua gạch L hạng A vừa hết lượt đặt trước (BR-089).' }))
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await submit(page).click()
  await expect(aside(page)).toContainText('Cua gạch L hạng A vừa hết lượt đặt trước.')
  await expect(page.getByText(/BR-\d+/)).toHaveCount(0)
  await expect(page).toHaveURL(new RegExp(`${URL}$`))
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toHaveCount(0)
})

test('Lô đã chốt vốn mà tôi đã bao tiêu: nói rõ phần của tôi, không báo Lô ngừng nhận', async ({ page, api }) => {
  mockOfftake(api)
  const item = portfolioItems[1]
  api.get(`/api/investor/portfolio/${batchP.batchCode}`, { ...detailRunning, position: { ...item, offtake: { crabs: 50, myCrabs: 50 }, batch: { ...item.batch, code: batchP.batchCode, status: 'Selling' } } })
  await signIn(page, 'Investor')
  await page.goto(`/investor/portfolio/${batchP.batchCode}?tab=offtake`)
  await expect(page.getByText('Bạn đã bao tiêu 50 con của Lô này. Lô đã chốt vốn nên không nhận thêm đơn bao tiêu.')).toBeVisible()
  await expect(page.getByText('Lô này hiện không nhận bao tiêu')).toHaveCount(0)
})

test('Lô không còn nhận đặt trước thì không có form, chỉ dẫn về danh sách Lô', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, { ...availabilityP, acceptingPreorders: false })
  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByText('Lô này hiện không nhận bao tiêu')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Xem Lô tôi đã góp' })).toHaveAttribute('href', '/investor/portfolio')
  await expect(page.getByRole('button', { name: 'Đặt bao tiêu' })).toHaveCount(0)
})

test('bán kính giao của Lô chặn đặt trước ngoài phạm vi trước và sau khi đổi địa chỉ', async ({ page, api }) => {
  mockOfftake(api)
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, ({ query }) => ({
    dispatchSiteName: 'Kho xuất của lô', dispatchAddress: 'Ấp Hàng Vịnh, Cà Mau',
    dispatchLatitude: 8.7601, dispatchLongitude: 105.0503,
    distanceKm: query.siteId === '11' ? 180 : 35, deliveryRadiusKm: 150, hasCoordinates: true,
    longDistance: false, exceedsDeliveryLimit: query.siteId === '11',
    commitment: 'Cam kết giao xa v1: Tôi hiểu cua giao xa sẽ không còn chất lượng như lúc thu hoạch và có thể yếu đi khi vận chuyển.',
  }))
  await signIn(page, 'Investor')
  await page.goto(URL)
  const summary = aside(page)
  const receiver = summary.getByRole('combobox', { name: 'Địa chỉ nhận hàng' })
  const origin = summary.locator('summary', { hasText: 'Kho xuất của lô' })
  await expect(origin).toBeVisible()
  const address = summary.getByText(/Ấp Hàng Vịnh, Cà Mau/)
  await expect(address).toBeHidden()
  await origin.click()
  await expect(address).toBeVisible()
  await expect(summary.getByRole('link', { name: 'Xem điểm xuất hàng trên bản đồ' })).toHaveAttribute('href', /8\.7601%2C105\.0503$/)
  await origin.click()
  const warning = summary.getByText('Ngoài bán kính giao 150 km của Lô', { exact: true })
  await expect(warning).toBeVisible()
  await expect(summary.getByText('Cách trại 180 km')).toBeVisible()
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(submit(page)).toBeDisabled()
  await receiver.selectOption('12')
  await expect(warning).toHaveCount(0)
  await expect(summary.getByText('Cách trại 35 km')).toBeVisible()
  await expect(summary.getByText('Giao tiêu chuẩn', { exact: true })).toBeVisible()
  await expect(submit(page)).toBeEnabled()
  await receiver.selectOption('11')
  await expect(submit(page)).toBeDisabled()
  await expect(warning).toBeVisible()
  expect(api.writes()).toEqual([])
})

test('địa chỉ xa hơn 50 km trong bán kính hiện hộp thoại cam kết giao xa trước khi đặt trước', async ({ page, api }) => {
  mockOfftake(api)
  const commitment = 'Cam kết giao xa v1: Tôi hiểu cua giao xa sẽ không còn chất lượng như lúc thu hoạch và có thể yếu đi khi vận chuyển. Tôi không khiếu nại lý do cua yếu cho đơn này; cua chết, yếu nặng hoặc không an toàn vẫn được từ chối khi nhận.'
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, ({ query }) => {
    const far = query.siteId === String(sites[0].siteId)
    return {
      distanceKm: far ? 85.2 : 30,
      deliveryRadiusKm: 200,
      hasCoordinates: true,
      longDistance: far,
      exceedsDeliveryLimit: false,
      commitment,
    }
  })
  api.post('/api/preorders', () => reply(201, { ...orderPending, outsideRadius: true, deliveryTerms: commitment }))

  await signIn(page, 'Investor')
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Đặt bao tiêu', level: 1 })).toBeVisible()
  const summary = aside(page)
  const receiver = summary.getByRole('combobox', { name: 'Địa chỉ nhận hàng' })
  const warning = summary.getByText('Giao xa hơn 50 km', { exact: true })
  await expect(summary.getByText('Cách trại 85,2 km')).toBeVisible()
  await expect(warning).toBeVisible()
  await expect(summary.getByText(/Cua có thể yếu đi khi vận chuyển xa/)).toBeVisible()

  await receiver.selectOption(String(sites[1].siteId))
  await expect(summary.getByText('Cách trại 30 km')).toBeVisible()
  await expect(summary.getByText('Giao tiêu chuẩn', { exact: true })).toBeVisible()
  await expect(warning).toHaveCount(0)

  await receiver.selectOption(String(sites[0].siteId))
  await expect(warning).toBeVisible()
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(submit(page)).toBeEnabled()

  // Bấm Đặt trước sẽ mở hộp thoại cam kết trước khi gửi đơn.
  await submit(page).click()
  const modal = page.getByRole('dialog', { name: 'Cam kết khi giao xa' })
  await expect(modal).toBeVisible()
  await expect(modal).toContainText('85,2 km')
  await expect(modal).toContainText(commitment)
  await expect(modal).toContainText('không có phụ phí giao')
  await modal.getByRole('button', { name: 'Quay lại' }).click()
  await expect(modal).toHaveCount(0)
  expect(api.sent('POST', '/api/preorders')).toHaveLength(0)

  // Xác nhận cam kết trong hộp thoại thì gửi đơn kèm acceptFreshnessRisk: true, không có phụ phí giao.
  await submit(page).click()
  await modal.getByRole('button', { name: 'Tôi đồng ý và đặt bao tiêu' }).click()
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  const sent = api.sent('POST', '/api/preorders')
  expect(sent).toHaveLength(1)
  expect(sent[0].body).toMatchObject({
    batchCode: batchP.batchCode,
    deliverySiteId: sites[0].siteId,
    acceptFreshnessRisk: true,
  })
  expect(sent[0].body).not.toHaveProperty('expectedDeliveryFeeTotal')
  expect(sent[0].body).not.toHaveProperty('deliveryQuoteId')
})
