import { PNG, daysFromNow, expect, file, photo, reply, signIn, test } from './support/app'
import { fundingDetail, mockAdmin } from './support/admin'
import { CODE, batchOf, boxLayoutOf, boxOf, crabOf, deviceOf, fact, mockOperator, noDevReload } from './support/operator'

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction' }))
  const batchApi = `/api/batches/${CODE}`
  api.get(`${batchApi}/holding`, null)
  api.get('/api/boxes/layout', () => boxLayoutOf([boxOf('0101', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 })]))
  api.get(`${batchApi}/boxes`, [{
    slotCode: '0101', slotStatus: 'Available', rowCode: 'A', rackNo: 1,
    tierNo: 1, columnNo: 1, crabCode: null, crabCondition: null, assignedAt: null,
  }])
  api.get(`${batchApi}/crab-units`, [crabOf('C-000101', null, { inventoryStatus: 'Received' })])

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('chọn hộp trống trên sơ đồ 3D mở thao tác xếp cua vào đúng hộp', async ({ page, api }) => {
  await page.goto(`/operator/batches/${CODE}/holding`)
  const canvas = page.locator('.op-3d-host canvas')
  await expect(canvas).toBeVisible()
  await page.getByRole('button', { name: 'Đặt lại góc nhìn' }).click()
  const bounds = await canvas.boundingBox()
  if (!bounds) throw new Error('Không tìm thấy vùng vẽ sơ đồ')
  // Kệ một ô được căn giữa. Hộp nằm ngay dưới tâm góc nhìn mặc định.
  await canvas.click({ position: { x: bounds.width / 2, y: bounds.height * 0.53 } })

  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('button', { name: /Hộp 0101/ })).toHaveAttribute('aria-pressed', 'true')
  expect(api.writes()).toEqual([])
})

test('Lưu nuôi mở sơ đồ 3D và cho xếp cua từ danh sách khi WebGL không khả dụng', async ({ page, api }) => {
  await page.addInitScript(() => {
    const getContext = HTMLCanvasElement.prototype.getContext
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, ...args: unknown[]) {
      return String(args[0]).startsWith('webgl') ? null : Reflect.apply(getContext, this, args)
    } as typeof getContext
  })
  await page.goto(`/operator/batches/${CODE}/holding`)

  await expect(page.getByRole('button', { name: 'Sơ đồ 3D' })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByText(/Trình duyệt không mở được WebGL/)).toBeVisible()
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await page.getByRole('button', { name: '0101 Trống' }).click()
  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('button', { name: /Hộp 0101/ })).toHaveAttribute('aria-pressed', 'true')
  expect(api.writes()).toEqual([])
})

test('modal Xếp cua vào hộp hiển thị sơ đồ lưới theo dàn (tầng 2 trên tầng 1) và tìm nhanh theo số hộp', async ({ page, api }) => {
  const farmSlots = [
    boxOf('1', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 1 }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 2 }),
    boxOf('3', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 3 }),
    boxOf('4', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 }),
    boxOf('5', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
    boxOf('6', 'Maintenance', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 3 }),
  ]
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [])

  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Xếp cua vào hộp' }).click()

  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  const box1 = dialog.getByRole('button', { name: /^Hộp 1 ·/ })
  const box3 = dialog.getByRole('button', { name: /^Hộp 3 ·/ })
  const box4 = dialog.getByRole('button', { name: /^Hộp 4 ·/ })
  const box6 = dialog.getByRole('button', { name: /^Hộp 6 ·/ })

  await expect(box1).toBeVisible()
  await expect(box4).toBeVisible()
  await expect(box3).toBeDisabled()
  await expect(box6).toBeDisabled()

  const rect1 = await box1.boundingBox()
  const rect4 = await box4.boundingBox()
  if (!rect1 || !rect4) throw new Error('Thiếu toạ độ hộp trong sơ đồ lưới')
  expect(rect1.y).toBeLessThan(rect4.y)

  await box4.click()
  await expect(box4).toHaveAttribute('aria-pressed', 'true')
  await expect(dialog.locator('.op-modal__head small')).toHaveText('Hộp 4')

  const search = dialog.getByRole('textbox', { name: 'Tìm nhanh theo số hộp' })
  await search.fill('2')
  await search.press('Enter')

  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('button', { name: /^Hộp 2 ·/ })).toHaveAttribute('aria-pressed', 'true')
  expect(api.writes()).toEqual([])
})

test('modal Xếp cua ưu tiên đẩy dàn còn hộp trống lên trên cùng và chỉ hiện dàn đã chọn', async ({ page, api }) => {
  const farmSlots = [
    boxOf('201', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 }),
    boxOf('202', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
    boxOf('1', 'Available', { rowCode: 'A', rackNo: 2, tierNo: 1, columnNo: 1 }),
    boxOf('4', 'Available', { rowCode: 'A', rackNo: 2, tierNo: 2, columnNo: 1 }),
  ]
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [])

  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Xếp cua vào hộp' }).click()

  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  const rackSelect = dialog.getByRole('combobox', { name: 'Chọn dàn' })
  await expect(rackSelect).toBeVisible()
  await expect(rackSelect).toHaveValue('A::2')

  const optionsText = await rackSelect.locator('option').allTextContents()
  expect(optionsText[0]).toContain('Dàn 2')
  expect(optionsText[1]).toContain('Dàn 1')

  await expect(dialog.getByRole('region', { name: 'Dàn 2' })).toBeVisible()
  await expect(dialog.getByRole('region', { name: 'Dàn 1' })).toHaveCount(0)

  await rackSelect.selectOption('A::1')
  await expect(dialog.getByRole('region', { name: 'Dàn 1' })).toBeVisible()
  await expect(dialog.getByRole('region', { name: 'Dàn 2' })).toHaveCount(0)
})

