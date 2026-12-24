/* WF3: biểu quyết thanh lý sớm theo tỷ lệ sống. Phiếu của nhà đầu tư, tình trạng tỷ lệ sống (kể cả khi chưa có phiếu),
   đề nghị lại của người nuôi và thứ tự ba mốc trong tham số nền tảng. */
import type { DecisionResponse, ParameterValueResponse, SurvivalStatusResponse } from '../src/shared/api/api.gen'
import { daysFromNow, expect, signIn, test, userOf, vnd } from './support/app'
import { mockAdmin } from './support/admin'
import { RUN, decisionOpen, fact, investor, lot, mockInvestor, panel } from './support/investor'
import { CODE, batchOf, mockOperator } from './support/operator'

const SUMMARY = 'Tỷ lệ sống và biểu quyết'

/** Chỉ phần giá trị của một ô nhãn và giá trị. */
const value = (scope: Parameters<typeof fact>[0], label: string) => fact(scope, label).locator('dd')

/** 28/40 còn sống, đã dùng mốc 70%. */
const status = (extra: Partial<SurvivalStatusResponse> = {}): SurvivalStatusResponse => ({
  batchCode: RUN, applies: true, baseCount: 40, dead: 12, alive: 28, survivalPct: 70, thresholds: [70, 50, 30], passedThresholds: [70],
  nextThreshold: 50, openDecisionNo: decisionOpen.decisionNo, depleted: false, canPropose: false, proposeBlockedReason: 'Đang có phiếu biểu quyết mở.',
  needsNewIncident: false, incidents: [], disbursementHold: null, ...extra,
})

/** Phiếu hệ thống tự mở ở 28/40, lúc này còn 27. */
const autoVote: DecisionResponse = {
  ...decisionOpen,
  proposal: 'Có đồng ý thanh lý sớm số cua còn sống của lô này không? Tỷ lệ sống 70% (còn 28/40 con) đã xuống mốc 70%.',
  source: 'AutoSurvival', triggerThresholdPct: 70, closeReason: null,
  survival: { baseCount: 40, deadAtOpen: 12, deadLatest: 13, remainingDays: null, disbursedCapital: 80_000_000, undisbursedCapital: 120_000_000, myCapital: 30_000_000, myWeightPct: 15 },
}

