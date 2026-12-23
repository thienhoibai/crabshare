/* Chuông và trang /operator/notifications: nhà đầu tư ký hợp đồng vào Lô của trại (GET /api/operators/me/notifications). */
import type { OperatorNotification, OperatorNotificationPage } from '../src/shared/api/api.gen'
import { daysFromNow, expect, signIn, test, userOf } from './support/app'
import { batchFunding, mockOperator } from './support/operator'

const LIST = '/api/operators/me/notifications'
const signed = (id: number, extra: Partial<OperatorNotification> = {}): OperatorNotification => ({
  id: `ContractSigned:${id}`, title: 'Nhà đầu tư đã ký hợp đồng', body: `Nhà đầu tư số ${id} góp 10.000.000 đ vào lô ${batchFunding.batchCode}.`,
  at: daysFromNow(-id), batchCode: batchFunding.batchCode, contractId: 500 + id, awaitsFarm: id === 1, ...extra,
})

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await signIn(page, 'OperatorMember')
})

test('chuông đếm nhà đầu tư vừa ký, mở trang thì xem như đã đọc và số đếm mất', async ({ page, api }) => {
  const asOf = daysFromNow(0)
  api.get(LIST, (call): OperatorNotificationPage => {
    // Như máy chủ: có after thì chỉ tính thông báo mới hơn mốc đó.
    const items = [signed(1), signed(2)].filter((n) => !call.query.after || new Date(n.at) > new Date(call.query.after))
    return { items: items.slice(0, Number(call.query.pageSize)), page: 1, pageSize: Number(call.query.pageSize), total: items.length, asOf }
  })
  await page.goto('/operator')
  await page.getByRole('main').getByRole('link', { name: 'Thông báo, 2 mới' }).click()
  await expect(page).toHaveURL(/\/operator\/notifications$/)
  await expect(page.getByRole('heading', { name: 'Thông báo', level: 1 })).toBeVisible()

  const rows = page.getByRole('main').getByRole('link').filter({ hasText: 'Nhà đầu tư đã ký hợp đồng' })
  await expect(rows).toHaveCount(2)
  await expect(rows.nth(0)).toContainText('Nhà đầu tư số 1 góp 10.000.000 đ')
  await expect(rows.nth(0)).toContainText('Chờ chủ trại ký')
  await expect(rows.nth(1)).toContainText('Đủ chữ ký')
  await expect(rows.nth(0)).toHaveAttribute('href', '/operator/contract?id=501')

  await page.goto('/operator')
  await expect(page.getByRole('main').getByRole('link', { name: 'Thông báo', exact: true })).toBeVisible()
  await expect.poll(() => api.sent('GET', LIST).at(-1)?.query).toEqual({ after: asOf, pageSize: '1' })
  expect(api.writes()).toEqual([])
})

test('mốc đã xem tách riêng theo tài khoản dùng chung một máy', async ({ page, api }) => {
  api.get(LIST, { items: [signed(1)], page: 1, pageSize: 20, total: 1, asOf: daysFromNow(0) })
  await page.goto('/operator/notifications')
  await expect(page.getByText('Nhà đầu tư đã ký hợp đồng')).toBeVisible()
  await signIn(page, { ...userOf('OperatorMember'), userId: 999 })
  await page.goto('/operator')
  await expect.poll(() => api.sent('GET', LIST).at(-1)?.query).toEqual({ pageSize: '1' })
})

test('chưa có ai ký thì nói rõ, chuông không có số', async ({ page }) => {
  await page.goto('/operator/notifications')
  await expect(page.getByText('Chưa có nhà đầu tư nào ký hợp đồng')).toBeVisible()
  await expect(page.locator('.o2-bell__count')).toHaveCount(0)
})
