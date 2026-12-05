import type { Page } from '@playwright/test'
import { expect, signIn, test } from './support/app'
import { mockOperator } from './support/operator'

async function makePhoto(page: Page, background: string, patch?: string) {
  const encoded = await page.evaluate(({ background, patch }) => {
    const canvas = document.createElement('canvas')
    canvas.width = 180
    canvas.height = 180
    const ctx = canvas.getContext('2d')!
    ctx.fillStyle = background
    ctx.fillRect(0, 0, 180, 180)
    if (patch) {
      ctx.fillStyle = patch
      ctx.fillRect(70, 65, 35, 35)
      ctx.fillRect(0, 22, 38, 45)
    }
    return canvas.toDataURL('image/png').split(',')[1]
  }, { background, patch })
  return { name: 'anh-soi.png', mimeType: 'image/png', buffer: Buffer.from(encoded, 'base64') }
}

test('ảnh soi cần xác nhận màu và thấy trọn mai, khoanh vùng cam và từ chối ảnh tối', async ({ api, page }) => {
  mockOperator(api)
  api.get('/api/operators/me/devices/ST-01/station-state', { fresh: false, receivedAt: null, state: null })
  api.get('/api/operators/me/devices/ST-01/wifi', null)
  await signIn(page, 'OperatorMember')
  await page.goto('/operator/devices')
  await page.getByText('Kiểm tra ảnh soi gạch', { exact: true }).click()
  await expect(page.getByText('Đỏ → Vàng → Trắng → Nhấp nháy 3 màu')).toBeVisible()
  const upload = page.getByLabel('Chọn ảnh soi gạch')
  const color = page.getByLabel('Màu đèn khi chụp')
  const analyze = page.getByRole('button', { name: 'Phân tích vùng chọn' })
  const photo = page.locator('.ga-roe-photo svg')
  const markRegion = async () => {
    await expect(photo).toBeVisible()
    const box = (await photo.boundingBox())!
    await photo.click({ position: { x: box.width * .1, y: box.height * .1 } })
    await photo.click({ position: { x: box.width * .9, y: box.height * .9 } })
  }
  await upload.setInputFiles(await makePhoto(page, '#65615a', '#c77b32'))
  await expect(page.getByText('Chưa đủ ảnh để đánh giá')).toBeVisible()
  await color.selectOption('flashing')
  await expect(analyze).toHaveCount(0)
  await color.selectOption('yellow')
  await markRegion()
  await page.getByRole('checkbox', { name: 'Ảnh thấy trọn mai và vùng chọn nằm trong mai.' }).check()
  await analyze.click()
  await expect(photo.locator('.ga-roe-candidate')).toHaveAttribute('x', '70')
  await color.selectOption('white')
  await markRegion()
  await expect(analyze).toBeDisabled()
  await page.getByRole('checkbox', { name: 'Ảnh thấy trọn mai và vùng chọn nằm trong mai.' }).check()
  await analyze.click()
  await expect(page.getByText('Nghi có gạch · Cần QC đối chiếu')).toBeVisible()
  await expect(photo.locator('.ga-roe-candidate')).toHaveAttribute('x', '70')

  await upload.setInputFiles(await makePhoto(page, '#65615a', '#b8a02a'))
  await color.selectOption('yellow')
  await markRegion()
  await page.getByRole('checkbox', { name: 'Ảnh thấy trọn mai và vùng chọn nằm trong mai.' }).check()
  await analyze.click()
  await expect(page.getByText('Chưa thấy dấu hiệu rõ')).toBeVisible()
  await expect(photo.locator('.ga-roe-candidate')).toHaveCount(0)

  await upload.setInputFiles(await makePhoto(page, '#14120f'))
  await expect(color).toHaveValue('')
  await color.selectOption('white')
  await markRegion()
  await page.getByRole('checkbox', { name: 'Ảnh thấy trọn mai và vùng chọn nằm trong mai.' }).check()
  await analyze.click()
  await expect(page.getByText('Chưa đủ ảnh để đánh giá')).toBeVisible()
  await expect(page.getByText(/Vùng chọn quá tối hoặc bị lóa/)).toBeVisible()
  expect(api.writes()).toEqual([])
})
