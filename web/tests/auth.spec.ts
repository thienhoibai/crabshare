/* Đăng nhập (/login) và chuyển hướng theo vai trò; chặn trang theo vai trò (RequireRole). */
import { kycUnverified, kycVerified, party, payoutEmpty } from './support/investor'
import type { AuthResponse, LoginRequest, PartyResponse, PartySiteResponse } from '../src/shared/api/api.gen'
import type { Page } from '@playwright/test'
import { expect, reply, signIn, test, userOf, type Api, type Role } from './support/app'
import { confirmDeliveryPin } from './support/deliveryPin'
import { batchP, explorePage } from './support/public'

const session = (role: Role): AuthResponse => ({ accessToken: `token-${role}`, expiresAt: '2099-01-01T00:00:00Z', user: userOf(role) })

/** Trang đích sau đăng nhập gọi nhiều API riêng; ở đây chỉ kiểm tra chuyển hướng và khung cổng nên cho mọi GET trả 404. */
const noData = (api: Api) => api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))


/** Mở cửa sổ điều khoản, cuộn hết rồi xác nhận đã đọc; ô tick được bật sẵn. */
async function acceptTerms(page: Page) {
  await page.getByRole('button', { name: 'điều khoản sử dụng' }).click()
  await page.locator('.terms-dialog__body').evaluate((el) => { el.scrollTop = el.scrollHeight })
  await page.getByRole('button', { name: 'Tôi đã đọc xong' }).click()
  await expect(page.getByRole('checkbox', { name: 'Tôi đồng ý điều khoản sử dụng' })).toBeChecked()
}
test('chuyển qua lại giữa đăng ký và đăng nhập trên màn hình nhỏ bằng bàn phím', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 700 })
  await page.goto('/register')
  const modes = page.getByRole('navigation', { name: 'Đăng ký và đăng nhập' })
  await expect(modes.locator('[aria-current="page"]')).toHaveText('Đăng ký')
  await modes.getByRole('link', { name: 'Đăng nhập' }).press('Enter')
  await expect(page).toHaveURL(/\/login$/)
  await expect(modes.locator('[aria-current="page"]')).toHaveText('Đăng nhập')
  await modes.getByRole('link', { name: 'Đăng ký' }).press('Enter')
  await expect(page).toHaveURL(/\/register$/)
  await expect(page.getByRole('heading', { name: 'Đăng ký', exact: true })).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
})

test('các ô đăng ký thẳng hàng và cùng chiều cao khi có gợi ý mật khẩu', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/register')
  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).click()

  const email = await page.getByRole('textbox', { name: 'Email', exact: true }).boundingBox()
  const password = await page.getByLabel(/^Mật khẩu/).boundingBox()
  expect(email).not.toBeNull()
  expect(password).not.toBeNull()
  expect(email!.y).toBeCloseTo(password!.y, 0)
  expect(email!.height).toBeCloseTo(password!.height, 0)
  expect(email!.x).toBeLessThan(password!.x)
})

test('đăng ký qua màn Welcome chọn vai trò, báo lỗi tại ô nhập, hiện mật khẩu và gửi đúng loại tài khoản', { tag: '@smoke' }, async ({ page, api }) => {
  test.slow()
  api.get('/api/me/kyc', kycUnverified)
  api.get('/api/me/party', party)
  api.post('/api/auth/register', session('Investor'))
  await page.goto('/register')

  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký mua sỉ B2B', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Đổi vai trò' }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký', exact: true })).toBeVisible()

  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký Nhà đầu tư', exact: true })).toBeVisible()
  await expect(page.locator('.auth-mascot__bubble')).toContainText('Dành cho cá nhân góp vốn theo lô, xác minh nhanh bằng CCCD. Tài khoản này dùng riêng, không dùng chung với tài khoản Chủ trại.')

  const submit = page.getByRole('button', { name: 'Tạo tài khoản' })
  const fullName = page.getByRole('textbox', { name: 'Họ và tên', exact: true })
  const password = page.getByLabel(/^Mật khẩu/)

  await submit.click()
  await expect(fullName).toBeFocused()
  await expect(fullName).toHaveAccessibleDescription('Nhập họ và tên của bạn.')
  await expect(password).toHaveAccessibleDescription('Mật khẩu cần ít nhất 8 ký tự.')
  expect(api.writes()).toEqual([])

  await fullName.fill('Người dùng thử')
  await page.getByRole('textbox', { name: 'Số điện thoại', exact: true }).fill('0901234567')
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('nhadautu@test.local')
  await password.fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Hiện mật khẩu' }).click()
  await expect(password).toHaveAttribute('type', 'text')
  await page.getByRole('button', { name: 'Ẩn mật khẩu' }).click()
  await expect(password).toHaveAttribute('type', 'password')
  await acceptTerms(page)
  await submit.click()

  await expect(page).toHaveURL(/\/profile-setup$/)
  await expect(page.getByRole('heading', { name: 'Hoàn thiện hồ sơ Nhà đầu tư', level: 1 })).toBeVisible({ timeout: 30_000 })
  await expect(page.getByRole('heading', { name: 'Thông tin cá nhân' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Xác minh danh tính eKYC' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Tài khoản nhận tiền' })).toBeVisible()
  await expect(page.getByText('Hộ kinh doanh')).toHaveCount(0)
  await expect(page.getByText('Doanh nghiệp')).toHaveCount(0)
  await expect(page.getByText('Hợp tác xã')).toHaveCount(0)
  await expect(page.getByLabel('Họ và tên theo CCCD')).toBeVisible()
  await expect(page.getByLabel('Số điện thoại liên hệ')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Lưu & tiếp tục' })).toBeVisible()
  expect(api.sent('POST', '/api/auth/register').map((c) => c.body)).toEqual([{
    email: 'nhadautu@test.local', password: 'mat-khau-thu', fullName: 'Người dùng thử', phone: '0901234567', role: 'Investor', partyType: 'Individual',
  }])
})

