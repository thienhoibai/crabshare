/* Đăng ký hộ nuôi (/register-operator) và duyệt hồ sơ hộ nuôi (/admin/operators):
   - Tạo hồ sơ nháp tự làm mới JWT (/api/auth/refresh) thay vì bắt đăng xuất/đăng nhập lại.
   - Hộp thoại Gửi hồ sơ xét duyệt hoạt động (không bị nested form).
   - Nháp có thể thiếu ghim. Trước khi gửi xét duyệt phải xác nhận vị trí trại.
   - Hồ sơ cũ đã duyệt có thể bổ sung ghim cho trại chính.
   - Admin duyệt hộ nuôi xác nhận pháp lý thay vì nhập số hộp tối đa. */
import type {
  AdminOperatorResponse, ApproveOperatorRequest, OperatorResponse, PartySiteResponse, SiteRequest,
} from '../src/shared/api/api.gen'
import { expect, expectFlatDialog, file, paged, PNG, reply, signIn, test, userOf } from './support/app'
import { mockAdmin } from './support/admin'
import { BANK_INPUT, fillFarmBank, mockFarmBank } from './support/farmBank'
import { party } from './support/investor'

const draftApp: OperatorResponse = {
  operatorId: 21,
  legalName: 'Hộ kinh doanh Trại Cua Năm Căn Mới',
  taxCode: '096182000103',
  businessRegNo: '61A8000214',
  farmAddress: 'Ấp Kinh Tắc, Xã Năm Căn, Tỉnh Cà Mau',
  status: 'Draft',
  submittedAt: null,
  memberRole: 'Owner',
  canEdit: true,
  canSubmit: true,
}

