// Phân trang sơ đồ 3D theo đơn vị trọn vẹn từng Kệ/Dàn (không bao giờ cắt đôi kệ).
// Hỗ trợ: ngưỡng mật độ tự thích nghi theo số hộp & chiều ngang cột, lọc theo Dãy/Trạng thái,
// và tự tìm đúng trang chứa một hộp hoặc một kệ khi tìm kiếm / thả cua liên tục.
import type { BoxLayoutItem } from '../boxTypes'

export type RacksPerPageOption = 1 | 2 | 4

export const DEFAULT_RACKS_PER_PAGE: RacksPerPageOption = 2
export const LOOSE_ROW_CODE = 'Lẻ'
export const LOOSE_RACK_CAPACITY = 50 // Khớp AUTO.columns (10) × AUTO.tiers (5) trong layout3d.ts
export const ALL_ROWS_FILTER = 'ALL'

export interface RackUnit3d {
  key: string
  rowCode: string
  rackNo: number
  isLoose: boolean
  label: string
  columns: number
  items: BoxLayoutItem[]
  slotIds: Set<number>
  matchingCount: number
}

export interface RowSummary3d {
  rowCode: string
  label: string
  rackCount: number
  boxCount: number
}

export interface RackPage3d {
  racks: RackUnit3d[]
  items: BoxLayoutItem[]
  slotIds: Set<number>
  totalBoxes: number
  matchingBoxes: number
  looseRackNos: number[]
  label: string
}

export interface RackPagingResult {
  allRacks: RackUnit3d[]
  filteredRacks: RackUnit3d[]
  rows: RowSummary3d[]
  pages: RackPage3d[]
  totalBoxes: number
  totalMatchingBoxes: number
  totalLooseRacks: number
  multiRow: boolean
  defaultPageCount: number
}

const ROW_COL_CAPS: Record<RacksPerPageOption, number> = {
  1: Number.POSITIVE_INFINITY,
  2: 26,
  4: 44,
}

const BOX_CAPS: Record<RacksPerPageOption, number> = {
  1: Number.POSITIVE_INFINITY,
  2: 200,
  4: 320,
}

export function rackUnitKey(rowCode: string, rackNo: number): string {
  return `${rowCode}|${rackNo}`
}

function compareRowCodes(a: string, b: string): number {
  if (a === LOOSE_ROW_CODE && b === LOOSE_ROW_CODE) return 0
  if (a === LOOSE_ROW_CODE) return 1
  if (b === LOOSE_ROW_CODE) return -1
  return a.localeCompare(b, 'en', { numeric: true })
}

function toRackUnit(
  rowCode: string,
  rackNo: number,
  isLoose: boolean,
  label: string,
  columns: number,
  items: BoxLayoutItem[],
  filterPhase: string,
): RackUnit3d {
  const slotIds = new Set<number>()
  let matchingCount = 0
  for (const item of items) {
    slotIds.add(item.slotId)
    if (!filterPhase || item.phase === filterPhase) matchingCount += 1
  }
  return { key: rackUnitKey(rowCode, rackNo), rowCode, rackNo, isLoose, label, columns, items, slotIds, matchingCount }
}

