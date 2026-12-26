/* Landing uses public HTTP data. Fixtures here are test responses, never landing fallbacks. */
import type { AvailabilityResponse, ExploreBatchResponse } from '../src/shared/api/api.gen'
import { daysFromNow, expect, forbiddenWords, reply, signIn, test, userOf, vnd, type Api } from './support/app'
import { availabilityP, batchP, mockPublic, progressP, trace } from './support/public'

type PublicBatch = ExploreBatchResponse & { publicFarm?: {
  id: string; name: string; latitude: number; longitude: number; province: string
  ratingAverage?: number | null; ratingCount?: number | null
  ownerName?: string; ownerPhotoUrl?: string; deliveredKg?: number
} }
const openBatch = (code: string, extra: Partial<PublicBatch> = {}): PublicBatch => ({
  ...batchP, batchCode: code, title: `Lô công khai ${code}`, batchMode: 'P', status: 'Funding',
  fundingOpenAt: daysFromNow(-2), fundingDeadline: daysFromNow(8), preorderDeadline: daysFromNow(12),
  targetCapital: 200_000_000, confirmedCapital: 50_000_000, reservedCapital: 90_000_000,
  remainingCapital: 60_000_000, minContribution: 5_000_000, investorCount: 8, ...extra,
})
const first = openBatch('P-LIVE-01', { publicFarm: { id: 'farm-public-01', name: 'Trại đã công bố A', latitude: 8.78, longitude: 104.98, province: 'Cà Mau' } })
const second = openBatch('P-LIVE-02', { minContribution: 2_000_000, confirmedCapital: 20_000_000, remainingCapital: 90_000_000 })
const third = openBatch('P-LIVE-03', { minContribution: 8_000_000, confirmedCapital: 80_000_000, remainingCapital: 30_000_000 })
const growing = openBatch('P-GROW-01', {
  title: 'Lô đang nuôi theo kế hoạch công khai', status: 'InProduction', plannedQuantity: 600, expectedAvgWeightG: 450, crabType: 'FatteningMudCrab',
  offers: [{ specCode: 'FM-TEST-A', specName: 'Cua thịt quy cách thử', sizeCode: 'M', gradeCode: 'A', pricePerKg: 360_000, conversionWeightG: 450, offeredQuantity: 500 }],
})
const defaultRows = [first, second, third, growing]
const listResponse = (items: PublicBatch[]) => ({ items, page: 1, pageSize: 100, total: items.length })
const availability = (batch: PublicBatch): AvailabilityResponse => ({
  ...availabilityP, batchCode: batch.batchCode, acceptingPreorders: true,
  sellableCrabs: batch.offers.reduce((n, offer) => n + offer.offeredQuantity, 0),
  remainingCrabs: batch.offers.length === 1 ? 77 : 123,
  committedCrabs: batch.offers.reduce((n, offer) => n + offer.offeredQuantity, 0) - (batch.offers.length === 1 ? 77 : 123), depositRatePct: 35,
  specs: batch.offers.map((offer, i) => ({ specCode: offer.specCode, specName: offer.specName, pricePerKg: offer.pricePerKg,
    conversionWeightG: offer.conversionWeightG, offeredQuantity: offer.offeredQuantity,
    committed: offer.offeredQuantity - (i === 0 ? 77 : 46), remaining: i === 0 ? 77 : 46 })),
})
function mockLanding(api: Api, rows: PublicBatch[] = defaultRows) {
  mockPublic(api)
  api.get('/api/public/farms', [])
  api.get('/api/batches', listResponse(rows))
  api.get(/^\/api\/batches\/[^/]+\/availability$/, (call) => {
    const b = rows.find((row) => call.path === `/api/batches/${row.batchCode}/availability`)
    return b ? availability(b) : reply(404, { detail: 'Không tìm thấy lô.' })
  })
}
test.beforeEach(async ({ api }) => { mockLanding(api) })

test('bố cục mới lấy danh sách công khai, giữ hai CTA và không gọi API ghi', { tag: '@smoke' }, async ({ page, api }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('Góp vốn nuôi cua. Mua cua đã phân hạng.')
  await expect(page.locator('#gop-von')).toContainText(first.title)
  const expectedOrder = ['top', 'gop-von', 'trai-nuoi', 'san-luong', 'gia-si', 'thiet-bi', 'truy-xuat', 'faq', 'bat-dau']
  const order = await page.locator('section[id]').evaluateAll((sections, expected) => sections.map((s) => s.id).filter((id) => expected.includes(id)), expectedOrder)
  // Data-dependent sections may be absent; their order must still follow the brief.
  expect(order).toEqual(expectedOrder.filter((id) => order.includes(id)))
  for (const id of ['top', 'gop-von', 'san-luong', 'gia-si', 'truy-xuat', 'faq', 'bat-dau']) await expect(page.locator(`#${id}`)).toHaveCount(1)
  expect(api.sent('GET', '/api/batches')[0].query).toEqual({ scope: 'all', batchMode: 'P', page: '1', pageSize: '100' })
  expect(api.sent('GET', '/api/batches')[0].auth).toBeUndefined()
  expect(api.writes()).toEqual([])
  await expect(page.locator('#top').getByRole('link', { name: 'Mua cua', exact: true })).toHaveAttribute('href', '/customer/direct-sales')
  await page.locator('#top').getByRole('link', { name: 'Góp vốn', exact: true }).click()
  await expect(page.getByRole('tab', { name: 'Đang gọi vốn' })).toHaveAttribute('aria-selected', 'true')
  await page.goBack()
  expect(await forbiddenWords(page)).toEqual([])
})

test('vốn xác nhận / mục tiêu tạo phần trăm thật, không cộng vốn giữ chỗ', async ({ page }) => {
  await page.goto('/')
  const card = page.getByRole('article', { name: first.title, exact: true })
  await expect(card).toContainText(vnd(50_000_000))
  await expect(card).toContainText(vnd(200_000_000))
  await expect(card).toContainText('25%')
  await expect(card).not.toContainText('70%')
  await expect(card).toContainText(/8\s*nhà đầu tư/i)
  await expect(card.getByRole('link').first()).toHaveAttribute('href', `/batches/${first.batchCode}`)
  await expect(page.locator('#gop-von')).toContainText(vnd(2_000_000))
})

