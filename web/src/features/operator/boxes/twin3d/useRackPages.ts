import { useEffect, useMemo, useRef, useState } from 'react'
import { useGet } from '../../../../shared/api/hooks'
import type { RackScope } from '../boxQueries'
import type { BoxLayoutItem, BoxRackPage, BoxRackSummary, RackRef } from '../boxTypes'
import { LOOSE_ROW_CODE } from '../racks'
import type { Layout3dOptions } from './layout3d'
import { ALL_ROWS_FILTER, DEFAULT_RACKS_PER_PAGE, computeRackPaging, findPageIndexForRack, type RacksPerPageOption } from './paging3d'

export interface RackTarget {
  rackKey: string
  /** Đổi khi cần nhảy lại, kể cả khi vẫn là kệ cũ (tìm lại cùng một hộp). */
  token: string
}

interface Options extends RackScope {
  filterPhase?: string
  countBy?: 'total' | 'usable'
  /** Kệ chứa hộp vừa tìm, vừa chọn: tự nhảy tới trang của kệ đó. */
  target?: RackTarget | null
}

/** Chia trang sơ đồ theo kệ: tính trang từ mục lục, chỉ tải hộp của các kệ trên trang đang xem. */
export function useRackPages(racks: readonly BoxRackSummary[], { batchCode, usableFor, filterPhase = '', countBy, target }: Options) {
  const [racksPerPage, setRacksPerPage] = useState<RacksPerPageOption>(DEFAULT_RACKS_PER_PAGE)
  const [rowFilter, setRowFilter] = useState<string>(ALL_ROWS_FILTER)
  const [pageIndex, setPageIndex] = useState(0)
  const [pickedRackKey, setPickedRackKey] = useState<string | null>(null)
  const [rackFocus, setRackFocus] = useState<{ rowCode: string; rackNo: number; token: number } | null>(null)

  const paging = useMemo(
    () => computeRackPaging(racks, { filterPhase, rowFilter, racksPerPage, countBy }),
    [racks, filterPhase, rowFilter, racksPerPage, countBy],
  )
  const index = Math.min(pageIndex, Math.max(0, paging.pages.length - 1))
  const page = paging.pages[index] ?? null
  const row = paging.activeRow === ALL_ROWS_FILTER ? undefined : paging.activeRow

  const query = useGet<BoxRackPage>(page && '/api/boxes/racks/paged', {
    batchCode, usableFor, phase: filterPhase,
    rowCode: row === LOOSE_ROW_CODE ? undefined : row, loose: row === LOOSE_ROW_CODE || undefined,
    page: index + 1, pageSize: paging.pageSize,
  })
  const shown = query.data?.items
  const items = useMemo<BoxLayoutItem[]>(() => shown?.flatMap((r) => r.items) ?? [], [shown])
  const frame = useMemo<Layout3dOptions>(() => ({
    looseRackOf: new Map(shown?.filter((r) => r.isLoose).flatMap((r) => r.items.map((b) => [b.slotId, r.rackNo] as const))),
    totalLooseRacks: paging.totalLooseRacks,
    multiRow: paging.multiRow,
  }), [shown, paging.totalLooseRacks, paging.multiRow])

  const showPage = (at: number, rackKey: string | null) => {
    setPageIndex(at)
    setPickedRackKey(rackKey)
  }

  // Kệ của hộp vừa đặt có thể chưa có trong mục lục cũ, nên thử lại khi mục lục đổi; người dùng tự chuyển trang thì thôi.
  const reached = useRef('')
  const token = target?.token ?? ''
  const rackKey = target?.rackKey ?? ''
  useEffect(() => {
    if (!token || reached.current === token) return
    let at = findPageIndexForRack(paging.pages, rackKey)
    if (at < 0 && row) {
      at = findPageIndexForRack(computeRackPaging(racks, { filterPhase, racksPerPage, countBy }).pages, rackKey)
      if (at >= 0) setRowFilter(ALL_ROWS_FILTER)
    }
    if (at < 0) return
    reached.current = token
    showPage(at, rackKey)
  }, [token, rackKey, paging, row, racks, filterPhase, racksPerPage, countBy])

  const currentRackKey = page?.racks.find((r) => r.key === pickedRackKey)?.key ?? page?.racks[0]?.key ?? ''

  return {
    paging, page, index, racksPerPage, query, items, frame, rackFocus, currentRackKey,
    /** Kệ chứa một hộp của trang đang xem. */
    rackOf: (box: BoxLayoutItem): RackRef => {
      const looseNo = frame.looseRackOf?.get(box.slotId)
      return looseNo === undefined ? { rowCode: box.rowCode, rackNo: box.rackNo ?? 1, isLoose: false } : { rowCode: null, rackNo: looseNo, isLoose: true }
    },
    goTo: (at: number) => {
      reached.current = token
      showPage(at, null)
    },
    filterRow: (next: string) => {
      reached.current = token
      setRowFilter(next)
      showPage(0, null)
    },
    /** Đổi số kệ mỗi trang nhưng vẫn giữ kệ đang xem trên màn hình. */
    resize: (next: RacksPerPageOption) => {
      reached.current = token
      setRacksPerPage(next)
      const pages = computeRackPaging(racks, { filterPhase, rowFilter: paging.activeRow, racksPerPage: next, countBy }).pages
      showPage(Math.max(0, findPageIndexForRack(pages, currentRackKey)), currentRackKey)
    },
    /** Người dùng chọn kệ trong danh sách: sang trang của kệ và đưa máy quay tới kệ. */
    pickRack: (key: string) => {
      const at = findPageIndexForRack(paging.pages, key)
      const rack = paging.pages[at]?.racks.find((r) => r.key === key)
      if (!rack) return
      reached.current = token
      showPage(at, key)
      if (at === index || paging.pages[at].racks.length > 1) setRackFocus((f) => ({ rowCode: rack.row, rackNo: rack.rackNo, token: (f?.token ?? 0) + 1 }))
    },
  }
}

export type RackPages = ReturnType<typeof useRackPages>
