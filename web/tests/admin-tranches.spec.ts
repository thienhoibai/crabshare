/* Quản trị duyệt giải ngân theo mốc (/admin/tranches): duyệt, yêu cầu giải trình, dừng chi, kết luận mốc giữa vụ bị vướng.
   Kiểm tra một dòng mốc hiện gì (điều kiện mở mốc, số tiền, tiến trình), hộp xác nhận và đúng lời gọi đã gửi. */
import type { TrancheDecisionRequest } from '../src/shared/api/api.gen'
import { PNG, daysFromNow, expect, file, photo, reply, signIn, test, vnd, type Api, type Page } from './support/app'
import {
  fact, mockAdmin, overdueTranche, plannedTranche, releasedTranche, requestedTranche, requestedTranche2, shownDate, shownDateTime,
  tranches, type DisbursementTranche,
} from './support/admin'
import { trancheListReply } from './support/lists'

const LIST = '/api/admin/tranches'

/** Danh sách mốc có trạng thái: test đổi một mốc khi máy chủ nhận quyết định, lần tải lại sau đó trả bản mới. */
function serveTranches(api: Api, start: DisbursementTranche[] = tranches) {
  const state = { rows: start }
  api.get(LIST, trancheListReply(() => state.rows))
  const change = (id: number, patch: Partial<DisbursementTranche>) => {
    state.rows = state.rows.map((t) => (t.trancheId === id ? { ...t, ...patch } : t))
    return state.rows.find((t) => t.trancheId === id)!
  }
  return { state, change }
}

const row = (page: Page, t: DisbursementTranche) => page.getByRole('row').filter({ hasText: t.batchCode })

test.beforeEach(async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
})

test('hàng chờ xử lý: mỗi mốc hiện Lô, điều kiện mở mốc, số tiền, tiến trình và trạng thái', async ({ page, api }) => {
  await page.goto('/admin/tranches')
  await expect(page.getByRole('heading', { name: 'Duyệt giải ngân', level: 1 })).toBeVisible()
  await expect(page.getByRole('tab')).toHaveText(['Trả nhà cung cấp', 'Chờ xử lý3', 'Đã giải ngân', 'Bị dừng chi', 'Chưa tới mốc', 'Đã dừng hẳn'])
  await expect(page.getByRole('tab', { name: 'Chờ xử lý' })).toHaveAttribute('aria-selected', 'true')
  // Mục chờ xử lý không gửi status: máy chủ tự trả các mốc đã xin và các mốc cần giải trình.
  expect(api.sent('GET', LIST).map((c) => c.query)).toEqual([{ page: '1', pageSize: '20' }])

  // Ba con số đầu trang: tiền chờ duyệt chỉ cộng các mốc đã xin.
  await expect(fact(page, 'Chờ duyệt')).toContainText('2')
  await expect(fact(page, 'Tiền chờ duyệt')).toContainText(vnd(requestedTranche.plannedAmount + requestedTranche2.plannedAmount))
  await expect(fact(page, 'Chờ giải trình')).toContainText('1')

  const requested = row(page, requestedTranche)
  await expect(requested).toContainText('Trại cua Tư Bền')
  await expect(requested).toContainText('Mốc 2')
  await expect(requested).toContainText('Có biên bản thăm trại giữa vụ')
  await expect(requested).toContainText(vnd(54_000_000))
  await expect(requested).toContainText(`Xin ${await shownDateTime(page, requestedTranche.requestedAt!)}`)
  await expect(requested.getByText('Đã xin giải ngân')).toBeVisible()
  await expect(requested.getByRole('button')).toHaveText(['Duyệt', 'Giải trình', 'Dừng chi'])

  // Mốc đang chờ giải trình đã quá hạn: chỉ còn dừng chi được.
  const overdue = row(page, overdueTranche)
  await expect(overdue).toContainText('Mốc 3')
  await expect(overdue).toContainText(vnd(18_000_000))
  await expect(overdue.getByText('Cần giải trình')).toBeVisible()
  await expect(overdue.getByText('Quá hạn', { exact: true })).toBeVisible()
  await expect(overdue).toContainText(`Hạn giải trình ${await shownDateTime(page, overdueTranche.explanationDeadline!)}`)
  await expect(overdue.getByRole('button')).toHaveText(['Dừng chi'])

  expect(api.writes()).toEqual([])
})

