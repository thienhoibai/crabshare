/* Lịch QC thăm trại giữa vụ ở ba phía: Admin (/admin/qc-schedule và tab Kiểm phẩm của Lô), QC (/qc/site-visits) và chủ hộ (Lô của tôi). */
import type { Locator } from '@playwright/test'
import type { AdminVisitActionRequest, AdminVisitResponse, QcTaskResponse, SiteVisitDecisionRequest, SiteVisitReportResponse } from '../src/shared/api/api.gen'
import { formatDateTime } from '../src/shared/lib/format'
import { dateFromNow, daysFromNow, expect, expectFlatDialog, photo, reply, signIn, test } from './support/app'
import { fundingDetail, mockAdmin } from './support/admin'
import { ME, batchVisit, mockQc, taskVisit, valueOf, vnDate } from './support/qc'
import {
  acceptedTask, bell, early, farmVisit, gradingItem, item, mockQcSchedule, namedQcs, noSlot, poItem, poNeedsQc, schedule, slot, totals, urgent, visitItem, visitOf, visitTask, vnTime,
} from './support/qcSchedule'
import { CODE, batchOf, mockOperator } from './support/operator'

const LIST = '/api/admin/qc-schedule'
const visitApi = (code: string) => `/api/admin/batches/${code}/mid-cycle-visit`
const incident = (main: Locator, code: string) => main.getByRole('region', { name: 'Cần xử lý' }).getByRole('listitem').filter({ hasText: code })

