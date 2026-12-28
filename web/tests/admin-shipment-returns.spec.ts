/* Khách trả cả chuyến vì lỗi của trại, trại quá 12 giờ không trả lời: Admin quyết ở trang Khiếu nại (/admin/claims). */
import type { EscalatedReturnResponse } from '../src/shared/api/api.gen'
import { expect, signIn, test, vnd } from './support/app'
import { mockAdmin } from './support/admin'
import { claimListReply } from './support/lists'

const item: EscalatedReturnResponse = {
  shipmentNo: 'CG77', orderNo: 'OD77', batchCode: 'LO-77', farmName: 'HTX Mẫu', customerName: 'Nhà hàng Mẫu', customerPhone: '0900000001',
  reason: 'Cua chết: 9 con', crabs: 10, kg: 3.2, depositAmount: 585_000, submittedAt: '2026-12-05T15:00:00Z',
}
const DECIDE = '/api/admin/shipments/CG77/return-decision'

for (const [label, confirm, accept] of [['Lỗi của trại', 'Cho trả hàng, hoàn cọc', true], ['Trại không có lỗi', 'Chốt quyết định', false]] as const) {
  test(`Admin quyết "${label}": phải chọn và ghi căn cứ, xong thì yêu cầu rời danh sách`, async ({ page, api }) => {
    let waiting = [item]
    mockAdmin(api)
    api.get('/api/admin/claims', claimListReply([]))
    api.get('/api/admin/shipment-returns', () => waiting)
    api.get('/api/admin/tranche-cancellations', [])
    api.get('/api/admin/crab-returns', [])
    api.post(DECIDE, () => { waiting = []; return {} })
    await signIn(page, 'PlatformAdmin')
    await page.goto('/admin/claims')
    const row = page.getByRole('row').filter({ hasText: 'OD77' })
    await expect(row).toContainText('Cua chết: 9 con')
    await expect(row).toContainText(vnd(585_000))
    await row.getByRole('button', { name: 'Quyết định' }).click()
    const dialog = page.getByRole('dialog', { name: 'Quyết định yêu cầu trả hàng' })
    await expect(dialog.getByRole('button', { name: 'Chốt quyết định' })).toBeDisabled()
    await dialog.getByText(label, { exact: true }).click()
    await expect(dialog.getByRole('button', { name: confirm })).toBeDisabled()
    await dialog.getByLabel('Căn cứ quyết định').fill('Đã gọi hai bên')
    await dialog.getByRole('button', { name: confirm }).click()
    await expect(page.getByText('Khách trả cả chuyến, trại không trả lời')).toHaveCount(0)
    expect(api.sent('POST', DECIDE).map((c) => c.body)).toEqual([{ accept, decision: 'Đã gọi hai bên' }])
  })
}
