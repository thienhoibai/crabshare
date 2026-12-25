/* Mọi danh sách của cổng Người nuôi tìm kiếm và phân trang ở máy chủ; số đếm và số liệu đầu trang tính trên cả danh sách, không riêng trang đang xem. */
import type { AlertResponse, ClaimResponse, PreorderResponse, SettlementSummary } from '../src/shared/api/api.gen'
import { daysFromNow, expect, signIn, test, type Api, type Call, type Page } from './support/app'
import { CODE, batch, batchFunding, mockOperator, noDevReload, orderDone, orderToShip } from './support/operator'
import {
  claimListReply, contractListReply, listReply, operatorAlertListReply, operatorOrderListReply, settlementSummaryListReply, type ContractRow,
} from './support/lists'

const CLAIMS = '/api/operators/me/claims/paged'
const CONTRACTS = '/api/operator/contracts/paged'
const SETTLEMENTS = '/api/operator/settlements/paged'
const ORDERS = '/api/operators/me/preorders'
const ALERTS = '/api/operators/me/alerts/paged'
const BATCHES = '/api/operators/me/batches'

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

/** Lần gọi gần nhất của trang; bỏ qua lần hỏi số đếm của thanh menu (pageSize=1). */
const last = (api: Api, path: string) => api.sent('GET', path).filter((c) => c.query.pageSize !== '1').at(-1)!.query
const pager = (page: Page) => page.getByRole('navigation', { name: 'Chuyển trang' })
const next = (page: Page) => page.getByRole('button', { name: 'Trang sau' })
const tab = (page: Page, name: string) => page.getByRole('tab', { name })
const many = <T>(count: number, make: (n: number) => T) => Array.from({ length: count }, (_, i) => make(i + 1))

const claim = (n: number, extra: Partial<ClaimResponse> = {}): ClaimResponse => ({
  claimNo: `KN-${n}`, orderNo: `PO-${n}`, batchCode: CODE, operatorName: 'Trại Tư Bền', shipmentNo: `SH-${n}`, claimType: 'Return', issueType: 'DeadOnArrival',
  specCode: 'RC-L-G1', affectedKg: null, affectedCrabs: n, description: `Mô tả khiếu nại ${n}`, status: 'Open', openedAt: daysFromNow(-1),
  responseDueAt: daysFromNow(1), operatorResponse: null, customerAgreed: null, adminDecision: null, refundKg: null, refundAmount: null, ...extra,
} as ClaimResponse)

const contract = (n: number, extra: Partial<ContractRow> = {}): ContractRow => ({
  contractId: n, contractNo: `HD-${n}`, status: 'InvestorSigned', signingMethod: 'DigitalSignature', batchCode: CODE, batchTitle: batch.title,
  investorName: `Nhà đầu tư ${n}`, amount: 10_000_000, contributionStatus: 'Confirmed', nextSigner: 'Operator', awaitingPayment: false, createdAt: daysFromNow(-1), fullySignedAt: null, ...extra,
})

const settlement = (n: number, extra: Partial<SettlementSummary> = {}): SettlementSummary => ({
  settlementId: n, batchCode: `P-${n}`, batchTitle: `Lô quyết toán ${n}`, status: 'Proposed', revisionNo: 1, revenuePool: 1_000_000 * n, myNetPayout: null,
  feedbackDeadline: daysFromNow(3), feedbackOpen: true, openFeedback: 0, ...extra,
} as SettlementSummary)

const alert = (n: number, extra: Partial<AlertResponse> = {}): AlertResponse => ({
  id: n, batchCode: CODE, farmName: 'Trại Tư Bền', type: 'WaterQuality', severity: 'High', message: `Nội dung cảnh báo ${n}.`, status: 'Open',
  raisedAt: daysFromNow(-0.1), ackDeadline: daysFromNow(1), acknowledgedAt: null, acknowledgedBy: null, responseNote: null, escalatedAt: null,
  resolvedAt: null, resolutionNote: null, ...extra,
} as AlertResponse)

const order = (n: number, extra: Partial<PreorderResponse> = {}): PreorderResponse => ({ ...orderToShip, orderNo: `PO-M-${n}`, ...extra })

