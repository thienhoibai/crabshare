/* Mọi danh sách của cổng Quản trị tìm kiếm và phân trang ở máy chủ: gõ là tìm, đổi từ khoá thì về trang 1, đường dẫn giữ bộ lọc. */
import type { AdminSettlementSummary } from '../src/shared/api/api.gen'
import { daysFromNow, expect, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import { fact, fundingBatches, fundingDetail, mockAdmin, pendingDetail, requestedTranche, settlements, tranches } from './support/admin'
import {
  adjustmentListReply, claimListReply, deviceListReply, fundingListReply, inReviewStatus, instructionListReply, listReply, settlementListReply,
  supplierPaymentListReply, trancheListReply,
} from './support/lists'

test.beforeEach(async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/shipment-returns', [])
  api.get('/api/admin/tranche-cancellations', [])
  api.get('/api/admin/crab-returns', [])
  await signIn(page, 'PlatformAdmin')
})

/** Lần gọi gần nhất của danh sách; bỏ qua lần chỉ hỏi số đếm (pageSize=1) của thanh menu và của tab. */
const last = (api: Api, path: string) => api.sent('GET', path).filter((c) => c.query.pageSize !== '1').at(-1)!.query
const next = (page: Page) => page.getByRole('button', { name: 'Trang sau' })

const LISTS = [
  { path: '/admin/batches', api: '/api/admin/batches', box: 'Tìm Lô' },
  { path: '/admin/funding', api: '/api/admin/funding/batches', box: 'Tìm Lô' },
  { path: '/admin/settlements', api: '/api/admin/settlements', box: 'Tìm Lô' },
  { path: '/admin/tranches', api: '/api/admin/tranches', box: 'Tìm mốc giải ngân' },
  { path: '/admin/finance', api: '/api/admin/payment-instructions', box: 'Tìm lệnh chi' },
  { path: '/admin/finance?tab=unmatched', api: '/api/admin/payments/unmatched', box: 'Tìm giao dịch' },
  { path: '/admin/supplier-payments', api: '/api/admin/supplier-payments', box: 'Tìm chứng từ trả vựa' },
  { path: '/admin/supplier-payments?tab=adjustments', api: '/api/admin/supplier-adjustments', box: 'Tìm điều chỉnh công nợ' },
  { path: '/admin/intake-exceptions', api: '/api/admin/intake-exceptions', box: 'Tìm hồ sơ ngoại lệ' },
  { path: '/admin/holding-extensions', api: '/api/admin/holding-extensions', box: 'Tìm đề nghị gia hạn' },
  { path: '/admin/claims', api: '/api/admin/claims', box: 'Tìm khiếu nại' },
  { path: '/admin/operators', api: '/api/admin/operators', box: 'Tìm hộ nuôi' },
  { path: '/admin/users?tab=kyc', api: '/api/admin/kyc-checks', box: 'Tìm lần kiểm tra' },
  { path: '/admin/devices', api: '/api/admin/devices', box: 'Tìm thiết bị' },
  { path: `/admin/batches/${fundingDetail.batch.batchCode}?tab=contracts`, api: `/api/admin/batches/${fundingDetail.batch.batchCode}/contracts`, box: 'Tìm hợp đồng' },
]

/** Danh sách rỗng ở trang đang xem nhưng còn 45 dòng: đủ để kiểm thanh chuyển trang mà không cần dữ liệu của từng trang. */
function mockTotals(api: Api, total = 45) {
  const empty = (path: string, list: (call: { query: Record<string, string> }) => object) =>
    api.get(path, ({ query }) => ({ ...list({ query: {} }), page: Number(query.page ?? 1), pageSize: 20, total: query.q ? 0 : total }))
  empty('/api/admin/batches', listReply([]))
  empty('/api/admin/funding/batches', fundingListReply([]))
  empty('/api/admin/settlements', settlementListReply([]))
  empty('/api/admin/tranches', trancheListReply([]))
  empty('/api/admin/payment-instructions', instructionListReply([]))
  empty('/api/admin/payments/unmatched', listReply([]))
  empty('/api/admin/supplier-payments', supplierPaymentListReply([]))
  empty('/api/admin/supplier-adjustments', adjustmentListReply([]))
  empty('/api/admin/intake-exceptions', listReply([], { where: inReviewStatus }))
  empty('/api/admin/holding-extensions', listReply([]))
  empty('/api/admin/claims', claimListReply([]))
  empty('/api/admin/devices', deviceListReply([]))
  empty('/api/admin/operators', listReply([]))
  empty('/api/admin/kyc-checks', listReply([]))
  empty(`/api/admin/batches/${fundingDetail.batch.batchCode}/contracts`, listReply([]))
}

