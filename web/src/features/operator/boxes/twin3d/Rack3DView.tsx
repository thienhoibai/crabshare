import { useEffect, useMemo, useRef, useState } from 'react'
import { ChevronLeft, ChevronRight, Grid3x3, Plus, RotateCcw } from '../../../../shared/ui/icons'
import { OpBtn, Select } from '../../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from '../boxPalette'
import type { BoxLayoutItem, BoxPhase } from '../boxTypes'
import { computeGhostSlots3d, computeLayout3d, type GhostSlot3d } from './layout3d'
import {
  ALL_ROWS_FILTER,
  DEFAULT_RACKS_PER_PAGE,
  computeRackPaging,
  findPageIndexForRack,
  findPageIndexForSlot,
  type RacksPerPageOption,
} from './paging3d'
import { FarmScene } from './scene3d'

const EMPTY_GHOSTS = new Float32Array(0)
const DIMMED_PHASE_COLOR = '#d4dce5'
const fmtNum = new Intl.NumberFormat('vi-VN')

export interface PlaceBoxTarget {
  rowCode: string
  rackNo: number
  rackName: string
  tierNo: number
  columnNo: number
}

interface Props {
  items: readonly BoxLayoutItem[]
  allFarmSlots?: readonly BoxLayoutItem[]
  filterPhase?: string
  selectedSlotId: number | null
  highlightedSlotId: number | null
  focusToken: number
  onSelectSlot: (slotId: number | null) => void
  isPlacingSingleBox?: boolean
  nextPlacementCode?: string
  canPlaceSingleBox?: boolean
  onPlaceBox?: (target: PlaceBoxTarget) => Promise<void> | void
  onSwitchTo2D?: () => void
  readOnly?: boolean
  disablePaging?: boolean
  showLegend?: boolean
  legendPhases?: readonly BoxPhase[]
  pickHint?: string
  fallbackView?: string
  height?: number | string
}