/** 45 dòng đang chờ người nuôi, nên tab mở sẵn cũng là tab có nhiều trang. */
const LISTS: { path: string; api: string; box: string; reply: (call: Call) => object }[] = [
  { path: '/operator/claims', api: CLAIMS, box: 'Tìm khiếu nại', reply: claimListReply(many(45, (n) => claim(n))) },
  { path: '/operator/contract', api: CONTRACTS, box: 'Tìm hợp đồng', reply: contractListReply(many(45, (n) => contract(n)), 'Operator') },
  { path: '/operator/settlement', api: SETTLEMENTS, box: 'Tìm bảng quyết toán', reply: settlementSummaryListReply(many(45, (n) => settlement(n))) },
  { path: '/operator/preorders', api: ORDERS, box: 'Tìm đơn đặt trước', reply: operatorOrderListReply(many(45, (n) => order(n))) },
  { path: '/operator/alerts', api: ALERTS, box: 'Tìm cảnh báo', reply: operatorAlertListReply(many(45, (n) => alert(n))) },
  { path: '/operator/batches', api: BATCHES, box: 'Tìm Lô', reply: listReply(many(45, (n) => ({ ...batch, batchCode: `P-${n}` }))) },
]

for (const list of LISTS) {
  test(`${list.path}: chuyển trang và tìm kiếm đều do máy chủ làm`, async ({ page, api }) => {
    api.get(/^\/api\/claims\/KN-\d+$/, ({ path }) => claim(Number(path.split('-').at(-1))))
    api.get(/^\/api\/claims\/KN-\d+\/photo$/, {})
    api.get(list.api, list.reply)
    await page.goto(list.path)
    await expect(pager(page)).toContainText('45')
    await next(page).click()
    await expect(page).toHaveURL(/[?&]page=2/)
    await expect.poll(() => last(api, list.api)).toMatchObject({ page: '2', pageSize: '20' })
    await expect(next(page)).toBeEnabled()

    // Đổi từ khoá thì về trang 1; tìm không ra thì vẫn còn ô tìm để sửa từ khoá.
    await page.getByLabel(list.box, { exact: true }).fill('  khong co ')
    await expect.poll(() => last(api, list.api)).toMatchObject({ q: 'khong co', page: '1' })
    await expect(page).toHaveURL(/[?&]q=khong(\+|%20)co/)
    await expect(page).not.toHaveURL(/page=/)
    await expect(pager(page)).toHaveCount(0)

    await page.reload()
    await expect(page.getByLabel(list.box, { exact: true })).toHaveValue('khong co')
    await expect.poll(() => last(api, list.api)).toMatchObject({ q: 'khong co', page: '1' })
    expect(api.writes()).toEqual([])
  })
}

test('khiếu nại: số trên từng mục tính cả hàng đợi, đổi mục thì máy chủ lọc, chọn khiếu nại không mất bộ lọc', async ({ page, api }) => {
  const rows = [
    ...many(23, (n) => claim(n)), claim(31, { status: 'OperatorAccepted' }), claim(32, { status: 'OperatorRejected' }), claim(33, { status: 'Escalated' }),
    ...many(3, (n) => claim(40 + n, { status: 'Accepted' })),
  ]
  api.get(CLAIMS, claimListReply(rows))
  api.get(/^\/api\/claims\/KN-\d+$/, ({ path }) => rows.find((c) => path.endsWith(`/${c.claimNo}`))!)
  api.get(/^\/api\/claims\/KN-\d+\/photo$/, {})
  await page.goto('/operator/claims')
  await expect(page.getByRole('tab')).toHaveText(['Chờ tôi phản hồi23', 'Chờ khách2', 'Chuyển Admin1', 'Đã chốt3', 'Tất cả29'])
  await expect(tab(page, 'Chờ tôi phản hồi')).toHaveAttribute('aria-selected', 'true')
  expect(last(api, CLAIMS)).toEqual({ status: 'Open', page: '1', pageSize: '20' })
  await expect(page.getByText('Mô tả khiếu nại 1', { exact: true })).toBeVisible()

  await tab(page, 'Chờ khách').click()
  await expect.poll(() => last(api, CLAIMS)).toEqual({ group: 'Answered', page: '1', pageSize: '20' })
  await page.getByRole('button').filter({ hasText: 'đơn PO-32' }).click()
  await expect(page.getByText('Mô tả khiếu nại 32', { exact: true })).toBeVisible()
  await expect(page).toHaveURL(/tab=answered/)
  await expect(page).toHaveURL(/kn=KN-32/)
  await expect(tab(page, 'Chờ khách')).toHaveAttribute('aria-selected', 'true')
})

