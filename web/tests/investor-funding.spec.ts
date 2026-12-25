/* /investor/batches và /investor/batches/:code — Các Lô đang mở gọi vốn và trang một Lô với nút góp vốn. */
import type { ContributionResponse, FundingBatchResponse } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, userOf, vnd, daysFromNow } from './support/app'
import { NEW, OPEN, PDF, contributions, fact, fundingNew, mockInvestor, more, panel, reserved, viDate, viDateTime } from './support/investor'
import { availabilityP } from './support/public'

test.beforeEach(async ({ page, api }) => {
  mockInvestor(api)
  await signIn(page, 'Investor')
})

test('danh sách Lô đang gọi vốn: phần còn nhận, vốn đã xác nhận, mức góp tối thiểu, hạn', async ({ page, api }) => {
  await page.goto('/investor/batches')
  await expect(page.getByRole('heading', { name: 'Lô đang gọi vốn', level: 1 })).toBeVisible()

  const cards = page.getByRole('main').getByRole('link').filter({ hasText: 'Còn nhận' })
  await expect(cards).toHaveCount(2)
  const card = cards.filter({ hasText: fundingNew.title })
  await expect(card).toHaveAttribute('href', `/investor/batches/${NEW}`)
  await expect(card).toContainText(`Còn nhận ${vnd(90_000_000)}`)
  await expect(card).toContainText(`${NEW}, Cua gạch, HTX Phú Tân`)
  await expect(card).toContainText(`${vnd(55_000_000)} / ${vnd(120_000_000)}`)
  await expect(card).toContainText(`Góp từ ${vnd(2_000_000)}`)
  await expect(card).toContainText(`Hạn ${viDate(fundingNew.fundingDeadline!)}`)
  // Thanh vốn có đoạn xanh cho phần người khác đang giữ chỗ (trần 150 tr − đã góp 55 tr − còn nhận 90 tr).
  await expect(card.locator('.op-meter__held')).toHaveText(`Đang giữ chỗ ${vnd(5_000_000)}`)
  await expect(card.locator('.rd-bar__held')).toHaveCount(1)
  // Bản thân không giữ chỗ khoản nào thì không có dòng nhắc chuyển khoản.
  await expect(page.getByText(/Đang giữ chỗ .* ở Lô/)).toHaveCount(0)
  expect(api.calls.map((c) => `${c.method} ${c.path}`).sort()).toEqual(['GET /api/funding/batches', 'GET /api/me/contributions'])

  await card.click()
  await expect(page).toHaveURL(new RegExp(`/investor/batches/${NEW}$`))
  await expect(page.getByRole('heading', { name: fundingNew.title, level: 1 })).toBeVisible()
})

