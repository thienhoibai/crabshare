export type BoxStatus = 'Available' | 'Occupied' | 'Maintenance'

export type BoxPhase =
  | 'Empty'
  | 'Unnumbered'
  | 'Growing'
  | 'Graded'
  | 'Allocated'
  | 'Dead'
  | 'Harvested'
  | 'Maintenance'

export interface BoxEvidenceResponse {
  id: number
  receivedAt: string
  reviewStatus: string
}

export interface BoxLayoutItem {
  slotId: number
  slotCode: string | null
  status: BoxStatus
  phase: BoxPhase
  rowCode: string | null
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
  batchCode: string | null
  crabCode: string | null
  crabCondition: string | null
  crabWeightG: number | null
  assignedAt: string | null
  deadCrabCode: string | null
  latestEvidence: BoxEvidenceResponse | null
  rackName?: string | null
}

export interface BoxLayoutStats {
  total: number
  numbered: number
  unnumbered: number
  occupied: number
  available: number
  maintenance: number
  deadWaitingRestock: number
  harvested: number
}

/** Một kệ, hoặc một nhóm 50 hộp chưa xếp kệ (isLoose: rowCode là null, rackNo là số thứ tự nhóm). */
export interface RackRef {
  rowCode: string | null
  rackNo: number
  isLoose: boolean
}

/** Một dòng trong mục lục kệ. Khi lọc theo Lô, các số đếm chỉ tính hộp của Lô; tầng và cột vẫn là khung cả kệ. */
export interface BoxRackSummary extends RackRef {
  rackName: string | null
  tiers: number
  columns: number
  total: number
  numbered: number
  occupied: number
  usable: number
  phases: Partial<Record<BoxPhase, number>>
}

/** GET /api/boxes/racks: số liệu cả trại và danh sách kệ, không kèm từng hộp. */
export interface BoxRackIndex {
  approvedSlotCapacity: number
  layoutVersion: string
  nextSlotNumber: number
  usableBoxes: number
  stats: BoxLayoutStats
  racks: BoxRackSummary[]
}

export interface BoxRack extends RackRef {
  items: BoxLayoutItem[]
}

/** GET /api/boxes/racks/paged: mỗi phần tử là trọn một kệ. */
export interface BoxRackPage {
  items: BoxRack[]
  page: number
  pageSize: number
  total: number
}

/** Vị trí một hộp (GET /api/boxes/find, /api/boxes/{id}/next-free). */
export interface BoxLocation extends RackRef {
  slotId: number
  slotCode: string
  phase: BoxPhase
}

/** Hộp đang chọn hoặc đang được làm nổi, kèm kệ chứa nó để màn hình tải đúng trang. */
export interface BoxSpot {
  slotId: number
  rack: RackRef
  /** Dữ liệu lúc bấm, dùng tạm tới khi kệ của hộp tải xong. */
  box?: BoxLayoutItem
}

/** Thay đổi của một hộp: slotCode và status chỉ gửi trường có mặt. */
export interface BoxChange {
  cell: BoxLayoutItem
  slotCode?: string | null
  status?: 'Available' | 'Maintenance'
}

export type WizardMode = 'Create' | 'Append' | 'Replace'
export type NumberScope = 'Farm' | 'Row' | 'Rack'
export type NumberOrder = 'RowFirst' | 'ColFirst'
export type HorizontalDir = 'LeftToRight' | 'RightToLeft'
export type VerticalDir = 'TopToBottom' | 'BottomToTop'

export interface WizardRowRequest {
  rowCode: string
  rackCount: number
  startRackNo: number
  tiersPerRack: number
  columnsPerTier: number
  rackName?: string | null
}

export interface RenameRackRequest {
  rowCode: string
  rackNo: number
  rackName?: string | null
  expectedLayoutVersion?: string | null
}

/** Khung lớn nhất của một kệ, khớp BoxLimits ở máy chủ. */
export const MAX_RACK_TIERS = 6
export const MAX_RACK_COLUMNS = 10

export interface ResizeRackRequest {
  rowCode: string
  rackNo: number
  tiersPerRack: number
  columnsPerTier: number
  rackName?: string | null
  autoNumber?: WizardAutoNumberRequest | null
  expectedLayoutVersion?: string | null
}

export interface WizardAutoNumberRequest {
  startFrom: number
  width: number
  scope: NumberScope
  order: NumberOrder
  horizontal: HorizontalDir
  vertical: VerticalDir
  prefix?: string | null
}

export interface WizardBoxesRequest {
  mode: WizardMode
  rows: WizardRowRequest[]
  autoNumber?: WizardAutoNumberRequest | null
  expectedLayoutVersion?: string | null
}

export interface WizardBoxesResponse {
  created: number
  total: number
  layoutVersion: string
}

export interface BulkBoxItemPatch {
  slotId: number
  updateSlotCode: boolean
  slotCode?: string | null
  status?: 'Available' | 'Maintenance' | null
}

export interface BulkUpdateBoxesRequest {
  expectedLayoutVersion?: string | null
  confirmOccupiedRename?: boolean
  updates: BulkBoxItemPatch[]
}

export interface BulkUpdateBoxesResponse {
  updated: number
  layoutVersion: string
}

export interface RemoveBoxesRequest {
  slotIds: number[]
  expectedLayoutVersion?: string | null
}

export interface RemoveBoxesResponse {
  removed: number
  layoutVersion: string
}

export interface AutoNumberOptions {
  startFrom: number
  width: number
  order: NumberOrder
  horizontal: HorizontalDir
  vertical: VerticalDir
  prefix?: string
}

export interface BulkUndoEntry {
  label: string
  before: BulkBoxItemPatch[]
  after: BulkBoxItemPatch[]
}
