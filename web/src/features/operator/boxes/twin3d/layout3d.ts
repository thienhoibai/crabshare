// Tính toán vị trí 3D của từng hộp, tái sử dụng từ CrabShare Twin (layout.ts).
// Các hộp có đủ dãy/kệ/tầng/cột đặt đúng vị trí thật; hộp chưa khai vị trí đặt gọn vào khu 'Lẻ'.
import { MAX_RACK_COLUMNS, MAX_RACK_TIERS, type BoxLayoutItem } from '../boxTypes'

export const BOX_SIZE = { w: 0.43, h: 0.17, d: 0.4 }
const PITCH_X = 0.47
const TIER_PITCH = 0.25
const BASE_Y = 0.22
const RACK_GAP = 0.8
const ROW_PITCH = 1.9
const AUTO = { columns: 10, tiers: 5, racksPerRow: 4 }

export interface RackFrame {
  rowCode: string
  rackNo: number
  x0: number
  x1: number
  z: number
  tiers: number
  label: string
}

export interface FarmLayout {
  positions: Float32Array
  racks: RackFrame[]
  rows: { rowCode: string; x: number; z: number }[]
  size: { x: number; y: number; z: number }
}

export interface GhostSlot3d {
  rowCode: string
  rackNo: number
  rackName: string
  tierNo: number
  columnNo: number
  kind: 'gap' | 'col-expand' | 'tier-expand'
  x: number
  y: number
  z: number
}

interface Slot {
  row: string
  rack: number
  tier: number
  col: number
}

export interface Layout3dOptions {
  /** Số thứ tự thật của cụm Hộp lẻ chứa từng hộp (theo slotId): trang có thể chỉ có cụm 1 và 3 khi lọc bỏ cụm 2. */
  looseRackOf?: ReadonlyMap<number, number>
  /** Tổng số cụm Hộp lẻ toàn trại để giữ nhãn "Hộp lẻ 2" thay vì "Hộp lẻ". */
  totalLooseRacks?: number
  /** Trại có nhiều Dãy thật (> 1) -> luôn giữ tiền tố dãy trên nhãn kệ (Kệ A1, Kệ B1) và biển Dãy. */
  multiRow?: boolean
}

export function computeLayout3d(boxes: readonly BoxLayoutItem[], options?: Layout3dOptions): FarmLayout {
  const slots: Slot[] = new Array(boxes.length)
  const unpositioned: { box: BoxLayoutItem; index: number }[] = []

  boxes.forEach((b, i) => {
    if (b.rowCode && b.rackNo && b.tierNo && b.columnNo) {
      slots[i] = { row: b.rowCode, rack: b.rackNo, tier: b.tierNo, col: b.columnNo }
    } else {
      unpositioned.push({ box: b, index: i })
    }
  })

  if (unpositioned.length > 0) {
    unpositioned.sort((a, b) =>
      (a.box.slotCode ?? '~').localeCompare(b.box.slotCode ?? '~', 'en', { numeric: true }),
    )
    const perRack = AUTO.columns * AUTO.tiers
    const placedInRack = new Map<number, number>()
    unpositioned.forEach(({ box, index }, k) => {
      const rack = options?.looseRackOf?.get(box.slotId) ?? Math.floor(k / perRack) + 1
      const inRack = placedInRack.get(rack) ?? 0
      placedInRack.set(rack, inRack + 1)
      slots[index] = {
        row: 'Lẻ',
        rack,
        tier: Math.floor(inRack / AUTO.columns) + 1,
        col: (inRack % AUTO.columns) + 1,
      }
    })
  }

  const rowCodes = [...new Set(slots.map((s) => s.row))].sort((a, b) => {
    if (a === 'Lẻ') return 1
    if (b === 'Lẻ') return -1
    return a.localeCompare(b, 'en', { numeric: true })
  })

  const rackKey = (row: string, rack: number) => `${row}|${rack}`
  const dims = new Map<string, { cols: number; tiers: number; rackName?: string }>()
  for (let i = 0; i < slots.length; i++) {
    const s = slots[i]
    const b = boxes[i]
    const d = dims.get(rackKey(s.row, s.rack)) ?? { cols: 0, tiers: 0 }
    d.cols = Math.max(d.cols, s.col)
    d.tiers = Math.max(d.tiers, s.tier)
    if (!d.rackName && b.rackName?.trim()) d.rackName = b.rackName.trim()
    dims.set(rackKey(s.row, s.rack), d)
  }

  const isMultiRow = Boolean(options?.multiRow) || rowCodes.filter((r) => r !== 'Lẻ').length > 1
  const racks: RackFrame[] = []
  const rackX = new Map<string, number>()
  const rowMeta: { rowCode: string; x: number; z: number }[] = []
  let maxRowWidth = 0
  let maxTiers = 1
  const cz = (Math.max(0, rowCodes.length - 1) * ROW_PITCH) / 2

  // Căn giữa từng dãy quanh trục X = 0 để không bị lệch khi các dãy có chiều dài khác nhau.
  rowCodes.forEach((row, ri) => {
    const rackNos = [...new Set(slots.filter((s) => s.row === row).map((s) => s.rack))].sort((a, b) => a - b)
    let totalW = 0
    for (const rack of rackNos) {
      totalW += dims.get(rackKey(row, rack))!.cols * PITCH_X
    }
    totalW += Math.max(0, rackNos.length - 1) * RACK_GAP
    maxRowWidth = Math.max(maxRowWidth, totalW)

    let x = -totalW / 2
    const z = ri * ROW_PITCH - cz
    for (const rack of rackNos) {
      const d = dims.get(rackKey(row, rack))!
      const width = d.cols * PITCH_X
      rackX.set(rackKey(row, rack), x)
      const label = row === 'Lẻ'
        ? ((options?.totalLooseRacks ?? rackNos.length) > 1 ? `Hộp lẻ ${rack}` : 'Hộp lẻ')
        : (d.rackName || (isMultiRow ? `Kệ ${row}${rack}` : `Kệ ${rack}`))
      racks.push({
        rowCode: row,
        rackNo: rack,
        x0: x,
        x1: x + width,
        z,
        tiers: d.tiers,
        label,
      })
      maxTiers = Math.max(maxTiers, d.tiers)
      x += width + RACK_GAP
    }
    if (isMultiRow && row !== 'Lẻ') {
      rowMeta.push({ rowCode: row, x: -totalW / 2 - 0.55, z })
    }
  })

  const positions = new Float32Array(boxes.length * 3)
  slots.forEach((s, i) => {
    const x0 = rackX.get(rackKey(s.row, s.rack))!
    positions[i * 3] = x0 + (s.col - 0.5) * PITCH_X
    positions[i * 3 + 1] = BASE_Y + (s.tier - 1) * TIER_PITCH + BOX_SIZE.h / 2
    positions[i * 3 + 2] = rowCodes.indexOf(s.row) * ROW_PITCH - cz
  })

  return {
    positions,
    racks,
    rows: rowMeta,
    size: {
      x: Math.max(maxRowWidth, 1),
      y: BASE_Y + maxTiers * TIER_PITCH + 0.3,
      z: Math.max(0, rowCodes.length - 1) * ROW_PITCH + BOX_SIZE.d,
    },
  }
}