test('khách hàng B2B hoàn tất 2 bước hồ sơ không cần eKYC hay giấy tờ và vào thẳng trang cua đang bán', { tag: '@smoke' }, async ({ page, api }) => {
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  let profile: PartyResponse = {
    ...party,
    legalName: 'Trần Thu Hà',
    partyType: 'Individual',
    registrationNo: null,
    representative: null,
    phone: '0901234567',
    verificationStatus: 'Unverified',
    legalDossierVerified: false,
    roles: [{ roleType: 'Customer', status: 'Active', validFrom: '2026-12-06T00:00:00Z', validTo: null, note: null }],
    sites: [],
  }
  const savedSite: PartySiteResponse = {
    siteId: 401,
    siteCode: 'DA-401',
    siteType: 'DeliveryAddress',
    name: 'Bếp trung tâm Q1',
    addressLine: '12 Lê Lợi, Phường Thủ Đức',
    province: 'Thành phố Hồ Chí Minh',
    fullAddress: '12 Lê Lợi, Phường Thủ Đức, Thành phố Hồ Chí Minh',
    latitude: 10.776889,
    longitude: 106.700897,
    deliveryPinConfirmed: true,
    contactName: 'Trần Thu Hà',
    contactPhone: '0901234567',
    isDefault: true,
    status: 'Active',
  }
  let sites: PartySiteResponse[] = []

  api.get('/api/me/party', () => profile)
  api.get('/api/me/sites', () => sites)
  api.post('/api/me/sites', () => {
    sites = [savedSite]
    return reply(201, savedSite)
  })
  api.put('/api/me/party', (call) => {
    const body = call.body as { legalName: string; partyType: string; registrationNo: string | null; representative: string | null; phone: string | null }
    profile = { ...profile, ...body }
    return profile
  })
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-customer-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer', { phone: '0901234567', customerProfileRequired: false }),
  }))
  api.get('/api/batches', explorePage([batchP]))

  await signIn(page, userOf('Customer', { phone: '0901234567', customerProfileRequired: true }))
  await page.goto('/profile-setup')

  await expect(page.getByRole('heading', { name: 'Thiết lập tài khoản mua sỉ B2B', level: 1 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByText(/Không cần xác minh eKYC hay tải giấy phép kinh doanh/)).toBeVisible()
  await expect(page.locator('input[type="file"]')).toHaveCount(0)

  const individualCard = page.getByRole('radio', { name: /Quán ăn \/ Tiểu thương \(Cá nhân\)/ })
  const householdCard = page.getByRole('radio', { name: /Hộ kinh doanh/ })
  const companyCard = page.getByRole('radio', { name: /Doanh nghiệp/ })
  await expect(householdCard).toBeChecked()
  await expect(individualCard).toBeVisible()
  await expect(companyCard).toBeVisible()

  await page.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(page.getByText('Vui lòng nhập tên cửa hàng, quán ăn hoặc doanh nghiệp.')).toBeVisible()

  await companyCard.check({ force: true })
  await page.getByLabel(/Tên doanh nghiệp \/ nhà hàng/).fill('Công ty Hải Sản Biển Xanh')
  await page.getByLabel(/Phân loại mua sỉ/).selectOption('Restaurant')
  await page.getByLabel(/Người đại diện \/ liên hệ/).fill('Trần Thu Hà')
  await page.getByLabel(/Mã số thuế nhận hóa đơn VAT/).fill('12345')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()
  await expect(page.getByText('Mã số thuế doanh nghiệp phải gồm đúng 10 chữ số.')).toBeVisible()

  await page.getByLabel(/Mã số thuế nhận hóa đơn VAT/).fill('0312345678')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await expect(page.getByText('Áp dụng số lượng đặt tối thiểu (MOQ) theo từng lô')).toBeVisible()
  await expect(page.getByText('Đặt cọc qua VietQR theo quy định từng lô')).toBeVisible()
  await expect(page.locator('input[type="file"]')).toHaveCount(0)

  await page.getByLabel(/Tên điểm giao hàng/).fill('Bếp trung tâm Q1')
  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('12 Lê Lợi')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Hoàn tất & vào xem lô' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('POST', '/api/me/sites')[0].body).toMatchObject({
    siteType: 'DeliveryAddress',
    name: 'Bếp trung tâm Q1',
    deliveryPinConfirmed: true,
    isDefault: true,
  })
  expect(api.sent('PUT', '/api/me/party')[0].body).toEqual({
    legalName: 'Công ty Hải Sản Biển Xanh',
    partyType: 'Company',
    registrationNo: '0312345678',
    representative: 'Trần Thu Hà',
    phone: '0901234567',
    completeCustomerProfile: true,
    customerType: 'Restaurant',
  })
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(0)
})

