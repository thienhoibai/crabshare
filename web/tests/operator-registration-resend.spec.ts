/* Gửi hồ sơ hộ nuôi khi mạng chập chờn hoặc máy chủ báo lỗi (/register-operator):
   người dùng không bao giờ bị trả về form trống không lời giải thích, và gửi lại không tạo hồ sơ hay tệp trùng. */
import type { OperatorResponse, PartyDocumentResponse } from '../src/shared/api/api.gen'
import { expect, file, photo, PNG, reply, signIn, test, userOf, type Api, type Page } from './support/app'
import { fillFarmBank, mockFarmBank } from './support/farmBank'
import { party } from './support/investor'

const LEGAL_NAME = 'Hộ kinh doanh Viên Nuôi Cua'
const submittedFields = { status: 'Submitted', submittedAt: '2026-12-23T03:00:00Z', canEdit: false, canSubmit: false } as const

/** Máy chủ giả giữ trạng thái như thật: đã tạo hồ sơ thì tạo lần hai báo 409, đã gửi thì khoá. */
function mockServer(api: Api) {
  const customer = userOf('Customer')
  const state = { app: null as OperatorResponse | null, docs: [] as PartyDocumentResponse[] }
  const household = { ...party, partyType: 'Household', registrationNo: null }

  api.get('/api/operators/me', () => state.app ?? reply(404, { status: 404, detail: 'Bạn chưa đăng ký hồ sơ hộ nuôi.' }))
  api.get('/api/me/party', household)
  api.put('/api/me/party', (call) => ({ ...household, ...(call.body as object) }))
  api.get('/api/me/party/documents', () => state.docs)
  mockFarmBank(api)
  api.post('/api/me/party/documents', () => {
    const doc = { documentId: 500 + state.docs.length, docType: 'BusinessRegistration', contentType: 'image/png', note: null, uploadedAt: '2026-12-23T02:59:00Z' }
    state.docs = [...state.docs, doc]
    return doc
  })
  api.get(/^\/api\/me\/party\/documents\/\d+\/file$/, file(PNG, 'image/png'))
  const create = (body: unknown) => {
    state.app = {
      operatorId: 21, legalName: '', taxCode: '', businessRegNo: null, farmAddress: '', status: 'Draft', submittedAt: null,
      memberRole: 'Owner', canEdit: true, canSubmit: true, farmPhotos: [], ...(body as Partial<OperatorResponse>),
    }
    return state.app
  }
  api.post('/api/operators', (call) => state.app
    ? reply(409, { status: 409, code: 'operator.already_member', detail: 'Bạn đã thuộc một hộ nuôi.' })
    : create(call.body))
  api.put('/api/operators/me', (call) => (state.app = { ...state.app!, ...(call.body as Partial<OperatorResponse>) }))
  api.post('/api/operators/me/farm-photos', () => {
    const added = { photoId: (state.app!.farmPhotos?.length ?? 0) + 1, createdAt: '2026-12-23T02:59:30Z' }
    state.app = { ...state.app!, hasFarmPhoto: true, farmPhotos: [...(state.app!.farmPhotos ?? []), added] }
    return added
  })
  api.get(/^\/api\/operators\/me\/farm-photos\/\d+$/, file(PNG, 'image/png'))
  api.post('/api/operators/me/submit', () => (state.app = { ...state.app!, ...submittedFields }))
  api.post('/api/auth/refresh', () => ({
    accessToken: 'refreshed-operator-token',
    expiresAt: '2099-01-01T00:00:00Z',
    user: state.app ? { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 } : customer,
  }))
  return { state, create, customer }
}

