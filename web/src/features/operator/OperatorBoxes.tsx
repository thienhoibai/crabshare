/* /operator/boxes — Sơ đồ kệ hộp nuôi trực quan 2D + 3D (UC44):
   GET /api/boxes/racks (mục lục kệ), GET /api/boxes/racks/paged (hộp của các kệ đang xem), POST /api/boxes/wizard, PATCH /api/boxes/bulk, POST /api/boxes/remove, POST /api/boxes (thêm hộp lẻ). */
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
import { advanceSlotCode, isUsedSlotCode, isValidSlotCode } from './boxes/numberingEngine'
import { findBox, loadSpot, nextFreeBox, refreshBoxes, useBoxCodes, useBoxSearch, useRack, useRackIndex } from './boxes/boxQueries'
import type {
  BoxChange, BoxLayoutItem, BoxSpot, BulkBoxItemPatch, BulkUndoEntry, BulkUpdateBoxesRequest, BulkUpdateBoxesResponse,
  RemoveBoxesRequest, RemoveBoxesResponse, RenameRackRequest,
} from './boxes/boxTypes'
import './boxes/boxes.css'

const Rack3DPaged = lazy(() => import('./boxes/twin3d/Rack3DPaged'))

const DRAFT_KEY = 'crabshare.boxes.sessionState'
const NO_CODES: string[] = []

/** Vài ô đang có cua để nêu trong câu báo lỗi; rỗng là không ô nào đang có cua. */
const busyNames = (cells: readonly BoxLayoutItem[], max: number) =>
  cells.filter((s) => s.status === 'Occupied').slice(0, max).map((s) => s.slotCode ?? `T${s.tierNo}·C${s.columnNo}`).join(', ')

