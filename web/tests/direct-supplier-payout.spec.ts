/* CrabShare trả tiền cua thẳng cho nhà cung cấp: hộ nuôi khai tài khoản khi gửi duyệt, Admin xác minh, Admin chuyển tiền sau khi QC nhận xong. */
import type { SupplierAccountResponse, SupplierAccountView, SupplierPayoutResponse } from '../src/shared/api/api.gen'
import { daysFromNow, expect, paged, signIn, test, vnd } from './support/app'
import { mockAdmin, pendingBatch, pendingDetail } from './support/admin'
import { batchDraft, batchRaising, mockOperator, noDevReload } from './support/operator'

const DRAFT = batchDraft.batchCode
const direct = { seedPayoutMode: 'DirectToSupplier', sourcingPolicy: 'CreditA1', payablePolicyVersion: 2 }

const account = (extra: Partial<SupplierAccountView> = {}): SupplierAccountView => ({
  payoutAccountId: 71, bankCode: 'VCB', accountNo: '••••6789', accountHolderName: 'VUA CUA NAM CAN', state: 'Pending', nameMatches: true, reviewNote: null,
  updatedAt: daysFromNow(0), ...extra,
})
const supplier = (extra: Partial<SupplierAccountResponse> = {}): SupplierAccountResponse => ({
  partyId: 10, supplierName: 'Vựa cua Năm Căn', representative: null, verified: null, proposed: null, ...extra,
})
const payout = (extra: Partial<SupplierPayoutResponse> = {}): SupplierPayoutResponse => ({
  poNo: 'PO-1', batchCode: 'P-2611-04', batchTitle: 'Cua gạch Năm Căn tháng 12', operatorName: 'HTX Năm Căn', supplierPartyId: 10, supplierName: 'Vựa cua Năm Căn',
  status: 'Ready', acceptedCount: 600, acceptedWeightKg: 138.4, netPayableVnd: 44_288_000, seedBudgetVnd: 43_200_000, amountVnd: 43_200_000,
  operatorOverageVnd: 1_088_000, underBudgetVnd: 0, intakeFinalizedAt: daysFromNow(-2), dueAt: daysFromNow(-1), isLate: true, blockedReason: null,
  bankCode: 'VCB', accountNo: '0071000456789', accountHolderName: 'VUA CUA NAM CAN', instructionId: null, paidAt: null, ...extra,
})