test('form chung cho hộ kinh doanh và doanh nghiệp: tự nhận loại hình, hướng dẫn mẫu và validate lỗi từng ô', async ({ page, api }) => {
  test.slow()
  let currentParty = { ...party, partyType: 'Household', registrationNo: null }
  let app: OperatorResponse | null = null
  mockFarmBank(api)
  api.get('/api/me/party', () => currentParty)
  api.put('/api/me/party', (call) => {
    const body = call.body as { partyType: string; representative?: string | null; registrationNo?: string | null }
    currentParty = { ...currentParty, partyType: body.partyType, representative: body.representative ?? null, registrationNo: body.registrationNo ?? null }
    return currentParty
  })
  api.get('/api/operators/me', () => app ?? reply(404, {}))
  api.post('/api/operators', (call) => {
    const body = call.body as { legalName: string; taxCode: string; businessRegNo: string | null; farmAddress: string }
    app = { ...draftApp, ...body }
    return app
  })
  const customer = userOf('Customer')
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-operator-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 },
  }))
  api.get('/api/me/sites', [])
  api.get('/api/me/party/documents', [])
  api.get('/api/me/related-parties', [])
  await signIn(page, customer)
  await page.goto('/register-operator')

  await expect(page.getByLabel('Tên hộ kinh doanh')).toBeVisible({ timeout: 20_000 })
  await expect(page.getByText('Chưa tạo', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('radio')).toHaveCount(0)
  await expect(page.getByText(/Hợp tác xã|\bHTX\b/)).toHaveCount(0)

  await expect(page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ')).toBeVisible()
  await expect(page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh')).toBeVisible()
  await expect(page.getByLabel('Tìm nhanh Phường / Xã')).toHaveCount(0)

  // Hướng dẫn giấy tờ pháp lý chỉ hiện một mẫu theo loại hình đã nhận + lưu ý Thông tư 25/2025/TT-NHNN
  const guide = page.getByRole('complementary', { name: 'Hướng dẫn giấy tờ pháp lý hộ nuôi' })
  await expect(guide).toBeVisible()
  await expect(guide.getByRole('img', { name: 'Giấy chứng nhận đăng ký hộ kinh doanh, ảnh mẫu' })).toHaveAttribute('src', '/profile-samples/household.jpg')
  await expect(guide.getByRole('img')).toHaveCount(1)
  await expect(guide.getByText('Đủ bốn góc')).toBeVisible()
  await expect(guide.getByText('Rõ chữ')).toBeVisible()
  await expect(guide.getByText('Tránh lóa')).toBeVisible()
  await expect(page.getByText(/Thông tư 25\/2025\/TT-NHNN/).first()).toBeVisible()

  // Ô mã số thuế chỉ nhận số và báo lỗi ngay khi rời ô nếu không đủ 12 hoặc 10 số
  const taxInput = page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ')
  await taxInput.fill('abc12345')
  await expect(taxInput).toHaveValue('12345')
  await taxInput.blur()
  await expect(page.getByText('Nhập 12 số CCCD của chủ hộ, hoặc 10 số mã số thuế của doanh nghiệp.')).toBeVisible()

  // Nút không bị disabled khi thiếu dữ liệu; bấm thì hiện lỗi từng ô
  const submitBtn = page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' })
  await expect(submitBtn).toBeEnabled()
  await submitBtn.click()
  await expect(page.getByText('Vui lòng nhập tên trên giấy chứng nhận đăng ký.')).toBeVisible()
  await expect(page.getByText('Vui lòng nhập số giấy chứng nhận đăng ký kinh doanh.')).toBeVisible()
  await expect(page.getByText('Vui lòng chọn ngân hàng.')).toBeVisible()
  await expect(page.getByText('Vui lòng nhập số tài khoản.')).toBeVisible()
  await expect(page.getByText('Vui lòng chọn Tỉnh / Thành phố.')).toBeVisible()

  // Combobox tìm kiếm không dấu, tô đậm phần khớp, hiện "Không tìm thấy", kiểm tra Tỉnh Quảng Ninh / Bắc Ninh
  const provinceCombo = page.getByRole('combobox', { name: 'Tỉnh / Thành phố' })
  const wardCombo = page.getByRole('combobox', { name: /^Phường \/ Xã/ })
  await expect(provinceCombo).toHaveText('Chọn Tỉnh / Thành phố')
  await expect(wardCombo).toBeDisabled()
  await expect(wardCombo).toHaveValue('')

  await provinceCombo.click()
  const provinceSearch = page.getByPlaceholder(/Tìm tỉnh, thành phố/)
  await provinceSearch.fill('quang ninh')
  await expect(page.getByRole('option', { name: 'Tỉnh Quảng Ninh' })).toBeVisible()
  await provinceSearch.fill('khong co tinh nay')
  await expect(page.getByText('Không tìm thấy')).toBeVisible()
  await provinceSearch.fill('ho chi minh')
  await provinceSearch.press('Enter')

  await expect(wardCombo).toBeEnabled()
  await expect(wardCombo).toHaveAccessibleName('Phường / Xã / Đặc khu')
  await wardCombo.click()
  const wardSearch = wardCombo
  await wardSearch.fill('thu duc')
  const thuDucOption = page.getByRole('option', { name: 'Phường Thủ Đức' })
  await expect(thuDucOption).toBeVisible()
  await expect(thuDucOption.locator('strong')).toHaveText('Thủ Đức')
  await wardSearch.press('Enter')
  await expect(wardCombo).toHaveValue('Phường Thủ Đức')

  // Đổi tỉnh -> reset phường/xã
  await provinceCombo.click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('bac lieu')
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).press('Enter')
  await expect(wardCombo).toHaveValue('')
  await wardCombo.click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).fill('nam can')
  await wardCombo.press('Enter')

  await page.getByLabel('Tên hộ kinh doanh').fill('Công ty Thủy sản Năm Căn')
  await taxInput.fill('2008889991')
  await taxInput.blur()
  await expect(guide.getByRole('img', { name: 'Giấy chứng nhận đăng ký doanh nghiệp, ảnh mẫu' })).toHaveAttribute('src', '/profile-samples/company.jpg')
  await page.getByLabel('Chủ hộ / Người đại diện').fill('Nguyễn Văn Năm')
  await page.getByLabel('Số điện thoại liên hệ').fill('0901234567')
  await page.getByLabel('Địa chỉ cơ sở nuôi').fill('Ấp Kinh Tắc')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()

  await expect.poll(() => api.sent('PUT', '/api/me/party')[0]?.body).toMatchObject({
    legalName: 'Công ty Thủy sản Năm Căn',
    partyType: 'Company',
    registrationNo: '2008889991',
  })
  await expect.poll(() => api.sent('POST', '/api/operators')[0]?.body).toMatchObject({
    taxCode: '2008889991',
    businessRegNo: '2008889991',
  })

  await expect(page.getByText('Thông tin khác', { exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Lưu hồ sơ đối tác' })).toHaveCount(0)
  await expect(page.getByLabel(/^Ảnh dàn nuôi và hộp có số/)).toBeVisible()
  await expect(page.getByText('Chưa xác minh')).toHaveCount(0)
  await expect(page.getByText(party.partyCode)).toHaveCount(0)
})

test('đăng ký hộ nuôi: tạo nháp tự làm mới phiên, gửi xét duyệt và bổ sung tọa độ trại chính sau duyệt', { tag: '@smoke' }, async ({ page, api }) => {
  test.slow()
  let app: OperatorResponse | null = null
  let sites: PartySiteResponse[] = []
  let docs: { documentId: number; docType: string; contentType: string; note: null; uploadedAt: string }[] = []

  api.get('/api/operators/me', () => app ?? reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', { ...party, partyType: 'Household', registrationNo: null })
  api.put('/api/me/party', (call) => ({ ...party, ...(call.body as Record<string, unknown>) }))
  api.get('/api/me/party/documents', () => docs)
  mockFarmBank(api)
  api.post('/api/me/party/documents', () => {
    docs = [{ documentId: 500, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-06T00:00:00Z' }]
    return docs[0]
  })
  api.get('/api/me/party/documents/500/file', file(PNG, 'image/png'))
  api.get('/api/me/sites', () => sites)
  api.get('/api/me/related-parties', [])
  api.post('/api/operators', (call) => {
    const body = call.body as Partial<OperatorResponse>
    app = { ...draftApp, ...body }
    return app
  })
  api.put('/api/operators/me', (call) => {
    const body = call.body as Partial<OperatorResponse>
    app = { ...(app ?? draftApp), ...body }
    return app
  })
  const customer = userOf('Customer')
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-operator-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 },
  }))
  api.post('/api/operators/me/submit', () => {
    app = { ...(app ?? draftApp), hasFarmPhoto: true, status: 'Submitted', submittedAt: '2026-11-28T06:00:00Z', canEdit: false, canSubmit: false }
    return app
  })
  api.post('/api/operators/me/farm-photos', () => {
    const photos = [...(app?.farmPhotos ?? []), { photoId: (app?.farmPhotos?.length ?? 0) + 1, createdAt: '2026-12-02T09:00:00Z' }]
    app = { ...(app ?? draftApp), hasFarmPhoto: true, farmPhotos: photos }
    return photos[photos.length - 1]
  })
  api.get(/^\/api\/operators\/me\/farm-photos\/\d+$/, () => reply(404, {}))
  api.get('/api/operators/me/farm-photo', () => reply(404, {}))
  api.put('/api/me/sites/91', (call) => {
    const body = call.body as SiteRequest
    const created: PartySiteResponse = {
      siteId: 91,
      siteCode: 'TRAI-01',
      siteType: body.siteType,
      name: body.name,
      addressLine: body.addressLine,
      province: body.province ?? null,
      latitude: body.latitude ?? null,
      longitude: body.longitude ?? null,
      contactName: body.contactName ?? null,
      contactPhone: body.contactPhone ?? null,
      isDefault: body.isDefault,
      status: 'Active',
    }
    sites = [created]
    return reply(201, created)
  })

  await signIn(page, customer)
  await page.goto('/register-operator')

  await page.getByLabel('Tên hộ kinh doanh').fill(draftApp.legalName)
  await page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ').fill(draftApp.taxCode)
  await page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh').fill(draftApp.businessRegNo!)
  const province = page.getByRole('combobox', { name: 'Tỉnh / Thành phố' })
  const ward = page.getByRole('combobox', { name: /^Phường \/ Xã/ })
  await expect(ward).toHaveAccessibleName('Phường / Xã')
  await expect(ward).toBeDisabled()
  await province.click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('bac ninh')
  await expect(page.getByRole('option', { name: 'Tỉnh Bắc Ninh' })).toBeVisible()
  await page.getByRole('option', { name: 'Tỉnh Bắc Ninh' }).click()
  await ward.click()
  await ward.fill('yen phong')
  await page.getByRole('option', { name: 'Phường Yên Phong' }).click()
  await province.click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('bac lieu')
  await page.getByRole('option', { name: 'Tỉnh Cà Mau' }).click()
  await expect(ward).toHaveValue('')
  await page.getByLabel('Địa chỉ cơ sở nuôi').fill('Ấp Kinh Tắc')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect(page.getByText('Vui lòng chọn Phường / Xã.')).toBeVisible()
  await ward.click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).fill('nam can')
  await page.getByRole('option', { name: 'Xã Năm Căn' }).click()
  await page.getByRole('button', { name: 'Lưu nháp' }).click()

  await expect.poll(() => api.sent('POST', '/api/operators')[0]?.body).toMatchObject({ farmAddress: draftApp.farmAddress })
  await expect.poll(() => api.sent('POST', '/api/auth/refresh').length).toBeGreaterThanOrEqual(1)
  await expect.poll(() => page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token)).toBe('refreshed-operator-token')
  await expect(page.getByText('Đăng xuất rồi đăng nhập lại để mở cổng người nuôi.')).toHaveCount(0)

  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  await expect(page.getByText('Vui lòng xác nhận ghim vị trí cơ sở nuôi trên bản đồ trước khi gửi xét duyệt.')).toBeVisible()
  await expect(page.getByText('Vui lòng tải Giấy chứng nhận đăng ký kinh doanh trước khi gửi xét duyệt.')).toBeVisible()
  await expect(page.getByText('Vui lòng tải ít nhất 1 ảnh dàn nuôi và hộp có số trước khi gửi xét duyệt.')).toBeVisible()

  const street = page.getByLabel('Địa chỉ cơ sở nuôi')
  await page.route('https://nominatim.openstreetmap.org/search?**', route => {
    const query = new URL(route.request().url()).searchParams.get('q')
    return route.fulfill({ json: query?.startsWith('Xã Năm Căn,')
      ? [{ lat: '8.76', lon: '105.00', category: 'boundary', name: 'Xã Năm Căn' }] : [] })
  })
  await street.press('Enter')
  await expect(page.getByRole('status').filter({ hasText: 'Bản đồ đang hiển thị khu vực Xã Năm Căn' })).toBeVisible()
  const pinAtCenter = page.getByRole('button', { name: 'Ghim tại tâm bản đồ' })
  await expect(pinAtCenter).toBeDisabled()
  await page.getByRole('button', { name: 'Xem toàn Việt Nam' }).click()
  const farmMap = page.getByLabel('Bản đồ vị trí trại')
  await expect(farmMap.getByText('Quần đảo Hoàng Sa', { exact: true })).toBeInViewport()
  await expect(farmMap.getByText('Quần đảo Trường Sa', { exact: true })).toBeInViewport()
  await expect(farmMap.getByText('Đảo Phú Quốc', { exact: true })).toBeInViewport()
  await expect(farmMap.locator('path.vn-reef')).toHaveCount(1)


  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 9.18, longitude: 105.16 })
  await page.getByRole('button', { name: 'Dùng vị trí hiện tại' }).click()
  await expect(page.getByText('Chưa ghim vị trí')).toBeVisible()
  await pinAtCenter.click()
  await expect(page.getByText('Đã ghim vị trí')).toBeVisible()
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect.poll(() => api.sent('PUT', '/api/operators/me').at(-1)?.body).toMatchObject({ farmLatitude: 9.18, farmLongitude: 105.16 })
  await page.reload()
  await expect(page.getByText('Đã ghim vị trí')).toBeVisible()

  await street.fill('Ấp Kinh Tắc, cổng phụ')
  await expect(page.getByText('Chưa ghim vị trí')).toBeVisible()
  await street.fill('Ấp Kinh Tắc')
  await page.getByLabel('Bản đồ vị trí trại').click({ position: { x: 80, y: 100 } })
  await pinAtCenter.click()

  await page.locator('#op-reg-business-cert').setInputFiles({
    name: 'dkhkd.png', mimeType: 'image/png', buffer: PNG,
  })
  await fillFarmBank(page)
  await page.getByLabel(/^Ảnh dàn nuôi và hộp có số/).setInputFiles([
    { name: 'farm-1.png', mimeType: 'image/png', buffer: Buffer.from([137, 80, 78, 71]) },
    { name: 'farm-2.png', mimeType: 'image/png', buffer: Buffer.from([137, 80, 78, 71]) },
  ])
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const submitDialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await submitDialog.getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect(submitDialog).toHaveCount(0)
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(2)
  expect(api.sent('PUT', '/api/me/payout-account').map((c) => [c.query.ownerType, c.body])).toEqual([['Operator', { ...BANK_INPUT, accountHolderName: draftApp.legalName }]])
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
  await expect(page.getByText('Đang chờ Admin xét duyệt')).toBeVisible()
  await expect(page.getByText(party.partyCode)).toHaveCount(0)

  await expect(page.getByText(/Nếu có thêm cơ sở nuôi khác, bạn có thể thêm sau/)).toBeVisible()
  await expect(page.getByRole('button', { name: 'Thêm', exact: true })).toHaveCount(0)
  await expect(page.getByText(/chưa tạo được Lô/)).toHaveCount(0)
  expect(api.sent('POST', '/api/me/sites')).toHaveLength(0)

  app = { ...draftApp, status: 'Approved', canEdit: false, canSubmit: false, hasFarmPhoto: true }
  sites = [{
    siteId: 91, siteCode: 'TRAI-01', siteType: 'Farm', name: draftApp.legalName,
    addressLine: draftApp.farmAddress, province: null, latitude: null, longitude: null,
    contactName: null, contactPhone: null, isDefault: true, status: 'Active',
  }]
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await page.getByRole('link', { name: 'Xem hồ sơ đã nộp' }).click()
  await page.getByRole('button', { name: 'Xác nhận vị trí trại chính' }).click()
  const siteDialog = page.getByRole('dialog', { name: 'Xác nhận vị trí trại chính' })
  await expect(siteDialog.getByText(draftApp.farmAddress)).toBeVisible()
  await expect(siteDialog.getByRole('textbox', { name: /Vĩ độ|Kinh độ/ })).toHaveCount(0)
  const saveLocation = siteDialog.getByRole('button', { name: 'Lưu vị trí' })
  await expect(saveLocation).toBeDisabled()
  await page.route('https://nominatim.openstreetmap.org/search?**', (route) => {
    const query = new URL(route.request().url()).searchParams.get('q')
    return route.fulfill({ json: query?.startsWith('Xã Năm Căn,')
      ? [{ lat: '8.76', lon: '105.00', category: 'boundary', name: 'Xã Năm Căn' }]
      : [] })
  })
  await siteDialog.getByRole('button', { name: 'Tìm địa chỉ trên bản đồ' }).click()
  await expect(siteDialog.getByRole('status').filter({ hasText: 'Bản đồ đang hiển thị khu vực Xã Năm Căn' })).toBeVisible()
  await expect(saveLocation).toBeDisabled()
  await siteDialog.getByLabel('Bản đồ vị trí trại').click({ position: { x: 80, y: 100 } })
  await siteDialog.getByRole('button', { name: 'Ghim tại tâm bản đồ' }).click()
  await expect(saveLocation).toBeEnabled()
  expect(api.sent('PUT', '/api/me/sites/91')).toHaveLength(0)

  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 9.18, longitude: 105.16 })
  await siteDialog.getByRole('button', { name: 'Dùng vị trí hiện tại' }).click()
  await expect(siteDialog.getByRole('status')).toContainText('Kiểm tra vị trí')
  await expect(saveLocation).toBeDisabled()
  await siteDialog.getByLabel('Bản đồ vị trí trại').click({ position: { x: 80, y: 100 } })
  await saveLocation.click()

  await expect(siteDialog).toHaveCount(0)
  const savedLocation = api.sent('PUT', '/api/me/sites/91')[0].body as SiteRequest
  expect(savedLocation).toMatchObject({ siteType: 'Farm', addressLine: draftApp.farmAddress })
  expect(savedLocation.latitude).toBeCloseTo(9.18, 2)
  expect(savedLocation.longitude).toBeCloseTo(105.16, 2)
  expect(savedLocation.latitude).not.toBe(9.18)
})