test('xếp nhanh nhiều con vào hộp (kể cả khi mới nhập 2/7 con) rồi quét cả dàn R01 một lượt bằng ScanRack', async ({ page, api }) => {
  const farmSlots = [
    boxOf('1', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 }),
    boxOf('3', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 2, tierNo: 1, columnNo: 1 }),
  ]
  let crabs = [
    crabOf('C-000101', null, { inventoryStatus: 'Received', receivedWeightG: 350, receivedAt: '2026-12-06T05:00:00Z' }),
    crabOf('C-000102', null, { inventoryStatus: 'Received', receivedWeightG: 390, receivedAt: '2026-12-06T05:05:00Z' }),
  ]
  const batchBoxes: Array<{
    slotCode: string; slotStatus: string; rowCode: string; rackNo: number; tierNo: number; columnNo: number;
    crabCode: string; crabCondition: string; assignedAt: string; evidenceId: number | null;
  }> = []
  let scannedRack = false

  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: true, fundedQuantity: 7, plannedQuantity: 7 }))
  api.get('/api/boxes/layout', () => boxLayoutOf(
    farmSlots.map((s) => (batchBoxes.some((b) => b.slotCode === s.slotCode) ? { ...s, status: 'Occupied', batchCode: CODE } : s)),
  ))
  api.get(`/api/batches/${CODE}/boxes`, () => (
    scannedRack ? batchBoxes.map((b, i) => ({ ...b, evidenceId: 500 + i })) : batchBoxes
  ))
  api.get(`/api/batches/${CODE}/crab-units`, () => crabs)
  api.get('/api/operators/me/devices', [
    deviceOf({ deviceCode: 'RC-01', deviceType: 'RailCamera', scopeType: 'Rack', scope: 'R01', status: 'Active' }),
  ])
  api.post('/api/devices/RC-01/commands', (call) => {
    const body = call.body as { commandType: string; boxCode?: string | null }
    if (body.commandType === 'ScanRack') scannedRack = true
    return { commandId: 88, commandType: body.commandType, boxCode: body.boxCode ?? null, createdAt: '2026-12-06T05:10:00Z' }
  })
  api.post(`/api/batches/${CODE}/box-assignments`, (call) => {
    const { crabCode, slotCode } = call.body as { crabCode: string; slotCode: string }
    const slot = farmSlots.find((s) => s.slotCode === slotCode)!
    crabs = crabs.map((c) => (c.crabCode === crabCode ? { ...c, inventoryStatus: 'Holding', currentSlotCode: slotCode } : c))
    batchBoxes.push({
      slotCode, slotStatus: 'Occupied', rowCode: slot.rowCode!, rackNo: slot.rackNo!, tierNo: slot.tierNo!, columnNo: slot.columnNo!,
      crabCode, crabCondition: 'Healthy', assignedAt: '2026-12-06T05:08:00Z', evidenceId: null,
    })
    return crabs.find((c) => c.crabCode === crabCode)!
  })

  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Xếp cua vào hộp' }).click()

  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  // Chưa chọn hộp -> không hiện khung chụp thủ công.
  await expect(dialog.getByText('Chọn một hộp trống ở trên trước khi xác nhận.')).toBeVisible()
  await expect(dialog.getByText('Chụp hộp đã có cua')).toHaveCount(0)

  const rackSelect = dialog.getByRole('combobox', { name: 'Chọn dàn' })
  // Chọn Dàn 2 (không có RailCamera) rồi chọn hộp 2 -> chỉ hiện chụp thủ công.
  await rackSelect.selectOption('A::2')
  await dialog.getByRole('button', { name: /^Hộp 2 ·/ }).click()
  await expect(dialog.getByText('Chụp hộp đã có cua')).toBeVisible()
  await expect(dialog.getByText('Quét cả dàn sau')).toHaveCount(0)

  // Chuyển sang Dàn 1 (có RC-01) và chọn hộp 1 -> mặc định Quét cả dàn sau, không bắt quét từng hộp.
  await rackSelect.selectOption('A::1')
  await dialog.getByRole('button', { name: /^Hộp 1 ·/ }).click()
  await expect(dialog.getByText('Quét cả dàn sau')).toBeVisible()
  await expect(dialog.getByRole('button', { name: /Quét hộp/ })).toHaveCount(0)

  // Xếp con mới nhất C-000102 vào hộp 1 -> dialog tự mở tiếp cho C-000101 mà không đóng.
  await dialog.getByRole('button', { name: 'Xếp vào hộp' }).click()
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('combobox', { name: 'Con cua' })).toHaveValue('C-000101')

  // Xếp con cuối cùng C-000101 vào hộp 3 -> dialog tự đóng.
  await dialog.getByRole('button', { name: /^Hộp 3 ·/ }).click()
  await dialog.getByRole('button', { name: 'Xếp vào hộp' }).click()
  await expect(dialog).toBeHidden()

  expect(api.sent('POST', '/api/evidence')).toEqual([])
  expect(api.sent('POST', `/api/batches/${CODE}/box-assignments`).map((c) => c.body)).toEqual([
    { crabCode: 'C-000102', slotCode: '1', replacesCrabCode: null },
    { crabCode: 'C-000101', slotCode: '3', replacesCrabCode: null },
  ])

  // Trên tab Lưu nuôi (2/7 con, còn thiếu 5 con chờ nhập nguồn): hiện hộp Chờ quét ảnh và nút Quét cả dàn R01.
  await expect(page.getByText(/Đã xếp 2\/7 con vào hộp \(còn thiếu 5 con chờ nhập nguồn\)/)).toBeVisible()
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await expect(page.getByRole('button', { name: /^1 / })).toContainText('Chờ quét ảnh')
  await expect(page.getByRole('button', { name: /^3 / })).toContainText('Chờ quét ảnh')

  await page.getByRole('button', { name: 'Quét cả dàn R01 (2 hộp)' }).click()
  const [scanCmd] = api.sent('POST', '/api/devices/RC-01/commands')
  expect(scanCmd?.body).toEqual({ commandType: 'ScanRack', boxCode: null, reason: 'Quét cả dàn xác nhận ảnh thả cua' })

  await expect(page.getByText('Đã quét dàn R01 và xác nhận đủ ảnh thả cua.')).toBeVisible({ timeout: 6000 })
  await expect(page.getByRole('button', { name: /^1 / })).toContainText('Khoẻ')
  await expect(page.getByRole('button', { name: /^3 / })).toContainText('Khoẻ')
})

test('tab Lưu nuôi hiển thị đủ 6 hộp cùng dàn theo trạng thái (xanh có cua, trắng trống)', async ({ page, api }) => {
  const farmSlots = [
    boxOf('1', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1, batchCode: CODE }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
    boxOf('3', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 3 }),
    boxOf('4', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 1 }),
    boxOf('5', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 2 }),
    boxOf('6', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 3 }),
  ]
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [{
    slotCode: '1', slotStatus: 'Occupied', rowCode: 'A', rackNo: 1,
    tierNo: 1, columnNo: 1, crabCode: 'CUGG01', crabCondition: 'Healthy', assignedAt: '2026-12-06T05:00:00Z',
  }])

  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()

  const box1 = page.getByRole('button', { name: /^1 / })
  const box2 = page.getByRole('button', { name: /^2 / })
  const box6 = page.getByRole('button', { name: /^6 / })
  await expect(box1).toHaveClass(/is-occupied/)
  await expect(box2).toHaveClass(/is-empty/)
  await expect(box6).toHaveClass(/is-empty/)

  await box2.click()
  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('button', { name: /Hộp 2/ })).toHaveAttribute('aria-pressed', 'true')
})

test('AssignBoxDialog ưu tiên con QC vừa kiểm mới nhất và SourcingTab chỉ dẫn đúng theo hasHolding', async ({ page, api }) => {
  api.get(`/api/batches/${CODE}/crab-units`, [
    crabOf('C-OLD', null, { inventoryStatus: 'Received', receivedWeightG: 350, receivedAt: '2026-12-06T05:00:00Z' }),
    crabOf('C-NEW', null, { inventoryStatus: 'Received', receivedWeightG: 390, receivedAt: '2026-12-06T05:05:00Z' }),
  ])
  api.get(`/api/batches/${CODE}/procurement-orders`, [{
    poNo: 'PO-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: '350-450g', quantity: 2, unitPrice: 150_000, status: 'PartiallyReceived', receivedCount: 1,
  }])

  // 1. Lô có lưu nuôi đang Sourcing -> ưu tiên con mới nhất C-NEW trong modal và có link sang Lưu nuôi ở tab Nguồn cua.
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: true }))
  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Xếp cua vào hộp' }).click()
  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(dialog.getByRole('combobox', { name: 'Con cua' })).toHaveValue('C-NEW')
  await expect(dialog.getByRole('combobox', { name: 'Con cua' }).locator('option')).toHaveText([
    /^Con 2 · C-NEW · 390 g/,
    /^Con 1 · C-OLD · 350 g/,
  ])
  await dialog.getByRole('button', { name: 'Đóng' }).first().click()

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await expect(fact(page, 'Thả bù tối đa')).toHaveText('54 con')
  await expect(page.getByText(/Đang có 2 con vừa kiểm đạt chờ xếp vào hộp/)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sang Lưu nuôi xếp hộp ngay' })).toBeVisible()

  // 2. Lô không lưu nuôi (hasHolding: false) -> chỉ dẫn đi thẳng sang Thu hoạch và phân hạng.
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: false }))
  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await expect(page.getByText('Thả bù tối đa')).toHaveCount(0)
  await expect(page.getByText(/Lô thương mại không lưu nuôi/)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sang Thu hoạch và phân hạng' })).toBeVisible()
})

