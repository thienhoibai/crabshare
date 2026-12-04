/* Đặt lịch quét tự động hằng ngày cho camera chạy dàn ở tab Thiết bị của Lô (/operator/batches/:code/thiet-bi). */
import type { BoxStateResponse, DeviceResponse, HoldingResponse, UpdateDeviceScheduleRequest } from '../src/shared/api/api.gen'
import { dateFromNow, daysFromNow, expect, signIn, test } from './support/app'
import { CODE, deviceOf, mockOperator, noDevReload } from './support/operator'

const URL = `/operator/batches/${CODE}/thiet-bi`

const boxes: BoxStateResponse[] = [{
  slotCode: '0101', slotStatus: 'Occupied', rackNo: 1, tierNo: 1, columnNo: 1, crabCode: 'C-000101', crabCondition: 'Healthy', assignedAt: daysFromNow(-10),
}]

const holding: HoldingResponse = {
  holdingCode: 'HO-2610-01', batchCode: CODE, method: 'RAS', stockedAt: daysFromNow(-30), expectedEndDate: dateFromNow(5), actualEndAt: null,
  status: 'Active', boxed: 1, dead: 0, restocked: 0, maxRestock: 10, received: 1,
}

test('bật, sửa khung giờ và tắt lịch quét tự động của camera chạy dàn', async ({ page, api }) => {
  mockOperator(api)
  let current: DeviceResponse = deviceOf({
    deviceCode: 'RC-NC-R02', deviceType: 'RailCamera', scopeType: 'Rack', scope: 'R01', source: 'Real', keyPrefix: 'rc02',
    autoScanEnabled: false, autoScanTimes: [], autoScanLastTriggeredAt: null,
  })

  api.get(`/api/batches/${CODE}/boxes`, boxes)
  api.get(`/api/batches/${CODE}/holding`, holding)
  api.get('/api/operators/me/devices', () => [current])
  api.put('/api/devices/RC-NC-R02/schedule', (call) => {
    const body = call.body as UpdateDeviceScheduleRequest
    current = { ...current, autoScanEnabled: body.enabled, autoScanTimes: [...body.times].sort() }
    return current
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto(URL)

  await expect(page.getByText('RC-NC-R02 · Dàn R01')).toBeVisible()
  await page.getByRole('button', { name: 'Lịch quét' }).click()

  const dialog = page.getByRole('dialog', { name: 'Lịch quét tự động' })
  await dialog.getByText('Bật theo lịch').click()
  await dialog.getByRole('button', { name: 'Sáng & tối (07:00, 19:00)' }).click()
  await dialog.getByLabel('Khung giờ quét').fill('12:30')
  await dialog.getByRole('button', { name: 'Thêm giờ' }).click()
  await dialog.getByRole('button', { name: 'Lưu lịch' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã bật lịch quét tự động (07:00, 12:30, 19:00).' })).toBeVisible()
  await expect(page.getByText('Tự động · 07:00, 12:30, 19:00')).toBeVisible()

  await page.getByRole('button', { name: 'Lịch quét' }).click()
  await dialog.getByText('Tắt', { exact: true }).click()
  await dialog.getByRole('button', { name: 'Lưu lịch' }).click()

  await expect(page.getByRole('status').filter({ hasText: 'Đã tắt lịch quét tự động.' })).toBeVisible()
  await expect(page.getByText(/Tự động ·/)).toHaveCount(0)

  expect(api.sent('PUT', '/api/devices/RC-NC-R02/schedule').map((c) => c.body)).toEqual([
    { enabled: true, times: ['07:00', '12:30', '19:00'] },
    { enabled: false, times: ['07:00', '12:30', '19:00'] },
  ])
})