test('đang giữ chỗ ở một Lô thì đầu danh sách nhắc chuyển khoản', async ({ page, api }) => {
  const spot = reserved()
  api.get('/api/me/contributions', [...contributions, spot])
  await page.goto('/investor/batches')
  await expect(page.getByText(`Đang giữ chỗ ${vnd(10_000_000)} ở Lô "${fundingNew.title}" tới ${viDateTime(spot.expiresAt)}.`)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Tiếp tục góp vốn', exact: true })).toHaveAttribute('href', `/investor/contribute/${NEW}`)
})

test('nhắc đúng việc tiếp theo của khoản đang giữ: chưa ký, đã ký chưa trả, đã trả chờ người nuôi, quá hạn ký', async ({ page, api }) => {
  const due = daysFromNow(1)
  const cases: [Partial<ContributionResponse>, string, string][] = [
    [{}, 'Đang giữ chỗ', 'Tiếp tục góp vốn'],
    [{ investorSigned: true }, 'Đang giữ chỗ', 'Chuyển khoản'],
    [{ investorSigned: true, paid: true, operatorSignDueAt: due }, `Chờ người nuôi ký trước ${viDateTime(due)}.`, 'Xem khoản góp'],
    [{ investorSigned: true, paid: true, operatorSignDueAt: daysFromNow(-1), canWithdraw: true }, '. Hợp đồng chưa đủ chữ ký sau 24 giờ, bạn rút lại được và được hoàn đủ 100%.', 'Xem và rút lại'],
    [{ paid: true }, 'Đã nhận', 'Ký hợp đồng'],
  ]
  for (const [extra, text, link] of cases) {
    api.get('/api/me/contributions', [reserved(extra)])
    await page.goto('/investor/batches')
    const note = page.locator('.op-note').filter({ hasText: `ở Lô "${fundingNew.title}"` })
    await expect(note).toContainText(text)
    await expect(note.getByRole('link')).toHaveText(link)
    await expect(note.getByRole('link')).toHaveAttribute('href', `/investor/contribute/${NEW}`)
  }
})

test('chưa có Lô nào mở gọi vốn', async ({ page, api }) => {
  api.get('/api/funding/batches', [])
  await page.goto('/investor/batches')
  await expect(page.getByText('Chưa có Lô nào mở gọi vốn')).toBeVisible()
  await expect(page.getByText('Xem các Lô bạn đã góp ở mục Lô tôi đã góp.')).toBeVisible()
})

test('trang một Lô đang gọi vốn: số liệu gọi vốn, chi phí chuẩn, điều kiện của tôi và nút góp vốn', async ({ page, api }) => {
  await page.goto(`/investor/batches/${NEW}`)
  await expect(page.getByRole('heading', { name: fundingNew.title, level: 1 })).toBeVisible()
  await expect(page.getByText(`${NEW}, Cua gạch, HTX Phú Tân`)).toBeVisible()
  await expect(page.getByRole('main').getByText('Đang gọi vốn', { exact: true })).toBeVisible()

  const funding = panel(page, 'Gọi vốn')
  await expect(funding.getByText('6 nhà đầu tư đã góp')).toBeVisible()
  await expect(funding.getByText(`${vnd(55_000_000)} / ${vnd(120_000_000)}`)).toBeVisible()
  await expect(funding.locator('.op-meter__held')).toHaveText(`Đang giữ chỗ ${vnd(5_000_000)}`)
  await expect(fact(funding, 'Còn nhận')).toContainText(vnd(90_000_000))
  await expect(fact(funding, 'Góp tối thiểu')).toContainText(vnd(2_000_000))
  await expect(fact(funding, 'Hạn góp vốn').first()).toContainText(viDate(fundingNew.fundingDeadline!))
  // Lời giải thích nằm sau nút (i), bấm mới hiện.
  await expect(funding.getByText(/thì Lô huỷ và hoàn toàn bộ khoản đã góp/)).toHaveCount(0)
  await funding.getByRole('button', { name: 'Giải thích: Gọi vốn' }).click()
  await expect(funding.getByText('Tới hạn mà Lô không đạt điều kiện mở thì huỷ và hoàn toàn bộ khoản đã góp.')).toBeVisible()
  const details = more(funding, 'Chi tiết gọi vốn')
  await details.locator('summary').click()
  await expect(fact(details, 'Trần vốn')).toContainText(vnd(150_000_000))

  const costs = panel(page, 'Chi phí chuẩn')
  await expect(costs.getByText(vnd(100_000_000))).toBeVisible()
  await expect(costs.getByText('Mua cua nguồn')).toBeVisible()
  await expect(costs.getByText(vnd(70_000_000))).toBeVisible()
  await expect(costs.getByText('Thức ăn')).toBeVisible()
  await expect(costs.getByText('Nhân công')).toBeVisible()
  const info = more(costs, 'Thông tin Lô')
  await info.locator('summary').click()
  await expect(fact(info, 'Số cua dự kiến')).toContainText('500 con')
  await expect(fact(info, 'Lưu nuôi')).toContainText('30 ngày')
  await expect(fact(info, 'Bên cam kết thu mua')).toContainText('Công ty Hải sản Đất Mũi')
  await expect(fact(panel(page, 'Trước khi góp vốn'), 'Phí nền tảng')).toContainText('3% doanh thu')
  await expect(fact(panel(page, 'Trước khi góp vốn'), 'Trừ chi phí khi quyết toán')).toContainText('Theo chi phí chuẩn')

  // Bốn bước của tôi: đã xác minh và đã xác nhận rủi ro, còn giữ chỗ và ký hợp đồng.
  const steps = page.getByRole('complementary').getByRole('listitem')
  await expect(steps).toHaveText([/^✓Xác minh danh tính$/, /^✓Xác nhận công bố rủi ro$/, /^3Giữ chỗ và chuyển khoản$/, /^4Ký hợp đồngCó thể ký trong lúc chờ chuyển khoản$/])
  await expect(page.getByText('Bạn có thể mất toàn bộ số tiền đã góp.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Trang công khai của Lô' })).toHaveAttribute('href', `/batches/${NEW}`)
  expect(api.calls.map((c) => `${c.method} ${c.path}`).sort()).toEqual([
    `GET /api/batches/${NEW}`, `GET /api/batches/${NEW}/availability`, `GET /api/funding/batches/${NEW}`, 'GET /api/investor/portfolio',
  ])

  // Hợp đồng mẫu của Lô đọc được ngay ở đây, trước khi giữ chỗ.
  api.get(`/api/batches/${NEW}/contract-preview`, PDF)
  await page.getByRole('button', { name: 'Xem hợp đồng mẫu' }).click()
  await expect.poll(() => api.sent('GET', `/api/batches/${NEW}/contract-preview`).length).toBe(1)

  await page.getByRole('link', { name: 'Góp vốn vào Lô' }).click()
  await expect(page).toHaveURL(new RegExp(`/investor/contribute/${NEW}$`))
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeVisible()
})

