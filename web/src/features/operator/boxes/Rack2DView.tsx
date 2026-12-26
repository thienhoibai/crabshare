import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { Check, CheckSquare, ChevronLeft, ChevronRight, Eraser, Maximize2, Pencil, RotateCcw, Sparkles, Trash2, Wrench } from '../../../shared/ui/icons'
import {
  Field, Input, NumberInput, OpBtn, OpConfirm, OpError, OpLoading, OpNote, Pager, QueryView, Select, errorMessage, useGet,
} from '../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from './boxPalette'
import { findBox, useBoxCodes } from './boxQueries'
import type {
  AutoNumberOptions, BoxChange, BoxLayoutItem, BoxRack, BoxRackPage, BoxRackSummary, BoxSpot, HorizontalDir, NumberOrder, VerticalDir,
} from './boxTypes'
import { MAX_RACK_COLUMNS, MAX_RACK_TIERS } from './boxTypes'
import { isUsedSlotCode, isValidSlotCode, nextCellInOrder, previewAutoNumbering } from './numberingEngine'
import { rackKeyOf, rackNamer } from './racks'
import { shortCode } from '../../../shared/lib/shortCode'

interface Props {
  /** Mục lục kệ đang xem: cả trại, hoặc chỉ các kệ có hộp của Lô batchCode. */
  racks: readonly BoxRackSummary[]
  batchCode: string
  layoutVersion: string
  nextSlotNumber: number
  filterPhase: string
  searchTerm: string
  selected: BoxSpot | null
  highlighted: BoxSpot | null
  focusToken: number
  isPending: boolean
  onSelect: (spot: BoxSpot | null) => void
  onApplyBulk: (label: string, changes: BoxChange[], confirmOccupiedRename?: boolean) => Promise<boolean>
  onRemoveSlots: (cells: BoxLayoutItem[]) => Promise<boolean>
  onRenameRack?: (rowCode: string, rackNo: number, currentName: string) => void
  onResizeRack?: (rack: { rowCode: string; rackNo: number; rackName: string; columns: number; tiers: number }, cells: BoxLayoutItem[]) => void
  onDeleteRack?: (rowCode: string, rackNo: number, rackName: string, cells: BoxLayoutItem[]) => void
  onDraftDirtyChange?: (dirty: boolean) => void
  isPlacingSingleBox?: boolean
  nextPlacementCode?: string
  canPlaceSingleBox?: boolean
  onPlaceBox?: (target: {
    rowCode: string
    rackNo: number
    rackName: string
    tierNo: number
    columnNo: number
  }) => Promise<void> | void
  onPlaceLooseBox?: () => Promise<void> | void
  onRequestDraftRestore?: {
    hasDraft: boolean
    onRestore: () => void
    onDiscard: () => void
  }
}

interface RackGroup {
  rowCode: string
  rackNo: number
  rackName: string
  tiers: number[]
  cols: number[]
  /** Mọi hộp của kệ, kể cả hộp bị bộ lọc Lô ẩn đi. */
  cells: BoxLayoutItem[]
  byCoord: Map<string, BoxLayoutItem>
}

const NO_RACKS: BoxRack[] = []
/** Hộp lẻ: máy chủ gom 50 hộp một nhóm, mỗi trang 2 nhóm. */
const LOOSE_GROUPS_PER_PAGE = 2
const LOOSE_2D_PAGE_SIZE = 50 * LOOSE_GROUPS_PER_PAGE
/** "Tất cả kệ" tải tối đa 4 kệ mỗi trang. */
const RACKS_2D_PAGE_SIZE = 4
const LARGE_ROW_RACK_THRESHOLD = RACKS_2D_PAGE_SIZE
const LARGE_ROW_BOX_THRESHOLD = 200