export const RACK_GEOMETRY = { PITCH_X, TIER_PITCH, BASE_Y }

/**
 * Tính danh sách ô Ghost (+) trên kệ 3D khi bật chế độ đặt hộp lẻ:
 * - Ô trống khuyết bên trong khung kệ (kind = 'gap')
 * - Ô mở rộng thêm 1 cột ở rìa phải mỗi tầng nếu kệ chưa đủ MAX_RACK_COLUMNS (kind = 'col-expand')
 * - Ô mở rộng lên tầng mới trên đỉnh kệ nếu kệ chưa đủ MAX_RACK_TIERS (kind = 'tier-expand')
 */
export function computeGhostSlots3d(
  layout: FarmLayout,
  allFarmSlots: readonly BoxLayoutItem[],
): { slots: GhostSlot3d[]; positions: Float32Array } {
  const occupied = new Set<string>()
  for (const s of allFarmSlots) {
    if (s.rowCode && s.rackNo && s.tierNo && s.columnNo) {
      occupied.add(`${s.rowCode}:${s.rackNo}:${s.tierNo}:${s.columnNo}`)
    }
  }

  const slots: GhostSlot3d[] = []
  for (const r of layout.racks) {
    if (r.rowCode === 'Lẻ') continue
    const cols = Math.max(1, Math.round((r.x1 - r.x0) / PITCH_X))

    for (let tierNo = r.tiers; tierNo >= 1; tierNo--) {
      for (let columnNo = 1; columnNo <= cols; columnNo++) {
        if (occupied.has(`${r.rowCode}:${r.rackNo}:${tierNo}:${columnNo}`)) continue
        slots.push({
          rowCode: r.rowCode,
          rackNo: r.rackNo,
          rackName: r.label,
          tierNo,
          columnNo,
          kind: 'gap',
          x: r.x0 + (columnNo - 0.5) * PITCH_X,
          y: BASE_Y + (tierNo - 1) * TIER_PITCH + BOX_SIZE.h / 2,
          z: r.z,
        })
      }
    }

    if (cols < MAX_RACK_COLUMNS) {
      const expandCol = cols + 1
      for (let tierNo = r.tiers; tierNo >= 1; tierNo--) {
        if (occupied.has(`${r.rowCode}:${r.rackNo}:${tierNo}:${expandCol}`)) continue
        slots.push({
          rowCode: r.rowCode,
          rackNo: r.rackNo,
          rackName: r.label,
          tierNo,
          columnNo: expandCol,
          kind: 'col-expand',
          x: r.x0 + (expandCol - 0.5) * PITCH_X,
          y: BASE_Y + (tierNo - 1) * TIER_PITCH + BOX_SIZE.h / 2,
          z: r.z,
        })
      }
    }

    if (r.tiers < MAX_RACK_TIERS) {
      const expandTier = r.tiers + 1
      if (!occupied.has(`${r.rowCode}:${r.rackNo}:${expandTier}:1`)) {
        slots.push({
          rowCode: r.rowCode,
          rackNo: r.rackNo,
          rackName: r.label,
          tierNo: expandTier,
          columnNo: 1,
          kind: 'tier-expand',
          x: r.x0 + 0.5 * PITCH_X,
          y: BASE_Y + (expandTier - 1) * TIER_PITCH + BOX_SIZE.h / 2,
          z: r.z,
        })
      }
    }
  }

  const positions = new Float32Array(slots.length * 3)
  slots.forEach((g, idx) => {
    positions[idx * 3] = g.x
    positions[idx * 3 + 1] = g.y
    positions[idx * 3 + 2] = g.z
  })

  return { slots, positions }
}