test('tab Lưu nuôi vẫn tự cập nhật con QC vừa duyệt khi Lô đã chuyển sang InProduction sau con đầu tiên', async ({ page, api }) => {
  let qcApproved = false
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', hasHolding: true, fundedQuantity: 6 }))
  api.get(`/api/batches/${CODE}/crab-units`, () => (qcApproved
    ? [
      crabOf('C-000101', '1', { inventoryStatus: 'Holding' }),
      crabOf('C-NEXT', null, { inventoryStatus: 'Received', receivedWeightG: 405, receivedAt: '2026-12-06T06:00:00Z' }),
    ]
    : [crabOf('C-000101', '1', { inventoryStatus: 'Holding' })]))
  api.get('/api/boxes/layout', () => boxLayoutOf([
    boxOf('1', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1, batchCode: CODE }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
  ]))
  api.get(`/api/batches/${CODE}/boxes`, [{
    slotCode: '1', slotStatus: 'Occupied', rowCode: 'A', rackNo: 1,
    tierNo: 1, columnNo: 1, crabCode: 'C-000101', crabCondition: 'Healthy', assignedAt: '2026-12-06T05:00:00Z',
  }])

  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await page.getByRole('button', { name: /^2 / }).click()

  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(dialog.getByText('Không còn con nào chờ xếp hộp.')).toBeVisible()

  qcApproved = true
  await expect(dialog.getByRole('combobox', { name: 'Con cua' })).toHaveValue('C-NEXT', { timeout: 6000 })
})

test('Nhận lô nguồn chặn khai báo vượt số con còn lại của đơn hoặc khi đang có phiếu chờ kiểm đủ', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: true }))
  api.get(`/api/batches/${CODE}/procurement-orders`, [{
    poNo: 'PO-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: '350-450g', quantity: 7, unitPrice: 150_000, status: 'Ordered', receivedCount: 0,
  }])
  api.get(`/api/batches/${CODE}/goods-receipts`, [])

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await expect(page.getByText(/150\.000.*\/kg/)).toBeVisible()
  await page.getByRole('button', { name: 'Lập đơn' }).click()
  const orderDialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await expect(orderDialog.getByLabel(/Số con đặt mua/)).toBeEnabled()
  await expect(orderDialog.getByText('Còn được đặt: 607 con')).toBeVisible()
  await expect(orderDialog.getByLabel(/Ngày giao dự kiến/)).toBeVisible()
  await expect(orderDialog.getByLabel(/Giá mỗi kg/)).toHaveCount(0)
  await expect(orderDialog.getByLabel(/Quy cách thoả thuận/)).toHaveCount(0)
  await expect(orderDialog.getByText('Tuỳ chọn thêm')).toHaveCount(0)
  await orderDialog.getByRole('button', { name: 'Đóng' }).first().click()

  await page.getByRole('button', { name: 'Nhận cua' }).click()

  const dialog = page.getByRole('dialog', { name: 'Nhận cua' })
  await expect(dialog.getByLabel(/Vùng xuất xứ/)).toHaveCount(0)
  await expect(dialog.getByText('Tuỳ chọn thêm')).toHaveCount(0)
  await dialog.getByLabel(/Số con/).fill('10')
  await dialog.getByLabel(/Khối lượng/).fill('3.5')

  await expect(dialog.getByText('Không vượt quá 7 con còn lại của đơn')).toBeVisible()
  const submitBtn = dialog.getByRole('button', { name: 'Lập phiếu nhận' })
  await expect(submitBtn).toBeDisabled()

  await dialog.getByLabel(/Số con/).fill('7')
  await expect(dialog.getByText('Không vượt quá 7 con còn lại của đơn')).toHaveCount(0)

  // Bình quân 0.4 kg / 7 con (~57 g/con) nằm ngoài khoảng hợp lý -> chặn lập phiếu.
  await dialog.getByLabel(/Khối lượng/).fill('0.4')
  await expect(dialog.getByText(/Bình quân 57 g\/con nằm ngoài khoảng hợp lý 80 – 1\.500 g\/con/)).toBeVisible()
  await expect(submitBtn).toBeDisabled()

  await dialog.getByLabel(/Khối lượng/).fill('3.5')
  await expect(dialog.getByText('Bình quân ~500 g/con')).toBeVisible()
  await expect(submitBtn).toBeEnabled()

  const vnIso = (offsetDays: number) =>
    new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(Date.now() + offsetDays * 86_400_000))
  await dialog.getByLabel(/Ngày thu/).fill(vnIso(1))
  await expect(dialog.getByText('Ngày thu hoạch không được ở tương lai')).toBeVisible()
  await expect(submitBtn).toBeDisabled()

  await dialog.getByLabel(/Ngày thu/).fill(vnIso(-8))
  await expect(dialog.getByText('Ngày thu hoạch phải trong vòng 7 ngày gần nhất')).toBeVisible()
  await expect(submitBtn).toBeDisabled()

  await dialog.getByLabel(/Ngày thu/).fill(vnIso(0))
  await expect(submitBtn).toBeEnabled()

  // Khi đơn đã có phiếu Inspecting khai báo đủ 7 con -> chặn lập thêm phiếu song song.
  api.get(`/api/batches/${CODE}/goods-receipts`, [{
    receiptNo: 'GR-01', poNo: 'PO-01', lotCode: 'LOT-01', originRegion: 'Năm Căn, Cà Mau',
    harvestedOn: '2026-12-06', declaredCount: 7, declaredWeightKg: 3.5, receivedAt: '2026-12-06T06:00:00Z',
    status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0, qcUserId: 103, completedAt: null,
  }])
  await page.reload()
  await page.getByRole('button', { name: 'Nhận cua' }).click()

  const blockedDialog = page.getByRole('dialog', { name: 'Nhận cua' })
  await expect(blockedDialog.getByText(/Đơn đang có phiếu chờ kiểm đủ số con còn lại/)).toBeVisible()
  await expect(blockedDialog.getByRole('button', { name: 'Lập phiếu nhận' })).toBeDisabled()
})

test('Lập đơn đủ trần không chớp lỗi "tối đa 0 con" khi danh sách đơn cập nhật trong lúc đang gửi', async ({ page, api }) => {
  const po = {
    poNo: 'PO-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: 'Cua thịt', quantity: 7, unitPrice: 150_000, status: 'Ordered', receivedCount: 0,
  }
  let orders: typeof po[] = []
  let releasePost: (() => void) | null = null

  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: false, plannedQuantity: 7, fundedQuantity: 7 }))
  api.get('/api/parties/directory', [
    { partyId: 10, partyCode: 'DT10', legalName: 'Vựa Long Bình', partyType: 'Household', verificationStatus: 'Verified', activeRoles: ['Supplier'] },
  ])
  api.get(`/api/batches/${CODE}/procurement-orders`, () => orders)
  api.post(`/api/batches/${CODE}/procurement-orders`, async () => {
    orders = [po]
    await new Promise<void>((resolve) => { releasePost = resolve })
    return po
  })

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await page.getByRole('button', { name: 'Lập đơn' }).click()

  const dialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await dialog.getByLabel(/Nhà cung cấp/).selectOption('10')
  await expect(dialog.getByLabel(/Số con đặt mua/)).toHaveValue('7')
  await expect(dialog.getByLabel(/Số con đặt mua/)).toBeEnabled()
  await expect(dialog.getByText('Còn được đặt: 7 con')).toBeVisible()
  await expect(dialog.getByLabel(/Giá mỗi kg/)).toHaveCount(0)
  await expect(dialog.getByLabel(/Quy cách thoả thuận/)).toHaveCount(0)
  await expect(dialog.getByText('Tuỳ chọn thêm')).toHaveCount(0)

  await dialog.getByRole('button', { name: /Lập đơn/ }).click()
  await expect.poll(() => releasePost !== null).toBe(true)

  // Chờ qua một chu kỳ poll (3s) để GET /procurement-orders trả 7/7 -> maxOrder thành 0 trong lúc POST đang gửi.
  await page.waitForTimeout(3200)
  await expect(dialog.getByText(/Vượt số con còn được đặt của lô/)).toHaveCount(0)
  await expect(dialog.getByText(/Lô đã đặt mua đủ số con tối đa/)).toHaveCount(0)

  releasePost!()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByText('Đã lập đơn mua nguồn.')).toBeVisible()
})

