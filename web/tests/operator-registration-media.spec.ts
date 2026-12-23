/* Hồ sơ hộ nuôi (/register-operator):
   - Một form chung: loại hình tự nhận từ mã số thuế (12 số là hộ kinh doanh, 10 số là doanh nghiệp).
   - Ảnh mẫu và ảnh vừa chọn hiện trọn khung, bấm xem lớn được.
   - Ảnh chụp được thu nhỏ trước khi gửi và tải lên song song để không phải chờ lâu. */
import type { Locator } from '@playwright/test'
import type { OperatorResponse } from '../src/shared/api/api.gen'
import { expect, file, PNG, reply, signIn, test, userOf, type Api, type Page } from './support/app'
import { mockFarmBank } from './support/farmBank'
import { party } from './support/investor'

const draft: OperatorResponse = {
  operatorId: 21,
  legalName: 'Hộ kinh doanh Trại Cua Năm Căn Mới',
  taxCode: '096182000103',
  businessRegNo: '61A8000214',
  farmAddress: 'Ấp Kinh Tắc, Xã Năm Căn, Tỉnh Cà Mau',
  farmLatitude: 8.758123,
  farmLongitude: 104.996456,
  status: 'Draft',
  submittedAt: null,
  memberRole: 'Owner',
  canEdit: true,
  canSubmit: true,
}

const household = {
  ...party, partyType: 'Household', legalName: draft.legalName, registrationNo: draft.taxCode,
  representative: 'Nguyễn Văn Trại', phone: '0901234567',
}

/** Hồ sơ nháp đã đủ thông tin, chỉ còn thiếu tệp. */
async function openDraft(page: Page, api: Api) {
  let app: OperatorResponse = draft
  let currentParty = { ...household }
  api.get('/api/operators/me', () => app)
  api.put('/api/operators/me', (call) => (app = { ...app, ...(call.body as Partial<OperatorResponse>) }))
  api.get('/api/me/party', () => currentParty)
  api.put('/api/me/party', (call) => (currentParty = { ...currentParty, ...(call.body as Partial<typeof household>) }))
  api.get('/api/me/party/documents', [])
  mockFarmBank(api, draft.legalName)
  api.get('/api/me/sites', [])
  api.get('/api/me/related-parties', [])
  api.post('/api/me/party/documents', { documentId: 9, docType: 'BusinessRegistration', contentType: 'image/jpeg', note: null, uploadedAt: '2026-12-20T06:00:00Z' })
  api.get(/^\/api\/me\/party\/documents\/\d+\/file$/, file(PNG, 'image/png'))
  api.get(/^\/api\/operators\/me\/farm-photos\/\d+$/, file(PNG, 'image/png'))
  api.post('/api/operators/me/farm-photos', { photoId: 1, createdAt: '2026-12-20T06:00:00Z' })
  api.post('/api/operators/me/submit', () => (app = { ...app, status: 'Submitted', canEdit: false, canSubmit: false }))
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await signIn(page, { ...userOf('OperatorMember'), operatorId: 21 })
  await page.goto('/operator/register')
  await expect(page.getByLabel('Tên hộ kinh doanh')).toBeVisible({ timeout: 20_000 })
}

/** Ảnh JPEG nhiều chi tiết như ảnh chụp điện thoại (nhiễu hạt nên nén kém). */
async function photoFile(page: Page, name: string, width: number, height: number) {
  const base64 = await page.evaluate(async ([w, h]) => {
    const canvas = document.createElement('canvas')
    canvas.width = w
    canvas.height = h
    const ctx = canvas.getContext('2d')!
    const tile = ctx.createImageData(256, 256)
    for (let i = 0; i < tile.data.length; i += 4) {
      const v = (i * 7919) % 97
      tile.data[i] = 90 + v
      tile.data[i + 1] = 120 + ((v * 3) % 80)
      tile.data[i + 2] = 70 + ((v * 5) % 60)
      tile.data[i + 3] = 255
    }
    for (let y = 0; y < h; y += 256) for (let x = 0; x < w; x += 256) ctx.putImageData(tile, x, y)
    const blob = await new Promise<Blob>((resolve) => canvas.toBlob((b) => resolve(b!), 'image/jpeg', 0.95))
    const url = await new Promise<string>((resolve) => {
      const reader = new FileReader()
      reader.onload = () => resolve(reader.result as string)
      reader.readAsDataURL(blob)
    })
    return url.split(',')[1]
  }, [width, height] as const)
  return { name, mimeType: 'image/jpeg', buffer: Buffer.from(base64, 'base64') }
}

