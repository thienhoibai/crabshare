/* Cân tay và duyệt từng con khi thu hoạch (/qc/grading/:batchCode → Cân cua → Cân tay, WF-03): cân con nào duyệt con đó trên cùng một thẻ,
   máy chủ xác nhận xong mới gợi ý con kế tiếp và không tự mở lượt. Mã QC-xx theo bảng kiểm thử của tài liệu bàn giao.
   Máy chủ giả giữ trạng thái (support/manualGrading.ts); các ca này không thay cho kiểm thử backend trên database. */
import type { Locator } from '@playwright/test'
import {
  byBox, candidatesOf, latestValues, newerOf, progressOf, valuesRecorded,
} from '../src/features/qc/manualGrading'
import { ruleSizeRange } from '../src/shared/lib/weightRange'
import { expect, paged, photo, reply, signIn, test, type Page } from './support/app'
import { CODE, GradingServer, LIST, PAGE, SESSIONS, crabs, ruleSetV4, versionOf } from './support/manualGrading'
import { crabOf, decisionOf, deviceOf, measurementsOf, sessionOf } from './support/operator'
import { ME, OTHER_QC, mockQc, pick, taskSecondA } from './support/qc'

const main = (page: Page) => page.getByRole('main')
/** Mã và hộp ở đầu thẻ. */
const head = (page: Page) => main(page).locator('h2.qc-code')
const weight = (page: Page) => page.getByRole('textbox', { name: /^Khối lượng/ })
const length = (page: Page) => page.getByRole('textbox', { name: /^Chiều dài mai/ })
const button = (scope: Page | Locator, name: string | RegExp) => scope.getByRole('button', { name, exact: typeof name === 'string' })
const progress = (page: Page) => page.getByLabel('Tiến độ phân hạng')
const toast = (page: Page, text: string) => page.getByRole('status').filter({ hasText: text })
const posts = (api: { writes(): string[] }) => api.writes()

/** Mở lượt của con đang gợi ý, nhập số rồi xem đề xuất. */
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

/* ---------- vai và một thẻ ---------- */

test('QC-01: người chỉ kiểm lần hai và người chưa điểm danh không mở được lượt cân', async ({ page, api }) => {
  new GradingServer(api)
  let arrived = false
  api.get('/api/qc/tasks', () => (arrived ? [{ ...taskSecondA, batchCode: CODE }] : [{ ...taskSecondA, kind: 'GradingSession', targetType: 'Batch', batchCode: CODE, arrivedAt: null }]))
  await page.goto(PAGE)
  await expect(button(page, 'Tôi đã có mặt tại trại')).toBeVisible()
  await expect(button(page, 'Cân con này')).toHaveCount(0)
  arrived = true
  await page.reload()
  await expect(page.getByRole('tab', { name: /^Chờ duyệt/ })).toBeVisible()
  await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveCount(0)
  expect(posts(api)).toEqual([])
})

