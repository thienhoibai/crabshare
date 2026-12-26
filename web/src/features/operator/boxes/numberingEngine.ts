import type { AutoNumberOptions, BoxLayoutItem, RackRef, WizardAutoNumberRequest, WizardRowRequest } from './boxTypes'

const CODE_REGEX = /^[A-Za-z0-9 _-]{1,30}$/

const codeKey = (code: string) => code.trim().toLowerCase()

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
 * Tính trước bảng gán số hộp cho các ô đang chọn và phát hiện trùng số trong toàn trại (farmCodes: mọi số hộp đã dùng).
 * Có tính trường hợp dịch dãy số trong chính tập đang chọn (ví dụ 1..5 -> 2..6 không bị báo trùng giả).
 */
export function previewAutoNumbering(
  selectedCells: readonly BoxLayoutItem[],
  farmCodes: readonly string[],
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

  // Số cũ của chính các ô sắp đổi số được giải phóng; số nào còn lại trong trại thì coi là đã dùng.
  const taken = new Set(farmCodes.map(codeKey))
  for (const cell of ordered) if (cell.slotCode) taken.delete(codeKey(cell.slotCode))

  const duplicates = new Set<number>()
  const conflictCodesSet = new Set<string>()
  for (const [slotId, code] of assignments) {
    if (!taken.has(codeKey(code))) continue
    duplicates.add(slotId)
    conflictCodesSet.add(code)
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

/** Số hộp đã có trong trại chưa (không phân biệt hoa thường). */
export const isUsedSlotCode = (code: string, farmCodes: readonly string[]) =>
  farmCodes.some((used) => codeKey(used) === codeKey(code))

/** Gợi ý số hộp tiếp theo chưa dùng trong trại (luôn lấy max + 1, không lấp lỗ hổng). */
export function suggestNextSlotNumber(farmCodes: readonly string[], prefix = ''): number {
  const p = prefix.trim().toLowerCase()
  let max = 0
  for (const used of farmCodes) {
    let code = used.trim()
    if (p) {
      if (!code.toLowerCase().startsWith(p)) continue
      code = code.slice(p.length)
    }
    const m = /^(\d+)$/.exec(code)
    if (m) max = Math.max(max, Number(m[1]))
  }
  return max + 1
}

/** Tự tăng mã hộp vừa đặt sang mã kế tiếp chưa dùng trong trại (giữ nguyên tiền tố và độ dài đệm số 0 nếu có). */
export function advanceSlotCode(placedCode: string, farmCodes: readonly string[]): string {
  const trimmed = placedCode.trim()
  const used = new Set(farmCodes.map(codeKey))
  if (trimmed) used.add(trimmed.toLowerCase())

  const m = /^(.*?)(\d+)$/.exec(trimmed)
  if (m) {
    const prefix = m[1]
    const digits = m[2]
    const width = digits.startsWith('0') ? digits.length : 1
    let nextNum = Number(digits) + 1
    while (nextNum <= 10_000_000) {
      const candidate = `${prefix}${width <= 1 ? String(nextNum) : String(nextNum).padStart(width, '0')}`
      if (candidate.length <= 30 && !used.has(candidate.toLowerCase())) {
        return candidate
      }
      nextNum++
    }
  }

  let fallback = suggestNextSlotNumber(farmCodes)
  while (used.has(String(fallback))) fallback++
  return String(fallback)
}

/** Gợi ý số thứ tự kệ tiếp theo trong dãy mặc định (luôn lấy max + 1, không tái sử dụng số kệ đã xoá ở giữa). */
export function suggestNextRackNo(racks: readonly RackRef[], rowCode = 'A'): number {
  const target = rowCode.trim().toUpperCase()
  return Math.max(0, ...racks.filter((r) => r.rowCode?.trim().toUpperCase() === target).map((r) => r.rackNo)) + 1
}

export interface PlannedWizardCell {
  rowCode: string
  rackNo: number
  tierNo: number
  columnNo: number
  slotCode: string | null
  rackName?: string | null
  sequenceIndex: number
}

/**
 * Hàm thuần sinh danh sách ô + số hộp dự kiến — khớp 100% logic BoxService.GenerateWizardCells ở backend.
 * Dùng chung cho cả Live Preview (2D/3D) và kiểm tra trùng trước khi bấm Xác nhận.
 */
export function generateWizardCells(
  rows: readonly WizardRowRequest[],
  auto: WizardAutoNumberRequest | null,
): PlannedWizardCell[] {
  const result: PlannedWizardCell[] = []
  let counter = auto ? Math.max(1, Math.floor(auto.startFrom)) : 1
  let seq = 0

  const prefixFor = (rowCode: string, rackNo: number | null) => {
    if (!auto) return ''
    const custom = (auto.prefix ?? '').trim()
    if (auto.scope === 'Row') return custom ? `${custom}${rowCode}-` : `${rowCode}-`
    if (auto.scope === 'Rack') return custom ? `${custom}${rowCode}${rackNo}-` : `${rowCode}${rackNo}-`
    return custom
  }

  for (const row of rows) {
    const rowCode = row.rowCode.trim()
    const rackName = row.rackName?.trim() || null
    if (auto?.scope === 'Row') counter = Math.max(1, Math.floor(auto.startFrom))

    const racks = Array.from({ length: Math.max(0, row.rackCount) }, (_, i) => row.startRackNo + i)
    const orderedRacks = auto?.horizontal === 'RightToLeft' ? [...racks].reverse() : racks
    const tiers = Array.from({ length: Math.max(0, row.tiersPerRack) }, (_, i) => i + 1)
    const orderedTiers = auto?.vertical === 'BottomToTop' ? tiers : [...tiers].reverse()
    const cols = Array.from({ length: Math.max(0, row.columnsPerTier) }, (_, i) => i + 1)
    const orderedCols = auto?.horizontal === 'RightToLeft' ? [...cols].reverse() : cols

    if (!auto) {
      for (const rackNo of racks) {
        for (const tierNo of tiers) {
          for (const columnNo of cols) {
            result.push({ rowCode, rackNo, tierNo, columnNo, slotCode: null, rackName, sequenceIndex: seq++ })
          }
        }
      }
      continue
    }

    if (auto.scope === 'Rack') {
      for (const rackNo of orderedRacks) {
        counter = Math.max(1, Math.floor(auto.startFrom))
        const p = prefixFor(rowCode, rackNo)
        if (auto.order === 'ColFirst') {
          for (const columnNo of orderedCols)
            for (const tierNo of orderedTiers)
              result.push({ rowCode, rackNo, tierNo, columnNo, slotCode: formatSlotNumber(counter++, auto.width, p), rackName, sequenceIndex: seq++ })
        } else {
          for (const tierNo of orderedTiers)
            for (const columnNo of orderedCols)
              result.push({ rowCode, rackNo, tierNo, columnNo, slotCode: formatSlotNumber(counter++, auto.width, p), rackName, sequenceIndex: seq++ })
        }
      }
    } else {
      const p = prefixFor(rowCode, null)
      if (auto.order === 'ColFirst') {
        for (const rackNo of orderedRacks)
          for (const columnNo of orderedCols)
            for (const tierNo of orderedTiers)
              result.push({ rowCode, rackNo, tierNo, columnNo, slotCode: formatSlotNumber(counter++, auto.width, p), rackName, sequenceIndex: seq++ })
      } else {
        for (const tierNo of orderedTiers)
          for (const rackNo of orderedRacks)
            for (const columnNo of orderedCols)
              result.push({ rowCode, rackNo, tierNo, columnNo, slotCode: formatSlotNumber(counter++, auto.width, p), rackName, sequenceIndex: seq++ })
      }
    }
  }
  return result
}

/** Kiểm tra dải số dự kiến của wizard có bị trùng với các hộp đã tồn tại trong trại không. */
export function findWizardDuplicates(
  planned: readonly PlannedWizardCell[],
  farmCodes: readonly string[],
): string[] {
  const existingSet = new Set(farmCodes.map(codeKey))
  const seen = new Set<string>()
  const duplicates: string[] = []
  for (const cell of planned) {
    if (!cell.slotCode) continue
    const key = cell.slotCode.trim().toLowerCase()
    if (existingSet.has(key) || seen.has(key)) {
      duplicates.push(cell.slotCode)
    }
    seen.add(key)
  }
  return duplicates
}

/** Chuyển kết quả generateWizardCells sang BoxLayoutItem[] để dùng chung với Rack3DView (Twin). */
export function toPreviewLayoutItems(planned: readonly PlannedWizardCell[]): BoxLayoutItem[] {
  return planned.map((cell, idx) => ({
    slotId: -(idx + 1),
    slotCode: cell.slotCode,
    status: 'Available',
    phase: cell.slotCode ? 'Empty' : 'Unnumbered',
    rowCode: cell.rowCode,
    rackNo: cell.rackNo,
    rackName: cell.rackName ?? null,
    tierNo: cell.tierNo,
    columnNo: cell.columnNo,
    batchCode: null,
    crabCode: null,
    crabCondition: null,
    crabWeightG: null,
    assignedAt: null,
    deadCrabCode: null,
    latestEvidence: null,
  }))
}
