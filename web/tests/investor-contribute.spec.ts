/* /investor/contribute/:code — Luồng góp vốn năm bước: xác minh danh tính, công bố rủi ro, số tiền và giữ chỗ, chuyển khoản VietQR, hợp đồng.
   Bước hiện tại do dữ liệu của máy chủ quyết định, nên máy chủ giả lập ở đây đổi trạng thái theo từng lời gọi ghi như backend thật. */
import type {
  AcknowledgeRiskRequest, ContractResponse, ContractSummary, ContributionResponse, FundingBatchResponse, PaymentRequestResponse, PortfolioDetail,
  ReserveContributionRequest, RiskAcknowledgementResponse, RiskDisclosureResponse,
} from '../src/shared/api/api.gen'
import { dateFromNow, daysFromNow, expect, reply, signIn, test, vnd, vndPattern, type Api, type Page } from './support/app'
import { LEGAL_NOTICE, NEW, PDF, REFERENCE, fundingNew, investor, kycVerified, panel, paymentFor, reserved, riskDisclosure } from './support/investor'
import { withGroup } from './support/lists'

const URL = `/investor/contribute/${NEW}`
const CONTRACT_NO = 'HD-2611-0905'
/** Mã băm của file hợp đồng đổi sau mỗi chữ ký; trang tải lại PDF khi mã băm đổi. */
const HASH = { Draft: 'd4'.repeat(32), OperatorSigned: 'e5'.repeat(32), InvestorSigned: 'c3'.repeat(32), FullySigned: 'f6'.repeat(32) }

interface Server {
  funding: FundingBatchResponse
  /** Các khoản góp của tôi ở Lô này. */
  mine: ContributionResponse[]
  risk: RiskDisclosureResponse
  payment: PaymentRequestResponse | null
  contract: ContractResponse | null
}

const operatorSignature = { role: 'Operator', order: 1, signerName: 'Nguyễn Văn Năm', signedAt: daysFromNow(0), signedHash: HASH.OperatorSigned, providerReference: 'SIG-OP-905' }
const investorSignature = { role: 'Investor', order: 2, signerName: investor.fullName, signedAt: daysFromNow(0), signedHash: HASH.InvestorSigned, providerReference: 'SIG-IV-905' }

type Stage = 'Draft' | 'OperatorSigned' | 'InvestorSigned' | 'FullySigned'

/**
 * Hợp đồng của khoản góp 905 ở từng chặng (bên nào ký trước cũng được): vừa lập (tôi ký được ngay), người nuôi đã ký (chờ tôi),
 * tôi đã ký (chờ người nuôi), đủ chữ ký.
 */
const contractAt = (stage: Stage, c: ContributionResponse): ContractResponse => ({
  contractId: 4905, contractNo: CONTRACT_NO, status: stage, signingMethod: 'DigitalSignature', batchCode: NEW, batchTitle: fundingNew.title,
  operatorName: fundingNew.operatorName, investorName: investor.fullName, contributionId: c.contributionId, amount: c.amount, contributionStatus: c.status,
  templateVersion: 'HDGV-2026.1', draftHash: HASH.Draft, currentHash: HASH[stage],
  finalHash: stage === 'FullySigned' ? HASH.FullySigned : null, fullySignedAt: stage === 'FullySigned' ? daysFromNow(0) : null, createdAt: daysFromNow(0),
  signatures: { Draft: [], OperatorSigned: [operatorSignature], InvestorSigned: [investorSignature], FullySigned: [operatorSignature, investorSignature] }[stage],
  nextSigner: stage === 'OperatorSigned' ? 'Investor' : stage === 'InvestorSigned' ? 'Operator' : null,
  canSign: stage === 'Draft' || stage === 'OperatorSigned', awaitingPayment: false, operatorSignDueAt: null, canWithdraw: false, legalNotice: LEGAL_NOTICE,
})

/** Đường cũ: nhà đầu tư đã tải lên file đã ký trước khi bỏ bước Admin duyệt; hợp đồng còn chờ Admin. */
const uploaded = (c: ContractResponse): ContractResponse => ({
  ...c, signingMethod: 'OfflineUpload', currentHash: 'a7'.repeat(32), finalHash: 'a7'.repeat(32), nextSigner: null, canSign: false,
})
/** Ô đồng ý phải đánh dấu trước khi bấm Xác nhận ký (như app ngân hàng). */
const AGREE = 'Tôi đã đọc và đồng ý toàn bộ nội dung hợp đồng.'

const summaryOf = (c: ContractResponse): ContractSummary => withGroup({
  contractId: c.contractId, contractNo: c.contractNo, status: c.status, signingMethod: c.signingMethod, batchCode: c.batchCode, batchTitle: c.batchTitle,
  investorName: c.investorName, amount: c.amount, contributionStatus: c.contributionStatus, nextSigner: c.nextSigner, awaitingPayment: c.awaitingPayment, createdAt: c.createdAt, fullySignedAt: c.fullySignedAt,
}, 'Investor')

const confirmed = (c: ContributionResponse): ContributionResponse => ({ ...c, status: 'Confirmed', confirmedAt: daysFromNow(0) })

/** Chi tiết danh mục của Lô NEW: chỉ có khi tôi đã có khoản được xác nhận. */
const detailOf = (s: Server): PortfolioDetail | null => {
  const paid = s.mine.filter((c) => c.status === 'Confirmed')
  if (paid.length === 0) return null
  const amount = paid.reduce((sum, c) => sum + c.amount, 0)
  return {
    position: {
      batch: {
        code: NEW, title: s.funding.title, operatorName: s.funding.operatorName, crabType: s.funding.crabType, status: 'Funding',
        targetCapital: s.funding.targetCapital, raisedCapital: s.funding.confirmedCapital, minContribution: s.funding.minContribution, cycleDays: 30, seedQuantity: 500,
        fundingDeadline: s.funding.fundingDeadline, stockedAt: null, expectedHarvestDate: null, dayOfCycle: null, aliveCount: null, openAlerts: 0,
      },
      confirmedAmount: amount, capitalRatio: amount / s.funding.confirmedCapital, capitalBasis: 'LiveConfirmed', lastConfirmedAt: paid[0].confirmedAt, settlement: null,
    },
    contributions: paid.map((c) => ({
      id: c.contributionId, amount: c.amount, status: c.status, reservedAt: c.reservedAt, confirmedAt: c.confirmedAt,
      contractNo: s.contract?.contractNo ?? null, contractStatus: s.contract?.status ?? null, fullySignedAt: s.contract?.fullySignedAt ?? null,
    })),
    timeline: [], latestProduction: null,
  }
}

/**
 * Máy chủ giả lập của luồng góp vốn ở Lô NEW. Mặc định: đã xác minh danh tính, chưa xác nhận rủi ro, chưa có khoản góp nào.
 * Trả về trạng thái để test đặt tình huống ban đầu hoặc giả lập việc xảy ra ngoài trang (người nuôi ký, hết hạn giữ chỗ).
 */
function serve(api: Api, start: Partial<Server> = {}): Server {
  const s: Server = {
    funding: { ...fundingNew, me: { kycVerified: true, riskAcknowledged: false } },
    mine: [], risk: { ...riskDisclosure, acknowledgedAt: null }, payment: null, contract: null, ...start,
  }
  const holding = () => s.funding.myActiveReservation

  api.get(`/api/funding/batches/${NEW}`, () => s.funding)
  api.get('/api/me/contributions', () => s.mine)
  api.get('/api/risk-disclosures/active', () => s.risk)
  api.post('/api/risk-acknowledgements', (): RiskAcknowledgementResponse => {
    const acknowledgedAt = daysFromNow(0)
    s.risk = { ...s.risk, acknowledgedAt }
    s.funding = { ...s.funding, me: { ...s.funding.me, riskAcknowledged: true } }
    return { riskDisclosureId: s.risk.riskDisclosureId, versionCode: s.risk.versionCode, acknowledgedAt }
  })
  api.post(`/api/batches/${NEW}/contributions`, (call) => {
    const body = call.body as ReserveContributionRequest
    const amount = body.amount ?? Math.round(((body.pct ?? 0) / 100) * s.funding.targetCapital)
    const made = reserved({ amount })
    s.mine = [...s.mine, made]
    s.funding = { ...s.funding, myActiveReservation: made, reservedCapital: s.funding.reservedCapital + amount, remainingCapacity: s.funding.remainingCapacity - amount }
    return reply(201, made)
  })
  // Gọi lại khi mã còn hạn thì nhận đúng mã cũ.
  api.post('/api/contributions/905/payment-requests', () => (s.payment ??= paymentFor(holding()!)))
  api.get('/api/payment-requests/6001', () => s.payment)
  api.post('/api/dev/payments/simulate', () => {
    const paid = confirmed(holding()!)
    s.payment = { ...s.payment!, status: 'Paid', qrContent: null }
    s.mine = s.mine.map((c) => (c.contributionId === paid.contributionId ? paid : c))
    s.funding = { ...s.funding, myActiveReservation: null, confirmedCapital: s.funding.confirmedCapital + paid.amount, reservedCapital: s.funding.reservedCapital - paid.amount }
    if (s.contract) s.contract = { ...s.contract, contributionStatus: 'Confirmed' }
    return { outcome: 'Matched', transactionId: 77, referenceCode: REFERENCE, paymentRequestId: 6001, purpose: 'Contribution', refundInstructionId: null }
  })
  api.delete('/api/contributions/905', () => {
    const gone = holding()!
    s.mine = s.mine.filter((c) => c.contributionId !== gone.contributionId)
    s.funding = { ...s.funding, myActiveReservation: null, reservedCapital: s.funding.reservedCapital - gone.amount, remainingCapacity: s.funding.remainingCapacity + gone.amount }
    if (s.payment) s.payment = { ...s.payment, status: 'Cancelled', qrContent: null }
    return reply(204)
  })
  api.get('/api/me/sites', [{ siteId: 1 }])
  api.get('/api/me/contracts', () => (s.contract ? [summaryOf(s.contract)] : []))
  api.get(`/api/investor/portfolio/${NEW}`, () => detailOf(s) ?? reply(404, { status: 404, detail: 'Không tìm thấy lô trong danh mục của bạn.' }))
  api.post('/api/contributions/905/contract', () => reply(201, (s.contract ??= contractAt('Draft', s.mine.find((c) => c.contributionId === 905)!))))
  api.get('/api/contracts/4905', () => s.contract)
  api.get('/api/contracts/4905/file', PDF)
  // Như máy chủ thật: người nuôi đã ký thì chữ ký của tôi là chữ ký cuối; chưa thì tôi ký trước và chờ người nuôi.
  api.post('/api/contracts/4905/sign', () =>
    (s.contract = contractAt(s.contract?.status === 'OperatorSigned' ? 'FullySigned' : 'InvestorSigned', s.mine.find((c) => c.contributionId === 905)!)))
  return s
}