test('QC-02: trại có trạm mà cân tay thì chỉ một thẻ tay, không hỏi trạm và không kèm lịch sử', async ({ page, api }) => {
  new GradingServer(api, { stations: true })
  await page.goto(PAGE)
  await expect(button(page, 'Dùng trạm ST-01 để cân lô này')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Lịch sử cân theo lô' })).toBeVisible()
  await page.getByRole('tab', { name: 'Cân tay' }).click()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(main(page).locator('.op-panel')).toHaveCount(1)
  await expect(page.getByRole('heading', { name: 'Lịch sử cân theo lô' })).toHaveCount(0)
  await expect(page.getByText(/trạm/i).filter({ visible: true })).toHaveText(['Cân bằng trạm'])

  await button(page, 'Cân con này').click()
  await expect(weight(page)).toBeFocused()
  // Đang nhập thì ẩn cả bộ chọn cua lẫn cách cân.
  await expect(page.getByRole('tab', { name: 'Cân tay' })).toHaveCount(0)
  await expect(main(page).getByRole('combobox')).toHaveCount(0)
  await expect(main(page).locator('.op-panel')).toHaveCount(1)
  expect(posts(api)).toEqual([`POST ${SESSIONS}`])
})

/* ---------- cân, xem đề xuất, duyệt ---------- */

test('QC-03, QC-04: cân 420 g xem đề xuất trên cùng thẻ, duyệt đúng quyết định rồi gợi ý con kế tiếp mà không mở lượt', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(4) })
  const old = server.waiting('CUB004')
  await page.goto(PAGE)
  await page.getByRole('tab', { name: /^Cân cua/ }).click()
  await expect(progress(page)).toHaveText('Đã chốt 0/4Chưa cân 3Chờ duyệt 1')
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await weigh(page, '420')

  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(head(page)).toBeFocused()
  await expect(main(page).locator('.qc-measured')).toHaveText('420 gMai 8,2 cmTừ 400 g')
  await expect(page.getByLabel('Hạng QC')).toHaveValue('G1')
  await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveAttribute('aria-selected', 'true')
  await expect(weight(page)).toHaveCount(0)
  expect(api.sent('POST', SESSIONS).map((c) => c.body)).toEqual([{ crabCode: 'CUB001', procedure: 'Manual', stationCode: null }])
  expect(api.sent('POST', `${SESSIONS}/MS-2/values`).map((c) => c.body)).toEqual([{ weightG: 420, carapaceLengthCm: 8.2, carapaceWidthCm: null, edgeBandMm: null }])
  expect(posts(api)).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-2/values`])

  const mine = server.current().find((d) => d.crabCode === 'CUB001')!
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(toast(page, 'Đã duyệt CUB001 · 420 g · Đạt')).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await expect(button(page, 'Cân con này')).toBeEnabled()
  await expect(progress(page)).toHaveText('Đã chốt 1/4Chưa cân 2Chờ duyệt 1')
  expect(api.sent('POST', /\/approve$/).map((c) => [c.path, c.body])).toEqual([[`/api/grade-decisions/${mine.decisionNo}/approve`, { finalGrade: 'G1', sensoryNote: null, reason: null }]])
  expect(server.decision(old.decisionNo).status).toBe('Draft')
  // Không mở ngầm lượt cho con tiếp theo.
  expect(api.sent('POST', SESSIONS)).toHaveLength(1)
})

test('QC-05: đổi con rồi cân ba con liên tiếp, không lẫn số đo, lý do hay ghi chú và không qua Chờ duyệt', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(4) })
  await page.goto(PAGE)
  await button(page, 'Đổi con').click()
  await page.getByLabel('Chọn con cua').selectOption('CUB003')
  await expect(head(page)).toHaveText('Hộp 0043 · CUB003')
  await weigh(page, '260', '7')
  await page.getByLabel('Hạng QC').selectOption('BELOW')
  await page.getByLabel('Lý do hạ hạng').fill('Mai mềm')
  await page.getByText('Ghi chú cảm quan và gạch (tuỳ chọn)').click()
  await page.getByLabel('Ghi chú cảm quan', { exact: true }).fill('Yếu càng trái')
  await button(page, 'Duyệt và cân con tiếp').click()

  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await button(page, 'Cân con này').click()
  await expect(weight(page)).toHaveValue('')
  await expect(length(page)).toHaveValue('')
  await weight(page).fill('420')
  await length(page).fill('8,2')
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByLabel('Hạng QC')).toHaveValue('G1')
  await expect(page.getByLabel('Lý do hạ hạng')).toHaveCount(0)
  await expect(page.getByLabel('Ghi chú cảm quan', { exact: true })).toHaveValue('')
  await button(page, 'Duyệt và cân con tiếp').click()

  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await weigh(page, '301', '7,4')
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(head(page)).toHaveText('Hộp 0044 · CUB004')
  expect(server.current().map((d) => [d.crabCode, d.weightG, d.finalGrade, d.reason])).toEqual([
    ['CUB003', 260, 'BELOW', 'Mai mềm'], ['CUB001', 420, 'G1', null], ['CUB002', 301, 'G1', null],
  ])
  expect(api.sent('POST', /\/approve$/).map((c) => c.body)).toEqual([
    { finalGrade: 'BELOW', sensoryNote: 'Yếu càng trái', reason: 'Mai mềm' },
    { finalGrade: 'G1', sensoryNote: null, reason: null }, { finalGrade: 'G1', sensoryNote: null, reason: null },
  ])
  await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveAttribute('aria-selected', 'true')
})

/* ---------- nhập số ---------- */

test('QC-06: số sai báo đúng trường và không gửi; số sát biên gửi đúng đơn vị', async ({ page, api }) => {
  new GradingServer(api)
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  const submit = button(page, 'Xem đề xuất')
  await submit.click()
  await expect(page.getByText('Nhập khối lượng cân được.')).toBeVisible()
  await expect(weight(page)).toBeFocused()

  for (const [field, text, error] of [
    [weight(page), '29,9', /Khối lượng.*30/], [weight(page), '1501', /1\.500/], [weight(page), '420,55', /tối đa 1 chữ số sau dấu phẩy/],
    [length(page), '2,9', /Chiều dài mai.*3/], [length(page), '8,2,1', 'Số chưa đúng, nhập dạng 8,2.'], [length(page), '82', /20/],
  ] as const) {
    await weight(page).fill('420')
    await length(page).fill('8,2')
    await field.fill(text)
    await submit.click()
    await expect(field).toHaveAttribute('aria-invalid', 'true')
    await expect(main(page).locator('.op-field').filter({ has: page.locator('[aria-invalid="true"]') })).toContainText(error)
  }
  await length(page).fill('8,2')
  await page.getByText('Số đo bổ sung').click()
  await page.getByLabel('Chiều rộng mai').fill('8,2')
  await submit.click()
  await expect(page.getByText(/chiều rộng phải lớn hơn chiều dài/)).toBeVisible()
  expect(api.sent('POST', /\/values$/)).toEqual([])

  await weight(page).fill('30')
  await length(page).fill('3')
  await page.getByLabel('Chiều rộng mai').fill('4')
  // Dải mép 0 khác với bỏ trống.
  await page.getByLabel('Dải mép khi soi đỏ').fill('0')
  await submit.click()
  await expect(button(page, 'Đo lại')).toBeVisible()
  expect(api.sent('POST', /\/values$/).map((c) => c.body)).toEqual([{ weightG: 30, carapaceLengthCm: 3, carapaceWidthCm: 4, edgeBandMm: 0 }])
})

test('QC-07: khoảng cân theo đúng biên và phiên bản quy tắc của quyết định; không có quy tắc thì cho tải lại, không hiện chữ cỡ', async ({ page, api }) => {
  const server = new GradingServer(api)
  // Bộ đang áp dụng là phiên bản 5; lô này dùng phiên bản 4 nên không được lấy khoảng của bản 5.
  const v5 = { ...ruleSetV4, id: 5, versionNo: 5, rules: ruleSetV4.rules.map((r) => (r.resultLabel === 'XXL' ? { ...r, lowerBound: 450 } : r)) }
  const v4 = { ...ruleSetV4, status: 'Retired' }
  // Như backend: bộ đã ngừng áp dụng chỉ có khi hỏi kèm includeRetired. Lần đầu máy chủ lỗi nên chưa có khoảng cân.
  let down = true
  api.get('/api/grading/standards', ({ query }) => (down ? reply(503) : [{
    standardCode: 'X', revision: '1', issuer: 'X', scope: 'X', effectiveFrom: '2026-08-01', note: null, ruleSets: query.includeRetired === 'true' ? [v4, v5] : [v5],
  }]))
  await page.goto(PAGE)
  await weigh(page, '400')
  await expect(main(page).locator('.qc-measured')).toContainText('400 g')
  await expect(main(page).locator('.qc-measured')).toContainText('Chưa tải được khoảng cân')
  await expect(main(page)).not.toContainText(/XXL|Size/)
  // Bấm lúc máy chủ còn lỗi: trang tự thử lại, nên cho máy chủ hồi phục trước thì nút có thể biến mất ngay khi đang bấm.
  await button(page, 'Tải lại').click()
  down = false
  await expect(main(page).locator('.qc-measured')).toContainText('Từ 400 g')
  await button(page, 'Đo lại').click()
  await weight(page).fill('249,9')
  await length(page).fill('6,8')
  await button(page, 'Xem đề xuất').click()
  await expect(main(page).locator('.qc-measured')).toContainText('200–<250 g')
  expect(server.decisions).toHaveLength(2)
})

test('QC-08, QC-09: đo lại giữ lượt cũ, chỉ gửi số đã đổi và chỉ duyệt được bản mới; bỏ sửa hay xoá trắng không tạo phiên bản', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Đo lại').click()
  await expect(weight(page)).toHaveValue('420')
  await expect(length(page)).toHaveValue('8,2')
  await expect(button(page, /^Duyệt/)).toHaveCount(0)
  await expect(button(page, 'Xem đề xuất')).toBeDisabled()
  await length(page).fill('')
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByText('Nhập giá trị thay thế hoặc bỏ sửa.')).toBeVisible()
  await button(page, 'Bỏ sửa').click()
  await expect(main(page).locator('.qc-measured')).toContainText('420 g')
  expect(server.decisions).toHaveLength(1)

  await button(page, 'Đo lại').click()
  await expect(length(page)).toHaveValue('8,2')
  await weight(page).fill('405')
  await button(page, 'Xem đề xuất').click()
  await expect(main(page).locator('.qc-measured')).toHaveText('405 gMai 8,2 cmTừ 400 g')
  expect(api.sent('POST', `${SESSIONS}/MS-1/values`).at(-1)!.body)
    .toEqual({ weightG: 405, carapaceLengthCm: null, carapaceWidthCm: null, edgeBandMm: null, ...versionOf(server.decisions[0]) })
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(toast(page, 'Đã duyệt CUB001 · 405 g · Đạt')).toBeVisible()
  expect(server.decisions.map((d) => [d.decisionNo, d.sessionNo, d.weightG, d.status])).toEqual([['GD-1', 'MS-1', 420, 'Superseded'], ['GD-2', 'MS-1', 405, 'Approved']])
  await expect(progress(page)).toHaveText('Đã chốt 1/3Chưa cân 2Chờ duyệt 0')
})

/* ---------- phán quyết ---------- */

test('QC-10: hạ hạng phải có lý do, không nâng vượt đề xuất, duyệt Chưa đạt tính là đã duyệt', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await page.getByLabel('Hạng QC').selectOption('BELOW')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeDisabled()
  await page.getByLabel('Lý do hạ hạng').fill('Ốp càng')
  await button(page, 'Duyệt và cân con tiếp').click()

  await weigh(page, '300', '9')
  await expect(main(page)).toContainText('Chưa đạt vì')
  await expect(page.getByLabel('Hạng QC').getByRole('option')).toHaveText(['Chưa đạt'])
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(progress(page)).toHaveText('Đã chốt 2/3Chưa cân 1Chờ duyệt 0')
  expect(server.count('Approved')).toBe(2)
  expect(server.count('Rejected')).toBe(0)
})

test('QC-11: thiếu chiều dài mai thì khoá duyệt và dẫn tới đúng ô; đo bổ sung xong mới duyệt được', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420', null)
  await expect(page.getByText('Chưa duyệt được: quy tắc của lô cần chiều dài mai đo bằng thước kẹp.')).toBeVisible()
  await expect(button(page, /^Duyệt/)).toHaveCount(0)
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await button(page, 'Nhập chiều dài mai').click()
  await expect(length(page)).toBeFocused()
  await length(page).fill('8,2')
  await length(page).press('Enter')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  expect(server.current().map((d) => [d.versionNo, d.status])).toEqual([[2, 'Draft']])
  expect(api.sent('POST', /\/(approve|hold|reject)$/)).toEqual([])
})

test('QC-11, QC-12: cua gạch chưa có hạng thì QC tự chọn mức gạch và hạng; đổi mức gạch lọc lại hạng', async ({ page, api }) => {
  const server = new GradingServer(api, { crabType: 'RoeCrab', rules: { ...ruleSetV4, crabType: 'RoeCrab', rules: ruleSetV4.rules.filter((r) => r.ruleKind === 'Size').concat({ id: 90, ruleKind: 'Sensory', metric: 'EdgeBandMm', lowerBound: null, upperBound: 4, unit: 'mm', resultLabel: 'G1', boundary: 'BothInclusive', sortOrder: 1, note: null }) } })
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  // Quy tắc cần dải mép thì ô đó mở sẵn.
  await expect(page.getByLabel('Dải mép khi soi đỏ')).toBeVisible()
  await weight(page).fill('420')
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByLabel('Hạng QC')).toHaveValue('')
  const approve = button(page, 'Duyệt và cân con tiếp')
  await page.getByLabel('Hạng QC').selectOption('G1')
  await expect(approve).toBeDisabled()
  await pick(page.getByRole('main'), 'Phán quyết gạch cua (QC)', 'Gạch ít')
  await expect(page.getByLabel('Hạng QC')).toHaveValue('BELOW')
  await expect(page.getByLabel('Hạng QC').getByRole('option')).toHaveText(['Chưa đạt'])
  await pick(page.getByRole('main'), 'Phán quyết gạch cua (QC)', 'Gạch nhiều (Đầy)')
  await page.getByLabel('Hạng QC').selectOption('G1')
  await approve.click()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  expect(api.sent('POST', /\/approve$/).map((c) => c.body)).toEqual([{ finalGrade: 'G1', roeAssessment: 'High', sensoryNote: null, reason: null }])
  expect(server.count('Approved')).toBe(1)
})

test('QC-13, QC-14: giữ lại chỉ đi tiếp khi máy chủ ghi nhận; thiếu người kiểm thứ hai hoặc đóng hộp thì ở nguyên con', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.hasSecondQc = false
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Giữ lại kiểm thêm').click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: /^Giữ lại/ })).toBeDisabled()
  await dialog.getByRole('button', { name: 'Đóng', exact: true }).first().click()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await button(page, 'Giữ lại kiểm thêm').click()
  await dialog.getByRole('textbox').fill('  Mai mềm bất thường ')
  await dialog.getByRole('button', { name: /^Giữ lại/ }).click()
  await expect(dialog.getByText('Chưa có nhân viên kiểm phẩm thứ hai để phân việc.')).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(progress(page)).toHaveText('Đã chốt 0/3Chưa cân 2Chờ duyệt 1')

  server.hasSecondQc = true
  await dialog.getByRole('button', { name: /^Giữ lại/ }).click()
  await expect(toast(page, 'Đã giữ lại, chờ người kiểm thứ hai.')).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await expect(progress(page)).toHaveText('Đã chốt 0/3Chưa cân 2Chờ duyệt 1')
  expect(api.sent('POST', /\/hold$/).at(-1)!.body).toEqual({ reason: 'Mai mềm bất thường' })
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await expect(page.getByText('Bạn đã giữ lại con này. Chờ người kiểm thứ hai.')).toBeVisible()
  await expect(button(page, /^Duyệt|^Loại bỏ/)).toHaveCount(0)
})

test('QC-15: loại bỏ phải đủ tình trạng, lý do, ảnh; ca hợp lệ gửi multipart đúng con rồi mới sang con khác', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Loại bỏ').click()
  const dialog = page.getByRole('dialog')
  const confirm = dialog.getByRole('button', { name: /^Loại bỏ/ })
  await pick(dialog, 'Tình trạng', 'Còn sống, khoẻ')
  await pick(dialog, 'An toàn thực phẩm', 'An toàn')
  await dialog.getByRole('textbox').fill('Gãy càng')
  await dialog.getByLabel('Chụp ảnh').setInputFiles(photo('cua.png'))
  await expect(confirm).toBeDisabled()
  await pick(dialog, 'Tình trạng', 'Yếu nặng')
  await expect(confirm).toBeEnabled()
  await dialog.getByRole('textbox').fill('  ')
  await expect(confirm).toBeDisabled()
  await dialog.getByRole('textbox').fill('Gãy càng, yếu')
  await confirm.click()
  await expect(toast(page, 'Đã loại bỏ CUB001.')).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await button(page, 'Đổi con').click()
  await expect(page.getByLabel('Chọn con cua').getByRole('option')).toHaveText(['Hộp 0042 · CUB002', 'Hộp 0043 · CUB003'])
  const [sent] = api.sent('POST', /\/reject$/)
  expect(sent).toMatchObject({ path: '/api/grade-decisions/GD-1/reject', multipart: true, body: { LiveStatus: 'Weak', FoodSafety: 'Pass', Reason: 'Gãy càng, yếu', Photo: 'file:cua.png' } })
  expect(server.count('Rejected')).toBe(1)
})

/* ---------- chống bấm nhầm, gửi trùng ---------- */

test('QC-16: Enter chỉ sang ô kế hoặc xem đề xuất; nhấn đúp không tự duyệt, không tự mở lượt và không gửi trùng', async ({ page, api }) => {
  new GradingServer(api)
  await page.goto(PAGE)
  await expect(button(page, 'Cân con này')).toBeEnabled()
  await button(page, 'Cân con này').dblclick()
  await weight(page).fill('420')
  await weight(page).press('Enter')
  await expect(length(page)).toBeFocused()
  await length(page).fill('8,2')
  await button(page, 'Xem đề xuất').dblclick()
  await expect(head(page)).toBeFocused()
  await page.keyboard.press('Enter')
  await page.keyboard.type('CUB001')
  await page.keyboard.press('Enter')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  expect(posts(api)).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-1/values`])

  await button(page, 'Duyệt và cân con tiếp').dblclick()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await expect(button(page, 'Cân con này')).toBeEnabled()
  expect(posts(api)).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-1/values`, 'POST /api/grade-decisions/GD-1/approve'])
})

test('QC-16: tự tải lại định kỳ không xoá số đang nhập và không đổi hạng đang chọn', async ({ page, api }) => {
  await page.clock.install()
  new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await button(page, 'Cân con này').click()
  await weight(page).fill('420')
  await length(page).fill('8,')
  const before = api.sent('GET', `/api/batches/${CODE}/grading`).length
  await page.clock.fastForward(25_000)
  await expect.poll(() => api.sent('GET', `/api/batches/${CODE}/grading`).length).toBeGreaterThan(before)
  await expect(weight(page)).toHaveValue('420')
  await expect(length(page)).toHaveValue('8,')
  await length(page).fill('8,2')
  await button(page, 'Xem đề xuất').click()
  await page.getByLabel('Hạng QC').selectOption('BELOW')
  await page.getByLabel('Lý do hạ hạng').fill('Mai mềm')
  await page.clock.fastForward(25_000)
  await expect(page.getByLabel('Hạng QC')).toHaveValue('BELOW')
  await expect(page.getByLabel('Lý do hạ hạng')).toHaveValue('Mai mềm')
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
})

/* ---------- khôi phục ---------- */

test('QC-17: tải lại trang quay về đúng lượt Open, rồi đúng quyết định đã có; không mở thêm lượt, không ghi lại số', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await button(page, 'Đổi con').click()
  await page.getByLabel('Chọn con cua').selectOption('CUB002')
  await button(page, 'Cân con này').click()
  await expect(weight(page)).toBeVisible()
  await page.reload()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await weight(page).fill('420')
  await length(page).fill('8,2')
  await button(page, 'Xem đề xuất').click()
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeVisible()
  await page.reload()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await expect(main(page).locator('.qc-measured')).toContainText('420 g')
  expect(posts(api)).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-1/values`])
  // Bộ nhớ tạm chỉ có mã tham chiếu, không có số đo hay kết quả duyệt.
  const saved = await page.evaluate(() => Object.entries(sessionStorage).filter(([k]) => k.startsWith('crabshare-manual-grading')))
  expect(saved.map(([k, v]) => [k, JSON.parse(v)])).toEqual([[`crabshare-manual-grading:${ME}:${CODE}`, { batchCode: CODE, crabCode: 'CUB002', sessionNo: 'MS-1', slotCode: '0042' }]])

  // Cửa sổ khác đã chốt trong lúc tải lại: báo thật, không cho duyệt nữa.
  server.approve('GD-1', { finalGrade: 'G1' })
  await page.reload()
  await expect(page.getByText('Con này đã được xử lý: Đã duyệt hạng · Đạt.')).toBeVisible()
  await button(page, 'Cân con khác').click()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
})

