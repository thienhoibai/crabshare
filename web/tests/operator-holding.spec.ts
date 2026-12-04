import { expect, signIn, test } from './support/app'
import { CODE, batchOf, crabOf, mockOperator, noDevReload } from './support/operator'

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction' }))
  const batchApi = `/api/batches/${CODE}`
  api.get(`${batchApi}/holding`, null)
  api.get(`${batchApi}/boxes`, [{
    slotCode: '0101', slotStatus: 'Available', rowCode: 'A', rackNo: 1,
    tierNo: 1, columnNo: 1, crabCode: null, crabCondition: null, assignedAt: null,
  }])
  api.get(`${batchApi}/crab-units`, [crabOf('C-000101', null, { inventoryStatus: 'Received' })])

  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

test('chọn hộp trống trên sơ đồ 3D mở thao tác xếp cua vào đúng hộp', async ({ page, api }) => {
  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)
  const canvas = page.locator('.op-3d-host canvas')
  await expect(canvas).toBeVisible()
  await page.getByRole('button', { name: 'Đặt lại góc nhìn' }).click()
  const bounds = await canvas.boundingBox()
  if (!bounds) throw new Error('Không tìm thấy vùng vẽ sơ đồ')
  // Kệ một ô được căn giữa. Hộp nằm ngay dưới tâm góc nhìn mặc định.
  await canvas.click({ position: { x: bounds.width / 2, y: bounds.height * 0.53 } })

  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('combobox').filter({ has: page.locator('option[value="0101"]') })).toHaveValue('0101')
  expect(api.writes()).toEqual([])
})

test('Lưu nuôi mở sơ đồ 3D và cho xếp cua từ danh sách khi WebGL không khả dụng', async ({ page, api }) => {
  await page.addInitScript(() => {
    const getContext = HTMLCanvasElement.prototype.getContext
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, ...args: unknown[]) {
      return String(args[0]).startsWith('webgl') ? null : Reflect.apply(getContext, this, args)
    } as typeof getContext
  })
  await page.goto(`/operator/batches/${CODE}/luu-nuoi`)

  await expect(page.getByRole('button', { name: 'Sơ đồ 3D' })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.getByText(/Trình duyệt không mở được WebGL/)).toBeVisible()
  await page.getByRole('button', { name: 'Danh sách hộp' }).click()
  await page.getByRole('button', { name: '0101 Trống' }).click()
  const assignment = page.getByRole('dialog', { name: 'Xếp cua vào hộp' })
  await expect(assignment.getByRole('combobox').filter({ has: page.locator('option[value="0101"]') })).toHaveValue('0101')
  expect(api.writes()).toEqual([])
})