test('duyệt giải ngân: hộp xác nhận nêu điều kiện và số tiền, gửi release, mốc sang mục đã giải ngân', async ({ page, api }) => {
  const list = serveTranches(api)
  api.post(`${LIST}/${requestedTranche.trancheId}/release`, () =>
    list.change(requestedTranche.trancheId, { status: 'Released', releasedAt: new Date().toISOString(), instructionId: 91, instructionStatus: 'Created' }))

  await page.goto('/admin/tranches')
  await row(page, requestedTranche).getByRole('button', { name: 'Duyệt', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Duyệt giải ngân · mốc 2' })
  await expect(dialog).toContainText('Lô P-2610-02 · Trại cua Tư Bền')
  await expect(fact(dialog, 'Điều kiện mở mốc')).toContainText('Có biên bản thăm trại giữa vụ')
  await expect(fact(dialog, 'Số tiền của mốc')).toContainText(vnd(54_000_000))
  await expect(dialog).toContainText('Lệnh chi được lập. Tiền chỉ đi khi bạn gửi lệnh chi.')
  // Duyệt không cần lý do.
  await expect(dialog.getByRole('textbox')).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Duyệt giải ngân' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã duyệt giải ngân và lập lệnh chi.' })).toBeVisible()
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', `${LIST}/${requestedTranche.trancheId}/release`).map((c) => c.body)).toEqual([null])
  expect(api.writes()).toEqual([`POST ${LIST}/${requestedTranche.trancheId}/release`])

  // Hàng chờ tải lại: còn một mốc chờ duyệt.
  await expect(row(page, requestedTranche)).toHaveCount(0)
  await expect(fact(page, 'Chờ duyệt')).toContainText('1')
  await expect(fact(page, 'Tiền chờ duyệt')).toContainText(vnd(requestedTranche2.plannedAmount))

  await page.getByRole('tab', { name: 'Đã giải ngân' }).click()
  const released = page.getByRole('row').filter({ hasText: 'Mốc 2' })
  await expect(released.getByText('Đã giải ngân')).toBeVisible()
  expect(api.sent('GET', LIST).at(-1)!.query).toEqual({ status: 'Released', page: '1', pageSize: '20' })
  await expect(released).toContainText('Lệnh chi chờ gửi')
  // Tiền chưa đi: bước kế tiếp là gửi lệnh chi của đúng Lô này.
  await expect(released.getByRole('link', { name: 'Gửi lệnh chi' })).toHaveAttribute('href', '/admin/finance?type=Disbursement&batch=P-2610-02')
  await expect(released.getByRole('button')).toHaveCount(0)
})

test('yêu cầu giải trình: lý do từ 5 ký tự, gửi need-explanation, mốc chờ người nuôi bổ sung', async ({ page, api }) => {
  const list = serveTranches(api)
  const deadline = daysFromNow(3)
  api.post(`${LIST}/${requestedTranche.trancheId}/need-explanation`, () =>
    list.change(requestedTranche.trancheId, { status: 'NeedsExplanation', explanationDeadline: deadline }))

  await page.goto('/admin/tranches')
  await row(page, requestedTranche).getByRole('button', { name: 'Giải trình' }).click()
  const dialog = page.getByRole('dialog', { name: 'Yêu cầu giải trình · mốc 2' })
  await expect(dialog).toContainText('Người nuôi có 72 giờ để bổ sung rồi xin lại.')
  await expect(fact(dialog, 'Số tiền của mốc')).toContainText(vnd(54_000_000))
  const submit = dialog.getByRole('button', { name: 'Gửi yêu cầu' })
  await expect(submit).toBeDisabled()
  await dialog.getByLabel('Cần giải trình điều gì').fill('Ảnh')
  await expect(submit).toBeDisabled()
  await dialog.getByLabel('Cần giải trình điều gì').fill('  Thiếu ảnh biên bản thăm trại  ')
  await submit.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã yêu cầu người nuôi giải trình.' })).toBeVisible()
  const body: TrancheDecisionRequest = { reason: 'Thiếu ảnh biên bản thăm trại' }
  expect(api.sent('POST', `${LIST}/${requestedTranche.trancheId}/need-explanation`).map((c) => c.body)).toEqual([body])
  expect(api.writes()).toEqual([`POST ${LIST}/${requestedTranche.trancheId}/need-explanation`])

  const waiting = row(page, requestedTranche)
  await expect(waiting.getByText('Cần giải trình')).toBeVisible()
  await expect(waiting).toContainText(`Hạn giải trình ${await shownDateTime(page, deadline)}`)
  // Còn trong hạn thì chưa gắn nhãn quá hạn; không duyệt được cho tới khi người nuôi xin lại.
  await expect(waiting.getByText('Quá hạn', { exact: true })).toHaveCount(0)
  await expect(waiting.getByRole('button')).toHaveText(['Dừng chi'])
  await expect(fact(page, 'Chờ duyệt')).toContainText('1')
  await expect(fact(page, 'Chờ giải trình')).toContainText('2')
})

