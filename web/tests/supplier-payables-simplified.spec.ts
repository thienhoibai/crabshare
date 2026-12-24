import { expect, photo, reply, signIn, test, vnd } from './support/app'
import { CODE, batchOf, mockOperator, noDevReload } from './support/operator'
import { mockAdmin } from './support/admin'
import { adjustmentListReply, supplierPaymentListReply } from './support/lists'

const PAYABLES_API = `/api/batches/${CODE}/supplier-payables`

function v2Batch(settlementBasis: 'StandardCost' | 'ActualCost' = 'StandardCost') {
  return batchOf({
    status: 'Sourcing',
    hasHolding: true,
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    allowRestock: false,
    fundedQuantity: 40,
    settlementBasis,
    costPlan: {
      versionNo: 1,
      status: 'Locked',
      total: 4_000_000,
      costPerCrab: 100_000,
      lockedTotal: 4_000_000,
      lockedAt: '2026-12-01T00:00:00Z',
      items: [
        { costItemId: 1, category: 'Seed', description: 'Cua đầu vào', quantity: 10, unit: 'kg', unitPrice: 320_000, amount: 3_200_000, basis: null, costBearer: 'Batch', actualAmount: 0 },
      ],
      milestones: [],
    },
  })
}

function mockV2SourcingShell(api: Parameters<typeof mockOperator>[0]) {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, v2Batch())
  api.get(`/api/batches/${CODE}/holding`, null)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.get(`/api/batches/${CODE}/remote-intake-quota`, { eligible: false, blockedReason: 'Chưa đủ OnSite', onSiteAccepted: 0, onSiteRequired: 32, maxPerReceipt: 5, remoteRemaining: 0, slaHours: 24 })
  api.get(`/api/batches/${CODE}/procurement-orders`, [])
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  api.get(`/api/batches/${CODE}/sourcing-preview`, {
    termsVersion: 1,
    sourcingTermsVersion: 2,
    supplierPartyId: 10,
    supplierName: 'Vựa cua biển Bình Điền',
    supplierVerificationStatus: 'Verified',
    fundedQuantity: 40,
    inputWeightBracketId: '200-250',
    minWeightG: 200,
    maxWeightG: 250,
    representativeWeightG: 225,
    pricePerKgVnd: 320_000,
    estimatedWeightKg: 9,
    seedBudgetVnd: 2_880_000,
    replacementWindowHours: 24,
    creditDays: 7,
    canConfirm: false,
    availableSlots: [],
  })
}

