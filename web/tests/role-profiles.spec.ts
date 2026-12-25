/* Trang hồ sơ và bảo mật của cả 6 vai trò (5 cổng):
   - Khách hàng (/customer/profile): xem hồ sơ pháp lý + địa điểm nhận hàng + cập nhật tài khoản & đổi mật khẩu, vừa màn di động.
   - Nhà đầu tư (/investor/profile): thanh 3 bước sẵn sàng + tab Tài khoản & bảo mật, giữ nguyên tab mặc định.
   - Người nuôi (/operator -> /operator/profile): bấm avatar góc phải mở ba trang tài khoản; trang hồ sơ chỉ có thông tin đăng nhập và mật khẩu.
   - Nhân viên kiểm phẩm (/qc -> /qc/profile): bấm avatar góc phải mở hồ sơ kiểm phẩm, hiện 5 chỉ số uy tín & nguyên tắc độc lập.
   - Quản trị nền tảng (/admin -> /admin/profile) & Thẩm định bằng chứng (/admin/evidence -> /admin/profile):
     cả hai vai trò mở được /admin/profile, menu Kiểm định bằng chứng vẫn giữ đúng 1 mục. */
import type {
  AccountProfileResponse, AuthResponse, PartyResponse, PayoutProfileResponse,
} from '../src/shared/api/api.gen'
import { TOKEN, daysFromNow, expect, reply, signIn, test, userOf, type Page } from './support/app'
import { mockAdmin } from './support/admin'
import { mockCustomer } from './support/customer'
import { fundingNew, mockInvestor, party as investorParty } from './support/investor'
import { farm, mockOperator } from './support/operator'
import { batchP, mockPublic } from './support/public'
import { mockQc } from './support/qc'

const fitsPhone = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)

async function openProfileFromAvatar(page: Page) {
  await expect(page.locator('.o2-out')).toHaveCount(0)
  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await page.getByRole('menuitem', { name: /Hồ sơ cá nhân/ }).click()
  // Menu có hiệu ứng đóng: chờ đóng hẳn, kẻo mục trong menu trùng chữ với trang hồ sơ.
  await expect(page.getByRole('menu')).toHaveCount(0)
}

