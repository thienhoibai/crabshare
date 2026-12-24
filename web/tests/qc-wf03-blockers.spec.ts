/* Ba lỗi của luồng cân và duyệt từng con (WF-03): lô thanh lý sớm mất tab Cân cua (L1), giữ cua còn thiếu chiều dài mai thì kẹt (L2),
   hai cửa sổ sửa làm trộn số đo (L3). Máy chủ giả giữ trạng thái và từ chối như backend (support/manualGrading.ts);
   luật thật được kiểm ở backend (GradingTests.Blockers). */
import type { Locator } from '@playwright/test'
import * as grading from '../src/features/qc/manualGrading'
import { expect, reply, signIn, test, type Page } from './support/app'
import { CODE, CONFLICT, GradingServer, PAGE, SESSIONS, crabs, versionOf } from './support/manualGrading'
import { decisionOf, measurementsOf, sessionOf } from './support/operator'
import { mockQc, taskSecondA } from './support/qc'

const BATCH = `/api/batches/${CODE}`
const main = (page: Page) => page.getByRole('main')
const head = (page: Page) => main(page).locator('h2.qc-code')
const weight = (page: Page) => page.getByRole('textbox', { name: /^Khối lượng/ })
const length = (page: Page) => page.getByRole('textbox', { name: /^Chiều dài mai/ })
const button = (scope: Page | Locator, name: string | RegExp) => scope.getByRole('button', { name, exact: typeof name === 'string' })
const weighTab = (page: Page) => page.getByRole('tab', { name: /^Cân cua/ })
const sentValues = (api: { sent: (m: 'POST', p: RegExp) => { body: unknown }[] }) => api.sent('POST', /\/values$/).map((c) => c.body)

async function weigh(page: Page, grams: string, cm: string | null = '8,2') {
  await button(page, 'Cân con này').click()
  await weight(page).fill(grams)
  if (cm) await length(page).fill(cm)
  await button(page, 'Xem đề xuất').click()
}

test.beforeEach(async ({ page, api }) => {
  await signIn(page, 'QcInspector')
  mockQc(api)
})

/* ---------- L1 · thanh lý sớm ---------- */

test('L1: cua chờ cân nằm ở đâu theo loại lô, không suy từ trạng thái', () => {
  expect(grading.stockToWeigh('Harvesting', true)).toEqual(['Holding'])
  // Lô lưu nuôi thanh lý sớm cân cả cua ở hộp lẫn cua chưa xếp hộp.
  expect(grading.stockToWeigh('Liquidating', true)).toEqual(['Holding', 'Received'])
  expect(grading.stockToWeigh('Liquidating', false)).toEqual(['Received'])
  expect(grading.stockToWeigh('Sourcing', false)).toEqual(['Received'])
  expect(grading.stockToWeigh('Selling', false)).toEqual(['Received'])
  for (const [status, holding] of [['Selling', true], ['Sourcing', true], ['Harvesting', false], ['InProduction', true], ['GradingTest', false], ['Completed', false]] as const)
    expect(grading.stockToWeigh(status, holding), `${status} ${holding}`).toBeNull()
})

test('L1-01: lô thanh lý sớm còn lưu nuôi vẫn có Cân cua, cân cua ở hộp, dù trang công khai của lô trả 404', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.batchStatus = 'Liquidating'
  api.get(BATCH, reply(404))
  await page.goto(PAGE)
  await expect(weighTab(page)).toHaveAttribute('aria-selected', 'true')
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await weigh(page, '420')
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
})

test('L1-07: lô lưu nuôi thanh lý sớm cân cua ở hộp trước, rồi cân thẳng cua chưa xếp hộp; cua đã ra khỏi chờ cân thì không mời', async ({ page, api }) => {
  const [boxed, unboxed, graded] = crabs(3)
  const server = new GradingServer(api, {
    crabs: [boxed, { ...unboxed, inventoryStatus: 'Received', currentSlotCode: null }, { ...graded, inventoryStatus: 'Graded' }],
  })
  server.batchStatus = 'Liquidating'
  await page.goto(PAGE)
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await weigh(page, '420')
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(head(page)).toHaveText('CUB002')
  await expect(page.getByText('Chưa có vị trí hộp, đối chiếu theo mã cua.')).toBeVisible()
  await expect(main(page).getByRole('option', { name: /CUB003/ })).toHaveCount(0)
})