test('QC-17: chuyển tab khi có số chưa gửi thì hỏi lại; nhiều lượt dở thì cho chọn theo mã', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.open('CUB003')
  server.open('CUB002')
  await page.goto(PAGE)
  await expect(page.getByText('Còn 2 lượt cân tay chưa xong. Chọn đúng con đang cầm để tiếp tục.')).toBeVisible()
  await page.getByLabel('Chọn con cua').selectOption('CUB003')
  await button(page, 'Tiếp tục cân con này').click()
  await expect(head(page)).toHaveText('Hộp 0043 · CUB003')
  await weight(page).fill('420')
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  const dialog = page.getByRole('dialog', { name: 'Bỏ số đo chưa lưu?' })
  await dialog.getByRole('button', { name: 'Ở lại' }).click()
  await expect(weight(page)).toHaveValue('420')
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await dialog.getByRole('button', { name: 'Rời đi' }).click()
  await expect(page.getByText('Không có con nào chờ duyệt')).toBeVisible()
  await page.getByRole('tab', { name: /^Cân cua/ }).click()
  await expect(head(page)).toHaveText('Hộp 0043 · CUB003')
  await expect(weight(page)).toHaveValue('')
  expect(posts(api)).toEqual([])
})

test('QC-18: mất phản hồi sau khi máy chủ đã ghi số hoặc đã duyệt thì đọc lại và đi tiếp, không gửi lần hai', async ({ page, api }) => {
  const server = new GradingServer(api)
  api.post(`${SESSIONS}/MS-1/values`, ({ body }) => { server.record('MS-1', body as object); return reply(504) })
  await page.goto(PAGE)
  await weigh(page, '420')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  // Rớt kết nối thật: máy chủ xử lý xong nhưng trình duyệt không nhận được gì.
  await page.route('**/api/grade-decisions/GD-1/approve', async (route) => { server.approve('GD-1', { finalGrade: 'G1' }); await route.abort('connectionreset') })
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(toast(page, 'Đã duyệt CUB001 · 420 g · Đạt')).toHaveCount(1)
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  expect(api.sent('POST', /\/values$/)).toHaveLength(1)
  expect(server.decisions).toHaveLength(1)
})

