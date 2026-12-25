/* Cua còn lại chia cho nhà đầu tư (shared/distribution/DistributionPanel.tsx) ở ba cổng:
   nhà đầu tư chọn cách nhận, trả thêm, bấm Đã nhận hoặc báo Chưa nhận; trại giao kèm ảnh hoặc ghi không ai nhận; Admin xác nhận phần bị báo chưa nhận. */
import type { DistributionResponse, PartySiteResponse } from '../src/shared/api/api.gen'
import { PNG, expect, file, photo, signIn, test, vnd } from './support/app'
import { fundingDetail, mockAdmin } from './support/admin'
import { RUN, lot, mockInvestor } from './support/investor'
import { CODE, batchOf, mockOperator, noDevReload } from './support/operator'

const NO = 'DH-CHIA-01'
const hours = (n: number) => new Date(Date.now() + n * 3_600_000).toISOString()
const share = (extra: Partial<DistributionResponse> = {}, plan: Partial<DistributionResponse['plan']> = {}): DistributionResponse => ({
  orderNo: NO, batchCode: RUN, batchTitle: 'Lô thử', investorId: 101, investorName: 'Lê Minh Khôi', status: 'Confirmed', crabs: 2, kg: 0.8, value: 320_000, targetValue: 200_000,
  plan: { splitAt: hours(-3), proposeBy: hours(45), method: 'Pickup', ...plan },
  canPropose: false, canReschedule: false, canHandOver: false, canReportMissed: false, canConfirmReceived: false, canReportNotReceived: false, canChooseMethod: false,
  items: [{ crabCode: 'CU01', size: 'L', grade: 'G1', weightG: 400, pricePerKg: 400_000, value: 160_000 }, { crabCode: 'CU02', size: 'L', grade: 'G1', weightG: 400, pricePerKg: 400_000, value: 160_000 }],
  topUp: null, recipientName: 'Lê Minh Khôi', recipientPhone: '0909000111', address: 'Trại Năm Căn, Cà Mau', siteId: null, distanceKm: null,
  ...extra,
})
const site: PartySiteResponse = {
  siteId: 31, siteCode: 'DC-1', siteType: 'DeliveryAddress', name: 'Nhà riêng', addressLine: 'Số 1', province: 'Cà Mau', latitude: 9.1, longitude: 105.1,
  contactName: 'Khôi', contactPhone: '0909000111', isDefault: true, status: 'Active', fullAddress: 'Số 1, Cà Mau', deliveryPinConfirmed: true,
}

