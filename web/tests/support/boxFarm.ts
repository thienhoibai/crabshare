/* Trại hộp nuôi giả lập, chia trang theo kệ giống máy chủ (BoxService.Racks.cs): một kệ là một phần tử của trang, hộp chưa
   xếp kệ gom 50 hộp một nhóm đứng sau các kệ. Test chỉ cần đưa danh sách hộp. */
import type { BoxLayoutItem, BoxLocation, BoxRack, BoxRackIndex, BoxRackPage, BoxRackSummary } from '../../src/features/operator/boxes/boxTypes'
import { reply, type Api, type Call } from './app'

export interface FarmBox {
  slotCode: string
  status: string
  rowCode: string | null
  rackNo: number | null
  tierNo: number | null
  columnNo: number | null
  batchCode: string | null
  latestEvidence: { id: number; receivedAt: string; reviewStatus: string } | null
}

/** Danh sách hộp viết gọn trong test -> hộp đầy đủ như trên sơ đồ. */
export const boxItems = (all: readonly (FarmBox | BoxLayoutItem)[]): BoxLayoutItem[] => all.map((b, i) => {
  if ('phase' in b) return b
  const occupied = b.status === 'Occupied'
  return {
    slotId: i + 1,
    slotCode: b.slotCode,
    status: b.status as BoxLayoutItem['status'],
    phase: b.status === 'Maintenance' ? 'Maintenance' : occupied ? 'Growing' : 'Empty',
    rowCode: b.rowCode,
    rackNo: b.rackNo,
    tierNo: b.tierNo,
    columnNo: b.columnNo,
    batchCode: b.batchCode,
    crabCode: occupied ? `CU${b.slotCode}` : null,
    crabCondition: occupied ? 'Healthy' : null,
    crabWeightG: occupied ? 380 : null,
    assignedAt: occupied ? new Date(Date.now() - 5 * 86_400_000).toISOString() : null,
    deadCrabCode: null,
    latestEvidence: b.latestEvidence,
  }
})

const natural = (a: string | null, b: string | null) => (a ?? '~').localeCompare(b ?? '~', 'vi', { numeric: true })
const isPlaced = (b: BoxLayoutItem) => !!b.rowCode && !!b.rackNo && !!b.tierNo && !!b.columnNo

function rackGroups(all: readonly BoxLayoutItem[], batchCode?: string): BoxRack[] {
  const placed = new Map<string, BoxRack>()
  for (const b of all.filter(isPlaced)) {
    const key = `${b.rowCode}|${b.rackNo}`
    const rack = placed.get(key) ?? { rowCode: b.rowCode, rackNo: b.rackNo!, isLoose: false, items: [] }
    rack.items.push(b)
    placed.set(key, rack)
  }
  const racks = [...placed.values()].sort((a, b) => natural(a.rowCode, b.rowCode) || a.rackNo - b.rackNo)
  for (const r of racks) r.items.sort((a, b) => a.tierNo! - b.tierNo! || a.columnNo! - b.columnNo!)
  const loose = all.filter((b) => !isPlaced(b) && (!batchCode || b.batchCode === batchCode)).sort((a, b) => natural(a.slotCode, b.slotCode) || a.slotId - b.slotId)
  for (let i = 0; i < loose.length; i += 50) racks.push({ rowCode: null, rackNo: i / 50 + 1, isLoose: true, items: loose.slice(i, i + 50) })
  return racks.filter((r) => !batchCode || r.items.some((b) => b.batchCode === batchCode))
}

const isUsable = (b: BoxLayoutItem, code?: string) =>
  b.slotCode !== null && b.status !== 'Maintenance' && !b.crabCode && (!b.batchCode || b.batchCode === code)

/** GET /api/boxes/racks. */
export function rackIndexOf(all: readonly BoxLayoutItem[], { batchCode, usableFor }: { batchCode?: string; usableFor?: string } = {}): BoxRackIndex {
  const inView = (b: BoxLayoutItem) => !batchCode || b.batchCode === batchCode
  const count = (rows: readonly BoxLayoutItem[], test: (b: BoxLayoutItem) => boolean) => rows.filter(test).length
  const shown = all.filter(inView)
  const numbers = all.flatMap((b) => (b.slotCode && /^\d+$/.test(b.slotCode) ? [Number(b.slotCode)] : []))
  return {
    approvedSlotCapacity: 1_000_000,
    // Đổi mỗi khi số hộp hoặc vị trí đổi, như ComputeLayoutVersion.
    layoutVersion: `${all.length}:${all.reduce((h, b) => [...`${b.slotId}/${b.slotCode}/${b.rowCode}/${b.rackNo}/${b.tierNo}/${b.columnNo}/${b.rackName}`].reduce((x, c) => (x * 31 + c.charCodeAt(0)) % 1_000_000_007, h), 7)}`,
    nextSlotNumber: Math.max(0, ...numbers) + 1,
    usableBoxes: count(all, (b) => isUsable(b, usableFor)),
    stats: {
      total: shown.length,
      numbered: count(shown, (b) => b.slotCode !== null),
      unnumbered: count(shown, (b) => b.slotCode === null),
      occupied: count(shown, (b) => b.status === 'Occupied'),
      available: count(shown, (b) => b.status === 'Available'),
      maintenance: count(shown, (b) => b.status === 'Maintenance'),
      deadWaitingRestock: count(shown, (b) => b.phase === 'Dead'),
      harvested: count(shown, (b) => b.phase === 'Harvested'),
    },
    racks: rackGroups(all, batchCode).map(({ rowCode, rackNo, isLoose, items }): BoxRackSummary => {
      const own = items.filter(inView)
      const phases: BoxRackSummary['phases'] = {}
      for (const b of own) phases[b.phase] = (phases[b.phase] ?? 0) + 1
      return {
        rowCode, rackNo, isLoose, phases,
        rackName: items.find((b) => b.rackName?.trim())?.rackName?.trim() ?? null,
        tiers: isLoose ? 0 : Math.max(...items.map((b) => b.tierNo!)),
        columns: isLoose ? 0 : Math.max(...items.map((b) => b.columnNo!)),
        total: own.length,
        numbered: count(own, (b) => b.slotCode !== null),
        occupied: count(own, (b) => b.status === 'Occupied'),
        usable: count(own, (b) => isUsable(b, usableFor)),
      }
    }),
  }
}

