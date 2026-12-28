/* Kiểm thử E2E đồng bộ giao diện CrabShare (Desktop 1440×900 & Mobile 390×844) trên toàn bộ 8 phân hệ:
   Public, Trace, Auth, Investor, Operator, Customer/Store, Admin, QC.
   Kiểm tra typography Be Vietnam Pro, icon Phosphor SVG, AccountAvatarMenu góc trên phải,
   zero .o2-out, /profile redirect, 5 trang Hồ sơ cá nhân, Radix Dialog/Popover, ToastHost,
   zero console.error/pageerror và zero tràn ngang. */
import type {
  AccountProfileResponse, AdminDashboardResponse, AuthResponse, OperatorResponse, PartyResponse, PayoutProfileResponse,
} from '../src/shared/api/api.gen'
import { dateFromNow, daysFromNow, expect, expectFlatDialog, reply, signIn, test, userOf, type Api, type Page, type Role } from './support/app'
import { mockAdmin } from './support/admin'
import { claimListReply } from './support/lists'
import { mockCustomer } from './support/customer'
import { mockInvestor, party as investorParty } from './support/investor'
import { farm, mockOperator } from './support/operator'
import { mockPublic, trace } from './support/public'
import { batchGrading, mockQc } from './support/qc'

const DESKTOP = { width: 1440, height: 900 }
const MOBILE = { width: 390, height: 844 }

function trackRuntimeErrors(page: Page) {
  const pageErrors: string[] = []
  const consoleErrors: string[] = []
  page.on('pageerror', (err) => pageErrors.push(err.message))
  page.on('console', (msg) => {
    if (msg.type() === 'error') {
      const text = msg.text()
      if (!text.includes('net::ERR_FAILED')) consoleErrors.push(text)
    }
  })
  return {
    assertClean() {
      expect(pageErrors, 'Không được có lỗi JS runtime (pageerror)').toEqual([])
      expect(consoleErrors, 'Không được có lỗi console.error').toEqual([])
    },
  }
}

async function assertNoHorizontalOverflow(page: Page, contextLabel: string) {
  const dims = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }))
  expect(dims.scrollWidth, `Tràn ngang tại ${contextLabel}`).toBeLessThanOrEqual(dims.innerWidth)
}

async function assertBeVietnamProFont(page: Page, contextLabel: string) {
  const fontFamily = await page.evaluate(() => getComputedStyle(document.body).fontFamily)
  expect(fontFamily, `Body font tại ${contextLabel}`).toMatch(/Be Vietnam Pro/i)
}

function accountProfileFor(role: Role, extra: Partial<AccountProfileResponse> = {}): AccountProfileResponse {
  const u = userOf(role)
  return {
    userId: u.userId,
    email: u.email,
    fullName: u.fullName,
    phone: '0901234567',
    status: 'Active',
    hasPassword: true,
    createdAt: daysFromNow(-60),
    lastLoginAt: daysFromNow(-0.1),
    partyCode: 'DT000123',
    roleGrants: [{ roleCode: role, grantedAt: daysFromNow(-60) }],
    qcSummary: null,
    reviewerSummary: null,
    adminSummary: null,
    ...extra,
  }
}