test.describe('Nhà đầu tư', () => {
  test.beforeEach(async ({ page, api }) => {
    mockInvestor(api)
    await signIn(page, 'Investor')
  })

  test('chọn giao tận nơi bằng địa chỉ đã ghim, hoặc nhờ người khác lấy', async ({ page, api }) => {
    let mine = share({ canChooseMethod: true })
    api.get('/api/me/distributions', () => [mine])
    api.get('/api/me/sites', [site, { ...site, siteId: 32, name: 'Chưa ghim', deliveryPinConfirmed: false }])
    api.post(`/api/distributions/${NO}/method`, (call) => {
      const body = call.body as { method: string }
      return (mine = share({ canChooseMethod: true, address: site.fullAddress, distanceKm: 12.5 }, { method: body.method }))
    })
    await page.goto(lot(RUN, 'overview'))
    await expect(page.getByText('Lấy tại trại: Trại Năm Căn, Cà Mau')).toBeVisible()

    await page.getByRole('button', { name: 'Đổi cách nhận' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Cách nhận').selectOption('Delivery')
    await expect(dialog.getByRole('button', { name: 'Lưu cách nhận' })).toBeDisabled()
    await expect(dialog.getByRole('option', { name: /Chưa ghim/ })).toHaveCount(0)
    await dialog.getByLabel('Địa chỉ nhận').selectOption('31')
    await dialog.getByRole('button', { name: 'Lưu cách nhận' }).click()
    await expect(page.getByText('Số 1, Cà Mau (12,5 km)')).toBeVisible()
    expect(api.sent('POST', `/api/distributions/${NO}/method`)[0].body).toEqual({ method: 'Delivery', siteId: 31, recipientName: null, recipientPhone: null })

    await page.getByRole('button', { name: 'Đổi cách nhận' }).click()
    await dialog.getByLabel('Cách nhận').selectOption('Authorized')
    await dialog.getByLabel('Tên người lấy thay').fill('Anh Ba')
    await dialog.getByLabel('Số điện thoại người lấy thay').fill('0911222333')
    await dialog.getByRole('button', { name: 'Lưu cách nhận' }).click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `/api/distributions/${NO}/method`)[1].body).toEqual({ method: 'Authorized', siteId: null, recipientName: 'Anh Ba', recipientPhone: '0911222333' })
  })

  test('trả thêm: mã hết hạn thì lấy mã mới, tiền về thì báo đã trả', async ({ page, api }) => {
    const topUp = { paymentRequestId: 901, amount: 120_000, status: 'Expired', referenceCode: 'CT901' }
    let mine = share({ topUp })
    let paid = false
    api.get('/api/me/distributions', () => [paid ? share({ topUp: { ...topUp, paymentRequestId: 902, status: 'Paid' } }) : mine])
    api.get('/api/payments/methods', { vnPay: false })
    api.get('/api/payment-requests/902', () => ({
      paymentRequestId: 902, purpose: 'DistributionTopUp', status: paid ? 'Paid' : 'Pending', batchCode: RUN, referenceCode: 'CT902', amount: 120_000, qrContent: 'QR902',
      expiresAt: hours(20), providerName: 'Ngân hàng', accountNo: '001122', wrongAmountReceived: null,
    }))
    api.post(`/api/distributions/${NO}/top-up`, () => (mine = share({ topUp: { ...topUp, paymentRequestId: 902, status: 'Pending', referenceCode: 'CT902' } })))
    await page.goto(lot(RUN, 'overview'))
    await expect(page.getByText(`Trả thêm ${vnd(120_000)} trước khi nhận cua`)).toBeVisible()
    await page.getByRole('button', { name: 'Lấy mã mới' }).click()
    await expect(page.getByRole('paragraph').filter({ hasText: 'CT902' })).toBeVisible()
    paid = true
    await expect(page.getByText(`Bạn đã trả thêm ${vnd(120_000)}`)).toBeVisible({ timeout: 10_000 })
  })

  test('trại đã giao: xem ảnh, báo chưa nhận cần lý do, hoặc bấm Đã nhận', async ({ page, api }) => {
    const handed = { handoverAt: hours(-1), proposedAt: hours(-5), handedAt: hours(-1), handoverPhotoUri: 'x', receiveBy: hours(23) }
    let mine = share({ status: 'Delivered', canConfirmReceived: true, canReportNotReceived: true }, handed)
    api.get('/api/me/distributions', () => [mine])
    api.get(`/api/distributions/${NO}/photos/handover`, file(PNG, 'image/png'))
    api.post(`/api/distributions/${NO}/received`, () => (mine = share({ status: 'Completed' }, { ...handed, receivedAt: hours(0) })))
    await page.goto(lot(RUN, 'overview'))
    await page.getByText('Ảnh tại điểm giao').click()
    await expect(page.getByRole('img', { name: /Ảnh lúc giao/ })).toBeVisible()

    await page.getByRole('button', { name: 'Chưa nhận' }).click()
    const dialog = page.getByRole('dialog')
    await expect(dialog.getByRole('button', { name: 'Gửi báo cáo' })).toBeDisabled()
    await dialog.getByRole('button', { name: 'Đóng' }).last().click()

    await page.getByRole('button', { name: 'Đã nhận', exact: true }).click()
    await expect(page.getByText(/^Đã nhận \d/)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Chưa nhận' })).toHaveCount(0)
  })
})

test.describe('Trại', () => {
  test.beforeEach(async ({ page, api }) => {
    mockOperator(api)
    await noDevReload(page)
    await signIn(page, 'OperatorMember')
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling' }))
  })

  test('ghi đã giao phải có ảnh; tới nơi không ai nhận thì chụp ảnh và hẹn lại', async ({ page, api }) => {
    const ready = { handoverAt: hours(-1), proposedAt: hours(-20) }
    let row = share({ canHandOver: true, canReportMissed: true }, ready)
    api.get(/^\/api\/distributions\/DH-CHIA-01\/photos\//, file(PNG, 'image/png'))
    api.get(`/api/batches/${CODE}/distributions`, () => [row])
    api.post(`/api/distributions/${NO}/missed`, () => (row = share({ canHandOver: true }, { ...ready, misses: [{ at: hours(0), scheduledAt: hours(-1), photoUri: 'x', photoSha256: 'y' }] })))
    api.post(`/api/distributions/${NO}/hand-over`, () => (row = share({ status: 'Delivered' }, { ...ready, handedAt: hours(0), handoverPhotoUri: 'x', receiveBy: hours(24) })))
    await page.goto(`/operator/batches/${CODE}/deliveries`)
    const dialog = page.getByRole('dialog')

    await page.getByRole('button', { name: 'Không ai nhận' }).click()
    await expect(dialog.getByRole('button', { name: 'Không ai nhận cua' })).toBeDisabled()
    await dialog.locator('input[type=file]').setInputFiles(photo())
    await dialog.getByRole('button', { name: 'Không ai nhận cua' }).click()
    await expect(dialog).toHaveCount(0)
    expect(api.sent('POST', `/api/distributions/${NO}/missed`)[0].multipart).toBe(true)

    await page.getByRole('button', { name: 'Đã giao', exact: true }).click()
    await expect(dialog.getByRole('button', { name: 'Ghi đã giao cua' })).toBeDisabled()
    await dialog.locator('input[type=file]').setInputFiles(photo())
    await dialog.getByRole('button', { name: 'Ghi đã giao cua' }).click()
    await expect(page.getByText(/Trại đã giao, chờ xác nhận/)).toBeVisible()
    expect(api.sent('POST', `/api/distributions/${NO}/hand-over`)[0].body).toEqual({ photo: 'file:anh.png' })
  })

  test('nhà đầu tư chưa trả thêm thì chưa có nút giao', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/distributions`, [share({ topUp: { paymentRequestId: 9, amount: 120_000, status: 'Pending', referenceCode: 'CT9' } }, { handoverAt: hours(1), proposedAt: hours(-1) })])
    await page.goto(`/operator/batches/${CODE}/deliveries`)
    await expect(page.getByText(`Chờ nhà đầu tư trả thêm ${vnd(120_000)} rồi mới giao`)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Đã giao', exact: true })).toHaveCount(0)
  })
})

test('Admin xác nhận phần cua bị báo chưa nhận sau khi xem ghi chú', async ({ page, api }) => {
  mockAdmin(api)
  await signIn(page, 'PlatformAdmin')
  const code = fundingDetail.batch.batchCode
  const disputed = { handedAt: hours(-3), handoverPhotoUri: 'x', notReceivedAt: hours(-1), notReceivedNote: 'Không thấy ai tới' }
  let row = share({ status: 'Delivered' }, disputed)
  api.get(`/api/admin/batches/${code}`, { ...fundingDetail, batch: { ...fundingDetail.batch, status: 'Selling', batchMode: 'T' } })
  api.get(`/api/batches/${code}/direct-sales`, [])
  api.get(`/api/distributions/${NO}/photos/handover`, file(PNG, 'image/png'))
  api.get('/api/admin/surplus-cases', [])
  api.get(`/api/batches/${code}/distributions`, () => [row])
  api.post(`/api/admin/distributions/${NO}/confirm-received`, () => (row = share({ status: 'Completed' }, { ...disputed, receivedAt: hours(0) })))
  await page.goto(`/admin/batches/${code}?tab=ops`)
  await expect(page.getByText('Nhà đầu tư ghi: Không thấy ai tới')).toBeVisible()
  await page.getByRole('button', { name: 'Xác nhận đã nhận' }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Xác nhận đã nhận' }).click()
  await expect(page.getByText(/^Đã nhận \d/)).toBeVisible()
})

test.describe('Trại đền cua không giao được', () => {
  const owed = { paymentRequestId: 950, amount: 320_000, status: 'Expired', referenceCode: 'CT950' }
  const upheld = { handedAt: hours(-5), handoverPhotoUri: 'x', notReceivedAt: hours(-3), notReceivedNote: 'Không thấy ai tới', upheldAt: hours(-1), compensation: 320_000 }

  test.beforeEach(({ api }) => {
    api.get(/^\/api\/distributions\/DH-CHIA-01\/photos\//, file(PNG, 'image/png'))
  })

  test('Admin kết luận nhà đầu tư chưa nhận thì trại phải đền', async ({ page, api }) => {
    mockAdmin(api)
    await signIn(page, 'PlatformAdmin')
    const code = fundingDetail.batch.batchCode
    const disputed = { handedAt: hours(-3), handoverPhotoUri: 'x', notReceivedAt: hours(-1), notReceivedNote: 'Không thấy ai tới' }
    let row = share({ status: 'Delivered' }, disputed)
    api.get(`/api/admin/batches/${code}`, { ...fundingDetail, batch: { ...fundingDetail.batch, status: 'Selling', batchMode: 'T' } })
    api.get(`/api/batches/${code}/direct-sales`, [])
    api.get('/api/admin/surplus-cases', [])
    api.get(`/api/batches/${code}/distributions`, () => [row])
    api.post(`/api/admin/distributions/${NO}/uphold-not-received`, () => (row = share({ status: 'Delivered' }, upheld)))
    await page.goto(`/admin/batches/${code}?tab=ops`)
    await page.getByRole('button', { name: 'Trại phải đền' }).click()
    await page.getByRole('dialog').getByRole('button', { name: 'Yêu cầu trại đền' }).click()
    await expect(page.getByText(`Chưa nhận được, chờ trại đền ${vnd(320_000)}`)).toBeVisible()
    await expect(page.getByRole('button', { name: 'Trại phải đền' })).toHaveCount(0)
  })

  test('trại thấy khoản phải đền, mã hết hạn thì lấy mã mới', async ({ page, api }) => {
    mockOperator(api)
    await noDevReload(page)
    await signIn(page, 'OperatorMember')
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'Selling' }))
    let row = share({ status: 'Delivered', compensation: owed }, upheld)
    api.get(`/api/batches/${CODE}/distributions`, () => [row])
    api.get('/api/payments/methods', { vnPay: false })
    api.get('/api/payment-requests/951', {
      paymentRequestId: 951, purpose: 'Compensation', status: 'Pending', batchCode: RUN, referenceCode: 'CT951', amount: 320_000, qrContent: 'QR951',
      expiresAt: hours(20), providerName: 'Ngân hàng', accountNo: '001122', wrongAmountReceived: null,
    })
    api.post(`/api/distributions/${NO}/compensation`, () => (row = share({ status: 'Delivered', compensation: { ...owed, paymentRequestId: 951, status: 'Pending', referenceCode: 'CT951' } }, upheld)))
    await page.goto(`/operator/batches/${CODE}/deliveries`)
    await expect(page.getByText(/không nhận được cua\. Trại chuyển đền/)).toBeVisible()
    await page.getByRole('button', { name: 'Lấy mã mới' }).click()
    await expect(page.getByRole('paragraph').filter({ hasText: 'CT951' })).toBeVisible()
    expect(api.sent('POST', `/api/distributions/${NO}/compensation`)).toHaveLength(1)
  })

  test('nhà đầu tư thấy trại đã đền', async ({ page, api }) => {
    mockInvestor(api)
    await signIn(page, 'Investor')
    api.get('/api/me/distributions', [share({ status: 'Completed' }, upheld)])
    await page.goto(lot(RUN, 'overview'))
    await expect(page.getByText(`Trại đã đền ${vnd(320_000)} cho phần cua bạn không nhận được.`)).toBeVisible()
  })
})
