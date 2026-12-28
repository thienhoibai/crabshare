/* Lọc nhiều tiêu chí cùng lúc trên các danh sách: từ khoá, khoảng ngày và bộ lọc riêng đều gửi lên máy chủ trong một lần gọi. */
import { dateFromNow, expect, signIn, test, type Api, type Page, type Role } from './support/app'
import { mockAdmin } from './support/admin'
import { mockCustomer, orderPending } from './support/customer'
import { contracts, mockInvestor } from './support/investor'
import { mockOperator, noDevReload, orderToShip } from './support/operator'
import {
  adjustmentListReply, claimListReply, contractListReply, customerOrderListReply, inReviewStatus, instructionListReply, listReply, operatorAlertListReply,
  operatorOrderListReply, supplierPaymentListReply,
} from './support/lists'

/** Lần gọi gần nhất của danh sách; bỏ qua lần chỉ hỏi số đếm (pageSize=1) và lần lấy việc cần làm (pageSize=100). */
const last = (api: Api, path: string) =>
  api.sent('GET', path).map((c) => c.query).filter((q) => !['1', '100'].includes(q.pageSize ?? q.PageSize)).at(-1)!
const dmy = (iso: string) => iso.split('-').reverse().join('/')
const from = dateFromNow(-30)
const to = dateFromNow(-2)

async function fillDates(page: Page, group: string) {
  const range = page.getByRole('group', { name: group })
  await range.getByLabel('Từ ngày').fill(dmy(from))
  await range.getByLabel('Đến ngày').fill(dmy(to))
}

type Pick = { label: string; option: string; query: Record<string, string> }
const LISTS: { role: Role; path: string; api: string; box: string; dates: string; picks?: Pick[]; reply: Parameters<Api['get']>[1] }[] = [
  {
    role: 'PlatformAdmin', path: '/admin/batches', api: '/api/admin/batches', box: 'Tìm Lô', dates: 'Ngày nhận cua', reply: listReply([]),
    picks: [
      { label: 'Loại cua', option: 'Cua gạch', query: { crabType: 'RoeCrab' } },
      { label: 'Trạng thái', option: 'Thanh lý sớm', query: { status: 'Liquidating' } },
      { label: 'Phương thức', option: 'Lô P · góp vốn', query: { batchMode: 'P' } },
    ],
  },
  {
    role: 'PlatformAdmin', path: '/admin/finance', api: '/api/admin/payment-instructions', box: 'Tìm lệnh chi', dates: 'Ngày lập', reply: instructionListReply([]),
    picks: [{ label: 'Lọc theo loại lệnh chi', option: 'Hoàn tiền', query: { type: 'Refund' } }],
  },
  {
    role: 'PlatformAdmin', path: '/admin/finance?tab=unmatched', api: '/api/admin/payments/unmatched', box: 'Tìm giao dịch', dates: 'Ngày tiền vào', reply: listReply([]),
    picks: [{ label: 'Phân loại', option: 'Sẽ hoàn', query: { matchStatus: 'LatePayment' } }],
  },
  { role: 'PlatformAdmin', path: '/admin/supplier-payments', api: '/api/admin/supplier-payments', box: 'Tìm chứng từ trả vựa', dates: 'Ngày trả', reply: supplierPaymentListReply([]) },
  { role: 'PlatformAdmin', path: '/admin/supplier-payments?tab=adjustments', api: '/api/admin/supplier-adjustments', box: 'Tìm điều chỉnh công nợ', dates: 'Ngày gửi', reply: adjustmentListReply([]) },
  { role: 'PlatformAdmin', path: '/admin/intake-exceptions', api: '/api/admin/intake-exceptions', box: 'Tìm hồ sơ ngoại lệ', dates: 'Ngày gửi', reply: listReply([], { where: inReviewStatus }) },
  { role: 'PlatformAdmin', path: '/admin/holding-extensions', api: '/api/admin/holding-extensions', box: 'Tìm đề nghị gia hạn', dates: 'Ngày gửi', reply: listReply([]) },
  {
    role: 'PlatformAdmin', path: '/admin/claims', api: '/api/admin/claims', box: 'Tìm khiếu nại', dates: 'Ngày gửi', reply: claimListReply([]),
    picks: [{ label: 'Vấn đề', option: 'Cua chết', query: { issueType: 'Dead' } }],
  },
  { role: 'PlatformAdmin', path: '/admin/users?tab=kyc', api: '/api/admin/kyc-checks', box: 'Tìm lần kiểm tra', dates: 'Ngày kiểm tra', reply: listReply([]) },
  {
    role: 'OperatorMember', path: '/operator/alerts', api: '/api/operators/me/alerts/paged', box: 'Tìm cảnh báo', dates: 'Ngày phát sinh', reply: operatorAlertListReply([]),
    picks: [
      { label: 'Loại cảnh báo', option: 'Chất lượng nước', query: { type: 'WaterQuality' } },
      { label: 'Mức độ', option: 'Cao', query: { severity: 'High' } },
    ],
  },
  { role: 'OperatorMember', path: '/operator/preorders', api: '/api/operators/me/preorders', box: 'Tìm đơn đặt trước', dates: 'Ngày đặt', reply: operatorOrderListReply([orderToShip]) },
  { role: 'Customer', path: '/customer', api: '/api/preorders', box: 'Tìm đơn', dates: 'Ngày đặt', reply: customerOrderListReply([orderPending]) },
]