test('dừng chi: bắt buộc lý do, gửi block, mốc sang mục bị dừng chi và hết thao tác', async ({ page, api }) => {
  const list = serveTranches(api)
  api.post(`${LIST}/${overdueTranche.trancheId}/block`, () => list.change(overdueTranche.trancheId, { status: 'Blocked' }))

  await page.goto('/admin/tranches')
  await row(page, overdueTranche).getByRole('button', { name: 'Dừng chi' }).click()
  const dialog = page.getByRole('dialog', { name: 'Dừng chi · mốc 3' })
  await expect(dialog).toContainText('Lô P-2609-05 · HTX Phú Tân')
  await expect(dialog).toContainText('Người nuôi không xin lại được mốc này.')
  await expect(fact(dialog, 'Điều kiện mở mốc')).toContainText('Bảng quyết toán được duyệt')
  const submit = dialog.getByRole('button', { name: 'Dừng chi' })
  await expect(submit).toBeDisabled()
  await dialog.getByLabel('Lý do dừng chi').fill('Quá hạn giải trình, không có chứng từ')
  await submit.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã dừng chi mốc giải ngân.' })).toBeVisible()
  const body: TrancheDecisionRequest = { reason: 'Quá hạn giải trình, không có chứng từ' }
  expect(api.sent('POST', `${LIST}/${overdueTranche.trancheId}/block`).map((c) => c.body)).toEqual([body])
  expect(api.writes()).toEqual([`POST ${LIST}/${overdueTranche.trancheId}/block`])
  await expect(row(page, overdueTranche)).toHaveCount(0)
  await expect(fact(page, 'Chờ giải trình')).toContainText('0')

  await page.getByRole('tab', { name: 'Bị dừng chi' }).click()
  const blocked = row(page, overdueTranche)
  await expect(blocked.getByText('Bị dừng chi')).toBeVisible()
  expect(api.sent('GET', LIST).at(-1)!.query).toEqual({ status: 'Blocked', page: '1', pageSize: '20' })
  await expect(blocked.getByRole('button')).toHaveCount(0)
})

