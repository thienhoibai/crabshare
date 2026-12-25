import { PNG, dateFromNow, expect, file, photo, reply, signIn, test, vnd } from './support/app'
import { CODE, batchOf, crabOf, fact, mockOperator, noDevReload } from './support/operator'
import { mockAdmin } from './support/admin'
import { adjustmentListReply, inReviewStatus, listReply, supplierPaymentListReply } from './support/lists'

const PAYABLES_API = `/api/batches/${CODE}/supplier-payables`

const SAMPLE_PAYABLE = {
  payableId: 901,
  payableNo: 'CN-P2610-04-01',
  batchCode: CODE,
  poNo: 'PO-CA-01',
  receiptNo: 'GR-CA-01',
  lotCode: 'LOT-CA-01',
  supplierPartyId: 10,
  supplierName: 'Vựa cua Long Bình',
  originRegion: 'Năm Căn, Cà Mau',
  originNeedsReview: false,
  acceptedCount: 10,
  acceptedWeightExactG: 3800,
  unitPrice: 250_000,
  plannedUnitPrice: 250_000,
  principalAmountVnd: 950_000,
  approvedReductionVnd: 0,
  verifiedPaidVnd: 0,
  pendingPaidVnd: 0,
  remainingVnd: 950_000,
  reportableRemainingVnd: 950_000,
  creditDays: 3,
  completedAt: '2026-12-10T08:00:00Z',
  originalDueDate: '2026-12-13',
  effectiveDueDate: '2026-12-13',
  status: 'Open',
  isOverdue: false,
  isDueSoon: true,
  hasHandoverDocs: false,
  partnerReconciliationLabel: 'Chưa xác nhận',
  supplierVerifiedHandover: false,
  reconciliationFlag: 'Unreconciled',
  costActualId: null,
  rowVersion: 1,
  agreementRef: 'HD-CA-01',
  paymentTerms: 'Chuyển khoản sau 3 ngày',
  handoverRef: 'BG-01',
}

function payablesResponse(payable = SAMPLE_PAYABLE) {
  return {
    batchCode: CODE,
    settlementBasis: 'ActualCost',
    sourcingPolicy: 'CreditA1',
    reminderDays: 2,
    totalPrincipalVnd: payable.principalAmountVnd,
    totalVerifiedPaidVnd: payable.verifiedPaidVnd,
    totalPendingPaidVnd: payable.pendingPaidVnd,
    totalRemainingVnd: payable.remainingVnd,
    overdueCount: payable.isOverdue ? 1 : 0,
    dueSoonCount: payable.isDueSoon ? 1 : 0,
    missingHandoverDocCount: payable.hasHandoverDocs ? 0 : 1,
    suppliers: [
      {
        supplierPartyId: 10,
        supplierName: 'Vựa cua Long Bình',
        receiptCount: 1,
        totalPrincipalVnd: payable.principalAmountVnd,
        totalVerifiedPaidVnd: payable.verifiedPaidVnd,
        totalPendingPaidVnd: payable.pendingPaidVnd,
        totalRemainingVnd: payable.remainingVnd,
        overdueCount: payable.isOverdue ? 1 : 0,
        dueSoonCount: payable.isDueSoon ? 1 : 0,
        payables: [payable],
      },
    ],
  }
}

