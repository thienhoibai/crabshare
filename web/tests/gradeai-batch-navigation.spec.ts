import { expect, paged, signIn, test } from './support/app'
import { CODE, batchOf, crabOf, deviceOf, mockOperator, sessionOf } from './support/operator'

test('chọn lô và quay lại danh sách trạm giữ nguyên thứ tự React hooks', async ({ api, page }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
  const errors: string[] = []
  page.on('pageerror', error => errors.push(error.message))
  const selected = batchOf({ status: 'GradingTest', hasHolding: false })
  api.get('/api/operators/me/batches', paged([selected]))
  api.get(`/api/operators/me/batches/${CODE}`, selected)
  api.get('/api/operators/me/devices/ST-01/work', { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get('/api/operators/me/devices', [deviceOf({ source: "Real" })])
  api.get(`/api/batches/${CODE}/measurement-sessions`, paged([]))
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: true, receivedAt: new Date().toISOString(), state: { workId: 'work-1', hardwareOnline: true, busy: false, completed: [] } })
  api.get('/api/operators/me/devices/ST-01/wifi', null)

  const path = '/api/operators/me/devices/ST-01/work'
  let work: { id: string | null; mode: string | null; reference: string | null } = { id: null, mode: null, reference: null }
  api.get(path, () => work)
  api.get(path + '/receipts', [{ receiptNo: 'GR-01', batchCode: CODE }])
  api.put(path, call => {
    const { mode, reference } = call.body as typeof work
    return work = { id: mode ? 'work-1' : null, mode, reference }
  })
  await page.goto('/operator/devices')
  // Form Wi-Fi nằm trong khối gấp "Đổi Wi-Fi của thiết bị" của bảng Công cụ tại trạm.
  await page.getByText('Đổi Wi-Fi của thiết bị · Trạm ST-01').click({ timeout: 20000 })
  await expect(page.getByLabel('Tên Wi-Fi (SSID)')).toBeVisible()
  await expect(page.getByLabel('Mật khẩu Wi-Fi')).toBeVisible()
  const grade = page.getByRole('button', { name: 'Phân hạng cua', exact: true })
  const intake = page.getByRole('button', { name: 'Cân nhập cua', exact: true })
  const batchCard = page.getByRole('button', { name: 'Chọn lô & vào trạm cân' })
  const receiptCard = page.getByRole('button', { name: 'Cân nhập theo phiếu' })
  await expect(grade).toHaveAttribute('aria-pressed', 'false')
  await expect(intake).toHaveAttribute('aria-pressed', 'false')
  await expect(batchCard).toHaveCount(0)
  await expect(receiptCard).toHaveCount(0)
  await intake.click()
  await expect(receiptCard).toBeVisible()
  await expect(batchCard).toHaveCount(0)
  await grade.click()
  await expect(receiptCard).toHaveCount(0)
  await batchCard.click()
  const controls = page.getByRole('article', { name: 'Điều khiển và tiến trình lượt đo' })
  await expect(controls.getByRole('heading', { name: `Bắt đầu lượt đo · Lô ${CODE}` })).toBeVisible()
  await expect(grade).toHaveAttribute('aria-pressed', 'true')
  await expect(intake).toBeDisabled()
  await page.getByRole('button', { name: 'Kết thúc lượt' }).click()
  await intake.click()
  await receiptCard.click()
  await expect(page.getByRole('heading', { name: 'Cân nhập cua · GR-01' })).toBeVisible()
  await expect(controls).toHaveCount(0)
  expect(errors).toEqual([])
  expect(api.sent('POST', '/api/measurement-sessions')).toEqual([])
})

test('tự nối lượt chỉ mở khi được chọn và dùng tiếp mã cua đã gắn', async ({ api, page }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'GradingTest', hasHolding: false }))
  const prefix = 'LA'
  const crabs = [crabOf('C-000103', '0103', { inventoryStatus: 'Received', gradeAiPrefix: prefix, gradeAiTag: 'LA-001' }),
    crabOf('C-000104', '0104', { inventoryStatus: 'Received', gradeAiPrefix: prefix, gradeAiTag: 'LA-002' })]
  let current: ReturnType<typeof sessionOf> | null = null
  let completed: ReturnType<typeof sessionOf> | null = null
  api.get('/api/operators/me/devices/ST-01/work', { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get('/api/operators/me/devices', [deviceOf({ source: "Real" })])
  api.get(`/api/batches/${CODE}/crab-units`, crabs)
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: true, receivedAt: new Date().toISOString(),
    state: { workId: 'work-1', hardwareOnline: true, busy: false, completed: [], note: 'Chờ mở lượt đo' } })
  api.get('/api/operators/me/devices/ST-01/wifi', null)
  api.get(`/api/batches/${CODE}/measurement-sessions`, call => paged(call.query.status === 'Open'
    ? current ? [current] : [] : [...(current ? [current] : []), ...(completed ? [completed] : [])]))
  api.get('/api/measurement-sessions/FIRST/measurements', () => ({ session: completed, values: [], inferences: [], decision: null }))
  api.get(/^\/api\/operators\/me\/devices\/ST-01\/measurement-sessions\/[^/]+\/start$/, null)
  api.post('/api/measurement-sessions', call => {
    const body = call.body as { crabNumber: number }
    current = sessionOf({ sessionNo: body.crabNumber === 1 ? 'FIRST' : 'SECOND',
      gradeAiTag: `LA-${String(body.crabNumber).padStart(3, '0')}`, status: 'Open' })
    return current
  })

  await page.goto(`/operator/devices?batch=${CODE}`)
  await expect(page.getByRole('button', { name: 'Mở lượt LA-001', exact: true })).toBeVisible()
  expect(api.writes()).toEqual([])
  await page.getByRole('checkbox', { name: 'Tự nối lượt' }).check()
  await expect.poll(() => api.sent('POST', '/api/measurement-sessions').length).toBe(1)
  await expect(page.getByRole('button', { name: 'Bắt đầu cân LA-001' })).toBeVisible()
  completed = { ...current!, status: 'Measured', weightG: 300 }
  current = null
  await expect.poll(() => api.sent('POST', '/api/measurement-sessions').length, { timeout: 12000 }).toBe(2)
  const bodies = api.sent('POST', '/api/measurement-sessions').map(call => call.body as { gradeAiPrefix: string; crabNumber: number })
  expect(bodies.map(body => [body.gradeAiPrefix, body.crabNumber])).toEqual([['LA', 1], ['LA', 2]])
  expect(api.sent('POST', `/api/batches/${CODE}/gradeai-labels`)).toEqual([])
})

