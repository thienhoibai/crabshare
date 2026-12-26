/* Tab Lưu nuôi của một Lô (WF-05, BR-104…111, 120–128): sơ đồ hộp là chính, bấm một hộp để xem con cua hoặc xếp cua vào hộp trống.
   GET /api/batches/{code}/holding, /boxes, /crab-units. Xếp hộp ở AssignBoxDialog (thả bù chỉ còn cho Lô cũ có quỹ dự phòng hao hụt); sự kiện và chuyển hộp ở CrabDetailModal.
   Danh sách từng con và thông tin đợt lưu nuôi nằm trong khối gấp. */
import { lazy, Suspense, useEffect, useMemo, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Box, Camera, List, LoaderCircle, PackagePlus, RefreshCw } from '../../../../shared/ui/icons'
import type { BoxStateResponse, CrabUnitResponse, DeviceCommandResponse, DeviceImageResponse, DeviceResponse, HoldingResponse } from '../../../../shared/api/api.gen'
import {
  Input, OpBadge, OpBtn, OpEmpty, OpFacts, OpKv, OpLoading, OpMore, OpNote, OpPanel, OpTable, Pager, QueryView, Select, StatusBadge, errorMessage, formatDate, formatDateTime, http, label, options, useGet,
} from '../../../../shared/ui/console'
import { boxPlace, holdingStatusLabel, plannedMaxRestock } from '../../opA'
import { acceptsBoxPhoto } from '../../BoxPhotoForm'
import FarmVisitCard from '../../../../shared/qc/FarmVisitCard'
import type { BoxLayoutItem, BoxLayoutResponse, BoxPhase } from '../../boxes/boxTypes'
import '../../boxes/boxes.css'
import './boxGridPicker.css'
import type { BatchTabProps } from '../types'
import AssignBoxDialog from './AssignBoxDialog'
import CrabDetailModal from './CrabDetailModal'
import { shortCode } from '../../../../shared/lib/shortCode'

const CAN_BOX = ['Sourcing', 'InProduction']
const PAGE_SIZE = 25
const BOX_LIST_PAGE_SIZE = 100
const Rack3DView = lazy(() => import('../../boxes/twin3d/Rack3DView'))
const HOLDING_PHASES: BoxPhase[] = ['Growing', 'Graded', 'Allocated', 'Dead', 'Maintenance', 'Empty']
/** Cua đã duyệt hạng mà còn trong hộp thì phân biệt chờ bán (Graded) và đã có đơn chờ giao (Allocated). */
const occupiedPhase = (status: string | null | undefined): BoxPhase =>
  status === 'Allocated' ? 'Allocated' : status === 'Graded' ? 'Graded' : 'Growing'
type HoldingBox = BoxStateResponse & { rowCode?: string | null; evidenceId?: number | null }
type DeviceImagePage = { items: DeviceImageResponse[]; page: number; pageSize: number; total: number }
type ActiveRackScan = { deviceCode: string; rackCode: string; startedAt: string; targetSlots: string[] }

const boxClass = (b: BoxStateResponse, needsRestock: boolean, needsPhoto: boolean) =>
  needsRestock ? 'is-alert'
    : !b.crabCode ? 'is-empty'
      : needsPhoto || b.crabCondition === 'Weak' || b.crabCondition === 'Molting' ? 'is-warn'
        : 'is-occupied'