test('tối đa ba lô nhận vốn, bỏ lô chưa mở, hết hạn, hết chỗ hoặc khác mô hình', async ({ page, api }) => {
  const excluded = [openBatch('P-FUTURE', { fundingOpenAt: daysFromNow(2) }), openBatch('P-EXPIRED', { fundingDeadline: daysFromNow(-1) }),
    openBatch('P-FULL', { remainingCapital: 0, confirmedCapital: 200_000_000 }),
    openBatch('P-RESERVED', { remainingCapital: 0, confirmedCapital: 50_000_000, reservedCapital: 150_000_000 }),
    openBatch('P-BELOW-MIN', { remainingCapital: 1_000_000 }), openBatch('P-CLOSED', { status: 'Closed' }), openBatch('T-NOT-P', { batchMode: 'T' })]
  mockLanding(api, [...excluded, first, second, third, openBatch('P-LIVE-04'), openBatch('P-LIVE-05'), growing])
  await page.goto('/')
  const section = page.locator('#gop-von')
  await expect(section.getByRole('article')).toHaveCount(3)
  for (const b of [...excluded, growing]) await expect(section).not.toContainText(b.title)
})

test('sản lượng kế hoạch là số con × gam / 1000, loại lô đóng khỏi mục đang nuôi', async ({ page, api }) => {
  const closed = openBatch('P-OLD', { status: 'Closed', plannedQuantity: 99999, expectedAvgWeightG: 99999 })
  mockLanding(api, [first, growing, closed])
  await page.goto('/')
  const section = page.locator('#san-luong')
  await expect(section).toContainText(growing.title)
  await expect(section).toContainText('270') // 600 × 450 / 1000 = 270 kg.
  await expect(section).toContainText(/kg/i)
  await expect(section).not.toContainText(closed.title)
})

test('trại chỉ lấy từ publicFarm, không biến tên pháp nhân thành địa điểm trại', async ({ page, api }) => {
  const noFarm = openBatch('P-NO-FARM', { executorName: 'Tên pháp nhân không phải trại' })
  mockLanding(api, [first, noFarm, growing])
  await page.goto('/')
  await expect(page.locator('#trai-nuoi')).toContainText(first.publicFarm!.name)
  await expect(page.locator('#trai-nuoi')).not.toContainText(noFarm.executorName)
})

test('hồ sơ trại hiển thị vị trí cùng điểm và số lượt đánh giá đã công bố', async ({ page, api }) => {
  const farm = { ...first.publicFarm!, ratingAverage: 4.6, ratingCount: 17 }
  mockLanding(api, [openBatch('P-FARM-RATED', { status: 'InProduction', publicFarm: farm })])
  await page.goto('/#san-luong')
  const section = page.locator('#san-luong')
  await expect(section).toContainText(farm.name)
  await expect(section).toContainText(farm.province)
  await expect(section).toContainText(/4[,.]6/)
  await expect(section).toContainText(/17\s*(lượt|đánh giá)/)
})

test('trại công bố chủ trại kèm ảnh minh hoạ: hiện tên, ảnh tải được và ghi rõ là ảnh minh hoạ; trại không công bố thì không ghi', async ({ page, api }) => {
  // Mười ảnh minh hoạ của trại mẫu nằm trong web/public/landing/chu-trai, tên tệp theo xã (DemoFarmsSeeder.OwnerPhotoUrl).
  for (const file of ['nam-can', 'dat-mui', 'dam-doi', 'cai-doi-vam', 'ganh-hao', 'cai-nuoc', 'quang-yen', 'tien-yen', 'tien-lang', 'kim-son']) {
    const res = await page.request.get(`/landing/chu-trai/${file}.jpg`)
    expect(res.ok(), file).toBe(true)
    expect(res.headers()['content-type'], file).toContain('image/jpeg')
  }

  const owned = { ...first.publicFarm!, ownerName: 'Lâm Văn Đước', ownerPhotoUrl: '/landing/chu-trai/dat-mui.jpg' }
  mockLanding(api, [openBatch('P-FARM-OWNER', { status: 'InProduction', publicFarm: owned })])
  await page.goto('/#trai-nuoi')
  const farms = page.locator('#trai-nuoi')
  await expect(farms).toContainText('Chủ trại Lâm Văn Đước')
  const photo = farms.locator('.lfp-list img.lfp-avatar')
  await expect(photo).toHaveAttribute('src', '/landing/chu-trai/dat-mui.jpg')
  await photo.scrollIntoViewIfNeeded()
  await expect.poll(() => photo.evaluate((el: HTMLImageElement) => el.complete && el.naturalWidth > 0)).toBe(true)
  await expect(farms).toContainText('Ảnh chủ trại là ảnh minh hoạ.')
  await expect(page.locator('#san-luong')).toContainText('Ảnh chủ trại là ảnh minh hoạ.')

  // Trại không công bố chủ trại: không có ảnh người, không có dòng ghi chú.
  mockLanding(api, [openBatch('P-FARM-PLAIN', { status: 'InProduction', publicFarm: first.publicFarm })])
  await page.goto('/')
  await page.reload()
  await expect(page.locator('#trai-nuoi')).toContainText(first.publicFarm!.name)
  await expect(page.locator('#trai-nuoi img.lfp-avatar')).toHaveCount(0)
  await expect(page.locator('#trai-nuoi')).not.toContainText('ảnh minh hoạ')
  await expect(page.locator('#san-luong')).not.toContainText('ảnh minh hoạ')
})

test('trang chủ chỉ hiện sẵn ba trại ở danh sách cạnh bản đồ; nút Xem thêm mở phần còn lại, bản đồ vẫn đủ ghim', async ({ page, api }) => {
  const farmNo = (i: number) => ({ id: `farm-many-${i}`, name: `Trại số ${i}`, latitude: 8.7 + i * 0.05, longitude: 104.9 + i * 0.05, province: 'Cà Mau' })
  mockLanding(api, [1, 2, 3, 4, 5].map((i) => openBatch(`P-MANY-${i}`, { status: 'InProduction', publicFarm: farmNo(i), plannedQuantity: 100, expectedAvgWeightG: 400 })))
  await page.goto('/#trai-nuoi')
  const farms = page.locator('#trai-nuoi')
  await expect(farms.locator('.lfp-list li')).toHaveCount(3)
  await expect(farms.locator('.lfp-list')).toContainText('Trại số 3')
  await expect(farms.locator('.lfp-list')).not.toContainText('Trại số 4')
  await expect(farms.locator('.lfp-pin')).toHaveCount(5)
  await farms.getByRole('button', { name: 'Xem thêm 2 trại' }).click()
  await expect(farms.locator('.lfp-list li')).toHaveCount(5)
  await farms.getByRole('button', { name: 'Thu gọn' }).click()
  await expect(farms.locator('.lfp-list li')).toHaveCount(3)

  // Mục thành tích không dùng nút này: từ sáu hộ trở xuống thì hiện đủ.
  const achieved = page.locator('#san-luong')
  await expect(achieved.getByRole('article')).toHaveCount(5)
  await expect(achieved.getByRole('button', { name: /Xem thêm|Thu gọn/ })).toHaveCount(0)
  await expect(achieved).not.toContainText('hộ cao nhất')

  // Từ ba trại trở xuống thì không có nút.
  mockLanding(api, [1, 2, 3].map((i) => openBatch(`P-FEW-${i}`, { status: 'InProduction', publicFarm: farmNo(i), plannedQuantity: 100, expectedAvgWeightG: 400 })))
  await page.goto('/')
  await page.reload()
  await expect(page.locator('#trai-nuoi .lfp-list li')).toHaveCount(3)
  await expect(page.locator('#trai-nuoi, #san-luong').getByRole('button', { name: /Xem thêm|Thu gọn/ })).toHaveCount(0)
})