test('QC-18: mất phản hồi mà máy chủ chưa ghi thì cho QC gửi lại có chủ đích; chưa đọc lại được thì khoá', async ({ page, api }) => {
  const server = new GradingServer(api)
  let fail = true
  api.post('/api/grade-decisions/GD-1/approve', ({ body }) => (fail ? reply(503) : server.approve('GD-1', body as { finalGrade: string })))
  api.get('/api/grade-decisions/GD-1', () => (offline ? reply(503) : server.decision('GD-1')))
  let offline = true
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(page.getByText('Mất kết nối, chưa rõ máy chủ đã ghi hay chưa.', { exact: false })).toBeVisible()
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeDisabled()
  await expect(button(page, 'Loại bỏ')).toBeDisabled()
  offline = false
  await button(page, 'Kiểm tra lại').click()
  await expect(page.getByText('máy chủ chưa ghi nhận thao tác vừa rồi', { exact: false })).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  expect(api.sent('POST', /\/approve$/)).toHaveLength(1)
  fail = false
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  expect(api.sent('POST', /\/approve$/)).toHaveLength(2)
  expect(server.count('Approved')).toBe(1)
})

test('QC-18: mất phản hồi khi mở lượt thì tìm lượt đang mở của đúng con trước khi cho mở lại', async ({ page, api }) => {
  const server = new GradingServer(api)
  api.post(SESSIONS, ({ body }) => { server.open((body as { crabCode: string }).crabCode); return reply(504) })
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  await expect(weight(page)).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  expect(api.sent('POST', SESSIONS)).toHaveLength(1)
  expect(server.sessions.size).toBe(1)
})