export default function HoldingTab({ code, batch: b }: BatchTabProps) {
  const api = `/api/batches/${encodeURIComponent(code)}`
  const queryClient = useQueryClient()
  const canBox = CAN_BOX.includes(b.status)
  const targetCount = b.fundedQuantity ?? b.plannedQuantity
  const [scanningRack, setScanningRack] = useState<ActiveRackScan | null>(null)
  const [scanSending, setScanSending] = useState<string | null>(null)
  const [scanError, setScanError] = useState<string | null>(null)
  const [scanDoneMsg, setScanDoneMsg] = useState<string | null>(null)
  const [elapsedSec, setElapsedSec] = useState(0)
  const holding = useGet<HoldingResponse>(`${api}/holding`, undefined, { retry: false })
  const devices = useGet<DeviceResponse[]>('/api/operators/me/devices', undefined, { retry: false, refetchInterval: 10_000 })
  const boxes = useGet<HoldingBox[]>(`${api}/boxes`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (scanningRack) return 3_000
      if (!canBox) return false
      if (b.status === 'Sourcing') return 3_000
      const rows = q.state.data ?? []
      return rows.some((x) => x.crabCode && x.evidenceId === null) ? 3_000 : false
    },
  })
  const layout = useGet<BoxLayoutResponse>('/api/boxes/layout', undefined, { retry: false })
  const crabs = useGet<CrabUnitResponse[]>(`${api}/crab-units`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (scanningRack) return 3_000
      if (!canBox) return false
      if (b.status === 'Sourcing') return 3_000
      if ((boxes.data ?? []).some((x) => x.crabCode && x.evidenceId === null)) return 3_000
      const list = q.state.data ?? []
      const stocked = list.filter((c) => c.inventoryStatus === 'Holding').length
      const hasDead = list.some((c) => c.inventoryStatus === 'Dead')
      return stocked < targetCount || hasDead ? 3_000 : false
    },
  })
  const recentImages = useGet<DeviceImagePage>(
    scanningRack ? `${api}/device-images/paged` : null,
    { page: 1, pageSize: 24 },
    { retry: false, refetchInterval: scanningRack ? 3_000 : false, staleTime: 0 },
  )
  const [boxView, setBoxView] = useState<'3d' | 'list'>('3d')
  const [boxSearch, setBoxSearch] = useState('')
  const [boxListPage, setBoxListPage] = useState(1)
  const [highlightedSlotCode, setHighlightedSlotCode] = useState<string | null>(null)
  const [boxFocusToken, setBoxFocusToken] = useState(0)
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [viewing, setViewing] = useState<string | null>(null)
  const [assigning, setAssigning] = useState<{ slot?: string; replaces?: string } | null>(null)

  const all = useMemo(() => crabs.data ?? [], [crabs.data])
  // Nghiệp vụ đã bỏ thả bù: chỉ Lô cũ còn quỹ dự phòng hao hụt (hoặc đã thả bù) mới hiện thao tác và số liệu thả bù.
  const legacyRestock = b.allowRestock !== false && ((holding.data?.maxRestock ?? plannedMaxRestock(b) ?? 0) > 0 || all.some((c) => !!c.replacesCrabCode))
  const { replacedCodes, restockSlots } = useMemo(() => {
    const replacedCodes = new Set(all.map((c) => c.replacesCrabCode))
    // Hộp có con đã chết mà chưa thả bù: hộp cuối cùng của con đó.
    const restockSlots = new Map(all
      .filter((c) => c.inventoryStatus === 'Dead' && c.boxes.length > 0 && !replacedCodes.has(c.crabCode))
      .map((c) => [c.boxes[c.boxes.length - 1].slotCode, c.crabCode]))
    return { replacedCodes, restockSlots }
  }, [all])
  const displayBoxes = useMemo(() => {
    const layoutByCode = new Map<string, BoxLayoutItem>()
    for (const item of layout.data?.items ?? []) {
      if (item.slotCode && !item.slotCode.startsWith('~')) {
        layoutByCode.set(item.slotCode, item)
      }
    }

    const byCode = new Map<string, HoldingBox>()
    for (const box of boxes.data ?? []) {
      const meta = layoutByCode.get(box.slotCode)
      byCode.set(box.slotCode, {
        ...box,
        rowCode: box.rowCode ?? meta?.rowCode ?? null,
        rackNo: box.rackNo ?? meta?.rackNo ?? null,
        tierNo: box.tierNo ?? meta?.tierNo ?? null,
        columnNo: box.columnNo ?? meta?.columnNo ?? null,
      })
    }

    const usedRacks = new Set<string>()
    for (const box of byCode.values()) {
      if (box.rackNo != null) {
        usedRacks.add(`${box.rowCode ?? ''}::${box.rackNo}`)
      }
    }
    if (byCode.size === 0 && canBox) {
      for (const item of layoutByCode.values()) {
        if (item.rackNo != null && item.status === 'Available' && (!item.batchCode || item.batchCode === code)) {
          usedRacks.add(`${item.rowCode ?? ''}::${item.rackNo}`)
        }
      }
    }

    for (const [slotCode, item] of layoutByCode) {
      if (byCode.has(slotCode) || item.rackNo == null) continue
      if (!usedRacks.has(`${item.rowCode ?? ''}::${item.rackNo}`)) continue
      if ((item.batchCode && item.batchCode !== code) || item.status === 'Occupied') continue
      byCode.set(slotCode, {
        slotCode,
        slotStatus: item.status,
        rowCode: item.rowCode,
        rackNo: item.rackNo,
        tierNo: item.tierNo,
        columnNo: item.columnNo,
        crabCode: null,
        crabCondition: null,
        assignedAt: null,
      })
    }

    return [...byCode.values()].sort(
      (a, c) =>
        (a.rowCode ?? '').localeCompare(c.rowCode ?? '', 'vi') ||
        (a.rackNo ?? 9999) - (c.rackNo ?? 9999) ||
        (a.tierNo ?? 9999) - (c.tierNo ?? 9999) ||
        (a.columnNo ?? 9999) - (c.columnNo ?? 9999) ||
        a.slotCode.localeCompare(c.slotCode, 'vi', { numeric: true }),
    )
  }, [boxes.data, layout.data?.items, code, canBox])
  const rackItems = useMemo(() => displayBoxes.map((box, index): BoxLayoutItem => {
    const deadCrabCode = box.crabCode ? null : restockSlots.get(box.slotCode) ?? null
    const status = box.slotStatus === 'Maintenance' ? 'Maintenance' : box.crabCode ? 'Occupied' : 'Available'
    return {
      slotId: index + 1,
      slotCode: box.slotCode,
      status,
      phase: status === 'Maintenance' ? 'Maintenance' : box.crabCode ? occupiedPhase(box.crabStatus) : deadCrabCode ? 'Dead' : 'Empty',
      rowCode: box.rowCode ?? null,
      rackNo: box.rackNo,
      tierNo: box.tierNo,
      columnNo: box.columnNo,
      batchCode: code,
      crabCode: box.crabCode,
      crabCondition: box.crabCondition,
      crabWeightG: null,
      assignedAt: box.assignedAt,
      deadCrabCode,
      latestEvidence: null,
    }
  }), [displayBoxes, code, restockSlots])
  const boxTerm = boxSearch.trim().toLowerCase()
  const filteredDisplayBoxes = useMemo(
    () => (boxTerm
      ? displayBoxes.filter((box) =>
        box.slotCode.toLowerCase().includes(boxTerm) || (box.crabCode ?? '').toLowerCase().includes(boxTerm))
      : displayBoxes),
    [displayBoxes, boxTerm],
  )
  const boxListPages = Math.max(1, Math.ceil(filteredDisplayBoxes.length / BOX_LIST_PAGE_SIZE))
  const safeBoxListPage = Math.min(boxListPage, boxListPages)
  const pagedDisplayBoxes = useMemo(
    () => filteredDisplayBoxes.slice((safeBoxListPage - 1) * BOX_LIST_PAGE_SIZE, safeBoxListPage * BOX_LIST_PAGE_SIZE),
    [filteredDisplayBoxes, safeBoxListPage],
  )

  const highlightedBoxId = useMemo(
    () => (highlightedSlotCode ? rackItems.find((item) => item.slotCode === highlightedSlotCode)?.slotId ?? null : null),
    [rackItems, highlightedSlotCode],
  )

  const handleBoxSearchChange = (value: string) => {
    setBoxSearch(value)
    setBoxListPage(1)
    const termLower = value.trim().toLowerCase()
    if (!termLower) {
      setHighlightedSlotCode(null)
      return
    }
    const exact = rackItems.find((item) => (item.slotCode ?? '').toLowerCase() === termLower)
    const partial = exact ?? rackItems.find((item) =>
      (item.slotCode ?? '').toLowerCase().includes(termLower) || (item.crabCode ?? '').toLowerCase().includes(termLower))
    if (partial?.slotCode) {
      setHighlightedSlotCode(partial.slotCode)
      setBoxFocusToken((t) => t + 1)
    } else {
      setHighlightedSlotCode(null)
    }
  }

  const waiting = all.filter((c) => c.inventoryStatus === 'Received' || (c.inventoryStatus === 'PendingVerification' && !c.currentSlotCode)).length
  const pendingVerifySlots = useMemo(
    () => new Set(all.filter((c) => c.inventoryStatus === 'PendingVerification' && c.currentSlotCode).map((c) => c.currentSlotCode!)),
    [all],
  )
  const pendingVerifyCount = pendingVerifySlots.size
  const term = search.trim().replace(/^#/, '').toUpperCase()
  const shown = all.filter((c) => (!status || c.inventoryStatus === status) && (!term || c.crabCode.includes(term) || (c.currentSlotCode ?? '').includes(term)))
  const h = holding.data
  const boxedCount = h?.boxed ?? all.filter((c) => c.inventoryStatus === 'Holding' || c.inventoryStatus === 'Graded' || c.inventoryStatus === 'Allocated' || c.inventoryStatus === 'PendingVerification').length
  const shortfall = Math.max(0, targetCount - boxedCount - waiting)
  const allowRestock = b.allowRestock ?? h?.allowRestock ?? (b.sourcingPolicy !== 'CreditA1')
  const maxRestock = allowRestock ? (h?.maxRestock ?? plannedMaxRestock(b)) : 0
  const restocked = allowRestock ? (h?.restocked ?? all.filter((c) => !!c.replacesCrabCode).length) : 0
  const unverifiedSlots = useMemo(() => {
    const crabByCode = new Map(all.map((c) => [c.crabCode, c]))
    const set = new Set<string>()
    for (const box of displayBoxes) {
      if (!box.crabCode) continue
      const crab = crabByCode.get(box.crabCode)
      const openBox = crab?.boxes.find((x) => !x.leftAt)
      if (box.evidenceId !== undefined ? box.evidenceId === null : (openBox ? openBox.evidenceId == null : false)) {
        set.add(box.slotCode)
      }
    }
    return set
  }, [all, displayBoxes])
  const rackScans = useMemo(() => {
    const cams = (devices.data ?? []).filter((d) => d.deviceType === 'RailCamera' && d.status !== 'Removed' && d.scopeType === 'Rack')
    const byRack = new Map<string, string[]>()
    for (const box of displayBoxes) {
      if (!box.crabCode || !unverifiedSlots.has(box.slotCode) || box.rackNo == null) continue
      const rackCode = `R${String(box.rackNo).padStart(2, '0')}`
      const list = byRack.get(rackCode) ?? []
      list.push(box.slotCode)
      byRack.set(rackCode, list)
    }
    return [...byRack.entries()]
      .map(([rackCode, slotCodes]) => ({
        rackCode,
        slotCodes,
        camera: cams.find((c) => c.scope.toUpperCase() === rackCode) ?? null,
      }))
      .filter((x): x is { rackCode: string; slotCodes: string[]; camera: DeviceResponse } => x.camera !== null)
      .sort((a, c) => a.rackCode.localeCompare(c.rackCode))
  }, [displayBoxes, unverifiedSlots, devices.data])

  useEffect(() => {
    if (!scanningRack) return
    const timer = window.setInterval(() => setElapsedSec((s) => s + 1), 1_000)
    return () => window.clearInterval(timer)
  }, [scanningRack])

  useEffect(() => {
    if (!scanningRack || boxes.isPending) return
    const remaining = scanningRack.targetSlots.filter((s) => unverifiedSlots.has(s))
    if (remaining.length === 0) {
      setScanDoneMsg(`Đã quét dàn ${scanningRack.rackCode} và xác nhận đủ ảnh thả cua.`)
      setScanningRack(null)
      void queryClient.invalidateQueries({ queryKey: [`${api}/crab-units`] })
      void queryClient.invalidateQueries({ queryKey: [`${api}/holding`] })
    }
  }, [scanningRack, boxes.isPending, unverifiedSlots, queryClient, api])

  const noCrabSlots = useMemo(() => {
    if (!scanningRack) return []
    const startedMs = Date.parse(scanningRack.startedAt)
    const targetSet = new Set(scanningRack.targetSlots)
    const found = new Set<string>()
    for (const img of recentImages.data?.items ?? []) {
      if (!targetSet.has(img.slotCode) || !unverifiedSlots.has(img.slotCode)) continue
      if (Date.parse(img.receivedAt) >= startedMs && img.crabDetected === false) {
        found.add(img.slotCode)
      }
    }
    return [...found]
  }, [scanningRack, recentImages.data?.items, unverifiedSlots])

  const triggerRackScan = async (camera: DeviceResponse, rackCode: string, slotCodes: string[]) => {
    if (scanSending) return
    setScanSending(camera.deviceCode)
    setScanError(null)
    setScanDoneMsg(null)
    setElapsedSec(0)
    try {
      const { data: cmd } = await http.post<DeviceCommandResponse>(
        `/api/devices/${encodeURIComponent(camera.deviceCode)}/commands`,
        { commandType: 'ScanRack', boxCode: null, reason: 'Quét cả dàn xác nhận ảnh thả cua' },
      )
      setScanningRack({ deviceCode: camera.deviceCode, rackCode, startedAt: cmd.createdAt, targetSlots: slotCodes })
    } catch (err) {
      setScanError(errorMessage(err))
    } finally {
      setScanSending(null)
    }
  }

  const openBox = (box: BoxStateResponse) => {
    const crabCode = box.crabCode ?? restockSlots.get(box.slotCode)
    if (crabCode) setViewing(crabCode)
    else if (canBox && box.slotStatus !== 'Maintenance') setAssigning({ slot: box.slotCode })
  }

  return (
    <>
      <FarmVisitCard batch={b} />
      <OpFacts items={[
        { label: 'Đang ở hộp', value: `${boxedCount} con`, tone: 'ok' },
        // Thanh lý sớm không xếp hộp nữa: cua chưa xếp được cân thẳng.
        { label: b.status === 'Liquidating' ? 'Chờ cân, chưa xếp hộp' : 'Chờ xếp hộp', value: `${waiting} con`, tone: waiting ? 'info' : undefined },
        { label: 'Đã chết', value: `${h?.dead ?? all.filter((c) => c.inventoryStatus === 'Dead').length} con`, tone: h?.dead ? 'danger' : undefined },
        ...(h?.stockedAt ? [{ label: 'Bắt đầu lưu nuôi (T0)', value: formatDateTime(h.stockedAt), tone: 'info' as const }] : []),
        ...(legacyRestock
          ? [{ label: 'Đã thả bù', value: maxRestock !== null ? `${restocked} / ${maxRestock}` : '—', tone: maxRestock !== null && maxRestock > 0 && restocked >= maxRestock ? 'warn' as const : undefined }]
          : []),
      ]} />

      {pendingVerifyCount > 0 && (
        <OpNote tone="info">
          Đang có <b>{pendingVerifyCount} con cua</b> kiểm đầu vào từ xa đã thả tạm vào hộp ở trạng thái Chờ QC duyệt.
        </OpNote>
      )}

      <OpPanel
        title="Hộp của Lô"
        subtitle={`Chọn hộp để xem cua, ${acceptsBoxPhoto(b.status) ? 'thêm ảnh hằng ngày, ' : ''}ghi sự kiện, chuyển hộp hoặc xếp cua. Hộp đỏ có cua chết${legacyRestock ? ' chưa thả bù' : ''}.`}
        action={canBox && waiting > 0 && <OpBtn sm onClick={() => setAssigning({})}><PackagePlus size={15} /> Xếp cua vào hộp</OpBtn>}
      >
        {canBox && (rackScans.length > 0 || scanningRack || scanDoneMsg || scanError) && (
          <div className="op-stack">
            {scanDoneMsg && <OpNote tone="ok">{scanDoneMsg}</OpNote>}
            {scanError && <OpNote tone="danger">{scanError}</OpNote>}
            {rackScans.map(({ rackCode, slotCodes, camera }) => {
              const isScanningThis = scanningRack?.rackCode === rackCode
              const verifiedCount = isScanningThis
                ? scanningRack.targetSlots.filter((s) => !unverifiedSlots.has(s)).length
                : 0
              const totalTarget = isScanningThis ? scanningRack.targetSlots.length : slotCodes.length
              return (
                <div key={rackCode} className="hl-scan">
                  {isScanningThis ? (
                    <>
                      <div className="hl-scan__head">
                        <span className="bgp-cam__wait-text">
                          <LoaderCircle size={16} className="bgp-cam__spin" />
                          Đang điều khiển camera {camera.deviceCode} quét cả dàn {rackCode}… ({elapsedSec}s) · Đã xác nhận {verifiedCount}/{totalTarget} hộp
                        </span>
                        <span className="op-inline">
                          <OpBtn type="button" sm variant="ghost" onClick={() => void triggerRackScan(camera, rackCode, slotCodes)} disabled={scanSending !== null}>
                            <RefreshCw size={14} /> Quét lại dàn
                          </OpBtn>
                          <OpBtn type="button" sm variant="ghost" onClick={() => setScanningRack(null)}>Ẩn theo dõi</OpBtn>
                        </span>
                      </div>
                      {noCrabSlots.length > 0 && (
                        <OpNote tone="danger">
                          AI chưa thấy cua ở hộp {noCrabSlots.join(', ')} — kiểm tra lại hộp rồi bấm Quét lại dàn.
                        </OpNote>
                      )}
                      {elapsedSec >= 120 && (
                        <OpNote tone="danger">Chưa nhận đủ ảnh sau 120 giây. Kiểm tra camera hoặc bấm Quét lại dàn.</OpNote>
                      )}
                    </>
                  ) : (
                    <>
                      <div className="hl-scan__head">
                        <div className="hl-scan__body">
                          <p className="hl-scan__title">Quét cả dàn {rackCode} bằng camera {camera.deviceCode}</p>
                          <p className="hl-scan__sub">
                            {waiting > 0
                              ? `Đã xếp ${boxedCount}/${targetCount} con · còn ${waiting} con chờ xếp hộp. Nên xếp hết ${waiting} con đang chờ rồi bấm quét cả dàn ${rackCode} 1 lượt (hoặc quét trước ${slotCodes.length} hộp đã xếp: hộp ${slotCodes.join(', ')}).`
                              : boxedCount < targetCount
                                ? `Đã xếp ${boxedCount}/${targetCount} con vào hộp (còn thiếu ${shortfall} con chờ nhập nguồn). Có ${slotCodes.length} hộp trên dàn ${rackCode} chưa quét ảnh xác nhận (hộp ${slotCodes.join(', ')}) — bấm quét ngay cho ${boxedCount} con này, khi nhập thêm nguồn sẽ quét bổ sung.`
                                : `Đã xếp đủ ${boxedCount}/${targetCount} con vào hộp. Bấm quét cả dàn ${rackCode} để camera ${camera.deviceCode} chụp và kiểm tra AI 1 lượt cho ${slotCodes.length} hộp chưa có ảnh.`}
                          </p>
                        </div>
                        <OpBtn
                          type="button"
                          sm
                          variant={waiting > 0 ? 'outline' : 'primary'}
                          disabled={scanSending !== null}
                          onClick={() => void triggerRackScan(camera, rackCode, slotCodes)}
                        >
                          <Camera size={15} /> Quét cả dàn {rackCode} ({slotCodes.length} hộp)
                        </OpBtn>
                      </div>
                      {camera.status !== 'Active' && (
                        <OpNote tone="danger">Camera dàn {camera.deviceCode} đang ngoại tuyến. Lệnh quét sẽ chờ tới khi camera kết nối lại.</OpNote>
                      )}
                    </>
                  )}
                </div>
              )
            })}
          </div>
        )}
        <QueryView query={boxes}>
          {() => displayBoxes.length === 0 ? (
            canBox && layout.isPending ? (
              <OpLoading label="Đang tải sơ đồ hộp…" />
            ) : (
              <OpEmpty title="Lô chưa dùng hộp nào">
                {canBox && waiting > 0 ? <OpBtn variant="ghost" sm onClick={() => setAssigning({})}>Xếp con cua đầu tiên</OpBtn> : 'Cua vào tồn sau khi kiểm đầu vào đạt.'}
              </OpEmpty>
            )
          ) : (
            <div className="op-stack">
              <div className="op-toolbar" role="group" aria-label="Chế độ xem hộp">
                <OpBtn type="button" sm variant={boxView === '3d' ? 'selected' : 'outline'} aria-pressed={boxView === '3d'} onClick={() => setBoxView('3d')}>
                  <Box size={16} aria-hidden="true" /> Sơ đồ 3D
                </OpBtn>
                <OpBtn type="button" sm variant={boxView === 'list' ? 'selected' : 'outline'} aria-pressed={boxView === 'list'} onClick={() => setBoxView('list')}>
                  <List size={16} aria-hidden="true" /> Danh sách hộp
                </OpBtn>
                {displayBoxes.length > 20 && (
                  <Input
                    sm
                    className="op-toolbar__grow"
                    type="search"
                    value={boxSearch}
                    onChange={(e) => handleBoxSearchChange(e.target.value)}
                    placeholder="Tìm theo số hộp…"
                    aria-label="Tìm hộp trong Lô"
                  />
                )}
              </div>
              {boxView === '3d' ? (
                <Suspense fallback={<OpLoading label="Đang tải sơ đồ 3D…" />}>
                  <Rack3DView
                    items={rackItems}
                    selectedSlotId={null}
                    highlightedSlotId={highlightedBoxId}
                    focusToken={boxFocusToken}
                    onSelectSlot={(id) => { if (id !== null && displayBoxes[id - 1]) openBox(displayBoxes[id - 1]) }}
                    pickHint="Chọn hộp để thao tác"
                    fallbackView="Danh sách hộp"
                    legendPhases={HOLDING_PHASES}
                  />
                </Suspense>
              ) : filteredDisplayBoxes.length === 0 ? (
                <OpEmpty title="Không có hộp nào khớp từ khoá tìm kiếm">
                  <OpBtn type="button" sm variant="ghost" onClick={() => handleBoxSearchChange('')}>Xoá tìm kiếm</OpBtn>
                </OpEmpty>
              ) : (
                <>
                  <div className="op-boxes">
                    {pagedDisplayBoxes.map((box) => {
                      const deadCrab = legacyRestock ? restockSlots.get(box.slotCode) : undefined
                      const needsRestock = !box.crabCode && !!deadCrab
                      const needsPhoto = !!box.crabCode && unverifiedSlots.has(box.slotCode)
                      const pendingVerify = !!box.crabCode && pendingVerifySlots.has(box.slotCode)
                      const phaseLabel = box.crabStatus === 'Allocated' ? 'Chờ giao' : box.crabStatus === 'Graded' ? 'Chờ bán' : null
                      const smallText = box.crabCode
                        ? (pendingVerify && needsPhoto ? 'Chờ quét & duyệt' : pendingVerify ? 'Chờ QC duyệt' : needsPhoto ? 'Chờ quét ảnh' : phaseLabel ?? label('crabCondition', box.crabCondition))
                        : needsRestock ? 'Chờ thả bù' : box.slotStatus === 'Maintenance' ? 'Bảo trì' : 'Trống'
                      const phaseStyle = box.crabStatus === 'Allocated' ? { borderColor: '#2563eb', background: '#eff6ff', color: '#1d4ed8' }
                        : box.crabStatus === 'Graded' ? { borderColor: '#b7791f', background: '#fdf3e1', color: '#9a5b00' } : undefined
                      return (
                        <button
                          key={box.slotCode}
                          type="button"
                          className={boxClass(box, needsRestock, needsPhoto || pendingVerify)}
                          style={phaseStyle}
                          title={[boxPlace(box), box.crabCode ?? (needsRestock ? `Cua ${deadCrab} đã chết` : 'Trống'), pendingVerify ? 'Chờ QC duyệt từ xa' : '', needsPhoto ? 'Chờ quét ảnh xác nhận' : ''].filter(Boolean).join(' · ')}
                          disabled={!box.crabCode && !needsRestock && (!canBox || box.slotStatus === 'Maintenance')}
                          onClick={() => openBox(box)}
                        >
                          {box.slotCode}
                          <small>{smallText}</small>
                        </button>
                      )
                    })}
                  </div>
                  <Pager
                    page={safeBoxListPage}
                    pageSize={BOX_LIST_PAGE_SIZE}
                    total={filteredDisplayBoxes.length}
                    unit="hộp"
                    onChange={setBoxListPage}
                  />
                </>
              )}
            </div>
          )}
        </QueryView>

        {all.length > 0 && (
          <OpMore label="Từng con cua" count={all.length}>
            <div className="op-toolbar">
              <Select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1) }} aria-label="Lọc theo trạng thái">
                <option value="">Mọi trạng thái</option>
                {options('crabInventory').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
              </Select>
              <Input className="op-toolbar__grow" type="search" value={search} onChange={(e) => { setSearch(e.target.value); setPage(1) }} placeholder="Tìm theo số hộp" aria-label="Tìm con cua" />
            </div>
            <OpTable
              rows={shown.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE)}
              rowKey={(c) => c.crabCode}
              onRowClick={(c) => setViewing(c.crabCode)}
              empty="Không có con cua nào khớp bộ lọc"
              columns={[
                { key: 'code', header: 'Mã cua', cell: (c) => <><b className="op-mono">{shortCode(c.crabCode)}</b>{c.replacesCrabCode && <><br /><small className="rd-muted">Thả bù</small></>}</> },
                { key: 'box', header: 'Hộp', cell: (c) => c.currentSlotCode ?? '—' },
                { key: 'weight', header: 'Lúc nhận', num: true, cell: (c) => `${c.receivedWeightG} g` },
                { key: 'condition', header: 'Tình trạng', cell: (c) => <StatusBadge kind="crabCondition" value={c.condition} /> },
                { key: 'status', header: 'Trạng thái', cell: (c) => <StatusBadge kind="crabInventory" value={c.inventoryStatus} /> },
              ]}
            />
            <Pager page={page} pageSize={PAGE_SIZE} total={shown.length} unit="con" onChange={setPage} />
          </OpMore>
        )}

        {h && (
          <OpMore label="Đợt lưu nuôi">
            <div className="op-inline"><OpBadge tone={h.status === 'Active' ? 'ok' : 'info'}>{holdingStatusLabel(h.status)}</OpBadge></div>
            <OpKv items={[
              { label: 'Ngày thả đầu tiên', value: formatDate(h.stockedAt) },
              { label: 'Dự kiến kết thúc', value: formatDate(h.expectedEndDate) },
              { label: 'Kết thúc thực tế', value: formatDateTime(h.actualEndAt) },
              ...(legacyRestock ? [{ label: 'Hạn thả bù', value: `${b.restockCutoffDays} ngày đầu` }] : []),
              { label: 'Đã nhận vào tồn', value: `${h.received} con` },
              { label: 'Cách nuôi', value: h.method },
              { label: 'Mã đợt', value: <span className="op-mono">{shortCode(h.holdingCode)}</span> },
            ]} />
          </OpMore>
        )}
      </OpPanel>

      {viewing && (
        <CrabDetailModal
          crabCode={viewing}
          boxes={boxes.data ?? []}
          replaced={replacedCodes.has(viewing)}
          canRestock={canBox && legacyRestock}
          canAddPhoto={acceptsBoxPhoto(b.status)}
          onRestock={(dead) => { setViewing(null); setAssigning({ replaces: dead }) }}
          onClose={() => setViewing(null)}
        />
      )}
      {assigning && (
        <AssignBoxDialog code={code} boxes={boxes.data ?? []} crabs={all} presetSlot={assigning.slot} presetReplaces={assigning.replaces} allowRestock={legacyRestock} onClose={() => setAssigning(null)} />
      )}
    </>
  )
}