test('tab Lưu nuôi hiển thị ngay mô hình 3D và danh sách hộp trống khi lô chưa có con nào vào hộp', async ({ page, api }) => {
  const farmSlots = [
    boxOf('1', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 2 }),
    boxOf('3', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 3 }),
    boxOf('4', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 1 }),
    boxOf('5', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 2 }),
    boxOf('6', 'Occupied', { rowCode: 'A', rackNo: 1, tierNo: 2, columnNo: 3, batchCode: 'OTHER-BATCH' }),
    boxOf('201', 'Occupied', { rowCode: 'A', rackNo: 2, tierNo: 1, columnNo: 1, batchCode: null }),
  ]
  let currentLayout = boxLayoutOf(farmSlots)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: true }))
  api.get('/api/boxes/layout', () => currentLayout)
  api.get(`/api/batches/${CODE}/boxes`, [])

  await page.goto(`/operator/batches/${CODE}/holding`)
  await expect(page.getByText('Lô chưa dùng hộp nào')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Sơ đồ 3D' })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('.op-3d-host canvas')).toBeVisible()

  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  for (const n of ['1', '2', '3', '4', '5']) {
    await expect(page.getByRole('button', { name: new RegExp(`^${n} `) })).toHaveClass(/is-empty/)
  }
  await expect(page.getByRole('button', { name: /^6 / })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /^201 / })).toHaveCount(0)

  await page.getByRole('button', { name: /^1 / }).click()
  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('button', { name: /Hộp 1/ })).toHaveAttribute('aria-pressed', 'true')
  await assignment.getByRole('button', { name: 'Đóng' }).first().click()

  currentLayout = boxLayoutOf([])
  await page.reload()
  await expect(page.getByText('Lô chưa dùng hộp nào')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xếp con cua đầu tiên' })).toBeVisible()
})

test('Kiểm đầu vào từ xa: chặn khi chưa đủ OnSite, mở khi đủ hạn mức, tự cân + ảnh + xếp hộp tạm và gửi QC duyệt', async ({ page, api }) => {
  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 8.76, longitude: 105.05 })

  const farmSlots = [boxOf('1', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 })]
  const po = {
    poNo: 'PO-R01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: 'Cua thịt', quantity: 10, unitPrice: 150_000, status: 'Ordered', receivedCount: 0,
  }
  let quota = {
    eligible: false,
    blockedReason: 'Cần kiểm trực tiếp OnSite tối thiểu 40 con (80% sản lượng cấp vốn; hiện đạt 0 con) trước khi lập phiếu kiểm từ xa.',
    fundedQuantity: 50,
    minOnSiteRequired: 40,
    onSiteAccepted: 0,
    minOnSitePct: 80,
    maxPerReceipt: 10,
    batchRemoteCap: 5,
    remoteUsed: 0,
    remoteRemaining: 5,
    slaHours: 24,
  }
  let receipts: Record<string, unknown>[] = []
  let inspections: Record<string, unknown>[] = []
  let crabs: ReturnType<typeof crabOf>[] = []

  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', hasHolding: true, plannedQuantity: 50, fundedQuantity: 50 }))
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [])
  api.get(`/api/batches/${CODE}/crab-units`, () => crabs)
  api.get(`/api/batches/${CODE}/procurement-orders`, [po])
  api.get(`/api/batches/${CODE}/goods-receipts`, () => receipts)
  api.get(`/api/batches/${CODE}/remote-intake-quota`, () => quota)

  api.post('/api/procurement-orders/PO-R01/receipts', (call) => {
    const receipt = {
      receiptNo: 'GR-R01', poNo: 'PO-R01', lotCode: 'LOT-R01', originRegion: 'Năm Căn', harvestedOn: '2026-12-06',
      declaredCount: 1, declaredWeightKg: 0.35, receivedAt: '2026-12-06T10:00:00Z', status: 'Inspecting',
      acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0, qcUserId: 103, completedAt: null,
      inspectionMode: (call.body as { inspectionMode?: string }).inspectionMode ?? 'Remote',
      remoteSubmittedAt: null, remoteReviewDueAt: null, remoteReviewNote: null,
    }
    receipts = [receipt]
    return receipt
  })
  api.get('/api/goods-receipts/GR-R01', () => receipts[0])
  api.get('/api/goods-receipts/GR-R01/inspections', () => inspections)
  api.post('/api/evidence', {
    id: 901, batchCode: CODE, slotCode: null, source: 'InAppCapture', evidenceKind: 'ScaleTicket',
    capturedAt: '2026-12-06T10:01:00Z', receivedAt: '2026-12-06T10:01:00Z', reviewStatus: 'Accepted', riskScore: 0, crabDetected: true,
  })
  api.get('/api/goods-receipts/GR-R01/evidence/901/image', file(PNG, 'image/png'))
  api.post('/api/goods-receipts/GR-R01/remote-intake', () => {
    const r = receipts[0] as Record<string, unknown>
    r.acceptedCount = 1
    r.acceptedWeightG = 350
    const row = {
      inspectionNo: 'QC-R01', conclusion: 'Hold', rejectReason: null, crabCode: 'CU-R01', weightG: 350,
      intakeEvidenceId: 901, hasGradeAiWeight: false, crabInventoryStatus: 'PendingVerification', slotCode: '1',
      boxEvidenceId: null, intakeLatitude: 8.76, intakeLongitude: 105.05, intakeCrabDetected: true,
      intakeCapturedAt: '2026-12-06T10:01:00Z',
    }
    inspections = [row]
    crabs = [crabOf('CU-R01', '1', { inventoryStatus: 'PendingVerification', receivedWeightG: 350 })]
    return row
  })
  api.post('/api/goods-receipts/GR-R01/submit-remote', () => {
    const r = receipts[0] as Record<string, unknown>
    r.status = 'PendingVerification'
    r.remoteSubmittedAt = '2026-12-06T10:05:00Z'
    r.remoteReviewDueAt = '2026-12-07T10:05:00Z'
    return r
  })

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await page.getByRole('button', { name: 'Nhận cua' }).click()
  const receiptDlg = page.getByRole('dialog', { name: 'Nhận cua' })
  await expect(receiptDlg.locator('input[type="radio"]').nth(1)).toBeDisabled()
  await expect(receiptDlg.getByText(/Cần kiểm trực tiếp OnSite tối thiểu 40 con/)).toHaveCount(0)
  await expect(receiptDlg.getByText('Nhân viên kiểm phẩm xuống trại hoặc trạm kiểm từng con')).toHaveCount(0)
  await receiptDlg.getByRole('button', { name: 'Đóng' }).first().click()

  quota = {
    ...quota,
    eligible: true,
    blockedReason: '',
    onSiteAccepted: 42,
  }
  await page.reload()
  await page.getByRole('button', { name: 'Nhận cua' }).click()
  await receiptDlg.getByText('Kiểm từ xa', { exact: true }).click()
  await expect(receiptDlg.getByText('Tối đa 5 con')).toBeVisible()
  await receiptDlg.getByLabel(/Số con/).fill('1')
  await receiptDlg.getByLabel(/Khối lượng/).fill('0.35')
  await receiptDlg.getByRole('button', { name: 'Lập phiếu nhận' }).click()

  const detailDlg = page.getByRole('dialog', { name: 'Phiếu nhận hàng' })
  await expect(detailDlg.getByText(/Tự kiểm đầu vào · Con thứ 1\/1/)).toBeVisible()
  const createCall = api.sent('POST', '/api/procurement-orders/PO-R01/receipts')[0]
  expect((createCall?.body as { inspectionMode?: string })?.inspectionMode).toBe('Remote')

  await detailDlg.getByLabel(/Khối lượng cân ngoài/).fill('350')
  await detailDlg.locator('input[type="file"]').setInputFiles(photo('can-cua.png'))
  await detailDlg.getByLabel(/Xếp tạm vào hộp/).selectOption('1')
  await detailDlg.getByRole('button', { name: 'Ghi con thứ 1 (chờ duyệt)' }).click()

  await expect(detailDlg.getByText('CU-R01')).toBeVisible()
  const intakeCall = api.sent('POST', '/api/goods-receipts/GR-R01/remote-intake')[0]
  expect(intakeCall?.body).toMatchObject({ weightG: 350, intakeEvidenceId: 901, slotCode: '1' })

  await detailDlg.getByRole('button', { name: 'Gửi QC duyệt từ xa' }).click()
  await expect(detailDlg.getByText('Chờ duyệt từ xa')).toBeVisible()
  expect(api.sent('POST', '/api/goods-receipts/GR-R01/submit-remote')).toHaveLength(1)
})