test('mục thành tích chỉ để sáu hộ cao nhất: xếp theo kg đã giao cho khách, rồi tới số cua theo kế hoạch', async ({ page, api }) => {
  const farmNo = (i: number) => ({ id: `farm-rank-${i}`, name: `Trại hạng ${i}`, latitude: 8.7 + i * 0.03, longitude: 104.9 + i * 0.03, province: 'Cà Mau',
    ...(i === 1 ? { deliveredKg: 120 } : {}) })
  // Tám trại, số cua kế hoạch tăng dần theo số thứ tự; trại 1 ít cua nhất nhưng là trại duy nhất đã giao hàng cho khách.
  mockLanding(api, [1, 2, 3, 4, 5, 6, 7, 8].map((i) => openBatch(`P-RANK-${i}`, { status: 'InProduction', publicFarm: farmNo(i), plannedQuantity: i * 50, expectedAvgWeightG: 400 })))
  await page.goto('/#san-luong')
  const achieved = page.locator('#san-luong')
  await expect(achieved.getByRole('article')).toHaveCount(6)
  await expect(achieved.getByRole('article').locator('h3')).toHaveText(['Trại hạng 1', 'Trại hạng 8', 'Trại hạng 7', 'Trại hạng 6', 'Trại hạng 5', 'Trại hạng 4'])
  await expect(achieved).toContainText('Hiện 6 hộ cao nhất.')
  await expect(achieved.getByRole('button', { name: /Xem thêm|Thu gọn/ })).toHaveCount(0)
  // Danh sách cạnh bản đồ vẫn theo thứ tự cũ và vẫn có nút mở thêm.
  await expect(page.locator('#trai-nuoi').getByRole('button', { name: 'Xem thêm 5 trại' })).toBeVisible()
})

