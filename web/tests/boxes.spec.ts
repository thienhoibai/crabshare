/* Sơ đồ kệ hộp nuôi trực quan 2D + 3D (/operator/boxes): wizard dựng kệ, chọn nhiều & đánh số tự động,
   chặn trùng, hoàn tác, tìm hộp & giữ chọn 2D <-> 3D, thả cua liên tục bằng bàn phím, và mobile 390px. */
import type { CrabUnitResponse, CreateBoxRequest } from '../src/shared/api/api.gen'
import type { BoxLayoutItem, BulkUpdateBoxesRequest, WizardBoxesRequest } from '../src/features/operator/boxes/boxTypes'
import { generateWizardCells } from '../src/features/operator/boxes/numberingEngine'
import { expect, reply, signIn, test } from './support/app'
import { CODE, batchRaising, boxes, crabOf, fact, mockBoxFarm, mockOperator, noDevReload } from './support/operator'

const URL = '/operator/boxes'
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
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('wizard rút gọn 2 trường chính: tạo kệ 10x5 (1-50), thêm kệ 2 8x4 nối tiếp (51-82), chặn trùng và live preview 2D/3D', async ({ page, api }) => {
  let items: BoxLayoutItem[] = []
  let nextId = 1
  mockBoxFarm(api, () => items)
  api.post('/api/boxes/wizard', (call) => {
    const req = call.body as WizardBoxesRequest
    const planned = generateWizardCells(req.rows, req.autoNumber ?? null)
    const created: BoxLayoutItem[] = planned.map((c) => ({
      ...slotItem(nextId++, c.rowCode, c.rackNo, c.tierNo, c.columnNo, c.slotCode),
      rackName: c.rackName ?? null,
    }))
    items = [...items, ...created]
    return reply(201, { created: created.length, total: items.length, layoutVersion: `${items.length}:v${nextId}` })
  })

  await page.goto(URL)
  await expect(page.getByText('Trại chưa dựng kệ hộp nuôi nào')).toBeVisible({ timeout: 15_000 })
  await page.getByRole('button', { name: 'Mở trình dựng kệ' }).click()

  const dialog = page.getByRole('dialog', { name: 'Dựng sơ đồ kệ nuôi cua' })
  await expect(dialog.getByText('10 × 5 = 50 hộp')).toBeVisible()
  await expect(dialog.getByLabel('Xem trước sơ đồ kệ').getByText('Ô đầu: 1')).toBeVisible()
  await expect(dialog.getByLabel('Xem trước sơ đồ kệ').getByText('Ô cuối: 50')).toBeVisible()

  // Kệ lớn nhất 6 tầng × 10 hộp: gõ quá thì ô tự về mức tối đa.
  await expect(dialog.getByText('Tối đa 6 tầng/kệ')).toBeVisible()
  await expect(dialog.getByText('Tối đa 10 hộp/tầng')).toBeVisible()
  await dialog.getByLabel('Số tầng (chiều cao)').fill('7')
  await dialog.getByLabel('Số hộp theo chiều ngang').fill('11')
  await expect(dialog.getByText('10 × 6 = 60 hộp')).toBeVisible()
  await dialog.getByLabel('Số tầng (chiều cao)').fill('5')

  // Chuyển qua preview 3D rồi quay lại 2D không làm mất cấu hình 10x5.
  await dialog.getByRole('tab', { name: '3D' }).click()
  await dialog.getByRole('tab', { name: '2D' }).click()
  await expect(dialog.getByLabel('Số hộp theo chiều ngang')).toHaveValue('10')

  await dialog.getByRole('button', { name: /Tạo kệ \(50 hộp\)/ }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã dựng xong 50 hộp' })).toBeVisible()
  await expect(fact(page, 'Tổng số hộp')).toHaveText('50')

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

  await expect(fact(page, 'Tổng số hộp')).toHaveText('82')
  await page.getByRole('button', { name: '2D', exact: true }).click()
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
  mockBoxFarm(api, () => items)
  api.patch('/api/boxes/bulk', (call) => {
    const body = call.body as BulkUpdateBoxesRequest
    for (const u of body.updates) {
      items = items.map((s) => (s.slotId === u.slotId ? { ...s, ...(u.updateSlotCode ? { slotCode: u.slotCode ?? null } : {}), ...(u.status ? { status: u.status } : {}) } : s))
    }
    return { updated: body.updates.length, layoutVersion: `${items.length}:v2` }
  })

  await page.goto(URL)
  await page.getByRole('button', { name: '2D', exact: true }).click()
  await page.getByRole('button', { name: 'Chọn nhiều' }).click()
  await page.getByRole('button', { name: /^Hộp 1 ·/ }).click()
  await page.getByRole('button', { name: /^Hộp 2 ·/ }).click()

  await page.getByRole('button', { name: 'Đánh số tự động' }).click()
  await page.getByLabel('Số bắt đầu').fill('98')
  await page.getByLabel('Hướng ngang').selectOption('RightToLeft')

  await expect(page.getByText(/Số hộp bị trùng trong trại \(99\)/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Áp dụng cho 2 ô' })).toBeDisabled()

  await page.getByLabel('Số bắt đầu').fill('10')
  await expect(page.getByRole('button', { name: 'Áp dụng cho 2 ô' })).toBeEnabled()
  await page.getByRole('button', { name: 'Áp dụng cho 2 ô' }).click()

  await expect(page.getByRole('button', { name: /^Hộp 11 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 10 ·/ })).toBeVisible()

  const sentBulk = api.sent('PATCH', '/api/boxes/bulk')[0].body as BulkUpdateBoxesRequest
  expect(sentBulk.updates).toEqual([
    { slotId: 2, updateSlotCode: true, slotCode: '10' },
    { slotId: 1, updateSlotCode: true, slotCode: '11' },
  ])

  await page.getByRole('button', { name: 'Hoàn tác' }).click()
  await expect(page.getByRole('button', { name: /^Hộp 1 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 2 ·/ })).toBeVisible()
})

test('tìm số hộp chuyển đúng dãy/kệ và chuyển 2D <-> 3D giữ nguyên ô đang chọn', async ({ page, api }) => {
  const items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 1, 1, '0001'),
    slotItem(2, 'B', 2, 5, 1, '0241', 'Occupied'),
  ]
  mockBoxFarm(api, () => items)

  await page.goto(URL)
  await expect(page.locator('.op-3d-host canvas')).toBeVisible()
  await page.getByLabel('Tìm hộp').fill('0241')

  const panel = page.getByRole('region', { name: 'Chi tiết hộp 0241' })
  await expect(panel).toBeVisible()
  await expect(panel.getByText('Dãy B · Kệ 2 · Tầng 5 · Cột 1')).toBeVisible()

  await page.getByRole('button', { name: '2D', exact: true }).click()
  await expect(panel).toBeVisible()
  await page.getByRole('button', { name: '3D', exact: true }).click()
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

  mockBoxFarm(api, () => items)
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
  await page.getByRole('button', { name: '2D', exact: true }).click()
  await page.getByRole('button', { name: /^Hộp 0001 ·/ }).click()

  const panel1 = page.getByRole('region', { name: 'Chi tiết hộp 0001' })
  await panel1.getByLabel(/Mã cua/).fill('CU001')
  await panel1.getByLabel(/Mã cua/).press('Enter')

  await expect(fact(page, 'Đang có cua')).toHaveText('1')
  const panel2 = page.getByRole('region', { name: 'Chi tiết hộp 0002' })
  await expect(panel2).toBeVisible()
  await expect(panel2.getByLabel(/Mã cua/)).toBeFocused()

  // Lần thả thứ 2 gặp lỗi mạng -> giữ nguyên ở hộp 0002, bấm Thử lại thành công và nhảy sang 0003.
  await panel2.getByLabel(/Mã cua/).fill('CU002')
  await panel2.getByLabel(/Mã cua/).press('Enter')
  await expect(panel2.getByText('Mất kết nối tạm thời.')).toBeVisible()
  await expect(panel2).toBeVisible()

  await panel2.getByRole('button', { name: 'Thử lại' }).click()
  await expect(fact(page, 'Đang có cua')).toHaveText('2')
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0003' })).toBeVisible()
})

test('đặt hộp lẻ trực quan 1 cú nhấp (Ghost +) vào ô trống trong kệ, mở rộng cột/tầng mới và đặt nhanh trên 3D (không mở modal toạ độ)', async ({ page, api }) => {
  // Kệ 1 (2 tầng × 3 cột) đang khuyết ô Tầng 2 · Cột 2; hộp cao nhất là 6 -> tự gợi ý số 7.
  let items: BoxLayoutItem[] = [
    slotItem(1, 'A', 1, 2, 1, '1'),
    slotItem(3, 'A', 1, 2, 3, '3'),
    slotItem(4, 'A', 1, 1, 1, '4'),
    slotItem(5, 'A', 1, 1, 2, '5'),
    slotItem(6, 'A', 1, 1, 3, '6'),
  ]
  let nextId = 10
  mockBoxFarm(api, () => items)
  api.post('/api/boxes', (call) => {
    const req = call.body as CreateBoxRequest
    const created = slotItem(
      nextId++,
      req.rowCode ?? '',
      req.rackNo ?? 0,
      req.tierNo ?? 0,
      req.columnNo ?? 0,
      req.slotCode,
      'Available',
      req.rowCode ? {} : { rowCode: null, rackNo: null, tierNo: null, columnNo: null },
    )
    items = [...items, created]
    return reply(201, {
      slotCode: created.slotCode,
      status: 'Available',
      rowCode: created.rowCode,
      rackNo: created.rackNo,
      tierNo: created.tierNo,
      columnNo: created.columnNo,
      batchCode: null,
      latestEvidence: null,
    })
  })

  await page.goto(URL)
  await page.getByRole('button', { name: '2D', exact: true }).click()

  // 1) Ngay ở trạng thái thường trên lưới 2D, ô khuyết T2·C2 là nút Ghost (+) đặt ngay hộp #7 bằng 1 cú nhấp.
  const gapBtn = page.getByRole('button', { name: 'Đặt hộp 7 vào Kệ 1 tầng 2 cột 2' })
  await expect(gapBtn).toBeVisible()
  await gapBtn.click()

  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.getByRole('status').filter({ hasText: 'Đã đặt hộp #7 tại Kệ 1 · T2 · C2' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 7' })).toBeVisible()
  expect(api.sent('POST', '/api/boxes')[0].body).toEqual({
    slotCode: '7',
    rowCode: 'A',
    rackNo: 1,
    tierNo: 2,
    columnNo: 2,
  })

  // 2) Bật "+ Thêm hộp lẻ" -> hiện thanh inline (không modal), tự gợi ý #8, chặn trùng số, mở rộng cột +C4 và tầng mới T3·C1.
  const toggleBtn = page.getByRole('button', { name: 'Thêm hộp lẻ' })
  await expect(toggleBtn).toHaveAttribute('aria-pressed', 'false')
  await toggleBtn.click()
  await expect(toggleBtn).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByRole('dialog')).toHaveCount(0)

  const placeBar = page.getByRole('region', { name: 'Thanh đặt hộp lẻ trực quan' })
  const codeInput = placeBar.getByLabel('Đang đặt hộp tiếp theo:')
  await expect(codeInput).toHaveValue('8')

  // Chặn số hộp bị trùng ngay trên thanh đặt hộp.
  await codeInput.fill('5')
  await expect(placeBar.getByRole('alert')).toContainText('Trùng số hộp 5 đã có trong trại.')
  await expect(page.getByRole('button', { name: 'Đặt hộp 5 vào Kệ 1 tầng 2 cột 4' })).toBeDisabled()

  await codeInput.fill('8')
  await expect(placeBar.getByRole('alert')).toHaveCount(0)

  // Mở rộng thêm 1 cột ở rìa phải tầng 2 (+ C4) bằng 1 cú nhấp -> tự tăng mã tiếp theo lên 9.
  await page.getByRole('button', { name: 'Đặt hộp 8 vào Kệ 1 tầng 2 cột 4' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã đặt hộp #8 tại Kệ 1 · T2 · C4' })).toBeVisible()
  await expect(codeInput).toHaveValue('9')
  expect(api.sent('POST', '/api/boxes')[1].body).toEqual({
    slotCode: '8',
    rowCode: 'A',
    rackNo: 1,
    tierNo: 2,
    columnNo: 4,
  })

  // Mở rộng thêm tầng mới phía trên đỉnh kệ (+ Thêm hộp lên tầng mới T3, C1) -> tự tăng lên 10.
  await page.getByRole('button', { name: 'Đặt hộp 9 vào Kệ 1 tầng 3 cột 1' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã đặt hộp #9 tại Kệ 1 · T3 · C1' })).toBeVisible()
  await expect(codeInput).toHaveValue('10')
  expect(api.sent('POST', '/api/boxes')[2].body).toEqual({
    slotCode: '9',
    rowCode: 'A',
    rackNo: 1,
    tierNo: 3,
    columnNo: 1,
  })

  // 3) Chuyển sang chế độ 3D khi đang đặt hộp lẻ -> thanh đặt nhanh trên kệ 3D đặt ngay hộp #10 vào T3·C2 mà không cần gõ toạ độ.
  await page.getByRole('button', { name: '3D', exact: true }).click()
  const quick3d = page.getByRole('group', { name: 'Đặt nhanh hộp lên kệ 3D' })
  await expect(quick3d).toBeVisible()
  await quick3d.getByRole('button', { name: 'Đặt hộp 10 vào Kệ 1 tầng 3 cột 2' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã đặt hộp #10 tại Kệ 1 · T3 · C2' })).toBeVisible()
  await expect(codeInput).toHaveValue('11')
  expect(api.sent('POST', '/api/boxes')[3].body).toEqual({
    slotCode: '10',
    rowCode: 'A',
    rackNo: 1,
    tierNo: 3,
    columnNo: 2,
  })

  // Bấm Esc thoát chế độ đặt hộp lẻ.
  await page.keyboard.press('Escape')
  await expect(toggleBtn).toHaveAttribute('aria-pressed', 'false')
  await expect(placeBar).toHaveCount(0)
})

test('dùng được trên màn hình điện thoại 390px và thêm nhanh hộp lẻ vào khu chưa xếp kệ không cần modal', async ({ page, api }) => {
  let currentBoxes = [...boxes]
  mockBoxFarm(api, () => currentBoxes)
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

  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(URL)
  await expect(fact(page, 'Tổng số hộp')).toHaveText('6')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)

  await page.getByRole('button', { name: 'Thêm hộp lẻ' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  const placeBar = page.getByRole('region', { name: 'Thanh đặt hộp lẻ trực quan' })
  await expect(placeBar.getByLabel('Đang đặt hộp tiếp theo:')).toHaveValue('107')
  await placeBar.getByLabel('Đang đặt hộp tiếp theo:').fill('0999')
  await placeBar.getByRole('button', { name: 'Thêm vào khu chưa xếp kệ' }).click()

  await expect(fact(page, 'Tổng số hộp')).toHaveText('7')
  await expect(placeBar.getByLabel('Đang đặt hộp tiếp theo:')).toHaveValue('1000')
  expect(api.sent('POST', '/api/boxes')[0].body).toEqual({
    slotCode: '0999',
    rowCode: null,
    rackNo: null,
    tierNo: null,
    columnNo: null,
  })
  await placeBar.getByRole('button', { name: 'Xong' }).click()
  await expect(placeBar).toHaveCount(0)

  await page.getByRole('button', { name: '2D', exact: true }).click()
  await page.getByRole('button', { name: /^Hộp 0101 ·/ }).click()
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0101' })).toBeVisible()
  await expect(page.getByRole('link', { name: CODE })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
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
  mockBoxFarm(api, () => items)

  await page.goto(URL)
  await page.getByRole('button', { name: '2D', exact: true }).click()
  await expect(fact(page, 'Tổng số hộp')).toHaveText('4')
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toBeVisible()

  await page.getByLabel('Lọc theo Lô đang dùng').selectOption(batchRaising.batchCode)
  await expect(fact(page, 'Tổng số hộp')).toHaveText('2')
  await expect(fact(page, 'Đang có cua')).toHaveText('2')
  await expect(fact(page, 'Trống')).toHaveText('0')
  await expect(page.getByRole('button', { name: /^Hộp 0002 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0003 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toHaveCount(0)

  await page.getByLabel('Lọc theo Lô đang dùng').selectOption(emptyBatchCode)
  await expect(page.getByText('Lô này chưa có hộp nào đang sử dụng')).toBeVisible()

  await page.getByRole('button', { name: 'Xem mọi Lô' }).click()
  await expect(fact(page, 'Tổng số hộp')).toHaveText('4')
  await expect(page.getByRole('button', { name: /^Hộp 0001 ·/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /^Hộp 0004 ·/ })).toBeVisible()

  // Đang chọn nhiều mà lọc sang Lô khác: hộp bị ẩn không được nằm lại trong vùng chọn.
  await page.getByRole('button', { name: 'Chọn nhiều' }).click()
  await page.getByRole('button', { name: /^Hộp 0002 ·/ }).click()
  await page.getByRole('button', { name: /^Hộp 0004 ·/ }).click()
  await expect(page.getByText('Đã chọn 2 ô')).toBeVisible()
  await page.getByLabel('Lọc theo Lô đang dùng').selectOption(batchRaising.batchCode)
  await expect(page.getByText('Đã chọn 1 ô')).toBeVisible()
})

test('trại 1.000 hộp (20 kệ × 50 hộp) phân trang 3D theo cụm kệ, tìm hộp tự nhảy trang, lọc trạng thái và gọn trên 2D/mobile', async ({ page, api }) => {
  const items: BoxLayoutItem[] = []
  let id = 1
  for (let rackNo = 1; rackNo <= 20; rackNo++) {
    for (let tierNo = 1; tierNo <= 5; tierNo++) {
      for (let colNo = 1; colNo <= 10; colNo++) {
        const code = String(id).padStart(4, '0')
        const isDead = id === 950
        items.push(slotItem(
          id,
          'A',
          rackNo,
          tierNo,
          colNo,
          code,
          'Available',
          isDead ? { phase: 'Dead', deadCrabCode: 'CU-DEAD-950' } : {},
        ))
        id++
      }
    }
  }
  mockBoxFarm(api, () => items)

  await page.goto(URL)
  await expect(fact(page, 'Tổng số hộp')).toHaveText('1.000')

  const pager = page.getByRole('navigation', { name: 'Phân trang sơ đồ 3D' })
  await expect(pager).toBeVisible()
  await expect(pager).toContainText('Trang 1/10 · Kệ 1 – Kệ 2')
  await expect(pager).toContainText('100 / 1.000 hộp')

  // Chuyển sang trang sau -> Kệ 3 – Kệ 4.
  await pager.getByRole('button', { name: 'Trang kệ sau' }).click()
  await expect(pager).toContainText('Trang 2/10 · Kệ 3 – Kệ 4')

  // Đổi mật độ sang 1 kệ/trang -> giữ nguyên vị trí neo tại Kệ 3 (Trang 3/20).
  await pager.getByLabel('Số kệ mỗi trang').selectOption('1')
  await expect(pager).toContainText('Trang 3/20 · Kệ 3')

  // Đổi mật độ sang 4 kệ/trang -> còn 5 trang.
  await pager.getByLabel('Số kệ mỗi trang').selectOption('4')
  await expect(pager).toContainText('Trang 1/5 · Kệ 1 – Kệ 4')

  // Quay về 2 kệ/trang và nhảy thẳng tới Kệ 17 bằng dropdown.
  await pager.getByLabel('Số kệ mỗi trang').selectOption('2')
  await pager.getByLabel('Nhảy tới kệ trên sơ đồ 3D').selectOption('A|17')
  await expect(pager).toContainText('Trang 9/10 · Kệ 17 – Kệ 18')

  // Tìm hộp 0950 (nằm trên Kệ 19) -> tự nhảy sang Trang 10/10 và mở chi tiết hộp.
  await page.getByLabel('Tìm hộp').fill('0950')
  await expect(pager).toContainText('Trang 10/10 · Kệ 19 – Kệ 20')
  await expect(page.getByRole('region', { name: 'Chi tiết hộp 0950' })).toBeVisible()
  await page.getByLabel('Tìm hộp').fill('')

  // Lọc trạng thái Cua chết -> 3D chỉ giữ lại kệ có hộp khớp (Kệ 19).
  await page.getByLabel('Lọc theo trạng thái hộp').selectOption('Dead')
  await expect(page.getByText(/Đang lọc trạng thái.*1 hộp khớp trên 1 kệ/)).toBeVisible()

  // Lọc trạng thái không có hộp nào -> hiện thông báo trống trong khung 3D, không lỗi.
  await page.getByLabel('Lọc theo trạng thái hộp').selectOption('Maintenance')
  await expect(page.getByText(/Không có hộp nào ở trạng thái/)).toBeVisible()
  await page.getByLabel('Lọc theo trạng thái hộp').selectOption('')
  await expect(pager).toBeVisible()

  // Chuyển sang 2D trên trại 20 kệ -> tự mở từng kệ với bộ chọn gọn thay vì vẽ tràn cả 1.000 ô.
  await page.getByRole('button', { name: '2D', exact: true }).click()
  const nav2d = page.getByRole('navigation', { name: 'Chọn kệ 2D' })
  await expect(nav2d).toBeVisible()
  await expect(page.locator('.op-cell')).toHaveCount(50)

  // "Tất cả kệ" cũng chia trang, 4 kệ mỗi trang, mở ở trang có hộp đang chọn (0950 trên Kệ 19).
  await nav2d.getByRole('combobox').selectOption('ALL')
  await expect(page.locator('.op-cell')).toHaveCount(200)
  await expect(page.getByText('17–20 trong 20 kệ')).toBeVisible()
  await page.getByRole('button', { name: 'Trang trước' }).click()
  await expect(page.getByRole('button', { name: /^Hộp 0601 ·/ })).toBeVisible()
  await expect(page.locator('.op-cell')).toHaveCount(200)

  // Không lời gọi nào xin quá 4 kệ một lần.
  expect(Math.max(...api.sent('GET', '/api/boxes/racks/paged').map((c) => Number(c.query.pageSize)))).toBe(4)

  // Kiểm tra không tràn ngang ở màn hình mobile 390px khi quay lại 3D.
  await page.getByRole('button', { name: '3D', exact: true }).click()
  await page.setViewportSize({ width: 390, height: 844 })
  await expect(pager).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})

test('chọn hộp ở hai kệ khác nhau rồi đưa vào bảo trì một lượt; chuyển cua sang hộp trống chọn theo kệ', async ({ page, api }) => {
  const crabCode = 'CU-MOVE'
  let items: BoxLayoutItem[] = []
  for (let rackNo = 1; rackNo <= 6; rackNo++) {
    for (let columnNo = 1; columnNo <= 5; columnNo++) {
      const id = (rackNo - 1) * 5 + columnNo
      items.push(slotItem(id, 'A', rackNo, 1, columnNo, String(id), id === 1 || (rackNo === 2) ? 'Occupied' : 'Available', id === 1 ? { crabCode } : {}))
    }
  }
  mockBoxFarm(api, () => items)
  api.patch('/api/boxes/bulk', (call) => {
    const { updates } = call.body as BulkUpdateBoxesRequest
    items = items.map((s) => (updates.some((u) => u.slotId === s.slotId) ? { ...s, status: 'Maintenance', phase: 'Maintenance' } : s))
    return { updated: updates.length, layoutVersion: '30:v2' }
  })
  api.get(`/api/crab-units/${crabCode}`, crabOf(crabCode, '1', { batchCode: batchRaising.batchCode }))
  api.post(`/api/crab-units/${crabCode}/move`, crabOf(crabCode, '12', { batchCode: batchRaising.batchCode }))

  await page.goto(URL)
  await page.getByRole('button', { name: '2D', exact: true }).click()
  const rackTabs = page.getByRole('tablist', { name: 'Chọn kệ' })
  await rackTabs.getByRole('tab', { name: /^Kệ 5/ }).click()
  await page.getByRole('button', { name: 'Chọn nhiều' }).click()
  await page.getByRole('button', { name: /^Hộp 21 ·/ }).click()
  await rackTabs.getByRole('tab', { name: /^Kệ 6/ }).click()
  await page.getByRole('button', { name: /^Hộp 30 ·/ }).click()
  await page.getByRole('button', { name: 'Đặt bảo trì / hỏng' }).click()
  await expect.poll(() => api.sent('PATCH', '/api/boxes/bulk').map((c) => (c.body as BulkUpdateBoxesRequest).updates)).toEqual([[
    { slotId: 21, updateSlotCode: false, status: 'Maintenance' },
    { slotId: 30, updateSlotCode: false, status: 'Maintenance' },
  ]])

  // Kệ 2 kín cua nên không có trong danh sách kệ để chuyển sang.
  await page.getByLabel('Tìm hộp').fill('1')
  const panel = page.getByRole('region', { name: 'Chi tiết hộp 1', exact: true })
  await panel.getByRole('button', { name: /Chuyển hộp/ }).click()
  const rack = panel.getByLabel('Kệ còn hộp trống')
  await expect(rack.locator('option')).toHaveText(['Kệ 1 (4 trống)', 'Kệ 3 (5 trống)', 'Kệ 4 (5 trống)', 'Kệ 5 (4 trống)', 'Kệ 6 (4 trống)'])
  await rack.selectOption('A|3')
  await panel.getByLabel('Chuyển sang hộp trống').selectOption('12')
})
