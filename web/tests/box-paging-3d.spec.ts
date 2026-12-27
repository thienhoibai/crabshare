import { expect, test } from '@playwright/test'
import type { BoxLayoutItem } from '../src/features/operator/boxes/boxTypes'
import { computeLayout3d } from '../src/features/operator/boxes/twin3d/layout3d'
import { rackUnitKey } from '../src/features/operator/boxes/racks'
import { ALL_ROWS_FILTER, computeRackPaging, findPageIndexForRack } from '../src/features/operator/boxes/twin3d/paging3d'
import { rackIndexOf } from './support/boxFarm'

function makeBox(
  slotId: number,
  rowCode: string | null,
  rackNo: number | null,
  tierNo: number | null,
  columnNo: number | null,
  slotCode: string | null,
  phase: BoxLayoutItem['phase'] = 'Empty',
): BoxLayoutItem {
  return {
    slotId,
    slotCode,
    status: phase === 'Growing' ? 'Occupied' : phase === 'Maintenance' ? 'Maintenance' : 'Available',
    phase,
    rowCode,
    rackNo,
    tierNo,
    columnNo,
    batchCode: null,
    crabCode: phase === 'Growing' ? `CU-${slotId}` : null,
    crabCondition: phase === 'Growing' ? 'Healthy' : null,
    crabWeightG: null,
    assignedAt: null,
    deadCrabCode: phase === 'Dead' ? `DEAD-${slotId}` : null,
    latestEvidence: null,
  }
}

function makeFarmBoxes(racks: number, cols: number, tiers: number, rowCode = 'A', startId = 1): BoxLayoutItem[] {
  const out: BoxLayoutItem[] = []
  let id = startId
  for (let r = 1; r <= racks; r++) {
    for (let t = 1; t <= tiers; t++) {
      for (let c = 1; c <= cols; c++) {
        out.push(makeBox(id, rowCode, r, t, c, String(id).padStart(4, '0')))
        id++
      }
    }
  }
  return out
}

test('trại 1.000 hộp (20 kệ × 10×5) phân trang nguyên kệ theo mật độ 1 / 2 / 4 kệ và không cắt đôi kệ', () => {
  const farm = rackIndexOf(makeFarmBoxes(20, 10, 5)).racks

  const p2 = computeRackPaging(farm, { racksPerPage: 2 })
  expect(p2.allRacks).toHaveLength(20)
  expect(p2.pages).toHaveLength(10)
  expect(p2.pages[0].label).toBe('Kệ 1 – Kệ 2')
  expect(p2.pages[0].totalBoxes).toBe(100)
  expect(p2.pages[9].label).toBe('Kệ 19 – Kệ 20')
  expect(p2.pages[9].totalBoxes).toBe(100)
  expect(findPageIndexForRack(p2.pages, rackUnitKey('A', 19))).toBe(9)

  const p1 = computeRackPaging(farm, { racksPerPage: 1 })
  expect(p1.pages).toHaveLength(20)
  expect(p1.pages[0].label).toBe('Kệ 1')
  expect(p1.pages[19].label).toBe('Kệ 20')

  const p4 = computeRackPaging(farm, { racksPerPage: 4 })
  expect(p4.pages).toHaveLength(5)
  expect(p4.pages[0].label).toBe('Kệ 1 – Kệ 4')
  expect(p4.pages[0].totalBoxes).toBe(200)
  expect(p4.pages[4].label).toBe('Kệ 17 – Kệ 20')
})

test('kệ quá rộng (20 cột × 5 tầng) tự giới hạn còn 1 kệ/trang ở chế độ 2 kệ và kệ đơn 750 ô không bao giờ bị xé lẻ', () => {
  const wideFarm = rackIndexOf(makeFarmBoxes(10, 20, 5)).racks
  const p2 = computeRackPaging(wideFarm, { racksPerPage: 2 })
  expect(p2.pages).toHaveLength(10)
  expect(p2.pages.every((p) => p.racks.length === 1 && p.totalBoxes === 100)).toBe(true)

  const p4 = computeRackPaging(wideFarm, { racksPerPage: 4 })
  expect(p4.pages).toHaveLength(5)
  expect(p4.pages.every((p) => p.racks.length === 2 && p.totalBoxes === 200)).toBe(true)

  const giantRack = rackIndexOf(makeFarmBoxes(1, 50, 15)).racks
  const giantPaging = computeRackPaging(giantRack, { racksPerPage: 2 })
  expect(giantPaging.pages).toHaveLength(1)
  expect(giantPaging.pages[0].totalBoxes).toBe(750)
})