test('L1-02: lô thanh lý sớm không lưu nuôi lấy cua vừa nhận', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(2, { inventoryStatus: 'Received', currentSlotCode: null }) })
  server.batchStatus = 'Liquidating'
  server.hasHolding = false
  await page.goto(PAGE)
  await expect(head(page)).toHaveText('CUB001')
  await weigh(page, '420')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  expect(new Set(api.sent('GET', `${BATCH}/crab-units`).map((c) => c.query.status))).toEqual(new Set(['Received']))
})

test('L1-06: chưa đọc được loại lô thì báo và cho tải lại, không kết luận đã cân hết hay hết phân việc', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.batchStatus = 'Liquidating'
  let ready = false
  api.get(`${BATCH}/grading`, () => {
    if (ready) return server.summary()
    const { hasHolding, ...rest } = server.summary()
    void hasHolding
    return rest
  })
  await page.goto(PAGE)
  await expect(weighTab(page)).toBeVisible()
  await expect(page.getByText('Chưa đọc được loại lô', { exact: false })).toBeVisible()
  await expect(page.getByText(/Đã cân hết|không còn phân cho bạn/)).toHaveCount(0)
  expect(api.sent('GET', `${BATCH}/crab-units`)).toEqual([])
  ready = true
  await button(page, 'Tải lại').click()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
})

test('L1-06: lô không còn mở lượt cân mới thì nói rõ lý do', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.batchStatus = 'Selling'
  await page.goto(PAGE)
  await expect(page.getByText('nên không mở lượt cân mới', { exact: false })).toBeVisible()
  await expect(weighTab(page)).toHaveCount(0)
  expect(api.writes()).toEqual([])
})

/* ---------- L2 · thiếu chiều dài mai ---------- */

test('L2-01: còn thiếu chiều dài mai thì chưa chuyển được cho người thứ hai; nút chính là nhập chiều dài', async ({ page, api }) => {
  new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420', null)
  await expect(button(page, 'Nhập chiều dài mai')).toBeEnabled()
  await expect(button(page, 'Giữ lại kiểm thêm')).toBeDisabled()
  await expect(page.getByText('Đo chiều dài mai trước khi chuyển cho QC thứ hai.', { exact: false })).toBeVisible()
  await expect(button(page, /^Duyệt/)).toHaveCount(0)

  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await expect(button(page, 'Nhập thước kẹp')).toBeEnabled()
  await expect(button(page, 'Giữ lại')).toBeDisabled()
  await expect(button(page, 'Loại bỏ')).toBeEnabled()
  await expect(page.getByText('Đo chiều dài mai trước khi chuyển cho QC thứ hai.', { exact: false })).toBeVisible()
})

test('L2-02: màn mở từ trước bấm giữ lại thì máy chủ từ chối, giữ nguyên con và chỉ tới ô chiều dài', async ({ page, api }) => {
  const server = new GradingServer(api)
  const d = server.waiting('CUB001')
  await page.goto(PAGE)
  await expect(button(page, 'Giữ lại')).toBeEnabled()
  // Bản trên máy chủ đã đổi sau khi màn này được mở.
  server.change(d.decisionNo, { status: 'Hold', holdReasons: ['CaliperRequired'], carapaceLengthCm: null, cIndex: null })
  await button(page, 'Giữ lại').click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox', { name: /^Lý do/ }).fill('Càng yếu')
  await dialog.getByRole('button', { name: 'Giữ lại' }).click()
  await expect(dialog.getByText('Đo chiều dài mai trước khi chuyển cho QC thứ hai.')).toBeVisible()
  await dialog.getByRole('button', { name: /^(Đóng|Huỷ)$/ }).first().click()
  await expect(main(page).getByText('CUB001', { exact: true })).toBeVisible()
  await expect(button(page, 'Nhập thước kẹp')).toBeEnabled()
  await expect(button(page, 'Giữ lại')).toBeDisabled()
  expect(server.decision(d.decisionNo).holdReasons).toEqual(['CaliperRequired'])
})