function mockAllProfileEndpoints(api: Api, role: Role) {
  if (role === 'Customer') {
    mockCustomer(api)
    api.get('/api/me/party', {
      partyId: 12,
      partyCode: 'DT000012',
      legalName: 'Nhà hàng Hải Sản Biển Xanh',
      partyType: 'Company',
      registrationNo: '0312345678',
      representative: 'Trần Thu Hà',
      phone: '0901234567',
      verificationStatus: 'Verified',
      rejectReason: null,
      isPlatform: false,
      legalDossierVerified: true,
      roles: [{ roleType: 'Customer', status: 'Active', validFrom: daysFromNow(-30), validTo: null, note: null }],
      sites: [],
    } satisfies PartyResponse)
  } else if (role === 'Investor') {
    mockInvestor(api)
    api.get('/api/auth/profile', accountProfileFor('Investor'))
  } else if (role === 'OperatorMember') {
    mockOperator(api)
    const op: OperatorResponse = { ...farm, farmLatitude: 9.176, farmLongitude: 105.152, farmPhotos: [] }
    const opParty: PartyResponse = {
      partyId: 70,
      partyCode: 'DT000070',
      legalName: farm.legalName,
      partyType: 'Household',
      registrationNo: 'HKD-2026-01',
      representative: 'Nguyễn Văn Năm',
      phone: '0912345678',
      verificationStatus: 'Verified',
      rejectReason: null,
      isPlatform: false,
      legalDossierVerified: true,
      roles: [{ roleType: 'Farmer', status: 'Active', validFrom: daysFromNow(-40), validTo: null, note: null }],
      sites: [],
    }
    const payout: PayoutProfileResponse = {
      ownerType: 'Operator',
      expectedHolderName: farm.legalName,
      recipientVerified: true,
      verificationMethod: 'OperatorApproval',
      account: {
        payoutAccountId: 1,
        bankCode: 'VCB',
        accountNo: '0123456789',
        accountHolderName: farm.legalName,
        nameMatchStatus: 'Matched',
        status: 'Active',
        updatedAt: daysFromNow(-5),
      },
    }
    api.get('/api/operators/me', op)
    api.get(/^\/api\/batches\/[^/]+\/holding$/, {
      stockedAt: daysFromNow(-4),
      expectedEndDate: dateFromNow(16),
      actualEndAt: null,
      received: 400,
      dead: 20,
      restocked: 0,
    })
    api.get('/api/me/party', opParty)
    api.get('/api/me/payout-account', payout)
    api.get('/api/auth/profile', accountProfileFor('OperatorMember', { partyCode: 'DT000070' }))
  } else if (role === 'QcInspector') {
    mockQc(api)
    api.get('/api/auth/profile', accountProfileFor('QcInspector', {
      partyCode: 'DT000201',
      qcSummary: {
        grantedAt: daysFromNow(-90),
        pendingTasksCount: 3,
        incomingInspectedCrabsCount: 145,
        approvedCrabsCount: 320,
        acceptedClaimsCount: 1,
        completedSiteVisitsCount: 9,
      },
    }))
  } else if (role === 'PlatformAdmin') {
    mockAdmin(api)
    api.get('/api/admin/dashboard', {
      from: dateFromNow(-29),
      to: dateFromNow(0),
      asOf: daysFromNow(0),
      confirmedCapital: 25_000_000,
      confirmedContributions: 2,
      totalUsers: 17,
      capitalByDay: [],
      batchesByStatus: [],
      escalatedAlerts: 0,
      latestEscalatedAlerts: [],
      ordersByStatus: [],
      completedOrderRevenue: 0,
      payoutsByStatus: [],
      succeededPayoutAmount: 0,
    } satisfies AdminDashboardResponse)
    api.get('/api/admin/claims', claimListReply([]))
    api.get('/api/admin/shipment-returns', [])
    api.get('/api/admin/tranche-cancellations', [])
    api.get('/api/admin/crab-returns', [])
    api.get('/api/auth/profile', accountProfileFor('PlatformAdmin', {
      adminSummary: {
        grantedAt: daysFromNow(-120),
        auditActionsCount: 84,
        verifiedPartiesCount: 19,
        approvedOperatorsCount: 7,
      },
    }))
  } else if (role === 'EvidenceReviewer') {
    mockAdmin(api)
    api.get('/api/evidence-review', { items: [], page: 1, pageSize: 20, total: 0 })
    api.get('/api/auth/profile', accountProfileFor('EvidenceReviewer', {
      reviewerSummary: {
        grantedAt: daysFromNow(-45),
        pendingFlaggedCount: 4,
        reviewedTotalCount: 28,
        passCount: 20,
        needMoreEvidenceCount: 5,
        failCount: 3,
      },
    }))
  }
}

