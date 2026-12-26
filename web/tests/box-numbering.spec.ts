import { expect, test } from '@playwright/test'
import type { BoxLayoutItem } from '../src/features/operator/boxes/boxTypes'
import {
  advanceSlotCode,
  findWizardDuplicates,
  formatSlotNumber,
  generateWizardCells,
  nextCellInOrder,
  previewAutoNumbering,
  sortCellsForNumbering,
  suggestNextRackNo,
  suggestNextSlotNumber,
} from '../src/features/operator/boxes/numberingEngine'

function cell(
  slotId: number,
  rowCode: string,
  rackNo: number,
  tierNo: number,
  columnNo: number,
  slotCode: string | null = null,
  status: 'Available' | 'Occupied' | 'Maintenance' = 'Available',
): BoxLayoutItem {
  return {
    slotId,
    slotCode,
    status,
    phase: status === 'Occupied' ? 'Growing' : status === 'Maintenance' ? 'Maintenance' : slotCode ? 'Empty' : 'Unnumbered',
    rowCode,
    rackNo,
    tierNo,
    columnNo,
    batchCode: null,
    crabCode: null,
    crabCondition: null,
    crabWeightG: null,
    assignedAt: null,
    deadCrabCode: null,
    latestEvidence: null,
  }
}

test('formatSlotNumber tạo số tự nhiên hoặc đệm số 0 theo width', () => {
  expect(formatSlotNumber(5, 1)).toBe('5')
  expect(formatSlotNumber(5, 4)).toBe('0005')
  expect(formatSlotNumber(12, 3, 'A1-')).toBe('A1-012')
})

test('sortCellsForNumbering hỗ trợ đánh số xuyên nhiều kệ Phải->Trái Trên->Xuống như ảnh trại thật', () => {
  // 2 kệ trong Dãy A, 2 tầng, mỗi kệ 2 cột -> RightToLeft + TopToBottom:
  // Tầng 2: Kệ 2 (Cột 2 -> Cột 1), Kệ 1 (Cột 2 -> Cột 1), rồi xuống Tầng 1.
  const cells = [
    cell(1, 'A', 1, 1, 1),
    cell(2, 'A', 1, 1, 2),
    cell(3, 'A', 1, 2, 1),
    cell(4, 'A', 1, 2, 2),
    cell(5, 'A', 2, 1, 1),
    cell(6, 'A', 2, 1, 2),
    cell(7, 'A', 2, 2, 1),
    cell(8, 'A', 2, 2, 2),
  ]
  const sorted = sortCellsForNumbering(cells, {
    startFrom: 1,
    width: 1,
    order: 'RowFirst',
    horizontal: 'RightToLeft',
    vertical: 'TopToBottom',
  })
  expect(sorted.map((c) => `${c.rackNo}-${c.tierNo}-${c.columnNo}`)).toEqual([
    '2-2-2',
    '2-2-1',
    '1-2-2',
    '1-2-1',
    '2-1-2',
    '2-1-1',
    '1-1-2',
    '1-1-1',
  ])
})

