import type { Locator, Page } from '@playwright/test'
import { expect } from './app'

export async function confirmDeliveryPin(page: Page, dialog: Locator) {
  await page.context().grantPermissions(['geolocation'])
  await page.context().setGeolocation({ latitude: 10.776889, longitude: 106.700897 })
  await dialog.getByRole('button', { name: 'Dùng vị trí hiện tại' }).click()
  await expect(dialog.getByRole('status').filter({ hasText: 'Kiểm tra vị trí' })).toBeVisible()
  await dialog.getByRole('button', { name: 'Ghim tại tâm bản đồ' }).click()
  await expect(dialog.getByText('Đã chọn ghim điểm nhận.')).toBeVisible()
}