test('QC duyệt phiếu kiểm đầu vào từ xa hiển thị ảnh, GPS, AI và duyệt đạt qua remote-review', async ({ page, api }) => {
  const qcUser = await signIn(page, 'QcInspector')
  let currentReceipt = {
    receiptNo: 'GR-R01', poNo: 'PO-R01', lotCode: 'LOT-R01', originRegion: 'Năm Căn', harvestedOn: '2026-12-06',
    declaredCount: 1, declaredWeightKg: 0.35, receivedAt: '2026-12-06T10:00:00Z', status: 'PendingVerification',
    acceptedCount: 1, rejectedCount: 0, acceptedWeightG: 350, qcUserId: qcUser.userId, completedAt: null as string | null,
    inspectionMode: 'Remote', remoteSubmittedAt: '2026-12-06T10:05:00Z', remoteReviewDueAt: '2026-12-07T10:05:00Z',
    remoteReviewNote: null as string | null,
  }

  api.get('/api/qc/tasks', [{
    assignmentId: 801, kind: 'IncomingInspection', batchCode: CODE, targetType: 'GoodsReceipt', targetId: 99, assignedAt: '2026-12-06T10:05:00Z',
    location: { siteName: 'Trại Chà Là', siteType: 'Farm', address: 'Năm Căn, Cà Mau', latitude: 8.76, longitude: 105.05, contactName: 'Năm', contactPhone: '0903000111' },
  }])
  api.get(`/api/batches/${CODE}`, {
    batchCode: CODE, title: 'Cua gạch Năm Căn vụ tháng 10', crabType: 'RoeCrab', status: 'InProduction', batchMode: 'P', executorName: 'HTX Cua Năm Căn', hasHolding: true,
  })
  api.get(`/api/batches/${CODE}/procurement-orders`, [{
    poNo: 'PO-R01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: 'Cua thịt', quantity: 10, unitPrice: 150_000, status: 'Ordered', receivedCount: 0,
  }])
  api.get(`/api/batches/${CODE}/crab-units`, [
    crabOf('CU-R01', '1', { lotCode: 'LOT-R01', inventoryStatus: 'PendingVerification', receivedWeightG: 350 }),
  ])
  api.get('/api/goods-receipts/GR-R01', () => currentReceipt)
  api.get('/api/goods-receipts/GR-R01/inspections', [{
    inspectionNo: 'QC-R01', conclusion: 'Hold', rejectReason: null, crabCode: 'CU-R01', weightG: 350,
    intakeEvidenceId: 901, hasGradeAiWeight: false, crabInventoryStatus: 'PendingVerification', slotCode: '1',
    boxEvidenceId: null, intakeLatitude: 8.76, intakeLongitude: 105.05, intakeCrabDetected: true,
    intakeCapturedAt: '2026-12-06T10:01:00Z',
  }])
  api.get('/api/goods-receipts/GR-R01/evidence/901/image', file(PNG, 'image/png'))
  api.post('/api/goods-receipts/GR-R01/remote-review', () => {
    currentReceipt = { ...currentReceipt, status: 'Completed', completedAt: '2026-12-06T10:15:00Z' }
    return currentReceipt
  })

  await page.goto(`/qc/incoming/GR-R01?batch=${CODE}`)
  await expect(page.getByText('Kiểm từ xa')).toBeVisible()
  await expect(page.getByText('AI: Có cua')).toBeVisible()
  await expect(page.getByText('Hộp 1').first()).toBeVisible()
  await expect(page.getByText('Cân ngoài')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Yêu cầu chụp lại' })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Từ chối phiếu' })).toBeDisabled()

  await page.getByRole('button', { name: 'Duyệt đạt' }).click()
  await expect(page.getByText('Đã kiểm xong')).toBeVisible()
  const reviewCall = api.sent('POST', '/api/goods-receipts/GR-R01/remote-review')[0]
  expect(reviewCall?.body).toEqual({ decision: 'Approve', note: null })
  expect(api.calls.filter((c) => c.path.endsWith('/final-weight') || c.path.endsWith('/gradeai'))).toEqual([])
})

test('Người nuôi huỷ phiếu nhận hàng rỗng chưa kiểm con nào để trả lại hạn mức', async ({ page, api }) => {
  const po = {
    poNo: 'PO-CANCEL', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: 'Cua thịt', quantity: 10, unitPrice: 150_000, status: 'Ordered', receivedCount: 0,
  }
  let receipt = {
    receiptNo: 'GR-EMPTY', poNo: 'PO-CANCEL', lotCode: 'LOT-EMPTY', originRegion: 'Năm Căn', harvestedOn: '2026-12-06',
    declaredCount: 4, declaredWeightKg: 1.4, receivedAt: '2026-12-06T10:00:00Z', status: 'Inspecting',
    acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0, qcUserId: 103, completedAt: null as string | null,
    inspectionMode: 'OnSite', remoteSubmittedAt: null, remoteReviewDueAt: null, remoteReviewNote: null as string | null,
  }
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: true, plannedQuantity: 10, fundedQuantity: 10 }))
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get(`/api/batches/${CODE}/procurement-orders`, [po])
  api.get(`/api/batches/${CODE}/goods-receipts`, () => [receipt])
  api.get('/api/goods-receipts/GR-EMPTY', () => receipt)
  api.get('/api/goods-receipts/GR-EMPTY/inspections', [])
  api.post('/api/goods-receipts/GR-EMPTY/cancel', ({ body }) => {
    const reason = (body as { reason?: string | null })?.reason ?? null
    receipt = { ...receipt, status: 'Cancelled', completedAt: '2026-12-06T10:05:00Z', remoteReviewNote: reason }
    return receipt
  })

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await page.getByText('Năm Căn', { exact: true }).click()
  const detailDlg = page.getByRole('dialog', { name: 'Phiếu nhận hàng' })
  await detailDlg.getByRole('button', { name: 'Huỷ phiếu này' }).click()

  const confirmDlg = page.getByRole('dialog', { name: 'Huỷ phiếu nhận hàng' })
  await confirmDlg.getByLabel(/Lý do huỷ/).fill('Nhập nhầm số con')
  await confirmDlg.getByRole('button', { name: 'Huỷ phiếu', exact: true }).click()

  await expect(page.getByText('Đã huỷ', { exact: true })).toBeVisible()
  expect(api.sent('POST', '/api/goods-receipts/GR-EMPTY/cancel')[0]?.body).toEqual({ reason: 'Nhập nhầm số con' })
})