/** GET /api/boxes/racks/paged. */
function rackPageOf(all: readonly BoxLayoutItem[], q: Call['query']): BoxRackPage {
  const page = Number(q.page ?? 1)
  const pageSize = Number(q.pageSize ?? 2)
  const matches = (b: BoxLayoutItem) => (!q.batchCode || b.batchCode === q.batchCode) && (!q.phase || b.phase === q.phase)
  const racks = rackGroups(all, q.batchCode)
    .filter((r) => (!q.rowCode || r.rowCode === q.rowCode) && (q.loose !== 'true' || r.isLoose) && (!q.rackNo || r.rackNo === Number(q.rackNo)))
    .filter((r) => r.items.some(matches) && (!q.usableFor || r.items.some((b) => isUsable(b, q.usableFor))))
  return { items: racks.slice((page - 1) * pageSize, page * pageSize), page, pageSize, total: racks.length }
}

const locate = (rack: BoxRack, b: BoxLayoutItem): BoxLocation =>
  ({ slotId: b.slotId, slotCode: b.slotCode!, phase: b.phase, rowCode: rack.rowCode, rackNo: rack.rackNo, isLoose: rack.isLoose })

function findIn(all: readonly BoxLayoutItem[], q: Call['query']): BoxLocation | null {
  const term = q.code.trim().toLowerCase()
  const hits = rackGroups(all, q.batchCode)
    .flatMap((r) => r.items.map((b) => locate(r, b)).filter((_, i) => !q.batchCode || r.items[i].batchCode === q.batchCode))
    .filter((b) => b.slotCode?.toLowerCase().includes(term))
  const rank = (b: BoxLocation) => (q.phase && b.phase !== q.phase ? 2 : 0) + (b.slotCode.toLowerCase() === term ? 0 : 1)
  return hits.sort((a, b) => rank(a) - rank(b))[0] ?? null
}

/** Đăng ký mọi GET của hộp nuôi. read được gọi lại ở mỗi lời gọi, nên test đổi danh sách hộp là lần tải sau thấy ngay. */
export function mockBoxFarm(api: Api, read: () => readonly (FarmBox | BoxLayoutItem)[]) {
  const items = () => boxItems(read())
  api.get('/api/boxes', ({ query }) => {
    const { status, batchCode, search } = query
    const pageSize = Number(query.pageSize ?? 50)
    const page = Number(query.page ?? 1)
    const found = items()
      .filter((b) => b.slotCode && (!status || b.status === status) && (!batchCode || b.batchCode === batchCode) && (!search || b.slotCode.toLowerCase().includes(search.toLowerCase())))
      .sort((a, b) => Number(b.slotCode === search) - Number(a.slotCode === search))
      .map(({ slotCode, status: state, rowCode, rackNo, tierNo, columnNo, batchCode: batch, latestEvidence }) => ({ slotCode, status: state, rowCode, rackNo, tierNo, columnNo, batchCode: batch, latestEvidence }))
    return { items: found.slice((page - 1) * pageSize, page * pageSize), page, pageSize, total: found.length }
  })
  api.get('/api/boxes/racks', ({ query }) => rackIndexOf(items(), query))
  api.get('/api/boxes/racks/paged', ({ query }) => rackPageOf(items(), query))
  api.get('/api/boxes/codes', () => items().flatMap((b) => b.slotCode ?? []))
  api.get('/api/boxes/find', ({ query }) => ({ box: findIn(items(), query) }))
  api.get(/^\/api\/boxes\/\d+\/next-free$/, ({ path }) => {
    const ordered = rackGroups(items()).flatMap((r) => r.items.map((b) => ({ r, b })))
    const at = ordered.findIndex(({ b }) => b.slotId === Number(path.split('/')[3]))
    if (at < 0) return reply(404, { status: 404, detail: 'Không tìm thấy hộp này trong trại.' })
    const next = [...ordered.slice(at + 1), ...ordered.slice(0, at)].find(({ b }) => b.status === 'Available' && b.slotCode && !b.batchCode)
    return { box: next ? locate(next.r, next.b) : null }
  })
}