test('ghi xong mà tải lại danh sách lỗi thì báo đã ghi nhận, chỉ cho tải lại, không gợi ý con vừa duyệt', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await weigh(page, '420')
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  let down = true
  const guard = (value: () => unknown) => () => (down ? reply(503) : value())
  api.get(`/api/batches/${CODE}/grading`, guard(() => server.summary()))
  api.get(`/api/batches/${CODE}/grade-decisions`, guard(() => server.current()))
  api.get(`/api/batches/${CODE}/crab-units`, guard(() => server.crabs))
  await button(page, 'Duyệt và cân con tiếp').click()
  await expect(page.getByText('Đã ghi nhận, đang tải lại danh sách.', { exact: false })).toBeVisible({ timeout: 10_000 })
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  down = false
  await button(page, 'Tải lại danh sách').click()
  await expect(page.getByText('Đã ghi nhận, đang tải lại danh sách.', { exact: false })).toHaveCount(0)
  await expect(progress(page)).toHaveText('Đã chốt 1/3Chưa cân 2Chờ duyệt 0')
  expect(api.sent('POST', /\/approve$/)).toHaveLength(1)
})

test('QC-19: cửa sổ khác đo lại hoặc chốt thì khoá bản đang xem, phải mở bản mới mới duyệt tiếp', async ({ page, api }) => {
  await page.clock.install()
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await weigh(page, '420')
  await page.clock.runFor(1000)
  await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
  server.otherWindow('MS-1', { weightG: 280 })
  await page.clock.fastForward(21_000)
  await expect(page.getByText('Con này vừa có bản đề xuất mới.', { exact: false })).toBeVisible()
  await expect(button(page, /^Duyệt/)).toHaveCount(0)
  await button(page, 'Xem bản mới').click()
  await expect(main(page).locator('.qc-measured')).toContainText('280 g')

  // Bấm duyệt đúng lúc bản vừa bị thay: máy chủ từ chối, màn hình tải bản mới.
  await page.clock.runFor(1000)
  server.otherWindow('MS-1', { weightG: 290 })
  await button(page, 'Duyệt và cân con tiếp').click()
  await button(page, 'Xem bản mới').click()
  await expect(main(page).locator('.qc-measured')).toContainText('290 g')
  expect(server.count('Approved')).toBe(0)

  server.approve('GD-3', { finalGrade: 'G1' })
  await page.clock.fastForward(21_000)
  await expect(page.getByText('Con này đã được xử lý: Đã duyệt hạng · Đạt.')).toBeVisible()
  await expect(button(page, /^Duyệt/)).toHaveCount(0)
})

test('QC-19: bản mới nằm ở lượt khác thì báo xung đột, không dùng số của lượt này để duyệt', async ({ page, api }) => {
  await page.clock.install()
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await weigh(page, '420')
  await expect(button(page, 'Đo lại')).toBeVisible()
  server.waiting('CUB001', 350)
  await page.clock.fastForward(21_000)
  await expect(page.getByText('Con này đã có số đo mới ở lượt khác.', { exact: false })).toBeVisible()
  await expect(button(page, /^Duyệt/)).toHaveCount(0)
  await button(page, 'Mở bản mới').click()
  await expect(page.getByRole('tab', { name: /^Chờ duyệt/ })).toHaveAttribute('aria-selected', 'true')
  await expect(main(page)).toContainText('350 g')
  // Từ Chờ duyệt mở lại đúng lượt cân tay của con đó để đo lại.
  await button(page, 'Đo lại').click()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(main(page).locator('.qc-measured')).toContainText('350 g')
})

/* ---------- con cuối và kết thúc ---------- */

test('QC-20: con cuối vẫn hiện thẻ duyệt khi hết con chưa cân; còn con bị giữ thì dẫn tới Chờ duyệt', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(2) })
  const held = server.waiting('CUB001')
  server.hold(held.decisionNo, 'Mai mềm')
  await page.goto(PAGE)
  await page.getByRole('tab', { name: /^Cân cua/ }).click()
  await weigh(page, '420')
  await expect(progress(page)).toHaveText('Đã chốt 0/2Chưa cân 0Chờ duyệt 2')
  await expect(button(page, 'Duyệt con này')).toBeEnabled()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await button(page, 'Duyệt con này').click()
  await expect(page.getByText('Đã cân hết · Còn 1 con chờ duyệt')).toBeVisible()
  await expect(main(page)).not.toContainText(/đã bán|Đang bán/i)
  await button(page, 'Mở Chờ duyệt').click()
  await expect(main(page).getByText('CUB001', { exact: true })).toBeVisible()
})

test('QC-21, QC-22: 29/30 thành 30/30 khi duyệt con cuối; giữ nguyên trạng thái lô do máy chủ trả, web không đổi giai đoạn', async ({ page, api }) => {
  const all = [...crabs(30), ...['CUB901', 'CUB902'].map((code) => crabOf(code, null, { batchCode: CODE, inventoryStatus: 'Dead' }))]
  const server = new GradingServer(api, { crabs: all })
  for (const c of all.slice(0, 29)) {
    const d = server.waiting(c.crabCode)
    if (Number(c.crabCode.slice(3)) <= 27) server.approve(d.decisionNo, { finalGrade: 'G1' })
    else server.reject(d.decisionNo, { Reason: 'Chết khi cân' })
  }
  await page.goto(PAGE)
  await expect(progress(page)).toHaveText('Đã chốt 29/30Chưa cân 1Chờ duyệt 0')
  await weigh(page, '420')
  await expect(progress(page)).toHaveText('Đã chốt 29/30Chưa cân 0Chờ duyệt 1')
  await button(page, 'Duyệt con này').click()
  await expect(progress(page)).toHaveText('Đã chốt 30/30Chưa cân 0Chờ duyệt 0')
  // Chốt xong thì máy chủ đóng việc cân; kết quả vẫn hiện, trạng thái lô chưa đổi thì vẫn ghi đúng như vậy.
  await expect(page.getByText('Đã phân hạng hết cua hiện có')).toBeVisible()
  const outcome = main(page).locator('.op-facts').last()
  await expect(outcome).toHaveText('Đã duyệt28Loại bỏ2Trạng thái lôĐang thu hoạch & phân hạng')
  expect(posts(api)).toEqual([`POST ${SESSIONS}`, `POST ${SESSIONS}/MS-30/values`, 'POST /api/grade-decisions/GD-30/approve'])
})

