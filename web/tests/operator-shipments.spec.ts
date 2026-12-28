/* Giao hàng của một Lô: mục "Đặt trước và giao hàng" (/operator/batches/:code/deliveries) với lập chuyến và huỷ đợt giao,
   rồi trang một chuyến giao (/operator/deliveries/:shipmentNo) với xuất hàng (cân lần một) và đồng ý số cân khách nhập. */
import type {
  AcceptanceResponse, CreateShipmentRequest, DispatchRequest, ShipmentResponse, TrancheStatusResponse,
} from '../src/shared/api/api.gen'
import { formatDateTime } from '../src/shared/lib/format'
import { PNG, daysFromNow, expect, reply, signIn, test, vnd, type Page } from './support/app'
import { operatorOrderListReply } from './support/lists'
import {
  CODE, SHIPMENT_NO, allocations, batchOf, fact, localInput, mockOperator, noDevReload, more, orderScheduled, orderToShip, panel, shipment, shipmentDispatched, shipmentOf,
  trancheDone, trancheScheduled, trancheToShip, tranches, vnDay,
} from './support/operator'

const TAB = `/operator/batches/${CODE}/deliveries`
const SHIP_URL = `/operator/deliveries/${SHIPMENT_NO}`
const SHIP_API = `/api/shipments/${SHIPMENT_NO}`
// Màn hình hiện khoảng cân thay cho chữ cỡ trong tên quy cách.
const [L, XL] = ['Cua gạch · 250–<350 g · Cấp 1', 'Cua gạch · 350–<400 g · Đặc cấp']

/** Cột phải của trang chuyến giao: tiến trình, thông tin giao, mã QR của đơn. */
const side = (page: Page) => page.locator('aside.op-aside')

/** Biên bản nghiệm thu do người nuôi vừa lập, chờ khách xác nhận. */
const acceptance = (extra: Partial<AcceptanceResponse> = {}): AcceptanceResponse => ({
  status: 'Pending', acceptedCrabs: 42, acceptedKg: 18.8, rejectedCrabs: 0, discrepancyReason: null, operatorRecordedAt: daysFromNow(0), customerConfirmedAt: null,
  goodsValue: 10_768_000, depositApplied: orderScheduled.depositAmount, balanceDue: 10_768_000 - orderScheduled.depositAmount, balanceDueAt: null, balancePaidAt: null, ...extra,
})

