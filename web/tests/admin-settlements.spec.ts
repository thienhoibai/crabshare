/* Danh sách quyết toán của Quản trị (/admin/settlements): Lô đang bán, chờ quyết toán, đang quyết toán, đã đóng;
   xem điều kiện còn thiếu và tính bảng nháp lần đầu. Các bước sau bảng nháp nằm ở trang chi tiết. */
import type { AdminSettlementSummary, CalculateSettlementRequest, PaymentInstructionResponse } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, vnd, type Page } from './support/app'
import { draftSettlement, mockAdmin, sellingReadiness, settlements, shownDateTime } from './support/admin'
import { instructionListReply, listReply, settlementListReply } from './support/lists'

const [awaiting, proposed, selling, closed] = settlements
const row = (page: Page, s: AdminSettlementSummary) => page.getByRole('row').filter({ hasText: s.batchCode })

/** Một lệnh chi của bảng quyết toán nháp dùng trong các test dưới. */
const payout = (instructionId: number, status: string, over: Partial<PaymentInstructionResponse> = {}): PaymentInstructionResponse => ({
  instructionId, type: 'Payout', amount: 5_000_000, status, batchCode: draftSettlement.batchCode, beneficiary: `Nhà đầu tư ${instructionId}`, contributionId: null,
  orderId: null, trancheId: null, trancheNo: null, settlementLineId: instructionId, note: null, createdAt: '2026-12-07T09:00:00Z', sentAt: null, completedAt: null, ...over,
})

test('hiện tiến độ chi ngay trên bảng; đã gửi hết thì không gửi lại', async ({ page, api }) => {
  const approvedAt = '2026-12-07T09:00:00Z'
  api.get(`/api/admin/settlements/${draftSettlement.settlementId}`, {
    ...draftSettlement, status: 'Approved', approvedAt,
  })
  api.get('/api/admin/payment-instructions', instructionListReply([
    payout(1, 'Succeeded'), payout(2, 'Sent'), payout(3, 'Sent', { type: 'PlatformFee' }), payout(4, 'Succeeded', { type: 'Refund' }),
  ]))
  await page.goto(`/admin/settlements/${draftSettlement.settlementId}`)
  await expect(page.getByRole('heading', { name: `Quyết toán ${draftSettlement.batchTitle}`, level: 1 })).toBeVisible({ timeout: 20_000 })
  await expect(page.getByText('Ngân hàng đang xử lý', { exact: true })).toBeVisible()
  await expect(page.getByText('1/3 lệnh thành công', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi lệnh chi trả' })).toHaveCount(0)
  // Máy chủ tự chọn đúng các lệnh do bảng này lập và đếm theo trạng thái.
  expect(api.sent('GET', '/api/admin/payment-instructions')[0].query).toEqual({ settlementId: String(draftSettlement.settlementId), pageSize: '1' })
})

test('bảng nhiều nhà đầu tư: tiến độ đếm đủ mọi lệnh, danh sách lệnh chi chia trang', async ({ page, api }) => {
  api.get(`/api/admin/settlements/${draftSettlement.settlementId}`, { ...draftSettlement, status: 'Approved', approvedAt: '2026-12-07T09:00:00Z' })
  api.get('/api/admin/payment-instructions', instructionListReply(Array.from({ length: 230 }, (_, i) => payout(i + 1, i === 229 ? 'Created' : 'Succeeded'))))
  await page.goto(`/admin/settlements/${draftSettlement.settlementId}`)
  await expect(page.getByText('229/230 lệnh thành công', { exact: true })).toBeVisible()
  // Lệnh chưa gửi nằm ở trang cuối vẫn được tính: còn nút gửi.
  await expect(page.getByRole('button', { name: 'Gửi lệnh chi trả' })).toBeVisible()
  await page.getByRole('tab', { name: /Lệnh chi/ }).click()
  await expect(page.getByText('1–20 trong 230 lệnh')).toBeVisible()
  await page.getByRole('button', { name: 'Trang sau' }).click()
  await expect(page.getByText('21–40 trong 230 lệnh')).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'Nhà đầu tư 21' })).toBeVisible()
})

test('cua thất thoát hiện riêng với cua chết, kèm số con đã tìm thấy lại cần đối soát', async ({ page, api }) => {
  api.get(`/api/admin/settlements/${draftSettlement.settlementId}`, {
    ...draftSettlement, breakdown: { ...draftSettlement.breakdown, lostCount: 3, lostFoundCount: 1 },
  })
  api.get('/api/admin/payment-instructions', instructionListReply([]))
  await page.goto(`/admin/settlements/${draftSettlement.settlementId}`)
  await page.getByText('Số liệu đối chiếu').click()
  await expect(page.getByText('3 con, 1 con đã tìm thấy lại, cần đối soát')).toBeVisible()
})

