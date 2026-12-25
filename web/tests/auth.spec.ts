/* Đăng nhập (/login) và chuyển hướng theo vai trò; chặn trang theo vai trò (RequireRole). */
import { kycUnverified, kycVerified, party, payoutEmpty } from './support/investor'
import type { AuthResponse, LoginRequest, PartyResponse, PartySiteResponse } from '../src/shared/api/api.gen'
import type { Page } from '@playwright/test'
import { expect, photo, reply, signIn, test, userOf, type Api, type Role } from './support/app'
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
  await expect(page.getByRole('heading', { name: 'Bạn tham gia với vai trò nào?', level: 1 })).toBeVisible()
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
  await expect(page.getByRole('heading', { name: 'Bạn tham gia với vai trò nào?', level: 1 })).toBeVisible()

  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).click()
  await expect(page.getByRole('heading', { name: 'Đăng ký Nhà đầu tư', exact: true })).toBeVisible()
  await expect(page.locator('.auth-steps')).toContainText('Xác minh CCCD và thêm tài khoản nhận tiền')

  const submit = page.getByRole('button', { name: 'Tạo tài khoản' })
  const fullName = page.getByRole('textbox', { name: 'Họ và tên theo CCCD', exact: true })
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
  // Họ tên và số điện thoại vừa khai ở biểu mẫu đăng ký: không hỏi lại, vào thẳng bước eKYC.
  await expect(page.locator('.setup-steps [aria-current="step"]')).toContainText('Xác minh danh tính eKYC')
  await expect(page.getByRole('button', { name: 'Lưu & tiếp tục' })).toHaveCount(0)
  expect(api.sent('POST', '/api/auth/register').map((c) => c.body)).toEqual([{
    email: 'nhadautu@test.local', password: 'mat-khau-thu', fullName: 'Người dùng thử', phone: '0901234567', role: 'Investor', partyType: 'Individual',
  }])
})

test('bấm ô đồng ý khi chưa đọc điều khoản thì được báo phải mở đọc trước', { tag: '@smoke' }, async ({ page, api }) => {
  await page.goto('/register?role=operator')
  const consent = page.getByRole('checkbox', { name: 'Tôi đồng ý điều khoản sử dụng' })
  const notice = page.getByRole('alert')
  const needRead = 'Bạn chưa đọc điều khoản. Bấm vào "điều khoản sử dụng" ở trên để mở đọc, sau đó mới đánh dấu đồng ý được.'
  await expect(notice).toHaveCount(0)

  // Bấm vào ô hay vào chữ bên cạnh đều được báo; ô vẫn trống, bấm lại cũng không lọt.
  await consent.click()
  await expect(notice).toHaveText(needRead)
  await expect(consent).not.toBeChecked()
  await expect(consent).toHaveAccessibleDescription(needRead)
  await page.getByText('Tôi đồng ý').click({ position: { x: 8, y: 8 } })
  await expect(consent).not.toBeChecked()
  await expect(notice).toHaveCount(1)

  // Đọc xong thì hết báo, từ đó tick và bỏ tick bình thường.
  await acceptTerms(page)
  await expect(notice).toHaveCount(0)
  await consent.click()
  await expect(consent).not.toBeChecked()
  await expect(notice).toHaveCount(0)
  await consent.click()
  await expect(consent).toBeChecked()
  expect(api.writes()).toEqual([])
})

test('gửi biểu mẫu khi chỉ còn thiếu đồng ý điều khoản thì đưa con trỏ về ô đồng ý', async ({ page, api }) => {
  await page.goto('/register?role=operator')
  await page.getByRole('textbox', { name: 'Họ và tên', exact: true }).fill('Nguyễn Văn An')
  await page.getByLabel(/^Số điện thoại/).fill('0901234567')
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('an@example.com')
  await page.getByLabel(/^Mật khẩu/).fill('CrabShare@2026')
  await page.getByRole('button', { name: 'Tạo tài khoản' }).click()

  const consent = page.getByRole('checkbox', { name: 'Tôi đồng ý điều khoản sử dụng' })
  await expect(consent).toBeFocused()
  await expect(consent).toHaveAccessibleDescription(/^Bạn chưa đọc điều khoản\./)
  expect(api.writes()).toEqual([])
})