test('typography Be Vietnam Pro, Phosphor SVG icon và không tràn ngang trên Public, Trace, Auth (Desktop & Mobile)', async ({ page, api }) => {
  test.setTimeout(90_000)
  const errors = trackRuntimeErrors(page)
  mockPublic(api)

  const routes: { path: string; ready: RegExp | string }[] = [
    { path: '/batches', ready: 'Chọn một Lô để góp vốn' },
    { path: '/grading-standards', ready: 'Cua được chia theo khoảng cân và hạng như thế nào' },
    { path: `/trace/${trace.traceCode}`, ready: trace.batchTitle },
    { path: '/login', ready: 'Chào mừng trở lại' },
  ]

  for (const vp of [DESKTOP, MOBILE]) {
    await page.setViewportSize(vp)
    const vpName = `${vp.width}x${vp.height}`
    for (const r of routes) {
      await page.goto(r.path)
      await expect(page.getByText(r.ready).first()).toBeVisible({ timeout: 20_000 })
      await assertBeVietnamProFont(page, `${r.path} (${vpName})`)
      await assertNoHorizontalOverflow(page, `${r.path} (${vpName})`)

      if (r.path === '/grading-standards') {
        const bodyText = await page.locator('main').innerText()
        expect(bodyText).not.toContain('ⓘ')
        await expect(page.locator('main svg').first()).toBeVisible()
      }
    }
  }
  errors.assertClean()
})

const AUTHENTICATED_SURFACES: {
  label: string
  role: Role
  path: string
  expectedProfilePath: string
}[] = [
  { label: 'Public (/batches)', role: 'Customer', path: '/batches', expectedProfilePath: '/customer/profile' },
  { label: 'Trace', role: 'Customer', path: `/trace/${trace.traceCode}`, expectedProfilePath: '/customer/profile' },
  { label: 'ProfileSetup', role: 'Customer', path: '/profile-setup', expectedProfilePath: '/customer/profile' },
  { label: 'Customer', role: 'Customer', path: '/customer', expectedProfilePath: '/customer/profile' },
  { label: 'Investor', role: 'Investor', path: '/investor', expectedProfilePath: '/investor/profile' },
  { label: 'Operator', role: 'OperatorMember', path: '/operator', expectedProfilePath: '/operator/profile' },
  { label: 'QC', role: 'QcInspector', path: '/qc', expectedProfilePath: '/qc/profile' },
  { label: 'PlatformAdmin', role: 'PlatformAdmin', path: '/admin', expectedProfilePath: '/admin/profile' },
  { label: 'EvidenceReviewer', role: 'EvidenceReviewer', path: '/admin/evidence', expectedProfilePath: '/admin/profile' },
]

test('AccountAvatarMenu góc trên phải thống nhất trên mọi phân hệ đã đăng nhập và không còn .o2-out (Desktop & Mobile)', async ({ page, api }) => {
  test.setTimeout(180_000)
  const errors = trackRuntimeErrors(page)

  for (const s of AUTHENTICATED_SURFACES) {
    mockAllProfileEndpoints(api, s.role)
    if (s.label === 'ProfileSetup') {
      api.get('/api/me/party', {
        partyId: 99,
        partyCode: 'DT000099',
        legalName: 'Quán Cua Mới',
        partyType: 'Household',
        registrationNo: null,
        representative: 'Trần Thu Hà',
        phone: '0901234567',
        verificationStatus: 'Pending',
        rejectReason: null,
        isPlatform: false,
        legalDossierVerified: false,
        roles: [{ roleType: 'Customer', status: 'Pending', validFrom: daysFromNow(0), validTo: null, note: null }],
        sites: [],
      } satisfies PartyResponse)
    }
    await signIn(page, s.role)

    for (const vp of [DESKTOP, MOBILE]) {
      await page.setViewportSize(vp)
      const vpLabel = `${s.label} (${vp.width}x${vp.height})`
      await page.goto(s.path)
      await expect(page.getByRole('heading', { level: 1 }).first()).toBeVisible({ timeout: 20_000 })
      await assertBeVietnamProFont(page, vpLabel)
      await assertNoHorizontalOverflow(page, vpLabel)

      // Không còn nút đăng xuất cũ ở sidebar/sheet và không còn link tài khoản rời ở chân sidebar.
      await expect(page.locator('.o2-out')).toHaveCount(0)
      await expect(page.locator('.o2-me--link')).toHaveCount(0)

      const avatarTrigger = page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ })
      await expect(avatarTrigger, `Avatar trigger tại ${vpLabel}`).toBeVisible()
      await avatarTrigger.click()
      const profileItem = page.getByRole('menuitem', { name: /Hồ sơ cá nhân & bảo mật/ })
      await expect(profileItem).toBeVisible()
      await expect(profileItem).toHaveAttribute('href', s.expectedProfilePath)
      await expect(page.getByRole('menuitem', { name: 'Đăng xuất' })).toBeVisible()
      await page.keyboard.press('Escape')
      await expect(profileItem).toHaveCount(0)
    }
  }

  errors.assertClean()
})

