import { expect, signIn, test, vnd } from './support/app'
import { draftSettlement, mockAdmin } from './support/admin'

test('đọc nguồn định mức, khoản hoàn và người nhận từ bảng quyết toán', async ({ page, api }) => {
  mockAdmin(api)
  const { settlementId, lines } = draftSettlement
  const path = `/api/admin/settlements/${settlementId}`
  api.get(path, draftSettlement)
  api.get(`${path}/sources`, {
    plannedQuantity: 3600, fundedQuantity: 3600, unitCost: 50_000, plannedCosts: [], documentedCosts: [], purchases: [],
    revenue: [
      { sourceType: 'InvoicedSale', orderNo: 'OD-001', amount: 20_100_000, recordedAt: '2026-12-01T10:00:00Z' },
      { sourceType: 'InvoicedSale', orderNo: 'OD-001', amount: -100_000, recordedAt: '2026-12-02T10:00:00Z' },
      { sourceType: 'InvoicedSale', orderNo: 'OD-002', amount: 1_035_000, recordedAt: '2026-12-03T10:00:00Z', debtCollected: true },
    ],
  })
  await signIn(page, 'PlatformAdmin')
  await page.goto(`/admin/settlements/${settlementId}`)
  await page.getByRole('button', { name: 'Xem cách tính · Chi phí trừ' }).press('Enter')
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText(`3600 con × ${vnd(50_000)}/con`)
  await expect(dialog).toContainText('chưa có bảng kê')
  await dialog.getByRole('button', { name: 'Đóng' }).click()
  await page.getByRole('button', { name: 'Xem cách tính · Đơn có hoá đơn' }).click()
  await expect(dialog).toContainText('Hoàn tiền OD-001')
  await expect(dialog).toContainText(vnd(-100_000))
  await expect(dialog).toContainText('Trả nợ đơn OD-002')
  await page.keyboard.press('Escape')
  await page.getByRole('button', { name: 'Xem chi tiết · Nhà đầu tư thực nhận' }).click()
  for (const l of lines) await expect(dialog.getByRole('row').filter({ hasText: l.investorName })).toContainText(vnd(l.netPayout))
  expect(api.writes()).toEqual([])
})

test('lô thu mua hiển thị khối lượng tịnh và giá vốn đã làm tròn của phiếu mua', async ({ page, api }) => {
  mockAdmin(api)
  const path = `/api/admin/settlements/${draftSettlement.settlementId}`
  api.get(path, { ...draftSettlement, breakdown: { ...draftSettlement.breakdown, mode: 'T' } })
  api.get(`${path}/sources`, {
    plannedQuantity: 0, fundedQuantity: 0, unitCost: null, plannedCosts: [], documentedCosts: [], revenue: [],
    purchases: [{ poNo: 'PO-KG-01', acceptedWeightG: 3245, unitPrice: 321123, amount: 1_042_044 }],
  })
  await signIn(page, 'PlatformAdmin')
  await page.goto(`/admin/settlements/${draftSettlement.settlementId}`)
  await page.getByRole('button', { name: 'Xem cách tính · Giá vốn mua cua và chi phí trực tiếp' }).click()
  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText(`PO-KG-01 · 3,245 kg × ${vnd(321123)}/kg`)
  await expect(dialog).toContainText(vnd(1_042_044))
})