/** Tình huống quay lại trang khi đang giữ chỗ 10 triệu: đã xác nhận rủi ro, chưa chuyển khoản. */
const holdingSpot = (): Partial<Server> => {
  const spot = reserved()
  return {
    funding: { ...fundingNew, myActiveReservation: spot, reservedCapital: fundingNew.reservedCapital + spot.amount, remainingCapacity: fundingNew.remainingCapacity - spot.amount },
    mine: [spot], risk: riskDisclosure,
  }
}

const step = (page: Page, n: number) => page.getByText(`Bước ${n}/5: ${['Xác minh danh tính', 'Công bố rủi ro', 'Số tiền góp', 'Chuyển khoản', 'Hợp đồng'][n - 1]}`, { exact: true })

test.beforeEach(async ({ page }) => {
  await signIn(page, 'Investor')
})

test('góp vốn trọn luồng: xác nhận rủi ro, giữ chỗ, chuyển khoản VietQR, ký hợp đồng trước rồi người nuôi ký cho đủ', { tag: '@smoke' }, async ({ page, api }) => {
  test.slow() // có một lần chờ trang tự hỏi lại hợp đồng (5 giây một lần)
  const server = serve(api)
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: fundingNew.title, level: 1 })).toBeVisible()

  // Bước 2: phải cuộn hết bản công bố rồi mới đánh dấu và xác nhận được.
  await expect(step(page, 2)).toBeVisible()
  await expect(panel(page, 'Công bố rủi ro').getByText('RR-2026.2')).toBeVisible()
  const disclosure = page.getByRole('document', { name: 'Nội dung công bố rủi ro' })
  await expect(disclosure.getByRole('heading', { name: 'Công bố rủi ro khi góp vốn vào Lô' })).toBeVisible()
  await expect(disclosure.getByRole('listitem')).toHaveCount(14)
  const acknowledge = page.getByRole('button', { name: 'Xác nhận đã đọc' })
  await expect(page.getByRole('checkbox', { name: 'Cuộn tới cuối để xác nhận.' })).toBeDisabled()
  await expect(acknowledge).toBeDisabled()
  await disclosure.evaluate((box) => box.scrollTo(0, box.scrollHeight))
  await expect(acknowledge).toBeDisabled()
  await page.getByRole('checkbox', { name: 'Tôi đã đọc hết và hiểu các rủi ro trên.' }).check()
  await acknowledge.click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã ghi nhận xác nhận rủi ro.' })).toBeVisible()
  const acknowledged: AcknowledgeRiskRequest = { riskDisclosureId: 4, scrolledToEnd: true }
  expect(api.sent('POST', '/api/risk-acknowledgements').map((c) => c.body)).toEqual([acknowledged])

  // Bước 3: chọn nhanh 10 triệu, xác nhận trong hộp thoại rồi mới giữ chỗ.
  await expect(step(page, 3)).toBeVisible()
  await expect(page.getByText(`Từ ${vnd(2_000_000)} đến ${vnd(90_000_000)}`)).toBeVisible()
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })
  await expect(reserve).toBeDisabled()
  await page.getByRole('button', { name: vnd(10_000_000), exact: true }).click()
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveValue('10.000.000')
  await reserve.click()
  const confirm = page.getByRole('dialog', { name: `Giữ chỗ ${vnd(10_000_000)}` })
  await expect(confirm).toContainText(`Lô ${NEW}`)
  await expect(confirm).toContainText('Mười triệu đồng')
  expect(api.sent('POST', `/api/batches/${NEW}/contributions`)).toEqual([])
  await confirm.getByRole('button', { name: 'Giữ chỗ', exact: true }).click()
  await expect(page.getByRole('status').filter({ hasText: `Đã giữ chỗ ${vnd(10_000_000)} tới` })).toBeVisible()
  const reservation: ReserveContributionRequest = { amount: 10_000_000 }
  expect(api.sent('POST', `/api/batches/${NEW}/contributions`).map((c) => c.body)).toEqual([reservation])

  // Bước 4: trang tự xin mã VietQR một lần; số tài khoản nằm sau bước chuyển khoản thủ công.
  await expect(step(page, 4)).toBeVisible()
  await expect(page.getByText(/Giữ chỗ còn \d\d:\d\d/)).toBeVisible()
  await expect(page.getByRole('img', { name: `Mã VietQR chuyển ${vnd(10_000_000)}, nội dung ${REFERENCE}` })).toBeVisible()
  await expect(page.getByText('Mã thử nghiệm, không chuyển tiền thật.')).toBeVisible()
  await expect(page.getByRole('timer')).toContainText('Mã hết hạn sau')
  await expect(page.getByText('9704001122334455')).toBeHidden()
  await page.getByRole('button', { name: 'Không quét được mã? Chuyển khoản thủ công' }).click()
  await expect(page.getByText('9704001122334455')).toBeVisible()
  await expect(page.getByText('Ngân hàng thử nghiệm')).toBeVisible()
  expect(api.sent('POST', '/api/contributions/905/payment-requests').map((c) => c.body)).toEqual([null])

  // Ngân hàng báo có (nút giả lập của bản dev): trang tự sang bước hợp đồng, không cần gửi biên lai.
  await page.getByRole('button', { name: 'Giả lập đã chuyển khoản' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã nhận tiền. Kiểm tra chữ ký để hoàn tất khoản góp.' })).toBeVisible()
  expect(api.sent('POST', '/api/dev/payments/simulate').map((c) => c.body)).toEqual([{ referenceCode: REFERENCE }])

  // Bước 5: hợp đồng đã tự lập từ mẫu lúc giữ chỗ. Hai bước: xem hợp đồng, đánh dấu đồng ý rồi bấm Xác nhận ký. Không tải file, không chờ Admin.
  await expect(step(page, 5)).toBeVisible()
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByRole('button', { name: 'Lập hợp đồng từ mẫu' })).toHaveCount(0)
  await expect(contract.getByText(LEGAL_NOTICE)).toBeVisible()
  await expect(contract.getByText(CONTRACT_NO, { exact: true })).toBeVisible()
  await expect(contract.getByRole('heading', { level: 3 })).toHaveText(['1Bước 1. Xem hợp đồng', '2Bước 2. Xác nhận ký'])
  const signers = contract.getByRole('listitem')
  await expect(signers).toHaveText([/Người nuôi: HTX Phú Tân.*Chưa ký/, /Nhà đầu tư: Lê Minh Khôi.*Chưa ký/])
  await expect(contract.getByTitle(`Hợp đồng ${CONTRACT_NO}`)).toBeVisible()
  await expect(contract.getByRole('link', { name: 'Tải file PDF' })).toHaveAttribute('download', `${CONTRACT_NO}.pdf`)
  await expect(contract.locator('input[type=file]')).toHaveCount(0)

  // Bên nào ký trước cũng được: tôi ký ngay, không chờ người nuôi. Chưa đánh dấu đồng ý thì chưa bấm Xác nhận ký được.
  const sign = contract.getByRole('button', { name: 'Xác nhận ký' })
  await expect(sign).toBeDisabled()
  await contract.getByRole('checkbox', { name: AGREE }).check()
  await sign.click()
  const signing = page.getByRole('dialog', { name: `Ký hợp đồng ${CONTRACT_NO}` })
  await expect(signing.getByText('Ký xong thì hệ thống báo bên kia ký tiếp. Đã ký thì không sửa được nội dung.')).toBeVisible()
  await signing.getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()

  // Tôi đã ký trước: chờ người nuôi, hệ thống đã báo người nuôi.
  await expect(signing).toHaveCount(0)
  await expect(page.getByRole('status').filter({ hasText: 'Đã ký hợp đồng. Đã báo người nuôi ký.' })).toBeVisible()
  await expect(signers).toHaveText([/Người nuôi: HTX Phú Tân.*Chưa ký/, /Nhà đầu tư: Lê Minh Khôi.*Đã ký/])
  await expect(contract.getByText('Bạn đã ký. Chờ người nuôi ký là hợp đồng đủ chữ ký, hệ thống đã báo cho người nuôi.')).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toHaveCount(0)

  // Người nuôi ký ở nơi khác: trang tự hỏi lại 5 giây một lần và thấy đủ chữ ký, không chờ Admin.
  server.contract = contractAt('FullySigned', server.mine[0])
  await expect(contract.getByText(/^Hợp đồng đủ chữ ký hai Bên/)).toBeVisible({ timeout: 12_000 })
  await expect(signers).toHaveText([/Người nuôi: HTX Phú Tân.*Đã ký/, /Nhà đầu tư: Lê Minh Khôi.*Đã ký/])
  await expect(contract.getByRole('link', { name: 'Xem Lô đã góp' })).toHaveAttribute('href', `/investor/portfolio/${NEW}`)

  expect(api.writes()).toEqual([
    'POST /api/risk-acknowledgements',
    `POST /api/batches/${NEW}/contributions`,
    'POST /api/contributions/905/payment-requests',
    'POST /api/contributions/905/contract',
    'POST /api/dev/payments/simulate',
    'POST /api/contracts/4905/sign',
  ])
})

test('chưa xác minh danh tính thì dừng ở bước 1 và chỉ có lối sang hồ sơ', { tag: '@smoke' }, async ({ page, api }) => {
  serve(api, { funding: { ...fundingNew, me: { kycVerified: false, riskAcknowledged: false } } })
  await page.goto(URL)
  await expect(step(page, 1)).toBeVisible()
  await expect(page.getByText('Bạn chưa xác minh danh tính.')).toBeVisible()
  await expect(page.getByRole('main').getByRole('link', { name: 'Xác minh danh tính' })).toHaveAttribute('href', '/investor/profile?tab=verification')
  await expect(page.getByRole('button', { name: 'Xác nhận đã đọc' })).toHaveCount(0)
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)
  // Chưa tới bước rủi ro nên chưa tải bản công bố, và không ghi gì.
  expect(api.sent('GET', '/api/risk-disclosures/active')).toEqual([])
  expect(api.writes()).toEqual([])
})

test('tài khoản chủ trại bị chặn góp vốn do quy định tách bạch vai trò', { tag: '@smoke' }, async ({ page, api }) => {
  serve(api, { funding: { ...fundingNew, me: { kycVerified: true, riskAcknowledged: true, blockedByOperatorRole: true } } })
  await page.goto(URL)
  await expect(page.getByRole('heading', { name: 'Không thể góp vốn từ tài khoản Chủ trại' })).toBeVisible()
  await expect(page.getByRole('alert')).toContainText('tách bạch vai trò')
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)
})

