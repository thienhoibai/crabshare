/* Soạn một Lô P RAS v2 (/operator/batches/new và /operator/batches/:code/edit) qua 3 bước:
   1. Kế hoạch & Chi phí (3 nhóm cua Cà Mau, cua đầu vào theo kg, thức ăn cả vụ, điện nước RAS 24/7, giải ngân 2 đợt, không thả bù)
   2. Giá bán & Chia lãi (1 dòng mỗi cỡ Size -> đ/kg không MAPE, cảnh báo thấp hơn vốn, khoá giá sàn tự động 85%, không đòi bên thu mua, chia công nuôi 3 bậc <70% -> 0%)
   3. Hợp đồng & Gửi duyệt (cổng cứng Tài khoản nhận tiền Bên A + xem trước hợp đồng CT-2026-05).
   Danh sách Lô nằm ở operator-lists.spec.ts, trang làm việc của Lô ở operator-workspace.spec.ts. */
import type { BatchRequest, BatchResponse, CostPlanRequest, OperatorResponse, SpecResponse } from '../src/shared/api/api.gen'
import { formatVnd } from '../src/shared/lib/format'
import { expect, forbiddenWords, reply, signIn, test, vndPattern } from './support/app'
import { CODE, batchDraft, batchOf, batchRaising, farm, mockOperator, more, noDevReload, panel } from './support/operator'

const NEW_URL = '/operator/batches/new'
const DRAFT = batchDraft.batchCode
const EDIT_URL = `/operator/batches/${DRAFT}/edit`