test('1.000 hộp lẻ chưa xếp kệ tự gom thành 20 cụm Hộp lẻ và giữ đúng số cụm khi dựng layout 3D từng trang', () => {
  const loose: BoxLayoutItem[] = Array.from({ length: 1000 }, (_, i) =>
    makeBox(i + 1, null, null, null, null, String(i + 1).padStart(4, '0')),
  )
  const paged = computeRackPaging(rackIndexOf(loose).racks, { racksPerPage: 2 })
  expect(paged.totalLooseRacks).toBe(20)
  expect(paged.pages).toHaveLength(10)
  expect(paged.pages[9].label).toBe('Hộp lẻ 19 – Hộp lẻ 20')
  expect(paged.pages[9].racks.map((r) => r.rackNo)).toEqual([19, 20])

  const lastPage = loose.slice(900)
  const layout = computeLayout3d(lastPage, {
    looseRackOf: new Map(lastPage.map((b, i) => [b.slotId, i < 50 ? 19 : 20])),
    totalLooseRacks: paged.totalLooseRacks,
  })
  expect(layout.racks.map((r) => r.label)).toEqual(['Hộp lẻ 19', 'Hộp lẻ 20'])
})

test('lọc trạng thái nhảy cóc cụm Hộp lẻ (1 và 3, bỏ qua 2) vẫn giữ đúng số cụm 1 và 3 trên 3D', () => {
  const loose: BoxLayoutItem[] = Array.from({ length: 150 }, (_, i) =>
    makeBox(i + 1, null, null, null, null, String(i + 1).padStart(4, '0'), i === 5 || i === 120 ? 'Dead' : 'Empty'),
  )
  const paged = computeRackPaging(rackIndexOf(loose).racks, { filterPhase: 'Dead', racksPerPage: 2 })
  expect(paged.pages).toHaveLength(1)
  expect(paged.pages[0].racks.map((r) => r.rackNo)).toEqual([1, 3])
  expect(paged.pages[0].label).toBe('Hộp lẻ 1 – Hộp lẻ 3')

  const shown = [...loose.slice(0, 50), ...loose.slice(100)]
  const layout = computeLayout3d(shown, {
    looseRackOf: new Map(shown.map((b, i) => [b.slotId, i < 50 ? 1 : 3])),
    totalLooseRacks: paged.totalLooseRacks,
  })
  expect(layout.racks.map((r) => ({ rackNo: r.rackNo, label: r.label }))).toEqual([
    { rackNo: 1, label: 'Hộp lẻ 1' },
    { rackNo: 3, label: 'Hộp lẻ 3' },
  ])
})

test('hỗ trợ nhiều Dãy, giữ tiền tố Dãy trong 3D khi cắt trang và lọc trạng thái giữ nguyên khung kệ có hộp khớp', () => {
  const rowA = makeFarmBoxes(4, 10, 5, 'A', 1)
  const rowB = makeFarmBoxes(4, 10, 5, 'B', 201)
  rowB[10] = { ...rowB[10], phase: 'Dead', deadCrabCode: 'DEAD-1' }
  const all = rackIndexOf([...rowA, ...rowB]).racks

  const byRow = computeRackPaging(all, { rowFilter: 'B', racksPerPage: 2 })
  expect(byRow.multiRow).toBe(true)
  expect(byRow.rows.map((r) => r.rowCode)).toEqual(['A', 'B'])
  expect(byRow.pages).toHaveLength(2)
  expect(byRow.pages[0].label).toBe('Kệ B1 – Kệ B2')

  const layoutB = computeLayout3d(rowB.slice(0, 100), { multiRow: byRow.multiRow })
  expect(layoutB.racks.map((r) => r.label)).toEqual(['Kệ B1', 'Kệ B2'])
  expect(layoutB.rows.map((r) => r.rowCode)).toEqual(['B'])

  const deadOnly = computeRackPaging(all, { filterPhase: 'Dead', rowFilter: ALL_ROWS_FILTER, racksPerPage: 2 })
  expect(deadOnly.allRacks).toHaveLength(1)
  expect(deadOnly.allRacks[0].key).toBe('B|1')
  expect(deadOnly.pages).toHaveLength(1)
  expect(deadOnly.pages[0].totalBoxes).toBe(50)
  expect(deadOnly.pages[0].matchingBoxes).toBe(1)
})
