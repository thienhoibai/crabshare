/* Quản trị tài khoản: danh sách người dùng và hàng kiểm tra eKYC (/admin/users, hai tab), hồ sơ một tài khoản (/admin/users/:id)
   với khoá, mở khoá, duyệt ngoại lệ xác minh danh tính; tìm và gỡ số CCCD bị tranh chấp. */
import type { AdminAccountDecisionRequest, AdminIdNumberRequest, AdminKycResponse, AdminUserDetailResponse, ApproveKycExceptionRequest } from '../src/shared/api/api.gen'
import { expect, reply, signIn, test, type Api } from './support/app'
import { bankKyc, expectTurnedAway, fact, failedKyc, investorUser, mockAdmin, operatorUser, shownDateTime, userDetail } from './support/admin'

const USERS = '/api/admin/users'
const USER = `${USERS}/${investorUser.userId}`
const KYC = '/api/admin/kyc-checks'
const EXCEPTION = `${KYC}/${failedKyc.id}/approve-exception`
const FIND = '/api/admin/investors/find-by-id-number'
const RELEASE = `/api/admin/investors/${investorUser.userId}/release-id-number`
const ID_NUMBER = '001099001234'

/** Hồ sơ tài khoản có trạng thái: GET trả bản hiện tại, test đổi nó khi máy chủ nhận quyết định. */
function serveUser(api: Api) {
  const state: { current: AdminUserDetailResponse } = { current: userDetail }
  api.get(USER, () => state.current)
  return state
}

