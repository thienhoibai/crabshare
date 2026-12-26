import { signIn, test } from './support/app'
import type { Api } from './support/app'
import { noDevReload } from './support/operator'
import { mockCustomer } from './support/customer'
import { mockAdmin } from './support/admin'
import { mockInvestor } from './support/investor'

const OUT = process.env.SEVEN_OUT ?? 'more-out'
const iso = (d: number) => new Date(Date.now() + d * 86_400_000).toISOString()
const lot = (code: string, title: string, items: unknown[]) => ({ batchCode: code, title, crabType: 'Roe', available: 18, minOrderCrabs: 10, depositRatePct: 20, holdMinutes: 120, earliestReceiveAt: iso(0.3), items })
const wholesale = [
  lot('CS-2612-WF4', 'Cua gạch Năm Căn WF4', [
    { specCode: 'RC-M-G1', specName: 'Cua gạch size M có gạch', size: 'M', isGrade2: false, available: 15, averageWeightG: 320, pricePerKg: 625_000 },
    { specCode: 'RC-M-BELOW', specName: 'Cua gạch size M · Loại 2', size: 'M', isGrade2: true, available: 3, averageWeightG: 300, pricePerKg: 500_000 }]),
  lot('CS-2612-WF6', 'Cua gạch Năm Căn WF6', [{ specCode: 'RC-L-G1', specName: 'Cua gạch size L có gạch', size: 'L', isGrade2: false, available: 30, averageWeightG: 350, pricePerKg: 640_000 }]),
]
const claim = (n: string, status: string) => ({ claimNo: n, orderNo: 'PO-2611-0012', shipmentNo: 'SH-2611-0031', specCode: 'RC-L-G1', claimType: 'Complaint', issueType: 'Dead', affectedCrabs: 3, affectedKg: 1.2, description: 'Có 3 con chết khi mở thùng, khách chụp ảnh gửi kèm.', status, responseDueAt: iso(-1), operatorResponse: 'Trại đề nghị hoàn tiền 3 con.', operatorRespondedAt: iso(-2), customerAgreed: false, adminDecision: null, decidedAt: null, refundKg: null, refundAmount: null, createdAt: iso(-3) })
const params = [
  { key: 'platform_fee_pct', label: 'Phí nền tảng (%)', value: 3, effectiveFrom: iso(-90), note: null },
  { key: 'operator_share_pct', label: 'Thù lao người nuôi (%)', value: 20, effectiveFrom: iso(-90), note: 'Theo Business Rule' },
  { key: 'hold_minutes', label: 'Thời gian giữ đơn (phút)', value: 30, effectiveFrom: iso(-30), note: null },
]
function extra(api: Api) {
  api.get('/api/customer/resales', []); api.get('/api/customer/resales/mine', [])
  api.get('/api/wholesale', wholesale)
  api.get('/api/specs', [{ specCode: 'RC-M-G1', sizeCode: 'M', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' }, { specCode: 'RC-L-G1', sizeCode: 'L', weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive' }])
  api.get('/api/admin/claims', [claim('CL-2611-0004', 'Escalated'), claim('CL-2611-0003', 'Escalated')])
  api.get(/^\/api\/claims\/[^/]+$/, (c) => claim(c.path.split('/').pop()!, 'Escalated'))
  api.get('/api/admin/parameters', params)
  api.get('/api/admin/qc-inspectors', [{ userId: 301, fullName: 'Phạm Thị Lan', email: 'lan@qc.vn', partyCode: 'PT-0301', grantedAt: iso(-120), approvedCount: 48, acceptedClaimCount: 2 }, { userId: 302, fullName: 'Hồ Văn Tiến', email: 'tien@qc.vn', partyCode: null, grantedAt: iso(-40), approvedCount: 12, acceptedClaimCount: 0 }])
  api.get('/api/admin/qc/regions', { inspectors: [], catalog: [] })
  const pay = (i: number, st: string) => ({ paymentId: i, paymentNo: `PAY-2612-00${i}`, payableId: i, payableNo: `PB-2612-00${i}`, batchCode: 'P-2610-04', receiptNo: `RC-2612-00${i}`, poNo: 'PO-VUA-12', supplierPartyId: 44, supplierName: 'Vựa cua Rạch Gốc', payablePrincipalVnd: 24_000_000, payableRemainingVnd: 12_000_000, amountVnd: 12_000_000, paidAt: iso(-2), paymentMethod: 'BankTransfer', paymentReference: 'FT26123456', proofKind: 'OperatorBankSlip', proofLabel: 'Ủy nhiệm chi của hộ nuôi', isOperatorAdvance: false, reviewStatus: st, reviewNote: null, submittedByName: 'Nguyễn Văn Năm', rowVersion: 1 })
  api.get('/api/admin/supplier-payments', [pay(1, 'PendingReview'), pay(2, 'PendingReview')])
  api.get('/api/admin/supplier-adjustments', [])
}
const pages: [string, 'Customer' | 'PlatformAdmin' | 'Investor', string][] = [
  ['wholesale-list', 'Customer', '/customer/direct-sales'],
  ['wholesale-checkout', 'Customer', '/customer/direct-sales/wholesale/CS-2612-WF4?lines=RC-M-G1:15,RC-M-BELOW:3'],
  ['admin-claims', 'PlatformAdmin', '/admin/claims'],
  ['admin-claim-detail', 'PlatformAdmin', '/admin/claims/CL-2611-0004'],
  ['admin-parameters', 'PlatformAdmin', '/admin/parameters'],
  ['admin-capital-policies', 'PlatformAdmin', '/admin/capital-policies'],
  ['admin-parties', 'PlatformAdmin', '/admin/parties'],
  ['admin-qc', 'PlatformAdmin', '/admin/qc'],
  ['admin-supplier-payments', 'PlatformAdmin', '/admin/supplier-payments'],
  ['admin-batches-new', 'PlatformAdmin', '/admin/batches/new'],
  ['investor-sites', 'Investor', '/investor/sites'],
]
for (const [name, role, url] of pages) {
  test(name, async ({ page, api }) => {
    mockCustomer(api); mockAdmin(api); mockInvestor(api); extra(api)
    await noDevReload(page); await signIn(page, role)
    await page.goto(url); await page.waitForTimeout(1500)
    console.log(`MORE ${name} unmocked=${JSON.stringify([...new Set(api.unmocked)])} boundary=${await page.getByText(/Không tải được dữ liệu|Đã xảy ra lỗi/).count()}`)
    await page.screenshot({ path: `${OUT}/${name}.jpg`, type: 'jpeg', quality: 70, fullPage: true })
    api.unmocked.length = 0
  })
}
