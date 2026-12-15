/* Soạn một Lô P RAS tinh gọn (/operator/batches/new và /operator/batches/:code/edit) qua 2 bước:
   1. Thiết lập Lô (ẩn Nhóm cua ngầm FatteningMudCrab, 4 khoảng cân cua đầu vào, tự tính thức ăn & điện nước có nút Sửa,
      bảng giá bán sỉ 2 cột không chữ rác, điều khoản mặc định thu gọn, bỏ Căn cứ vốn tối thiểu)
   2. Hợp đồng & Gửi duyệt (cổng cứng Tài khoản nhận tiền Bên A + xem trước hợp đồng CT-2026-05).
   Danh sách Lô nằm ở operator-lists.spec.ts, trang làm việc của Lô ở operator-workspace.spec.ts. */
import type { BatchRequest, BatchResponse, CostPlanRequest, OperatorResponse, SpecResponse } from '../src/shared/api/api.gen'
import { expect, forbiddenWords, reply, signIn, test, vndPattern } from './support/app'
import { CODE, batchDraft, batchOf, batchRaising, farm, mockOperator, noDevReload, panel } from './support/operator'

const NEW_URL = '/operator/batches/new'
const DRAFT = batchDraft.batchCode
const EDIT_URL = `/operator/batches/${DRAFT}/edit`