test.describe('Quản trị', () => {
  test.beforeEach(async ({ page, api }) => {
    mockAdmin(api)
    await signIn(page, 'PlatformAdmin')
  })

  test('danh sách người dùng đọc từ API; lọc vai trò, trạng thái, tìm và sang trang đều gửi lên máy chủ', async ({ page, api }) => {
    api.get(USERS, ({ query }) => ({ items: [investorUser], page: Number(query.page), pageSize: 20, total: 45 }))
    const last = () => api.sent('GET', USERS).at(-1)!.query
    await page.goto('/admin/users')
    await expect(page.getByRole('heading', { name: 'Người dùng và eKYC', level: 1 })).toBeVisible()
    await expect(page.getByRole('tab', { name: 'Người dùng' })).toHaveAttribute('aria-selected', 'true')

    const row = page.getByRole('row').filter({ hasText: investorUser.email })
    await expect(row).toContainText(investorUser.fullName)
    await expect(row).toContainText(`${investorUser.email} · ${investorUser.phone}`)
    await expect(row.getByText('Nhà đầu tư')).toBeVisible()
    await expect(row.getByText('Khách hàng')).toBeVisible()
    await expect(row.getByText('Đang hoạt động')).toBeVisible()
    await expect(row.getByText('Bị từ chối')).toBeVisible()
    expect(last()).toEqual({ page: '1', pageSize: '20' })

    await page.getByLabel('Vai trò').selectOption({ label: 'Nhà đầu tư' })
    await page.getByLabel('Trạng thái tài khoản').selectOption({ label: 'Đang hoạt động' })
    await page.getByLabel('Tìm người dùng').fill('  Nguyễn An ')
    await page.getByRole('button', { name: 'Tìm' }).click()
    await expect(page).toHaveURL(/q=Nguy/)
    await expect.poll(last).toEqual({ role: 'Investor', status: 'Active', q: 'Nguyễn An', page: '1', pageSize: '20' })

    await expect(page.getByText('Trang 1 / 3 · 45 dòng')).toBeVisible()
    await page.getByRole('button', { name: 'Trang sau' }).click()
    await expect(page).toHaveURL(/page=2/)
    await expect(page.getByText('Trang 2 / 3 · 45 dòng')).toBeVisible()
    expect(last()).toEqual({ role: 'Investor', status: 'Active', q: 'Nguyễn An', page: '2', pageSize: '20' })

    // Bấm một dòng thì mở hồ sơ tài khoản.
    await row.click()
    await expect(page).toHaveURL(new RegExp(`/admin/users/${investorUser.userId}$`))
    await expect(page.getByRole('heading', { name: investorUser.fullName, level: 1 })).toBeVisible()
    expect(api.writes()).toEqual([])
  })

  test('gõ Enter trong ô tìm cũng tìm; không khớp ai thì báo trống', async ({ page, api }) => {
    await page.goto('/admin/users')
    await expect(page.getByRole('row').filter({ hasText: operatorUser.email }).getByText('Đã khoá')).toBeVisible()
    await page.getByLabel('Tìm người dùng').fill('không có ai tên này')
    await page.getByLabel('Tìm người dùng').press('Enter')
    await expect(page.getByText('Không có người dùng nào khớp')).toBeVisible()
    expect(api.sent('GET', USERS).at(-1)!.query.q).toBe('không có ai tên này')
  })

  for (const { name, path, list, box, hint } of [
    { name: 'người dùng', path: '/admin/users', list: USERS, box: 'Tìm người dùng', hint: 'Ô này không tìm theo số CCCD. Sang mục Kiểm tra eKYC rồi bấm Tìm theo số CCCD.' },
    { name: 'kiểm tra eKYC', path: '/admin/users?tab=kyc', list: KYC, box: 'Tìm lần kiểm tra', hint: 'Ô này không tìm theo số CCCD. Số điện thoại thì gõ đủ 10 số; số CCCD thì bấm Tìm theo số CCCD.' },
  ]) {
    test(`ô tìm ${name}: dán số CCCD thì không gửi đi, không lên địa chỉ, chỉ nhắc chỗ tra đúng`, async ({ page, api }) => {
      const digits = (text: string) => decodeURIComponent(text).replace(/\D/g, '')
      await page.goto(path)
      const input = page.getByLabel(box)
      await input.fill('Nguyễn')
      await input.press('Enter')
      await expect.poll(() => api.sent('GET', list).at(-1)!.query.q).toBe('Nguyễn')
      await expect(page).toHaveURL(/q=Nguy/)
      const before = api.sent('GET', list).length
      for (const typed of [ID_NUMBER, ' 001 099 001 234 ', '001.099.001.234', '001-099-001-234', `Nguyễn An ${ID_NUMBER}`]) {
        await input.fill(typed)
        await input.press('Enter')
        await expect(page.getByText(hint)).toBeVisible()
        await input.fill('Nguyễn')
        await input.press('Enter')
        await expect(page.getByText(hint)).toHaveCount(0)
      }
      // Không bấm Enter thì ô tự tìm sau một nhịp gõ (chỉ ở hàng eKYC) cũng không được gửi số.
      await input.fill(ID_NUMBER)
      if (list === KYC) await expect(page.getByText(hint)).toBeVisible()
      expect(api.sent('GET', list)).toHaveLength(before)
      expect(api.calls.filter((c) => digits(c.path + JSON.stringify(c.query)).includes(ID_NUMBER))).toEqual([])
      expect(digits(page.url().split('?')[1])).toBe('')

      // Số điện thoại 10 chữ số vẫn tìm như thường.
      await input.fill('0912 345 678')
      await input.press('Enter')
      await expect.poll(() => api.sent('GET', list).at(-1)!.query.q?.replace(/ /g, '')).toBe('0912345678')
      await expect(page.getByText(hint)).toHaveCount(0)
    })

    test(`địa chỉ mở sẵn có số CCCD ở danh sách ${name}: bỏ khỏi địa chỉ và không gửi đi`, async ({ page, api }) => {
      await page.goto(`${path}${path.includes('?') ? '&' : '?'}q=001+099+001+234`)
      await expect(page).not.toHaveURL(/q=/)
      await expect(page.getByText(hint)).toBeVisible()
      await expect(page.getByLabel(box)).toHaveValue('')
      await expect(page.getByRole('row').filter({ hasText: investorUser.email }).first()).toBeVisible()
      expect(api.sent('GET', list).map((c) => c.query.q)).toEqual(api.sent('GET', list).map(() => undefined))
      if (path.includes('tab=kyc')) await expect(page).toHaveURL(/tab=kyc/)
    })
  }

  test('ô tìm eKYC tự tìm khi đang gõ: gõ chậm một số CCCD thì phần đầu không ở lại địa chỉ, phần gõ tiếp không gửi đi', async ({ page, api }) => {
    await page.goto('/admin/users?tab=kyc')
    const hint = page.getByText('Số điện thoại thì gõ đủ 10 số; số CCCD thì bấm Tìm theo số CCCD.')
    const input = page.getByLabel('Tìm lần kiểm tra')
    await input.fill('001')
    await expect(page).toHaveURL(/q=001/)
    await input.pressSequentially('0')
    await expect(hint).toBeVisible()
    await expect(page).not.toHaveURL(/q=/)
    // Ô giữ nguyên chữ đang gõ: gõ tiếp vẫn là số CCCD nên vẫn bị từ chối.
    await expect(input).toHaveValue('0010')
    await input.pressSequentially('990')
    await page.waitForTimeout(500)
    await input.pressSequentially('01234')
    await page.waitForTimeout(500)
    await expect(input).toHaveValue(ID_NUMBER)
    await expect(hint).toBeVisible()
    expect(api.sent('GET', KYC).map((c) => c.query.q ?? '').filter((q) => q.length > 3)).toEqual([])
    await expect(page).not.toHaveURL(/q=/)

    // Mã tài khoản không bắt đầu bằng 0 nên vẫn tìm được.
    await input.fill('2041')
    await expect.poll(() => api.sent('GET', KYC).at(-1)!.query.q).toBe('2041')
    await expect(hint).toHaveCount(0)
  })

  test('ô tìm eKYC: số di động gõ đủ 10 số thì tìm, viết liền hay cách quãng đều được; gõ thêm số nữa thì bỏ khỏi địa chỉ', async ({ page, api }) => {
    await page.goto('/admin/users?tab=kyc')
    const hint = page.getByText('Số điện thoại thì gõ đủ 10 số; số CCCD thì bấm Tìm theo số CCCD.')
    const input = page.getByLabel('Tìm lần kiểm tra')
    await expect(input).toHaveAttribute('placeholder', 'Họ tên, email hoặc số điện thoại')
    for (const typed of ['0912345678', '038 456 7890', '0703.345.678']) {
      await input.fill(typed)
      await expect.poll(() => api.sent('GET', KYC).at(-1)!.query.q).toBe(typed.replace(/[ .]/g, ''))
      await expect(hint).toHaveCount(0)
    }
    await input.pressSequentially('9')
    await expect(hint).toBeVisible()
    await expect(page).not.toHaveURL(/q=/)
    await expect(input).toHaveValue('07033456789')
  })

  test('ô tìm eKYC: dãy số bắt đầu bằng 0 mà không phải số di động đủ 10 số thì không gửi đi, Bỏ lọc thì xoá khỏi ô', async ({ page, api }) => {
    await page.goto('/admin/users?tab=kyc&checkType=EkycIdFace')
    const hint = page.getByText('Số điện thoại thì gõ đủ 10 số; số CCCD thì bấm Tìm theo số CCCD.')
    const input = page.getByLabel('Tìm lần kiểm tra')
    await expect.poll(() => api.sent('GET', KYC).some((c) => c.query.checkType === 'EkycIdFace')).toBe(true)
    for (const typed of ['0912', '0912 345 67', '0012345678', '0212 345 678', '0912 345 6789']) {
      await input.fill('')
      await expect(hint).toHaveCount(0)
      await input.fill(typed)
      await expect(hint).toBeVisible()
      await expect(input).toHaveValue(typed)
    }
    expect(api.sent('GET', KYC).filter((c) => c.query.q)).toEqual([])
    await expect(page).not.toHaveURL(/q=/)

    await page.getByRole('button', { name: 'Bỏ lọc' }).click()
    await expect(input).toHaveValue('')
    await expect(hint).toHaveCount(0)
    await expect(page).not.toHaveURL(/checkType=/)
  })

  test('khoá rồi mở khoá tài khoản: bắt buộc lý do, trạng thái hiện theo máy chủ', async ({ page, api }) => {
    const user = serveUser(api)
    for (const action of ['lock', 'unlock'] as const) {
      api.post(`${USER}/${action}`, () => {
        user.current = { ...userDetail, user: { ...investorUser, status: action === 'lock' ? 'Locked' : 'Active' } }
        return user.current.user
      })
    }
    await page.goto(`/admin/users/${investorUser.userId}`)
    await expect(page.getByRole('main').getByText('Đang hoạt động', { exact: true })).toBeVisible()

    await page.getByRole('button', { name: 'Khoá tài khoản' }).click()
    const lock = page.getByRole('dialog', { name: 'Khoá tài khoản', exact: true })
    await expect(lock).toContainText(`${investorUser.fullName} · sẽ không đăng nhập được`)
    const confirmLock = lock.getByRole('button', { name: 'Khoá', exact: true })
    await expect(confirmLock).toBeDisabled()
    await lock.getByLabel('Lý do').fill('   ')
    await expect(confirmLock).toBeDisabled()
    expect(api.writes()).toEqual([])
    await lock.getByLabel('Lý do').fill(' Nghi bị chiếm tài khoản ')
    await confirmLock.click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã khoá tài khoản.' })).toBeVisible()
    await expect(lock).toHaveCount(0)
    await expect(page.getByRole('main').getByText('Đã khoá', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Khoá tài khoản' })).toHaveCount(0)

    await page.getByRole('button', { name: 'Mở khoá' }).click()
    const unlock = page.getByRole('dialog', { name: 'Mở khoá tài khoản' })
    // Hộp mới mở không giữ lý do của lần trước.
    await expect(unlock.getByLabel('Lý do')).toHaveValue('')
    await unlock.getByLabel('Lý do').fill('Chủ tài khoản đã xác nhận lại')
    await unlock.getByRole('button', { name: 'Mở khoá' }).click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã mở khoá tài khoản.' })).toBeVisible()
    await expect(page.getByRole('main').getByText('Đang hoạt động', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Khoá tài khoản' })).toBeVisible()

    const locked: AdminAccountDecisionRequest = { reason: 'Nghi bị chiếm tài khoản' }
    const unlocked: AdminAccountDecisionRequest = { reason: 'Chủ tài khoản đã xác nhận lại' }
    expect(api.sent('POST', `${USER}/lock`).map((c) => c.body)).toEqual([locked])
    expect(api.sent('POST', `${USER}/unlock`).map((c) => c.body)).toEqual([unlocked])
    expect(api.writes()).toEqual([`POST ${USER}/lock`, `POST ${USER}/unlock`])
  })

  test('hồ sơ tài khoản: duyệt ngoại lệ lần eKYC đủ điều kiện thì thành đã xác minh; không hiện ảnh giấy tờ', async ({ page, api }) => {
    const user = serveUser(api)
    api.post(EXCEPTION, () => {
      const approved: AdminKycResponse = { ...failedKyc, result: 'ExceptionApproved', reviewedBy: 104, canApproveException: false }
      user.current = { user: { ...investorUser, verificationStatus: 'Verified' }, verifiedAt: new Date().toISOString(), kycChecks: [approved] }
      return approved
    })
    await page.goto(`/admin/users/${investorUser.userId}`)
    await expect(page.getByRole('heading', { name: investorUser.fullName, level: 1 })).toBeVisible()
    await expect(page.getByText(investorUser.email)).toBeVisible()
    await expect(fact(page, 'Số điện thoại')).toContainText(investorUser.phone!)
    await expect(fact(page, 'Xác minh nhà đầu tư')).toContainText('Bị từ chối')
    const check = page.getByRole('row').filter({ hasText: 'Giấy tờ và khuôn mặt' })
    await expect(check.getByText('Không đạt')).toBeVisible()
    await expect(check).toContainText('Không khớp khuôn mặt')
    await expect(check).toContainText(await shownDateTime(page, failedKyc.checkedAt))
    // Quản trị chỉ thấy kết quả kiểm tra, không thấy ảnh giấy tờ hay ảnh khuôn mặt.
    await expect(page.getByRole('main').getByRole('img')).toHaveCount(0)

    // Bấm dòng để xem mã tham chiếu và thời điểm nhà đầu tư đồng ý xử lý dữ liệu.
    await check.getByText('Giấy tờ và khuôn mặt').click()
    const view = page.getByRole('dialog', { name: 'Lần kiểm tra danh tính' })
    await expect(fact(view, 'Mã tham chiếu')).toContainText(failedKyc.providerReference!)
    await expect(fact(view, 'Đồng ý xử lý dữ liệu')).toContainText(await shownDateTime(page, failedKyc.consentAt!))
    await view.getByRole('button', { name: 'Đóng' }).click()

    await check.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
    const dialog = page.getByRole('dialog', { name: 'Duyệt ngoại lệ xác minh danh tính' })
    await expect(dialog).toContainText(`${investorUser.fullName} · sẽ được coi là đã xác minh`)
    // Bấm nút trong dòng không mở kèm hộp xem chi tiết.
    await expect(view).toHaveCount(0)
    const confirm = dialog.getByRole('button', { name: 'Duyệt ngoại lệ' })
    await expect(confirm).toBeDisabled()
    // Hộp mở ra thì gõ số CCCD trước.
    await expect(dialog.getByRole('textbox', { name: /^Số CCCD/ })).toBeFocused()
    await dialog.getByLabel('Căn cứ duyệt ngoại lệ').fill('Đã đối chiếu giấy tờ gốc tại văn phòng')
    // Thiếu số hoặc số chưa đủ 12 chữ số thì chưa gửi được.
    await expect(confirm).toBeDisabled()
    const idNumber = dialog.getByRole('textbox', { name: /^Số CCCD/ })
    await idNumber.fill('025123456')
    await expect(confirm).toBeDisabled()
    await idNumber.fill(ID_NUMBER)
    // Đóng rồi mở lại: hộp không giữ số CCCD đã gõ.
    await dialog.getByRole('button', { name: 'Đóng', exact: true }).last().click()
    await check.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
    await expect(idNumber).toHaveValue('')
    await idNumber.fill(` ${ID_NUMBER} `)
    await dialog.getByLabel('Căn cứ duyệt ngoại lệ').fill('Đã đối chiếu giấy tờ gốc tại văn phòng')
    await confirm.click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã duyệt ngoại lệ. Nhà đầu tư được xác minh.' })).toBeVisible()
    await expect(dialog).toHaveCount(0)
    const body: ApproveKycExceptionRequest = { idNumber: ID_NUMBER, reason: 'Đã đối chiếu giấy tờ gốc tại văn phòng' }
    expect(api.sent('POST', EXCEPTION).map((c) => c.body)).toEqual([body])
    expect(api.writes()).toEqual([`POST ${EXCEPTION}`])

    await expect(fact(page, 'Xác minh nhà đầu tư')).toContainText('Đã xác minh')
    await expect(check.getByText('Duyệt ngoại lệ', { exact: true })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Duyệt ngoại lệ' })).toHaveCount(0)
  })

  test('máy chủ không cho duyệt ngoại lệ nữa (422): lỗi hiện trong hộp thoại, căn cứ còn nguyên', async ({ page, api }) => {
    api.post(EXCEPTION, () => reply(422, { status: 422, detail: 'Lần eKYC này không còn đủ điều kiện duyệt ngoại lệ.' }))
    await page.goto(`/admin/users/${investorUser.userId}`)
    await page.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
    const dialog = page.getByRole('dialog', { name: 'Duyệt ngoại lệ xác minh danh tính' })
    await dialog.getByRole('textbox', { name: /^Số CCCD/ }).fill(ID_NUMBER)
    await dialog.getByLabel('Căn cứ duyệt ngoại lệ').fill('Kiểm tra')
    await dialog.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
    await expect(dialog.getByText('Lần eKYC này không còn đủ điều kiện duyệt ngoại lệ.')).toBeVisible()
    await expect(dialog.getByLabel('Căn cứ duyệt ngoại lệ')).toHaveValue('Kiểm tra')
    await expect(page.getByRole('status')).toHaveCount(0)
    await expect(fact(page, 'Xác minh nhà đầu tư')).toContainText('Bị từ chối')
  })

  test('hàng eKYC: mặc định là các lần không đạt, lọc theo loại; chỉ lần đủ điều kiện có nút duyệt ngoại lệ', async ({ page, api }) => {
    const last = () => api.sent('GET', KYC).at(-1)!.query
    await page.goto('/admin/users')
    await page.getByRole('tab', { name: 'Kiểm tra eKYC' }).click()
    await expect(page).toHaveURL(/tab=kyc/)

    const eligible = page.getByRole('row').filter({ hasText: failedKyc.email })
    await expect(eligible).toContainText('Giấy tờ và khuôn mặt')
    await expect(eligible.getByRole('button', { name: 'Duyệt ngoại lệ' })).toBeVisible()
    // Lần khớp tên tài khoản ngân hàng không duyệt ngoại lệ được.
    const bank = page.getByRole('row').filter({ hasText: bankKyc.email })
    await expect(bank).toContainText('Khớp tên tài khoản ngân hàng')
    await expect(bank).toContainText(bankKyc.failureReason!)
    await expect(bank.getByRole('button')).toHaveCount(0)
    await expect(page.getByLabel('Kết quả')).toHaveValue('Failed')
    expect(last()).toEqual({ result: 'Failed', page: '1', pageSize: '20' })

    await page.getByLabel('Loại kiểm tra').selectOption({ label: 'Giấy tờ và khuôn mặt' })
    await expect.poll(last).toEqual({ result: 'Failed', checkType: 'EkycIdFace', page: '1', pageSize: '20' })
    // Bảng tạm ẩn khi tải. Chờ hàng còn lại xuất hiện trước khi kiểm tra hàng bị lọc.
    await expect(eligible).toBeVisible()
    await expect(bank).toHaveCount(0)

    // "Mọi kết quả" gửi result rỗng; bỏ trống thì máy chủ chỉ trả các lần không đạt.
    await page.getByLabel('Kết quả').selectOption({ label: 'Mọi kết quả' })
    await expect.poll(last).toEqual({ result: '', checkType: 'EkycIdFace', page: '1', pageSize: '20' })
    await page.getByLabel('Kết quả').selectOption({ label: 'Đạt' })
    await expect(page.getByText('Không có lần kiểm tra nào khớp')).toBeVisible()
    expect(last()).toEqual({ result: 'Passed', checkType: 'EkycIdFace', page: '1', pageSize: '20' })
    expect(api.writes()).toEqual([])
  })

  test('tìm theo số CCCD rồi gỡ: thấy đúng người trước khi gỡ, bắt buộc lý do, số không lên địa chỉ', async ({ page, api }) => {
    api.post(FIND, () => ({ ...investorUser, verificationStatus: 'Verified' }))
    api.post(RELEASE, () => ({ ...investorUser, verificationStatus: 'Unverified' }))
    await page.goto('/admin/users?tab=kyc')
    const open = page.getByRole('button', { name: 'Tìm theo số CCCD' })
    await open.click()
    const search = page.getByRole('dialog', { name: 'Tìm theo số CCCD' })
    const idNumber = search.getByRole('textbox', { name: /^Số CCCD/ })
    const find = search.getByRole('button', { name: 'Tìm', exact: true })
    await expect(find).toBeDisabled()
    await idNumber.fill('00109900123')
    await expect(find).toBeDisabled()
    await idNumber.fill(ID_NUMBER)
    await find.click()

    const found = page.getByRole('dialog', { name: 'Tài khoản đang giữ số CCCD' })
    await expect(fact(found, 'Họ tên')).toContainText(investorUser.fullName)
    await expect(fact(found, 'Email')).toContainText(investorUser.email)
    await expect(fact(found, 'Trạng thái tài khoản')).toContainText('Đang hoạt động')
    await expect(fact(found, 'Xác minh nhà đầu tư')).toContainText('Đã xác minh')
    await found.getByRole('button', { name: 'Gỡ CCCD' }).click()

    const release = page.getByRole('dialog', { name: 'Gỡ CCCD', exact: true })
    await expect(release).toContainText(investorUser.fullName)
    await expect(release).toContainText(investorUser.email)
    const confirm = release.getByRole('button', { name: 'Gỡ CCCD' })
    await expect(confirm).toBeDisabled()
    await release.getByLabel('Lý do').fill('   ')
    await expect(confirm).toBeDisabled()
    expect(api.sent('POST', RELEASE)).toEqual([])
    const lists = api.sent('GET', KYC).length
    await release.getByLabel('Lý do').fill(' Chủ thẻ xuất trình giấy tờ gốc ')
    await confirm.click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã gỡ CCCD.' })).toBeVisible()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    // Danh sách tải lại sau khi gỡ.
    await expect.poll(() => api.sent('GET', KYC).length).toBeGreaterThan(lists)
    const searched: AdminIdNumberRequest = { idNumber: ID_NUMBER }
    const released: AdminAccountDecisionRequest = { reason: 'Chủ thẻ xuất trình giấy tờ gốc' }
    expect(api.sent('POST', FIND).map((c) => c.body)).toEqual([searched])
    expect(api.sent('POST', RELEASE).map((c) => c.body)).toEqual([released])
    expect(api.writes()).toEqual([`POST ${FIND}`, `POST ${RELEASE}`])
    expect(page.url()).not.toContain(ID_NUMBER)

    await open.click()
    await expect(idNumber).toHaveValue('')
  })

  test('tìm số CCCD chưa ai giữ: báo lỗi của máy chủ trong hộp, đóng hộp thì xoá số đã gõ', async ({ page, api }) => {
    api.post(FIND, () => reply(404, { status: 404, detail: 'Không tìm thấy tài khoản nhà đầu tư nào đang giữ số CCCD này.' }))
    await page.goto('/admin/users?tab=kyc')
    await page.getByRole('button', { name: 'Tìm theo số CCCD' }).click()
    const search = page.getByRole('dialog', { name: 'Tìm theo số CCCD' })
    const idNumber = search.getByRole('textbox', { name: /^Số CCCD/ })
    await idNumber.fill(ID_NUMBER)
    await search.getByRole('button', { name: 'Tìm', exact: true }).click()
    await expect(search.getByText('Không tìm thấy tài khoản nhà đầu tư nào đang giữ số CCCD này.')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Gỡ CCCD' })).toHaveCount(0)
    await search.getByRole('button', { name: 'Đóng', exact: true }).last().click()
    await page.getByRole('button', { name: 'Tìm theo số CCCD' }).click()
    await expect(idNumber).toHaveValue('')
    await expect(search.getByText('Không tìm thấy')).toHaveCount(0)
  })

  test('hộp duyệt ngoại lệ: trùng số hoặc khác số thì nói cho Quản trị việc cần làm', async ({ page, api }) => {
    let code = 'kyc.id_already_used'
    api.post(EXCEPTION, () => reply(code === 'kyc.id_already_used' ? 409 : 422,
      { code, detail: 'Câu này viết cho nhà đầu tư. Hãy liên hệ hỗ trợ.' }))
    await page.goto(`/admin/users/${investorUser.userId}`)
    await page.getByRole('button', { name: 'Duyệt ngoại lệ' }).click()
    const dialog = page.getByRole('dialog', { name: 'Duyệt ngoại lệ xác minh danh tính' })
    await dialog.getByRole('textbox', { name: /^Số CCCD/ }).fill(ID_NUMBER)
    await dialog.getByLabel('Căn cứ duyệt ngoại lệ').fill('Kiểm tra')
    const confirm = dialog.getByRole('button', { name: 'Duyệt ngoại lệ' })

    await confirm.click()
    await expect(dialog.getByText('Số CCCD này đang thuộc một tài khoản khác. Dùng Tìm theo số CCCD để đối chiếu.')).toBeVisible()
    await expect(dialog.getByText('liên hệ hỗ trợ')).toHaveCount(0)

    code = 'kyc.id_number_changed'
    await confirm.click()
    await expect(dialog.getByText('Tài khoản này đang giữ một số CCCD khác. Gỡ CCCD cũ trước khi duyệt.')).toBeVisible()
    await expect(dialog.getByText('liên hệ hỗ trợ')).toHaveCount(0)
  })

  test('hồ sơ nhà đầu tư đang giữ số CCCD: hiện 4 số cuối và gỡ được ngay tại đó', async ({ page, api }) => {
    const user = serveUser(api)
    user.current = { ...userDetail, user: { ...investorUser, verificationStatus: 'Verified', idNumberLast4: '1234' } }
    api.post(RELEASE, () => {
      user.current = { ...userDetail, user: { ...investorUser, verificationStatus: 'Unverified', idNumberLast4: null } }
      return user.current.user
    })
    await page.goto(`/admin/users/${investorUser.userId}`)
    await expect(fact(page, 'Số CCCD')).toContainText('•••• 1234')
    await page.getByRole('button', { name: 'Gỡ CCCD' }).click()
    const release = page.getByRole('dialog', { name: 'Gỡ CCCD', exact: true })
    await expect(release).toContainText(investorUser.fullName)
    await expect(release).toContainText(investorUser.email)
    await expect(release).toContainText('tiền hoàn và tiền chi trả về tài khoản ngân hàng đã lưu của họ chưa gửi được')
    const confirm = release.getByRole('button', { name: 'Gỡ CCCD' })
    await expect(confirm).toBeDisabled()
    await release.getByLabel('Lý do').fill(' Gõ nhầm số khi duyệt ')
    await confirm.click()

    await expect(page.getByRole('status').filter({ hasText: 'Đã gỡ CCCD.' })).toBeVisible()
    await expect(release).toHaveCount(0)
    await expect(fact(page, 'Xác minh nhà đầu tư')).toContainText('Chưa xác minh')
    await expect(page.getByRole('button', { name: 'Gỡ CCCD' })).toHaveCount(0)
    await expect(page.getByText('•••• 1234')).toHaveCount(0)
    const body: AdminAccountDecisionRequest = { reason: 'Gõ nhầm số khi duyệt' }
    expect(api.sent('POST', RELEASE).map((c) => c.body)).toEqual([body])
    expect(api.writes()).toEqual([`POST ${RELEASE}`])
  })

  test('tài khoản không có thì báo lỗi của máy chủ, không dựng hồ sơ mẫu', async ({ page, api }) => {
    api.get(`${USERS}/999`, () => reply(404, { status: 404, detail: 'Không tìm thấy người dùng.' }))
    await page.goto('/admin/users/999')
    await expect(page.getByRole('alert')).toContainText('Không tìm thấy người dùng.')
    await expect(page.getByRole('button', { name: 'Khoá tài khoản' })).toHaveCount(0)
  })
})

test('Kiểm định bằng chứng không vào được trang người dùng và trang không gọi API', async ({ page, api }) => {
  await signIn(page, 'EvidenceReviewer')
  await expectTurnedAway(page, api, 'EvidenceReviewer', '/admin/users')
  expect(api.calls.filter((call) => call.path.startsWith('/api/admin/users'))).toEqual([])
})