test('số tiền dưới mức tối thiểu hoặc quá phần còn nhận thì không giữ chỗ được', { tag: '@smoke' }, async ({ page, api }) => {
  serve(api, { funding: fundingNew, risk: riskDisclosure })
  await page.goto(URL)
  await expect(step(page, 3)).toBeVisible()
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })

  await amount.fill('1500000')
  await expect(amount).toHaveValue('1.500.000')
  await expect(page.getByText(`Góp tối thiểu ${vnd(2_000_000)}.`)).toBeVisible()
  await expect(reserve).toBeDisabled()

  await amount.fill('95000000')
  await expect(page.getByText(`Lô chỉ còn nhận ${vnd(90_000_000)}.`)).toBeVisible()
  await expect(reserve).toBeDisabled()
  // Enter trong ô cũng không mở hộp xác nhận.
  await amount.press('Enter')
  await expect(page.getByRole('dialog')).toHaveCount(0)

  // Nút chọn nhanh chỉ có các mức nằm trong khoảng được góp.
  await expect(page.getByRole('button', { name: vnd(2_000_000), exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: vnd(50_000_000), exact: true })).toBeVisible()
  await amount.fill('90000000')
  await expect(reserve).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('góp xong thì Lô phải vừa đủ vốn hoặc còn ít nhất bằng mức góp tối thiểu', { tag: '@smoke' }, async ({ page, api }) => {
  serve(api, { funding: fundingNew, risk: riskDisclosure })
  await page.goto(URL)
  await expect(step(page, 3)).toBeVisible()
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })

  // Lô còn nhận 90 triệu, góp tối thiểu 2 triệu: góp 89 triệu sẽ để lại 1 triệu không ai góp được.
  await amount.fill('89000000')
  await expect(page.getByText(`Góp tối đa ${vnd(88_000_000)}, hoặc góp đủ ${vnd(90_000_000)}.`)).toBeVisible()
  await expect(reserve).toBeDisabled()
  await amount.fill('88000000')
  await expect(reserve).toBeEnabled()
  // Nút chọn nhanh có thêm mức góp hết phần còn lại.
  await page.getByRole('button', { name: vnd(90_000_000), exact: true }).click()
  await expect(amount).toHaveValue('90.000.000')
  await expect(reserve).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('Lô còn nhận chưa tới hai lần mức tối thiểu thì chỉ góp đủ phần còn lại', async ({ page, api }) => {
  serve(api, { funding: { ...fundingNew, remainingCapacity: 3_000_000 }, risk: riskDisclosure })
  await page.goto(URL)
  await expect(step(page, 3)).toBeVisible()
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  await expect(amount).toHaveAccessibleName(new RegExp(`Góp đủ ${vndPattern(3_000_000)}`))
  // Chỉ còn một nút chọn nhanh: đúng phần còn lại.
  await expect(page.getByRole('button', { name: vnd(2_000_000), exact: true })).toHaveCount(0)
  await amount.fill('2000000')
  await expect(page.getByText(`Hãy góp đủ ${vnd(3_000_000)}.`)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeDisabled()
  await page.getByRole('button', { name: vnd(3_000_000), exact: true }).click()
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('giữ chỗ nhiều lần mà không chuyển khoản thì phải chờ; hợp đồng mẫu mở được trước khi giữ chỗ', async ({ page, api }) => {
  serve(api, { funding: { ...fundingNew, reserveBlockedUntil: daysFromNow(1) }, risk: riskDisclosure })
  api.get(`/api/batches/${NEW}/contract-preview`, PDF)
  await page.goto(URL)
  await expect(step(page, 3)).toBeVisible()
  await expect(page.getByText(/Bạn đã giữ chỗ nhiều lần ở Lô này mà chưa chuyển khoản\. Bạn giữ chỗ lại được sau /)).toBeVisible()
  await page.getByRole('textbox', { name: /^Số tiền/ }).fill('5000000')
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeDisabled()

  await page.getByRole('button', { name: 'Xem hợp đồng mẫu' }).click()
  await expect.poll(() => api.sent('GET', `/api/batches/${NEW}/contract-preview`).length).toBe(1)
  expect(api.writes()).toEqual([])
})

test('nhập theo tỷ lệ thì gửi tỷ lệ; máy chủ từ chối thì báo ngay trong hộp xác nhận và ở lại bước số tiền', async ({ page, api }) => {
  serve(api, { funding: fundingNew, risk: riskDisclosure })
  // Người khác vừa giữ hết chỗ: lần đầu máy chủ từ chối, câu báo lỗi của backend có kèm số quy tắc.
  let refused = false
  api.post(`/api/batches/${NEW}/contributions`, (call) => {
    if (!refused) {
      refused = true
      return reply(422, { status: 422, code: 'funding.capacity_exceeded', detail: `Lô chỉ còn nhận ${vnd(2_500_000)} (BR-057).` })
    }
    return reply(201, reserved({ amount: (call.body as ReserveContributionRequest).amount }))
  })
  await page.goto(URL)
  await expect(step(page, 3)).toBeVisible()
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })

  // Hai ô cạnh nhau, số tiền "hoặc" tỷ lệ, không phải mở thêm mục nào.
  await expect(page.getByText('hoặc', { exact: true })).toBeVisible()
  const pct = page.getByRole('textbox', { name: /^Tỷ lệ vốn mục tiêu/ })
  await expect(pct).toHaveAccessibleName(new RegExp(`Phần trăm của ${vndPattern(120_000_000)}`))
  await pct.fill('2,555')
  await expect(page.getByText('Tỷ lệ nhận tối đa hai chữ số thập phân.')).toBeVisible()
  await expect(reserve).toBeDisabled()
  await pct.fill('2,5')
  await expect(amount).toHaveValue('3.000.000')
  await reserve.click()

  const confirm = page.getByRole('dialog', { name: `Giữ chỗ ${vnd(3_000_000)}` })
  await confirm.getByRole('button', { name: 'Giữ chỗ', exact: true }).click()
  await expect(confirm.getByText(`Lô chỉ còn nhận ${vnd(2_500_000)}.`)).toBeVisible()
  const byPct: ReserveContributionRequest = { pct: 2.5 }
  expect(api.sent('POST', `/api/batches/${NEW}/contributions`).map((c) => c.body)).toEqual([byPct])
  await page.keyboard.press('Escape')
  await expect(confirm).toHaveCount(0)
  await expect(step(page, 3)).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'Đã giữ chỗ' })).toHaveCount(0)

  // Gõ lại số tiền thì ô tỷ lệ tự tính theo (2.500.000 / 120.000.000 ≈ 2,08%), và gửi số tiền, không gửi tỷ lệ.
  await amount.fill('2500000')
  await expect(pct).toHaveValue('2,08')
  await reserve.click()
  await page.getByRole('dialog', { name: `Giữ chỗ ${vnd(2_500_000)}` }).getByRole('button', { name: 'Giữ chỗ', exact: true }).click()
  await expect(page.getByRole('status').filter({ hasText: `Đã giữ chỗ ${vnd(2_500_000)} tới` })).toBeVisible()
  const byAmount: ReserveContributionRequest = { amount: 2_500_000 }
  expect(api.sent('POST', `/api/batches/${NEW}/contributions`).map((c) => c.body)).toEqual([byPct, byAmount])
})

test('Lô đã hết hạn góp vốn thì không còn ô nhập, chỉ có lối sang Lô khác', async ({ page, api }) => {
  serve(api, { funding: { ...fundingNew, isOpen: false }, risk: riskDisclosure })
  await page.goto(URL)
  await expect(page.getByText('Lô đã hết hạn hoặc đã chốt vốn.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Xem Lô khác' })).toHaveAttribute('href', '/investor/batches')
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: /Giữ chỗ/ })).toHaveCount(0)
  expect(api.writes()).toEqual([])
})

test('phần còn lại không đủ mức tối thiểu: người đã góp vẫn mở được hợp đồng của mình và ký; ký lỗi thì báo ngay trong hộp xác nhận', async ({ page, api }) => {
  const paid = confirmed(reserved())
  const server = serve(api, {
    funding: { ...fundingNew, confirmedCapital: 149_000_000, reservedCapital: 0, remainingCapacity: 1_000_000 },
    mine: [paid], risk: riskDisclosure, contract: contractAt('OperatorSigned', paid),
  })
  // Lần ký đầu máy chủ từ chối, lần sau nhận.
  let failed = false
  api.post('/api/contracts/4905/sign', () => {
    if (failed) return (server.contract = contractAt('FullySigned', paid))
    failed = true
    return reply(422, { status: 422, code: 'contract.signing_unavailable', detail: 'Dịch vụ ký số đang bận, thử lại sau ít phút.' })
  })
  await page.goto(URL)
  await expect(page.getByText('Phần còn lại không đủ cho mức góp tối thiểu.')).toBeVisible()
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)

  await page.getByRole('button', { name: 'Hợp đồng của khoản đã góp' }).click()
  await expect(step(page, 5)).toBeVisible()
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByText('Người nuôi đã ký')).toBeVisible()
  await contract.getByRole('checkbox', { name: AGREE }).check()
  await contract.getByRole('button', { name: 'Xác nhận ký' }).click()
  const signing = page.getByRole('dialog', { name: `Ký hợp đồng ${CONTRACT_NO}` })
  const confirmSign = signing.getByRole('button', { name: 'Ký hợp đồng', exact: true })
  await confirmSign.click()
  await expect(signing.getByText('Dịch vụ ký số đang bận, thử lại sau ít phút.')).toBeVisible()
  await expect(contract.getByText('Người nuôi đã ký')).toBeVisible()

  await confirmSign.click()
  await expect(signing).toHaveCount(0)
  await expect(contract.getByText(/^Hợp đồng đủ chữ ký hai Bên/)).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/contracts/4905/sign', 'POST /api/contracts/4905/sign'])
})

test('?step=contract mở thẳng bước hợp đồng của khoản đã góp', async ({ page, api }) => {
  const paid = confirmed(reserved())
  serve(api, { funding: fundingNew, mine: [paid], risk: riskDisclosure })
  await page.goto(`${URL}?step=contract`)
  await expect(step(page, 5)).toBeVisible()
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByText(vnd(10_000_000))).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Lập hợp đồng từ mẫu' })).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('quay lại khi đang giữ chỗ: lấy đúng một mã QR; huỷ giữ chỗ phải xác nhận rồi về bước số tiền', async ({ page, api }) => {
  serve(api, holdingSpot())
  await page.goto(URL)
  await expect(step(page, 4)).toBeVisible()
  await expect(page.getByRole('img', { name: `Mã VietQR chuyển ${vnd(10_000_000)}, nội dung ${REFERENCE}` })).toBeVisible()

  await page.getByText('Tuỳ chọn khác').click()
  await page.getByRole('button', { name: 'Huỷ giữ chỗ' }).click()
  const cancel = page.getByRole('dialog', { name: 'Huỷ giữ chỗ' })
  await expect(cancel).toContainText(`${vnd(10_000_000)} ở Lô ${fundingNew.title}`)
  await expect(cancel).toContainText('Đừng chuyển tiền theo mã cũ.')
  expect(api.sent('DELETE', '/api/contributions/905')).toEqual([])
  await cancel.getByRole('button', { name: 'Huỷ giữ chỗ' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã huỷ giữ chỗ.' })).toBeVisible()
  await expect(step(page, 3)).toBeVisible()
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toHaveCount(0)
  await expect(page.getByText(/Giữ chỗ còn/)).toHaveCount(0)
  // Chỗ được trả lại: lại góp được tới 90 triệu.
  await expect(page.getByText(`Từ ${vnd(2_000_000)} đến ${vnd(90_000_000)}`)).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/contributions/905/payment-requests', 'POST /api/contributions/905/contract', 'DELETE /api/contributions/905'])
})

test('giữ chỗ xong hợp đồng tự lập từ mẫu; xem hợp đồng rồi quay về đúng mã QR cũ', async ({ page, api }) => {
  serve(api, holdingSpot())
  await page.goto(URL)
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toBeVisible()

  await expect(page.getByRole('button', { name: 'Xem hợp đồng' })).toBeVisible()
  await page.getByRole('button', { name: 'Xem hợp đồng' }).click()
  await expect(step(page, 5)).toBeVisible()
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByText(CONTRACT_NO, { exact: true })).toBeVisible()
  await expect(contract.getByRole('listitem').first()).toContainText('Chưa ký')

  await contract.getByRole('button', { name: 'Về bước chuyển khoản' }).click()
  await expect(step(page, 4)).toBeVisible()
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/contributions/905/payment-requests', 'POST /api/contributions/905/contract'])
})

