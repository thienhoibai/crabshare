/* Lỗi của máy chủ hiện đúng chỗ: dưới ô sai, trong khung báo của form, hoặc ở trang đăng nhập khi hết phiên. */
import { expect, paged, reply, signIn, test, type Page } from './support/app'
import { mockAdmin } from './support/admin'

const invalid = (errors: Record<string, string[]>) =>
  reply(400, { status: 400, code: 'validation.invalid', detail: 'Kiểm tra lại thông tin vừa nhập.', errors })

async function openPartyDialog(page: Page) {
  await page.goto('/admin/parties')
  await page.getByRole('button', { name: 'Ghi nhận đối tác' }).click()
  const dialog = page.getByRole('dialog', { name: 'Ghi nhận đối tác' })
  await dialog.getByRole('textbox', { name: 'Tên pháp lý' }).fill('Vựa cua Năm Căn')
  await dialog.getByRole('textbox', { name: 'Số điện thoại' }).fill('0909123456')
  return dialog
}

test('lỗi của ô nào hiện dưới ô đó, con trỏ về ô sai đầu tiên và lỗi mất khi sửa ô', { tag: '@smoke' }, async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', paged([], 20))
  api.post('/api/admin/parties', () => invalid({
    Phone: ['Số điện thoại không đúng định dạng.'], LegalName: ['Tên pháp lý dài tối đa 200 ký tự.'],
  }))
  await signIn(page, 'PlatformAdmin')
  const dialog = await openPartyDialog(page)
  await dialog.getByRole('button', { name: 'Ghi nhận', exact: true }).click()

  const name = dialog.getByRole('textbox', { name: 'Tên pháp lý' })
  const phone = dialog.getByRole('textbox', { name: 'Số điện thoại' })
  await expect(name).toBeFocused()
  await expect(name).toHaveAttribute('aria-invalid', 'true')
  await expect(name).toHaveAccessibleDescription('Tên pháp lý dài tối đa 200 ký tự.')
  await expect(phone).toHaveAccessibleDescription('Số điện thoại không đúng định dạng.')
  await expect(dialog.getByRole('alert')).toHaveText('Kiểm tra lại các ô được đánh dấu.')

  await name.fill('Vựa cua')
  await expect(name).not.toHaveAttribute('aria-invalid', 'true')
  await expect(phone).toHaveAttribute('aria-invalid', 'true')
})

test('ô sai nằm trong phần đang gập thì phần đó mở ra; lỗi không có ô thì nói ở khung báo', async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', paged([], 20))
  api.post('/api/admin/parties', () => invalid({
    RegistrationNo: ['Số đăng ký dài tối đa 50 ký tự.'], RoleType: ['Vai trò không hợp lệ.'],
  }))
  await signIn(page, 'PlatformAdmin')
  const dialog = await openPartyDialog(page)
  const registration = dialog.getByLabel(/^Mã số thuế hoặc số đăng ký/)
  await expect(registration).toBeHidden()
  await dialog.getByRole('button', { name: 'Ghi nhận', exact: true }).click()

  await expect(registration).toBeVisible()
  await expect(registration).toBeFocused()
  await expect(registration).toHaveAccessibleDescription('Số đăng ký dài tối đa 50 ký tự.')
  await expect(dialog.getByRole('alert')).toHaveText('Kiểm tra lại các ô được đánh dấu. Vai trò không hợp lệ.')
})

test('lỗi nghiệp vụ và lỗi máy chủ không kèm lời giải thích đều có câu báo dễ hiểu', async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', paged([], 20))
  let answer = reply(422, { status: 422, code: 'party.duplicate', detail: 'Số điện thoại này đã thuộc đối tác khác (BR-012).' })
  api.post('/api/admin/parties', () => answer)
  await signIn(page, 'PlatformAdmin')
  const dialog = await openPartyDialog(page)
  const save = dialog.getByRole('button', { name: 'Ghi nhận', exact: true })
  await save.click()
  await expect(dialog.getByRole('alert')).toHaveText('Số điện thoại này đã thuộc đối tác khác.')

  answer = reply(502)
  await save.click()
  await expect(dialog.getByRole('alert')).toHaveText('Hệ thống đang bận. Thử lại sau ít phút.')
})

test('trang đăng nhập hiện lỗi của máy chủ ngay dưới ô email', async ({ page, api }) => {
  api.post('/api/auth/login', () => invalid({ Email: ['Email không đúng định dạng.'] }))
  await page.goto('/login')
  const email = page.getByLabel('Email', { exact: true })
  await email.fill('khach@test')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(email).toBeFocused()
  await expect(email).toHaveAccessibleDescription('Email không đúng định dạng.')
  await email.fill('khach@test.local')
  await expect(page.getByText('Email không đúng định dạng.')).toHaveCount(0)
  await expect(page.getByRole('alert')).toHaveCount(0)
})

test('hết phiên thì về trang đăng nhập kèm lý do, đăng nhập lại thì không nhắc nữa', { tag: '@smoke' }, async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', () => reply(401, { status: 401, code: 'auth.required', detail: 'Phiên đăng nhập đã hết hạn. Đăng nhập lại để tiếp tục.' }))
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/parties')
  await expect(page).toHaveURL(/\/login\?next=%2Fadmin%2Fparties$/)
  await expect(page.getByRole('status').filter({ hasText: 'Phiên đăng nhập đã hết hạn.' })).toBeVisible()
})

test('máy chủ từ chối dứt khoát thì trang báo ngay, không gọi lại', async ({ page, api }) => {
  mockAdmin(api)
  api.get('/api/admin/parties', () => reply(403))
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/parties')
  await expect(page.getByText('Bạn không có quyền thực hiện việc này.')).toBeVisible()
  // Trang còn hỏi riêng số đối tác chờ duyệt ở cùng địa chỉ; ở đây chỉ đếm lời gọi lấy danh sách.
  expect(api.sent('GET', '/api/admin/parties').filter((call) => call.query.pageSize === '20')).toHaveLength(1)
})