/** Ảnh hiện trọn: không bị object-fit cắt và không tràn khỏi khung chứa. */
async function expectWholeImage(image: Locator) {
  await expect(image).toBeVisible()
  await expect.poll(() => image.evaluate((img: HTMLImageElement) => img.naturalWidth)).toBeGreaterThan(0)
  const shown = await image.evaluate((img: HTMLImageElement) => {
    const box = img.getBoundingClientRect()
    const frame = img.parentElement!.getBoundingClientRect()
    const sameRatio = Math.abs(box.width / box.height - img.naturalWidth / img.naturalHeight) < 0.03
    return {
      notCropped: sameRatio || ['contain', 'scale-down'].includes(getComputedStyle(img).objectFit),
      insideFrame: box.top >= frame.top - 1 && box.bottom <= frame.bottom + 1 && box.left >= frame.left - 1 && box.right <= frame.right + 1,
    }
  })
  expect(shown).toEqual({ notCropped: true, insideFrame: true })
}

test('không còn ô chọn loại hình: mã số thuế 12 số là hộ kinh doanh, 10 số là doanh nghiệp', async ({ page, api }) => {
  await openDraft(page, api)
  await expect(page.getByRole('radio')).toHaveCount(0)

  const tax = page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ')
  const reg = page.getByLabel('Số giấy chứng nhận đăng ký kinh doanh')
  await expect(page.getByText('Loại hình: Hộ kinh doanh')).toBeVisible()
  await expect(reg).toHaveValue('61A8000214')

  await page.getByLabel('Tên hộ kinh doanh').fill('Công ty TNHH Thủy sản Năm Căn')
  await tax.fill('2008889991')
  await tax.blur()
  await expect(page.getByText('Loại hình: Doanh nghiệp')).toBeVisible()
  await expect(reg).toHaveValue('2008889991')
  await expect(reg).not.toBeEditable()

  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect.poll(() => api.sent('PUT', '/api/me/party')[0]?.body).toMatchObject({ partyType: 'Company', registrationNo: '2008889991' })
  await expect.poll(() => api.sent('PUT', '/api/operators/me')[0]?.body).toMatchObject({ partyType: 'Company', taxCode: '2008889991', businessRegNo: '2008889991' })
})

test('hộ kinh doanh nhập nhầm mã số thuế 10 số cũ thì được nhắc dùng CCCD, không bị lưu thành doanh nghiệp', async ({ page, api }) => {
  await openDraft(page, api)
  const tax = page.getByLabel('Mã số thuế hoặc số CCCD chủ hộ')
  await tax.fill('2008889991')
  await page.getByRole('button', { name: 'Lưu nháp' }).click()
  await expect(page.getByText('Hộ kinh doanh dùng 12 số CCCD của chủ hộ, không dùng mã số thuế 10 số cũ.')).toBeVisible()
  expect(api.writes()).toEqual([])
})

test('ảnh mẫu giấy chứng nhận hiện trọn tờ, chỉ một mẫu và xem lớn được', async ({ page, api }) => {
  await openDraft(page, api)
  const guide = page.getByRole('complementary', { name: 'Hướng dẫn giấy tờ pháp lý hộ nuôi' })
  await expect(guide.getByRole('img')).toHaveCount(1)
  await expectWholeImage(guide.getByRole('img'))
  await guide.getByRole('button', { name: /^Xem lớn/ }).click()
  await expectWholeImage(page.getByRole('dialog').getByRole('img'))
})

