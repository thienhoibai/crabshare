import { expect, signIn, test } from './support/app'

test.describe('WF-02 / WF-04 sales window, 3A shortage, and admin cases @wf02wf04', () => {
  test('renders 3A shortage accept/cancel card on order detail page', async ({ page, api }) => {
    api.get('/api/batches/CS-P1', () => ({ batchCode: 'CS-P1', title: 'Lô mẫu P1', batchMode: 'P', status: 'Selling' }))
    api.get('/api/preorders/DH-3A', () => ({
      orderNo: 'DH-3A',
      batchCode: 'CS-P1',
      status: 'Confirmed',
      isWholesale: false,
      isPrepaidResale: false,
      convertedCrabs: 10,
      estimatedValue: 2000000,
      depositAmount: 600000,
      depositRatePct: 30,
      outsideRadius: false,
      lines: [{ lineId: 1, specCode: 'FAT-L-G1', specName: 'Cua thịt size L chắc thịt', mode: 'ByCount', qtyCrabs: 10, qtyKg: null, convertedCrabs: 10, pricePerKg: 450000, conversionWeightG: 450, estimatedKg: 4.5, estimatedValue: 2000000 }],
      tranches: [{ trancheId: 5, seq: 1, dueDate: '2026-12-30', status: 'Planned', lines: [{ specCode: 'FAT-L-G1', qtyCrabs: 10, qtyKg: null }] }],
    }))
    api.get('/api/preorders/DH-3A/deliveries', () => ({
      depositAmount: 600000,
      depositApplied: 0,
      shipments: [],
      invoices: [],
    }))
    api.get('/api/preorders/DH-3A/shortages', () => ([{
      shortageId: 77,
      batchCode: 'CS-P1',
      orderNo: 'DH-3A',
      trancheId: 5,
      trancheSeq: 1,
      lineId: 1,
      specCode: 'FAT-L-G1',
      specName: 'Cua thịt size L chắc thịt',
      version: 1,
      orderedCrabs: 10,
      allocatedCrabs: 6,
      missingCrabs: 4,
      estimatedRefundAccept: 240000,
      estimatedRefundCancel: 600000,
      status: 'Pending',
      issuedAt: '2026-12-22T01:00:00Z',
      expiresAt: '2026-12-23T01:00:00Z',
      respondedAt: null,
      note: null,
      refundAmount: 0,
      refundInstructionId: null,
    }]))

    api.get('/api/specs', () => ([{ specCode: 'FAT-L-G1', name: 'Cua thịt size L chắc thịt', crabType: 'FAT', sizeCode: 'L', gradeCode: 'G1', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' }]))

    await signIn(page, 'Investor')
    await page.goto('/investor/offtake/orders/DH-3A')
    await expect(page.getByText('Thiếu cua đúng khoảng cân sau QC — Đợt 1 (Cua thịt 300–<350 g chắc thịt)')).toBeVisible()
    await expect(page.getByRole('button', { name: /Nhận 6 con/i })).toBeVisible()
    await expect(page.getByRole('button', { name: /Huỷ dòng/i })).toBeVisible()
  })
})