test('khách đăng nhập Google thiếu SĐT bắt buộc bổ sung SĐT, bỏ trống MST VAT và vào thẳng trang cua đang bán', { tag: '@smoke' }, async ({ page, api }) => {
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  let profile: PartyResponse = {
    ...party,
    legalName: 'Trần Thu Hà',
    partyType: 'Individual',
    registrationNo: null,
    representative: null,
    phone: null,
    verificationStatus: 'Unverified',
    legalDossierVerified: false,
    roles: [{ roleType: 'Customer', status: 'Active', validFrom: '2026-12-06T00:00:00Z', validTo: null, note: null }],
    sites: [],
  }
  const savedSite: PartySiteResponse = {
    siteId: 402,
    siteCode: 'DA-402',
    siteType: 'DeliveryAddress',
    name: 'Điểm giao chính',
    addressLine: '88 Nguyễn Huệ, Phường Thủ Đức',
    province: 'Thành phố Hồ Chí Minh',
    fullAddress: '88 Nguyễn Huệ, Phường Thủ Đức, Thành phố Hồ Chí Minh',
    latitude: 10.776889,
    longitude: 106.700897,
    deliveryPinConfirmed: true,
    contactName: 'Trần Thu Hà',
    contactPhone: '0909111222',
    isDefault: true,
    status: 'Active',
  }
  let sites: PartySiteResponse[] = []

  api.get('/api/me/party', () => profile)
  api.get('/api/me/sites', () => sites)
  api.post('/api/me/sites', () => {
    sites = [savedSite]
    return reply(201, savedSite)
  })
  api.put('/api/me/party', (call) => {
    const body = call.body as { legalName: string; partyType: string; registrationNo: string | null; phone: string | null }
    profile = { ...profile, ...body }
    return profile
  })
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-google-customer-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer', { phone: '0909111222', customerProfileRequired: false }),
  }))
  api.get('/api/batches', explorePage([batchP]))

  await signIn(page, userOf('Customer', { phone: null, customerProfileRequired: true }))
  await page.goto('/profile-setup')

  await page.getByRole('radio', { name: /Quán ăn \/ Tiểu thương \(Cá nhân\)/ }).check({ force: true })
  await page.getByLabel(/Tên quán ăn \/ sạp \/ đơn vị mua/).fill('Quán Hải Sản Cô Ba')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  const phone = page.getByLabel('Số điện thoại liên hệ')
  await expect(page.getByText('Vui lòng nhập số điện thoại liên hệ.')).toBeVisible()
  await expect(phone).toBeFocused()

  await phone.fill('0909111222')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('88 Nguyễn Huệ')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Hoàn tất & vào xem lô' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('PUT', '/api/me/party')[0].body).toEqual({
    legalName: 'Quán Hải Sản Cô Ba',
    partyType: 'Individual',
    registrationNo: null,
    representative: 'Trần Thu Hà',
    phone: '0909111222',
    completeCustomerProfile: true,
    customerType: null,
  })
})