test('L2-04: hồ sơ cũ đang kẹt được QC buổi cân bổ sung chiều dài, kể cả khi chính họ là người giữ', async ({ page, api }) => {
  const server = new GradingServer(api)
  const d = server.stuck('CUB001')
  await page.goto(PAGE)
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await expect(page.getByText('Thiếu chiều dài mai · Cần QC buổi cân bổ sung', { exact: false })).toBeVisible()
  await expect(button(page, 'Xác nhận giữ')).toHaveCount(0)
  await button(page, 'Bổ sung chiều dài mai').click()
  const dialog = page.getByRole('dialog', { name: 'Bổ sung chiều dài mai · CUB001' })
  // Chỉ có đúng ô chiều dài: không sửa khối lượng hay số đo khác.
  await expect(dialog.getByRole('textbox')).toHaveCount(1)
  await dialog.getByRole('textbox').fill('2')
  await expect(dialog.getByRole('button', { name: 'Ghi số đo' })).toBeDisabled()
  await dialog.getByRole('textbox').fill('8,2')
  await dialog.getByRole('button', { name: 'Ghi số đo' }).click()
  await expect(dialog).toHaveCount(0)

  expect(sentValues(api)).toEqual([{ carapaceLengthCm: 8.2, ...versionOf(d) }])
  await expect(page.getByText('Bạn đã giữ lại con này. Chờ người kiểm thứ hai.')).toBeVisible()
  await expect(page.getByText('Thiếu chiều dài mai', { exact: false })).toHaveCount(0)
  const now = server.current()[0]
  expect([now.versionNo, now.weightG, now.carapaceLengthCm, now.reason, now.holdReasons]).toEqual([2, 420, 8.2, 'Nghi càng yếu', ['QcHold']])
})

test('L2-07: người chỉ kiểm lần hai thấy lý do chờ, không nhập số và không xác nhận', async ({ page, api }) => {
  const server = new GradingServer(api)
  const d = server.stuck('CUB001', { heldBy: 999 })
  api.get('/api/qc/tasks', () => [{ ...taskSecondA, batchCode: CODE, targetId: d.crabUnitId }])
  await page.goto(PAGE)
  await expect(page.getByText('Thiếu chiều dài mai · Cần QC buổi cân bổ sung', { exact: false })).toBeVisible()
  await expect(page.getByText('Chờ QC buổi cân đo xong', { exact: false })).toBeVisible()
  await expect(button(page, /Bổ sung chiều dài mai|Xác nhận giữ|Duyệt/)).toHaveCount(0)
  expect(api.writes()).toEqual([])
})

test('L2-07: không còn được phân cân lô thì hướng dẫn liên hệ Admin, không nhập số', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.stuck('CUB001')
  server.assigned = false
  await page.goto(PAGE)
  await expect(page.getByText('Liên hệ Admin để phân việc', { exact: false })).toBeVisible()
  await expect(button(page, /Bổ sung chiều dài mai|Xác nhận giữ/)).toHaveCount(0)
})

/* ---------- L3 · hai cửa sổ cùng sửa ---------- */

test('L3: lần ghi đầu không kèm phiên bản; đo lại gửi đúng mã và số phiên bản đang xem', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  const first = server.current()[0]
  await button(page, 'Đo lại').click()
  await weight(page).fill('405')
  await button(page, 'Xem đề xuất').click()
  await expect(main(page).locator('.qc-measured')).toContainText('405 g')
  expect(sentValues(api)).toEqual([
    { weightG: 420, carapaceLengthCm: 8.2, carapaceWidthCm: null, edgeBandMm: null },
    { weightG: 405, carapaceLengthCm: null, carapaceWidthCm: null, edgeBandMm: null, ...versionOf(first) },
  ])
})

