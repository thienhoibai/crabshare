import { expect, file, PNG, signIn, test } from './support/app'
import { mockOperator, noDevReload } from './support/operator'
import { mockInvestor, portfolioItems, portfolioPage } from './support/investor'
import { availabilityP } from './support/public'
import { batchP } from './support/public'
import { mockCustomer } from './support/customer'
import { settlementPaid, settlementDone } from './support/investor'
import type { Api } from './support/app'

const iso = (d: number) => new Date(Date.now() + d * 86_400_000).toISOString()
function extra(api: Api) {
  api.get('/api/operators/me/members', [
    { userId: 107, fullName: 'Nguyễn Văn Năm', email: 'nam@trainam.vn', memberRole: 'Owner', joinedAt: iso(-200) },
    { userId: 108, fullName: 'Lê Thị Sáu', email: 'sau@trainam.vn', memberRole: 'Staff', joinedAt: iso(-90) },
    { userId: 109, fullName: 'Trần Văn Bảy', email: 'bay@trainam.vn', memberRole: 'Staff', joinedAt: iso(-12) },
  ])
  const claim = (n: string, status: string, extra = {}) => ({ claimNo: n, orderNo: 'PO-2611-0012', shipmentNo: 'SH-2611-0031', specCode: 'RC-L-G1', claimType: 'Quality', issueType: 'Dead', affectedCrabs: 3, affectedKg: 1.2, description: 'Có 3 con chết khi mở thùng, khách chụp ảnh gửi kèm.', status, responseDueAt: iso(1), operatorResponse: null, operatorRespondedAt: null, customerAgreed: null, adminDecision: null, decidedAt: null, refundKg: null, refundAmount: null, createdAt: iso(-1), ...extra })
  api.get('/api/operators/me/claims', [claim('CL-2611-0004', 'Open'), claim('CL-2611-0003', 'Responded', { operatorResponse: 'Trại đồng ý hoàn tiền 3 con.', operatorRespondedAt: iso(-2), responseDueAt: iso(-1) }), claim('CL-2610-0011', 'Resolved', { refundKg: 1.2, refundAmount: 480000, adminDecision: 'Hoàn tiền theo số con chết.', decidedAt: iso(-20), createdAt: iso(-25) })])
  api.get(/^\/api\/claims\/[^/]+$/, (call) => ({ claimNo: call.path.split('/').pop(), orderNo: 'PO-2611-0012', shipmentNo: 'SH-2611-0031', specCode: 'RC-L-G1', claimType: 'Quality', issueType: 'Dead', affectedCrabs: 3, affectedKg: 1.2, description: 'Có 3 con chết khi mở thùng, khách chụp ảnh gửi kèm.', status: 'Open', responseDueAt: iso(1), operatorResponse: null, operatorRespondedAt: null, customerAgreed: null, adminDecision: null, decidedAt: null, refundKg: null, refundAmount: null, createdAt: iso(-1), evidence: [], photos: [] }))
  api.get(/^\/api\/claims\/[^/]+\/photo$/, file(PNG, 'image/png'))
  api.get('/api/operator/tranches', [{ trancheId: 1, batchCode: 'P-2610-04', batchTitle: 'Cua gạch Năm Căn tháng 10', trancheNo: 1, operatorName: 'HTX Cua Năm Căn', plannedDate: iso(-30), unlockCondition: 'Sau khi mở Lô', requestedAt: iso(-30), explanationDeadline: null, releasedAt: iso(-28), blockedReason: null, plannedAmount: 18_000_000, canRequest: false, status: 'Released' }, { trancheId: 2, batchCode: 'P-2610-04', batchTitle: 'Cua gạch Năm Căn tháng 10', trancheNo: 2, operatorName: 'HTX Cua Năm Căn', plannedDate: iso(0), unlockCondition: 'Sau khi thả giống đủ 14 ngày', requestedAt: null, explanationDeadline: null, releasedAt: null, blockedReason: null, plannedAmount: 54_000_000, canRequest: true, status: 'Pending' }, { trancheId: 3, batchCode: 'P-2610-04', batchTitle: 'Cua gạch Năm Căn tháng 10', trancheNo: 3, operatorName: 'HTX Cua Năm Căn', plannedDate: iso(40), unlockCondition: 'Khi bắt đầu thu hoạch', requestedAt: null, explanationDeadline: null, releasedAt: null, blockedReason: 'Chưa đến mốc', plannedAmount: 18_000_000, canRequest: false, status: 'Pending' }])
  api.get('/api/operator/settlements', [{ ...settlementPaid, myNetPayout: 21_757_500 }, { ...settlementPaid, settlementId: 32, batchCode: 'P-2609-03', batchTitle: 'Lô cua gạch tháng 9', status: 'Published', feedbackOpen: true, feedbackDeadline: iso(3), openFeedback: 1, revenuePool: 31_400_000, myNetPayout: null }])
  api.get(`/api/settlements/${settlementDone.settlementId}`, settlementDone)
}


