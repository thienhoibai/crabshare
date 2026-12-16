/* /operator/boxes — Sơ đồ kệ hộp nuôi trực quan 2D + 3D (UC44):
   GET /api/boxes/layout, POST /api/boxes/wizard, PATCH /api/boxes/bulk, POST /api/boxes/remove, POST /api/boxes (thêm hộp lẻ). */
import { Suspense, lazy, useCallback, useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router'
import { Box, Camera, Grid3x3, Layers, Plus, Redo2, Trash2, Undo2 } from '../../shared/ui/icons'
import type { CreateBoxRequest, DeviceResponse, PagedResultOfBatchResponse } from '../../shared/api/api.gen'
import {
  Field, Input, OpBtn, OpConfirm, OpEmpty, OpFacts, OpHeading, OpLoading, OpNote, OpPanel, QueryView, Select, StatusBadge,
  errorMessage, http, toast, useGet,
} from '../../shared/ui/console'
import { useQueryClient } from '@tanstack/react-query'
import { isEnded, num, type FarmBox } from './opA'
import BoxDetailPanel from './boxes/BoxDetailPanel'
import Rack2DView from './boxes/Rack2DView'
import RackWizardModal, { type EditRackTarget } from './boxes/RackWizardModal'
import PairRailCameraDialog, { summarizeRacksForPairing } from './devices/PairRailCameraDialog'
import { PHASE_LEGEND, PHASE_STYLES } from './boxes/boxPalette'
import {
  advanceSlotCode,
  findDuplicateSlotCode,
  isValidSlotCode,
  suggestNextSlotNumber,
} from './boxes/numberingEngine'
import type {
  BoxLayoutItem, BoxLayoutResponse, BulkBoxItemPatch, BulkUndoEntry, BulkUpdateBoxesRequest, BulkUpdateBoxesResponse,
  RemoveBoxesRequest, RemoveBoxesResponse, RenameRackRequest,
} from './boxes/boxTypes'
import './boxes/boxes.css'

const Rack3DView = lazy(() => import('./boxes/twin3d/Rack3DView'))

const DRAFT_KEY = 'crabshare.boxes.sessionState'

export default function OperatorBoxes() {
  const queryClient = useQueryClient()
  const [params, setParams] = useSearchParams()
  const [viewMode, setViewMode] = useState<'2d' | '3d'>('3d')
  const [phaseFilter, setPhaseFilter] = useState('')
  const [batchCode, setBatchCode] = useState('')
  const [search, setSearch] = useState('')

  const [selectedSlotId, setSelectedSlotId] = useState<number | null>(null)
  const [highlightedSlotId, setHighlightedSlotId] = useState<number | null>(null)
  const [focusToken, setFocusToken] = useState(0)

  const [showWizard, setShowWizard] = useState(() => params.get('wizard') === '1')
  const [editRack, setEditRack] = useState<EditRackTarget | null>(null)
  const [isPlacingSingleBox, setIsPlacingSingleBox] = useState(false)
  const [customPlacementCode, setCustomPlacementCode] = useState<string | null>(null)
  const [renameTarget, setRenameTarget] = useState<{ rowCode: string; rackNo: number; name: string } | null>(null)
  const [removeTarget, setRemoveTarget] = useState<{ label: string; slotIds: number[] } | null>(null)
  const [showPairCamera, setShowPairCamera] = useState(false)

  const [undoStack, setUndoStack] = useState<BulkUndoEntry[]>([])
  const [redoStack, setRedoStack] = useState<BulkUndoEntry[]>([])
  const [mutating, setMutating] = useState(false)
  const [actionErr, setActionErr] = useState<string | null>(null)
  const [draftDirty, setDraftDirty] = useState(false)
  const [restoredDraftBanner, setRestoredDraftBanner] = useState(false)

  useEffect(() => {
    if (params.get('wizard') === '1') {
      setShowWizard(true)
      const next = new URLSearchParams(params)
      next.delete('wizard')
      setParams(next, { replace: true })
    }
  }, [params, setParams])

  // Bảo vệ khi đang thao tác đánh số dở mà tải lại trang.
  useEffect(() => {
    if (sessionStorage.getItem(DRAFT_KEY)) {
      setRestoredDraftBanner(true)
    }
  }, [])

  useEffect(() => {
    if (!draftDirty) {
      sessionStorage.removeItem(DRAFT_KEY)
      return
    }
    sessionStorage.setItem(DRAFT_KEY, 'dirty')
    const onBeforeUnload = (e: BeforeUnloadEvent) => {
      e.preventDefault()
      e.returnValue = ''
    }
    window.addEventListener('beforeunload', onBeforeUnload)
    return () => window.removeEventListener('beforeunload', onBeforeUnload)
  }, [draftDirty])

  const layoutQuery = useGet<BoxLayoutResponse>(
    '/api/boxes/layout',
    batchCode ? { batchCode } : undefined,
  )
  const batchesQuery = useGet<PagedResultOfBatchResponse>('/api/operators/me/batches', { pageSize: 100 })
  const devicesQuery = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { retry: false })

  const allBatches = batchesQuery.data?.items ?? []
  const activeHoldingBatches = useMemo(
    () => allBatches.filter((b) => b.hasHolding && !isEnded(b.status)),
    [allBatches],
  )
  const layout = layoutQuery.data
  const items = layout?.items ?? []
  const stats = layout?.stats
  const rackPairingSummaries = useMemo(
    () => summarizeRacksForPairing(items, devicesQuery.data ?? []),
    [items, devicesQuery.data],
  )
  const boundRailCameras = useMemo(
    () => rackPairingSummaries.filter((r) => r.boundCamera !== null),
    [rackPairingSummaries],
  )

  const nextSuggestedCode = useMemo(() => String(suggestNextSlotNumber(items)), [items])
  const effectivePlacementCode = customPlacementCode !== null ? customPlacementCode : nextSuggestedCode
  const trimmedPlacementCode = effectivePlacementCode.trim()
  const placementCodeError = useMemo(() => {
    if (!trimmedPlacementCode) return 'Nhập số hộp muốn đặt.'
    if (!isValidSlotCode(trimmedPlacementCode)) {
      return 'Chỉ dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).'
    }
    const dup = findDuplicateSlotCode(-1, trimmedPlacementCode, items)
    if (dup) {
      return `Trùng số hộp ${trimmedPlacementCode} đã có trong trại.`
    }
    return null
  }, [trimmedPlacementCode, items])
  const canPlaceSingleBox = !mutating && placementCodeError === null

  const visibleItems = useMemo(
    () => (batchCode ? items.filter((b) => b.batchCode === batchCode) : items),
    [items, batchCode],
  )

  const displayStats = useMemo(() => {
    if (!batchCode || !stats) return stats
    return {
      total: visibleItems.length,
      numbered: visibleItems.filter((i) => i.slotCode !== null).length,
      unnumbered: visibleItems.filter((i) => i.slotCode === null).length,
      occupied: visibleItems.filter((i) => i.status === 'Occupied').length,
      available: visibleItems.filter((i) => i.status === 'Available').length,
      maintenance: visibleItems.filter((i) => i.status === 'Maintenance').length,
      deadWaitingRestock: visibleItems.filter((i) => i.phase === 'Dead').length,
      harvested: visibleItems.filter((i) => i.phase === 'Harvested').length,
    }
  }, [batchCode, stats, visibleItems])

  const selectedBox = useMemo(
    () => (selectedSlotId ? visibleItems.find((b) => b.slotId === selectedSlotId) ?? null : null),
    [visibleItems, selectedSlotId],
  )

  // Tìm số hộp -> tự nhảy tới đúng Dãy/Kệ/3D và làm nổi bật ô.
  const handleSearchChange = (value: string) => {
    setSearch(value)
    const term = value.trim().toLowerCase()
    if (!term) {
      setHighlightedSlotId(null)
      return
    }
    const findMatch = (pool: readonly BoxLayoutItem[]) =>
      pool.find((b) => (b.slotCode ?? '').toLowerCase() === term)
      ?? pool.find((b) => (b.slotCode ?? '').toLowerCase().includes(term))

    const inPhase = phaseFilter
      ? findMatch(visibleItems.filter((b) => b.phase === phaseFilter))
      : undefined
    const matched = inPhase ?? findMatch(visibleItems)
    if (matched) {
      if (phaseFilter && matched.phase !== phaseFilter) {
        setPhaseFilter('')
      }
      setHighlightedSlotId(matched.slotId)
      setSelectedSlotId(matched.slotId)
      setFocusToken((t) => t + 1)
    } else {
      setHighlightedSlotId(null)
    }
  }

  const refreshLayout = useCallback(async () => {
    await queryClient.invalidateQueries({ queryKey: ['/api/boxes/layout'] })
    await queryClient.invalidateQueries({ queryKey: ['/api/boxes'] })
  }, [queryClient])

  const executeBulk = useCallback(async (
    label: string,
    updates: BulkBoxItemPatch[],
    confirmOccupiedRename = false,
    pushHistory = true,
  ): Promise<boolean> => {
    if (!layout || updates.length === 0) return false
    setMutating(true)
    setActionErr(null)
    try {
      const before: BulkBoxItemPatch[] = updates.map((u) => {
        const cur = layout.items.find((s) => s.slotId === u.slotId)
        return {
          slotId: u.slotId,
          updateSlotCode: u.updateSlotCode,
          slotCode: cur?.slotCode ?? null,
          status: u.status ? (cur?.status === 'Maintenance' ? 'Maintenance' : 'Available') : undefined,
        }
      })
      const body: BulkUpdateBoxesRequest = {
        expectedLayoutVersion: layout.layoutVersion,
        confirmOccupiedRename,
        updates,
      }
      await http.patch<BulkUpdateBoxesResponse>('/api/boxes/bulk', body)
      await refreshLayout()
      if (pushHistory) {
        setUndoStack((prev) => [...prev.slice(-29), { label, before, after: updates }])
        setRedoStack([])
      }
      toast(label)
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [layout, refreshLayout])

  const executeRemoveSlots = useCallback(async (slotIds: number[]): Promise<boolean> => {
    if (!layout || slotIds.length === 0) return false
    setMutating(true)
    setActionErr(null)
    try {
      const body: RemoveBoxesRequest = {
        slotIds,
        expectedLayoutVersion: layout.layoutVersion,
      }
      const res = (await http.post<RemoveBoxesResponse>('/api/boxes/remove', body)).data
      if (selectedSlotId && slotIds.includes(selectedSlotId)) setSelectedSlotId(null)
      await refreshLayout()
      setUndoStack([])
      setRedoStack([])
      setRemoveTarget(null)
      toast(`Đã xoá ${res.removed} ô hộp.`)
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [layout, refreshLayout, selectedSlotId])

  const handleRemoveSlots = useCallback(async (slotIds: number[], label?: string): Promise<boolean> => {
    if (!layout || slotIds.length === 0) return false
    const hasBusy = slotIds.some((id) => layout.items.find((s) => s.slotId === id)?.status === 'Occupied')
    if (hasBusy) {
      const busyNames = slotIds
        .map((id) => layout.items.find((s) => s.slotId === id))
        .filter((s): s is BoxLayoutItem => !!s && s.status === 'Occupied')
        .slice(0, 6)
        .map((s) => s.slotCode ?? `T${s.tierNo}-C${s.columnNo}`)
        .join(', ')
      setActionErr(`Không thể xoá ô đang có cua: ${busyNames}.`)
      return false
    }
    const targetLabel = label ?? (slotIds.length === 1
      ? `hộp ${layout.items.find((s) => s.slotId === slotIds[0])?.slotCode ?? 'đang chọn'}`
      : `${slotIds.length} ô kệ trống đã chọn`)
    setRemoveTarget({ label: targetLabel, slotIds })
    return true
  }, [layout])

  const handleRenameRack = useCallback((rowCode: string, rackNo: number, currentName: string) => {
    setActionErr(null)
    setRenameTarget({ rowCode, rackNo, name: currentName })
  }, [])

  const submitRenameRack = useCallback(async () => {
    if (!layout || !renameTarget) return
    const trimmed = renameTarget.name.trim()
    if (!trimmed) return
    setMutating(true)
    setActionErr(null)
    try {
      const body: RenameRackRequest = {
        rowCode: renameTarget.rowCode,
        rackNo: renameTarget.rackNo,
        rackName: trimmed,
        expectedLayoutVersion: layout.layoutVersion,
      }
      await http.patch<BulkUpdateBoxesResponse>('/api/boxes/racks/rename', body)
      await refreshLayout()
      setRenameTarget(null)
      toast(`Đã đổi tên thành "${trimmed}".`)
    } catch (err) {
      setActionErr(errorMessage(err))
    } finally {
      setMutating(false)
    }
  }, [layout, renameTarget, refreshLayout])

  const handleOpenResizeRack = useCallback((rack: EditRackTarget) => {
    const busy = items.filter(
      (s) => s.rowCode === rack.rowCode && s.rackNo === rack.rackNo && s.status === 'Occupied',
    )
    if (busy.length > 0) {
      const names = busy.slice(0, 8).map((s) => s.slotCode ?? `T${s.tierNo}·C${s.columnNo}`).join(', ')
      setActionErr(`Không thể sửa kích thước ${rack.rackName} vì đang có hộp nuôi cua: ${names}.`)
      return
    }
    setActionErr(null)
    setEditRack(rack)
    setShowWizard(true)
  }, [items])

  const handleDeleteRack = useCallback(async (rowCode: string, rackNo: number, rackName: string, slotIds: number[]) => {
    const busy = items.filter(
      (s) => s.rowCode === rowCode && s.rackNo === rackNo && s.status === 'Occupied',
    )
    if (busy.length > 0) {
      const names = busy.slice(0, 8).map((s) => s.slotCode ?? `T${s.tierNo}·C${s.columnNo}`).join(', ')
      setActionErr(`Không thể xoá ${rackName} vì đang có Lô cua vận hành trên giàn (hộp: ${names}).`)
      return
    }
    await handleRemoveSlots(slotIds, `${rackName} (${slotIds.length} ô)`)
  }, [items, handleRemoveSlots])

  const handleAssignPosition = useCallback(async (
    slotId: number,
    rowCode: string,
    rackNo: number,
    tierNo: number,
    columnNo: number,
  ): Promise<boolean> => {
    if (!layout) return false
    setMutating(true)
    setActionErr(null)
    try {
      await http.patch<BulkUpdateBoxesResponse>(`/api/boxes/${slotId}/position`, {
        rowCode,
        rackNo,
        tierNo,
        columnNo,
        expectedLayoutVersion: layout.layoutVersion,
      })
      await refreshLayout()
      toast(`Đã gán hộp vào Kệ ${rackNo} · Tầng ${tierNo} · Cột ${columnNo}.`)
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [layout, refreshLayout])

  const handleUndo = useCallback(async () => {
    const entry = undoStack[undoStack.length - 1]
    if (!entry || mutating) return
    const ok = await executeBulk(`Hoàn tác: ${entry.label}`, entry.before, true, false)
    if (ok) {
      setUndoStack((prev) => prev.slice(0, -1))
      setRedoStack((prev) => [...prev, entry])
    }
  }, [undoStack, mutating, executeBulk])

  const handleRedo = useCallback(async () => {
    const entry = redoStack[redoStack.length - 1]
    if (!entry || mutating) return
    const ok = await executeBulk(`Làm lại: ${entry.label}`, entry.after, true, false)
    if (ok) {
      setRedoStack((prev) => prev.slice(0, -1))
      setUndoStack((prev) => [...prev, entry])
    }
  }, [redoStack, mutating, executeBulk])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && isPlacingSingleBox && !showWizard && !renameTarget && !removeTarget) {
        const target = e.target as HTMLElement | null
        if (target?.classList.contains('op-cell__input')) return
        e.preventDefault()
        setIsPlacingSingleBox(false)
        setCustomPlacementCode(null)
        return
      }
      const tag = (e.target as HTMLElement | null)?.tagName
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return
      if (!(e.ctrlKey || e.metaKey)) return
      if (e.key.toLowerCase() === 'z' && !e.shiftKey) {
        e.preventDefault()
        void handleUndo()
      } else if ((e.key.toLowerCase() === 'z' && e.shiftKey) || e.key.toLowerCase() === 'y') {
        e.preventDefault()
        void handleRedo()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [handleUndo, handleRedo, isPlacingSingleBox, showWizard, renameTarget, removeTarget])

  const togglePlacementMode = useCallback(() => {
    setActionErr(null)
    setIsPlacingSingleBox((prev) => {
      const next = !prev
      setCustomPlacementCode(null)
      if (next) {
        setBatchCode('')
        setPhaseFilter('')
      }
      return next
    })
  }, [])

  const handlePlaceSingleBox = useCallback(async (
    target: { rowCode: string; rackNo: number; rackName: string; tierNo: number; columnNo: number } | null,
  ): Promise<boolean> => {
    const code = trimmedPlacementCode
    if (!code || placementCodeError || mutating) return false
    setMutating(true)
    setActionErr(null)
    try {
      const body: CreateBoxRequest = target
        ? {
            slotCode: code,
            rowCode: target.rowCode,
            rackNo: target.rackNo,
            tierNo: target.tierNo,
            columnNo: target.columnNo,
          }
        : {
            slotCode: code,
            rowCode: null,
            rackNo: null,
            tierNo: null,
            columnNo: null,
          }
      const created = (await http.post<FarmBox>('/api/boxes', body)).data
      const placedCode = (created?.slotCode ?? code).trim()
      if (batchCode) setBatchCode('')
      const [refreshed] = await Promise.all([
        layoutQuery.refetch(),
        queryClient.invalidateQueries({ queryKey: ['/api/boxes'] }),
      ])
      const freshItems = refreshed.data?.items ?? items
      setCustomPlacementCode((prev) => (prev !== null ? advanceSlotCode(placedCode, freshItems) : null))
      const placedSlot = freshItems.find(
        (s) => s.slotCode?.trim().toLowerCase() === placedCode.toLowerCase(),
      )
      if (target && placedSlot) {
        setHighlightedSlotId(placedSlot.slotId)
        const isMobileSheet = typeof window !== 'undefined' && window.matchMedia('(max-width: 979px)').matches
        if (!isMobileSheet) {
          setSelectedSlotId(placedSlot.slotId)
        }
      }
      toast(
        target
          ? `Đã đặt hộp #${placedCode} tại ${target.rackName} · T${target.tierNo} · C${target.columnNo}`
          : `Đã thêm hộp #${placedCode} vào khu chưa xếp kệ.`,
      )
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [trimmedPlacementCode, placementCodeError, mutating, batchCode, layoutQuery, queryClient, items])

  // Thả cua liên tục: tự chọn ô trống đã gán số tiếp theo trên cùng kệ/dãy.
  const handleStockedAdvance = useCallback((currentSlotId: number) => {
    const idx = items.findIndex((s) => s.slotId === currentSlotId)
    if (idx < 0) return
    const isEmptyReady = (s: BoxLayoutItem) =>
      s.slotId !== currentSlotId && s.status === 'Available' && s.slotCode !== null && !s.batchCode
    const next = items.slice(idx + 1).find(isEmptyReady) ?? items.slice(0, idx).find(isEmptyReady)
    if (next) {
      setSelectedSlotId(next.slotId)
      setFocusToken((t) => t + 1)
    }
  }, [items])

  const switchView = (mode: '2d' | '3d') => {
    setViewMode(mode)
    if (selectedSlotId) setFocusToken((t) => t + 1)
  }

  return (
    <>
      <OpHeading
        eyebrow="Vận hành"
        title="Hộp nuôi & Sơ đồ kệ"
        action={
          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
            <div className="op-view-switch" role="group" aria-label="Chế độ xem sơ đồ">
              <button type="button" className={viewMode === '2d' ? 'is-on' : ''} onClick={() => switchView('2d')}>
                <Grid3x3 size={15} /> 2D
              </button>
              <button type="button" className={viewMode === '3d' ? 'is-on' : ''} onClick={() => switchView('3d')}>
                <Box size={15} /> 3D
              </button>
            </div>
            <div className="op-undo-group" role="group" aria-label="Lịch sử thao tác">
              <button type="button" disabled={undoStack.length === 0 || mutating} onClick={() => void handleUndo()} title="Hoàn tác (Ctrl+Z)">
                <Undo2 size={14} /> Hoàn tác
              </button>
              <button type="button" disabled={redoStack.length === 0 || mutating} onClick={() => void handleRedo()} title="Làm lại (Ctrl+Shift+Z)">
                <Redo2 size={14} /> Làm lại
              </button>
            </div>
            {items.length > 0 && (
              <OpBtn type="button" variant="ghost" sm onClick={() => setShowPairCamera(true)}>
                <Camera size={14} /> Gắn camera chạy dàn
              </OpBtn>
            )}
            <OpBtn
              type="button"
              variant={isPlacingSingleBox ? 'primary' : 'ghost'}
              sm
              aria-pressed={isPlacingSingleBox}
              onClick={togglePlacementMode}
            >
              <Plus size={14} /> Thêm hộp lẻ
            </OpBtn>
            <OpBtn type="button" onClick={() => { setEditRack(null); setShowWizard(true) }}>
              <Layers size={16} /> {items.length > 0 ? 'Thêm kệ' : 'Dựng kệ'}
            </OpBtn>
          </div>
        }
      />

      <OpFacts items={[
        { label: 'Tổng số hộp', value: num(displayStats?.total) },
        { label: 'Đang có cua', value: num(displayStats?.occupied), tone: 'ok' },
        {
          label: 'Trống',
          value: displayStats ? (displayStats.unnumbered > 0 ? `${num(displayStats.available)} (${displayStats.unnumbered} chưa số)` : num(displayStats.available)) : '—',
        },
        { label: 'Bảo trì', value: num(displayStats?.maintenance), tone: displayStats?.maintenance ? 'warn' : undefined },
      ]} />

      {boundRailCameras.length > 0 && (
        <OpNote tone="info">
          Camera chạy dàn đã gắn:{' '}
          {boundRailCameras.map((r, idx) => (
            <span key={r.rackCode}>
              {idx > 0 ? ' · ' : ''}
              <b>{r.rackCode}</b> → <span className="op-mono">{r.boundCamera!.deviceCode}</span> ({r.tiers}×{r.columns}){' '}
              <StatusBadge kind="device" value={r.boundCamera!.status} />
            </span>
          ))}
          . Kệ đã gắn camera không thể tự thay đổi số tầng/cột; vẫn đổi được số hộp trên cùng lưới.
        </OpNote>
      )}

      {stats && stats.numbered > 0 && stats.available > 0 && activeHoldingBatches.length === 0 && (
        <OpNote tone="ok">
          Bước tiếp theo: <a className="op-link" href="/operator/batches/new">Tạo Lô P mới từ các hộp trống hiện có</a>
        </OpNote>
      )}

      {restoredDraftBanner && (
        <OpNote tone="info">
          Phiên làm việc trước có thao tác đánh số chưa hoàn tất.{' '}
          <button
            type="button"
            className="op-link"
            onClick={() => { sessionStorage.removeItem(DRAFT_KEY); setRestoredDraftBanner(false) }}
          >
            Đã hiểu, ẩn nhắc nhở
          </button>
        </OpNote>
      )}

      {actionErr && (
        <OpNote tone="danger">
          {actionErr}{' '}
          <button
            type="button"
            className="op-link"
            onClick={() => { setActionErr(null); void layoutQuery.refetch() }}
          >
            Tải lại sơ đồ
          </button>
        </OpNote>
      )}

      <div className="op-toolbar">
        <Select value={phaseFilter} onChange={(e) => setPhaseFilter(e.target.value)} aria-label="Lọc theo trạng thái hộp">
          <option value="">Mọi trạng thái</option>
          {PHASE_LEGEND.map((p) => (
            <option key={p} value={p}>{PHASE_STYLES[p].label}</option>
          ))}
        </Select>
        <Select
          value={batchCode}
          onChange={(e) => {
            setBatchCode(e.target.value)
            setSelectedSlotId(null)
            setHighlightedSlotId(null)
          }}
          aria-label="Lọc theo Lô đang dùng"
        >
          <option value="">Mọi Lô</option>
          {activeHoldingBatches.map((b) => (
            <option key={b.batchCode} value={b.batchCode}>{b.batchCode}</option>
          ))}
        </Select>
        <Input
          className="op-toolbar__grow"
          type="search"
          value={search}
          onChange={(e) => handleSearchChange(e.target.value)}
          placeholder="Tìm số hộp (VD: 15 hoặc 0241)"
          aria-label="Tìm hộp"
        />
      </div>

      {isPlacingSingleBox && (
        <div className="op-place-bar" role="region" aria-label="Thanh đặt hộp lẻ trực quan">
          <div className="op-place-bar__main">
            <label className="op-place-bar__code-field" htmlFor="op-place-next-code">
              <span>Đang đặt hộp tiếp theo:</span>
              <Input
                id="op-place-next-code"
                className="op-place-bar__input"
                value={effectivePlacementCode}
                maxLength={30}
                aria-invalid={placementCodeError ? true : undefined}
                onChange={(e) => setCustomPlacementCode(e.target.value)}
                placeholder={nextSuggestedCode}
              />
            </label>
            <span className="op-place-bar__hint">
              Nhấp trực tiếp vào bất kỳ ô dấu (+) trên kệ 2D/3D để đặt hộp vào đúng tầng &amp; cột đó
            </span>
          </div>
          <div className="op-place-bar__actions">
            <OpBtn
              type="button"
              sm
              variant="ghost"
              disabled={!canPlaceSingleBox}
              onClick={() => void handlePlaceSingleBox(null)}
            >
              <Plus size={14} /> Thêm vào khu chưa xếp kệ
            </OpBtn>
            <OpBtn
              type="button"
              sm
              onClick={() => {
                setIsPlacingSingleBox(false)
                setCustomPlacementCode(null)
              }}
            >
              Xong
            </OpBtn>
          </div>
          {placementCodeError && (
            <p className="op-place-bar__err" role="alert">
              {placementCodeError}
            </p>
          )}
        </div>
      )}

      <QueryView query={layoutQuery}>
        {(data) => data.items.length === 0 ? (
          <OpEmpty title="Trại chưa dựng kệ hộp nuôi nào">
            <p className="rd-muted">Chỉ cần nhập chiều ngang và số tầng của kệ đầu tiên để tạo toàn bộ hộp nuôi và xem trước ngay.</p>
            <OpBtn onClick={() => { setEditRack(null); setShowWizard(true) }}><Layers size={16} /> Mở trình dựng kệ</OpBtn>
          </OpEmpty>
        ) : batchCode && visibleItems.length === 0 ? (
          <OpEmpty title={`Lô ${batchCode} chưa có hộp nào đang sử dụng`}>
            <p className="rd-muted">Bạn có thể chọn lại Mọi Lô để xem toàn bộ hộp của trại, hoặc mở tab Lưu nuôi để xếp cua vào hộp.</p>
            <div className="op-inline" style={{ gap: 12, justifyContent: 'center', flexWrap: 'wrap' }}>
              <OpBtn type="button" variant="ghost" onClick={() => setBatchCode('')}>Xem mọi Lô</OpBtn>
              <a className="op-link" href={`/operator/batches/${encodeURIComponent(batchCode)}/luu-nuoi`}>Mở tab Lưu nuôi của Lô</a>
            </div>
          </OpEmpty>
        ) : (
          <div className={`op-rack-workspace ${selectedBox ? 'has-panel' : ''}`}>
            <div className="op-rack-main">
              <OpPanel>
                {viewMode === '2d' ? (
                  <Rack2DView
                    items={visibleItems}
                    allFarmSlots={data.items}
                    filterPhase={phaseFilter}
                    searchTerm={search}
                    selectedSlotId={selectedSlotId}
                    highlightedSlotId={highlightedSlotId}
                    focusToken={focusToken}
                    isPending={mutating}
                    onSelectSlot={setSelectedSlotId}
                    onApplyBulk={executeBulk}
                    onRemoveSlots={handleRemoveSlots}
                    onRenameRack={(r, no, name) => void handleRenameRack(r, no, name)}
                    onResizeRack={handleOpenResizeRack}
                    onDeleteRack={(r, no, name, ids) => void handleDeleteRack(r, no, name, ids)}
                    onDraftDirtyChange={setDraftDirty}
                    isPlacingSingleBox={isPlacingSingleBox}
                    nextPlacementCode={trimmedPlacementCode || nextSuggestedCode}
                    canPlaceSingleBox={canPlaceSingleBox}
                    onPlaceBox={(target) => void handlePlaceSingleBox(target)}
                    onPlaceLooseBox={() => void handlePlaceSingleBox(null)}
                  />
                ) : (
                  <>
                  <div className="op-inline" style={{ gap: 8, padding: '8px 12px', justifyContent: 'flex-end' }}>
                    {selectedBox?.rowCode && selectedBox.rackNo ? (() => {
                      const { rowCode, rackNo } = selectedBox
                      const rackName = selectedBox.rackName?.trim() || `Kệ ${rowCode}${rackNo}`
                      const ids = data.items.filter((s) => s.rowCode === rowCode && s.rackNo === rackNo).map((s) => s.slotId)
                      return (
                        <OpBtn type="button" sm variant="danger" disabled={mutating} onClick={() => void handleDeleteRack(rowCode, rackNo, rackName, ids)}>
                          <Trash2 size={14} /> Xoá giàn {rackName}
                        </OpBtn>
                      )
                    })() : (
                      <span className="rd-muted">Bấm vào một hộp để chọn giàn cần xoá.</span>
                    )}
                  </div>
                  <Suspense fallback={<OpLoading label="Đang tải mô hình 3D…" />}>
                    <Rack3DView
                      items={visibleItems}
                      allFarmSlots={data.items}
                      filterPhase={phaseFilter}
                      selectedSlotId={selectedSlotId}
                      highlightedSlotId={highlightedSlotId}
                      focusToken={focusToken}
                      onSelectSlot={setSelectedSlotId}
                      isPlacingSingleBox={isPlacingSingleBox}
                      nextPlacementCode={trimmedPlacementCode || nextSuggestedCode}
                      canPlaceSingleBox={canPlaceSingleBox}
                      onPlaceBox={(target) => void handlePlaceSingleBox(target)}
                      onSwitchTo2D={() => switchView('2d')}
                    />
                  </Suspense>
                  </>
                )}
              </OpPanel>
            </div>

            {selectedBox && (
              <>
                <div className="op-rack-sheet-scrim" onClick={() => setSelectedSlotId(null)} aria-hidden="true" />
                <div className="op-rack-aside">
                  <BoxDetailPanel
                    box={selectedBox}
                    allFarmSlots={data.items}
                    batches={allBatches}
                    selectedBatchCode={batchCode}
                    isMutatingBoxes={mutating}
                    onApplyBulk={executeBulk}
                    onRemoveSlots={handleRemoveSlots}
                    onAssignPosition={handleAssignPosition}
                    onStockedAdvance={handleStockedAdvance}
                    onClose={() => setSelectedSlotId(null)}
                  />
                </div>
              </>
            )}
          </div>
        )}
      </QueryView>

      {showWizard && (
        <RackWizardModal
          existingSlots={items}
          approvedCapacity={layout?.approvedSlotCapacity ?? 1_000_000}
          layoutVersion={layout?.layoutVersion ?? ''}
          editRack={editRack}
          onCreated={() => {
            setUndoStack([])
            setRedoStack([])
            setSelectedSlotId(null)
            setEditRack(null)
            void refreshLayout()
          }}
          onRefreshLayout={() => void refreshLayout()}
          onClose={() => { setShowWizard(false); setEditRack(null) }}
        />
      )}
      {renameTarget && (
        <OpConfirm
          title="Đổi tên kệ"
          confirmLabel="Lưu tên"
          pending={mutating}
          disabled={!renameTarget.name.trim()}
          onClose={() => setRenameTarget(null)}
          onConfirm={() => void submitRenameRack()}
        >
          <Field label="Tên kệ mới" required>
            <Input
              value={renameTarget.name}
              maxLength={60}
              onChange={(e) => setRenameTarget((t) => (t ? { ...t, name: e.target.value } : null))}
              autoFocus
            />
          </Field>
        </OpConfirm>
      )}
      {removeTarget && (
        <OpConfirm
          title="Xác nhận xoá hộp"
          confirmLabel="Xoá"
          variant="danger"
          pending={mutating}
          onClose={() => setRemoveTarget(null)}
          onConfirm={() => void executeRemoveSlots(removeTarget.slotIds)}
        >
          <p>Bạn có chắc muốn xoá <b>{removeTarget.label}</b>? Thao tác này không thể hoàn tác.</p>
        </OpConfirm>
      )}
      {showPairCamera && (
        <PairRailCameraDialog
          racks={rackPairingSummaries}
          onClose={() => setShowPairCamera(false)}
        />
      )}
    </>
  )
}