test('route /profile chuyển hướng đúng hồ sơ theo vai trò', async ({ page, api }) => {
  test.setTimeout(90_000)
  const errors = trackRuntimeErrors(page)

  // Chưa đăng nhập truy cập /profile -> về /login
  await page.goto('/profile')
  await expect(page).toHaveURL(/\/login/)

  // Đã đăng nhập -> chuyển tới trang hồ sơ chuẩn của vai trò
  const redirects: { role: Role; expected: RegExp }[] = [
    { role: 'Customer', expected: /\/customer\/profile$/ },
    { role: 'Investor', expected: /\/investor\/profile$/ },
    { role: 'OperatorMember', expected: /\/operator\/profile$/ },
    { role: 'QcInspector', expected: /\/qc\/profile$/ },
    { role: 'PlatformAdmin', expected: /\/admin\/profile$/ },
  ]
  for (const r of redirects) {
    mockAllProfileEndpoints(api, r.role)
    await signIn(page, r.role)
    await page.goto('/profile')
    await expect(page).toHaveURL(r.expected, { timeout: 20_000 })
  }

  errors.assertClean()
})

test('mở Hồ sơ và Đăng xuất qua Avatar Menu trên Mobile (390×844)', async ({ page, api }) => {
  test.setTimeout(90_000)
  const errors = trackRuntimeErrors(page)
  await page.setViewportSize(MOBILE)
  mockAllProfileEndpoints(api, 'Customer')
  await page.goto('/login')
  await page.evaluate((user) => sessionStorage.setItem('crabshare-auth', JSON.stringify({
    state: { token: 'redesign-mobile-token', user, expiresAt: '2099-01-01T00:00:00Z' },
    version: 0,
  })), userOf('Customer'))

  await page.goto('/batches')
  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await page.getByRole('menuitem', { name: /Hồ sơ cá nhân & bảo mật/ }).click()
  await expect(page).toHaveURL(/\/customer\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible({ timeout: 20_000 })
  await assertNoHorizontalOverflow(page, 'Mobile /customer/profile via AvatarMenu')

  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await page.getByRole('menuitem', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL(/127\.0\.0\.1:\d+\/$/)
  expect(await page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token)).toBeNull()

  errors.assertClean()
})

test('5 trang Hồ sơ cá nhân chuẩn SaaS hiển thị phân nhóm rõ ràng trên Desktop & Mobile không tràn ngang', async ({ page, api }) => {
  test.setTimeout(150_000)
  const errors = trackRuntimeErrors(page)

  // 1. Customer: ProfileShell stacked (4 trụ cột + pf-nav) và KHÔNG gọi GET /api/auth/profile
  mockAllProfileEndpoints(api, 'Customer')
  await signIn(page, userOf('Customer', { phone: '0901234567' }))
  for (const vp of [DESKTOP, MOBILE]) {
    await page.setViewportSize(vp)
    await page.goto('/customer/profile')
    await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible({ timeout: 20_000 })
    await expect(page.locator('.pf-hero')).toBeVisible()
    await expect(page.getByRole('navigation', { name: 'Các mục hồ sơ' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Thông tin tài khoản đăng nhập' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Nhà hàng Hải Sản Biển Xanh' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Địa điểm nhận hàng' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Mật khẩu và bảo mật phiên' })).toBeVisible()
    await assertNoHorizontalOverflow(page, `Customer profile (${vp.width}x${vp.height})`)
  }
  expect(api.sent('GET', '/api/auth/profile')).toHaveLength(0)

  // 2. Investor: ProfileShell tabbed (readiness strip + 4 OpTabs)
  mockAllProfileEndpoints(api, 'Investor')
  api.get('/api/me/party', investorParty)
  await signIn(page, 'Investor')
  for (const vp of [DESKTOP, MOBILE]) {
    await page.setViewportSize(vp)
    await page.goto('/investor/profile')
    await expect(page.getByRole('heading', { name: 'Hồ sơ và xác minh', level: 1 })).toBeVisible({ timeout: 20_000 })
    await expect(page.locator('.pf-hero')).toBeVisible()
    await expect(page.getByRole('tablist', { name: 'Các mục của hồ sơ' })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Xác minh danh tính' })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Tài khoản nhận tiền' })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Hồ sơ đối tác' })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Tài khoản & bảo mật' })).toBeVisible()
    await assertNoHorizontalOverflow(page, `Investor profile (${vp.width}x${vp.height})`)
  }

  // 3. Operator: chỉ có thông tin đăng nhập và mật khẩu, không lặp lại hồ sơ hộ nuôi
  mockAllProfileEndpoints(api, 'OperatorMember')
  await signIn(page, 'OperatorMember')
  for (const vp of [DESKTOP, MOBILE]) {
    await page.setViewportSize(vp)
    await page.goto('/operator/profile')
    await expect(page.getByRole('heading', { name: 'Hồ sơ cá nhân & bảo mật', level: 1 })).toBeVisible({ timeout: 20_000 })
    await expect(page.getByRole('main').getByRole('heading', { level: 2 })).toHaveText(['Thông tin tài khoản đăng nhập', 'Mật khẩu'])
    const passwordButton = page.getByRole('button', { name: 'Đổi mật khẩu', exact: true })
    expect(await passwordButton.evaluate((el) => el.scrollWidth <= el.clientWidth), 'Nút Đổi mật khẩu bị cắt chữ').toBe(true)
    await assertNoHorizontalOverflow(page, `Operator profile (${vp.width}x${vp.height})`)
  }

  // 4. Admin, QC: ProfileShell stacked
  const stackedRoles: { role: Role; path: string; h1: string; sectionHeading: string }[] = [
    { role: 'PlatformAdmin', path: '/admin/profile', h1: 'Hồ sơ quản trị và bảo mật', sectionHeading: 'Phạm vi điều hành và nhật ký kiểm toán' },
    { role: 'QcInspector', path: '/qc/profile', h1: 'Hồ sơ kiểm phẩm và bảo mật', sectionHeading: 'Hiệu suất và độ tin cậy kiểm phẩm' },
  ]
  for (const item of stackedRoles) {
    mockAllProfileEndpoints(api, item.role)
    await signIn(page, item.role)
    for (const vp of [DESKTOP, MOBILE]) {
      await page.setViewportSize(vp)
      await page.goto(item.path)
      await expect(page.getByRole('heading', { name: item.h1, level: 1 })).toBeVisible({ timeout: 20_000 })
      await expect(page.locator('.pf-hero')).toBeVisible()
      await expect(page.getByRole('navigation', { name: 'Các mục hồ sơ' })).toBeVisible()
      await expect(page.getByRole('heading', { name: item.sectionHeading })).toBeVisible()
      await assertNoHorizontalOverflow(page, `${item.role} profile (${vp.width}x${vp.height})`)
    }
  }

  errors.assertClean()
})

