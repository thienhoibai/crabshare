/* Camera chạy dàn ghép nối bằng mã mở + kiểm tra khớp kích thước dàn: Admin cấp mã & gỡ, Hộ nuôi gắn vào dàn khớp. */
import type {
  AdminOperatorResponse, DeviceResponse, PairRailCameraRequest, RegisterDeviceRequest,
} from '../src/shared/api/api.gen'
import type { BoxLayoutItem, BoxLayoutResponse } from '../src/features/operator/boxes/boxTypes'
import { daysFromNow, expect, reply, signIn, test } from './support/app'
import { mockAdmin } from './support/admin'
import { deviceListReply } from './support/lists'
import { deviceOf, mockOperator, noDevReload } from './support/operator'

function makeLayout(tiers: number, cols: number): BoxLayoutResponse {
  const items: BoxLayoutItem[] = []
  let id = 1
  for (let t = 1; t <= tiers; t++) {
    for (let c = 1; c <= cols; c++) {
      items.push({
        slotId: id,
        slotCode: String(id),
        status: 'Available',
        phase: 'Empty',
        rowCode: 'A',
        rackNo: 1,
        tierNo: t,
        columnNo: c,
        batchCode: null,
        crabCode: null,
        crabCondition: null,
        crabWeightG: null,
        assignedAt: null,
        deadCrabCode: null,
        latestEvidence: null,
        rackName: 'Dàn A1',
      })
      id++
    }
  }
  return {
    approvedSlotCapacity: 1000,
    layoutVersion: `${items.length}:v1`,
    stats: {
      total: items.length,
      numbered: items.length,
      unnumbered: 0,
      occupied: 0,
      available: items.length,
      maintenance: 0,
      deadWaitingRestock: 0,
      harvested: 0,
    },
    items,
  }
}

test('Admin đăng ký Camera chạy dàn bằng mã ghép nối mở và gỡ khỏi dàn', async ({ page, api }) => {
  mockAdmin(api)
  const operator: AdminOperatorResponse = {
    operatorId: 7,
    legalName: 'HTX Năm Căn',
    taxCode: '2001234567',
    businessRegNo: '61A8001234',
    farmAddress: 'Năm Căn, Cà Mau',
    approvedSlotCapacity: 1200,
    status: 'Approved',
    submittedAt: daysFromNow(-60),
    approvedAt: daysFromNow(-50),
  }
  api.get('/api/admin/operators', { items: [operator], page: 1, pageSize: 100, total: 1 })

  const activeBound: DeviceResponse = deviceOf({
    deviceCode: 'RC-BOUND-01',
    deviceType: 'RailCamera',
    operatorId: 7,
    scopeType: 'Rack',
    scope: 'R01',
    status: 'Active',
    hardwareTiers: 2,
    hardwareColumns: 3,
    pairedAt: daysFromNow(-2),
    keyPrefix: 'dk_bound',
  })

  let list: DeviceResponse[] = [activeBound]
  api.get('/api/admin/devices', deviceListReply(() => list))
  api.post('/api/admin/devices', (call) => {
    const body = call.body as RegisterDeviceRequest
    const created: DeviceResponse = {
      deviceCode: body.deviceCode,
      deviceType: body.deviceType,
      operatorId: body.operatorId ?? null,
      scopeType: 'Rack',
      scope: body.rackCode ?? '',
      source: body.source ?? 'Real',
      status: body.operatorId ? 'Active' : 'PendingPairing',
      firmwareVersion: null,
      lastSeenAt: null,
      lastCalibratedAt: null,
      calibrationPeriodDays: 30,
      calibrationDue: false,
      queueLength: null,
      keyPrefix: 'dk_open1',
      autoScanEnabled: false,
      autoScanTimes: [],
      autoScanLastTriggeredAt: null,
      hardwareTiers: body.hardwareTiers ?? null,
      hardwareColumns: body.hardwareColumns ?? null,
      pairingCodeExpiresAt: daysFromNow(7),
      pairedAt: null,
    }
    list = [...list, created]
    return reply(201, {
      device: created,
      deviceKey: 'dk_test_secret_device_key_1234',
      pairingCode: 'K7M9-P2QX',
      pairingCodeExpiresAt: daysFromNow(7),
    })
  })
  api.post('/api/admin/devices/RC-BOUND-01/unpair', () => {
    const unpaired: DeviceResponse = {
      ...activeBound,
      operatorId: null,
      scope: '',
      status: 'PendingPairing',
      pairedAt: null,
      pairingCodeExpiresAt: daysFromNow(7),
    }
    list = list.map((d) => (d.deviceCode === 'RC-BOUND-01' ? unpaired : d))
    return { device: unpaired, pairingCode: 'R4T8-W6ZN', expiresAt: daysFromNow(7) }
  })

  await noDevReload(page)
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/devices')

  await page.getByRole('button', { name: 'Đăng ký thiết bị' }).click()
  const regDialog = page.getByRole('dialog', { name: 'Đăng ký thiết bị' })
  await regDialog.getByText('Camera chạy dàn', { exact: true }).click()
  await expect(regDialog.getByText('Tổng quy cách bắt buộc:')).toBeVisible()
  await regDialog.getByLabel('Mã thiết bị').fill('RC-KH-R01')
  await regDialog.getByRole('button', { name: 'Đăng ký và cấp mã ghép nối' }).click()

  const secretDialog = page.getByRole('dialog', { name: 'Đã đăng ký RC-KH-R01' })
  await expect(secretDialog.getByLabel('Mã ghép nối gửi người nuôi')).toHaveValue('K7M9-P2QX')
  await expect(secretDialog.getByLabel('Khoá thiết bị (nạp trên Pi / phần cứng)')).toHaveValue('dk_test_secret_device_key_1234')
  await secretDialog.getByLabel('Tôi đã lưu lại mã.').check()
  await secretDialog.getByRole('button', { name: 'Đóng' }).last().click()

  await expect(page.getByText('Chờ gắn · 2×3 (6 hộp)')).toBeVisible()
  await expect(page.getByText('Chưa gắn hộ nuôi').first()).toBeVisible()

  // Gỡ camera đang gắn trên dàn R01 -> trả về Chờ gắn dàn kèm mã ghép nối mới.
  await page.getByRole('button', { name: 'Quản lý' }).first().click()
  const manageDialog = page.getByRole('dialog', { name: 'RC-BOUND-01' })
  await manageDialog.getByRole('button', { name: 'Gỡ khỏi dàn' }).click()

  const confirmUnpair = page.getByRole('dialog', { name: 'Gỡ camera khỏi dàn · RC-BOUND-01' })
  await confirmUnpair.getByRole('button', { name: 'Gỡ khỏi dàn và cấp mã mới' }).click()

  const unpairedSecret = page.getByRole('dialog', { name: 'Đã gỡ RC-BOUND-01 khỏi dàn' })
  await expect(unpairedSecret.getByLabel('Mã ghép nối gửi người nuôi')).toHaveValue('R4T8-W6ZN')
  await unpairedSecret.getByLabel('Tôi đã lưu lại mã.').check()
  await unpairedSecret.getByRole('button', { name: 'Đóng' }).last().click()

  await expect(page.locator('table').getByText('Chờ gắn dàn')).toHaveCount(2)
})

