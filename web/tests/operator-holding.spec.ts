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
  await page.getByRole('button', { name: 'Xếp con cua đầu tiên' }).click()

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
  await page.getByRole('button', { name: 'Xếp con cua đầu tiên' }).click()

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

test('modal Xếp cua cho phép chụp bằng camera dàn (ScanBox) và tự lùi về chụp tay khi dàn không có camera', async ({ page, api }) => {
  const farmSlots = [
    boxOf('1', 'Available', { rowCode: 'A', rackNo: 1, tierNo: 1, columnNo: 1 }),
    boxOf('2', 'Available', { rowCode: 'A', rackNo: 2, tierNo: 1, columnNo: 1 }),
  ]
  const issuedAt = '2026-12-06T04:50:00Z'
  let scanned = false
  api.get('/api/boxes/layout', () => boxLayoutOf(farmSlots))
  api.get(`/api/batches/${CODE}/boxes`, [])
  api.get('/api/operators/me/devices', [
    deviceOf({ deviceCode: 'RC-01', deviceType: 'RailCamera', scopeType: 'Rack', scope: 'R01', status: 'Active' }),
  ])
  api.post('/api/devices/RC-01/commands', (call) => {
    scanned = true
    return { commandId: 88, commandType: (call.body as { commandType: string }).commandType, boxCode: (call.body as { boxCode: string }).boxCode, createdAt: issuedAt }
  })
  api.get('/api/operators/me/slots/1/device-images', () => (scanned ? [{
    deviceImageId: 501,
    slotCode: '1',
    crabCode: null,
    capturedAt: '2026-12-06T04:50:12Z',
    receivedAt: '2026-12-06T04:50:13Z',
    crabDetected: true,
    detectionConfidence: 0.95,
    deviceCode: 'RC-01',
    runId: 'run-1',
  }] : []))
  api.post(`/api/batches/${CODE}/box-assignments`, crabOf('C-000101', '1', { inventoryStatus: 'Holding' }))

  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
  await page.getByRole('button', { name: 'Xếp con cua đầu tiên' }).click()

  const dialog = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  const rackSelect = dialog.getByRole('combobox', { name: 'Chọn dàn' })
  // Chọn Dàn 2 (không có RailCamera) rồi chọn hộp 2 -> chỉ hiện chụp thủ công.
  await rackSelect.selectOption('A::2')
  await dialog.getByRole('button', { name: /^Hộp 2 ·/ }).click()
  await expect(dialog.getByText('Chụp hộp đã có cua')).toBeVisible()
  await expect(dialog.getByRole('button', { name: /Quét hộp/ })).toHaveCount(0)

  // Chuyển sang Dàn 1 (có RC-01) và chọn hộp 1 -> mặc định Camera dàn.
  await rackSelect.selectOption('A::1')
  await dialog.getByRole('button', { name: /^Hộp 1 ·/ }).click()
  const scanBtn = dialog.getByRole('button', { name: 'Quét hộp 1 bằng camera dàn' })
  await expect(scanBtn).toBeVisible()
  await scanBtn.click()

  await expect(dialog.getByText('AI thấy cua · 95%')).toBeVisible({ timeout: 6000 })
  await dialog.getByRole('button', { name: 'Xếp vào hộp' }).click()

  await expect(dialog).toBeHidden()
  expect(api.sent('POST', '/api/evidence')).toEqual([])
  const [assignWrite] = api.sent('POST', `/api/batches/${CODE}/box-assignments`)
  expect(assignWrite?.body).toEqual({ crabCode: 'C-000101', slotCode: '1', deviceImageId: 501, replacesCrabCode: null })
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
