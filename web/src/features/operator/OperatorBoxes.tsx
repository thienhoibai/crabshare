/* /operator/boxes — Sơ đồ kệ hộp nuôi trực quan 2D + 3D (UC44):
   GET /api/boxes/layout, POST /api/boxes/wizard, PATCH /api/boxes/bulk, POST /api/boxes/remove, POST /api/boxes (thêm hộp lẻ). */
import { Suspense, lazy, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useLocation, useSearchParams } from 'react-router'
import { Box, Grid3x3, Layers, Plus, Redo2, Undo2 } from 'lucide-react'
import type { AlertResponse, CreateBoxRequest, OperatorDashboardResponse, PagedResultOfBatchResponse, PagedResultOfCaptureRequestResponse, PagedResultOfProductionLogResponse } from '../../shared/api/api.gen'
import {
  Field, Input, NumberInput, OpBtn, OpConfirm, OpEmpty, OpHeading, OpMore, OpNote, OpPanel, QueryView, Select,
  errorMessage, http, toast, useGet, useSend,
} from '../../shared/ui/console'
import { useQueryClient } from '@tanstack/react-query'
import { isEnded, num, type FarmBox } from './opA'
import BoxDetailPanel from './boxes/BoxDetailPanel'
import Rack2DView from './boxes/Rack2DView'
import RackWizardModal, { type EditRackTarget } from './boxes/RackWizardModal'
import { BOX_STYLES, LENS_STYLES, lensKey } from './boxes/boxPalette'
import { compareBoxReasons, deriveBoxVisualState, type BoxLens } from './boxes/boxVisualState'
import { BoxBatchTabs, BoxQueue, OperationsGrid, WATER_FIELDS } from './boxes/BoxOperations'
import type {
  BoxLayoutItem, BoxLayoutResponse, BulkBoxItemPatch, BulkUndoEntry, BulkUpdateBoxesRequest, BulkUpdateBoxesResponse,
  RemoveBoxesRequest, RemoveBoxesResponse, RenameRackRequest,
} from './boxes/boxTypes'
import './boxes/boxes.css'

const Rack3DView = lazy(() => import('./boxes/twin3d/Rack3DView'))

const LENS_LABELS: Record<BoxLens, string> = { status: 'Trạng thái', alerts: 'Cảnh báo', molt: 'Lột vỏ', evidence: 'Ảnh bằng chứng' }
const KPIS = [['', 'Tổng số hộp'], ['growing', 'Đang nuôi'], ['warning', 'Cần theo dõi'], ['critical', 'Khẩn'], ['empty', 'Trống']] as const
const EMPTY_ITEMS: BoxLayoutItem[] = []
const DRAFT_KEY = 'crabshare.boxes.sessionState'

function AddBoxDialog({ onClose }: { onClose: () => void }) {
  const [slotCode, setSlotCode] = useState('')
  const [rowCode, setRowCode] = useState('')
  const [rackNo, setRackNo] = useState<number | null>(null)
  const [tierNo, setTierNo] = useState<number | null>(null)
  const [columnNo, setColumnNo] = useState<number | null>(null)
  const create = useSend<FarmBox, CreateBoxRequest>('post', '/api/boxes', {
    success: (b) => `Đã thêm hộp ${b.slotCode}.`,
    onSuccess: onClose,
    quietError: true,
  })
  const codeOk = /^[A-Za-z0-9 _-]+$/.test(slotCode.trim())
  return (
    <OpConfirm
      title="Thêm một hộp lẻ"
      confirmLabel="Thêm"
      pending={create.isPending}
      error={create.error}
      disabled={!codeOk}
      onClose={onClose}
      onConfirm={() => create.mutate({
        slotCode: slotCode.trim(),
        rowCode: rowCode.trim() || null,
        rackNo,
        tierNo,
        columnNo,
      })}
    >
      <Field label="Số hộp" required error={slotCode && !codeOk ? 'Chỉ dùng chữ, số, gạch ngang.' : undefined}>
        <Input value={slotCode} maxLength={30} onChange={(e) => setSlotCode(e.target.value)} placeholder="1741" autoFocus />
      </Field>
      <OpMore label="Vị trí trên kệ (tuỳ chọn)">
        <div className="op-form__row">
          <Field label="Dãy"><Input value={rowCode} maxLength={10} onChange={(e) => setRowCode(e.target.value)} placeholder="A" /></Field>
          <Field label="Kệ"><NumberInput value={rackNo} max={32767} onChange={setRackNo} /></Field>
          <Field label="Tầng"><NumberInput value={tierNo} max={32767} onChange={setTierNo} /></Field>
          <Field label="Cột"><NumberInput value={columnNo} max={32767} onChange={setColumnNo} /></Field>
        </div>
      </OpMore>
    </OpConfirm>
  )
}