test.beforeEach(async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
})

test('Admin xem trước khoản 1 đồng, xác nhận ghép rồi mở đúng bảng quyết toán', async ({ page, api }) => {
  const base = '/api/admin/payments/unmatched'
  const txn = {
    transactionId: 82, providerTxnId: 'BS-82', batchCode: 'QT-82', amount: 1, content: 'Bổ sung',
    matchStatus: 'Unmatched', occurredAt: '2026-12-07T01:00:00Z', receivedAt: '2026-12-07T01:00:00Z',
    paymentRequestReference: null, paymentRequestStatus: null, paymentRequestAmount: null,
  }
  let matched = false
  api.get(base, listReply(() => matched ? [] : [txn]))
  api.get(`${base}/82/orders`, [{ orderNo: 'OD82', totalAmount: 2880000, matchedAmount: 2879999 }])
  api.post(`${base}/82/match`, () => { matched = true; return { orderNo: 'OD82', settlementId: 31 } })
  await page.goto('/admin/finance?tab=unmatched')
  const open = page.getByRole('button', { name: 'Đối soát', exact: true })
  await open.click()
  const dialog = page.getByRole('dialog', { name: 'Đối soát tiền vào' })
  await expect(dialog.getByLabel('Đơn cần ghép')).toHaveValue('OD82')
  await expect(dialog).toContainText(vnd(2879999))
  await dialog.getByText('Đóng', { exact: true }).click()
  expect(api.writes()).toEqual([])
  await open.click()
  await dialog.getByRole('button', { name: 'Xác nhận ghép' }).click()
  await expect(page.getByText('Mọi giao dịch tiền vào đều đã khớp')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mở bảng quyết toán' })).toHaveAttribute('href', '/admin/settlements/31')
  expect(api.sent('POST', `${base}/82/match`).map(c => c.body)).toEqual([{ orderNo: 'OD82' }])
})

test('mỗi Lô hiện trạng thái, bảng quyết toán, doanh thu thực thu, góp ý và đúng một việc kế tiếp', async ({ page, api }) => {
  await page.goto('/admin/settlements')
  await expect(page.getByRole('heading', { name: 'Quyết toán', level: 1 })).toBeVisible()
  await expect(page.getByRole('tab')).toHaveText(['Tất cả', 'Chờ và đang quyết toán2', 'Đang bán', 'Đã đóng'])

  // Lô chờ quyết toán chưa có bảng: việc kế tiếp là tính bảng nháp.
  const first = row(page, awaiting)
  await expect(first).toContainText('HTX Ngọc Hiển')
  await expect(first.getByText('Chờ quyết toán', { exact: true })).toBeVisible()
  await expect(first).toContainText('Chưa tính')
  await expect(first).toContainText(vnd(265_000_000))
  await expect(first.getByRole('button', { name: 'Tính quyết toán' })).toBeVisible()

  // Bảng đang lấy góp ý: hiện hạn góp ý và số góp ý chờ trả lời.
  const second = row(page, proposed)
  await expect(second.getByText('Đang quyết toán', { exact: true })).toBeVisible()
  await expect(second.getByText('Đang lấy góp ý')).toBeVisible()
  await expect(second).toContainText(`Hạn góp ý ${await shownDateTime(page, proposed.feedbackDeadline!)}`)
  await expect(second).toContainText(vnd(310_000_000))
  await expect(second.getByText('2 chờ trả lời')).toBeVisible()
  await expect(second.getByRole('link', { name: 'Làm tiếp' })).toHaveAttribute('href', '/admin/settlements/31')

  // Lô còn đang bán: chưa tính được, chỉ xem còn thiếu điều kiện nào.
  const third = row(page, selling)
  await expect(third.getByText('Đã phân hạng · Đang bán')).toBeVisible()
  await expect(third.getByRole('button')).toHaveText(['Còn thiếu gì'])

  const last = row(page, closed)
  await expect(last).toContainText('Lần tính 1')
  await expect(last.getByRole('link', { name: 'Xem bảng' })).toHaveAttribute('href', '/admin/settlements/12')
  await expect(last.getByRole('button')).toHaveCount(0)

  // Mỗi mục hỏi máy chủ đúng nhóm Lô của nó.
  await page.getByRole('tab', { name: 'Đang bán' }).click()
  await expect(page.getByRole('row')).toHaveCount(2)
  await expect(row(page, selling)).toBeVisible()
  await page.getByRole('tab', { name: 'Đã đóng' }).click()
  await expect(page.getByRole('row')).toHaveCount(2)
  await expect(row(page, closed)).toBeVisible()
  await page.getByRole('tab', { name: 'Chờ và đang quyết toán' }).click()
  await expect(page.getByRole('row')).toHaveCount(3)
  expect(api.sent('GET', '/api/admin/settlements').map((c) => c.query.group)).toEqual([undefined, 'Selling', 'Closed', 'Settling'])
  expect(api.writes()).toEqual([])
})

test('Còn thiếu gì: mở các điều kiện chờ quyết toán của đúng Lô đó', async ({ page, api }) => {
  await page.goto('/admin/settlements')
  await row(page, selling).getByRole('button', { name: 'Còn thiếu gì' }).click()
  const dialog = page.getByRole('dialog', { name: 'Điều kiện chờ quyết toán' })
  await expect(dialog).toContainText(`Lô ${selling.batchCode}`)
  const steps = dialog.getByRole('listitem')
  await expect(steps).toHaveCount(3)
  await expect(steps.nth(0)).toContainText('Mọi con cua đã giao, bán hoặc ghi nhận hao hụt')
  await expect(steps.nth(0)).toContainText('Còn 35 mục')
  await expect(steps.nth(1)).toContainText('Còn 2 mục')
  // Điều kiện đã đạt không kèm số còn thiếu.
  await expect(steps.nth(2)).toContainText('Không còn khiếu nại chưa xử lý')
  await expect(steps.nth(2)).not.toContainText('Còn 0 mục')
  expect(api.sent('GET', `/api/batches/${selling.batchCode}/settlement-readiness`)).toHaveLength(1)
  expect(api.writes()).toEqual([])
})

test('người mua còn nợ: thấy ở điều kiện quyết toán và được nhắc trước khi công bố', async ({ page, api }) => {
  const unpaidDebts = { orders: 1, amount: 1_743_750, payable: true }
  api.get(/^\/api\/batches\/[^/]+\/settlement-readiness$/, { ...sellingReadiness, unpaidDebts })
  await page.goto('/admin/settlements')
  await row(page, selling).getByRole('button', { name: 'Còn thiếu gì' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog.getByRole('listitem')).toHaveCount(3) // khoản nợ không phải điều kiện thứ bảy
  await expect(dialog).toContainText(`Người mua còn nợ ${vnd(1_743_750)} (1 đơn), chưa tính vào doanh thu Lô.`)

  api.get(`/api/admin/settlements/${draftSettlement.settlementId}`, draftSettlement)
  await page.goto(`/admin/settlements/${draftSettlement.settlementId}`)
  await page.getByRole('button', { name: 'Công bố bảng' }).click()
  await expect(dialog).toContainText(`Công bố rồi thì họ không trả được trên web nữa. Còn ${vnd(1_743_750)} không vào doanh thu Lô.`)
  await expect(dialog.getByRole('button', { name: 'Công bố' })).toBeEnabled()

  // Người mua góp vốn vào Lô: khoản nợ trừ vào tiền chia, hiện thành cột riêng.
  const [first, ...rest] = draftSettlement.lines
  api.get(`/api/admin/settlements/${draftSettlement.settlementId}`, { ...draftSettlement, lines: [{ ...first, debtOffset: 1_500_000 }, ...rest] })
  await page.reload()
  await page.getByRole('tab', { name: /^Nhà đầu tư/ }).click()
  await expect(page.getByRole('columnheader', { name: 'Trừ tiền cua còn nợ' })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: first.investorName })).toContainText(vnd(-1_500_000))
  await page.getByRole('button', { name: 'Công bố bảng' }).click()
  await expect(dialog).toContainText(`Bảng này đã trừ ${vnd(1_500_000)} vào tiền chia của họ. Còn ${vnd(243_750)} không vào doanh thu Lô.`)
  expect(api.writes()).toEqual([])
})

