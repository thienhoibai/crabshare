/* Sơ đồ kệ hộp nuôi trực quan 2D + 3D (/operator/boxes): wizard dựng kệ, chọn nhiều & đánh số tự động,
   chặn trùng, hoàn tác, tìm hộp & giữ chọn 2D <-> 3D, thả cua liên tục bằng bàn phím, và mobile 375px. */
import type { CrabUnitResponse, CreateBoxRequest } from '../src/shared/api/api.gen'
import type { BoxLayoutItem, BoxLayoutResponse, BulkUpdateBoxesRequest, WizardBoxesRequest } from '../src/features/operator/boxes/boxTypes'
import { generateWizardCells } from '../src/features/operator/boxes/numberingEngine'
import { expect, paged, reply, signIn, test } from './support/app'
import { CODE, batchRaising, boxLayoutOf, boxes, crabOf, evidenceOf, mockOperator, noDevReload } from './support/operator'

const URL = '/operator/boxes'
const LAYOUT_API = '/api/boxes/layout'

function buildStats(items: BoxLayoutItem[]): BoxLayoutResponse['stats'] {
  return {
    total: items.length,
    numbered: items.filter((i) => i.slotCode !== null).length,
    unnumbered: items.filter((i) => i.slotCode === null).length,
    occupied: items.filter((i) => i.status === 'Occupied').length,
    available: items.filter((i) => i.status === 'Available').length,
    maintenance: items.filter((i) => i.status === 'Maintenance').length,
    deadWaitingRestock: items.filter((i) => i.phase === 'Dead').length,
    harvested: items.filter((i) => i.phase === 'Harvested').length,
  }
}

function slotItem(
  slotId: number,
  rowCode: string,
  rackNo: number,
  tierNo: number,
  columnNo: number,
  slotCode: string | null,
  status: 'Available' | 'Occupied' | 'Maintenance' = 'Available',
  extra: Partial<BoxLayoutItem> = {},
): BoxLayoutItem {
  return {
    slotId,
    slotCode,
    status,
    phase: status === 'Occupied' ? 'Growing' : status === 'Maintenance' ? 'Maintenance' : slotCode ? 'Empty' : 'Unnumbered',
    rowCode,
    rackNo,
    tierNo,
    columnNo,
    batchCode: status === 'Occupied' ? batchRaising.batchCode : null,
    crabCode: status === 'Occupied' ? `CU${slotCode ?? slotId}` : null,
    crabCondition: status === 'Occupied' ? 'Healthy' : null,
    crabWeightG: status === 'Occupied' ? 390 : null,
    assignedAt: null,
    deadCrabCode: null,
    latestEvidence: null,
    ...extra,
  }
}

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  api.get(/^\/api\/crab-units\/[^/]+$/, (call) => crabOf(call.path.split('/').pop()!, null))
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('wizard rút gọn 2 trường chính: tạo kệ 10x5 (1-50), thêm kệ 2 8x4 nối tiếp (51-82), chặn trùng và live preview 2D/3D', async ({ page, api }) => {
  let items: BoxLayoutItem[] = []
  let nextId = 1
  let version = '0:empty'
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 1_000_000, layoutVersion: version, stats: buildStats(items), items }))
  api.post('/api/boxes/wizard', (call) => {
    const req = call.body as WizardBoxesRequest
    const planned = generateWizardCells(req.rows, req.autoNumber ?? null)
    const created: BoxLayoutItem[] = planned.map((c) => ({
      ...slotItem(nextId++, c.rowCode, c.rackNo, c.tierNo, c.columnNo, c.slotCode),
      rackName: c.rackName ?? null,
    }))
    items = [...items, ...created]
    version = `${items.length}:v${nextId}`
    return reply(201, { created: created.length, total: items.length, layoutVersion: version })
  })

  await page.goto(URL)
  await expect(page.getByText('Trại chưa dựng kệ hộp nuôi nào')).toBeVisible({ timeout: 15_000 })
  await page.getByRole('button', { name: 'Mở trình dựng kệ' }).click()

  const dialog = page.getByRole('dialog', { name: 'Dựng sơ đồ kệ nuôi cua' })
  await expect(dialog.getByText('10 × 5 = 50 hộp')).toBeVisible()
  await expect(dialog.getByLabel('Xem trước sơ đồ kệ').getByText('Ô đầu: 1')).toBeVisible()
  await expect(dialog.getByLabel('Xem trước sơ đồ kệ').getByText('Ô cuối: 50')).toBeVisible()

  // Chuyển qua preview 3D rồi quay lại 2D không làm mất cấu hình 10x5.
  await dialog.getByRole('tab', { name: '3D' }).click()
  await dialog.getByRole('tab', { name: '2D' }).click()
  await expect(dialog.getByLabel('Số hộp theo chiều ngang')).toHaveValue('10')

  await dialog.getByRole('button', { name: /Tạo kệ \(50 hộp\)/ }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã dựng xong 50 hộp' })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('50')

  // Thêm kệ thứ hai 8x4 -> số bắt đầu tự nối tiếp từ 51 (ra 51-82).
  await page.getByRole('button', { name: 'Thêm kệ' }).click()
  const addDialog = page.getByRole('dialog', { name: 'Thêm kệ nuôi cua' })
  await expect(addDialog.getByLabel('Bắt đầu từ số')).toHaveValue('51')
  await addDialog.getByLabel('Số hộp theo chiều ngang').fill('8')
  await addDialog.getByLabel('Số tầng (chiều cao)').fill('4')
  await expect(addDialog.getByText('8 × 4 = 32 hộp')).toBeVisible()

  // Cố tình đặt số bắt đầu trùng 49 -> bị chặn và nêu rõ số trùng.
  await addDialog.getByLabel('Bắt đầu từ số').fill('49')
  await expect(addDialog.getByText(/Dải số dự kiến bị trùng hộp đã có/)).toBeVisible()
  await expect(addDialog.getByRole('button', { name: /Tạo kệ \(32 hộp\)/ })).toBeDisabled()

  // Đặt lại 51, mở Tùy chọn nâng cao đổi hướng Phải -> Trái và kiểm tra preview khớp kết quả tạo thật.
  await addDialog.getByLabel('Bắt đầu từ số').fill('51')
  await addDialog.getByRole('button', { name: /Tùy chọn nâng cao/ }).click()
  await addDialog.getByLabel('Hướng ngang').selectOption('RightToLeft')
  await expect(addDialog.getByLabel('Xem trước sơ đồ kệ').getByText('← Điền hết hàng ngang')).toBeVisible()
  await addDialog.getByRole('button', { name: /Tạo kệ \(32 hộp\)/ }).click()

  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('82')
  await expect(page.getByRole('tab', { name: /Kệ 1/ })).toBeVisible()
  await expect(page.getByRole('tab', { name: /Kệ 2/ })).toBeVisible()
})