test.describe('Admin · Lịch QC', () => {
  test.beforeEach(async ({ page, api }) => {
    mockAdmin(api)
    mockQcSchedule(api)
    await signIn(page, 'PlatformAdmin')
  })

  test('mở ra là lịch hôm nay; "Cần xử lý" gom việc khẩn, cảnh báo sớm và đơn mua thiếu QC, tách riêng việc chưa có khung giờ', async ({ page, api }) => {
    await page.goto('/admin/qc-schedule')
    const main = page.getByRole('main')
    await expect(main.getByRole('heading', { name: 'Lịch QC', level: 1 })).toBeVisible()
    await expect(main.getByRole('navigation', { name: 'Chất lượng và thiết bị' }).getByRole('link', { name: /Lịch QC/ })).toHaveAttribute('aria-current', 'page')
    expect(api.sent('GET', LIST).some((c) => c.query.from === dateFromNow(0) && c.query.to === dateFromNow(0))).toBe(true)

    // Khẩn đứng trước, kèm mã Lô, trại, mốc thăm và nút làm được ngay.
    const box = main.getByRole('region', { name: 'Cần xử lý' })
    await expect(box.getByRole('heading', { name: /Cần xử lý · 3/ })).toBeVisible()
    await expect(box.getByRole('listitem').first()).toContainText(urgent.batchCode)
    await expect(incident(main, urgent.batchCode)).toContainText('Khẩn')
    await expect(incident(main, urgent.batchCode)).toContainText('Trại Chà Là')
    await expect(incident(main, urgent.batchCode)).toContainText(`Mốc thăm trại ${formatDateTime(urgent.eligibleAt)}`)
    await expect(incident(main, urgent.batchCode).getByRole('button')).toHaveText(['Bố trí QC', 'Tìm lại'])
    await expect(incident(main, early.batchCode)).toContainText('Cảnh báo sớm')
    await expect(incident(main, early.batchCode)).toContainText('Hồ Văn Tính')
    await expect(incident(main, early.batchCode)).toContainText('Hạn trả lời')
    // Đơn mua giữ thao tác riêng ở trang Lô.
    await expect(incident(main, poNeedsQc.batchCode).getByRole('link', { name: 'Mở Lô' })).toHaveAttribute('href', `/admin/batches/${poNeedsQc.batchCode}?tab=qc`)
    await expect(incident(main, poNeedsQc.batchCode).getByRole('button')).toHaveCount(0)
    await box.locator('summary', { hasText: 'Chưa có khung giờ' }).click()
    await expect(box.getByText(noSlot.message)).toBeVisible()

    // Bảng của ngày đang xem.
    const visit = main.getByRole('row').filter({ hasText: visitItem.batchCode })
    await expect(visit).toContainText('10:00–12:00')
    await expect(visit).toContainText('Trại HTX Rạch Gốc')
    await expect(visit).toContainText('Thăm trại giữa vụ')
    await expect(visit).toContainText('Lý Thu Ngân')
    await expect(visit).toContainText('Đã nhận lịch')
    const po = main.getByRole('row').filter({ hasText: poItem.batchCode })
    await expect(po).toContainText('Kiểm đầu vào')
    await expect(po).toContainText('Giao bù')
    await expect(po).toContainText('PO-2611-T2-01')
    await expect(po).toContainText('Chờ xác nhận')
    await expect(valueOf(main, 'Chờ xác nhận')).toHaveText('1')
    await expect(valueOf(main, 'Tổng số việc')).toHaveText('2')
    expect(api.writes()).toEqual([])
  })

  test('đổi ngày, tuần và lọc theo Lô, QC, trại, loại việc, tình trạng đều hỏi lại máy chủ; bộ lọc nằm trên địa chỉ trang', async ({ page, api }) => {
    await page.goto('/admin/qc-schedule')
    const main = page.getByRole('main')
    const last = () => api.sent('GET', LIST).filter((c) => c.query.from).at(-1)!.query
    await expect(main.getByRole('row').filter({ hasText: visitItem.batchCode })).toBeVisible()

    await main.getByRole('button', { name: 'Ngày sau' }).click()
    await expect.poll(() => last()).toMatchObject({ from: dateFromNow(1), to: dateFromNow(1) })
    await main.getByRole('tab', { name: 'Tuần', exact: true }).click()
    await expect.poll(() => Date.parse(last().to) - Date.parse(last().from)).toBe(6 * 86_400_000)
    expect(new Date(`${last().from}T00:00:00Z`).getUTCDay()).toBe(1)
    await main.getByRole('button', { name: 'Hôm nay' }).click()

    for (const [name, value] of [['Nhân viên QC', '202'], ['Loại việc', 'IncomingInspection'], ['Tình trạng', 'Pending']]) {
      await main.getByLabel(name).selectOption(value)
      await expect(main.getByLabel(name)).toHaveValue(value)
    }
    await main.getByLabel('Tên Lô').fill(' CS-2611 ')
    await main.getByLabel('Tên trại').fill('Tư Bền')
    await main.getByLabel('Tên trại').press('Enter')
    await expect.poll(() => last()).toMatchObject({ qcUserId: '202', kind: 'IncomingInspection', state: 'Pending', batch: 'CS-2611', site: 'Tư Bền' })
    await expect(page).toHaveURL(/batch=CS-2611/)
    await main.getByRole('button', { name: 'Bỏ lọc' }).click()
    await expect(page).not.toHaveURL(/batch=|site=|qc=\d|kind=|state=/)
    await expect(main.getByLabel('Tên Lô')).toHaveValue('')
  })

  test('mở từ thông báo của một Lô: xem khoảng rộng quanh hôm nay và đưa sự việc của Lô đó lên đầu, gọi Lô bằng tên', async ({ page, api }) => {
    api.get('/api/batches/names', [{ code: early.batchCode, title: 'Cua gạch Rạch Gốc đợt 4' }])
    await page.goto(`/admin/qc-schedule?batch=${early.batchCode}`)
    const main = page.getByRole('main')
    await expect(main.getByRole('region', { name: 'Cần xử lý' }).getByRole('listitem').first()).toContainText('Lô Cua gạch Rạch Gốc đợt 4')
    await expect(main.getByLabel('Tên Lô')).toHaveValue('Cua gạch Rạch Gốc đợt 4')
    await expect(main.getByText(early.batchCode)).toHaveCount(0)
    const query = api.sent('GET', LIST).find((c) => c.query.batch)!.query
    expect(query.batch).toBe(early.batchCode)
    expect(query.from < dateFromNow(-20) && query.to > dateFromNow(20)).toBe(true)
  })

  test('bố trí QC: chọn ngày, khung còn chỗ; khung quá hạn tìm phải có lý do; gửi đúng phiên bản đang xem', async ({ page, api }) => {
    let done = false
    api.get(LIST, () => schedule(done ? { attention: [early, poNeedsQc] } : {}))
    api.post(`${visitApi(urgent.batchCode)}/actions`, () => { done = true; return visitOf(urgent.batchCode, { state: 'Open', version: 5, allowedActions: ['Reschedule', 'Revoke'] }) })
    await page.goto('/admin/qc-schedule')
    const main = page.getByRole('main')
    await incident(main, urgent.batchCode).getByRole('button', { name: 'Bố trí QC' }).click()

    const dialog = page.getByRole('dialog', { name: 'Bố trí QC thăm trại' })
    await expectFlatDialog(page, dialog)
    await expect(dialog).toContainText(urgent.batchCode)
    await expect(dialog).toContainText('Không còn QC phù hợp trong các khung giờ còn lại.')
    await expect(dialog).toContainText('bốc ngẫu nhiên')
    await expect(dialog.getByRole('radio', { name: /06:00–08:00/ })).toBeDisabled()
    await expect(dialog).toContainText('Không còn QC trống lịch')
    const send = dialog.getByRole('button', { name: 'Bố trí', exact: true })
    await expect(send).toBeDisabled()
    await dialog.getByText('08:00–10:00', { exact: true }).click()
    await expect(send).toBeEnabled()
    await dialog.getByText('14:00–16:00', { exact: true }).click()
    await expect(send).toBeDisabled()
    await dialog.getByLabel(/^Lý do/).fill(' Trại chỉ đón được buổi chiều ')
    await send.click()

    await expect(dialog).toHaveCount(0)
    await expect(page.getByRole('status').filter({ hasText: urgent.batchCode })).toBeVisible()
    const body: AdminVisitActionRequest = { action: 'Arrange', version: 4, scheduledDate: dateFromNow(0), scheduledSlotCode: 'S14_16', reason: 'Trại chỉ đón được buổi chiều' }
    expect(api.sent('POST', `${visitApi(urgent.batchCode)}/actions`).map((c) => c.body)).toEqual([body])
    await expect(incident(main, urgent.batchCode)).toHaveCount(0)
  })

  test('lịch vừa bị người khác đổi: tải lại phiên bản mới, giữ nguyên những gì Admin đã nhập', async ({ page, api }) => {
    let version = 4
    api.get(visitApi(early.batchCode), () => visitOf(early.batchCode, { state: 'Open', reason: null, reasonText: null, version, allowedActions: ['Reschedule', 'Revoke'], current: item({ assignmentId: 911, batchCode: early.batchCode, state: 'Pending', responseStatus: 'Pending', qcName: 'Hồ Văn Tính' }) }))
    api.post(`${visitApi(early.batchCode)}/actions`, ({ body }) => {
      if ((body as AdminVisitActionRequest).version === 5) return visitOf(early.batchCode, { version: 6 })
      version = 5
      return reply(409, { status: 409, code: 'qc.schedule_changed', detail: 'Lịch vừa thay đổi. Tải lại để xem tình trạng mới nhất rồi thao tác lại.' })
    })
    await page.goto('/admin/qc-schedule')
    await incident(page.getByRole('main'), early.batchCode).getByRole('button', { name: 'Đổi lịch' }).click()
    const dialog = page.getByRole('dialog', { name: 'Đổi lịch thăm trại' })
    await expect(dialog).toContainText('Hồ Văn Tính')
    await dialog.getByText('08:00–10:00', { exact: true }).click()
    await expect(dialog.getByRole('button', { name: 'Đổi lịch' })).toBeDisabled()
    await dialog.getByLabel(/^Lý do/).fill('Chủ hộ xin dời')
    await dialog.getByRole('button', { name: 'Đổi lịch' }).click()

    await expect(dialog).toContainText('Lịch vừa thay đổi')
    await expect(dialog.getByRole('radio', { name: /08:00–10:00/ })).toBeChecked()
    await expect(dialog.getByLabel(/^Lý do/)).toHaveValue('Chủ hộ xin dời')
    await expect(dialog.getByRole('button', { name: 'Đổi lịch' })).toBeEnabled()
    await dialog.getByRole('button', { name: 'Đổi lịch' }).click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `${visitApi(early.batchCode)}/actions`).map((c) => (c.body as AdminVisitActionRequest).version)).toEqual([4, 5])
  })

  test('khung hết QC tự bốc được: Admin chọn đích danh QC tỉnh khác, bắt buộc lý do; người trùng lịch bị khoá', async ({ page, api }) => {
    api.get(`${visitApi(urgent.batchCode)}/slots`, [
      slot('S08_10', '08:00–10:00', { available: false, reason: 'Trước mốc giữa vụ', responseDueAt: null }),
      slot('S10_12', '10:00–12:00', { available: false, reason: 'Hết QC trống lịch tại địa bàn này', qcs: namedQcs }),
    ])
    api.post(`${visitApi(urgent.batchCode)}/actions`, visitOf(urgent.batchCode, { state: 'Open', version: 5, allowedActions: ['Reschedule', 'Revoke'] }))
    await page.goto('/admin/qc-schedule')
    await incident(page.getByRole('main'), urgent.batchCode).getByRole('button', { name: 'Bố trí QC' }).click()
    const dialog = page.getByRole('dialog', { name: 'Bố trí QC thăm trại' })
    const picker = dialog.getByLabel('QC thăm trại')
    const send = dialog.getByRole('button', { name: 'Bố trí', exact: true })
    await expect(dialog.getByRole('radio', { name: /08:00–10:00/ })).toBeDisabled()
    await expect(picker).toHaveCount(0)

    await dialog.getByText('10:00–12:00', { exact: true }).click()
    await expect(picker.getByRole('option')).toHaveText(['Chọn một QC', 'Hồ Văn Tính · ngoài địa bàn', 'Lý Thu Ngân · Đã có lịch khung này'])
    await expect(picker.getByRole('option', { name: /Lý Thu Ngân/ })).toHaveAttribute('disabled')
    await dialog.getByLabel(/^Lý do/).fill(' Đã gọi, đồng ý đi ')
    await expect(send).toBeDisabled()
    await picker.selectOption('202')
    await expect(dialog).toContainText('Lời mời gửi riêng cho Hồ Văn Tính')
    await expect(dialog).not.toContainText('bốc ngẫu nhiên')
    await expectFlatDialog(page, dialog)
    await dialog.getByLabel(/^Lý do/).fill('')
    await expect(send).toBeDisabled()
    await dialog.getByLabel(/^Lý do/).fill(' Đã gọi, đồng ý đi ')
    await send.click()

    await expect(dialog).toHaveCount(0)
    const body: AdminVisitActionRequest = { action: 'Arrange', version: 4, scheduledDate: dateFromNow(0), scheduledSlotCode: 'S10_12', qcUserId: 202, reason: 'Đã gọi, đồng ý đi' }
    expect(api.sent('POST', `${visitApi(urgent.batchCode)}/actions`).map((c) => c.body)).toEqual([body])
  })

  test('khung còn QC thì mặc định vẫn bốc ngẫu nhiên; lịch vừa đổi thì giữ người đã chọn; lịch đang chạy bình thường không có ô chọn QC', async ({ page, api }) => {
    let version = 4
    api.get(visitApi(urgent.batchCode), () => visitOf(urgent.batchCode, { version }))
    const busyAfternoon = namedQcs.map((q) => ({ ...q, available: false, reason: 'Đã có lịch khung này' }))
    api.get(`${visitApi(urgent.batchCode)}/slots`, [slot('S10_12', '10:00–12:00', { qcs: namedQcs }), slot('S14_16', '14:00–16:00', { qcs: busyAfternoon })])
    api.post(`${visitApi(urgent.batchCode)}/actions`, ({ body }) => {
      if ((body as AdminVisitActionRequest).version === 5) return visitOf(urgent.batchCode, { version: 6 })
      version = 5
      return reply(409, { status: 409, code: 'qc.schedule_changed', detail: 'Lịch vừa thay đổi. Tải lại để xem tình trạng mới nhất rồi thao tác lại.' })
    })
    await page.goto('/admin/qc-schedule')
    const main = page.getByRole('main')
    await incident(main, urgent.batchCode).getByRole('button', { name: 'Bố trí QC' }).click()
    let dialog = page.getByRole('dialog', { name: 'Bố trí QC thăm trại' })
    await dialog.getByText('10:00–12:00', { exact: true }).click()
    const picker = dialog.getByLabel('QC thăm trại')
    const send = dialog.getByRole('button', { name: 'Bố trí', exact: true })
    await expect(picker.getByRole('option').first()).toHaveText('Hệ thống bốc ngẫu nhiên')
    await expect(picker).toHaveValue('')
    await expect(send).toBeEnabled()
    await picker.selectOption('202')
    await dialog.getByLabel(/^Lý do/).fill('Người gần trại nhất')
    // Đổi sang khung người đó kín lịch: vẫn giữ người đã chọn và chặn gửi, không tự quay về bốc ngẫu nhiên.
    await dialog.getByText('14:00–16:00', { exact: true }).click()
    await expect(picker).toHaveValue('202')
    await expect(dialog).toContainText('Người này không nhận được khung đang chọn.')
    await expect(send).toBeDisabled()
    await dialog.getByText('10:00–12:00', { exact: true }).click()
    await send.click()
    await expect(dialog).toContainText('Lịch vừa thay đổi')
    await expect(picker).toHaveValue('202')
    await expect(send).toBeEnabled()
    await send.click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `${visitApi(urgent.batchCode)}/actions`).map((c) => c.body as AdminVisitActionRequest).map((b) => [b.version, b.qcUserId])).toEqual([[4, 202], [5, 202]])

    api.get(visitApi(early.batchCode), visitOf(early.batchCode, { state: 'Open', reason: null, reasonText: null, allowedActions: ['Reschedule', 'Revoke'], current: item({ assignmentId: 911, batchCode: early.batchCode, state: 'Pending', responseStatus: 'Pending' }) }))
    await incident(main, early.batchCode).getByRole('button', { name: 'Đổi lịch' }).click()
    dialog = page.getByRole('dialog', { name: 'Đổi lịch thăm trại' })
    await dialog.getByText('14:00–16:00', { exact: true }).click()
    await expect(dialog.getByLabel(/^Lý do/)).toBeVisible()
    await expect(dialog.getByLabel('QC thăm trại')).toHaveCount(0)
  })

  test('thao tác không còn hợp lệ sau khi tải lại thì nói rõ và không cho gửi', async ({ page, api }) => {
    api.get(visitApi(urgent.batchCode), visitOf(urgent.batchCode, { state: 'Open', allowedActions: ['Reschedule', 'Revoke'] }))
    await page.goto('/admin/qc-schedule')
    await incident(page.getByRole('main'), urgent.batchCode).getByRole('button', { name: 'Tìm lại' }).click()
    const dialog = page.getByRole('dialog', { name: 'Tìm lại QC' })
    await expect(dialog).toContainText('Tình trạng lịch đã khác')
    await expect(dialog.getByRole('button', { name: 'Tìm lại' })).toBeDisabled()
    expect(api.writes()).toEqual([])
  })

  test('chi tiết một việc: lịch sử các lượt mời, lý do, nút vào Lô; thông báo chưa đọc đếm riêng và đọc xong không đóng việc', async ({ page, api }) => {
    const declined = item({ assignmentId: 900, state: 'Ended', status: 'Reassigned', responseStatus: 'Declined', qcName: 'Hồ Văn Tính', reason: 'Bận việc nhà' })
    api.get(`${LIST}/${visitItem.assignmentId}`, {
      item: visitItem, history: [declined, visitItem],
      visit: visitOf(visitItem.batchCode, { state: 'Open', reason: null, reasonText: null, current: visitItem, history: [declined, visitItem], alerts: [], allowedActions: ['Reschedule', 'Revoke'] }),
    })
    let read = false
    api.get('/api/me/inbox/pulse', () => ({ latestId: 71, unread: read ? 0 : 2 }))
    api.get('/api/me/inbox', () => bell(read))
    api.post('/api/me/inbox/read', () => { read = true; return reply(204) })
    await page.goto('/admin/qc-schedule')
    await page.getByRole('dialog').getByRole('button', { name: 'Để sau' }).click()
    const main = page.getByRole('main')
    await main.getByRole('row').filter({ hasText: visitItem.batchCode }).getByRole('button', { name: 'Chi tiết' }).click()
    const dialog = page.getByRole('dialog', { name: `Thăm trại giữa vụ · Lô ${visitItem.batchCode}` })
    await expect(valueOf(dialog, 'QC')).toHaveText('Lý Thu Ngân')
    await expect(dialog.getByRole('row').filter({ hasText: 'Hồ Văn Tính' })).toContainText('Đã từ chối')
    await expect(dialog.getByRole('row').filter({ hasText: 'Hồ Văn Tính' })).toContainText('Bận việc nhà')
    await expect(dialog.getByRole('link', { name: 'Mở Lô' })).toHaveAttribute('href', `/admin/batches/${visitItem.batchCode}?tab=qc`)
    await expect(dialog.getByRole('button', { name: 'Thu hồi' })).toBeVisible()
    await dialog.getByRole('button', { name: 'Đóng' }).last().click()

    // Thông báo lịch QC nằm trong chuông chung; đọc hết không làm giảm số việc cần xử lý.
    await page.getByRole('button', { name: 'Thông báo, 2 chưa đọc' }).click()
    const inbox = page.getByRole('dialog', { name: 'Thông báo' })
    await expect(inbox.getByRole('button', { name: /Lô CS-2611-P7/ })).toContainText('chưa có QC xác nhận')
    await inbox.getByRole('button', { name: 'Đánh dấu đã đọc hết' }).click()
    await expect(page.getByRole('button', { name: 'Thông báo', exact: true })).toBeVisible()
    await inbox.getByRole('button', { name: /Lô CS-2611-P7/ }).click()
    await expect(page).toHaveURL(/\/admin\/qc-schedule\?batch=CS-2611-P7/)
    await expect(main.getByRole('heading', { name: /Cần xử lý · 3/ })).toBeVisible()
  })

  test('phân hạng chưa có giờ hiện "Chưa có khung giờ", không coi điểm danh là nhận lịch; tự phân đang tắt thì nói rõ', async ({ page, api }) => {
    api.get(LIST, schedule({ autoAssignOn: false, items: [gradingItem], totals: totals({ total: 1, pending: 0, accepted: 0, inProgress: 1 }), attention: [], total: 1 }))
    await page.goto('/admin/qc-schedule')
    const main = page.getByRole('main')
    const row = main.getByRole('row').filter({ hasText: gradingItem.batchCode })
    await expect(row).toContainText('Chưa có khung giờ')
    await expect(row).toContainText('Đang kiểm')
    await expect(row).not.toContainText('Đã nhận lịch')
    await expect(main.getByText(/Tự động phân QC đang tắt/)).toBeVisible()
    await expect(main.getByText('Không có việc nào cần xử lý')).toBeVisible()
  })

  test('trang Cảnh báo dẫn tới các việc lịch QC đang chờ', async ({ page }) => {
    await page.goto('/admin/alerts')
    await expect(page.getByRole('main').getByRole('link', { name: /3 việc lịch QC cần xử lý/ })).toHaveAttribute('href', '/admin/qc-schedule')
  })

  test('tab Kiểm phẩm của Lô có lịch thăm trại ngay cả khi chưa có biên bản, kèm thao tác và đường dẫn hai chiều', async ({ page, api }) => {
    const code = fundingDetail.batch.batchCode
    const detail = { ...fundingDetail, batch: { ...fundingDetail.batch, status: 'InProduction', batchMode: 'P' } }
    api.get(`/api/admin/batches/${code}`, detail)
    api.get(`/api/batches/${code}/grading`, {
      batchCode: code, batchStatus: 'InProduction', crabType: 'RoeCrab', ruleSetVersion: 1, received: 0, notMeasured: 0, draft: 0, hold: 0, approved: 0, rejected: 0,
      substandard: 0, bySpec: [], assignedQcUserId: null, qcStage: 'Unassigned', qcArrivedAt: null,
    })
    api.get(`/api/batches/${code}/site-visits`, [])
    api.get(`/api/batches/${code}/procurement-orders`, [])
    let visit: AdminVisitResponse = visitOf(code, {
      state: 'Open', reason: null, reasonText: null, alerts: [], current: item({ assignmentId: 920, batchCode: code, state: 'Accepted' }), allowedActions: ['Reschedule', 'Revoke'],
    })
    api.get(visitApi(code), () => visit)
    api.post(`${visitApi(code)}/actions`, () => {
      visit = visitOf(code, { reason: 'Revoked', reasonText: 'Admin đã thu hồi lịch trước, chờ bố trí lại.', alerts: [], allowedActions: ['Arrange', 'Retry'] })
      return visit
    })
    await page.goto(`/admin/batches/${code}?tab=qc`)
    const panel = page.getByRole('region', { name: 'Thăm trại giữa vụ' })
    await expect(panel).toContainText('Đã nhận lịch')
    await expect(valueOf(panel, 'QC')).toHaveText('Lý Thu Ngân')
    await expect(valueOf(panel, 'Lịch hẹn')).toContainText('10:00–12:00')
    await expect(panel).toContainText('Chưa có biên bản thăm trại')
    await expect(panel.getByRole('link', { name: 'Xem lịch QC' })).toHaveAttribute('href', `/admin/qc-schedule?batch=${code}`)
    await expect(page.getByRole('button', { name: 'Phân công thăm trại' })).toHaveCount(0)

    await panel.getByRole('button', { name: 'Thu hồi' }).click()
    const dialog = page.getByRole('dialog', { name: 'Thu hồi lịch thăm trại' })
    await expect(dialog).toContainText('Lý Thu Ngân')
    await expect(dialog).toContainText('không tự mời lại')
    await expect(dialog.getByRole('button', { name: 'Thu hồi' })).toBeDisabled()
    await dialog.getByLabel(/^Lý do/).fill('QC báo ốm')
    await dialog.getByRole('button', { name: 'Thu hồi' }).click()
    await expect(panel).toContainText('Cần bố trí')
    await expect(panel).toContainText('Admin đã thu hồi lịch trước, chờ bố trí lại.')
    expect(api.sent('POST', `${visitApi(code)}/actions`).map((c) => c.body)).toEqual([{ action: 'Revoke', version: 4, reason: 'QC báo ốm' }])
  })
})