export default function Rack3DView({
  items,
  allFarmSlots,
  filterPhase = '',
  selectedSlotId,
  highlightedSlotId,
  focusToken,
  onSelectSlot,
  isPlacingSingleBox = false,
  nextPlacementCode = '',
  canPlaceSingleBox = true,
  onPlaceBox,
  onSwitchTo2D,
  readOnly = false,
  disablePaging = false,
  showLegend = true,
  legendPhases = PHASE_LEGEND,
  pickHint = 'Bấm vào hộp để xem, gán kệ hoặc xoá',
  fallbackView = 'chế độ 2D',
  height,
}: Props) {
  const hostRef = useRef<HTMLDivElement>(null)
  const sceneRef = useRef<FarmScene | null>(null)
  const [failed, setFailed] = useState(false)
  const [hover, setHover] = useState<{ item: BoxLayoutItem; x: number; y: number } | null>(null)
  const [hoverGhost, setHoverGhost] = useState<{ ghost: GhostSlot3d; x: number; y: number } | null>(null)
  const [tapped, setTapped] = useState<BoxLayoutItem | null>(null)

  const [racksPerPage, setRacksPerPage] = useState<RacksPerPageOption>(DEFAULT_RACKS_PER_PAGE)
  const [rowFilter, setRowFilter] = useState<string>(ALL_ROWS_FILTER)
  const [pageIndex, setPageIndex] = useState(0)
  const [pickedRackKey, setPickedRackKey] = useState<string | null>(null)
  const [pendingRackFocus, setPendingRackFocus] = useState<{ rowCode: string; rackNo: number } | null>(null)

  const paging = useMemo(
    () => (disablePaging ? null : computeRackPaging(items, { filterPhase, rowFilter, racksPerPage })),
    [disablePaging, items, filterPhase, rowFilter, racksPerPage],
  )

  const effectiveRowFilter = useMemo(() => {
    if (!paging || rowFilter === ALL_ROWS_FILTER) return ALL_ROWS_FILTER
    return paging.rows.some((r) => r.rowCode === rowFilter) ? rowFilter : ALL_ROWS_FILTER
  }, [paging, rowFilter])

  const safePageIndex = paging && paging.pages.length > 0
    ? Math.min(Math.max(0, pageIndex), paging.pages.length - 1)
    : 0
  const activePage = paging ? (paging.pages[safePageIndex] ?? null) : null
  const pageItems = disablePaging ? items : (activePage?.items ?? [])
  const totalPages = paging?.pages.length ?? 1
  const noPhaseMatches = Boolean(!disablePaging && filterPhase && paging && paging.pages.length === 0 && items.length > 0)

  const showPagingBar = Boolean(
    paging
    && paging.allRacks.length > 1
    && (paging.pages.length > 1 || racksPerPage !== DEFAULT_RACKS_PER_PAGE || effectiveRowFilter !== ALL_ROWS_FILTER || paging.defaultPageCount > 1),
  )

  // Giữ chỉ số trang trong biên hợp lệ khi dữ liệu hoặc bộ lọc thay đổi.
  useEffect(() => {
    if (pageIndex !== safePageIndex) setPageIndex(safePageIndex)
  }, [pageIndex, safePageIndex])

  useEffect(() => {
    if (rowFilter !== effectiveRowFilter) setRowFilter(effectiveRowFilter)
  }, [rowFilter, effectiveRowFilter])

  // Tự động nhảy tới đúng trang chứa hộp được tìm kiếm / chọn mới / thả cua liên tục.
  const targetSlotId = highlightedSlotId ?? selectedSlotId
  const lastAutoJumpRef = useRef<string>('')
  useEffect(() => {
    if (disablePaging || !paging || targetSlotId === null) {
      if (targetSlotId === null) lastAutoJumpRef.current = ''
      return
    }
    const jumpKey = `${focusToken}:${highlightedSlotId ?? ''}:${selectedSlotId ?? ''}`
    if (jumpKey === lastAutoJumpRef.current) return
    lastAutoJumpRef.current = jumpKey

    const inActive = findPageIndexForSlot(paging.pages, targetSlotId)
    if (inActive >= 0) {
      if (inActive !== safePageIndex) setPageIndex(inActive)
      return
    }
    if (effectiveRowFilter !== ALL_ROWS_FILTER) {
      const full = computeRackPaging(items, { filterPhase, rowFilter: ALL_ROWS_FILTER, racksPerPage })
      const inFull = findPageIndexForSlot(full.pages, targetSlotId)
      if (inFull >= 0) {
        setRowFilter(ALL_ROWS_FILTER)
        setPageIndex(inFull)
      }
    }
  }, [
    disablePaging,
    paging,
    targetSlotId,
    focusToken,
    highlightedSlotId,
    selectedSlotId,
    safePageIndex,
    effectiveRowFilter,
    items,
    filterPhase,
    racksPerPage,
  ])

  const looseRackNosKey = activePage ? activePage.looseRackNos.join(',') : ''
  const totalLooseRacks = paging?.totalLooseRacks ?? 0
  const multiRow = paging?.multiRow ?? false

  // Chỉ dựng lại khung 3D (và fitCamera) khi cấu trúc kệ/vị trí ô thực sự thay đổi,
  // tránh reset góc nhìn của người nuôi mỗi lần tab Lưu nuôi poll dữ liệu 3 giây.
  const layoutSig = useMemo(() => {
    const parts = new Array<string>(pageItems.length + 1)
    parts[0] = `${looseRackNosKey}:${totalLooseRacks}:${multiRow ? 1 : 0}`
    for (let i = 0; i < pageItems.length; i++) {
      const b = pageItems[i]
      const looseCode = !b.rowCode || !b.rackNo || !b.tierNo || !b.columnNo ? (b.slotCode ?? '') : ''
      parts[i + 1] = `${b.slotId}|${b.rowCode ?? ''}|${b.rackNo ?? ''}|${b.rackName ?? ''}|${b.tierNo ?? ''}|${b.columnNo ?? ''}|${looseCode}`
    }
    return parts.join(';')
  }, [pageItems, looseRackNosKey, totalLooseRacks, multiRow])

  const layout = useMemo(
    () => computeLayout3d(
      pageItems,
      activePage ? { looseRackNos: activePage.looseRackNos, totalLooseRacks, multiRow } : undefined,
    ),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [layoutSig],
  )

  const colorSig = useMemo(
    () => `${filterPhase}|${pageItems.map((b) => b.phase).join(',')}`,
    [pageItems, filterPhase],
  )
  const colors = useMemo(
    () => pageItems.map((b) => (filterPhase && b.phase !== filterPhase ? DIMMED_PHASE_COLOR : PHASE_STYLES[b.phase].color)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [colorSig],
  )
  const ghostData = useMemo(() => {
    if (readOnly || !isPlacingSingleBox || !onPlaceBox || pageItems.length === 0) {
      return { slots: [] as GhostSlot3d[], positions: EMPTY_GHOSTS }
    }
    return computeGhostSlots3d(layout, allFarmSlots ?? items)
  }, [readOnly, isPlacingSingleBox, onPlaceBox, pageItems.length, layout, allFarmSlots, items])

  // Danh sách nút đặt nhanh bằng 1 cú nhấp (hoặc bàn phím) cho các kệ trên trang hiện tại.
  const quickPlaceTargets = useMemo(() => {
    if (ghostData.slots.length === 0) return []
    const gaps = ghostData.slots.filter((g) => g.kind === 'gap').slice(0, 6)
    const perRackExpands: GhostSlot3d[] = []
    const seenColRack = new Set<string>()
    const seenTierRack = new Set<string>()
    for (const g of ghostData.slots) {
      const rackKey = `${g.rowCode}:${g.rackNo}`
      if (g.kind === 'col-expand' && g.tierNo === 1 && !seenColRack.has(rackKey)) {
        seenColRack.add(rackKey)
        perRackExpands.push(g)
      } else if (g.kind === 'tier-expand' && !seenTierRack.has(rackKey)) {
        seenTierRack.add(rackKey)
        perRackExpands.push(g)
      }
    }
    return [...gaps, ...perRackExpands].slice(0, 10)
  }, [ghostData.slots])

  const selectedIndex = useMemo(() => {
    if (!targetSlotId) return null
    const idx = pageItems.findIndex((b) => b.slotId === targetSlotId)
    return idx >= 0 ? idx : null
  }, [pageItems, targetSlotId])

  const cbRef = useRef({
    items: pageItems,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectSlot,
    onPlaceBox,
    readOnly,
  })
  cbRef.current = {
    items: pageItems,
    ghostSlots: ghostData.slots,
    canPlaceSingleBox,
    onSelectSlot,
    onPlaceBox,
    readOnly,
  }

  useEffect(() => {
    if (!hostRef.current) return
    try {
      sceneRef.current = new FarmScene(hostRef.current, {
        onPick: (idx) => {
          const picked = idx !== null ? cbRef.current.items[idx] : null
          if (cbRef.current.readOnly) {
            setTapped(picked)
            return
          }
          cbRef.current.onSelectSlot(picked ? picked.slotId : null)
        },
        onHover: (idx, x, y) => {
          const item = idx !== null ? cbRef.current.items[idx] : null
          setHover(item ? { item, x, y } : null)
        },
        onPickGhost: (idx) => {
          if (cbRef.current.readOnly || !cbRef.current.canPlaceSingleBox) return
          const ghost = cbRef.current.ghostSlots[idx]
          if (ghost && cbRef.current.onPlaceBox) {
            void cbRef.current.onPlaceBox({
              rowCode: ghost.rowCode,
              rackNo: ghost.rackNo,
              rackName: ghost.rackName,
              tierNo: ghost.tierNo,
              columnNo: ghost.columnNo,
            })
          }
        },
        onHoverGhost: (idx, x, y) => {
          const ghost = idx !== null ? cbRef.current.ghostSlots[idx] : null
          setHoverGhost(ghost ? { ghost, x, y } : null)
        },
      })
    } catch {
      setFailed(true)
    }
    return () => {
      sceneRef.current?.dispose()
      sceneRef.current = null
    }
  }, [])

  const lastFocusedTokenRef = useRef(0)

  useEffect(() => { sceneRef.current?.setLayout(layout) }, [layout])
  useEffect(() => { sceneRef.current?.setColors(colors) }, [colors, layout])
  useEffect(() => { sceneRef.current?.setGhosts(ghostData.positions) }, [ghostData.positions, layout])
  useEffect(() => { sceneRef.current?.setSelected(selectedIndex, false) }, [selectedIndex, layout])
  useEffect(() => {
    if (focusToken > lastFocusedTokenRef.current && selectedIndex !== null) {
      lastFocusedTokenRef.current = focusToken
      sceneRef.current?.setSelected(selectedIndex, true)
    }
  }, [focusToken, selectedIndex, layout])

  useEffect(() => {
    if (!pendingRackFocus) return
    const exists = layout.racks.some(
      (r) => r.rowCode === pendingRackFocus.rowCode && r.rackNo === pendingRackFocus.rackNo,
    )
    if (exists) {
      sceneRef.current?.focusRack(pendingRackFocus.rowCode, pendingRackFocus.rackNo)
      setPendingRackFocus(null)
    }
  }, [pendingRackFocus, layout])

  const handleRowFilterChange = (nextRow: string) => {
    setRowFilter(nextRow)
    setPageIndex(0)
    setPickedRackKey(null)
    setPendingRackFocus(null)
  }

  const handleRacksPerPageChange = (nextSize: RacksPerPageOption) => {
    if (!paging) return
    const anchorRackKey =
      (targetSlotId !== null && activePage?.slotIds.has(targetSlotId)
        ? activePage.racks.find((r) => r.slotIds.has(targetSlotId))?.key
        : null)
      ?? (pickedRackKey && activePage?.racks.some((r) => r.key === pickedRackKey) ? pickedRackKey : null)
      ?? activePage?.racks[0]?.key
      ?? null

    setRacksPerPage(nextSize)
    setPendingRackFocus(null)
    if (anchorRackKey) {
      const next = computeRackPaging(items, { filterPhase, rowFilter: effectiveRowFilter, racksPerPage: nextSize })
      const idx = findPageIndexForRack(next.pages, anchorRackKey)
      setPageIndex(idx >= 0 ? idx : 0)
    } else {
      setPageIndex(0)
    }
  }

  const handleJumpToRack = (rackKey: string) => {
    if (!paging) return
    const targetIdx = findPageIndexForRack(paging.pages, rackKey)
    if (targetIdx < 0) return
    const targetPage = paging.pages[targetIdx]
    const targetRack = targetPage.racks.find((r) => r.key === rackKey)
    setPickedRackKey(rackKey)

    if (targetIdx !== safePageIndex) {
      setPageIndex(targetIdx)
      if (targetRack && targetPage.racks.length > 1) {
        setPendingRackFocus({ rowCode: targetRack.rowCode, rackNo: targetRack.rackNo })
      } else {
        setPendingRackFocus(null)
      }
    } else if (targetRack) {
      sceneRef.current?.focusRack(targetRack.rowCode, targetRack.rackNo)
    }
  }

  const activeRackSelectValue = useMemo(() => {
    if (!activePage || activePage.racks.length === 0) return ''
    if (targetSlotId !== null && activePage.slotIds.has(targetSlotId)) {
      const match = activePage.racks.find((r) => r.slotIds.has(targetSlotId))
      if (match) return match.key
    }
    if (pickedRackKey && activePage.racks.some((r) => r.key === pickedRackKey)) {
      return pickedRackKey
    }
    return activePage.racks[0].key
  }, [activePage, targetSlotId, pickedRackKey])

  const codeLabel = nextPlacementCode.trim() || 'mới'
  const activePhaseLabel = filterPhase && filterPhase in PHASE_STYLES
    ? PHASE_STYLES[filterPhase as BoxPhase].label
    : filterPhase

  return (
    <div className="op-stack">
      {showPagingBar && paging && activePage && (
        <nav className="op-3d-pager" aria-label="Phân trang sơ đồ 3D">
          <div className="op-3d-pager__nav">
            <button
              type="button"
              className="rd-iconbtn"
              disabled={safePageIndex <= 0}
              onClick={() => { setPageIndex(safePageIndex - 1); setPickedRackKey(null) }}
              aria-label="Trang kệ trước"
            >
              <ChevronLeft size={18} />
            </button>
            <div className="op-3d-pager__info">
              <strong className="op-3d-pager__title">
                Trang {safePageIndex + 1}/{totalPages} · {activePage.label}
              </strong>
              <small className="op-3d-pager__meta">
                {filterPhase
                  ? `${fmtNum.format(activePage.matchingBoxes)} khớp (${fmtNum.format(activePage.totalBoxes)} hộp trên trang) · tổng ${fmtNum.format(paging.totalMatchingBoxes)} khớp / ${fmtNum.format(paging.allRacks.length)} kệ`
                  : `${fmtNum.format(activePage.totalBoxes)} / ${fmtNum.format(paging.totalBoxes)} hộp · ${fmtNum.format(paging.filteredRacks.length)} kệ`}
              </small>
            </div>
            <button
              type="button"
              className="rd-iconbtn"
              disabled={safePageIndex >= totalPages - 1}
              onClick={() => { setPageIndex(safePageIndex + 1); setPickedRackKey(null) }}
              aria-label="Trang kệ sau"
            >
              <ChevronRight size={18} />
            </button>
          </div>

          <div className="op-3d-pager__controls">
            {paging.rows.length > 1 && (
              <Select
                sm
                value={effectiveRowFilter}
                onChange={(e) => handleRowFilterChange(e.target.value)}
                aria-label="Chọn dãy trên sơ đồ 3D"
              >
                <option value={ALL_ROWS_FILTER}>
                  Tất cả dãy ({fmtNum.format(paging.allRacks.length)} kệ)
                </option>
                {paging.rows.map((r) => (
                  <option key={r.rowCode} value={r.rowCode}>
                    {r.label} ({fmtNum.format(r.rackCount)} kệ · {fmtNum.format(r.boxCount)} hộp)
                  </option>
                ))}
              </Select>
            )}

            <Select
              sm
              value={activeRackSelectValue}
              onChange={(e) => handleJumpToRack(e.target.value)}
              aria-label="Nhảy tới kệ trên sơ đồ 3D"
            >
              {paging.filteredRacks.map((r) => (
                <option key={r.key} value={r.key}>
                  {r.label} ({fmtNum.format(r.items.length)} hộp{filterPhase ? ` · ${fmtNum.format(r.matchingCount)} khớp` : ''})
                </option>
              ))}
            </Select>

            <Select
              sm
              value={String(racksPerPage)}
              onChange={(e) => handleRacksPerPageChange(Number(e.target.value) as RacksPerPageOption)}
              aria-label="Số kệ mỗi trang 3D"
            >
              <option value="1">1 kệ / trang</option>
              <option value="2">2 kệ / trang</option>
              <option value="4">4 kệ / trang</option>
            </Select>
          </div>
        </nav>
      )}

      {!showPagingBar && !disablePaging && filterPhase && paging && paging.totalMatchingBoxes > 0 && (
        <div className="op-3d-filter-meta">
          Đang lọc trạng thái <b>{activePhaseLabel}</b>: {fmtNum.format(paging.totalMatchingBoxes)} hộp khớp trên {fmtNum.format(paging.allRacks.length)} kệ.
        </div>
      )}

      {!readOnly && isPlacingSingleBox && onPlaceBox && quickPlaceTargets.length > 0 && (
        <div className="op-3d-place-strip" role="group" aria-label="Đặt nhanh hộp lên kệ 3D">
          <span className="op-3d-place-strip__label">Đặt nhanh #{codeLabel}:</span>
          <div className="op-3d-place-strip__pills">
            {quickPlaceTargets.map((g) => (
              <button
                key={`${g.rowCode}-${g.rackNo}-${g.tierNo}-${g.columnNo}`}
                type="button"
                disabled={!canPlaceSingleBox}
                className={`op-3d-place-pill${g.kind === 'gap' ? ' is-gap' : ''}`}
                aria-label={`Đặt hộp ${codeLabel} vào ${g.rackName} tầng ${g.tierNo} cột ${g.columnNo}`}
                onClick={() =>
                  void onPlaceBox({
                    rowCode: g.rowCode,
                    rackNo: g.rackNo,
                    rackName: g.rackName,
                    tierNo: g.tierNo,
                    columnNo: g.columnNo,
                  })
                }
              >
                <Plus size={13} aria-hidden="true" />
                {g.kind === 'tier-expand'
                  ? `${g.rackName} · Tầng mới (T${g.tierNo}, C1)`
                  : `${g.rackName} · T${g.tierNo}·C${g.columnNo}`}
              </button>
            ))}
            {onSwitchTo2D && (
              <button
                type="button"
                className="op-3d-place-pill is-switch"
                onClick={onSwitchTo2D}
              >
                <Grid3x3 size={13} aria-hidden="true" /> Xem đầy đủ trên lưới 2D
              </button>
            )}
          </div>
        </div>
      )}

      <div className="op-3d-wrap" style={height ? { height } : undefined}>
        <div ref={hostRef} className="op-3d-host" hidden={failed || noPhaseMatches} />
        {!failed && !noPhaseMatches && <div className="op-3d-hud">
          {readOnly && tapped && (
            <span className="op-3d-picked">
              {tapped.slotCode ? `Hộp ${tapped.slotCode}` : 'Ô trống'} · T{tapped.tierNo}·C{tapped.columnNo}
            </span>
          )}
          <OpBtn type="button" sm variant="ghost" onClick={() => sceneRef.current?.fitCamera()} title="Đặt lại góc nhìn ban đầu">
            <RotateCcw size={14} /> Đặt lại góc nhìn
          </OpBtn>
        </div>}
        {!failed && !noPhaseMatches && (
          <div className="op-3d-hint" aria-hidden="true">
            Kéo để xoay, cuộn để phóng to hoặc thu nhỏ.{' '}
            {readOnly
              ? ''
              : isPlacingSingleBox
                ? `Nhấp trực tiếp vào khung hộp viền xanh (+) trên kệ 3D để đặt hộp #${codeLabel}.`
                : pickHint}
          </div>
        )}
        {noPhaseMatches && (
          <div className="op-3d-fallback">
            Không có hộp nào ở trạng thái “{activePhaseLabel}”. Hãy chọn “Mọi trạng thái” để xem lại toàn bộ kệ.
          </div>
        )}
        {failed && !noPhaseMatches && (
          <div className="op-3d-fallback">
            Trình duyệt không mở được WebGL nên chưa dựng được mô hình 3D. Vui lòng chuyển sang {fallbackView} để thao tác.
          </div>
        )}
      </div>

      {hover && (
        <div className="op-3d-tip" style={{ left: hover.x + 12, top: hover.y - 28 }}>
          {hover.item.slotCode ? `Hộp ${hover.item.slotCode}` : 'Ô chưa gán số'}
          {!readOnly ? ` · ${PHASE_STYLES[hover.item.phase].label}` : ''}
          {hover.item.rowCode ? ` · T${hover.item.tierNo} · C${hover.item.columnNo}` : ''}
        </div>
      )}

      {hoverGhost && (
        <div className="op-3d-tip is-ghost" style={{ left: hoverGhost.x + 12, top: hoverGhost.y - 28 }}>
          + Đặt hộp #{codeLabel} · {hoverGhost.ghost.rackName} · T{hoverGhost.ghost.tierNo} · C{hoverGhost.ghost.columnNo}
        </div>
      )}

      {showLegend && (
        <div className="op-legend-row" aria-label="Chú giải trạng thái hộp">
          {legendPhases.map((phase) => {
            const st = PHASE_STYLES[phase]
            const PhaseIcon = st.icon
            return (
              <span key={phase} className="op-legend-item">
                <span
                  className="op-legend-swatch"
                  style={{ backgroundColor: st.bg, borderColor: st.border, color: st.ink }}
                  aria-hidden="true"
                >
                  <PhaseIcon size={10} />
                </span>
                <span>{st.label}</span>
              </span>
            )
          })}
        </div>
      )}
    </div>
  )
}