test('chân trang chủ không còn dòng tên đồ án và dòng ghi nguồn ảnh; liên kết Nguồn ảnh dẫn tới mục ghi nguồn ở trang Điều khoản', async ({ page }) => {
  await page.goto('/')
  const footer = page.getByRole('contentinfo')
  await expect(footer.getByRole('link', { name: 'Nguồn ảnh' })).toHaveAttribute('href', '/terms#photo-credits')
  await expect(footer).not.toContainText('Đồ án tốt nghiệp')
  await expect(footer).not.toContainText('Wikimedia')
  await footer.getByRole('link', { name: 'Nguồn ảnh' }).click()
  await expect(page).toHaveURL(/\/terms#photo-credits$/)
  const credit = page.locator('#photo-credits')
  await expect(credit).toContainText('Wibowo Djatmiko (giấy phép CC BY-SA 4.0, đã cắt và thu nhỏ)')
  await expect(credit).toContainText('Judgefloro (CC0)')
  await expect(credit).toBeInViewport()
})

test('hợp tác xã đứng tên hai lô có tổng sản lượng đúng khi thiếu hồ sơ trại', async ({ page, api }) => {
  const operator = 'HTX Cua Biển'
  const lots = [40, 30].map((plannedQuantity, i) => openBatch(`P-COOP-${i}`, {
    status: 'InProduction', executorName: operator, plannedQuantity, expectedAvgWeightG: 420,
  }))
  mockLanding(api, lots)
  await page.goto('/#san-luong')
  const section = page.locator('#san-luong')
  await expect(section).toContainText(operator)
  await expect(section).toContainText(/29[,.]4\s*kg/)
  await expect(section.locator('iframe')).toHaveCount(0)
  await expect(section).not.toContainText(/\d[,.]\d\s*\/\s*5/)
})

test('sản lượng gộp đúng theo trại đã công bố, lô chưa có trại vẫn tách riêng', async ({ page, api }) => {
  const farmA = openBatch('P-FARM-GROW-A', { status: 'InProduction', publicFarm: first.publicFarm, plannedQuantity: 600, expectedAvgWeightG: 450 })
  const farmB = openBatch('P-FARM-GROW-B', { status: 'Harvesting', publicFarm: first.publicFarm, plannedQuantity: 100, expectedAvgWeightG: 600 })
  mockLanding(api, [farmA, farmB, growing])
  await page.goto('/')
  const section = page.locator('#san-luong')
  const grouped = section.getByRole('article', { name: first.publicFarm!.name, exact: true })
  await expect(grouped).toHaveCount(1)
  await expect(grouped).toContainText('700 con')
  await expect(grouped).toContainText('330 kg') // 600 × .45 + 100 × .6.
  await grouped.locator('details:not([open]) > summary').click()
  await expect(grouped.locator(`a[href="/batches/${farmA.batchCode}"]`)).toBeVisible()
  await expect(grouped.locator(`a[href="/batches/${farmB.batchCode}"]`)).toBeVisible()
  await expect(grouped).not.toContainText(growing.title)
  await expect(section).toContainText(growing.title)
})

const viDate = (ms: number) => new Intl.DateTimeFormat('vi-VN', { timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(ms))

test('chào giá mỗi lô một thẻ: trại nuôi, số còn theo availability mới nhất và lọc loại cua, không mời đặt mua', async ({ page, api }) => {
  mockLanding(api, [first, growing])
  await page.goto('/')
  const prices = page.locator('#gia-si')
  const card = prices.locator(`[data-batch-code="${first.batchCode}"]`)
  await expect(card).toContainText(first.publicFarm!.name)
  await expect(card).toContainText(vnd(first.offers[0].pricePerKg))
  await expect(card.locator('[data-spec-code="RC-L-A"]')).toContainText('Còn 77 con')
  await expect(card.locator('[data-spec-code="RC-M-A"]')).toContainText('Còn 46 con')
  await expect(card.getByRole('link', { name: /^Đặt mua/ })).toHaveCount(0)
  await expect(card.getByRole('link', { name: /^Xem lô/ })).toHaveAttribute('href', `/batches/${first.batchCode}`)
  expect(api.sent('GET', `/api/batches/${first.batchCode}/availability`).length).toBeGreaterThan(0)
  // The response accounts for reservations: not the stale list's 540 − 140 = 400.
  await expect(prices).not.toContainText('400 con')
  await expect(prices).not.toContainText('30%')
  await prices.getByRole('group', { name: 'Lọc loại cua' }).getByRole('button', { name: 'Cua gạch', exact: true }).click()
  await expect(prices.locator('[data-spec-code="RC-L-A"]')).toHaveCount(1)
  await expect(prices.locator('[data-spec-code="FM-TEST-A"]')).toHaveCount(0)
})

test('chào giá ghi số ngày đã nuôi từ tiến độ công khai; lô chưa nuôi ghi ngày dự kiến có cua', async ({ page, api }) => {
  mockLanding(api, [first, growing])
  api.get(`/api/batches/${growing.batchCode}/progress`, { ...progressP, batchCode: growing.batchCode, status: 'InProduction', crabsAlive: 590, daysRaised: 12 })
  await page.goto('/')
  const grown = page.locator(`#gia-si [data-batch-code="${growing.batchCode}"]`)
  await expect(grown).toContainText('Đã nuôi')
  await expect(grown).toContainText(`12 / ${growing.holdingDays} ngày`)
  await expect(grown).toContainText(`Dự kiến có cua ${viDate(Date.now() + (growing.holdingDays! - 12) * 86_400_000)}`)
  const funding = page.locator(`#gia-si [data-batch-code="${first.batchCode}"]`)
  await expect(funding).toContainText('Dự kiến có cua')
  // Lô chưa thả nuôi: ngày nhận cua dự kiến cộng số ngày nuôi, không bịa số ngày đã nuôi.
  await expect(funding).toContainText(viDate(Date.parse(first.expectedReceiptDate!) + first.holdingDays! * 86_400_000))
  await expect(funding).not.toContainText('Đã nuôi')
})

test('availability lỗi không được thay bằng số tồn hoặc tiền cọc dự phòng', async ({ page, api }) => {
  mockLanding(api, [first])
  api.get(`/api/batches/${first.batchCode}/availability`, () => reply(503, { detail: 'Chưa xác nhận được khả năng đặt trước.' }))
  await page.goto('/')
  await expect(page.locator('#gop-von')).toContainText(first.title)
  await expect.poll(() => api.sent('GET', `/api/batches/${first.batchCode}/availability`).length).toBeGreaterThan(0)
  await expect(page.locator('#gia-si')).toHaveCount(0)
  await expect(page.locator('body')).not.toContainText(/400 con|30%|35%|NaN|Infinity/)
})

test('chào giá: mỗi lô giữ giá và tồn riêng, không cộng tồn giữa các lô và vừa màn 320 px', async ({ page, api }) => {
  mockLanding(api, [first, second])
  const secondCurrent = availability(second)
  api.get(`/api/batches/${second.batchCode}/availability`, {
    ...secondCurrent, depositRatePct: 40,
    specs: secondCurrent.specs.map((spec) => ({ ...spec, pricePerKg: spec.pricePerKg - 30_000, remaining: 11 })),
  })
  await page.setViewportSize({ width: 320, height: 844 })
  await page.goto('/')
  const prices = page.locator('#gia-si')
  await expect(prices.getByRole('article')).toHaveCount(2)
  await expect(prices.locator('img, table')).toHaveCount(0)
  const firstLot = prices.locator(`[data-batch-code="${first.batchCode}"]`)
  const secondLot = prices.locator(`[data-batch-code="${second.batchCode}"]`)
  await expect(firstLot.locator('[data-spec-code="RC-L-A"]')).toContainText('Còn 77 con')
  await expect(firstLot).toContainText(vnd(520_000))
  await expect(secondLot.locator('[data-spec-code="RC-L-A"]')).toContainText('Còn 11 con')
  await expect(secondLot).toContainText(vnd(490_000))
  const buy = secondLot.getByRole('link', { name: /^Xem lô/ })
  await expect(buy).toHaveAttribute('href', `/batches/${second.batchCode}`)
  await expect(prices).not.toContainText('88 con')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
  for (const block of await prices.locator('.wb-card, .wb-specs li, .wb-buy').all()) {
    const bounds = await block.boundingBox()
    expect(bounds!.x + bounds!.width).toBeLessThanOrEqual(320)
  }
  await buy.focus()
  await expect(buy).toBeFocused()
})

test('thiếu trường số và địa điểm không tạo số không hay tên trại giả', async ({ page, api }) => {
  const incomplete = { ...first, publicFarm: undefined, targetCapital: null, confirmedCapital: null, investorCount: null,
    minContribution: null, executorName: 'Pháp nhân chưa công bố trại' } as unknown as PublicBatch
  const noPlan = { ...growing, plannedQuantity: null, expectedAvgWeightG: null } as unknown as PublicBatch
  mockLanding(api, [incomplete, noPlan])
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await expect.poll(() => api.sent('GET', '/api/batches').length).toBeGreaterThan(0)
  await expect(page.locator('#gop-von').getByRole('article')).toHaveCount(0)
  await expect(page.locator('#san-luong iframe')).toHaveCount(0)
  await expect(page.locator('#san-luong')).not.toContainText(incomplete.executorName!)
  await expect(page.locator('body')).not.toContainText(/NaN|Infinity|undefined|0 nhà đầu tư|0 kg/)
})

test('danh sách rỗng hoặc response sai cấu trúc không tạo lô và minimum giả', async ({ page, api }) => {
  for (const response of [listResponse([]), { items: null, total: 100, page: 1, pageSize: 100 }]) {
    api.get('/api/batches', response)
    await page.goto('/')
    await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
    await expect(page.locator('#gop-von').getByRole('article')).toHaveCount(0)
    await expect(page.locator('#gop-von')).not.toContainText(first.title)
    await expect(page.locator('body')).not.toContainText(/NaN|Infinity/)
  }
})

test('lỗi API có thử lại và phục hồi dữ liệu thật, không thay bằng lô mẫu', async ({ page, api }) => {
  api.get('/api/batches', () => reply(503, { detail: 'Tạm ngừng dữ liệu lô công khai.' }))
  await page.goto('/')
  const retry = page.getByRole('button', { name: /Thử lại/i }).first()
  await expect(retry).toBeVisible({ timeout: 10000 })
  await expect(page.locator('#gop-von').getByRole('article')).toHaveCount(0)
  await expect(page.locator('body')).not.toContainText(first.title)
  api.get('/api/batches', listResponse(defaultRows))
  await retry.click()
  await expect(page.locator('#gop-von')).toContainText(first.title)
  expect(api.writes()).toEqual([])
})

test('minimum lấy cả trang sau nhưng thẻ nhận vốn vẫn tối đa ba', async ({ page, api }) => {
  const archived = Array.from({ length: 97 }, (_, index) => openBatch(`P-ARCHIVE-${index}`, { status: 'Closed', offers: [] }))
  const late = openBatch('P-LATE-CHEAP', { minContribution: 500_000, offers: [], fundingDeadline: daysFromNow(20) })
  api.get('/api/batches', (call) => ({ items: call.query.page === '1' ? [first, second, third, ...archived] : [late], page: Number(call.query.page), pageSize: 100, total: 101 }))
  await page.goto('/')
  await expect(page.locator('#gop-von')).toContainText(vnd(500_000))
  await expect(page.getByTestId('landing-funding-card')).toHaveCount(3)
  expect(api.sent('GET', '/api/batches').filter(call => call.query.batchMode === 'P').map(call => call.query.page)).toEqual(['1', '2'])
  await page.locator('#faq').getByRole('region', { name: 'Cẩm nang đầu tư' }).locator('summary').first().click()
  await expect(page.locator('#faq')).toContainText(vnd(500_000))
})

test('trang sau lỗi không công bố số tổng hay minimum từ trang đầu thiếu dữ liệu', async ({ page, api }) => {
  const archived = Array.from({ length: 97 }, (_, index) => openBatch(`P-ARCHIVE-${index}`, { status: 'Closed', offers: [] }))
  api.get('/api/batches', (call) => call.query.page === '1'
    ? { items: [first, second, third, ...archived], page: 1, pageSize: 100, total: 101 }
    : reply(503, { detail: 'Trang thứ hai tạm không khả dụng.' }))
  await page.goto('/')
  await expect(page.getByRole('button', { name: /Thử lại/i })).toBeVisible()
  expect(api.sent('GET', '/api/batches').filter(call => call.query.batchMode === 'P').map(call => call.query.page)).toEqual(['1', '2'])
  await expect(page.getByTestId('landing-funding-card')).toHaveCount(0)
  await expect(page.locator('#gop-von')).not.toContainText(vnd(2_000_000))
  await expect(page.locator('#gop-von')).toContainText('Góp vốn có rủi ro.')
})

test('availability đóng nhận đơn giữ giá công khai nhưng không mời đặt theo tồn cũ', async ({ page, api }) => {
  mockLanding(api, [first])
  api.get(`/api/batches/${first.batchCode}/availability`, { ...availability(first), acceptingPreorders: false })
  await page.goto('/')
  const card = page.locator(`#gia-si [data-batch-code="${first.batchCode}"]`)
  await expect(card).toContainText('Đã đóng bao tiêu')
  await expect(card).toContainText(vnd(first.offers[0].pricePerKg))
  await expect(card).not.toContainText('77 con')
  await expect(card).not.toContainText('Cọc')
  await expect(card.getByRole('link', { name: /^Đặt mua/ })).toHaveCount(0)
  await expect(card.getByRole('link', { name: /^Xem lô/ })).toHaveAttribute('href', `/batches/${first.batchCode}`)
  await expect(page.locator('#gia-si .wb-foot')).toContainText('Giá do người nuôi chào, khóa khi lô được duyệt.')
})

test('nhãn hết quy cách cần tồn đã xác nhận bằng không; tồn chưa biết không bị coi là hết', async ({ page, api }) => {
  mockLanding(api, [first])
  for (const remaining of [0, null]) {
    api.get(`/api/batches/${first.batchCode}/availability`, {
      ...availability(first), specs: availability(first).specs.map((spec) => ({ ...spec, remaining })),
    })
    await page.goto('/')
    const card = page.locator(`#gia-si [data-batch-code="${first.batchCode}"]`), spec = card.locator('[data-spec-code="RC-L-A"]')
    await expect(spec).toBeVisible()
    if (remaining === 0) {
      await expect(card).toContainText('Đã bao tiêu hết phần có vốn')
      await expect(spec).toContainText('Hết quy cách này')
      await expect(card.getByRole('link', { name: /^Đặt mua/ })).toHaveCount(0)
    } else {
      await expect(spec).not.toContainText(/Hết quy cách|Đã đóng|chưa nhận đặt/)
      await expect(card).toContainText('Nhà đầu tư đang bao tiêu')
    }
  }
})

test('Lô P mới mở chưa có vốn góp hiện Đang gom vốn thay vì Đã bao tiêu hết', async ({ page, api }) => {
  const zeroFunded = openBatch('P-ZERO-01', { confirmedCapital: 0, remainingCapital: 200_000_000, sellableCrabs: 0 })
  mockLanding(api, [zeroFunded])
  api.get(`/api/batches/${zeroFunded.batchCode}/availability`, {
    ...availability(zeroFunded),
    sellableCrabs: 0,
    committedCrabs: 0,
    remainingCrabs: 0,
    specs: availability(zeroFunded).specs.map((spec) => ({ ...spec, committed: 0, remaining: 0 })),
  })
  await page.goto('/')
  const card = page.locator(`#gia-si [data-batch-code="${zeroFunded.batchCode}"]`)
  await expect(card).toContainText('Đang gom vốn')
  await expect(card).not.toContainText('Đã bao tiêu hết')
  await expect(card.locator('[data-spec-code="RC-L-A"]')).toContainText('Mở khi có vốn góp')
  await expect(card.locator('[data-spec-code="RC-L-A"]')).not.toContainText('Hết quy cách này')
})

test('mã truy xuất được trim rồi mở đúng đơn hàng; không dùng QR mẫu', async ({ page, api }) => {
  await page.goto('/')
  const section = page.locator('#truy-xuat'), code = section.getByLabel('Mã truy xuất', { exact: true })
  await code.fill('   ')
  await section.getByRole('button', { name: 'Tra cứu', exact: true }).click()
  await expect(page).toHaveURL(/127\.0\.0\.1:\d+\/$/)
  await expect(section).toContainText('Nhập mã in trên đơn hàng để tra cứu.')
  expect(api.sent('GET', `/api/trace/orders/${trace.traceCode}`)).toHaveLength(0)
  await code.fill(`  ${trace.traceCode} `)
  await section.getByRole('button', { name: 'Tra cứu', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/trace/${trace.traceCode}$`))
  await expect(page.getByText(trace.farmName)).toBeVisible()
})

test('không có màn hình mẫu, QR mẫu hay nút video giả; mục mô hình 3D đang tạm ẩn', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await expect(page.locator('img[src*="/landing/man-hinh/"], img[src*="/landing/thiet-ke/"]')).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Xem video|Xem camera|Xem nhật ký|Xem demo cân/i })).toHaveCount(0)
  await expect(page.getByText('Bản thiết kế in 3D', { exact: true })).toHaveCount(0)
  await expect(page.locator('#thiet-bi')).toHaveCount(0)
  // Trang chủ không còn QR mẫu; ô tra mã nằm ở chân trang.
  await expect(page.locator('#truy-xuat svg[role="img"], .ldm-trace__demo')).toHaveCount(0)
  await expect(page.locator('#cong-nghe, iframe')).toHaveCount(0)
  await expect(page.getByRole('banner').getByRole('link', { name: 'Công nghệ' })).toHaveCount(0)
})

// Mục Công nghệ có mô hình 3D đang tạm ẩn (SHOW_TWIN = false trong Landing.tsx). Bật lại mục đó thì bỏ .skip.
test.describe.skip('mục mô hình 3D (đang tạm ẩn)', () => {
test('3D chỉ là mô hình Twin ghi rõ mô phỏng', async ({ page }) => {
  await page.goto('/')
  const tech = page.locator('#cong-nghe')
  await expect(tech).toContainText('Số liệu trong mô hình là dữ liệu mẫu.')
  const frame = tech.locator('iframe')
  await expect(frame).toHaveAttribute('src', 'https://crabshare-twin.vercel.app/?view=quy-trinh')
  await expect(frame).toHaveAttribute('loading', 'lazy')
  await tech.getByRole('tab', { name: /Trạm cân đo/ }).click()
  await expect(frame).toHaveAttribute('src', 'https://crabshare-twin.vercel.app/?view=tram-do')
  // Khung 3D chỉ nhận chuột sau khi bấm, để cuộn trang không bị kẹt.
  await tech.getByRole('button', { name: 'Bấm để xoay, phóng to mô hình' }).click()
  await expect(tech.getByRole('button', { name: 'Bấm để xoay, phóng to mô hình' })).toHaveCount(0)
})

test('điện thoại mở mô hình 3D ở trang riêng thay vì nhúng khung nặng', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/')
  const tech = page.locator('#cong-nghe')
  await expect(tech.locator('iframe')).toHaveCount(0)
  await expect(tech.getByRole('link', { name: /Mở mô hình 3D/ })).toHaveAttribute('href', 'https://crabshare-twin.vercel.app/?view=quy-trinh')
})
})

test('cẩm nang đầu tư mở sẵn và vẫn có thể thu gọn hoặc đổi cẩm nang', async ({ page }) => {
  await page.goto('/#faq')
  const books = page.locator('#faq')
  const farming = books.getByRole('button', { name: 'Cẩm nang nuôi cua' }), investing = books.getByRole('button', { name: 'Cẩm nang đầu tư' })
  await expect(books.getByRole('button')).toHaveCount(2)
  await expect(investing).toHaveAttribute('aria-expanded', 'true')
  const panel = books.getByRole('region', { name: 'Cẩm nang đầu tư' })
  await expect(panel.locator('summary')).toHaveText(['Góp tối thiểu bao nhiêu?', 'Lô bị lỗ thì sao?'])
  await expect(books.getByRole('heading', { name: 'Hỏi đáp về nuôi cua và góp vốn' })).toBeVisible()
  await investing.click()
  await expect(panel).toBeHidden()
  await farming.click()
  await expect(investing).toHaveAttribute('aria-expanded', 'false')
  await expect(books.getByRole('region', { name: 'Cẩm nang nuôi cua' }).locator('summary')).toHaveCount(2)
  await expect(books.getByRole('textbox')).toHaveCount(0)
})

test('liên kết "Cách chia tiền" (/#profit-sharing) mở sẵn cẩm nang đầu tư ở câu lỗ', async ({ page }) => {
  await page.goto('/#profit-sharing')
  await expect(page.getByRole('button', { name: 'Cẩm nang đầu tư' })).toHaveAttribute('aria-expanded', 'true')
  await expect(page.locator('#profit-sharing')).toBeVisible()
  await expect(page.locator('#profit-sharing')).toHaveAttribute('open', '')
})

test('thanh trên giữ bộ liên kết chung khi lô không có hồ sơ trại', async ({ page, api }) => {
  mockLanding(api, [second])
  await page.goto('/')
  const nav = page.getByRole('banner').getByRole('navigation', { name: 'Điều hướng chính' })
  await expect(nav.getByRole('link')).toHaveText(['Lô đang mở', 'Chuẩn phân hạng', 'Cẩm nang'], { timeout: 20_000 })
  await expect(nav.getByRole('link', { name: 'Lô đang mở' })).toHaveAttribute('href', '/batches')
  await expect(nav.getByRole('link', { name: 'Chuẩn phân hạng' })).toHaveAttribute('href', '/grading-standards')
  await nav.getByRole('link', { name: 'Cẩm nang' }).click()
  await expect(page).toHaveURL(/\/#faq$/)
  await expect(page.locator('#faq')).toBeInViewport()
  // Lô không có hồ sơ trại công khai: không có mục Hộ nuôi nên không có liên kết tới nó.
  await expect(page.locator('#trai-nuoi')).toHaveCount(0)
  await expect(nav.getByRole('link', { name: 'Hộ nuôi' })).toHaveCount(0)
})

test('liên kết và điều hướng tài khoản trỏ tới trang có thật', async ({ page }) => {
  await page.goto('/')
  await expect(page.locator('#gop-von')).toContainText(first.title)
  const hrefs = await page.locator('a[href]').evaluateAll((links) => [...new Set(links.map((a) => a.getAttribute('href')!))])
  for (const href of hrefs) {
    if (href === '/') continue
    if (href.startsWith('#') || href.startsWith('/#')) {
      await expect(page.locator(`[id="${href.split('#')[1]}"]`), `mục ${href}`).toHaveCount(1)
    }
    else if (href.startsWith('https://crabshare-twin.vercel.app/')) expect(href).toMatch(/^https:\/\/crabshare-twin\.vercel\.app\/(?:\?view=[a-z-]+)?$/)
    else if (href.startsWith('https://www.google.com/maps/search/')) {
      const url = new URL(href)
      expect(url.searchParams.get('api')).toBe('1')
      expect(url.searchParams.get('query')).toBe(`${first.publicFarm!.latitude},${first.publicFarm!.longitude}`)
    } else expect(href).toMatch(/^\/(?:batches(?:\/[^/?#]+)?|customer\/direct-sales|grading-standards|login|register|register-operator|terms#photo-credits)(?:\?[^#]*)?$/)
  }
  await expect(page.locator('#bat-dau').getByRole('link', { name: /Nhà đầu tư/ })).toHaveAttribute('href', '/register?role=investor')
  await expect(page.locator('#profit-sharing')).toHaveCount(1)
  await page.getByRole('banner').getByRole('link', { name: 'Đăng ký', exact: true }).click()
  await expect(page).toHaveURL(/\/register$/)
  await page.getByRole('link', { name: 'Về trang chủ' }).click()
  await page.getByRole('banner').getByRole('link', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/login$/)
})

for (const [role, home] of [['Investor', '/investor'], ['OperatorMember', '/operator'], ['Customer', '/customer']] as const) {
  test(`${role} đã đăng nhập mở trang chủ thì về thẳng ${home}`, async ({ page, api }) => {
    api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
    await signIn(page, role)
    await page.goto('/')
    await expect(page).toHaveURL(home)
    await expect(page.locator('#gop-von')).toHaveCount(0)
  })
}

test('ở trang công khai, menu của người nuôi có Trang của tôi, chỉ mời chuyển sang cổng khác', async ({ page, api }) => {
  api.get('/api/me/sites', [])
  await signIn(page, userOf('OperatorMember', { roles: ['Customer', 'OperatorMember'] }))
  await page.goto('/batches')
  const header = page.getByRole('banner')
  await expect(header.getByRole('link', { name: 'Đăng nhập', exact: true })).toHaveCount(0)
  await expect(header.getByRole('link', { name: 'Cẩm nang' })).toHaveCount(0)
  await header.locator('button[aria-haspopup="menu"]').click()
  await expect(header.getByRole('menuitem', { name: 'Trang của tôi' })).toHaveAttribute('href', '/operator')
  await expect(header.getByRole('menuitem', { name: 'Cổng khách hàng' })).toHaveAttribute('href', '/customer')
  await expect(header.getByRole('menuitem', { name: 'Cổng người nuôi' })).toHaveCount(0)
})

test('bốn câu hỏi trong hai cẩm nang mở được bằng bàn phím', async ({ page }) => {
  await page.goto('/')
  await expect(page.locator('#faq summary')).toHaveCount(4)
  for (const name of ['Cẩm nang nuôi cua', 'Cẩm nang đầu tư']) {
    const button = page.locator('#faq').getByRole('button', { name })
    if ((await button.getAttribute('aria-expanded')) !== 'true') {
      await button.focus(); await page.keyboard.press('Enter')
    }
    await expect(button).toHaveAttribute('aria-expanded', 'true')
    for (const summary of await page.locator('#faq').getByRole('region', { name }).locator('summary').all()) {
      await summary.focus(); await page.keyboard.press('Enter')
      await expect(summary.locator('..')).toHaveAttribute('open', '')
    }
  }
  expect(await forbiddenWords(page)).toEqual([])
})

test('điện thoại không tràn ngang và các ảnh hiện có đều tải được', async ({ page }) => {
  for (const width of [390, 320]) {
    await page.setViewportSize({ width, height: 844 }); await page.goto('/')
    await expect(page.locator('#gop-von')).toContainText(first.title)
    const height = await page.evaluate(() => document.documentElement.scrollHeight)
    for (let y = 0; y < height; y += 700) await page.evaluate((top) => window.scrollTo(0, top), y)
    const layout = await page.evaluate(() => ({
      width: document.documentElement.scrollWidth,
      overflow: [...document.querySelectorAll('body *')].map((el) => ({
        element: `${el.tagName.toLowerCase()}.${typeof el.className === 'string' ? el.className : ''}`,
        right: Math.round(el.getBoundingClientRect().right), width: Math.round(el.getBoundingClientRect().width),
      })).filter((rect) => rect.right > innerWidth + 1).slice(0, 15),
    }))
    expect(layout.width, JSON.stringify(layout.overflow)).toBeLessThanOrEqual(width)
    for (const img of await page.locator('img').filter({ visible: true }).all()) {
      await img.scrollIntoViewIfNeeded()
      await expect.poll(() => img.evaluate((el: HTMLImageElement) => el.complete && el.naturalWidth > 0), { message: await img.getAttribute('src') ?? '' }).toBe(true)
    }
  }
})

test('trại ở hai miền cách xa nhau: bản đồ có nút chọn vùng, mỗi vùng chỉ hiện ghim và danh sách trại của vùng đó', async ({ page, api }) => {
  const farmAt = (id: string, name: string, latitude: number, longitude: number, province: string) => ({ id, name, latitude, longitude, province })
  const southA = openBatch('P-SOUTH-A', { publicFarm: farmAt('farm-south-a', 'Trại miền Nam A', 8.78, 104.98, 'Cà Mau') })
  const north = openBatch('P-NORTH-C', { publicFarm: farmAt('farm-north-c', 'Trại miền Bắc C', 20.89, 106.83, 'Quảng Ninh') })
  const southB = openBatch('P-SOUTH-B', { publicFarm: farmAt('farm-south-b', 'Trại miền Nam B', 8.99, 105.2, 'Cà Mau') })
  mockLanding(api, [southA, north, southB])
  await page.goto('/')
  const section = page.locator('#trai-nuoi')
  const regions = section.getByRole('group', { name: 'Chọn vùng nuôi' })

  // Mở sẵn vùng có nhiều trại nhất.
  await expect(regions.getByRole('button', { name: /Miền Nam/ })).toHaveAttribute('aria-pressed', 'true')
  await expect(regions.getByRole('button', { name: /Miền Bắc/ })).toHaveAttribute('aria-pressed', 'false')
  await expect(section.locator('.lfp-pin')).toHaveCount(2)
  await expect(section.locator('.lfp-list li')).toHaveText([/Trại miền Nam A/, /Trại miền Nam B/])

  await regions.getByRole('button', { name: /Miền Bắc/ }).click()
  await expect(regions.getByRole('button', { name: /Miền Bắc/ })).toHaveAttribute('aria-pressed', 'true')
  await expect(section.locator('.lfp-pin')).toHaveCount(1)
  await expect(section.locator('.lfp-map').getByRole('button', { name: /Trại miền Bắc C/ })).toBeVisible()
  await expect(section.locator('.lfp-list li')).toHaveText([/Trại miền Bắc C/])
})

test('các trại cùng một vùng thì bản đồ không có nút chọn vùng', async ({ page }) => {
  await page.goto('/')
  const section = page.locator('#trai-nuoi')
  await expect(section.locator('.lfp-pin')).toHaveCount(1)
  await expect(section.getByRole('group', { name: 'Chọn vùng nuôi' })).toHaveCount(0)
})

test('bản đồ trại kéo được, có nút phóng to thu nhỏ; kéo sang miền khác thì nút vùng và danh sách đổi theo', async ({ page, api }) => {
  const farmAt = (id: string, name: string, latitude: number, longitude: number, province: string) => ({ id, name, latitude, longitude, province })
  mockLanding(api, [
    openBatch('P-SOUTH-A', { publicFarm: farmAt('farm-south-a', 'Trại miền Nam A', 8.78, 104.98, 'Cà Mau') }),
    openBatch('P-NORTH-C', { publicFarm: farmAt('farm-north-c', 'Trại miền Bắc C', 20.89, 106.83, 'Quảng Ninh') }),
    openBatch('P-SOUTH-B', { publicFarm: farmAt('farm-south-b', 'Trại miền Nam B', 8.99, 105.2, 'Cà Mau') }),
  ])
  await page.goto('/')
  const section = page.locator('#trai-nuoi')
  const map = section.locator('.lfp-map')
  const regions = section.getByRole('group', { name: 'Chọn vùng nuôi' })
  const zoom = section.getByRole('group', { name: 'Phóng to, thu nhỏ bản đồ' })
  const reset = zoom.getByRole('button', { name: 'Về vị trí các trại' })
  await expect(section.locator('.lfp-pin')).toHaveCount(2)
  await expect(reset).toHaveCount(0)
  await map.scrollIntoViewIfNeeded()
  const drag = async (fromY: number, dx: number, dy: number) => {
    const box = (await map.boundingBox())!
    const x = box.x + box.width / 2
    const y = box.y + fromY
    await page.mouse.move(x, y)
    await page.mouse.down()
    await page.mouse.move(x + dx / 2, y + dy / 2, { steps: 3 })
    await page.mouse.move(x + dx, y + dy, { steps: 3 })
    await page.mouse.up()
  }

  // Bấm vào ghim mở thẻ thông tin của trại; bấm vào nền bản đồ thì thẻ đóng.
  const pin = map.getByRole('button', { name: /Trại miền Nam A/ })
  await pin.hover()
  await expect(section.getByRole('group', { name: 'Thông tin Trại miền Nam A' })).toBeVisible()
  const whole = (await map.boundingBox())!
  await page.mouse.click(whole.x + whole.width / 2, whole.y + whole.height - 40)
  const expanded = section.getByRole('dialog')
  await expect(expanded).toBeVisible()
  await expanded.getByRole('button', { name: 'Xem toàn Việt Nam' }).click()
  await expect(expanded.getByText('Quần đảo Trường Sa', { exact: true })).toBeInViewport()
  await expect(expanded.getByText('Quần đảo Hoàng Sa', { exact: true })).toBeInViewport()
  await expanded.getByRole('button', { name: 'Đóng bản đồ lớn' }).click()
  await regions.getByRole('button', { name: /Miền Nam/ }).click()
  await expect(section.getByRole('group', { name: /^Thông tin/ })).toHaveCount(0)

  // Kéo nền bản đồ: ghim đi theo đúng quãng đã kéo. Đo điểm neo của ghim (left, top), không đo khung bao,
  // vì ghim vừa được bấm còn đang thu nhỏ lại nên khung bao chưa đứng yên.
  const anchor = () => pin.evaluate((el: HTMLElement) => ({ x: parseFloat(el.style.left), y: parseFloat(el.style.top) }))
  const before = await anchor()
  await drag((await map.boundingBox())!.height - 40, 90, -50)
  const after = await anchor()
  expect(Math.abs(after.x - before.x - 90)).toBeLessThanOrEqual(1.5)
  expect(Math.abs(after.y - before.y + 50)).toBeLessThanOrEqual(1.5)
  await expect(reset).toBeVisible()

  // Thu nhỏ hết cỡ rồi kéo bản đồ xuống để xem phía bắc: ghim của cả hai miền cùng hiện, nút vùng và danh sách chuyển sang Miền Bắc.
  const out = zoom.getByRole('button', { name: 'Thu nhỏ' })
  while (await out.isEnabled()) await out.click()
  await drag(110, 0, 170)
  await expect(section.locator('.lfp-pin')).toHaveCount(3)
  await expect(regions.getByRole('button', { name: /Miền Bắc/ })).toHaveAttribute('aria-pressed', 'true')
  await expect(section.locator('.lfp-list li')).toHaveText([/Trại miền Bắc C/])

  // Nút "Về vị trí các trại" đưa bản đồ về khung mặc định của vùng đang xem.
  await reset.click()
  await expect(section.locator('.lfp-pin')).toHaveCount(1)
  await expect(reset).toHaveCount(0)
  await expect(zoom.getByRole('button', { name: 'Phóng to' })).toBeEnabled()
})

test('ghim số cho chọn đầu tư đúng lô; trại chưa có lô vẫn hiện', async ({ page, api }) => {
  api.get('/api/public/farms', [{ id: 'farm-no-pin', name: 'Trại chờ ghim', address: 'Cà Mau' }])
  await page.goto('/#trai-nuoi')
  const section = page.locator('#trai-nuoi')
  await expect(section.locator('.lfp-list')).toContainText('Chưa xác nhận vị trí')
  const pin = section.locator('.lfp-pin').first()
  await expect(pin).toHaveText('1')
  await pin.hover()
  const info = section.getByRole('group', { name: 'Thông tin ' + first.publicFarm!.name })
  await expect(info.getByRole('link', { name: /Mua cua/ })).toHaveCount(0)
  await info.getByRole('link', { name: /Đầu tư/ }).click()
  await expect(page).toHaveURL(/login\?next=/)
  expect(new URL(page.url()).searchParams.get('next')).toBe('/investor/contribute/' + first.batchCode)
})