const baseProfile = (role: Parameters<typeof userOf>[0], extra: Partial<AccountProfileResponse> = {}): AccountProfileResponse => {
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

test('khách hàng B2B xem hồ sơ, điểm nhận hàng, cập nhật tài khoản và đổi mật khẩu', async ({ page, api }) => {
  mockCustomer(api)
  const customerParty: PartyResponse = {
    partyId: 12, partyCode: 'DT000012', legalName: 'Nhà hàng Hải Sản Biển Xanh', partyType: 'Company',
    registrationNo: '0312345678', representative: 'Trần Thu Hà', phone: '0901234567',
    verificationStatus: 'Verified', rejectReason: null, isPlatform: false, legalDossierVerified: true,
    roles: [{ roleType: 'Customer', status: 'Active', validFrom: daysFromNow(-30), validTo: null, note: null }],
    sites: [
      {
        siteId: 11, siteCode: 'DC-01', siteType: 'DeliveryAddress', name: 'Nhà hàng Quận 1',
        addressLine: '12 Lê Lợi, Quận 1', province: 'TP. Hồ Chí Minh', fullAddress: '12 Lê Lợi, Quận 1, TP. Hồ Chí Minh',
        latitude: 10.77, longitude: 106.7, contactName: 'Trần Thu Hà', contactPhone: '0901234567',
        isDefault: true, status: 'Active', deliveryPinConfirmed: true,
      },
    ],
  }
  api.get('/api/me/party', customerParty)
  api.get('/api/me/sites', customerParty.sites)
  api.get('/api/me/party/documents', [])
  api.get('/api/auth/profile', baseProfile('Customer'))
  api.put('/api/auth/profile', (call): AuthResponse => {
    const body = call.body as { fullName: string; phone: string | null }
    return {
      accessToken: 'token-updated-profile',
      expiresAt: '2099-01-01T00:00:00Z',
      user: userOf('Customer', { fullName: body.fullName, phone: body.phone }),
    }
  })
  api.post('/api/auth/change-password', (): AuthResponse => ({
    accessToken: 'token-rotated-pwd',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer', { fullName: 'Trần Thu Hà (Mới)', phone: '0909888777' }),
  }))

  await signIn(page, userOf('Customer', { phone: '0901234567' }))
  await page.goto('/customer/profile')

  await expect(page.getByRole('heading', { name: 'Hồ sơ', level: 1 })).toBeVisible({ timeout: 20_000 })
  await expect(page.getByText('Sẵn sàng đặt mua B2B')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Nhà hàng Hải Sản Biển Xanh' })).toBeVisible()
  await expect(page.getByText('Mã số thuế', { exact: true })).toBeVisible()
  await expect(page.getByText('Xác minh danh tính eKYC')).toHaveCount(0)
  await expect(page.locator('input[type="file"]')).toHaveCount(0)
  await expect(page.getByText('Nhà hàng Quận 1')).toBeVisible()
  await expect(page.getByText('Đã ghim toạ độ', { exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Cập nhật tài khoản' }).click()
  const editDialog = page.getByRole('dialog', { name: 'Cập nhật thông tin tài khoản' })
  await editDialog.getByLabel(/Họ và tên/).fill('Trần Thu Hà (Mới)')
  await editDialog.getByLabel(/Số điện thoại liên hệ/).fill('0909888777')
  await editDialog.getByRole('button', { name: 'Lưu thay đổi' }).click()
  await expect(editDialog).toHaveCount(0)
  expect(api.sent('PUT', '/api/auth/profile')[0].body).toEqual({ fullName: 'Trần Thu Hà (Mới)', phone: '0909888777' })

  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()
  const pwdDialog = page.getByRole('dialog', { name: 'Đổi mật khẩu đăng nhập' })
  await pwdDialog.getByLabel(/Mật khẩu hiện tại/).fill('old-password-1')
  await pwdDialog.getByLabel(/^Mật khẩu mới/).fill('new-password-2026')
  await pwdDialog.getByLabel(/Nhập lại mật khẩu mới/).fill('new-password-2026')
  await pwdDialog.getByRole('button', { name: 'Cập nhật mật khẩu' }).click()
  await expect(pwdDialog).toHaveCount(0)
  expect(api.sent('POST', '/api/auth/change-password')).toHaveLength(1)

  await page.setViewportSize({ width: 390, height: 844 })
  expect(await fitsPhone(page)).toBe(true)
})

test('khách hàng chưa có mật khẩu mở hộp đổi mật khẩu thì chỉ cần đặt mật khẩu mới', async ({ page, api }) => {
  mockCustomer(api)
  api.get('/api/me/party', { ...investorParty, partyType: 'Individual', roles: [{ roleType: 'Customer', status: 'Active', validFrom: daysFromNow(-10), validTo: null, note: null }] })
  api.get('/api/auth/profile', baseProfile('Customer', { hasPassword: false }))
  api.post('/api/auth/change-password', (): AuthResponse => ({
    accessToken: 'customer-first-password-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer'),
  }))

  await signIn(page, userOf('Customer', { phone: '0901234567' }))
  await page.goto('/customer/profile')
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()

  const dialog = page.getByRole('dialog', { name: 'Thiết lập mật khẩu đăng nhập' })
  await expect(dialog).toBeVisible()
  await expect(dialog.getByLabel(/Mật khẩu hiện tại/)).toHaveCount(0)
  await dialog.getByLabel(/^Mật khẩu mới/).fill('first-pass-4567')
  await dialog.getByLabel(/Nhập lại mật khẩu mới/).fill('first-pass-4567')
  await dialog.getByRole('button', { name: 'Lưu mật khẩu' }).click()
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', '/api/auth/change-password').map((c) => c.body)).toEqual([
    { currentPassword: null, newPassword: 'first-pass-4567' },
  ])
})

test('khách hàng kiêm Nhà đầu tư bị khóa loại đối tác Cá nhân và không hiện lối đăng ký Chủ trại', async ({ page, api }) => {
  mockCustomer(api)
  api.get('/api/me/party', {
    ...investorParty,
    legalName: 'Quán Hải Sản Minh Khôi',
    partyType: 'Individual',
    roles: [
      { roleType: 'Investor', status: 'Active', validFrom: daysFromNow(-40), validTo: null, note: null },
      { roleType: 'Customer', status: 'Active', validFrom: daysFromNow(-10), validTo: null, note: null },
    ],
  })

  await signIn(page, userOf('Customer', { roles: ['Customer', 'Investor'], phone: '0901234567' }))
  await page.goto('/customer/profile')

  await expect(page.getByText(/Tài khoản này đồng thời là Nhà đầu tư cá nhân nên loại đối tác pháp lý được giữ cố định là Cá nhân\./)).toBeVisible({ timeout: 20_000 })
  await expect(page.getByRole('link', { name: /Chuyển sang không gian làm việc/ })).toBeVisible()
  await expect(page.getByRole('link', { name: /Đăng ký làm người nuôi/ })).toHaveCount(0)

  await page.getByRole('button', { name: 'Sửa hồ sơ' }).click()
  const editDialog = page.getByRole('dialog', { name: 'Sửa thông tin đơn vị mua' })
  await expect(editDialog.getByText(/Loại đối tác pháp lý \(Cá nhân\) được quản lý theo hồ sơ Nhà đầu tư cá nhân\./)).toBeVisible()
  await expect(editDialog.getByLabel('Hình thức đơn vị mua')).toHaveCount(0)
  await expect(editDialog.getByLabel('Tên cửa hàng / đơn vị mua hiển thị')).toBeVisible()
})

test('nhà đầu tư mở thanh sẵn sàng và đổi mật khẩu tại tab Tài khoản & bảo mật', async ({ page, api }) => {
  mockInvestor(api)
  api.get('/api/me/party', investorParty)
  api.get('/api/auth/profile', baseProfile('Investor'))
  api.post('/api/auth/change-password', (): AuthResponse => ({
    accessToken: 'investor-rotated-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Investor'),
  }))

  await signIn(page, 'Investor')
  await page.goto('/investor/profile')
  await expect(page.getByText('1. Xác minh danh tính eKYC')).toBeVisible()
  await expect(page.getByText('2. Tài khoản nhận tiền')).toBeVisible()
  await expect(page.getByText('3. Tài khoản & bảo mật')).toBeVisible()
  await expect(page.getByText('Nhà đầu tư cá nhân').first()).toBeVisible()

  await page.getByRole('tab', { name: 'Hồ sơ đối tác' }).click()
  await expect(page.getByText('Hồ sơ nhà đầu tư cá nhân')).toBeVisible()
  await expect(page.getByLabel('Họ và tên pháp lý (theo CCCD)')).toBeVisible()
  await expect(page.getByRole('combobox', { name: /Loại đối tác|Hình thức/ })).toHaveCount(0)
  await expect(page.getByText(/Hợp tác xã|HTX/)).toHaveCount(0)

  await page.getByRole('tab', { name: 'Tài khoản & bảo mật' }).click()
  await expect(page.getByRole('heading', { name: 'Mật khẩu và bảo mật phiên' })).toBeVisible()
  await expect(page.getByRole('link', { name: /Đăng ký làm người nuôi/ })).toHaveCount(0)
  await page.getByLabel(/Mật khẩu hiện tại/).fill('old-pass-123')
  await page.getByLabel(/^Mật khẩu mới/).fill('new-pass-4567')
  await page.getByLabel(/Xác nhận mật khẩu mới/).fill('new-pass-4567')
  await page.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()
  expect(api.sent('POST', '/api/auth/change-password')).toHaveLength(1)
})

test('tài khoản chưa có mật khẩu thiết lập được mật khẩu mà không bị hỏi mật khẩu hiện tại', async ({ page, api }) => {
  mockInvestor(api)
  api.get('/api/me/party', investorParty)
  api.get('/api/auth/profile', baseProfile('Investor', { hasPassword: false }))
  api.post('/api/auth/change-password', (): AuthResponse => ({
    accessToken: 'investor-first-password-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Investor'),
  }))

  await signIn(page, 'Investor')
  await page.goto('/investor/profile')
  await page.getByRole('tab', { name: 'Tài khoản & bảo mật' }).click()

  await expect(page.getByRole('heading', { name: 'Thiết lập mật khẩu đăng nhập' })).toBeVisible()
  await expect(page.getByText('Tài khoản này chưa có mật khẩu. Hãy thiết lập mật khẩu để đăng nhập bằng email.')).toBeVisible()
  await expect(page.getByLabel(/Mật khẩu hiện tại/)).toHaveCount(0)
  await expect(page.getByText(/Google/)).toHaveCount(0)
  await page.getByLabel(/^Mật khẩu mới/).fill('first-pass-4567')
  await page.getByLabel(/Xác nhận mật khẩu mới/).fill('first-pass-4567')
  await page.getByRole('button', { name: 'Thiết lập mật khẩu', exact: true }).click()
  await expect.poll(() => api.sent('POST', '/api/auth/change-password').map((c) => c.body)).toEqual([
    { currentPassword: null, newPassword: 'first-pass-4567' },
  ])
})