const MOCKS: Partial<Record<Role, (api: Api) => void>> = {
  PlatformAdmin: (api) => {
    mockAdmin(api)
    api.get('/api/admin/shipment-returns', [])
    api.get('/api/admin/tranche-cancellations', [])
    api.get('/api/admin/crab-returns', [])
    // Trang hai tab hỏi thêm số đếm của tab kia.
    api.get('/api/admin/payments/unmatched', listReply([]))
    api.get('/api/admin/supplier-payments', supplierPaymentListReply([]))
    api.get('/api/admin/supplier-adjustments', adjustmentListReply([]))
  },
  OperatorMember: mockOperator, Customer: mockCustomer,
}

for (const list of LISTS) {
  test(`${list.path}: từ khoá, khoảng ngày và bộ lọc riêng cộng dồn; Bỏ lọc thì về ban đầu`, async ({ page, api }) => {
    MOCKS[list.role]!(api)
    api.get(list.api, list.reply)
    await noDevReload(page)
    await signIn(page, list.role)
    await page.goto(list.path)
    const clear = page.getByRole('button', { name: 'Bỏ lọc' })
    await expect(page.getByLabel(list.box, { exact: true })).toBeVisible()
    await expect(clear).toHaveCount(0)
    const start = last(api, list.api)

    for (const pick of list.picks ?? []) await page.getByLabel(pick.label, { exact: true }).selectOption({ label: pick.option })
    await fillDates(page, list.dates)
    await page.getByLabel(list.box, { exact: true }).fill('dam doi nam can')
    const all = Object.assign({ q: 'dam doi nam can', from, to, page: '1' }, ...(list.picks ?? []).map((p) => p.query))
    await expect.poll(() => last(api, list.api)).toMatchObject(all)
    // Tải lại thì các ô vẫn giữ tiêu chí theo đường dẫn.
    await page.reload()
    await expect(page.getByRole('group', { name: list.dates }).getByLabel('Từ ngày')).toHaveValue(dmy(from))
    await expect.poll(() => last(api, list.api)).toMatchObject(all)

    await clear.click()
    await expect.poll(() => last(api, list.api)).toEqual(start)
    await expect(clear).toHaveCount(0)
    await expect(page.getByLabel(list.box, { exact: true })).toHaveValue('')
    await expect(page.getByRole('group', { name: list.dates }).getByLabel('Đến ngày')).toHaveValue('')
    expect(api.writes()).toEqual([])
  })
}