test('Lô CreditA1 V1: Nguồn cua yêu cầu giá mua, lý do vượt giá, hạn trả vựa và vùng xuất xứ tách biệt nhà cung cấp', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({
    status: 'Sourcing',
    hasHolding: true,
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 1,
    allowRestock: false,
    fundedQuantity: 40,
    settlementBasis: 'ActualCost',
    costPlan: {
      versionNo: 1,
      status: 'Locked',
      total: 17_000_000,
      costPerCrab: 425_000,
      lockedTotal: 17_000_000,
      lockedAt: '2026-12-01T00:00:00Z',
      items: [
        { costItemId: 1, category: 'Seed', description: 'Cua giống 40 con', quantity: 14, unit: 'kg', unitPrice: 250_000, amount: 3_500_000, basis: null, costBearer: 'Batch', actualAmount: 0 },
        { costItemId: 2, category: 'Feed', description: 'Thức ăn', quantity: 21, unit: 'kg', unitPrice: 35_000, amount: 735_000, basis: null, costBearer: 'Batch', actualAmount: 0 },
      ],
      milestones: [],
    },
  }))
  api.get(`${PAYABLES_API}`, payablesResponse())
  api.get(`/api/batches/${CODE}/holding`, null)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.get(`/api/batches/${CODE}/remote-intake-quota`, { eligible: false, blockedReason: 'Chưa đủ OnSite', onSiteAccepted: 0, onSiteRequired: 32, maxPerReceipt: 5, remoteRemaining: 0, slaHours: 24 })

  let orders: Array<Record<string, unknown>> = []
  api.get('/api/parties/directory', [{ partyId: 10, partyCode: 'DT10', legalName: 'Vựa cua Long Bình', partyType: 'Household', verificationStatus: 'Verified', activeRoles: ['Supplier'] }])
  api.get(`/api/batches/${CODE}/procurement-orders`, () => orders)
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  api.post(`/api/batches/${CODE}/procurement-orders`, (call) => {
    const b = call.body as Record<string, unknown>
    orders = [{
      poNo: 'PO-CA-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
      orderedOn: '2026-12-10', agreedSpec: '', quantity: b.quantity, unitPrice: b.unitPrice, status: 'Ordered', receivedCount: 0,
      creditDays: b.creditDays, agreementRef: b.agreementRef, minWeightG: b.minWeightG, maxWeightG: b.maxWeightG,
    }]
    return orders[0]
  })
  api.post('/api/procurement-orders/PO-CA-01/receipts', (call) => ({
    receiptNo: 'GR-CA-01', poNo: 'PO-CA-01', lotCode: 'LOT-CA-01', originRegion: (call.body as { originRegion: string }).originRegion,
    harvestedOn: '2026-12-10', declaredCount: 10, declaredWeightKg: 3.8, receivedAt: '2026-12-10T07:00:00Z',
    status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0, qcUserId: 103, completedAt: null,
  }))

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  // Không còn KPI Thả bù tối đa trên lô CreditA1
  await expect(fact(page, 'Được cấp vốn')).toHaveText('40 con')
  await expect(page.getByText('Thả bù tối đa')).toHaveCount(0)

  // Lập đơn: kiểm tra giá vượt kế hoạch bắt buộc nhập lý do
  await page.getByRole('button', { name: 'Lập đơn' }).click()
  const orderDlg = page.getByRole('dialog', { name: 'Lập đơn mua nguồn' })
  await orderDlg.getByLabel(/Nhà cung cấp/).selectOption('10')
  await expect(orderDlg.getByText(/Đơn giá kế hoạch: 250\.000/)).toBeVisible()
  await orderDlg.getByLabel(/Giá mua thực tế mỗi kg/).fill('280000')
  await expect(orderDlg.getByLabel(/Lý do giá mua vượt đơn giá kế hoạch/)).toBeVisible()
  await expect(orderDlg.getByRole('button', { name: /Lập đơn/ })).toBeDisabled()
  await orderDlg.getByLabel(/Lý do giá mua vượt đơn giá kế hoạch/).fill('Cua đầu vụ tuyển chọn')
  await orderDlg.getByLabel(/Thời hạn trả vựa/).fill('5')
  await orderDlg.getByLabel(/Cỡ cua đầu vào tối thiểu/).fill('250')
  await orderDlg.getByLabel(/Cỡ cua đầu vào tối đa/).fill('450')
  await orderDlg.getByRole('button', { name: /Lập đơn/ }).click()
  await expect(orderDlg).toHaveCount(0)

  // Nhận cua: bắt buộc vùng xuất xứ
  await page.getByRole('button', { name: 'Nhận cua' }).click()
  const recDlg = page.getByRole('dialog', { name: 'Nhận cua' })
  await recDlg.getByLabel(/Số con/).fill('10')
  await recDlg.getByLabel(/Khối lượng/).fill('3.8')
  await expect(recDlg.getByRole('button', { name: 'Lập phiếu nhận' })).toBeDisabled()
  await recDlg.getByLabel(/Vùng xuất xứ cua/).fill('Năm Căn, Cà Mau')
  await recDlg.getByRole('button', { name: 'Lập phiếu nhận' }).click()
  await expect(recDlg).toHaveCount(0)
  expect((api.sent('POST', '/api/procurement-orders/PO-CA-01/receipts')[0]?.body as { originRegion?: string })?.originRegion).toBe('Năm Căn, Cà Mau')
})

