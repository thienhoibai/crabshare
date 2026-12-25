/* Trang công khai: danh sách Lô đang mở (/batches), trang một Lô (/batches/:code), chuẩn phân hạng (/grading-standards). */
import type { BatchResponse } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, userOf, vnd } from './support/app'
import { availabilityP, batchP, batchPNoOffers, batchT, explorePage, mockPublic } from './support/public'

test.describe('/batches', () => {
  test('hiện các Lô đang mở kèm vốn đã góp và khoảng giá, không mời đặt trước', { tag: '@smoke' }, async ({ page, api }) => {
    mockPublic(api)
    await page.goto('/batches')
    await expect(page.getByRole('heading', { name: 'Chọn một Lô để góp vốn' })).toBeVisible()
    const card = page.getByRole('link', { name: batchP.title })
    await expect(card).toHaveAttribute('href', `/batches/${batchP.batchCode}`)
    expect(api.sent('GET', '/api/batches')[0].query).toEqual({ scope: 'open', page: '1', pageSize: '24' })
    // Trang công khai: không gửi token.
    expect(api.sent('GET', '/api/batches')[0].auth).toBeUndefined()
    await expect(card).toContainText('P-2611-01 · Cua gạch · HTX Năm Căn')
    await expect(card).toContainText('Đang gọi vốn')
    await expect(card).toContainText('Lô P')
    await expect(card).not.toContainText(/đặt trước/i)
    await expect(card).toContainText('8 nhà đầu tư đã góp')
    await expect(card).toContainText(`${vnd(120_000_000)} / ${vnd(200_000_000)}`)
    await expect(card).toContainText('480.000 – 520.000 đ/kg')

    const trade = page.getByRole('link', { name: batchT.title })
    await expect(trade).toContainText('Lô T')
    await expect(trade).toContainText('Đang lưu nuôi')
    await expect(trade).toContainText(`${vnd(360_000)} / kg`)
    await expect(trade).not.toContainText('nhà đầu tư đã góp')
  })

  test('lọc theo việc muốn làm và theo loại cua', async ({ page, api }) => {
    mockPublic(api)
    await page.goto('/batches')
    const cards = page.locator('a.op-card')
    await expect(cards).toHaveCount(3)

    await page.getByRole('tab', { name: 'Đang gọi vốn' }).click()
    await expect(cards).toHaveCount(2)
    await expect(page.getByRole('link', { name: batchT.title })).toHaveCount(0)

    // Đổi loại cua thì hỏi lại máy chủ với crabType.
    await page.getByLabel('Loại cua').selectOption({ label: 'Cua gạch' })
    await expect(cards).toHaveCount(1)
    await expect(page.getByRole('link', { name: batchP.title })).toBeVisible()
    expect(api.sent('GET', '/api/batches').at(-1)!.query).toEqual({ scope: 'funding', crabType: 'RoeCrab', page: '1', pageSize: '24' })

    await page.getByLabel('Loại cua').selectOption({ label: 'Cua lột' })
    await expect(page.getByText('Chưa có Lô nào khớp bộ lọc')).toBeVisible()
  })

  test('bấm một Lô thì sang trang của Lô đó', async ({ page, api }) => {
    mockPublic(api)
    await page.goto('/batches')
    await page.getByRole('link', { name: batchT.title }).click()
    await expect(page).toHaveURL(new RegExp(`/batches/${batchT.batchCode}$`))
    await expect(page.getByRole('heading', { name: 'Thông tin Lô' })).toBeVisible()
  })
})