test('các ô nhập và ba khung giấy tờ thẳng hàng theo cùng một lưới, trang chỉ có một tiêu đề', async ({ page, api }) => {
  await page.setViewportSize({ width: 1520, height: 1000 })
  await openDraft(page, api)
  await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1)

  // Đo mọi ô trong cùng một lượt: bản đồ tải xong giữa hai lần đo sẽ đẩy các khung bên dưới xuống.
  const measure = () => page.evaluate(() => {
    const box = (element: Element) => {
      const { left, right, top, height } = element.getBoundingClientRect()
      return { left: Math.round(left), right: Math.round(right), top: Math.round(top), height: Math.round(height) }
    }
    const field = (label: string) => box([...document.querySelectorAll<HTMLLabelElement>('.op-reg label')]
      .find((item) => item.textContent?.startsWith(label))!.control!)
    const zone = (id: string) => box(document.getElementById(id)!.closest('.op-upload')!)
    return {
      cards: [box(document.querySelector('.op-doc-guide__card')!), zone('op-reg-business-cert'), zone('op-reg-farm-photo')],
      name: field('Tên hộ kinh doanh'),
      row: [field('Số giấy chứng nhận'), field('Chủ hộ'), field('Số điện thoại')],
    }
  })
  const { cards, name, row } = await measure()
  expect(new Set(cards.map((card) => card.top)).size).toBe(1)
  expect(new Set(cards.map((card) => card.height)).size).toBe(1)
  expect(cards.map((card) => [card.left, card.right])).toEqual(row.map((input) => [input.left, input.right]))
  expect([name.left, name.right]).toEqual([row[0].left, row[1].right])
})

test('ảnh giấy chứng nhận và ảnh dàn nuôi vừa chọn hiện trọn ảnh, bỏ chọn được', async ({ page, api }) => {
  await openDraft(page, api)
  await page.locator('#op-reg-business-cert').setInputFiles(await photoFile(page, 'giay-dkkd.jpg', 900, 1200))
  const cert = page.getByRole('img', { name: 'Giấy chứng nhận đã chọn' })
  await expectWholeImage(cert)
  await expect(page.getByText('giay-dkkd.jpg')).toBeVisible()

  await page.locator('#op-reg-farm-photo').setInputFiles([
    await photoFile(page, 'doc.jpg', 600, 1200),
    await photoFile(page, 'ngang.jpg', 1200, 600),
  ])
  await expectWholeImage(page.getByRole('img', { name: 'Ảnh cơ sở nuôi chờ lưu 1' }))
  await expectWholeImage(page.getByRole('img', { name: 'Ảnh cơ sở nuôi chờ lưu 2' }))
  await expect(page.getByText('Ảnh dàn nuôi và hộp có số (2/5)')).toBeVisible()

  await page.getByRole('button', { name: 'Bỏ giấy chứng nhận đã chọn' }).click()
  await expect(cert).toHaveCount(0)
  await page.getByRole('button', { name: 'Bỏ ảnh doc.jpg' }).click()
  await expect(page.getByText('Ảnh dàn nuôi và hộp có số (1/5)')).toBeVisible()
})

test('gửi hồ sơ: ảnh lớn được thu nhỏ trước khi gửi và tải lên song song', async ({ page, api }) => {
  test.slow()
  await openDraft(page, api)
  let open = 0
  let peak = 0
  api.post('/api/operators/me/farm-photos', async () => {
    open += 1
    peak = Math.max(peak, open)
    await new Promise((resolve) => setTimeout(resolve, 600))
    open -= 1
    return { photoId: 1, createdAt: '2026-12-20T06:00:00Z' }
  })
  const sizes: number[] = []
  page.on('request', (request) => {
    if (request.method() === 'POST' && /farm-photos|documents/.test(request.url())) sizes.push(request.postDataBuffer()?.length ?? 0)
  })

  const original = await photoFile(page, 'trai.jpg', 4000, 3000)
  expect(original.buffer.length).toBeGreaterThan(2_500_000)
  await page.locator('#op-reg-business-cert').setInputFiles({ ...original, name: 'giay.jpg' })
  await page.locator('#op-reg-farm-photo').setInputFiles([1, 2, 3].map((n) => ({ ...original, name: `trai-${n}.jpg` })))
  // Thu nhỏ bốn ảnh 12 MP mất khoảng một giây, lâu hơn nhiều khi máy chạy test đang quá tải.
  await expect(page.getByText('Ảnh dàn nuôi và hộp có số (3/5)')).toBeVisible({ timeout: 30_000 })

  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await dialog.getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect(dialog.getByText(/Đang tải tệp lên \(\d\/4\)/)).toBeVisible()
  await expect.poll(() => api.sent('POST', '/api/operators/me/submit'), { timeout: 20_000 }).toHaveLength(1)

  expect(peak).toBeGreaterThan(1)
  expect(sizes).toHaveLength(4)
  expect(Math.max(...sizes)).toBeLessThan(original.buffer.length / 2)
  // Chỉ nộp sau khi mọi tệp đã lên.
  expect(api.writes().at(-1)).toBe('POST /api/operators/me/submit')
})