test('khách mua sỉ gửi hồ sơ có mã số thuế và giấy chứng nhận như chủ trại, vào trang cua đang bán và chờ duyệt', { tag: '@smoke' }, async ({ page, api }) => {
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
    name: 'Quán Hải Sản Biển Xanh',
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
  api.get('/api/me/party/documents', [])
  api.post('/api/me/party/documents', () => {
    profile = { ...profile, verificationStatus: 'Pending', canBuyWholesale: false }
    return reply(201, { documentId: 71, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-25T02:00:00Z' })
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
  api.get('/api/wholesale', [])
  api.get('/api/customer/resales', [])
  api.get('/api/customer/resales/mine', [])

  await signIn(page, userOf('Customer', { phone: '0901234567', customerProfileRequired: true }))
  await page.goto('/profile-setup')

  await expect(page.getByRole('heading', { name: 'Hồ sơ khách hàng mua sỉ', level: 1 })).toBeVisible({ timeout: 15_000 })
  await expect(page.getByRole('radio')).toHaveCount(0)
  await expect(page.getByLabel(/Phân loại mua sỉ/)).toHaveCount(0)
  await expect(page.getByLabel(/Tên điểm giao hàng/)).toHaveCount(0)
  await expect(page.getByText('Áp dụng số lượng đặt tối thiểu (MOQ) theo từng lô')).toBeVisible()
  await expect(page.getByText('Đặt cọc qua VietQR theo quy định từng lô')).toBeVisible()

  await page.getByRole('button', { name: 'Gửi hồ sơ duyệt' }).click()
  await expect(page.getByText('Vui lòng nhập tên hộ kinh doanh hoặc doanh nghiệp.')).toBeVisible()
  await expect(page.getByText('Nhập 12 số CCCD của chủ hộ, hoặc 10 số mã số thuế của doanh nghiệp.')).toBeVisible()
  await expect(page.getByText('Vui lòng chọn ảnh hoặc PDF giấy chứng nhận đăng ký kinh doanh.')).toBeVisible()
  await expect(page.locator('#customer-legal-name')).toBeFocused()

  await page.getByLabel(/^Tên hộ kinh doanh \/ doanh nghiệp/).fill('Quán Hải Sản Biển Xanh')
  await page.getByLabel(/^Mã số thuế hoặc số CCCD chủ hộ/).fill('079190001234')
  await expect(page.getByText('Loại hình: Hộ kinh doanh')).toBeVisible()
  await page.getByLabel(/^Chủ hộ \/ Người đại diện/).fill('Trần Thu Hà')
  await page.locator('#customer-certificate').setInputFiles(photo('dkkd.png'))
  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('12 Lê Lợi')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Gửi hồ sơ duyệt' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('POST', '/api/me/sites')[0].body).toMatchObject({
    siteType: 'DeliveryAddress',
    name: 'Quán Hải Sản Biển Xanh',
    deliveryPinConfirmed: true,
    isDefault: true,
    contactName: 'Trần Thu Hà',
    contactPhone: '0901234567',
  })
  await expect(page.getByText('Hồ sơ mua sỉ đang chờ Admin duyệt.')).toBeVisible()
  // Máy chủ chỉ nhận giấy tờ khi đã biết đây là hộ kinh doanh, nên lưu thông tin trước, gửi giấy, rồi mới hoàn tất.
  expect(api.writes().filter((w) => w.includes('/api/me/'))).toEqual([
    'POST /api/me/sites', 'PUT /api/me/party', 'POST /api/me/party/documents', 'PUT /api/me/party',
  ])
  expect(api.sent('POST', '/api/me/party/documents')[0].body).toMatchObject({ DocType: 'BusinessRegistration', File: 'file:dkkd.png' })
  const saved = {
    legalName: 'Quán Hải Sản Biển Xanh', partyType: 'Household', registrationNo: '079190001234', representative: 'Trần Thu Hà', phone: '0901234567', customerType: null,
  }
  expect(api.sent('PUT', '/api/me/party').map((c) => c.body)).toEqual([
    { ...saved, completeCustomerProfile: false }, { ...saved, completeCustomerProfile: true },
  ])
})

test('khách có tài khoản cũ thiếu SĐT bắt buộc bổ sung SĐT rồi mới gửi được hồ sơ', { tag: '@smoke' }, async ({ page, api }) => {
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
  api.get('/api/me/party/documents', [])
  api.post('/api/me/party/documents', () => {
    profile = { ...profile, verificationStatus: 'Pending', canBuyWholesale: false }
    return reply(201, { documentId: 71, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-25T02:00:00Z' })
  })
  api.put('/api/me/party', (call) => {
    const body = call.body as { legalName: string; partyType: string; registrationNo: string | null; phone: string | null }
    profile = { ...profile, ...body }
    return profile
  })
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-customer-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: userOf('Customer', { phone: '0909111222', customerProfileRequired: false }),
  }))
  api.get('/api/batches', explorePage([batchP]))
  api.get('/api/wholesale', [])
  api.get('/api/customer/resales', [])
  api.get('/api/customer/resales/mine', [])

  await signIn(page, userOf('Customer', { phone: null, customerProfileRequired: true }))
  await page.goto('/profile-setup')

  await page.getByLabel(/^Tên hộ kinh doanh \/ doanh nghiệp/).fill('Quán Hải Sản Cô Ba')
  await page.getByLabel(/^Mã số thuế hoặc số CCCD chủ hộ/).fill('0312345678')
  await expect(page.getByText('Loại hình: Doanh nghiệp')).toBeVisible()
  await page.locator('#customer-certificate').setInputFiles(photo('dkkd.png'))
  await page.getByRole('button', { name: 'Gửi hồ sơ duyệt' }).click()

  const phone = page.getByLabel('Số điện thoại liên hệ')
  await expect(page.getByText('Vui lòng nhập số điện thoại liên hệ.')).toBeVisible()
  await expect(phone).toBeFocused()

  await phone.fill('0909111222')
  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('88 Nguyễn Huệ')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Gửi hồ sơ duyệt' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('POST', '/api/me/sites')[0].body).toMatchObject({
    name: 'Quán Hải Sản Cô Ba',
  })
  expect(api.sent('PUT', '/api/me/party').at(-1)?.body).toEqual({
    legalName: 'Quán Hải Sản Cô Ba',
    partyType: 'Company',
    registrationNo: '0312345678',
    representative: 'Trần Thu Hà',
    phone: '0909111222',
    completeCustomerProfile: true,
    customerType: null,
  })
})