test.describe('/batches/:code', () => {
  test('khách chưa đăng nhập thấy thông tin, bảng giá và nút góp vốn dẫn qua đăng nhập', async ({ page, api }) => {
    mockPublic(api)
    await page.goto(`/batches/${batchP.batchCode}`)
    await expect(page.getByText(batchP.title, { exact: true })).toBeVisible()
    await expect(page.getByText('P-2611-01 · Cua gạch · HTX Năm Căn')).toBeVisible()

    const info = page.locator('section', { has: page.getByRole('heading', { name: 'Thông tin Lô' }) })
    await expect(info).toContainText('Số cua dự kiến600 con')
    await expect(info).toContainText('Lưu nuôi30 ngày')
    await expect(info).toContainText('Khối lượng trung bình420 g')
    await expect(info).toContainText('Bán kính giao tối đa200 km')
    // Điều khoản bán hàng gấp lại, mở ra mới thấy bên cam kết thu mua và giá sàn.
    await info.getByText('Điều khoản bán hàng').click()
    await expect(info).toContainText('Công ty Hải sản Đất Mũi')
    await expect(info).toContainText(`${vnd(380_000)} / kg`)

    const prices = page.locator('section', { has: page.getByRole('heading', { name: 'Bảng giá theo quy cách' }) })
    await expect(prices.getByRole('row')).toHaveCount(3)
    const first = prices.getByRole('row', { name: /Cua gạch L hạng A/ })
    await expect(first).toContainText('Cua gạch L hạng A')
    await expect(first).toContainText(vnd(520_000))
    await expect(first).toContainText('420 g')
    await expect(first).toContainText('200 con')

    // Lô chưa thả nuôi: không có mục Tiến độ. Chi phí chuẩn hiện tổng, chi tiết theo nhóm gấp lại.
    await expect(page.getByRole('heading', { name: 'Tiến độ' })).toHaveCount(0)
    await expect(page.getByRole('heading', { name: `Chi phí chuẩn ${vnd(180_000_000)}` })).toBeVisible()

    const aside = page.getByRole('complementary')
    await expect(aside).toContainText('Lô P · góp vốn')
    await expect(aside).toContainText(`${vnd(120_000_000)} / ${vnd(200_000_000)}`)
    await expect(aside).toContainText('Đã được bao tiêu')
    await expect(aside).toContainText('140 / 540 con đã có vốn')
    await expect(aside).toContainText(`Còn nhận${vnd(70_000_000)}`)
    await expect(aside).toContainText(`Góp tối thiểu${vnd(5_000_000)}`)
    await expect(aside).toContainText('Nhà đầu tư của Lô được đặt mua trước cua (bao tiêu), cọc 30%.')
    await expect(aside).toContainText('Góp vốn có rủi ro, nền tảng không cam kết kết quả tài chính.')
    await expect(aside.getByRole('link', { name: 'Góp vốn' })).toHaveAttribute('href', `/login?next=${encodeURIComponent(`/investor/contribute/${batchP.batchCode}`)}`)
    await expect(aside.getByRole('link', { name: /Đặt/ })).toHaveCount(0)
    await expect(aside.getByRole('link', { name: 'Chuẩn phân hạng' })).toHaveAttribute('href', '/grading-standards')

    expect(api.calls.map((c) => c.path).sort()).toEqual([
      `/api/batches/${batchP.batchCode}`, `/api/batches/${batchP.batchCode}/availability`, `/api/batches/${batchP.batchCode}/progress`,
    ])
  })

  test('khách hàng đã đăng nhập không thấy nút đặt trước và nút góp vốn', async ({ page, api }) => {
    mockPublic(api)
    await signIn(page, 'Customer')
    await page.goto(`/batches/${batchP.batchCode}`)
    const aside = page.getByRole('complementary')
    await expect(aside.getByRole('link', { name: 'Chuẩn phân hạng' })).toBeVisible()
    await expect(aside.getByRole('link', { name: /Đặt/ })).toHaveCount(0)
    await expect(aside.getByRole('link', { name: 'Góp vốn' })).toHaveCount(0)
  })

  test('nhà đầu tư đã đăng nhập đi thẳng tới trang góp vốn, không thấy nút đặt trước', async ({ page, api }) => {
    mockPublic(api)
    await signIn(page, 'Investor')
    await page.goto(`/batches/${batchP.batchCode}`)
    const aside = page.getByRole('complementary')
    await expect(aside.getByRole('link', { name: 'Góp vốn' })).toHaveAttribute('href', `/investor/contribute/${batchP.batchCode}`)
    await expect(aside.getByRole('link', { name: 'Đặt trước' })).toHaveCount(0)
  })

  test('Lô đang lưu nuôi hiện tiến độ; người ngoài không thấy số chết và số đã phân hạng', async ({ page, api }) => {
    mockPublic(api)
    await page.goto(`/batches/${batchT.batchCode}`)
    const progress = page.locator('section', { has: page.getByRole('heading', { name: 'Tiến độ' }) })
    await expect(progress).toContainText('Cua đang nuôi372 con')
    await expect(progress).toContainText('Số ngày nuôi9')
    await expect(progress).not.toContainText('Đã chết')
    await expect(progress).not.toContainText('Đã phân hạng')
    // Lô T không gọi vốn: không có thanh vốn và nút góp vốn.
    const aside = page.getByRole('complementary')
    await expect(aside).toContainText('Lô T · thương mại')
    await expect(aside.getByRole('link', { name: 'Góp vốn' })).toHaveCount(0)
    await expect(aside).toContainText('Lô này hiện không nhận góp vốn.')
  })

  test('người đã mua cua ở Lô thấy thêm số chết và số đã phân hạng', async ({ page, api }) => {
    mockPublic(api)
    api.get(`/api/batches/${batchT.batchCode}/progress`, {
      batchCode: batchT.batchCode, status: 'InProduction', crabsAlive: 372, daysRaised: 9, isParticipant: true,
      deadCrabs: 6, restockedCrabs: 2, gradedCrabs: 40, deliveredOrSoldCrabs: 0,
    })
    await signIn(page, 'Customer')
    await page.goto(`/batches/${batchT.batchCode}`)
    const progress = page.locator('section', { has: page.getByRole('heading', { name: 'Tiến độ' }) })
    await expect(progress).toContainText('Đã chết6')
    await expect(progress).toContainText('Đã phân hạng40')
  })

  test('bản soạn thảo của người nuôi chưa công bố thì không hiện nội dung Lô', async ({ page, api }) => {
    // Người nuôi nhận BatchResponse (không có executorName) từ cùng đường dẫn; trang tìm bản công khai trong danh sách.
    const draft: Pick<BatchResponse, 'batchCode' | 'status' | 'title'> = { batchCode: 'P-DRAFT-9', status: 'Draft', title: 'Lô đang soạn' }
    api.get('/api/batches/P-DRAFT-9', draft)
    api.get('/api/batches', explorePage([batchP]))
    api.get('/api/batches/P-DRAFT-9/progress', () => reply(404, { status: 404, detail: 'Không tìm thấy Lô.' }))
    api.get('/api/batches/P-DRAFT-9/availability', () => reply(404, { status: 404, detail: 'Không tìm thấy Lô.' }))
    await signIn(page, 'OperatorMember')
    await page.goto('/batches/P-DRAFT-9')
    await expect(page.getByText('Lô P-DRAFT-9 chưa được công bố. Người nuôi xem bản soạn thảo ở cổng người nuôi.')).toBeVisible()
    await expect(page.getByText('Lô đang soạn')).toHaveCount(0)
    expect(api.sent('GET', '/api/batches')[0].query).toEqual({ scope: 'all', q: 'P-DRAFT-9' })
  })

  test('mã Lô không có thì báo lỗi của máy chủ và cho thử lại', async ({ page, api }) => {
    mockPublic(api)
    await page.goto('/batches/KHONG-CO')
    const alert = page.getByRole('alert')
    await expect(alert).toContainText('Không tải được dữ liệu')
    await expect(alert).toContainText('Không tìm thấy Lô.')
    const before = api.sent('GET', '/api/batches/KHONG-CO').length
    await alert.getByRole('button', { name: 'Thử lại' }).click()
    await expect.poll(() => api.sent('GET', '/api/batches/KHONG-CO').length).toBeGreaterThan(before)
  })
})