test('đang giữ chỗ thì nút đổi thành tiếp tục chuyển khoản; chưa xác minh danh tính thì các bước bắt đầu từ xác minh', async ({ page, api }) => {
  const spot = reserved()
  const holding: FundingBatchResponse = { ...fundingNew, myActiveReservation: spot }
  api.get(`/api/funding/batches/${NEW}`, holding)
  await page.goto(`/investor/batches/${NEW}`)
  const aside = page.getByRole('complementary')
  await expect(aside.getByRole('listitem').nth(2)).toContainText(`Đang giữ ${vnd(10_000_000)}`)
  await expect(fact(aside, 'Hết hạn giữ chỗ')).toContainText(viDateTime(spot.expiresAt))
  await expect(aside.getByRole('link', { name: 'Tiếp tục chuyển khoản' })).toHaveAttribute('href', `/investor/contribute/${NEW}`)

  api.get(`/api/funding/batches/${OPEN}`, { ...fundingNew, batchCode: OPEN, me: { kycVerified: false, riskAcknowledged: false } })
  await page.goto(`/investor/batches/${OPEN}`)
  await expect(page.getByRole('complementary').getByRole('listitem')).toHaveText([/^1Xác minh danh tính$/, /^2Xác nhận công bố rủi ro$/, /^3Giữ chỗ/, /^4Ký hợp đồngCó thể ký trong lúc chờ chuyển khoản$/])
  await expect(page.getByRole('link', { name: 'Góp vốn vào Lô' })).toBeVisible()
})

test('Lô đã hết hạn góp vốn thì không còn nút góp; thiếu thông tin công khai của Lô thì trang vẫn dùng được', async ({ page, api }) => {
  api.get(`/api/funding/batches/${NEW}`, { ...fundingNew, isOpen: false })
  api.get(`/api/batches/${NEW}`, () => reply(404, { status: 404, detail: 'Không tìm thấy Lô.' }))
  await page.goto(`/investor/batches/${NEW}`)
  await expect(page.getByText('Lô đã hết hạn hoặc đã chốt vốn.')).toBeVisible()
  await expect(page.getByRole('link', { name: /Góp vốn vào Lô|Tiếp tục chuyển khoản/ })).toHaveCount(0)
  await expect(fact(panel(page, 'Gọi vốn'), 'Còn nhận')).toContainText(vnd(90_000_000))
  await expect(page.getByRole('heading', { name: 'Chi phí chuẩn' })).toHaveCount(0)
  await expect(page.getByRole('alert')).toHaveCount(0)
})

