/* Tab "Kiểm phẩm" của /admin/batches/:code: Quản trị phân (lại) người cân phân hạng cho Lô thanh lý sớm (Liquidating)
   chỉ còn cua chưa cân, tức là chưa có đề xuất nào chờ duyệt. */
import type { BatchGradingSummary, QcInspectorResponse } from '../src/shared/api/api.gen'
import { expect, signIn, test, userOf, type Api } from './support/app'
import { fundingDetail, mockAdmin } from './support/admin'

const code = fundingDetail.batch.batchCode
const assignApi = `/api/admin/batches/${code}/grading-qc`

const inspector: QcInspectorResponse = {
  userId: userOf('QcInspector').userId, fullName: userOf('QcInspector').fullName, email: userOf('QcInspector').email,
  partyCode: null, grantedAt: '2026-01-01T00:00:00Z', approvedCount: 0, acceptedClaimCount: 0,
}

/** Lô thanh lý sớm chưa ai được phân: còn `notMeasured` con chưa cân, không có đề xuất chờ duyệt. */
function serveLiquidating(api: Api, hasHolding: boolean, notMeasured: number, qcStage = 'Unassigned') {
  const summary: BatchGradingSummary = {
    batchCode: code, batchStatus: 'Liquidating', crabType: fundingDetail.batch.crabType, ruleSetVersion: null,
    received: 40, notMeasured, draft: 0, hold: 0, approved: 40 - notMeasured, rejected: 0, substandard: 0, bySpec: [],
    assignedQcUserId: null, hasHolding, qcStage, qcArrivedAt: null,
  }
  const state = { summary }
  api.get(`/api/admin/batches/${code}`, { ...fundingDetail, batch: { ...fundingDetail.batch, status: 'Liquidating', hasHolding } })
  api.get(`/api/batches/${code}/grading`, () => state.summary)
  api.get(`/api/batches/${code}/procurement-orders`, [])
  api.get(`/api/batches/${code}/site-visits`, [])
  api.get('/api/admin/qc-inspectors', [inspector])
  api.get('/api/specs', [])
  api.post(assignApi, () => (state.summary = { ...state.summary, qcStage: 'Assigned', assignedQcUserId: inspector.userId }))
}

test.beforeEach(async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
})

for (const { hasHolding, qcStage, name } of [
  { hasHolding: true, qcStage: 'Unassigned', name: 'lưu nuôi, chưa phân ai' },
  { hasHolding: false, qcStage: 'Done', name: 'không lưu nuôi, lượt cân trước đã đóng' },
]) {
  test(`Lô thanh lý sớm (${name}) chỉ còn cua chưa cân: Quản trị phân được người cân`, async ({ page, api }) => {
    serveLiquidating(api, hasHolding, 3, qcStage)
    await page.goto(`/admin/batches/${code}?tab=qc`)

    await page.getByRole('button', { name: 'Phân công người cân' }).click()
    const dialog = page.getByRole('dialog', { name: 'Phân công người cân phân hạng' })
    await expect(dialog).toContainText('3 con chờ cân, 0 con chờ duyệt')
    await dialog.getByRole('button', { name: 'Phân công ngẫu nhiên' }).click()

    await expect(page.getByText(`Đã phân công ${inspector.fullName}.`)).toBeVisible()
    expect(api.writes()).toEqual([`POST ${assignApi}`])
  })
}

test('Lô thanh lý sớm đã cân hết thì không còn nút phân công', async ({ page, api }) => {
  serveLiquidating(api, true, 0, 'Done')
  await page.goto(`/admin/batches/${code}?tab=qc`)

  await expect(page.getByText('Đã duyệt hạng')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Phân công người cân' })).toHaveCount(0)
})