test('Hộ nuôi gắn camera chạy dàn: chặn sai kích thước dàn, khớp đúng 2x3 thì thành công và không có nút gỡ', async ({ page, api }) => {
  mockOperator(api)
  let currentLayout = makeLayout(2, 2)
  let devices: DeviceResponse[] = []

  api.get('/api/boxes/layout', () => currentLayout)
  api.get('/api/operators/me/devices', () => devices)
  api.post('/api/operators/me/devices/pair', (call) => {
    const body = call.body as PairRailCameraRequest
    const tiers = Math.max(0, ...currentLayout.items.map((s) => s.tierNo ?? 0))
    const cols = Math.max(0, ...currentLayout.items.map((s) => s.columnNo ?? 0))
    if (tiers !== 2 || cols !== 3) {
      return reply(422, {
        code: 'device.rack_geometry_mismatch',
        detail: `Cấu trúc dàn ${body.rackCode} không khớp camera chạy dàn: camera yêu cầu đúng 2 tầng × 3 cột (6 hộp đủ ô), nhưng dàn ${body.rackCode} hiện có ${tiers} tầng × ${cols} cột (${currentLayout.items.length} hộp).`,
      })
    }
    const bound = deviceOf({
      deviceCode: 'RC-KH-R01',
      deviceType: 'RailCamera',
      scopeType: 'Rack',
      scope: body.rackCode,
      status: 'Active',
      hardwareTiers: 2,
      hardwareColumns: 3,
      pairedAt: daysFromNow(0),
    })
    devices = [bound]
    return bound
  })

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
  await page.goto('/operator/boxes')

  await page.getByRole('button', { name: 'Gắn camera chạy dàn' }).click()
  const pairDialog = page.getByRole('dialog', { name: 'Gắn camera chạy dàn' })
  await pairDialog.getByLabel('Mã ghép nối từ Admin').fill('k7m9-p2qx')
  await pairDialog.getByRole('button', { name: 'Xác nhận gắn camera' }).click()

  await expect(pairDialog.getByText('camera yêu cầu đúng 2 tầng × 3 cột')).toBeVisible()

  // Cập nhật sơ đồ kệ thành 2x3 đúng chuẩn và thử lại.
  currentLayout = makeLayout(2, 3)
  await pairDialog.getByRole('button', { name: 'Đóng' }).last().click()
  await page.reload()

  await page.getByRole('button', { name: 'Gắn camera chạy dàn' }).click()
  const retryDialog = page.getByRole('dialog', { name: 'Gắn camera chạy dàn' })
  await retryDialog.getByLabel('Mã ghép nối từ Admin').fill('K7M9-P2QX')
  await retryDialog.getByRole('button', { name: 'Xác nhận gắn camera' }).click()

  await expect(page.getByText(/Camera chạy dàn đã gắn:/)).toBeVisible()
  await expect(page.getByText('RC-KH-R01', { exact: true })).toBeVisible()
  // Hộ nuôi tuyệt đối không có nút gỡ hay chuyển camera khỏi dàn.
  await expect(page.getByRole('button', { name: /Gỡ khỏi dàn|Chuyển dàn/ })).toHaveCount(0)
})