test('còn con chưa cân mà không thấy trong danh sách thì không báo xong giả', async ({ page, api }) => {
  const server = new GradingServer(api)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get(`/api/batches/${CODE}/grading`, { ...server.summary(), notMeasured: 2 })
  await page.goto(PAGE)
  await expect(page.getByText('Còn 2 con chưa cân nhưng chưa thấy trong danh sách.', { exact: false })).toBeVisible()
  await expect(page.getByText(/Đã cân hết|Đã phân hạng xong/)).toHaveCount(0)
  await expect(button(page, 'Tải lại danh sách')).toBeVisible()
})

/* ---------- trạm ---------- */

test('QC-23: con đang ở trạm không tự gợi ý; chuyển tay bị từ chối thì không mở lượt, huỷ xong mới mở', async ({ page, api }) => {
  const server = new GradingServer(api, { stations: true })
  const no = server.atStation('CUB001')
  await page.goto(PAGE)
  await page.getByRole('tab', { name: 'Cân tay' }).click()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await button(page, 'Đổi con').click()
  await page.getByLabel('Chọn con cua').selectOption('CUB001')
  await expect(page.getByText('Con CUB001 đang có lượt đo ở trạm ST-01. Bấm nút dưới để huỷ lượt đó và cân tay.')).toBeVisible()
  let refuse = true
  api.post(`${SESSIONS}/${no}/cancel`, () => (refuse ? reply(409, { status: 409, detail: 'Lượt đo đã nhận bản tin của trạm nên không huỷ được (BR-224).' }) : server.cancel(no)))
  await button(page, 'Chuyển sang cân tay').click()
  await expect(page.getByText('Không huỷ được lượt ở trạm: Lượt đo đã nhận bản tin của trạm nên không huỷ được.', { exact: false })).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  expect(api.sent('POST', SESSIONS)).toEqual([])
  refuse = false
  await button(page, 'Chuyển sang cân tay').click()
  await expect(weight(page)).toBeVisible()
  expect(posts(api)).toEqual([`POST ${SESSIONS}/${no}/cancel`, `POST ${SESSIONS}/${no}/cancel`, `POST ${SESSIONS}`])
})

test('QC-23: số của trạm về đúng lúc chuyển tay thì dừng ở đúng con, không nhảy sang con khác và không cho mở lượt tay', async ({ page, api }) => {
  const server = new GradingServer(api, { stations: true })
  const no = server.atStation('CUB001')
  await page.goto(PAGE)
  await page.getByRole('tab', { name: 'Cân tay' }).click()
  await button(page, 'Đổi con').click()
  await page.getByLabel('Chọn con cua').selectOption('CUB001')
  await expect(button(page, 'Chuyển sang cân tay')).toBeEnabled()
  server.arrive(no)
  await button(page, 'Chuyển sang cân tay').click()
  await expect(page.getByText('Không huỷ được lượt ở trạm:', { exact: false })).toBeVisible()
  await expect(page.getByText('Trạm đã nhận số của con này và đang xử lý.', { exact: false })).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0041 · CUB001')
  await expect(button(page, /cân tay|Cân con này/)).toHaveCount(0)
  expect(api.sent('POST', SESSIONS)).toEqual([])
  await button(page, 'Chọn con khác').click()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await expect(page.getByText('Không huỷ được lượt ở trạm:', { exact: false })).toHaveCount(0)
})

test('con QC đã chọn vừa được cân ở nơi khác thì báo rõ và giữ mã, không tự đổi sang con khác dưới tay', async ({ page, api }) => {
  await page.clock.install()
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await button(page, 'Đổi con').click()
  await page.getByLabel('Chọn con cua').selectOption('CUB003')
  server.waiting('CUB003')
  await page.clock.fastForward(21_000)
  await expect(page.getByText('Con này vừa có đề xuất ở nơi khác.', { exact: false })).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0043 · CUB003')
  await expect(button(page, 'Cân con này')).toHaveCount(0)
  await button(page, 'Mở Chờ duyệt').click()
  await expect(page.getByRole('tab', { name: /^Chờ duyệt/ })).toHaveAttribute('aria-selected', 'true')
  await expect(main(page).getByText('CUB003', { exact: true })).toBeVisible()
})

/* ---------- thao tác đang dở khi rời thẻ ---------- */

test('phản hồi mở lượt về muộn không chiếm thẻ của con khác đang làm', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(4) })
  server.waiting('CUB004')
  let release = () => {}
  const gate = new Promise<void>((resolve) => { release = resolve })
  api.post(SESSIONS, async ({ body }) => { const made = server.open((body as { crabCode: string }).crabCode); await gate; return made })
  await page.goto(PAGE)
  await page.getByRole('tab', { name: /^Cân cua/ }).click()
  await button(page, 'Cân con này').click()
  await expect.poll(() => api.sent('POST', SESSIONS).length).toBe(1)
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await button(page, 'Đo lại').click()
  await expect(head(page)).toHaveText('Hộp 0044 · CUB004')
  await button(page, 'Đo lại').click()
  await weight(page).fill('405')
  const answered = page.waitForResponse((r) => r.url().endsWith(SESSIONS) && r.request().method() === 'POST')
  release()
  await answered
  await page.waitForTimeout(300)
  await expect(head(page)).toHaveText('Hộp 0044 · CUB004')
  await expect(weight(page)).toHaveValue('405')
})

test('đang gửi phán quyết thì không đổi tab để gửi thêm lần nữa', async ({ page, api }) => {
  const server = new GradingServer(api)
  let release = () => {}
  const gate = new Promise<void>((resolve) => { release = resolve })
  api.post('/api/grade-decisions/GD-1/approve', async ({ body }) => { await gate; return server.approve('GD-1', body as { finalGrade: string }) })
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Duyệt và cân con tiếp').click()
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveAttribute('aria-selected', 'true')
  release()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
  await expect(page.getByRole('tab', { name: /^Chờ duyệt/ })).toHaveAttribute('aria-selected', 'true')
})