test('máy chủ không cho duyệt thì lỗi hiện trong hộp thoại, không kèm số quy tắc, mốc vẫn chờ', async ({ page, api }) => {
  api.post(`${LIST}/${requestedTranche.trancheId}/release`, () =>
    reply(422, { status: 422, code: 'tranche.condition_unmet', detail: 'Điều kiện mốc chưa đạt: chưa có biên bản thăm trại (BR-089).' }))
  await page.goto('/admin/tranches')
  await row(page, requestedTranche).getByRole('button', { name: 'Duyệt', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Duyệt giải ngân · mốc 2' })
  await dialog.getByRole('button', { name: 'Duyệt giải ngân' }).click()
  await expect(dialog.getByText('Điều kiện mốc chưa đạt: chưa có biên bản thăm trại.', { exact: true })).toBeVisible()
  await expect(page.getByRole('status')).toHaveCount(0)

  await dialog.getByRole('button', { name: 'Đóng' }).last().click()
  await expect(dialog).toHaveCount(0)
  await expect(row(page, requestedTranche).getByText('Đã xin giải ngân')).toBeVisible()
  expect(api.writes()).toEqual([`POST ${LIST}/${requestedTranche.trancheId}/release`])
})

test('các mục khác gửi đúng status lên máy chủ và có câu trống riêng', async ({ page, api }) => {
  await page.goto('/admin/tranches')
  await expect(row(page, requestedTranche)).toBeVisible()

  await page.getByRole('tab', { name: 'Đã giải ngân' }).click()
  const released = page.getByRole('row').filter({ hasText: 'Mốc 1' })
  await expect(released).toContainText(`Giải ngân ${await shownDateTime(page, releasedTranche.releasedAt!)}`)
  // Các con số đầu trang chỉ thuộc mục chờ xử lý.
  await expect(page.getByText('Tiền chờ duyệt')).toHaveCount(0)

  // Mốc chưa tới: hiện ngày dự kiến và vì sao người nuôi chưa xin được.
  await page.getByRole('tab', { name: 'Chưa tới mốc' }).click()
  const planned = page.getByRole('row').filter({ hasText: 'Mốc 3' })
  await expect(planned).toContainText(`Dự kiến ${await shownDate(page, plannedTranche.plannedDate!)}`)
  await expect(planned).toContainText('Lô chưa có bảng quyết toán được duyệt')
  await expect(planned.getByRole('button')).toHaveCount(0)

  await page.getByRole('tab', { name: 'Bị dừng chi' }).click()
  await expect(page.getByText('Không có mốc nào bị dừng chi')).toBeVisible()
  await page.getByRole('tab', { name: 'Đã dừng hẳn' }).click()
  await expect(page.getByText('Không có mốc nào đã dừng hẳn')).toBeVisible()

  expect(api.sent('GET', LIST).map((c) => c.query.status)).toEqual([undefined, 'Released', 'Planned', 'Blocked', 'Stopped'])
  expect(api.writes()).toEqual([])
})

test('không còn mốc nào chờ thì báo trống và không hiện con số nào', async ({ page, api }) => {
  serveTranches(api, [releasedTranche])
  await page.goto('/admin/tranches')
  await expect(page.getByText('Không có mốc giải ngân nào chờ duyệt')).toBeVisible()
  await expect(page.getByText('Tiền chờ duyệt')).toHaveCount(0)
  await expect(page.getByRole('tab', { name: 'Chờ xử lý' })).toHaveText('Chờ xử lý')
})

test('mốc 1 có receiptSummary hiển thị tỷ lệ ảnh thả, ngoại lệ và công nợ vựa tách biệt', async ({ page, api }) => {
  serveTranches(api, [{
    ...requestedTranche,
    trancheNo: 1,
    unlockCondition: 'Kiểm đầu vào xong và đã có ảnh thả hộp',
    receiptSummary: {
      fundedQuantity: 40,
      acceptedCount: 40,
      stockPhotoCount: 39,
      approvedExceptionCount: 1,
      pendingExceptionCount: 0,
      missingEvidenceCount: 0,
      openReceiptCount: 0,
      supplierPayablesTotalVnd: 3_500_000,
      opsPartVnd: 1_200_000,
      supplierPayables: [{ supplierPartyId: 10, supplierName: 'Vựa Long Bình', principalVnd: 3_500_000, remainingVnd: 3_500_000 }],
    },
  }])
  await page.goto('/admin/tranches')
  await expect(page.getByText(/Đạt 40\/40 con \(ảnh 39, ngoại lệ 1\) · Nợ vựa 3\.500\.000/)).toBeVisible()
  await page.getByRole('button', { name: 'Duyệt', exact: true }).click()
  const dlg = page.getByRole('dialog', { name: 'Duyệt giải ngân · mốc 1' })
  await expect(dlg.getByText(/Đầu vào & Ảnh thả/)).toBeVisible()
  await expect(dlg.getByText(/Vựa Long Bình: còn nợ 3\.500\.000/)).toBeVisible()
})

test('V2 mốc 1 tách biệt ngân sách đầu vào, hộ nuôi tự bù vượt và giữ nguyên phần vận hành theo kế hoạch', async ({ page, api }) => {
  serveTranches(api, [{
    ...requestedTranche,
    trancheNo: 1,
    plannedAmount: 5_000_000,
    unlockCondition: 'Đủ 40 con đạt kiểm đầu vào và ảnh thả hợp lệ',
    receiptSummary: {
      fundedQuantity: 40,
      acceptedCount: 40,
      stockPhotoCount: 40,
      approvedExceptionCount: 0,
      pendingExceptionCount: 0,
      missingEvidenceCount: 0,
      openReceiptCount: 0,
      supplierPayablesTotalVnd: 4_200_000,
      opsPartVnd: 1_000_000,
      seedBudgetVnd: 4_000_000,
      netPayableVnd: 4_200_000,
      operatorOverageVnd: 200_000,
      underBudgetVnd: 0,
      plannedRemainingAfterSeedVnd: 1_000_000,
      isProvisional: false,
      supplierPayables: [{ supplierPartyId: 10, supplierName: 'Vựa Long Bình', principalVnd: 4_200_000, remainingVnd: 4_200_000 }],
    },
  }])
  await page.goto('/admin/tranches')
  await page.getByRole('button', { name: 'Duyệt', exact: true }).click()
  const dlg = page.getByRole('dialog', { name: 'Duyệt giải ngân · mốc 1' })
  await expect(dlg.getByText(/Ngân sách 4\.000\.000\s.*Tự bù vượt 200\.000\s.*Vận hành bảo toàn 1\.000\.000/)).toBeVisible()
})

/* ---------- Kết luận mốc giữa vụ bị vướng ---------- */

const PHOTO_LOST = 'Ảnh đã chốt lúc gửi của 1 hộp không còn hợp lệ: 0001.'
const PROOF_URL = `${LIST}/${requestedTranche.trancheId}/conclusions/905/file`
const asked = { action: 'request', at: daysFromNow(-3), reason: null, accepted: null, byName: 'Nguyễn Văn Năm', fileUrl: null }
const blockedTranche: DisbursementTranche = {
  ...requestedTranche, milestoneKind: 'MidCycle', status: 'Blocked', blockedReason: 'Đợt này đã bị dừng chi. Lý do: Ảnh hộp 0001 bị bác',
  conclusion: { issues: [PHOTO_LOST], cannotAccept: null, evidenceRequired: true },
  history: [asked, { action: 'block', at: daysFromNow(-2), reason: 'Ảnh hộp 0001 bị bác', accepted: null, byName: 'Đỗ Quang Huy', fileUrl: null }],
}
const conclude = (page: Page) => page.getByRole('dialog', { name: 'Kết luận · mốc 2' })

test('kết luận đủ căn cứ: thấy chỗ vướng và lịch sử, phải kèm tệp chứng cứ, mốc trở về hàng chờ duyệt', async ({ page, api }) => {
  const list = serveTranches(api, [blockedTranche])
  const grounds = 'Đã đối chiếu ảnh gốc trên máy chụp'
  api.post(`${LIST}/${blockedTranche.trancheId}/conclude`, () => list.change(blockedTranche.trancheId, {
    status: 'Requested', conclusion: null, blockedReason: null,
    history: [...blockedTranche.history!, { action: 'conclude', at: daysFromNow(0), reason: grounds, accepted: true, byName: 'Đỗ Quang Huy', fileUrl: PROOF_URL }],
  }))

  await page.goto('/admin/tranches')
  await expect(page.getByRole('tab', { name: 'Chờ xử lý' })).toHaveText('Chờ xử lý1')
  await expect(fact(page, 'Chờ kết luận')).toContainText('1')
  const waiting = row(page, blockedTranche)
  await expect(waiting.getByText('Bị dừng chi', { exact: true })).toBeVisible()
  await expect(waiting).toContainText('Lý do: Ảnh hộp 0001 bị bác')
  await expect(waiting.getByRole('button')).toHaveText(['Kết luận'])

  await waiting.getByRole('button', { name: 'Kết luận' }).click()
  const dialog = conclude(page)
  await expect(dialog).toContainText(PHOTO_LOST)
  await expect(fact(dialog, 'Số tiền của mốc')).toContainText(vnd(54_000_000))
  const steps = dialog.getByRole('listitem').filter({ hasText: 'Dừng chi' })
  await expect(steps).toContainText('Ảnh hộp 0001 bị bác')
  await expect(steps).toContainText('Đỗ Quang Huy')
  await expect(steps).toContainText(await shownDateTime(page, blockedTranche.history![1].at))

  const submit = dialog.getByRole('button', { name: 'Kết luận' })
  await dialog.getByLabel('Căn cứ kết luận').fill(`  ${grounds}  `)
  await expect(submit).toBeDisabled()
  await dialog.getByText(/^Đủ căn cứ/).click()
  // Hồ sơ còn chỗ vướng: chưa có tệp thì chưa gửi được.
  await expect(submit).toBeDisabled()
  await dialog.getByLabel(/^Tệp chứng cứ/).setInputFiles(photo('doi-soat.png'))
  await submit.click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã kết luận đủ căn cứ. Mốc trở lại hàng chờ duyệt.' })).toBeVisible()
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', `${LIST}/${blockedTranche.trancheId}/conclude`).map((c) => c.body)).toEqual([
    { accepted: 'true', reason: grounds, file: 'file:doi-soat.png' },
  ])
  // Kết luận không phải là duyệt chi: vẫn còn bước Duyệt.
  await expect(row(page, blockedTranche).getByText('Đã xin giải ngân')).toBeVisible()
  await expect(row(page, blockedTranche).getByRole('button')).toHaveText(['Duyệt', 'Giải trình', 'Dừng chi'])
  // Người duyệt đọc được căn cứ đã kết luận trước khi bấm Duyệt.
  await row(page, blockedTranche).getByRole('button', { name: 'Duyệt' }).click()
  const accepted = page.getByRole('dialog', { name: 'Duyệt giải ngân · mốc 2' }).getByRole('listitem')
  await expect(accepted).toContainText('Kết luận đủ căn cứ')
  await expect(accepted).toContainText(grounds)
  await expect(accepted.getByRole('button', { name: 'Xem tệp chứng cứ' })).toBeVisible()
})