test('lô đã cân đủ không quay về mã001 và có thể chọn lô khác mà không tạo lượt', async ({ api, page }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'GradingTest', hasHolding: false }))
  const session = sessionOf({ sessionNo: 'LAST', crabCode: 'C-000103', status: 'Measured', weightG: 300 })
  api.get('/api/operators/me/devices/ST-01/work', { id: 'work-1', mode: 'Grading', reference: CODE })
  api.get('/api/operators/me/devices', [deviceOf({ source: "Real" })])
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: true, receivedAt: new Date().toISOString(), state: { workId: 'work-1', hardwareOnline: true, busy: false, completed: [] } })
  api.get('/api/operators/me/devices/ST-01/wifi', null)
  api.get(`/api/batches/${CODE}/crab-units`, [crabOf('C-000103', '0103', { inventoryStatus: 'Received', gradeAiPrefix: 'LA', gradeAiTag: 'LA-001' })])
  api.get(`/api/batches/${CODE}/measurement-sessions`, call => paged(call.query.status === 'Open' ? [] : [session]))
  api.get('/api/measurement-sessions/LAST/measurements', { session, values: [], inferences: [], decision: null })
  await page.goto(`/operator/devices?batch=${CODE}`)
  await expect(page.getByText(`Đã cân đủ 1/1 con trong Lô ${CODE}`, { exact: true })).toBeVisible()
  await expect(page.getByRole('combobox', { name: 'Tuỳ chọn bắt đầu từ vị trí' })).toHaveCount(0)
  await expect(page.getByRole('checkbox', { name: 'Tự nối lượt' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Kết thúc lượt' })).toBeVisible()
  expect(api.writes()).toEqual([])
})

test('hộ dùng chung thấy trạm bận rồi chọn lô của mình khi trạm trống', async ({ api, page }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
  api.get('/api/operators/me/devices', [deviceOf({ source: 'Real', borrowed: true, usesSharedSessions: true })])
  const path = '/api/operators/me/devices/ST-01/work'
  let busy = true
  api.get(path, () => busy ? { busy: true } : { id: null, mode: null, reference: null })
  api.get('/api/operators/me/batches', paged([batchOf({ status: 'GradingTest', hasHolding: false })]))
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: true, state: { hardwareOnline: true, completed: [] } })
  await page.goto('/operator/devices')
  await expect(page.getByRole('heading', { name: 'Trạm đang bận' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Kết thúc lượt' })).toHaveCount(0)
  await expect(page.getByLabel('Tên Wi-Fi (SSID)')).toHaveCount(0)
  busy = false
  await page.getByRole('button', { name: 'Phân hạng cua', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Chọn lô & vào trạm cân' })).toBeVisible()
  await expect(page.getByRole('heading', { name: batchOf({}).title })).toBeVisible()
})

test('lô bán do nhân viên kiểm phẩm cân: người nuôi không chọn được lô và chỉ xem lượt đang chạy', async ({ api, page }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
  const path = '/api/operators/me/devices/ST-01/work'
  let work: object = { id: null, mode: null, reference: null }
  const open = sessionOf({ crabCode: 'C-000104', gradeAiTag: 'LA-002' })
  const old = sessionOf({ sessionNo: 'OLD', crabCode: 'C-000103', gradeAiTag: 'LA-001', status: 'Measured', weightG: 300 })
  api.get(path, () => work)
  api.get('/api/operators/me/devices', [deviceOf({ source: 'Real' })])
  api.get('/api/operators/me/batches', paged([batchOf({ status: 'Harvesting' })]))
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: true, receivedAt: new Date().toISOString(), state: { workId: 'work-1', hardwareOnline: true, busy: false, completed: [] } })
  api.get('/api/operators/me/devices/ST-01/wifi', null)
  api.get(`/api/batches/${CODE}/measurement-sessions`, call => paged(call.query.status === 'Open' ? [open] : [open, old]))
  api.get('/api/measurement-sessions/OLD/measurements', { session: old, values: [], inferences: [], decision: null })
  await page.goto('/operator/devices')
  await page.getByRole('button', { name: 'Phân hạng cua', exact: true }).click()
  await expect(page.getByText('Cân phân hạng lô bán do nhân viên kiểm phẩm làm tại trại.', { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Chọn lô & vào trạm cân' })).toHaveCount(0)

  work = { id: 'work-1', mode: 'Grading', reference: CODE }
  await page.goto(`/operator/devices?batch=${CODE}`)
  await expect(page.getByRole('heading', { name: `Theo dõi lượt đo · Lô ${CODE}` })).toBeVisible()
  await expect(page.getByText('Nhân viên kiểm phẩm đang cân lô này.', { exact: false })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'OLD' })).toContainText('300 g')
  await expect(page.getByRole('button', { name: /^(Mở lượt|Bắt đầu cân|Cân lại)/ })).toHaveCount(0)
  expect(api.writes()).toEqual([])
})