test('tách bạch hoàn toàn Chủ trại và Nhà đầu tư trên trang công khai, góp vốn và đăng ký hộ nuôi', async ({ page, api }) => {
  mockPublic(api)
  await signIn(page, 'OperatorMember')
  await page.goto(`/batches/${batchP.batchCode}`)
  await expect(page.getByText(/Tài khoản Chủ trại không tham gia góp vốn/)).toBeVisible()
  await expect(page.getByRole('link', { name: 'Góp vốn' })).toHaveCount(0)

  api.get('/api/me/contributions', [])
  api.get(`/api/funding/batches/${fundingNew.batchCode}`, {
    ...fundingNew,
    me: { ...fundingNew.me, blockedByOperatorRole: true },
  })
  await signIn(page, userOf('Investor', { roles: ['Investor'], operatorId: null }))
  await page.goto(`/investor/contribute/${fundingNew.batchCode}`)
  await expect(page.getByRole('heading', { name: 'Không thể góp vốn từ tài khoản Chủ trại' })).toBeVisible()
  await expect(page.getByRole('button', { name: /Giữ chỗ/ })).toHaveCount(0)

  api.get('/api/operators/me', () => reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', investorParty)
  await page.goto('/register-operator')
  await expect(page.getByText(/Tài khoản Nhà đầu tư không thể đăng ký làm Chủ trại\./)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' })).toHaveCount(0)
})

test('người nuôi mở ba trang tài khoản từ avatar góc phải, không còn thanh tab hồ sơ', async ({ page, api }) => {
  mockOperator(api)
  const opParty: PartyResponse = {
    partyId: 70, partyCode: 'DT000070', legalName: farm.legalName, partyType: 'Household',
    registrationNo: 'HKD-2026-01', representative: 'Nguyễn Văn Năm', phone: '0912345678',
    verificationStatus: 'Verified', rejectReason: null, isPlatform: false, legalDossierVerified: true,
    roles: [{ roleType: 'Farmer', status: 'Active', validFrom: daysFromNow(-40), validTo: null, note: null }],
    sites: [],
  }
  const payout: PayoutProfileResponse = {
    ownerType: 'Operator',
    expectedHolderName: farm.legalName,
    recipientVerified: true,
    verificationMethod: 'OperatorApproval',
    account: null,
  }
  api.get('/api/me/party', opParty)
  api.get('/api/me/party/documents', [])
  api.get('/api/me/payout-account', payout)
  api.get('/api/auth/profile', baseProfile('OperatorMember', { partyCode: 'DT000070' }))
  api.post('/api/auth/change-password', (): AuthResponse => ({
    accessToken: 'operator-rotated-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('OperatorMember'),
  }))

  await signIn(page, 'OperatorMember')
  await page.goto('/operator')
  await openProfileFromAvatar(page)

  const main = page.getByRole('main')
  const menu = page.getByRole('navigation', { name: 'Menu Người nuôi' })
  await expect(page).toHaveURL(/\/operator\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ cá nhân & bảo mật', level: 1 })).toBeVisible()
  await expect(main.getByText('0901234567', { exact: true })).toBeVisible()
  // Trang chỉ nói về tài khoản đăng nhập: không chép lại mã số thuế của hộ nuôi, không mục nào ở menu trái sáng lên.
  await expect(main.getByText(farm.taxCode)).toHaveCount(0)
  await expect(main.getByRole('navigation')).toHaveCount(0)
  await expect(menu.locator('[aria-current="page"]')).toHaveCount(0)

  await main.getByRole('button', { name: 'Đổi mật khẩu', exact: true }).click()
  const dialog = page.getByRole('dialog', { name: 'Đổi mật khẩu đăng nhập' })
  await dialog.getByLabel(/Mật khẩu hiện tại/).fill('old-password-1')
  await dialog.getByLabel(/^Mật khẩu mới/).fill('new-password-2026')
  await dialog.getByLabel(/Nhập lại mật khẩu mới/).fill('new-password-2026')
  await dialog.getByRole('button', { name: 'Cập nhật mật khẩu' }).click()
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', '/api/auth/change-password')).toHaveLength(1)

  for (const [item, path, title] of [
    ['Hồ sơ hộ nuôi', '/operator/register', 'Hồ sơ hộ nuôi'],
    ['Tài khoản nhận tiền', '/operator/payout-account', 'Tài khoản nhận tiền'],
  ]) {
    await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
    await page.getByRole('menuitem', { name: item, exact: true }).click()
    // Bấm avatar khi menu cũ chưa đóng hẳn thì menu vừa mở bị đóng theo.
    await expect(page.getByRole('menu')).toHaveCount(0)
    await expect(page).toHaveURL(new RegExp(`${path}$`))
    await expect(page.getByRole('heading', { name: title, level: 1 })).toBeVisible()
    await expect(menu.locator('[aria-current="page"]')).toHaveCount(0)
  }

  // Đối tác nằm ở menu trái; thẻ tên trại mở hồ sơ hộ nuôi; đường dẫn trang Nhân viên cũ về trang tổng quan.
  await menu.getByRole('link', { name: 'Đối tác' }).click()
  await expect(page.getByRole('heading', { name: 'Nhà cung cấp, bên thu mua', level: 1 })).toBeVisible()
  await expect(menu.getByRole('link', { name: 'Đối tác' })).toHaveAttribute('aria-current', 'page')
  await expect(menu.getByRole('link', { name: /Nhân viên|cài đặt/ })).toHaveCount(0)
  await page.getByRole('link', { name: /^Hồ sơ hộ nuôi/ }).click()
  await expect(page).toHaveURL(/\/operator\/register$/)
  await page.goto('/operator/members')
  await expect(page).toHaveURL(/\/operator$/)
})

test('nhân viên kiểm phẩm mở hồ sơ kiểm phẩm với thống kê uy tín và nguyên tắc độc lập', async ({ page, api }) => {
  mockQc(api)
  api.get('/api/auth/profile', baseProfile('QcInspector', {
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

  await signIn(page, 'QcInspector')
  await page.goto('/qc')
  await openProfileFromAvatar(page)

  await expect(page).toHaveURL(/\/qc\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ kiểm phẩm và bảo mật', level: 1 })).toBeVisible()
  await expect(page.getByText('Trong pool kiểm phẩm', { exact: true })).toBeVisible()
  await expect(page.getByText('320', { exact: true })).toBeVisible()
  await expect(page.getByText('145', { exact: true })).toBeVisible()
  await expect(page.getByText('9', { exact: true })).toBeVisible()
  await expect(page.getByText(/Hệ thống phân việc ngẫu nhiên từ pool kiểm phẩm/)).toBeVisible()
  expect(api.calls.every((c) => c.auth === `Bearer ${TOKEN}`)).toBe(true)
})

test('quản trị nền tảng và thẩm định bằng chứng đều mở được /admin/profile đúng phạm vi quyền', async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/auth/profile', baseProfile('PlatformAdmin', {
    adminSummary: {
      grantedAt: daysFromNow(-120),
      auditActionsCount: 84,
      verifiedPartiesCount: 19,
      approvedOperatorsCount: 7,
    },
  }))

  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/audit-log')
  await openProfileFromAvatar(page)
  await expect(page).toHaveURL(/\/admin\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hồ sơ quản trị và bảo mật', level: 1 })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Phạm vi điều hành và nhật ký kiểm toán' })).toBeVisible()
  await expect(page.getByText('84', { exact: true })).toBeVisible()

  // Kiểm tra vai trò Thẩm định bằng chứng (EvidenceReviewer): mở được /admin/profile và giữ nguyên 1 mục trong menu.
  api.get('/api/evidence-review', { items: [], page: 1, pageSize: 20, total: 0 })
  api.get('/api/auth/profile', baseProfile('EvidenceReviewer', {
    reviewerSummary: {
      grantedAt: daysFromNow(-45),
      pendingFlaggedCount: 4,
      reviewedTotalCount: 28,
      passCount: 20,
      needMoreEvidenceCount: 5,
      failCount: 3,
    },
  }))
  await signIn(page, 'EvidenceReviewer')
  await page.goto('/admin/evidence')
  const menu = page.getByRole('navigation', { name: 'Menu Quản trị nền tảng' })
  await expect(menu.getByRole('link')).toHaveCount(1)
  await openProfileFromAvatar(page)
  await expect(page).toHaveURL(/\/admin\/profile$/)
  await expect(page.getByRole('heading', { name: 'Hoạt động thẩm định bằng chứng' })).toBeVisible()
  await expect(page.getByText('28', { exact: true })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Phạm vi điều hành và nhật ký kiểm toán' })).toHaveCount(0)
})