test('khiếu nại: không còn việc chờ thì mở mục Tất cả; chưa có khiếu nại nào thì chỉ báo trống', async ({ page, api }) => {
  api.get(CLAIMS, claimListReply([claim(1, { status: 'Accepted' })]))
  await page.goto('/operator/claims')
  await expect(tab(page, 'Tất cả')).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByText('đơn PO-1')).toBeVisible()

  api.get(CLAIMS, claimListReply([]))
  await page.reload()
  await expect(page.getByText('Chưa có khiếu nại nào')).toBeVisible()
  await expect(page.getByRole('tab')).toHaveCount(0)
})

test('hợp đồng: số trên từng mục tính cả danh sách và máy chủ lọc theo bên đang phải ký', async ({ page, api }) => {
  api.get(CONTRACTS, contractListReply([
    ...many(21, (n) => contract(n)), contract(50, { status: 'OperatorSigned', nextSigner: 'Investor' }), contract(51, { status: 'FullySigned', nextSigner: null }),
  ], 'Operator'))
  await page.goto('/operator/contract')
  await expect(page.getByRole('tab')).toHaveText(['Chờ tôi ký21', 'Chờ nhà đầu tư1', 'Đủ chữ ký1', 'Tất cả23'])
  expect(last(api, CONTRACTS)).toEqual({ group: 'AwaitingMe', page: '1', pageSize: '20' })
  await tab(page, 'Chờ nhà đầu tư').click()
  await expect(page.getByRole('row').filter({ hasText: 'HD-50' })).toBeVisible()
  expect(last(api, CONTRACTS)).toEqual({ group: 'AwaitingOther', page: '1', pageSize: '20' })
  await tab(page, 'Đủ chữ ký').click()
  await expect(page.getByRole('row').filter({ hasText: 'HD-51' })).toBeVisible()
  expect(last(api, CONTRACTS)).toEqual({ group: 'Done', page: '1', pageSize: '20' })
})

test('hợp đồng: dòng theo nhóm máy chủ trả, bản quét chờ Admin và khoản hết giờ giữ chỗ không mời ký', async ({ page, api }) => {
  api.get(CONTRACTS, contractListReply([
    contract(1),
    contract(2, { signingMethod: 'OfflineUpload', nextSigner: null, group: 'AwaitingOther' }),
    contract(3, { contributionStatus: 'Reserved', group: 'AwaitingOther' }),
  ], 'Operator'))
  await page.goto('/operator/contract?tab=all')
  const row = (n: number) => page.getByRole('row').filter({ hasText: `HD-${n}` })
  await expect(row(1)).toContainText('Đã ký, chờ bạn ký')
  await expect(row(1).getByRole('button', { name: 'Xem và ký' })).toBeVisible()
  await expect(row(2)).toContainText('Chờ duyệt')
  for (const n of [2, 3]) {
    await expect(row(n)).not.toContainText('chờ bạn ký')
    await expect(row(n).getByRole('button', { name: 'Xem', exact: true })).toBeVisible()
  }
  await expect(page.getByRole('tab')).toHaveText(['Chờ tôi ký1', 'Chờ nhà đầu tư2', 'Đủ chữ ký', 'Tất cả3'])
})

test('hợp đồng: không còn hợp đồng chờ tôi ký thì mở mục Tất cả', async ({ page, api }) => {
  api.get(CONTRACTS, contractListReply([contract(51, { status: 'FullySigned', nextSigner: null })], 'Operator'))
  await page.goto('/operator/contract')
  await expect(tab(page, 'Tất cả')).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('row').filter({ hasText: 'HD-51' })).toBeVisible()
})

