import { confirmDeliveryPin } from './support/deliveryPin'
/* /khach/dat-truoc/:code — khách đặt trước theo quy cách ở một Lô, tới bước chuyển cọc qua VietQR. */
import type { PreorderRequest, SimulatePaymentRequest, WebhookResult } from '../src/shared/api/api.gen'
import { aside, dateFromNow, expect, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import { depositRequest, mockCustomer, noDeliveries, orderDeposited, orderPending, sites } from './support/customer'
import { party } from './support/investor'
import { availabilityP, batchP, batchPNoOffers } from './support/public'

const URL = `/khach/dat-truoc/${batchP.batchCode}`
const submit = (page: Page) => aside(page).getByRole('button', { name: 'Đặt trước' })

async function open(page: Page, api: Api) {
  mockCustomer(api)
  await signIn(page, 'Customer')
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Đặt trước', level: 1 })).toBeVisible()
}

test('tuyến xa thiếu giá giữ số lượng qua tải lại và chặn đặt cọc', async ({ page, api }) => {
  mockCustomer(api)
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, {
    distanceKm: 85, outsideRadius: true, hasCoordinates: true, requiresDeliveryQuote: false,
    feePerTranche: 0, tariffUnavailable: true, feeBands: [],
  })
  await signIn(page, 'Customer')
  await page.goto(URL)
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(aside(page)).toContainText('Tuyến giao xa chưa có mức phí hợp lệ')
  await page.reload()
  await expect(page.getByLabel('Số con Cua gạch L hạng A', { exact: true })).toHaveValue('30')
  await expect(aside(page).getByRole('button', { name: /đặt trước/i })).toBeDisabled()
  expect(api.sent('POST', '/api/preorders')).toHaveLength(0)
})

test('chọn lô và đặt trước trong cổng khách hàng', async ({ page, api }) => {
  mockCustomer(api)
  await signIn(page, 'Customer')
  await page.goto('/khach')
  const menu = page.getByRole('navigation', { name: 'Menu Khách hàng' })
  const catalog = menu.getByRole('link', { name: 'Lô nhận đặt trước' })
  await catalog.click()
  await expect(page).toHaveURL(/\/khach\/lo$/)
  await expect(catalog).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('link', { name: batchPNoOffers.title })).toHaveCount(0)

  await page.getByRole('link', { name: batchP.title }).click()
  await expect(page).toHaveURL(new RegExp(`/khach/lo/${batchP.batchCode}$`))
  await expect(catalog).toHaveAttribute('aria-current', 'page')
  await page.getByRole('main').getByRole('link', { name: 'Đặt trước', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`${URL}$`))
  await expect(catalog).toHaveAttribute('aria-current', 'page')
  await expect(page.getByRole('heading', { name: 'Quy cách và số lượng' })).toBeVisible()
  await expect(page.getByRole('link', { name: `Lô ${batchP.batchCode}`, exact: true })).toHaveAttribute('href', `/khach/lo/${batchP.batchCode}`)
})

test('trên điện thoại nhìn thấy nút đặt trước và nhập số lượng ngay dưới tên quy cách', async ({ page, api }) => {
  mockCustomer(api)
  await signIn(page, 'Customer')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(`/khach/lo/${batchP.batchCode}`)
  const action = page.getByRole('main').getByRole('link', { name: 'Đặt trước', exact: true })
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
  await expect(dispatch.getByText(/Khoảng cách tính theo đường chim bay/)).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
  await dispatch.locator('summary').click()
  await expect(dispatch).toHaveJSProperty('open', false)
  await quantity.fill('30')
  expect((await quantity.boundingBox())!.y).toBeGreaterThan((await spec.boundingBox())!.y)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
})