test('nút Lưu nháp luôn thấy ở đáy màn hình, máy chủ báo lỗi thì trang cuộn tới khung lỗi', async ({ page, api }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.setViewportSize({ width: 1366, height: 768 })
  await openDraft(page, api)
  api.put('/api/me/party', () => reply(503, { status: 503, detail: 'Máy chủ đang bận.' }))
  const save = page.getByRole('button', { name: 'Lưu nháp' })
  await expect(save).toBeInViewport({ ratio: 1 })

  await page.getByLabel('Tên hộ kinh doanh').fill('Hộ kinh doanh Trại Cua Đất Mũi')
  await save.click()
  const alert = page.getByRole('alert').filter({ hasText: 'Máy chủ đang bận.' })
  await expect(alert).toBeInViewport({ ratio: 1 })
  const alertBox = (await alert.boundingBox())!
  const saveBox = (await save.boundingBox())!
  expect(alertBox.y + alertBox.height).toBeLessThanOrEqual(saveBox.y)
})

test('một ảnh tải lỗi: ảnh khác vẫn lên, gửi lại chỉ tải đúng ảnh lỗi', async ({ page, api }) => {
  await openDraft(page, api)
  let failed = false
  api.post('/api/operators/me/farm-photos', (call) => {
    if (!failed && JSON.stringify(call.body).includes('hai.png')) {
      failed = true
      return reply(503, { status: 503, detail: 'Kho ảnh chưa phản hồi.' })
    }
    return { photoId: 1, createdAt: '2026-12-20T06:00:00Z' }
  })
  await page.locator('#op-reg-business-cert').setInputFiles({ name: 'giay.png', mimeType: 'image/png', buffer: PNG })
  await page.locator('#op-reg-farm-photo').setInputFiles(['mot.png', 'hai.png', 'ba.png'].map((name) => ({ name, mimeType: 'image/png', buffer: PNG })))
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await dialog.getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect(dialog.getByText('Ảnh dàn nuôi "hai.png": Kho ảnh chưa phản hồi.')).toBeVisible()
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(3)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(0)

  await dialog.getByRole('button', { name: 'Gửi', exact: true }).click()
  await expect.poll(() => api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(4)
})

test('đã thay giấy chứng nhận thì hiện tờ mới nhất, không hiện tờ cũ', async ({ page, api }) => {
  await openDraft(page, api)
  api.get('/api/me/party/documents', [
    { documentId: 7, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-01T06:00:00Z' },
    { documentId: 9, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-20T06:00:00Z' },
  ])
  await page.reload()
  await expect(page.getByText('Đã tải lên', { exact: true })).toBeVisible({ timeout: 20_000 })
  await expect.poll(() => api.sent('GET', '/api/me/party/documents/9/file').length).toBeGreaterThan(0)
  expect(api.sent('GET', '/api/me/party/documents/7/file')).toHaveLength(0)
})

test('máy xử lý ảnh chậm: ảnh hiện dần từng tấm, ô tải báo đang xử lý và chưa cho gửi', async ({ page, api }) => {
  await openDraft(page, api)
  // Giữ lại lượt giải mã thứ hai để dừng đúng lúc mới xong một ảnh.
  await page.evaluate(() => {
    const scope = window as unknown as { releaseSecond: () => void }
    const gate = new Promise<void>((resolve) => { scope.releaseSecond = resolve })
    const original = window.createImageBitmap.bind(window) as (file: Blob, options?: ImageBitmapOptions) => Promise<ImageBitmap>
    let turn = 0
    window.createImageBitmap = (async (file: Blob, options?: ImageBitmapOptions) => {
      turn += 1
      if (turn === 2) await gate
      return original(file, options)
    }) as typeof window.createImageBitmap
  })
  const big = await photoFile(page, 'mot.jpg', 1600, 1200)
  expect(big.buffer.length).toBeGreaterThan(400 * 1024)
  await page.locator('#op-reg-farm-photo').setInputFiles([big, { ...big, name: 'hai.jpg' }])

  await expect(page.getByText('Ảnh dàn nuôi và hộp có số (1/5)')).toBeVisible()
  await expect(page.locator('label', { has: page.locator('#op-reg-farm-photo') })).toContainText('Đang xử lý ảnh…')
  await expect(page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' })).toBeDisabled()

  await page.evaluate(() => (window as unknown as { releaseSecond: () => void }).releaseSecond())
  await expect(page.getByText('Ảnh dàn nuôi và hộp có số (2/5)')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' })).toBeEnabled()
})