test('nhà đầu tư hoàn tất hồ sơ cá nhân chỉ qua eKYC cá nhân rồi vào cổng /investor', async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
  api.get('/api/me/party', { ...party, phone: '0901234567' })
  api.put('/api/me/party', (call) => ({ ...party, ...(call.body as Record<string, unknown>) }))
  api.post('/api/auth/refresh', session('Investor'))
  api.get('/api/me/kyc', kycVerified)
  api.get('/api/me/payout-account', payoutEmpty)

  await signIn(page, userOf('Investor', { phone: '0901234567' }))
  await page.goto('/profile-setup')

  await expect(page.getByText('Hộ kinh doanh')).toHaveCount(0)
  await expect(page.getByText('Doanh nghiệp')).toHaveCount(0)
  await page.getByRole('button', { name: 'Lưu & tiếp tục' }).click()

  expect(api.sent('PUT', '/api/me/party')[0].body).toEqual({
    legalName: 'Lê Minh Khôi',
    partyType: 'Individual',
    registrationNo: null,
    representative: null,
    phone: '0901234567',
  })

  await expect(page.getByRole('heading', { name: 'Xác minh danh tính eKYC', exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Tiếp tục', exact: true })).toBeEnabled()
  await page.getByRole('button', { name: 'Làm sau, vào cổng' }).click()
  await expect(page).toHaveURL(/\/investor$/)
})

test('đăng ký với số điện thoại đã dùng báo lỗi ngay tại ô số điện thoại', async ({ page, api }) => {
  api.post('/api/auth/register', () => reply(409, {
    status: 409, code: 'db.unique', detail: "Dữ liệu bị trùng: Cannot insert duplicate key with unique index 'ux_app_user_phone'.",
  }))
  await page.goto('/register')
  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).click()
  await page.getByRole('textbox', { name: 'Họ và tên', exact: true }).fill('Người dùng thử')
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('khach@test.local')
  await page.getByLabel(/^Mật khẩu/).fill('mat-khau-thu')
  const phone = page.getByRole('textbox', { name: 'Số điện thoại', exact: true })
  await phone.fill('0901234567')
  await acceptTerms(page)
  await page.getByRole('button', { name: 'Tạo tài khoản' }).click()
  await expect(phone).toHaveAccessibleDescription('Số điện thoại này đã được dùng cho một tài khoản khác.')
  await expect(phone).toBeFocused()
  await expect(page.getByText(/ux_app_user_phone/)).toHaveCount(0)
  await phone.fill('0901234568')
  await expect(phone).not.toHaveAttribute('aria-invalid', 'true')
})

const PORTALS: { role: Role; home: string; menu: string; link: string }[] = [
  { role: 'Customer', home: '/customer', menu: 'Menu Khách hàng', link: 'Đơn của tôi' },
  { role: 'Investor', home: '/investor', menu: 'Menu Nhà đầu tư', link: 'Lô đang gọi vốn' },
  { role: 'OperatorMember', home: '/operator', menu: 'Menu Người nuôi', link: 'Lô của tôi' },
  { role: 'QcInspector', home: '/qc', menu: 'Menu Nhân viên kiểm phẩm', link: 'Cân và phân hạng' },
  { role: 'PlatformAdmin', home: '/admin', menu: 'Menu Quản trị nền tảng', link: 'Duyệt và tạo Lô' },
  { role: 'EvidenceReviewer', home: '/admin/evidence', menu: 'Menu Quản trị nền tảng', link: 'Thẩm định bằng chứng' },
]

for (const portal of PORTALS) {
  test(`đăng nhập vai trò ${portal.role} thì vào ${portal.home}`, async ({ page, api }) => {
    noData(api)
    api.post('/api/auth/login', session(portal.role))
    await page.goto('/login')
    await expect(page.getByRole('heading', { name: 'Chào mừng trở lại', level: 1 })).toBeVisible()
    await page.getByLabel('Email').fill(`${portal.role.toLowerCase()}@test.local`)
    await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
    await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()

    await expect(page).toHaveURL(new RegExp(`${portal.home}$`))
    const menu = page.getByRole('navigation', { name: portal.menu })
    await expect(menu.getByRole('link', { name: portal.link, exact: true })).toBeVisible({ timeout: 25_000 })
    const accountMenu = page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ })
    await expect(accountMenu).toBeVisible()
    await accountMenu.click()
    await expect(page.getByRole('menuitem', { name: 'Đăng xuất' })).toBeVisible()
    await page.keyboard.press('Escape')

    const body: LoginRequest = { email: `${portal.role.toLowerCase()}@test.local`, password: 'mat-khau-thu' }
    expect(api.sent('POST', '/api/auth/login').map((c) => c.body)).toEqual([body])
    // Phiên chỉ lưu trong sessionStorage để tải lại trang không bị đăng xuất và đóng hết tab sẽ tự đăng xuất.
    expect(await page.evaluate(() => ({
      remembered: localStorage.getItem('crabshare-auth'),
      token: JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token,
    }))).toEqual({ remembered: null, token: `token-${portal.role}` })
    expect(api.calls.filter((c) => c.method === 'GET').every((c) => c.auth === `Bearer token-${portal.role}`)).toBe(true)
  })
}

test('Kiểm định bằng chứng chỉ thấy mục thẩm định, không thấy menu của Quản trị', async ({ page, api }) => {
  noData(api)
  await signIn(page, 'EvidenceReviewer')
  await page.goto('/admin/evidence')
  const menu = page.getByRole('navigation', { name: 'Menu Quản trị nền tảng' })
  await expect(menu.getByRole('link', { name: 'Thẩm định bằng chứng' })).toBeVisible()
  await expect(menu.getByRole('link')).toHaveCount(1)
})

test('thiếu email hoặc mật khẩu thì báo ngay, không gọi API', async ({ page, api }) => {
  await page.goto('/login')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  const email = page.getByLabel('Email', { exact: true })
  const password = page.getByLabel('Mật khẩu', { exact: true })
  await expect(email).toBeFocused()
  await expect(email).toHaveAccessibleDescription('Nhập địa chỉ email của bạn.')
  await expect(password).toHaveAccessibleDescription('Nhập mật khẩu của bạn.')
  await expect(password).toHaveAttribute('placeholder', 'Nhập mật khẩu')
  expect(api.calls).toEqual([])
})