test('khiếu nại của người nuôi: lọc theo vấn đề và ngày gửi, tìm không ra vẫn còn bộ lọc để sửa', async ({ page, api }) => {
  mockOperator(api)
  const CLAIMS = '/api/operators/me/claims/paged'
  api.get(CLAIMS, ({ query }) => ({ items: [], page: 1, pageSize: Number(query.pageSize ?? 20), total: 0, waiting: 0, running: 1, statuses: [{ status: 'Open', count: 1 }] }))
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto('/operator/claims')
  await page.getByLabel('Vấn đề', { exact: true }).selectOption({ label: 'Giao trễ' })
  await fillDates(page, 'Ngày gửi')
  await expect.poll(() => last(api, CLAIMS)).toEqual({ status: 'Open', issueType: 'Late', from, to, page: '1', pageSize: '20' })
  await expect(page.getByText('Không có khiếu nại nào khớp.')).toBeVisible()
  await page.getByRole('button', { name: 'Bỏ lọc' }).click()
  await expect(page.getByText('Không có khiếu nại nào ở mục này.')).toBeVisible()
})

test('chuyển giữa hai mục trả vựa thì bỏ khoảng ngày cũ, vì mỗi mục tính theo một ngày khác', async ({ page, api }) => {
  MOCKS.PlatformAdmin!(api)
  await signIn(page, 'PlatformAdmin')
  await page.goto(`/admin/supplier-payments?from=${from}&to=${to}`)
  await expect.poll(() => last(api, '/api/admin/supplier-payments')).toMatchObject({ from, to })
  await page.getByRole('tab', { name: /Điều chỉnh công nợ/ }).click()
  await expect.poll(() => last(api, '/api/admin/supplier-adjustments')).toEqual({ status: 'PendingReview', page: '1', pageSize: '20' })
  await expect(page).not.toHaveURL(/from=/)
})

test('khoảng ngày ngược hoặc ngày không có thật thì báo ngay tại ô, không gửi lên máy chủ', async ({ page, api }) => {
  MOCKS.PlatformAdmin!(api)
  api.get('/api/admin/batches', listReply([]))
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/batches')
  const range = page.getByRole('group', { name: 'Ngày nhận cua' })
  await range.getByLabel('Từ ngày').fill(dmy(to))
  await expect.poll(() => last(api, '/api/admin/batches')).toMatchObject({ from: to })
  const before = api.sent('GET', '/api/admin/batches').length

  await range.getByLabel('Đến ngày').fill(dmy(from))
  await expect(range.getByText('Từ ngày phải trước hoặc trùng đến ngày')).toBeVisible()
  await range.getByLabel('Đến ngày').fill('31/02/2026')
  await expect(range.getByText('Ngày không đúng, nhập dạng ngày/tháng/năm')).toBeVisible()
  expect(api.sent('GET', '/api/admin/batches')).toHaveLength(before)

  await range.getByLabel('Đến ngày').fill(dmy(to))
  await expect.poll(() => last(api, '/api/admin/batches')).toMatchObject({ from: to, to })
  await expect(range.locator('.op-field__error')).toHaveCount(0)
})