test('hồ sơ bị từ chối chỉ mở phần Admin góp ý rồi gửi lại được', async ({ page, api }) => {
  let app: OperatorResponse = {
    ...draftApp, status: 'Rejected', farmLatitude: 8.758123, farmLongitude: 104.996456, hasFarmPhoto: true,
    rejectionReason: 'Giấy chứng nhận bị mờ', rejectedSections: ['Documents'],
  }
  api.get('/api/me/party', { ...party, partyType: 'Household', registrationNo: draftApp.taxCode, legalName: draftApp.legalName, representative: 'Nguyễn Văn Trại', phone: '0901234567' })
  api.get('/api/operators/me', () => app)
  api.get('/api/operators/me/farm-photo', file(PNG, 'image/png'))
  mockFarmBank(api, draftApp.legalName)
  api.get('/api/me/sites', [])
  api.get('/api/me/party/documents', [])
  api.get('/api/me/related-parties', [])
  api.post('/api/me/party/documents', { documentId: 9, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-20T06:00:00Z' })
  api.post('/api/operators/me/submit', () => {
    app = { ...app, status: 'Submitted', canEdit: false, canSubmit: false, rejectedSections: null }
    return app
  })
  await signIn(page, { ...userOf('OperatorMember'), operatorId: 21 })
  await page.goto('/operator/register')

  await expect(page.getByText('Giấy chứng nhận bị mờ')).toBeVisible({ timeout: 20_000 })
  await expect(page.getByText('Phần cần sửa:')).toContainText('Giấy chứng nhận đăng ký')
  await expect(page.getByLabel('Tên hộ kinh doanh')).toBeDisabled()
  await expect(page.locator('#op-reg-readonly-address')).toBeVisible()
  await expect(page.locator('#op-reg-farm-photo')).toHaveCount(0)
  await page.locator('#op-reg-business-cert').setInputFiles({ name: 'gpkd.png', mimeType: 'image/png', buffer: PNG })
  await page.getByRole('button', { name: 'Gửi lại hồ sơ' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect.poll(() => api.writes()).toEqual(['POST /api/me/party/documents', 'POST /api/operators/me/submit'])
})

test('Admin từ chối hồ sơ phải chọn phần cần sửa', async ({ page, api }) => {
  mockAdmin(api)
  const submitted: AdminOperatorResponse = {
    operatorId: 21, legalName: draftApp.legalName, taxCode: draftApp.taxCode, businessRegNo: draftApp.businessRegNo, farmAddress: draftApp.farmAddress,
    status: 'Submitted', approvedSlotCapacity: 0, submittedAt: '2026-12-19T06:00:00Z', approvedAt: null, approvedBy: null,
  }
  api.get('/api/admin/operators', paged([submitted]))
  api.post('/api/admin/operators/21/reject', { ...submitted, status: 'Rejected' })
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/operators')
  await page.getByRole('button', { name: 'Từ chối' }).first().click()
  const dialog = page.getByRole('dialog')
  const confirm = dialog.getByRole('button', { name: 'Từ chối' })
  await dialog.getByRole('textbox').fill('Ghim sai vị trí')
  await expect(confirm).toBeDisabled()
  await dialog.getByRole('checkbox', { name: 'Địa chỉ và vị trí trại' }).check()
  await confirm.click()
  await expect.poll(() => api.sent('POST', '/api/admin/operators/21/reject').map((c) => c.body)).toEqual([{ reason: 'Ghim sai vị trí', sections: ['Location'] }])
})

test('admin duyệt hộ nuôi xác nhận pháp lý thay vì nhập số hộp tối đa', async ({ page, api }) => {
  mockAdmin(api)
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  const pendingFarm: AdminOperatorResponse = {
    operatorId: 21,
    legalName: 'Hộ kinh doanh Trại Cua Năm Căn Mới',
    taxCode: '096182000103',
    businessRegNo: '61A8000214',
    farmAddress: 'Ấp Kinh Tắc, Xã Năm Căn, Tỉnh Cà Mau',
    status: 'Submitted',
    approvedSlotCapacity: null,
    submittedAt: '2026-11-28T06:00:00Z',
    approvedAt: null,
    rejectionReason: null,
    partyType: 'Household',
    partyId: 21,
    hasFarmPhoto: true,
    farmLatitude: 8.758123,
    farmLongitude: 104.996456,
  }
  let approved = false
  api.get('/api/admin/operators', () => paged(approved ? [] : [pendingFarm], 20))
  api.get('/api/admin/operators/21', () => (approved ? { ...pendingFarm, status: 'Approved', approvedSlotCapacity: 1_000_000, approvedAt: '2026-11-28T06:10:00Z' } : pendingFarm))
  api.get('/api/admin/parties/21', () => ({
    ...party,
    partyId: 21,
    partyCode: 'DT00000021',
    legalName: pendingFarm.legalName,
    partyType: 'Household',
    registrationNo: pendingFarm.businessRegNo,
    verificationStatus: approved ? 'Verified' : 'Pending',
  }))
  api.get('/api/admin/parties/21/dossier', {
    accounts: [{
      userId: 21, fullName: 'Nguyễn Văn Năm', email: 'nam@test.local', phone: '0901234567', status: 'Active',
      roles: ['Customer', 'OperatorMember'], investorVerification: null, ekycResult: null, ekycCheckedAt: null, ekycFailureReason: null,
    }],
    documents: [{
      documentId: 7, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-11-28T06:00:00Z',
    }],
  })
  api.get('/api/admin/parties/21/documents/7/file', file(PNG, 'image/png'))
  api.get('/api/admin/operators/21/farm-photo', file(PNG, 'image/png'))
  api.get('/api/admin/operators/21/tax-check', {
    status: 'Found', simulated: true, registeredName: pendingFarm.legalName.toUpperCase(), address: pendingFarm.farmAddress,
    taxDepartment: 'Thuế cơ sở 3 tỉnh Cà Mau', registryStatus: 'NNT đang hoạt động', active: true, nameMatches: true,
  })
  api.post('/api/admin/operators/21/approve', () => {
    approved = true
    return { ...pendingFarm, status: 'Approved', approvedSlotCapacity: 1_000_000, approvedAt: '2026-11-28T06:10:00Z' }
  })

  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/operators')

  const row = page.getByRole('row').filter({ hasText: pendingFarm.legalName })
  await row.getByRole('link', { name: /Xét duyệt/ }).click()
  await expect(page).toHaveURL('/admin/operators/21')

  // Đối chiếu dữ liệu Thuế tự chạy và chỉ để tham khảo: không tự tích ô nào, không khoá nút duyệt.
  const tax = page.getByRole('region', { name: 'Đối chiếu dữ liệu Thuế' })
  await expect(tax.getByText('Khớp dữ liệu Thuế')).toBeVisible()
  await expect(tax.getByText('Dữ liệu mô phỏng')).toBeVisible()
  await expect(tax.getByText('Thuế cơ sở 3 tỉnh Cà Mau')).toBeVisible()
  await expect(tax.getByRole('link', { name: 'Mở trang tra cứu Thuế' })).toHaveAttribute('href', /^https:\/\/tracuunnt\.gdt\.gov\.vn\//)
  api.get('/api/admin/operators/21/tax-check', { status: 'Found', simulated: true, registeredName: 'TRẦN VĂN KHÁC', registryStatus: 'NNT đang hoạt động', active: true, nameMatches: false })
  await tax.getByRole('button', { name: 'Tra lại' }).click()
  await expect(tax.getByText('Tên khác hồ sơ')).toBeVisible()
  await expect(tax.getByText(/Hồ sơ khai tên “Hộ kinh doanh Trại Cua Năm Căn Mới”/)).toBeVisible()

  await expect(page.getByLabel(/Số hộp/)).toHaveCount(0)
  await expect(page.getByText('Đỗ Quang Huy').first()).toBeVisible()
  const approveBtn = page.getByRole('button', { name: 'Duyệt hồ sơ hộ nuôi' })
  await expect(approveBtn).toBeDisabled()

  await page.getByRole('checkbox', { name: /Thông tin pháp lý, mã định danh và người đại diện/ }).click()
  await page.getByRole('checkbox', { name: /Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số/ }).click()
  await page.getByRole('checkbox', { name: /Địa chỉ và vị trí ghim cơ sở nuôi trên bản đồ/ }).click()
  await page.getByRole('checkbox', { name: /Ảnh thực tế dàn nuôi và hộp có đánh số/ }).click()
  await expect(approveBtn).toBeEnabled()
  await approveBtn.click()

  const expectedBody: ApproveOperatorRequest = { approvedSlotCapacity: 1_000_000 }
  await expect.poll(() => api.sent('POST', '/api/admin/operators/21/approve').map((c) => c.body)).toEqual([expectedBody])
})

test('hộ nuôi tạm dừng gửi kháng nghị và Admin khôi phục trên /admin/operators', async ({ page, api }) => {
  test.slow()
  let me: OperatorResponse = {
    operatorId: 21,
    legalName: 'Trại Cua Hộp Năm Căn Mới',
    taxCode: '2008889991',
    businessRegNo: '61A8009991',
    farmAddress: 'Ấp Kinh Tắc, Xã Năm Căn, Tỉnh Cà Mau',
    status: 'Suspended',
    submittedAt: '2026-11-28T06:00:00Z',
    memberRole: 'Owner',
    canEdit: false,
    canSubmit: false,
    suspensionReason: 'Thiếu nhật ký 3 ngày',
    appealReason: null,
    appealedAt: null,
  }
  api.get('/api/operators/me', () => me)
  api.get('/api/operators/me/dashboard', {
    from: '2026-11-01', to: '2026-11-29', asOf: '2026-11-29T00:00:00Z', farmName: me.legalName, selectedBatchCode: null,
    batches: [], aliveCount: 0, openAlerts: 0, pendingCaptureRequests: 0, logsDueToday: 0, ordersToPack: 0, ordersToShip: 0,
    environmentByDay: [], recentLogs: [],
  })
  api.get('/api/operators/me/batches', paged([], 100))
  api.get('/api/operators/me/alerts', [])
  api.get('/api/operators/me/evidence', paged([], 50))
  api.get('/api/operators/me/devices', [])
  api.get('/api/operator/tranches', [])
  api.get('/api/operator/contracts', [])
  api.post('/api/operators/me/appeal', (call) => {
    me = { ...me, appealReason: (call.body as { reason: string }).reason, appealedAt: '2026-11-29T05:00:00Z' }
    return me
  })

  await signIn(page, 'OperatorMember')
  await page.goto('/operator')
  await expect(page.getByText('Hộ nuôi đang tạm dừng tạo Lô mới')).toBeVisible({ timeout: 20_000 })
  await expect(page.getByText('Thiếu nhật ký 3 ngày')).toBeVisible()
  await expect(page.getByRole('link', { name: /Tạo Lô P/ })).toHaveCount(0)

  await page.getByRole('button', { name: 'Gửi kháng nghị' }).click()
  const appealDialog = page.getByRole('dialog', { name: 'Kháng nghị tạm dừng hộ nuôi' })
  await appealDialog.getByLabel('Nội dung giải trình / kháng nghị').fill('Đã bổ sung nhật ký và kiểm tra cảm biến.')
  await appealDialog.getByRole('button', { name: 'Gửi kháng nghị' }).click()
  await expect(appealDialog).toHaveCount(0)
  await expect(page.getByRole('status').filter({ hasText: 'Đã gửi kháng nghị tới quản trị viên.' })).toBeVisible()
  await expect(page.getByText(/đang chờ Admin xem xét\./)).toBeVisible()

  mockAdmin(api)
  const suspendedRow: AdminOperatorResponse = {
    operatorId: 21, legalName: me.legalName, taxCode: me.taxCode, businessRegNo: me.businessRegNo, farmAddress: me.farmAddress,
    status: 'Suspended', approvedSlotCapacity: 1_000_000, submittedAt: me.submittedAt, approvedAt: '2026-11-28T06:10:00Z', approvedBy: 1,
    suspensionReason: me.suspensionReason, appealReason: 'Đã bổ sung nhật ký và kiểm tra cảm biến.', appealedAt: '2026-11-29T05:00:00Z',
  }
  let rows: AdminOperatorResponse[] = [suspendedRow]
  api.get('/api/admin/operators', () => paged(rows, 20))
  api.post('/api/admin/operators/21/reinstate', () => {
    rows = []
    return { ...suspendedRow, status: 'Approved', suspensionReason: null, appealReason: null, appealedAt: null }
  })

  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/operators?status=Suspended')
  const row = page.getByRole('row').filter({ hasText: me.legalName })
  await expect(row).toContainText('Có kháng nghị')
  await expect(row).toContainText('Đã bổ sung nhật ký và kiểm tra cảm biến.')
  await row.getByRole('button', { name: 'Khôi phục' }).click()

  const reinstateDialog = page.getByRole('dialog', { name: 'Khôi phục hộ nuôi' })
  await reinstateDialog.getByLabel(/Lý do khôi phục/).fill('Đã kiểm tra hồ sơ khắc phục.')
  await reinstateDialog.getByRole('button', { name: 'Khôi phục' }).click()
  await expect(reinstateDialog).toHaveCount(0)
  expect(api.sent('POST', '/api/admin/operators/21/reinstate').map((c) => c.body)).toEqual([{ reason: 'Đã kiểm tra hồ sơ khắc phục.' }])
})

test('điền mới trên /register-operator bấm Gửi hồ sơ xét duyệt lần đầu mở ngay hộp xác nhận và chuyển sang /operator', async ({ page, api }) => {
  let app: OperatorResponse | null = null
  let docs: { documentId: number; docType: string; contentType: string; note: null; uploadedAt: string }[] = []
  api.get('/api/operators/me', () => app ?? reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', { ...party, partyType: 'Household', registrationNo: null })
  api.put('/api/me/party', (call) => ({ ...party, ...(call.body as Record<string, unknown>) }))
  api.get('/api/me/party/documents', () => docs)
  mockFarmBank(api)
  api.post('/api/me/party/documents', () => {
    docs = [{ documentId: 500, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-06T00:00:00Z' }]
    return docs[0]
  })
  api.get('/api/me/party/documents/500/file', file(PNG, 'image/png'))
  api.post('/api/operators', (call) => {
    app = { ...draftApp, ...(call.body as Partial<OperatorResponse>) }
    return app
  })
  api.post('/api/operators/me/farm-photos', () => {
    const photos = [...(app?.farmPhotos ?? []), { photoId: 1, createdAt: '2026-12-05T10:00:00Z' }]
    app = { ...(app ?? draftApp), hasFarmPhoto: true, farmPhotos: photos }
    return photos[0]
  })
  api.get('/api/operators/me/farm-photos/1', file(PNG, 'image/png'))
  api.post('/api/operators/me/submit', () => {
    app = { ...(app ?? draftApp), hasFarmPhoto: true, status: 'Submitted', submittedAt: '2026-12-05T10:01:00Z', canEdit: false, canSubmit: false }
    return app
  })
  const customer = userOf('Customer')
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-operator-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 },
  }))

  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 8.76, longitude: 105.00 })

  await signIn(page, customer)
  await page.goto('/register-operator')

  await page.getByLabel('Tên hộ kinh doanh').fill('Hộ kinh doanh Viên Nuôi Cua')
  await page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ').fill('099000000099')
  await page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh').fill('61A8000991')
  await page.getByRole('combobox', { name: 'Tỉnh / Thành phố' }).click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('ca mau')
  await page.getByRole('option', { name: 'Tỉnh Cà Mau' }).click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).fill('nam can')
  await page.getByRole('option', { name: 'Xã Năm Căn' }).click()
  await page.getByLabel('Địa chỉ cơ sở nuôi').fill('Ấp Kinh Tắc')
  await page.getByRole('button', { name: 'Dùng vị trí hiện tại' }).click()
  await page.getByRole('button', { name: 'Ghim tại tâm bản đồ' }).click()
  await page.locator('#op-reg-business-cert').setInputFiles({
    name: 'dkhkd.png', mimeType: 'image/png', buffer: PNG,
  })
  await fillFarmBank(page)
  await page.getByLabel(/^Ảnh dàn nuôi và hộp có số/).setInputFiles([
    { name: 'farm-1.png', mimeType: 'image/png', buffer: Buffer.from([137, 80, 78, 71]) },
  ])

  // Bấm Gửi hồ sơ xét duyệt LẦN ĐẦU (không bấm Lưu nháp trước) -> phải mở modal ngay
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await expect(dialog).toBeVisible()
  await expectFlatDialog(page, dialog)
  expect(api.sent('POST', '/api/operators')).toHaveLength(0)

  // Xác nhận Gửi -> lưu nháp, tải ảnh, nộp hồ sơ và chuyển thẳng sang /operator (Onboarding Launchpad)
  await dialog.getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect(page).toHaveURL(/\/operator$/)
  await expect(page.getByText('Tiến trình kích hoạt hộ nuôi')).toBeVisible()
  await expect(page.getByText('Chuẩn bị trong lúc chờ duyệt')).toBeVisible()
  await expect(page.getByRole('textbox')).toHaveCount(0)
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('gửi hồ sơ xét duyệt: giữ trạng thái đang gửi suốt lúc tải tệp, khoá đóng hộp thoại và chặn gửi trùng request', async ({ page, api }) => {
  let app: OperatorResponse | null = null
  let docs: { documentId: number; docType: string; contentType: string; note: null; uploadedAt: string }[] = []
  let releaseUpload!: () => void
  const uploadGate = new Promise<void>((resolve) => { releaseUpload = resolve })
  let releaseSubmit!: () => void
  const submitGate = new Promise<void>((resolve) => { releaseSubmit = resolve })

  const customer = userOf('Customer')
  api.get('/api/operators/me', () => app ?? reply(404, { status: 404, detail: 'Chưa có hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', { ...party, partyType: 'Household', registrationNo: null })
  api.put('/api/me/party', (call) => ({ ...party, ...(call.body as Record<string, unknown>) }))
  api.get('/api/me/party/documents', () => docs)
  mockFarmBank(api)
  api.post('/api/me/party/documents', () => {
    docs = [{ documentId: 500, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-06T00:00:00Z' }]
    return docs[0]
  })
  api.get('/api/me/party/documents/500/file', file(PNG, 'image/png'))
  api.post('/api/operators', (call) => {
    app = { ...draftApp, ...(call.body as Partial<OperatorResponse>) }
    return app
  })
  api.put('/api/operators/me', (call) => {
    app = { ...(app ?? draftApp), ...(call.body as Partial<OperatorResponse>) }
    return app
  })
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-operator-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 },
  }))
  api.post('/api/operators/me/farm-photos', async () => {
    await uploadGate
    const photos = [...(app?.farmPhotos ?? []), { photoId: 1, createdAt: '2026-12-05T10:00:00Z' }]
    app = { ...(app ?? draftApp), hasFarmPhoto: true, farmPhotos: photos }
    return photos[0]
  })
  api.get('/api/operators/me/farm-photos/1', file(PNG, 'image/png'))
  api.post('/api/operators/me/submit', async () => {
    await submitGate
    app = { ...(app ?? draftApp), hasFarmPhoto: true, status: 'Submitted', submittedAt: '2026-12-05T10:01:00Z', canEdit: false, canSubmit: false }
    return app
  })

  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 8.76, longitude: 105.00 })

  await signIn(page, customer)
  await page.goto('/register-operator')

  await page.getByLabel('Tên hộ kinh doanh').fill('Hộ kinh doanh Viên Nuôi Cua')
  await page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ').fill('099000000099')
  await page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh').fill('61A8000991')
  await page.getByRole('combobox', { name: 'Tỉnh / Thành phố' }).click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('ca mau')
  await page.getByRole('option', { name: 'Tỉnh Cà Mau' }).click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).fill('nam can')
  await page.getByRole('option', { name: 'Xã Năm Căn' }).click()
  await page.getByLabel('Địa chỉ cơ sở nuôi').fill('Ấp Kinh Tắc')
  await page.getByRole('button', { name: 'Dùng vị trí hiện tại' }).click()
  await page.getByRole('button', { name: 'Ghim tại tâm bản đồ' }).click()
  await page.locator('#op-reg-business-cert').setInputFiles({
    name: 'dkhkd.png', mimeType: 'image/png', buffer: PNG,
  })
  await fillFarmBank(page)
  await page.getByLabel(/^Ảnh dàn nuôi và hộp có số/).setInputFiles([
    { name: 'farm-1.png', mimeType: 'image/png', buffer: PNG },
  ])

  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await expect(dialog).toBeVisible()

  // Bấm gửi hai lần liên tiếp trong cùng một tick (double-submit) vẫn chỉ được phép phát 1 lượt request.
  await dialog.locator('form').evaluate((form: HTMLFormElement) => {
    form.requestSubmit()
    form.requestSubmit()
  })

  // Sau khi /api/auth/refresh đổi JWT giữa luồng, hộp thoại xác nhận KHÔNG được tự tắt hay mất loading.
  await expect.poll(() => api.sent('POST', '/api/auth/refresh')).toHaveLength(1)
  await expect.poll(() => api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Đang gửi…' })).toBeDisabled()
  await expect(dialog.locator('.op-spin').first()).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Đóng', exact: true }).first()).toBeDisabled()
  await expect(dialog.getByRole('button', { name: 'Đóng', exact: true }).last()).toBeDisabled()

  // Bấm Esc hoặc thử submit lại khi đang tải ảnh cũng không đóng hộp thoại và không bắn thêm request.
  await page.keyboard.press('Escape')
  await expect(dialog).toBeVisible()
  await dialog.locator('form').evaluate((form: HTMLFormElement) => form.requestSubmit())
  await expect(page.locator('button', { hasText: /Đang gửi hồ sơ|Gửi hồ sơ xét duyệt/ })).toBeDisabled()

  expect(api.sent('PUT', '/api/me/party')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)

  releaseUpload()
  await expect.poll(() => api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
  await expect(dialog).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Đang gửi…' })).toBeDisabled()

  releaseSubmit()
  await expect(page).toHaveURL(/\/operator$/)
  await expect(page.getByText('Tiến trình kích hoạt hộ nuôi')).toBeVisible()
  expect(api.sent('PUT', '/api/me/party')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('hồ sơ nháp mở lại khi danh mục địa chỉ tải chậm không tìm bản đồ với locality rỗng', async ({ page, api }) => {
  mockFarmBank(api)
  let releaseDirectory!: () => void
  const directoryGate = new Promise<void>((resolve) => { releaseDirectory = resolve })

  api.get('/api/operators/me', () => ({ ...draftApp, farmLatitude: null, farmLongitude: null }))
  api.get('/api/me/party', { ...party, partyType: 'Household', registrationNo: null })
  api.get('/api/me/party/documents', [])
  api.get('/api/me/sites', [])
  api.get('/api/me/related-parties', [])
  await page.route('**/vn-admin-2026-12-01.json', async (route) => {
    await directoryGate
    await route.continue()
  })
  await page.route('https://nominatim.openstreetmap.org/search?**', (route) => {
    const query = new URL(route.request().url()).searchParams.get('q')
    return route.fulfill({ json: query?.startsWith('Xã Năm Căn,')
      ? [{ lat: '8.76', lon: '105.00', category: 'boundary', name: 'Xã Năm Căn' }] : [] })
  })

  await signIn(page, userOf('OperatorMember', { email: 'customer@test.local', operatorId: 21 }))
  await page.goto('/register-operator')

  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  try {
    await expect(page.getByText('Vui lòng tải Giấy chứng nhận đăng ký kinh doanh trước khi gửi xét duyệt.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Tìm địa chỉ trên bản đồ' })).toHaveCount(0)
    releaseDirectory()
    await expect(page.getByText('Vui lòng xác nhận ghim vị trí cơ sở nuôi trên bản đồ trước khi gửi xét duyệt.')).toBeVisible()
    await page.getByLabel('Địa chỉ cơ sở nuôi').press('Enter')
    await expect(page.getByRole('status').filter({ hasText: 'Bản đồ đang hiển thị khu vực Xã Năm Căn' })).toBeVisible()
  } finally {
    releaseDirectory()
  }
})
