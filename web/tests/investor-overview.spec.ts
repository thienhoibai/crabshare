/* /investor — Tổng quan của nhà đầu tư: ba số tiền thật trên các Lô đã chốt vốn, việc cần làm, các Lô đã góp. */
import type { ContributionResponse, SettlementSummary } from '../src/shared/api/api.gen'
import { daysFromNow, expect, reply, signIn, test, vnd } from './support/app'
import {
  DONE, NEW, OPEN, RUN, contractToSign, contributions, fundingNew, kycUnverified, mockInvestor, panel, portfolioPage, reserved, running, settlementPaid, viDateTime,
} from './support/investor'
import { withGroup, type ContractRow } from './support/lists'

test.beforeEach(async ({ page, api }) => {
  mockInvestor(api)
  await signIn(page, 'Investor')
})

test('tổng quan cộng ba số tiền của các Lô đã chốt vốn và liệt kê Lô đã góp', async ({ page, api }) => {
  await page.goto('/investor')
  await expect(page.getByRole('heading', { name: 'Chào Lê Minh Khôi', level: 1 })).toBeVisible()

  // Đã góp 30 + 20 triệu ở hai Lô đã chốt vốn; 10 triệu ở Lô còn gọi vốn chỉ ghi là chờ chốt.
  await expect(page.getByText('50.000.000đ')).toBeVisible()
  await expect(page.getByText('Vốn góp ở Lô đã chốt', { exact: true })).toBeVisible()
  await expect(page.getByText('2 Lô đã chốt vốn', { exact: true })).toBeVisible()
  await expect(page.getByText(`Thêm ${vnd(10_000_000)} đã xác nhận, chờ chốt vốn.`)).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'Đã giải ngân theo mốc' })).toContainText(vnd(32_000_000))
  await expect(page.getByRole('listitem').filter({ hasText: 'Còn giữ' })).toContainText(vnd(18_000_000))

  const lots = panel(page, 'Lô tôi đã góp')
  await expect(lots.getByRole('link', { name: 'Xem tất cả' })).toHaveAttribute('href', '/investor/portfolio')
  const row = lots.getByRole('link', { name: /Cua gạch Năm Căn tháng 11/ })
  await expect(row).toHaveAttribute('href', `/investor/portfolio/${RUN}`)
  await expect(row).toContainText('Đang lưu nuôi')
  await expect(row).toContainText('1 cảnh báo')
  await expect(row).toContainText(vnd(30_000_000))
  await expect(row).toContainText('15% vốn của Lô')
  await expect(lots.getByRole('link', { name: /Cua thịt Ngọc Hiển tháng 12/ })).toContainText('16,67% vốn của Lô')
  await expect(lots.getByRole('link', { name: /Cua gạch Đầm Dơi tháng 9/ })).toContainText('Đã đóng')

  // Ba số tiền và biểu quyết chỉ hỏi cho Lô đã chốt vốn; trang chỉ đọc, không ghi.
  expect(api.sent('GET', '/api/investor/portfolio').map((c) => c.query)).toEqual([{ pageSize: '100' }])
  expect(api.sent('GET', /\/money-summary$/).map((c) => c.path).sort()).toEqual([`/api/batches/${DONE}/money-summary`, `/api/batches/${RUN}/money-summary`])
  expect(api.sent('GET', /\/decisions$/).map((c) => c.path).sort()).toEqual([`/api/batches/${DONE}/decisions`, `/api/batches/${RUN}/decisions`])
  expect(api.writes()).toEqual([])
  expect(api.calls.every((c) => c.auth === 'Bearer test-token')).toBe(true)

  await row.click()
  await expect(page).toHaveURL(new RegExp(`/investor/portfolio/${RUN}$`))
  await expect(page.getByRole('heading', { name: running.batch.title, level: 1 })).toBeVisible()
})