test('chọn nhiều, đánh số tự động chặn trùng trong trại và hoàn tác bằng Ctrl+Z', async ({ page, api }) => {
  let items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 1, 1, '1'),
    slotItem(2, 'A', 1, 1, 2, '2'),
    slotItem(3, 'A', 1, 1, 3, '3'),
    slotItem(4, 'B', 1, 1, 1, '99'),
  ]
  let version = '4:v1'
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 1_000_000, layoutVersion: version, stats: buildStats(items), items }))
  api.patch('/api/boxes/bulk', (call) => {
    const body = call.body as BulkUpdateBoxesRequest
    for (const u of body.updates) {
      items = items.map((s) => (s.slotId === u.slotId ? { ...s, ...(u.updateSlotCode ? { slotCode: u.slotCode ?? null } : {}), ...(u.status ? { status: u.status } : {}) } : s))
    }
    version = `${items.length}:v${api.sent('PATCH', '/api/boxes/bulk').length + 1}`
    return { updated: body.updates.length, layoutVersion: version }
  })

  await page.goto(URL + '?box=2')
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 2' })).toBeVisible()
  await page.getByRole('button', { name: 'Chế độ sắp xếp' }).click()
  await page.getByRole('button', { name: 'Chọn nhiều' }).click()
  await page.getByRole('button', { name: /^Hộp 1 ·/ }).click()
  await page.getByRole('button', { name: /^Hộp 2 ·/ }).click()

  await page.getByRole('button', { name: 'Đánh số tự động' }).click()
  await page.getByLabel('Số bắt đầu').fill('98')
  await page.getByLabel('Hướng ngang').selectOption('RightToLeft')

  await expect(page.getByText(/Số hộp bị trùng trong trại \(99\)/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Áp dụng cho 2 ô' })).toBeDisabled()

  await page.getByLabel('Số bắt đầu').fill('1')
  await expect(page.getByRole('button', { name: 'Áp dụng cho 2 ô' })).toBeEnabled()
  await page.getByRole('button', { name: 'Áp dụng cho 2 ô' }).click()

  await expect(page.getByRole('region', { name: 'Chi tiết hộp 1' })).toBeVisible()
  await expect(page).toHaveURL(/box=1/)

  const sentBulk = api.sent('PATCH', '/api/boxes/bulk')[0].body as BulkUpdateBoxesRequest
  expect(sentBulk.updates).toEqual([
    { slotId: 2, updateSlotCode: true, slotCode: '1' },
    { slotId: 1, updateSlotCode: true, slotCode: '2' },
  ])

  await page.getByRole('button', { name: 'Hoàn tác' }).click()
  await expect(page).toHaveURL(/box=2/)
  await expect(page.getByRole('button', { name: /^Hộp 1 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 2 ·/ })).toBeVisible()
})