test('nhà đầu tư bấm Góp vốn ở một lô, đăng ký xong quay lại đúng lô đó', async ({ page, api }) => {
  noData(api)
  api.get('/api/me/kyc', kycVerified)
  api.get('/api/me/party', party)
  api.get('/api/me/payout-account', payoutEmpty)
  api.post('/api/auth/register', session('Investor'))
  const contribute = `/investor/contribute/${batchP.batchCode}`

  await page.goto(`/login?next=${encodeURIComponent(contribute)}`)
  await page.getByRole('navigation', { name: 'Đăng ký và đăng nhập' }).getByRole('link', { name: 'Đăng ký' }).click()
  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).click()
  await page.getByRole('textbox', { name: 'Họ và tên theo CCCD', exact: true }).fill('Lê Minh Khôi')
  await page.getByRole('textbox', { name: 'Số điện thoại', exact: true }).fill('0901234567')
  await page.getByRole('textbox', { name: 'Email', exact: true }).fill('nhadautu@test.local')
  await page.getByLabel(/^Mật khẩu/).fill('mat-khau-thu')
  await acceptTerms(page)
  await page.getByRole('button', { name: 'Tạo tài khoản' }).click()

  await expect(page).toHaveURL(`/profile-setup?next=${encodeURIComponent(contribute)}`)
  await expect(page.getByRole('button', { name: 'Làm sau, về lô đang xem' })).toBeVisible()
  // Tải lại giữa chừng không quay về bước đầu và không quên lô.
  await page.reload()
  await expect(page.locator('.setup-steps [aria-current="step"]')).toContainText('Xác minh danh tính eKYC')
  const doneMarker = (await page.getByLabel('Đã hoàn tất bước').boundingBox())!
  expect(doneMarker.height).toBeCloseTo(doneMarker.width, 0)
  await page.getByRole('button', { name: 'Tiếp tục', exact: true }).click()
  await page.getByRole('button', { name: 'Hoàn tất & về lô đang xem' }).click()
  await expect(page).toHaveURL(contribute)
})