test('cảnh báo của Quản trị: thêm loại cảnh báo và ngày phát sinh, đổi bộ lọc thì về trang 1', async ({ page, api }) => {
  MOCKS.PlatformAdmin!(api)
  const LIST = '/api/admin/alerts'
  api.get(LIST, ({ query }) => ({ items: [], page: Number(query.Page ?? 1), pageSize: Number(query.PageSize ?? 20), total: 45 }))
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/alerts')
  await page.getByRole('button', { name: 'Trang sau' }).click()
  await expect.poll(() => last(api, LIST)).toMatchObject({ Page: '2' })
  await page.getByLabel('Lọc theo loại cảnh báo').selectOption({ label: 'Cua chết nhiều' })
  await page.getByLabel('Lọc theo mức độ').selectOption({ label: 'Cao' })
  await fillDates(page, 'Ngày phát sinh')
  await expect.poll(() => last(api, LIST)).toEqual({ Status: 'Escalated', Severity: 'High', Type: 'Mortality', From: from, To: to, Page: '1', PageSize: '20' })
  await page.getByRole('button', { name: 'Bỏ lọc' }).click()
  await expect(page.getByRole('button', { name: 'Bỏ lọc' })).toHaveCount(0)
  await expect(page.getByLabel('Lọc theo loại cảnh báo')).toHaveValue('')
  await expect(page.getByLabel('Lọc theo mức độ')).toHaveValue('')
  await expect(page.getByRole('group', { name: 'Ngày phát sinh' }).getByLabel('Từ ngày')).toHaveValue('')
})

test('bằng chứng: người thẩm định và người nuôi lọc theo ngày nhận ảnh', async ({ page, api }) => {
  MOCKS.PlatformAdmin!(api)
  api.get('/api/review/evidence', { items: [], page: 1, pageSize: 20, total: 0 })
  await signIn(page, 'EvidenceReviewer')
  await page.goto('/admin/evidence')
  await fillDates(page, 'Ngày nhận')
  await expect.poll(() => last(api, '/api/review/evidence')).toEqual({ Status: 'Flagged', From: from, To: to, Page: '1', PageSize: '20' })
  await expect(page.getByText('Không có bằng chứng nào khớp')).toBeVisible()
})

test('ảnh cần giải trình: người nuôi lọc theo ngày nhận ảnh', async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto('/operator/evidence')
  await fillDates(page, 'Ngày nhận')
  await expect.poll(() => last(api, '/api/operators/me/evidence')).toEqual({ status: 'Flagged', from, to, page: '1', pageSize: '20' })
})

test('hợp đồng của nhà đầu tư: lọc theo chữ ký còn thiếu, không có dòng nào thì không báo là chưa có hợp đồng', async ({ page, api }) => {
  mockInvestor(api)
  const CONTRACTS = '/api/me/contracts/paged'
  api.get(CONTRACTS, contractListReply([{ ...contracts[1], status: 'FullySigned' }], 'Investor'))
  await signIn(page, 'Investor')
  await page.goto('/investor/contracts')
  const sign = page.getByLabel('Chữ ký', { exact: true })
  await expect(sign.getByRole('option')).toHaveText(['Mọi trạng thái ký', 'Chờ tôi ký hoặc chuyển khoản', 'Chờ người nuôi', 'Đủ chữ ký'])
  await sign.selectOption({ label: 'Đủ chữ ký' })
  await expect.poll(() => last(api, CONTRACTS)).toEqual({ group: 'Done', page: '1', pageSize: '20' })
  await expect(page.getByText(contracts[1].contractNo).first()).toBeVisible()
  await sign.selectOption({ label: 'Chờ tôi ký hoặc chuyển khoản' })
  await expect.poll(() => last(api, CONTRACTS)).toEqual({ group: 'AwaitingMe', page: '1', pageSize: '20' })
  await expect(page.getByText('Không có hợp đồng nào khớp')).toBeVisible()
  await expect(page.getByText('Bạn chưa có hợp đồng nào')).toHaveCount(0)
})

test('trên điện thoại thanh lọc nhiều tiêu chí không làm trang tràn ngang', async ({ page, api }) => {
  MOCKS.PlatformAdmin!(api)
  api.get('/api/admin/batches', listReply([]))
  await signIn(page, 'PlatformAdmin')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(`/admin/batches?from=${from}&to=${to}&crabType=RoeCrab`)
  await expect(page.getByRole('button', { name: 'Bỏ lọc' })).toBeVisible()
  await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})