test.describe('hộ nuôi', () => {
  test.beforeEach(async ({ page, api }) => {
    mockOperator(api)
    await noDevReload(page)
    await signIn(page, 'OperatorMember')
  })

  test('khai tài khoản nhà cung cấp ở bước gửi duyệt; chưa khai thì chưa đủ điều kiện gửi', async ({ page, api }) => {
    const state = { account: supplier() }
    api.get(`/api/operators/me/batches/${DRAFT}`, { ...batchDraft, ...direct })
    api.get(`/api/batches/${DRAFT}/supplier-account`, () => state.account)
    api.put(`/api/batches/${DRAFT}/supplier-account`, () => (state.account = supplier({ proposed: account() })))
    await page.goto(`/operator/batches/${DRAFT}/edit?step=review`)

    const panel = page.locator('.op-panel').filter({ has: page.getByRole('heading', { name: 'Tài khoản nhà cung cấp' }) })
    await expect(panel).toContainText('CrabShare chuyển tiền cua thẳng vào tài khoản này trong 24 giờ', { timeout: 15_000 })
    await expect(page.getByText('Chưa khai', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Gửi Admin duyệt' })).toBeDisabled()

    await panel.getByRole('button', { name: 'Khai tài khoản' }).click()
    const dialog = page.getByRole('dialog', { name: 'Tài khoản nhà cung cấp' })
    await expect(dialog.getByRole('button', { name: 'Lưu tài khoản' })).toBeDisabled()
    await dialog.getByRole('combobox', { name: 'Ngân hàng' }).click()
    await page.getByRole('option', { name: /Vietcombank/ }).click()
    await dialog.getByLabel('Số tài khoản').fill('0071000456789')
    await dialog.getByLabel('Tên chủ tài khoản').fill('VUA CUA NAM CAN')
    await dialog.getByRole('button', { name: 'Lưu tài khoản' }).click()

    await expect(dialog).toHaveCount(0)
    expect(api.sent('PUT', `/api/batches/${DRAFT}/supplier-account`)[0].body).toEqual({ bankCode: 'VCB', accountNo: '0071000456789', accountHolderName: 'VUA CUA NAM CAN' })
    await expect(panel).toContainText('Chờ Admin xác minh')
    await expect(panel).toContainText('••••6789')
    await expect(page.getByText('Đã khai, Admin xác minh khi duyệt lô')).toBeAttached()
    await page.screenshot({ path: 'test-results/direct-review.png', fullPage: true })
  })

  test('trang tiền của Lô hiện CrabShare trả nhà cung cấp và phần vượt hộ nuôi tự trả', async ({ page, api }) => {
    const code = batchRaising.batchCode
    api.get(`/api/operators/me/batches/${code}`, { ...batchRaising, batchMode: 'P', ...direct })
    api.get(`/api/batches/${code}/site-visits`, [])
    api.get(`/api/batches/${code}/supplier-payout`, payout({ batchCode: code, accountNo: '••••6789' }))
    await page.goto(`/operator/batches/${code}/money`)
    const card = page.locator('.op-panel').filter({ has: page.getByRole('heading', { name: 'Tiền cua trả nhà cung cấp' }) })
    await expect(card).toContainText('Chờ Admin chuyển tiền')
    await expect(card).toContainText(vnd(43_200_000))
    await expect(card).toContainText('Admin đã được nhắc')
    await expect(card).toContainText('Bạn tự trả phần vượt')
    await expect(card).toContainText(vnd(1_088_000))
    await expect(page.getByText(/mua chịu/i)).toHaveCount(0)
    await page.screenshot({ path: 'test-results/direct-money.png', fullPage: true })
  })
})

test.describe('Admin', () => {
  test.beforeEach(async ({ page, api }) => {
    mockAdmin(api)
    await signIn(page, 'PlatformAdmin')
  })

  test('chưa xác minh tài khoản thì chưa duyệt được Lô; tên khác nhà cung cấp phải ghi căn cứ', async ({ page, api }) => {
    const code = pendingBatch.batchCode
    const state = { account: supplier({ proposed: account({ accountNo: '0071000456789', accountHolderName: 'TRAN VAN BA', nameMatches: false }) }) }
    api.get(`/api/admin/batches/${code}`, {
      ...pendingDetail, batch: { ...pendingBatch, ...direct, sourcingTermsVersion: 2, supplierTerms: batchDraft.supplierTerms },
    })
    api.get('/api/admin/parties/10/payout-account', () => state.account)
    api.post('/api/admin/parties/10/payout-account/verify', () => (state.account = supplier({ verified: { ...state.account.proposed!, state: 'Verified', reviewNote: 'Đã gọi vựa' } })))
    await page.goto(`/admin/batches/${code}`)
    await expect(page.getByText(/còn thiếu: xác minh tài khoản nhà cung cấp/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Duyệt', exact: true })).toBeDisabled()

    const panel = page.locator('.op-panel').filter({ has: page.getByRole('heading', { name: 'Tài khoản nhận tiền cua' }) })
    await expect(panel).toContainText('0071000456789')
    await expect(panel).toContainText('Khác tên nhà cung cấp')
    await page.screenshot({ path: 'test-results/direct-admin-review.png', fullPage: true })
    await panel.getByRole('button', { name: 'Xác minh' }).click()
    const dialog = page.getByRole('dialog', { name: 'Xác minh tài khoản' })
    await expect(dialog.getByRole('button', { name: 'Xác minh' })).toBeDisabled()
    await dialog.getByLabel('Căn cứ xác minh').fill('Đã gọi vựa')
    await dialog.getByRole('button', { name: 'Xác minh' }).click()

    await expect(panel).toContainText('Đã xác minh')
    expect(api.sent('POST', '/api/admin/parties/10/payout-account/verify')[0].body).toEqual({ payoutAccountId: 71, note: 'Đã gọi vựa' })
    await expect(page.getByRole('button', { name: 'Duyệt', exact: true })).toBeEnabled()
  })

  test('mục Trả nhà cung cấp: thấy số tiền, quá hạn, rồi duyệt và chuyển một lần', async ({ page, api }) => {
    const state = { rows: [payout(), payout({ poNo: 'PO-2', batchCode: 'P-2612-09', batchTitle: 'Cua thịt Cái Nước tháng 1', status: 'Blocked', isLate: false, dueAt: daysFromNow(1), blockedReason: 'Nhà cung cấp chưa có tài khoản đã xác minh.', bankCode: null, accountNo: null })] }
    api.get('/api/admin/supplier-payouts', () => ({ ...paged(state.rows, 20), waitingCount: state.rows.length }))
    api.post('/api/admin/supplier-payouts/PO-1/pay', () => {
      const paid = payout({ status: 'Paid', paidAt: daysFromNow(0), instructionId: 9 })
      state.rows = state.rows.slice(1)
      return paid
    })
    await page.goto('/admin/tranches')
    await page.getByRole('tab', { name: 'Trả nhà cung cấp' }).click()
    const row = page.getByRole('row').filter({ hasText: 'Cua gạch Năm Căn tháng 12' })
    await expect(row).toContainText(vnd(43_200_000))
    await expect(row).toContainText('Quá hạn')
    await expect(row).toContainText('0071000456789')
    const blocked = page.getByRole('row').filter({ hasText: 'Cua thịt Cái Nước tháng 1' })
    await expect(blocked).toContainText('Nhà cung cấp chưa có tài khoản đã xác minh.')
    await expect(blocked.getByRole('button')).toHaveCount(0)
    await page.screenshot({ path: 'test-results/direct-admin-payouts.png', fullPage: true })

    await row.getByRole('button', { name: 'Duyệt và chuyển' }).click()
    const dialog = page.getByRole('dialog', { name: 'Trả tiền cua cho nhà cung cấp' })
    await expect(dialog).toContainText('VUA CUA NAM CAN')
    await expect(dialog).toContainText('Hộ nuôi tự trả phần vượt')
    await page.screenshot({ path: 'test-results/direct-admin-pay-dialog.png' })
    await dialog.getByRole('button', { name: /^Chuyển/ }).click()
    await expect(page.getByRole('status').filter({ hasText: 'Đã chuyển tiền cua cho nhà cung cấp.' })).toBeVisible()
    await expect(row).toHaveCount(0)
    expect(api.sent('POST', '/api/admin/supplier-payouts/PO-1/pay')).toHaveLength(1)
  })
})