for (const list of LISTS) {
  test(`${list.path}: chuyển trang và tìm kiếm đều do máy chủ làm`, async ({ page, api }) => {
    mockTotals(api)
    await page.goto(list.path)
    await expect(page.getByText('Trang 1 / 3 · 45 dòng')).toBeVisible()
    await next(page).click()
    await expect(page.getByText('Trang 2 / 3 · 45 dòng')).toBeVisible()
    expect(last(api, list.api)).toMatchObject({ page: '2', pageSize: '20' })
    await expect(page).toHaveURL(/[?&]page=2/)

    // Đổi từ khoá thì về trang 1; khoảng trắng hai đầu bị bỏ.
    await page.getByLabel(list.box, { exact: true }).fill('  dam doi ')
    await expect.poll(() => last(api, list.api)).toMatchObject({ q: 'dam doi', page: '1' })
    await expect(page).toHaveURL(/[?&]q=dam(\+|%20)doi/)
    await expect(page).not.toHaveURL(/page=/)
    await expect(next(page)).toHaveCount(0)

    // Tải lại trang thì ô tìm và kết quả giữ nguyên theo đường dẫn.
    await page.reload()
    await expect(page.getByLabel(list.box, { exact: true })).toHaveValue('dam doi')
    await expect.poll(() => last(api, list.api)).toMatchObject({ q: 'dam doi', page: '1' })
    expect(api.writes()).toEqual([])
  })
}

test('gõ liền tay chỉ gọi máy chủ một lần; nhấn Enter thì tìm ngay; xoá ô thì hiện lại đủ', async ({ page, api }) => {
  api.get('/api/admin/batches', listReply([pendingDetail, fundingDetail]))
  await page.goto('/admin/batches')
  await expect(page.getByText(fundingDetail.batch.title)).toBeVisible()
  const box = page.getByLabel('Tìm Lô', { exact: true })
  await box.pressSequentially('Năm Căn', { delay: 20 })
  await expect(page.getByText(pendingDetail.batch.title)).toHaveCount(0)
  await expect(page.getByText(fundingDetail.batch.title)).toBeVisible()
  expect(api.sent('GET', '/api/admin/batches').map((c) => c.query.q)).toEqual([undefined, 'Năm Căn'])

  await box.fill('không có Lô này')
  await box.press('Enter')
  await expect(page.getByText('Không có Lô nào khớp')).toBeVisible()
  await box.fill('')
  await expect(page.getByText(pendingDetail.batch.title)).toBeVisible()
  await expect(page).toHaveURL(/\/admin\/batches$/)
})

test('đang tải trang sau thì các dòng cũ vẫn còn trên màn hình nhưng không bấm được', async ({ page, api }) => {
  const rows = Array.from({ length: 21 }, (_, i): AdminSettlementSummary => ({ ...settlements[2], batchCode: `P-26-${String(i + 1).padStart(2, '0')}` }))
  let release = () => {}
  const reached = new Promise<void>((resolve) => { release = resolve })
  api.get('/api/admin/settlements', async (call) => {
    if (call.query.page === '2') await reached
    return settlementListReply(rows)(call)
  })
  await page.goto('/admin/settlements')
  await expect(page.getByText('P-26-01', { exact: true })).toBeVisible()
  await next(page).click()
  await expect(page.locator('.op-busy')).toHaveCount(1)
  await expect(page.getByText('P-26-01', { exact: true })).toBeVisible()
  await expect(page.locator('.op-busy ~ *').first()).toHaveCSS('pointer-events', 'none')
  release()
  await expect(page.getByText('P-26-21', { exact: true })).toBeVisible()
  await expect(page.getByText('P-26-01', { exact: true })).toHaveCount(0)
  await expect(page.locator('.op-busy')).toHaveCount(0)
})