test('việc cần làm gom đủ: xác minh, khoản đang giữ chỗ, hợp đồng chờ ký, biểu quyết, bảng quyết toán đang lấy góp ý', async ({ page, api }) => {
  // Khoản giữ chỗ đã quá hạn không còn là việc cần làm.
  const reservation = reserved()
  const lapsed: ContributionResponse = reserved({ contributionId: 906, batchCode: OPEN, expiresAt: daysFromNow(-1) })
  const proposed: SettlementSummary = { ...settlementPaid, settlementId: 32, batchCode: RUN, batchTitle: running.batch.title, status: 'Proposed', myNetPayout: 31_200_000, feedbackDeadline: daysFromNow(5), feedbackOpen: true }
  api.get('/api/me/kyc', kycUnverified)
  api.get('/api/me/contributions', [...contributions, reservation, lapsed])
  api.get('/api/me/settlements', [settlementPaid, proposed])
  await page.goto('/investor')

  const todo = panel(page, 'Việc cần làm').getByRole('link')
  await expect(todo).toHaveText([
    /Xác minh danh tính.*Cần có trước khi góp vốn/,
    new RegExp(`Tiếp tục góp vốn Lô ${fundingNew.title}`),
    /Biểu quyết: Thanh lý sớm/,
    new RegExp(`Xem bảng quyết toán Lô ${RUN}`),
    /Ký hợp đồng HD-2611-0731/,
  ])
  await expect(todo.nth(0)).toHaveAttribute('href', '/investor/profile')
  await expect(todo.nth(1)).toHaveAttribute('href', `/investor/contribute/${NEW}`)
  await expect(todo.nth(1)).toContainText(`${vnd(10_000_000)}, giữ chỗ tới ${viDateTime(reservation.expiresAt)}`)
  await expect(todo.nth(2)).toHaveAttribute('href', `/investor/portfolio/${RUN}?tab=decisions`)
  await expect(todo.nth(2)).toContainText(`Lô ${RUN}, hạn `)
  await expect(todo.nth(3)).toHaveAttribute('href', '/investor/settlements/32')
  await expect(todo.nth(3)).toContainText(`Góp ý tới ${viDateTime(proposed.feedbackDeadline!)}`)
  await expect(todo.nth(4)).toHaveAttribute('href', '/investor/contracts?id=731')
  await expect(todo.nth(4)).toContainText(`Lô ${OPEN}, ${vnd(10_000_000)}`)

  // Bấm việc đầu tiên: người chưa xác minh vào thẳng mục xác minh danh tính của hồ sơ.
  await todo.nth(0).click()
  await expect(page).toHaveURL(/\/investor\/profile$/)
  await expect(page.getByRole('tab', { name: 'Xác minh danh tính' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('button', { name: 'Gửi xác minh' })).toBeDisabled()
})

test('việc của khoản đang giữ ở Lô mới theo nhóm máy chủ trả cho hợp đồng', async ({ page, api }) => {
  api.get(`/api/batches/${RUN}/decisions`, [])
  const draft: ContractRow = { ...contractToSign, batchCode: NEW, status: 'Draft', contributionStatus: 'Reserved' }
  const signed: ContractRow = { ...draft, status: 'InvestorSigned', nextSigner: 'Operator', awaitingPayment: true }
  const scan = { signingMethod: 'OfflineUpload', nextSigner: null, awaitingPayment: false, group: 'AwaitingOther' }
  const cases: [string, Partial<ContributionResponse>, ContractRow, RegExp[]][] = [
    ['chưa ký', {}, draft, [new RegExp(`Ký hợp đồng rồi chuyển khoản, Lô ${fundingNew.title}`)]],
    ['đã ký, chưa trả', { investorSigned: true }, signed, [new RegExp(`Chuyển khoản cho Lô ${fundingNew.title}`)]],
    ['tên đã mở đầu bằng "Lô" thì không lặp chữ', { investorSigned: true, batchTitle: 'Lô gạch Cà Mau' }, signed, [/Chuyển khoản cho Lô gạch Cà Mau/]],
    ['bản quét chờ Admin', {}, { ...draft, ...scan }, [new RegExp(`Tiếp tục góp vốn Lô ${fundingNew.title}`)]],
    ['đã ký số rồi có bản quét', { investorSigned: true }, { ...signed, ...scan }, [new RegExp(`Tiếp tục góp vốn Lô ${fundingNew.title}`)]],
    ['hết giờ giữ chỗ, job chưa chạy', { expiresAt: daysFromNow(-1) }, { ...draft, group: 'AwaitingOther' }, []],
    ['quá hạn người nuôi ký', { investorSigned: true, paid: true, operatorSignDueAt: daysFromNow(-1), canWithdraw: true }, { ...signed, awaitingPayment: false },
      [new RegExp(`Hợp đồng chưa đủ chữ ký sau 24 giờ, Lô ${fundingNew.title}`)]],
    ['bản quét bị trả lại sau khi đã trả', { paid: true, operatorSignDueAt: daysFromNow(1) }, draft, [new RegExp(`Ký hợp đồng ${draft.contractNo}`)]],
  ]
  for (const [name, held, contract, titles] of cases) {
    api.get('/api/me/contributions', [reserved(held)])
    api.get('/api/me/contracts', [withGroup(contract, 'Investor')])
    await page.goto('/investor')
    const queue = panel(page, 'Việc cần làm')
    await expect(queue.getByText('Đang kiểm tra việc cần làm…')).toHaveCount(0)
    await expect(queue.getByText(`${titles.length} việc đã ghi nhận`), name).toBeVisible()
    await expect(queue.getByRole('link'), name).toHaveText(titles)
  }
})

test('đã xác minh và không còn gì chờ thì ghi rõ không có việc', async ({ page, api }) => {
  api.get('/api/me/contracts', [])
  api.get(`/api/batches/${RUN}/decisions`, [])
  await page.goto('/investor')
  await expect(panel(page, 'Việc cần làm').getByText('Không có việc nào đang chờ.')).toBeVisible()
  await expect(panel(page, 'Việc cần làm').getByRole('link')).toHaveCount(0)
})

test('chưa góp Lô nào thì số tiền là 0 và có lối sang Lô đang gọi vốn', async ({ page, api }) => {
  api.get('/api/investor/portfolio', portfolioPage([]))
  api.get('/api/me/contracts', [])
  api.get('/api/me/contributions', [])
  api.get('/api/me/settlements', [])
  await page.goto('/investor')

  await expect(page.getByText('Bạn chưa góp vốn vào Lô nào')).toBeVisible()
  await expect(page.getByText('0 Lô đã chốt vốn', { exact: true })).toBeVisible()
  await expect(page.getByText('0đ', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Lô tôi đã góp' })).toHaveCount(0)
  expect(api.sent('GET', /^\/api\/batches\/(?!names$)/)).toEqual([])

  await page.getByRole('main').getByRole('link', { name: 'Lô đang gọi vốn' }).click()
  await expect(page).toHaveURL(/\/investor\/batches$/)
  await expect(page.getByRole('heading', { name: 'Lô đang gọi vốn', level: 1 })).toBeVisible()
})

test('một Lô không lấy được số tiền thì báo rõ và không cộng số của Lô đó', async ({ page, api }) => {
  api.get(`/api/batches/${DONE}/money-summary`, () => reply(500, { status: 500, detail: 'Máy chủ đang bận.' }))
  await page.goto('/investor')
  await expect(page.getByText('Chưa lấy được số tiền của 1 Lô.')).toBeVisible()
  await expect(page.getByText('Vốn góp đã tải được', { exact: true })).toBeVisible()
  await expect(page.getByText('30.000.000đ')).toBeVisible()
  await expect(page.getByText(/^1 Lô đã chốt vốn/)).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'Đã giải ngân theo mốc' })).toContainText(vnd(12_000_000))
})

test('không tải được danh mục thì hiện lỗi của máy chủ và nút thử lại', async ({ page, api }) => {
  let down = true
  api.get('/api/investor/portfolio', () => (down ? reply(503, { status: 503, detail: 'Chưa tải được danh mục.' }) : portfolioPage()))
  await page.goto('/investor')

  const error = page.getByRole('alert')
  await expect(error).toContainText('Không tải được dữ liệu')
  await expect(error).toContainText('Chưa tải được danh mục.')
  await expect(page.getByText('Tôi đã góp', { exact: true })).toHaveCount(0)

  down = false
  await error.getByRole('button', { name: 'Thử lại' }).click()
  await expect(page.getByText('50.000.000đ')).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})
