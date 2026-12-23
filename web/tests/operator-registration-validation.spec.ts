/* Hồ sơ hộ nuôi (/register-operator): kiểm số giấy chứng nhận, số điện thoại và tài khoản nhận giải ngân ngay tại ô. */
import type { Locator } from '@playwright/test'
import type { OperatorResponse, UpdatePartyRequest } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, userOf } from './support/app'
import { BANK_INPUT, fillFarmBank, mockFarmBank } from './support/farmBank'
import { party } from './support/investor'

const LEGAL_NAME = 'Hộ kinh doanh Cua Đất Mũi'

test.beforeEach(async ({ page, api }) => {
  let app: OperatorResponse | null = null
  const customer = userOf('Customer')
  const household = { ...party, partyType: 'Household', registrationNo: null, representative: 'Nguyễn Văn Trại', phone: null }
  api.get('/api/operators/me', () => app ?? reply(404, {}))
  api.get('/api/me/party', household)
  api.put('/api/me/party', (call) => ({ ...household, ...(call.body as UpdatePartyRequest) }))
  api.get('/api/me/party/documents', [])
  api.get('/api/me/sites', [])
  api.get('/api/me/related-parties', [])
  api.post('/api/operators', (call) => (app = {
    operatorId: 21, status: 'Draft', submittedAt: null, memberRole: 'Owner', canEdit: true, canSubmit: true, ...(call.body as object),
  } as OperatorResponse))
  api.post('/api/auth/refresh', { accessToken: 'refreshed', expiresAt: '2099-01-01T00:00:00Z', user: { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 } })
  mockFarmBank(api)
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await signIn(page, customer)
  await page.goto('/register-operator')
  await expect(page.getByLabel('Tên hộ kinh doanh')).toBeVisible({ timeout: 20_000 })
})

test('số giấy chứng nhận và số điện thoại sai thì báo ngay khi rời ô, đúng thì tự viết gọn lại', async ({ page, api }) => {
  await page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ').fill('096182000103')
  const reg = page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh')
  for (const wrong of ['HKD-99-001', '12345', '096182000999']) {
    await reg.fill(wrong)
    await reg.blur()
    await expect(reg, wrong).toHaveAttribute('aria-invalid', 'true')
  }
  await reg.fill('61a8 000 214')
  await reg.blur()
  await expect(reg).toHaveValue('61A8000214')
  await expect(reg).not.toHaveAttribute('aria-invalid', 'true')

  const phone = page.getByLabel('Số điện thoại liên hệ')
  for (const wrong of ['0123', '0123456789', 'abc']) {
    await phone.fill(wrong)
    await phone.blur()
    await expect(phone, wrong).toHaveAttribute('aria-invalid', 'true')
  }
  // Đầu số 097 của Viettel từng bị chặn nhầm.
  await phone.fill('+84 97 123 4567')
  await phone.blur()
  await expect(phone).not.toHaveAttribute('aria-invalid', 'true')
  expect(api.writes()).toEqual([])
})

test('tài khoản nhận giải ngân: tên chủ tài khoản đi theo tên pháp lý, khác tên thì không cho gửi', async ({ page, api }) => {
  await page.getByLabel('Tên hộ kinh doanh').fill(LEGAL_NAME)
  const holder = page.getByLabel('Tên chủ tài khoản')
  await expect(holder).toHaveValue(LEGAL_NAME)
  await expect(page.getByText('Tên khớp giấy chứng nhận')).toBeVisible()
  await fillFarmBank(page)
  await expect(page.locator('.bank-card')).toContainText('HO KINH DOANH CUA DAT MUI')

  await holder.fill('Nguyen Van Trai')
  await expect(page.getByText('Tên chưa khớp')).toBeVisible()
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  await expect(page.getByText('Tên chủ tài khoản phải trùng với tên trên giấy chứng nhận đăng ký.')).toBeVisible()
  // Viết hoa, không dấu vẫn là cùng một tên.
  await holder.fill('HO KINH DOANH CUA DAT MUI')
  await holder.blur()
  await expect(page.getByText('Tên chủ tài khoản phải trùng với tên trên giấy chứng nhận đăng ký.')).toHaveCount(0)
  expect(api.writes()).toEqual([])
  // Số tài khoản không nằm lại trên máy.
  expect(await page.evaluate(() => JSON.stringify(localStorage))).not.toContain(BANK_INPUT.accountNo)
})