test('tìm số hộp chuyển đúng dãy/kệ và chuyển 2D <-> 3D giữ nguyên ô đang chọn', async ({ page, api }) => {
  const items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 1, 1, '0001'),
    slotItem(2, 'B', 2, 5, 1, '0241', 'Occupied'),
  ]
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 1_000_000, layoutVersion: '2:v1', stats: buildStats(items), items }))

  await page.goto(URL)
  await page.getByLabel('Tìm hộp').fill('0241')
  await page.getByLabel('Tìm hộp').press('Enter')
  await expect(page).toHaveURL(/box=0241/)

  const panel = page.getByRole('region', { name: 'Chi tiết hộp 0241' })
  await expect(panel).toBeVisible()
  await expect(panel.getByText('Dãy B · Kệ 2 · Tầng 5 · Cột 1')).toBeVisible()

  await page.getByRole('button', { name: '3D' }).click()
  await expect(panel).toBeVisible()
  await page.getByRole('button', { name: '2D' }).click()
  await expect(panel).toBeVisible()
})

test('thả cua liên tục bằng bàn phím nhảy ô kế và xử lý lỗi thử lại', async ({ page, api }) => {
  let items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 1, 1, '0001'),
    slotItem(2, 'A', 1, 1, 2, '0002'),
    slotItem(3, 'A', 1, 1, 3, '0003'),
  ]
  let waitingCrabs: CrabUnitResponse[] = [
    crabOf('CU001', null, { batchCode: batchRaising.batchCode, inventoryStatus: 'Received', receivedWeightG: 380 }),
    crabOf('CU002', null, { batchCode: batchRaising.batchCode, inventoryStatus: 'Received', receivedWeightG: 415 }),
  ]
  let failOnce = true

  api.get('/api/operators/me/batches', () => paged([
    { ...batchRaising, batchCode: 'CS-OTHER', title: 'Lô mặc định khác' }, batchRaising,
  ]))
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 1_000_000, layoutVersion: `${items.length}:s`, stats: buildStats(items), items }))
  api.get('/api/batches/CS-OTHER/crab-units', [])
  api.get(`/api/batches/${batchRaising.batchCode}/crab-units`, () => waitingCrabs)
  api.post(`/api/batches/${batchRaising.batchCode}/box-assignments`, (call) => {
    const body = call.body as { crabCode: string; slotCode: string }
    if (body.slotCode === '0002' && failOnce) {
      failOnce = false
      return reply(500, { status: 500, detail: 'Mất kết nối tạm thời.' })
    }
    const crab = waitingCrabs.find((c) => c.crabCode === body.crabCode)!
    waitingCrabs = waitingCrabs.map((c) => (c.crabCode === body.crabCode ? { ...c, inventoryStatus: 'Holding', currentSlotCode: body.slotCode } : c))
    items = items.map((s) => (s.slotCode === body.slotCode
      ? { ...s, status: 'Occupied', phase: 'Growing', batchCode: batchRaising.batchCode, crabCode: crab.crabCode, crabWeightG: crab.receivedWeightG }
      : s))
    return reply(201, { ...crab, inventoryStatus: 'Holding', currentSlotCode: body.slotCode })
  })

  await page.goto(URL)
  await page.getByRole('button', { name: /^Hộp 0001 ·/ }).click()

  const panel1 = page.getByRole('region', { name: 'Chi tiết hộp 0001' })
  await panel1.getByRole('button', { name: 'Thả cua vào hộp' }).click()
  await panel1.getByLabel('Lô thả cua').selectOption(batchRaising.batchCode)
  await panel1.getByLabel(/Mã cua/).fill('CU001')
  await panel1.getByLabel(/Mã cua/).press('Enter')

  await expect(page.getByRole('button', { name: /^Cần theo dõi/ }).locator('strong')).toHaveText('1')
  const panel2 = page.getByRole('region', { name: 'Chi tiết hộp 0002' })
  await expect(panel2).toBeVisible()
  await expect(panel2.getByLabel('Lô thả cua')).toHaveValue(batchRaising.batchCode)
  await expect(panel2.getByLabel(/Mã cua/)).toBeFocused()

  // Lần thả thứ 2 gặp lỗi mạng -> giữ nguyên ở hộp 0002, bấm Thử lại thành công và nhảy sang 0003.
  await panel2.getByLabel(/Mã cua/).fill('CU002')
  await panel2.getByLabel(/Mã cua/).press('Enter')
  await expect(panel2.getByText('Mất kết nối tạm thời.')).toBeVisible()
  await expect(panel2).toBeVisible()

  await panel2.getByRole('button', { name: 'Thử lại' }).click()
  await expect(page.getByRole('button', { name: /^Cần theo dõi/ }).locator('strong')).toHaveText('2')
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0003' })).toBeVisible()
})