test('trại vừa được gắn trạm khi đang nhập số thì vẫn ở thẻ cân tay, không mất số', async ({ page, api }) => {
  await page.clock.install()
  new GradingServer(api)
  await page.goto(PAGE)
  await page.clock.runFor(1000)
  await button(page, 'Cân con này').click()
  await weight(page).fill('420')
  api.get(`/api/qc/batches/${CODE}/devices`, [deviceOf({ source: 'Real', borrowed: true, keyPrefix: '' })])
  const asked = api.sent('GET', `/api/qc/batches/${CODE}/devices`).length
  await page.clock.fastForward(31_000)
  await expect.poll(() => api.sent('GET', `/api/qc/batches/${CODE}/devices`).length).toBeGreaterThan(asked)
  await page.clock.runFor(500)
  await expect(weight(page)).toHaveValue('420')
})

test('ô sai nằm trong phần đã gập thì mở lại phần đó và đưa con trỏ tới ô', async ({ page, api }) => {
  new GradingServer(api)
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  await weight(page).fill('420')
  await page.getByText('Số đo bổ sung').click()
  await page.getByLabel('Chiều rộng mai').fill('99')
  await page.getByText('Số đo bổ sung').click()
  await expect(page.getByLabel('Chiều rộng mai')).toBeHidden()
  await button(page, 'Xem đề xuất').click()
  await expect(page.getByLabel('Chiều rộng mai')).toBeFocused()
  expect(api.sent('POST', /\/values$/)).toEqual([])
})

test('huỷ lượt xong thì con đó về danh sách chưa cân ngay, không mời tiếp tục lượt đã huỷ', async ({ page, api }) => {
  const server = new GradingServer(api)
  await page.goto(PAGE)
  await button(page, 'Cân con này').click()
  await expect(weight(page)).toBeVisible()
  await expect.poll(() => api.sent('GET', LIST).length).toBeGreaterThan(2)
  // Danh sách lượt mở tải lại rất chậm sau khi huỷ.
  api.post(`${SESSIONS}/MS-1/cancel`, () => { api.get(LIST, () => new Promise(() => {})); return server.cancel('MS-1') })
  await button(page, 'Hủy lượt').click()
  await page.getByRole('dialog').getByRole('button', { name: 'Huỷ lượt đo' }).click()
  await expect(toast(page, 'Đã huỷ lượt đo.')).toBeVisible()
  await expect(button(page, 'Cân con này')).toBeVisible()
  await expect(button(page, 'Tiếp tục cân con này')).toHaveCount(0)
})

test('QC-18: đóng hộp giữ lại khi chưa rõ kết quả thì đọc lại chứ không mở khoá nút Duyệt', async ({ page, api }) => {
  const server = new GradingServer(api)
  let offline = true
  api.post('/api/grade-decisions/GD-1/hold', ({ body }) => { server.hold('GD-1', (body as { reason: string }).reason); return reply(504) })
  api.get('/api/grade-decisions/GD-1', () => (offline ? reply(503) : server.decision('GD-1')))
  await page.goto(PAGE)
  await weigh(page, '420')
  await button(page, 'Giữ lại kiểm thêm').click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('textbox').fill('Mai mềm')
  await dialog.getByRole('button', { name: /^Giữ lại/ }).click()
  await expect(dialog.getByText('chưa rõ máy chủ đã ghi hay chưa', { exact: false })).toBeVisible()
  await dialog.locator('.op-modal__foot').getByRole('button', { name: 'Đóng' }).click()
  await expect(dialog.getByText('chưa rõ máy chủ đã ghi hay chưa', { exact: false })).toBeVisible()
  offline = false
  await dialog.locator('.op-modal__foot').getByRole('button', { name: 'Đóng' }).click()
  await expect(toast(page, 'Đã giữ lại, chờ người kiểm thứ hai.')).toBeVisible()
  await expect(head(page)).toHaveText('Hộp 0042 · CUB002')
  expect(api.sent('POST', /\/(hold|approve)$/)).toHaveLength(1)
})

for (const recorded of [true, false]) {
  test(`QC-18: loại một con đã duyệt mà mất phản hồi, máy chủ ${recorded ? 'đã ghi thì báo đã loại' : 'chưa ghi thì giữ ảnh và cho gửi lại'}`, async ({ page, api }) => {
    const server = new GradingServer(api)
    server.approve(server.waiting('CUB001').decisionNo, { finalGrade: 'G1' })
    let lost = true
    api.post('/api/grade-decisions/GD-1/reject', ({ body }) => {
      if (lost && !recorded) return reply(504)
      const done = server.reject('GD-1', body as { Reason: string })
      return lost ? reply(504) : done
    })
    await page.goto(PAGE)
    await page.getByRole('tab', { name: /^Đã xử lý/ }).click()
    await button(page, /CUB001/).click()
    await button(page, 'Loại bỏ').click()
    const dialog = page.getByRole('dialog')
    await pick(dialog, 'Tình trạng', 'Yếu nặng')
    await pick(dialog, 'An toàn thực phẩm', 'An toàn')
    await dialog.getByRole('textbox').fill('Yếu hẳn')
    await dialog.getByLabel('Chụp ảnh').setInputFiles(photo('cua.png'))
    const confirm = dialog.getByRole('button', { name: /^Loại bỏ/ })
    await confirm.click()
    if (!recorded) {
      await expect(dialog.getByText('máy chủ chưa ghi nhận thao tác vừa rồi', { exact: false })).toBeVisible()
      lost = false
      await confirm.click()
    }
    await expect(toast(page, 'Đã loại bỏ CUB001.')).toBeVisible()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', /\/reject$/)).toHaveLength(recorded ? 1 : 2)
    expect(server.count('Rejected')).toBe(1)
  })
}

/* ---------- màn hình và danh sách dài ---------- */

test('QC-24: hơn 100 lượt đang mở thì đọc đủ trang, không gợi ý con đã có lượt ở trang sau', async ({ page, api }) => {
  const server = new GradingServer(api, { crabs: crabs(131), stations: true })
  for (let i = 1; i <= 130; i++) server.atStation(`CUB${String(i).padStart(3, '0')}`)
  await page.goto(PAGE)
  await page.getByRole('tab', { name: 'Cân tay' }).click()
  await expect(head(page)).toHaveText('Hộp 0171 · CUB131')
  expect(api.sent('GET', LIST).filter((c) => c.query.pageSize === '100' && c.query.status === 'Open').map((c) => c.query.page)).toContain('2')
})

for (const width of [360, 390, 1280]) {
  test(`QC-24: rộng ${width} px không tràn ngang, nút chính bấm được ở cả hai bước`, async ({ page, api }) => {
    await page.setViewportSize({ width, height: width < 500 ? 740 : 800 })
    new GradingServer(api)
    await page.goto(PAGE)
    const fits = () => page.evaluate(() => document.documentElement.scrollWidth <= document.documentElement.clientWidth)
    await button(page, 'Cân con này').click()
    await expect(weight(page)).toHaveAttribute('inputmode', 'decimal')
    expect(await fits()).toBe(true)
    if (width < 500) expect((await button(page, 'Xem đề xuất').boundingBox())!.height).toBeGreaterThanOrEqual(48)
    await weight(page).fill('420')
    await length(page).fill('8,2')
    await button(page, 'Xem đề xuất').click()
    await expect(button(page, 'Duyệt và cân con tiếp')).toBeEnabled()
    expect(await fits()).toBe(true)
    // Nút cuối cuộn tới được và không bị thanh cố định che.
    for (const name of ['Duyệt và cân con tiếp', 'Đo lại', 'Giữ lại kiểm thêm', 'Loại bỏ']) await button(page, name).click({ trial: true })
  })
}