test.describe('nhà đầu tư', () => {
  test.beforeEach(async ({ page, api }) => {
    await signIn(page, investor)
    mockInvestor(api)
  })

  test('phiếu tỷ lệ sống: số lúc mở và hiện tại, tiền của Lô, chỗ thiếu dữ liệu và hai lựa chọn rõ nghĩa', async ({ page, api }) => {
    const path = `/api/decisions/${autoVote.decisionNo}/votes`
    let decisions = [autoVote]
    api.get(`/api/batches/${RUN}/decisions`, () => decisions)
    api.get(`/api/batches/${RUN}/survival-status`, status({ dead: 13, alive: 27, survivalPct: 67.5 }))
    api.post(path, () => {
      decisions = [{ ...autoVote, myChoice: 'No', canVote: false }]
      return decisions[0]
    })
    await page.goto(lot(RUN, 'decisions'))

    const card = panel(page, 'Thanh lý sớm')
    await expect(card.getByText(autoVote.proposal)).toBeVisible()
    await expect(card.getByText('Hệ thống mở khi tỷ lệ sống xuống mốc 70%')).toBeVisible()
    await expect(value(card, 'Lúc mở phiếu')).toHaveText('28/40 con còn sống (70%)')
    await expect(value(card, 'Hiện tại')).toHaveText('27/40 con còn sống (67,5%)')
    await expect(value(card, 'Ngày nuôi còn lại')).toHaveText('Chưa đủ dữ liệu')
    await expect(value(card, 'Vốn đã giải ngân')).toHaveText(vnd(80_000_000))
    await expect(value(card, 'Vốn chưa giải ngân')).toHaveText(vnd(120_000_000))
    await expect(value(card, 'Chi phí dự kiến còn lại')).toHaveText('Chưa đủ dữ liệu')
    await expect(value(card, 'Vốn của bạn')).toHaveText(vnd(30_000_000))
    await expect(value(card, 'Quyền biểu quyết của bạn')).toHaveText('15%')
    await expect(card.getByRole('link', { name: 'Xem ảnh cua chết trong nhật trình' })).toHaveAttribute('href', `/investor/portfolio/${RUN}?tab=timeline`)
    await expect(card.getByText(/hoà vốn thì xét số người, vẫn hoà thì tiếp tục nuôi/)).toBeVisible()
    await expect(card.getByRole('button', { name: 'Đồng ý thanh lý sớm' })).toBeVisible()

    await card.getByRole('button', { name: 'Tiếp tục nuôi' }).click()
    const dialog = page.getByRole('dialog', { name: 'Biểu quyết: Tiếp tục nuôi' })
    await dialog.getByRole('button', { name: 'Gửi phiếu tiếp tục nuôi' }).click()
    await expect(card.getByText('Bạn đã chọn: Tiếp tục nuôi')).toBeVisible()
    expect(api.sent('POST', path).map((c) => c.body)).toEqual([{ decisionNo: autoVote.decisionNo, choice: 'No' }])
  })

  test('phiếu có cả tình hình Lô và số liệu tỷ lệ sống: mỗi số chỉ hiện một lần, hai hệ quả gọi đúng tên lựa chọn', async ({ page, api }) => {
    // Máy chủ gửi facts cho mọi phiếu đang mở, kể cả phiếu thanh lý sớm đã có số liệu tỷ lệ sống.
    api.get(`/api/batches/${RUN}/decisions`, [{
      ...autoVote,
      facts: {
        title: 'Lô thử', status: 'InProduction', crabType: 'FatteningMudCrab', investorCount: 3, totalCapital: 200_000_000, myCapital: 30_000_000,
        totalCrabs: 40, soldCrabs: 0, deadCrabs: 13, unsold: [], sellingStartedAt: null, salesCloseAt: null, adminReviewHours: 24,
      },
    }])
    api.get(`/api/batches/${RUN}/survival-status`, status({ dead: 13, alive: 27, survivalPct: 67.5 }))
    api.get('/api/specs', [])
    await page.goto(lot(RUN, 'decisions'))

    const card = panel(page, 'Thanh lý sớm')
    await expect(value(card, 'Vốn của bạn')).toHaveText(vnd(30_000_000))
    await expect(value(card, 'Hiện tại')).toHaveText('27/40 con còn sống (67,5%)')
    await expect(card.getByText('Cua còn sống ở trại', { exact: true })).toHaveCount(0)
    await expect(card.getByText('Cua chết', { exact: true })).toHaveCount(0)
    await expect(value(card, 'Vốn của Lô')).toContainText('3 nhà đầu tư')
    await expect(card.getByRole('heading', { name: 'Nếu đồng ý thanh lý sớm', exact: true })).toBeVisible()
    await expect(card.getByRole('heading', { name: 'Nếu tiếp tục nuôi', exact: true })).toBeVisible()
  })

  test('số liệu tỷ lệ sống chưa tính được thì vẫn giữ số cua và vốn của bạn ở tình hình Lô', async ({ page, api }) => {
    api.get(`/api/batches/${RUN}/decisions`, [{
      ...autoVote,
      survival: { ...autoVote.survival!, baseCount: null, deadAtOpen: null, deadLatest: null, myCapital: null, myWeightPct: null },
      facts: {
        title: 'Lô thử', status: 'InProduction', crabType: 'FatteningMudCrab', investorCount: 3, totalCapital: 200_000_000, myCapital: 30_000_000,
        totalCrabs: 40, soldCrabs: 0, deadCrabs: 13, unsold: [], sellingStartedAt: null, salesCloseAt: null, adminReviewHours: 24,
      },
    }])
    api.get(`/api/batches/${RUN}/survival-status`, status({ baseCount: null, dead: null, alive: null, survivalPct: null }))
    api.get('/api/specs', [])
    await page.goto(lot(RUN, 'decisions'))

    const card = panel(page, 'Thanh lý sớm')
    await expect(value(card, 'Cua còn sống ở trại')).toHaveText('27/40 con')
    await expect(value(card, 'Cua chết')).toHaveText('13 con')
    await expect(value(card, 'Vốn của bạn')).toContainText(vnd(30_000_000))
  })

  test('chưa chốt số cua nhận thì ghi "Đang nhận cua", không hiện tỷ lệ sống 0%', async ({ page, api }) => {
    api.get(`/api/batches/${RUN}/decisions`, [])
    api.get(`/api/batches/${RUN}/survival-status`, status({ baseCount: null, dead: null, alive: null, survivalPct: null, passedThresholds: [], nextThreshold: 70, openDecisionNo: null }))
    await page.goto(lot(RUN, 'decisions'))

    const summary = panel(page, SUMMARY)
    await expect(summary.getByText('Đang nhận cua', { exact: false })).toBeVisible()
    await expect(summary.getByText('0%')).toHaveCount(0)
    await expect(page.getByText('Lô này chưa có cuộc biểu quyết nào')).toBeVisible()
  })

  test('phiếu không ai bỏ không được nói thành đồng ý nuôi tiếp; phiếu huỷ vì hết cua nói rõ lý do', async ({ page, api }) => {
    const ended = { status: 'Rejected', canVote: false, decidedAt: daysFromNow(-1) }
    api.get(`/api/batches/${RUN}/decisions`, [
      { ...autoVote, ...ended, decisionNo: 'QD-A', closeReason: 'NoVotes' },
      { ...autoVote, ...ended, decisionNo: 'QD-B', status: 'Cancelled', closeReason: 'NoLiveStock' },
    ])
    api.get(`/api/batches/${RUN}/survival-status`, status({ openDecisionNo: null, depleted: true, dead: 40, alive: 0, survivalPct: 0 }))
    await page.goto(lot(RUN, 'decisions'))

    await expect(page.getByText('Không có phiếu hợp lệ nên đề nghị thanh lý không được thông qua. Đây không phải là nhà đầu tư đã đồng ý nuôi tiếp.')).toBeVisible()
    await expect(page.getByText('Phiếu bị huỷ vì Lô không còn cua sống.')).toBeVisible()
    await expect(panel(page, SUMMARY).getByText(/Lô không còn cua sống/)).toBeVisible()
  })
})

