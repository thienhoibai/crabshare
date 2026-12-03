import { expect, test } from '@playwright/test'
import type { BoxLayoutItem } from '../src/features/operator/boxes/boxTypes'
import {
  formatSlotNumber,
  nextCellInOrder,
  previewAutoNumbering,
  sortCellsForNumbering,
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
    all,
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
    [all[0], all[1]],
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
  expect(suggestNextSlotNumber(all)).toBe(5)
})