test('previewAutoNumbering cho phép dịch dãy số nhưng chặn trùng với hộp ngoài vùng chọn và bỏ qua hộp đang nuôi nếu chưa xác nhận', () => {
  const all = [
    cell(1, 'A', 1, 2, 1, '1'),
    cell(2, 'A', 1, 2, 2, '2'),
    cell(3, 'A', 1, 1, 1, '3', 'Occupied'),
    cell(4, 'A', 1, 1, 2, '4'),
    cell(5, 'A', 2, 1, 1, '5'),
  ]

  // Dịch [1, 2, 4] thành [2, 3, 4] -> '3' trùng với hộp đang nuôi (slot 3 ngoài tập gán vì skippedOccupied)!
  const conflict = previewAutoNumbering(
    [all[0], all[1], all[2], all[3]],
    ['1', '2', '3', '4', '5'],
    { startFrom: 2, width: 1, order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
    false,
  )
  expect(conflict.skippedOccupied).toBe(1)
  expect(conflict.assignments.get(1)).toBe('2')
  expect(conflict.assignments.get(2)).toBe('3')
  expect(conflict.assignments.get(4)).toBe('4')
  expect(conflict.duplicates.has(2)).toBe(true)
  expect(conflict.conflictCodes).toEqual(['3'])

  // Dịch [1, 2] thành [2, 3] khi all chỉ có [1, 2] -> không trùng nội bộ.
  const shiftClean = previewAutoNumbering(
    [all[0], all[1]],
    ['1', '2'],
    { startFrom: 2, width: 1, order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
    false,
  )
  expect(shiftClean.duplicates.size).toBe(0)
})

test('nextCellInOrder nhảy đúng ô trống kế tiếp và suggestNextSlotNumber lấy max + 1', () => {
  const all = [
    cell(1, 'A', 1, 2, 1, '0001', 'Occupied'),
    cell(2, 'A', 1, 2, 2, '0002', 'Available'),
    cell(3, 'A', 1, 1, 1, '0003', 'Maintenance'),
    cell(4, 'A', 1, 1, 2, '0004', 'Available'),
  ]
  const next = nextCellInOrder(
    all,
    1,
    { startFrom: 1, width: 4, order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
    (c) => c.status === 'Available' && !!c.slotCode,
  )
  expect(next?.slotId).toBe(2)

  const nextWrap = nextCellInOrder(
    all,
    4,
    { startFrom: 1, width: 4, order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
    (c) => c.status === 'Available' && !!c.slotCode,
  )
  expect(nextWrap?.slotId).toBe(2)
  expect(suggestNextSlotNumber(['0001', '0002', '0003', '0004'])).toBe(5)
})

test('generateWizardCells sinh đúng số hộp cho đủ tổ hợp hướng/thứ tự/tiền tố/đệm 0 và bỏ đánh số', () => {
  const row = [{ rowCode: 'A', rackCount: 1, startRackNo: 1, tiersPerRack: 2, columnsPerTier: 3, rackName: 'Kệ 1' }]

  // Mặc định: Trái->Phải, Trên->Xuống, Hết hàng ngang rồi đổi tầng
  const ltrTop = generateWizardCells(row, {
    startFrom: 1, width: 1, scope: 'Farm', order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom',
  })
  expect(ltrTop.map((c) => `${c.tierNo}-${c.columnNo}:${c.slotCode}`)).toEqual([
    '2-1:1', '2-2:2', '2-3:3',
    '1-1:4', '1-2:5', '1-3:6',
  ])

  // Phải->Trái, Dưới->Lên, Hết cột dọc rồi sang cột kế, đệm 3 số + tiền tố P-
  const rtlBotCol = generateWizardCells(row, {
    startFrom: 51, width: 3, scope: 'Farm', order: 'ColFirst', horizontal: 'RightToLeft', vertical: 'BottomToTop', prefix: 'P-',
  })
  expect(rtlBotCol.map((c) => `${c.tierNo}-${c.columnNo}:${c.slotCode}`)).toEqual([
    '1-3:P-051', '2-3:P-052',
    '1-2:P-053', '2-2:P-054',
    '1-1:P-055', '2-1:P-056',
  ])

  // Tắt đánh số tự động -> slotCode = null
  const unnumbered = generateWizardCells(row, null)
  expect(unnumbered).toHaveLength(6)
  expect(unnumbered.every((c) => c.slotCode === null)).toBe(true)
})

test('suggestNextSlotNumber (có lỗ hổng và tiền tố), suggestNextRackNo và findWizardDuplicates', () => {
  // Có lỗ hổng (1, 2, 10) -> vẫn lấy max + 1 = 11, không lấp lỗ hổng
  const gapped = ['1', '2', '10', 'P-025']
  const racks = [{ rowCode: 'A', rackNo: 1, isLoose: false }, { rowCode: 'A', rackNo: 3, isLoose: false }, { rowCode: null, rackNo: 9, isLoose: true }]
  expect(suggestNextSlotNumber([])).toBe(1)
  expect(suggestNextSlotNumber(gapped)).toBe(11)
  expect(suggestNextSlotNumber(gapped, 'P-')).toBe(26)
  expect(suggestNextRackNo([], 'A')).toBe(1)
  expect(suggestNextRackNo(racks, 'A')).toBe(4)

  // Đặt số bắt đầu = 9 (nhỏ hơn 10) tạo 9, 10, 11 -> báo trùng đúng số 10
  const planned = generateWizardCells(
    [{ rowCode: 'A', rackCount: 1, startRackNo: 4, tiersPerRack: 1, columnsPerTier: 3 }],
    { startFrom: 9, width: 1, scope: 'Farm', order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
  )
  expect(findWizardDuplicates(planned, gapped)).toEqual(['10'])

  // Đặt số bắt đầu = 3 (vào lỗ hổng 3, 4, 5) -> không trùng, cho phép
  const inGap = generateWizardCells(
    [{ rowCode: 'A', rackCount: 1, startRackNo: 4, tiersPerRack: 1, columnsPerTier: 3 }],
    { startFrom: 3, width: 1, scope: 'Farm', order: 'RowFirst', horizontal: 'LeftToRight', vertical: 'TopToBottom' },
  )
  expect(findWizardDuplicates(inGap, gapped)).toEqual([])

  // Tự tăng mã hộp vừa đặt sang mã kế tiếp chưa trùng (giữ cả đệm số 0 và tiền tố)
  expect(advanceSlotCode('2', gapped)).toBe('3')
  expect(advanceSlotCode('9', gapped)).toBe('11')
  expect(advanceSlotCode('0106', gapped)).toBe('0107')
  expect(advanceSlotCode('P-024', gapped)).toBe('P-026')
})