test('thẻ xem trước tài khoản: có nhãn, số viết liền, thẳng hàng và rộng bằng cột', async ({ page }) => {
  await page.getByLabel('Tên hộ kinh doanh').fill('')
  const card = page.locator('.bank-card')
  const row = (label: string) => card.locator('.bank-card__row').filter({ has: page.getByText(label, { exact: true }) })
  await expect(row('Ngân hàng')).toContainText('Chưa chọn')
  await expect(row('Số tài khoản')).toContainText('Chưa nhập')
  await expect(row('Tên chủ tài khoản')).toContainText('Chưa nhập')
  const left = async (label: string) => (await row(label).getByText('Chưa nhập').boundingBox())!.x
  expect(await left('Tên chủ tài khoản'), 'giá trị nằm ngay dưới nhãn').toBeCloseTo(await left('Số tài khoản'), 0)
  await page.getByLabel('Tên hộ kinh doanh').fill(LEGAL_NAME)
  await fillFarmBank(page)
  const logo = row('Ngân hàng').getByRole('img', { name: 'Vietcombank' })
  await expect(logo).toBeVisible()
  await expect.poll(() => logo.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0)
  await expect(row('Ngân hàng')).toContainText('Ngân hàng TMCP Ngoại thương Việt Nam')
  // Viết liền như số tài khoản, không tách nhóm 4 số như số thẻ.
  const accountNo = row('Số tài khoản').getByText(BANK_INPUT.accountNo, { exact: true })
  await expect(accountNo).toBeVisible()
  await expect(accountNo).toHaveCSS('color', 'rgb(0, 80, 44)') // màu của ngân hàng đang chọn
  await expect(row('Tên chủ tài khoản')).toContainText('HO KINH DOANH CUA DAT MUI')

  const box = async (target: Locator) => (await target.boundingBox())!
  const right = (b: { x: number; width: number }) => b.x + b.width
  await page.setViewportSize({ width: 1440, height: 900 })
  const section = await box(page.locator('.op-reg__bank'))
  const bank = await box(page.getByRole('combobox', { name: 'Ngân hàng' }))
  const holder = await box(page.getByLabel('Tên chủ tài khoản'))
  const wide = await box(card)
  expect(Math.abs(wide.y - bank.y)).toBeLessThanOrEqual(1)
  expect(Math.abs(wide.y + wide.height - holder.y - holder.height)).toBeLessThanOrEqual(1)
  expect(Math.abs(wide.width - bank.width)).toBeLessThanOrEqual(1)
  expect(Math.abs(right(wide) - right(section))).toBeLessThanOrEqual(1)

  await page.setViewportSize({ width: 320, height: 800 })
  const narrow = await box(card)
  expect((await box(accountNo)).height, 'số tài khoản phải nằm trên một dòng').toBeLessThan(45)
  expect(Math.abs(narrow.width - (await box(page.getByLabel('Số tài khoản'))).width)).toBeLessThanOrEqual(1)
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320)
})

test('máy chủ báo trùng thì lỗi hiện đúng ô, dữ liệu vừa gõ còn nguyên', async ({ page, api }) => {
  await page.getByLabel('Tên hộ kinh doanh').fill(LEGAL_NAME)
  await page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ').fill('096182000103')
  const reg = page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh')
  await reg.fill('61A8000214')
  await page.getByLabel('Số điện thoại liên hệ').fill('0971234567')
  await page.getByRole('combobox', { name: 'Tỉnh / Thành phố' }).click()
  await page.getByPlaceholder(/Tìm tỉnh, thành phố/).fill('ca mau')
  await page.getByRole('option', { name: 'Tỉnh Cà Mau' }).click()
  await page.getByRole('combobox', { name: /^Phường \/ Xã/ }).fill('nam can')
  await page.getByRole('option', { name: 'Xã Năm Căn' }).click()
  await page.getByLabel('Địa chỉ cơ sở nuôi').fill('Ấp Kinh Tắc')
  await fillFarmBank(page)

  const taken = 'Số giấy chứng nhận này đã được đăng ký cho hộ nuôi khác.'
  let clash = true
  const create = (body: unknown) => ({ operatorId: 21, status: 'Draft', submittedAt: null, memberRole: 'Owner', canEdit: true, canSubmit: true, ...(body as object) })
  api.post('/api/operators', (call) => (clash ? reply(409, { status: 409, code: 'operator.business_reg_taken', detail: taken }) : create(call.body)))
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect(reg).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByText(taken).first()).toBeVisible()
  await expect(page.getByLabel('Số tài khoản')).toHaveValue(BANK_INPUT.accountNo)
  expect(api.sent('PUT', '/api/me/payout-account')).toHaveLength(0)

  clash = false
  api.put('/api/me/payout-account', () => reply(409, { status: 409, code: 'payout.account_taken', detail: 'Tài khoản ngân hàng này đã được đăng ký cho chủ sở hữu khác.' }))
  await reg.fill('61A8000215')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect(page.getByLabel('Số tài khoản')).toHaveAttribute('aria-invalid', 'true')
  await expect(page.getByLabel('Số tài khoản')).toHaveValue(BANK_INPUT.accountNo)
})
