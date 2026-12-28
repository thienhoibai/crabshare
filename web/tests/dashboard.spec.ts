/* Hai trang tổng quan: "Hôm nay làm gì" của người nuôi (/operator) và bảng điều khiển của Quản trị (/admin).
   Tổng quan người nuôi hiển thị số đo nước ghi tay từ nhật ký lô. */
import { readFile } from 'node:fs/promises'
import type {
  AdminDashboardResponse, AdminSettlementSummary, ContractResponse, ContractSummary, OperatorDashboardResponse, PagedResultOfAdminKycResponse, PagedResultOfAdminOperatorResponse,
  PagedResultOfPartySummaryResponse,
} from '../src/shared/api/api.gen'
import { TOKEN, dateFromNow, daysFromNow, expect, file, paged, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import { CODE, alerts, batch, batchRaising, dashboard, fact, farm, mockOperator, more, noDevReload, panel, vnDay } from './support/operator'
import { LEGAL_NOTICE, PDF } from './support/investor'
import { requestedTranche, requestedTranche2 } from './support/admin'
import { claimListReply, contractListReply, settlementListReply, trancheListReply, withGroup } from './support/lists'

const fitsPhone = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)

test.beforeEach(async ({ page }) => {
  await noDevReload(page)
})

test.describe('tổng quan của người nuôi', () => {
  test.beforeEach(async ({ page, api }) => {
    mockOperator(api)
    await signIn(page, 'OperatorMember')
  })

  test('cảnh báo khẩn có một chỗ phản hồi, số đo ghi tay nằm trong lô', async ({ page, api }) => {
    api.get('/api/operators/me/alerts', [{ ...alerts[0], severity: 'Critical' }])
    api.get(`/api/batches/${batchRaising.batchCode}/production-logs`, paged([
      { logDate: dateFromNow(-1), waterTempC: 28, ph: 8.1, salinityPpt: 19, source: 'Manual' },
    ], 7))
    api.get(`/api/batches/${batchRaising.batchCode}/holding`, {
      stockedAt: daysFromNow(-4), expectedEndDate: dateFromNow(16), actualEndAt: null,
      received: 400, dead: 20, restocked: 0,
    })
    await page.goto('/operator')
    await expect(page.getByRole('heading', { name: `Chào ${farm.legalName}`, level: 1 })).toBeVisible()
    await expect(page.getByText(alerts[0].message)).toHaveCount(1)
    await expect(panel(page, 'Cần xử lý').getByRole('button', { name: 'Phản hồi' })).toBeVisible()
    await expect(page.locator('.o2-count')).toHaveCount(0)
    await page.getByRole('button', { name: 'Ghi ngay' }).click()
    await expect(page.getByRole('heading', { name: 'Nhật ký hôm nay' })).toBeVisible()
    await page.getByRole('button', { name: 'Đóng', exact: true }).last().click()
    await expect(panel(page, 'Cần xử lý').getByRole('link', { name: /Giải trình/ })).toHaveAttribute('href', '/operator/evidence')
    await expect(page.getByRole('link', { name: 'Xem phiếu' })).toHaveAttribute('href', `/operator/batches/${batchRaising.batchCode}/sourcing`)
    await expect(page.getByRole('link', { name: 'Xin giải ngân' })).toHaveAttribute('href', '/operator/disbursements')
    await expect(page.getByText('19‰ · pH 8,1 · 28 °C')).toBeVisible()
    await expect(page.getByRole('list', { name: 'Nhật ký 7 ngày gần nhất' }).getByRole('listitem')).toHaveCount(7)
    await expect(page.getByRole('heading', { name: 'Chỉ số nước', exact: true })).toHaveCount(0)
    await expect(page.getByRole('progressbar')).toBeVisible()
    await expect(page.getByText('20 con', { exact: true })).toBeVisible()

    await page.getByRole('button', { name: 'Phản hồi' }).click()
    await expect(page.getByRole('textbox', { name: 'Đã xử lý thế nào' })).toBeVisible()
    expect(api.sent('GET', '/api/operators/me/evidence').map((c) => c.query)).toEqual([{ status: 'Flagged', pageSize: '50' }])
    expect(api.calls.every((c) => c.auth === `Bearer ${TOKEN}`)).toBe(true)
    expect(api.writes()).toEqual([])
  })

  test('hàng cần xử lý dùng giao diện chung và vừa mobile', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 })
    await page.emulateMedia({ colorScheme: 'dark' })
    await page.goto('/operator')
    const tasks = panel(page, 'Cần xử lý')
    await expect(tasks.getByText(alerts[0].message)).toBeVisible()
    await expect(tasks.getByRole('button', { name: 'Phản hồi', exact: true })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Cảnh báo khẩn' })).toHaveCount(0)
    await expect(page.locator('.o2-shell')).toHaveClass(/rd--light/)
    expect(await fitsPhone(page)).toBe(true)
  })

  test('hộ nuôi mới chưa có Lô: không có việc chờ, gợi ý tạo Lô đầu tiên, vừa màn hình điện thoại', async ({ page, api }) => {
    const empty: OperatorDashboardResponse = { ...dashboard, batches: [], aliveCount: 0, openAlerts: 0, pendingCaptureRequests: 0, logsDueToday: 0, environmentByDay: [] }
    api.get('/api/operators/me/dashboard', empty)
    api.get('/api/operators/me/batches', paged([], 100))
    api.get('/api/operators/me/alerts', [])
    api.get('/api/operators/me/evidence', paged([], 50))
    api.get('/api/operator/tranches', [])
    api.get('/api/operator/contracts', [])
    await page.setViewportSize({ width: 390, height: 844 })
    await page.goto('/operator')
    await expect(page.getByText('Chưa có lô nào đang chạy')).toBeVisible()
    await expect(page.getByRole('link', { name: 'Tạo lô đầu tiên' })).toHaveAttribute('href', '/operator/batches/new')
    await expect(page.getByText('Không có việc đang chờ.')).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Chỉ số nước', exact: true })).toHaveCount(0)
    expect(await fitsPhone(page)).toBe(true)
  })

  test('hồ sơ hộ nuôi chưa được duyệt: nhắc xem hồ sơ, vẫn hiện các Lô', async ({ page, api }) => {
    api.get('/api/operators/me/dashboard', () => reply(403, { status: 403, detail: 'Hồ sơ hộ nuôi chưa được duyệt.' }))
    await page.goto('/operator')
    await expect(page.getByRole('heading', { name: 'Tổng quan hộ nuôi', level: 1 })).toBeVisible()
    await expect(page.getByText('Hồ sơ hộ nuôi chưa được duyệt.')).toBeVisible()
    await expect(page.getByRole('link', { name: 'Xem hồ sơ' })).toHaveAttribute('href', '/operator/register')
    await expect(panel(page, 'Lô đang chạy').getByRole('link').filter({ hasText: batch.title })).toBeVisible()
  })

  test('không tải được danh sách Lô thì báo lỗi của máy chủ và thử lại được', async ({ page, api }) => {
    let failing = true
    api.get('/api/operators/me/batches', (call) => (failing
      ? reply(503, { status: 503, detail: 'Không kết nối được báo cáo trại.' })
      : { items: [batch], page: 1, pageSize: Number(call.query.pageSize), total: 1 }))
    await page.goto('/operator')
    const error = page.getByRole('alert').filter({ hasText: 'Không tải được dữ liệu' })
    await expect(error).toContainText('Không kết nối được báo cáo trại.')
    failing = false
    await error.getByRole('button', { name: 'Thử lại' }).click()
    await expect(panel(page, 'Lô đang chạy').getByRole('link').filter({ hasText: batch.title })).toBeVisible()
  })

  test('nhà đầu tư ký hợp đồng trước: trang chủ báo tên và chỉ còn chữ ký của tôi; ký xong là đủ chữ ký', async ({ page, api }) => {
    const summary = (id: number, status: string, investorName: string, amount: number, fullySignedAt: string | null = null): ContractSummary => withGroup({
      contractId: id, contractNo: `HD20261206-0000${id}`, status, signingMethod: 'DigitalSignature', batchCode: CODE, batchTitle: batch.title,
      investorName, amount, contributionStatus: status === 'FullySigned' ? 'Confirmed' : 'Reserved',
      nextSigner: status === 'InvestorSigned' ? 'Operator' : status === 'OperatorSigned' ? 'Investor' : null, createdAt: daysFromNow(-1), fullySignedAt, awaitingPayment: false,
    }, 'Operator')
    const investorSignedAt = daysFromNow(0)
    const detail = (status: 'InvestorSigned' | 'FullySigned'): ContractResponse => ({
      contractId: 41, contractNo: 'HD20261206-000041', status, signingMethod: 'DigitalSignature', batchCode: CODE, batchTitle: batch.title,
      operatorName: farm.legalName, investorName: 'Lê Minh Khôi', contributionId: 941, amount: 10_000_000, contributionStatus: status === 'FullySigned' ? 'Confirmed' : 'Reserved',
      templateVersion: 'CT-2026-03', draftHash: 'a1'.repeat(32), currentHash: status === 'FullySigned' ? 'c3'.repeat(32) : 'b2'.repeat(32),
      finalHash: status === 'FullySigned' ? 'c3'.repeat(32) : null, fullySignedAt: status === 'FullySigned' ? daysFromNow(0) : null, createdAt: daysFromNow(-1),
      signatures: [
        ...(status === 'FullySigned' ? [{ role: 'Operator', order: 1, signerName: 'Nguyễn Văn Năm', signedAt: daysFromNow(0), signedHash: 'c3'.repeat(32), providerReference: 'SIM-CA-Operator-1' }] : []),
        { role: 'Investor', order: 2, signerName: 'Lê Minh Khôi', signedAt: investorSignedAt, signedHash: 'b2'.repeat(32), providerReference: 'SIM-CA-Investor-1' },
      ],
      nextSigner: status === 'InvestorSigned' ? 'Operator' : null, canSign: status === 'InvestorSigned', awaitingPayment: false, operatorSignDueAt: null, canWithdraw: false, legalNotice: LEGAL_NOTICE,
    })
    let current = detail('InvestorSigned')
    api.get('/api/operator/contracts', () => [
      summary(41, current.status, 'Lê Minh Khôi', 10_000_000),
      summary(42, 'Draft', 'Trần Thị Mai', 5_000_000),
      summary(40, 'FullySigned', 'Phạm Quốc Bảo', 20_000_000, daysFromNow(-1)),
    ])
    api.get('/api/contracts/41', () => current)
    api.get('/api/contracts/41/file', PDF)
    api.post('/api/contracts/41/sign', () => (current = detail('FullySigned')))

    await page.goto('/operator')
    const contracts = panel(page, 'Hợp đồng góp vốn')
    await expect(contracts.getByText('Nhà đầu tư Lê Minh Khôi đã ký hợp đồng', { exact: true })).toBeVisible()
    await expect(contracts.getByText(`Góp ${vnd(10_000_000)} cho Lô ${batch.title}. Chỉ còn chữ ký của bạn.`)).toBeVisible()
    await expect(contracts.getByText('1 hợp đồng mới chờ ký', { exact: true })).toBeVisible()
    await expect(contracts.getByText('Nhà đầu tư Phạm Quốc Bảo đã ký hợp đồng góp vốn', { exact: true })).toBeVisible()
    await expect(page.getByText(/2 hợp đồng chờ ký/)).toBeVisible()
    await expect(contracts.getByRole('link', { name: 'Ký ngay' })).toHaveAttribute('href', '/operator/contract?id=41')

    // Mở hợp đồng: thấy tên nhà đầu tư đã ký, bấm ký là đủ chữ ký hai Bên.
    await contracts.getByRole('link', { name: 'Ký ngay' }).click()
    await expect(page.getByText(/Nhà đầu tư Lê Minh Khôi đã ký lúc .*Chỉ còn chữ ký của bạn\./)).toBeVisible()
    await page.getByRole('button', { name: 'Ký số hợp đồng' }).click()
    const dialog = page.getByRole('dialog', { name: 'Ký số hợp đồng' })
    await expect(dialog.getByText('Nhà đầu tư đã ký. Bạn ký là hợp đồng đủ chữ ký hai Bên. Đã ký thì không rút lại được.')).toBeVisible()
    await dialog.getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã ký hợp đồng. Hợp đồng đủ chữ ký hai Bên.' })).toBeVisible()
    await expect(page.getByText(`Nhà đầu tư Lê Minh Khôi đã ký hợp đồng góp ${vnd(10_000_000)}. Hợp đồng đủ chữ ký hai Bên.`)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Ký số hợp đồng' })).toHaveCount(0)
    expect(api.writes()).toEqual(['POST /api/contracts/41/sign'])
  })

  test('Lô mới: chưa tới lượt người nuôi ký thì không đếm là việc của tôi, danh sách ghi đang chờ gì ở nhà đầu tư', async ({ page, api }) => {
    const row = (id: number, status: string, investorName: string, awaitingPayment: boolean): ContractSummary => withGroup({
      contractId: id, contractNo: `HD20261206-0000${id}`, status, signingMethod: 'DigitalSignature', batchCode: CODE, batchTitle: batch.title,
      investorName, amount: 10_000_000, contributionStatus: 'Reserved', nextSigner: status === 'Draft' ? 'Investor' : 'Operator',
      awaitingPayment, createdAt: daysFromNow(-1), fullySignedAt: null,
    }, 'Operator')
    const rows = [row(51, 'Draft', 'Trần Thị Mai', false), row(52, 'InvestorSigned', 'Lê Minh Khôi', true)]
    // Hết giờ giữ chỗ, và bản quét đang chờ Admin: máy chủ xếp ở nhóm chờ bên kia nên trang chủ cũng không tính là việc của tôi.
    api.get('/api/operator/contracts', [
      ...rows, { ...rows[1], contractId: 53, awaitingPayment: false }, { ...rows[1], contractId: 54, awaitingPayment: false, signingMethod: 'OfflineUpload', nextSigner: null },
    ])
    api.get('/api/operator/contracts/paged', contractListReply(rows, 'Operator'))
    api.get('/api/contracts/52', {
      ...rows[1], operatorName: farm.legalName, contributionId: 952, templateVersion: 'CT-2026-07', draftHash: 'a1'.repeat(32),
      currentHash: 'b2'.repeat(32), finalHash: null, canSign: false, legalNotice: LEGAL_NOTICE,
      signatures: [{ role: 'Investor', order: 2, signerName: 'Lê Minh Khôi', signedAt: daysFromNow(0), signedHash: 'b2'.repeat(32), providerReference: 'SIM-CA-Investor-2' }],
    } satisfies ContractResponse & ContractSummary)
    api.get('/api/contracts/52/file', PDF)

    await page.goto('/operator')
    await expect(page.getByRole('heading', { name: `Chào ${farm.legalName}`, level: 1 })).toBeVisible()
    await expect(panel(page, 'Cần xử lý')).toBeVisible()
    await expect(page.getByText(/hợp đồng (mới )?chờ ký/)).toHaveCount(0)
    await expect(page.getByRole('link', { name: 'Ký ngay' })).toHaveCount(0)

    await page.goto('/operator/contract')
    await expect(page.getByRole('tab', { name: /^Chờ tôi ký/ })).toHaveText('Chờ tôi ký')
    await expect(page.getByRole('tab', { name: /Chờ nhà đầu tư\s*2/ })).toBeVisible()
    await expect(page.getByRole('row').filter({ hasText: 'Trần Thị Mai' })).toContainText('Chờ nhà đầu tư ký')
    const awaiting = page.getByRole('row').filter({ hasText: 'Lê Minh Khôi' })
    await expect(awaiting).toContainText('Chờ nhà đầu tư chuyển tiền')
    await expect(awaiting).not.toContainText('chờ bạn ký')
    await page.getByRole('tab', { name: /Chờ nhà đầu tư/ }).click()
    await expect(page.getByRole('row').filter({ hasText: 'HD20261206' })).toHaveCount(2)
    await awaiting.getByRole('button', { name: 'Xem' }).click()
    await expect(page.getByText('Nhà đầu tư chưa chuyển tiền. Bạn ký được khi tiền đã về.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Ký số hợp đồng' })).toHaveCount(0)
    await expect(page.getByText('Chủ hộ nuôi mới ký được.')).toHaveCount(0)
  })
})