test('L3-04: đang đo lại mà cửa sổ khác ghi bản mới thì khoá lưu, giữ số đang nhập và mở bản mới để xem', async ({ page, api }) => {
  await page.clock.install()
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await weigh(page, '420')
  await page.clock.runFor(1000)
  await button(page, 'Đo lại').click()
  await weight(page).fill('405')
  server.otherWindow('MS-1', { carapaceLengthCm: 7.5 })
  await page.clock.fastForward(21_000)

  await expect(page.getByText(CONFLICT)).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(weight(page)).toHaveValue('405')
  await expect(button(page, 'Xem đề xuất')).toBeDisabled()
  expect(sentValues(api)).toHaveLength(1)

  await button(page, 'Xem bản mới').click()
  await expect(main(page).locator('.qc-measured')).toContainText('420 g')
  await expect(main(page).locator('.qc-measured')).toContainText('7,5 cm')
  // Muốn sửa thì mở lại biểu mẫu trên bản mới.
  await page.clock.runFor(1000)
  await button(page, 'Đo lại').click()
  await expect(weight(page)).toHaveValue('420')
  await weight(page).fill('405')
  await button(page, 'Xem đề xuất').click()
  await expect(main(page).locator('.qc-measured')).toContainText('405 g')
  const now = server.current()[0]
  expect([now.versionNo, now.weightG, now.carapaceLengthCm]).toEqual([3, 405, 7.5])
})

test('L3-02: máy chủ từ chối vì bản đã đổi thì không trộn số và không tự gửi lại', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Đo lại').click()
  await weight(page).fill('405')
  server.otherWindow('MS-1', { carapaceLengthCm: 7.5 })
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByText(CONFLICT)).toBeVisible()
  await expect(button(page, 'Xem đề xuất')).toBeDisabled()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  const now = server.current()[0]
  expect([now.versionNo, now.weightG, now.carapaceLengthCm]).toEqual([2, 420, 7.5])
  expect(sentValues(api)).toHaveLength(2)
  await button(page, 'Xem bản mới').click()
  await expect(main(page).locator('.qc-measured')).toContainText('7,5 cm')
})

test('L3: đang nhập lần đầu mà cửa sổ khác đã ghi thì báo xung đột, không ghi đè', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  await weight(page).fill('420')
  server.otherWindow('MS-1', { weightG: 300, carapaceLengthCm: 7.5 })
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByText(CONFLICT)).toBeVisible()
  await expect(weight(page)).toHaveValue('420')
  await expect(button(page, 'Xem đề xuất')).toBeDisabled()
  expect(server.current().map((d) => [d.versionNo, d.weightG])).toEqual([[1, 300]])
  await button(page, 'Xem bản mới').click()
  await expect(main(page).locator('.qc-measured')).toContainText('300 g')
})

test('L3-08: mất phản hồi mà bản trên máy chủ đã đi quá một bước thì không coi là số của mình', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Đo lại').click()
  // Lần gửi này không tới máy chủ; trong lúc đó cửa sổ khác ghi hai lần, lần cuối tình cờ có đúng 405 g.
  api.post(`${SESSIONS}/MS-1/values`, () => {
    server.otherWindow('MS-1', { weightG: 405 })
    server.otherWindow('MS-1', { carapaceLengthCm: 7.5 })
    return reply(504)
  })
  await weight(page).fill('405')
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByText(CONFLICT)).toBeVisible()
  await expect(button(page, 'Xem đề xuất')).toBeDisabled()
  expect(sentValues(api)).toHaveLength(2)
})

test('L3-08: chỉ coi là đã ghi khi đúng lượt, đúng phiên bản kế tiếp và đúng số vừa gửi', () => {
  const lock = { batchCode: 'B', crabCode: 'C-1', sessionNo: 'S-1', slotCode: '0001' }
  const session = sessionOf({ sessionNo: 'S-1', batchCode: 'B', crabCode: 'C-1', procedure: 'Manual', status: 'Measured', weightG: 405 })
  const d = decisionOf({ decisionNo: 'G-3', versionNo: 3, batchCode: 'B', crabCode: 'C-1', sessionNo: 'S-1' })
  const res = measurementsOf(session, { values: [], decision: d })
  expect(grading.valuesRecorded(res, lock, { weightG: 405, expectedDecisionNo: 'G-2', expectedVersionNo: 2 }, 'G-2')).toBe(true)
  expect(grading.valuesRecorded(res, lock, { weightG: 405, expectedDecisionNo: 'G-1', expectedVersionNo: 1 }, 'G-1')).toBe(false)
})

