/* Mục "Thu hoạch và phân hạng" của một Lô (/operator/batches/:code/harvest): bốn số phân hạng, bảng kết quả từng con,
   bắt đầu thu hoạch, tình trạng nhân viên kiểm phẩm. Người nuôi chỉ xem số đo; cân ở cổng kiểm phẩm, xem qc-weighing.spec.ts. */
import type { BatchResponse } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test } from './support/app'
import {
  CODE, SESSION_NO, batch, batchOf, decisions, fact, grading, measurementsOf, mockOperator, noDevReload, more, panel, sessionOf,
} from './support/operator'

const URL = `/operator/batches/${CODE}/harvest`
const SESSIONS = '/api/measurement-sessions'
const SESSION = `${SESSIONS}/${SESSION_NO}`

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('bốn số phân hạng và bảng kết quả từng con, lọc theo trạng thái', async ({ page, api }) => {
  await page.goto(URL)
  await expect(fact(page, 'Chờ cân')).toHaveText(String(grading.notMeasured))
  await expect(fact(page, 'Chờ kiểm phẩm duyệt')).toHaveText(String(grading.draft + grading.hold))
  await expect(fact(page, 'Đã duyệt hạng')).toHaveText(String(grading.approved))
  await expect(fact(page, 'Loại bỏ')).toHaveText(String(grading.rejected))

  const results = panel(page, 'Kết quả từng con')
  const row = (crabCode: string) => results.getByRole('row').filter({ hasText: crabCode })
  await expect(row('C-000101').getByRole('cell')).toHaveText([/C-000101.*452 g · mai 9,4 cm/, '250–<350 g' + 'Chắc thịt: Đạt', '—', 'Đề xuất, chờ duyệt'])
  await expect(row('C-000102').getByRole('cell')).toHaveText([/C-000102.*398 g/, /Size M.*Cần đo thước kẹp/, '—', 'Giữ lại kiểm thêm'])
  await expect(row('C-000090').getByRole('cell')).toHaveText([/C-000090/, '350–<400 g' + 'Chắc thịt: Đạt', '350–<400 g' + 'Chắc thịt: Đạt', 'Đã duyệt hạng'])
  await expect(row('C-000091').getByRole('cell').last()).toHaveText(/Loại bỏ.*Cua yếu, gãy càng/)

  const filter = page.getByRole('tablist', { name: 'Lọc kết quả' })
  await expect(filter.getByRole('tab')).toHaveText(['Tất cả4', 'Chờ duyệt1', 'Giữ lại1', 'Đã duyệt1', 'Loại bỏ1'])
  await filter.getByRole('tab', { name: /^Giữ lại/ }).click()
  await expect(row('C-000102')).toBeVisible()
  await expect(results.getByRole('row').filter({ hasText: /C-0000(90|91)|C-000101/ })).toHaveCount(0)

  await filter.getByRole('tab', { name: /^Tất cả/ }).click()
  await more(results, 'Đã duyệt theo quy cách').click()
  await expect(results.getByRole('row').filter({ hasText: 'Đặc cấp' }).getByRole('cell')).toHaveText(['Cua gạch · 350–<400 g · Đặc cấp', '350–<400 g', 'Đạt', '23'])
  await expect(results.getByRole('row').filter({ hasText: 'Loại 2' }).first()).toContainText('3')

  // Người nuôi chỉ xem: không có chỗ chọn cua, mở lượt đo.
  await expect(page.getByText('Nhân viên kiểm phẩm đã có mặt tại trại và đang cân.', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: /lượt đo/ })).toHaveCount(0)
  expect(api.sent('GET', /crab-units$/)).toEqual([])
  expect(api.writes()).toEqual([])
})

