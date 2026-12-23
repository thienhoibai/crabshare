import { expect, signIn, test } from './support/app'
import { fundingDetail, mockAdmin } from './support/admin'
import { detailOpen, mockInvestor, overviewFunding } from './support/investor'
import { mockOperator, noDevReload } from './support/operator'

test.describe('WF-02 v2.0 Procurement Workflow', { tag: '@procurement' }, () => {
  test('operator sees active restriction banner on create-new-batch page', async ({ page, api }) => {
    mockOperator(api)
    api.get('/api/boxes', { items: [], page: 1, pageSize: 1, total: 1000 })
    api.get('/api/specs', () => ([]))
    api.get('/api/operators/me/restrictions', () => ([
      {
        restrictionId: 42,
        operatorId: 10,
        batchCode: 'CS-2612-P1',
        poNo: 'PO-001',
        status: 'Active',
        faultCategory: 'FarmFault',
        reason: 'Trại không nhận cua dù vựa giao đúng hẹn',
        decidedBy: 1,
        decidedAt: '2026-12-20T02:00:00Z',
      },
    ]))
    await noDevReload(page)
    await signIn(page, 'OperatorMember')

    await page.goto('/operator/batches/new')
    await expect(page.getByText(/Trại đang bị tạm khoá tạo lô mới \(lô CS-2612-P1\)/)).toBeVisible()
    await expect(page.getByText(/Trại không nhận cua dù vựa giao đúng hẹn/)).toBeVisible()
  })

  test('admin procurement cases shows SLA escalation, terms history v1/v2, and reconciliation A/B/C preview', async ({ page, api }) => {
    mockAdmin(api)
    await signIn(page, 'PlatformAdmin')
    const batchCode = 'CS-2612-P2'
    const poNo = 'PO-2612-002'
    api.get(`/api/admin/batches/${batchCode}`, () => ({
      ...fundingDetail,
      batch: {
        ...fundingDetail.batch,
        batchCode,
        title: 'Lô kiểm thử đối soát',
        status: 'Sourcing',
      },
    }))
    api.get(`/api/batches/${batchCode}/progress`, () => ({
      crabsAlive: 0,
      daysRaised: null,
      deadCrabs: 0,
      deliveredOrSoldCrabs: 0,
      restockedCrabs: 0,
      gradedCrabs: 0,
    }))
    api.get(`/api/batches/${batchCode}/money-summary`, () => ({
      batch: { contributed: 5_050_000, disbursed: 0, heldInAccount: 5_400_000 },
    }))
    api.get('/api/admin/procurement-cases', () => ([
      {
        batchCode,
        poNo,
        procurementCaseStatus: 'Reconciliation',
        procurementCaseAt: '2026-12-18T02:00:00Z',
        procurementReviewDueAt: '2026-12-19T02:00:00Z',
        procurementEscalatedAt: '2026-12-19T02:00:00Z',
        procurementCaseOwnerId: 2,
        procurementBlockedReason: null,
        procurementRequest: JSON.stringify({ Kind: 'UnableToSource', Reason: 'Vựa hết hàng đột xuất' }),
        initialDeliveryDueAt: '2026-12-18T02:00:00Z',
        extensionLimitAt: '2026-12-21T02:00:00Z',
        caseVersion: 3,
        supplierChangedAt: '2026-12-16T02:00:00Z',
        extensionApprovedAt: '2026-12-15T02:00:00Z',
        farmRestricted: false,
        waitingFor: 'AdminReconciliation',
      },
    ]))
    api.get(`/api/admin/procurement-cases/${poNo}`, () => ({
      summary: {
        batchCode,
        poNo,
        procurementCaseStatus: 'Reconciliation',
        caseVersion: 3,
      },
      termsHistory: [
        {
          termsVersionNo: 1,
          supplierName: 'Vựa A Cũ',
          unitPrice: 250_000,
          creditDays: 7,
          replacementWindowHours: 24,
          priceValidUntil: '2026-12-30',
          reason: 'Điều khoản ban đầu',
          effectiveAt: '2026-12-10T02:00:00Z',
          isActive: false,
        },
        {
          termsVersionNo: 2,
          supplierName: 'Vựa B Mới',
          unitPrice: 265_000,
          creditDays: 7,
          replacementWindowHours: 24,
          priceValidUntil: '2027-01-05',
          reason: 'Thay nhà cung cấp 1/1',
          effectiveAt: '2026-12-16T02:00:00Z',
          isActive: true,
        },
      ],
      reconciliationPreview: {
        reconciliationVersion: 1,
        canApproveRefunds: true,
        totalCollectedA: 5_450_000,
        totalRefundedB: 50_000,
        totalInFlightC: 0,
        totalCanCreateMore: 5_400_000,
        obligations: [
          {
            obligationKind: 'Contribution',
            sourceRecordId: 101,
            beneficiaryUserId: 11,
            collectedA: 5_050_000,
            refundedConfirmedB: 50_000,
            inFlightC: 0,
            remainingToReceive: 5_000_000,
            canCreateMore: 5_000_000,
            hasVerifiedPayoutAccount: true,
          },
          {
            obligationKind: 'OrderDeposit',
            sourceRecordId: 202,
            beneficiaryUserId: 12,
            collectedA: 400_000,
            refundedConfirmedB: 0,
            inFlightC: 0,
            remainingToReceive: 400_000,
            canCreateMore: 400_000,
            hasVerifiedPayoutAccount: true,
          },
        ],
        blockers: [],
      },
    }))

    await page.goto(`/admin/batches/${batchCode}`)
    await expect(page.getByText('Hồ sơ mua nguồn · PO-2612-002')).toBeVisible()
    await expect(page.getByText('Đã chuyển cấp SLA')).toBeVisible()
    await expect(page.getByText('Vựa A Cũ')).toBeVisible()
    await expect(page.getByText('Vựa B Mới')).toBeVisible()
    await expect(page.getByText(/Đối soát vốn & cọc \(v1\)/)).toBeVisible()
    await expect(page.getByText(/5\.400\.000/)).toBeVisible()
  })

  test('investor portfolio detail renders public procurement waiting state and separate capital/deposit refund progress', async ({ page, api }) => {
    mockInvestor(api)
    await signIn(page, 'Investor')
    api.get('/api/investor/portfolio/CS-2612-P3', () => ({
      ...detailOpen,
      position: {
        ...detailOpen.position,
        batch: {
          ...detailOpen.position.batch,
          code: 'CS-2612-P3',
          title: 'Lô đang chờ hoàn vốn mua nguồn',
          status: 'Cancelled',
        },
        confirmedAmount: 5_000_000,
        capitalRatio: 1,
      },
      procurement: {
        waitingFor: 'AdminReconciliation',
        effectiveDeliveryDueAt: '2026-12-18T02:00:00Z',
        publicMessage: 'Lô đang trong quá trình đối soát hoàn vốn và hoàn cọc.',
        capitalCollected: 5_050_000,
        capitalRefunded: 50_000,
        capitalRefundStatus: 'Đang hoàn vốn',
        depositCollected: 400_000,
        depositRefunded: 0,
        depositRefundStatus: 'Chờ hoàn cọc',
      },
    }))
    api.get('/api/batches/CS-2612-P3/progress', () => ({
      crabsAlive: 0,
      daysRaised: null,
      deadCrabs: 0,
      deliveredOrSoldCrabs: 0,
    }))
    api.get('/api/batches/CS-2612-P3/harvest-notice', () => null)
    api.get('/api/investor/portfolio/CS-2612-P3/overview', () => overviewFunding)

    await page.goto('/investor/portfolio/CS-2612-P3')
    await expect(page.getByText('Trạng thái mua nguồn')).toBeVisible()
    await expect(page.getByText('Lô đang trong quá trình đối soát hoàn vốn và hoàn cọc.')).toBeVisible()
    await expect(page.getByText('Đang hoàn vốn')).toBeVisible()
    await expect(page.getByText('Chờ hoàn cọc')).toBeVisible()
  })
})
