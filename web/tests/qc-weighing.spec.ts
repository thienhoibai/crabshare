/* Cân phân hạng ở cổng Nhân viên kiểm phẩm (/qc/grading/:batchCode, tab "Cân cua"): điểm danh tại trại rồi mới cân,
   cân bằng trạm của trại hoặc cân tay, huỷ lượt, nhập số đo. Chỉ người được phân việc GradingSession thấy tab này.
   Cân tay rồi duyệt từng con ngay trên thẻ: xem qc-manual-grading.spec.ts. */
import type { MeasurementValuesRequest, OpenSessionRequest, SessionMeasurementsResponse } from '../src/shared/api/api.gen'
import { PNG, expect, file, paged, reply, signIn, test, type Api, type Page } from './support/app'
import { crabOf, decisionOf, deviceOf, measurementsOf, panel, sessionOf } from './support/operator'
import { batchGrading, batchSecond, mockQc, noDevReload, summary, taskGrading, taskSecondA } from './support/qc'

const CODE = batchGrading.batchCode
const PAGE = `/qc/grading/${CODE}`
const DEVICES = `/api/qc/batches/${CODE}/devices`
const STATION = `${DEVICES}/ST-01`
const SESSIONS = '/api/measurement-sessions'
const LIST = `/api/batches/${CODE}/measurement-sessions`
const online = { fresh: true, receivedAt: new Date().toISOString(), state: { workId: 'work-1', hardwareOnline: true, busy: false, completed: [] } }
const s = (extra: Parameters<typeof sessionOf>[0] = {}) => sessionOf({ batchCode: CODE, crabCode: 'C-000103', sessionNo: 'MS-1', ...extra })

/** Hộp và mã cua ở đầu thẻ cân tay. */
const crabHead = (page: Page) => page.locator('h2.qc-code')

/** Lô còn hai con chưa cân, chưa có đề xuất nào nên trang mở thẳng tab Cân cua. */
function mockWeighing(api: Api, stations = [deviceOf({ source: 'Real', borrowed: true, keyPrefix: '' })]) {
  api.get(`/api/batches/${CODE}/grade-decisions`, [])
  api.get(`/api/batches/${CODE}/grading`, { ...summary, received: 2, notMeasured: 2, draft: 0, hold: 0, approved: 0, rejected: 0, bySpec: [] })
  api.get(`/api/batches/${CODE}/crab-units`, [crabOf('C-000103', '0103', { gradeAiPrefix: 'LA', gradeAiTag: 'LA-001' }), crabOf('C-000104', '0104', { gradeAiPrefix: 'LA', gradeAiTag: 'LA-002' })])
  api.get(LIST, paged([]))
  api.get(DEVICES, stations)
  api.get(`${STATION}/station-state`, online)
  api.get(`${STATION}/work`, { id: null, mode: null, reference: null })
}

test.beforeEach(async ({ page, api }) => {
  await noDevReload(page)
  await signIn(page, 'QcInspector')
  mockQc(api)
  mockWeighing(api)
})

test('chưa điểm danh thì chỉ có nút điểm danh; điểm danh xong mới hiện phần cân', async ({ page, api }) => {
  let arrivedAt: string | null = null
  api.get('/api/qc/tasks', () => [{ ...taskGrading, arrivedAt }])
  api.post(`/api/qc/batches/${CODE}/grading/check-in`, () => {
    arrivedAt = new Date().toISOString()
    return { batchCode: CODE, arrivedAt }
  })
  await page.goto('/qc/grading')
  await expect(page.getByRole('link', { name: new RegExp(batchGrading.title) })).toContainText('Chưa điểm danh')
  await page.goto(PAGE)
  const checkIn = page.getByRole('button', { name: 'Tôi đã có mặt tại trại' })
  await expect(checkIn).toBeVisible()
  await expect(panel(page, 'Cân cua')).toHaveCount(0)
  expect(api.sent('GET', DEVICES)).toEqual([])

  await checkIn.click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã điểm danh tại trại.' })).toBeVisible()
  await expect(panel(page, 'Cân cua')).toBeVisible()
  await expect(checkIn).toHaveCount(0)
  expect(api.writes()).toHaveLength(1)
})

