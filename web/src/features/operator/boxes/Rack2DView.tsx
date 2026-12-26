import { useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import { Check, CheckSquare, ChevronLeft, ChevronRight, Eraser, Maximize2, Pencil, RotateCcw, Sparkles, Trash2, Wrench } from '../../../shared/ui/icons'
import {
  Field, Input, NumberInput, OpBtn, OpConfirm, OpNote, Pager, Select,
} from '../../../shared/ui/console'
import { PHASE_LEGEND, PHASE_STYLES } from './boxPalette'
import type {
  AutoNumberOptions, BoxLayoutItem, BulkBoxItemPatch, HorizontalDir, NumberOrder, VerticalDir,
} from './boxTypes'
import { MAX_RACK_COLUMNS, MAX_RACK_TIERS } from './boxTypes'
import {
  findDuplicateSlotCode, isValidSlotCode, nextCellInOrder, previewAutoNumbering, suggestNextSlotNumber,
} from './numberingEngine'
import { shortCode } from '../../../shared/lib/shortCode'

interface Props {
  items: readonly BoxLayoutItem[]
  allFarmSlots: readonly BoxLayoutItem[]
  filterPhase: string
  searchTerm: string
  selectedSlotId: number | null
  highlightedSlotId: number | null
  focusToken: number
  isPending: boolean
  onSelectSlot: (slotId: number | null) => void
  onApplyBulk: (label: string, updates: BulkBoxItemPatch[], confirmOccupiedRename?: boolean) => Promise<boolean>
  onRemoveSlots: (slotIds: number[]) => Promise<boolean>
  onRenameRack?: (rowCode: string, rackNo: number, currentName: string) => void
  onResizeRack?: (rack: { rowCode: string; rackNo: number; rackName: string; columns: number; tiers: number }) => void
  onDeleteRack?: (rowCode: string, rackNo: number, rackName: string, slotIds: number[]) => void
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
  rackNo: number
  rackName: string
  tiers: number[]
  cols: number[]
  byCoord: Map<string, BoxLayoutItem>
}

const LOOSE_2D_PAGE_SIZE = 100
const LARGE_ROW_RACK_THRESHOLD = 4
const LARGE_ROW_BOX_THRESHOLD = 200

export default function Rack2DView({
  items,
  allFarmSlots,
  filterPhase,
  searchTerm,
  selectedSlotId,
  highlightedSlotId,
  focusToken,
  isPending,
  onSelectSlot,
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
  const codeLabel = nextPlacementCode.trim() || String(suggestNextSlotNumber(allFarmSlots))
  const { allFarmCoords, farmBoundsByRack } = useMemo(() => {
    const coords = new Set<string>()
    const bounds = new Map<string, { maxTier: number; maxCol: number }>()
    for (const s of allFarmSlots) {
      if (s.rowCode && s.rackNo && s.tierNo && s.columnNo) {
        coords.add(`${s.rowCode}:${s.rackNo}:${s.tierNo}:${s.columnNo}`)
        const key = `${s.rowCode}:${s.rackNo}`
        const cur = bounds.get(key) ?? { maxTier: 1, maxCol: 1 }
        cur.maxTier = Math.max(cur.maxTier, s.tierNo)
        cur.maxCol = Math.max(cur.maxCol, s.columnNo)
        bounds.set(key, cur)
      }
    }
    return { allFarmCoords: coords, farmBoundsByRack: bounds }
  }, [allFarmSlots])
  const positioned = useMemo(
    () => items.filter((b) => b.rowCode && b.rackNo && b.tierNo && b.columnNo),
    [items],
  )
  const unpositioned = useMemo(
    () => items.filter((b) => !b.rowCode || !b.rackNo || !b.tierNo || !b.columnNo),
    [items],
  )

  const rowCodes = useMemo(() => {
    const set = [...new Set(positioned.map((b) => b.rowCode!))]
    set.sort((a, b) => a.localeCompare(b, 'en', { numeric: true }))
    return set
  }, [positioned])

  const [activeRow, setActiveRow] = useState<string>(() => rowCodes[0] ?? (unpositioned.length ? '__unpositioned__' : ''))
  // 'ALL' = xem toàn bộ các kệ trong Dãy cạnh nhau (cho dãy gọn); dãy nhiều kệ/hộp tự mở từng kệ để tránh cuộn ngang quá dài.
  const [activeRack, setActiveRack] = useState<number | 'ALL'>('ALL')
  const [loosePage, setLoosePage] = useState(1)
  const userChoseAllRef = useRef(false)

  useEffect(() => {
    if (activeRow === '__unpositioned__' && unpositioned.length > 0) return
    if (rowCodes.length > 0 && !rowCodes.includes(activeRow)) {
      userChoseAllRef.current = false
      setActiveRow(rowCodes[0])
      setActiveRack('ALL')
    } else if (rowCodes.length === 0 && unpositioned.length > 0) {
      setActiveRow('__unpositioned__')
    }
  }, [rowCodes, unpositioned.length, activeRow])

  const lastJumpKeyRef = useRef<string>('')
  // Khi tìm kiếm hoặc đổi chế độ 3D -> 2D, tự nhảy sang đúng Dãy/Kệ/trang hộp lẻ chứa ô đó.
  useEffect(() => {
    const targetId = highlightedSlotId ?? selectedSlotId
    if (!targetId) {
      lastJumpKeyRef.current = ''
      return
    }
    const jumpKey = `${focusToken}:${highlightedSlotId ?? ''}:${selectedSlotId ?? ''}`
    if (jumpKey === lastJumpKeyRef.current) return
    lastJumpKeyRef.current = jumpKey

    const target = allFarmSlots.find((s) => s.slotId === targetId)
    if (!target) return
    if (!target.rowCode || !target.rackNo || !target.tierNo || !target.columnNo) {
      setActiveRow('__unpositioned__')
      const idx = unpositioned.findIndex((s) => s.slotId === targetId)
      if (idx >= 0) setLoosePage(Math.floor(idx / LOOSE_2D_PAGE_SIZE) + 1)
      return
    }
    const targetRowSlots = positioned.filter((s) => s.rowCode === target.rowCode)
    const targetRowRacks = new Set(targetRowSlots.map((s) => s.rackNo)).size
    const targetRowIsLarge = targetRowRacks > LARGE_ROW_RACK_THRESHOLD || targetRowSlots.length > LARGE_ROW_BOX_THRESHOLD
    setActiveRow(target.rowCode)
    setActiveRack((prev) => (prev === 'ALL' && (!targetRowIsLarge || userChoseAllRef.current) ? 'ALL' : target.rackNo!))
  }, [focusToken, highlightedSlotId, selectedSlotId, allFarmSlots, positioned, unpositioned])

  const racksInRow = useMemo(() => {
    if (activeRow === '__unpositioned__') return []
    const inRow = positioned.filter((b) => b.rowCode === activeRow)
    const rackNos = [...new Set(inRow.map((b) => b.rackNo!))].sort((a, b) => a - b)
    return rackNos.map((rackNo): RackGroup => {
      const cells = inRow.filter((b) => b.rackNo === rackNo)
      const maxTier = cells.reduce((m, c) => Math.max(m, c.tierNo!), 1)
      const maxCol = cells.reduce((m, c) => Math.max(m, c.columnNo!), 1)
      const byCoord = new Map<string, BoxLayoutItem>()
      for (const c of cells) byCoord.set(`${c.tierNo}:${c.columnNo}`, c)
      const storedName = cells.find((c) => c.rackName?.trim())?.rackName?.trim()
      const defaultName = rowCodes.length > 1 ? `Kệ ${activeRow}${rackNo}` : `Kệ ${rackNo}`
      return {
        rackNo,
        rackName: storedName || defaultName,
        tiers: Array.from({ length: maxTier }, (_, i) => maxTier - i), // Tầng cao trên, tầng 1 dưới đáy
        cols: Array.from({ length: maxCol }, (_, i) => i + 1),
        byCoord,
      }
    })
  }, [positioned, activeRow, rowCodes.length])

  const rowTotalBoxes = useMemo(
    () => racksInRow.reduce((sum, r) => sum + r.byCoord.size, 0),
    [racksInRow],
  )
  const isLargeRow = racksInRow.length > LARGE_ROW_RACK_THRESHOLD || rowTotalBoxes > LARGE_ROW_BOX_THRESHOLD

  useEffect(() => {
    if (activeRack === 'ALL' && isLargeRow && !userChoseAllRef.current && racksInRow.length > 0) {
      setActiveRack(racksInRow[0].rackNo)
    }
  }, [activeRack, isLargeRow, racksInRow])

  const visibleRacks = useMemo(
    () => (activeRack === 'ALL' ? racksInRow : racksInRow.filter((r) => r.rackNo === activeRack)),
    [racksInRow, activeRack],
  )

  useEffect(() => {
    if (activeRack !== 'ALL' && !racksInRow.some((r) => r.rackNo === activeRack)) {
      setActiveRack(isLargeRow && racksInRow.length > 0 ? racksInRow[0].rackNo : 'ALL')
    }
  }, [racksInRow, activeRack, isLargeRow])

  const loosePages = Math.max(1, Math.ceil(unpositioned.length / LOOSE_2D_PAGE_SIZE))
  const safeLoosePage = Math.min(loosePage, loosePages)
  const pagedUnpositioned = useMemo(
    () => unpositioned.slice((safeLoosePage - 1) * LOOSE_2D_PAGE_SIZE, safeLoosePage * LOOSE_2D_PAGE_SIZE),
    [unpositioned, safeLoosePage],
  )

  const visibleCells = useMemo(() => {
    if (activeRow === '__unpositioned__') return pagedUnpositioned
    return visibleRacks.flatMap((r) => [...r.byCoord.values()])
  }, [activeRow, pagedUnpositioned, visibleRacks])

  // Chế độ chọn nhiều & kéo chọn chuột
  const [multiSelectMode, setMultiSelectMode] = useState(false)
  const [selectedIds, setSelectedIds] = useState<Set<number>>(() => new Set())
  const dragRef = useRef<{ active: boolean; moved: boolean; startSlot: BoxLayoutItem | null }>({
    active: false,
    moved: false,
    startSlot: null,
  })
  const suppressClickRef = useRef(false)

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
  const [startFrom, setStartFrom] = useState<number | null>(() => suggestNextSlotNumber(allFarmSlots))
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
    () => items.filter((s) => selectedIds.has(s.slotId)),
    [items, selectedIds],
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
    if (!showAutoPanel || selectedCells.length === 0) return null
    return previewAutoNumbering(selectedCells, allFarmSlots, autoOpts, confirmOccupied)
  }, [showAutoPanel, selectedCells, allFarmSlots, autoOpts, confirmOccupied])

  // Bản đồ vị trí cột toàn cục trong Dãy để kéo chọn hình chữ nhật qua nhiều kệ mượt mà.
  const globalColMap = useMemo(() => {
    const map = new Map<number, { tier: number; x: number }>()
    let offset = 0
    for (const r of visibleRacks) {
      for (const c of r.byCoord.values()) {
        map.set(c.slotId, { tier: c.tierNo!, x: offset + c.columnNo! })
      }
      offset += r.cols.length
    }
    return map
  }, [visibleRacks])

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
      [{ slotId: cell.slotId, updateSlotCode: true, slotCode: trimmed || null }],
      cell.status === 'Occupied',
    )
    if (!ok) return
    setPendingOccupiedEdit(null)
    const next = nextCellInOrder(visibleCells, cell.slotId, autoOpts)
    if (next && manualMode) startManualEdit(next)
    else setEditingSlotId(null)
  }

  const commitManualEdit = async (cell: BoxLayoutItem) => {
    const trimmed = editingText.trim()
    if (trimmed && !isValidSlotCode(trimmed)) {
      setManualError('Số hộp chỉ dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).')
      return
    }
    if (trimmed) {
      const dup = findDuplicateSlotCode(cell.slotId, trimmed, allFarmSlots)
      if (dup) {
        setManualError(`Trùng số hộp ${trimmed} (đang ở Dãy ${dup.rowCode ?? '?'} · Kệ ${dup.rackNo ?? '?'}).`)
        return
      }
    }
    if (trimmed === (cell.slotCode ?? '')) {
      const next = nextCellInOrder(visibleCells, cell.slotId, autoOpts)
      if (next) startManualEdit(next)
      else setEditingSlotId(null)
      return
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
    if (e.shiftKey && selectedSlotId) {
      const anchor = allFarmSlots.find((s) => s.slotId === selectedSlotId)
      if (anchor) {
        selectRect(anchor, cell)
        return
      }
    }
    onSelectSlot(cell.slotId)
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
    const updates: BulkBoxItemPatch[] = autoPreview.ordered.map((c) => ({
      slotId: c.slotId,
      updateSlotCode: true,
      slotCode: autoPreview.assignments.get(c.slotId)!,
    }))
    if (updates.length === 0) return
    const ok = await onApplyBulk(
      `Đánh số tự động ${updates.length} ô`,
      updates,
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
      targets.map((c) => ({ slotId: c.slotId, updateSlotCode: false, status })),
    )
    if (ok) setSelectedIds(new Set())
  }

  const clearSelectedNumbers = async () => {
    const targets = selectedCells.filter((c) => c.status !== 'Occupied' && c.slotCode !== null)
    if (targets.length === 0) return
    const ok = await onApplyBulk(
      `Xoá số ${targets.length} ô`,
      targets.map((c) => ({ slotId: c.slotId, updateSlotCode: true, slotCode: null })),
    )
    if (ok) setSelectedIds(new Set())
  }

  const removeSelected = async () => {
    if (selectedIds.size === 0) return
    const ok = await onRemoveSlots([...selectedIds])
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
    const isSel = selectedSlotId === cell.slotId
    const isMulti = selectedIds.has(cell.slotId)
    const isFound = highlightedSlotId === cell.slotId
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
        {(rowCodes.length > 1 || unpositioned.length > 0) && (
          <div className="op-rack-pills" role="tablist" aria-label="Chọn dãy kệ">
            {rowCodes.map((row) => {
              const count = positioned.filter((b) => b.rowCode === row).length
              return (
                <button
                  key={row}
                  type="button"
                  role="tab"
                  aria-selected={activeRow === row}
                  className={`op-rack-pill ${activeRow === row ? 'is-on' : ''}`}
                  onClick={() => { userChoseAllRef.current = false; setActiveRow(row); setActiveRack('ALL'); setSelectedIds(new Set()) }}
                >
                  Dãy {row} <small>({count})</small>
                </button>
              )
            })}
            {unpositioned.length > 0 && (
              <button
                type="button"
                role="tab"
                aria-selected={activeRow === '__unpositioned__'}
                className={`op-rack-pill ${activeRow === '__unpositioned__' ? 'is-on' : ''}`}
                onClick={() => { setActiveRow('__unpositioned__'); setSelectedIds(new Set()) }}
              >
                Hộp chưa xếp kệ <small>({unpositioned.length})</small>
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
                      if (activeIdx > 0) {
                        userChoseAllRef.current = false
                        setActiveRack(racksInRow[activeIdx - 1].rackNo)
                      }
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
                      if (val === 'ALL') {
                        userChoseAllRef.current = true
                        setActiveRack('ALL')
                      } else {
                        userChoseAllRef.current = false
                        setActiveRack(Number(val))
                      }
                    }}
                    aria-label="Chọn kệ"
                  >
                    {racksInRow.map((r) => (
                      <option key={r.rackNo} value={String(r.rackNo)}>
                        {r.rackName} ({r.byCoord.size} hộp)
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
                      if (activeIdx >= 0 && activeIdx < racksInRow.length - 1) {
                        userChoseAllRef.current = false
                        setActiveRack(racksInRow[activeIdx + 1].rackNo)
                      }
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
                    onClick={() => { userChoseAllRef.current = true; setActiveRack('ALL') }}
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
                    onClick={() => { userChoseAllRef.current = false; setActiveRack(r.rackNo) }}
                  >
                    {r.rackName} <small>({r.byCoord.size})</small>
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
                  setSelectedIds(new Set(visibleCells.map((c) => c.slotId)))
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
                  if (!showAutoPanel) setStartFrom(suggestNextSlotNumber(allFarmSlots))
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
      <div className="op-rack-scroll">
        {activeRow === '__unpositioned__' ? (
          <div className="op-rack-frame">
            <div className="op-rack-frame__head">
              <span>Hộp lẻ chưa khai vị trí kệ</span>
              <small>{unpositioned.length} hộp</small>
            </div>
            <div className="op-boxes">
              {pagedUnpositioned.map(renderCell)}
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
              total={unpositioned.length}
              unit="hộp"
              onChange={setLoosePage}
            />
          </div>
        ) : (
          <div className="op-rack-row">
            {visibleRacks.map((rack, rackIdx) => {
              const farmBounds = farmBoundsByRack.get(`${activeRow}:${rack.rackNo}`)
              const maxTier = Math.max(rack.tiers[0] ?? 1, farmBounds?.maxTier ?? 1)
              const maxCol = Math.max(rack.cols[rack.cols.length - 1] ?? 1, farmBounds?.maxCol ?? 1)
              const showColExpand = Boolean(isPlacingSingleBox && onPlaceBox && maxCol < MAX_RACK_COLUMNS)
              const showTierExpand = Boolean(isPlacingSingleBox && onPlaceBox && maxTier < MAX_RACK_TIERS)
              const expandColNo = maxCol + 1
              const expandTierNo = maxTier + 1
              const gridCols = rack.cols.length + (showColExpand ? 1 : 0)

              return (
              <div key={rack.rackNo} style={{ display: 'contents' }}>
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
                            onClick={() => onRenameRack(activeRow, rack.rackNo, rack.rackName)}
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
                              rowCode: activeRow,
                              rackNo: rack.rackNo,
                              rackName: rack.rackName,
                              columns: rack.cols.length,
                              tiers: rack.tiers.length,
                            })}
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
                            onClick={() => onDeleteRack(activeRow, rack.rackNo, rack.rackName, [...rack.byCoord.values()].map((c) => c.slotId))}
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
                              rowCode: activeRow,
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
                            if (!cell) {
                              const occupiedByOtherFilter = allFarmCoords.has(
                                `${activeRow}:${rack.rackNo}:${tierNo}:${colNo}`,
                              )
                              if (occupiedByOtherFilter || !onPlaceBox) {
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
                                      rowCode: activeRow,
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
                                  rowCode: activeRow,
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