const OUT = process.env.SEVEN_OUT ?? 'seven-out'
const operatorPages = ['partners', 'members', 'claims', 'disbursements', 'settlement']
for (const p of operatorPages) {
  test(`operator ${p}`, async ({ page, api }) => {
    mockOperator(api); extra(api)
    await noDevReload(page); await signIn(page, 'OperatorMember')
    const errors: string[] = []
    page.on('pageerror', (e) => errors.push(e.message))
    await page.goto(`/operator/${p}`)
    await page.waitForTimeout(1500)
    console.log(`SEVEN ${p} unmocked=${JSON.stringify(api.unmocked)} errors=${JSON.stringify(errors)} boundary=${await page.getByText(/Đã xảy ra lỗi|Có lỗi|không tải được/i).count()}`)
    if (p === 'settlement') { await page.goto('/operator/settlement?id=31'); await page.waitForTimeout(1200); await page.screenshot({ path: `${OUT}/operator-settlement-chi-tiet.jpg`, type: 'jpeg', quality: 70, fullPage: true }); await page.goBack(); await page.waitForTimeout(800) }
    await page.screenshot({ path: `${OUT}/operator-${p}.jpg`, type: 'jpeg', quality: 70, fullPage: true })
    api.unmocked.length = 0
  })
}
for (const p of [`offtake/${batchP.batchCode}`, 'offtake', 'deliveries']) {
  test(`investor ${p}`, async ({ page, api }) => {
    mockInvestor(api); mockCustomer(api)
    if (p.startsWith('offtake/')) {
      const item = portfolioItems[1]
      api.get('/api/investor/portfolio', portfolioPage([{ ...item, confirmedAmount: 20_000_000, batch: { ...item.batch, code: batchP.batchCode, title: batchP.title, status: 'Funding' } }]))
      api.get(`/api/batches/${batchP.batchCode}/availability`, { ...availabilityP, minOrderCrabs: 10, specs: [{ ...availabilityP.specs[0], pricePerKg: 400_000, conversionWeightG: 300 }] })
      api.get(`/api/batches/${batchP.batchCode}/delivery-area`, { distanceKm: 40, deliveryRadiusKm: 300, longDistance: false, hasCoordinates: true, exceedsDeliveryLimit: false })
    }
    await signIn(page, 'Investor')
    const errors: string[] = []
    page.on('pageerror', (e) => errors.push(e.message))
    await page.goto(`/investor/${p}`)
    await page.waitForTimeout(1500)
    console.log(`SEVEN ${p} unmocked=${JSON.stringify(api.unmocked)} errors=${JSON.stringify(errors)}`)
    await page.screenshot({ path: `${OUT}/investor-${p.replace('/', '-')}.jpg`, type: 'jpeg', quality: 70, fullPage: true })
    api.unmocked.length = 0
  })
}