/** Gom danh sách hộp thành các đơn vị Kệ/Dàn nguyên vẹn (và cụm Hộp lẻ 50 hộp/cụm). */
export function groupItemsIntoRacks(
  items: readonly BoxLayoutItem[],
  filterPhase = '',
): { racks: RackUnit3d[]; totalLooseRacks: number; multiRow: boolean } {
  const positionedByRack = new Map<string, {
    rowCode: string
    rackNo: number
    rackName?: string
    maxCol: number
    items: BoxLayoutItem[]
  }>()
  const unpositioned: BoxLayoutItem[] = []
  const realRows = new Set<string>()

  for (const item of items) {
    if (item.rowCode && item.rackNo && item.tierNo && item.columnNo) {
      realRows.add(item.rowCode)
      const key = rackUnitKey(item.rowCode, item.rackNo)
      let bucket = positionedByRack.get(key)
      if (!bucket) {
        bucket = { rowCode: item.rowCode, rackNo: item.rackNo, maxCol: 1, items: [] }
        positionedByRack.set(key, bucket)
      }
      bucket.items.push(item)
      bucket.maxCol = Math.max(bucket.maxCol, item.columnNo)
      if (!bucket.rackName && item.rackName?.trim()) bucket.rackName = item.rackName.trim()
    } else {
      unpositioned.push(item)
    }
  }

  const multiRow = realRows.size > 1
  const racks: RackUnit3d[] = [...positionedByRack.values()]
    .sort((a, b) => compareRowCodes(a.rowCode, b.rowCode) || a.rackNo - b.rackNo)
    .map((bucket) => toRackUnit(
      bucket.rowCode,
      bucket.rackNo,
      false,
      bucket.rackName || (multiRow ? `Kệ ${bucket.rowCode}${bucket.rackNo}` : `Kệ ${bucket.rackNo}`),
      bucket.maxCol,
      bucket.items,
      filterPhase,
    ))

  let totalLooseRacks = 0
  if (unpositioned.length > 0) {
    const sortedLoose = [...unpositioned].sort((a, b) =>
      (a.slotCode ?? '~').localeCompare(b.slotCode ?? '~', 'en', { numeric: true }),
    )
    totalLooseRacks = Math.ceil(sortedLoose.length / LOOSE_RACK_CAPACITY)
    for (let k = 0; k < totalLooseRacks; k++) {
      const chunk = sortedLoose.slice(k * LOOSE_RACK_CAPACITY, (k + 1) * LOOSE_RACK_CAPACITY)
      const rackNo = k + 1
      racks.push(toRackUnit(
        LOOSE_ROW_CODE,
        rackNo,
        true,
        totalLooseRacks > 1 ? `Hộp lẻ ${rackNo}` : 'Hộp lẻ',
        Math.min(10, chunk.length),
        chunk,
        filterPhase,
      ))
    }
  }

  return { racks, totalLooseRacks, multiRow }
}

/** Chia danh sách Kệ thành các trang thích nghi theo số kệ tối đa, ngân sách hộp và chiều ngang cột. */
export function buildRackPages(
  racks: readonly RackUnit3d[],
  racksPerPage: RacksPerPageOption,
): RackPage3d[] {
  if (racks.length === 0) return []

  const maxBoxes = BOX_CAPS[racksPerPage]
  const maxRowCols = ROW_COL_CAPS[racksPerPage]
  const totalAllBoxes = racks.reduce((sum, r) => sum + r.items.length, 0)
  const allowMixedLoose = racks.length <= racksPerPage && totalAllBoxes <= maxBoxes

  const pages: RackPage3d[] = []
  let currentRacks: RackUnit3d[] = []
  let currentBoxes = 0
  let currentRowCols = new Map<string, number>()

  const flush = () => {
    if (currentRacks.length === 0) return
    const items: BoxLayoutItem[] = []
    const slotIds = new Set<number>()
    const looseRackNos: number[] = []
    let matchingBoxes = 0

    for (const r of currentRacks) {
      if (r.isLoose) looseRackNos.push(r.rackNo)
      for (const item of r.items) {
        items.push(item)
        slotIds.add(item.slotId)
      }
      matchingBoxes += r.matchingCount
    }

    const first = currentRacks[0]
    const last = currentRacks[currentRacks.length - 1]
    pages.push({
      racks: currentRacks,
      items,
      slotIds,
      totalBoxes: items.length,
      matchingBoxes,
      looseRackNos,
      label: currentRacks.length === 1 ? first.label : `${first.label} – ${last.label}`,
    })

    currentRacks = []
    currentBoxes = 0
    currentRowCols = new Map<string, number>()
  }

  for (const rack of racks) {
    if (currentRacks.length === 0) {
      currentRacks.push(rack)
      currentBoxes = rack.items.length
      currentRowCols.set(rack.rowCode, rack.columns)
      continue
    }

    const prevHasLoose = currentRacks.some((r) => r.isLoose)
    const prevHasPositioned = currentRacks.some((r) => !r.isLoose)
    const wouldMixLoose = (rack.isLoose && prevHasPositioned) || (!rack.isLoose && prevHasLoose)
    const nextRowCols = (currentRowCols.get(rack.rowCode) ?? 0) + rack.columns

    const fits =
      currentRacks.length < racksPerPage
      && currentBoxes + rack.items.length <= maxBoxes
      && nextRowCols <= maxRowCols
      && (!wouldMixLoose || allowMixedLoose)

    if (fits) {
      currentRacks.push(rack)
      currentBoxes += rack.items.length
      currentRowCols.set(rack.rowCode, nextRowCols)
    } else {
      flush()
      currentRacks.push(rack)
      currentBoxes = rack.items.length
      currentRowCols.set(rack.rowCode, rack.columns)
    }
  }

  flush()
  return pages
}