/** Mở form đã điền đủ (chữ và ghim lấy từ bản nháp trên máy), chọn tệp rồi mở hộp xác nhận gửi. */
async function openFilledForm(page: Page, customer: ReturnType<typeof userOf>) {
  await page.route('https://tile.openstreetmap.org/**', (route) => route.fulfill({ status: 204 }))
  await signIn(page, customer)
  await page.addInitScript(([key, draft]) => localStorage.setItem(key, draft), [
    `crabshare:operator-reg-draft:${party.partyId}`,
    JSON.stringify({
      partyType: 'Household', legalName: LEGAL_NAME, taxCode: '099000000099', businessRegNo: '61A8000991',
      representative: 'Nguyễn Văn Trại', phone: '0901234567',
      address: { provinceName: 'Tỉnh Cà Mau', wardName: 'Xã Năm Căn', streetLine: 'Ấp Kinh Tắc' },
      farmPin: { latitude: 8.76, longitude: 105 },
    }),
  ])
  await page.goto('/register-operator')
  await expect(page.getByLabel('Tên hộ kinh doanh')).toHaveValue(LEGAL_NAME, { timeout: 20_000 })
  await page.locator('#op-reg-business-cert').setInputFiles(photo('dkhkd.png'))
  await page.locator('#op-reg-farm-photo').setInputFiles(photo('dan-nuoi.png'))
  await expect(page.getByText('Chờ lưu')).toBeVisible()
  await fillFarmBank(page)
  await page.getByRole('button', { name: 'Gửi hồ sơ xét duyệt' }).click()
  const dialog = page.getByRole('dialog', { name: 'Gửi hồ sơ xét duyệt' })
  await expect(dialog).toBeVisible()
  return { dialog, send: dialog.getByRole('button', { name: 'Gửi', exact: true }) }
}

/** Tệp đã chọn chỉ nằm trong bộ nhớ của form, nên còn tệp nghĩa là form chưa bị dựng lại. */
async function expectFormKept(page: Page) {
  await expect(page.getByLabel('Tên hộ kinh doanh')).toHaveValue(LEGAL_NAME)
  await expect(page.getByText('dkhkd.png')).toBeVisible()
  await expect(page.getByText('Chờ lưu')).toBeVisible()
}

test('máy chủ từ chối trước khi tạo hồ sơ: vẫn thấy lý do và không mất tệp đã chọn', { tag: '@smoke' }, async ({ page, api }) => {
  const { customer } = mockServer(api)
  api.put('/api/me/party', () => reply(409, { status: 409, code: 'party.registration_taken', detail: 'Mã số thuế này đã được đăng ký cho một tài khoản khác.' }))
  const { dialog, send } = await openFilledForm(page, customer)
  const loads = api.sent('GET', '/api/operators/me').length

  await send.click()
  await expect.poll(() => api.sent('GET', '/api/operators/me').length).toBeGreaterThan(loads)
  await expect(dialog.getByText('Mã số thuế này đã được đăng ký cho một tài khoản khác.')).toBeVisible()
  await expectFormKept(page)
})