test('Admin đổi QC và đóng phiếu sự cố trên tab Kiểm phẩm của Lô', async ({ page, api }) => {
  await signIn(page, 'PlatformAdmin')
  mockAdmin(api)
  const adminCode = fundingDetail.batch.batchCode
  let stuckReceipt = {
    receiptNo: 'GR-STUCK', poNo: 'PO-01', lotCode: 'LOT-01', originRegion: 'Ngọc Hiển', harvestedOn: '2026-12-06',
    declaredCount: 3, declaredWeightKg: 1.2, receivedAt: '2026-12-06T08:00:00Z', status: 'Inspecting',
    acceptedCount: 1, rejectedCount: 0, acceptedWeightG: 400, qcUserId: 201, completedAt: null as string | null,
    inspectionMode: 'OnSite', remoteSubmittedAt: null, remoteReviewDueAt: null, remoteReviewNote: null as string | null,
  }
  api.get(`/api/batches/${adminCode}/grading`, {
    batchCode: adminCode, batchStatus: fundingDetail.batch.status, crabType: 'RoeCrab', ruleSetVersion: 1,
    received: 1, notMeasured: 1, draft: 0, hold: 0, approved: 0, rejected: 0, substandard: 0, bySpec: [], assignedQcUserId: null, hasHolding: true, qcStage: 'Unassigned', qcArrivedAt: null,
  })
  api.get(`/api/batches/${adminCode}/site-visits`, [])
  api.get(`/api/batches/${adminCode}/procurement-orders`, [])
  api.get('/api/admin/qc-inspectors', [
    { userId: 201, fullName: 'QC Nguyễn A', email: 'qca@test.local', phone: null, status: 'Active', activeAssignments: 1 },
    { userId: 202, fullName: 'QC Trần B', email: 'qcb@test.local', phone: null, status: 'Active', activeAssignments: 0 },
  ])
  api.get(`/api/batches/${adminCode}/goods-receipts`, () => [stuckReceipt])
  api.post('/api/admin/goods-receipts/GR-STUCK/reassign-qc', () => {
    stuckReceipt = { ...stuckReceipt, qcUserId: 202 }
    return stuckReceipt
  })
  api.post('/api/admin/goods-receipts/GR-STUCK/admin-close', ({ body }) => {
    stuckReceipt = {
      ...stuckReceipt,
      status: 'Completed',
      completedAt: '2026-12-06T12:00:00Z',
      remoteReviewNote: (body as { reason: string }).reason,
    }
    return stuckReceipt
  })

  await page.goto(`/admin/batches/${adminCode}?tab=qc`)
  await expect(page.getByText('GR-STUCK')).toBeVisible()
  await expect(page.getByText('QC Nguyễn A')).toBeVisible()

  await page.getByRole('button', { name: 'Đổi QC' }).click()
  const reassignDlg = page.getByRole('dialog', { name: 'Phân công lại QC cho phiếu nhận' })
  await reassignDlg.getByLabel(/Lý do xử lý/).fill('QC A hỏng điện thoại')
  await reassignDlg.getByRole('button', { name: 'Phân công lại ngẫu nhiên' }).click()

  await expect(page.getByRole('cell', { name: 'QC Trần B' })).toBeVisible()
  expect(api.sent('POST', '/api/admin/goods-receipts/GR-STUCK/reassign-qc')[0]?.body).toEqual({ reason: 'QC A hỏng điện thoại' })

  await page.getByRole('button', { name: 'Đóng sự cố' }).click()
  const closeDlg = page.getByRole('dialog', { name: 'Đóng phiếu nhận sự cố' })
  await closeDlg.getByLabel(/Lý do xử lý/).fill('Chốt phần đã kiểm')
  await closeDlg.getByRole('button', { name: 'Xác nhận đóng / huỷ' }).click()

  await expect(page.getByText('Đã kiểm xong')).toBeVisible()
  expect(api.sent('POST', '/api/admin/goods-receipts/GR-STUCK/admin-close')[0]?.body).toEqual({ reason: 'Chốt phần đã kiểm' })
})

test('Lô T cho sửa Số con đặt mua, chọn Ngày giao dự kiến và bắt buộc nhập Giá mỗi kg', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ batchMode: 'T', status: 'Sourcing', hasHolding: false, plannedQuantity: 10, fundedQuantity: null }))
  api.get('/api/parties/directory', [
    { partyId: 10, partyCode: 'DT10', legalName: 'Vựa Long Bình', partyType: 'Household', verificationStatus: 'Verified', activeRoles: ['Supplier'] },
  ])
  api.get(`/api/batches/${CODE}/procurement-orders`, [])
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  api.post(`/api/batches/${CODE}/procurement-orders`, (call) => ({
    poNo: 'PO-T01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-11', expectedDeliveryDate: (call.body as { expectedDeliveryDate?: string }).expectedDeliveryDate ?? '2026-12-12',
    agreedSpec: '', quantity: (call.body as { quantity?: number }).quantity ?? 10, unitPrice: (call.body as { unitPrice?: number }).unitPrice ?? 0,
    status: 'Ordered', receivedCount: 0,
  }))

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await page.getByRole('button', { name: 'Lập đơn' }).click()

  const dialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await expect(dialog.getByLabel(/Số con đặt mua/)).toHaveValue('10')
  await expect(dialog.getByLabel(/Số con đặt mua/)).toBeEnabled()
  await expect(dialog.getByText('Còn được đặt: 10 con')).toBeVisible()
  await expect(dialog.getByLabel(/Ngày giao dự kiến/)).toBeVisible()
  await expect(dialog.getByLabel(/Giá mỗi kg/)).toBeVisible()
  await expect(dialog.getByLabel(/Quy cách thoả thuận/)).toHaveCount(0)
  await expect(dialog.getByText('Tuỳ chọn thêm')).toHaveCount(0)

  await dialog.getByLabel(/Nhà cung cấp/).selectOption('10')
  const submit = dialog.getByRole('button', { name: /Lập đơn/ })
  await expect(submit).toBeDisabled()

  await dialog.getByLabel(/Giá mỗi kg/).fill('180000')
  await expect(submit).toBeEnabled()
  await submit.click()

  await expect(page.getByText('Đã lập đơn mua nguồn.')).toBeVisible()
  const [poReq] = api.sent('POST', `/api/batches/${CODE}/procurement-orders`)
  expect(poReq?.body).toMatchObject({ supplierPartyId: 10, quantity: 10, unitPrice: 180000 })
})