test('Đã xử lý: lịch sử lượt cân mở khi cần, chỉ xem', async ({ page, api }) => {
  const server = new GradingServer(api)
  server.approve(server.waiting('CUB001').decisionNo, { finalGrade: 'G1' })
  await page.goto(PAGE)
  await page.getByRole('tab', { name: /^Đã xử lý/ }).click()
  expect(api.sent('GET', LIST).filter((c) => c.query.pageSize === '20')).toEqual([])
  await button(page, 'Xem lịch sử lượt cân').click()
  await button(page, 'Xem lượt cân').click()
  await expect(page.getByRole('heading', { name: 'Cua CUB001' })).toBeVisible()
  await expect(button(page, /Ghi số đo|Huỷ lượt/)).toHaveCount(0)
  await expect(page.getByText('Sửa số đo tay')).toHaveCount(0)
})

/* ---------- logic thuần ---------- */

test.describe('hàm chọn con và đối chiếu', () => {
  const unit = (crabCode: string, slot: string | null, inventoryStatus = 'Holding') => crabOf(crabCode, slot, { inventoryStatus })

  test('thứ tự hộp tự nhiên: 2 trước 10, thiếu hộp xếp sau theo mã cua', () => {
    const sorted = [unit('C-10', null), unit('C-2', null), unit('C-3', 'R1-10'), unit('C-4', 'R1-2'), unit('C-5', 'R10-1'), unit('C-6', 'R2-1')].sort(byBox)
    expect(sorted.map((c) => c.crabCode)).toEqual(['C-4', 'C-3', 'C-6', 'C-5', 'C-2', 'C-10'])
  })

  test('chỉ gợi ý con còn tồn, chưa có quyết định, chưa có lượt mở; con vừa xử lý bị bỏ dù danh sách còn cũ', () => {
    const open = (crabCode: string, procedure: string) => sessionOf({ sessionNo: `S-${crabCode}`, crabCode, procedure })
    const found = candidatesOf({
      crabs: [unit('C-1', '1'), unit('C-2', '2'), unit('C-3', '3'), unit('C-4', '4'), unit('C-5', '5', 'Dead'), unit('C-6', '6'), unit('C-7', '7')],
      stock: ['Holding'], decisions: [decisionOf({ crabCode: 'C-1', status: 'Hold' })], done: new Set(['C-2']),
      // C-1 còn một lượt tay cũ nhưng đã có đề xuất ở lượt khác: thuộc Chờ duyệt, không mời tiếp tục. C-7: trạm đã gửi số, đang xử lý.
      open: [open('C-3', 'Station'), open('C-4', 'Manual'), open('C-1', 'Manual'), { ...open('C-7', 'Station'), status: 'Received' }],
    })
    expect(found.fresh.map((c) => c.crabCode)).toEqual(['C-6'])
    expect(found.processing.map((c) => c.crabCode)).toEqual(['C-7'])
    expect(found.atStation.map((c) => c.crabCode)).toEqual(['C-3'])
    expect(found.resumable.map((c) => c.crabCode)).toEqual(['C-4'])
  })

  test('khoảng cân theo biên của quy tắc; tiến độ không cộng cua chết hay dưới chuẩn', () => {
    expect(ruleSizeRange(ruleSetV4, 'M', 200)).toBe('200–<250 g')
    expect(ruleSizeRange(ruleSetV4, 'XXL', 400)).toBe('Từ 400 g')
    expect(ruleSizeRange(ruleSetV4, 'OUT', 150)).toBe('Dưới 200 g')
    expect(ruleSizeRange(undefined, 'XXL', 420)).toBeNull()
    expect(ruleSizeRange(ruleSetV4, 'LẠ', 420)).toBeNull()
    const s = { received: 32, notMeasured: 0, draft: 1, hold: 0, approved: 27, rejected: 2, substandard: 5 } as Parameters<typeof progressOf>[0]
    expect(progressOf(s)).toEqual({ decided: 29, waiting: 1, notMeasured: 0, verifying: 0, lost: 0, total: 30 })
    // Con chờ xác minh hộp trống và con thất thoát vẫn nằm trong tổng nhưng không tính là đã chốt.
    expect(progressOf({ ...s, verifying: 1, lost: 2 })).toEqual({ decided: 29, waiting: 1, notMeasured: 0, verifying: 1, lost: 2, total: 33 })
  })

  test('đối chiếu phản hồi: đúng lô, con, lượt và phải là đề xuất mới có đủ số vừa gửi', () => {
    const lock = { batchCode: 'B', crabCode: 'C-1', sessionNo: 'S-1', slotCode: null }
    const session = sessionOf({ sessionNo: 'S-1', batchCode: 'B', crabCode: 'C-1', procedure: 'Manual', status: 'Measured', weightG: 420 })
    const value = (metric: string, v: number) => ({ metric, value: v, unit: '', method: 'Manual', confidence: null, verificationStatus: 'Verified', recordedAt: '2026-12-01T00:00:00Z' })
    const d = decisionOf({ decisionNo: 'G-2', batchCode: 'B', crabCode: 'C-1', sessionNo: 'S-1' })
    const res = measurementsOf(session, { values: [value('WeightG', 420), value('WeightG', 405), value('CarapaceLengthCm', 8.2)], decision: d })
    expect(latestValues(res)).toEqual({ weightG: 405, carapaceLengthCm: 8.2, carapaceWidthCm: null, edgeBandMm: null })
    expect(valuesRecorded(res, lock, { weightG: 405 }, 'G-1')).toBe(true)
    expect(valuesRecorded(res, lock, { weightG: 405 }, 'G-2')).toBe(false)
    expect(valuesRecorded(res, lock, { weightG: 410 }, 'G-1')).toBe(false)
    expect(valuesRecorded(res, { ...lock, crabCode: 'C-9' }, { weightG: 405 }, 'G-1')).toBe(false)
    expect(newerOf(d, { ...d, versionNo: d.versionNo + 1, decisionNo: 'G-3' })?.decisionNo).toBe('G-3')
    expect(newerOf(d, { ...d, holdReasons: ['QcHold'], status: 'Hold', heldBy: OTHER_QC })).not.toBeNull()
    expect(newerOf({ ...d, versionNo: 3 }, d)).toBeNull()
  })
})
