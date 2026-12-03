// Tính toán vị trí 3D của từng hộp, tái sử dụng từ CrabShare Twin (layout.ts).
// Các hộp có đủ dãy/kệ/tầng/cột đặt đúng vị trí thật; hộp chưa khai vị trí đặt gọn vào khu 'Lẻ'.
import type { BoxLayoutItem } from '../boxTypes'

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

interface Slot {
  row: string
  rack: number
  tier: number
  col: number
}

export function computeLayout3d(boxes: readonly BoxLayoutItem[]): FarmLayout {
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
    unpositioned.forEach(({ index }, k) => {
      const rackGlobal = Math.floor(k / perRack)
      const inRack = k % perRack
      slots[index] = {
        row: 'Lẻ',
        rack: rackGlobal + 1,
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
  const dims = new Map<string, { cols: number; tiers: number }>()
  for (const s of slots) {
    const d = dims.get(rackKey(s.row, s.rack)) ?? { cols: 0, tiers: 0 }
    d.cols = Math.max(d.cols, s.col)
    d.tiers = Math.max(d.tiers, s.tier)
    dims.set(rackKey(s.row, s.rack), d)
  }

  const racks: RackFrame[] = []
  const rackX = new Map<string, number>()
  let maxX = 0
  let maxTiers = 1
  rowCodes.forEach((row, ri) => {
    const rackNos = [...new Set(slots.filter((s) => s.row === row).map((s) => s.rack))].sort((a, b) => a - b)
    let x = 0
    for (const rack of rackNos) {
      const d = dims.get(rackKey(row, rack))!
      const width = d.cols * PITCH_X
      rackX.set(rackKey(row, rack), x)
      racks.push({
        rowCode: row,
        rackNo: rack,
        x0: x,
        x1: x + width,
        z: ri * ROW_PITCH,
        tiers: d.tiers,
        label: `${row}${rack}`,
      })
      maxTiers = Math.max(maxTiers, d.tiers)
      x += width + RACK_GAP
    }
    maxX = Math.max(maxX, x - RACK_GAP)
  })

  const cx = maxX / 2
  const cz = (Math.max(0, rowCodes.length - 1) * ROW_PITCH) / 2
  const positions = new Float32Array(boxes.length * 3)
  slots.forEach((s, i) => {
    const x0 = rackX.get(rackKey(s.row, s.rack))!
    positions[i * 3] = x0 + (s.col - 0.5) * PITCH_X - cx
    positions[i * 3 + 1] = BASE_Y + (s.tier - 1) * TIER_PITCH + BOX_SIZE.h / 2
    positions[i * 3 + 2] = rowCodes.indexOf(s.row) * ROW_PITCH - cz
  })
  for (const r of racks) {
    r.x0 -= cx
    r.x1 -= cx
    r.z -= cz
  }
  return {
    positions,
    racks,
    rows: rowCodes.map((rowCode, ri) => ({ rowCode, x: -cx - 0.9, z: ri * ROW_PITCH - cz })),
    size: {
      x: Math.max(maxX, 1),
      y: BASE_Y + maxTiers * TIER_PITCH + 0.3,
      z: Math.max(0, rowCodes.length - 1) * ROW_PITCH + BOX_SIZE.d,
    },
  }
}

export const RACK_GEOMETRY = { PITCH_X, TIER_PITCH, BASE_Y }