test('mất phản hồi lúc tạo hồ sơ: gửi lại dùng tiếp hồ sơ đã có, không tạo trùng', async ({ page, api }) => {
  const { create, state, customer } = mockServer(api)
  let lost = false
  api.post('/api/operators', (call) => {
    if (state.app) return reply(409, { status: 409, code: 'operator.already_member', detail: 'Bạn đã thuộc một hộ nuôi.' })
    create(call.body)
    lost = true
    return reply(504, {})
  })
  const { dialog, send } = await openFilledForm(page, customer)

  await send.click()
  await expect.poll(() => lost).toBe(true)
  await expect(page.getByText('Bản nháp', { exact: true })).toBeVisible()
  await expect(dialog).toBeVisible()
  await expect(send).toBeEnabled()
  await expectFormKept(page)

  await send.click()
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('mất phản hồi lúc tạo hồ sơ và tải lại cũng lỗi: form còn nguyên, gửi lại ghi tiếp vào hồ sơ đã có', async ({ page, api }) => {
  const { create, state, customer } = mockServer(api)
  api.post('/api/operators', (call) => {
    if (state.app) return reply(409, { status: 409, code: 'operator.already_member', detail: 'Bạn đã thuộc một hộ nuôi.' })
    create(call.body)
    api.get('/api/operators/me', () => reply(503, {}))
    return reply(504, {})
  })
  const { send } = await openFilledForm(page, customer)
  const loads = api.sent('GET', '/api/operators/me').length

  await send.click()
  await expect.poll(() => api.sent('GET', '/api/operators/me').length).toBeGreaterThan(loads)
  await expect(send).toBeEnabled()
  await expectFormKept(page)

  api.get('/api/operators/me', () => state.app)
  await send.click()
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('PUT', '/api/operators/me')).toHaveLength(1)
  expect(api.sent('POST', '/api/me/party/documents')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/farm-photos')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('mạng rớt rồi có lại giữa lúc đang gửi: hộp thoại vẫn báo đang gửi, không hiện lại form trống', async ({ page, api }) => {
  const { create, customer } = mockServer(api)
  let release!: () => void
  const gate = new Promise<void>((resolve) => { release = resolve })
  api.post('/api/operators', async (call) => { await gate; return create(call.body) })
  const { dialog, send } = await openFilledForm(page, customer)

  await send.click()
  await expect.poll(() => api.sent('POST', '/api/operators').length).toBe(1)
  const loads = api.sent('GET', '/api/operators/me').length
  await page.evaluate(() => { window.dispatchEvent(new Event('offline')); window.dispatchEvent(new Event('online')) })
  await expect.poll(() => api.sent('GET', '/api/operators/me').length).toBeGreaterThan(loads)
  await expect(dialog.getByRole('button', { name: 'Đang gửi…' })).toBeDisabled()
  await expectFormKept(page)

  release()
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('mất phản hồi lúc gửi xét duyệt nhưng máy chủ đã nhận: chuyển sang cổng người nuôi, không bắt gửi lại', async ({ page, api }) => {
  const { state, customer } = mockServer(api)
  api.post('/api/operators/me/submit', () => {
    state.app = { ...state.app!, ...submittedFields }
    return reply(504, {})
  })
  const { send } = await openFilledForm(page, customer)

  await send.click()
  await expect(page.getByText('Đã gửi hồ sơ xét duyệt.')).toBeVisible()
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('máy chủ trả lời chậm hơn 20 giây: vẫn chờ tới khi xong, không bỏ cuộc giữa chừng', async ({ page, api }) => {
  const { create, state, customer } = mockServer(api)
  // Rút ngắn mọi hạn chờ 10 lần để test nhanh: 20 giây thành 2 giây, máy chủ trả lời sau 3 giây tương đương 30 giây.
  await page.addInitScript(() => {
    const timeout = Object.getOwnPropertyDescriptor(XMLHttpRequest.prototype, 'timeout')!
    Object.defineProperty(XMLHttpRequest.prototype, 'timeout', { ...timeout, set(ms: number) { timeout.set!.call(this, ms / 10) } })
  })
  const slow = () => new Promise((resolve) => setTimeout(resolve, 3_000))
  api.put('/api/me/party', async (call) => { await slow(); return { ...party, ...(call.body as object) } })
  api.post('/api/operators', async (call) => { await slow(); return create(call.body) })
  api.post('/api/operators/me/submit', async () => { await slow(); return (state.app = { ...state.app!, ...submittedFields }) })
  const { send } = await openFilledForm(page, customer)

  await send.click()
  await expect(page).toHaveURL(/\/operator$/, { timeout: 20_000 })
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})

test('không làm mới được phiên: chưa lưu được tài khoản ngân hàng nên chưa gửi, bấm lại thì gửi tiếp', async ({ page, api }) => {
  const { customer } = mockServer(api)
  let down = true
  const operator = { ...customer, roles: ['Customer', 'OperatorMember'], operatorId: 21 }
  api.post('/api/auth/refresh', () => (down ? reply(503, {}) : { accessToken: 'refreshed-operator-token', expiresAt: '2099-01-01T00:00:00Z', user: operator }))
  const { dialog, send } = await openFilledForm(page, customer)

  await send.click()
  await expect(dialog.getByText(/Chưa làm mới được phiên đăng nhập\. Hồ sơ đã lưu, bấm lại để lưu tiếp\./)).toBeVisible()
  expect(api.sent('PUT', '/api/me/payout-account')).toHaveLength(0)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(0)

  down = false
  await send.click()
  await expect(page).toHaveURL(/\/operator$/)
  expect(api.sent('PUT', '/api/me/payout-account').map((c) => c.auth)).toEqual(['Bearer refreshed-operator-token'])
  expect(api.sent('POST', '/api/operators')).toHaveLength(1)
  expect(api.sent('POST', '/api/operators/me/submit')).toHaveLength(1)
})
