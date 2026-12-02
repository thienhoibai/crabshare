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
  const verify = page.getByRole('button', { name: 'Xác minh', exact: true })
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

  await verify.click()
  await page.getByRole('dialog', { name: 'Xác minh đối tác' }).getByRole('button', { name: 'Xác minh' }).click()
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