test.describe('QC · lịch thăm trại', () => {
  const RESPONSE = `/api/qc/site-visits/${taskVisit.assignmentId}/response`
  const REPORT = `/api/qc/site-visits/${taskVisit.assignmentId}/report`
  test.use({ geolocation: { latitude: 8.6012, longitude: 104.9573, accuracy: 12 }, permissions: ['geolocation'] })

  test.beforeEach(async ({ page, api }) => {
    mockQc(api)
    await signIn(page, 'QcInspector')
  })

  const decided = (task: QcTaskResponse, responseStatus: string) => ({
    assignmentId: task.assignmentId, batchCode: task.batchCode, status: 'Assigned', responseStatus, respondedAt: new Date().toISOString(),
    scheduledDate: task.scheduledDate!, scheduledSlotCode: task.scheduledSlotCode!, scheduledSlotLabel: task.scheduledSlotLabel!, scheduleVersion: task.scheduleVersion!,
  })

  test('nhận lịch: thấy ngày, khung, trại, hạn trả lời; nhận xong thấy giờ được lập biên bản', async ({ page, api }) => {
    let task = visitTask()
    api.get('/api/qc/tasks', () => [task])
    api.post(RESPONSE, () => { task = acceptedTask(); return decided(task, 'Accepted') })
    await page.goto('/qc/site-visits')
    const main = page.getByRole('main')
    const card = main.getByRole('article').filter({ hasText: batchVisit.title })
    await expect(card).toContainText(vnDate(vnTime(1, '08:00')))
    await expect(card).toContainText('08:00–10:00')
    await expect(card).toContainText('Trại HTX Rạch Gốc')
    await expect(card).toContainText('Hạn trả lời')
    await expect(card.getByRole('link', { name: 'Lập biên bản' })).toHaveCount(0)
    await card.getByRole('button', { name: 'Nhận lịch' }).click()

    await expect(card).toContainText('Đã nhận lịch')
    await expect(card).toContainText('Lập được biên bản từ 08:00 ngày mai.')
    await expect(card).toContainText('Nếu có sự cố, liên hệ Admin để điều phối.')
    await expect(card.getByRole('button', { name: 'Báo bận' })).toHaveCount(0)
    const body: SiteVisitDecisionRequest = { decision: 'Accept', scheduleVersion: 3 }
    expect(api.sent('POST', RESPONSE).map((c) => c.body)).toEqual([body])
  })

  test('chỉ có một lô trong ngày: không hiện nút Từ chối', async ({ page, api }) => {
    api.get('/api/qc/tasks', [visitTask({ canDecline: false })])
    await page.goto('/qc/site-visits')
    const card = page.getByRole('main').getByRole('article').filter({ hasText: batchVisit.title })
    await expect(card.getByRole('button', { name: 'Nhận lịch' })).toBeVisible()
    await expect(card.getByRole('button', { name: 'Từ chối' })).toHaveCount(0)
  })

  test('từ chối: chọn bận khung này hay không nhận cả lần thăm, bắt buộc lý do', async ({ page, api }) => {
    let rows = [visitTask()]
    api.get('/api/qc/tasks', () => rows)
    api.post(RESPONSE, () => { const task = rows[0]; rows = []; return decided(task, 'Declined') })
    await page.goto('/qc/site-visits')
    await page.getByRole('main').getByRole('button', { name: 'Từ chối' }).click()
    const dialog = page.getByRole('dialog', { name: 'Từ chối lịch thăm trại' })
    await expectFlatDialog(page, dialog)
    const send = dialog.getByRole('button', { name: 'Từ chối' })
    await expect(send).toBeDisabled()
    await expect(dialog.getByRole('radio', { name: /Bận khung giờ này/ })).toBeChecked()
    await dialog.getByText('Không nhận lần thăm này', { exact: true }).click()
    await dialog.getByLabel(/^Lý do/).fill(' Nhà xa ')
    await send.click()
    await expect(page.getByRole('main').getByText('Chưa có lần thăm trại nào được phân cho bạn')).toBeVisible()
    const body: SiteVisitDecisionRequest = { decision: 'Decline', scheduleVersion: 3, declineScope: 'Visit', reason: 'Nhà xa' }
    expect(api.sent('POST', RESPONSE).map((c) => c.body)).toEqual([body])
  })

  test('đã nhận không có nút Báo bận; từ chối bị 409 khi lịch vừa đổi thì hiện lỗi và tải lại việc', async ({ page, api }) => {
    let task = acceptedTask()
    api.get('/api/qc/tasks', () => [task])
    await page.goto('/qc/site-visits')
    const card = page.getByRole('main').getByRole('article').filter({ hasText: batchVisit.title })
    await expect(card.getByRole('button', { name: 'Báo bận' })).toHaveCount(0)
    await expect(card).toContainText('Nếu có sự cố, liên hệ Admin để điều phối.')

    task = visitTask()
    api.post(RESPONSE, () => {
      task = visitTask({ scheduleVersion: 4, scheduledSlotLabel: '16:00–18:00', scheduledSlotCode: 'S16_18' })
      return reply(409, { status: 409, code: 'qc.schedule_changed', detail: 'Lịch vừa thay đổi. Tải lại để xem lịch mới.' })
    })
    await page.reload()
    await card.getByRole('button', { name: 'Từ chối' }).click()
    const dialog = page.getByRole('dialog', { name: 'Từ chối lịch thăm trại' })
    await dialog.getByLabel(/^Lý do/).fill('Con ốm')
    await dialog.getByRole('button', { name: 'Từ chối' }).click()
    await expect(dialog).toContainText('Lịch vừa thay đổi')
    expect((api.sent('POST', RESPONSE)[0].body as SiteVisitDecisionRequest).decision).toBe('Decline')
    await dialog.getByRole('button', { name: 'Đóng' }).last().click()
    await expect(card).toContainText('16:00–18:00')
    await expect(card.getByRole('button', { name: 'Nhận lịch' })).toBeVisible()
  })

  test('quá hạn trả lời thì khoá nút; quay lại cửa sổ thì tải lại việc', async ({ page, api }) => {
    api.get('/api/qc/tasks', [visitTask({ canRespond: false, responseDueAt: daysFromNow(-0.01), blockedReason: 'Đã hết hạn trả lời, hệ thống đang mời QC khác.' })])
    await page.goto('/qc/site-visits')
    const main = page.getByRole('main')
    await expect(main.getByText('Đã hết hạn trả lời, hệ thống đang mời QC khác.')).toBeVisible()
    await expect(main.getByRole('button', { name: 'Nhận lịch' })).toHaveCount(0)
    api.get('/api/qc/tasks', [])
    await page.evaluate(() => window.dispatchEvent(new Event('focus')))
    await expect(main.getByText('Chưa có lần thăm trại nào được phân cho bạn')).toBeVisible()
  })

  test('mở biên bản trước giờ hẹn: chỉ thấy lý do bị khoá, không có form', async ({ page, api }) => {
    api.get('/api/qc/tasks', [acceptedTask()])
    await page.goto(`/qc/site-visits/${taskVisit.assignmentId}`)
    const main = page.getByRole('main')
    await expect(main.getByText('Lập được biên bản từ 08:00 ngày mai.')).toBeVisible()
    await expect(main.getByRole('button', { name: /^(Còn thiếu|Lập biên bản)/ })).toHaveCount(0)
  })

  test('nộp sau khung hẹn phải ghi lý do nộp muộn', async ({ page, api }) => {
    const report: SiteVisitReportResponse = {
      reportNo: 'TT9QW', batchCode: taskVisit.batchCode, qcUserId: ME, visitedAt: new Date().toISOString(), latitude: 8.6012, longitude: 104.9573, distanceToFarmM: 40,
      boxCodes: ['R02-T1-01', 'R02-T1-03'], crabsSeen: 2, findings: 'Cua khoẻ', lateReason: 'Mất sóng ở trại',
    }
    api.get('/api/qc/tasks', [acceptedTask({ canSubmit: true, canWithdraw: false, blockedReason: null, lateReasonRequired: true, slotStartsAt: daysFromNow(-0.2), slotEndsAt: daysFromNow(-0.1) })])
    api.post(REPORT, () => reply(201, report))
    await page.goto(`/qc/site-visits/${taskVisit.assignmentId}`)
    const main = page.getByRole('main')
    for (const code of ['R02-T1-01', 'R02-T1-03']) await main.getByRole('group', { name: `Hộp ${code}` }).getByRole('button', { name: 'Có cua' }).click()
    await main.getByLabel('Nhận xét').fill('Cua khoẻ')
    await main.getByLabel('Chụp ảnh').setInputFiles(photo('trai.png'))
    const submit = main.getByRole('button', { name: /^(Còn thiếu|Lập biên bản)/ })
    await expect(submit).toHaveText('Còn thiếu: lý do nộp muộn')
    await main.getByLabel('Lý do nộp muộn').fill(' Mất sóng ở trại ')
    await submit.click()
    await page.getByRole('dialog', { name: 'Gửi biên bản thăm trại' }).getByRole('button', { name: 'Gửi biên bản' }).click()
    await expect(main.getByRole('heading', { name: 'Đã lập biên bản', level: 1 })).toBeVisible()
    expect(api.sent('POST', REPORT)[0].body).toMatchObject({ LateReason: 'Mất sóng ở trại', BoxCodes: 'R02-T1-01,R02-T1-03' })
  })

  test('việc thăm trại cũ chưa có khung giờ vẫn mở biên bản như trước', async ({ page }) => {
    await page.goto('/qc/site-visits')
    await expect(page.getByRole('main').getByRole('link', { name: new RegExp(batchVisit.title) })).toHaveAttribute('href', `/qc/site-visits/${taskVisit.assignmentId}`)
  })
})