test('kết luận dừng hẳn: không bắt buộc tệp, mục Đã dừng hẳn xem lại được lý do, người kết luận và tệp', async ({ page, api }) => {
  const list = serveTranches(api, [blockedTranche])
  const reason = 'Không có ảnh gốc để đối chiếu'
  api.post(`${LIST}/${blockedTranche.trancheId}/conclude`, () => list.change(blockedTranche.trancheId, {
    status: 'Stopped', conclusion: null, blockedReason: `Quản trị viên đã kết luận dừng hẳn đợt này. Lý do: ${reason}`,
    history: [...blockedTranche.history!, { action: 'conclude', at: daysFromNow(0), reason, accepted: false, byName: 'Đỗ Quang Huy', fileUrl: PROOF_URL }],
  }))
  api.get(PROOF_URL, () => file(PNG, 'image/png'))

  await page.goto('/admin/tranches')
  await row(page, blockedTranche).getByRole('button', { name: 'Kết luận' }).click()
  const dialog = conclude(page)
  await dialog.getByText(/^Không đạt, dừng hẳn/).click()
  await expect(dialog).toContainText('Không mở lại được')
  await dialog.getByLabel('Căn cứ kết luận').fill(reason)
  await dialog.getByRole('button', { name: 'Kết luận' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã kết luận dừng hẳn mốc giải ngân.' })).toBeVisible()
  expect(api.sent('POST', `${LIST}/${blockedTranche.trancheId}/conclude`).map((c) => c.body)).toEqual([{ accepted: 'false', reason }])
  await expect(row(page, blockedTranche)).toHaveCount(0)

  await page.getByRole('tab', { name: 'Đã dừng hẳn' }).click()
  const stopped = row(page, blockedTranche)
  await expect(stopped).toContainText(`Lý do: ${reason}`)
  await expect(stopped.getByRole('button')).toHaveText(['Lịch sử'])
  await stopped.getByRole('button', { name: 'Lịch sử' }).click()
  const history = page.getByRole('dialog', { name: 'Lịch sử · mốc 2' })
  const last = history.getByRole('listitem').last()
  await expect(last).toContainText('Kết luận dừng hẳn')
  await expect(last).toContainText(reason)
  await expect(last).toContainText('Đỗ Quang Huy')
  await last.getByRole('button', { name: 'Xem tệp chứng cứ' }).click()
  await expect.poll(() => api.sent('GET', PROOF_URL).length).toBe(1)
})

test('điều kiện khác chưa đạt thì nêu rõ và chỉ kết luận dừng hẳn được', async ({ page, api }) => {
  const cannotAccept = 'Còn công nợ vựa quá hạn 3.500.000 đ chưa trả.'
  serveTranches(api, [{ ...blockedTranche, conclusion: { issues: [], cannotAccept, evidenceRequired: false } }])
  await page.goto('/admin/tranches')
  await row(page, blockedTranche).getByRole('button', { name: 'Kết luận' }).click()
  const dialog = conclude(page)
  await expect(dialog.getByRole('radio', { name: /^Đủ căn cứ/ })).toBeDisabled()
  await expect(dialog).toContainText(cannotAccept)
  await expect(dialog.getByRole('radio', { name: /^Không đạt, dừng hẳn/ })).toBeEnabled()
})

const STUCK: { name: string; tranche: Partial<DisbursementTranche>; status: string; why: string; buttons: string[] }[] = [
  { name: 'ảnh bị bác khi đang chờ duyệt', tranche: { status: 'Requested', conclusion: { issues: [PHOTO_LOST], cannotAccept: null, evidenceRequired: true } }, status: 'Đã xin giải ngân', why: PHOTO_LOST, buttons: ['Kết luận', 'Giải trình'] },
  { name: 'quá hạn giải trình', tranche: { status: 'NeedsExplanation', explanationDeadline: daysFromNow(-1), conclusion: { issues: [], cannotAccept: null, evidenceRequired: false } }, status: 'Quá hạn', why: 'Hạn giải trình', buttons: ['Kết luận'] },
  { name: 'thu hoạch mà chưa gửi', tranche: { status: 'Planned', requestedAt: null, blockedReason: 'Thiếu 1 ngày nhật ký chăm sóc tới mốc (BR-145): 14/12.', conclusion: { issues: ['Thiếu 1 ngày nhật ký'], cannotAccept: null, evidenceRequired: true } }, status: 'Hộ nuôi chưa gửi', why: 'Thiếu 1 ngày nhật ký chăm sóc tới mốc: 14/12.', buttons: ['Kết luận'] },
  { name: 'lệnh chi thất bại sau khi Lô dừng', tranche: { status: 'Released', releasedAt: daysFromNow(-1), instructionId: 90, instructionStatus: 'Failed', conclusion: { issues: [], cannotAccept: 'Lô đã dừng nuôi nên không gửi lại lệnh chi thất bại.', evidenceRequired: false } }, status: 'Đã giải ngân', why: 'Lô đã dừng nuôi nên không gửi lại lệnh chi thất bại.', buttons: ['Kết luận'] },
]
for (const c of STUCK) {
  test(`mốc giữa vụ vướng vì ${c.name}: nằm trong hàng chờ, nêu lý do, có nút Kết luận`, async ({ page, api }) => {
    serveTranches(api, [{ ...blockedTranche, blockedReason: null, ...c.tranche }])
    await page.goto('/admin/tranches')
    const waiting = row(page, blockedTranche)
    await expect(waiting.getByText(c.status, { exact: true })).toBeVisible()
    await expect(waiting).toContainText(c.why)
    await expect(waiting.getByRole('button')).toHaveText(c.buttons)
    // Lệnh thất bại sau khi Lô dừng thì máy chủ không cho gửi lại nên không mời gửi.
    await expect(waiting.getByRole('link', { name: 'Gửi lệnh chi' })).toHaveCount(0)
  })
}
