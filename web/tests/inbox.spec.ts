/* Chuông thông báo ở khung cổng: tự hiện thông báo mới sau mỗi 10 giây, không cần tải lại trang. */
import type { InboxItem } from '../src/shared/api/api.gen'
import { daysFromNow, expect, reply, signIn, test, userOf } from './support/app'
import { mockInvestor, notifications } from './support/investor'

const item = (id: number, extra: Partial<InboxItem> = {}): InboxItem => ({
  id, category: 'Biểu quyết', title: `Tin số ${id}`, body: 'Bỏ phiếu trước hạn.', link: '/investor/decisions', tone: 'Brand', at: daysFromNow(0), read: false, ...extra,
})

test('thông báo mới tự hiện sau 10 giây, bấm vào thì mở đúng trang và được đánh dấu đã đọc', { tag: '@smoke' }, async ({ page, api }) => {
  await page.clock.install()
  mockInvestor(api)
  let items = [item(1, { read: true })]
  api.get('/api/me/inbox/pulse', () => ({ latestId: items[0].id, unread: items.filter((i) => !i.read).length }))
  api.get('/api/me/inbox', () => ({ items, hasMore: false }))
  api.post('/api/me/inbox/read', (call) => {
    const { id } = call.body as { id: number }
    items = items.map((i) => (i.id === id ? { ...i, read: true } : i))
    return reply(204)
  })
  await signIn(page, 'Investor')
  await page.goto('/investor/notifications')
  await expect(page.getByRole('article')).toHaveCount(notifications.items.length)
  await expect.poll(() => api.sent('GET', '/api/me/inbox/pulse').length).toBeGreaterThan(0)
  // Lần đầu vào không dồn thông báo cũ ra màn hình.
  await expect(page.locator('.op-toast')).toHaveCount(0)
  const loads = api.sent('GET', '/api/me/notifications').length

  items = [item(2, { title: 'Lô BE1 mở biểu quyết' }), ...items]
  await page.clock.runFor(10_500)
  await expect(page.locator('.op-toast')).toContainText('Lô BE1 mở biểu quyết')
  await expect.poll(() => api.sent('GET', '/api/me/notifications').length).toBeGreaterThan(loads)

  await page.getByRole('main').getByRole('button', { name: 'Thông báo, 1 chưa đọc' }).click()
  await page.getByRole('main').getByRole('button', { name: /Lô BE1 mở biểu quyết/ }).click()
  await expect(page).toHaveURL(/\/investor\/decisions$/)
  await expect(page.getByRole('main').getByRole('button', { name: 'Thông báo', exact: true })).toBeVisible()
  expect(api.sent('POST', '/api/me/inbox/read').map((c) => c.body)).toEqual([{ id: 2, upTo: null }])
})

test('đánh dấu đã đọc hết và danh sách trống có lời hướng dẫn', async ({ page, api }) => {
  mockInvestor(api)
  let items: InboxItem[] = [item(5), item(4)]
  api.get('/api/me/inbox/pulse', () => ({ latestId: 5, unread: items.filter((i) => !i.read).length }))
  api.get('/api/me/inbox', () => ({ items, hasMore: false }))
  api.post('/api/me/inbox/read', () => { items = []; return reply(204) })
  await signIn(page, 'Investor')
  await page.goto('/investor/notifications')
  await page.getByRole('dialog').getByRole('button', { name: 'Để sau' }).click()
  await page.getByRole('main').getByRole('button', { name: 'Thông báo, 2 chưa đọc' }).click()
  await page.getByRole('button', { name: 'Đánh dấu đã đọc hết' }).click()
  await expect(page.getByText('Chưa có thông báo. Việc cần bạn xử lý sẽ hiện ở đây.')).toBeVisible()
  expect(api.sent('POST', '/api/me/inbox/read').map((c) => c.body)).toEqual([{ id: null, upTo: 5 }])
})

