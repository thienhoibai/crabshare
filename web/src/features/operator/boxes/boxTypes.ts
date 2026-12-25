export type BoxStatus = 'Available' | 'Occupied' | 'Maintenance'

export type BoxPhase =
  | 'Empty'
  | 'Unnumbered'
  | 'Growing'
  | 'Graded'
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
  /** Con cua đang chờ kết luận: DeathReport (người kiểm) hoặc MissingCrab (Quản trị viên). */
  pendingCheck?: string | null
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

export interface BoxLayoutResponse {
  approvedSlotCapacity: number
  layoutVersion: string
  stats: BoxLayoutStats
  items: BoxLayoutItem[]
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
