import type { BatchRequest, BatchResponse, CostPlanRequest, OperatorResponse, SpecResponse } from '../src/shared/api/api.gen'
import { dateFromNow, expect, forbiddenWords, reply, signIn, test, vndPattern } from './support/app'
import { CODE, batchDraft, batchOf, batchRaising, farm, mockOperator, noDevReload, panel } from './support/operator'

const toDmy = (iso: string) => {
  const [y, m, d] = iso.split('-')
  return `${d}/${m}/${y}`
}

const NEW_URL = '/operator/batches/new'
const DRAFT = batchDraft.batchCode
const EDIT_URL = `/operator/batches/${DRAFT}/edit`
const CONFIRM_LABEL = /^Tôi đã đọc hợp đồng, thông tin lô là đúng và đồng ý gửi duyệt/

const FAT_SIZE_SPECS: SpecResponse[] = [
  { specId: 1, weightFromG: 250, weightToG: 300, weightBoundary: 'LowerInclusive', conversionWeightG: 275, specCode: 'FAT-M-G1', crabType: 'FatteningMudCrab', sizeCode: 'M', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Size M · Cấp 1', refMinPricePerKg: 340_000, refMaxPricePerKg: 400_000 },
  { specId: 2, weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive', conversionWeightG: 325, specCode: 'FAT-L-G1', crabType: 'FatteningMudCrab', sizeCode: 'L', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Size L · Cấp 1', refMinPricePerKg: 390_000, refMaxPricePerKg: 450_000 },
  { specId: 3, specCode: 'FAT-L-SP', crabType: 'FatteningMudCrab', sizeCode: 'L', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua thịt · Size L · Đặc cấp', refMinPricePerKg: 430_000, refMaxPricePerKg: 490_000 },
  { specId: 4, weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive', conversionWeightG: 375, specCode: 'FAT-XL-SP', crabType: 'FatteningMudCrab', sizeCode: 'XL', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua thịt · Size XL · Đặc cấp', refMinPricePerKg: 450_000, refMaxPricePerKg: 510_000 },
  { specId: 6, weightFromG: 400, weightBoundary: 'LowerInclusive', conversionWeightG: 450, specCode: 'FAT-XXL-SP', crabType: 'FatteningMudCrab', sizeCode: 'XXL', gradeCode: 'SPECIAL', liveCondition: 'Live', name: 'Cua thịt · Size XXL · Đặc cấp', refMinPricePerKg: 510_000, refMaxPricePerKg: 590_000 },
  { specId: 5, specCode: 'FAT-OUT-G1', crabType: 'FatteningMudCrab', sizeCode: 'OUT', gradeCode: 'G1', liveCondition: 'Live', name: 'Cua thịt · Ngoài cỡ' },
]

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  // Form Lô P kiểm tra số hộp trống của trại: giả lập trại có 1.000 hộp trống để tạo Lô.
  api.get('/api/boxes', { items: [], page: 1, pageSize: 1, total: 1000 })
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('tạo lô nuôi bằng giá một kg thức ăn, giá theo cỡ và tỷ lệ chia lời', async ({ page, api }) => {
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
  await expect(page.getByRole('heading', { name: 'Tạo lô nuôi', level: 1 })).toBeVisible({ timeout: 20_000 })

  // Luồng 2 bước: Bước 1 Thiết lập & Dự toán đang chọn, Bước 2 đang khoá.
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button')).toHaveCount(2)
  await expect(steps.getByRole('button', { name: '1. Thiết lập & Dự toán' })).toHaveAttribute('aria-current', 'step')
  await expect(steps.getByRole('button', { name: '2. Xem lại & Gửi duyệt' })).toBeDisabled()

  // Có combobox Loại cua gọn (3 lựa chọn Cua thịt / Cua gạch / Cua cốm), không còn 3 thẻ radiogroup cồng kềnh.
  const crabTypeSelect = page.getByRole('combobox', { name: 'Loại cua' })
  await expect(crabTypeSelect).toBeVisible()
  await expect(crabTypeSelect).toHaveText('Cua thịt')
  await expect(page.getByRole('radiogroup', { name: 'Nhóm cua' })).toHaveCount(0)

  // Đổi loại cua qua combobox tự cập nhật số ngày nuôi và khoảng cỡ đầu vào phù hợp theo nhóm cua, rồi chọn lại Cua thịt.
  await crabTypeSelect.click()
  await expect(page.getByRole('option')).toHaveCount(3)
  await page.getByRole('option', { name: /Cua cốm/ }).click()
  await expect(page.getByLabel('Số ngày nuôi', { exact: true })).toHaveValue('18')
  await expect(page.getByRole('radiogroup', { name: 'Khoảng cỡ cua đầu vào' }).getByRole('radio', { name: '125 – 150g' })).toBeChecked()
  await crabTypeSelect.click()
  await page.getByRole('option', { name: /Cua gạch/ }).click()
  await expect(page.getByLabel('Số ngày nuôi', { exact: true })).toHaveValue('22')
  await crabTypeSelect.click()
  await page.getByRole('option', { name: /Cua thịt/ }).click()
  await expect(page.getByLabel('Số ngày nuôi', { exact: true })).toHaveValue('25')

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
  await expect(bracketGroup.getByRole('radio', { name: '200 – 250g' })).toBeChecked()

  const days = page.getByLabel('Số ngày nuôi', { exact: true })
  await days.fill('4')
  await expect(days).toHaveAttribute('aria-invalid', 'false')
  await days.fill('46')
  await days.blur()
  await expect(days).toHaveValue('46')
  await expect(page.getByText(/Cua thịt nuôi từ 15 đến 45 ngày/)).toBeVisible()
  await days.fill('2,5')
  await days.blur()
  await expect(days).toHaveAttribute('aria-invalid', 'true')
  await days.fill('25')
  const save = page.getByRole('button', { name: 'Tiếp tục' })
  await save.click()
  const qty = page.getByLabel('Số cua nuôi', { exact: true })
  await expect(qty).toBeFocused()
  await page.getByLabel('Tên lô').fill(created.title)
  // Không cho tạo lô với ít hơn 10 con cua nuôi.
  await qty.fill('2')
  await qty.blur()
  await expect(page.getByText('Số cua nuôi tối thiểu là 10 con cho một lô.')).toBeVisible()
  await qty.fill('40')
  // Không hiện dải "Chọn nhanh:" ở mục nhà cung cấp; validate tên + SĐT Việt Nam.
  await expect(page.getByText('Chọn nhanh:')).toHaveCount(0)
  const supplierName = page.getByLabel('Tên nơi cung cấp cua')
  const supplierPhone = page.getByLabel('Số điện thoại nhà cung cấp')
  await supplierName.fill('12345')
  await supplierName.blur()
  await expect(page.getByText(/Tên nhà cung cấp phải có chữ cái/)).toBeVisible()
  await supplierPhone.fill('0123456789')
  await supplierPhone.blur()
  await expect(page.getByText(/Nhập số điện thoại Việt Nam hợp lệ/)).toBeVisible()
  await supplierName.fill('Vựa cua Năm Căn')
  await supplierPhone.fill('0987654321')
  await supplierPhone.blur()
  await expect(supplierPhone).toHaveValue('0987 654 321')

  await page.getByLabel('Giá mua cua đầu vào').fill('320000')
  const seedTotal = page.locator('.bf-seed-computed').first()
  await expect(seedTotal).toContainText('ước tính 9 kg')
  // Người nuôi tự nhập sai số khối lượng cua; máy không điền sẵn con số nào.
  const tolerance = page.getByLabel('Sai số khối lượng cua', { exact: true })
  await expect(tolerance).toHaveValue('')
  await expect(seedTotal).not.toContainText('±')
  await tolerance.focus()
  await tolerance.blur()
  await expect(page.getByText('Nhập sai số khối lượng cua.')).toBeVisible()
  await tolerance.fill('60')
  await expect(page.getByText('Nhập từ 0,1% đến 50%, tối đa một chữ số lẻ.')).toBeVisible()
  await tolerance.fill('7,5')
  await expect(page.getByText('Ghi vào hợp đồng để nhà đầu tư xem trước khi ký')).toBeVisible()
  const feed = page.getByLabel('Giá dự kiến 1 kg thức ăn tươi')
  const utilities = page.getByLabel('Điện, nước RAS cả vụ')
  await expect(feed).toHaveValue('')
  await expect(utilities).toHaveValue('')
  // Chỉ nhập giá 1 kg; để trống hoặc quá mức tối đa (lấy từ cấu hình) thì chặn kèm lý do.
  await feed.focus()
  await feed.blur()
  await expect(page.getByText('Nhập giá một kg thức ăn.')).toBeVisible()
  await feed.fill('300000')
  await expect(page.getByText('Giá 300.000 đ/kg cao hơn mức tối đa 70.000 đ/kg. Kiểm tra xem có gõ dư số 0 không.')).toBeVisible()
  await feed.fill('30000')
  await utilities.fill('448000')
  // 9 kg cua × 4,5% × (25 ngày nuôi + 50% × 7 ngày bán đầu = 28,5) = 11,5 kg × 30.000 đ.
  const feedTotal = page.getByLabel('Tiền thức ăn máy tính')
  await expect(feedTotal).toContainText('11,5 kg')
  await expect(feedTotal).toContainText(new RegExp(vndPattern(345_000)))
  await expect(feedTotal).toContainText('4,5% khối lượng cua mỗi ngày trong 25 ngày nuôi, 7 ngày bán đầu ăn một nửa')
  // Không còn nút gợi ý sẵn mức điện, nước.
  await expect(page.getByRole('button', { name: /RAS thường|Có chiller/ })).toHaveCount(0)
  // Báo trước phần người nuôi tự trả từ ngày bán thứ 8.
  await expect(page.getByText(/Sau đó còn cua chưa bán thì bạn tự trả\s+tiền nuôi/)).toContainText(new RegExp(vndPattern(183_000)))
  // Dấu (?) nêu nguồn FAO và Đại học Cần Thơ kèm liên kết bấm được.
  const feedTipBtn = page.getByRole('button', { name: 'Giải thích cách tính tiền thức ăn' })
  await feedTipBtn.click()
  await expect(feedTipBtn).toHaveAttribute('aria-expanded', 'true')
  const faoLink = page.getByRole('link', { name: /FAO, sổ tay nuôi cua/ })
  await faoLink.hover()
  await expect(faoLink).toHaveAttribute('href', /fao\.org\/.*#page=81$/)
  await expect(page.getByRole('link', { name: /Đại học Cần Thơ/ })).toHaveAttribute('href', /ctu\.edu\.vn\/.*#page=115$/)
  await expect(page.getByRole('button', { name: 'Giải thích cách tính vốn tối thiểu' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Giải thích cách tính vốn tối đa' })).toBeVisible()
  // Hiển thị vốn tối thiểu (80%) và vốn tối đa / mục tiêu (100%) trực tiếp theo dự toán.
  const capitalSummary = page.getByLabel('Dự kiến vốn gọi của lô')
  await expect(capitalSummary).toContainText(new RegExp(vndPattern(2_938_400)))
  await expect(capitalSummary).toContainText(new RegExp(vndPattern(3_673_000)))
  // Thẻ chi phí nuôi 1 con: ba khoản cộng lại đúng bằng tổng 3.673.000 đ / 40 con.
  const crab = page.getByRole('region', { name: 'Chi phí nuôi 1 con cua' })
  await expect(crab.locator('strong')).toHaveText(new RegExp(vndPattern(91_825)))
  await expect(crab.getByText('40 con · nuôi 25 ngày')).toBeVisible()
  await expect(crab.getByRole('row', { name: /^Cua đầu vào/ })).toContainText(new RegExp(vndPattern(72_000)))
  await expect(crab.getByRole('row', { name: /^Thức ăn/ })).toContainText(new RegExp(vndPattern(8_625)))
  await expect(crab.getByRole('row', { name: /^Điện, nước RAS/ })).toContainText(new RegExp(vndPattern(11_200)))
  // Sai số của số kg cua lấy đúng số người nuôi nhập; số kg thức ăn kèm ±20%.
  await expect(seedTotal).toContainText('Tiền mua cua · ước tính 9 kg (±7,5%)')
  await expect(seedTotal).toContainText('Cân thật có thể từ 8,33 đến 9,68 kg')
  await expect(page.getByLabel('Tiền thức ăn máy tính')).toContainText('ước tính 11,5 kg (±20%)')
  // Hạn góp vốn: chặn trước 7 ngày và quá 14 ngày, cho chọn ngày trong tương lai (vd: 10 ngày tới).
  const fundingDeadline = page.getByRole('textbox', { name: 'Hạn góp vốn' })
  await fundingDeadline.fill(toDmy(dateFromNow(0)))
  await expect(page.getByText(/Hạn góp vốn phải từ 7 ngày tới trở đi\./)).toBeVisible()
  await fundingDeadline.fill(toDmy(dateFromNow(61)))
  await expect(page.getByText(/Hạn góp vốn tối đa trong vòng 14 ngày tới/)).toBeVisible()
  const chosenDeadlineDate = dateFromNow(10)
  await fundingDeadline.fill(toDmy(chosenDeadlineDate))
  await expect(page.getByText(/Hạn góp vốn phải từ 7 ngày tới trở đi\./)).toHaveCount(0)
  await expect(page.getByText(/Hạn góp vốn tối đa trong vòng 14 ngày tới/)).toHaveCount(0)
  // Chỉ hiện khoảng gam (bỏ chữ size S/M/L/XL/XXL); đầu vào 300–350g khoá mức 250–<300g; đầu vào 250–300g mở lại mức 250–<300g.
  await bracketGroup.getByRole('radio', { name: '300 – 350g' }).check()
  await expect(page.getByLabel('Giá bán mức Từ 250 đến dưới 300 g')).toBeDisabled()
  await expect(page.getByLabel('Giá bán mức Từ 300 đến dưới 350 g')).toBeEnabled()
  await expect(page.getByLabel('Giá bán mức Từ 350 đến dưới 400 g')).toBeEnabled()
  await expect(page.getByLabel('Giá bán mức Từ 400 g trở lên')).toBeEnabled()
  await bracketGroup.getByRole('radio', { name: '250 – 300g' }).check()
  await expect(page.getByLabel('Giá bán mức Từ 250 đến dưới 300 g')).toBeEnabled()
  await expect(page.getByLabel('Giá bán mức Từ 300 đến dưới 350 g')).toBeEnabled()
  await expect(feed).toHaveValue('30.000')
  await expect(utilities).toHaveValue('448.000')
  await bracketGroup.getByRole('radio', { name: '200 – 250g' }).check()
  await expect(page.locator('.bf-main')).not.toContainText(/giải ngân|chuẩn bị bắt cua|số ngày bán/i)

  await expect(page.locator('.bf-size-row')).toHaveCount(4)
  await expect(page.locator('.bf-size-row label')).toHaveText([
    'Từ 250 đến dưới 300 g',
    'Từ 300 đến dưới 350 g',
    'Từ 350 đến dưới 400 g',
    'Từ 400 g trở lên',
  ])
  const price300 = page.getByLabel('Giá bán mức Từ 300 đến dưới 350 g')
  await price300.fill('250000')
  await price300.blur()
  await expect(page.getByText(/Giá quy đổi thấp hơn chi phí nuôi/)).toBeVisible()
  await price300.fill('450000')
  const price350 = page.getByLabel('Giá bán mức Từ 350 đến dưới 400 g')
  await price350.fill('430000')
  await save.click()
  await expect(price350).toBeFocused()
  await expect(page.getByText(/Giá mức Từ 350 đến dưới 400 g phải bằng hoặc cao hơn mức Từ 300 đến dưới 350 g/)).toBeVisible()
  await price350.clear()
  const radius = page.getByLabel('Bán kính giao hàng', { exact: true })
  await radius.fill('40')
  await radius.blur()
  await expect(page.getByText('Bán kính giao tối thiểu 50 km (tối đa 300 km).')).toBeVisible()
  await radius.fill('350')
  await radius.blur()
  await expect(page.getByText('Bán kính giao tối đa 300 km (tối thiểu 50 km).')).toBeVisible()
  await radius.fill('100')
  // Giảm giá cua loại 2: điền sẵn 15%, chỉ nhận trong khoảng Admin đặt, hiện giá tính thử.
  const grade2 = page.getByRole('textbox', { name: 'Giảm giá cua loại 2' })
  await expect(grade2).toHaveValue('15')
  await expect(page.getByText(/cua loại 2 bán 382.500/)).toBeVisible()
  await grade2.fill('25')
  await expect(page.getByText(/Nhập từ 10% đến 20%/)).toBeVisible()
  await grade2.fill('18')
  await expect(page.getByText(/cua loại 2 bán 369.000/)).toBeVisible()
  const tiers = page.locator('.bf-shares')
  await expect(tiers.locator('tbody tr')).toHaveText(['Từ 85%20%80%', '70% đến dưới 85%10%90%', 'Dưới 70%0%100%'])
  await page.getByRole('button', { name: 'Điều chỉnh tỷ lệ' }).click()
  await page.getByLabel('Phần lời tối đa của người nuôi').fill('20,015')
  await expect(page.getByText(/tối đa 2 chữ số sau dấu phẩy/)).toBeVisible()
  await page.getByLabel('Phần lời tối đa của người nuôi').fill('20,01')
  await expect(page.getByRole('cell', { name: '10%', exact: true })).toBeVisible()
  await page.getByLabel('Phần lời tối đa của người nuôi').fill('16')
  await expect(tiers.locator('tbody tr')).toHaveText(['Từ 85%16%84%', '70% đến dưới 85%8%92%', 'Dưới 70%0%100%'])
  expect(await forbiddenWords(page)).toEqual([])
  await save.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tạo Lô nháp và lưu dự toán chi phí.' })).toBeVisible()
  const expectedBatchBody: BatchRequest = {
    title: created.title,
    crabType: 'FatteningMudCrab',
    plannedQuantity: 40,
    hasHolding: true,
    holdingDays: 25,
    expectedAvgWeightG: null,
    inputAvgWeightG: 225,
    inputWeightBracketId: '200-250',
    expectedGrade: null,
    expectedReceiptDate: null,
    fundingDeadline: `${chosenDeadlineDate}T23:59:00+07:00`,
    deliveryRadiusKm: 100,
    dispatchSiteId: 3,
    survivalThresholdPct: 85,
    minPreorderRatioPct: 0,
    baseRemunerationPct: 16,
    remunerationTiers: [],
    floorPricePerKg: null,
    grade2DiscountPct: 18,
    offtakeBuyerPartyId: null,
    supplierPartyId: null,
    supplierName: 'Vựa cua Năm Căn',
    supplierPhone: '0987654321',
    settlementBasis: 'StandardCost',
    offers: [{ specCode: 'FAT-L-G1', pricePerKg: 450_000 }],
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
        quantity: 11.5,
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
        unitPrice: 448_000,
        basis: null,
        costBearer: 'Batch',
      },
    ],
    milestones: null,
    inputWeightBracketId: '200-250',
    seedWeightTolerancePct: 7.5,
  }
  expect(api.sent('PUT', `/api/batches/${created.batchCode}/cost-plan`).map((c) => c.body)).toEqual([expectedCostBody])

  await expect(page).toHaveURL(new RegExp(`/operator/batches/${created.batchCode}/edit\\?step=review$`))
  await expect(page.getByRole('heading', { name: created.title, level: 1 })).toBeVisible()
  await expect(page.getByRole('navigation', { name: 'Các bước soạn Lô' }).getByRole('button', { name: '2. Xem lại & Gửi duyệt' })).toHaveAttribute('aria-current', 'step')
})

test('sửa Lô nháp cũ: tham số ?buoc=chi-phi và ?buoc=gia-ban tự về Bước 1, giữ nguyên crabType cũ ở nền và lưu sang Bước 2', async ({ page, api }) => {
  api.put(`/api/batches/${DRAFT}`, (call) => ({ ...batchDraft, ...(call.body as Partial<BatchResponse>) }))
  api.put(`/api/batches/${DRAFT}/cost-plan`, batchDraft)

  await page.goto(`${EDIT_URL}?buoc=chi-phi`)
  const steps = page.getByRole('navigation', { name: 'Các bước soạn Lô' })
  await expect(steps.getByRole('button', { name: '1. Thiết lập & Dự toán' })).toHaveAttribute('aria-current', 'step', { timeout: 15_000 })
  await expect(page.getByRole('radiogroup', { name: 'Nhóm cua' })).toHaveCount(0)
  await expect(page.getByRole('combobox', { name: 'Loại cua' })).toHaveText('Cua gạch')

  await page.getByLabel('Số ngày nuôi', { exact: true }).fill('25')
  // Lô đã lưu theo kg thì đọc lại đúng giá 1 kg đã nhập.
  await expect(page.getByLabel('Giá dự kiến 1 kg thức ăn tươi')).toHaveValue('30.000')
  await page.getByLabel('Điện, nước RAS cả vụ').fill('6720000')

  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã lưu kế hoạch và dự toán chi phí.' })).toBeVisible()
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)).toHaveLength(1)
  expect(api.sent('PUT', `/api/batches/${DRAFT}`)[0].body).toMatchObject({
    crabType: 'RoeCrab',
    hasHolding: true,
    holdingDays: 25,
    expectedReceiptDate: null,
    offtakeBuyerPartyId: null,
    floorPricePerKg: null,
    minPreorderRatioPct: 0,
    settlementBasis: 'StandardCost',
  })
  expect(api.sent('PUT', `/api/batches/${DRAFT}/cost-plan`)).toHaveLength(1)
  await expect(page).toHaveURL(/\?step=review$/)
})

test('kế hoạch vốn hiện số kg, giá một kg thức ăn và mốc so sánh với các lô đã duyệt (link cũ ?step=disbursement tự về bước xem lại)', async ({ page, api }) => {
  const feedPlan = {
    quantityKg: 58.3, unitPriceVnd: 30_000, perCrabPerDayVnd: 473, dailyPct: 7, fundedDays: 37, investorSaleDays: 7,
    peerMedianPriceVnd: 31_000, peerBatchCount: 6, estimateTolerancePct: 20,
  }
  const capitalPlanSummary = {
    policyId: 1,
    minPlannedQuantity: 480,
    plannedQuantity: 600,
    seedPayoutMode: 'CreditReimburseOperator',
    opsM1SharePct: 50,
    contingencyAmountVnd: 0,
    targetScenario: { crabs: 600, totalCapital: 180_000_000, seedAmount: 140_000_000, feedAmount: 20_000_000, utilitiesAmount: 20_000_000, contingencyAmount: 0, costPerCrab: 300_000 },
    minViableScenario: { crabs: 480, totalCapital: 144_000_000, seedAmount: 112_000_000, feedAmount: 16_000_000, utilitiesAmount: 16_000_000, contingencyAmount: 0, costPerCrab: 300_000 },
    disbursementRules: [
      { code: 'M1', title: 'Đợt 1 · Nhận cua & đầu vụ', costBehavior: 'Mixed', targetAmount: 160_000_000, minViableAmount: 128_000_000, beneficiaryLabel: 'Người nuôi', drawdownMode: 'Single', drawdownModeLabel: 'Một lần', evidenceRequirements: [], protectionNote: '', unusedFundsRule: '' },
      { code: 'M2', title: 'Đợt 2 · Giữa vụ', costBehavior: 'Variable', targetAmount: 20_000_000, minViableAmount: 16_000_000, beneficiaryLabel: 'Người nuôi', drawdownMode: 'Single', drawdownModeLabel: 'Một lần', evidenceRequirements: [], protectionNote: '', unusedFundsRule: '' },
    ],
    sourcingPlans: [],
    warnings: [],
    offtakeDepositRule: '',
    operatorSkinInGameNote: '',
    feedPlan,
    seedPlan: { quantityKg: 135, unitPriceVnd: 320_000, tolerancePct: 7.5 },
  }
  api.get(`/api/operators/me/batches/${DRAFT}`, { ...batchDraft, capitalPlanSummary })
  await page.goto(`${EDIT_URL}?step=disbursement`)
  await expect(page.getByRole('navigation', { name: 'Các bước soạn Lô' }).getByRole('button', { name: '2. Xem lại & Gửi duyệt' })).toHaveAttribute('aria-current', 'step', { timeout: 15_000 })
  await expect(page.getByRole('group', { name: 'Chọn kịch bản quy mô vốn' })).toContainText(/Tối thiểu 80%/)
  await expect(page.getByRole('group', { name: 'Chọn kịch bản quy mô vốn' })).toContainText(/Tối đa 100%/)
  const seed = page.locator('.cps-seed')
  await expect(seed).toContainText(/ước tính 135 kg \(±7,5%\) × 320\.000\sđ\/kg/)
  await expect(seed).toContainText('Cân thật có thể từ 124,88 đến 145,13 kg.')
  await expect(seed).toContainText('Sai số này do người nuôi khai và ghi trong hợp đồng')
  const feed = page.locator('.cps-feed')
  await expect(feed).toContainText(/ước tính 58,3 kg \(±20%\) × 30\.000\sđ\/kg/)
  await expect(feed).toContainText(/Mỗi ngày 7% khối lượng cua, khoảng 473\sđ\/con, trong 30 ngày nuôi, 7 ngày bán đầu ăn một nửa\./)
  await expect(feed).toContainText(/Giá thường gặp ở các lô khác: 31\.000\sđ\/kg/)

  // Chỉ có hai đợt giải ngân, không còn dòng mua chịu cua.
  const steps = page.locator('.cps-timeline .cps-step')
  await expect(steps).toHaveCount(2)
  await expect(steps.nth(0)).toContainText('Đợt 1')
  await expect(steps.nth(1)).toContainText('Đợt 2')
  await expect(page.getByText(/mua chịu|công nợ/i)).toHaveCount(0)
})

test('Lô bị trả về: phần Admin chỉ ra sai tô đỏ, bấm góp ý ở bước nào cũng nhảy tới đúng phần', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${DRAFT}`, {
    ...batchDraft, status: 'NeedsRevision', rejectionReason: 'Chi phí: Giá thức ăn cao hơn mặt bằng; Chia lời: Phần lời quá cao',
    reviewIssues: [{ section: 'Costs', note: 'Giá thức ăn cao hơn mặt bằng' }, { section: 'Share', note: 'Phần lời quá cao' }],
  })
  await page.goto(`${EDIT_URL}?step=review`)
  await expect(page.getByText('Admin yêu cầu sửa ở 2 phần')).toBeVisible({ timeout: 15_000 })
  await page.getByRole('button', { name: 'Chia lời' }).click()

  await expect(page.locator('#share')).toBeInViewport()
  await expect(page.locator('#share').getByText('Admin góp ý: Phần lời quá cao')).toBeVisible()
  await expect(page.locator('#costs').getByText('Admin góp ý: Giá thức ăn cao hơn mặt bằng')).toBeVisible()
  await expect(page.locator('.bf-flag')).toHaveCount(2)
  const jump = page.getByRole('navigation', { name: 'Nội dung lô' })
  await expect(jump.getByLabel('Admin yêu cầu sửa')).toHaveCount(2)
  await expect(jump.getByRole('button', { name: /Chi phí cả vụ/ })).toHaveClass(/is-flagged/)
  await expect(jump.getByRole('button', { name: /Kế hoạch nuôi/ })).not.toHaveClass(/is-flagged/)
})

test('Bước 2 chặn cứng khi thiếu hoặc chưa xác minh Tài khoản nhận tiền (Bên A) và dẫn tới /operator/payout-account', async ({ page, api }) => {
  api.get('/api/me/payout-account', {
    ownerType: 'Operator',
    expectedHolderName: 'HTX CUA NAM CAN',
    account: null,
  })

  await page.goto(`${EDIT_URL}?step=review`)
  const checklist = panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem')
  await expect(checklist.first()).toContainText('Tài khoản nhận tiền (Bên A)', { timeout: 15_000 })
  await expect(checklist.first()).toContainText('Chưa khai hoặc chưa khớp tên hộ nuôi')

  const cta = page.getByRole('link', { name: 'Khai tài khoản nhận tiền ngay →' })
  await expect(cta).toBeVisible()
  await expect(cta).toHaveAttribute('href', '/operator/payout-account')

  await expect(page.getByLabel(CONFIRM_LABEL)).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()
  expect(api.writes()).toEqual([])
})

test('gửi Lô nháp cho Admin duyệt sau khi Tài khoản nhận tiền Bên A đã Active + Matched và đủ điều kiện', async ({ page, api }) => {
  let current: BatchResponse = batchDraft
  api.get(`/api/operators/me/batches/${DRAFT}`, () => current)
  api.post(`/api/batches/${DRAFT}/submit`, () => {
    current = { ...batchDraft, status: 'PendingApproval', canEdit: false, canSubmit: false, canCancel: false }
    return current
  })
  await page.goto(`${EDIT_URL}?step=review`)
  const checksToggle = page.locator('.bf-checks-collapse summary')
  await expect(checksToggle).toContainText('Đủ điều kiện gửi duyệt (4/4)', { timeout: 15_000 })
  await checksToggle.click()
  await expect(page.locator('.bf-checks-collapse').getByRole('listitem')).toHaveText([
    /Tài khoản nhận tiền \(Bên A\).*VCB · 0071000999888/,
    /Kế hoạch nuôi RAS.*600 con · 30 ngày/,
    new RegExp(`Giá bán sỉ.*2 khoảng cân · sàn ${vndPattern(380_000)}\\/kg`),
    new RegExp(`Dự toán & mở lô.*${vndPattern(150_000_000)}.*${vndPattern(180_000_000)}`),
  ])

  // Chưa đọc hợp đồng thì ô xác nhận còn khoá, kể cả khi đủ mọi điều kiện khác.
  const confirm = page.getByLabel(CONFIRM_LABEL)
  await expect(confirm).toBeDisabled()
  await page.getByRole('button', { name: 'Đọc hợp đồng' }).click()
  const preview = page.getByRole('region', { name: 'Bản xem trước hợp đồng điện tử' })
  await expect(preview).toContainText(batchDraft.title)
  await expect(preview).not.toContainText('Tự sinh cho nhà đầu tư')
  await expect(preview).toContainText('(điền khi nhà đầu tư giữ chỗ)')
  const trayText = (await preview.locator('.cp-tray').textContent()) ?? ''
  expect(trayText).not.toContain('{{')
  expect(trayText).not.toContain('**')

  // Nhảy thẳng tới trang cuối chưa tính là đọc hết; phải xem đủ từng trang.
  const feet = preview.locator('.cp-sheet__foot')
  const pages = await feet.count()
  expect(pages).toBeGreaterThan(1)
  await preview.locator('.cp-tray').evaluate((tray) => { tray.style.scrollBehavior = 'auto' })
  await feet.last().scrollIntoViewIfNeeded()
  await expect(page.getByText(new RegExp(`Đã xem \\d+/${pages} trang`))).toBeVisible()
  await expect(confirm).toBeDisabled()
  for (let i = 0; i < pages; i++) {
    await feet.nth(i).scrollIntoViewIfNeeded()
    await expect(page.getByText(new RegExp(`Đã xem (hết ${pages}|\\d+/${pages}) trang`))).toBeVisible()
  }
  await expect(page.getByText(`Đã xem hết ${pages} trang hợp đồng`)).toBeVisible()

  // Chưa tích xác nhận thì nút Gửi Admin duyệt vẫn bị khoá.
  const submitBtn = page.getByRole('button', { name: 'Gửi Admin duyệt' })
  await expect(submitBtn).toBeDisabled()
  await confirm.check()
  await expect(submitBtn).toBeEnabled()

  await submitBtn.click()
  const dialog = page.getByRole('dialog', { name: 'Gửi Lô cho Admin duyệt' })
  await expect(dialog.getByText('Trong lúc chờ duyệt Lô không sửa được.')).toBeVisible()
  await dialog.getByRole('button', { name: 'Gửi duyệt' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã gửi Lô cho Admin duyệt.' })).toBeVisible()
  expect(api.sent('POST', `/api/batches/${DRAFT}/submit`).map((c) => c.body)).toEqual([{ termsVersion: 1, supplierTermsConfirmed: true, contractReadVersion: expect.stringMatching(/^CT-/) }])
  // Gửi xong về trang làm việc của Lô, Lô chuyển sang chờ duyệt.
  await expect(page).toHaveURL(new RegExp(`/operator/batches/${DRAFT}$`))
  await expect(page.getByRole('heading', { name: 'Chờ Admin duyệt' })).toBeVisible()
  await expect(page.locator('.op-heading').getByText('Chờ duyệt')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Sửa Lô' })).toHaveCount(0)
})

test('xem trước hợp đồng điện tử ở bước gửi duyệt: tô sáng dữ liệu, mục lục, phóng to toàn màn hình và tải PDF', async ({ page, api }) => {
  await page.goto(`${EDIT_URL}?step=review`)
  await page.getByRole('tab', { name: 'Hợp đồng điện tử' }).click()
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
  // Sai số người nuôi khai nằm ngay trong bảng chi phí của hợp đồng để nhà đầu tư đọc trước khi ký.
  await expect(modal.getByRole('row', { name: /Sai số khối lượng cua do Bên A khai/ })).toContainText('±5%')
  await page.keyboard.press('Escape')
  await expect(modal).toBeHidden()

  // Tải file PDF gốc gọi đúng endpoint contract-preview.
  await preview.getByRole('button', { name: 'Tải PDF' }).click()
  await expect.poll(() => api.sent('GET', `/api/batches/${DRAFT}/contract-preview`).length).toBe(1)
})

test('Lô quá nhỏ để chia cho nhiều nhà đầu tư thì báo ngay ở bước 2 và không gửi duyệt được', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${DRAFT}`, batchOf({ ...batchDraft, targetCapital: 2_330_000, minViableCapital: 1_864_000 }))
  await page.goto(`${EDIT_URL}?step=review`)
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem').filter({ hasText: 'Dự toán & mở lô' }))
    .toContainText('Lô quá nhỏ để chia cho nhiều nhà đầu tư', { timeout: 15_000 })
  await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()
  expect(api.writes()).toEqual([])
})

test('chưa lưu chi phí thì chưa gửi duyệt được và không tải bản xem trước hợp đồng', async ({ page, api }) => {
  api.get(`/api/operators/me/batches/${DRAFT}`, batchOf({ ...batchDraft, costPlan: null }))
  await page.goto(`${EDIT_URL}?step=review`)
  await expect(panel(page, 'Kiểm tra trước khi gửi').getByRole('listitem').filter({ hasText: 'Dự toán & mở lô' })).toHaveText(/Dự toán & mở lô.*Cần lưu lại ở bước 1/, { timeout: 15_000 })
  await page.getByRole('tab', { name: 'Hợp đồng điện tử' }).click()
  await expect(page.getByText('Chưa có bản xem trước hợp đồng')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Huỷ Lô' })).toBeEnabled()
  expect(api.sent('GET', /contract-preview\/content/)).toEqual([])
  expect(api.writes()).toEqual([])
})

test('Lô đã mở hoặc Lô do Admin soạn thì không sửa được và form không tải', async ({ page, api }) => {
  await page.goto(`/operator/batches/${CODE}/edit`)
  await expect(page.getByText('Lô đang thu hoạch & phân hạng nên không sửa được.')).toBeVisible()
  await expect(page.getByRole('main').getByRole('link', { name: 'Về trang của Lô' }).last()).toHaveAttribute('href', `/operator/batches/${CODE}`)
  await expect(page.getByLabel('Tên lô')).toHaveCount(0)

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
  await expect(page.getByRole('heading', { name: 'Tạo lô nuôi', level: 1 })).toBeVisible({ timeout: 20_000 })
  await expect(page.locator('.bf-size-row')).toHaveCount(4)
  await expect(page.getByLabel('Giá dự kiến 1 kg thức ăn tươi')).toHaveValue('')
  await page.getByLabel('Sai số khối lượng cua', { exact: true }).fill('5')
  await page.getByLabel('Tên nơi cung cấp cua').fill('Vựa cua Năm Căn')
  await page.getByLabel('Số điện thoại nhà cung cấp').fill('0912345678')
  await page.getByLabel('Giá dự kiến 1 kg thức ăn tươi').fill('30000')
  await page.getByLabel('Điện, nước RAS cả vụ').fill('448000')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tạo Lô nháp và lưu dự toán chi phí.' })).toBeVisible()
  expect(api.sent('POST', '/api/batches')[0].body).toMatchObject({
    crabType: 'FatteningMudCrab',
    dispatchSiteId: 3,
  })
})
