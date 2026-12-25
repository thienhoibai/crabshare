/* Danh sách của cổng Nhà đầu tư, cổng Khách hàng và trang Lô công khai: tìm kiếm, phân trang và số đếm đều do máy chủ làm. */
import { shortCode } from '../src/shared/lib/shortCode'
import type { ContractSummary, ExploreBatchResponse, PreorderResponse, SettlementSummary } from '../src/shared/api/api.gen'
import { expect, signIn, test, type Api, type Call, type Page, type Role } from './support/app'
import { deliveriesToAccept, mockCustomer, noDeliveries, orderDelivering, orderPending } from './support/customer'
import { RUN, contractDetail, contracts, lot, mockInvestor, settlementPaid } from './support/investor'
import { batchP, batchT, mockPublic } from './support/public'
import { contractListReply, customerOrderListReply, listReply, settlementSummaryListReply } from './support/lists'

const CONTRACTS = '/api/me/contracts/paged'
const SETTLEMENTS = '/api/me/settlements/paged'
const ORDERS = '/api/preorders'
const BATCHES = '/api/batches'

const queries = (api: Api, path: string) => api.sent('GET', path).map((c) => c.query)
/** Lần gọi gần nhất của danh sách; bỏ qua câu hỏi "việc cần làm" lấy 100 đơn đang xử lý. */
const last = (api: Api, path: string) => queries(api, path).filter((q) => q.pageSize !== '100').at(-1)!
const pager = (page: Page) => page.getByRole('navigation', { name: 'Chuyển trang' })
const next = (page: Page) => page.getByRole('button', { name: 'Trang sau' })
const many = <T>(count: number, make: (n: number) => T) => Array.from({ length: count }, (_, i) => make(i + 1))

const contract = (n: number, extra: Partial<ContractSummary> = {}): ContractSummary => ({ ...contracts[1], contractId: 1000 + n, contractNo: `HD-${n}`, ...extra })
const settlement = (n: number, extra: Partial<SettlementSummary> = {}): SettlementSummary => ({ ...settlementPaid, settlementId: 1000 + n, batchCode: `P-${n}`, ...extra })
const order = (n: number, extra: Partial<PreorderResponse> = {}): PreorderResponse => ({ ...orderPending, orderNo: `PO-M-${n}`, ...extra })
const lots = (n: number, extra: Partial<ExploreBatchResponse> = {}): ExploreBatchResponse => ({ ...batchP, batchCode: `P-${n}`, title: `Lô số ${n}`, ...extra })

const LISTS: { role: Role | null; path: string; api: string; box: string; pageSize: string; mock: (api: Api) => void; reply: (call: Call) => object }[] = [
  { role: 'Investor', path: '/investor/contracts', api: CONTRACTS, box: 'Tìm hợp đồng', pageSize: '20', mock: mockInvestor, reply: contractListReply(many(45, (n) => contract(n)), 'Investor') },
  { role: 'Investor', path: '/investor/settlements', api: SETTLEMENTS, box: 'Tìm bảng quyết toán', pageSize: '20', mock: mockInvestor, reply: settlementSummaryListReply(many(45, (n) => settlement(n))) },
  { role: 'Customer', path: '/customer', api: ORDERS, box: 'Tìm đơn', pageSize: '20', mock: mockCustomer, reply: customerOrderListReply(many(45, (n) => order(n))) },
  { role: null, path: '/batches', api: BATCHES, box: 'Tìm Lô', pageSize: '24', mock: mockPublic, reply: listReply(many(60, (n) => lots(n))) },
]