test('Công nợ nhà cung cấp: báo trả vựa gửi Idempotency-Key và hiển thị Đã báo trả đủ, chờ kiểm tra', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', sourcingPolicy: 'CreditA1', allowRestock: false, settlementBasis: 'ActualCost' }))
  api.get(`/api/batches/${CODE}/procurement-orders`, [])
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  let state = SAMPLE_PAYABLE
  api.get(PAYABLES_API, () => payablesResponse(state))
  api.post('/api/supplier-payables/901/payments', (call) => {
    expect((call.body as { idempotencyKey?: string }).idempotencyKey).toBeTruthy()
    state = { ...state, pendingPaidVnd: 950_000, reportableRemainingVnd: 0 }
    return {
      paymentId: 77, paymentNo: 'TTV-01', amountVnd: 950_000, paidAt: '2026-12-10T09:00:00Z',
      paymentMethod: 'BankTransfer', paymentReference: 'FT-01', proofKind: 'OperatorBankSlip', proofLabel: 'Uỷ nhiệm chi',
      isOperatorAdvance: false, reviewStatus: 'PendingReview', reviewNote: null, submittedBy: 102, submittedByName: 'Chủ trại',
      reviewedBy: null, reviewedByName: null, reviewedAt: null, rowVersion: 1, createdAt: '2026-12-10T09:00:00Z',
      documentId: 12, documentUrl: '/api/supplier-documents/12/file', note: null,
    }
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  await expect(page.getByText('CN-P2610-04-01')).toBeVisible()
  await page.getByRole('button', { name: 'Ghi nhận đã trả vựa' }).click()
  const payDlg = page.getByRole('dialog', { name: 'Ghi nhận đã trả vựa' })
  await payDlg.getByLabel(/Mã giao dịch/).fill('FT-DEMO-901')
  await payDlg.getByLabel('Tệp chứng từ thanh toán').setInputFiles(photo('slip.png'))
  await payDlg.getByRole('button', { name: 'Gửi chứng từ trả nợ' }).click()

  await expect(payDlg).toHaveCount(0)
  await expect(page.getByText('Đã báo trả đủ, chờ kiểm tra')).toBeVisible()
})

test('Lưu nuôi CreditA1: ẩn thả bù, cho báo chết chưa xếp hộp và gửi hồ sơ ngoại lệ', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', sourcingPolicy: 'CreditA1', allowRestock: false }))
  api.get(`/api/batches/${CODE}/holding`, {
    holdingCode: 'HO-CA-01', batchCode: CODE, method: 'RAS', stockedAt: '2026-12-10T08:00:00Z', expectedEndDate: '2027-01-09',
    actualEndAt: null, status: 'Active', boxed: 0, dead: 1, restocked: 0, maxRestock: 0, received: 1, allowRestock: false,
  })
  const deadNoBox = crabOf('C-DEAD-01', null, {
    inventoryStatus: 'Dead', condition: 'Healthy', boxes: [], supplierName: 'Vựa cua Long Bình', originNeedsReview: false,
    events: [{ eventType: 'Died', occurredAt: '2026-12-10T08:15:00Z', slotCode: null, weightG: null, reason: 'Chết sau kiểm', source: 'App', evidenceId: 88 }],
  })
  api.get(`/api/batches/${CODE}/crab-units`, [deadNoBox])
  api.get('/api/crab-units/C-DEAD-01', deadNoBox)
  api.get(`/api/batches/${CODE}/boxes`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.post('/api/crab-units/C-DEAD-01/intake-exceptions', () => ({
    exceptionId: 55, exceptionNo: 'NL-01', batchCode: CODE, crabCode: 'C-DEAD-01', receiptNo: 'GR-CA-01',
    receivedAt: '2026-12-10T08:00:00Z', diedAt: '2026-12-10T08:15:00Z', evidenceId: 88, reason: 'Cua sốc nhiệt trước khi thả hộp',
    reviewStatus: 'PendingReview', reviewNote: null, submittedBy: 102, submittedByName: 'Chủ trại',
    reviewedBy: null, reviewedByName: null, reviewedAt: null, rowVersion: 1, createdAt: '2026-12-10T08:16:00Z',
  }))

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/holding`)

  await expect(page.getByText('Đã thả bù')).toHaveCount(0)
  await page.getByText('Từng con cua').click()
  await page.getByText('C-DEAD-01').click()

  const detailDlg = page.getByRole('dialog', { name: 'Con cua C-DEAD-01' })
  await expect(detailDlg.getByText('Thả bù vào hộp này')).toHaveCount(0)
  await detailDlg.getByRole('button', { name: 'Gửi hồ sơ chết trước khi có ảnh thả' }).click()

  const exDlg = page.getByRole('dialog', { name: 'Hồ sơ chết trước khi có ảnh thả' })
  await exDlg.getByLabel(/Lý do/).fill('Cua sốc nhiệt trên đường chuyển sang hộp')
  await exDlg.getByRole('button', { name: 'Gửi hồ sơ ngoại lệ' }).click()
  await expect(page.getByText('Đã gửi hồ sơ ngoại lệ lên Admin xét duyệt.')).toBeVisible()
})

test('Admin: duyệt chứng từ trả vựa và duyệt ngoại lệ cua chết trước ảnh thả', async ({ page, api }) => {
  mockAdmin(api)
  let payments = [{
    paymentId: 77, paymentNo: 'TTV-01', payableId: 901, payableNo: 'CN-P2610-04-01', batchCode: CODE,
    receiptNo: 'GR-CA-01', poNo: 'PO-CA-01', supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
    payablePrincipalVnd: 950_000, payableRemainingVnd: 950_000, amountVnd: 950_000,
    paidAt: '2026-12-10T09:00:00Z', paymentMethod: 'BankTransfer', paymentReference: 'FT-01',
    proofKind: 'OperatorBankSlip', proofLabel: 'Uỷ nhiệm chi', isOperatorAdvance: false,
    reviewStatus: 'PendingReview', reviewNote: null, note: null, submittedByName: 'Chủ trại', rowVersion: 2,
    createdAt: '2026-12-10T09:00:00Z', documentId: 12, documentUrl: '/api/supplier-documents/12/file',
  }]
  api.get('/api/admin/supplier-payments', supplierPaymentListReply(() => payments))
  api.get('/api/admin/supplier-adjustments', adjustmentListReply([]))
  api.get('/api/supplier-documents/12/file', file(PNG, 'image/png'))
  api.post('/api/admin/supplier-payments/77/review', () => {
    payments = []
    return { status: 'Verified' }
  })

  let exceptions = [{
    exceptionId: 55, exceptionNo: 'NL-01', batchCode: CODE, crabCode: 'C-DEAD-01', receiptNo: 'GR-CA-01',
    receivedAt: '2026-12-10T08:00:00Z', diedAt: '2026-12-10T08:15:00Z', evidenceId: 88,
    reason: 'Cua sốc nhiệt trước khi thả hộp', reviewStatus: 'PendingReview', reviewNote: null,
    submittedBy: 102, submittedByName: 'Chủ trại', reviewedBy: null, reviewedByName: null, reviewedAt: null,
    rowVersion: 1, createdAt: '2026-12-10T08:16:00Z',
  }]
  api.get('/api/admin/intake-exceptions', listReply(() => exceptions, { where: inReviewStatus }))
  api.get('/api/operators/me/evidence/88/image', file(PNG, 'image/png'))
  api.post('/api/admin/intake-exceptions/55/review', () => {
    exceptions = []
    return { reviewStatus: 'Approved' }
  })

  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/supplier-payments')
  await expect(page.getByText('TTV-01')).toBeVisible()
  await page.getByRole('button', { name: 'Xác nhận', exact: true }).click()
  const dlg = page.getByRole('dialog', { name: 'Xác nhận chứng từ trả vựa' })
  await expect(dlg).toContainText(vnd(950_000))
  await dlg.getByRole('button', { name: 'Xác nhận đã trả' }).click()
  await expect(page.getByText('Đã xác nhận chứng từ trả vựa.')).toBeVisible()
  expect(api.sent('POST', '/api/admin/supplier-payments/77/review')[0]?.body).toMatchObject({ decision: 'Verify', rowVersion: 2 })

  await page.goto('/admin/intake-exceptions')
  await expect(page.getByText('NL-01')).toBeVisible()
  await page.getByRole('button', { name: 'Duyệt', exact: true }).click()
  const exDlg = page.getByRole('dialog', { name: 'Duyệt ngoại lệ cua chết' })
  await exDlg.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
  await expect(page.getByText('Đã duyệt ngoại lệ cua chết trước thả.')).toBeVisible()
  expect(api.sent('POST', '/api/admin/intake-exceptions/55/review')[0]?.body).toMatchObject({ decision: 'Approve', rowVersion: 1 })
})

test('CostTab và MoneyTab trên lô CreditA1: chặn nhập tay Seed và giải thích tách biệt giải ngân với trả vựa', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction', sourcingPolicy: 'CreditA1', allowRestock: false, settlementBasis: 'ActualCost' }))
  api.get(`/api/batches/${CODE}/site-visits`, [])
  api.get(`/api/batches/${CODE}/decisions`, [])
  await noDevReload(page)
  await signIn(page, 'OperatorMember')

  await page.goto(`/operator/batches/${CODE}/cost`)
  await expect(page.getByText(/Chi phí thực tế của Cua đầu vào trên lô mua chịu V2 mới được tự động ghi nhận/)).toBeVisible()
  await page.getByRole('button', { name: 'Ghi chi phí thực tế' }).click()
  const dlg = page.getByRole('dialog', { name: 'Ghi chi phí thực tế' })
  await expect(dlg.locator('option', { hasText: 'Cua đầu vào' })).toHaveCount(0)
  await dlg.getByRole('button', { name: 'Đóng' }).first().click()

  await page.goto(`/operator/batches/${CODE}/money`)
  await expect(page.getByText(/không tự động trả thay công nợ vựa/)).toBeVisible()
})

test('WF-04 V2: PO chờ lịch tự sinh, thẻ Xác nhận lịch giao cua không có 8 ô nhập và hiện tự bù vượt ngân sách', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({
    status: 'Sourcing',
    hasHolding: true,
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    allowRestock: false,
    fundedQuantity: 40,
  }))
  api.get(`/api/batches/${CODE}/holding`, null)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.get(`/api/batches/${CODE}/remote-intake-quota`, { eligible: false, blockedReason: 'Chưa đủ OnSite', onSiteAccepted: 0, onSiteRequired: 32, maxPerReceipt: 5, remoteRemaining: 0, slaHours: 24 })
  api.get(`/api/batches/${CODE}/sourcing-preview`, {
    termsVersion: 3,
    sourcingTermsVersion: 2,
    supplierPartyId: 10,
    supplierName: 'Vựa cua Long Bình',
    supplierVerificationStatus: 'Verified',
    fundedQuantity: 40,
    inputWeightBracketId: '350-450',
    minWeightG: 350,
    maxWeightG: 450,
    representativeWeightG: 400,
    pricePerKgVnd: 250_000,
    estimatedWeightKg: 16,
    seedBudgetVnd: 4_000_000,
    replacementWindowHours: 24,
    creditDays: 7,
    expectedDeliveryDate: '2026-12-16',
    priceValidUntil: '2026-12-30',
    canConfirm: false,
    canConfirmDeliverySchedule: true,
    canReconfirmPrice: false,
    blockedReason: null,
    existingPoNo: 'PO-V2-01',
    existingPoStatus: 'AwaitingSchedule',
    scheduleVersion: 0,
    receivingSiteId: 11,
    receivingSiteName: 'Trại Long Bình',
    receivingSiteAddress: 'Năm Căn, Cà Mau',
    availableSlots: [
      { slotCode: 'S08_10', label: '08:00–10:00', available: true },
      { slotCode: 'S10_12', label: '10:00–12:00', available: true },
    ],
    recommendedSlotCode: 'S08_10',
  })
  api.get('/api/procurement-orders/PO-V2-01/schedule-slots', {
    date: '2026-12-16',
    slots: [
      { slotCode: 'S08_10', label: '08:00–10:00', available: true },
      { slotCode: 'S10_12', label: '10:00–12:00', available: true },
    ],
    recommendedSlotCode: 'S08_10',
  })
  let orders: Array<Record<string, unknown>> = [{
    poNo: 'PO-V2-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
    orderedOn: '2026-12-14', agreedSpec: 'Cỡ 350–450 g (đại diện 400 g)', quantity: 40, unitPrice: 250_000, status: 'AwaitingSchedule', receivedCount: 0,
    pendingCount: 0, sourcingTermsVersion: 2, termsVersionNo: 3, replacementWindowHours: 24, creditDays: 7,
    minWeightG: 350, maxWeightG: 450, shortageIncidentStatus: 'None', shortageCount: 0, availableToReceiveCount: 40,
    scheduleVersion: 0, creationSource: 'FundingClose',
  }]
  const receipts: Array<Record<string, unknown>> = []
  api.get(`/api/batches/${CODE}/procurement-orders`, () => orders)
  api.get(`/api/batches/${CODE}/goods-receipts`, () => receipts)
  api.post('/api/procurement-orders/PO-V2-01/schedule', () => {
    orders = [{
      poNo: 'PO-V2-01', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
      orderedOn: '2026-12-14', agreedSpec: 'Cỡ 350–450 g (đại diện 400 g)', quantity: 40, unitPrice: 250_000, status: 'PartiallyReceived', receivedCount: 36,
      pendingCount: 0, sourcingTermsVersion: 2, termsVersionNo: 3, replacementWindowHours: 24, creditDays: 7,
      minWeightG: 350, maxWeightG: 450, shortageStartedAt: '2026-12-16T03:00:00Z', replacementDueAt: '2026-12-17T03:00:00Z',
      shortageIncidentStatus: 'WithinWindow', shortageCount: 4, availableToReceiveCount: 4,
      scheduledDate: '2026-12-16', scheduledSlotCode: 'S08_10', scheduledSlotLabel: '08:00–10:00',
      scheduleVersion: 1, scheduleStatus: 'Confirmed', schedulePurpose: 'Replacement', scheduledQcResponseStatus: 'Accepted',
    }]
    return orders[0]
  })
  api.get(PAYABLES_API, {
    ...payablesResponse(),
    sourcingTermsVersion: 2,
    seedBudgetVnd: 4_000_000,
    netPayableVnd: 4_200_000,
    approvedReductionVnd: 0,
    operatorOverageVnd: 200_000,
    underBudgetVnd: 0,
    isProvisional: false,
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  // Thẻ xác nhận lịch giao cua không có nút Lập đơn, Xác nhận mua hay 8 ô nhập lại
  await expect(page.getByRole('heading', { name: 'Lịch giao cua nguồn · PO-V2-01' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Lập đơn' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Xác nhận mua', exact: true })).toHaveCount(0)
  await expect(page.getByText('Vựa cua Long Bình').first()).toBeVisible()
  await expect(page.getByText(vnd(4_000_000)).first()).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xác nhận lịch giao cua', exact: true })).toBeEnabled()

  // Phần công nợ hiển thị đúng 4.000.000 / 4.200.000 / tự bù 200.000
  await expect(page.getByText(vnd(4_200_000)).first()).toBeVisible()
  await expect(page.getByText(vnd(200_000)).first()).toBeVisible()

  await page.getByRole('button', { name: 'Xác nhận lịch giao cua', exact: true }).click()
  await expect(page.getByText(/Đã (xác nhận|lưu) lịch giao cua \(PO-V2-01\)/).first()).toBeVisible()
  const schedCalls = api.sent('POST', '/api/procurement-orders/PO-V2-01/schedule')
  expect(schedCalls).toHaveLength(1)
  expect((schedCalls[0]?.body as { expectedScheduleVersion?: number })?.expectedScheduleVersion).toBe(0)
  await expect(page.getByRole('button', { name: /Nhận giao bù · 4 con/ })).toBeVisible()
  await expect(page.getByRole('button', { name: /Chốt thiếu|Huỷ đơn/ })).toHaveCount(0)
})

test('WF-04 V2: khoá nhận hàng khi QC chưa nhận lịch, hỗ trợ Đặt/Đổi lịch & Báo sự cố, và form nhận V2 chỉ có 3 trường không đòi kg', async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({
    status: 'Sourcing',
    hasHolding: true,
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    allowRestock: false,
    fundedQuantity: 40,
  }))
  api.get(`/api/batches/${CODE}/holding`, null)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.get(`/api/batches/${CODE}/remote-intake-quota`, { eligible: false, blockedReason: 'Chưa đủ OnSite', onSiteAccepted: 0, onSiteRequired: 32, maxPerReceipt: 5, remoteRemaining: 0, slaHours: 24 })
  api.get(`/api/batches/${CODE}/sourcing-preview`, null)
  api.get(PAYABLES_API, { ...payablesResponse(), sourcingTermsVersion: 2, seedBudgetVnd: 4_000_000, netPayableVnd: 0 })

  const orderState = {
    poNo: 'PO-V2-02', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
    orderedOn: '2026-12-14', agreedSpec: 'Cỡ 350–450 g (đại diện 400 g)', quantity: 40, unitPrice: 250_000, status: 'Ordered', receivedCount: 0,
    pendingCount: 0, sourcingTermsVersion: 2, termsVersionNo: 3, replacementWindowHours: 24, creditDays: 7,
    minWeightG: 350, maxWeightG: 450, availableToReceiveCount: 40,
    scheduledDate: '2026-12-16', scheduledSlotCode: 'S08_10', scheduledSlotLabel: '08:00–10:00',
    scheduleVersion: 1, scheduleStatus: 'PendingQcResponse', schedulePurpose: 'Initial', scheduledQcResponseStatus: 'Pending',
  }
  let receipts: Array<Record<string, unknown>> = []
  api.get(`/api/batches/${CODE}/procurement-orders`, () => [orderState])
  api.get(`/api/batches/${CODE}/goods-receipts`, () => receipts)
  api.get('/api/procurement-orders/PO-V2-02/schedule-slots', {
    date: '2026-12-16',
    slots: [
      { slotCode: 'S08_10', label: '08:00–10:00', available: true },
      { slotCode: 'S14_16', label: '14:00–16:00', available: true },
    ],
    recommendedSlotCode: 'S08_10',
  })
  api.post('/api/procurement-orders/PO-V2-02/schedule-incident', () => {
    orderState.scheduleStatus = 'IncidentReported'
    return orderState
  })
  api.post('/api/procurement-orders/PO-V2-02/receipts', (call) => {
    const gr = {
      receiptNo: 'GR-V2-01', poNo: 'PO-V2-02', lotCode: 'LN-V2-01', originRegion: (call.body as { originRegion: string }).originRegion,
      harvestedOn: (call.body as { harvestedOn: string }).harvestedOn, declaredCount: 40, declaredWeightKg: null,
      receivedAt: '2026-12-16T08:10:00Z', status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0,
      qcUserId: 103, completedAt: null, inspectionMode: 'OnSite',
    }
    receipts = [gr]
    return gr
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  // Khi scheduleStatus != Confirmed: nút Nhận cua bị khoá
  await expect(page.getByText(/Chờ QC trả lời/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Nhận cua' })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Đổi lịch QC' })).toBeEnabled()
  await expect(page.getByRole('button', { name: 'Báo sự cố' })).toBeEnabled()

  // Sau khi QC nhận lịch: mở form 3 trường (không có ô kg, ngày thu để trống mặc định)
  orderState.scheduleStatus = 'Confirmed'
  orderState.scheduledQcResponseStatus = 'Accepted'
  await page.reload()
  await page.getByRole('button', { name: 'Nhận cua' }).click()
  const dlg = page.getByRole('dialog', { name: 'Nhận cua' })
  await expect(dlg.getByLabel(/Ngày thu hoạch/)).toHaveValue('')
  await expect(dlg.getByLabel(/Khối lượng/)).toHaveCount(0)
  await expect(dlg.getByLabel(/Biên nhận bàn giao/)).toHaveCount(0)
  await expect(dlg.getByText('Kiểm trực tiếp tại trại')).toBeVisible()

  let idempotencyKeyHeader: string | undefined
  page.on('request', (req) => {
    if (req.method() === 'POST' && req.url().endsWith('/api/procurement-orders/PO-V2-02/receipts')) {
      idempotencyKeyHeader = req.headers()['idempotency-key']
    }
  })

  await dlg.getByLabel(/Vùng thu hoạch/).fill('Năm Căn, Cà Mau')
  await dlg.getByLabel(/Số con thực giao/).fill('40')
  // Form chỉ nhận ngày trong vòng 7 ngày gần nhất, nên phải dùng ngày tương đối thay vì ngày cố định.
  await dlg.getByLabel(/Ngày thu hoạch/).fill(dateFromNow(-1))
  await dlg.getByRole('button', { name: 'Lập phiếu nhận' }).click()

  await expect.poll(() => api.sent('POST', '/api/procurement-orders/PO-V2-02/receipts').length).toBe(1)
  const sentGr = api.sent('POST', '/api/procurement-orders/PO-V2-02/receipts')[0]
  expect((sentGr?.body as Record<string, unknown>)?.declaredWeightKg).toBeUndefined()
  expect((sentGr?.body as Record<string, unknown>)?.inspectionMode).toBe('OnSite')
  expect(idempotencyKeyHeader).toBeTruthy()
})

test('WF-04 V2: đổi lịch Confirmed gửi expectedScheduleVersion + reasonCode + Idempotency-Key và giao bù Remote huỷ lịch OnSite thừa', async ({ page, api }) => {
  const schedDate = dateFromNow(3)
  const replacementDueAt = `${dateFromNow(4)}T08:00:00Z`
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({
    status: 'Sourcing',
    hasHolding: true,
    sourcingPolicy: 'CreditA1',
    sourcingTermsVersion: 2,
    allowRestock: false,
    fundedQuantity: 40,
  }))
  api.get(`/api/batches/${CODE}/holding`, null)
  api.get(`/api/batches/${CODE}/crab-units`, [])
  api.get('/api/boxes/layout', { items: [], summary: { total: 0, available: 0, occupied: 0, maintenance: 0 } })
  api.get(`/api/batches/${CODE}/remote-intake-quota`, { eligible: true, onSiteAccepted: 36, minOnSiteRequired: 32, onSiteRequired: 32, maxPerReceipt: 5, remoteRemaining: 4, slaHours: 24 })
  api.get(`/api/batches/${CODE}/sourcing-preview`, null)
  api.get(PAYABLES_API, { ...payablesResponse(), sourcingTermsVersion: 2, seedBudgetVnd: 4_000_000, netPayableVnd: 3_600_000 })

  const orderState: Record<string, unknown> = {
    poNo: 'PO-V2-03', batchCode: CODE, supplierPartyId: 10, supplierName: 'Vựa cua Long Bình',
    orderedOn: '2026-12-14', agreedSpec: 'Cỡ 350–450 g (đại diện 400 g)', quantity: 40, unitPrice: 250_000, status: 'PartiallyReceived', receivedCount: 36,
    pendingCount: 0, shortageCount: 4, shortageStartedAt: '2026-12-16T08:00:00Z', replacementDueAt,
    sourcingTermsVersion: 2, termsVersionNo: 3, replacementWindowHours: 24, creditDays: 7,
    minWeightG: 350, maxWeightG: 450, availableToReceiveCount: 4,
    scheduledDate: schedDate, scheduledSlotCode: 'S08_10', scheduledSlotLabel: '08:00–10:00',
    scheduleVersion: 4, scheduleStatus: 'Confirmed', schedulePurpose: 'Replacement', scheduledQcResponseStatus: 'Accepted',
    operatorRescheduleCount: 0,
  }
  api.get(`/api/batches/${CODE}/procurement-orders`, () => [orderState])
  api.get(`/api/batches/${CODE}/goods-receipts`, [])
  api.get('/api/procurement-orders/PO-V2-03/schedule-slots', {
    date: schedDate,
    slots: [
      { slotCode: 'S08_10', label: '08:00–10:00', available: false, unavailableReason: 'Khung giờ đã hết QC trống' },
      { slotCode: 'S14_16', label: '14:00–16:00', available: true },
    ],
    recommendedSlotCode: 'S14_16',
    replacementDueAt,
  })
  api.post('/api/procurement-orders/PO-V2-03/schedule', () => ({ ...orderState, pendingScheduleStatus: 'PendingQcResponse', pendingScheduleSlotCode: 'S14_16' }))
  api.post('/api/procurement-orders/PO-V2-03/receipts', (call) => ({
    receiptNo: 'GR-V2-R', poNo: 'PO-V2-03', lotCode: 'LN-V2-R', originRegion: (call.body as { originRegion: string }).originRegion,
    harvestedOn: (call.body as { harvestedOn: string }).harvestedOn, declaredCount: 4, declaredWeightKg: null,
    receivedAt: '2026-12-16T09:00:00Z', status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0,
    qcUserId: 103, completedAt: null, inspectionMode: 'Remote',
  }))
  api.get('/api/goods-receipts/GR-V2-R', {
    receiptNo: 'GR-V2-R', poNo: 'PO-V2-03', lotCode: 'LN-V2-R', originRegion: 'Năm Căn, Cà Mau',
    harvestedOn: '2026-12-16', declaredCount: 4, declaredWeightKg: null,
    receivedAt: '2026-12-16T09:00:00Z', status: 'Inspecting', acceptedCount: 0, rejectedCount: 0, acceptedWeightG: 0,
    qcUserId: 103, completedAt: null, inspectionMode: 'Remote', inspections: [],
  })

  let scheduleIdemHeader: string | undefined
  page.on('request', (req) => {
    if (req.method() === 'POST' && req.url().endsWith('/api/procurement-orders/PO-V2-03/schedule')) {
      scheduleIdemHeader = req.headers()['idempotency-key']
    }
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(`/operator/batches/${CODE}/sourcing`)

  // Đổi lịch Confirmed: hiển thị unavailableReason, không tự thay slot, bắt buộc reasonCode + gửi expectedScheduleVersion + Idempotency-Key
  await page.getByRole('button', { name: 'Đặt lịch kiểm giao bù' }).click()
  const schedDlg = page.getByRole('dialog')
  await expect(schedDlg.getByText(/Khung giờ đã hết QC trống/)).toBeVisible()
  await expect(schedDlg.getByText(/Khung giờ trước đó không còn khả dụng/)).toBeVisible()

  await schedDlg.getByText('14:00–16:00').click()
  await schedDlg.getByText('Xe giao trễ').click()
  await schedDlg.getByRole('button', { name: 'Gửi đề nghị đổi lịch' }).click()
  await expect.poll(() => api.sent('POST', '/api/procurement-orders/PO-V2-03/schedule').length).toBe(1)
  const sentSched = api.sent('POST', '/api/procurement-orders/PO-V2-03/schedule')[0]
  expect(sentSched?.body).toMatchObject({
    scheduledDate: schedDate,
    scheduledSlotCode: 'S14_16',
    expectedScheduleVersion: 4,
    reasonCode: 'TransportDelayed',
  })
  expect(scheduleIdemHeader).toBeTruthy()

  // Mở Nhận giao bù -> chọn Remote thay cho toàn bộ 4 con thiếu -> tuỳ chọn huỷ lịch OnSite thừa
  await page.getByRole('button', { name: /Nhận giao bù/ }).click()
  const grDlg = page.getByRole('dialog')
  await grDlg.getByLabel(/Vùng thu hoạch/).fill('Năm Căn, Cà Mau')
  await grDlg.getByLabel(/Số con thực giao/).fill('4')
  await grDlg.getByLabel(/Ngày thu hoạch/).fill(dateFromNow(-1))
  const remoteOption = grDlg.getByText('Nhận giao bù · Kiểm từ xa')
  if (await remoteOption.count()) await remoteOption.click()
  await expect(grDlg.getByLabel(/Huỷ lịch kiểm trực tiếp đã đặt/)).toBeChecked()
  await grDlg.getByRole('button', { name: 'Lập phiếu nhận' }).click()
  await expect.poll(() => api.sent('POST', '/api/procurement-orders/PO-V2-03/receipts').length).toBe(1)
  expect((api.sent('POST', '/api/procurement-orders/PO-V2-03/receipts')[0]?.body as Record<string, unknown>)?.cancelExistingOnSiteSchedule).toBe(true)
})