test('hồ sơ nhà đầu tư không đi theo đường dẫn quay lại ra ngoài trang', async ({ page, api }) => {
  noData(api)
  api.get('/api/me/party', party)
  api.get('/api/me/kyc', kycUnverified)
  await signIn(page, 'Investor')
  await page.goto('/profile-setup?next=https%3A%2F%2Fexample.com')
  await page.getByRole('button', { name: 'Làm sau, vào cổng' }).click()
  await expect(page).toHaveURL(/127\.0\.0\.1:\d+\/investor$/)
})

test('nhà đầu tư thiếu số điện thoại phải bổ sung thông tin cá nhân, xong eKYC rồi vào cổng /investor', async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
  api.get('/api/me/party', { ...party, phone: null })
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
  api.post('/api/me/party/documents', () => reply(201, { documentId: 72, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-25T02:00:00Z' }))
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

  await page.getByLabel(/^Tên hộ kinh doanh \/ doanh nghiệp/).fill('Vựa Cua Biển Xanh')
  await page.getByLabel(/^Mã số thuế hoặc số CCCD chủ hộ/).fill('079190001234')
  await page.getByLabel(/^Chủ hộ \/ Người đại diện/).fill('Trần Thu Hà')
  await page.locator('#customer-certificate').setInputFiles(photo('dkkd.png'))
  await page.getByLabel('Số điện thoại liên hệ').fill('0901234567')
  await page.getByLabel(/^Tỉnh \/ Thành phố/).selectOption('Thành phố Hồ Chí Minh')
  await page.getByLabel(/^Phường \/ Xã/).fill('Phường Thủ Đức')
  await page.getByRole('option', { name: 'Phường Thủ Đức', exact: true }).click()
  await page.getByLabel(/^Số nhà, đường/).fill('10 Võ Văn Ngân')
  await confirmDeliveryPin(page, page.getByRole('main'))
  await page.getByRole('button', { name: 'Gửi hồ sơ duyệt' }).click()

  await expect(page).toHaveURL(/\/customer\/direct-sales$/)
  expect(api.sent('PUT', '/api/me/party').at(-1)?.body).toMatchObject({ completeCustomerProfile: true })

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

for (const { path, submit } of [
  { path: '/login', submit: 'Đăng nhập' },
  { path: '/register?role=investor', submit: 'Tạo tài khoản' },
]) {
  test(`${path} chỉ dùng email và mật khẩu, không còn phần đăng nhập Google`, async ({ page }) => {
    // Giả lập máy còn cấu hình Client ID cũ: giao diện vẫn không được hiện nút Google.
    await page.addInitScript(() => { Object.assign(window, { __googleClientId: 'old-client.apps.googleusercontent.com' }) })
    const googleRequests: string[] = []
    await page.route('https://accounts.google.com/**', (route) => {
      googleRequests.push(route.request().url())
      return route.abort()
    })
    await page.goto(path)

    await expect(page.getByRole('button', { name: submit, exact: true })).toBeVisible()
    await expect(page.getByText(/Google/)).toHaveCount(0)
    await expect(page.getByText('hoặc', { exact: true })).toHaveCount(0)
    expect(googleRequests).toEqual([])
  })
}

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
  await expect(page.locator('.auth-steps')).toContainText('Gửi giấy đăng ký kinh doanh và ảnh trại')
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

const ROLE_REQUIREMENTS = [
  { name: /Khách hàng mua sỉ/, requirement: 'Cần mã số thuế và giấy đăng ký kinh doanh' },
  { name: /Nhà đầu tư cá nhân/, requirement: 'Xác minh bằng CCCD' },
  { name: /Chủ trại nuôi/, requirement: 'Cần giấy đăng ký kinh doanh và ảnh trại' },
]

for (const viewport of [{ width: 1440, height: 900 }, { width: 960, height: 800 }, { width: 390, height: 844 }, { width: 320, height: 700 }]) {
  test(`chọn vai trò luôn hiện điều kiện của từng vai trò, không cần rê chuột, ở ${viewport.width}px`, async ({ page }) => {
    await page.setViewportSize(viewport)
    await page.goto('/register')
    for (const { name, requirement } of ROLE_REQUIREMENTS) {
      await expect(page.getByRole('button', { name }).getByText(requirement)).toBeVisible()
    }
    await expect(page.getByText('Tài khoản Nhà đầu tư và Chủ trại dùng riêng, không dùng chung.')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(viewport.width)

    const aside = page.locator('.auth-aside')
    if (viewport.width < 960) {
      await expect(aside).toBeHidden()
      return
    }
    const asideBox = (await aside.boundingBox())!
    const contentBox = (await page.locator('.auth-content').boundingBox())!
    expect(asideBox.x + asideBox.width).toBeLessThanOrEqual(contentBox.x + 1)
  })
}

test('chọn vai trò bằng bàn phím; bước điền thông tin hiện các bước trên máy tính và điều kiện trên điện thoại', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/register')
  await page.getByRole('button', { name: /Nhà đầu tư cá nhân/ }).press('Enter')
  await expect(page.getByRole('heading', { name: 'Đăng ký Nhà đầu tư', exact: true })).toBeVisible()
  await expect(page.locator('.auth-steps').getByRole('listitem')).toHaveText([
    'Tạo tài khoản', 'Xác minh CCCD và thêm tài khoản nhận tiền', 'Chọn lô để góp vốn',
  ])

  await page.setViewportSize({ width: 390, height: 844 })
  await expect(page.locator('.auth-steps')).toBeHidden()
  await expect(page.getByText('Xác minh bằng CCCD')).toBeVisible()

  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/register?role=farmer')
  await expect(page.locator('.auth-steps')).toContainText('Mở lô sau khi hồ sơ được duyệt')
})

test('chuyển tab đăng ký và đăng nhập vẫn giữ trang cần quay lại', async ({ page }) => {
  await page.goto('/login?next=%2Fcustomer')
  const modes = page.getByRole('navigation', { name: 'Đăng ký và đăng nhập' })
  await modes.getByRole('link', { name: 'Đăng ký' }).click()
  await expect(page).toHaveURL(/\/register\?next=%2Fcustomer$/)
  await page.getByRole('button', { name: /Khách hàng mua sỉ/ }).click()
  await modes.getByRole('link', { name: 'Đăng nhập' }).click()
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer$/)
})

test('đăng nhập đặt Quên mật khẩu cạnh nhãn, Tab từ Email vào thẳng ô Mật khẩu', async ({ page }) => {
  await page.goto('/login')
  const password = page.getByLabel('Mật khẩu', { exact: true })
  const forgotBox = (await page.getByRole('link', { name: 'Quên mật khẩu?' }).boundingBox())!
  const passwordBox = (await password.boundingBox())!
  expect(forgotBox.y + forgotBox.height).toBeLessThanOrEqual(passwordBox.y + 1)
  await page.getByLabel('Email', { exact: true }).press('Tab')
  await expect(password).toBeFocused()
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