test('dùng được trên màn hình điện thoại 375px và lối thoát thêm hộp lẻ', async ({ page, api }) => {
  let currentBoxes = [...boxes]
  api.get(LAYOUT_API, () => boxLayoutOf(currentBoxes))
  api.post('/api/boxes', (call) => {
    const req = call.body as CreateBoxRequest
    currentBoxes = [...currentBoxes, {
      slotCode: req.slotCode,
      status: 'Available',
      rowCode: req.rowCode ?? null,
      rackNo: req.rackNo ?? null,
      tierNo: req.tierNo ?? null,
      columnNo: req.columnNo ?? null,
      batchCode: null,
      latestEvidence: null,
    }]
    return reply(201, currentBoxes.at(-1))
  })

  await page.setViewportSize({ width: 375, height: 844 })
  await page.goto(URL)
  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('6')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)

  await page.getByRole('button', { name: 'Chế độ sắp xếp' }).click()
  await page.getByRole('button', { name: 'Thêm hộp lẻ' }).click()
  const dialog = page.getByRole('dialog', { name: 'Thêm một hộp lẻ' })
  await dialog.getByLabel('Số hộp').fill('0999')
  await dialog.getByRole('button', { name: 'Thêm' }).click()

  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('7')
  await page.getByRole('button', { name: 'Xong' }).click()
  await page.getByRole('button', { name: /^Hộp 0101 ·/ }).click()
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0101' })).toBeVisible()
  await expect(page.getByRole('link', { name: CODE })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})

test('hàng đợi khẩn đồng bộ với sơ đồ và liên kết hộp ở 1280px', async ({ page, api }) => {
  const items = [
    slotItem(1, 'A', 1, 1, 1, '0248', 'Available', { phase: 'Dead', deadCrabCode: 'CU0248', batchCode: batchRaising.batchCode }),
    slotItem(2, 'A', 1, 1, 2, '0249'),
  ]
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 300, layoutVersion: '2:v1', stats: buildStats(items), items }))
  await page.setViewportSize({ width: 1280, height: 800 })
  await page.goto(URL)
  await expect(page.getByRole('button', { name: 'Thêm hộp lẻ' })).toHaveCount(0)
  await page.getByRole('button', { name: /^Khẩn/ }).click()
  await expect(page.locator('.box-grid-cell.is-dim')).toHaveCount(1)
  await page.getByRole('region', { name: 'Cần xử lý' }).getByRole('button', { name: /Hộp 0248/ }).click()
  await expect(page).toHaveURL(/box=0248/)
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0248' }).getByText('Cua chết, chờ thả bù')).toBeVisible()
  await expect(page.locator('.box-grid-cell[aria-pressed="true"]')).toContainText('0248')
  await page.reload()
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0248' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page).not.toHaveURL(/box=/)
  await page.getByLabel('Lọc theo lô').selectOption(batchRaising.batchCode)
  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('1')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(1280)
})