test('hết hạn giữ chỗ khi đang chờ chuyển khoản thì mã QR biến mất và trang về bước số tiền', async ({ page, api }) => {
  test.slow() // chờ một lần trang tự hỏi lại yêu cầu chuyển khoản (3 giây một lần)
  const server = serve(api, holdingSpot())
  await page.goto(URL)
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toBeVisible()

  // Máy chủ trả chỗ: yêu cầu chuyển khoản hết hạn, khoản giữ chỗ không còn.
  server.payment = { ...server.payment!, status: 'Expired', qrContent: null }
  server.mine = []
  server.funding = { ...fundingNew }

  await expect(step(page, 3)).toBeVisible({ timeout: 12_000 })
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeDisabled()
  expect(api.writes()).toEqual(['POST /api/contributions/905/payment-requests', 'POST /api/contributions/905/contract'])
})

test('nhận tiền nhưng chưa đủ chữ ký không tuyên bố khoản góp đã xác nhận', async ({ page, api }) => {
  const initial = holdingSpot()
  const server = serve(api, { ...initial, contract: contractAt('OperatorSigned', initial.mine![0]) })
  api.post('/api/dev/payments/simulate', () => {
    server.payment = { ...server.payment!, status: 'Paid', qrContent: null }
    return { outcome: 'Matched', transactionId: 77, referenceCode: REFERENCE, paymentRequestId: 6001, purpose: 'Contribution', refundInstructionId: null }
  })
  await page.goto(URL)
  await expect(page.getByRole('group', { name: 'Thanh toán và hợp đồng' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem hợp đồng', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Giả lập đã chuyển khoản' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã nhận tiền.' })).toBeVisible()
  await expect(page.getByRole('status').filter({ hasText: 'Khoản góp đã được xác nhận' })).toHaveCount(0)
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByText('Người nuôi đã ký', { exact: true })).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toBeVisible()
  expect(server.mine[0].status).toBe('Reserved')
})

/** Hạn gọi vốn của Lô: tiền về mà hợp đồng chưa đủ chữ ký thì máy chủ lùi hạn giữ chỗ tới đây (BR-072/073). */
const FUNDING_DEADLINE = `${dateFromNow(7)}T10:00:00+07:00`
const FUNDING_DEADLINE_TEXT = new Intl.DateTimeFormat('vi-VN', {
  dateStyle: 'short',
  timeStyle: 'short',
  timeZone: 'Asia/Ho_Chi_Minh',
}).format(new Date(FUNDING_DEADLINE))

/** Đang giữ chỗ 10 triệu và tiền đã về, hợp đồng chưa đủ chữ ký (BR-072): khoản góp vẫn giữ chỗ nhưng máy chủ báo paid. */
const paidSpot = (stage: 'Draft' | 'OperatorSigned' | 'InvestorSigned'): Partial<Server> => {
  const initial = holdingSpot()
  const spot = { ...initial.mine![0], paid: true, expiresAt: FUNDING_DEADLINE }
  return { ...initial, funding: { ...initial.funding!, myActiveReservation: spot }, mine: [spot], contract: contractAt(stage, spot) }
}

test('đã trả tiền mà chưa đủ chữ ký: mở lại trang thì vào thẳng bước hợp đồng, không xin mã chuyển khoản mới', async ({ page, api }) => {
  serve(api, paidSpot('Draft'))
  await page.goto(URL)

  await expect(step(page, 5)).toBeVisible()
  await expect(page.getByText('Đã nhận tiền', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Chuyển khoản: đã nhận tiền' })).toBeDisabled()
  const steps = page.getByRole('list', { name: 'Các bước góp vốn' })
  await expect(steps.getByRole('listitem')).toHaveText(['Xác minh danh tính', 'Công bố rủi ro', 'Số tiền góp', 'Chuyển khoản', '5Hợp đồng'])
  await expect(steps.locator('[aria-current="step"]')).toHaveText('5Hợp đồng')
  const contract = panel(page, 'Hợp đồng')
  // Đã trả mà chưa ký: ghi rõ hạn ký và quá hạn thì được hoàn đủ (BR-073), để nhà đầu tư yên tâm.
  await expect(contract.getByText(
    `Đã nhận ${vnd(10_000_000)}. Hạn ký hợp đồng: ${FUNDING_DEADLINE_TEXT}. Tới hạn mà hợp đồng chưa đủ chữ ký thì khoản góp bị huỷ và bạn được hoàn lại đủ ${vnd(10_000_000)}.`,
  )).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Về bước chuyển khoản' })).toHaveCount(0)
  // Chưa ai ký: tôi ký được ngay, không phải chờ người nuôi ký trước.
  await expect(contract.getByRole('listitem')).toHaveText([/Người nuôi: .*Chưa ký/, /Nhà đầu tư: .*Chưa ký/])
  await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toBeDisabled()
  expect(api.writes()).toEqual([])
})

test('đã trả tiền, ký xong thì khoản góp được xác nhận ngay và trang vẫn ở bước hợp đồng để thấy kết quả', async ({ page, api }) => {
  const server = serve(api, paidSpot('OperatorSigned'))
  // Máy chủ thật (BR-072): chữ ký cuối mà tiền đã về thì xác nhận khoản góp, giữ chỗ biến mất.
  api.post('/api/contracts/4905/sign', () => {
    const done = confirmed(server.mine[0])
    server.mine = [done]
    server.funding = {
      ...server.funding, myActiveReservation: null,
      confirmedCapital: server.funding.confirmedCapital + done.amount, reservedCapital: server.funding.reservedCapital - done.amount,
    }
    return (server.contract = contractAt('FullySigned', done))
  })
  await page.goto(URL)
  const contract = panel(page, 'Hợp đồng')
  await contract.getByRole('checkbox', { name: AGREE }).check()
  await contract.getByRole('button', { name: 'Xác nhận ký' }).click()
  await page.getByRole('dialog', { name: `Ký hợp đồng ${CONTRACT_NO}` }).getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã ký hợp đồng. Hợp đồng đủ chữ ký hai Bên.' })).toBeVisible()
  await expect(contract.getByRole('link', { name: 'Xem Lô đã góp' })).toHaveAttribute('href', `/investor/portfolio/${NEW}`)
  await expect(contract.getByText(/^Hợp đồng đủ chữ ký hai Bên/)).toBeVisible()
  await expect(step(page, 5)).toBeVisible()
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)
  expect(api.writes()).toEqual(['POST /api/contracts/4905/sign'])
})

test('đã trả tiền, nhà đầu tư ký trước: chờ người nuôi; người nuôi ký là khoản góp được xác nhận và trang tự cập nhật', async ({ page, api }) => {
  test.slow() // chờ trang tự hỏi lại hợp đồng (5 giây một lần)
  const server = serve(api, paidSpot('Draft'))
  await page.goto(URL)
  const contract = panel(page, 'Hợp đồng')
  await contract.getByRole('checkbox', { name: AGREE }).check()
  await contract.getByRole('button', { name: 'Xác nhận ký' }).click()
  await page.getByRole('dialog', { name: `Ký hợp đồng ${CONTRACT_NO}` }).getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã ký hợp đồng. Đã báo người nuôi ký.' })).toBeVisible()
  await expect(contract.getByText('Bạn đã ký. Chờ người nuôi ký là hợp đồng đủ chữ ký, hệ thống đã báo cho người nuôi.')).toBeVisible()
  // Tiền đã về nhưng chưa đủ chữ ký: vẫn còn hạn ký và cam kết hoàn tiền.
  await expect(contract.getByText(`Hạn ký hợp đồng: ${FUNDING_DEADLINE_TEXT}.`)).toBeVisible()
  await expect(contract.getByRole('link', { name: 'Xem Lô đã góp' })).toHaveCount(0)

  // Người nuôi ký ở nơi khác (BR-072): đủ chữ ký mà tiền đã về thì khoản góp được xác nhận, giữ chỗ biến mất.
  const done = confirmed(server.mine[0])
  server.mine = [done]
  server.funding = {
    ...server.funding, myActiveReservation: null,
    confirmedCapital: server.funding.confirmedCapital + done.amount, reservedCapital: server.funding.reservedCapital - done.amount,
  }
  server.contract = contractAt('FullySigned', done)
  await expect(contract.getByText(/^Hợp đồng đủ chữ ký hai Bên/)).toBeVisible({ timeout: 12_000 })
  await expect(contract.getByRole('link', { name: 'Xem Lô đã góp' })).toHaveAttribute('href', `/investor/portfolio/${NEW}`)
  await expect(contract.getByText('Hạn ký hợp đồng:')).toHaveCount(0)
  await expect(step(page, 5)).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/contracts/4905/sign'])
})

test('file đã ký gửi theo đường cũ còn chờ Admin: báo chờ duyệt; rút file thì quay về đồng ý rồi xác nhận ký', async ({ page, api }) => {
  const initial = paidSpot('OperatorSigned')
  const signedByOperator = initial.contract!
  const server = serve(api, { ...initial, contract: uploaded(signedByOperator) })
  api.delete('/api/contracts/4905/scan', () => (server.contract = signedByOperator))
  await page.goto(URL)
  const contract = panel(page, 'Hợp đồng')
  await expect(contract.getByRole('heading', { level: 3 })).toHaveText(['1Bước 1. Xem hợp đồng', '2Bước 2. Xác nhận ký'])
  await expect(contract.getByText('Chờ duyệt', { exact: true })).toBeVisible()
  await expect(contract.getByText('Tệp đã ký bạn gửi trước đó đang chờ Admin duyệt. Muốn ký xong ngay, hãy rút tệp đó rồi bấm xác nhận ký.')).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toHaveCount(0)
  await expect(contract.locator('input[type=file]')).toHaveCount(0)

  await contract.getByRole('button', { name: 'Rút file, ký trên hệ thống' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Đã rút file đã gửi. Giờ bạn bấm xác nhận ký được.' })).toBeVisible()
  await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toBeDisabled()
  await expect(contract.getByText('Chờ duyệt', { exact: true })).toHaveCount(0)
  expect(api.writes()).toEqual(['DELETE /api/contracts/4905/scan'])
})

/** Kết quả trang /payments/vnpay nhận từ máy chủ sau khi VNPay đưa khách về. */
const vnPayReturn = (paid: boolean) => ({
  signatureValid: true, paid, outcome: paid ? 'Matched' : null, referenceCode: REFERENCE, paymentRequestId: 6001, purpose: 'Contribution', amount: 10_000_000,
  message: paid ? 'Thanh toán thành công.' : 'Bạn đã huỷ giao dịch trên VNPay. Chưa có khoản tiền nào bị trừ.',
})

test('máy chủ bật cổng VNPay: bước chuyển khoản có nút Thanh toán qua VNPay thay mã QR; khách huỷ trên VNPay thì quay lại trả tiếp được', async ({ page, api }) => {
  serve(api, holdingSpot())
  api.get('/api/payments/methods', { vnPay: true })
  // URL giả lập trỏ về chính trang kết quả, như lúc VNPay đưa khách về (spec không ra ngoài máy chủ dev).
  api.post('/api/payments/vnpay/url', { paymentUrl: '/payments/vnpay?vnp_ResponseCode=24&vnp_TxnRef=X', txnRef: `${REFERENCE}101530`, expiresAt: daysFromNow(1) })
  api.get('/api/payments/vnpay/return', vnPayReturn(false))
  await page.goto(URL)
  await expect(step(page, 4)).toBeVisible()

  const pay = page.getByRole('button', { name: 'Thanh toán qua VNPay' })
  await expect(pay).toBeVisible()
  await expect(page.getByRole('img', { name: /Mã VietQR chuyển/ })).toHaveCount(0)
  await expect(page.getByText('Không quét được mã? Chuyển khoản thủ công')).toHaveCount(0)
  // Trả thật trên VNPay sandbox nên không còn nút giả lập của công cụ demo.
  await expect(page.getByRole('button', { name: 'Giả lập đã chuyển khoản' })).toHaveCount(0)
  await expect(page.getByText(vnd(10_000_000)).first()).toBeVisible()
  await expect(page.getByText(REFERENCE, { exact: true })).toBeVisible()

  await pay.click()
  // Chưa trả: về thẳng đúng bước chuyển khoản (không dừng ở trang kết quả), báo lý do, nút VNPay vẫn còn.
  await expect(page).toHaveURL(new RegExp(`${URL}$`))
  await expect(page.getByRole('alert').filter({ hasText: 'Bạn đã huỷ giao dịch trên VNPay.' })).toBeVisible()
  await expect(step(page, 4)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Thanh toán qua VNPay' })).toBeVisible()
  expect(api.sent('POST', '/api/payments/vnpay/url').map((c) => c.body)).toEqual([{ referenceCode: REFERENCE }])
  expect(api.sent('GET', '/api/payments/vnpay/return').map((c) => c.query)).toEqual([{ vnp_ResponseCode: '24', vnp_TxnRef: 'X' }])
})

test('VNPay báo đã trả: về thẳng bước hợp đồng của trang góp vốn, báo đã nhận tiền', async ({ page, api }) => {
  const server = serve(api, holdingSpot())
  api.get('/api/payments/methods', { vnPay: true })
  api.post('/api/payments/vnpay/url', { paymentUrl: '/payments/vnpay?vnp_ResponseCode=00&vnp_TxnRef=X', txnRef: `${REFERENCE}101530`, expiresAt: daysFromNow(1) })
  api.get('/api/payments/vnpay/return', () => {
    // Máy chủ đã ghi nhận tiền: khoản góp sang Confirmed, không còn giữ chỗ.
    const paid = confirmed(server.funding.myActiveReservation!)
    server.mine = server.mine.map((c) => (c.contributionId === paid.contributionId ? paid : c))
    server.funding = { ...server.funding, myActiveReservation: null }
    return vnPayReturn(true)
  })
  await page.goto(URL)
  await page.getByRole('button', { name: 'Thanh toán qua VNPay' }).click()

  await expect(page).toHaveURL(new RegExp(`${URL}\\?step=contract$`))
  await expect(page.getByRole('status').filter({ hasText: `Đã nhận ${vnd(10_000_000)} qua VNPay.` })).toBeVisible()
  await expect(step(page, 5)).toBeVisible()
  await expect(page.getByText('Thanh toán thành công', { exact: true })).toHaveCount(0)
})

test('kết quả VNPay mà không biết khách đang làm dở ở đâu thì vẫn hiện trang kết quả', async ({ page, api }) => {
  api.get('/api/payments/vnpay/return', vnPayReturn(true))
  await page.goto('/payments/vnpay?vnp_ResponseCode=00&vnp_TxnRef=X')
  await expect(page.getByText('Thanh toán thành công', { exact: true })).toBeVisible()
  await expect(page.getByText(vnd(10_000_000))).toBeVisible()
  await expect(page.getByRole('link', { name: 'Quay lại trang đang làm' })).toHaveAttribute('href', '/')
})

test('trang kết quả VNPay mở không kèm tham số thì nói rõ và không gọi máy chủ', async ({ page, api }) => {
  await page.goto('/payments/vnpay')
  await expect(page.getByText('Không có kết quả thanh toán nào để hiển thị')).toBeVisible()
  expect(api.calls).toEqual([])
})

/* ---------- Lô ký trước trả sau (signFirst) ---------- */

/** Lô mới: đã xác nhận rủi ro, mỗi người góp 3 đến 48 triệu. */
const fundingSignFirst: FundingBatchResponse = {
  ...fundingNew, signFirst: true, maxPerInvestor: 48_000_000, myMin: 3_000_000, myMax: 48_000_000, fundingDeadline: daysFromNow(10),
}

const PAID_AT = daysFromNow(0)
const DUE_AT = daysFromNow(1)
const viTime = (iso: string) => new Intl.DateTimeFormat('vi-VN', { dateStyle: 'short', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(iso))

type Spot = 'unsigned' | 'signed' | 'paid'

/** Hợp đồng ở Lô mới: chưa ký thì tới lượt nhà đầu tư; ký rồi mà chưa trả thì người nuôi chờ tiền. */
const newContract = (spot: Spot, c: ContributionResponse): ContractResponse => (spot === 'unsigned'
  ? { ...contractAt('Draft', c), nextSigner: 'Investor' }
  : { ...contractAt('InvestorSigned', c), awaitingPayment: spot === 'signed' })

const spotAt = (spot: Spot, extra: Partial<ContributionResponse> = {}) => reserved({
  ...(spot === 'unsigned' ? {} : { investorSigned: true }),
  ...(spot === 'paid' ? { paid: true, paidAt: PAID_AT, operatorSignDueAt: DUE_AT, expiresAt: FUNDING_DEADLINE } : {}),
  ...extra,
})

/** Máy chủ giả lập của Lô mới: ký đổi investorSigned, tiền về đổi paid. */
function serveNew(api: Api, spot: Spot | null = null, extra: Partial<ContributionResponse> = {}, funding: Partial<FundingBatchResponse> = {}): Server {
  const mine = spot ? spotAt(spot, extra) : null
  const server = serve(api, {
    funding: { ...fundingSignFirst, myActiveReservation: mine, ...funding },
    mine: mine ? [mine] : [], risk: riskDisclosure, contract: mine ? newContract(spot!, mine) : null,
  })
  const hold = (change: Partial<ContributionResponse>) => {
    const next = { ...server.funding.myActiveReservation!, ...change }
    server.mine = server.mine.map((c) => (c.contributionId === next.contributionId ? next : c))
    server.funding = { ...server.funding, myActiveReservation: next }
  }
  api.post('/api/contributions/905/contract', () => (server.funding.myActiveReservation
    ? reply(201, (server.contract ??= newContract('unsigned', server.mine[0])))
    : reply(422, { status: 422, code: 'contract.contribution_inactive', detail: 'Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.' })))
  api.post('/api/contracts/4905/sign', () => {
    hold({ investorSigned: true })
    return (server.contract = newContract('signed', server.mine[0]))
  })
  api.post('/api/dev/payments/simulate', () => {
    server.payment = { ...server.payment!, status: 'Paid', qrContent: null }
    hold({ paid: true, paidAt: PAID_AT, operatorSignDueAt: DUE_AT, expiresAt: FUNDING_DEADLINE })
    server.contract = newContract('paid', server.mine[0])
    return { outcome: 'Matched', transactionId: 77, referenceCode: REFERENCE, paymentRequestId: 6001, purpose: 'Contribution', refundInstructionId: null }
  })
  return server
}

const newStep = (page: Page, n: number) => page.getByText(`Bước ${n}/5: ${['Xác minh danh tính', 'Công bố rủi ro', 'Số tiền góp', 'Hợp đồng', 'Chuyển khoản'][n - 1]}`, { exact: true })
const qr = (page: Page) => page.getByRole('img', { name: /Mã VietQR chuyển/ })

async function signContract(page: Page) {
  const contract = panel(page, 'Hợp đồng')
  await contract.getByRole('checkbox', { name: AGREE }).check()
  await contract.getByRole('button', { name: 'Xác nhận ký' }).click()
  const dialog = page.getByRole('dialog', { name: `Ký hợp đồng ${CONTRACT_NO}` })
  await expect(dialog.getByText('Ký xong thì bạn chuyển khoản, người nuôi ký sau khi tiền về. Đã ký thì không sửa được nội dung.')).toBeVisible()
  await dialog.getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()
}

test('Lô mới: giữ chỗ vào thẳng hợp đồng, ký xong mới có mã chuyển khoản, trả xong chờ người nuôi ký', { tag: '@smoke' }, async ({ page, api }) => {
  await page.setViewportSize({ width: 375, height: 812 })
  serveNew(api)
  await page.goto(URL)
  await expect(newStep(page, 3)).toBeVisible()
  await page.getByRole('button', { name: vnd(10_000_000), exact: true }).click()
  await page.getByRole('button', { name: 'Giữ chỗ 15 phút' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Giữ chỗ', exact: true }).click()

  await expect(newStep(page, 4)).toBeVisible()
  await expect(panel(page, 'Hợp đồng').getByRole('button', { name: 'Xác nhận ký' })).toBeVisible()
  await expect(page.getByText(/song song/)).toHaveCount(0)
  await expect(page.getByRole('group', { name: 'Thanh toán và hợp đồng' })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Về bước chuyển khoản' })).toHaveCount(0)
  expect(api.sent('POST', '/api/contributions/905/payment-requests')).toEqual([])

  await signContract(page)
  await expect(page.getByRole('status').filter({ hasText: 'Đã ký hợp đồng. Bước tiếp theo là chuyển khoản.' })).toBeVisible()
  await expect(newStep(page, 5)).toBeVisible()
  await expect(qr(page)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem hợp đồng' })).toHaveCount(0)
  await expect(page.getByText(/Lô đóng lúc/)).toHaveCount(0)

  await page.getByRole('button', { name: 'Giả lập đã chuyển khoản' }).click()
  await expect(newStep(page, 4)).toBeVisible()
  await expect(page.getByText(`Đã nhận ${vnd(10_000_000)}. Chờ người nuôi ký trước ${viTime(DUE_AT)}.`)).toBeVisible()
  await expect(panel(page, 'Hợp đồng').getByText('Bạn đã ký. Chờ người nuôi ký là hợp đồng đủ chữ ký, hệ thống đã báo cho người nuôi.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' })).toHaveCount(0)
  expect(api.sent('POST', '/api/contributions/905/payment-requests')).toHaveLength(1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
})

test('Lô mới: tải lại trang thì vào đúng bước theo dữ liệu máy chủ, kể cả từ liên kết ?step=contract', async ({ page, api }) => {
  serveNew(api, 'unsigned')
  await page.goto(URL)
  await expect(newStep(page, 4)).toBeVisible()
  expect(api.writes()).toEqual([])

  serveNew(api, 'signed')
  await page.goto(`${URL}?step=contract`)
  await expect(newStep(page, 5)).toBeVisible()
  await expect(qr(page)).toBeVisible()

  serveNew(api, 'paid')
  await page.goto(URL)
  await expect(newStep(page, 4)).toBeVisible()
  await expect(page.getByText('Đã nhận tiền', { exact: true })).toBeVisible()
  await expect(page.getByText(`Chờ người nuôi ký trước ${viTime(DUE_AT)}.`)).toBeVisible()
  expect(api.writes()).toEqual(['POST /api/contributions/905/payment-requests'])
})

test('Lô mới: người nuôi quá hạn thì rút lại được, hộp xác nhận nêu số tiền và trả chỗ', async ({ page, api }) => {
  const server = serveNew(api, 'paid', { operatorSignDueAt: daysFromNow(-1), canWithdraw: true })
  api.post('/api/contributions/905/withdraw', () => {
    server.mine = []
    server.contract = null
    server.funding = { ...fundingSignFirst }
    return reply(204)
  })
  await page.goto(URL)
  await expect(page.getByText(`Đã nhận ${vnd(10_000_000)}. Hợp đồng chưa đủ chữ ký sau 24 giờ. Bạn rút lại được và được hoàn đủ 100%.`, { exact: false })).toBeVisible()
  await page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' }).click()
  const dialog = page.getByRole('dialog', { name: 'Rút lại khoản góp' })
  await expect(dialog).toContainText(`Bạn rút lại ${vnd(10_000_000)} ở Lô ${fundingNew.title}. Chỗ của bạn được trả lại và khoản này được hoàn đủ 100%.`)
  await expect(dialog).not.toContainText(NEW)
  await expect(dialog.getByText(fundingNew.title)).toHaveCount(1)
  expect(api.writes()).toEqual([])
  await dialog.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' }).click()

  await expect(page.getByText(`Đã ghi nhận hoàn ${vnd(10_000_000)}. Admin sẽ chuyển khoản hoàn cho bạn.`)).toBeVisible()
  await expect(newStep(page, 3)).toBeVisible()
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toHaveCount(0)
  expect(api.writes()).toEqual(['POST /api/contributions/905/withdraw'])
})

test('Lô mới: ký đúng lúc hết giờ giữ chỗ thì về bước số tiền, không hiện mã chuyển khoản', async ({ page, api }) => {
  test.slow() // chờ đồng hồ giữ chỗ về 0
  const server = serveNew(api, 'unsigned', { expiresAt: new Date(Date.now() + 8_000).toISOString() })
  api.post('/api/contracts/4905/sign', () => {
    server.mine = []
    server.contract = null
    server.funding = { ...fundingSignFirst }
    return reply(422, { status: 422, code: 'contract.contribution_inactive', detail: 'Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.' })
  })
  await page.goto(URL)
  await expect(newStep(page, 4)).toBeVisible()
  // Đồng hồ giữ chỗ về 0 mà máy chủ vẫn còn thấy giữ chỗ (đồng hồ máy chủ chậm hơn), nên vẫn bấm ký được.
  await page.waitForTimeout(8_000)
  await signContract(page)

  await expect(newStep(page, 3)).toBeVisible({ timeout: 12_000 })
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toBeVisible()
  await expect(qr(page)).toHaveCount(0)
  expect(api.sent('POST', '/api/contributions/905/payment-requests')).toEqual([])
})

test('Lô mới: máy chủ báo khoản giữ chỗ không còn khi đang ký thì về bước số tiền', async ({ page, api }) => {
  const server = serveNew(api, 'unsigned')
  api.post('/api/contracts/4905/sign', () => {
    server.mine = []
    server.contract = null
    server.funding = { ...fundingSignFirst }
    return reply(422, { status: 422, code: 'contract.contribution_inactive', detail: 'Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.' })
  })
  await page.goto(URL)
  await signContract(page)
  await expect(newStep(page, 3)).toBeVisible()
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toBeVisible()
  await expect(qr(page)).toHaveCount(0)
})

test('Lô mới: huỷ giữ chỗ khi chưa ký', async ({ page, api }) => {
  serveNew(api, 'unsigned')
  await page.goto(URL)
  await page.getByText('Tuỳ chọn khác').click()
  await page.getByRole('button', { name: 'Huỷ giữ chỗ' }).click()
  await page.getByRole('dialog', { name: 'Huỷ giữ chỗ' }).getByRole('button', { name: 'Huỷ giữ chỗ' }).click()
  await expect(newStep(page, 3)).toBeVisible()
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toHaveCount(0)
})

test('Lô mới còn dưới 24 giờ: màn chuyển khoản báo giờ đóng Lô và cam kết hoàn', async ({ page, api }) => {
  const deadline = daysFromNow(0.5)
  serveNew(api, 'signed', {}, { fundingDeadline: deadline })
  await page.goto(URL)
  await expect(page.getByText(`Lô đóng lúc ${viTime(deadline)}. Người nuôi chưa ký trước giờ đó thì bạn được hoàn đủ.`)).toBeVisible()
})

test('Lô mới: không góp được thì mỗi lý do có một câu như máy chủ', async ({ page, api }) => {
  const blocked = { myMin: 0, myMax: 0 }
  serveNew(api, null, {}, { ...blocked, amountBlock: 'WaitingForHolds', waitUntil: '2099-03-05T02:30:01Z' })
  await page.goto(URL)
  await expect(page.getByText('Phần còn trống của lô đang được người khác giữ chỗ. Thử lại sau 09:31 ngày 05/03/2099.')).toBeVisible()
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)

  // Người góp trước đã trả tiền: chỗ chỉ trống khi người nuôi không ký kịp, không phải khi hết giờ giữ chỗ.
  serveNew(api, null, {}, { ...blocked, amountBlock: 'WaitingForSignatures', waitUntil: '2099-03-05T02:30:01Z' })
  await page.goto(URL)
  await expect(page.getByText('Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước. Xem lại sau 09:31 ngày 05/03/2099.', { exact: true })).toBeVisible()
  await expect(page.getByRole('textbox', { name: /^Số tiền/ })).toHaveCount(0)
  serveNew(api, null, {}, { ...blocked, amountBlock: 'WaitingForSignatures', reserveBlockedUntil: '2099-03-05T02:30:01Z' })
  await page.goto(URL)
  await expect(page.getByText('Phần còn trống của lô đang chờ người nuôi ký hợp đồng với người góp trước.', { exact: true })).toBeVisible()
  await expect(page.getByText('Bạn giữ chỗ lại được sau 09:31 ngày 05/03/2099.')).toBeVisible()

  serveNew(api, null, {}, { ...blocked, amountBlock: 'Full' })
  await page.goto(URL)
  await expect(page.getByText('Lô đã nhận đủ vốn tối đa.')).toBeVisible()

  const server = serveNew(api, null, {}, { ...blocked, amountBlock: 'InvestorLimit' })
  server.mine = [confirmed(reserved({ amount: 46_000_000 }))]
  await page.goto(URL)
  await expect(page.getByText(`Mỗi nhà đầu tư góp tối đa ${vnd(48_000_000)} ở lô này. Bạn còn được góp ${vnd(2_000_000)}, thấp hơn mức góp ít nhất của lô.`)).toBeVisible()
})

test('Lô mới: chỉ góp được đúng một số tiền thì ô điền sẵn và khoá', async ({ page, api }) => {
  serveNew(api, null, {}, { myMin: 2_500_000, myMax: 2_500_000 })
  await page.goto(URL)
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  await expect(amount).toHaveValue('2.500.000')
  await expect(amount).toBeDisabled()
  await expect(page.getByRole('textbox', { name: /^Tỷ lệ vốn mục tiêu/ })).toBeDisabled()
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeEnabled()
})

test('Lô mới: không áp luật phần lẻ và nút góp hết phần còn lại của Lô cũ', async ({ page, api }) => {
  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })
  const quick = page.getByRole('button', { name: /^[\d.]+\s*đ$/ })
  // Lô còn nhận 50 triệu, tôi góp được 3 đến 48 triệu: góp 48 triệu để lại 2 triệu vẫn được, không có nút 50 triệu vượt trần của tôi.
  serveNew(api, null, {}, { minContribution: 3_000_000, remainingCapacity: 50_000_000 })
  await page.goto(URL)
  await expect(amount).toHaveAccessibleName(new RegExp(`Từ ${vndPattern(3_000_000)} đến ${vndPattern(48_000_000)}`))
  await expect(quick).toHaveText([3_000_000, 5_000_000, 10_000_000, 20_000_000].map((v) => vnd(v)))
  await amount.fill('48000000')
  await expect(reserve).toBeEnabled()

  // Lô còn 22 triệu: góp 20 triệu để lại 2 triệu, người góp cuối được lấy phần lẻ đó.
  serveNew(api, null, {}, { minContribution: 3_000_000, remainingCapacity: 22_000_000, myMax: 22_000_000 })
  await page.goto(URL)
  await expect(quick).toHaveText([3_000_000, 5_000_000, 10_000_000, 20_000_000].map((v) => vnd(v)))
  await page.getByRole('button', { name: vnd(20_000_000), exact: true }).click()
  await expect(reserve).toBeEnabled()
  expect(api.writes()).toEqual([])
})

test('Lô mới: giữ chỗ rồi bỏ nhiều lần thì trang báo giờ được giữ lại trước khi thử, như câu máy chủ từ chối', async ({ page, api }) => {
  const wait = page.getByText('Bạn giữ chỗ lại được sau 09:31 ngày 05/03/2099.')
  serveNew(api, null, {}, { reserveBlockedUntil: '2099-03-05T02:30:01Z' })
  await page.goto(URL)
  await expect(wait).toBeVisible()
  await page.getByRole('textbox', { name: /^Số tiền/ }).fill('5000000')
  await expect(page.getByRole('button', { name: 'Giữ chỗ 15 phút' })).toBeDisabled()

  // Phần trống cũng đang được người khác giữ: giờ hết giữ chỗ của họ chưa phải giờ tôi được giữ chỗ.
  serveNew(api, null, {}, { reserveBlockedUntil: '2099-03-05T02:30:01Z', myMin: 0, myMax: 0, amountBlock: 'WaitingForHolds', waitUntil: '2099-03-04T02:30:01Z' })
  await page.goto(URL)
  await expect(page.getByText('Thử lại sau 09:31 ngày 04/03/2099.')).toBeVisible()
  await expect(wait).toBeVisible()
  expect(api.writes()).toEqual([])
})

test('Lô mới: tới giờ được giữ chỗ lại thì nút tự mở, không cần tải lại trang', async ({ page, api }) => {
  const server = serveNew(api, null, {}, { reserveBlockedUntil: soon(4_000) })
  await page.goto(URL)
  const reserve = page.getByRole('button', { name: 'Giữ chỗ 15 phút' })
  await page.getByRole('textbox', { name: /^Số tiền/ }).fill('5000000')
  await expect(reserve).toBeDisabled()
  server.funding = { ...server.funding, reserveBlockedUntil: null }
  await expect(reserve).toBeEnabled({ timeout: 15_000 })
})

test('Lô mới: tỷ lệ quy đổi lệch 1 đồng so với mức cho phép vẫn giữ chỗ được', async ({ page, api }) => {
  serveNew(api, null, {}, { targetCapital: 100_000_001, myMin: 10_000_001, myMax: 40_000_000 })
  await page.goto(URL)
  await page.getByRole('textbox', { name: /^Tỷ lệ vốn mục tiêu/ }).fill('10')
  await page.getByRole('button', { name: 'Giữ chỗ 15 phút' }).click()
  await page.getByRole('dialog', { name: `Giữ chỗ ${vnd(10_000_001)}` }).getByRole('button', { name: 'Giữ chỗ', exact: true }).click()
  await expect.poll(() => api.sent('POST', `/api/batches/${NEW}/contributions`).map((c) => c.body)).toEqual([{ pct: 10 }])
})

test('Lô mới: đã xác minh trước đây mà chưa có số CCCD thì được mời xác minh lại', async ({ page, api }) => {
  serveNew(api, null, {}, { me: { kycVerified: false, riskAcknowledged: true } })
  api.get('/api/me/kyc', { ...kycVerified, needsIdNumber: true })
  await page.goto(URL)
  await expect(page.getByText('Cần xác minh lại một lần để góp vốn vào Lô mới.')).toBeVisible()
  await expect(page.getByText('Bạn chưa xác minh danh tính.')).toHaveCount(0)
})

/** Máy chủ trả chỗ vì hết giờ: không còn giữ chỗ, khoản góp sang Expired. Bản hợp đồng Draft cũ có thể vẫn còn trong danh sách. */
function lapse(server: Server) {
  server.mine = server.mine.map((c) => ({ ...c, status: 'Expired' }))
  server.funding = { ...fundingSignFirst }
}
const soon = (ms: number) => new Date(Date.now() + ms).toISOString()
const fundingCalls = (api: Api) => api.sent('GET', `/api/funding/batches/${NEW}`).length

for (const old of ['unsigned', 'signed'] as const) {
  test(`Lô mới: giữ chỗ lại ngay sau khi hết giờ thì ký hợp đồng của khoản mới, không lấy bản ${old === 'signed' ? 'đã ký' : 'chưa ký'} của khoản cũ`, async ({ page, api }) => {
    const held = spotAt('unsigned', { contributionId: 906 })
    const server = serveNew(api, null, {}, { myActiveReservation: held })
    server.mine = [held]
    // Job đóng gọi vốn chạy mỗi phút: trong lúc đó bản cũ vẫn ghi khoản của nó là Reserved.
    const dead = newContract(old, reserved())
    const fresh: ContractResponse = { ...newContract('unsigned', held), contractId: 4906, contractNo: 'HD-2611-0906' }
    let made = false
    api.get('/api/me/contracts', () => [summaryOf(dead), ...(made ? [summaryOf(fresh)] : [])])
    api.get('/api/contracts/4905', dead)
    api.post('/api/contributions/906/contract', () => { made = true; return reply(201, fresh) })
    api.get('/api/contracts/4906', fresh)
    api.get('/api/contracts/4906/file', PDF)
    await page.goto(URL)

    const contract = panel(page, 'Hợp đồng')
    await expect(contract.getByRole('button', { name: 'Xác nhận ký' })).toBeVisible()
    await expect(contract.getByText('HD-2611-0906').first()).toBeVisible()
    await expect(contract.getByText(CONTRACT_NO)).toHaveCount(0)
    await expect(contract.getByText('Bạn đã ký. Chờ người nuôi ký', { exact: false })).toHaveCount(0)
    expect(api.sent('POST', '/api/contributions/906/contract')).toHaveLength(1)
  })
}

test('Lô mới: đồng hồ máy nhanh hơn máy chủ thì bước chuyển khoản hỏi lại tới khi chỗ được trả', async ({ page, api }) => {
  await page.clock.install({ time: Date.now() + 4_000 })
  const server = serveNew(api, 'signed', { expiresAt: soon(3_000) })
  await page.goto(URL)
  await expect(newStep(page, 5)).toBeVisible()
  await page.waitForTimeout(2_000)
  lapse(server)
  await expect(newStep(page, 3)).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toBeVisible()
})

test('Lô mới: đồng hồ máy nhanh thì nút rút lại vẫn hiện, không cần tải lại trang', async ({ page, api }) => {
  await page.clock.install({ time: Date.now() + 4_000 })
  const server = serveNew(api, 'paid', { operatorSignDueAt: soon(3_000) })
  await page.goto(URL)
  await expect(newStep(page, 4)).toBeVisible()
  await page.waitForTimeout(2_000)
  server.funding = { ...server.funding, myActiveReservation: { ...server.funding.myActiveReservation!, canWithdraw: true } }
  await expect(page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' })).toBeVisible({ timeout: 15_000 })
})

test('Lô mới: mã hết hạn mà trang còn nhớ giữ chỗ cũ thì Giữ chỗ lại tải lại Lô', async ({ page, api }) => {
  const server = serveNew(api, 'signed')
  await page.goto(URL)
  await expect(qr(page)).toBeVisible()
  const before = fundingCalls(api)
  server.payment = { ...server.payment!, status: 'Expired', qrContent: null }
  const again = page.getByRole('button', { name: 'Giữ chỗ lại' })
  await expect(again).toBeVisible({ timeout: 10_000 })
  await expect.poll(() => fundingCalls(api)).toBeGreaterThan(before)
  lapse(server)
  await again.click()
  await expect(newStep(page, 3)).toBeVisible()
})

test('Lô mới: hết giờ giữ chỗ ở bước chuyển khoản thì về bước số tiền, tải lại số liệu không làm mất số đang gõ', async ({ page, api }) => {
  await page.clock.install()
  const server = serveNew(api, 'signed', { expiresAt: soon(4_000) })
  await page.goto(URL)
  await expect(newStep(page, 5)).toBeVisible()
  await page.waitForTimeout(3_000)
  lapse(server)
  await expect(newStep(page, 3)).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toBeVisible()
  await expect(qr(page)).toHaveCount(0)

  const amount = page.getByRole('textbox', { name: /^Số tiền/ })
  await amount.fill('7000000')
  // Số liệu đã cũ quá staleTime thì có mạng lại là tải lại.
  await page.clock.fastForward('00:31')
  const before = api.sent('GET', '/api/me/contributions').length
  await page.evaluate(() => { window.dispatchEvent(new Event('offline')); window.dispatchEvent(new Event('online')) })
  await expect.poll(() => api.sent('GET', '/api/me/contributions').length).toBeGreaterThan(before)
  await expect(amount).toHaveValue('7.000.000')
  await expect(newStep(page, 3)).toBeVisible()
})

test('Lô mới: tạo mã lỗi sau khi ký thì có nút Thử lại', async ({ page, api }) => {
  const server = serveNew(api, 'signed')
  let calls = 0
  api.post('/api/contributions/905/payment-requests', () => (++calls === 1
    ? reply(503, { status: 503, detail: 'Cổng thanh toán đang bận.' })
    : (server.payment ??= paymentFor(server.funding.myActiveReservation!))))
  await page.goto(URL)
  await expect(page.getByText('Cổng thanh toán đang bận.')).toBeVisible()
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(qr(page)).toBeVisible()
  expect(calls).toBe(2)
})

for (const when of ['sau khi trang đã thấy hợp đồng chờ ký', 'trước khi trang tải xong hợp đồng'] as const) {
  test(`Lô mới: người nuôi ký lúc trang đang mở, ${when}, thì thấy hợp đồng đủ chữ ký`, async ({ page, api }) => {
    const server = serveNew(api, 'paid')
    const contract = panel(page, 'Hợp đồng')
    let signed = () => {}
    if (when === 'trước khi trang tải xong hợp đồng') {
      const signing = new Promise<void>((resolve) => { signed = resolve })
      api.get('/api/contracts/4905', async () => { await signing; return server.contract })
    }
    await page.goto(URL)
    await expect(page.getByText(`Chờ người nuôi ký trước ${viTime(DUE_AT)}.`, { exact: false })).toBeVisible()
    if (when === 'trước khi trang tải xong hợp đồng') await expect.poll(() => api.sent('GET', '/api/contracts/4905').length).toBeGreaterThan(0)
    else await expect(contract.getByText('Bạn đã ký. Chờ người nuôi ký', { exact: false })).toBeVisible()
    const done = confirmed(server.mine[0])
    server.mine = [done]
    server.funding = { ...fundingSignFirst }
    server.contract = contractAt('FullySigned', done)
    signed()
    await expect(contract.getByText(/^Hợp đồng đủ chữ ký hai Bên/)).toBeVisible({ timeout: 12_000 })
    await expect(contract.getByRole('link', { name: 'Xem Lô đã góp' })).toBeVisible()
    await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toHaveCount(0)
    await expect(page.getByText(/đang được hoàn/)).toHaveCount(0)
  })
}

test('Lô mới: máy chủ từ chối rút lại thì báo lý do và tải lại', async ({ page, api }) => {
  const server = serveNew(api, 'paid', { operatorSignDueAt: daysFromNow(-1), canWithdraw: true })
  api.post('/api/contributions/905/withdraw', () => {
    server.funding = { ...server.funding, myActiveReservation: { ...server.funding.myActiveReservation!, operatorSignDueAt: DUE_AT, canWithdraw: false } }
    return reply(422, { status: 422, code: 'contribution.not_withdrawable', detail: 'Chỉ rút lại được khoản đã chuyển tiền mà hợp đồng chưa đủ chữ ký sau 24 giờ.' })
  })
  await page.goto(URL)
  await page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' }).click()
  const dialog = page.getByRole('dialog', { name: 'Rút lại khoản góp' })
  await dialog.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' }).click()
  await expect(dialog).toContainText('Chỉ rút lại được khoản đã chuyển tiền mà hợp đồng chưa đủ chữ ký sau 24 giờ.')
  await page.keyboard.press('Escape')
  await expect(page.getByText(`Chờ người nuôi ký trước ${viTime(DUE_AT)}.`, { exact: false })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' })).toHaveCount(0)
  await expect(page.getByText(/Đã ghi nhận hoàn/)).toHaveCount(0)
})

test('Lô mới: đã trả tiền thì nói giờ đóng Lô; đóng Lô mà chưa đủ chữ ký thì nói khoản đang được hoàn, hoàn xong thì thôi', async ({ page, api }) => {
  const server = serveNew(api, 'paid')
  await page.goto(URL)
  await expect(page.getByText(`Lô đóng lúc ${viTime(server.funding.fundingDeadline!)}. Người nuôi chưa ký trước giờ đó thì bạn được hoàn đủ.`, { exact: false })).toBeVisible()

  const refunding = `Khoản ${vnd(10_000_000)} bạn đã chuyển đang được hoàn. Quản trị viên gửi lệnh hoàn tiền.`
  server.mine = [{ ...server.mine[0], status: 'Expired', operatorSignDueAt: null }]
  server.funding = { ...fundingSignFirst, isOpen: false }
  server.contract = null
  await page.goto(URL)
  await expect(page.getByText(refunding)).toBeVisible()

  // Lô huỷ thì hệ thống tự hoàn, không chờ Quản trị viên.
  server.funding = { ...server.funding, status: 'Cancelled' }
  await page.goto(URL)
  await expect(page.getByText(`Khoản ${vnd(10_000_000)} bạn đã chuyển đang được hoàn. Hệ thống tự hoàn tiền về tài khoản của bạn.`)).toBeVisible()

  server.mine = [{ ...server.mine[0], status: 'Refunded' }]
  await page.goto(URL)
  await expect(page.getByText('Lô đã hết hạn hoặc đã chốt vốn.')).toBeVisible()
  await expect(page.getByText(refunding)).toHaveCount(0)
})

test('Lô mới: đã trả tiền mà bản ký tay đang chờ Admin thì không nói là chờ người nuôi ký', async ({ page, api }) => {
  const server = serveNew(api, 'paid')
  server.contract = uploaded(server.contract!)
  await page.goto(URL)
  await expect(page.getByText(`Đã nhận ${vnd(10_000_000)}. Bản ký tay đang chờ Admin đối chiếu. Lô đóng lúc ${viTime(server.funding.fundingDeadline!)}. ` +
    'Hợp đồng chưa đủ chữ ký trước giờ đó thì bạn được hoàn đủ.')).toBeVisible()
  await expect(page.getByText(/người nuôi (chưa )?ký/i)).toHaveCount(0)
})

test('Lô mới: ký xong mà chỗ vừa hết giờ thì nói đúng như vậy, không nói đã báo người nuôi', async ({ page, api }) => {
  const server = serveNew(api, 'unsigned')
  api.post('/api/contracts/4905/sign', () => {
    // Máy chủ nhận chữ ký, nhưng giờ giữ chỗ vừa qua: không còn chờ chuyển khoản, người nuôi không được báo.
    const signed = contractAt('InvestorSigned', server.mine[0])
    lapse(server)
    server.contract = null
    return signed
  })
  await page.goto(URL)
  await signContract(page)
  await expect(page.getByRole('status').filter({ hasText: 'Đã hết thời gian giữ chỗ trong lúc ký. Giữ chỗ lại nếu bạn vẫn muốn góp.' })).toBeVisible()
  await expect(page.getByText(/báo người nuôi/)).toHaveCount(0)
  await expect(newStep(page, 3)).toBeVisible()
})

test('Lô mới: chưa tải được khoản góp thì không nêu số còn được góp', async ({ page, api }) => {
  serveNew(api, null, {}, { myMin: 0, myMax: 0, amountBlock: 'InvestorLimit' })
  api.get('/api/me/contributions', () => reply(500, { status: 500, detail: 'Lỗi máy chủ.' }))
  await page.goto(URL)
  await expect(page.getByText(`Mỗi nhà đầu tư góp tối đa ${vnd(48_000_000)} ở lô này.`, { exact: true })).toBeVisible()
  await expect(page.getByText(/Bạn còn được góp/)).toHaveCount(0)
})

test('Lô cũ: ký bị từ chối thì chỉ báo lỗi, không tải lại trang', async ({ page, api }) => {
  serve(api, holdingSpot())
  api.post('/api/contracts/4905/sign', () => reply(422, { status: 422, code: 'contract.contribution_inactive', detail: 'Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.' }))
  await page.goto(`${URL}?step=contract`)
  const contract = panel(page, 'Hợp đồng')
  await contract.getByRole('checkbox', { name: AGREE }).check()
  const before = fundingCalls(api)
  await contract.getByRole('button', { name: 'Xác nhận ký' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Ký hợp đồng', exact: true }).click()
  await expect(page.getByText('Khoản góp đã hết hạn giữ chỗ hoặc đã hoàn tiền nên không ký tiếp được.').first()).toBeVisible()
  await page.waitForTimeout(1_000)
  expect(fundingCalls(api)).toBe(before)
})

test('Lô cũ: đồng hồ máy nhanh hơn máy chủ thì không hỏi lại liên tục', async ({ page, api }) => {
  await page.clock.install({ time: Date.now() + 4_000 })
  const spot = reserved({ expiresAt: soon(3_000) })
  serve(api, { ...holdingSpot(), mine: [spot], funding: { ...fundingNew, myActiveReservation: spot } })
  await page.goto(URL)
  await expect(step(page, 4)).toBeVisible()
  await page.waitForTimeout(2_000)
  const calls = () => [fundingCalls(api), api.sent('GET', '/api/me/contributions').length]
  const before = calls()
  await page.waitForTimeout(9_000)
  expect(calls()).toEqual(before)
})

test('Lô mới: tải khoản góp lỗi đúng lúc hết giữ chỗ thì trang tự hỏi lại cho tới khi được', async ({ page, api }) => {
  const server = serveNew(api, 'signed', { expiresAt: soon(4_000) })
  let down = false
  api.get('/api/me/contributions', () => (down ? reply(500, { status: 500, detail: 'Lỗi máy chủ.' }) : server.mine))
  await page.goto(URL)
  await expect(newStep(page, 5)).toBeVisible()
  down = true
  lapse(server)
  await expect(newStep(page, 4)).toBeVisible({ timeout: 15_000 })
  await page.waitForTimeout(5_000)
  down = false
  await expect(newStep(page, 3)).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText('Đã hết thời gian giữ chỗ.')).toBeVisible()
})

test('Lô mới: một lần hỏi lại bị 503 thì vẫn giữ trang và hỏi tiếp', async ({ page, api }) => {
  await page.clock.install({ time: Date.now() + 4_000 })
  const server = serveNew(api, 'paid', { operatorSignDueAt: soon(5_000) })
  let failNext = false
  api.get(`/api/funding/batches/${NEW}`, () => {
    if (!failNext) return server.funding
    failNext = false
    return reply(503, { status: 503, detail: 'Máy chủ đang bận.' })
  })
  await page.goto(URL)
  await expect(newStep(page, 4)).toBeVisible()
  await page.waitForTimeout(2_000)
  failNext = true
  await expect.poll(() => failNext, { timeout: 10_000 }).toBe(false)
  await page.waitForTimeout(500)
  await expect(newStep(page, 4)).toBeVisible()
  await expect(page.getByText('Không tải được dữ liệu')).toHaveCount(0)
  server.funding = { ...server.funding, myActiveReservation: { ...server.funding.myActiveReservation!, canWithdraw: true } }
  await expect(page.getByRole('button', { name: 'Rút lại, hoàn đủ 100%' })).toBeVisible({ timeout: 10_000 })
})

/** Lần hỏi Lô kế tiếp sau khi gọi hàm trả về thì bị 503. */
function failNextBatch(api: Api, server: Server) {
  let fail = false
  api.get(`/api/funding/batches/${NEW}`, () => {
    if (!fail) return server.funding
    fail = false
    return reply(503, { status: 503, detail: 'Máy chủ đang bận.' })
  })
  return () => { fail = true }
}

async function holdTenMillion(page: Page, beforeConfirm: () => void) {
  await page.getByRole('button', { name: vnd(10_000_000), exact: true }).click()
  await page.getByRole('button', { name: 'Giữ chỗ 15 phút' }).click()
  beforeConfirm()
  await page.getByRole('dialog').getByRole('button', { name: 'Giữ chỗ', exact: true }).click()
}

test('Lô mới: giữ chỗ xong mà lần tải lại Lô bị 503 thì trang tự hỏi lại rồi sang hợp đồng', async ({ page, api }) => {
  const server = serveNew(api)
  const failNext = failNextBatch(api, server)
  await page.goto(URL)
  await holdTenMillion(page, failNext)
  await expect(newStep(page, 4)).toBeVisible()
  await expect(panel(page, 'Hợp đồng').getByRole('button', { name: 'Xác nhận ký' })).toBeVisible()
})

test('Lô cũ: giữ chỗ xong mà lần tải lại Lô bị 503 thì hiện màn hình lỗi có nút Thử lại', async ({ page, api }) => {
  const server = serve(api, { funding: { ...fundingNew, me: { kycVerified: true, riskAcknowledged: true } }, risk: riskDisclosure })
  const failNext = failNextBatch(api, server)
  await page.goto(URL)
  await holdTenMillion(page, failNext)
  await expect(page.getByText('Không tải được dữ liệu')).toBeVisible()
  await page.getByRole('button', { name: 'Thử lại' }).click()
  await expect(step(page, 4)).toBeVisible()
})

test('Lô mới: máy chủ trả lời chậm hơn nhịp hỏi lại thì hết giữ chỗ vẫn về được bước số tiền', async ({ page, api }) => {
  await page.clock.install()
  const server = serveNew(api, 'signed', { expiresAt: soon(60_000) })
  let slow = false
  const waiting: (() => void)[] = []
  api.get(`/api/funding/batches/${NEW}`, async () => {
    if (slow) await new Promise<void>((answer) => waiting.push(answer))
    return server.funding
  })
  await page.goto(URL)
  await expect(newStep(page, 5)).toBeVisible()
  lapse(server)
  slow = true
  await page.clock.fastForward('01:05')
  await expect.poll(() => waiting.length).toBeGreaterThan(0)
  // Mỗi câu trả lời tới sau khi hỏi 5 giây theo đồng hồ của trang, lâu hơn nhịp 4 giây.
  for (let i = 0; i < 4; i++) {
    await page.clock.runFor(5_000)
    waiting.shift()?.()
  }
  await expect(newStep(page, 3)).toBeVisible()
  slow = false
  waiting.splice(0).forEach((answer) => answer())
})

test('chưa khai địa chỉ thì được nhắc trước khi giữ chỗ, vì hợp đồng in địa chỉ của Bên B', async ({ page, api }) => {
  serve(api, { funding: fundingNew, risk: riskDisclosure })
  api.get('/api/me/sites', [])
  await page.goto(URL)
  await expect(page.getByText('Hợp đồng cần địa chỉ của bạn nhưng bạn chưa khai.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Thêm địa chỉ' })).toHaveAttribute('href', '/investor/sites')
})