test('đơn đặt trước: số liệu đầu trang tính mọi đơn của Lô đang chọn, lọc trạng thái ở máy chủ', async ({ page, api }) => {
  const rows = [
    ...many(25, (n) => order(n, { convertedCrabs: 10, estimatedValue: 1_000_000 })),
    { ...orderDone, orderNo: 'PO-KHAC', batchCode: batchFunding.batchCode },
  ]
  api.get(ORDERS, operatorOrderListReply(rows))
  await page.goto('/operator/preorders')
  const facts = page.locator('.op-facts')
  await expect(facts).toContainText('26')
  await expect(facts).toContainText('25 đơn')
  await expect(facts).toContainText('250 con')
  await expect(facts).toContainText('25.000.000 đ')

  // Đơn đã giao nằm ở trang 2 vẫn lọc ra được, số liệu đầu trang không đổi.
  await page.getByLabel('Lọc theo trạng thái đơn').selectOption('Delivered')
  await expect(page.getByRole('row').filter({ hasText: 'PO-KHAC' })).toBeVisible()
  expect(last(api, ORDERS)).toEqual({ status: 'Delivered', page: '1', pageSize: '20' })
  await expect(page).toHaveURL(/status=Delivered/)
  await expect(facts).toContainText('25 đơn')

  await page.getByLabel('Lọc theo Lô').selectOption(CODE)
  await expect(page.getByText('Không có đơn nào khớp bộ lọc')).toBeVisible()
  expect(last(api, ORDERS)).toEqual({ status: 'Delivered', batchCode: CODE, page: '1', pageSize: '20' })
})

test('cảnh báo: mục Đang mở gồm cả cảnh báo đã chuyển cấp, các mục do máy chủ lọc', async ({ page, api }) => {
  api.get(ALERTS, operatorAlertListReply([
    ...many(21, (n) => alert(n)), alert(60, { status: 'Escalated' }), alert(61, { status: 'Acknowledged' }), alert(62, { status: 'Resolved' }),
  ]))
  await page.goto('/operator/alerts')
  await expect(tab(page, 'Đang mở')).toHaveText('Đang mở22')
  expect(last(api, ALERTS)).toEqual({ group: 'Open', page: '1', pageSize: '20' })
  await tab(page, 'Đã ghi nhận').click()
  await expect(page.getByText('Nội dung cảnh báo 61.')).toBeVisible()
  expect(last(api, ALERTS)).toEqual({ group: 'Acknowledged', page: '1', pageSize: '20' })
  await tab(page, 'Tất cả').click()
  await expect.poll(() => last(api, ALERTS)).toEqual({ page: '1', pageSize: '20' })
})

test('thanh menu chỉ hỏi số cảnh báo đang mở, không tải cả danh sách mỗi phút', async ({ page, api }) => {
  api.get(ALERTS, operatorAlertListReply([...many(21, (n) => alert(n)), alert(60, { status: 'Escalated' }), alert(62, { status: 'Resolved' })]))
  await page.goto('/operator/batches')
  await expect(page.getByRole('link', { name: /^Cần xử lý/ }).first()).toContainText('22')
  expect(api.sent('GET', ALERTS).map((c) => c.query)).toEqual([{ group: 'Open', pageSize: '1' }])
  expect(api.sent('GET', '/api/operators/me/alerts')).toEqual([])
})

test('quyết toán: đường dẫn theo mã Lô tìm đúng bảng dù bảng không nằm ở trang đầu', async ({ page, api }) => {
  api.get(SETTLEMENTS, settlementSummaryListReply(many(45, (n) => settlement(n))))
  api.get('/api/settlements/45', () => ({ status: 503, body: {} }))
  await page.goto('/operator/settlement?batch=P-45')
  await expect.poll(() => api.sent('GET', '/api/settlements/45').length).toBeGreaterThan(0)
  expect(api.sent('GET', SETTLEMENTS)[0].query).toEqual({ batchCode: 'P-45', page: '1', pageSize: '1' })
})