test('overlays thống nhất: TermsDialog, OpConfirm + ToastHost (đóng thủ công), và GradingSource popover', async ({ page, api }) => {
  test.setTimeout(90_000)
  const errors = trackRuntimeErrors(page)
  await page.setViewportSize(DESKTOP)

  // 1. TermsDialog trên /register (OpModal qua Radix Dialog)
  await page.goto('/register')
  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).click()
  await page.getByRole('button', { name: 'điều khoản sử dụng' }).click()
  const termsDialog = page.getByRole('dialog', { name: 'Điều khoản sử dụng' })
  await expect(termsDialog).toBeVisible()
  await expect(termsDialog.locator('.terms-dialog__body')).toBeVisible()
  await expectFlatDialog(page, termsDialog)
  await expect(termsDialog).toContainText('hoặc Chủ trại nuôi (mở lô và vận hành trại)')
  await expect(termsDialog).not.toContainText('Vai trò Hộ nuôi')
  await termsDialog.locator('.op-modal__foot').getByRole('button', { name: 'Đóng', exact: true }).click()
  await expect(termsDialog).toHaveCount(0)

  // 2. OpConfirm modal + ToastHost + nút đóng thủ công trên /customer/profile
  mockAllProfileEndpoints(api, 'Customer')
  api.put('/api/auth/profile', (call): AuthResponse => {
    const body = call.body as { fullName: string; phone: string | null }
    return {
      accessToken: 'token-toast-test',
      expiresAt: '2099-01-01T00:00:00Z',
      user: userOf('Customer', { fullName: body.fullName, phone: body.phone }),
    }
  })
  await signIn(page, userOf('Customer', { phone: '0901234567' }))
  await page.goto('/customer/profile')
  await page.getByRole('button', { name: 'Cập nhật tài khoản' }).click()
  const editDialog = page.getByRole('dialog', { name: 'Cập nhật thông tin tài khoản' })
  await expect(editDialog).toBeVisible()
  await expectFlatDialog(page, editDialog)
  await editDialog.getByLabel(/Họ và tên/).fill('Trần Thu Hà (Đã lưu)')
  await editDialog.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(editDialog).toHaveCount(0)

  const toastEl = page.locator('.op-toast[role="status"]')
  await expect(toastEl).toContainText('Đã cập nhật thông tin tài khoản.')
  await toastEl.getByRole('button', { name: 'Đóng thông báo' }).click()
  await expect(toastEl).toHaveCount(0)

  // 3. GradingSource popover (Radix Popover) trên trang duyệt phân hạng QC
  mockQc(api)
  await signIn(page, 'QcInspector')
  await page.goto(`/qc/grading/${batchGrading.batchCode}`)
  await expect(page.getByRole('heading', { name: batchGrading.title, level: 1 })).toBeVisible({ timeout: 20_000 })
  const sourceTrigger = page.getByRole('button', { name: 'Nguồn · Chỉ số C' }).first()
  await sourceTrigger.click()
  await expect(sourceTrigger).toHaveAttribute('aria-expanded', 'true')
  await expect(page.locator('.grading-source__panel').getByText(/Đây là chỉ số độ đầy theo hình thái/)).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(sourceTrigger).toHaveAttribute('aria-expanded', 'false')

  errors.assertClean()
})

