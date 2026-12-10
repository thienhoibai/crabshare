/* Soạn một Lô P (/operator/batches/new và /operator/batches/:code/edit) qua 3 bước nhân quả RAS:
   1. Kế hoạch & Chi phí → 2. Giá bán & Chia lãi → 3. Hợp đồng & Gửi duyệt.
   Danh sách Lô nằm ở operator-lists.spec.ts, trang làm việc của Lô ở operator-workspace.spec.ts. */
import type { BatchRequest, BatchResponse, CostPlanRequest, OperatorResponse } from '../src/shared/api/api.gen'
import { formatVnd } from '../src/shared/lib/format'
import { expect, reply, signIn, test, vndPattern } from './support/app'
import { CODE, batchDraft, batchOf, batchRaising, farm, mockOperator, noDevReload, panel } from './support/operator'

const NEW_URL = '/operator/batches/new'
const DRAFT = batchDraft.batchCode
const EDIT_URL = `/operator/batches/${DRAFT}/edit`
const SPEC_L = 'Cua gạch · Size L · Cấp 1'

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  // Form Lô P kiểm tra số hộp trống của trại: giả lập trại có 1.000 hộp trống để tạo Lô 600 con.
  api.get('/api/boxes', { items: [], page: 1, pageSize: 1, total: 1000 })
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('tạo Lô P nháp qua hai bước nhân quả RAS rồi sang bước hợp đồng và gửi duyệt', async ({ page, api }) => {
  test.slow()
  const created = batchOf({ ...batchDraft, batchCode: 'P-2612-02', title: 'Cua gạch Năm Căn vụ Tết đợt 2', expectedReceiptDate: null })
  api.post('/api/batches', () => reply(201, { ...created, costPlan: null, canSubmit: false }))
  api.put(`/api/batches/${created.batchCode}/cost-plan`, () => created)
  api.get(`/api/operators/me/batches/${created.batchCode}`, created)

  await page.goto(NEW_URL)
  await expect(page.getByRole('heading', { name: 'Tạo Lô P', level: 1 })).toBeVisible({ timeout: 20_000 })
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  // Chưa lưu Lô thì bước 3 (Hợp đồng & Gửi duyệt) bị khoá; Mode P không có lựa chọn "Không lưu nuôi".
  await expect(steps.getByRole('button', { name: '3. Hợp đồng & Gửi duyệt' })).toBeDisabled()
  await expect(page.getByText('Không lưu nuôi')).toHaveCount(0)
  await expect(page.getByLabel(/^Ngày nhận cua dự kiến/)).toHaveCount(0)

  const actions = page.getByRole('region', { name: 'Thanh hành động' })
  const next = page.getByRole('button', { name: 'Tiếp tục' })
  await expect(actions).toContainText('Còn thiếu: Số hộp đưa vào nuôi, Đơn giá cua giống, Chi phí thức ăn cả vụ')
  await expect(next).toBeDisabled()

  // Bước 1: chọn Loại cua nuôi -> tự điền chu kỳ RAS chuẩn, nhập Số hộp, Dự toán 5a/5b/5c và % Vốn tối thiểu.
  await page.getByLabel('Loại cua nuôi').selectOption({ label: 'Cua gạch' })
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('22')
  await expect(page.getByLabel('Thời gian chuẩn bị bắt giống sau chốt vốn')).toHaveValue('3')
  await page.getByLabel('Tên Lô').fill(created.title)
  await page.getByLabel('Số hộp đưa vào nuôi').fill('600')
  await page.getByLabel('Số ngày nuôi').fill('25')

  await page.getByLabel('Đơn giá cua giống mỗi con').fill('220000')
  await expect(page.getByText(/Đủ thả bù/)).toContainText('60 con')
  await page.getByLabel('Số lượng thức ăn cả vụ').fill('1200')
  await page.getByLabel('Đơn giá thức ăn').fill('30000')

  // 600 × 220k (132M) + 1.200 × 30k (36M) + 60 × 220k (13,2M) = 181,2M -> 302.000 đ/con; 80% = 480 con = 144.960.000 đ.
  await expect(page.getByText('181.200.000 đ').first()).toBeVisible()
  await expect(page.getByText('302.000 đ').first()).toBeVisible()
  await expect(page.getByLabel('Căn cứ vốn tối thiểu')).toHaveValue('Đủ quy mô vận hành tối thiểu 480/600 con (80% đàn) để bù chi phí hệ thống RAS.')
  await expect(next).toBeEnabled()
  await next.click()

  // Bước 2: chọn quy cách (chỉ nhập giá/kg), bên thu mua, giá sàn Poka-Yoke, bán kính giao và thù lao.
  await expect(steps.getByRole('button', { name: '2. Giá bán & Chia lãi' })).toHaveAttribute('aria-current', 'step')
  const save = page.getByRole('button', { name: 'Tiếp tục' })
  await expect(actions).toContainText('Còn thiếu: Quy cách chào bán')
  await page.getByRole('checkbox', { name: SPEC_L }).check()
  await page.getByLabel(`Giá bán mỗi kg của ${SPEC_L}`).fill('520000')

  // Giá sàn tự gợi ý 85% giá chào thấp nhất (442.000 đ) và tự kẹp không vượt quá 520.000 đ/kg.
  const floorInput = page.getByLabel('Giá sàn thu mua cuối vụ (đ/kg)')
  await expect(floorInput).toHaveValue('442.000')
  await floorInput.fill('600000')
  await expect(floorInput).toHaveValue('520.000')
  await floorInput.fill('380000')

  await page.getByLabel(/Bên cam kết thu mua vét lô/).selectOption({ label: 'Công ty Hải sản Đất Mũi' })
  const radiusInput = page.getByLabel('Bán kính giao sỉ tối đa (km)')
  await expect(radiusInput).toHaveValue('100')
  await radiusInput.fill('40')
  await expect(actions).toContainText('Bán kính giao phải từ 50 đến 300 km')
  await expect(save).toBeDisabled()
  await radiusInput.fill('100')

  await page.getByLabel('Thù lao công nuôi từ Quỹ doanh thu (%)').fill('12')
  await expect(page.locator('.bf-tier-summary')).toContainText('nhận 12% Quỹ doanh thu')
  await expect(page.locator('.bf-tier-summary')).toContainText('nhận 6% Quỹ doanh thu')
  await save.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tạo Lô nháp và lưu dự toán chi phí.' })).toBeVisible()
  const expectedBatchBody: BatchRequest = {
    title: created.title,
    crabType: 'RoeCrab',
    plannedQuantity: 600,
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
    minViableCapital: 144_960_000,
    minViableBasis: 'Đủ quy mô vận hành tối thiểu 480/600 con (80% đàn) để bù chi phí hệ thống RAS.',
    survivalThresholdPct: 85,
    minPreorderRatioPct: 30,
    baseRemunerationPct: 12,
    remunerationTiers: [],
    floorPricePerKg: 380_000,
    offtakeBuyerPartyId: 33,
    settlementBasis: 'StandardCost',
    offers: [{ specCode: 'RC-L-G1', pricePerKg: 520_000 }],
  }
  expect(api.sent('POST', '/api/batches').map((c) => c.body)).toEqual([expectedBatchBody])

  const expectedCostBody: CostPlanRequest = {
    items: [
      {
        category: 'Seed',
        description: 'Cua giống đầu vào',
        quantity: 600,
        unit: 'con',
        unitPrice: 220_000,
        basis: `Đơn giá ${formatVnd(220_000)}/con × 600 hộp RAS`,
        costBearer: 'Batch',
      },
      {
        category: 'Feed',
        description: 'Thức ăn & chế phẩm sinh học cả vụ',
        quantity: 1200,
        unit: 'kg',
        unitPrice: 30_000,
        basis: null,
        costBearer: 'Batch',
      },
      {
        category: 'MortalityReserve',
        description: 'Quỹ dự phòng hao hụt thả bù',
        quantity: 1,
        unit: 'khoản',
        unitPrice: 13_200_000,
        basis: `Dự phòng 10% đàn (60 con × ${formatVnd(220_000)})`,
        costBearer: 'Batch',
      },
    ],
    milestones: null,
  }
  expect(api.sent('PUT', `/api/batches/${created.batchCode}/cost-plan`).map((c) => c.body)).toEqual([expectedCostBody])

  await expect(page).toHaveURL(new RegExp(`/operator/batches/${created.batchCode}/edit\\?buoc=gui-duyet$`))
  await expect(page.getByRole('heading', { name: created.title, level: 1 })).toBeVisible()
})