test('cổng khách hàng mở hồ sơ và thông báo ở góc phải', async ({ page, api }) => {
  mockCustomer(api)
  api.get('/api/me/party', { ...party, legalName: 'Hồ sơ khách hàng thử' })
  await signIn(page, 'Customer')
  await page.goto('/khach')
  const menu = page.getByRole('navigation', { name: 'Menu Khách hàng' })
  await expect(menu.getByRole('link', { name: 'Hồ sơ', exact: true })).toHaveCount(0)
  await expect(menu.getByRole('link', { name: 'Thông báo', exact: true })).toHaveCount(0)
  await page.getByRole('link', { name: 'Hồ sơ người dùng' }).click()
  await expect(page).toHaveURL(/\/khach\/ho-so$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Hồ sơ khách hàng thử' })).toBeVisible()

  await page.setViewportSize({ width: 390, height: 844 })
  await expect(page.getByRole('link', { name: 'Hồ sơ người dùng' })).toBeVisible()
  await page.getByRole('link', { name: 'Cảnh báo và thông báo' }).click()
  await expect(page).toHaveURL(/\/khach\/thong-bao$/)
  await expect(page.getByRole('heading', { name: 'Thông báo', level: 1 })).toBeVisible()
})

test('đặt theo số con và theo kg, chọn nơi nhận, gửi đơn, quét QR đặt cọc rồi sang trang đơn', { tag: '@smoke' }, async ({ page, api }) => {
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

  await expect(page.getByText('P-2611-01 · Cua gạch')).toBeVisible()
  const largeSpec = page.getByRole('group', { name: 'Cua gạch L hạng A', exact: true })
  const mediumSpec = page.getByRole('group', { name: 'Cua gạch M hạng A', exact: true })
  await expect(largeSpec).toContainText(`${vnd(520_000)} / kg · Còn 200 con`)
  // Chưa nhập gì: nút gửi khoá, không có câu báo lỗi nào.
  await expect(submit(page)).toBeDisabled()
  await expect(aside(page)).toContainText('Số lượng0 con · 0 kg')

  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(largeSpec).toContainText(vnd(6_552_000))
  await expect(largeSpec).toContainText('30 con · 12,6 kg')
  await page.getByLabel('Đơn vị đặt Cua gạch M hạng A', { exact: true }).selectOption('ByKg')
  await page.getByLabel('Số kg Cua gạch M hạng A', { exact: true }).fill('5')
  // 5 kg quy ra số con theo khối lượng quy đổi 380 g, làm tròn lên.
  await expect(mediumSpec).toContainText(vnd(2_400_000))
  await expect(mediumSpec).toContainText('14 con · 5 kg')

  await expect(aside(page)).toContainText('Số lượng44 con · 17,6 kg')
  await expect(aside(page)).toContainText(`Giá trị ước tính${vnd(8_952_000)}`)
  await expect(aside(page)).toContainText(`Tiền cọc 30%${vnd(2_685_600)}`)
  await expect(aside(page)).toContainText('Đơn được giữ 30 phút để bạn chuyển cọc.')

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
    lines: [{ specCode: 'RC-L-A', mode: 'ByCount', qtyCrabs: 30 }, { specCode: 'RC-M-A', mode: 'ByKg', qtyKg: 5 }],
    tranches: null,
  }
  expect(api.sent('POST', '/api/preorders').map((c) => c.body)).toEqual([body])
  expect(api.sent('GET', '/api/me/sites')[0].query).toEqual({ siteType: 'DeliveryAddress' })

  // Bước chuyển cọc: mã QR của đơn, số tiền, nội dung chuyển khoản.
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  await expect(page.getByText(`Đơn ${orderPending.orderNo}`)).toBeVisible()
  await expect(page.getByRole('img', { name: `Mã VietQR chuyển ${vnd(2_685_600)}, nội dung CSD4M8T2` })).toBeVisible()
  await expect(page.getByText('Nội dung chuyển khoản', { exact: true })).toBeVisible()
  await expect(page.getByText('CSD4M8T2', { exact: true }).first()).toBeVisible()
  await expect(page.getByText('Mã thử nghiệm, không chuyển tiền thật.')).toBeVisible()
  await expect(page.getByRole('timer')).toContainText('Mã hết hạn sau')
  await expect(aside(page)).toContainText(`Tiền cọc 30%${vnd(2_685_600)}`)
  await expect(aside(page).getByRole('link', { name: 'Xem đơn' })).toHaveAttribute('href', `/khach/don/${orderPending.orderNo}`)
  // Số tài khoản nằm sau bước "chuyển khoản thủ công".
  await expect(page.getByText('9704000000456')).toBeHidden()
  await page.getByRole('button', { name: 'Chuyển khoản thủ công' }).click()
  await expect(page.getByText('9704000000456')).toBeVisible()
  await expect(page.locator('dd', { hasText: `Lô ${batchP.batchCode}` })).toBeVisible()

  // Tiền về (giả lập ngân hàng báo có): trang tự sang chi tiết đơn.
  await page.getByRole('button', { name: 'Giả lập đã chuyển khoản' }).click()
  const simulate: SimulatePaymentRequest = { referenceCode: 'CSD4M8T2' }
  await expect(page).toHaveURL(new RegExp(`/khach/don/${orderPending.orderNo}$`))
  expect(api.sent('POST', '/api/dev/payments/simulate').map((c) => c.body)).toEqual([simulate])
  await expect(page.getByRole('status').filter({ hasText: 'Đã nhận tiền cọc.' })).toBeVisible()
  await expect(page.getByRole('heading', { name: `Đơn ${orderPending.orderNo}` })).toBeVisible()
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

  // Theo kg thì không chặn được ở ô nhập: 90 kg là 237 con, quá 200 con còn lại.
  await page.getByLabel('Đơn vị đặt Cua gạch M hạng A', { exact: true }).selectOption('ByKg')
  await page.getByLabel('Số kg Cua gạch M hạng A', { exact: true }).fill('90')
  await expect(aside(page)).toContainText('Cua gạch M hạng A chỉ còn 200 con.')
  await expect(submit(page)).toBeDisabled()
  expect(api.writes()).toEqual([])
})