const FAT_SIZE_SPECS: SpecResponse[] = [
  { specId: 1, specCode: 'FAT-M-G1', crabType: 'FatteningMudCrab', sizeCode: 'M', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Size M · Cấp 1', refMinPricePerKg: 340_000, refMaxPricePerKg: 400_000 },
  { specId: 2, specCode: 'FAT-L-G1', crabType: 'FatteningMudCrab', sizeCode: 'L', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Size L · Cấp 1', refMinPricePerKg: 390_000, refMaxPricePerKg: 450_000 },
  { specId: 3, specCode: 'FAT-L-SP', crabType: 'FatteningMudCrab', sizeCode: 'L', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua thịt · Size L · Đặc cấp', refMinPricePerKg: 430_000, refMaxPricePerKg: 490_000 },
  { specId: 4, specCode: 'FAT-XL-SP', crabType: 'FatteningMudCrab', sizeCode: 'XL', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua thịt · Size XL · Đặc cấp', refMinPricePerKg: 450_000, refMaxPricePerKg: 510_000 },
  { specId: 5, specCode: 'FAT-OUT-G1', crabType: 'FatteningMudCrab', sizeCode: 'OUT', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Ngoài cỡ' },
]

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  // Form Lô P kiểm tra số hộp trống của trại: giả lập trại có 1.000 hộp trống để tạo Lô.
  api.get('/api/boxes', { items: [], page: 1, pageSize: 1, total: 1000 })
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('tạo Lô P RAS tinh gọn qua 2 bước: ẩn Nhóm cua, chọn khoảng cân, tự tính thức ăn & điện nước, bảng giá 2 cột sạch', async ({ page, api }) => {
  test.slow()
  api.get('/api/specs', (call) => FAT_SIZE_SPECS.filter((s) => !call.query.crabType || s.crabType === call.query.crabType))
  const created = batchOf({
    ...batchDraft,
    batchCode: 'P-2612-02',
    crabType: 'FatteningMudCrab',
    title: 'Lô cua nuôi đợt tháng 12',
    plannedQuantity: 40,
    holdingDays: 25,
    expectedReceiptDate: null,
    minViableCapital: 3_420_416,
    minViableBasis: null,
    targetCapital: 4_275_520,
    offtakeBuyer: null,
    floorPricePerKg: 383_000,
    minPreorderRatioPct: 0,
  })
  api.post('/api/batches', () => reply(201, { ...created, costPlan: null, canSubmit: false }))
  api.put(`/api/batches/${created.batchCode}/cost-plan`, () => created)
  api.get(`/api/operators/me/batches/${created.batchCode}`, created)

  await page.goto(NEW_URL)
  await expect(page.getByRole('heading', { name: 'Tạo Lô P', level: 1 })).toBeVisible({ timeout: 20_000 })

  // Luồng 2 bước: Bước 1 Thiết lập Lô đang chọn, Bước 2 Hợp đồng & Gửi duyệt đang khoá.
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button')).toHaveCount(2)
  await expect(steps.getByRole('button', { name: '1. Thiết lập Lô' })).toHaveAttribute('aria-current', 'step')
  await expect(steps.getByRole('button', { name: '2. Hợp đồng & Gửi duyệt' })).toBeDisabled()

  // Có combobox Loại cua gọn (3 lựa chọn Cua thịt / Cua gạch / Cua cốm), không còn 3 thẻ radiogroup cồng kềnh.
  const crabTypeSelect = page.getByLabel('Loại cua')
  await expect(crabTypeSelect).toBeVisible()
  await expect(crabTypeSelect).toHaveValue('FatteningMudCrab')
  await expect(crabTypeSelect.locator('option')).toHaveText(['Cua thịt', 'Cua gạch', 'Cua cốm'])
  await expect(page.getByRole('radiogroup', { name: 'Nhóm cua' })).toHaveCount(0)

  // Đổi loại cua qua combobox tự cập nhật số ngày nuôi mặc định theo nhóm cua, rồi chọn lại Cua thịt.
  await crabTypeSelect.selectOption('YoungFemaleCrab')
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('18')
  await crabTypeSelect.selectOption('RoeCrab')
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('22')
  await crabTypeSelect.selectOption('FatteningMudCrab')
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('25')

  // Kiểm tra đã bỏ sạch các trường/chữ rác: g/con, Căn cứ vốn tối thiểu, giá chợ tham khảo, ước lượng ~250g/con.
  await expect(page.getByLabel('Cỡ cua đầu vào bình quân')).toHaveCount(0)
  await expect(page.getByText(/Ghi chú căn cứ|Căn cứ vốn tối thiểu/i)).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Điền nhanh giá chợ tham khảo/i })).toHaveCount(0)
  await expect(page.getByText(/Phù hợp cỡ đầu vào|Giá chợ tham khảo|Khung cân/i)).toHaveCount(0)
  await expect(page.getByText(/~250g\/con|~350g\/con|~500g\/con/)).toHaveCount(0)
  await expect(page.getByText(/cua giống|thả bù|dự phòng hao hụt|MAPE/i)).toHaveCount(0)

  // 4 khoảng cân cua đầu vào, mặc định chọn 200 – 250g.
  const bracketGroup = page.getByRole('radiogroup', { name: 'Khoảng cỡ cua đầu vào' })
  await expect(bracketGroup.getByRole('radio')).toHaveCount(4)
  await expect(bracketGroup.getByRole('radio', { name: '200 – 250g' })).toHaveAttribute('aria-checked', 'true')

  // Chặn nhập 0 con; bấm Tiếp tục sớm chỉ nhắc thiếu các trường bắt buộc (không đòi nhập Thức ăn hay Điện nước vì tự tính).
  const actions = page.getByRole('region', { name: 'Thanh hành động' })
  await expect(actions).not.toContainText('Còn thiếu:')
  const qtyInput = page.getByLabel('Số con đưa vào nuôi')
  await qtyInput.fill('0')
  await expect(qtyInput).toHaveValue('')

  const save = page.getByRole('button', { name: 'Tiếp tục' })
  await save.click()
  await expect(actions).toContainText('Còn thiếu: Số con đưa vào nuôi, Giá mua cua đầu vào, Cỡ cua chào bán')

  // Nhập 40 con, 25 ngày, giá cua đầu vào 320.000 đ/kg (khoảng 200–250g -> mức giữa 225g = 9 kg = 2.880.000 đ).
  await page.getByLabel('Tên Lô').fill(created.title)
  await qtyInput.fill('40')
  await page.getByLabel('Số ngày nuôi').fill('25')
  await page.getByLabel('Giá mua cua đầu vào').fill('320000')

  await expect(page.locator('.bf-seed-computed')).toContainText('9 kg · 72.000 đ/con')
  // Thức ăn tự tính: 11,3 kg × 35.000 = 395.500 đ; Điện nước tự tính: 40 × 25 × 1.000 = 1.000.000 đ.
  await expect(page.getByText('395.500 đ').first()).toBeVisible()
  await expect(page.getByText('1.000.000 đ').first()).toBeVisible()
  await expect(page.getByText('106.888 đ').first()).toBeVisible()
  await expect(page.getByText('4.275.520 đ').first()).toBeVisible()
  await expect(page.locator('.bf-milestones-bar__seg')).toHaveCount(2)
  await expect(page.locator('.bf-milestones-stages')).not.toContainText('Quyết toán')

  // Đổi khoảng cân sang 250 – 350g (300g -> 12 kg = 3.840.000 đ, thức ăn tự tính lên 15 kg = 525.000 đ), thử bấm Sửa nhập 0,5 kg rồi Dùng tự tính.
  await bracketGroup.getByRole('radio', { name: '250 – 350g' }).click()
  await expect(page.getByText('3.840.000 đ').first()).toBeVisible()
  await expect(page.getByText('525.000 đ').first()).toBeVisible()
  await page.locator('.bf-ledger-row').nth(1).getByRole('button', { name: 'Sửa' }).click()
  const feedQtyInput = page.getByLabel('Số lượng thức ăn cả vụ')
  await feedQtyInput.click()
  await feedQtyInput.selectText()
  await page.keyboard.type('0', { delay: 50 })
  await expect(feedQtyInput).toHaveValue('0')
  await page.keyboard.type(',5', { delay: 50 })
  await expect(feedQtyInput).toHaveValue('0,5')
  await page.getByLabel('Đơn giá thức ăn').fill('30000')
  await expect(page.getByText('15.000 đ').first()).toBeVisible()
  await page.locator('.bf-ledger-row').nth(1).getByRole('button', { name: 'Dùng tự tính' }).click()
  await expect(page.getByText('525.000 đ').first()).toBeVisible()
  // Trả về khoảng 200 – 250g.
  await bracketGroup.getByRole('radio', { name: '200 – 250g' }).click()

  // Bảng giá bán sỉ 2 cột (3 cỡ M, L, XL; ẩn OUT). Gõ giá thấp hơn vốn -> hiện cảnh báo, nâng lên -> hết cảnh báo.
  await expect(page.locator('.bf-size-row')).toHaveCount(3)
  const priceM = page.getByLabel('Giá bán mỗi kg của Cỡ ~250g (4 con/kg)')
  await priceM.fill('300000')
  await expect(page.getByText(/đang có giá quy đổi thấp hơn Chi phí chuẩn mỗi con/)).toBeVisible()
  await priceM.fill('450000')
  await expect(page.getByText(/đang có giá quy đổi thấp hơn/)).toHaveCount(0)

  // Điều khoản mặc định thu gọn; nếu có lỗi ẩn bên trong và bấm Tiếp tục thì tự bung ra và báo lỗi.
  const termsPanel = panel(page, 'Điều khoản mặc định')
  await expect(termsPanel).toContainText('Vốn tối thiểu 80% · Giao 100 km · Sống 85% · Công nuôi 20% · Chuẩn bị 3 ngày · Bán 14 ngày')
  await termsPanel.getByRole('button', { name: 'Chỉnh sửa' }).click()
  const radiusInput = page.getByLabel('Bán kính giao sỉ tối đa (km)')
  await radiusInput.fill('40')
  await termsPanel.getByRole('button', { name: 'Thu gọn' }).click()
  await expect(radiusInput).toHaveCount(0)
  await save.click()
  await expect(radiusInput).toBeVisible()
  await expect(actions).toContainText('Bán kính giao phải từ 50 đến 300 km')
  await radiusInput.fill('100')

  const remunInput = page.getByLabel('Phần chia công nuôi từ tiền lời (%)')
  await remunInput.fill('16')
  const tierGrid = page.getByRole('group', { name: 'Ba mức chia công nuôi theo tỷ lệ cua sống' })
  await expect(tierGrid).toContainText('Chủ trại 16% · Nhà đầu tư 84%')
  await expect(tierGrid).toContainText('Chủ trại 8% · Nhà đầu tư 92%')
  await expect(tierGrid).toContainText('Chủ trại 0%')

  expect(await forbiddenWords(page)).toEqual([])
  await save.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tạo Lô nháp và lưu dự toán chi phí.' })).toBeVisible()
  const expectedBatchBody: BatchRequest = {
    title: created.title,
    crabType: 'FatteningMudCrab',
    plannedQuantity: 40,
    hasHolding: true,
    holdingDays: 25,
    restockCutoffDays: 12,
    sourcingLeadDays: 3,
    expectedAvgWeightG: null,
    expectedGrade: null,
    expectedReceiptDate: null,
    saleDays: 14,
    deliveryRadiusKm: 100,
    dispatchSiteId: 3,
    minViableCapital: 3_420_416,
    minViableBasis: null,
    survivalThresholdPct: 85,
    minPreorderRatioPct: 0,
    baseRemunerationPct: 16,
    remunerationTiers: [],
    floorPricePerKg: null,
    offtakeBuyerPartyId: null,
    settlementBasis: 'StandardCost',
    offers: [{ specCode: 'FAT-M-G1', pricePerKg: 450_000 }],
  }
  expect(api.sent('POST', '/api/batches').map((c) => c.body)).toEqual([expectedBatchBody])

  const expectedCostBody: CostPlanRequest = {
    items: [
      {
        category: 'Seed',
        description: 'Cua đầu vào',
        quantity: 9,
        unit: 'kg',
        unitPrice: 320_000,
        basis: 'Khoảng 200 – 250g/con (~225g) × 40 con',
        costBearer: 'Batch',
      },
      {
        category: 'Feed',
        description: 'Thức ăn cả vụ',
        quantity: 11.3,
        unit: 'kg',
        unitPrice: 35_000,
        basis: 'Tự tính 5% khối lượng/ngày × 25 ngày',
        costBearer: 'Batch',
      },
      {
        category: 'Utilities',
        description: 'Chi phí vận hành RAS (điện, nước)',
        quantity: 1,
        unit: 'vụ',
        unitPrice: 1_000_000,
        basis: 'Định mức 1.000 đ/hộp/ngày × 40 hộp × 25 ngày',
        costBearer: 'Batch',
      },
    ],
    milestones: null,
  }
  expect(api.sent('PUT', `/api/batches/${created.batchCode}/cost-plan`).map((c) => c.body)).toEqual([expectedCostBody])

  await expect(page).toHaveURL(new RegExp(`/operator/batches/${created.batchCode}/edit\\?buoc=gui-duyet$`))
  await expect(page.getByRole('heading', { name: created.title, level: 1 })).toBeVisible()
})

test('sửa Lô nháp cũ: tham số ?buoc=chi-phi và ?buoc=gia-ban tự về Bước 1, giữ nguyên crabType cũ ở nền và lưu sang Bước 2', async ({ page, api }) => {
  api.put(`/api/batches/${DRAFT}`, (call) => ({ ...batchDraft, ...(call.body as Partial<BatchResponse>) }))
  api.put(`/api/batches/${DRAFT}/cost-plan`, batchDraft)

  await page.goto(`${EDIT_URL}?buoc=chi-phi`)
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button', { name: '1. Thiết lập Lô' })).toHaveAttribute('aria-current', 'step', { timeout: 15_000 })
  await expect(page.getByRole('radiogroup', { name: 'Nhóm cua' })).toHaveCount(0)
  await expect(page.getByLabel('Loại cua')).toHaveValue('RoeCrab')

  // Bản nháp cũ đã có Thức ăn sửa tay (1.200 kg × 30.000 đ/kg) -> tự mở chế độ sửa tay; sửa ngày nuôi về 25, lượng thức ăn
  // về trong định mức 3–8%/ngày (1.200 kg vượt trần 10%/ngày nên bị chặn cứng) và đơn giá thức ăn về 35.000 đ/kg.
  await page.getByLabel('Số ngày nuôi').fill('25')
  await page.getByLabel('Số lượng thức ăn cả vụ').fill('170')
  await page.getByLabel('Đơn giá thức ăn').fill('35000')
  await page.locator('.bf-ledger-row').nth(2).getByRole('button', { name: 'Sửa' }).click()
  await page.getByLabel('Chi phí điện, nước cả vụ').fill('12000000')

  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã lưu kế hoạch và dự toán chi phí.' })).toBeVisible()
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)).toHaveLength(1)
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)[0].body).toMatchObject({
    crabType: 'RoeCrab',
    hasHolding: true,
    holdingDays: 25,
    expectedReceiptDate: null,
    minViableBasis: null,
    offtakeBuyerPartyId: null,
    floorPricePerKg: null,
    minPreorderRatioPct: 0,
    settlementBasis: 'StandardCost',
  })
  expect(api.sent('PUT', `/api/batches/${DRAFT}/cost-plan`)).toHaveLength(1)
  await expect(page).toHaveURL(/\?buoc=gui-duyet$/)
})

