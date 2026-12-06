import { expect, signIn, test } from './support/app'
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
  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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
  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)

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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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
  await expect(dialog.getByText('Quét cả dàn sau (khuyên dùng)')).toHaveCount(0)

  // Chuyển sang Dàn 1 (có RC-01) và chọn hộp 1 -> mặc định Quét cả dàn sau, không bắt quét từng hộp.
  await rackSelect.selectOption('A::1')
  await dialog.getByRole('button', { name: /^Hộp 1 ·/ }).click()
  await expect(dialog.getByText('Quét cả dàn sau (khuyên dùng)')).toBeVisible()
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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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
  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
  await page.getByRole('button', { name: 'Xếp cua vào hộp' }).click()
  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(dialog.getByRole('combobox', { name: 'Con cua' })).toHaveValue('C-NEW')
  await expect(dialog.getByRole('combobox', { name: 'Con cua' }).locator('option')).toHaveText([
    /^#2 · C-NEW · 390 g/,
    /^#1 · C-OLD · 350 g/,
  ])
  await dialog.getByRole('button', { name: 'Đóng' }).first().click()

  await page.goto(`/operator/batches/${CODE}/nguon-cua`)
  await expect(fact(page, 'Thả bù tối đa')).toHaveText('54 con')
  await expect(page.getByText(/Đang có 2 con vừa kiểm đạt chờ xếp vào hộp/)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sang Lưu nuôi xếp hộp ngay' })).toBeVisible()

  // 2. Lô không lưu nuôi (hasHolding: false) -> chỉ dẫn đi thẳng sang Thu hoạch và phân hạng.
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Sourcing', hasHolding: false }))
  await page.goto(`/operator/batches/${CODE}/nguon-cua`)
  await expect(fact(page, 'Thả bù tối đa')).toHaveText('—')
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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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

  await page.goto(`/operator/batches/${CODE}/nguon-cua`)
  await expect(page.getByText(/150\.000.*\/kg/)).toBeVisible()
  await page.getByRole('button', { name: 'Lập đơn' }).click()
  const orderDialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await expect(orderDialog.getByLabel(/Giá mỗi kg/)).toBeVisible()
  await expect(orderDialog.getByText('đ/kg')).toBeVisible()
  await orderDialog.getByRole('button', { name: 'Đóng' }).first().click()

  await page.getByRole('button', { name: 'Nhận lô nguồn' }).click()

  const dialog = page.getByRole('dialog', { name: 'Nhận lô nguồn' })
  await dialog.getByLabel(/Số con/).fill('10')
  await dialog.getByLabel(/Khối lượng/).fill('3.5')
  await dialog.getByLabel(/Vùng xuất xứ/).fill('Năm Căn, Cà Mau')

  await expect(dialog.getByText('Không vượt quá 7 con còn lại của đơn')).toBeVisible()
  const submitBtn = dialog.getByRole('button', { name: 'Lập phiếu nhận' })
  await expect(submitBtn).toBeDisabled()

  await dialog.getByLabel(/Số con/).fill('7')
  await expect(dialog.getByText('Không vượt quá 7 con còn lại của đơn')).toHaveCount(0)
  await expect(submitBtn).toBeEnabled()

  // Khi đơn đã có phiếu Inspecting khai báo đủ 7 con -> chặn lập thêm phiếu song song.
  api.get(`/api/batches/${CODE}/goods-receipts`, [{
    receiptNo: 'GR-01', poNo: 'PO-01', lotCode: 'LOT-01', originRegion: 'Năm Căn, Cà Mau',
    harvestedOn: '2026-12-06', declaredCount: 7, declaredWeightKg: 3.5, receivedAt: '2026-12-06T06:00:00Z',
    status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0, qcUserId: 103, completedAt: null,
  }])
  await page.reload()
  await page.getByRole('button', { name: 'Nhận lô nguồn' }).click()

  const blockedDialog = page.getByRole('dialog', { name: 'Nhận lô nguồn' })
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

  await page.goto(`/operator/batches/${CODE}/nguon-cua`)
  await page.getByRole('button', { name: 'Lập đơn' }).click()

  const dialog = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await dialog.getByLabel(/Nhà cung cấp/).selectOption('10')
  await dialog.getByLabel(/Số con/).fill('7')
  await dialog.getByLabel(/Giá mỗi kg/).fill('150000')
  await dialog.getByLabel(/Quy cách thoả thuận/).fill('Cua thịt')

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

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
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