const ROE_SIZE_SPECS: SpecResponse[] = [
  { specId: 10, specCode: 'RC-M-G1', crabType: 'RoeCrab', sizeCode: 'M', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua gạch · Size M · Cấp 1' },
  { specId: 11, specCode: 'RC-L-G1', crabType: 'RoeCrab', sizeCode: 'L', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua gạch · Size L · Cấp 1' },
  { specId: 12, specCode: 'RC-L-SP', crabType: 'RoeCrab', sizeCode: 'L', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua gạch · Size L · Đặc cấp' },
  { specId: 13, specCode: 'RC-XL-SP', crabType: 'RoeCrab', sizeCode: 'XL', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua gạch · Size XL · Đặc cấp' },
  { specId: 14, specCode: 'RC-OUT-BELOW', crabType: 'RoeCrab', sizeCode: 'OUT', gradeCode: 'BELOW', liveCondition: 'Live', name: 'Cua gạch · Ngoài cỡ' },
]

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  // Form Lô P kiểm tra số hộp trống của trại: giả lập trại có 1.000 hộp trống để tạo Lô 600 con.
  api.get('/api/boxes', { items: [], page: 1, pageSize: 1, total: 1000 })
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('tạo Lô P RAS v2 qua 3 bước: 3 nhóm cua Cà Mau, chi phí kg + giải ngân 2 đợt, bảng giá theo cỡ không MAPE và chia công nuôi 3 bậc', async ({ page, api }) => {
  test.slow()
  api.get('/api/specs', (call) => ROE_SIZE_SPECS.filter((s) => !call.query.crabType || s.crabType === call.query.crabType))
  const created = batchOf({
    ...batchDraft,
    batchCode: 'P-2612-02',
    title: 'Cua gạch Năm Căn vụ Tết đợt 2',
    expectedReceiptDate: null,
    offtakeBuyer: null,
    floorPricePerKg: 833_000,
    minPreorderRatioPct: 0,
  })
  api.post('/api/batches', () => reply(201, { ...created, costPlan: null, canSubmit: false }))
  api.put(`/api/batches/${created.batchCode}/cost-plan`, () => created)
  api.get(`/api/operators/me/batches/${created.batchCode}`, created)

  await page.goto(NEW_URL)
  await expect(page.getByRole('heading', { name: 'Tạo Lô P', level: 1 })).toBeVisible({ timeout: 20_000 })
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button', { name: '3. Hợp đồng & Gửi duyệt' })).toBeDisabled()
  await expect(page.getByText('Không lưu nuôi')).toHaveCount(0)
  await expect(page.getByLabel(/^Ngày nhận cua dự kiến/)).toHaveCount(0)

  // Không có thuật ngữ cũ: cua giống, Nhẩm nhanh, chế phẩm sinh học, thả bù / dự phòng hao hụt.
  await expect(page.getByText(/cua giống/i)).toHaveCount(0)
  await expect(page.getByText(/Nhẩm nhanh/i)).toHaveCount(0)
  await expect(page.getByText(/chế phẩm sinh học/i)).toHaveCount(0)
  await expect(page.getByText(/thả bù|dự phòng hao hụt/i)).toHaveCount(0)

  // 3 nút chọn Nhóm cua Cà Mau (không hiện Cua gạch dầu trên Lô P mới).
  const crabGroup = page.getByRole('radiogroup', { name: 'Nhóm cua' })
  await expect(crabGroup.getByRole('radio')).toHaveCount(3)
  await expect(crabGroup.getByRole('radio', { name: /Cua thịt/ })).toHaveAttribute('aria-checked', 'true')
  await crabGroup.getByRole('radio', { name: /Cua cốm/ }).click()
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('18')
  await expect(page.getByLabel('Cỡ cua đầu vào bình quân')).toHaveValue('160')
  await crabGroup.getByRole('radio', { name: /Cua gạch/ }).click()
  await expect(page.getByLabel('Số ngày nuôi')).toHaveValue('22')
  await expect(page.getByLabel('Cỡ cua đầu vào bình quân')).toHaveValue('250')
  await expect(page.getByLabel('Thời gian chuẩn bị bắt cua sau chốt vốn')).toHaveValue('3')

  // Chặn nhập 0 con vào Số con đưa vào nuôi; chỉ hiện nhắc thiếu trường sau khi bấm Tiếp tục sớm.
  const actions = page.getByRole('region', { name: 'Thanh hành động' })
  await expect(actions).not.toContainText('Còn thiếu:')
  const qtyInput = page.getByLabel('Số con đưa vào nuôi')
  await qtyInput.fill('0')
  await expect(qtyInput).toHaveValue('')

  const next = page.getByRole('button', { name: 'Tiếp tục' })
  await next.click()
  await expect(actions).toContainText(
    'Còn thiếu: Số con đưa vào nuôi, Giá mua cua đầu vào, Số lượng thức ăn cả vụ, Đơn giá thức ăn, Chi phí điện, nước cả vụ',
  )

  // Điền Bước 1: 600 con × 25 ngày; Cua đầu vào 250 g/con × 880.000 đ/kg = 150 kg = 132.000.000 đ (~220.000 đ/con).
  await page.getByLabel('Tên Lô').fill(created.title)
  await qtyInput.fill('600')
  await page.getByLabel('Số ngày nuôi').fill('25')
  await page.getByLabel('Giá mua cua đầu vào').fill('880000')
  await expect(page.getByText(/Tổng lượng mua:/)).toContainText('150 kg (600 con) · ~220.000 đ/con')

  // Gợi ý mồi tươi 1 cú nhấp (~5% BW/ngày = 188 kg), sau đó nhập 1.200 kg × 30.000 đ/kg = 36.000.000 đ.
  await page.getByRole('button', { name: /Gợi ý mồi tươi ~188 kg/ }).click()
  await expect(page.getByLabel('Số lượng thức ăn cả vụ')).toHaveValue('188')
  await page.getByLabel('Số lượng thức ăn cả vụ').fill('1200')
  await page.getByLabel('Đơn giá thức ăn').fill('30000')

  // Chi phí vận hành RAS (điện, nước 24/7) bắt buộc: chọn chip 1.000 đ/hộp/ngày -> 600 × 25 × 1.000 = 15.000.000 đ.
  await page.getByRole('button', { name: '1.000 đ/hộp/ngày' }).click()
  await expect(page.getByLabel('Chi phí điện, nước cả vụ')).toHaveValue('15.000.000')

  // Tổng vốn gọi = 132M + 36M + 15M = 183.000.000 đ -> Chi phí chuẩn mỗi con = 305.000 đ.
  // Giải ngân vốn lưu động 2 đợt (không có đợt 3 Quyết toán): Đợt 1 = 157.500.000 đ (86,07%), Đợt 2 = 25.500.000 đ (13,93%).
  await expect(page.getByText('183.000.000 đ').first()).toBeVisible()
  await expect(page.getByText('305.000 đ').first()).toBeVisible()
  await expect(page.locator('.bf-milestones-bar__seg')).toHaveCount(2)
  await expect(page.locator('.bf-milestones-stages')).toContainText('Đợt 1 · Nhận cua & đầu vụ (86.07% — 157.500.000 đ)')
  await expect(page.locator('.bf-milestones-stages')).toContainText('Đợt 2 · Giữa vụ (13.93% — 25.500.000 đ)')
  await expect(page.locator('.bf-milestones-stages')).not.toContainText('Quyết toán')

  // Chip % vốn tối thiểu mở Lô: thử 70% (420/600 con = 128.100.000 đ) rồi chọn lại 80% (480/600 con = 146.400.000 đ).
  const minCapGroup = page.getByRole('group', { name: 'Chọn tỷ lệ vốn tối thiểu mở Lô' })
  await minCapGroup.getByRole('button', { name: '70%' }).click()
  await expect(page.getByText(/Tối thiểu/)).toContainText('420/600 con')
  await minCapGroup.getByRole('button', { name: '80%' }).click()
  await expect(page.getByText(/Tối thiểu/)).toContainText('480/600 con')
  await expect(page.getByText('146.400.000 đ').first()).toBeVisible()
  await more(page, 'Ghi chú căn cứ (tuỳ chọn)').click()
  await expect(page.getByLabel('Căn cứ vốn tối thiểu')).toHaveValue(
    'Đủ quy mô vận hành tối thiểu 480/600 con (80% đàn) để bù chi phí hệ thống RAS.',
  )

  expect(await forbiddenWords(page)).toEqual([])
  await next.click()

  // Bước 2: gộp 5 SKU thành đúng 3 dòng cỡ thương phẩm (M, L, XL; ẩn OUT), không có chữ MAPE, không có bên thu mua hay ô nhập giá sàn.
  await expect(steps.getByRole('button', { name: '2. Giá bán & Chia lãi' })).toHaveAttribute('aria-current', 'step')
  await expect(page.locator('.bf-size-row')).toHaveCount(3)
  await expect(page.getByText(/MAPE/i)).toHaveCount(0)
  await expect(page.getByLabel(/Bên cam kết thu mua/)).toHaveCount(0)
  await expect(page.getByLabel(/Giá sàn thu mua cuối vụ/)).toHaveCount(0)

  const save = page.getByRole('button', { name: 'Tiếp tục' })
  await save.click()
  await expect(actions).toContainText('Còn thiếu: Cỡ cua chào bán')

  // Gõ giá thấp hơn vốn (800.000 đ/kg × 0,33 kg = 264.000 đ/con < 305.000 đ) -> tự tích chọn dòng và hiện cảnh báo dưới vốn.
  const priceL = page.getByLabel('Giá bán mỗi kg của Cỡ ~330g (3 con/kg)')
  await priceL.fill('800000')
  await expect(page.getByText(/~264\.000\sđ\/con · Thấp hơn vốn \(305\.000\sđ\)/)).toBeVisible()
  await expect(page.getByText(/đang có doanh thu ước tính mỗi con thấp hơn Chi phí chuẩn mỗi con/)).toBeVisible()

  // Nâng lên 980.000 đ/kg (~323.400 đ/con >= 305.000 đ) -> hết cảnh báo dưới vốn, tự tính giá sàn bảo vệ 85% = 833.000 đ/kg.
  await priceL.fill('980000')
  await expect(page.getByText(/~323\.400\sđ\/con/)).toBeVisible()
  await expect(page.getByText(/Thấp hơn vốn/)).toHaveCount(0)
  await expect(page.locator('.bf-policy-band')).toContainText('85% giá niêm yết = 833.000 đ/kg')

  // Kiểm tra chặn bán kính giao ngoài 50–300 km.
  const radiusInput = page.getByLabel('Bán kính giao sỉ tối đa (km)')
  await expect(radiusInput).toHaveValue('100')
  await radiusInput.fill('40')
  await expect(actions).toContainText('Bán kính giao phải từ 50 đến 300 km')
  await radiusInput.fill('100')

  // Kiểm tra khung 75–95% tỷ lệ sống, 10–30% chia công nuôi và bảng 3 bậc (< 70% -> 0%).
  const survivalInput = page.getByLabel('Tỷ lệ cua sống cam kết (%)')
  await survivalInput.fill('70')
  await expect(actions).toContainText('Tỷ lệ cua sống cam kết phải từ 75% đến 95%')
  await survivalInput.fill('85')

  const remunInput = page.getByLabel('Phần chia công nuôi từ tiền lời (%)')
  await remunInput.fill('35')
  await expect(actions).toContainText('Phần chia công nuôi phải từ 10% đến 30%')
  await remunInput.fill('16')

  const tierGrid = page.getByRole('group', { name: 'Ba mức chia công nuôi theo tỷ lệ cua sống' })
  await expect(tierGrid).toContainText('Đạt từ 85% đến 100%')
  await expect(tierGrid).toContainText('Chủ trại nhận 16% · Nhà đầu tư 84%')
  await expect(tierGrid).toContainText('Từ 70% đến dưới 85%')
  await expect(tierGrid).toContainText('Chủ trại giảm còn 8% · Nhà đầu tư 92%')
  await expect(tierGrid).toContainText('Sống dưới 70%')
  await expect(tierGrid).toContainText('Chủ trại 0% (ưu tiên bảo vệ vốn Nhà đầu tư)')

  expect(await forbiddenWords(page)).toEqual([])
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
    minViableCapital: 146_400_000,
    minViableBasis: 'Đủ quy mô vận hành tối thiểu 480/600 con (80% đàn) để bù chi phí hệ thống RAS.',
    survivalThresholdPct: 85,
    minPreorderRatioPct: 0,
    baseRemunerationPct: 16,
    remunerationTiers: [],
    floorPricePerKg: null,
    offtakeBuyerPartyId: null,
    settlementBasis: 'StandardCost',
    offers: [{ specCode: 'RC-L-G1', pricePerKg: 980_000 }],
  }
  expect(api.sent('POST', '/api/batches').map((c) => c.body)).toEqual([expectedBatchBody])

  const expectedCostBody: CostPlanRequest = {
    items: [
      {
        category: 'Seed',
        description: 'Cua đầu vào',
        quantity: 150,
        unit: 'kg',
        unitPrice: 880_000,
        basis: 'Khoảng 250 g/con × 600 con',
        costBearer: 'Batch',
      },
      {
        category: 'Feed',
        description: 'Thức ăn cả vụ',
        quantity: 1200,
        unit: 'kg',
        unitPrice: 30_000,
        basis: null,
        costBearer: 'Batch',
      },
      {
        category: 'Utilities',
        description: 'Chi phí vận hành RAS (điện, nước)',
        quantity: 1,
        unit: 'vụ',
        unitPrice: 15_000_000,
        basis: `Định mức ${formatVnd(1_000)}/hộp/ngày × 600 hộp × 25 ngày`,
        costBearer: 'Batch',
      },
    ],
    milestones: null,
  }
  expect(api.sent('PUT', `/api/batches/${created.batchCode}/cost-plan`).map((c) => c.body)).toEqual([expectedCostBody])

  await expect(page).toHaveURL(new RegExp(`/operator/batches/${created.batchCode}/edit\\?buoc=gui-duyet$`))
  await expect(page.getByRole('heading', { name: created.title, level: 1 })).toBeVisible()
})

test('sửa Lô nháp: tham số ?buoc=chi-phi cũ tự ánh xạ về Bước 1, cập nhật chi phí RAS v2 và lưu đồng bộ sang Bước 3', async ({ page, api }) => {
  api.put(`/api/batches/${DRAFT}`, (call) => ({ ...batchDraft, ...(call.body as Partial<BatchResponse>) }))
  api.put(`/api/batches/${DRAFT}/cost-plan`, batchDraft)

  await page.goto(`${EDIT_URL}?buoc=chi-phi`)
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button', { name: '1. Kế hoạch & Chi phí' })).toHaveAttribute('aria-current', 'step')

  // Bản nháp cũ (600 con × 220k = 132M, quy đổi sang 250 g/con × 880.000 đ/kg): chỉnh ngày nuôi về 25, thức ăn 35.000 đ/kg và điện nước 12.000.000 đ.
  await page.getByLabel('Số ngày nuôi').fill('25')
  await page.getByLabel('Đơn giá thức ăn').fill('35000')
  await page.getByLabel('Chi phí điện, nước cả vụ').fill('12000000')

  // 132.000.000 + 42.000.000 + 12.000.000 = 186.000.000 đ -> 310.000 đ/con.
  await expect(page.getByText('310.000 đ').first()).toBeVisible()
  await expect(page.getByText('186.000.000 đ').first()).toBeVisible()

  await page.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(page).toHaveURL(/\?buoc=gia-ban$/)
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã lưu kế hoạch và dự toán chi phí.' })).toBeVisible()
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)).toHaveLength(1)
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)[0].body).toMatchObject({
    hasHolding: true,
    holdingDays: 25,
    expectedReceiptDate: null,
    offtakeBuyerPartyId: null,
    floorPricePerKg: null,
    minPreorderRatioPct: 0,
    settlementBasis: 'StandardCost',
  })
  expect(api.sent('PUT', `/api/batches/${DRAFT}/cost-plan`)).toHaveLength(1)
  await expect(page).toHaveURL(/\?buoc=gui-duyet$/)
})

test('Bước 3 chặn cứng khi thiếu hoặc chưa xác minh Tài khoản nhận tiền (Bên A) và dẫn tới /operator/payout-account', async ({ page, api }) => {
  api.get('/api/me/payout-account', {
    ownerType: 'Operator',
    expectedHolderName: 'HTX CUA NAM CAN',
    account: null,
  })

  await page.goto(`${EDIT_URL}?buoc=gui-duyet`)
  const checklist = panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem')
  await expect(checklist.first()).toContainText('Tài khoản nhận tiền (Bên A)')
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
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem').nth(3)).toHaveText(/Chi phí và đợt giải ngân.*Chưa lưu/)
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