test('sửa Lô nháp: tham số ?buoc=chi-phi cũ tự ánh xạ về Bước 1, cập nhật chi phí và lưu đồng bộ sang Bước 3', async ({ page, api }) => {
  api.put(`/api/batches/${DRAFT}`, (call) => ({ ...batchDraft, ...(call.body as Partial<BatchResponse>) }))
  api.put(`/api/batches/${DRAFT}/cost-plan`, batchDraft)

  await page.goto(`${EDIT_URL}?buoc=chi-phi`)
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button', { name: '1. Kế hoạch & Chi phí' })).toHaveAttribute('aria-current', 'step')
  // Bản nháp cũ có holdingDays = 30 (ngoài khung 10–25 của Cua gạch) nên nhắc sửa về khung sinh học RAS.
  await page.getByLabel('Số ngày nuôi').fill('25')

  // Đổi đơn giá thức ăn từ 30.000 lên 35.000 đ/kg (dự phòng 9% làm tròn từ 12M/132M = 54 con × 220k = 11.880.000 đ):
  // 132.000.000 + 42.000.000 + 11.880.000 = 185.880.000 đ -> 309.800 đ/con.
  await page.getByLabel('Đơn giá thức ăn').fill('35000')
  await expect(page.getByText('309.800 đ').first()).toBeVisible()
  await expect(page.getByText('185.880.000 đ').first()).toBeVisible()

  await page.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(page).toHaveURL(/\?buoc=gia-ban$/)
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã lưu kế hoạch và dự toán chi phí.' })).toBeVisible()
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)).toHaveLength(1)
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)[0].body).toMatchObject({
    hasHolding: true,
    holdingDays: 25,
    expectedReceiptDate: null,
    settlementBasis: 'StandardCost',
  })
  expect(api.sent('PUT', `/api/batches/${DRAFT}/cost-plan`)).toHaveLength(1)
  await expect(page).toHaveURL(/\?buoc=gui-duyet$/)
})

