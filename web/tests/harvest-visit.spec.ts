/* Buổi kiểm thu hoạch của Lô lưu nuôi trên web (WF-03, Q1–Q5). Máy chủ được giả lập: quy tắc đã kiểm ở test tích hợp backend
   (Br15/HarvestQc*); ở đây chỉ kiểm chữ trên màn hình, nút nào hiện theo quyền máy chủ trả và đúng lời gọi đã gửi.
   Người nuôi: /operator/batches/:code/harvest. Người kiểm: /qc/grading/:code. Admin: /admin/qc. */
import type { AdminHarvestIncident, HarvestIncidentView, HarvestVisitView } from '../src/shared/api/api.gen'
import { PNG, dateFromNow, expect, file, paged, photo, reply, signIn, test, type Api } from './support/app'
import { mockAdmin } from './support/admin'
import { incidentListReply } from './support/lists'
import { CODE, batchOf, mockOperator, noDevReload } from './support/operator'
import { GradingServer } from './support/manualGrading'
import { batchGrading, draft, hoursAgo, mockDecision, mockQc, summary, taskGrading } from './support/qc'

const view = (over: Partial<HarvestVisitView> = {}): HarvestVisitView => ({
  batchCode: CODE, batchStatus: 'InProduction', applies: true, scheduledDate: dateFromNow(0), slotCode: 'S08_10', slotLabel: '08:00–10:00',
  startsAt: null, endsAt: null, arrivalMethod: null, pausedAt: null, waitUntil: null,
  siteName: 'Trại cua Năm Căn', scheduleVersion: 3, assignmentId: 502, qcName: 'Lê Thanh Tâm', responseStatus: 'Accepted', responseDueAt: null,
  arrivedAt: null, arrivedToday: false, verificationPending: false, harvestStartedAt: null, paused: false, pauseReason: null, pauseNote: null,
  checkInOpensAt: hoursAgo(1), canRespond: false, canCheckIn: false, canStartHarvest: false, startBlockedReason: null, canMeasure: false,
  canDecide: false, canPause: false, canResume: false, canReportQcMissing: false, canReportInterruption: false, canRequestReschedule: false,
  canReportMissingCrab: false, canReportSiteIssue: false,
  progress: { total: 12, decided: 4, awaitingReview: 3, awaitingSecondQc: 0, notMeasured: 5, measuring: 0, verifying: 0, lost: 0 },
  incidents: [], ...over,
})

const incident = (over: Partial<HarvestIncidentView> = {}): HarvestIncidentView => ({
  id: 71, batchCode: CODE, kind: 'MissingCrab', kindLabel: 'Không tìm thấy cua', status: 'Open', severity: 'Normal', openedAt: hoursAgo(2), dueAt: null,
  overdue: false, acknowledgedAt: null, reporterRole: 'Qc', note: null, crabCode: 'C-000101', slotCode: 'A-01', hasPhoto: false, explanationChoice: null,
  explanationNote: null, hasExplanationPhoto: false, explainedAt: null, explanationDueAt: null, resolution: null, resolutionNote: null, cause: null,
  resolvedAt: null, requestedDate: null, requestedSlotCode: null, assignmentId: 502, scheduleVersion: 3, location: null, ...over,
})

/** Người nuôi báo cua chết trong buổi kiểm: chờ người kiểm kết luận. */
const deathReport = (over: Partial<HarvestIncidentView> = {}): HarvestIncidentView =>
  incident({ id: 73, kind: 'DeathReport', kindLabel: 'Người nuôi báo cua chết', reporterRole: 'Farmer', hasPhoto: true, note: 'Nằm im, không phản ứng', ...over })
const PHOTO = /^\/api\/harvest-incidents\/\d+\/photo$/
const ACTS = /xác nhận|Giải trình/i

/* ---------- người nuôi ---------- */