test('L3-10: hộp thước kẹp gửi phiên bản đang mở, chặn số ngoài khoảng của API và khoá khi bản đã đổi', async ({ page, api }) => {
  await page.clock.install()
  const server = new GradingServer(api)
  server.waiting('CUB001')
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  const openCaliper = async () => {
    await page.getByText('Số đo, AI và lượt đo').click()
    await button(page, 'Nhập thước kẹp').click()
  }
  await openCaliper()
  const dialog = page.getByRole('dialog', { name: 'Thước kẹp CUB001' })
  const save = dialog.getByRole('button', { name: 'Ghi số đo' })
  const field = dialog.getByLabel('Dài mai (CL)')
  for (const bad of ['2', '25', '8,123']) {
    await field.fill(bad)
    await expect(save, `dài mai ${bad}`).toBeDisabled()
  }
  await field.fill('8,4')
  await expect(save).toBeEnabled()

  server.otherWindow('MS-1', { weightG: 390 })
  await page.clock.fastForward(21_000)
  await expect(dialog.getByText(CONFLICT)).toBeVisible()
  await expect(save).toBeDisabled()
  expect(sentValues(api)).toEqual([])
  await dialog.getByRole('button', { name: 'Xem bản mới' }).click()
  await expect(dialog).toHaveCount(0)

  await page.clock.runFor(1000)
  const latest = server.current()[0]
  await openCaliper()
  await field.fill('8,4')
  await save.click()
  await expect(dialog).toHaveCount(0)
  expect(sentValues(api)).toEqual([{ carapaceLengthCm: 8.4, carapaceWidthCm: null, edgeBandMm: null, ...versionOf(latest) }])
})

/* ---------- bổ sung số đo cho lượt trạm ---------- */

/** Lượt trạm của CUB001 đã có đề xuất, mở từ lịch sử cân theo lô. */
async function openStationSession(page: Page, server: GradingServer) {
  await page.goto(PAGE)
  await weighTab(page).click()
  await button(page, 'Xem lượt cân').first().click()
  await expect(page.getByRole('heading', { name: 'Cua CUB001' })).toBeVisible()
  return server.current()[0]
}

test('L3-10: bổ sung thước kẹp cho lượt trạm gửi kèm phiên bản; bản đã đổi thì báo và cho xem lại', async ({ page, api }) => {
  const server = new GradingServer(api, { stations: true })
  const no = server.atStation('CUB001')
  server.record(no, { weightG: 420 })
  const seen = await openStationSession(page, server)
  const field = page.getByRole('textbox', { name: /^Chiều dài mai/ })
  const save = button(page, 'Ghi số đo')
  await field.fill('8,4')
  server.otherWindow(no, { carapaceLengthCm: 7.5 })
  await save.click()
  await expect(page.getByText(CONFLICT)).toBeVisible()
  await expect(save).toBeDisabled()
  expect(server.current()[0].carapaceLengthCm).toBe(7.5)

  await button(page, 'Xem bản mới').click()
  await expect(field).toHaveValue('')
  const latest = server.current()[0]
  await field.fill('8,4')
  await save.click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã ghi số đo.' })).toBeVisible()
  expect(sentValues(api)).toEqual([
    { weightG: null, carapaceLengthCm: 8.4, carapaceWidthCm: null, edgeBandMm: null, ...versionOf(seen) },
    { weightG: null, carapaceLengthCm: 8.4, carapaceWidthCm: null, edgeBandMm: null, ...versionOf(latest) },
  ])
})

test('L2-09: con đã chuyển người thứ hai thì lượt đo chỉ xem, không còn ô sửa số', async ({ page, api }) => {
  const server = new GradingServer(api, { stations: true })
  const no = server.atStation('CUB001')
  server.record(no, { weightG: 420, carapaceLengthCm: 8 })
  server.hold(server.current()[0].decisionNo, 'Mai mềm')
  await openStationSession(page, server)
  await expect(page.getByText('Đã chuyển người kiểm thứ hai nên không sửa số đo', { exact: false })).toBeVisible()
  await expect(button(page, 'Ghi số đo')).toHaveCount(0)
})