test('trang chuẩn phân hạng giữ thanh điều hướng của trang chủ trên máy tính và điện thoại', async ({ page, api }) => {
  mockPublic(api)
  const header = page.getByRole('banner')
  const layout = () => header.evaluate((el) => {
    const inner = el.querySelector('.pub-nav__in')!
    const rect = inner.getBoundingClientRect()
    return { top: rect.top, left: rect.left, width: rect.width, height: rect.height, background: getComputedStyle(el).backgroundColor }
  })
  for (const width of [1440, 390]) {
    await page.setViewportSize({ width, height: 850 })
    await page.goto('/')
    await expect(header).toBeVisible()
    const home = await layout()
    const grading = header.getByRole('link', { name: 'Chuẩn phân hạng' })
    await grading.click()
    await expect(grading).toHaveAttribute('aria-current', 'page')
    expect(await layout()).toEqual(home)
    await expect(header.getByRole('link', { name: 'Đăng nhập' })).toBeInViewport()
  }
})

test('/grading-standards nói rõ đây là chuẩn nội bộ tham chiếu và liệt kê quy tắc đang áp dụng', async ({ page, api }) => {
  mockPublic(api)
  await page.goto('/grading-standards')
  await expect(page.getByRole('heading', { name: 'Cua được chia theo khoảng cân và hạng như thế nào' })).toBeVisible()
  await expect(page.getByText('Chuẩn nội bộ tham chiếu, không phải giấy chứng nhận.')).toBeVisible()
  await expect(page.getByText('CS-GRADE-01')).toBeVisible()
  const set = page.locator('section', { has: page.getByRole('heading', { name: 'Cua gạch' }) })
  await expect(set).toContainText('Đang áp dụng')
  await expect(set).toContainText('Phân nhóm theo khối lượng')
  await expect(set.getByRole('row', { name: /≥ 400 g/ })).toContainText('Từ 400 g')
  await expect(set.getByRole('row', { name: /từ 300 tới dưới 400 g/ })).toContainText('300–<400 g')
  await expect(set).toContainText('Điều kiện loại bỏ')
  await expect(set.getByRole('row', { name: /Còn sống/ })).toContainText('Loại')
})