test('sai mật khẩu thì hiện lỗi của máy chủ và ở lại trang đăng nhập', { tag: '@smoke' }, async ({ page, api }) => {
  api.post('/api/auth/login', () => reply(401, { status: 401, detail: 'Email hoặc mật khẩu không đúng.' }))
  await page.goto('/login')
  await page.getByLabel('Email').fill('khach@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('sai')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page.getByText('Email hoặc mật khẩu không đúng.')).toBeVisible()
  await expect(page).toHaveURL(/\/login$/)
  expect(await page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth') ?? '{"state":{}}').state.token ?? null)).toBeNull()
})

test('phiên chỉ lưu trong sessionStorage (không có ghi nhớ lâu dài) và vẫn dùng được sau khi tải lại', async ({ page, api }) => {
  noData(api)
  api.post('/api/auth/login', session('Customer'))
  await page.goto('/login')
  await expect(page.getByRole('checkbox', { name: 'Ghi nhớ đăng nhập' })).toHaveCount(0)
  await page.getByLabel('Email', { exact: true }).fill('khach@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/customer$/)
  expect(await page.evaluate(() => ({
    remembered: localStorage.getItem('crabshare-auth') !== null,
    inTab: sessionStorage.getItem('crabshare-auth') !== null,
  }))).toEqual({ remembered: false, inTab: true })
  await page.reload()
  await expect(page.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()
})

test('luồng quên mật khẩu và đặt lại mật khẩu qua liên kết email', { tag: '@smoke' }, async ({ page, api }) => {
  api.post('/api/auth/forgot-password', {
    message: 'Nếu email này đã đăng ký trên CrabShare, chúng tôi đã gửi liên kết đặt lại mật khẩu.',
  })
  api.get('/api/auth/reset-password/verify', ({ query }) =>
    query.token === 'valid-reset-token'
      ? { maskedEmail: 'kha***@gmail.com' }
      : reply(400, { status: 400, code: 'auth.invalid_reset_token', detail: 'Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.' }))
  api.post('/api/auth/reset-password', () => reply(204, ''))

  await page.goto('/login')
  await page.getByLabel('Email', { exact: true }).fill('khachhang@gmail.com')
  await page.getByRole('link', { name: 'Quên mật khẩu?' }).click()
  await expect(page).toHaveURL(/\/forgot-password\?email=khachhang%40gmail\.com$/)
  await expect(page.getByLabel('Email', { exact: true })).toHaveValue('khachhang@gmail.com')

  await page.getByRole('button', { name: 'Gửi liên kết khôi phục' }).click()
  await expect(page.getByText('Nếu email này đã đăng ký trên CrabShare, chúng tôi đã gửi liên kết đặt lại mật khẩu.')).toBeVisible()
  expect(api.sent('POST', '/api/auth/forgot-password').map((c) => c.body)).toEqual([{ email: 'khachhang@gmail.com' }])

  // Liên kết sai/hết hạn báo lỗi ngay, không bắt nhập mật khẩu mới
  await page.goto('/reset-password?token=expired-token')
  await expect(page.getByText('Liên kết đặt lại mật khẩu không hợp lệ hoặc đã hết hạn.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Gửi lại liên kết khôi phục' })).toBeVisible()

  // Liên kết hợp lệ xoá ngay ?token= khỏi URL (tránh lộ Referer/lịch sử), tải lại F5 vẫn giữ được và hoàn tất đặt lại
  await page.goto('/reset-password?token=valid-reset-token')
  await expect(page.getByText('kha***@gmail.com')).toBeVisible()
  expect(page.url()).not.toContain('valid-reset-token')
  await page.reload()
  await expect(page.getByText('kha***@gmail.com')).toBeVisible()
  await page.getByLabel('Mật khẩu mới', { exact: true }).fill('mat-khau-moi-123')
  await page.getByLabel('Xác nhận mật khẩu mới', { exact: true }).fill('khong-khop')
  await page.getByRole('button', { name: 'Cập nhật mật khẩu' }).click()
  await expect(page.getByText('Mật khẩu xác nhận không khớp.')).toBeVisible()

  await page.getByLabel('Xác nhận mật khẩu mới', { exact: true }).fill('mat-khau-moi-123')
  await page.getByRole('button', { name: 'Cập nhật mật khẩu' }).click()
  await expect(page).toHaveURL(/\/login\?reset=1$/)
  await expect(page.getByText('Đã đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.')).toBeVisible()
  expect(api.sent('POST', '/api/auth/reset-password').map((c) => c.body)).toEqual([
    { token: 'valid-reset-token', newPassword: 'mat-khau-moi-123' },
  ])
})

test('khách chưa hoàn tất quay lại hồ sơ khi đăng nhập và chỉ vào cổng sau khi lưu', { tag: '@smoke' }, async ({ page, api }) => {
  test.slow()
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  noData(api)
  const customer = session('Customer')
  let complete = false
  const savedSite: PartySiteResponse = {
    siteId: 403, siteCode: 'DA-403', siteType: 'DeliveryAddress', name: 'Điểm giao chính',
    addressLine: '10 Võ Văn Ngân, Phường Thủ Đức', province: 'Thành phố Hồ Chí Minh',
    fullAddress: '10 Võ Văn Ngân, Phường Thủ Đức, Thành phố Hồ Chí Minh',
    latitude: 10.776889, longitude: 106.700897, deliveryPinConfirmed: true,
    contactName: 'Trần Thu Hà', contactPhone: '0901234567', isDefault: true, status: 'Active',
  }
  api.post('/api/auth/login', () => ({ ...customer, user: { ...customer.user, customerProfileRequired: !complete } }))
  api.get('/api/me/party', { ...party, phone: '0901234567', registrationNo: null, roles: [{ roleType: 'Customer', status: 'Active', validFrom: '2026-12-06T00:00:00Z', validTo: null, note: null }] })
  api.get('/api/me/sites', () => (complete ? [savedSite] : []))
  api.post('/api/me/sites', () => reply(201, savedSite))
  api.put('/api/me/party', () => {
    complete = true
    return party
  })
  api.post('/api/auth/refresh', () => ({ ...customer, user: { ...customer.user, customerProfileRequired: false } }))
  api.get('/api/batches', explorePage([batchP]))

  await page.goto('/login?next=%2Fcustomer%2Fsites')
  await page.getByLabel('Email').fill('customer@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/profile-setup$/)
  await page.goto('/customer/sites')
  await expect(page).toHaveURL(/\/profile-setup$/)

  await page.getByLabel(/Tên hộ kinh doanh \/ vựa cua/).fill('Vựa Cua Biển Xanh')
  await page.getByLabel(/Người đại diện \/ liên hệ/).fill('Trần Thu Hà')
  await page.getByLabel('Số điện thoại liên hệ').fill('0901234567')
  await page.getByRole('button', { name: 'Tiếp tục' }).click()

  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('10 Võ Văn Ngân')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Hoàn tất & vào xem lô' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('PUT', '/api/me/party')[0].body).toMatchObject({ completeCustomerProfile: true })

  await page.goto('/login')
  await page.getByLabel('Email').fill('customer@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/customer$/)
})

test('nút hiện mật khẩu đổi kiểu ô nhập', async ({ page }) => {
  await page.goto('/login')
  const password = page.getByLabel('Mật khẩu', { exact: true })
  await password.fill('bi-mat')
  await expect(password).toHaveAttribute('type', 'password')
  await page.getByRole('button', { name: 'Hiện mật khẩu' }).click()
  await expect(password).toHaveAttribute('type', 'text')
  await page.getByRole('button', { name: 'Ẩn mật khẩu' }).click()
  await expect(password).toHaveAttribute('type', 'password')
})

test('chưa đăng nhập mà mở trang của cổng thì về đăng nhập, đăng nhập xong quay lại đúng trang', { tag: '@smoke' }, async ({ page, api }) => {
  noData(api)
  api.post('/api/auth/login', session('Customer'))
  await page.goto('/customer/sites')
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer%2Fsites$/)
  await page.getByLabel('Email').fill('customer@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/customer\/sites$/)
  await expect(page.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible({ timeout: 25_000 })
})

const FOREIGN: { role: Role; path: string }[] = [
  { role: 'Customer', path: '/admin' },
  { role: 'Customer', path: '/investor' },
  { role: 'Investor', path: '/operator' },
  { role: 'OperatorMember', path: '/qc' },
  { role: 'QcInspector', path: '/customer' },
  { role: 'PlatformAdmin', path: '/admin/evidence' },
]

for (const { role, path } of FOREIGN) {
  test(`${role} không vào được ${path} và trang đó không gọi API`, async ({ page, api }) => {
    await signIn(page, role)
    await page.goto(path)
    await expect(page).not.toHaveURL(new RegExp(`${path}$`))
    expect(api.calls).toEqual([])
  })
}

async function mockGoogleButton(page: import('@playwright/test').Page, credential = 'mock-google-id-token') {
  await page.addInitScript((token) => {
    let onCredential: ((res: { credential?: string }) => void) | null = null
    const w = window as unknown as {
      __googleClientId?: string
      __lastGoogleButtonOpts?: Record<string, unknown>
      google?: {
        accounts: {
          id: {
            initialize: (cfg: { callback: (res: { credential?: string }) => void }) => void
            renderButton: (parent: HTMLElement, opts: { text?: string; width?: number; theme?: string; shape?: string }) => void
          }
        }
      }
    }
    w.__googleClientId = 'test-client.apps.googleusercontent.com'
    w.google = {
      accounts: {
        id: {
          initialize: (cfg) => { onCredential = cfg.callback },
          renderButton: (parent, opts) => {
            w.__lastGoogleButtonOpts = opts as Record<string, unknown>
            const btn = document.createElement('button')
            btn.type = 'button'
            btn.dataset.theme = opts.theme ?? ''
            btn.dataset.shape = opts.shape ?? ''
            btn.textContent = opts.text === 'signup_with' ? 'Đăng ký bằng Google' : 'Tiếp tục với Google'
            if (opts.width) btn.style.width = `${opts.width}px`
            btn.onclick = () => onCredential?.({ credential: token })
            parent.appendChild(btn)
          },
        },
      },
    }
  }, credential)
}

test('nút Google pill xanh nằm đầu form và rộng bằng nút đăng nhập', async ({ page }) => {
  await mockGoogleButton(page)
  await page.goto('/login')

  const google = page.getByRole('button', { name: 'Tiếp tục với Google' })
  await expect(google).toHaveAttribute('data-theme', 'filled_blue')
  await expect(google).toHaveAttribute('data-shape', 'pill')
  for (const width of [1440, 320]) {
    await page.setViewportSize({ width, height: 900 })
    const email = page.getByLabel('Email', { exact: true })
    await expect.poll(async () => (await google.boundingBox())?.width).toBe((await email.boundingBox())?.width)
    const submit = page.getByRole('button', { name: 'Đăng nhập', exact: true })
    expect((await submit.boundingBox())?.width).toBe((await email.boundingBox())?.width)
    expect((await google.boundingBox())!.y).toBeLessThan((await email.boundingBox())!.y)
  }
})

test('đăng nhập Google chưa có tài khoản mở màn Welcome chọn đúng vai trò, không tự gán Customer', { tag: '@smoke' }, async ({ page, api }) => {
  await mockGoogleButton(page, 'google-jwt-login')
  api.get('/api/me/kyc', kycUnverified)
  api.get('/api/me/party', party)
  let allow = false
  api.post('/api/auth/google', () => allow
    ? ({
        accessToken: null,
        expiresAt: null,
        user: null,
        requiresRoleSelection: true,
        pendingToken: 'pending-google-token-1',
        email: 'nhadautu.moi@gmail.com',
        fullName: 'Phạm Minh Tuấn',
      })
    : reply(401, { status: 401, code: 'auth.invalid_google_token', detail: 'Phiên đăng nhập Google không hợp lệ hoặc đã hết hạn.' }))
  api.post('/api/auth/google/complete', session('Investor'))

  await page.goto('/login')
  await page.getByRole('button', { name: 'Tiếp tục với Google' }).click()
  await expect(page.getByText('Phiên đăng nhập Google không hợp lệ hoặc đã hết hạn.')).toBeVisible()
  await expect(page).toHaveURL(/\/login$/)

  allow = true
  await page.getByRole('button', { name: 'Tiếp tục với Google' }).click()
  await expect(page.getByRole('heading', { name: 'Chào mừng đến CrabShare', exact: true })).toBeVisible()
  await expect(page.getByText('Phạm Minh Tuấn')).toBeVisible()
  await expect(page.getByText('nhadautu.moi@gmail.com')).toBeVisible()

  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).click()
  await expect(page).toHaveURL(/\/profile-setup$/)
  await expect(page.getByRole('heading', { name: 'Hoàn thiện hồ sơ Nhà đầu tư', level: 1 })).toBeVisible({ timeout: 30_000 })
  expect(api.sent('POST', '/api/auth/google').map((c) => c.body)).toEqual([
    { idToken: 'google-jwt-login' },
    { idToken: 'google-jwt-login' },
  ])
  expect(api.sent('POST', '/api/auth/google/complete').map((c) => c.body)).toEqual([
    { pendingToken: 'pending-google-token-1', role: 'Investor' },
  ])
})

test('đăng ký bằng Google sau khi chọn vai trò ở màn Welcome gửi đúng vai trò', async ({ page, api }) => {
  await mockGoogleButton(page, 'google-jwt-investor')
  api.get('/api/me/kyc', kycUnverified)
  api.get('/api/me/party', party)
  api.post('/api/auth/google', session('Investor'))

  await page.goto('/register')
  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký Nhà đầu tư', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'Đăng ký bằng Google' }).click()

  await expect(page).toHaveURL(/\/profile-setup$/)
  expect(api.sent('POST', '/api/auth/google').map((c) => c.body)).toEqual([
    { idToken: 'google-jwt-investor', role: 'Investor' },
  ])
})

test('chọn Chủ trại nuôi khi đăng ký chuyển thẳng tới /register-operator và đăng nhập lại vẫn nhớ vai trò chờ nộp', async ({ page, api }) => {
  api.get('/api/operators/me', () => reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', party)
  api.get('/api/me/sites', [])
  const pendingOperatorSession: AuthResponse = {
    accessToken: 'token-pending-op',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer', { customerProfileRequired: false, operatorOnboardingPending: true }),
  }
  api.post('/api/auth/register', pendingOperatorSession)
  api.post('/api/auth/login', pendingOperatorSession)

  await page.goto('/register')
  await page.getByRole('button', { name: /Chủ trại nuôi/ }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký Chủ trại nuôi', exact: true })).toBeVisible()
  await expect(page.locator('.auth-mascot__bubble')).toContainText('tạo xong điền thông tin trại ngay')
  await page.getByRole('textbox', { name: 'Họ và tên', exact: true }).fill('Chủ trại Năm Căn')
  await page.getByRole('textbox', { name: 'Số điện thoại', exact: true }).fill('0909888777')
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('chutrai@test.local')
  await page.getByLabel(/^Mật khẩu/).fill('mat-khau-thu')
  await acceptTerms(page)
  await page.getByRole('button', { name: 'Tạo tài khoản' }).click()

  await expect(page).toHaveURL(/\/register-operator$/)
  expect(api.sent('POST', '/api/auth/register').map((c) => c.body)).toEqual([{
    email: 'chutrai@test.local', password: 'mat-khau-thu', fullName: 'Chủ trại Năm Căn', phone: '0909888777', role: 'Operator', partyType: 'Individual',
  }])

  // Đăng nhập lại trước khi nộp hồ sơ trại vẫn quay về /register-operator, không bị ép vào CustomerWizard
  await page.goto('/login')
  await page.getByLabel('Email', { exact: true }).fill('chutrai@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/register-operator$/)
})

test('màn Welcome hover vai trò đổi lời thoại con cua trên desktop, gọn thẻ không tràn và có chú thích trên mobile', async ({ page }) => {
  test.slow()
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/register')

  const heading = page.getByRole('heading', { name: 'Đăng ký', exact: true })
  await expect(heading).toBeVisible()
  const headingBox = await heading.boundingBox()
  expect(headingBox).not.toBeNull()
  expect(headingBox!.y).toBeGreaterThanOrEqual(0)

  const roleCards = page.locator('.auth-welcome-card')
  await expect(roleCards).toHaveCount(3)

  const bubble = page.locator('.auth-mascot__bubble')
  const roleHint = page.locator('.auth-role-hint')
  await expect(roleHint).not.toBeVisible()
  await expect(bubble).toBeVisible()
  await expect(bubble).toContainText('không cần chụp CCCD hay giấy phép kinh doanh')

  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).hover()
  await expect(bubble).toContainText('xác minh nhanh bằng CCCD')

  await page.getByRole('button', { name: /Chủ trại nuôi/ }).hover()
  await expect(bubble).toContainText('tạo xong điền thông tin trại ngay')

  await page.mouse.move(10, 10)
  await expect(bubble).toContainText('không cần chụp CCCD hay giấy phép kinh doanh')

  const content = page.locator('.auth-content')
  const bubbleBox1440 = await bubble.boundingBox()
  const contentBox1440 = await content.boundingBox()
  expect(bubbleBox1440).not.toBeNull()
  expect(contentBox1440).not.toBeNull()
  expect(bubbleBox1440!.x).toBeGreaterThanOrEqual(0)
  expect(bubbleBox1440!.y).toBeGreaterThanOrEqual(0)
  expect(bubbleBox1440!.x + bubbleBox1440!.width).toBeLessThanOrEqual(contentBox1440!.x + 1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(1440)

  await page.setViewportSize({ width: 960, height: 800 })
  await expect(bubble).toBeVisible()
  const bubbleBox960 = await bubble.boundingBox()
  const contentBox960 = await content.boundingBox()
  expect(bubbleBox960).not.toBeNull()
  expect(contentBox960).not.toBeNull()
  expect(bubbleBox960!.x).toBeGreaterThanOrEqual(0)
  expect(bubbleBox960!.y).toBeGreaterThanOrEqual(0)
  expect(bubbleBox960!.x + bubbleBox960!.width).toBeLessThanOrEqual(contentBox960!.x + 1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(960)

  await page.setViewportSize({ width: 390, height: 844 })
  await expect(bubble).not.toBeVisible()
  await expect(roleHint).toBeVisible()
  await page.getByRole('button', { name: /Chủ trại nuôi/ }).focus()
  await expect(roleHint).toContainText('tạo xong điền thông tin trại ngay')
  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).focus()
  await expect(roleHint).toContainText('không cần chụp CCCD hay giấy phép kinh doanh')
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(390)

  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/login')
  await expect(page.locator('.auth-mascot__bubble')).toHaveText('Chào bạn! Đăng nhập nhé')
})

test('đường dẫn tiếng Việt cũ tự chuyển sang đường dẫn tiếng Anh và giữ nguyên tham số', async ({ page, api }) => {
  noData(api)
  await page.goto('/dang-nhap?next=%2Fcustomer')
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer$/)

  await page.goto('/truy-xuat/QR7K2M9XQ4TB')
  await expect(page).toHaveURL(/\/trace\/QR7K2M9XQ4TB$/)

  await signIn(page, 'Investor')
  await page.goto('/nha-dau-tu/hop-dong?id=731')
  await expect(page).toHaveURL(/\/investor\/contracts\?id=731$/)

  await signIn(page, 'QcInspector')
  await page.goto('/qc/tham-trai')
  await expect(page).toHaveURL(/\/qc\/site-visits$/)
})


