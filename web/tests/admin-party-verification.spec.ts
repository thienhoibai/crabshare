import type { PartyDocumentResponse, PartyDossierResponse, PartyResponse } from '../src/shared/api/api.gen'
import { expect, file, paged, PNG, signIn, test, TOKEN } from './support/app'
import { mockAdmin } from './support/admin'

test('admin chỉ có thể xác minh tổ chức có tài khoản sau khi tổ chức gửi giấy tờ', { tag: '@smoke' }, async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
  const party: PartyResponse = {
    partyId: 23, partyCode: 'DT00000023', legalName: 'Doanh nghiệp Hải Sản', partyType: 'Company',
    registrationNo: '0300000023', representative: 'Nguyễn An', phone: null, verificationStatus: 'Unverified',
    rejectReason: null, isPlatform: false, roles: [], sites: [], legalDossierVerified: false,
  }
  const document: PartyDocumentResponse = {
    documentId: 5, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-11-18T03:00:00Z',
  }
  const license: PartyDocumentResponse = { ...document, documentId: 6, docType: 'License', contentType: 'application/pdf' }
  const dossier: PartyDossierResponse = {
    accounts: [{
      userId: 3, fullName: 'Nguyễn An', email: 'dai-dien@example.test', phone: null, status: 'Active',
      roles: ['Investor'], investorVerification: 'Verified', ekycResult: 'Passed', ekycCheckedAt: null, ekycFailureReason: null,
    }],
    documents: [],
  }
  const endpoint = '/api/admin/parties/23'
  api.get(endpoint, () => party)
  api.get(`${endpoint}/dossier`, () => dossier)
  api.get(`${endpoint}/documents/5/file`, file(PNG, 'image/png'))
  api.get(`${endpoint}/documents/6/file`, file('%PDF-1.4\n%%EOF\n', 'application/pdf'))
  api.post(`${endpoint}/verify`, () => {
    party.verificationStatus = 'Verified'
    party.legalDossierVerified = true
    return party
  })

  await page.goto('/admin/parties/23')
  const verify = page.getByRole('button', { name: 'Xác minh đối tác' })
  await expect(page.getByText(/Đối tác chưa gửi giấy tờ pháp lý/)).toBeVisible()
  await expect(verify).toBeDisabled()

  dossier.documents = [document, license]
  await page.reload()
  await page.getByRole('button', { name: 'Xem lớn: Giấy chứng nhận đăng ký' }).click()
  const preview = page.getByRole('dialog', { name: 'Giấy chứng nhận đăng ký' })
  await expect(preview.getByRole('img', { name: 'Giấy chứng nhận đăng ký' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(preview).toBeHidden()

  const downloadPromise = page.waitForEvent('download')
  await page.getByRole('button', { name: /Tải PDF/ }).click()
  const download = await downloadPromise
  expect(download.suggestedFilename()).toMatch(/\.pdf$/)
  expect(api.sent('GET', `${endpoint}/documents/6/file`)).toMatchObject([{ auth: `Bearer ${TOKEN}` }])

  await expect(verify).toBeDisabled()
  await page.getByRole('checkbox', { name: /Thông tin pháp lý, người đại diện và liên hệ/ }).click()
  await page.getByRole('checkbox', { name: /Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số/ }).click()
  await expect(verify).toBeEnabled()
  await verify.click()
  await expect(verify).toHaveCount(0)
  expect(api.sent('POST', `${endpoint}/verify`)).toHaveLength(1)
})

test('admin ghi nhận địa chỉ kho bằng danh mục hai cấp', async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', paged([], 20))
  api.post('/api/admin/parties', { partyId: 23 })
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/parties')
  await page.getByRole('button', { name: 'Ghi nhận đối tác' }).click()
  const dialog = page.getByRole('dialog', { name: 'Ghi nhận đối tác' })
  await dialog.getByRole('textbox', { name: 'Tên pháp lý' }).fill('Nhà cung cấp cua')
  await dialog.getByRole('textbox', { name: 'Số điện thoại' }).fill('0909123456')
  await dialog.getByText('Tuỳ chọn thêm', { exact: true }).click()
  await dialog.getByText('Khai một địa điểm', { exact: false }).click()
  await dialog.getByRole('textbox', { name: 'Tên địa điểm' }).fill('Kho Đồng Nai')
  await dialog.getByRole('combobox', { name: 'Tỉnh / Thành phố', exact: true }).selectOption('Thành phố Đồng Nai')
  await dialog.getByRole('textbox', { name: 'Số nhà, đường / ấp, khóm' }).fill('12 Quốc lộ 1')
  const save = dialog.getByRole('button', { name: 'Ghi nhận', exact: true })
  await expect(save).toBeDisabled()
  await dialog.getByRole('combobox', { name: 'Phường / Xã', exact: true }).selectOption('Phường Trảng Bom')
  await save.click()
  await expect.poll(() => api.sent('POST', '/api/admin/parties')[0]?.body).toMatchObject({
    site: { province: 'Thành phố Đồng Nai', addressLine: '12 Quốc lộ 1, Phường Trảng Bom' },
  })
})

test('admin xem đầy đủ thông tin pháp lý, ĐKKD, ảnh trại và duyệt trực tiếp trên /admin/operators/:id và /admin/parties/:id', async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))

  const farm = {
    operatorId: 61,
    legalName: 'Nguyen Dao Thien',
    taxCode: '012345678921',
    businessRegNo: '61A8001234',
    farmAddress: 'Ấp Kinh Tắc, Xã Năm Căn, Tỉnh Cà Mau',
    status: 'Submitted',
    approvedSlotCapacity: 0,
    submittedAt: '2026-12-05T10:00:00Z',
    approvedAt: null,
    approvedBy: null,
    partyType: 'Household',
    hasFarmPhoto: true,
    partyId: 61,
    farmLatitude: 8.758123,
    farmLongitude: 104.996456,
    farmPhotos: [{ photoId: 101, createdAt: '2026-12-05T10:00:00Z' }],
  }
  const party: PartyResponse = {
    partyId: 61, partyCode: 'DT00000061', legalName: 'Nguyen Dao Thien', partyType: 'Household',
    registrationNo: '61A8001234', representative: 'Nguyen Dao Thien', phone: '0392543487',
    verificationStatus: 'Pending', rejectReason: null, isPlatform: false,
    roles: [{ roleType: 'Farmer', status: 'Pending', validFrom: '2026-12-05T10:00:00Z', validTo: null, note: null }],
    sites: [], legalDossierVerified: false,
  }
  const dossier: PartyDossierResponse = {
    accounts: [{
      userId: 61, fullName: 'Nguyen Dao Thien', email: 'thien@example.test', phone: '0392543487', status: 'Active',
      roles: ['Customer', 'OperatorMember'], investorVerification: null, ekycResult: null, ekycCheckedAt: null, ekycFailureReason: null,
    }],
    documents: [{
      documentId: 7, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-05T10:00:00Z',
    }],
    operator: farm,
  }

  api.get('/api/admin/parties/61', () => party)
  api.get('/api/admin/parties/61/dossier', () => dossier)
  api.get('/api/admin/parties/61/documents/7/file', file(PNG, 'image/png'))
  api.get('/api/admin/operators/61', () => farm)
  api.get('/api/admin/operators/61/farm-photos/101', file(PNG, 'image/png'))
  api.post('/api/admin/operators/61/approve', () => {
    farm.status = 'Approved'
    farm.approvedSlotCapacity = 1_000_000
    farm.approvedAt = '2026-12-05T10:05:00Z'
    party.verificationStatus = 'Verified'
    return farm
  })

  // 1. Trên /admin/parties/61 thấy đầy đủ mã định danh, số ĐKKD, ảnh trại, không hiện tọa độ thô và không có nút Cho hoạt động trên vai trò Chờ duyệt
  await page.goto('/admin/parties/61')
  await expect(page.getByText('012345678921')).toBeVisible()
  await expect(page.getByText('61A8001234')).toBeVisible()
  await expect(page.getByText('8.758123, 104.996456')).toHaveCount(0)
  await expect(page.getByText('Đã ghim vị trí trại', { exact: true })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem lớn: Ảnh dàn nuôi và hộp có số 1' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cho hoạt động' })).toHaveCount(0)
  await expect(page.getByText('Mở khi duyệt hồ sơ hộ nuôi')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Duyệt hồ sơ hộ nuôi' })).toBeDisabled()

  const reviewMap = page.getByLabel('Bản đồ vị trí cơ sở nuôi')
  await page.getByRole('button', { name: 'Xem toàn Việt Nam' }).click()
  await expect(reviewMap.getByText('Quần đảo Hoàng Sa', { exact: true })).toBeInViewport()
  await expect(reviewMap.getByText('Quần đảo Trường Sa', { exact: true })).toBeInViewport()
  await page.getByRole('button', { name: 'Về vị trí trại' }).click()
  await expect(reviewMap.locator(".leaflet-overlay-pane path[stroke='#3388ff']").last()).toBeInViewport()
  await expect(page.getByRole('button', { name: 'Ghim tại tâm bản đồ' })).toHaveCount(0)

  // 2. Trên /admin/operators/61 tick kiểm tra từng mục bên trái -> mở khóa và duyệt trực tiếp
  await page.goto('/admin/operators/61')
  await expect(page.getByText('012345678921')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem lớn: Giấy chứng nhận đăng ký' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Xem lớn: Ảnh dàn nuôi và hộp có số 1' })).toBeVisible()
  const approveBtn = page.getByRole('button', { name: 'Duyệt hồ sơ hộ nuôi' })
  await expect(approveBtn).toBeDisabled()
  await expect(page.getByText('0/4 đã kiểm')).toBeVisible()
  await page.getByRole('checkbox', { name: /Thông tin pháp lý, mã định danh và người đại diện/ }).click()
  await page.getByRole('checkbox', { name: /Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số/ }).click()
  await page.getByRole('checkbox', { name: /Địa chỉ và vị trí ghim cơ sở nuôi trên bản đồ/ }).click()
  await page.getByRole('checkbox', { name: /Ảnh thực tế dàn nuôi và hộp có đánh số/ }).click()
  await expect(page.getByText('4/4 đã kiểm')).toBeVisible()
  await expect(approveBtn).toBeEnabled()
  await approveBtn.click()
  await expect.poll(() => api.sent('POST', '/api/admin/operators/61/approve')).toHaveLength(1)
})

