// Phân trang sơ đồ 3D theo đơn vị trọn vẹn từng Kệ/Dàn (không bao giờ cắt đôi kệ).
// Trang tính từ mục lục kệ (GET /api/boxes/racks) và khớp từng trang của GET /api/boxes/racks/paged: cùng thứ tự kệ,
// cùng bộ lọc, cùng số kệ mỗi trang. Nhờ vậy web biết một kệ nằm ở trang nào mà không cần tải hộp của các kệ khác.
import type { BoxPhase, BoxRackSummary, RackRef } from '../boxTypes'
import { LOOSE_ROW_CODE, rackKeyOf, rackNamer } from '../racks'

export type RacksPerPageOption = 1 | 2 | 4

export const DEFAULT_RACKS_PER_PAGE: RacksPerPageOption = 2
export const ALL_ROWS_FILTER = 'ALL'

export interface RackUnit3d extends RackRef {
  key: string
  /** Mã dãy để vẽ; nhóm hộp lẻ là 'Lẻ'. */
  row: string
  label: string
  columns: number
  boxCount: number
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
  totalBoxes: number
  matchingBoxes: number
  label: string
}

export interface RackPagingResult {
  allRacks: RackUnit3d[]
  filteredRacks: RackUnit3d[]
  rows: RowSummary3d[]
  /** Dãy đang lọc; dãy không còn kệ nào thì quay về mọi dãy. */
  activeRow: string
  pages: RackPage3d[]
  /** Số kệ thật sự của mỗi trang, nhỏ hơn lựa chọn của người dùng khi kệ quá lớn. */
  pageSize: RacksPerPageOption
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

/** Số kệ mỗi trang vừa khung nhìn: kệ quá rộng hoặc quá nhiều hộp thì hạ 4 → 2 → 1, áp dụng cho mọi trang để khớp cách cắt trang của máy chủ. */
function fitPageSize(racks: readonly RackUnit3d[], choice: RacksPerPageOption): RacksPerPageOption {
  const boxes = Math.max(0, ...racks.map((r) => r.boxCount))
  const columns = Math.max(0, ...racks.map((r) => r.columns))
  const fits = (size: RacksPerPageOption) => size <= choice && size * boxes <= BOX_CAPS[choice] && size * columns <= ROW_COL_CAPS[choice]
  return ([4, 2] as const).find(fits) ?? 1
}

/** Tính đầy đủ cấu trúc phân trang 3D từ mục lục kệ, bộ lọc trạng thái, bộ lọc dãy và số kệ mỗi trang. */
export function computeRackPaging(
  racks: readonly BoxRackSummary[],
  opts: {
    filterPhase?: string
    rowFilter?: string
    racksPerPage?: RacksPerPageOption
    /** Đếm mọi hộp của kệ, hay chỉ hộp còn nhận được cua. */
    countBy?: 'total' | 'usable'
  } = {},
): RackPagingResult {
  const { filterPhase = '', rowFilter = ALL_ROWS_FILTER, racksPerPage = DEFAULT_RACKS_PER_PAGE, countBy = 'total' } = opts

  const multiRow = new Set(racks.filter((r) => !r.isLoose).map((r) => r.rowCode)).size > 1
  const totalLooseRacks = racks.filter((r) => r.isLoose).length
  const nameOf = rackNamer(racks)
  const units = racks.map((r): RackUnit3d => ({
    key: rackKeyOf(r),
    rowCode: r.rowCode,
    rackNo: r.rackNo,
    isLoose: r.isLoose,
    row: r.isLoose ? LOOSE_ROW_CODE : r.rowCode ?? '',
    label: nameOf(r),
    columns: r.isLoose ? Math.min(10, r[countBy]) : r.columns,
    boxCount: r[countBy],
    matchingCount: filterPhase ? r.phases[filterPhase as BoxPhase] ?? 0 : r[countBy],
  }))
  const allRacks = filterPhase ? units.filter((r) => r.matchingCount > 0) : units

  const rowMap = new Map<string, RowSummary3d>()
  for (const r of allRacks) {
    const row = rowMap.get(r.row) ?? { rowCode: r.row, label: r.isLoose ? 'Hộp lẻ' : `Dãy ${r.row}`, rackCount: 0, boxCount: 0 }
    row.rackCount += 1
    row.boxCount += r.boxCount
    rowMap.set(r.row, row)
  }

  const activeRow = rowMap.has(rowFilter) ? rowFilter : ALL_ROWS_FILTER
  const filteredRacks = activeRow === ALL_ROWS_FILTER ? allRacks : allRacks.filter((r) => r.row === activeRow)

  const pageSize = fitPageSize(filteredRacks, racksPerPage)
  const pages: RackPage3d[] = []
  for (let i = 0; i < filteredRacks.length; i += pageSize) {
    const shown = filteredRacks.slice(i, i + pageSize)
    pages.push({
      racks: shown,
      totalBoxes: shown.reduce((sum, r) => sum + r.boxCount, 0),
      matchingBoxes: shown.reduce((sum, r) => sum + r.matchingCount, 0),
      label: shown.length === 1 ? shown[0].label : `${shown[0].label} – ${shown[shown.length - 1].label}`,
    })
  }

  return {
    allRacks,
    filteredRacks,
    rows: [...rowMap.values()],
    activeRow,
    pages,
    pageSize,
    totalBoxes: allRacks.reduce((sum, r) => sum + r.boxCount, 0),
    totalMatchingBoxes: allRacks.reduce((sum, r) => sum + r.matchingCount, 0),
    totalLooseRacks,
    multiRow,
    defaultPageCount: Math.ceil(allRacks.length / fitPageSize(allRacks, DEFAULT_RACKS_PER_PAGE)),
  }
}

export function findPageIndexForRack(pages: readonly RackPage3d[], rackKey: string): number {
  return pages.findIndex((p) => p.racks.some((r) => r.key === rackKey))
}