for (const list of LISTS) {
  test(`${list.path}: chuyển trang và tìm kiếm đều do máy chủ làm`, async ({ page, api }) => {
    list.mock(api)
    api.get(list.api, list.reply)
    if (list.role) await signIn(page, list.role)
    await page.goto(list.path)
    await expect(pager(page)).toBeVisible()
    await next(page).click()
    await expect(page).toHaveURL(/[?&]page=2/)
    await expect.poll(() => last(api, list.api)).toMatchObject({ page: '2', pageSize: list.pageSize })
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

test('hợp đồng của nhà đầu tư: mở một hợp đồng ở trang 2 thì vẫn ở trang 2 và giữ từ khoá', async ({ page, api }) => {
  mockInvestor(api)
  const rows = many(45, (n) => contract(n))
  api.get(CONTRACTS, contractListReply(rows, 'Investor'))
  api.get(/^\/api\/contracts\/\d+$/, ({ path }) => contractDetail(rows.find((c) => path.endsWith(`/${c.contractId}`))!))
  api.get(/^\/api\/contracts\/\d+\/file$/, {})
  await signIn(page, 'Investor')
  await page.goto('/investor/contracts?q=HD&page=2')
  await page.getByRole('row').filter({ hasText: 'HD-25' }).getByRole('button', { name: 'Xem', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Hợp đồng HD-25' })).toBeVisible()
  await expect(page).toHaveURL(/id=1025/)
  await expect(page).toHaveURL(/q=HD/)
  await expect(page).toHaveURL(/page=2/)
})

test('mục Quyết toán của một Lô chỉ hỏi bảng của Lô đó', async ({ page, api }) => {
  mockInvestor(api)
  api.get(SETTLEMENTS, settlementSummaryListReply([...many(30, (n) => settlement(n)), settlement(99, { batchCode: RUN, status: 'Proposed' })]))
  await signIn(page, 'Investor')
  await page.goto(lot(RUN, 'settlement'))
  await expect(page.getByRole('link', { name: 'Mở bảng quyết toán' })).toHaveAttribute('href', '/investor/settlements/1099')
  expect(queries(api, SETTLEMENTS)).toEqual([{ batchCode: RUN, pageSize: '1' }])
})

test('đơn của khách: số trên từng mục và việc cần làm tính trên mọi đơn, máy chủ lọc theo mục', async ({ page, api }) => {
  mockCustomer(api)
  // Đơn cần nghiệm thu nằm ngoài trang đầu của danh sách.
  const rows = [
    ...many(24, (n) => order(n, { status: 'Paid' })), orderDelivering,
    ...many(3, (n) => order(30 + n, { status: 'Completed' })),
  ]
  api.get(ORDERS, customerOrderListReply(rows))
  api.get(`/api/preorders/${orderDelivering.orderNo}/deliveries`, deliveriesToAccept)
  await signIn(page, 'Customer')
  await page.goto('/customer')
  await expect(page.getByRole('tab', { name: /Đang xử lý/ })).toHaveText('Đang xử lý25')
  await expect(page.getByRole('tab', { name: /Đã xong/ })).toHaveText('Đã xong3')
  expect(last(api, ORDERS)).toEqual({ state: 'Open', page: '1', pageSize: '20' })
  await expect(page.getByRole('link', { name: /Nghiệm thu chuyến/ })).toBeVisible()
  await expect(page.getByRole('link', { name: new RegExp(`Xem đơn ${shortCode(orderDelivering.orderNo)}`) })).toHaveCount(0)

  await page.getByRole('tab', { name: /Đã xong/ }).click()
  await expect(page.getByRole('link', { name: /Xem đơn PO-M-31/ })).toBeVisible()
  expect(last(api, ORDERS)).toEqual({ state: 'Closed', page: '1', pageSize: '20' })
  await expect(page).toHaveURL(/state=closed/)
})

test('đơn của khách: không còn đơn đang xử lý thì mở mục Tất cả', async ({ page, api }) => {
  mockCustomer(api)
  api.get(ORDERS, customerOrderListReply([order(1, { status: 'Completed' })]))
  await signIn(page, 'Customer')
  await page.goto('/customer')
  await expect(page.getByRole('tab', { name: 'Tất cả' })).toHaveAttribute('aria-selected', 'true')
  await expect(page.getByRole('link', { name: /Xem đơn PO-M-1/ })).toBeVisible()
})

test('giao hàng của khách: chỉ hỏi các đơn đang xử lý', async ({ page, api }) => {
  mockCustomer(api)
  api.get(ORDERS, customerOrderListReply([orderDelivering, order(1, { status: 'Completed' })]))
  api.get(/^\/api\/preorders\/PO-M-\d+\/deliveries$/, noDeliveries(order(1)))
  await signIn(page, 'Customer')
  await page.goto('/customer/deliveries')
  await expect(page.getByRole('tab', { name: /Cần xử lý/ })).toHaveText('Cần xử lý1')
  expect(queries(api, ORDERS)).toEqual([{ state: 'Open', page: '1', pageSize: '100' }])
})

test('trang Lô công khai: mục Đang gọi vốn và loại cua do máy chủ lọc, số Lô là tổng của mọi trang', async ({ page, api }) => {
  mockPublic(api)
  api.get(BATCHES, listReply([...many(30, (n) => lots(n)), batchT], { where: (b, { scope }) => scope !== 'funding' || b.status === 'Funding' }))
  await page.goto('/batches')
  await expect(page.getByRole('heading', { name: '31 lô đang mở' })).toBeVisible()
  await page.getByRole('tab', { name: 'Đang gọi vốn' }).click()
  await expect(page.getByRole('heading', { name: '30 lô đang gọi vốn' })).toBeVisible()
  expect(last(api, BATCHES)).toEqual({ scope: 'funding', page: '1', pageSize: '24' })
  await page.getByLabel('Loại cua').selectOption('RoeCrab')
  await expect.poll(() => last(api, BATCHES)).toEqual({ scope: 'funding', crabType: 'RoeCrab', page: '1', pageSize: '24' })
  await expect(page).toHaveURL(/filter=funding/)
  await expect(page).toHaveURL(/crabType=RoeCrab/)
})