export default function OperatorBoxes() {
  const queryClient = useQueryClient()
  const [params, setParams] = useSearchParams()
  const { state: routeState } = useLocation()
  const routeSelection = routeState?.boxSelection as { id: number; code: string | null } | undefined
  const [viewMode, setViewMode] = useState<'2d' | '3d'>('2d')
  const [phaseFilter, setPhaseFilter] = useState('')
  const [lens, setLens] = useState<BoxLens>('status')
  const [legendFilter, setLegendFilter] = useState('')
  const [arranging, setArranging] = useState(() => params.get('wizard') === '1')
  const [sideTab, setSideTab] = useState<'queue' | 'details'>('queue')
  const [searchMiss, setSearchMiss] = useState(false)
  const [stockContinuation, setStockContinuation] = useState<{ id: number; batchCode: string } | null>(null)
  const [sheetExpanded, setSheetExpanded] = useState(false)
  const sheetPointer = useRef<number | null>(null)
  const [batchCode, setBatchCode] = useState('')
  const [search, setSearch] = useState('')

  const [highlightedSlotId, setHighlightedSlotId] = useState<number | null>(null)
  const [focusToken, setFocusToken] = useState(0)

  const [showWizard, setShowWizard] = useState(() => params.get('wizard') === '1')
  const [editRack, setEditRack] = useState<EditRackTarget | null>(null)
  const [showAddSingle, setShowAddSingle] = useState(false)
  const [renameTarget, setRenameTarget] = useState<{ rowCode: string; rackNo: number; name: string } | null>(null)
  const [removeTarget, setRemoveTarget] = useState<{ label: string; slotIds: number[] } | null>(null)

  const [undoStack, setUndoStack] = useState<BulkUndoEntry[]>([])
  const [redoStack, setRedoStack] = useState<BulkUndoEntry[]>([])
  const [mutating, setMutating] = useState(false)
  const [actionErr, setActionErr] = useState<string | null>(null)
  const [draftDirty, setDraftDirty] = useState(false)
  const [restoredDraftBanner, setRestoredDraftBanner] = useState(false)

  useEffect(() => {
    if (params.get('wizard') === '1') {
      setArranging(true)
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

  const allBatches = batchesQuery.data?.items ?? []
  const activeHoldingBatches = useMemo(
    () => allBatches.filter((b) => b.hasHolding && !isEnded(b.status)),
    [allBatches],
  )
  const layout = layoutQuery.data
  const items = layout?.items ?? EMPTY_ITEMS
  const stats = layout?.stats
  const visibleItems = useMemo(
    () => batchCode ? items.filter((box) => box.batchCode === batchCode) : items,
    [items, batchCode],
  )

  const dashboard = useGet<OperatorDashboardResponse>('/api/operators/me/dashboard')
  const alertsQuery = useGet<AlertResponse[]>('/api/operators/me/alerts', undefined, { refetchInterval: 30_000 })
  const captures = useGet<PagedResultOfCaptureRequestResponse>('/api/operators/me/capture-requests', { status: 'Open', pageSize: 50 })
  const today = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Asia/Ho_Chi_Minh' })
    .format(dashboard.data?.asOf ? new Date(dashboard.data.asOf) : new Date())
  const logsQuery = useGet<PagedResultOfProductionLogResponse>('/api/operators/me/production-logs',
    { from: today, to: today, pageSize: 100 }, { enabled: !!today })
  const alerts = useMemo(() => (alertsQuery.data ?? []).filter((alert) => alert.status !== 'Resolved'), [alertsQuery.data])
  const logsByBatch = useMemo(() => new Map((logsQuery.data?.items ?? []).map((log) => [log.batchCode, log])), [logsQuery.data])
  const batchesByCode = useMemo(() => new Map(dashboard.data?.batches?.map((batch) => [batch.batchCode, batch])), [dashboard.data])

  const captureByBox = useMemo(() => new Map(
    (captures.data?.items ?? []).map((request) => [JSON.stringify([request.batchCode, request.slotCode]), request]),
  ), [captures.data])
  const boxParam = params.get('box')
  const anchored = routeSelection && routeSelection.code === boxParam
  const selectedBox = (anchored ? visibleItems.find((box) => box.slotId === routeSelection.id) :
    boxParam ? visibleItems.find((box) => box.slotCode?.toLowerCase() === boxParam.toLowerCase()) : null) ?? null
  const selectedSlotId = selectedBox?.slotId ?? null

  const writeSelection = useCallback((picked: BoxLayoutItem | null) => {
    const next = new URLSearchParams(params)
    if (picked?.slotCode) next.set('box', picked.slotCode)
    else next.delete('box')
    const selection = picked ? { id: picked.slotId, code: picked.slotCode } : null
    if (next.toString() !== params.toString() || selection?.id !== routeSelection?.id) {
      setParams(next, { replace: true, state: { ...routeState, boxSelection: selection } })
    }
  }, [params, routeSelection?.id, routeState, setParams])

  const setSelectedSlotId = useCallback((id: number | null) => {
    const picked = items.find((box) => box.slotId === id) ?? null
    if (!arranging && batchCode && picked && picked.batchCode !== batchCode) return
    writeSelection(picked)
    setStockContinuation(null)
    setHighlightedSlotId(null)
    setSideTab(picked ? 'details' : 'queue')
    if (!picked) setSheetExpanded(false)
    if (picked) setFocusToken((token) => token + 1)
  }, [items, writeSelection, arranging, batchCode])

  useEffect(() => {
    // Anchor a deep link to the physical slot so numbering swaps keep the selection.
    if (selectedBox && (!anchored || selectedBox.slotCode !== boxParam)) writeSelection(selectedBox)
  }, [selectedBox, anchored, boxParam, writeSelection])

  useEffect(() => {
    if (!selectedSlotId) return
    setSideTab('details')
    setFocusToken((token) => token + 1)
  }, [selectedSlotId])

  useEffect(() => {
    if (!selectedSlotId || arranging) return
    const onEscape = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !event.defaultPrevented &&
        !document.querySelector('[aria-modal="true"], dialog[open]')) setSelectedSlotId(null)
    }
    window.addEventListener('keydown', onEscape)
    return () => window.removeEventListener('keydown', onEscape)
  }, [arranging, selectedSlotId, setSelectedSlotId])

  const handleSearch = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    const term = search.trim().toLowerCase()
    if (!term) return
    const match = visibleItems.find((box) => box.slotCode?.toLowerCase() === term)
      ?? visibleItems.find((box) => box.slotCode?.toLowerCase().includes(term))
    setSearchMiss(!match)
    if (match) {
      setPhaseFilter('')
      setLegendFilter('')
      setSelectedSlotId(match.slotId)
      setHighlightedSlotId(match.slotId)
    }
  }

  const entries = useMemo(() => visibleItems.map((box) => {
    const batch = box.batchCode ? batchesByCode.get(box.batchCode) : undefined
    const log = box.batchCode ? logsByBatch.get(box.batchCode) : undefined
    const limits = log?.thresholdsApplied
    const capture = captureByBox.get(JSON.stringify([box.batchCode, box.slotCode]))
    const visual = deriveBoxVisualState(box, {
      now: Date.now(),
      missingLog: batch?.status === 'InProduction' && batch.loggedToday === false,
      logDueAt: today ? today + 'T00:00:00+07:00' : undefined,
      readings: log && limits ? WATER_FIELDS.map((field) => ({ value: log[field.key], min: limits[field.min], max: limits[field.max] })) : undefined,
      captureRequestedAt: capture?.requestedAt,
      // TODO: ưu tiên cảnh báo theo hộp khi API cung cấp vị trí của cảnh báo.
      alerts: alerts.filter((alert) => alert.batchCode === box.batchCode).map((alert) => ({
        status: alert.severity === 'Critical' || alert.severity === 'High' ? 'critical' : 'warning',
        label: 'Cảnh báo lô: ' + alert.message, href: '/operator/alerts', at: alert.raisedAt,
      })),
    })
    return { box, visual, key: lensKey(lens, box, visual) }
  }), [visibleItems, alerts, batchesByCode, logsByBatch, captureByBox, today, lens])
  const visible = useMemo(() => entries.filter(({ visual, key }) =>
    (!phaseFilter || visual.status === phaseFilter) && (!legendFilter || key === legendFilter)), [entries, phaseFilter, legendFilter])
  const dimmed = useMemo(() => {
    const visibleIds = new Set(visible.map(({ box }) => box.slotId))
    return new Set(visibleItems.filter((box) => !visibleIds.has(box.slotId)).map((box) => box.slotId))
  }, [visible, visibleItems])
  const styles = useMemo(() => new Map(entries.map(({ box, key }) => [box.slotId, LENS_STYLES[lens][key]])), [entries, lens])
  const visuals = useMemo(() => new Map(entries.map(({ box, visual }) => [box.slotId, visual])), [entries])
  const queue = visible.filter(({ visual }) => visual.reasons.length)
    .sort((a, b) => compareBoxReasons(a.visual.reasons[0], b.visual.reasons[0]))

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
  }, [layout, refreshLayout, selectedSlotId, setSelectedSlotId])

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
      setActionErr(`Không thể xoá ${rackName} vì đang có hộp nuôi cua: ${names}.`)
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
      const tag = (e.target as HTMLElement | null)?.tagName
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return
      if (!arranging || !(e.ctrlKey || e.metaKey)) return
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
  }, [arranging, handleUndo, handleRedo])

  // Thả cua liên tục: tự chọn ô trống đã gán số tiếp theo trên cùng kệ/dãy.
  const handleStockedAdvance = useCallback((currentSlotId: number, stockBatchCode: string) => {
    const idx = visibleItems.findIndex((s) => s.slotId === currentSlotId)
    if (idx < 0) return
    const isEmptyReady = (s: BoxLayoutItem) =>
      s.slotId !== currentSlotId && s.status === 'Available' && s.slotCode !== null && (!s.batchCode || s.batchCode === stockBatchCode)
    const next = visibleItems.slice(idx + 1).find(isEmptyReady) ?? visibleItems.slice(0, idx).find(isEmptyReady)
    if (next) {
      writeSelection(next)
      setHighlightedSlotId(null)
      setStockContinuation({ id: next.slotId, batchCode: stockBatchCode })
    }
  }, [visibleItems, writeSelection])

  const switchView = (mode: '2d' | '3d') => {
    if (mode !== viewMode && draftDirty) {
      if (!window.confirm('Bỏ thao tác đánh số chưa lưu?')) return
      setDraftDirty(false)
    }
    setViewMode(mode)
    if (selectedSlotId) setFocusToken((t) => t + 1)
  }

  return (
    <>
      <OpHeading
        title="Hộp nuôi & sơ đồ kệ"
        action={
          <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8 }}>
            <div className="op-view-switch" role="group" aria-label="Chế độ xem sơ đồ">
              <button type="button" aria-pressed={viewMode === '2d'} className={viewMode === '2d' ? 'is-on' : ''} onClick={() => switchView('2d')}>
                <Grid3x3 size={15} /> 2D
              </button>
              <button type="button" aria-pressed={viewMode === '3d'} className={viewMode === '3d' ? 'is-on' : ''} onClick={() => switchView('3d')}>
                <Box size={15} /> 3D
              </button>
            </div>
            <OpBtn type="button" variant="ghost" aria-pressed={arranging} onClick={() => {
              if (!arranging || !draftDirty || window.confirm('Bỏ thao tác đánh số chưa lưu?')) {
                setArranging(!arranging)
                if (arranging) setDraftDirty(false)
              }
            }}>{arranging ? 'Xong' : 'Chế độ sắp xếp'}</OpBtn>
          </div>
        }
      />

      {arranging && <div className="box-edit-tools" aria-label="Chế độ sắp xếp">
            <div className="op-undo-group" role="group" aria-label="Lịch sử thao tác">
              <button type="button" disabled={undoStack.length === 0 || mutating} onClick={() => void handleUndo()} title="Hoàn tác (Ctrl+Z)">
                <Undo2 size={14} /> Hoàn tác
              </button>
              <button type="button" disabled={redoStack.length === 0 || mutating} onClick={() => void handleRedo()} title="Làm lại (Ctrl+Shift+Z)">
                <Redo2 size={14} /> Làm lại
              </button>
            </div>
            <OpBtn type="button" variant="ghost" sm onClick={() => setShowAddSingle(true)}>
              <Plus size={14} /> Thêm hộp lẻ
            </OpBtn>
            <OpBtn type="button" onClick={() => { setEditRack(null); setShowWizard(true) }}>
              <Layers size={16} /> {items.length > 0 ? 'Thêm kệ' : 'Dựng kệ'}
            </OpBtn>
      </div>}

      <div className="box-kpis" aria-label="Tổng quan hộp nuôi">
        {KPIS.map(([key, title]) => {
          const count = key ? entries.filter(({ visual }) => visual.status === key).length : entries.length
          const style = key && BOX_STYLES[key]
          return <button type="button" key={key} disabled={!layout} aria-pressed={phaseFilter === key && !legendFilter}
            style={style ? { color: style.ink, background: count && key === 'critical' ? style.bg : undefined } : undefined}
            onClick={() => { setPhaseFilter(phaseFilter === key ? '' : key); setLegendFilter('') }}>
            <span>{title}{style && <small aria-hidden="true"> {style.symbol}</small>}</span><strong>{layout ? num(count) : '—'}</strong>
          </button>
        })}
      </div>

      {stats && stats.numbered > 0 && stats.available > 0 && activeHoldingBatches.length === 0 && (
        <OpNote tone="ok">
          Bước tiếp theo: <a className="op-link" href="/operator/batches/new">Tạo lô P mới từ các hộp trống hiện có</a>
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

      <div className="box-filterbar">
        <div className="box-controls" role="group" aria-label="Lớp xem">
          {(Object.keys(LENS_LABELS) as BoxLens[]).map((key) =>
            <button type="button" key={key} aria-pressed={lens === key} onClick={() => { setLens(key); setLegendFilter('') }}>{LENS_LABELS[key]}</button>)}
        </div>
        <form className="box-controls" onSubmit={handleSearch}>
          <Select value={phaseFilter} onChange={(e) => setPhaseFilter(e.target.value)} aria-label="Lọc theo trạng thái hộp">
            <option value="">Mọi trạng thái</option>
            {Object.entries(BOX_STYLES).map(([key, style]) => <option key={key} value={key}>{style.label}</option>)}
          </Select>
          <Select value={batchCode} onChange={(e) => { setSelectedSlotId(null); setBatchCode(e.target.value) }} aria-label="Lọc theo lô">
            <option value="">Mọi lô</option>
            {activeHoldingBatches.map((b) => <option key={b.batchCode} value={b.batchCode}>{b.title}</option>)}
          </Select>
          <Input type="search" inputMode="search" value={search} onChange={(e) => { setSearch(e.target.value); setSearchMiss(false) }}
            placeholder="Tìm số hộp" aria-label="Tìm hộp" aria-invalid={searchMiss} />
          <button type="submit" disabled={!layout || !search.trim()}>Tìm</button>
        </form>
      </div>
      {(searchMiss || boxParam && layout && !selectedBox) && <OpNote tone="warn">Không tìm thấy số hộp trong sơ đồ đang xem.</OpNote>}
      {(dashboard.isError || alertsQuery.isError || logsQuery.isError || captures.isError) && <OpNote tone="warn">
        Một phần dữ liệu vận hành chưa tải được. <button type="button" className="op-link" onClick={() => {
          void dashboard.refetch()
          void alertsQuery.refetch()
          void captures.refetch()
          if (today) void logsQuery.refetch()
        }}>Thử lại</button>
      </OpNote>}

      <QueryView query={layoutQuery}>
        {(data) => data.items.length === 0 && !batchCode ? (
          <OpEmpty title="Trại chưa dựng kệ hộp nuôi nào">
            <p className="rd-muted">Chỉ cần nhập chiều ngang và số tầng của kệ đầu tiên để tạo toàn bộ hộp nuôi và xem trước ngay.</p>
            <OpBtn onClick={() => { setArranging(true); setEditRack(null); setShowWizard(true) }}><Layers size={16} /> Mở trình dựng kệ</OpBtn>
          </OpEmpty>
        ) : batchCode && visibleItems.length === 0 ? (
          <OpEmpty title={`Lô ${batchCode} chưa có hộp nào đang sử dụng`}>
            <p className="rd-muted">Chọn lại Mọi lô để xem toàn bộ hộp của trại hoặc mở tab Lưu nuôi để xếp cua vào hộp.</p>
            <div className="op-inline">
              <OpBtn type="button" variant="ghost" onClick={() => setBatchCode('')}>Xem mọi lô</OpBtn>
              <a className="op-link" href={`/operator/batches/${encodeURIComponent(batchCode)}/luu-nuoi`}>Mở tab Lưu nuôi của lô</a>
            </div>
          </OpEmpty>
        ) : (
          <div className={'op-rack-workspace box-operations ' + (arranging ? 'is-arranging' : '') + (selectedBox ? ' has-selection' : '')}>
            <div className="box-queue-desktop"><BoxQueue rows={queue} selected={selectedSlotId} select={setSelectedSlotId} /></div>
            <div className="op-rack-main">
              <OpPanel className="box-map">
                <details className="box-legend">
                  <summary>Chú giải · {LENS_LABELS[lens]}</summary>
                  <div className="box-controls">
                    {Object.entries(LENS_STYLES[lens]).map(([key, style]) =>
                      <button style={{ color: style.ink, background: style.bg, borderColor: style.color }}
                        key={key} type="button" aria-pressed={legendFilter === key}
                        onClick={() => setLegendFilter(legendFilter === key ? '' : key)}>
                        <span aria-hidden="true">{style.symbol}</span> {style.label}
                      </button>)}
                  </div>
                </details>
                {viewMode === '2d' && !arranging ? <OperationsGrid items={visibleItems} selected={selectedSlotId} select={setSelectedSlotId} styles={styles} dimmed={dimmed} /> : viewMode === '2d' ? (
                  <Rack2DView
                    items={visibleItems}
                    allFarmSlots={data.items}
                    filterPhase=""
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
                  />
                ) : (
                  <Suspense fallback={<p className="rd-muted" style={{ padding: 24 }}>Đang tải mô hình 3D…</p>}>
                    <Rack3DView
                      items={visibleItems}
                      styles={styles}
                      visuals={visuals}
                      dimmed={dimmed}
                      showLegend={false}
                      height="60vh"
                      onFallback={() => switchView('2d')}
                      selectedSlotId={selectedSlotId}
                      highlightedSlotId={highlightedSlotId}
                      focusToken={focusToken}
                      onSelectSlot={setSelectedSlotId}
                    />
                  </Suspense>
                )}
              </OpPanel>
            </div>

            {selectedBox && <div className="op-rack-sheet-scrim" onClick={() => setSelectedSlotId(null)} aria-hidden="true" />}
            <div className="box-inspector">
              <div className="box-controls box-inspector-tabs" role="group" aria-label="Thông tin hộp">
                <button type="button" aria-pressed={sideTab === 'queue'} onClick={() => setSideTab('queue')}>Cần xử lý</button>
                <button type="button" aria-pressed={sideTab === 'details'} onClick={() => setSideTab('details')}>Chi tiết hộp</button>
              </div>
              <div className={'box-queue-compact ' + (sideTab === 'queue' ? 'is-active' : '')}><BoxQueue rows={queue} selected={selectedSlotId} select={setSelectedSlotId} /></div>
              <div className={'box-details ' + (sideTab === 'details' ? 'is-active' : '') + (sheetExpanded ? ' is-expanded' : '')}>
                {selectedBox && <button type="button" className="box-sheet-handle" aria-label={sheetExpanded ? 'Thu gọn chi tiết hộp' : 'Mở rộng chi tiết hộp'}
                  aria-pressed={sheetExpanded} onClick={(event) => { if (event.detail === 0) setSheetExpanded(!sheetExpanded) }}
                  onPointerDown={(event) => { sheetPointer.current = event.clientY; event.currentTarget.setPointerCapture(event.pointerId) }}
                  onPointerCancel={() => { sheetPointer.current = null }}
                  onPointerUp={(event) => {
                    const start = sheetPointer.current
                    sheetPointer.current = null
                    if (start == null) return
                    if (Math.abs(event.clientY - start) < 32) { setSheetExpanded(!sheetExpanded); return }
                    if (event.clientY < start) setSheetExpanded(true)
                    else if (sheetExpanded) setSheetExpanded(false)
                    else setSelectedSlotId(null)
                  }}><span /></button>}
                {selectedBox ? <BoxDetailPanel
                    key={selectedBox.slotId}
                    arranging={arranging}
                    continueStockBatch={stockContinuation?.id === selectedSlotId ? stockContinuation.batchCode : undefined}
                    visual={visuals.get(selectedBox.slotId)}
                    captureRequest={captureByBox.get(JSON.stringify([selectedBox.batchCode, selectedBox.slotCode]))}
                    feedKg={logsByBatch.get(selectedBox.batchCode ?? '')?.feedKg}
                    box={selectedBox}
                    allFarmSlots={data.items}
                    batches={allBatches}
                    selectedBatchCode={batchCode}
                    isMutatingBoxes={mutating}
                    onApplyBulk={executeBulk}
                    onRemoveSlots={arranging ? handleRemoveSlots : undefined}
                    onAssignPosition={arranging ? handleAssignPosition : undefined}
                    onStockedAdvance={handleStockedAdvance}
                    onClose={() => setSelectedSlotId(null)}
                  /> : <OpPanel title="Chi tiết hộp">
                    <p>Chọn một hộp trên sơ đồ để xem chi tiết.</p>
                    {queue.filter(({ visual }) => visual.status === 'critical').slice(0, 3).map(({ box }) =>
                      <button key={box.slotId} type="button" className="op-link" onClick={() => setSelectedSlotId(box.slotId)}>{box.slotCode ? 'Hộp ' + box.slotCode : 'Hộp chưa gán số'}</button>)}
                  </OpPanel>}
              </div>
            </div>
          </div>
        )}
      </QueryView>

      <BoxBatchTabs batch={batchCode || selectedBox?.batchCode || ''} alerts={alerts} />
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
      {showAddSingle && <AddBoxDialog onClose={() => { setShowAddSingle(false); void refreshLayout() }} />}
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
    </>
  )
}