test('Bước 2 chặn cứng khi thiếu hoặc chưa xác minh Tài khoản nhận tiền (Bên A) và dẫn tới /operator/payout-account', async ({ page, api }) => {
  api.get('/api/me/payout-account', {
    ownerType: 'Operator',
    expectedHolderName: 'HTX CUA NAM CAN',
    account: null,
  })

  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  const checklist = panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem')
  await expect(checklist.first()).toContainText('Tài khoản nhận tiền (Bên A)', { timeout: 15_000 })
  await expect(checklist.first()).toContainText('Chưa khai hoặc chưa xác minh khớp tên hộ nuôi')

  const cta = page.getByRole('link', { name: 'Khai tài khoản nhận tiền ngay →' })
  await expect(cta).toBeVisible()
  await expect(cta).toHaveAttribute('href', '/operator/payout-account')

  await expect(page.getByLabel('Tôi xác nhận thông tin Lô và bản xem trước hợp đồng là chính xác')).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()
  expect(api.writes()).toEqual([])
})

test('gửi Lô nháp cho Admin duyệt sau khi Tài khoản nhận tiền Bên A đã Active + Matched và đủ năm điều kiện', async ({ page, api }) => {
  let current: BatchResponse = batchDraft
  api.get(`/api/operators/me/batches/${DRAFT}`, () => current)
  api.post(`/api/batches/${DRAFT}/submit`, () => {
    current = { ...batchDraft, status: 'PendingApproval', canEdit: false, canSubmit: false, canCancel: false }
    return current
  })
  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem')).toHaveText([
    /Tài khoản nhận tiền \(Bên A\).*VCB · 0071000999888/,
    /Kế hoạch nuôi RAS.*600 con · nuôi 30 ngày · chuẩn bị bắt cua 3 ngày/,
    new RegExp(`Giá bán sỉ.*2 cỡ thương phẩm · giá sàn ${vndPattern(380_000)}\\/kg`),
    new RegExp(`Chi phí và đợt giải ngân.*3 khoản · 3 đợt · ${vndPattern(180_000_000)}`),
    new RegExp(`Vốn tối thiểu không quá vốn mục tiêu.*${vndPattern(150_000_000)} / ${vndPattern(180_000_000)}`),
  ], { timeout: 15_000 })

  const preview = page.getByRole('region', { name: 'Bản xem trước hợp đồng điện tử' })
  await expect(preview).toContainText(batchDraft.title)
  await expect(preview).toContainText('(điền khi nhà đầu tư giữ chỗ)')
  const trayText = (await preview.locator('.cp-tray').textContent()) ?? ''
  expect(trayText).not.toContain('{{')
  expect(trayText).not.toContain('**')

  // Chưa tích xác nhận thì nút Gửi Admin duyệt vẫn bị khoá.
  const submitBtn = page.getByRole('button', { name: 'Gửi Admin duyệt' })
  await expect(submitBtn).toBeDisabled()
  await page.getByLabel('Tôi xác nhận thông tin Lô và bản xem trước hợp đồng là chính xác').check()
  await expect(submitBtn).toBeEnabled()

  await submitBtn.click()
  const dialog = page.getByRole('dialog', { name: 'Gửi Lô cho Admin duyệt' })
  await expect(dialog.getByText('Trong lúc chờ duyệt Lô không sửa được.')).toBeVisible()
  await dialog.getByRole('button', { name: 'Gửi duyệt' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã gửi Lô cho Admin duyệt.' })).toBeVisible()
  expect(api.sent('POST', `/api/batches/${DRAFT}/submit`).map((c) => c.body)).toEqual([null])
  // Gửi xong về trang làm việc của Lô, Lô chuyển sang chờ duyệt.
  await expect(page).toHaveURL(new RegExp(`/operator/batches/${DRAFT}$`))
  await expect(page.getByRole('heading', { name: 'Chờ Admin duyệt' })).toBeVisible()
  await expect(page.locator('.op-heading').getByText('Chờ duyệt')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sửa Lô' })).toHaveCount(0)
})

test('xem trước hợp đồng điện tử ở bước gửi duyệt: tô sáng dữ liệu, mục lục, phóng to toàn màn hình và tải PDF', async ({ page, api }) => {
  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  const preview = page.getByRole('region', { name: 'Bản xem trước hợp đồng điện tử' })
  await expect(preview.locator('.cp-page-pill')).toContainText('1 /', { timeout: 15_000 })

  // Bảng Phụ lục 1 mở rộng đủ 3 khoản chi và dòng tổng in đậm.
  await expect(preview.locator('table td', { hasText: 'Cua đầu vào' })).toBeVisible()
  await expect(preview.locator('table td', { hasText: 'Thức ăn' })).toBeVisible()
  await expect(preview.locator('table td strong', { hasText: '180.000.000' })).toBeVisible()

  // Bật/tắt tô sáng dữ liệu đã điền.
  const highlightBtn = preview.getByRole('button', { name: 'Nổi dữ liệu' })
  await expect(highlightBtn).toHaveAttribute('aria-pressed', 'true')
  await expect(preview.locator('.cp-stack')).toHaveClass(/cp-paper--highlight/)
  await highlightBtn.click()
  await expect(highlightBtn).toHaveAttribute('aria-pressed', 'false')
  await expect(preview.locator('.cp-stack')).not.toHaveClass(/cp-paper--highlight/)
  await highlightBtn.click()
  await expect(highlightBtn).toHaveAttribute('aria-pressed', 'true')

  // Mở Mục lục và nhảy tới Phụ lục 1.
  await preview.getByRole('button', { name: 'Mục lục' }).click()
  const tocMenu = preview.getByRole('menu', { name: 'Nhảy nhanh tới mục trong hợp đồng' })
  await expect(tocMenu).toBeVisible()
  await tocMenu.getByRole('menuitem', { name: /PHỤ LỤC 1/ }).click()
  await expect(tocMenu).toBeHidden()

  // Mở Modal toàn màn hình, kiểm tra mục lục trái + tờ A4, rồi bấm Esc để đóng.
  await preview.getByRole('button', { name: 'Xem trước hợp đồng kích thước lớn' }).click()
  const modal = page.getByRole('dialog', { name: 'Hợp đồng điện tử' })
  await expect(modal).toBeVisible()
  await expect(modal.getByRole('complementary', { name: 'Mục lục hợp đồng' })).toBeVisible()
  await expect(modal.locator('.cp-sheet').first()).toContainText(batchDraft.title)
  await page.keyboard.press('Escape')
  await expect(modal).toBeHidden()

  // Tải file PDF gốc gọi đúng endpoint contract-preview.
  await preview.getByRole('button', { name: 'Tải PDF' }).click()
  await expect.poll(() => api.sent('GET', `/api/batches/${DRAFT}/contract-preview`).length).toBe(1)
})

test('chưa lưu chi phí thì chưa gửi duyệt được và không tải bản xem trước hợp đồng', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${DRAFT}`, batchOf({ ...batchDraft, costPlan: null }))
  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem').nth(3)).toHaveText(/Chi phí và đợt giải ngân.*Chưa lưu/, { timeout: 15_000 })
  await expect(page.getByText('Chưa có bản xem trước hợp đồng')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Huỷ Lô' })).toBeEnabled()
  expect(api.sent('GET', /contract-preview\/content/)).toEqual([])
  expect(api.writes()).toEqual([])
})

test('Lô đã mở hoặc Lô do Admin soạn thì không sửa được và form không tải', async ({ page, api }) => {
  await page.goto(`/operator/batches/${CODE}/edit`)
  await expect(page.getByText('Lô đang thu hoạch nên không sửa được.')).toBeVisible()
  await expect(page.getByRole('main').getByRole('link', { name: 'Về trang của Lô' }).last()).toHaveAttribute('href', `/operator/batches/${CODE}`)
  await expect(page.getByLabel('Tên Lô')).toHaveCount(0)

  await page.goto(`/operator/batches/${batchRaising.batchCode}/edit`)
  await expect(page.getByText('Lô T do Admin soạn.')).toBeVisible()
  await expect(page.getByRole('navigation', { name: 'Các bước soạn Lô' })).toHaveCount(0)
  expect(api.sent('GET', '/api/me/sites')).toEqual([])
  expect(api.writes()).toEqual([])
})

test('hồ sơ hộ nuôi chưa được duyệt thì trang tạo Lô nhắc ngay', async ({ page, api }) => {
  const pending: OperatorResponse = { ...farm, status: 'Submitted' }
  api.get('/api/operators/me', pending)
  await page.goto(NEW_URL)
  await expect(page.getByText('Hồ sơ hộ nuôi chưa được duyệt nên chưa tạo được Lô.')).toBeVisible()
  await expect(page.getByRole('main').getByRole('link', { name: /Xem hồ sơ hộ nuôi/ })).toHaveAttribute('href', '/operator/register')
})

test('bản nháp localStorage chứa site đã ngừng hoạt động hoặc crabType cũ không khoá cứng người nuôi', async ({ page, api }) => {
  api.get('/api/specs', (call) => FAT_SIZE_SPECS.filter((s) => !call.query.crabType || s.crabType === call.query.crabType))
  const created = batchOf({ ...batchDraft, batchCode: 'P-2612-09', crabType: 'FatteningMudCrab', minViableBasis: null })
  api.post('/api/batches', () => reply(201, { ...created, costPlan: null, canSubmit: false }))
  api.put(`/api/batches/${created.batchCode}/cost-plan`, () => created)
  api.get(`/api/operators/me/batches/${created.batchCode}`, created)

  await page.addInitScript(() => {
    window.localStorage.setItem(
      'crabshare:batch-ras-v3-draft:new',
      JSON.stringify({
        form: {
          dispatchSiteId: '999',
          crabType: 'SoftShellCrab',
          title: 'Lô phục hồi từ nháp',
          plannedQuantity: 40,
          holdingDays: 25,
          sourcingLeadDays: 3,
          costPlan: {
            seedBracketId: '200-250',
            seedPricePerKg: 320_000,
            feedManual: false,
            feedQuantityKg: null,
            feedUnitPrice: null,
            utilitiesManual: false,
            utilitiesAmount: null,
          },
          minCapitalPct: 80,
          offers: { 'FAT-M-G1': { pricePerKg: 450_000 } },
          deliveryRadiusKm: 100,
          saleDays: 14,
          survivalThresholdPct: 85,
          baseRemunerationPct: 20,
        },
        savedAt: '12:00',
      }),
    )
  })

  await page.goto(NEW_URL)
  await expect(page.getByRole('heading', { name: 'Tạo Lô P', level: 1 })).toBeVisible({ timeout: 20_000 })
  await expect(page.locator('.bf-size-row')).toHaveCount(3)
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tạo Lô nháp và lưu dự toán chi phí.' })).toBeVisible()
  expect(api.sent('POST', '/api/batches')[0].body).toMatchObject({
    crabType: 'FatteningMudCrab',
    dispatchSiteId: 3,
    minViableBasis: null,
  })
})