test.describe('người nuôi', () => {
  const lastRejected: DecisionResponse = {
    ...autoVote, batchCode: CODE, status: 'Rejected', canVote: false, decidedAt: daysFromNow(-2), closeReason: 'Majority',
    survival: { ...autoVote.survival!, deadLatest: 28, myCapital: null, myWeightPct: null },
  }
  const exhausted = status({
    batchCode: CODE, dead: 28, alive: 12, survivalPct: 30, passedThresholds: [70, 50, 30], nextThreshold: null, openDecisionNo: null,
    canPropose: true, proposeBlockedReason: null, needsNewIncident: true,
    incidents: [{ kind: 'Alert', id: 91, label: 'Độ mặn vượt ngưỡng nguy cấp', at: daysFromNow(-0.5) }],
  })

  test.beforeEach(async ({ page, api }) => {
    await signIn(page, userOf('OperatorMember'))
    mockOperator(api)
    api.get(`/api/operators/me/batches/${CODE}`, batchOf({ status: 'InProduction' }))
    api.get(`/api/batches/${CODE}/decisions`, [lastRejected])
    api.get(`/api/batches/${CODE}/site-visits`, [])
    api.get('/api/operator/settlements', [])
  })

  test('mục Tiền: đã dùng hết mốc, lý do tạm giữ, và đề nghị lại phải kèm sự cố mới', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/survival-status`, { ...exhausted, disbursementHold: 'Đang chờ Quản trị viên đối soát cử tri.' })
    api.post(`/api/batches/${CODE}/decisions`, { ...lastRejected, decisionNo: 'QD-NEW', status: 'Open', source: 'Operator' })
    await page.goto(`/operator/batches/${CODE}/money`)

    const summary = panel(page, SUMMARY)
    await expect(value(summary, 'Cua còn sống')).toHaveText('12/40 con')
    await expect(value(summary, 'Tỷ lệ sống')).toHaveText('30%')
    await expect(value(summary, 'Mốc tự mở phiếu kế tiếp')).toHaveText('Đã dùng hết mốc tự động')
    await expect(value(summary, 'Đề nghị thanh lý sớm')).toHaveText('Được đề nghị')
    await expect(summary.getByText('Tạm giữ giải ngân: Đang chờ Quản trị viên đối soát cử tri.')).toBeVisible()

    await page.locator('summary', { hasText: 'Biểu quyết của nhà đầu tư' }).click()
    await page.getByRole('button', { name: 'Mở biểu quyết' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mở biểu quyết' })
    await dialog.getByRole('radio', { name: /Thanh lý sớm/ }).check({ force: true })
    await expect(value(dialog, 'Còn sống')).toHaveText('12/40 con (30%)')
    await expect(value(dialog, 'Chết thêm từ lần chốt trước')).toHaveText('0 con')
    await dialog.getByRole('textbox', { name: /Nội dung đề xuất/ }).fill('Độ mặn tăng nhanh, đề nghị thanh lý sớm.')
    const submit = dialog.getByRole('button', { name: 'Mở biểu quyết' })
    await expect(submit).toBeDisabled()
    await dialog.getByRole('radio', { name: /Độ mặn vượt ngưỡng nguy cấp/ }).check({ force: true })
    await submit.click()
    await expect(dialog).toHaveCount(0)

    expect(api.sent('POST', `/api/batches/${CODE}/decisions`).map((c) => c.body)).toEqual([{
      kind: 'EarlyLiquidation', proposal: 'Độ mặn tăng nhanh, đề nghị thanh lý sớm.', votingHours: 72, incidentAlertId: 91,
      idempotencyKey: expect.stringMatching(/^[A-Za-z0-9._-]{1,80}$/),
    }])
  })

  test('chưa có cua chết thêm hay sự cố mới thì không đề nghị lại được', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/survival-status`, { ...exhausted, incidents: [] })
    await page.goto(`/operator/batches/${CODE}/money`)

    await page.locator('summary', { hasText: 'Biểu quyết của nhà đầu tư' }).click()
    await page.getByRole('button', { name: 'Mở biểu quyết' }).click()
    const dialog = page.getByRole('dialog', { name: 'Mở biểu quyết' })
    await dialog.getByRole('radio', { name: /Thanh lý sớm/ }).check({ force: true })
    await dialog.getByRole('textbox', { name: /Nội dung đề xuất/ }).fill('Đề nghị thanh lý sớm vì sức khoẻ đàn kém.')
    await expect(dialog.getByText('Chưa có cua chết thêm hay sự cố mới sau lần biểu quyết trước nên chưa đề nghị lại được.')).toBeVisible()
    await expect(dialog.getByRole('button', { name: 'Mở biểu quyết' })).toBeDisabled()
  })

  test('mục Tổng quan hiện mốc kế tiếp và phiếu đang mở', async ({ page, api }) => {
    api.get(`/api/batches/${CODE}/survival-status`, status({ batchCode: CODE }))
    await page.goto(`/operator/batches/${CODE}`)

    const summary = panel(page, SUMMARY)
    await expect(value(summary, 'Mốc tự mở phiếu kế tiếp')).toHaveText('50%')
    await expect(value(summary, 'Đã qua mốc')).toHaveText('70%')
    await expect(summary.getByText(`Đang có phiếu biểu quyết mở (${decisionOpen.decisionNo}).`)).toBeVisible()
  })
})