test('thêm địa chỉ mới có vị trí ngay trong lúc đặt trước và tiếp tục tới bước cọc', async ({ page, api }) => {
  mockCustomer(api)
  const address = { ...sites[2], deliveryPinConfirmed: true, fullAddress: '8 Võ Văn Ngân, Phường Thủ Đức, Thành phố Hồ Chí Minh', addressLine: '8 Võ Văn Ngân, Phường Thủ Đức', province: 'Thành phố Hồ Chí Minh', latitude: 10.776889, longitude: 106.700897 }
  let saved = false
  api.get('/api/me/sites', () => saved ? [sites[0], address] : [])
  api.post('/api/me/sites', () => {
    saved = true
    return reply(201, address)
  })
  api.post('/api/preorders', () => reply(201, { ...orderPending, deliveryAddress: address.addressLine, deliveryDistanceKm: 12.4 }))
  await signIn(page, 'Customer')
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
  mockCustomer(api)
  let dropOff = { ...sites[2], latitude: 10.776889, longitude: 106.700897, deliveryPinConfirmed: false }
  api.get('/api/me/sites', () => [dropOff])
  api.put('/api/me/sites/13', () => {
    dropOff = { ...dropOff, deliveryPinConfirmed: true, province: 'Thành phố Hồ Chí Minh', addressLine: '8 Võ Văn Ngân, Thủ Đức, Phường Thủ Đức', latitude: 10.776889, longitude: 106.700897 }
    return dropOff
  })
  await signIn(page, 'Customer')
  await page.goto(URL)
  const count = page.getByLabel('Số con Cua gạch L hạng A', { exact: true })
  await count.fill('30')
  await expect(aside(page)).toContainText('Xác nhận ghim điểm nhận trước khi đặt trước.')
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

test('chia đợt theo kg ở sát hạn mức làm tăng số con quy đổi vượt tồn thì chặn gửi', async ({ page, api }) => {
  mockCustomer(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, {
    ...availabilityP,
    remainingCrabs: 20,
    minOrderCrabs: 10,
    specs: availabilityP.specs.map((s) => (s.specCode === 'RC-M-A' ? { ...s, remaining: 20 } : s)),
  })
  await signIn(page, 'Customer')
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Đặt trước', level: 1 })).toBeVisible()

  await page.getByLabel('Đơn vị đặt Cua gạch M hạng A', { exact: true }).selectOption('ByKg')
  await page.getByLabel('Số kg Cua gạch M hạng A', { exact: true }).fill('7.6')
  // 7,6 kg / 380 g = đúng 20 con: vừa đủ hạn mức 20 con.
  await expect(aside(page)).toContainText('Số lượng20 con · 7,6 kg')
  await expect(submit(page)).toBeEnabled()

  await aside(page).getByRole('button', { name: 'Chia nhiều đợt giao' }).click()
  const split = page.getByRole('dialog', { name: 'Chia đợt giao' })
  await split.getByLabel('Ngày đến hạn giao').nth(1).fill(dateFromNow(27))
  // Chia 3,9 kg (11 con) + 3,7 kg (10 con) = 21 con > 20 con còn lại.
  await split.getByLabel('Cua gạch M hạng A').nth(0).fill('3.9')
  await split.getByLabel('Cua gạch M hạng A').nth(1).fill('3.7')
  await split.getByRole('button', { name: 'Lưu lịch giao' }).click()
  await expect(aside(page)).toContainText('Số lượng21 con · 7,6 kg')
  await expect(aside(page)).toContainText('Cua gạch M hạng A chỉ còn 20 con.')
  await expect(submit(page)).toBeDisabled()
  expect(api.writes()).toEqual([])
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

test('Lô không còn nhận đặt trước thì không có form, chỉ dẫn về danh sách Lô', async ({ page, api }) => {
  mockCustomer(api)
  api.get(`/api/batches/${batchP.batchCode}/availability`, { ...availabilityP, acceptingPreorders: false })
  await signIn(page, 'Customer')
  await page.goto(URL)
  await expect(page.getByText('Lô này hiện không nhận đặt trước')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Xem Lô nhận đặt trước' })).toHaveAttribute('href', '/khach/lo')
  await expect(page.getByRole('button', { name: 'Đặt trước' })).toHaveCount(0)
})

test('giới hạn 200 km chặn cả đặt trước và xin báo phí trước và sau khi đổi địa chỉ', async ({ page, api }) => {
  mockCustomer(api)
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, ({ query }) => ({
    dispatchSiteName: 'Kho xuất của lô', dispatchAddress: 'Ấp Hàng Vịnh, Cà Mau',
    dispatchLatitude: 8.7601, dispatchLongitude: 105.0503,
    distanceKm: query.siteId === '11' ? 200 : 50, deliveryRadiusKm: 200, hasCoordinates: true, requiresDeliveryQuote: false,
    outsideRadius: query.siteId === '11', exceedsDeliveryLimit: query.siteId === '11',
  }))
  await signIn(page, 'Customer')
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
  const warning = summary.getByText('Vượt giới hạn giao 200 km', { exact: true })
  await expect(warning).toBeVisible()
  await expect(summary.getByText('Cách trại hơn 200 km')).toBeVisible()
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  await expect(submit(page)).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Yêu cầu báo phí' })).toHaveCount(0)
  await receiver.selectOption('12')
  await expect(warning).toHaveCount(0)
  await expect(summary.getByText('Cách trại dưới 50 km')).toBeVisible()
  await expect(submit(page)).toBeEnabled()
  await receiver.selectOption('11')
  await expect(submit(page)).toBeDisabled()
  await expect(warning).toBeVisible()
  expect(api.writes()).toEqual([])
})

test('địa chỉ ngoài bán kính phải xin báo phí và đồng ý điều kiện mới đặt được', async ({ page, api }) => {
  mockCustomer(api)
  let quotes: { status: string }[] = []
  let farmerOffered = false
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, ({ query }) => ({
    distanceKm: query.siteId === String(sites[0].siteId) ? 85.2 : 30,
    deliveryRadiusKm: 200,
    requiresDeliveryQuote: query.siteId === String(sites[0].siteId),
    hasCoordinates: true,
    outsideRadius: query.siteId === String(sites[0].siteId),
  }))
  api.get('/api/preorders/delivery-quotes', () => quotes.map(q => ({ ...q, status: farmerOffered ? 'Offered' : 'Requested' })))
  api.post('/api/preorders/delivery-quotes', () => {
    const offered = {
      quoteId: 501,
      batchCode: batchP.batchCode,
      deliveryAddress: sites[0].fullAddress,
      deliverySiteId: sites[0].siteId,
      latitude: sites[0].latitude,
      longitude: sites[0].longitude,
      distanceKm: 85.2,
      status: 'Offered',
      expiresAt: dateFromNow(2),
      terms: 'Giao xe lạnh đóng thùng xốp giữ ẩm trong ngày',
      fees: [{ seq: 1, deliveryFee: 250_000 }],
      totalDeliveryFee: 250_000,
      orderId: null,
      lines: [{ specCode: 'RC-L-A', mode: 'ByCount', qtyCrabs: 30 }],
      tranches: [{ seq: 1, dueDate: batchP.expectedReceiptDate!, lines: [{ specCode: 'RC-L-A', qtyCrabs: 30 }] }],
    }
    quotes = [offered]
    return reply(201, { ...offered, status: 'Requested' })
  })
  api.post('/api/preorders', () => reply(201, { ...orderPending, outsideRadius: true, deliveryFeeTotal: 250_000 }))

  await signIn(page, 'Customer')
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Đặt trước', level: 1 })).toBeVisible()
  const summary = aside(page)
  const receiver = summary.getByRole('combobox', { name: 'Địa chỉ nhận hàng' })
  const warning = summary.getByText('Giao xa có phụ phí', { exact: true })
  await expect(summary.locator('summary', { hasText: 'Giao từ' })).toHaveText(`Giao từ ${batchP.executorName}`)
  await expect(summary.getByText('Cách trại 85,2 km')).toBeVisible()
  await expect(warning).toBeVisible()
  await expect(summary.getByText(/Cua có thể yếu đi khi vận chuyển xa/)).toBeVisible()
  const riskSwitch = summary.getByRole('switch', { name: 'Tôi hiểu rủi ro khi giao xa' })
  const track = riskSwitch.locator('.customer-risk-switch__track')
  await expect(riskSwitch).not.toBeChecked()
  const offColor = await track.evaluate(el => getComputedStyle(el).backgroundColor)
  await riskSwitch.focus()
  await riskSwitch.press('Space')
  await expect(riskSwitch).toBeChecked()
  await expect(track).not.toHaveCSS('background-color', offColor)
  await receiver.selectOption(String(sites[1].siteId))
  await expect(riskSwitch).toHaveCount(0)
  await expect(summary.getByText('Cách trại 30 km')).toBeVisible()
  await expect(summary.getByText('Giao tiêu chuẩn', { exact: true })).toBeVisible()
  await expect(warning).toHaveCount(0)
  await receiver.selectOption(String(sites[2].siteId))
  await expect(summary).toContainText('Cần ghim địa chỉ nhận')
  await expect(summary.getByText(/Cách trại/)).toHaveCount(0)
  await receiver.selectOption(String(sites[0].siteId))
  await expect(warning).toBeVisible()
  await expect(riskSwitch).not.toBeChecked()
  const schedule = summary.getByRole('region', { name: 'Lịch và điều kiện giao' })
  await expect(schedule).toBeVisible()
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')

  await expect(warning).toBeVisible()
  await expect(submit(page)).toBeDisabled()

  await riskSwitch.click()
  await expect(submit(page)).toBeDisabled()
  await schedule.getByRole('button', { name: 'Yêu cầu báo phí' }).click()
  await riskSwitch.click()
  await expect(page.getByText(/Đang chờ người nuôi phản hồi/)).toBeVisible()
  farmerOffered = true
  await expect(page.getByText('Giao xe lạnh đóng thùng xốp giữ ẩm trong ngày')).toBeVisible({ timeout: 20_000 })
  await expect(aside(page)).toContainText('Phụ phí giao xa (trả khi nhận)250.000')
  const acceptOffer = summary.getByRole('button', { name: 'Đồng ý điều kiện, phụ phí và đặt trước' })
  await expect(acceptOffer).toBeDisabled()
  await riskSwitch.click()
  await expect(acceptOffer).toBeEnabled()
  await acceptOffer.click()
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  expect(api.sent('POST', '/api/preorders')[0].body).toMatchObject({
    deliveryQuoteId: 501,
    acceptDeliveryTerms: true,
    acceptFreshnessRisk: true,
  })
})

test('85,2 km hiện bảng giá, cập nhật tổng theo đợt và đặt trực tiếp sau khi xác nhận', async ({ page, api }) => {
  mockCustomer(api)
  api.get(`/api/batches/${batchP.batchCode}/delivery-area`, ({ query }) => {
    const far = query.siteId === String(sites[0].siteId)
    return { distanceKm: far ? 85.2 : 12, deliveryRadiusKm: 200, hasCoordinates: true, requiresDeliveryQuote: false,
      outsideRadius: far, exceedsDeliveryLimit: false, feePerTranche: far ? 100_000 : 0,
      feeBands: [{ fromKm: 0, toKm: 50, feePerTranche: 0 }, { fromKm: 50, toKm: 100, feePerTranche: 100_000 },
        { fromKm: 100, toKm: 150, feePerTranche: 150_000 }, { fromKm: 150, toKm: 200, feePerTranche: 200_000 }] }
  })
  api.post('/api/preorders', () => reply(201, orderPending))
  await signIn(page, 'Customer')
  await page.goto(URL)
  const card = aside(page)
  await card.getByText('Bảng phụ phí giao hàng').click()
  await expect(card.getByRole('row', { name: /50 đến dưới 100 km/ })).toContainText('100.000')
  await expect(card.getByRole('button', { name: 'Yêu cầu báo phí' })).toHaveCount(0)
  await page.getByLabel('Số con Cua gạch L hạng A', { exact: true }).fill('30')
  const confirm = card.getByRole('button', { name: 'Đồng ý điều kiện, phụ phí và đặt trước' })
  await expect(confirm).toBeDisabled()
  await card.getByRole('switch').click()
  await expect(confirm).toBeEnabled()
  const site = card.getByRole('combobox', { name: 'Địa chỉ nhận hàng' })
  await site.selectOption(String(sites[1].siteId))
  await expect(card.getByText('Giao tiêu chuẩn', { exact: true })).toBeVisible()
  await expect(card.getByRole('switch')).toHaveCount(0)
  await site.selectOption(String(sites[0].siteId))
  await expect(confirm).toBeDisabled()
  await card.getByRole('switch').click()
  await card.getByRole('button', { name: 'Chia nhiều đợt giao' }).click()
  const dialog = page.getByRole('dialog', { name: 'Chia đợt giao' })
  await dialog.getByLabel('Ngày đến hạn giao').nth(1).fill(dateFromNow(27))
  await dialog.getByRole('button', { name: 'Lưu lịch giao' }).click()
  await expect(card).toContainText(/2 đợt × 100.000.*200.000/)
  await expect(confirm).toBeDisabled()
  await card.getByRole('switch').click()
  await confirm.click()
  await expect(page.getByRole('heading', { name: 'Chuyển cọc để giữ đơn' })).toBeVisible()
  expect(api.sent('POST', '/api/preorders/delivery-quotes')).toHaveLength(0)
  const body = api.sent('POST', '/api/preorders')[0].body
  expect(body).toMatchObject({ expectedDeliveryFeeTotal: 200_000, acceptDeliveryTerms: true, acceptFreshnessRisk: true })
  expect(body).not.toHaveProperty('deliveryQuoteId')
})
