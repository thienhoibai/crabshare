/* Các mốc giải ngân của người nuôi (/operator/disbursements): mốc 2 bị chặn thì nói rõ vướng ở đâu và dẫn tới chỗ xử lý (WF-03). */
import type { MilestoneTranche } from '../src/features/operator/sales/common'
import { daysFromNow, expect, signIn, test } from './support/app'
import { CODE, mockOperator, noDevReload } from './support/operator'

const TRANCHES = '/api/operator/tranches'
const milestone = (extra: Partial<MilestoneTranche>): MilestoneTranche => ({
  trancheId: 2, batchCode: CODE, batchTitle: 'Cua gạch Năm Căn', operatorName: 'HTX Cua Năm Căn', trancheNo: 2, plannedAmount: 225_000, plannedDate: null,
  unlockCondition: 'Nhật ký chăm sóc và ảnh đầy đủ tới mốc', status: 'Planned', requestedAt: null, explanationDeadline: null, releasedAt: null, canRequest: false,
  blockedReason: null, instructionId: null, instructionStatus: null, milestoneKind: 'MidCycle', milestoneName: 'Đợt 2 · Giữa vụ', ...extra,
})
const released = milestone({
  trancheId: 1, trancheNo: 1, plannedAmount: 1_025_000, status: 'Released', releasedAt: daysFromNow(-20), instructionStatus: 'Succeeded', milestoneKind: 'Receipt', milestoneName: 'Đợt 1 · Nhận cua',
})

test.beforeEach(async ({ page, api }) => {
  mockOperator(api)
  await noDevReload(page)
  await signIn(page, 'OperatorMember')
})

const BLOCKED = [
  { code: 'tranche.evidence_flagged', reason: 'Lô đang có 1 bằng chứng bị gắn cờ chờ Kiểm định viên xử lý trước khi giải ngân giữa vụ: #502 hộp 0086.', link: 'Xử lý bằng chứng bị gắn cờ', href: '/operator/evidence' },
  { code: 'tranche.missing_box_photos', reason: 'Còn 1 hộp chưa có ảnh thiết bị hoặc ảnh bằng chứng hợp lệ trong 7 ngày qua (BR-145): 0086.', link: 'Thêm ảnh hộp ở tab Lưu nuôi', href: `/operator/batches/${CODE}/holding` },
]
for (const b of BLOCKED) {
  test(`mốc 2 bị chặn vì ${b.code}: nêu đúng hộp và dẫn tới chỗ xử lý, không cho xin giải ngân`, async ({ page, api }) => {
    api.get(TRANCHES, [released, milestone({ blockerCode: b.code, blockedReason: b.reason })])
    await page.goto('/operator/disbursements')
    // Mã quy tắc nội bộ trong câu của máy chủ không hiện cho người nuôi.
    await expect(page.getByText(`Còn thiếu: ${b.reason.replace(' (BR-145)', '')}`)).toBeVisible()
    await expect(page.getByRole('link', { name: b.link })).toHaveAttribute('href', b.href)
    await expect(page.getByText('Đủ điều kiện xin giải ngân')).toHaveCount(0)
    await expect(page.getByRole('button', { name: /Xin giải ngân/ })).toHaveCount(0)
  })
}

test('mốc 2 chỉ hiện đủ điều kiện khi máy chủ cho phép xin', async ({ page, api }) => {
  api.get(TRANCHES, [released, milestone({ canRequest: true })])
  await page.goto('/operator/disbursements')
  await expect(page.getByText('Đủ điều kiện xin giải ngân')).toBeVisible()
  await expect(page.getByRole('link', { name: /Xử lý bằng chứng|Thêm ảnh hộp ở tab/ })).toHaveCount(0)
})

test('gọi Lô bằng tên, không hiện mã Lô', async ({ page, api }) => {
  api.get(TRANCHES, [released, milestone({ canRequest: true })])
  await page.goto('/operator/disbursements')
  await expect(page.getByRole('main').getByRole('heading', { name: released.batchTitle })).toBeVisible()
  await expect(page.getByRole('main')).not.toContainText(released.batchCode)
})