test('tham số: ba mốc tỷ lệ sống phải giảm dần, kể cả so với giá trị đã hẹn ngày', async ({ page, api }) => {
  mockAdmin(api)
  const row = (key: string, value: number, days: number): ParameterValueResponse => ({ key, label: key, value, effectiveFrom: daysFromNow(days), note: null })
  api.get('/api/admin/parameters', [
    row('SurvivalVotePct1', 70, -10), row('SurvivalVotePct2', 50, -10), row('SurvivalVotePct3', 30, -10), row('SurvivalVotePct3', 45, 5),
  ])
  await signIn(page, 'PlatformAdmin')
  await page.goto('/admin/parameters')

  await page.getByRole('row').filter({ hasText: 'Mốc tỷ lệ sống thứ hai' }).getByRole('button', { name: 'Đổi' }).click()
  const dialog = page.getByRole('dialog', { name: 'Mốc tỷ lệ sống thứ hai' })
  const input = dialog.getByRole('textbox', { name: /Giá trị mới/ })
  const save = dialog.getByRole('button', { name: 'Lưu giá trị mới' })
  const error = dialog.getByText('Ba mốc tỷ lệ sống phải giảm dần: mốc 1 > mốc 2 > mốc 3.')

  await input.fill('70')
  await expect(error).toBeVisible()
  await expect(save).toBeDisabled()
  // Hiện tại 40 vẫn lớn hơn mốc ba (30) nhưng 5 ngày nữa mốc ba thành 45.
  await input.fill('40')
  await expect(error).toBeVisible()
  await expect(save).toBeDisabled()
  await input.fill('55')
  await expect(error).toHaveCount(0)
  await expect(save).toBeEnabled()
})