export default function Rack2DView({
  racks,
  batchCode,
  layoutVersion,
  nextSlotNumber,
  filterPhase,
  searchTerm,
  selected,
  highlighted,
  focusToken,
  isPending,
  onSelect,
  onApplyBulk,
  onRemoveSlots,
  onRenameRack,
  onResizeRack,
  onDeleteRack,
  onDraftDirtyChange,
  isPlacingSingleBox = false,
  nextPlacementCode = '',
  canPlaceSingleBox = true,
  onPlaceBox,
  onPlaceLooseBox,
}: Props) {
  const codeLabel = nextPlacementCode.trim() || String(nextSlotNumber)
  const placed = useMemo(() => racks.filter((r) => !r.isLoose), [racks])
  const nameOf = useMemo(() => {
    const name = rackNamer(racks)
    const labels = new Map(racks.map((r) => [rackKeyOf(r), name(r)]))
    return (rowCode: string, rackNo: number) => labels.get(rackKeyOf({ rowCode, rackNo, isLoose: false })) ?? `Kệ ${rackNo}`
  }, [racks])
  const looseTotal = useMemo(() => racks.reduce((sum, r) => (r.isLoose ? sum + r.total : sum), 0), [racks])
  const rowCodes = useMemo(() => [...new Set(placed.map((r) => r.rowCode!))], [placed])
  const racksOf = (row: string) => {
    const inRow = placed.filter((r) => r.rowCode === row)
    const boxes = inRow.reduce((sum, r) => sum + r.total, 0)
    return { racks: inRow, boxes, isLarge: inRow.length > LARGE_ROW_RACK_THRESHOLD || boxes > LARGE_ROW_BOX_THRESHOLD }
  }

  const [pickedRow, setActiveRow] = useState('')
  const activeRow = (pickedRow === '__unpositioned__' && looseTotal > 0) || rowCodes.includes(pickedRow)
    ? pickedRow
    : rowCodes[0] ?? (looseTotal > 0 ? '__unpositioned__' : '')
  const { racks: racksInRow, boxes: rowTotalBoxes, isLarge: isLargeRow } = racksOf(activeRow)

  // 'ALL' = xem các kệ trong Dãy cạnh nhau. Chưa chọn (null): dãy gọn thì xem cả dãy, dãy nhiều kệ/hộp mở từng kệ để tránh cuộn ngang quá dài.
  const [pickedRack, setPickedRack] = useState<number | 'ALL' | null>(null)
  const activeRack = pickedRack === 'ALL' || racksInRow.some((r) => r.rackNo === pickedRack)
    ? pickedRack!
    : isLargeRow ? racksInRow[0].rackNo : 'ALL'
  const [rackPage, setRackPage] = useState(1)
  const safeRackPage = Math.min(rackPage, Math.max(1, Math.ceil(racksInRow.length / RACKS_2D_PAGE_SIZE)))
  const [loosePage, setLoosePage] = useState(1)
  const safeLoosePage = Math.min(loosePage, Math.max(1, Math.ceil(looseTotal / LOOSE_2D_PAGE_SIZE)))
  const pickRow = (row: string) => {
    setActiveRow(row)
    setPickedRack(null)
    setRackPage(1)
    setSelectedIds(new Set())
  }

  const lastJumpKeyRef = useRef<string>('')
  // Khi tìm kiếm hoặc đổi chế độ 3D -> 2D, tự nhảy sang đúng Dãy/Kệ/trang hộp lẻ chứa ô đó.
  useEffect(() => {
    const target = highlighted ?? selected
    if (!target) {
      lastJumpKeyRef.current = ''
      return
    }
    const jumpKey = `${focusToken}:${highlighted?.slotId ?? ''}:${selected?.slotId ?? ''}`
    if (jumpKey === lastJumpKeyRef.current) return
    lastJumpKeyRef.current = jumpKey

    const { rowCode, rackNo, isLoose } = target.rack
    if (isLoose || !rowCode) {
      setActiveRow('__unpositioned__')
      setLoosePage(Math.ceil(rackNo / LOOSE_GROUPS_PER_PAGE))
      return
    }
    const row = racksOf(rowCode)
    setActiveRow(rowCode)
    setPickedRack((prev) => (prev === 'ALL' || (prev === null && !row.isLarge) ? prev : rackNo))
    setRackPage(Math.floor(Math.max(0, row.racks.findIndex((r) => r.rackNo === rackNo)) / RACKS_2D_PAGE_SIZE) + 1)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [focusToken, highlighted, selected, placed])

  // Chỉ tải hộp của các kệ đang xem.
  const query = useGet<BoxRackPage>(activeRow && '/api/boxes/racks/paged', {
    batchCode,
    ...(activeRow === '__unpositioned__'
      ? { loose: true, page: safeLoosePage, pageSize: LOOSE_GROUPS_PER_PAGE }
      : activeRack === 'ALL'
        ? { rowCode: activeRow, page: safeRackPage, pageSize: RACKS_2D_PAGE_SIZE }
        : { rowCode: activeRow, rackNo: activeRack, page: 1, pageSize: 1 }),
  })
  // Đang chuyển kệ thì màn hình còn giữ kệ trước, nên dãy và kệ luôn lấy từ chính dữ liệu đang vẽ.
  const shown = query.data?.items ?? NO_RACKS
  const inView = (cell: BoxLayoutItem) => !batchCode || cell.batchCode === batchCode

  const visibleRacks = useMemo(() => shown.filter((r) => !r.isLoose).map((r): RackGroup => {
    const maxTier = r.items.reduce((m, c) => Math.max(m, c.tierNo!), 1)
    const maxCol = r.items.reduce((m, c) => Math.max(m, c.columnNo!), 1)
    return {
      rowCode: r.rowCode!,
      rackNo: r.rackNo,
      rackName: nameOf(r.rowCode!, r.rackNo),
      tiers: Array.from({ length: maxTier }, (_, i) => maxTier - i), // Tầng cao trên, tầng 1 dưới đáy
      cols: Array.from({ length: maxCol }, (_, i) => i + 1),
      cells: r.items,
      byCoord: new Map(r.items.map((c) => [`${c.tierNo}:${c.columnNo}`, c])),
    }
  }), [shown, nameOf])
  const looseGroupOf = useMemo(() => new Map(shown.filter((r) => r.isLoose).flatMap((r) => r.items.map((c) => [c.slotId, r.rackNo] as const))), [shown])
  const spotOf = (cell: BoxLayoutItem): BoxSpot => {
    const group = looseGroupOf.get(cell.slotId)
    return { slotId: cell.slotId, box: cell, rack: group === undefined ? { rowCode: cell.rowCode, rackNo: cell.rackNo!, isLoose: false } : { rowCode: null, rackNo: group, isLoose: true } }
  }

  const visibleCells = useMemo(
    () => shown.flatMap((r) => r.items).filter((c) => !batchCode || c.batchCode === batchCode),
    [shown, batchCode],
  )

  // Chế độ chọn nhiều & kéo chọn chuột
  const [multiSelectMode, setMultiSelectMode] = useState(false)
  const [selectedIds, setSelectedIds] = useState<Set<number>>(() => new Set())
  const dragRef = useRef<{ active: boolean; moved: boolean; startSlot: BoxLayoutItem | null }>({
    active: false,
    moved: false,
    startSlot: null,
  })
  const suppressClickRef = useRef(false)
  // Vùng chọn có thể gồm hộp của kệ đã xem trước đó, nên giữ lại dữ liệu các hộp đã tải.
  const seenCells = useRef(new Map<number, BoxLayoutItem>())
  for (const cell of visibleCells) seenCells.current.set(cell.slotId, cell)
  useEffect(() => {
    // Sơ đồ vừa đổi hoặc vừa lọc sang Lô khác: hộp không còn trên màn hình thì bỏ khỏi vùng chọn, để không sửa nhầm hộp đang ẩn.
    seenCells.current = new Map(visibleCells.map((c) => [c.slotId, c]))
    setSelectedIds((prev) => (prev.size === 0 ? prev : new Set([...prev].filter((id) => seenCells.current.has(id)))))
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [layoutVersion, batchCode])

  useEffect(() => {
    const onUp = () => {
      if (dragRef.current.active && dragRef.current.moved) {
        suppressClickRef.current = true
        setTimeout(() => { suppressClickRef.current = false }, 0)
      }
      dragRef.current = { active: false, moved: false, startSlot: null }
    }
    window.addEventListener('pointerup', onUp)
    return () => window.removeEventListener('pointerup', onUp)
  }, [])

  // Chế độ đánh số tự động cho vùng đang chọn
  const [showAutoPanel, setShowAutoPanel] = useState(false)
  const codesQuery = useBoxCodes(showAutoPanel)
  const codes = codesQuery.data
  const [startFrom, setStartFrom] = useState<number | null>(nextSlotNumber)
  const [width, setWidth] = useState(1)
  const [order, setOrder] = useState<NumberOrder>('RowFirst')
  const [horizontal, setHorizontal] = useState<HorizontalDir>('LeftToRight')
  const [vertical, setVertical] = useState<VerticalDir>('TopToBottom')
  const [prefix, setPrefix] = useState('')
  const [confirmOccupied, setConfirmOccupied] = useState(false)

  // Chế độ sửa số tay inline
  const [manualMode, setManualMode] = useState(false)
  const [editingSlotId, setEditingSlotId] = useState<number | null>(null)
  const [editingText, setEditingText] = useState('')
  const [manualError, setManualError] = useState<string | null>(null)
  const [pendingOccupiedEdit, setPendingOccupiedEdit] = useState<{ cell: BoxLayoutItem; trimmed: string } | null>(null)
  const editInputRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (editingSlotId !== null) {
      editInputRef.current?.focus()
      editInputRef.current?.select()
    }
  }, [editingSlotId])

  useEffect(() => {
    onDraftDirtyChange?.(showAutoPanel || editingSlotId !== null)
  }, [showAutoPanel, editingSlotId, onDraftDirtyChange])

  const selectedCells = useMemo(
    () => [...selectedIds].flatMap((id) => seenCells.current.get(id) ?? []),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [selectedIds, visibleCells],
  )

  const autoOpts: AutoNumberOptions = useMemo(
    () => ({
      startFrom: startFrom ?? 1,
      width,
      order,
      horizontal,
      vertical,
      prefix,
    }),
    [startFrom, width, order, horizontal, vertical, prefix],
  )

  const autoPreview = useMemo(() => {
    if (!showAutoPanel || !codes || selectedCells.length === 0) return null
    return previewAutoNumbering(selectedCells, codes, autoOpts, confirmOccupied)
  }, [showAutoPanel, selectedCells, codes, autoOpts, confirmOccupied])

  // Bản đồ vị trí cột toàn cục trong Dãy để kéo chọn hình chữ nhật qua nhiều kệ mượt mà.
  const globalColMap = useMemo(() => {
    const map = new Map<number, { tier: number; x: number }>()
    let offset = 0
    for (const r of visibleRacks) {
      for (const c of r.cells) {
        if (batchCode && c.batchCode !== batchCode) continue
        map.set(c.slotId, { tier: c.tierNo!, x: offset + c.columnNo! })
      }
      offset += r.cols.length
    }
    return map
  }, [visibleRacks, batchCode])

  const selectRect = (a: BoxLayoutItem, b: BoxLayoutItem) => {
    const posA = globalColMap.get(a.slotId)
    const posB = globalColMap.get(b.slotId)
    if (!posA || !posB) return
    const minT = Math.min(posA.tier, posB.tier)
    const maxT = Math.max(posA.tier, posB.tier)
    const minX = Math.min(posA.x, posB.x)
    const maxX = Math.max(posA.x, posB.x)
    const next = new Set<number>()
    for (const [id, p] of globalColMap) {
      if (p.tier >= minT && p.tier <= maxT && p.x >= minX && p.x <= maxX) next.add(id)
    }
    setSelectedIds(next)
  }

  const startManualEdit = (cell: BoxLayoutItem) => {
    setEditingSlotId(cell.slotId)
    setEditingText(cell.slotCode ?? '')
    setManualError(null)
  }

  const performManualEdit = async (cell: BoxLayoutItem, trimmed: string) => {
    const ok = await onApplyBulk(
      `Sửa số hộp ${cell.slotCode ?? '(trống)'} → ${trimmed || '(xoá số)'}`,
      [{ cell, slotCode: trimmed || null }],
      cell.status === 'Occupied',
    )
    if (!ok) return
    setPendingOccupiedEdit(null)
    const next = nextCellInOrder(visibleCells, cell.slotId, autoOpts)
    if (next && manualMode) startManualEdit(next)
    else setEditingSlotId(null)
  }

  // Phải hỏi máy chủ xem số đã dùng chưa, nên chặn nhấn Enter lần nữa trong lúc chờ.
  const committing = useRef(false)
  const commitManualEdit = async (cell: BoxLayoutItem) => {
    if (committing.current) return
    committing.current = true
    try {
      await checkAndCommit(cell)
    } finally {
      committing.current = false
    }
  }

  const checkAndCommit = async (cell: BoxLayoutItem) => {
    const trimmed = editingText.trim()
    if (trimmed && !isValidSlotCode(trimmed)) {
      setManualError('Số hộp chỉ dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).')
      return
    }
    if (trimmed === (cell.slotCode ?? '')) {
      const next = nextCellInOrder(visibleCells, cell.slotId, autoOpts)
      if (next) startManualEdit(next)
      else setEditingSlotId(null)
      return
    }
    if (trimmed) {
      try {
        const used = await findBox(trimmed)
        if (used && used.slotId !== cell.slotId && isUsedSlotCode(trimmed, [used.slotCode])) {
          setManualError(`Trùng số hộp ${trimmed} (đang ở ${used.isLoose ? 'khu chưa xếp kệ' : `Dãy ${used.rowCode} · Kệ ${used.rackNo}`}).`)
          return
        }
      } catch (err) {
        setManualError(errorMessage(err))
        return
      }
    }
    if (cell.status === 'Occupied') {
      setPendingOccupiedEdit({ cell, trimmed })
      return
    }
    await performManualEdit(cell, trimmed)
  }

  const handleCellClick = (cell: BoxLayoutItem, e: React.MouseEvent) => {
    if (suppressClickRef.current) return
    if (manualMode) {
      startManualEdit(cell)
      return
    }
    if (multiSelectMode || e.ctrlKey || e.metaKey) {
      setSelectedIds((prev) => {
        const next = new Set(prev)
        if (next.has(cell.slotId)) next.delete(cell.slotId)
        else next.add(cell.slotId)
        return next
      })
      return
    }
    if (e.shiftKey && selected) {
      const anchor = visibleCells.find((s) => s.slotId === selected.slotId)
      if (anchor) {
        selectRect(anchor, cell)
        return
      }
    }
    onSelect(spotOf(cell))
  }

  const handleCellKeyDown = (cell: BoxLayoutItem, e: KeyboardEvent<HTMLButtonElement>) => {
    if (editingSlotId === cell.slotId) return
    if (e.key === ' ') {
      if (multiSelectMode) {
        e.preventDefault()
        setSelectedIds((prev) => {
          const next = new Set(prev)
          if (next.has(cell.slotId)) next.delete(cell.slotId)
          else next.add(cell.slotId)
          return next
        })
      }
      return
    }
    if (!cell.rowCode || !cell.rackNo || !cell.tierNo || !cell.columnNo) return
    const pos = globalColMap.get(cell.slotId)
    if (!pos) return
    let dt = 0
    let dx = 0
    if (e.key === 'ArrowUp') dt = 1
    else if (e.key === 'ArrowDown') dt = -1
    else if (e.key === 'ArrowRight') dx = 1
    else if (e.key === 'ArrowLeft') dx = -1
    else return
    e.preventDefault()
    for (const [id, p] of globalColMap) {
      if (p.tier === pos.tier + dt && p.x === pos.x + dx) {
        document.getElementById(`rack-cell-${id}`)?.focus()
        break
      }
    }
  }

  const applyAutoNumbers = async () => {
    if (!autoPreview || autoPreview.duplicates.size > 0 || autoPreview.invalidLengthIds.size > 0) return
    const changes = autoPreview.ordered.map((cell): BoxChange => ({ cell, slotCode: autoPreview.assignments.get(cell.slotId)! }))
    if (changes.length === 0) return
    const ok = await onApplyBulk(
      `Đánh số tự động ${changes.length} ô`,
      changes,
      confirmOccupied,
    )
    if (ok) {
      setShowAutoPanel(false)
      setSelectedIds(new Set())
      setConfirmOccupied(false)
    }
  }

  const applyBulkStatus = async (status: 'Available' | 'Maintenance') => {
    const targets = selectedCells.filter((c) => c.status !== 'Occupied' && c.status !== status)
    if (targets.length === 0) return
    const ok = await onApplyBulk(
      status === 'Maintenance' ? `Đặt bảo trì ${targets.length} ô` : `Đặt dùng lại ${targets.length} ô`,
      targets.map((cell) => ({ cell, status })),
    )
    if (ok) setSelectedIds(new Set())
  }

  const clearSelectedNumbers = async () => {
    const targets = selectedCells.filter((c) => c.status !== 'Occupied' && c.slotCode !== null)
    if (targets.length === 0) return
    const ok = await onApplyBulk(
      `Xoá số ${targets.length} ô`,
      targets.map((cell) => ({ cell, slotCode: null })),
    )
    if (ok) setSelectedIds(new Set())
  }

  const removeSelected = async () => {
    if (selectedCells.length === 0) return
    const ok = await onRemoveSlots(selectedCells)
    if (ok) setSelectedIds(new Set())
  }

  const term = searchTerm.trim().toLowerCase()
  const matchesFilter = (cell: BoxLayoutItem) => {
    if (filterPhase && cell.phase !== filterPhase) return false
    if (term && !(cell.slotCode ?? '').toLowerCase().includes(term) && !(cell.crabCode ?? '').toLowerCase().includes(term)) return false
    return true
  }

  const renderCell = (cell: BoxLayoutItem) => {
    const style = PHASE_STYLES[cell.phase]
    const PhaseIcon = style.icon
    const isSel = selected?.slotId === cell.slotId
    const isMulti = selectedIds.has(cell.slotId)
    const isFound = highlighted?.slotId === cell.slotId
    const isEditing = editingSlotId === cell.slotId
    const previewCode = autoPreview?.assignments.get(cell.slotId)
    const isDup = autoPreview?.duplicates.has(cell.slotId) ?? false
    const dim = (filterPhase || term) && !matchesFilter(cell)

    if (isEditing) {
      return (
        <div
          key={cell.slotId}
          className="op-cell is-selected"
          style={{ ['--cell-bg' as string]: style.bg, ['--cell-border' as string]: style.border, ['--cell-ink' as string]: style.ink }}
        >
          <input
            ref={editInputRef}
            className="op-cell__input"
            aria-label={`Nhập số hộp cho Tầng ${cell.tierNo ?? '?'} Cột ${cell.columnNo ?? '?'}`}
            value={editingText}
            maxLength={30}
            onChange={(e) => { setEditingText(e.target.value); setManualError(null) }}
            onKeyDown={(e) => {
              if (e.key === 'Enter') {
                e.preventDefault()
                void commitManualEdit(cell)
              } else if (e.key === 'Escape') {
                e.preventDefault()
                setEditingSlotId(null)
                setManualError(null)
              }
            }}
          />
          <span className="op-cell__sub">Enter lưu</span>
        </div>
      )
    }

    return (
      <button
        key={cell.slotId}
        id={`rack-cell-${cell.slotId}`}
        type="button"
        className={[
          'op-cell',
          cell.phase === 'Unnumbered' ? 'is-unnumbered' : '',
          dim ? 'is-dim' : '',
          isSel ? 'is-selected' : '',
          isMulti ? 'is-multi' : '',
          isDup ? 'is-dup' : '',
          isFound ? 'is-found' : '',
        ].filter(Boolean).join(' ')}
        style={{ ['--cell-bg' as string]: style.bg, ['--cell-border' as string]: style.border, ['--cell-ink' as string]: style.ink }}
        title={[
          cell.slotCode ? `Hộp ${cell.slotCode}` : 'Chưa gán số',
          style.label,
          cell.rowCode ? `Dãy ${cell.rowCode} · Kệ ${cell.rackNo} · Tầng ${cell.tierNo} · Cột ${cell.columnNo}` : '',
          cell.crabCode ? `Cua ${shortCode(cell.crabCode)}` : '',
        ].filter(Boolean).join(' · ')}
        aria-label={`${cell.slotCode ? `Hộp ${cell.slotCode}` : `Ô trống Dãy ${cell.rowCode ?? '?'} Kệ ${cell.rackNo ?? '?'} Tầng ${cell.tierNo ?? '?'} Cột ${cell.columnNo ?? '?'}`} · ${style.label}`}
        onPointerDown={(e) => {
          if (e.button !== 0 || manualMode) return
          dragRef.current = { active: true, moved: false, startSlot: cell }
        }}
        onPointerEnter={(e) => {
          if (!dragRef.current.active || e.buttons !== 1 || !dragRef.current.startSlot) return
          if (dragRef.current.startSlot.slotId !== cell.slotId) {
            dragRef.current.moved = true
            selectRect(dragRef.current.startSlot, cell)
          }
        }}
        onClick={(e) => handleCellClick(cell, e)}
        onDoubleClick={() => startManualEdit(cell)}
        onKeyDown={(e) => handleCellKeyDown(cell, e)}
      >
        {previewCode ? (
          <span className={`op-cell__preview ${isDup ? 'is-dup' : ''}`}>→ {previewCode}</span>
        ) : (
          <span className="op-cell__code">{cell.slotCode ?? '—'}</span>
        )}
        <span className="op-cell__sub">
          <PhaseIcon size={10} aria-hidden="true" />
          <span>{(cell.phase === 'Growing' || cell.phase === 'Graded' || cell.phase === 'Allocated') && cell.crabCode ? cell.crabCode.slice(-4) : style.short}</span>
        </span>
        {isMulti && <span className="op-cell__check" aria-hidden="true"><Check size={11} weight="bold" /></span>}
      </button>
    )
  }

  return (
    <div className="op-stack">
      {/* Thanh công cụ chế độ chọn & sửa số */}
      <div className="op-rack-nav">
        {(rowCodes.length > 1 || looseTotal > 0) && (
          <div className="op-rack-pills" role="tablist" aria-label="Chọn dãy kệ">
            {rowCodes.map((row) => (
              <button
                key={row}
                type="button"
                role="tab"
                aria-selected={activeRow === row}
                className={`op-rack-pill ${activeRow === row ? 'is-on' : ''}`}
                onClick={() => pickRow(row)}
              >
                Dãy {row} <small>({racksOf(row).boxes})</small>
              </button>
            ))}
            {looseTotal > 0 && (
              <button
                type="button"
                role="tab"
                aria-selected={activeRow === '__unpositioned__'}
                className={`op-rack-pill ${activeRow === '__unpositioned__' ? 'is-on' : ''}`}
                onClick={() => pickRow('__unpositioned__')}
              >
                Hộp chưa xếp kệ <small>({looseTotal})</small>
              </button>
            )}
          </div>
        )}

        <div className="op-inline" style={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
          {activeRow !== '__unpositioned__' && racksInRow.length > 0 ? (
            racksInRow.length > 10 ? (() => {
              const activeIdx = activeRack === 'ALL' ? -1 : racksInRow.findIndex((r) => r.rackNo === activeRack)
              return (
                <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }} role="navigation" aria-label="Chọn kệ 2D">
                  <button
                    type="button"
                    className="rd-iconbtn"
                    disabled={activeIdx <= 0}
                    onClick={() => {
                      if (activeIdx > 0) setPickedRack(racksInRow[activeIdx - 1].rackNo)
                    }}
                    aria-label="Kệ trước"
                  >
                    <ChevronLeft size={18} />
                  </button>
                  <Select
                    sm
                    value={activeRack === 'ALL' ? 'ALL' : String(activeRack)}
                    onChange={(e) => {
                      const val = e.target.value
                      setPickedRack(val === 'ALL' ? 'ALL' : Number(val))
                    }}
                    aria-label="Chọn kệ"
                  >
                    {racksInRow.map((r) => (
                      <option key={r.rackNo} value={String(r.rackNo)}>
                        {nameOf(activeRow, r.rackNo)} ({r.total} hộp)
                      </option>
                    ))}
                    <option value="ALL">
                      {rowCodes.length > 1 ? `Cả dãy ${activeRow}` : 'Tất cả kệ'} ({racksInRow.length} kệ · {rowTotalBoxes} hộp)
                    </option>
                  </Select>
                  <button
                    type="button"
                    className="rd-iconbtn"
                    disabled={activeIdx < 0 || activeIdx >= racksInRow.length - 1}
                    onClick={() => {
                      if (activeIdx >= 0 && activeIdx < racksInRow.length - 1) setPickedRack(racksInRow[activeIdx + 1].rackNo)
                    }}
                    aria-label="Kệ sau"
                  >
                    <ChevronRight size={18} />
                  </button>
                </div>
              )
            })() : (
              <div className="op-rack-pills" role="tablist" aria-label="Chọn kệ">
                {racksInRow.length > 1 && (
                  <button
                    type="button"
                    role="tab"
                    aria-selected={activeRack === 'ALL'}
                    className={`op-rack-pill ${activeRack === 'ALL' ? 'is-on' : ''}`}
                    onClick={() => setPickedRack('ALL')}
                  >
                    {rowCodes.length > 1 ? `Cả dãy ${activeRow}` : 'Tất cả kệ'} ({racksInRow.length})
                  </button>
                )}
                {racksInRow.map((r) => (
                  <button
                    key={r.rackNo}
                    type="button"
                    role="tab"
                    aria-selected={activeRack === r.rackNo}
                    className={`op-rack-pill ${activeRack === r.rackNo ? 'is-on' : ''}`}
                    onClick={() => setPickedRack(r.rackNo)}
                  >
                    {nameOf(activeRow, r.rackNo)} <small>({r.total})</small>
                  </button>
                ))}
              </div>
            )
          ) : <span />}

          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
            <OpBtn
              type="button"
              sm
              variant={multiSelectMode ? 'primary' : 'ghost'}
              aria-pressed={multiSelectMode}
              onClick={() => {
                setMultiSelectMode((v) => !v)
                if (manualMode) { setManualMode(false); setEditingSlotId(null) }
              }}
            >
              <CheckSquare size={15} /> {multiSelectMode ? 'Đang chọn nhiều' : 'Chọn nhiều'}
            </OpBtn>
            <OpBtn
              type="button"
              sm
              variant={manualMode ? 'primary' : 'ghost'}
              aria-pressed={manualMode}
              onClick={() => {
                setManualMode((v) => !v)
                setMultiSelectMode(false)
                setSelectedIds(new Set())
                setShowAutoPanel(false)
                if (manualMode) setEditingSlotId(null)
              }}
            >
              <Pencil size={15} /> {manualMode ? 'Đang sửa số tay' : 'Sửa số tay'}
            </OpBtn>
            {visibleCells.length > 0 && (
              <OpBtn
                type="button"
                sm
                variant="ghost"
                onClick={() => {
                  setMultiSelectMode(true)
                  setManualMode(false)
                  // Cộng dồn: chọn hết kệ này rồi sang kệ khác chọn tiếp.
                  setSelectedIds((prev) => new Set([...prev, ...visibleCells.map((c) => c.slotId)]))
                }}
              >
                Chọn tất cả ({visibleCells.length})
              </OpBtn>
            )}
          </div>
        </div>
      </div>

      {manualMode && (
        <OpNote tone="info">
          <b>Chế độ sửa số tay:</b> bấm vào bất kỳ ô nào, gõ số hộp rồi nhấn <b>Enter</b> để lưu và tự nhảy sang ô kế tiếp (<b>Esc</b> để huỷ).
        </OpNote>
      )}
      {manualError && <OpNote tone="danger">{manualError}</OpNote>}

      {/* Thanh hành động hàng loạt khi có ô được chọn */}
      {selectedIds.size > 0 && (
        <div className="op-bulk-bar">
          <div className="op-bulk-bar__head">
            <b>Đã chọn {selectedIds.size} ô</b>
            <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
              <OpBtn
                type="button"
                sm
                variant={showAutoPanel ? 'primary' : 'ghost'}
                onClick={() => {
                  if (!showAutoPanel) setStartFrom(nextSlotNumber)
                  setShowAutoPanel((v) => !v)
                }}
              >
                <Sparkles size={15} /> Đánh số tự động
              </OpBtn>
              <OpBtn type="button" sm variant="ghost" disabled={isPending} onClick={() => void applyBulkStatus('Maintenance')}>
                <Wrench size={15} /> Đặt bảo trì / hỏng
              </OpBtn>
              <OpBtn type="button" sm variant="ghost" disabled={isPending} onClick={() => void applyBulkStatus('Available')}>
                <RotateCcw size={15} /> Đặt trống
              </OpBtn>
              <OpBtn type="button" sm variant="ghost" disabled={isPending} onClick={() => void clearSelectedNumbers()}>
                <Eraser size={15} /> Xoá số
              </OpBtn>
              <OpBtn type="button" sm variant="danger" disabled={isPending} onClick={() => void removeSelected()}>
                <Trash2 size={15} /> Xoá ô
              </OpBtn>
              <OpBtn
                type="button"
                sm
                variant="ghost"
                onClick={() => { setSelectedIds(new Set()); setShowAutoPanel(false); setConfirmOccupied(false) }}
              >
                Bỏ chọn
              </OpBtn>
            </div>
          </div>

          {showAutoPanel && !codes && (codesQuery.isError
            ? <OpError error={codesQuery.error} onRetry={() => void codesQuery.refetch()} />
            : <OpLoading label="Đang tải các số hộp đã dùng…" />)}
          {showAutoPanel && autoPreview && (
            <div className="op-stack">
              <div className="op-form__row">
                <Field label="Số bắt đầu">
                  <NumberInput value={startFrom} max={1_000_000} onChange={setStartFrom} />
                </Field>
                <Field label="Định dạng">
                  <Select value={String(width)} onChange={(e) => setWidth(Number(e.target.value))}>
                    <option value="1">1, 2, 3…</option>
                    <option value="3">001, 002…</option>
                    <option value="4">0001, 0002…</option>
                  </Select>
                </Field>
                <Field label="Hướng ngang">
                  <Select value={horizontal} onChange={(e) => setHorizontal(e.target.value as HorizontalDir)}>
                    <option value="LeftToRight">Trái → Phải</option>
                    <option value="RightToLeft">Phải → Trái</option>
                  </Select>
                </Field>
                <Field label="Hướng tầng">
                  <Select value={vertical} onChange={(e) => setVertical(e.target.value as VerticalDir)}>
                    <option value="TopToBottom">Từ trên xuống</option>
                    <option value="BottomToTop">Từ dưới lên</option>
                  </Select>
                </Field>
                <Field label="Thứ tự">
                  <Select value={order} onChange={(e) => setOrder(e.target.value as NumberOrder)}>
                    <option value="RowFirst">Hết hàng ngang rồi đổi tầng</option>
                    <option value="ColFirst">Hết cột dọc rồi đổi cột</option>
                  </Select>
                </Field>
                <Field label="Tiền tố">
                  <Input value={prefix} maxLength={10} onChange={(e) => setPrefix(e.target.value)} placeholder="VD: A1-" />
                </Field>
              </div>

              {autoPreview.skippedOccupied > 0 && !confirmOccupied && (
                <label className="op-check">
                  <input type="checkbox" checked={confirmOccupied} onChange={(e) => setConfirmOccupied(e.target.checked)} />
                  <span>
                    Có <b>{autoPreview.skippedOccupied} hộp đang nuôi cua</b> trong vùng chọn đang được giữ nguyên số. Tích vào đây nếu bạn chắc chắn muốn đánh số lại cả những hộp đang có cua.
                  </span>
                </label>
              )}
              {confirmOccupied && selectedCells.some((c) => c.status === 'Occupied') && (
                <label className="op-check">
                  <input type="checkbox" checked={confirmOccupied} onChange={(e) => setConfirmOccupied(e.target.checked)} />
                  <span className="op-danger"><b>Xác nhận đánh số lại cả hộp đang nuôi cua.</b></span>
                </label>
              )}

              {autoPreview.duplicates.size > 0 && (
                <OpNote tone="danger">
                  Số hộp bị trùng trong trại ({autoPreview.conflictCodes.slice(0, 6).join(', ')}). Hãy đổi số bắt đầu hoặc tiền tố trước khi áp dụng.
                </OpNote>
              )}

              <div className="op-inline" style={{ justifyContent: 'flex-end', gap: 8 }}>
                <OpBtn type="button" sm variant="ghost" onClick={() => setShowAutoPanel(false)}>Đóng xem trước</OpBtn>
                <OpBtn
                  type="button"
                  sm
                  disabled={
                    isPending
                    || autoPreview.ordered.length === 0
                    || autoPreview.duplicates.size > 0
                    || autoPreview.invalidLengthIds.size > 0
                  }
                  onClick={() => void applyAutoNumbers()}
                >
                  {isPending ? 'Đang lưu…' : `Áp dụng cho ${autoPreview.ordered.length} ô`}
                </OpBtn>
              </div>
            </div>
          )}
        </div>
      )}

      {/* Lưới 2D */}
      <QueryView query={query}>{() => <>
      <div className="op-rack-scroll">
        {looseGroupOf.size > 0 ? (
          <div className="op-rack-frame">
            <div className="op-rack-frame__head">
              <span>Hộp lẻ chưa khai vị trí kệ</span>
              <small>{looseTotal} hộp</small>
            </div>
            <div className="op-boxes">
              {visibleCells.map(renderCell)}
              {isPlacingSingleBox && onPlaceLooseBox && (
                <button
                  type="button"
                  disabled={!canPlaceSingleBox}
                  className="op-cell is-ghost-add is-placing"
                  aria-label={`Thêm hộp ${codeLabel} vào khu chưa xếp kệ`}
                  onClick={() => void onPlaceLooseBox()}
                >
                  <span className="op-cell__ghost-active" aria-hidden="true">+ #{codeLabel}</span>
                  <span className="op-cell__sub">Chưa xếp</span>
                </button>
              )}
            </div>
            <Pager
              page={safeLoosePage}
              pageSize={LOOSE_2D_PAGE_SIZE}
              total={looseTotal}
              unit="hộp"
              onChange={setLoosePage}
            />
          </div>
        ) : (
          <div className="op-rack-row">
            {visibleRacks.map((rack, rackIdx) => {
              const maxTier = rack.tiers.length
              const maxCol = rack.cols.length
              const showColExpand = Boolean(isPlacingSingleBox && onPlaceBox && maxCol < MAX_RACK_COLUMNS)
              const showTierExpand = Boolean(isPlacingSingleBox && onPlaceBox && maxTier < MAX_RACK_TIERS)
              const expandColNo = maxCol + 1
              const expandTierNo = maxTier + 1
              const gridCols = rack.cols.length + (showColExpand ? 1 : 0)

              return (
              <div key={`${rack.rowCode}|${rack.rackNo}`} style={{ display: 'contents' }}>
                {rackIdx > 0 && <div className="op-rack-post" aria-hidden="true" title="Trụ kệ" />}
                <div className="op-rack-frame" aria-label={rack.rackName}>
                  <div className="op-rack-frame__head">
                    <span className="op-rack-frame__title">
                      <b>{rack.rackName}</b>
                      <small>{rack.cols.length} ngang × {rack.tiers.length} tầng</small>
                    </span>
                    {(onRenameRack || onResizeRack || onDeleteRack) && (
                      <span className="op-rack-frame__actions">
                        {onRenameRack && (
                          <button
                            type="button"
                            className="op-rack-mini-btn"
                            disabled={isPending}
                            title={`Đổi tên ${rack.rackName}`}
                            onClick={() => onRenameRack(rack.rowCode, rack.rackNo, rack.rackName)}
                          >
                            <Pencil size={12} /> Đổi tên
                          </button>
                        )}
                        {onResizeRack && (
                          <button
                            type="button"
                            className="op-rack-mini-btn"
                            disabled={isPending}
                            title={`Sửa kích thước ${rack.rackName}`}
                            onClick={() => onResizeRack({
                              rowCode: rack.rowCode,
                              rackNo: rack.rackNo,
                              rackName: rack.rackName,
                              columns: rack.cols.length,
                              tiers: rack.tiers.length,
                            }, rack.cells)}
                          >
                            <Maximize2 size={12} /> Sửa cỡ
                          </button>
                        )}
                        {onDeleteRack && (
                          <button
                            type="button"
                            className="op-rack-mini-btn is-danger"
                            disabled={isPending}
                            title={`Xoá ${rack.rackName}`}
                            onClick={() => onDeleteRack(rack.rowCode, rack.rackNo, rack.rackName, rack.cells)}
                          >
                            <Trash2 size={12} /> Xoá
                          </button>
                        )}
                      </span>
                    )}
                  </div>
                  <div className="op-rack-tiers">
                    {showTierExpand && onPlaceBox && (
                      <div className="op-rack-tier is-tier-expand">
                        <span className="op-tier-label" title={`Tầng mới ${expandTierNo}`}>+T{expandTierNo}</span>
                        <button
                          type="button"
                          disabled={!canPlaceSingleBox}
                          className="op-ghost-tier-btn"
                          aria-label={`Đặt hộp ${codeLabel} vào ${rack.rackName} tầng ${expandTierNo} cột 1`}
                          onClick={() =>
                            void onPlaceBox({
                              rowCode: rack.rowCode,
                              rackNo: rack.rackNo,
                              rackName: rack.rackName,
                              tierNo: expandTierNo,
                              columnNo: 1,
                            })
                          }
                        >
                          <span>+ Thêm hộp lên tầng mới (T{expandTierNo}, C1)</span>
                          <span className="op-ghost-tier-btn__code">#{codeLabel}</span>
                        </button>
                      </div>
                    )}
                    {rack.tiers.map((tierNo) => (
                      <div key={tierNo} className="op-rack-tier">
                        <span className="op-tier-label" title={`Tầng ${tierNo}`}>T{tierNo}</span>
                        <div
                          className="op-rack-tier-cells"
                          style={{ gridTemplateColumns: `repeat(${gridCols}, minmax(46px, 1fr))` }}
                        >
                          {rack.cols.map((colNo) => {
                            const cell = rack.byCoord.get(`${tierNo}:${colNo}`)
                            if (!cell || !inView(cell)) {
                              if (cell || !onPlaceBox) {
                                return (
                                  <div
                                    key={`gap-${tierNo}-${colNo}`}
                                    className="op-cell is-unnumbered is-dim"
                                    aria-hidden="true"
                                    style={{ cursor: 'default' }}
                                  >
                                    <span />
                                    <span className="op-cell__code">·</span>
                                    <span />
                                  </div>
                                )
                              }
                              return (
                                <button
                                  key={`gap-${tierNo}-${colNo}`}
                                  type="button"
                                  disabled={!canPlaceSingleBox}
                                  className={`op-cell is-ghost-add${isPlacingSingleBox ? ' is-placing' : ''}`}
                                  title={`Đặt hộp #${codeLabel} vào ${rack.rackName} · Tầng ${tierNo} · Cột ${colNo}`}
                                  aria-label={`Đặt hộp ${codeLabel} vào ${rack.rackName} tầng ${tierNo} cột ${colNo}`}
                                  onClick={() =>
                                    void onPlaceBox({
                                      rowCode: rack.rowCode,
                                      rackNo: rack.rackNo,
                                      rackName: rack.rackName,
                                      tierNo,
                                      columnNo: colNo,
                                    })
                                  }
                                >
                                  <span className="op-cell__ghost-rest" aria-hidden="true">+</span>
                                  <span className="op-cell__ghost-active" aria-hidden="true">+ #{codeLabel}</span>
                                  <span className="op-cell__sub">T{tierNo}·C{colNo}</span>
                                </button>
                              )
                            }
                            return renderCell(cell)
                          })}
                          {showColExpand && onPlaceBox && (
                            <button
                              key={`expand-${tierNo}-${expandColNo}`}
                              type="button"
                              disabled={!canPlaceSingleBox}
                              className="op-cell is-ghost-add is-placing is-edge-expand"
                              title={`Mở rộng tầng ${tierNo} thêm cột ${expandColNo}: đặt hộp #${codeLabel}`}
                              aria-label={`Đặt hộp ${codeLabel} vào ${rack.rackName} tầng ${tierNo} cột ${expandColNo}`}
                              onClick={() =>
                                void onPlaceBox({
                                  rowCode: rack.rowCode,
                                  rackNo: rack.rackNo,
                                  rackName: rack.rackName,
                                  tierNo,
                                  columnNo: expandColNo,
                                })
                              }
                            >
                              <span className="op-cell__ghost-active" aria-hidden="true">+ #{codeLabel}</span>
                              <span className="op-cell__sub">+ C{expandColNo}</span>
                            </button>
                          )}
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              </div>
              )
            })}
          </div>
        )}
      </div>
      {activeRow !== '__unpositioned__' && activeRack === 'ALL' && (
        <Pager page={safeRackPage} pageSize={RACKS_2D_PAGE_SIZE} total={racksInRow.length} unit="kệ" onChange={setRackPage} />
      )}
      </>}</QueryView>

      {/* Chú giải màu & ký hiệu */}
      <div className="op-legend-row" aria-label="Chú giải trạng thái hộp">
        {PHASE_LEGEND.map((phase) => {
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
      {pendingOccupiedEdit && (
        <OpConfirm
          title="Xác nhận đổi số hộp"
          confirmLabel="Đổi số"
          pending={isPending}
          onClose={() => setPendingOccupiedEdit(null)}
          onConfirm={() => void performManualEdit(pendingOccupiedEdit.cell, pendingOccupiedEdit.trimmed)}
        >
          <p>
            Hộp <b>{pendingOccupiedEdit.cell.slotCode}</b> đang nuôi cua. Bạn chắc chắn muốn đổi số hộp thành &ldquo;{pendingOccupiedEdit.trimmed}&rdquo;?
          </p>
        </OpConfirm>
      )}
    </div>
  )
}