test('mô hình 3D nạp 300 hộp và chuyển góc nhìn theo kệ', async ({ page, api }) => {
  const items = Array.from({ length: 300 }, (_, index) => slotItem(
    index + 1, 'A', Math.floor(index / 50) + 1,
    Math.floor(index % 50 / 10) + 1, index % 10 + 1, String(index + 1),
    'Available', { phase: index % 7 === 0 ? 'Dead' : 'Empty' },
  ))
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 300, layoutVersion: '300:v1', stats: buildStats(items), items }))
  const errors: string[] = []
  page.on('pageerror', (error) => errors.push(error.message))
  await page.goto(URL)
  await expect(page.getByRole('button', { name: /^Tổng số hộp/ }).locator('strong')).toHaveText('300', { timeout: 15_000 })
  await page.getByRole('button', { name: '3D' }).click()
  await expect(page.locator('.box-map canvas')).toBeVisible()
  await page.getByLabel('Chọn kệ trên mô hình').selectOption('4')
  await page.getByRole('button', { name: 'Đặt lại góc nhìn' }).click()
  await expect(page.getByLabel('Chọn kệ trên mô hình')).toHaveValue('')
  expect(errors).toEqual([])
})

test('chi tiết hộp mở ảnh cũ và luồng chụp theo yêu cầu', async ({ page, api }) => {
  const latestEvidence = { id: 58, receivedAt: '2026-12-03T12:00:00Z', reviewStatus: 'Accepted' }
  const items = [slotItem(1, 'A', 1, 1, 1, '0102', 'Occupied', { batchCode: CODE, latestEvidence })]
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 300, layoutVersion: '1:v1', stats: buildStats(items), items }))
  api.get('/api/operators/me/evidence', () => paged([
    evidenceOf({ ...latestEvidence, slotCode: '0102' }),
    evidenceOf({ id: 57, slotCode: '0102', receivedAt: '2026-12-01T12:00:00Z' }),
  ]))
  await page.goto(URL + '?box=0102')
  const panel = page.getByRole('region', { name: 'Chi tiết hộp 0102' })
  await expect(panel.getByText('Đã duyệt', { exact: true })).toBeVisible()
  await panel.getByRole('button', { name: /^Mở ảnh ngày/ }).click()
  const lightbox = page.getByRole('dialog', { name: 'Ảnh bằng chứng' })
  await expect(lightbox).toBeVisible()
  await expect(lightbox.getByRole('img')).toBeVisible()
  await page.keyboard.press('ArrowLeft')
  await expect(lightbox.getByText(/Đã duyệt/)).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(lightbox).toBeHidden()
  await panel.getByRole('button', { name: 'Chụp ảnh', exact: true }).click()
  await expect(page.getByRole('dialog', { name: 'Chụp hộp 0102' })).toBeVisible()
})

test('lọc theo Lô đang dùng chỉ hiển thị các hộp thuộc Lô đó và cho phép xoá lọc', async ({ page, api }) => {
  const items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 1, 1, '0001', 'Occupied', { batchCode: CODE, crabCode: 'CU-A1' }),
    slotItem(2, 'A', 1, 1, 2, '0002', 'Occupied', { batchCode: batchRaising.batchCode, crabCode: 'CU-B1' }),
    slotItem(3, 'A', 1, 1, 3, '0003', 'Occupied', { batchCode: batchRaising.batchCode, crabCode: 'CU-B2' }),
    slotItem(4, 'A', 1, 1, 4, '0004', 'Available', { batchCode: null }),
  ]
  const emptyBatchCode = 'P-EMPTY-01'
  api.get('/api/operators/me/batches', () => ({
    items: [
      { ...batchRaising, batchCode: CODE },
      batchRaising,
      { ...batchRaising, batchCode: emptyBatchCode, status: 'Sourcing' },
    ],
    page: 1,
    pageSize: 100,
    total: 3,
  }))
  api.get(LAYOUT_API, () => ({ approvedSlotCapacity: 1_000_000, layoutVersion: '4:filter', stats: buildStats(items), items }))

  await page.goto(URL)
  await expect(page.getByRole('button', { name: /^Tổng số hộp / }).locator('strong')).toHaveText('4')
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toBeVisible()

  await page.getByLabel('Lọc theo lô').selectOption(batchRaising.batchCode)
  await expect(page.getByRole('button', { name: /^Tổng số hộp / }).locator('strong')).toHaveText('2')
  await expect(page.getByRole('button', { name: /^Trống / }).locator('strong')).toHaveText('0')
  await expect(page.getByRole('button', { name: /^Hộp 0002 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0003 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toHaveCount(0)

  await page.getByLabel('Lọc theo lô').selectOption(emptyBatchCode)
  await expect(page.getByText(`Lô ${emptyBatchCode} chưa có hộp nào đang sử dụng`)).toBeVisible()

  await page.getByRole('button', { name: 'Xem mọi lô' }).click()
  await expect(page.getByRole('button', { name: /^Tổng số hộp / }).locator('strong')).toHaveText('4')
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toBeVisible()
})