test('Lô không còn gọi vốn hoặc không tồn tại: hiện lỗi của máy chủ', async ({ page, api }) => {
  api.get('/api/funding/batches/P-2609-99', () => reply(404, { status: 404, detail: 'Lô này không mở gọi vốn.' }))
  api.get('/api/batches/P-2609-99', () => reply(404, { status: 404, detail: 'Không tìm thấy Lô.' }))
  await page.goto('/investor/batches/P-2609-99')
  await expect(page.getByRole('alert')).toContainText('Lô này không mở gọi vốn.')
  await expect(page.getByRole('link', { name: 'Góp vốn vào Lô' })).toHaveCount(0)
})

test('điều kiện mở Lô và điều khoản tiền nhìn thấy trước khi góp, kể cả không có bảng chi phí', async ({ page, api }) => {
  const { exploreNew } = await import('./support/investor')
  api.get(`/api/batches/${NEW}`, { ...exploreNew, costByCategory: [], preorderRatioPct: 24.5 })
  await page.goto(`/investor/batches/${NEW}`)

  const terms = panel(page, 'Trước khi góp vốn')
  await expect(fact(terms, 'Vốn tối thiểu để Lô chạy')).toContainText(vnd(80_000_000))
  await expect(fact(terms, 'Đã được bao tiêu')).toContainText('24,5%')
  await expect(fact(terms, 'Phí nền tảng')).toContainText('3% doanh thu')
  await expect(fact(terms, 'Trừ chi phí khi quyết toán')).toContainText('Theo chi phí chuẩn')
  await expect(terms).toContainText('Bao tiêu là tuỳ chọn, không bắt buộc.')
  expect(api.writes()).toEqual([])
})

test('trang Lô: đã góp vốn mới có nút đặt bao tiêu, chưa góp thì nói góp xong mới đặt được; Lô không nhận thì nói lý do', async ({ page, api }) => {
  await signIn(page, userOf('Investor', { roles: ['Customer', 'Investor'] }))
  api.get(`/api/batches/${NEW}/availability`, { ...availabilityP, batchCode: NEW })
  await page.goto(`/investor/batches/${NEW}`)
  const buy = panel(page, 'Bao tiêu cua của Lô')
  await expect(fact(buy, 'Tiền cọc')).toContainText(`${availabilityP.depositRatePct}%`)
  await expect(buy).toContainText('Góp vốn vào Lô xong, bạn được đặt mua trước cua của Lô này.')
  await expect(buy.getByRole('link', { name: 'Đặt bao tiêu' })).toHaveCount(0)

  const { portfolioItems, portfolioPage } = await import('./support/investor')
  api.get('/api/investor/portfolio', portfolioPage([{ ...portfolioItems[1], confirmedAmount: 5_000_000, batch: { ...portfolioItems[1].batch, code: NEW } }]))
  await page.reload()
  await expect(buy.getByRole('link', { name: 'Đặt bao tiêu' })).toHaveAttribute('href', `/investor/offtake/${NEW}`)

  api.get(`/api/batches/${NEW}/availability`, { ...availabilityP, batchCode: NEW, acceptingPreorders: false })
  await page.reload()
  await expect(buy.getByText('Lô này hiện không nhận bao tiêu.')).toBeVisible()
  await expect(buy.getByRole('link', { name: 'Đặt bao tiêu' })).toHaveCount(0)
})

test('Lô mới: chi tiết Lô nói ký hợp đồng trước rồi mới chuyển khoản', async ({ page, api }) => {
  api.get(`/api/funding/batches/${NEW}`, { ...fundingNew, signFirst: true, myActiveReservation: reserved() })
  await page.goto(`/investor/batches/${NEW}`)
  await expect(page.getByText('Sau khi bạn ký hợp đồng')).toBeVisible()
  await expect(page.getByText('Có thể ký trong lúc chờ chuyển khoản')).toHaveCount(0)
  await expect(page.getByRole('link', { name: 'Tiếp tục ký hợp đồng' })).toBeVisible()
})