test('vừa đăng nhập: tin chưa đọc hiện ngay dưới chuông từng tin, biểu quyết trước; Tiếp theo, Để sau, mở đúng trang', { tag: '@smoke' }, async ({ page, api }) => {
  mockInvestor(api)
  const items = [
    item(9, { category: 'Giao hàng', title: 'Chuyến hàng đã tới', tone: 'Success', link: '/investor/portfolio' }),
    item(8, { category: 'Quyết toán', title: 'Bảng quyết toán mới', tone: 'Warning', link: null }),
    item(7, { title: 'Lô BE2 mở biểu quyết đến 16:00 25/12/2026', tone: 'Warning' }),
    item(6, { title: 'Tin cũ', read: true }),
  ]
  api.get('/api/me/inbox/pulse', { latestId: 9, unread: 3 })
  api.get('/api/me/inbox', { items, hasMore: false })
  api.post('/api/me/inbox/read', () => reply(204))
  await signIn(page, 'Investor')
  await page.goto('/investor')
  const dialog = page.getByRole('dialog', { name: 'Bạn có 3 tin mới' })
  await expect(dialog.getByRole('heading', { name: 'Lô BE2 mở biểu quyết đến 16:00 25/12/2026' })).toBeVisible()
  await expect(dialog.getByText('Tin 1 / 3')).toBeVisible()
  // Khung tin mở ngay dưới chuông, sát mép phải, không phủ tối cả màn hình.
  const bell = await page.getByRole('main').getByRole('button', { name: 'Thông báo, 3 chưa đọc' }).boundingBox()
  const box = await dialog.boundingBox()
  expect(box!.y).toBeGreaterThan(bell!.y + bell!.height - 1)
  expect(Math.abs(box!.x + box!.width - (bell!.x + bell!.width))).toBeLessThan(12)
  await expect(page.locator('.op-modal__scrim')).toHaveCount(0)
  await expect(dialog.getByRole('button', { name: 'Mở để biểu quyết' })).toBeVisible()
  await dialog.getByRole('button', { name: 'Tiếp theo' }).click()
  await expect(dialog.getByRole('heading', { name: 'Bảng quyết toán mới' })).toBeVisible()
  await expect(dialog.getByRole('button', { name: /Mở để/ })).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Tiếp theo' }).click()
  await expect(dialog.getByRole('button', { name: 'Tiếp theo' })).toHaveCount(0)
  await dialog.getByRole('button', { name: 'Mở để xem' }).click()
  await expect(page).toHaveURL(/\/investor\/portfolio$/)
  await expect(dialog).toHaveCount(0)
  expect(api.sent('POST', '/api/me/inbox/read').map((c) => (c.body as { id: number }).id)).toEqual([7, 8, 9])

  // Tải lại trang trong cùng lần đăng nhập thì không hiện lại.
  await page.reload()
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
  await expect(page.getByRole('dialog')).toHaveCount(0)
})

test('đăng nhập lại cùng tài khoản trong cùng tab thì tin chưa đọc vẫn hiện dưới chuông', async ({ page, api }) => {
  mockInvestor(api)
  const user = userOf('Investor')
  api.get('/api/me/inbox/pulse', { latestId: 9, unread: 1 })
  api.get('/api/me/inbox', { items: [item(9, { title: 'Lô BE2 mở biểu quyết đến 16:00 25/12/2026', tone: 'Warning' })], hasMore: false })
  api.post('/api/auth/login', { accessToken: 'token-moi', expiresAt: '2099-01-01T00:00:00Z', user })
  await page.goto('/login')
  await page.evaluate((id) => sessionStorage.setItem(`crabshare-inbox-${id}`, '9'), user.userId)
  await page.getByLabel('Email').fill('investor1@crabshare.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page.getByRole('dialog').getByRole('heading', { name: 'Lô BE2 mở biểu quyết đến 16:00 25/12/2026' })).toBeVisible()
})