test('thêm nhanh bên thu mua bằng nút + ở bước giá bán và bấm Tiếp tục sang bước gửi duyệt', async ({ page, api }) => {
  const fixedDraft = batchOf({ ...batchDraft, holdingDays: 25 })
  api.get(`/api/operators/me/batches/${DRAFT}`, fixedDraft)
  api.put(`/api/batches/${DRAFT}`, fixedDraft)
  api.put(`/api/batches/${DRAFT}/cost-plan`, fixedDraft)
  api.post('/api/parties/external', () => reply(201, {
    partyId: 99, partyCode: 'DT00000099', legalName: 'Vựa Thu Mua Mới', partyType: 'Household',
    registrationNo: null, representative: null, phone: '0912345678', verificationStatus: 'Verified',
    rejectReason: null, isPlatform: false, roles: [{ roleType: 'OfftakeBuyer', status: 'Active', validFrom: '2026-12-06T00:00:00Z', validTo: null, note: null }],
    sites: [], legalDossierVerified: true,
  }))

  await page.goto(`${EDIT_URL}?buoc=gia`)
  await page.getByRole('button', { name: 'Thêm đối tác thu mua' }).click()
  const dialog = page.getByRole('dialog', { name: 'Thêm bên cam kết thu mua' })
  await dialog.getByLabel('Tên pháp lý').fill('Vựa Thu Mua Mới')
  await dialog.getByLabel('Điện thoại').fill('0912345678')
  await dialog.getByRole('button', { name: 'Thêm', exact: true }).click()
  await expect(dialog).toBeHidden()
  await expect(page.getByRole('combobox', { name: /Bên cam kết thu mua/ })).toHaveValue('99')

  await page.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(page).toHaveURL(/\?buoc=gui-duyet$/)
  await expect(page.getByRole('region', { name: 'Bản xem trước hợp đồng điện tử' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem trước hợp đồng kích thước lớn' })).toBeVisible()
})

test('gửi Lô nháp cho Admin duyệt sau khi đủ bốn điều kiện và tích xác nhận', async ({ page, api }) => {
  let current: BatchResponse = batchDraft
  api.get(`/api/operators/me/batches/${DRAFT}`, () => current)
  api.post(`/api/batches/${DRAFT}/submit`, () => {
    current = { ...batchDraft, status: 'PendingApproval', canEdit: false, canSubmit: false, canCancel: false }
    return current
  })
  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem')).toHaveText([
    /Kế hoạch nuôi RAS.*600 hộp · nuôi 30 ngày · chuẩn bị giống 3 ngày/,
    /Giá bán và bên thu mua.*2 quy cách · Công ty Hải sản Đất Mũi/,
    new RegExp(`Chi phí và mốc giải ngân.*3 khoản · 3 mốc · ${vndPattern(180_000_000)}`),
    new RegExp(`Vốn tối thiểu không quá vốn mục tiêu.*${vndPattern(150_000_000)} / ${vndPattern(180_000_000)}`),
  ])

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
  await expect(preview.locator('.cp-page-pill')).toContainText('1 /')

  // Bảng Phụ lục 1 mở rộng đủ 3 khoản chi và dòng tổng in đậm.
  await expect(preview.locator('table td', { hasText: 'Cua đầu vào' })).toBeVisible()
  await expect(preview.locator('table td', { hasText: 'Thức ăn' })).toBeVisible()
  await expect(preview.locator('table td', { hasText: 'Dự phòng hao hụt' })).toBeVisible()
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
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem').nth(2)).toHaveText(/Chi phí và mốc giải ngân.*Chưa lưu/)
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
  await expect(page.getByRole('main').getByRole('link', { name: 'Xem hồ sơ' })).toHaveAttribute('href', '/operator/register')
})