/** Chuyến SH-2611-0031 sau khi ghi cân lần hai 12,6 kg và 6,2 kg, khách nhận đủ. */
const shipmentReceived: ShipmentResponse = {
  ...shipmentDispatched,
  lines: shipmentDispatched.lines.map((l, i) => ({
    ...l, receivedCrabs: l.dispatchedCrabs, receivedKg: [12.6, 6.2][i], acceptedCrabs: l.dispatchedCrabs, acceptedKg: [12.6, 6.2][i], rejectedCrabs: 0,
    transportLossKg: [0.2, 0.1][i], goodsValue: [6_552_000, 4_216_000][i],
  })),
  acceptance: acceptance(),
}

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test.describe('mục Đặt trước và giao hàng của Lô', () => {
  test('hết cua để giao: trại thấy đợt cần huỷ và không lập chuyến', async ({ page, api }) => {
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'ClosingNoStock' }))
    api.get(`/api/batches/${CODE}/delivery-tranches`, [trancheToShip])
    await page.goto(TAB)
    const affected = panel(page, 'Đợt cần huỷ vì thiếu cua')
    await expect(affected).toContainText(orderToShip.orderNo)
    await expect(affected.getByRole('button', { name: 'Huỷ đợt giao' })).toBeVisible()
    await expect(affected.getByRole('button', { name: 'Lập chuyến' })).toHaveCount(0)
  })
  test('đợt cần lập chuyến đứng đầu, rồi chuyến đang chạy; phần còn lại gấp lại', async ({ page, api }) => {
    await page.goto(TAB)
    await expect(fact(page, 'Cần lập chuyến')).toHaveText('1')
    await expect(fact(page, 'Chuyến đang chạy')).toHaveText('1')
    await expect(fact(page, 'Đợt đã xong')).toHaveText('1')
    await expect(fact(page, 'Đơn đặt trước')).toHaveText('3')

    const todo = panel(page, 'Cần lập chuyến giao').getByRole('row').filter({ hasText: orderToShip.orderNo })
    await expect(todo).toContainText(`Hẹn giao đến người mua: ${vnDay(trancheToShip.dueDate)}`)
    await expect(todo).toContainText(`${orderToShip.orderNo}Đợt 1`)
    await expect(todo).toContainText('Nhà hàng Biển Đông')
    await expect(todo).toContainText('Cua gạch · 250–<350 g · Cấp 1: 40 / 40 con')
    await expect(todo).toContainText('Cua gạch · 350–<400 g · Đặc cấp: 18 / 20 con · 2 thay hạng')
    await expect(todo).toContainText('Đã phân bổ cua')
    await expect(todo.getByRole('button', { name: 'Lập chuyến' })).toBeVisible()
    await expect(todo.getByRole('button', { name: 'Huỷ đợt giao' })).toBeVisible()

    const running = panel(page, 'Chuyến đang chạy').getByRole('row').filter({ hasText: orderScheduled.orderNo })
    await expect(running).toContainText('Chờ xuất')
    await expect(running.getByRole('link', { name: 'Cân xuất giao' })).toHaveAttribute('href', SHIP_URL)
    await expect(running.getByRole('button', { name: 'Lập chuyến' })).toHaveCount(0)

    await more(page, 'Đợt đã xong hoặc đã huỷ').click()
    await expect(page.getByRole('row').filter({ hasText: trancheDone.recipientName })).toContainText('Đã nghiệm thu')

    // Đơn nào cũng đã có đợt giao ở bảng trên, nên không liệt kê lại lần nữa.
    await expect(page.getByText('Đơn chưa có đợt giao')).toHaveCount(0)
    await expect(page.getByText('Đơn đặt trước', { exact: true })).toHaveCount(1)

    await more(page, 'Phân bổ cua').click()
    await expect(page.getByRole('row').filter({ hasText: 'C-000150' })).toContainText('Thay hạng')
    await expect(page.getByRole('row').filter({ hasText: 'C-000099' })).toContainText(/Đã nhả.*Cua chết trước khi xuất/)

    expect(api.sent('GET', '/api/operators/me/preorders').map((c) => c.query)).toEqual([{ batchCode: CODE, pageSize: '100' }])
    expect(api.writes()).toEqual([])
  })

  test('giờ xuất phải trước hẹn và phải báo trước ba giờ', async ({ page, api }) => {
    const due = new Date(Date.now() + 24 * 3_600_000)
    let row = { ...trancheToShip, promisedAt: due.toISOString(), earliestDispatchAt: new Date(due.getTime() - 12 * 3_600_000).toISOString() }
    api.get(`/api/batches/${CODE}/delivery-tranches`, () => [row])
    await page.goto(TAB)
    await page.getByRole('button', { name: 'Lập chuyến', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Lập chuyến giao' })
    const field = dialog.getByLabel('Dự kiến xuất hàng lúc')
    // Điền sẵn 3 giờ trước giờ hẹn; sớm hơn 12 giờ trước giờ hẹn thì không lập được.
    await expect(field).toHaveValue(localInput(new Date(due.getTime() - 3 * 3600_000)))
    await expect(dialog.getByRole('button', { name: 'Lập chuyến' })).toBeEnabled()
    await field.fill(localInput(new Date(due.getTime() - 13 * 3600_000)))
    await expect(dialog.getByText(/Quá sớm so với giờ hẹn/)).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Lập chuyến' })).toBeDisabled()
    await field.fill(localInput(new Date(due.getTime() + 3600_000)))
    await expect(dialog.getByRole('button', { name: 'Lập chuyến' })).toBeDisabled()
    await field.fill(localInput(new Date(due.getTime() - 3600_000)))
    await expect(dialog.getByRole('button', { name: 'Lập chuyến' })).toBeEnabled()
    row = { ...row, promisedAt: new Date(Date.now() + 30 * 60_000).toISOString() }
    await page.reload()
    await expect(page.getByRole('button', { name: 'Đề nghị đổi lịch giao' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Lập chuyến', exact: true })).toHaveCount(0)
  })

  test('lập chuyến cho một đợt rồi chuyển sang trang của chuyến', async ({ page, api }) => {
    const created = shipmentOf(orderToShip, 'SH-2611-0040', { traceCode: 'TRC4H8N2WP' })
    let list: TrancheStatusResponse[] = tranches
    api.get(`/api/batches/${CODE}/delivery-tranches`, () => list)
    api.get(`/api/shipments/${created.shipmentNo}`, created)
    api.post(`/api/delivery-tranches/${trancheToShip.trancheId}/shipments`, () => {
      list = tranches.map((t) => (t.trancheId === trancheToShip.trancheId ? { ...t, shipmentNo: created.shipmentNo, shipmentStatus: 'Scheduled' } : t))
      return reply(201, created)
    })
    await page.goto(TAB)
    await panel(page, 'Cần lập chuyến giao').getByRole('button', { name: 'Lập chuyến', exact: true }).click()

    const dialog = page.getByRole('dialog', { name: 'Lập chuyến giao' })
    await expect(dialog.getByText(`Nhà hàng Biển Đông · Hẹn nhận ${formatDateTime(`${trancheToShip.dueDate}T10:00:00+07:00`)}`)).toBeVisible()
    // Giờ xuất điền sẵn 3 giờ trước giờ khách hẹn; điều kiện vận chuyển và thay hạng nằm trong "Tuỳ chọn thêm".
    await expect(dialog.getByLabel('Dự kiến xuất hàng lúc')).toHaveValue(/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/)
    await dialog.getByRole('button', { name: 'Lập chuyến' }).click()

    await expect(page.getByRole('status').filter({ hasText: `Đã lập chuyến giao ${created.shipmentNo}.` })).toBeVisible()
    await expect(page).toHaveURL(new RegExp(`/operator/deliveries/${created.shipmentNo}$`))
    await expect(page.getByRole('heading', { name: 'Giao cho Nhà hàng Biển Đông', level: 1 })).toBeVisible()
    // Số con xuất của từng dòng lấy theo số đã phân bổ: đủ 40 con L; dòng XL mới có 18 trên 20 con khách đặt.
    await expect(page.getByLabel(`${L} · 40 con`)).toBeVisible()
    await expect(page.getByLabel(`${XL} · mới có 18/20 con`)).toBeVisible()

    const sent = api.sent('POST', `/api/delivery-tranches/${trancheToShip.trancheId}/shipments`)
    expect(sent).toHaveLength(1)
    const body = sent[0].body as CreateShipmentRequest
    expect(body).toEqual({ scheduledAt: expect.any(String), transportCondition: null, allowSubstitution: true })
    const planned = Math.max(Date.now() + 3_600_000, Date.parse(`${trancheToShip.dueDate}T10:00:00+07:00`) - 3 * 3_600_000)
    expect(Math.abs(Date.parse(body.scheduledAt!) - planned)).toBeLessThan(5 * 60_000)
  })

  test('chọn giờ xuất, điều kiện vận chuyển, không thay hạng; máy chủ từ chối thì lỗi hiện trong hộp thoại', async ({ page, api }) => {
    api.post(`/api/delivery-tranches/${trancheToShip.trancheId}/shipments`, () => reply(422, { status: 422, detail: 'Dòng RC-XL-SP còn thiếu 2 con đã duyệt hạng (BR-164).' }))
    await page.goto(TAB)
    await panel(page, 'Cần lập chuyến giao').getByRole('button', { name: 'Lập chuyến', exact: true }).click()
    const dialog = page.getByRole('dialog', { name: 'Lập chuyến giao' })
    const when = new Date(Date.now() + 26 * 3_600_000)
    when.setSeconds(0, 0)
    await dialog.getByLabel('Dự kiến xuất hàng lúc').fill(localInput(when))
    await more(dialog, 'Tuỳ chọn thêm').click()
    await dialog.getByLabel('Điều kiện vận chuyển').fill('  Thùng xốp, đá khô  ')
    await expect(dialog.getByLabel('Thiếu cua thì thay bằng cua cùng khoảng cân, hạng cao hơn')).toBeChecked()
    await dialog.getByLabel('Thiếu cua thì thay bằng cua cùng khoảng cân, hạng cao hơn').uncheck()
    await dialog.getByRole('button', { name: 'Lập chuyến' }).click()

    await expect(dialog.getByText('Dòng RC-XL-SP còn thiếu 2 con đã duyệt hạng.')).toBeVisible()
    await expect(page).toHaveURL(new RegExp(`${TAB}$`))
    const body: CreateShipmentRequest = { scheduledAt: when.toISOString(), transportCondition: 'Thùng xốp, đá khô', allowSubstitution: false }
    expect(api.sent('POST', `/api/delivery-tranches/${trancheToShip.trancheId}/shipments`).map((c) => c.body)).toEqual([body])

    // Xoá giờ xuất thì không gửi được.
    await dialog.getByLabel('Dự kiến xuất hàng lúc').fill('')
    await expect(dialog.getByRole('button', { name: 'Lập chuyến' })).toBeDisabled()
  })

  test('huỷ đợt giao vì thiếu cua cần lý do từ ba ký tự', async ({ page, api }) => {
    let list: TrancheStatusResponse[] = tranches
    api.get(`/api/batches/${CODE}/delivery-tranches`, () => list)
    api.post(`/api/delivery-tranches/${trancheToShip.trancheId}/cancel`, () => {
      list = tranches.map((t) => (t.trancheId === trancheToShip.trancheId ? { ...t, status: 'Cancelled', lines: t.lines.map((l) => ({ ...l, allocatedCrabs: 0, substitutedCrabs: 0 })) } : t))
      return { orderNo: orderToShip.orderNo, status: 'Confirmed', depositAmount: orderToShip.depositAmount, depositApplied: 0, traceCode: null, shipments: [], invoices: [], returnWindowEndsAt: null }
    })
    await page.goto(TAB)
    await panel(page, 'Cần lập chuyến giao').getByRole('button', { name: 'Huỷ đợt giao' }).click()
    const dialog = page.getByRole('dialog', { name: 'Huỷ đợt giao' })
    await expect(dialog.getByText(`Đơn ${orderToShip.orderNo} · đợt 1`)).toBeVisible()
    await expect(dialog.getByText('Khách đổi ý thì để khách tự huỷ trên trang đơn của họ.')).toBeVisible()
    const confirm = dialog.getByRole('button', { name: 'Gửi yêu cầu huỷ' })
    await dialog.getByLabel('Lý do').fill('ít')
    await expect(confirm).toBeDisabled()
    await dialog.getByLabel('Lý do').fill(' Cua XL chết hai con, không đủ hàng ')
    await confirm.click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã huỷ đợt giao và lập lệnh hoàn cọc.' })).toBeVisible()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `/api/delivery-tranches/${trancheToShip.trancheId}/cancel`).map((c) => c.body)).toEqual([{ reason: 'Cua XL chết hai con, không đủ hàng' }])
    await expect(fact(page, 'Cần lập chuyến')).toHaveText('0')
    await expect(fact(page, 'Đợt đã xong')).toHaveText('2')
    await expect(page.getByRole('heading', { name: 'Cần lập chuyến giao' })).toHaveCount(0)
  })

  test('Lô chưa có đơn đặt trước thì chỉ có một dòng trống', async ({ page, api }) => {
    api.get('/api/operators/me/preorders', operatorOrderListReply([]))
    api.get(`/api/batches/${CODE}/delivery-tranches`, [])
    api.get(`/api/batches/${CODE}/allocations`, [])
    await page.goto(TAB)
    await expect(page.getByText('Lô chưa có đơn đặt trước nào')).toBeVisible()
    await expect(page.locator('dl.op-facts')).toHaveCount(0)
  })
})

test.describe('trang một chuyến giao', () => {
  test('chuyến chờ xuất: người nhận, tiến trình, hàng trong chuyến và một mã QR của đơn', async ({ page, api }) => {
    // C-000202 bị khách trả về, không còn ở hộp nào: số hộp ghi kèm lời nhắc kiểm lại.
    api.get(`/api/batches/${CODE}/allocations`, allocations.map((a) => (a.crabCode === 'C-000202' ? { ...a, inBox: false } : a)))
    await page.goto(SHIP_URL)
    await expect(page.getByRole('heading', { name: `Giao cho ${trancheScheduled.recipientName}`, level: 1 })).toBeVisible()
    const heading = page.locator('.op-heading')
    await expect(heading.getByText(`Đơn ${orderScheduled.orderNo} · đợt 1`)).toBeVisible()
    await expect(heading.getByText('Chờ xuất')).toBeVisible()
    await expect(heading.getByRole('link', { name: 'Giao hàng' })).toHaveAttribute('href', '/operator/deliveries')
    await expect(heading.getByRole('button', { name: 'In phiếu' })).toBeVisible()

    await expect(side(page).getByRole('listitem')).toHaveText([/Xuất hàng.*Dự kiến/, /Tới điểm hẹn/, /Khách nhập số cân/, /Trại đồng ý số cân/, /Khách trả phần còn lại/, /Giao cua cho khách/])
    await expect(side(page)).toContainText(trancheScheduled.recipientPhone)
    await expect(side(page)).toContainText(orderScheduled.deliveryAddress)
    await expect(side(page)).toContainText('Thùng xốp, đá khô')
    // QR gắn theo đơn: đúng một mã, dẫn tới trang truy xuất của đơn.
    await expect(page.getByRole('img', { name: /QR/ })).toHaveCount(1)
    await expect(side(page).getByRole('img', { name: `Mã QR của đơn ${orderScheduled.orderNo}` })).toBeVisible()
    await expect(side(page).getByRole('link', { name: 'Mở trang truy xuất' })).toHaveAttribute('href', `/trace/${shipment.traceCode}`)
    await expect(side(page).getByRole('link', { name: `Lô ${CODE}` })).toHaveAttribute('href', TAB)

    // Trước khi xuất, người nuôi thấy từng con nằm ở hộp nào để đi lấy.
    await expect(more(page, 'Cua đã phân bổ')).toBeVisible()
    await expect(page.getByRole('row').filter({ hasText: 'C-000201' }).getByRole('cell')).toHaveText(['0034', 'C-000201', L, '312 g'])
    await expect(page.getByRole('row').filter({ hasText: 'C-000202' }).getByRole('cell').first()).toHaveText('0034Hộp cũ, cần kiểm')
    await expect(page.getByText('C-000150')).toHaveCount(0)

    const goods = panel(page, 'Hàng trong chuyến')
    await expect(goods.getByRole('row').filter({ hasText: L }).getByRole('cell')).toHaveText([`${L}${vnd(520_000)} / kg`, '30 con', '—', '—', '—'])
    await expect(goods.getByRole('row').filter({ hasText: XL }).getByRole('cell')).toHaveText([`${XL}${vnd(680_000)} / kg`, '12 con', '—', '—', '—'])
    // Người nuôi tìm đúng đơn trong danh sách đơn của hộ nuôi, không đọc đơn của khách.
    expect(api.sent('GET', '/api/operators/me/preorders').map((c) => c.query)).toEqual([{ q: orderScheduled.orderNo }])
    expect(api.sent('GET', /^\/api\/preorders\//)).toEqual([])
  })

  test('xuất hàng: cân lần một cho từng dòng, xác nhận rồi mới gửi', async ({ page, api }) => {
    let current = shipment
    api.get(SHIP_API, () => current)
    api.post(`${SHIP_API}/dispatch`, () => (current = { ...shipmentDispatched, arrivedAt: null }))
    await page.goto(SHIP_URL)
    const form = panel(page, 'Cân xuất giao')
    await expect(form.getByRole('heading')).toHaveText('Cân xuất giaoKhách đặt 42 con')
    const submit = form.getByRole('button', { name: 'Xuất hàng' })
    await expect(submit).toBeDisabled()
    await form.getByLabel(`${L} · 30 con`).fill('12,8')
    await expect(submit).toBeDisabled()
    await form.getByLabel(`${XL} · 12 con`).fill('6,3')
    await submit.click()

    const dialog = page.getByRole('dialog', { name: 'Xuất hàng' })
    await expect(dialog.getByText('42 con · 19,1 kg')).toBeVisible()
    await expect(dialog.getByText('Sau khi xuất không sửa được số cân lần một.')).toBeVisible()
    expect(api.writes()).toEqual([])
    await dialog.getByRole('button', { name: 'Xuất hàng' }).click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã xuất hàng.' })).toBeVisible()
    const body: DispatchRequest = {
      lines: [{ lineId: 311, dispatchedCrabs: 30, dispatchedKg: 12.8 }, { lineId: 312, dispatchedCrabs: 12, dispatchedKg: 6.3 }],
      transportCondition: 'Thùng xốp, đá khô',
    }
    expect(api.sent('POST', `${SHIP_API}/dispatch`).map((c) => c.body)).toEqual([body])
    // Chuyến sang đang giao: form xuất hàng nhường chỗ cho nút báo đã tới điểm hẹn.
    await expect(page.locator('.op-heading').getByText('Đang giao')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Đã tới điểm hẹn' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Xuất hàng' })).toHaveCount(0)
    await expect(panel(page, 'Hàng trong chuyến').getByRole('row').filter({ hasText: L }).getByRole('cell').nth(1)).toHaveText('30 con12,8 kg')
  })

  test('đổi điều kiện vận chuyển lúc xuất; máy chủ từ chối thì số cân còn nguyên', async ({ page, api }) => {
    api.post(`${SHIP_API}/dispatch`, () => reply(409, { status: 409, detail: 'Chuyến giao đã được xuất trước đó.' }))
    await page.goto(SHIP_URL)
    const form = panel(page, 'Cân xuất giao')
    await form.getByLabel(`${L} · 30 con`).fill('12,8')
    await form.getByLabel(`${XL} · 12 con`).fill('6,3')
    await more(form, 'Tuỳ chọn thêm').click()
    await expect(form.getByLabel('Điều kiện vận chuyển')).toHaveValue('Thùng xốp, đá khô')
    await form.getByLabel('Điều kiện vận chuyển').fill('Xe lạnh 18 độ')
    await form.getByRole('button', { name: 'Xuất hàng' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xuất hàng' })
    await dialog.getByRole('button', { name: 'Xuất hàng' }).click()
    await expect(dialog.getByText('Chuyến giao đã được xuất trước đó.')).toBeVisible()
    expect((api.sent('POST', `${SHIP_API}/dispatch`)[0].body as DispatchRequest).transportCondition).toBe('Xe lạnh 18 độ')
    await dialog.getByRole('button', { name: 'Đóng' }).last().click()
    await expect(form.getByLabel(`${L} · 30 con`)).toHaveValue('12,8')
  })

  test('chưa tới 12 giờ trước giờ hẹn thì không xuất hàng được', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/delivery-tranches`, tranches.map((t) => (t.trancheId === trancheScheduled.trancheId
      ? { ...t, promisedAt: daysFromNow(6), earliestDispatchAt: daysFromNow(5.5) } : t)))
    await page.goto(SHIP_URL)
    await expect(page.getByText(/Chưa tới giờ xuất hàng/)).toBeVisible()
    const form = panel(page, 'Cân xuất giao')
    await form.getByLabel(`${L} · 30 con`).fill('12,8')
    await form.getByLabel(`${XL} · 12 con`).fill('6,3')
    await expect(form.getByRole('button', { name: 'Xuất hàng' })).toBeDisabled()
  })

  test('đợt chưa được phân bổ con nào thì chưa xuất được', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/delivery-tranches`, tranches.map((t) => (t.trancheId === trancheScheduled.trancheId ? { ...t, lines: t.lines.map((l) => ({ ...l, allocatedCrabs: 0 })) } : t)))
    await page.goto(SHIP_URL)
    await expect(page.getByText('Chưa có cua nào được phân bổ cho đợt này nên chưa xuất được.')).toBeVisible()
    await expect(panel(page, 'Cân xuất giao').getByRole('button', { name: 'Xuất hàng' })).toBeDisabled()
    await expect(panel(page, 'Hàng trong chuyến').getByRole('row').filter({ hasText: L }).getByRole('cell').nth(1)).toHaveText('0 con')
  })

  test('xuất hàng: điền sẵn kg theo cân lúc phân hạng, chặn khi lệch quá mức cho phép', async ({ page, api }) => {
    const ranges = [{ gradedKg: 12.8, minKg: 11.52, maxKg: 14.08, tolerancePct: 10 }, { gradedKg: 6.3, minKg: 5.67, maxKg: 6.93, tolerancePct: 10 }]
    api.get(SHIP_API, () => ({ ...shipment, lines: shipment.lines.map((l, i) => ({ ...l, dispatchWeight: ranges[i] })) }))
    await page.goto(SHIP_URL)
    const form = panel(page, 'Cân xuất giao')
    const submit = form.getByRole('button', { name: 'Xuất hàng' })
    const big = form.getByLabel(`${L} · 30 con`)
    await expect(big).toHaveValue('12,8')
    await expect(form.getByText('Cân lúc phân hạng 12,8 kg · cho phép 11,52 kg – 14,08 kg (±10%)')).toBeVisible()
    await expect(submit).toBeEnabled()
    await big.fill('20')
    await expect(form.getByText('Lệch quá 10% so với cân lúc phân hạng. Hãy cân lại.')).toBeVisible()
    await expect(submit).toBeDisabled()
    await big.fill('14,08')
    await expect(submit).toBeEnabled()
  })

  test('xe chưa tới thì chỉ có nút Đã tới điểm hẹn, bấm xong thì chờ khách nhập số cân', async ({ page, api }) => {
    let current: ShipmentResponse = { ...shipmentDispatched, arrivedAt: null }
    api.get(SHIP_API, () => current)
    api.post(`${SHIP_API}/arrival-photo`, () => (current = shipmentDispatched))
    await page.goto(SHIP_URL)
    await expect(page.locator('.op-heading').getByText('Đang giao')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Chờ khách nhập số cân' })).toHaveCount(0)
    // Chưa chụp ảnh tại điểm hẹn thì chưa báo tới được.
    await expect(page.getByRole('button', { name: 'Đã tới điểm hẹn' })).toBeDisabled()
    await page.locator('input[type=file]').first().setInputFiles({ name: 'toi-noi.png', mimeType: 'image/png', buffer: PNG })
    await page.getByRole('button', { name: 'Đã tới điểm hẹn' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã báo khách ra nhận hàng.' })).toBeVisible()
    await expect(page.locator('.op-heading').getByText('Đã tới điểm hẹn')).toBeVisible()
    // Trại không nhập gì: chỉ chờ số cân của khách.
    await expect(page.getByRole('heading', { name: 'Chờ khách nhập số cân' })).toBeVisible()
    await expect(page.getByRole('main').getByRole('textbox')).toHaveCount(0)
    await expect(page.getByRole('button', { name: 'Đã tới điểm hẹn' })).toHaveCount(0)
    expect(api.sent('POST', `${SHIP_API}/arrival-photo`)).toHaveLength(1)
  })

  const receiptReview = (extra: object = {}, receipt: object = {}) => ({
    stage: 'Receipt', status: 'Pending', submittedAt: '2026-12-05T15:00:00Z', replyAt: null, replyNote: null, shortagePct: null, supportAmount: 0, refundDeposit: 0, dispatch: null,
    receipt: { refuseTranche: false, receipt: { lines: [
      { lineId: 311, receivedCrabs: 30, receivedKg: 12.6, acceptedCrabs: 30, acceptedKg: 12.6 },
      { lineId: 312, receivedCrabs: 12, receivedKg: 6.2, acceptedCrabs: 12, acceptedKg: 6.2 },
    ], rejectedCrabCodes: null, missingCrabCodes: null, discrepancyReason: null }, ...receipt },
    ...extra,
  }) as unknown as NonNullable<ShipmentResponse['reviews']>[number]
  const REPLY = `${SHIP_API}/buyer-receipt/reply`

  test('khách nhập số cân: trại thấy tiền hàng và chỉ bấm một nút Đồng ý', async ({ page, api }) => {
    let current: ShipmentResponse = { ...shipmentDispatched, reviews: [receiptReview()] }
    api.get(SHIP_API, () => current)
    api.post(REPLY, () => (current = held(1 / 48)))
    await page.goto(SHIP_URL)
    await expect(page.getByRole('heading', { name: 'Số cân khách nhập' })).toBeVisible()
    await expect(page.getByRole('row').filter({ hasText: '30 con · 12,8 kg' })).toContainText('30 con · 12,6 kg')
    await expect(page.getByText(/Tiền hàng theo số cân này/)).toContainText(vnd(12.6 * shipmentDispatched.lines[0].pricePerKg + 6.2 * shipmentDispatched.lines[1].pricePerKg))
    await expect(page.getByRole('main').getByRole('textbox')).toHaveCount(0)
    await page.getByRole('button', { name: 'Đồng ý', exact: true }).click()
    await expect(page.locator('.op-heading').getByText('Chờ trả tiền')).toBeVisible()
    expect(api.sent('POST', REPLY).map((c) => c.body)).toEqual([{ agree: true, note: '', submittedAt: '2026-12-05T15:00:00Z' }])
  })

  /** Đã chốt số cân, trại còn giữ cua; hạn trả sau (hoặc trước) chừng này ngày. */
  const held = (dueInDays: number): ShipmentResponse => ({
    ...shipmentReceived, status: 'Dispatched', deliveredAt: null, reviews: [receiptReview({ status: 'Agreed' })],
    acceptance: acceptance({ status: 'Confirmed', customerConfirmedAt: daysFromNow(-0.01), balanceDueAt: daysFromNow(dueInDays) }),
  })

  test('chờ khách trả tiền: chưa giao cua, quá hạn mới hiện chờ thêm và mang về, đủ tiền thì báo giao', async ({ page, api }) => {
    let current = held(1 / 48)
    api.get(SHIP_API, () => current)
    api.post(`${SHIP_API}/handover/wait`, () => (current = held(1 / 48)))
    await page.goto(SHIP_URL)
    await expect(page.getByRole('heading', { name: 'Chờ khách trả tiền, chưa giao cua' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Mang cua về' })).toHaveCount(0)
    await expect(side(page).getByRole('listitem').last()).toHaveText(/Giao cua cho khách/)

    current = held(-0.001)
    await expect(page.getByRole('heading', { name: 'Khách chưa trả tiền' })).toBeVisible({ timeout: 10_000 })
    await page.getByRole('button', { name: 'Chờ khách thêm' }).click()
    await expect(page.getByRole('heading', { name: 'Chờ khách trả tiền, chưa giao cua' })).toBeVisible()
    expect(api.writes()).toEqual([`POST ${SHIP_API}/handover/wait`])

    const paidAt = daysFromNow(0)
    current = { ...held(1 / 48), status: 'Accepted', deliveredAt: paidAt, acceptance: { ...held(1 / 48).acceptance!, balancePaidAt: paidAt } }
    await expect(page.getByText('Đã nhận đủ tiền, giao cua cho khách.')).toBeVisible({ timeout: 10_000 })
  })

  test('khách không trả tiền: mang cua về phải xác nhận, xong thì không còn khoản phải thu', async ({ page, api }) => {
    let current = held(-0.001)
    api.get(SHIP_API, () => current)
    api.post(`${SHIP_API}/handover/take-back`, () => (current = { ...held(-0.001), status: 'Refused', unresolvedCrabCodes: ['CU00000001'], acceptance: { ...held(-0.001).acceptance!, status: 'Refused' } }))
    await page.goto(SHIP_URL)
    await page.getByRole('button', { name: 'Mang cua về' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mang cua về, không giao nữa' })
    await expect(dialog).toContainText('Khách mất cọc')
    expect(api.writes()).toEqual([])
    await dialog.getByRole('button', { name: 'Mang cua về' }).click()
    await expect(page.getByText('Khách không trả tiền khi nhận hàng nên mất cọc. Khi cua về tới trại, bạn xác nhận từng con. Con còn sống mới được bán lại.')).toBeVisible()
    await expect(side(page).getByRole('listitem').last()).toHaveText(/Trại mang cua về/)
    await expect(page.locator('.op-heading').getByText('Khách không trả tiền')).toBeVisible()
    await expect(page.getByText('Khách còn phải trả')).toHaveCount(0)
    expect(api.writes()).toEqual([`POST ${SHIP_API}/handover/take-back`])
  })

  test('trại thấy hạn trả lời; quá hạn thì hệ thống tự chốt theo số khách nhập', async ({ page, api }) => {
    let current: ShipmentResponse = { ...shipmentDispatched, reviews: [receiptReview({ replyDueAt: '2026-12-06T03:00:00Z' })] }
    api.get(SHIP_API, () => current)
    await page.goto(SHIP_URL)
    await expect(page.getByText(/Trả lời trước 10:00.*Quá hạn thì tính là bạn đồng ý với số cân này/)).toBeVisible()
    current = { ...held(1), reviews: [receiptReview({ status: 'Agreed', autoReplied: true })] }
    await page.reload()
    await expect(page.getByText('Hệ thống tự chốt số cân')).toBeVisible()
    await expect(page.getByText(/Tự chốt vì trại quá hạn trả lời/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Đồng ý', exact: true })).toHaveCount(0)
  })

  test('trại không đồng ý: phải ghi lý do, chọn cân lại hoặc huỷ chuyến hoàn cọc', async ({ page, api }) => {
    api.get(SHIP_API, { ...shipmentDispatched, reviews: [receiptReview()] })
    api.post(REPLY, { ...shipmentDispatched, reviews: [receiptReview({ status: 'Disputed' })] })
    await page.goto(SHIP_URL)
    await page.getByRole('button', { name: 'Không đồng ý' }).click()
    const again = page.getByRole('button', { name: 'Yêu cầu cân lại' })
    const cancel = page.getByRole('button', { name: 'Huỷ chuyến, hoàn cọc' })
    await expect(again).toBeDisabled()
    await expect(cancel).toBeDisabled()
    await page.getByLabel('Vì sao bạn không đồng ý').fill('Hai bên không thống nhất')
    await expect(again).toBeEnabled()
    await cancel.click()
    await expect.poll(() => api.sent('POST', REPLY).map((c) => c.body)).toEqual([{ agree: false, cancel: true, note: 'Hai bên không thống nhất', submittedAt: '2026-12-05T15:00:00Z' }])
  })

  test('khách trả cả chuyến vì lỗi của trại: trại thấy lý do và biết sẽ hoàn cọc', async ({ page, api }) => {
    const base = receiptReview().receipt!
    api.get(SHIP_API, { ...shipmentDispatched, reviews: [receiptReview({ shortagePct: 100 }, { refuseTranche: true, receipt: { ...base.receipt, discrepancyReason: 'Cua chết: 9 trong 12 con đã chết' } })] })
    await page.goto(SHIP_URL)
    await expect(page.getByRole('heading', { name: 'Khách trả cả chuyến' })).toBeVisible()
    await expect(page.getByText('Lý do của khách: Cua chết: 9 trong 12 con đã chết')).toBeVisible()
    await expect(page.getByText(/lượng cam kết/)).toHaveCount(0)
    await expect(page.getByText(/tiền cọc của đợt được hoàn cho khách/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Đồng ý, nhận cua về' })).toBeEnabled()
    await page.getByRole('button', { name: 'Không đồng ý' }).click()
    await expect(page.getByRole('button', { name: 'Yêu cầu kiểm lại' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Huỷ chuyến, hoàn cọc' })).toHaveCount(0)
  })

  test('khách đã xác nhận nghiệm thu: không còn form, hiện tiền còn phải thu và hạn đổi trả', async ({ page, api }) => {
    const accepted: ShipmentResponse = {
      ...shipmentReceived, status: 'Accepted', deliveredAt: daysFromNow(-0.1), returnWindowEndsAt: daysFromNow(0.9),
      acceptance: acceptance({ status: 'Confirmed', customerConfirmedAt: daysFromNow(-0.1), balanceDueAt: daysFromNow(-0.01) }),
      balance: { paymentRequestId: 91, referenceCode: 'CSB0031', amount: 10_768_000 - orderScheduled.depositAmount, qrContent: '000201', expiresAt: daysFromNow(2), accountNo: '9704000031', status: 'Pending' },
    }
    api.get(SHIP_API, accepted)
    await page.goto(SHIP_URL)
    await expect(page.locator('.op-heading').getByText('Đã nghiệm thu')).toBeVisible()
    const goods = panel(page, 'Hàng trong chuyến')
    await expect(goods.getByText('Khách đã xác nhận')).toBeVisible()
    await expect(goods.locator('dl.op-dl')).toContainText(`Khách còn phải trả${vnd(10_768_000 - orderScheduled.depositAmount)}Chờ chuyển khoản`)
    // Hạn thu phần còn lại đã qua thì bước cuối báo quá hạn.
    await expect(side(page).getByRole('listitem').nth(4)).toHaveText(/Khách trả phần còn lại.*quá hạn \d+ (phút|giờ)/)
    await expect(side(page)).toContainText('Hạn đổi trả')
    await expect(page.getByRole('heading', { name: 'Xuất hàng' })).toHaveCount(0)
    await expect(page.getByRole('heading', { name: /Nhận hàng|Ghi lại cân lần hai/ })).toHaveCount(0)
    expect(api.writes()).toEqual([])
  })

  test('người mua quá hạn trả: trại thấy còn nợ bao nhiêu và họ còn trả được không', async ({ page, api }) => {
    const debt = 10_768_000 - orderScheduled.depositAmount
    const trip = (debtPayable: boolean): ShipmentResponse => ({
      ...shipmentReceived, status: 'Accepted',
      acceptance: acceptance({ status: 'Confirmed', customerConfirmedAt: daysFromNow(-2), balanceDueAt: daysFromNow(-1), debtPayable }),
    })
    const order = { ...orderScheduled, status: 'Forfeited', cancelReason: 'Quá hạn trả phần còn lại', unpaidDebt: debt }
    api.get('/api/operators/me/preorders', operatorOrderListReply([order]))
    api.get(`/api/preorders/${order.orderNo}`, order)
    api.get(SHIP_API, trip(true))
    await page.goto(SHIP_URL)
    const note = page.locator('.op-note').filter({ hasText: 'là nợ của người mua' })
    await expect(note).toContainText(vnd(debt))
    await expect(note).toContainText('Họ trả được trên trang đơn của mình tới khi Lô công bố quyết toán.')
    api.get(SHIP_API, trip(false))
    await page.reload()
    await expect(note).toContainText('Lô đã công bố quyết toán nên web không thu khoản này nữa.')
    // Người mua trả xong: hết ghi nợ, số tiền là khoản đã trả.
    api.get(SHIP_API, { ...trip(true), acceptance: { ...trip(true).acceptance!, balancePaidAt: daysFromNow(0), debtPayable: null } })
    await page.reload()
    await expect(page.locator('dl.op-dl').filter({ hasText: 'Khách đã trả thêm' })).toContainText(vnd(debt))
    await expect(note).toHaveCount(0)
  })

  test('khách từ chối nhận: báo mất cọc và phải xác nhận cua về trại', async ({ page, api }) => {
    let done = false
    api.get(SHIP_API, () => ({ ...shipmentReceived, status: 'Refused', buyerForfeited: true, unresolvedCrabCodes: done ? [] : ['CU00000001', 'CU00000002'], acceptance: acceptance({ status: 'Refused', acceptedCrabs: 0, acceptedKg: 0, goodsValue: null, depositApplied: null, balanceDue: null }) }))
    await page.goto(SHIP_URL)
    await expect(page.getByText('Khách từ chối nhận nên mất cọc. Khi cua về tới trại, bạn xác nhận từng con. Con còn sống mới được bán lại.')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Xác nhận 2 con đã về trại' })).toBeVisible()
    // Báo chết hoặc mất phải có ảnh.
    await page.getByText('Chết hoặc mất khi vận chuyển').first().click()
    await page.getByLabel('Chuyện gì đã xảy ra').fill('Chết trên xe')
    await expect(page.getByRole('button', { name: /Lưu đối soát/ })).toBeDisabled()
    await page.locator('input[type=file]').first().setInputFiles({ name: 'cua-chet.png', mimeType: 'image/png', buffer: PNG })
    await expect(page.getByRole('button', { name: /Lưu đối soát/ })).toBeEnabled()
    await expect(page.locator('.op-heading').getByText('Khách từ chối nhận')).toBeVisible()
    await expect(side(page).getByRole('listitem').nth(3)).toHaveText(/Khách từ chối nhận/)
    await expect(page.getByRole('heading', { name: /Nhận hàng|Ghi lại cân lần hai/ })).toHaveCount(0)
    // Xác nhận xong thì không nhắc việc nữa.
    done = true
    await page.reload()
    await expect(page.getByText('Bạn đã xác nhận xong từng con. Con còn sống đã được đưa về tồn để bán lại.')).toBeVisible()
    await expect(page.getByText('Khi cua về tới trại')).toHaveCount(0)
  })

  test('mã chuyến không có thì báo lỗi của máy chủ', async ({ page, api }) => {
    api.get('/api/shipments/SH-0000-0000', () => reply(404, { status: 404, detail: 'Không tìm thấy chuyến giao.' }))
    await page.goto('/operator/deliveries/SH-0000-0000')
    await expect(page.getByRole('alert').filter({ hasText: 'Không tải được dữ liệu' })).toContainText('Không tìm thấy chuyến giao.')
    expect(api.sent('GET', '/api/operators/me/preorders')).toEqual([])
  })
})