test('từ mục trống sang mục khác thì báo đang tải, không báo trống trước khi máy chủ trả lời', async ({ page, api }) => {
  let release = () => {}
  const reached = new Promise<void>((resolve) => { release = resolve })
  api.get('/api/admin/tranches', async (call) => {
    if (call.query.status === 'Stopped') await reached
    return trancheListReply([])(call)
  })
  await page.goto('/admin/tranches')
  await page.getByRole('tab', { name: 'Bị dừng chi' }).click()
  await expect(page.getByText('Không có mốc nào bị dừng chi')).toBeVisible()
  await page.getByRole('tab', { name: 'Dừng do thanh lý' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đang tải…' })).toBeVisible()
  await expect(page.getByText('Không có mốc nào', { exact: false })).toHaveCount(0)
  release()
  await expect(page.getByText('Không có mốc nào dừng do thanh lý sớm')).toBeVisible()
})

test('tìm lỗi thì báo lỗi và thử lại được, ô tìm giữ nguyên chữ đã gõ', async ({ page, api }) => {
  let failing = true
  api.get('/api/admin/funding/batches', (call) => (failing && call.query.q ? reply(503, { status: 503, detail: 'Máy chủ đang bận.' }) : fundingListReply(fundingBatches)(call)))
  await page.goto('/admin/funding')
  await page.getByLabel('Tìm Lô', { exact: true }).fill('Thới Bình')
  await expect(page.getByRole('alert')).toContainText('Máy chủ đang bận.')
  failing = false
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(page.getByText(fundingBatches[1].title)).toBeVisible()
  await expect(page.getByText(fundingBatches[0].title)).toHaveCount(0)
  await expect(page.getByLabel('Tìm Lô', { exact: true })).toHaveValue('Thới Bình')
})

test('số liệu đầu trang tính trên cả hàng đợi, không theo từ khoá hay trang đang xem', async ({ page, api }) => {
  api.get('/api/admin/tranches', trancheListReply(tranches))
  await page.goto('/admin/tranches')
  const waiting = fact(page, 'Chờ duyệt')
  await expect(waiting).toContainText('2')
  await page.getByLabel('Tìm mốc giải ngân', { exact: true }).fill(requestedTranche.batchCode)
  await expect(page.getByRole('row')).toHaveCount(2)
  await expect(waiting).toContainText('2')
  await expect(page.getByRole('tab', { name: 'Chờ xử lý' })).toHaveText('Chờ xử lý3')
})

test('lệnh chi: số tiền chờ gửi là của cả hàng đợi; dẫn từ quyết toán vào thì lọc sẵn theo Lô', async ({ page, api }) => {
  const instruction = {
    instructionId: 90, type: 'Payout', amount: 1_500_000, status: 'Created', batchCode: 'P-2611-04', trancheNo: null, beneficiary: 'Lê Minh Khôi', note: null,
    createdAt: daysFromNow(-1), sentAt: null, completedAt: null, providerRef: null,
  }
  const rows = [instruction, { ...instruction, instructionId: 91, batchCode: 'P-2610-02', amount: 2_000_000 }, { ...instruction, instructionId: 92, batchCode: 'P-2610-02', status: 'Failed' }]
  mockTotals(api, 0)
  api.get('/api/admin/payment-instructions', instructionListReply(rows as never))
  await page.goto('/admin/finance?type=Payout&batch=P-2611-04')
  await expect(page.getByRole('row')).toHaveCount(2)
  expect(last(api, '/api/admin/payment-instructions')).toEqual({ type: 'Payout', batchCode: 'P-2611-04', page: '1', pageSize: '20' })
  await expect(fact(page, 'Tiền chờ gửi')).toContainText(vnd(3_500_000))
  await expect(fact(page, 'Bị từ chối')).toContainText('1')

  // Ô tìm đang hiện mã Lô; xoá đi thì xem được mọi Lô.
  const box = page.getByLabel('Tìm lệnh chi', { exact: true })
  await expect(box).toHaveValue('P-2611-04')
  await box.fill('')
  await expect(page.getByRole('row')).toHaveCount(4)
  expect(last(api, '/api/admin/payment-instructions')).toEqual({ type: 'Payout', page: '1', pageSize: '20' })
})

for (const queue of [
  { path: '/admin/intake-exceptions', api: '/api/admin/intake-exceptions', reply: () => listReply([]) },
  { path: '/admin/supplier-payments', api: '/api/admin/supplier-payments', reply: () => supplierPaymentListReply([]) },
  { path: '/admin/supplier-payments?tab=adjustments', api: '/api/admin/supplier-adjustments', reply: () => adjustmentListReply([]) },
]) {
  test(`${queue.path}: mục Tất cả hỏi mọi trạng thái, không chỉ hồ sơ đang chờ`, async ({ page, api }) => {
    mockTotals(api, 0)
    api.get<unknown>(queue.api, queue.reply())
    await page.goto(queue.path)
    await page.getByRole('button', { name: 'Tất cả', exact: true }).click()
    await expect.poll(() => last(api, queue.api)).toMatchObject({ status: 'All' })
  })
}

test('nhật ký kiểm toán: sang trang sau không bắt máy chủ kiểm lại cả chuỗi băm', async ({ page, api }) => {
  const chain = { isValid: true, checkedRows: 76, brokenAuditId: null, problem: null }
  api.get('/api/admin/audit-log', ({ query }) => ({
    items: [], page: Number(query.page), pageSize: 50, total: 120, throughAuditId: 76, chain: query.verifyChain === 'false' ? null : chain,
  }))
  await page.goto('/admin/audit-log')
  await expect(page.getByText('Chuỗi băm còn nguyên · 76 dòng')).toBeVisible()
  await next(page).click()
  await expect(page.getByText('Trang 2 / 3 · 120 dòng')).toBeVisible()
  expect(last(api, '/api/admin/audit-log')).toEqual({ throughAuditId: '76', page: '2', pageSize: '50', verifyChain: 'false' })
  await expect(page.getByText('Chuỗi băm còn nguyên · 76 dòng')).toBeVisible()

  // Mở thẳng trang 2 thì chưa có kết quả nào trước đó, phải kiểm.
  await page.reload()
  await expect(page.getByText('Chuỗi băm còn nguyên · 76 dòng')).toBeVisible()
  expect(last(api, '/api/admin/audit-log')).toEqual({ throughAuditId: '76', page: '2', pageSize: '50' })
})
