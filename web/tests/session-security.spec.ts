/* Phiên đăng nhập: interceptor 401 của shared/api/http.ts và authStore. */
import { expect, reply, signIn, test, userOf } from './support/app'

test('an old request returning 401 preserves the replacement login session', async ({ page }) => {
  await page.goto('/login')
  const result = await page.evaluate(async () => {
    // Exercise the actual interceptor with a deferred adapter and the actual session store.
    const { http, useAuthStore } = (window as unknown as {
      __CRABSHARE_TEST__: {
        http: { get: (url: string, config?: unknown) => Promise<unknown> }
        useAuthStore: { getState: () => { token: string | null; user: { userId: number } | null; setSession: (token: string, expiresAt: string, user: unknown) => void } }
      }
    }).__CRABSHARE_TEST__
    const user = { userId: 1, email: 'test@test.local', fullName: 'Test', phone: null, status: 'Active', roles: ['Customer'], operatorId: null }
    useAuthStore.getState().setSession('old-token', '2099-01-01T00:00:00Z', user)
    let rejectRequest: (() => void) | undefined
    const request = http.get('/test-deferred', { adapter: (config: unknown) => new Promise((_, reject) => {
      rejectRequest = () => reject({ config, response: { status: 401 } })
    }) }).catch(() => undefined)
    while (!rejectRequest) await new Promise(resolve => setTimeout(resolve, 0))
    useAuthStore.getState().setSession('new-token', '2099-01-01T00:00:00Z', { ...user, userId: 2 })
    rejectRequest()
    await request
    return { token: useAuthStore.getState().token, userId: useAuthStore.getState().user?.userId }
  })
  expect(result).toEqual({ token: 'new-token', userId: 2 })
})

test('a 401 for the current authenticated request clears its session', { tag: '@smoke' }, async ({ page }) => {
  await page.goto('/login')
  const token = await page.evaluate(async () => {
    const { http, useAuthStore } = (window as unknown as {
      __CRABSHARE_TEST__: {
        http: { get: (url: string, config?: unknown) => Promise<unknown> }
        useAuthStore: { getState: () => { token: string | null; user: { userId: number } | null; setSession: (token: string, expiresAt: string, user: unknown) => void } }
      }
    }).__CRABSHARE_TEST__
    useAuthStore.getState().setSession('expired-token', '2099-01-01T00:00:00Z', { userId: 1, roles: ['Customer'] })
    await http.get('/test-expired', { adapter: (config: unknown) => Promise.reject({ config, response: { status: 401 } }) }).catch(() => undefined)
    return useAuthStore.getState().token
  })
  expect(token).toBeNull()
})

test('token hết hạn giữa chừng: trang trong cổng đưa về đăng nhập và nhớ đường quay lại', async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(401, { status: 401, detail: 'Phiên đăng nhập đã hết hạn.' }))
  await signIn(page, 'Customer')
  await page.goto('/customer')
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer$/)
  await expect(page.getByRole('heading', { name: 'Chào mừng trở lại', level: 1 })).toBeVisible()
  expect(await page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token)).toBeNull()
})

test('đăng xuất xoá phiên, về trang chủ, và trang trong cổng lại đòi đăng nhập', { tag: '@smoke' }, async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
  // Ghi phiên một lần (không dùng signIn, vì signIn ghi lại phiên ở mỗi lần tải trang).
  await page.goto('/login')
  await page.evaluate((user) => sessionStorage.setItem('crabshare-auth', JSON.stringify({ state: { token: 'test-token', user, expiresAt: '2099-01-01T00:00:00Z' }, version: 0 })), userOf('Customer'))
  await page.goto('/customer')
  await expect(page.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()

  await page.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await page.getByRole('menuitem', { name: 'Đăng xuất' }).click()
  await expect(page).toHaveURL(/127\.0\.0\.1:\d+\/$/)
  expect(await page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token)).toBeNull()
  await page.goto('/customer')
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer$/)
})

test('hết thời gian chờ đồng bộ tab trên trang công khai không ghi đè phiên trong sessionStorage', { tag: '@smoke' }, async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
  await page.clock.install()
  await page.clock.pauseAt(Date.now())
  await page.goto('/login')
  await page.evaluate((user) => sessionStorage.setItem('crabshare-auth', JSON.stringify({ state: { token: 'test-token', user, expiresAt: '2099-01-01T00:00:00Z' }, version: 0 })), userOf('Customer'))
  await page.clock.fastForward(200)
  expect(await page.evaluate(() => JSON.parse(sessionStorage.getItem('crabshare-auth')!).state.token)).toBe('test-token')
  await page.clock.resume()
  await page.goto('/customer')
  await expect(page.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()
})