/** Tính đầy đủ cấu trúc phân trang 3D từ danh sách hộp, bộ lọc trạng thái, bộ lọc dãy và mật độ kệ/trang. */
export function computeRackPaging(
  items: readonly BoxLayoutItem[],
  opts: {
    filterPhase?: string
    rowFilter?: string
    racksPerPage?: RacksPerPageOption
  } = {},
): RackPagingResult {
  const filterPhase = opts.filterPhase ?? ''
  const rowFilter = opts.rowFilter ?? ALL_ROWS_FILTER
  const racksPerPage = opts.racksPerPage ?? DEFAULT_RACKS_PER_PAGE

  const { racks: grouped, totalLooseRacks, multiRow } = groupItemsIntoRacks(items, filterPhase)
  const phaseMatchedRacks = filterPhase ? grouped.filter((r) => r.matchingCount > 0) : grouped

  const rowMap = new Map<string, RowSummary3d>()
  for (const r of phaseMatchedRacks) {
    const cur = rowMap.get(r.rowCode)
    if (cur) {
      cur.rackCount += 1
      cur.boxCount += r.items.length
    } else {
      rowMap.set(r.rowCode, {
        rowCode: r.rowCode,
        label: r.isLoose ? 'Hộp lẻ' : `Dãy ${r.rowCode}`,
        rackCount: 1,
        boxCount: r.items.length,
      })
    }
  }
  const rows = [...rowMap.values()].sort((a, b) => compareRowCodes(a.rowCode, b.rowCode))

  const activeRow = rowFilter !== ALL_ROWS_FILTER && rowMap.has(rowFilter)
    ? rowFilter
    : ALL_ROWS_FILTER
  const filteredRacks = activeRow === ALL_ROWS_FILTER
    ? phaseMatchedRacks
    : phaseMatchedRacks.filter((r) => r.rowCode === activeRow)

  const pages = buildRackPages(filteredRacks, racksPerPage)
  const defaultPageCount = activeRow === ALL_ROWS_FILTER && racksPerPage === DEFAULT_RACKS_PER_PAGE
    ? pages.length
    : buildRackPages(phaseMatchedRacks, DEFAULT_RACKS_PER_PAGE).length
  const totalBoxes = phaseMatchedRacks.reduce((sum, r) => sum + r.items.length, 0)
  const totalMatchingBoxes = phaseMatchedRacks.reduce((sum, r) => sum + r.matchingCount, 0)

  return {
    allRacks: phaseMatchedRacks,
    filteredRacks,
    rows,
    pages,
    totalBoxes,
    totalMatchingBoxes,
    totalLooseRacks,
    multiRow,
    defaultPageCount,
  }
}

export function findPageIndexForSlot(pages: readonly RackPage3d[], slotId: number): number {
  return pages.findIndex((p) => p.slotIds.has(slotId))
}

export function findPageIndexForRack(pages: readonly RackPage3d[], rackKey: string): number {
  return pages.findIndex((p) => p.racks.some((r) => r.key === rackKey))
}