test('cân bằng trạm của trại: giữ trạm cho lô, mở lượt, bấm bắt đầu, xem kết quả rồi trả trạm', async ({ page, api }) => {
  let work: object = { id: null, mode: null, reference: null }
  let open: ReturnType<typeof sessionOf> | null = null
  let done: ReturnType<typeof sessionOf> | null = null
  api.get(`${STATION}/work`, () => work)
  api.put(`${STATION}/work`, ({ body }) => (work = (body as { mode: string | null }).mode
    ? { id: 'work-1', mode: 'Grading', reference: CODE } : { id: null, mode: null, reference: null }))
  api.get(LIST, (call) => paged(call.query.status === 'Open' ? (open ? [open] : []) : [open, done].filter((x) => x !== null)))
  api.post(SESSIONS, () => (open = s({ gradeAiTag: 'LA-001' })))
  api.get(`${STATION}/station-state`, () => ({ ...online, state: { ...online.state, sessionNo: open?.sessionNo, crabTag: open?.gradeAiTag, webStartReady: !!open } }))
  api.get(`${STATION}/measurement-sessions/MS-1/start`, null)
  api.post(`${STATION}/measurement-sessions/MS-1/start`, { status: 'Pending' })
  await page.goto(PAGE)

  await page.getByRole('button', { name: 'Dùng trạm ST-01 để cân lô này' }).click()
  await page.getByRole('button', { name: 'Mở lượt LA-001', exact: true }).click()
  await page.getByRole('button', { name: 'Bắt đầu cân LA-001' }).click()
  await expect.poll(() => api.sent('POST', `${STATION}/measurement-sessions/MS-1/start`)).toHaveLength(1)
  expect(api.sent('PUT', `${STATION}/work`).map((c) => c.body)).toEqual([{ expectedId: null, mode: 'Grading', reference: CODE }])
  expect((api.sent('POST', SESSIONS)[0].body as OpenSessionRequest)).toMatchObject({ batchCode: CODE, stationCode: 'ST-01', procedure: 'Station' })

  // Trạm gửi số cân: kết quả tự mở, con kế tiếp sẵn sàng, trạm trả lại được.
  done = { ...open!, status: 'Measured', weightG: 452, hasWhiteImage: true }
  open = null
  api.get(`${SESSIONS}/MS-1/measurements`, measurementsOf(done, { decision: decisionOf({ batchCode: CODE, crabCode: 'C-000103', sessionNo: 'MS-1' }) }))
  api.get(`${SESSIONS}/MS-1/images/white`, file(PNG, 'image/png'))
  const popup = page.getByRole('dialog', { name: 'Kết quả cân · LA-001', exact: true })
  await expect(popup).toContainText('452 g', { timeout: 12000 })
  await popup.getByRole('button', { name: 'Đóng kết quả', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Mở lượt LA-002', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cân lại LA-001', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Cân xong, trả trạm' }).click()
  await expect(page.getByRole('button', { name: 'Dùng trạm ST-01 để cân lô này' })).toBeVisible()
  expect(api.sent('PUT', `${STATION}/work`).at(-1)!.body).toEqual({ expectedId: 'work-1', mode: null, reference: null })
})

test('lô chưa có mã trạm: mở lượt không gửi mã lô, máy chủ cấp mã ngắn và trang dùng tiếp mã đó', async ({ page, api }) => {
  const crabs = [crabOf('C-000103', '0103'), crabOf('C-000104', '0104')]
  let open: ReturnType<typeof sessionOf> | null = null
  api.get(`${STATION}/work`, { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get(`/api/batches/${CODE}/crab-units`, () => crabs)
  api.get(LIST, (call) => paged(call.query.status === 'Open' && open ? [open] : []))
  api.post(SESSIONS, () => {
    crabs[0] = crabOf('C-000103', '0103', { gradeAiPrefix: 'L57', gradeAiTag: 'L57-001' })
    crabs[1] = crabOf('C-000104', '0104', { gradeAiPrefix: 'L57' })
    return (open = s({ gradeAiTag: 'L57-001' }))
  })
  api.get(`${STATION}/measurement-sessions/MS-1/start`, null)
  api.post(`${SESSIONS}/MS-1/cancel`, () => { open = null; return s({ status: 'Cancelled' }) })
  api.get(`${SESSIONS}/MS-1/measurements`, () => measurementsOf(s({ gradeAiTag: 'L57-001' })))
  await page.goto(PAGE)

  await page.getByRole('button', { name: 'Mở lượt #001', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Bắt đầu cân L57-001' })).toBeVisible()
  expect(api.sent('POST', SESSIONS).map((c) => c.body)).toEqual([
    { crabCode: 'C-000103', batchCode: CODE, crabNumber: 1, stationCode: 'ST-01', procedure: 'Station' },
  ])

  // Tải lại trang: vẫn mã đã cấp, không xin mã khác.
  open = null
  await page.reload()
  await expect(page.getByRole('button', { name: 'Mở lượt L57-001', exact: true })).toBeVisible()
  expect(api.sent('POST', SESSIONS)).toHaveLength(1)
})

test('lô chưa có mã trạm, bật Tự nối lượt: gắn mã cho cả lô mà không gửi mã lô', async ({ page, api }) => {
  api.get(`${STATION}/work`, { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get(`/api/batches/${CODE}/crab-units`, [crabOf('C-000103', '0103'), crabOf('C-000104', '0104')])
  api.post(`/api/batches/${CODE}/gradeai-labels`, { prefix: 'L57', assigned: 2 })
  await page.goto(PAGE)
  await page.getByRole('checkbox', { name: 'Tự nối lượt' }).check()
  await expect.poll(() => api.sent('POST', `/api/batches/${CODE}/gradeai-labels`).map((c) => c.body)).toEqual([
    { labels: [{ crabCode: 'C-000103', crabNumber: 1 }, { crabCode: 'C-000104', crabNumber: 2 }] },
  ])
})

test('con đã duyệt vẫn giữ số của nó: con kế tiếp nhận số chưa dùng', async ({ page, api }) => {
  // Con 001 đã phân hạng nên rời danh sách cua còn trong hộp; máy chủ từ chối nếu gắn lại số 001 cho con khác.
  const all = [
    crabOf('C-000101', null, { inventoryStatus: 'Graded', gradeAiPrefix: 'L57', gradeAiTag: 'L57-001' }),
    crabOf('C-000103', '0103', { gradeAiPrefix: 'L57' }),
  ]
  api.get(`${STATION}/work`, { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get(`/api/batches/${CODE}/crab-units`, (call) => all.filter((c) => !call.query.status || c.inventoryStatus === call.query.status))
  api.post(SESSIONS, () => s({ gradeAiTag: 'L57-002' }))
  await page.goto(PAGE)
  await page.getByRole('button', { name: /^Mở lượt/ }).click()
  await expect.poll(() => api.sent('POST', SESSIONS).map((c) => c.body)).toEqual([
    { crabCode: 'C-000103', batchCode: CODE, gradeAiPrefix: 'L57', crabNumber: 2, stationCode: 'ST-01', procedure: 'Station' },
  ])
})

for (const [name, work, text] of [
  ['hộ khác đang dùng', { busy: true }, 'Trạm ST-01 đang phục vụ hộ khác.'],
  ['đang cân nhập cua', { id: 'work-9', mode: 'Intake', reference: 'GR-01' }, 'Trạm ST-01 đang cân nhập cua.'],
] as const) {
  test(`trạm bận (${name}): không giành trạm, chuyển sang cân tay được`, async ({ page, api }) => {
    api.get(`${STATION}/work`, work)
    await page.goto(PAGE)
    await expect(page.getByText(text, { exact: false })).toBeVisible()
    await expect(page.getByRole('button', { name: /^Dùng trạm/ })).toHaveCount(0)
    await page.getByRole('tab', { name: 'Cân tay' }).click()
    await expect(page.getByRole('button', { name: 'Cân con này' })).toBeEnabled()
    expect(api.writes()).toEqual([])
  })
}

test('trại chưa có trạm: mở lượt đo tay rồi nhập cân và thước kẹp', async ({ page, api }) => {
  let state: SessionMeasurementsResponse = measurementsOf(s({ procedure: 'Manual', stationCode: null }))
  api.get(DEVICES, [])
  api.post(SESSIONS, () => reply(201, state.session))
  api.get(`${SESSIONS}/MS-1/measurements`, () => state)
  api.post(`${SESSIONS}/MS-1/values`, () => (state = measurementsOf({ ...state.session, status: 'Measured', weightG: 452 },
    { decision: decisionOf({ batchCode: CODE, crabCode: 'C-000103', sessionNo: 'MS-1' }) })))
  await page.goto(PAGE)
  await expect(page.getByText('Trại chưa có trạm cân, dùng cân và thước kẹp.')).toBeVisible()
  await expect(crabHead(page)).toHaveText('Hộp 0103 · C-000103')
  await page.getByRole('button', { name: 'Cân con này' }).click()
  await expect(page.getByLabel('Khối lượng')).toBeFocused()
  expect(api.sent('POST', SESSIONS).map((c) => c.body)).toEqual([{ crabCode: 'C-000103', procedure: 'Manual', stationCode: null }])

  // Bỏ khối lượng ở lần đo đầu thì báo tại ô, không gửi.
  const save = page.getByRole('button', { name: 'Xem đề xuất' })
  await page.getByLabel('Chiều dài mai').fill('9,4')
  await save.click()
  await expect(page.getByText('Nhập khối lượng cân được.')).toBeVisible()
  expect(api.sent('POST', `${SESSIONS}/MS-1/values`)).toEqual([])
  await page.getByLabel('Khối lượng').fill('452')
  await save.click()
  await expect(page.getByRole('button', { name: /^Duyệt/ })).toBeEnabled()
  const values: MeasurementValuesRequest = { weightG: 452, carapaceLengthCm: 9.4, carapaceWidthCm: null, edgeBandMm: null }
  expect(api.sent('POST', `${SESSIONS}/MS-1/values`).map((c) => c.body)).toEqual([values])
  await expect(crabHead(page)).toHaveText('Hộp 0103 · C-000103')
  await expect(page.locator('.qc-measured')).toContainText('452 g')
  // Lưu số đo không kèm duyệt.
  expect(api.writes()).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-1/values`])
})

test('con đang chờ ở trạm chuyển sang cân tay thì huỷ lượt trạm trước', async ({ page, api }) => {
  let open = [s()]
  api.get(LIST, (call) => paged(call.query.status === 'Open' ? open : []))
  api.post(`${SESSIONS}/MS-1/cancel`, () => { open = []; return s({ status: 'Cancelled' }) })
  api.post(SESSIONS, () => reply(201, s({ sessionNo: 'MS-2', procedure: 'Manual', stationCode: null })))
  api.get(`${SESSIONS}/MS-2/measurements`, measurementsOf(s({ sessionNo: 'MS-2', procedure: 'Manual', stationCode: null })))
  await page.goto(PAGE)
  await page.getByRole('tab', { name: 'Cân tay' }).click()
  await expect(crabHead(page)).toHaveText('Hộp 0104 · C-000104')
  await page.getByRole('button', { name: 'Đổi con' }).click()
  await page.getByLabel('Chọn con cua').selectOption('C-000103')
  await expect(page.getByText('Con C-000103 đang có lượt đo ở trạm ST-01. Bấm nút dưới để huỷ lượt đó và cân tay.')).toBeVisible()
  await page.getByRole('button', { name: 'Chuyển sang cân tay' }).click()
  await expect(page.getByLabel('Khối lượng')).toBeVisible()
  await expect(crabHead(page)).toHaveText('Hộp 0103 · C-000103')
  expect(api.sent('POST', `${SESSIONS}/MS-1/cancel`)).toHaveLength(1)
  expect(api.sent('POST', SESSIONS).map((c) => c.body)).toEqual([{ crabCode: 'C-000103', procedure: 'Manual', stationCode: null }])
})

test('huỷ lượt đang chờ; trạm đã gửi số thì lỗi hiện trong hộp thoại', async ({ page, api }) => {
  let state = measurementsOf(s({ procedure: 'Manual', stationCode: null }))
  let refuse = true
  api.get(DEVICES, [])
  api.post(SESSIONS, () => reply(201, state.session))
  api.get(`${SESSIONS}/MS-1/measurements`, () => state)
  api.post(`${SESSIONS}/MS-1/cancel`, () => {
    if (refuse) return reply(409, { status: 409, detail: 'Lượt đo đã nhận bản tin của trạm nên không huỷ được (BR-224).' })
    state = measurementsOf({ ...state.session, status: 'Cancelled' })
    return state.session
  })
  await page.goto(PAGE)
  await page.getByRole('button', { name: 'Cân con này' }).click()
  await page.getByRole('button', { name: 'Hủy lượt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Huỷ lượt đo' })
  await dialog.getByRole('button', { name: 'Huỷ lượt đo' }).click()
  await expect(dialog.getByText('Lượt đo đã nhận bản tin của trạm nên không huỷ được.')).toBeVisible()
  refuse = false
  await dialog.getByRole('button', { name: 'Huỷ lượt đo' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã huỷ lượt đo.' })).toBeVisible()
  // Con cua quay lại danh sách chưa cân, chưa có số đo nào được ghi.
  await expect(crabHead(page)).toHaveText('Hộp 0103 · C-000103')
  await expect(page.getByRole('button', { name: 'Cân con này' })).toBeVisible()
  expect(api.sent('POST', `${SESSIONS}/MS-1/values`)).toEqual([])
})

test('máy chủ không cho mở lượt thì báo lỗi và không mở thẻ lượt đo', async ({ page, api }) => {
  api.get(DEVICES, [])
  api.post(SESSIONS, () => reply(409, { status: 409, detail: 'Con cua này đang có một lượt đo chưa xong.' }))
  await page.goto(PAGE)
  await page.getByRole('button', { name: 'Cân con này' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'Con cua này đang có một lượt đo chưa xong.' })).toBeVisible()
  await expect(page.getByLabel('Khối lượng')).toHaveCount(0)
  await expect(crabHead(page)).toHaveText('Hộp 0103 · C-000103')
})

test('người chỉ xác nhận lần hai không thấy tab cân', async ({ page, api }) => {
  api.get('/api/qc/tasks', [taskSecondA])
  await page.goto(`/qc/grading/${batchSecond.batchCode}`)
  await expect(page.getByRole('tab', { name: /^Chờ duyệt/ })).toBeVisible()
  await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveCount(0)
})

test('lô lưu nuôi thanh lý sớm: trạm đưa cả cua ở hộp lẫn cua chưa xếp hộp, bỏ cua không còn chờ cân', async ({ page, api }) => {
  const stock = [
    crabOf('C-000103', '0103'),
    crabOf('C-000104', null, { inventoryStatus: 'Received' }),
    crabOf('C-000105', null, { inventoryStatus: 'Graded' }),
  ]
  api.get(`/api/batches/${CODE}/grading`, {
    ...summary, batchStatus: 'Liquidating', hasHolding: true, received: 3, notMeasured: 2, draft: 0, hold: 0, approved: 1, rejected: 0, bySpec: [],
  })
  api.get(`/api/batches/${CODE}/crab-units`, ({ query }) => stock.filter((c) => !query.status || c.inventoryStatus === query.status))
  api.get(`${STATION}/work`, { id: 'work-1', mode: 'Grading', reference: CODE })
  await page.goto(PAGE)
  await expect(page.getByTitle('Tiến độ lô: đã xong 0/2 con')).toBeVisible()
})