test('đồng bộ phiên đa tab qua BroadcastChannel, xoá localStorage cũ và tự đăng xuất khi đóng hết tab', { tag: '@smoke' }, async ({ browser }) => {
  test.setTimeout(60_000)
  const context = await browser.newContext()
  const customer = userOf('Customer')
  await context.route(/^https?:\/\/[^/]+\/api\//, (route) => {
    const url = new URL(route.request().url())
    if (route.request().method() === 'POST' && url.pathname === '/api/auth/login') {
      return route.fulfill({ json: { accessToken: 'tab-sync-token', expiresAt: '2099-01-01T00:00:00Z', user: customer } })
    }
    return route.fulfill({ status: 404, json: { status: 404, detail: 'Không có dữ liệu.' } })
  })

  // Phiên cũ nằm trong localStorage phải bị dọn và không tự đăng nhập.
  const tab1 = await context.newPage()
  await tab1.goto('/login')
  await tab1.evaluate((user) => localStorage.setItem('crabshare-auth', JSON.stringify({ state: { token: 'stale-local', user, expiresAt: '2099-01-01T00:00:00Z' }, version: 0 })), customer)
  await tab1.goto('/customer')
  await expect(tab1).toHaveURL(/\/login\?next=%2Fcustomer$/)
  expect(await tab1.evaluate(() => localStorage.getItem('crabshare-auth'))).toBeNull()

  // Đăng nhập trên tab 1 -> mở tab 2 tự nhận phiên đang mở.
  await tab1.getByLabel('Email').fill('customer@test.local')
  await tab1.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await tab1.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(tab1).toHaveURL(/\/customer$/)

  const tab2 = await context.newPage()
  await tab2.goto('/customer')
  await expect(tab2.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()

  // Đóng bớt 1 tab thì tab còn lại vẫn giữ phiên (kể cả khi tải lại trang).
  await tab1.close()
  await tab2.reload()
  await expect(tab2.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()

  // Đăng xuất ở một tab thì tab còn lại cũng tự đăng xuất ngay qua BroadcastChannel.
  const tab2b = await context.newPage()
  await tab2b.goto('/customer')
  await expect(tab2b.getByRole('navigation', { name: 'Menu Khách hàng' })).toBeVisible()
  await tab2b.getByRole('button', { name: /Tài khoản và hồ sơ người dùng/ }).click()
  await tab2b.getByRole('menuitem', { name: 'Đăng xuất' }).click()
  await expect(tab2).toHaveURL(/\/login\?next=%2Fcustomer$/)
  await tab2b.close()

  // Đăng nhập lại rồi đóng hết mọi tab CrabShare -> mở tab mới trong cùng trình duyệt phải tự đăng xuất.
  await tab2.getByLabel('Email').fill('customer@test.local')
  await tab2.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await tab2.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(tab2).toHaveURL(/\/customer$/)
  await tab2.close()

  const tab3 = await context.newPage()
  await tab3.goto('/customer')
  await expect(tab3).toHaveURL(/\/login\?next=%2Fcustomer$/)
  await context.close()
})

test('tab nền bị đóng băng (bỏ lỡ BroadcastChannel) vẫn tự đăng xuất khi mở lại sau khi tab khác đăng xuất', { tag: '@smoke' }, async ({ page, api }) => {
  api.get(/^\/api\//, () => reply(404, { status: 404, detail: 'Không có dữ liệu.' }))
  api.post('/api/auth/login', { accessToken: 'frozen-tab-token', expiresAt: '2099-01-01T00:00:00Z', user: userOf('Customer') })
  await page.goto('/login')
  await page.getByLabel('Email').fill('customer@test.local')
  await page.getByLabel('Mật khẩu', { exact: true }).fill('mat-khau-thu')
  await page.getByRole('button', { name: 'Đăng nhập', exact: true }).click()
  await expect(page).toHaveURL(/\/customer$/)

  await page.evaluate(() => {
    localStorage.setItem('crabshare-logout-at', String(Date.now() + 5000))
    document.dispatchEvent(new Event('visibilitychange'))
  })
  await expect(page).toHaveURL(/\/login\?next=%2Fcustomer$/)
})
