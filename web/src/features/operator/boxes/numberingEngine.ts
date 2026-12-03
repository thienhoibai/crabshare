import type { AutoNumberOptions, BoxLayoutItem } from './boxTypes'

const CODE_REGEX = /^[A-Za-z0-9 _-]{1,30}$/

export function isValidSlotCode(code: string): boolean {
  return CODE_REGEX.test(code.trim())
}

export function formatSlotNumber(num: number, width: number, prefix = ''): string {
  const safeNum = Math.max(1, Math.floor(num))
  const digits = width <= 1 ? String(safeNum) : String(safeNum).padStart(width, '0')
  return `${prefix.trim()}${digits}`
}

/**
 * Sắp xếp các ô được chọn theo thứ tự đánh số thực tế của kệ:
 * - RowFirst + LeftToRight: hết cột từ trái sang phải (qua nhiều kệ trong cùng dãy) rồi đổi tầng.
 * - RowFirst + RightToLeft: giống ảnh trại thật (1..5 ở kệ phải, 6..10 ở kệ trái, rồi xuống tầng dưới).
 * - ColFirst: đi hết các tầng trong một cột rồi mới sang cột kế.
 */
export function sortCellsForNumbering(cells: readonly BoxLayoutItem[], opts: AutoNumberOptions): BoxLayoutItem[] {
  const copy = [...cells]
  copy.sort((a, b) => {
    const rowCmp = (a.rowCode ?? '~').localeCompare(b.rowCode ?? '~', 'en', { numeric: true })
    if (rowCmp !== 0) return rowCmp

    const rackA = a.rackNo ?? 9999
    const rackB = b.rackNo ?? 9999
    const tierA = a.tierNo ?? 9999
    const tierB = b.tierNo ?? 9999
    const colA = a.columnNo ?? 9999
    const colB = b.columnNo ?? 9999

    const hSign = opts.horizontal === 'RightToLeft' ? -1 : 1
    const vSign = opts.vertical === 'BottomToTop' ? 1 : -1

    if (opts.order === 'ColFirst') {
      if (rackA !== rackB) return (rackA - rackB) * hSign
      if (colA !== colB) return (colA - colB) * hSign
      if (tierA !== tierB) return (tierA - tierB) * vSign
    } else {
      if (tierA !== tierB) return (tierA - tierB) * vSign
      if (rackA !== rackB) return (rackA - rackB) * hSign
      if (colA !== colB) return (colA - colB) * hSign
    }
    return a.slotId - b.slotId
  })
  return copy
}

export interface AutoNumberPreview {
  ordered: BoxLayoutItem[]
  assignments: Map<number, string>
  duplicates: Set<number>
  conflictCodes: string[]
  skippedOccupied: number
  invalidLengthIds: Set<number>
}

/**
 * Tính trước bảng gán số hộp cho các ô đang chọn và phát hiện trùng số trong toàn trại.
 * Có tính trường hợp dịch dãy số trong chính tập đang chọn (ví dụ 1..5 -> 2..6 không bị báo trùng giả).
 */
export function previewAutoNumbering(
  selectedCells: readonly BoxLayoutItem[],
  allFarmSlots: readonly BoxLayoutItem[],
  opts: AutoNumberOptions,
  includeOccupied: boolean,
): AutoNumberPreview {
  const orderedAll = sortCellsForNumbering(selectedCells, opts)
  const skippedOccupied = includeOccupied ? 0 : orderedAll.filter((c) => c.status === 'Occupied').length
  const ordered = includeOccupied ? orderedAll : orderedAll.filter((c) => c.status !== 'Occupied')

  const assignments = new Map<number, string>()
  const invalidLengthIds = new Set<number>()
  let counter = Math.max(1, Math.floor(opts.startFrom))
  for (const cell of ordered) {
    const code = formatSlotNumber(counter++, opts.width, opts.prefix ?? '')
    assignments.set(cell.slotId, code)
    if (code.length > 30 || !isValidSlotCode(code)) {
      invalidLengthIds.add(cell.slotId)
    }
  }

  // Xây dựng bản đồ mã toàn trại sau khi áp dụng bản xem trước để phát hiện trùng thật sự.
  const codeOwners = new Map<string, number[]>()
  for (const slot of allFarmSlots) {
    const nextCode = assignments.has(slot.slotId) ? assignments.get(slot.slotId)! : slot.slotCode
    if (!nextCode) continue
    const key = nextCode.trim().toLowerCase()
    const owners = codeOwners.get(key) ?? []
    owners.push(slot.slotId)
    codeOwners.set(key, owners)
  }

  const duplicates = new Set<number>()
  const conflictCodesSet = new Set<string>()
  for (const [, owners] of codeOwners) {
    if (owners.length > 1) {
      for (const id of owners) {
        if (assignments.has(id)) {
          duplicates.add(id)
          conflictCodesSet.add(assignments.get(id)!)
        }
      }
    }
  }

  return {
    ordered,
    assignments,
    duplicates,
    conflictCodes: [...conflictCodesSet],
    skippedOccupied,
    invalidLengthIds,
  }
}

/** Tìm ô kế tiếp theo thứ tự đọc chuẩn trên kệ (Trái->Phải, Trên->Xuống hoặc thứ tự cấu hình). */
export function nextCellInOrder(
  cells: readonly BoxLayoutItem[],
  currentSlotId: number,
  opts: AutoNumberOptions = {
    startFrom: 1,
    width: 1,
    order: 'RowFirst',
    horizontal: 'LeftToRight',
    vertical: 'TopToBottom',
  },
  predicate?: (cell: BoxLayoutItem) => boolean,
): BoxLayoutItem | null {
  const ordered = sortCellsForNumbering(cells, opts)
  const idx = ordered.findIndex((c) => c.slotId === currentSlotId)
  if (idx < 0) return ordered.find((c) => !predicate || predicate(c)) ?? null
  for (let i = idx + 1; i < ordered.length; i++) {
    if (!predicate || predicate(ordered[i])) return ordered[i]
  }
  for (let i = 0; i < idx; i++) {
    if (!predicate || predicate(ordered[i])) return ordered[i]
  }
  return null
}

/** Kiểm tra trùng số hộp cho một ô duy nhất trong trại. */
export function findDuplicateSlotCode(
  slotId: number,
  candidateCode: string,
  allFarmSlots: readonly BoxLayoutItem[],
): BoxLayoutItem | null {
  const key = candidateCode.trim().toLowerCase()
  if (!key) return null
  return allFarmSlots.find((s) => s.slotId !== slotId && s.slotCode?.trim().toLowerCase() === key) ?? null
}

/** Gợi ý số hộp tiếp theo chưa dùng trong trại (dùng cho Wizard chế độ Thêm kệ mới). */
export function suggestNextSlotNumber(allFarmSlots: readonly BoxLayoutItem[]): number {
  let max = 0
  for (const s of allFarmSlots) {
    if (!s.slotCode) continue
    const m = /^(\d+)$/.exec(s.slotCode.trim())
    if (m) max = Math.max(max, Number(m[1]))
  }
  return max + 1
}