test.describe('người nuôi', () => {
  const PAGE = `/operator/batches/${CODE}/harvest`
  const VISIT = `/api/batches/${CODE}/harvest-visit`

  test.beforeEach(async ({ page, api }) => {
    mockOperator(api)
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction' }))
    await noDevReload(page)
    await signIn(page, 'OperatorMember')
  })

  test('người kiểm chưa có mặt thì chưa bắt đầu được; người nuôi báo người kiểm chưa đến', async ({ page, api }) => {
    api.get(VISIT, view({ startBlockedReason: 'Người kiểm chưa điểm danh tại trại.', canReportQcMissing: true }))
    api.post(`/api/batches/${CODE}/harvest-incidents`, {})
    await page.goto(PAGE)

    await expect(page.getByText('Người kiểm chưa điểm danh tại trại.')).toBeVisible()
    await expect(page.getByText('Đã nhận lịch, chưa điểm danh')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Bắt đầu thu hoạch' })).toBeDisabled()

    await page.getByRole('button', { name: 'Báo người kiểm chưa đến' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã báo Quản trị viên.' })).toBeVisible()
    expect(api.sent('POST', `/api/batches/${CODE}/harvest-incidents`).map((c) => c.body)).toEqual([{ kind: 'QcNoShow' }])
  })

  test('Admin chọn chờ người kiểm đã phân thì người nuôi thấy giờ kiểm tra lại', async ({ page, api }) => {
    const recheck = new Date(Date.now() + 3_600_000)
    api.get(VISIT, view({ waitUntil: recheck.toISOString(), startBlockedReason: 'Người kiểm chưa điểm danh tại trại.' }))
    await page.goto(PAGE)
    const time = new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh', hour: '2-digit', minute: '2-digit', hourCycle: 'h23' }).format(recheck)
    await expect(page.getByText(`Quản trị viên đang chờ người kiểm đã phân, sẽ kiểm tra lại lúc ${time}.`)).toBeVisible()
  })

  test('xin đổi lịch phải ghi lý do; lịch cũ giữ cho tới khi Admin chốt', async ({ page, api }) => {
    api.get(VISIT, view({ canRequestReschedule: true }))
    api.post(`/api/batches/${CODE}/harvest-incidents`, {})
    await page.goto(PAGE)
    await page.getByRole('button', { name: 'Xin đổi lịch' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xin đổi lịch người kiểm' })
    await expect(dialog.getByText('Lịch hiện tại vẫn giữ cho tới khi Quản trị viên chốt lịch mới.', { exact: false })).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Gửi' })).toBeDisabled()
    await dialog.getByLabel('Lý do').fill('Triều cường, chưa bắt cua được')
    await dialog.getByLabel('Khung giờ đề nghị').selectOption('S14_16')
    await dialog.getByRole('button', { name: 'Gửi' }).click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `/api/batches/${CODE}/harvest-incidents`).map((c) => c.body))
      .toEqual([{ kind: 'RescheduleRequest', note: 'Triều cường, chưa bắt cua được', requestedDate: null, requestedSlotCode: 'S14_16' }])
  })

  test('hộp trống: người nuôi giải trình kèm ảnh', async ({ page, api }) => {
    api.get(VISIT, view({ batchStatus: 'Harvesting', harvestStartedAt: hoursAgo(1), incidents: [incident()] }))
    api.post('/api/harvest-incidents/71/explanation', incident({ explanationChoice: 'Found' }))
    await page.goto(PAGE)
    await expect(page.getByText('Không tìm thấy cua · C-000101 · hộp A-01')).toBeVisible()
    await page.getByRole('button', { name: 'Giải trình' }).click()
    const dialog = page.getByRole('dialog', { name: 'Giải trình hộp trống' })
    await expect(dialog.getByRole('button', { name: 'Gửi giải trình' })).toBeDisabled()
    await dialog.getByLabel('Tình hình').selectOption('Found')
    await dialog.locator('input[type=file]').setInputFiles(photo('thay-cua.png'))
    await dialog.getByRole('button', { name: 'Gửi giải trình' }).click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', '/api/harvest-incidents/71/explanation').map((c) => c.body)).toEqual([{ choice: 'Found', photo: 'file:thay-cua.png' }])
  })

  test('báo cua chết: thấy đang chờ QC xác nhận, bị bác thì vẫn còn lịch sử và lý do của người kiểm', async ({ page, api }) => {
    let current = deathReport()
    api.get(VISIT, () => view({ batchStatus: 'Harvesting', harvestStartedAt: hoursAgo(1), incidents: [current] }))
    api.get(PHOTO, file(PNG, 'image/png'))
    await page.goto(PAGE)
    const row = page.getByTestId('incident-73')
    await expect(row.getByText('Người nuôi báo cua chết · C-000101 · hộp A-01')).toBeVisible()
    await expect(row.getByText('Chờ QC xác nhận', { exact: true })).toBeVisible()
    await expect(row.getByAltText('Ảnh cua chết C-000101')).toBeVisible()
    // Hộ nuôi không giải trình và không tự kết luận báo cáo của mình.
    await expect(row.getByRole('button', { name: ACTS })).toHaveCount(0)

    current = deathReport({ status: 'Resolved', resolution: 'Refused', resolutionNote: 'Cua còn phản ứng', resolvedAt: hoursAgo(0) })
    await page.reload()
    await expect(row.getByText('Không xác nhận cua chết')).toBeVisible()
    await expect(row.getByText('Người kiểm: Cua còn phản ứng')).toBeVisible()
  })
})

/* ---------- người kiểm ---------- */

test.describe('người kiểm', () => {
  const batchCode = batchGrading.batchCode
  const PAGE = `/qc/grading/${batchCode}`
  const VISIT = `/api/batches/${batchCode}/harvest-visit`
  const CHECK_IN = `/api/qc/batches/${batchCode}/grading/check-in`

  const serve = (api: Api, start: HarvestVisitView) => {
    const state = { current: start }
    api.get(VISIT, () => state.current)
    return state
  }
  const qcView = (over: Partial<HarvestVisitView> = {}) => view({ batchCode, batchStatus: 'Harvesting', ...over })

  test.use({ geolocation: { latitude: 8.602, longitude: 104.958, accuracy: 12 }, permissions: ['geolocation'] })

  test.beforeEach(async ({ page, api }) => {
    await noDevReload(page)
    await signIn(page, 'QcInspector')
    mockQc(api)
    api.get('/api/qc/tasks', [{ ...taskGrading, arrivedAt: null }])
    api.get(PHOTO, file(PNG, 'image/png'))
  })

  test('nhận lịch rồi điểm danh kèm vị trí đọc một lần', async ({ page, api }) => {
    const visit = serve(api, qcView({ responseStatus: 'Pending', canRespond: true, responseDueAt: hoursAgo(-5) }))
    api.post('/api/qc/harvest-assignments/502/respond', () => (visit.current = qcView({ canCheckIn: true })))
    api.post(CHECK_IN, () => {
      visit.current = qcView({ arrivedAt: new Date().toISOString(), arrivedToday: true })
      return { batchCode, arrivedAt: visit.current.arrivedAt, status: 'CheckedIn', distanceM: 35, incidentId: null }
    })
    await page.goto(PAGE)

    await page.getByRole('button', { name: 'Nhận lịch' }).click()
    await page.getByRole('button', { name: 'Tôi đã có mặt tại trại' }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã điểm danh tại trại.' })).toBeVisible()
    await expect(page.getByText('Đã ghi nhận bạn có mặt. Chờ người nuôi bấm Bắt đầu thu hoạch.')).toBeVisible()

    expect(api.sent('POST', '/api/qc/harvest-assignments/502/respond').map((c) => c.body)).toEqual([{ action: 'Accept', scheduleVersion: 3 }])
    expect(api.sent('POST', CHECK_IN).map((c) => c.body)).toEqual([expect.objectContaining({
      assignmentId: 502, scheduleVersion: 3, latitude: 8.602, longitude: 104.958, accuracyM: 12, requestVerification: false, note: null,
      sampledAt: expect.any(String),
    })])
  })

  test('vị trí không đạt: hiện lý do, cho thử lại và xin Admin xác minh, chưa tính là có mặt', async ({ page, api }) => {
    const visit = serve(api, qcView({ canCheckIn: true }))
    api.post(CHECK_IN, (call) => {
      if (!(call.body as { requestVerification: boolean }).requestVerification) {
        return reply(422, { status: 422, code: 'harvest.out_of_radius', detail: 'Bạn đang cách điểm hẹn 1.250 m, ngoài bán kính 200 m.' })
      }
      visit.current = qcView({ canCheckIn: true, verificationPending: true })
      return { batchCode, arrivedAt: null, status: 'PendingVerification', distanceM: 1250, incidentId: 80 }
    })
    await page.goto(PAGE)

    await page.getByRole('button', { name: 'Tôi đã có mặt tại trại' }).click()
    await expect(page.getByText('Bạn đang cách điểm hẹn 1.250 m, ngoài bán kính 200 m.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Thử lại' })).toBeVisible()
    await page.getByRole('button', { name: 'Yêu cầu Admin xác minh' }).click()
    const dialog = page.getByRole('dialog', { name: 'Yêu cầu Admin xác minh' })
    await dialog.getByLabel('Ghi chú cho Admin').fill('Trại nằm bên kia sông')
    await dialog.getByRole('button', { name: 'Gửi yêu cầu' }).click()

    await expect(page.getByText('Đang chờ Quản trị viên xác minh vị trí. Chưa tính là đã điểm danh.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Yêu cầu Admin xác minh' })).toHaveCount(0)
    expect(api.sent('POST', CHECK_IN).at(-1)!.body).toEqual(expect.objectContaining({ requestVerification: true, note: 'Trại nằm bên kia sông' }))
  })

  test('lô thanh lý sớm chưa bắt đầu thu hoạch thì chưa mở lượt cân, nói rõ lý do', async ({ page, api }) => {
    serve(api, qcView({ batchStatus: 'Liquidating', arrivedAt: hoursAgo(1), arrivedToday: true }))
    api.get(`/api/batches/${batchCode}/grading`, { ...summary, batchStatus: 'Liquidating', draft: 0, hold: 0 })
    api.get(`/api/batches/${batchCode}/grade-decisions`, [])
    await page.goto(PAGE)
    await expect(page.getByText('Lô chưa bắt đầu thu hoạch nên chưa mở lượt cân mới.', { exact: false })).toBeVisible()
    await expect(page.getByRole('tab', { name: /^Cân cua/ })).toHaveCount(0)
    expect(api.writes()).toEqual([])
  })

  test('chưa điểm danh thì không cân được và chưa chốt được con nào', async ({ page, api }) => {
    serve(api, qcView({ canCheckIn: true }))
    await page.goto(PAGE)
    await expect(page.getByText('Buổi kiểm đang tạm dừng hoặc bạn chưa điểm danh hôm nay, nên chưa chốt được con này.')).toBeVisible()
    await expect(page.getByRole('button', { name: /^Duyệt/ })).toHaveCount(0)
    await page.getByRole('tab', { name: /^Cân cua/ }).click()
    await expect(page.getByText('Điểm danh ở thẻ Buổi thu hoạch phía trên rồi mới cân được.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Cân con này' })).toHaveCount(0)
    expect(api.writes()).toEqual([])
  })

  test('tạm dừng để bàn giao rồi buổi kiểm khoá thao tác', async ({ page, api }) => {
    const arrived = { arrivedAt: hoursAgo(1), arrivedToday: true, harvestStartedAt: hoursAgo(1) }
    const visit = serve(api, qcView({ ...arrived, canMeasure: true, canDecide: true, canPause: true }))
    api.post(`/api/qc/batches/${batchCode}/grading/pause`, () =>
      (visit.current = qcView({ ...arrived, paused: true, pauseReason: 'Handover', incidents: [incident({ id: 90, batchCode, kind: 'Handover', kindLabel: 'Cần bàn giao', crabCode: null, slotCode: null })] })))
    api.get(`/api/batches/${batchCode}/grade-decisions`, [draft])
    await page.goto(PAGE)

    await page.getByText('Sự cố và tạm dừng').click()
    await page.getByRole('button', { name: 'Tạm dừng' }).click()
    const dialog = page.getByRole('dialog', { name: 'Tạm dừng buổi kiểm' })
    await dialog.getByLabel('Lý do').selectOption('Handover')
    await expect(dialog.getByText('Quản trị viên được báo để đổi người. Bạn không tự tiếp tục được.')).toBeVisible()
    await dialog.getByRole('button', { name: 'Tạm dừng' }).click()

    await expect(page.getByText('Đang chờ Quản trị viên điều phối.', { exact: false })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Tiếp tục buổi kiểm' })).toHaveCount(0)
    await expect(page.getByText('nên chưa chốt được con này.', { exact: false })).toBeVisible()
    expect(api.sent('POST', `/api/qc/batches/${batchCode}/grading/pause`).map((c) => c.body)).toEqual([{ reason: 'Handover', note: null }])
  })

  test('báo không tìm thấy cua: bắt buộc chọn con và chụp hộp trống, gửi multipart', async ({ page, api }) => {
    const missing = `/api/qc/batches/${batchCode}/harvest-incidents/missing-crab`
    serve(api, qcView({ arrivedAt: hoursAgo(1), arrivedToday: true, harvestStartedAt: hoursAgo(1), canMeasure: true, canDecide: true, canReportMissingCrab: true }))
    api.get(`/api/batches/${batchCode}/crab-units`, [{ crabCode: 'C-000101', currentSlotCode: 'A-01', inventoryStatus: 'Holding' }])
    api.post(missing, incident({ batchCode }))
    await page.goto(PAGE)

    await page.getByText('Sự cố và tạm dừng').click()
    await page.getByRole('button', { name: 'Báo không tìm thấy cua' }).first().click()
    const dialog = page.getByRole('dialog', { name: 'Báo không tìm thấy cua' })
    await expect(dialog.getByRole('button', { name: 'Gửi báo cáo' })).toBeDisabled()
    await dialog.getByLabel('Con cua').selectOption('C-000101')
    await expect(dialog.getByRole('button', { name: 'Gửi báo cáo' })).toBeDisabled()
    await dialog.locator('input[type=file]').setInputFiles(photo('hop-trong.png'))
    await dialog.getByRole('button', { name: 'Gửi báo cáo' }).click()

    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', missing).map((c) => [c.multipart, c.body])).toEqual([[true, { crabCode: 'C-000101', slotCode: 'A-01', photo: 'file:hop-trong.png' }]])
  })

  const running = { arrivedAt: hoursAgo(1), arrivedToday: true, harvestStartedAt: hoursAgo(1), canMeasure: true, canDecide: true, canPause: true }
  const VERDICT = '/api/qc/harvest-incidents/73/death'

  test('người nuôi báo cua chết: người kiểm xác nhận ngay trên thẻ, gửi đúng một kết luận', async ({ page, api }) => {
    const visit = serve(api, qcView({ ...running, incidents: [deathReport({ batchCode })] }))
    api.post(VERDICT, () => {
      const closed = deathReport({ batchCode, status: 'Resolved', resolution: 'Dead' })
      visit.current = qcView({ ...running, incidents: [closed] })
      return closed
    })
    await page.goto(PAGE)

    const row = page.getByTestId('incident-73')
    await expect(row.getByText('Chờ QC xác nhận', { exact: true })).toBeVisible()
    await expect(row.getByAltText('Ảnh cua chết C-000101')).toBeVisible()
    await row.getByRole('button', { name: 'Xác nhận cua chết' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xác nhận cua chết' })
    await expect(dialog.getByText('Con này ra khỏi tồn và hộp được trống. Không hoàn tác được.')).toBeVisible()
    await dialog.getByRole('button', { name: 'Xác nhận cua chết' }).click()

    await expect(dialog).toHaveCount(0)
    await expect(page.getByRole('status').filter({ hasText: 'Đã ghi nhận cua chết.' })).toBeVisible()
    await expect(row).toHaveCount(0)
    expect(api.sent('POST', VERDICT).map((c) => c.body)).toEqual([{ confirmed: true, note: null }])
  })

  test('không xác nhận thì phải ghi điều đã thấy; máy chủ từ chối thì lý do hiện trong hộp', async ({ page, api }) => {
    serve(api, qcView({ ...running, incidents: [deathReport({ batchCode })] }))
    api.post(VERDICT, reply(409, { status: 409, code: 'harvest.incident_closed', detail: 'Báo cáo này đã được kết luận. Tải lại trang.' }))
    await page.goto(PAGE)

    await page.getByTestId('incident-73').getByRole('button', { name: 'Không xác nhận' }).click()
    const dialog = page.getByRole('dialog', { name: 'Không xác nhận cua chết' })
    const send = dialog.getByRole('button', { name: 'Không xác nhận' })
    await expect(send).toBeDisabled()
    await dialog.getByLabel('Điều bạn thấy ở hộp').fill('Cua còn phản ứng')
    await send.click()
    await expect(dialog.getByText('Báo cáo này đã được kết luận. Tải lại trang.')).toBeVisible()
    expect(api.sent('POST', VERDICT).map((c) => c.body)).toEqual([{ confirmed: false, note: 'Cua còn phản ứng' }])
  })

  test('đang tạm dừng thì thấy báo cáo cua chết nhưng chưa kết luận được', async ({ page, api }) => {
    serve(api, qcView({ ...running, canMeasure: false, canDecide: false, canPause: false, canResume: true, paused: true, pauseReason: 'Break', incidents: [deathReport({ batchCode })] }))
    await page.goto(PAGE)
    const row = page.getByTestId('incident-73')
    await expect(row.getByText('Chờ QC xác nhận', { exact: true })).toBeVisible()
    await expect(row.getByRole('button', { name: ACTS })).toHaveCount(0)
  })

  test('con đang chờ xác nhận cua chết: khoá thẻ chờ duyệt và không gợi ý cân, các con khác vẫn làm được', async ({ page, api }) => {
    const other = { ...draft, decisionNo: 'GD-KHAC', crabCode: 'C-000202' }
    serve(api, qcView({ ...running, incidents: [deathReport({ batchCode, crabCode: draft.crabCode }), deathReport({ id: 74, batchCode, crabCode: 'C-000301', slotCode: 'A-03' })] }))
    api.get(`/api/batches/${batchCode}/grade-decisions`, [draft, other])
    api.get(`/api/batches/${batchCode}/crab-units`, [
      { crabCode: 'C-000301', currentSlotCode: 'A-03', inventoryStatus: 'Holding' }, { crabCode: 'C-000302', currentSlotCode: 'A-04', inventoryStatus: 'Holding' },
    ])
    api.get(`/api/qc/batches/${batchCode}/devices`, [])
    api.get(`/api/batches/${batchCode}/measurement-sessions`, paged([], 100))
    mockDecision(api, other)
    await page.goto(PAGE)

    await page.getByRole('tab', { name: /^Chờ duyệt/ }).click()
    await expect(page.getByText('Con này đang chờ kết luận ở thẻ Buổi thu hoạch phía trên nên chưa chốt được.')).toBeVisible()
    await expect(page.getByRole('button', { name: /^(Duyệt|Loại bỏ|Giữ lại|Nhập thước kẹp)$/ })).toHaveCount(0)
    await page.getByRole('button', { name: 'Con sau' }).click()
    await expect(page.getByRole('button', { name: 'Loại bỏ' })).toBeVisible()

    await page.getByRole('tab', { name: /^Cân cua/ }).click()
    await expect(page.getByRole('heading', { name: 'Hộp A-04 · C-000302' })).toBeVisible()
    await expect(page.getByText('C-000301', { exact: true })).toHaveCount(0)
  })

  test('báo chết đúng con đang cân: nhắc chờ kết luận và giữ số đang gõ, bác báo cáo thì cân tiếp', async ({ page, api }) => {
    await page.clock.install()
    new GradingServer(api)
    const visit = serve(api, qcView(running))
    const report = deathReport({ batchCode, crabCode: 'CUB001', slotCode: '0041' })
    await page.goto(PAGE)
    await page.clock.runFor(1000)
    await page.getByRole('button', { name: 'Cân con này' }).click()
    const weight = page.getByRole('textbox', { name: /^Khối lượng/ })
    await weight.fill('420')

    visit.current = qcView({ ...running, incidents: [report] })
    await page.clock.fastForward(20_000)
    const waiting = page.getByText('Con này đang chờ kết luận ở thẻ Buổi thu hoạch phía trên. Chưa lưu số hay duyệt được.')
    await expect(waiting).toBeVisible()
    await expect(weight).toHaveValue('420')

    visit.current = qcView({ ...running, incidents: [{ ...report, status: 'Resolved', resolution: 'Refused' }] })
    await page.clock.fastForward(20_000)
    await expect(waiting).toHaveCount(0)
    await expect(weight).toHaveValue('420')
  })

  test('quá khung giờ hẹn thì bảo liên hệ Quản trị viên, không hứa giờ mở điểm danh', async ({ page, api }) => {
    serve(api, qcView({ batchStatus: 'InProduction', checkInOpensAt: hoursAgo(3), endsAt: hoursAgo(1), canCheckIn: false }))
    await page.goto(PAGE)
    await expect(page.getByText('Đã quá khung giờ hẹn. Liên hệ Quản trị viên để đổi lịch.')).toBeVisible()
    await expect(page.getByText('Điểm danh mở từ', { exact: false })).toHaveCount(0)
  })
})

/* ---------- Admin ---------- */

test.describe('Admin', () => {
  const LIST = '/api/admin/harvest-incidents'
  const row = (over: Partial<AdminHarvestIncident> & { incident: HarvestIncidentView }): AdminHarvestIncident => ({
    batchTitle: 'Cua thịt Ngọc Hiển đợt 11', batchStatus: 'Harvesting', qcName: 'Lê Thanh Tâm', assignmentId: 502, scheduleVersion: 3,
    scheduledDate: dateFromNow(0), slotCode: 'S08_10',
    progress: { total: 12, decided: 4, awaitingReview: 3, awaitingSecondQc: 0, notMeasured: 5, measuring: 0, verifying: 1, lost: 0 }, ...over,
  })
  const late = row({ incident: incident({ id: 61, kind: 'QcNoShow', kindLabel: 'Người kiểm chưa đến', crabCode: null, slotCode: null, severity: 'Urgent' }) })
  const missing = row({ incident: incident({ id: 71, explanationChoice: 'NotFound' }) })

  test.beforeEach(async ({ page, api }) => {
    mockAdmin(api)
    api.get('/api/admin/qc-inspectors', [{ userId: 31, fullName: 'Trần Thị Mai', email: 'mai@example.com', grantedAt: hoursAgo(900), approvedCount: 3, acceptedClaimCount: 0 }])
    api.get('/api/admin/qc/regions', { inspectors: [] })
    api.get(LIST, incidentListReply([late, missing]))
    await signIn(page, 'PlatformAdmin')
    await page.goto('/admin/qc')
  })

  test('lọc theo việc cần làm và đổi người kiểm trễ, gửi kèm phân công đang thấy', async ({ page, api }) => {
    api.post(`${LIST}/61/resolve`, {})
    await expect(page.getByTestId('incident-61')).toBeVisible()
    await expect(page.getByTestId('incident-71')).toBeVisible()
    await page.getByRole('tab', { name: 'Trễ' }).click()
    await expect(page.getByTestId('incident-71')).toHaveCount(0)

    await page.getByRole('button', { name: 'Đổi người kiểm' }).click()
    const dialog = page.getByRole('dialog', { name: 'Đổi người kiểm' })
    await expect(dialog.getByText('Người cũ mất quyền ngay.', { exact: false })).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Đổi người kiểm' })).toBeDisabled()
    await dialog.getByLabel(/^Người kiểm/).selectOption('31')
    await dialog.getByLabel('Nguyên nhân').selectOption('Qc')
    await dialog.getByLabel('Căn cứ xử lý').fill('Không liên lạc được sau 15 phút')
    await dialog.getByRole('button', { name: 'Đổi người kiểm' }).click()
    await expect(dialog).toHaveCount(0)

    expect(api.sent('POST', `${LIST}/61/resolve`).map((c) => c.body)).toEqual([expect.objectContaining({
      action: 'Replace', note: 'Không liên lạc được sau 15 phút', cause: 'Qc', qcUserId: 31, expectedAssignmentId: 502,
    })])
  })

  test('xác nhận thất thoát cảnh báo không hoàn tác; máy chủ từ chối thì lý do hiện trong hộp', async ({ page, api }) => {
    api.post(`${LIST}/71/resolve`, reply(422, { status: 422, detail: 'Người nuôi còn hạn giải trình.' }))
    await page.getByRole('tab', { name: 'Thiếu cua' }).click()
    await page.getByRole('button', { name: 'Xác nhận thất thoát' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xác nhận thất thoát' })
    await expect(dialog.getByText('Không hoàn tác được.', { exact: false })).toBeVisible()
    await dialog.getByLabel('Căn cứ xử lý').fill('Đã kiểm lại hộp và camera')
    await dialog.getByRole('button', { name: 'Xác nhận thất thoát' }).click()
    await expect(dialog.getByText('Người nuôi còn hạn giải trình.')).toBeVisible()
  })

  test('sự cố được lọc, tìm và chuyển trang ở máy chủ; đổi mục hoặc từ khoá thì về trang 1', async ({ page, api }) => {
    const many = Array.from({ length: 45 }, (_, i) => row({
      batchTitle: i === 44 ? 'Cua gạch Đầm Dơi' : 'Cua thịt Ngọc Hiển', incident: incident({ id: 100 + i, kind: i % 2 ? 'Handover' : 'LocationCheck' }),
    }))
    api.get(LIST, incidentListReply(many))
    const last = () => api.sent('GET', LIST).at(-1)!.query
    await page.reload()
    await expect(page.getByTestId('incident-100')).toBeVisible()
    await expect(page.getByTestId('incident-120')).toHaveCount(0)
    expect(last()).toEqual({ filter: 'open', page: '1', pageSize: '20' })

    const pager = page.getByRole('navigation', { name: 'Chuyển trang' })
    await expect(pager).toContainText('Trang 1 / 3 · 45 dòng')
    await pager.getByRole('button', { name: 'Trang sau' }).click()
    await expect(page.getByTestId('incident-120')).toBeVisible()
    expect(last()).toEqual({ filter: 'open', page: '2', pageSize: '20' })

    await page.getByRole('tab', { name: 'Chờ vị trí' }).click()
    await expect(pager).toContainText('Trang 1 / 2 · 23 dòng')
    expect(last()).toEqual({ filter: 'gps', page: '1', pageSize: '20' })

    await page.getByLabel('Tìm sự cố').fill('Đầm Dơi')
    await expect(page.getByTestId('incident-144')).toBeVisible()
    await expect(page.getByTestId('incident-100')).toHaveCount(0)
    expect(last()).toEqual({ filter: 'gps', q: 'Đầm Dơi', page: '1', pageSize: '20' })
  })

  test('buổi đã bắt đầu thì không đổi lịch được, chỉ đổi người', async ({ page, api }) => {
    const running = row({
      harvestStarted: true,
      incident: incident({ id: 62, kind: 'Interruption', kindLabel: 'Buổi kiểm gián đoạn', crabCode: null, slotCode: null }),
    })
    api.get(LIST, incidentListReply([running]))
    await page.reload()
    const card = page.getByTestId('incident-62').locator('xpath=..').locator('xpath=..')
    await expect(card.getByRole('button', { name: 'Đổi người kiểm' })).toBeVisible()
    await expect(card.getByRole('button', { name: 'Đổi lịch' })).toHaveCount(0)
  })

  test('mục Đã ghi mất giữ cả con tìm thấy lại sau kết luận', async ({ page, api }) => {
    api.get(LIST, incidentListReply([row({ incident: incident({ id: 72, status: 'Resolved', resolution: 'FoundAfterLost' }) })]))
    await page.reload()
    await page.getByRole('tab', { name: 'Đã ghi mất' }).click()
    await expect(page.getByTestId('incident-72').getByText('Tìm thấy sau khi đã ghi mất, chờ đối soát')).toBeVisible()
  })
})