test('Đề nghị thêm nhà cung cấp, đặt tách nhiều đơn theo hạn mức còn lại, validate ngày giao dự kiến và chốt thiếu đơn', async ({ page, api }) => {
  const vnIso = (offsetDays: number) =>
    new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(Date.now() + offsetDays * 86_400_000))

  let orders: Array<Record<string, unknown>> = []
  const suppliers = [
    { partyId: 10, partyCode: 'DT10', legalName: 'Vựa Long Bình', partyType: 'Household', verificationStatus: 'Verified', activeRoles: ['Supplier'] },
  ]

  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ batchMode: 'P', status: 'Sourcing', hasHolding: false, plannedQuantity: 40, fundedQuantity: 36 }))
  api.get('/api/parties/directory', () => suppliers)
  api.get(`/api/batches/${CODE}/procurement-orders`, () => orders)
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  api.post('/api/parties/external', (call) => {
    const body = call.body as { legalName: string; partyType: string; phone: string }
    return {
      partyId: 77,
      partyCode: 'DT77',
      legalName: body.legalName,
      partyType: body.partyType,
      registrationNo: null,
      representative: null,
      phone: body.phone,
      verificationStatus: 'Pending',
      verifiedAt: null,
      roles: [{ roleId: 1, roleType: 'Supplier', status: 'Pending' }],
    }
  })
  api.post(`/api/batches/${CODE}/procurement-orders`, (call) => {
    const body = call.body as { supplierPartyId: number; orderedOn: string; expectedDeliveryDate?: string; quantity: number }
    const created = {
      poNo: 'PO-MULTI-01',
      batchCode: CODE,
      supplierPartyId: body.supplierPartyId,
      supplierName: suppliers.find((s) => s.partyId === body.supplierPartyId)?.legalName ?? '',
      orderedOn: body.orderedOn,
      expectedDeliveryDate: body.expectedDeliveryDate ?? null,
      agreedSpec: '',
      quantity: body.quantity,
      unitPrice: 250_000,
      status: 'Ordered',
      receivedCount: 0,
    }
    orders = [created]
    return created
  })
  api.post('/api/procurement-orders/PO-MULTI-01/close', () => {
    orders = [{ ...orders[0], status: 'Received' }]
    return orders[0]
  })

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await page.getByRole('button', { name: 'Lập đơn' }).click()

  const orderDialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await expect(orderDialog.getByText('Còn được đặt: 36 con')).toBeVisible()
  await orderDialog.getByRole('button', { name: 'Đề nghị thêm nhà cung cấp' }).click()

  const addDlg = page.getByRole('dialog', { name: 'Đề nghị thêm nhà cung cấp' })
  await expect(addDlg.getByText(/chờ Admin xác minh trước khi dùng để lập đơn/)).toBeVisible()
  await addDlg.getByLabel(/Tên pháp lý/).fill('Vựa cua Năm Căn Mới')
  await addDlg.getByLabel(/Điện thoại/).fill('0912345678')
  await addDlg.getByRole('button', { name: 'Gửi đề nghị' }).click()

  await expect(addDlg).toHaveCount(0)
  await expect(orderDialog.getByText(/Đã gửi đề nghị xác minh nhà cung cấp Vựa cua Năm Căn Mới tới Admin/)).toBeVisible()
  await expect(orderDialog.getByLabel(/Nhà cung cấp/)).toHaveValue('')
  await expect(orderDialog.getByLabel(/Nhà cung cấp/).locator('option[value="77"]')).toHaveCount(0)

  await orderDialog.getByLabel(/Nhà cung cấp/).selectOption('10')

  // Validate ngày giao dự kiến ở quá khứ.
  await orderDialog.getByLabel(/Ngày giao dự kiến/).fill(vnIso(-1))
  await expect(orderDialog.getByText('Ngày giao dự kiến không được ở quá khứ')).toBeVisible()
  await expect(orderDialog.getByRole('button', { name: 'Lập đơn' })).toBeDisabled()

  const deliveryDay = vnIso(2)
  await orderDialog.getByLabel(/Ngày giao dự kiến/).fill(deliveryDay)
  await orderDialog.getByLabel(/Số con đặt mua/).fill('25')
  await orderDialog.getByRole('button', { name: 'Lập đơn' }).click()

  await expect(page.getByText('Đã lập đơn mua nguồn.')).toBeVisible()
  expect(api.sent('POST', `/api/batches/${CODE}/procurement-orders`)[0]?.body).toMatchObject({
    supplierPartyId: 10,
    quantity: 25,
    expectedDeliveryDate: deliveryDay,
  })

  // Giả lập đơn đã nhận 23/25 (PartiallyReceived, không còn phiếu mở) -> hiển thị nút Chốt thiếu và trả 2 con hạn mức.
  orders = [{ ...orders[0], status: 'PartiallyReceived', receivedCount: 23 }]
  await page.reload()
  await expect(page.getByRole('button', { name: 'Nhận cua' })).toBeVisible()
  await page.getByRole('button', { name: 'Chốt thiếu' }).click()

  const closeDlg = page.getByRole('dialog', { name: 'Chốt thiếu đơn mua nguồn' })
  await closeDlg.getByLabel(/Lý do/).fill('Vựa hết hàng bù')
  await closeDlg.getByRole('button', { name: 'Xác nhận chốt thiếu' }).click()

  await expect(page.getByText('Đã chốt thiếu đơn mua nguồn và trả lại hạn mức.')).toBeVisible()
  expect(api.sent('POST', '/api/procurement-orders/PO-MULTI-01/close')[0]?.body).toEqual({ reason: 'Vựa hết hàng bù' })
})

test('tab Lưu nuôi với 1.000 hộp tự phân trang sơ đồ 3D theo cụm kệ, tìm nhanh tự nhảy trang và phân trang Danh sách hộp', async ({ page, api }) => {
  const farmSlots = []
  let id = 1
  for (let rackNo = 1; rackNo <= 20; rackNo++) {
    for (let tierNo = 1; tierNo <= 5; tierNo++) {
      for (let colNo = 1; colNo <= 10; colNo++) {
        farmSlots.push(boxOf(String(id).padStart(4, '0'), 'Available', { rowCode: 'A', rackNo, tierNo, columnNo: colNo }))
        id++
      }
    }
  }
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [])

  await page.goto(`/operator/batches/${CODE}/holding`)

  const pager3d = page.getByRole('navigation', { name: 'Phân trang sơ đồ 3D' })
  await expect(pager3d).toBeVisible({ timeout: 15_000 })
  await expect(pager3d).toContainText('Trang 1/10 · Kệ 1 – Kệ 2')
  await expect(pager3d).toContainText('100 / 1.000 hộp')

  // Tìm nhanh hộp 0875 (trên Kệ 18) -> 3D tự nhảy sang Trang 9/10 (Kệ 17 – Kệ 18).
  await page.getByLabel('Tìm hộp trong Lô').fill('0875')
  await expect(pager3d).toContainText('Trang 9/10 · Kệ 17 – Kệ 18')

  // Xoá tìm kiếm rồi chuyển sang Danh sách hộp -> phân trang 100 hộp/trang thay vì vẽ cả 1.000 nút.
  await page.getByLabel('Tìm hộp trong Lô').fill('')
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await expect(page.locator('.op-boxes button')).toHaveCount(100)
  await expect(page.getByText('1–100 trong 1.000 hộp')).toBeVisible()

  await page.getByRole('button', { name: 'Trang sau' }).click()
  await expect(page.getByText('101–200 trong 1.000 hộp')).toBeVisible()
  await expect(page.locator('.op-boxes button')).toHaveCount(100)
})

test('thêm ảnh hộp hằng ngày từ con cua trong tab Lưu nuôi; ảnh AI không thấy cua thì nói rõ chưa được tính', async ({ page, api, context }) => {
  const boxed = crabOf('C-000101', '0101', {
    boxes: [{ slotCode: '0101', reason: 'Stock', assignedAt: daysFromNow(-12), leftAt: null, leaveReason: null, evidenceId: 31 }],
  })
  api.get(`/api/batches/${CODE}/boxes`, [{
    slotCode: '0101', slotStatus: 'Occupied', rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1, crabCode: 'C-000101', crabCondition: 'Healthy', assignedAt: daysFromNow(-12), evidenceId: 31,
  }])
  api.get(`/api/batches/${CODE}/crab-units`, [boxed])
  api.get('/api/crab-units/C-000101', boxed)
  api.get('/api/operators/me/evidence/31/image', file(PNG, 'image/png'))
  api.get(`/api/batches/${CODE}/device-images/paged`, { items: [], page: 1, pageSize: 6, total: 0 })
  let crabDetected = false
  api.post('/api/evidence', () => reply(201, {
    id: 610, batchCode: CODE, slotCode: '0101', capturedAt: daysFromNow(0), receivedAt: daysFromNow(0), latitude: 8.76, longitude: 105.05, sha256: 'd'.repeat(64), perceptualHash: 'd'.repeat(16),
    riskScore: crabDetected ? 0 : 12, reviewStatus: 'Accepted', duplicateMatch: 'None', detection: { crabDetected, confidence: 0.8, modelVersion: 'box-0.2' }, captureRequestId: null, captureRequestStatus: null,
  }))
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ latitude: 8.76, longitude: 105.05 })
  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await page.getByRole('button', { name: /^0101/ }).click()
  await page.getByRole('dialog', { name: 'Con cua C-000101' }).getByRole('button', { name: 'Thêm ảnh hộp hôm nay' }).click()

  const dialog = page.getByRole('dialog', { name: 'Thêm ảnh hộp hôm nay' })
  await expect(dialog.getByRole('button', { name: 'Gửi ảnh' })).toBeDisabled()
  await dialog.getByLabel('Chụp hộp 0101').setInputFiles(photo('hop-trong.png'))
  await dialog.getByRole('button', { name: 'Gửi ảnh' }).click()
  await expect(dialog.getByText(/AI không thấy cua trong ảnh nên ảnh chưa được tính/)).toBeVisible()

  crabDetected = true
  await dialog.getByRole('button', { name: 'Chụp ảnh khác' }).click()
  await dialog.getByLabel('Chụp hộp 0101').setInputFiles(photo('hop-0101.png'))
  await dialog.getByRole('button', { name: 'Gửi ảnh' }).click()
  await expect(dialog.getByText('Ảnh đã vào hồ sơ của hộp.')).toBeVisible()
  // Ảnh hằng ngày là ảnh thường: không kèm sự kiện thả cua, không gắn ảnh gốc.
  expect(api.sent('POST', '/api/evidence').at(-1)!.body).toEqual({
    BatchCode: CODE, SlotCode: '0101', CapturedAt: expect.stringMatching(/^\d{4}-\d{2}-\d{2}T/), Latitude: '8.760000', Longitude: '105.050000', Image: 'file:hop-0101.png',
  })
  await dialog.getByRole('button', { name: 'Xong' }).click()
  await expect(page.getByRole('dialog', { name: 'Con cua C-000101' })).toBeVisible()
})