test('hộ nuôi đã duyệt nhưng đối tác tổ chức chưa xác nhận hồ sơ pháp lý chỉ yêu cầu tick 2 mục pháp lý', async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))

  const farm = {
    operatorId: 109,
    legalName: 'Hộ nuôi Cua Đầm Dơi',
    taxCode: '012345678109',
    businessRegNo: '61A8000109',
    farmAddress: 'Đầm Dơi, Cà Mau',
    status: 'Approved',
    approvedSlotCapacity: 1_000_000,
    submittedAt: '2026-12-05T10:00:00Z',
    approvedAt: '2026-12-05T10:05:00Z',
    approvedBy: 1,
    partyType: 'Household',
    hasFarmPhoto: true,
    partyId: 109,
    farmLatitude: 8.758123,
    farmLongitude: 104.996456,
    farmPhotos: [{ photoId: 201, createdAt: '2026-12-05T10:00:00Z' }],
  }
  const party: PartyResponse = {
    partyId: 109, partyCode: 'DT00000109', legalName: 'Hộ nuôi Cua Đầm Dơi', partyType: 'Household',
    registrationNo: '61A8000109', representative: 'Lê Minh Hải', phone: '0912345109',
    verificationStatus: 'Verified', rejectReason: null, isPlatform: false,
    roles: [{ roleType: 'Farmer', status: 'Active', validFrom: '2026-12-05T10:05:00Z', validTo: null, note: null }],
    sites: [], legalDossierVerified: false,
  }
  const dossier: PartyDossierResponse = {
    accounts: [{
      userId: 109, fullName: 'Lê Minh Hải', email: 'hai109@example.test', phone: '0912345109', status: 'Active',
      roles: ['Customer', 'OperatorMember'], investorVerification: null, ekycResult: null, ekycCheckedAt: null, ekycFailureReason: null,
    }],
    documents: [{
      documentId: 9, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-05T10:00:00Z',
    }],
    operator: farm,
  }

  api.get('/api/admin/parties/109', () => party)
  api.get('/api/admin/parties/109/dossier', () => dossier)
  api.get('/api/admin/parties/109/documents/9/file', file(PNG, 'image/png'))
  api.get('/api/admin/operators/109/farm-photos/201', file(PNG, 'image/png'))
  api.post('/api/admin/parties/109/verify', () => {
    party.legalDossierVerified = true
    return party
  })

  await page.goto('/admin/parties/109')
  await expect(page.getByText('0/2 đã kiểm')).toBeVisible()
  await expect(page.getByRole('checkbox', { name: /Địa chỉ và vị trí ghim/ })).toHaveCount(0)
  await expect(page.getByRole('checkbox', { name: /Ảnh thực tế dàn nuôi/ })).toHaveCount(0)
  await expect(page.getByText('Đã duyệt cùng hồ sơ hộ nuôi')).toHaveCount(2)

  const verifyBtn = page.getByRole('button', { name: 'Xác minh đối tác' })
  await expect(verifyBtn).toBeDisabled()

  await page.getByRole('checkbox', { name: /Thông tin pháp lý, người đại diện và liên hệ/ }).click()
  await page.getByRole('checkbox', { name: /Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số/ }).click()
  await expect(page.getByText('2/2 đã kiểm')).toBeVisible()
  await expect(verifyBtn).toBeEnabled()

  await verifyBtn.click()
  await expect.poll(() => api.sent('POST', '/api/admin/parties/109/verify')).toHaveLength(1)
  await expect(page.getByText('Đã xác minh đối tác.')).toBeVisible()
  await expect(page.getByText('0/2 đã kiểm')).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Xác minh đối tác' })).toHaveCount(0)
})