test('EvidenceReviewer trên trang công khai có Trang của tôi trỏ tới /admin/evidence', async ({ page, api }) => {
  const errors = trackRuntimeErrors(page)
  mockPublic(api)
  api.get('/api/public/farms', [])
  api.get('/api/batches', { items: [], page: 1, pageSize: 100, total: 0 })
  await signIn(page, 'EvidenceReviewer')
  await page.goto('/batches')
  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  const reviewerMenuItem = page.getByRole('menuitem', { name: 'Trang của tôi' })
  await expect(reviewerMenuItem).toBeVisible()
  await expect(reviewerMenuItem).toHaveAttribute('href', '/admin/evidence')
  await expect(page.getByRole('menu')).toHaveCSS('border-radius', '8px')
  await expect(page.getByRole('menuitem', { name: /^Cổng/ })).toHaveCount(0)
  errors.assertClean()
})

test('tài khoản kiêm EvidenceReviewer và Customer trên /customer/profile thấy Thẩm định bằng chứng -> /admin/evidence', async ({ page, api }) => {
  const errors = trackRuntimeErrors(page)
  mockAllProfileEndpoints(api, 'Customer')
  await signIn(page, userOf('Customer', { roles: ['EvidenceReviewer', 'Customer'], phone: '0901234567' }))
  await page.goto('/customer/profile')
  await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible({ timeout: 20_000 })
  const switcherLink = page.locator('.pf-aside-group').getByRole('link', { name: /Thẩm định bằng chứng/ })
  await expect(switcherLink).toBeVisible()
  await expect(switcherLink).toHaveAttribute('href', '/admin/evidence')
  errors.assertClean()
})

test('Investor truy cập /register-operator không thấy Đăng ký làm người nuôi trong AccountAvatarMenu', async ({ page, api }) => {
  const pageErrors: string[] = []
  page.on('pageerror', (err) => pageErrors.push(err.message))

  api.get('/api/operators/me', () => reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', investorParty)
  await signIn(page, userOf('Investor', { roles: ['Investor'], operatorId: null }))
  await page.goto('/register-operator')
  await expect(page.getByText(/Tài khoản Nhà đầu tư không thể đăng ký làm Chủ trại\./)).toBeVisible({ timeout: 20_000 })

  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await expect(page.getByRole('menuitem', { name: /Hồ sơ cá nhân & bảo mật/ })).toBeVisible()
  await expect(page.getByRole('menuitem', { name: 'Đăng ký làm người nuôi' })).toHaveCount(0)
  await expect(page.getByRole('menuitem', { name: 'Trang của tôi' })).toHaveAttribute('href', '/investor')
  expect(pageErrors).toEqual([])
})