test('@payables-v2 CN10: báo trả đủ chờ Admin duyệt không hiện đồng thời Chưa trả và ẩn nút báo thêm', async ({ page, api }) => {
  mockV2SourcingShell(api)
  api.get(PAYABLES_API, {
    batchCode: CODE,
    settlementBasis: 'StandardCost',
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    payablePolicyVersion: 2,
    groupKey: `${CODE}:10`,
    dueDateStatus: 'Locked',
    intakeFinalizedAt: '2026-12-20T03:00:00Z',
    commonOriginalDueDate: '2026-12-27',
    commonEffectiveDueDate: '2026-12-27',
    reminderDays: 2,
    seedBudgetVnd: 2_160_000,
    netPayableVnd: 2_160_000,
    approvedReductionVnd: 0,
    operatorOverageVnd: 0,
    underBudgetVnd: 0,
    isProvisional: false,
    totalPrincipalVnd: 2_160_000,
    totalVerifiedPaidVnd: 0,
    totalPendingPaidVnd: 2_160_000,
    totalRemainingVnd: 2_160_000,
    totalReportableRemainingVnd: 0,
    totalOverpaidVnd: 0,
    overdueCount: 0,
    dueSoonCount: 0,
    missingHandoverDocCount: 0,
    canReportPayment: false,
    canRequestExtension: true,
    blockedReason: null,
    paymentReports: [
      {
        reportId: 501,
        paymentNo: 'BTT-2612-01',
        batchCode: CODE,
        supplierPartyId: 10,
        supplierName: 'Vựa cua biển Bình Điền',
        amountVnd: 2_160_000,
        paidAt: '2026-12-22T03:00:00Z',
        paymentMethod: 'BankTransfer',
        paymentReference: 'FT-CN10',
        proofKind: 'OperatorBankSlip',
        proofLabel: 'Uỷ nhiệm chi / CK',
        isOperatorAdvance: false,
        reviewStatus: 'PendingReview',
        reviewNote: null,
        submittedBy: 101,
        submittedByName: 'Chủ trại',
        reviewedBy: null,
        reviewedByName: null,
        reviewedAt: null,
        rowVersion: 1,
        createdAt: '2026-12-22T03:00:00Z',
        documentId: 77,
        documentUrl: '/api/supplier-documents/77/file',
        note: null,
        allocations: [
          { paymentId: 801, payableId: 901, payableNo: 'CN-01', receiptNo: 'GR-01', amountVnd: 2_160_000 },
        ],
      },
    ],
    suppliers: [
      {
        supplierPartyId: 10,
        supplierName: 'Vựa cua biển Bình Điền',
        receiptCount: 1,
        totalPrincipalVnd: 2_160_000,
        totalVerifiedPaidVnd: 0,
        totalPendingPaidVnd: 2_160_000,
        totalRemainingVnd: 2_160_000,
        overdueCount: 0,
        dueSoonCount: 0,
        payables: [
          {
            payableId: 901,
            payableNo: 'CN-01',
            batchCode: CODE,
            poNo: 'PO-01',
            receiptNo: 'GR-01',
            lotCode: 'LOT-01',
            supplierPartyId: 10,
            supplierName: 'Vựa cua biển Bình Điền',
            originRegion: 'Cà Mau',
            originNeedsReview: false,
            acceptedCount: 30,
            acceptedWeightExactG: 6750,
            unitPrice: 320_000,
            plannedUnitPrice: 320_000,
            principalAmountVnd: 2_160_000,
            approvedReductionVnd: 0,
            verifiedPaidVnd: 0,
            pendingPaidVnd: 2_160_000,
            remainingVnd: 2_160_000,
            reportableRemainingVnd: 0,
            creditDays: 7,
            completedAt: '2026-12-20T03:00:00Z',
            originalDueDate: '2026-12-27',
            effectiveDueDate: '2026-12-27',
            status: 'Unpaid',
            isOverdue: false,
            isDueSoon: false,
            hasHandoverDocs: false,
            hasInternalQcMinutes: true,
            qcMinutesRef: 'BB-GR-01',
            hasSufficientIntakeEvidence: true,
            partnerReconciliationLabel: 'Chưa đối chiếu với vựa',
            supplierVerifiedHandover: false,
            reconciliationFlag: 'Unreconciled',
            costActualId: null,
            rowVersion: 1,
            agreementRef: 'HD-01',
            paymentTerms: 'Mua chịu 7 ngày sau khi hoàn tất nghiệm thu đầu vào cả lô',
            handoverRef: null,
            dueDateStatus: 'Locked',
          },
        ],
      },
    ],
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  const card = page.locator('#supplier-payables-section')
  await expect(card).toContainText(`Đã báo trả đủ ${vnd(2_160_000)}, chờ Admin kiểm tra`)
  await expect(card).not.toContainText('Chưa trả')
  await expect(card.getByRole('button', { name: /Ghi nhận đã trả vựa/ })).toHaveCount(0)
  await expect(card.getByRole('button', { name: /Xem chứng từ/ })).toBeVisible()
})

test('@payables-v2 CN21: hộ nuôi báo trả tổng 1 tệp khi vượt ngân sách và Admin duyệt 1 hàng cho 2 phiếu', async ({ page, api }) => {
  mockV2SourcingShell(api)
  api.get(PAYABLES_API, {
    batchCode: CODE,
    settlementBasis: 'StandardCost',
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    payablePolicyVersion: 2,
    groupKey: `${CODE}:10`,
    dueDateStatus: 'Locked',
    intakeFinalizedAt: '2026-12-21T03:00:00Z',
    commonOriginalDueDate: '2026-12-28',
    commonEffectiveDueDate: '2026-12-28',
    reminderDays: 2,
    seedBudgetVnd: 3_000_000,
    netPayableVnd: 3_200_000,
    approvedReductionVnd: 0,
    operatorOverageVnd: 200_000,
    underBudgetVnd: 0,
    isProvisional: false,
    totalPrincipalVnd: 3_200_000,
    totalVerifiedPaidVnd: 0,
    totalPendingPaidVnd: 0,
    totalRemainingVnd: 3_200_000,
    totalReportableRemainingVnd: 3_200_000,
    totalOverpaidVnd: 0,
    overdueCount: 0,
    dueSoonCount: 0,
    missingHandoverDocCount: 0,
    canReportPayment: true,
    canRequestExtension: true,
    blockedReason: null,
    paymentReports: [],
    suppliers: [
      {
        supplierPartyId: 10,
        supplierName: 'Vựa cua biển Bình Điền',
        receiptCount: 2,
        totalPrincipalVnd: 3_200_000,
        totalVerifiedPaidVnd: 0,
        totalPendingPaidVnd: 0,
        totalRemainingVnd: 3_200_000,
        overdueCount: 0,
        dueSoonCount: 0,
        payables: [
          {
            payableId: 901, payableNo: 'CN-01', batchCode: CODE, poNo: 'PO-01', receiptNo: 'GR-01', lotCode: 'LOT-01',
            supplierPartyId: 10, supplierName: 'Vựa cua biển Bình Điền', originRegion: 'Cà Mau', originNeedsReview: false,
            acceptedCount: 36, acceptedWeightExactG: 9000, unitPrice: 320_000, plannedUnitPrice: 320_000,
            principalAmountVnd: 2_880_000, approvedReductionVnd: 0, verifiedPaidVnd: 0, pendingPaidVnd: 0,
            remainingVnd: 2_880_000, reportableRemainingVnd: 2_880_000, creditDays: 7,
            completedAt: '2026-12-20T03:00:00Z', originalDueDate: '2026-12-28', effectiveDueDate: '2026-12-28',
            status: 'Unpaid', isOverdue: false, isDueSoon: false, hasHandoverDocs: false,
            hasInternalQcMinutes: true, qcMinutesRef: 'BB-GR-01', hasSufficientIntakeEvidence: true,
            partnerReconciliationLabel: 'Chưa đối chiếu với vựa', supplierVerifiedHandover: false,
            reconciliationFlag: 'Unreconciled', costActualId: null, rowVersion: 1,
            agreementRef: 'HD-01', paymentTerms: '7 ngày', handoverRef: null, dueDateStatus: 'Finalized',
          },
          {
            payableId: 902, payableNo: 'CN-02', batchCode: CODE, poNo: 'PO-01', receiptNo: 'GR-02', lotCode: 'LOT-02',
            supplierPartyId: 10, supplierName: 'Vựa cua biển Bình Điền', originRegion: 'Cà Mau', originNeedsReview: false,
            acceptedCount: 4, acceptedWeightExactG: 1000, unitPrice: 320_000, plannedUnitPrice: 320_000,
            principalAmountVnd: 320_000, approvedReductionVnd: 0, verifiedPaidVnd: 0, pendingPaidVnd: 0,
            remainingVnd: 320_000, reportableRemainingVnd: 320_000, creditDays: 7,
            completedAt: '2026-12-21T03:00:00Z', originalDueDate: '2026-12-28', effectiveDueDate: '2026-12-28',
            status: 'Unpaid', isOverdue: false, isDueSoon: false, hasHandoverDocs: false,
            hasInternalQcMinutes: true, qcMinutesRef: 'BB-GR-02', hasSufficientIntakeEvidence: true,
            partnerReconciliationLabel: 'Chưa đối chiếu với vựa', supplierVerifiedHandover: false,
            reconciliationFlag: 'Unreconciled', costActualId: null, rowVersion: 1,
            agreementRef: 'HD-01', paymentTerms: '7 ngày', handoverRef: null, dueDateStatus: 'Finalized',
          },
        ],
      },
    ],
  })
  api.post(`/api/batches/${CODE}/supplier-payment-reports`, () => reply(201, {
    reportId: 601, paymentNo: 'BTT-2612-02', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua biển Bình Điền',
    amountVnd: 3_200_000, paidAt: '2026-12-22T03:00:00Z', paymentMethod: 'BankTransfer', paymentReference: null,
    proofKind: 'OperatorBankSlip', proofLabel: 'Uỷ nhiệm chi / CK', isOperatorAdvance: false,
    reviewStatus: 'PendingReview', reviewNote: null, submittedBy: 101, submittedByName: 'Chủ trại',
    reviewedBy: null, reviewedByName: null, reviewedAt: null, rowVersion: 1, createdAt: '2026-12-22T03:00:00Z',
    documentId: 88, documentUrl: '/api/supplier-documents/88/file', note: null,
    allocations: [
      { paymentId: 811, payableId: 901, payableNo: 'CN-01', receiptNo: 'GR-01', amountVnd: 2_880_000 },
      { paymentId: 812, payableId: 902, payableNo: 'CN-02', receiptNo: 'GR-02', amountVnd: 320_000 },
    ],
  }))

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  const card = page.locator('#supplier-payables-section')
  await expect(card).toContainText(`Hộ nuôi tự bù vượt ngân sách`)
  await expect(card).toContainText(vnd(200_000))
  await card.getByRole('button', { name: /Ghi nhận đã trả vựa/ }).click()

  const dlg = page.getByRole('dialog', { name: 'Ghi nhận đã trả vựa' })
  await dlg.getByLabel('Tệp chứng từ thanh toán').setInputFiles(photo('slip.png'))
  await dlg.getByRole('button', { name: 'Gửi xác nhận' }).click()
  await expect(dlg).toHaveCount(0)
  expect(api.sent('POST', `/api/batches/${CODE}/supplier-payment-reports`)).toHaveLength(1)

  // Admin hàng đợi duyệt báo trả tổng 1 hàng cho 2 phiếu
  mockAdmin(api)
  api.get('/api/admin/supplier-payments', supplierPaymentListReply([
    {
      paymentId: 601, paymentNo: 'BTT-2612-02', payableId: 0, payableNo: 'BTT-2612-02', batchCode: CODE,
      receiptNo: '2 phiếu nhận', poNo: 'PO-01', supplierPartyId: 10, supplierName: 'Vựa cua biển Bình Điền',
      payablePrincipalVnd: 3_200_000, payableRemainingVnd: 3_200_000, amountVnd: 3_200_000,
      paidAt: '2026-12-22T03:00:00Z', paymentMethod: 'BankTransfer', paymentReference: null,
      proofKind: 'OperatorBankSlip', proofLabel: 'Uỷ nhiệm chi / CK', isOperatorAdvance: false,
      reviewStatus: 'PendingReview', reviewNote: null, submittedByName: 'Chủ trại', rowVersion: 1,
      createdAt: '2026-12-22T03:00:00Z', documentId: null, documentUrl: null, note: null,
      itemKind: 'Report',
      allocations: [
        { paymentId: 811, payableId: 901, payableNo: 'CN-01', receiptNo: 'GR-01', amountVnd: 2_880_000 },
        { paymentId: 812, payableId: 902, payableNo: 'CN-02', receiptNo: 'GR-02', amountVnd: 320_000 },
      ],
    },
  ]))
  api.get('/api/admin/supplier-adjustments', adjustmentListReply([]))
  api.post('/api/admin/supplier-payment-reports/601/review', () => ({ reportId: 601, reviewStatus: 'Verified' }))

  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/supplier-payments')
  await expect(page.getByText('Báo trả tổng · 2 phiếu')).toBeVisible()
  await page.getByRole('button', { name: /Xác nhận/ }).click()
  const revDlg = page.getByRole('dialog', { name: 'Xác nhận báo trả tổng' })
  await expect(revDlg).toContainText('GR-01')
  await expect(revDlg).toContainText('GR-02')
  await revDlg.getByRole('button', { name: 'Xác nhận đã trả' }).click()
  await expect(revDlg).toHaveCount(0)
  expect(api.sent('POST', '/api/admin/supplier-payment-reports/601/review')).toHaveLength(1)
})