test('cua đã duyệt hạng không còn liên kết hộp: nhận lại vào hộp phải chọn hộp và ghi lý do (4A)', async ({ page, api }) => {
  const returned = crabOf('C-000101', null, {
    inventoryStatus: 'Graded',
    boxes: [{ slotCode: '0101', reason: 'Stock', assignedAt: daysFromNow(-12), leftAt: daysFromNow(-1), leaveReason: 'Harvested', evidenceId: null }],
  })
  api.get(`/api/batches/${CODE}/crab-units`, [returned])
  api.get('/api/crab-units/C-000101', returned)
  api.post('/api/crab-units/C-000101/move', crabOf('C-000101', '0101', { inventoryStatus: 'Graded' }))
  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByText('Từng con cua').click()
  await page.getByRole('cell', { name: 'C-000101' }).click()
  await page.getByRole('dialog', { name: 'Con cua C-000101' }).getByRole('button', { name: 'Nhận lại vào hộp' }).click()

  const form = page.getByRole('dialog', { name: 'Nhận lại vào hộp' })
  const submit = form.getByRole('button', { name: 'Nhận lại vào hộp', exact: true })
  await expect(submit).toBeDisabled()
  await form.getByRole('button', { name: /Hộp 0101/ }).click()
  await expect(submit).toBeDisabled()
  await form.getByLabel('Lý do').fill('Khách trả lại, đã kiểm còn sống')
  await submit.click()

  await expect.poll(() => api.sent('POST', '/api/crab-units/C-000101/move').length).toBe(1)
  expect(api.sent('POST', '/api/crab-units/C-000101/move')[0]!.body).toEqual({ slotCode: '0101', reason: 'Khách trả lại, đã kiểm còn sống' })
})

test('báo cua chết trong buổi thu hoạch: nói đã gửi QC, con đang chờ không còn nút ghi sự kiện hay chuyển hộp', async ({ page, api, context }) => {
  let crab = crabOf('C-000101', '0101', {
    boxes: [{ slotCode: '0101', reason: 'Stock', assignedAt: daysFromNow(-12), leftAt: null, leaveReason: null, evidenceId: null }],
  })
  api.get(`/api/batches/${CODE}/crab-units`, () => [crab])
  api.get('/api/crab-units/C-000101', () => crab)
  api.get(`/api/batches/${CODE}/device-images/paged`, { items: [], page: 1, pageSize: 6, total: 0 })
  api.post('/api/evidence', reply(201, {
    id: 612, batchCode: CODE, slotCode: '0101', capturedAt: daysFromNow(0), receivedAt: daysFromNow(0), latitude: 8.76, longitude: 105.05, sha256: 'e'.repeat(64), perceptualHash: 'e'.repeat(16),
    riskScore: 0, reviewStatus: 'Accepted', duplicateMatch: 'None', detection: null, captureRequestId: null, captureRequestStatus: null,
  }))
  // Đang có buổi kiểm: máy chủ chỉ mở báo cáo chờ người kiểm, con cua vẫn ở hộp.
  api.post('/api/crab-units/C-000101/events', () => (crab = { ...crab, pendingCheck: 'DeathReport' }))
  await context.grantPermissions(['geolocation'])
  await context.setGeolocation({ latitude: 8.76, longitude: 105.05 })
  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByText('Từng con cua').click()
  await page.getByRole('cell', { name: 'C-000101' }).click()
  const modal = page.getByRole('dialog', { name: 'Con cua C-000101' })
  await modal.getByRole('button', { name: 'Ghi sự kiện' }).click()

  const form = page.getByRole('dialog', { name: 'Ghi sự kiện' })
  await form.getByRole('radio', { name: /^Chết/ }).check({ force: true })
  await form.getByLabel('Chụp hộp 0101').setInputFiles(photo('cua-chet.png'))
  await form.getByRole('button', { name: 'Ghi cua chết' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã gửi báo cáo. Chờ QC xác nhận.' })).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'Đã ghi sự kiện.' })).toHaveCount(0)
  await expect(modal.getByText('Chờ QC xác nhận', { exact: true })).toBeVisible()
  await expect(modal.getByRole('button', { name: 'Ghi sự kiện' })).toHaveCount(0)
  await expect(modal.getByRole('button', { name: 'Chuyển hộp' })).toHaveCount(0)
  expect(api.sent('POST', '/api/crab-units/C-000101/events').map((c) => c.body)).toEqual([{ eventType: 'Died', evidenceId: 612, note: null }])
})

test('lô đang thanh lý sớm không nhắc xếp hộp cho cua chưa xếp, mà báo chờ cân thẳng', async ({ page, api }) => {
  api.get(`/api/batches/${CODE}/procurement-orders`, [{
    poNo: 'PO-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa Long Bình',
    orderedOn: '2026-12-06', agreedSpec: '350-450g', quantity: 2, unitPrice: 150_000, status: 'PartiallyReceived', receivedCount: 1,
  }])
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Liquidating', hasHolding: true }))

  await page.goto(`/operator/batches/${CODE}/holding`)
  await expect(fact(page, 'Chờ cân, chưa xếp hộp')).toHaveText('1 con')
  await expect(page.getByText('Chờ xếp hộp', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Xếp cua vào hộp' })).toHaveCount(0)

  await page.goto(`/operator/batches/${CODE}/sourcing`)
  await expect(page.getByText('Thả bù tối đa')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sang Lưu nuôi xếp hộp ngay' })).toHaveCount(0)
})

test('cua cân thẳng chưa từng ở hộp thì không mời nhận lại vào hộp', async ({ page, api }) => {
  const unboxed = crabOf('C-000101', null, { inventoryStatus: 'Graded' })
  api.get(`/api/batches/${CODE}/crab-units`, [unboxed])
  api.get('/api/crab-units/C-000101', unboxed)
  await page.goto(`/operator/batches/${CODE}/holding`)
  await page.getByText('Từng con cua').click()
  await page.getByRole('cell', { name: 'C-000101' }).click()
  const modal = page.getByRole('dialog', { name: 'Con cua C-000101' })
  await expect(modal.getByText(/g lúc nhận/)).toBeVisible()
  await expect(modal.getByRole('button', { name: 'Nhận lại vào hộp' })).toHaveCount(0)
})