for (const [qcStage, text] of [
  ['Unassigned', 'Chưa có nhân viên kiểm phẩm nào được phân cho lô.'],
  ['Assigned', 'Đã phân nhân viên kiểm phẩm. Khi họ tới trại và điểm danh'],
] as const) {
  test(`người nuôi thấy tình trạng kiểm phẩm: ${qcStage}`, async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/grading`, { ...grading, qcStage, qcArrivedAt: null })
    await page.goto(URL)
    await expect(page.getByText(text, { exact: false })).toBeVisible()
  })
}

for (const hasHolding of [true, false]) {
  test(`Lô thanh lý sớm ${hasHolding ? 'có' : 'không'} lưu nuôi còn cua chưa cân: người nuôi vẫn thấy tình trạng kiểm phẩm`, async ({ page, api }) => {
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Liquidating', hasHolding }))
    api.get(`/api/batches/${CODE}/grading`, { ...grading, batchStatus: 'Liquidating', hasHolding, draft: 0, hold: 0, qcStage: 'Unassigned', qcArrivedAt: null })
    api.get(`/api/batches/${CODE}/grade-decisions`, [])
    await page.goto(URL)
    await expect(page.getByText('Chưa có nhân viên kiểm phẩm nào được phân cho lô.', { exact: false })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Bắt đầu thu hoạch' })).toHaveCount(0)
  })
}

test('người nuôi mở một lượt đo chỉ để xem: không nhập số đo, không huỷ, không xử lý lại', async ({ page, api }) => {
  const held = decisions[1]
  const path = `${SESSIONS}/${held.sessionNo}`
  api.get(`${path}/measurements`, measurementsOf(sessionOf({ sessionNo: held.sessionNo, crabCode: held.crabCode, status: 'Measured', weightG: 398, hasWhiteImage: true }), { decision: held }))
  api.get(`${SESSION}/measurements`, measurementsOf(sessionOf()))
  await page.goto(URL)
  await panel(page, 'Kết quả từng con').getByRole('row').filter({ hasText: held.crabCode }).click()
  const session = panel(page, `Cua ${held.crabCode}`)
  await expect(session.getByText('Cần đo thước kẹp')).toBeVisible()
  await expect(session.getByRole('button', { name: 'Ghi số đo' })).toHaveCount(0)
  await page.goto(`${URL}?luot=${SESSION_NO}`)
  await expect(panel(page, 'Cua C-000103').getByText('Chờ đặt cua vào trạm')).toBeVisible()
  await expect(page.getByRole('button', { name: /^(Huỷ lượt đo|Xử lý lại|Ghi số đo)$/ })).toHaveCount(0)
})

test('Chưa đạt do chỉ số chắc thịt C, không phải do khoảng cân; mai không khớp cân thì nhắc kiểm lại', async ({ page, api }) => {
  const held = { ...decisions[1], status: 'Hold', weightG: 245, carapaceLengthCm: 12, cIndex: 0.1418, cPassMark: 0.62,
    proposedSize: 'M', proposedCLevel: 'BELOW', proposedGrade: 'BELOW', finalGrade: null, holdReasons: ['WeightSuspect'] }
  const station = sessionOf({ sessionNo: held.sessionNo, crabCode: held.crabCode, status: 'Measured', weightG: 245 })
  api.get(`${SESSIONS}/${held.sessionNo}/measurements`, measurementsOf(station, { values: [], decision: held }))
  await page.goto(`${URL}?luot=${held.sessionNo}`)
  const session = panel(page, `Cua ${held.crabCode}`)
  await expect(session.locator('.op-big')).toHaveText('Size M 245 g')
  await expect(session.getByText('Chắc thịt: Chưa đạt')).toBeVisible()
  await expect(session.getByText('C = 245 g ÷ (12 cm)³ = 0,14, cần từ 0,62 để Đạt')).toBeVisible()
  await expect(session.getByText('Chưa đạt vì chỉ số C 0,14 < 0,62, không phải vì khoảng cân.')).toBeVisible()
  await expect(session.getByText('Con 245 g mà mai dài 12 cm là không khớp.', { exact: false })).toBeVisible()
})

test('lượt đo lỗi ghi rõ lý do và không còn nút huỷ', async ({ page, api }) => {
  api.get(`${SESSION}/measurements`, measurementsOf(sessionOf({ status: 'Failed', failReason: 'Trạm không cân được: tải trọng dao động.' })))
  await page.goto(`${URL}?luot=${SESSION_NO}`)
  const session = panel(page, 'Cua C-000103')
  await expect(session.getByText('Đo lỗi', { exact: true })).toBeVisible()
  await expect(session.getByRole('listitem')).toHaveText([/Lượt đo lỗi, mở lượt đo mới.*Trạm không cân được: tải trọng dao động\./])
  await expect(session.getByRole('button', { name: 'Huỷ lượt đo' })).toHaveCount(0)
  await expect(session.getByRole('button', { name: 'Ghi số đo' })).toHaveCount(0)
})

test('Lô đang lưu nuôi: người kiểm đã điểm danh thì bắt đầu thu hoạch được và người kiểm cân', async ({ page, api }) => {
  // Buổi thu hoạch: máy chủ chỉ mở nút bắt đầu khi người kiểm đã nhận lịch và có mặt (các ca bị khoá ở harvest-visit.spec.ts).
  api.get(`/api/batches/${CODE}/harvest-visit`, {
    batchCode: CODE, applies: true, scheduledDate: null, incidents: [], canStartHarvest: true, arrivedToday: true, arrivedAt: new Date().toISOString(),
    assignmentId: 502, responseStatus: 'Accepted', progress: { total: 0, decided: 0, awaitingReview: 0, awaitingSecondQc: 0, notMeasured: 0, measuring: 0, verifying: 0, lost: 0 },
  })
  let current: BatchResponse = batchOf({ status: 'InProduction' })
  api.get(`/api/operators/me/batches/${CODE}`, () => current)
  api.post(`/api/batches/${CODE}/start-harvest`, () => {
    current = batch
    return { status: 'Harvesting' }
  })
  await page.goto(URL)
  expect(api.sent('GET', /crab-units$/)).toEqual([])

  await page.getByRole('button', { name: 'Bắt đầu thu hoạch' }).click()
  const dialog = page.getByRole('dialog', { name: 'Bắt đầu thu hoạch' })
  await expect(dialog.getByText(`Lô ${CODE}`)).toBeVisible()
  await expect(dialog.getByText('Lô chuyển sang thu hoạch & phân hạng và không quay lại được. Người kiểm phẩm đã có mặt sẽ cân từng con.')).toBeVisible()
  await dialog.getByRole('button', { name: 'Bắt đầu thu hoạch' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã bắt đầu thu hoạch.' })).toBeVisible()
  expect(api.sent('POST', `/api/batches/${CODE}/start-harvest`).map((c) => c.body)).toEqual([{}])
  await expect(page.locator('.op-heading').getByText('Đang thu hoạch & phân hạng')).toBeVisible()
  await expect(page.getByText('Nhân viên kiểm phẩm đã có mặt tại trại và đang cân.', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Bắt đầu thu hoạch' })).toHaveCount(0)
})

test('chưa đủ điều kiện thu hoạch: lỗi của máy chủ hiện trong hộp thoại', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction' }))
  api.post(`/api/batches/${CODE}/start-harvest`, () => reply(422, { status: 422, detail: 'Lô còn cảnh báo chưa xử lý nên chưa thu hoạch được.' }))
  await page.goto(URL)
  await page.getByRole('button', { name: 'Bắt đầu thu hoạch' }).click()
  const dialog = page.getByRole('dialog', { name: 'Bắt đầu thu hoạch' })
  await dialog.getByRole('button', { name: 'Bắt đầu thu hoạch' }).click()
  await expect(dialog.getByText('Lô còn cảnh báo chưa xử lý nên chưa thu hoạch được.')).toBeVisible()
  await expect(page.locator('.op-heading').getByText('Đang lưu nuôi')).toBeVisible()
})

test('Lô không lưu nuôi cân ngay sau khi nhận cua, không có bước bắt đầu thu hoạch', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ batchMode: 'T', status: 'Sourcing', hasHolding: false, holdingDays: null }))
  api.get(`/api/batches/${CODE}/grading`, { ...grading, batchStatus: 'Sourcing', qcStage: 'Assigned', qcArrivedAt: null })
  api.get(`/api/batches/${CODE}/grade-decisions`, [])
  await page.goto(URL)
  await expect(page.getByText('Đã phân nhân viên kiểm phẩm.', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Bắt đầu thu hoạch' })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Kết quả từng con' })).toHaveCount(0)
})

test('Lô đã đóng mà chưa đo con nào thì chỉ có một dòng trống', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Closed' }))
  api.get(`/api/batches/${CODE}/grade-decisions`, [])
  api.get(`/api/batches/${CODE}/grading`, { ...grading, received: 0, notMeasured: 0, draft: 0, hold: 0, approved: 0, rejected: 0, substandard: 0, bySpec: [] })
  await page.goto(URL)
  await expect(page.getByText('Lô chưa có con cua nào được đo')).toBeVisible()
  await expect(page.locator('dl.op-facts')).toHaveCount(0)
})