export default function OperatorBoxes() {
  const queryClient = useQueryClient()
  const [params, setParams] = useSearchParams()
  const [viewMode, setViewMode] = useState<'2d' | '3d'>('3d')
  const [phaseFilter, setPhaseFilter] = useState('')
  const [batchCode, setBatchCode] = useState('')
  const [search, setSearch] = useState('')

  const [selected, setSelected] = useState<BoxSpot | null>(null)
  const [highlighted, setHighlighted] = useState<BoxSpot | null>(null)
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

  const farmQuery = useRackIndex()
  const batchQuery = useRackIndex(batchCode ? { batchCode } : null)
  const viewQuery = batchCode ? batchQuery : farmQuery
  const batchesQuery = useGet<PagedResultOfBatchResponse>('/api/operators/me/batches', { pageSize: 100 })
  const devicesQuery = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { retry: false })

  const allBatches = batchesQuery.data?.items ?? []
  const activeHoldingBatches = useMemo(
    () => allBatches.filter((b) => b.hasHolding && !isEnded(b.status)),
    [allBatches],
  )
  const farm = farmQuery.data
  const stats = farm?.stats
  const displayStats = viewQuery.data?.stats
  const hasBoxes = !!stats && stats.total > 0
  const rackPairingSummaries = useMemo(
    () => summarizeRacksForPairing(farm?.racks ?? [], devicesQuery.data ?? []),
    [farm, devicesQuery.data],
  )
  const boundRailCameras = useMemo(
    () => rackPairingSummaries.filter((r) => r.boundCamera !== null),
    [rackPairingSummaries],
  )

  const codes = useBoxCodes(isPlacingSingleBox).data ?? NO_CODES
  const nextSuggestedCode = String(farm?.nextSlotNumber ?? 1)
  const effectivePlacementCode = customPlacementCode !== null ? customPlacementCode : nextSuggestedCode
  const trimmedPlacementCode = effectivePlacementCode.trim()
  const placementCodeError = useMemo(() => {
    if (!trimmedPlacementCode) return 'Nhập số hộp muốn đặt.'
    if (!isValidSlotCode(trimmedPlacementCode)) {
      return 'Chỉ dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).'
    }
    if (isUsedSlotCode(trimmedPlacementCode, codes)) {
      return `Trùng số hộp ${trimmedPlacementCode} đã có trong trại.`
    }
    return null
  }, [trimmedPlacementCode, codes])
  const canPlaceSingleBox = !mutating && placementCodeError === null

  // Kệ của hộp đang chọn luôn được tải riêng: hộp vẫn mở được khi sơ đồ đang ở trang khác, và số liệu mới sau mỗi lần ghi.
  const selectedCells = useRack(selected?.rack ?? null, batchCode).cells
  const selectedBox = selected && (selectedCells
    ? selectedCells.find((b) => b.slotId === selected.slotId) ?? null
    : selected.box ?? null)

  const openSpot = useCallback((spot: BoxSpot) => {
    setSelected(spot)
    setFocusToken((t) => t + 1)
  }, [])

  // Tìm số hộp trên máy chủ -> tự nhảy tới đúng Dãy/Kệ/3D và làm nổi bật ô.
  const searchLater = useBoxSearch()
  const handleSearchChange = (value: string) => {
    setSearch(value)
    const term = value.trim()
    if (!term) setHighlighted(null)
    searchLater(term ? async (signal) => {
      try {
        const found = await findBox(term, { batchCode, phase: phaseFilter }, signal)
        const spot = found && await loadSpot(found, batchCode, signal)
        if (signal.aborted) return
        setHighlighted(spot)
        if (!found || !spot) return
        if (phaseFilter && found.phase !== phaseFilter) setPhaseFilter('')
        openSpot(spot)
      } catch (err) {
        if (!signal.aborted) setActionErr(errorMessage(err))
      }
    } : null)
  }

  const refreshLayout = useCallback(() => refreshBoxes(queryClient), [queryClient])

  const sendBulk = useCallback(async (label: string, updates: BulkBoxItemPatch[], confirmOccupiedRename: boolean): Promise<boolean> => {
    if (!farm || updates.length === 0) return false
    setMutating(true)
    setActionErr(null)
    try {
      const body: BulkUpdateBoxesRequest = {
        expectedLayoutVersion: farm.layoutVersion,
        confirmOccupiedRename,
        updates,
      }
      await http.patch<BulkUpdateBoxesResponse>('/api/boxes/bulk', body)
      await refreshLayout()
      toast(label)
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [farm, refreshLayout])

  const applyChanges = useCallback(async (label: string, changes: BoxChange[], confirmOccupiedRename = false): Promise<boolean> => {
    const after = changes.map(({ cell, slotCode, status }): BulkBoxItemPatch => (
      slotCode !== undefined ? { slotId: cell.slotId, updateSlotCode: true, slotCode } : { slotId: cell.slotId, updateSlotCode: false, status }
    ))
    const before = changes.map(({ cell, slotCode, status }): BulkBoxItemPatch => ({
      slotId: cell.slotId,
      updateSlotCode: slotCode !== undefined,
      slotCode: cell.slotCode,
      status: status ? (cell.status === 'Maintenance' ? 'Maintenance' : 'Available') : undefined,
    }))
    const ok = await sendBulk(label, after, confirmOccupiedRename)
    if (ok) {
      setUndoStack((prev) => [...prev.slice(-29), { label, before, after }])
      setRedoStack([])
    }
    return ok
  }, [sendBulk])

  const executeRemoveSlots = useCallback(async (slotIds: number[]): Promise<boolean> => {
    if (!farm || slotIds.length === 0) return false
    setMutating(true)
    setActionErr(null)
    try {
      const body: RemoveBoxesRequest = {
        slotIds,
        expectedLayoutVersion: farm.layoutVersion,
      }
      const res = (await http.post<RemoveBoxesResponse>('/api/boxes/remove', body)).data
      setSelected((cur) => (cur && slotIds.includes(cur.slotId) ? null : cur))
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
  }, [farm, refreshLayout])

  const handleRemoveSlots = useCallback(async (cells: BoxLayoutItem[], label?: string): Promise<boolean> => {
    if (cells.length === 0) return false
    const busy = busyNames(cells, 6)
    if (busy) {
      setActionErr(`Không thể xoá ô đang có cua: ${busy}.`)
      return false
    }
    const targetLabel = label ?? (cells.length === 1 ? `hộp ${cells[0].slotCode ?? 'đang chọn'}` : `${cells.length} ô kệ trống đã chọn`)
    setRemoveTarget({ label: targetLabel, slotIds: cells.map((s) => s.slotId) })
    return true
  }, [])

  const handleRenameRack = useCallback((rowCode: string, rackNo: number, currentName: string) => {
    setActionErr(null)
    setRenameTarget({ rowCode, rackNo, name: currentName })
  }, [])

  const submitRenameRack = useCallback(async () => {
    if (!farm || !renameTarget) return
    const trimmed = renameTarget.name.trim()
    if (!trimmed) return
    setMutating(true)
    setActionErr(null)
    try {
      const body: RenameRackRequest = {
        rowCode: renameTarget.rowCode,
        rackNo: renameTarget.rackNo,
        rackName: trimmed,
        expectedLayoutVersion: farm.layoutVersion,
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
  }, [farm, renameTarget, refreshLayout])

  const handleOpenResizeRack = useCallback((rack: EditRackTarget, cells: BoxLayoutItem[]) => {
    const busy = busyNames(cells, 8)
    if (busy) {
      setActionErr(`Không thể sửa kích thước ${rack.rackName} vì đang có hộp nuôi cua: ${busy}.`)
      return
    }
    setActionErr(null)
    setEditRack(rack)
    setShowWizard(true)
  }, [])

  const handleDeleteRack = useCallback(async (rackName: string, cells: BoxLayoutItem[]) => {
    const busy = busyNames(cells, 8)
    if (busy) {
      setActionErr(`Không thể xoá ${rackName} vì đang có Lô cua vận hành trên giàn (hộp: ${busy}).`)
      return
    }
    await handleRemoveSlots(cells, `${rackName} (${cells.length} ô)`)
  }, [handleRemoveSlots])

  const handleAssignPosition = useCallback(async (
    box: BoxLayoutItem,
    rowCode: string,
    rackNo: number,
    tierNo: number,
    columnNo: number,
  ): Promise<boolean> => {
    if (!farm) return false
    setMutating(true)
    setActionErr(null)
    try {
      await http.patch<BulkUpdateBoxesResponse>(`/api/boxes/${box.slotId}/position`, {
        rowCode,
        rackNo,
        tierNo,
        columnNo,
        expectedLayoutVersion: farm.layoutVersion,
      })
      // Hộp đã sang kệ khác: theo hộp sang kệ mới để bảng chi tiết không đóng lại.
      setSelected({ slotId: box.slotId, rack: { rowCode, rackNo, isLoose: false }, box: { ...box, rowCode, rackNo, tierNo, columnNo } })
      await refreshLayout()
      toast(`Đã gán hộp vào Kệ ${rackNo} · Tầng ${tierNo} · Cột ${columnNo}.`)
      return true
    } catch (err) {
      setActionErr(errorMessage(err))
      return false
    } finally {
      setMutating(false)
    }
  }, [farm, refreshLayout])

  const handleUndo = useCallback(async () => {
    const entry = undoStack[undoStack.length - 1]
    if (!entry || mutating) return
    const ok = await sendBulk(`Hoàn tác: ${entry.label}`, entry.before, true)
    if (ok) {
      setUndoStack((prev) => prev.slice(0, -1))
      setRedoStack((prev) => [...prev, entry])
    }
  }, [undoStack, mutating, sendBulk])

  const handleRedo = useCallback(async () => {
    const entry = redoStack[redoStack.length - 1]
    if (!entry || mutating) return
    const ok = await sendBulk(`Làm lại: ${entry.label}`, entry.after, true)
    if (ok) {
      setRedoStack((prev) => prev.slice(0, -1))
      setUndoStack((prev) => [...prev, entry])
    }
  }, [redoStack, mutating, sendBulk])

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
      await refreshLayout()
      setCustomPlacementCode((prev) => (prev !== null ? advanceSlotCode(placedCode, codes) : null))
      const placed = target && await findBox(placedCode)
      if (placed) {
        const spot = await loadSpot(placed)
        setHighlighted(spot)
        const isMobileSheet = typeof window !== 'undefined' && window.matchMedia('(max-width: 979px)').matches
        if (!isMobileSheet) setSelected(spot)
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
  }, [trimmedPlacementCode, placementCodeError, mutating, batchCode, refreshLayout, codes])

  // Thả cua liên tục: tự chọn ô trống đã gán số tiếp theo trên cùng kệ/dãy.
  const handleStockedAdvance = useCallback(async (currentSlotId: number) => {
    try {
      const next = await nextFreeBox(currentSlotId)
      if (next) openSpot(await loadSpot(next, batchCode))
    } catch (err) {
      setActionErr(errorMessage(err))
    }
  }, [openSpot, batchCode])

  const switchView = (mode: '2d' | '3d') => {
    setViewMode(mode)
    if (selected) setFocusToken((t) => t + 1)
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
            {hasBoxes && (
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
              <Layers size={16} /> {hasBoxes ? 'Thêm kệ' : 'Dựng kệ'}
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
          Bước tiếp theo: <a className="op-link" href="/operator/batches/new">Tạo Lô mới từ các hộp trống hiện có</a>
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
            onClick={() => { setActionErr(null); void refreshLayout() }}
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
            setSelected(null)
            setHighlighted(null)
          }}
          aria-label="Lọc theo Lô đang dùng"
        >
          <option value="">Mọi Lô</option>
          {activeHoldingBatches.map((b) => (
            <option key={b.batchCode} value={b.batchCode}>{b.title}</option>
          ))}
        </Select>
        <Input
          className="op-toolbar__grow"
          type="search"
          value={search}
          maxLength={30}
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

      <QueryView query={farmQuery}>
        {(data) => data.stats.total === 0 ? (
          <OpEmpty title="Trại chưa dựng kệ hộp nuôi nào">
            <p className="rd-muted">Nhập chiều ngang và số tầng của kệ đầu tiên để tạo hết hộp nuôi và xem trước.</p>
            <OpBtn onClick={() => { setEditRack(null); setShowWizard(true) }}><Layers size={16} /> Mở trình dựng kệ</OpBtn>
          </OpEmpty>
        ) : <QueryView query={viewQuery}>{(view) => view.racks.length === 0 ? (
          <OpEmpty title="Lô này chưa có hộp nào đang sử dụng">
            <p className="rd-muted">Chọn lại “Mọi Lô” để xem hết hộp của trại, hoặc vào tab Lưu nuôi để xếp cua vào hộp.</p>
            <div className="op-inline" style={{ gap: 12, justifyContent: 'center', flexWrap: 'wrap' }}>
              <OpBtn type="button" variant="ghost" onClick={() => setBatchCode('')}>Xem mọi Lô</OpBtn>
              <a className="op-link" href={`/operator/batches/${encodeURIComponent(batchCode)}/holding`}>Mở tab Lưu nuôi của Lô</a>
            </div>
          </OpEmpty>
        ) : (
          <div className={`op-rack-workspace ${selectedBox ? 'has-panel' : ''}`}>
            <div className="op-rack-main">
              <OpPanel>
                {viewMode === '2d' ? (
                  <Rack2DView
                    racks={view.racks}
                    batchCode={batchCode}
                    layoutVersion={data.layoutVersion}
                    nextSlotNumber={data.nextSlotNumber}
                    filterPhase={phaseFilter}
                    searchTerm={search}
                    selected={selected}
                    highlighted={highlighted}
                    focusToken={focusToken}
                    isPending={mutating}
                    onSelect={setSelected}
                    onApplyBulk={applyChanges}
                    onRemoveSlots={handleRemoveSlots}
                    onRenameRack={(r, no, name) => void handleRenameRack(r, no, name)}
                    onResizeRack={handleOpenResizeRack}
                    onDeleteRack={(_r, _no, name, cells) => void handleDeleteRack(name, cells)}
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
                      const rackName = selectedBox.rackName?.trim() || `Kệ ${selectedBox.rowCode}${selectedBox.rackNo}`
                      return (
                        <OpBtn type="button" sm variant="danger" disabled={mutating || !selectedCells} onClick={() => void handleDeleteRack(rackName, selectedCells ?? [])}>
                          <Trash2 size={14} /> Xoá giàn {rackName}
                        </OpBtn>
                      )
                    })() : (
                      <span className="rd-muted">Bấm vào một hộp để chọn giàn cần xoá.</span>
                    )}
                  </div>
                  <Suspense fallback={<OpLoading label="Đang tải mô hình 3D…" />}>
                    <Rack3DPaged
                      racks={view.racks}
                      batchCode={batchCode}
                      filterPhase={phaseFilter}
                      selected={selected}
                      highlighted={highlighted}
                      focusToken={focusToken}
                      onSelect={setSelected}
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
                <div className="op-rack-sheet-scrim" onClick={() => setSelected(null)} aria-hidden="true" />
                <div className="op-rack-aside">
                  <BoxDetailPanel
                    box={selectedBox}
                    racks={data.racks}
                    batches={allBatches}
                    selectedBatchCode={batchCode}
                    isMutatingBoxes={mutating}
                    onApplyBulk={applyChanges}
                    onRemoveSlots={handleRemoveSlots}
                    onAssignPosition={handleAssignPosition}
                    onStockedAdvance={(slotId) => void handleStockedAdvance(slotId)}
                    onClose={() => setSelected(null)}
                  />
                </div>
              </>
            )}
          </div>
        )}</QueryView>}
      </QueryView>

      {showWizard && farm && (
        <RackWizardModal
          index={farm}
          editRack={editRack}
          onCreated={() => {
            setUndoStack([])
            setRedoStack([])
            setSelected(null)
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
          <Field name="name" label="Tên kệ mới" required>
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