test.describe('bảng điều khiển của Quản trị', () => {
  const adminDash: AdminDashboardResponse = {
    from: dateFromNow(-29), to: dateFromNow(0), asOf: daysFromNow(0), confirmedCapital: 25_000_001, confirmedContributions: 2, totalUsers: 17,
    capitalByDay: [{ date: dateFromNow(-1), amount: 25_000_001, count: 2 }, { date: dateFromNow(0), amount: 0, count: 0 }],
    batchesByStatus: [{ status: 'InProduction', count: 2 }, { status: 'PendingApproval', count: 3 }],
    escalatedAlerts: 1,
    latestEscalatedAlerts: [{ id: 73, batchCode: CODE, farmName: farm.legalName, severity: 'High', message: 'Cần phản hồi chất lượng nước', raisedAt: daysFromNow(-1) }],
    ordersByStatus: [{ status: 'Completed', count: 4 }], completedOrderRevenue: 10_000_001,
    payoutsByStatus: [{ status: 'Succeeded', count: 1, amount: 20_000_001 }, { status: 'Created', count: 1, amount: 999 }], succeededPayoutAmount: 20_000_001,
  }
  const settlement = (batchStatus: string, status: string): AdminSettlementSummary => ({
    batchCode: CODE, batchTitle: batch.title, operatorName: farm.legalName, batchStatus, settlementId: 5, status, revisionNo: 1, actualRevenue: 210_000_000,
    revenuePool: 190_000_000, feedbackDeadline: daysFromNow(3), openFeedback: 0, updatedAt: daysFromNow(-1),
  })
  const count = (total: number) => ({ items: [], page: 1, pageSize: 1, total })

  /** Các hàng việc của Quản trị: 2 mốc giải ngân, 1 quyết toán chưa xong, 4 hồ sơ hộ nuôi; ba hàng còn lại trống. */
  function mockAdminDashboard(api: Api, dash: AdminDashboardResponse = adminDash) {
    const parties: PagedResultOfPartySummaryResponse = count(0)
    const farms: PagedResultOfAdminOperatorResponse = count(4)
    const kyc: PagedResultOfAdminKycResponse = count(0)
    api.get('/api/admin/dashboard', dash)
    api.get('/api/admin/parties', parties)
    api.get('/api/admin/operators', farms)
    api.get('/api/admin/kyc-checks', kyc)
    api.get('/api/admin/tranches', trancheListReply([requestedTranche, requestedTranche2]))
    api.get('/api/admin/settlements', settlementListReply([settlement('Settling', 'Proposed'), settlement('Closed', 'PaidOut')]))
    api.get('/api/admin/claims', claimListReply([]))
    api.get('/api/admin/shipment-returns', [])
    api.get('/api/admin/tranche-cancellations', [])
    api.get('/api/admin/crab-returns', [])
  }

  test.beforeEach(async ({ page }) => {
    await signIn(page, 'PlatformAdmin')
  })

  test('việc đang chờ dẫn tới đúng hàng việc; tiền là số nguyên đồng do API trả về', async ({ page, api }) => {
    mockAdminDashboard(api)
    await page.goto('/admin')
    await expect(page.getByRole('heading', { name: 'Bảng điều khiển', level: 1 })).toBeVisible()

    const actions = page.getByRole('region', { name: 'Hàng việc cần duyệt' })
    const card = (title: string) => actions.getByRole('link').filter({ hasText: title })
    await expect(card('Duyệt hộ nuôi')).toContainText('4 hồ sơ đăng ký trại chờ thẩm định')
    await expect(card('Duyệt hộ nuôi')).toHaveAttribute('href', '/admin/operators')
    await expect(card('Duyệt Lô thương mại')).toContainText('3 Lô chờ duyệt')
    await expect(card('Duyệt Lô thương mại')).toHaveAttribute('href', '/admin/batches?status=PendingApproval')
    await expect(card('Giải ngân & Quyết toán')).toContainText('2 mốc giải ngân · 1 quyết toán')
    await expect(card('Giải ngân & Quyết toán')).toHaveAttribute('href', '/admin/tranches')
    await expect(card('Cảnh báo & Khiếu nại')).toContainText('1 cảnh báo chuyển cấp · 0 khiếu nại')
    await expect(card('Cảnh báo & Khiếu nại')).toHaveAttribute('href', '/admin/alerts')

    const kpis = page.getByRole('region', { name: 'Chỉ số tổng quan 30 ngày' })
    await expect(kpis.locator('.admin-kpi').filter({ hasText: 'Lô trên nền tảng' })).toContainText('5')
    await expect(kpis.locator('.admin-kpi').filter({ hasText: `Vốn góp xác nhận (${vnDay(adminDash.from)} – ${vnDay(adminDash.to)})` })).toContainText(vnd(25_000_001))
    await expect(kpis).toContainText('2 khoản góp')
    await expect(kpis.locator('.admin-kpi').filter({ hasText: 'Doanh thu đơn hoàn tất' })).toContainText(vnd(10_000_001))
    await expect(kpis.locator('.admin-kpi').filter({ hasText: 'Đã chi trả nhà đầu tư' })).toContainText(vnd(20_000_001))
    await expect(page.getByRole('heading', { name: 'Cảnh báo mới nhất', level: 2 })).toBeVisible()
    await expect(page.getByText('Cần phản hồi chất lượng nước')).toBeVisible()

    expect(api.sent('GET', '/api/admin/dashboard').map((c) => ({ ...c.query, auth: c.auth }))).toEqual([{ from: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/), to: expect.stringMatching(/^\d{4}-\d{2}-\d{2}$/), auth: `Bearer ${TOKEN}` }])
    expect(api.sent('GET', '/api/admin/claims').map((c) => c.query)).toEqual([{ status: 'Escalated', pageSize: '1' }])
    expect(api.sent('GET', '/api/admin/operators').map((c) => c.query)).toEqual([{ status: 'Submitted', pageSize: '1' }])
    expect(api.writes()).toEqual([])
  })

  test('số liệu theo kỳ: đổi kỳ thì hỏi lại máy chủ, xem bảng và tải CSV có đăng nhập', async ({ page, api }) => {
    mockAdminDashboard(api)
    api.get('/api/admin/reports/capital.csv', file('﻿"Ngày","Số tiền"\r\n"2026-11-12","25000001"\r\n', 'text/csv; charset=utf-8'))
    await page.goto('/admin')
    await more(page, 'Xem biểu đồ vốn góp, phân bố Lô và xuất CSV').click()
    const from = dateFromNow(-60)
    await page.getByLabel('Từ ngày').fill(from)
    await expect.poll(() => api.sent('GET', '/api/admin/dashboard').at(-1)!.query.from).toBe(from)

    const tables = page.getByRole('tablist', { name: 'Chọn bảng' })
    await expect(page.getByRole('row').filter({ hasText: 'Chờ duyệt' }).getByRole('cell')).toHaveText(['Chờ duyệt', '3'])
    await tables.getByRole('tab', { name: 'Lệnh chi trả' }).click()
    await expect(page.getByRole('row').filter({ hasText: 'Thành công' }).getByRole('cell')).toHaveText(['Thành công', '1', vnd(20_000_001)])
    await tables.getByRole('tab', { name: 'Đơn' }).click()
    await expect(page.getByRole('row').filter({ hasText: 'Hoàn tất' }).getByRole('cell')).toHaveText(['Hoàn tất', '4'])
    // Bảng vốn theo ngày bỏ những ngày không có khoản góp nào.
    await tables.getByRole('tab', { name: 'Vốn theo ngày' }).click()
    await expect(page.locator('tbody tr')).toHaveCount(1)
    await expect(page.locator('tbody tr').getByRole('cell')).toHaveText([vnDay(adminDash.capitalByDay[0].date), '2', vnd(25_000_001)])

    const download = page.waitForEvent('download')
    await page.getByRole('button', { name: 'Tải CSV' }).click()
    const saved = await download
    const to = api.sent('GET', '/api/admin/dashboard').at(-1)!.query.to
    expect(saved.suggestedFilename()).toBe(`crabshare-capital-${from}-${to}.csv`)
    const bytes = await readFile(await saved.path())
    expect(bytes.subarray(0, 3)).toEqual(Buffer.from([0xef, 0xbb, 0xbf]))
    expect(bytes.toString('utf8')).toContain('"25000001"')
    expect(api.sent('GET', '/api/admin/reports/capital.csv').map((c) => ({ query: c.query, auth: c.auth }))).toEqual([{ query: { from, to }, auth: `Bearer ${TOKEN}` }])
  })

  test('kỳ không hợp lệ thì không hỏi máy chủ và không cho tải CSV', async ({ page, api }) => {
    mockAdminDashboard(api)
    await page.goto('/admin')
    await more(page, 'Xem biểu đồ vốn góp, phân bố Lô và xuất CSV').click()
    await expect(page.getByRole('button', { name: 'Tải CSV' })).toBeVisible()
    const before = api.sent('GET', '/api/admin/dashboard').length
    await page.getByLabel('Từ ngày').fill(dateFromNow(-500))
    await expect(page.getByText('Kỳ báo cáo tối đa 366 ngày, ngày bắt đầu không sau ngày kết thúc.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Tải CSV' })).toHaveCount(0)
    await expect(page.locator('.admin-kpis')).toHaveCount(0)
    await page.getByLabel('Từ ngày').fill(dateFromNow(5))
    await expect(page.getByText('Kỳ báo cáo tối đa 366 ngày, ngày bắt đầu không sau ngày kết thúc.')).toBeVisible()
    expect(api.sent('GET', '/api/admin/dashboard')).toHaveLength(before)
  })

  test('báo cáo tạm ngưng thì báo lỗi của máy chủ; thử lại, chưa có số liệu thì không dựng số mẫu', async ({ page, api }) => {
    let failing = true
    const blank: AdminDashboardResponse = {
      ...adminDash, confirmedCapital: 0, confirmedContributions: 0, capitalByDay: [], batchesByStatus: [], escalatedAlerts: 0, latestEscalatedAlerts: [], ordersByStatus: [],
      completedOrderRevenue: 0, payoutsByStatus: [], succeededPayoutAmount: 0,
    }
    mockAdminDashboard(api)
    api.get('/api/admin/dashboard', () => (failing ? reply(503, { status: 503, detail: 'Báo cáo đang tạm ngưng.' }) : blank))
    api.get('/api/admin/operators', count(0))
    api.get('/api/admin/tranches', trancheListReply([]))
    api.get('/api/admin/settlements', settlementListReply([]))
    await page.goto('/admin')
    const error = page.getByRole('alert').filter({ hasText: 'Không tải được dữ liệu' })
    await expect(error).toContainText('Báo cáo đang tạm ngưng.')
    failing = false
    await error.getByRole('button', { name: 'Thử lại' }).click()

    const kpis = page.getByRole('region', { name: 'Chỉ số tổng quan 30 ngày' })
    await expect(kpis.locator('.admin-kpi').filter({ hasText: 'Vốn góp xác nhận' })).toContainText(vnd(0))
    await expect(page.getByText('Không có hồ sơ chờ duyệt')).toBeVisible()
    await expect(kpis.locator('.admin-kpi').filter({ hasText: 'Lô trên nền tảng' })).toContainText('0')
    await more(page, 'Xem biểu đồ vốn góp, phân bố Lô và xuất CSV').click()
    await expect(page.getByText('Chưa có Lô nào')).toBeVisible()
    await page.getByRole('tab', { name: 'Vốn theo ngày' }).click()
    await expect(page.getByText('Chưa có khoản góp nào được xác nhận trong kỳ')).toBeVisible()
  })

  test('bảng điều khiển có đủ số liệu vẫn vừa màn hình điện thoại', async ({ page, api }) => {
    mockAdminDashboard(api)
    await page.setViewportSize({ width: 390, height: 844 })
    await page.goto('/admin')
    await expect(page.getByText(vnd(25_000_001))).toBeVisible()
    await expect(page.getByRole('region', { name: 'Hàng việc cần duyệt' }).getByRole('link').filter({ hasText: 'Duyệt Lô thương mại' })).toBeVisible()
    expect(await fitsPhone(page)).toBe(true)
  })
})