test.describe('chủ hộ · lịch thăm trại', () => {
  const VISIT = `/api/batches/${CODE}/mid-cycle-visit`

  test.beforeEach(async ({ page, api }) => {
    mockOperator(api)
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', batchMode: 'P' }))
    api.get(`/api/batches/${CODE}/holding`, null)
    api.get('/api/boxes/layout', { items: [] })
    api.get(`/api/batches/${CODE}/boxes`, [])
    api.get(`/api/batches/${CODE}/crab-units`, [])
    await signIn(page, 'OperatorMember')
  })

  test('chỉ thấy lịch QC đã nhận, kèm việc cần chuẩn bị và không có nút duyệt', async ({ page, api }) => {
    api.get(VISIT, farmVisit())
    for (const path of [`/operator/batches/${CODE}/holding`, `/operator/batches/${CODE}`]) {
      await page.goto(path)
      const card = page.getByRole('region', { name: 'QC thăm trại giữa vụ' })
      await expect(card).toContainText(vnDate(vnTime(1, '08:00')))
      await expect(card).toContainText('08:00–10:00')
      await expect(card).toContainText('Trại Chà Là')
      await expect(card).toContainText('Lý Thu Ngân')
      await expect(card).toContainText('nhật ký')
      await expect(card.getByRole('button')).toHaveCount(0)
    }
    expect(api.writes()).toEqual([])
  })

  test('lịch đã huỷ thì báo huỷ và chờ lịch mới; chưa có lịch thì không hiện gì', async ({ page, api }) => {
    api.get(VISIT, farmVisit({ state: 'Cancelled' }))
    await page.goto(`/operator/batches/${CODE}/holding`)
    const card = page.getByRole('region', { name: 'QC thăm trại giữa vụ' })
    await expect(card).toContainText('đã huỷ')
    await expect(card).toContainText('lịch mới')
    api.get(VISIT, { state: 'None', scheduledDate: null, slotLabel: null, startsAt: null, endsAt: null, siteName: null, siteAddress: null, qcName: null })
    await page.reload()
    await expect(page.getByRole('heading', { name: 'Hộp của Lô' })).toBeVisible()
    await expect(card).toHaveCount(0)
  })
})