test('tính quyết toán: xác nhận rồi gửi lệnh tính bảng nháp và mở bảng vừa tính', { tag: '@smoke' }, async ({ page, api }) => {
  const calculate = `/api/admin/batches/${awaiting.batchCode}/settlements`
  api.post(calculate, draftSettlement)
  await page.goto('/admin/settlements')
  await row(page, awaiting).getByRole('button', { name: 'Tính quyết toán' }).click()
  const dialog = page.getByRole('dialog', { name: 'Tính bảng quyết toán nháp' })
  await expect(dialog).toContainText(`${awaiting.batchCode} · HTX Ngọc Hiển`)
  await expect(dialog).toContainText('Bảng nháp chỉ bạn thấy, tính lại được cho tới khi duyệt.')
  await dialog.getByRole('button', { name: 'Tính quyết toán' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tính bảng quyết toán nháp.' })).toBeVisible()
  const body: CalculateSettlementRequest = { taxWithholdingPct: 0 }
  expect(api.sent('POST', calculate).map((c) => c.body)).toEqual([body])
  expect(api.writes()).toEqual([`POST ${calculate}`])

  // Sang thẳng bảng vừa tính: bản nháp, việc kế tiếp là công bố.
  await expect(page).toHaveURL(new RegExp(`/admin/settlements/${draftSettlement.settlementId}$`))
  await expect(page.getByRole('heading', { name: `Quyết toán ${draftSettlement.batchTitle}`, level: 1 })).toBeVisible()
  await expect(page.getByRole('main').getByText('Bảng nháp', { exact: true })).toBeVisible()
  await expect(page.getByRole('row').filter({ hasText: 'Phần chia cho nhà đầu tư' })).toContainText(vnd(draftSettlement.distributable))
  await expect(page.getByRole('button', { name: 'Công bố bảng' })).toBeVisible()
})

test('máy chủ không tính được thì báo lỗi trong hộp xác nhận và ở lại danh sách', async ({ page, api }) => {
  api.post(`/api/admin/batches/${awaiting.batchCode}/settlements`, () =>
    reply(409, { status: 409, code: 'settlement.locked', detail: 'Bảng quyết toán của Lô đã được duyệt (BR-206).' }))
  await page.goto('/admin/settlements')
  await row(page, awaiting).getByRole('button', { name: 'Tính quyết toán' }).click()
  const dialog = page.getByRole('dialog', { name: 'Tính bảng quyết toán nháp' })
  await dialog.getByRole('button', { name: 'Tính quyết toán' }).click()
  await expect(dialog.getByText('Bảng quyết toán của Lô đã được duyệt.', { exact: true })).toBeVisible()
  await expect(page).toHaveURL(/\/admin\/settlements$/)
})


test('duyệt bị chặn khi còn giao dịch chưa khớp, đối soát xong mới được gửi chi và đóng lô', async ({ page, api }) => {
  const base = `/api/admin/settlements/${draftSettlement.settlementId}`
  api.get('/api/admin/payment-instructions', instructionListReply([]))
  let settlement = {
    ...draftSettlement, status: 'Proposed', feedbackDeadline: '2020-01-01T00:00:00Z',
    breakdown: { ...draftSettlement.breakdown, collectedDeliveryFees: 200_000 },
  }
  api.get(base, () => settlement)
  const reason = 'Chưa thể duyệt quyết toán. Còn 1 giao dịch của lô chưa khớp.'
  api.post(`${base}/approve`, () => reply(422, { status: 422, code: 'settlement.not_ready', detail: reason }))
  await page.goto(`/admin/settlements/${settlement.settlementId}`)
  await page.getByRole('button', { name: 'Duyệt quyết toán' }).click()
  const review = page.getByRole('dialog', { name: 'Duyệt bảng quyết toán' })
  await expect(review).toContainText(vnd(303_200_000))
  await review.getByRole('button', { name: 'Duyệt và khoá số liệu' }).click()
  await expect(review.getByText(reason)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi lệnh chi trả' })).toHaveCount(0)

  api.post(`${base}/approve`, () => {
    settlement = { ...settlement, status: 'Approved' }
    return settlement
  })
  api.post(`${base}/send-payouts`, () => {
    settlement = { ...settlement, status: 'Closed', batchStatus: 'Closed' }
    return settlement
  })
  await review.getByRole('button', { name: 'Duyệt và khoá số liệu' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Các lệnh chi đang chờ gửi' })).toBeVisible()
  await page.getByRole('button', { name: 'Gửi lệnh chi trả' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Gửi mọi lệnh còn chờ' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Lô đã đóng.' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi lệnh chi trả' })).toHaveCount(0)
  expect(api.sent('POST', `${base}/send-payouts`)).toHaveLength(1)
})

test('chưa có Lô nào tới giai đoạn quyết toán thì báo trống', async ({ page, api }) => {
  api.get('/api/admin/settlements', settlementListReply([]))
  await page.goto('/admin/settlements')
  await expect(page.getByText('Chưa có Lô nào tới giai đoạn quyết toán')).toBeVisible()
  await page.getByRole('tab', { name: 'Đã đóng' }).click()
  await expect(page.getByText('Chưa có Lô nào đã đóng')).toBeVisible()
})
