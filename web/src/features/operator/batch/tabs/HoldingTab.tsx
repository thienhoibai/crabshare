/* Tab Lưu nuôi của một Lô (WF-05, BR-104…111, 120–128): sơ đồ hộp là chính, bấm một hộp để xem con cua hoặc xếp cua vào hộp trống.
   GET /api/batches/{code}/holding, /boxes, /crab-units; sơ đồ tải theo trang kệ (GET /api/boxes/racks, /racks/paged). Xếp hộp ở AssignBoxDialog (thả bù chỉ còn cho Lô cũ có quỹ dự phòng hao hụt); sự kiện và chuyển hộp ở CrabDetailModal.
   Danh sách từng con và thông tin đợt lưu nuôi nằm trong khối gấp. */
import { lazy, Suspense, useEffect, useMemo, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { Box, Camera, List, LoaderCircle, PackagePlus, RefreshCw } from '../../../../shared/ui/icons'
import type { BoxStateResponse, CrabUnitResponse, DeviceCommandResponse, DeviceImageResponse, DeviceResponse, HoldingResponse } from '../../../../shared/api/api.gen'
import {
  Input, OpBadge, OpBtn, OpEmpty, OpError, OpFacts, OpKv, OpLoading, OpMore, OpNote, OpPanel, OpTable, Pager, QueryView, Select, StatusBadge, errorMessage, formatDate, formatDateTime, http, label, options, useGet,
} from '../../../../shared/ui/console'
import { boxPlace, holdingStatusLabel, plannedMaxRestock } from '../../opA'
import { acceptsBoxPhoto } from '../../BoxPhotoForm'
import FarmVisitCard from '../../../../shared/qc/FarmVisitCard'
import { findBox, refreshBoxes, useBoxSearch, useRackIndex, type RackScope } from '../../boxes/boxQueries'
import type { BoxLayoutItem, BoxLocation, BoxPhase, BoxRackSummary } from '../../boxes/boxTypes'
import { rackKeyOf } from '../../boxes/racks'
import RackPagerBar from '../../boxes/twin3d/RackPagerBar'
import { useRackPages } from '../../boxes/twin3d/useRackPages'
import '../../boxes/boxes.css'
import './boxGridPicker.css'
import type { BatchTabProps } from '../types'
import AssignBoxDialog from './AssignBoxDialog'
import type { PickedBox } from './BoxGridPicker'
import CrabDetailModal from './CrabDetailModal'
import { shortCode } from '../../../../shared/lib/shortCode'

const CAN_BOX = ['Sourcing', 'InProduction']
const PAGE_SIZE = 25
const NO_RACKS: BoxRackSummary[] = []
const Rack3DView = lazy(() => import('../../boxes/twin3d/Rack3DView'))
const HOLDING_PHASES: BoxPhase[] = ['Growing', 'Graded', 'Allocated', 'Dead', 'Maintenance', 'Empty']
/** Cua đã duyệt hạng mà còn trong hộp thì phân biệt chờ bán (Graded) và đã có đơn chờ giao (Allocated). */
const occupiedPhase = (status: string | null | undefined): BoxPhase =>
  status === 'Allocated' ? 'Allocated' : status === 'Graded' ? 'Graded' : 'Growing'
type DeviceImagePage = { items: DeviceImageResponse[]; page: number; pageSize: number; total: number }
type ActiveRackScan = { deviceCode: string; rackCode: string; startedAt: string; targetSlots: string[] }

const boxClass = (b: BoxLayoutItem, needsRestock: boolean, needsPhoto: boolean) =>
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
  const boxes = useGet<BoxStateResponse[]>(`${api}/boxes`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (scanningRack) return 3_000
      if (!canBox) return false
      if (b.status === 'Sourcing') return 3_000
      const rows = q.state.data ?? []
      return rows.some((x) => x.crabCode && x.evidenceId === null) ? 3_000 : false
    },
  })
  // Lô đã có hộp: xem các kệ có hộp của Lô. Chưa có hộp nào mà xếp được cua thì mở các kệ còn hộp trống.
  const ownsBoxes = !!boxes.data?.length
  const scope: RackScope | null = ownsBoxes ? { batchCode: code } : boxes.data && canBox ? { usableFor: code } : null
  const rackIndex = useRackIndex(scope, { retry: false })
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
  const [boxSearchNote, setBoxSearchNote] = useState<string | null>(null)
  const [found, setFound] = useState<{ box: BoxLocation; token: number } | null>(null)
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [viewing, setViewing] = useState<string | null>(null)
  const [assigning, setAssigning] = useState<{ slot?: PickedBox; replaces?: string } | null>(null)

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
  const racks = useMemo(() => {
    const listed = rackIndex.data?.racks ?? NO_RACKS
    return ownsBoxes ? listed : listed.filter((r) => r.usable > 0)
  }, [rackIndex.data, ownsBoxes])
  const pages = useRackPages(racks, {
    ...scope,
    countBy: ownsBoxes ? 'total' : 'usable',
    target: found && { rackKey: rackKeyOf(found.box), token: String(found.token) },
  })

  // Danh sách hộp của Lô tải lại liên tục; Lô vừa thêm hoặc trả hộp thì tải lại sơ đồ để có đúng các kệ.
  const slotKey = boxes.data?.map((x) => x.slotCode).join()
  const lastSlotKey = useRef<string | undefined>(undefined)
  useEffect(() => {
    if (lastSlotKey.current !== undefined && slotKey !== undefined && slotKey !== lastSlotKey.current) void refreshBoxes(queryClient)
    lastSlotKey.current = slotKey
  }, [slotKey, queryClient])

  // Hộp hiện trên trang: hộp của Lô (lấy trạng thái mới nhất từ /boxes) và hộp trống cùng kệ, không hiện hộp của Lô khác.
  const shownBoxes = useMemo(() => {
    const ownByCode = new Map((boxes.data ?? []).map((x) => [x.slotCode, x]))
    return pages.items.flatMap((item): BoxLayoutItem[] => {
      if (!item.slotCode) return []
      const own = ownByCode.get(item.slotCode)
      const mine = !!own || item.batchCode === code
      if (!mine && (item.batchCode || item.status === 'Occupied')) return []
      const { crabCode, crabCondition, assignedAt } = own ?? item
      const deadCrabCode = crabCode ? null : restockSlots.get(item.slotCode) ?? null
      const status = (own?.slotStatus ?? item.status) === 'Maintenance' ? 'Maintenance' : crabCode ? 'Occupied' : 'Available'
      const phase = status === 'Maintenance' ? 'Maintenance'
        : crabCode ? (own ? occupiedPhase(own.crabStatus) : item.phase)
          : deadCrabCode ? 'Dead' : 'Empty'
      return [{ ...item, status, phase, batchCode: code, crabCode, crabCondition, assignedAt, deadCrabCode, latestEvidence: null }]
    })
  }, [boxes.data, pages.items, code, restockSlots])

  const searchLater = useBoxSearch()
  const handleBoxSearchChange = (value: string) => {
    setBoxSearch(value)
    setBoxSearchNote(null)
    const term = value.trim().toLowerCase()
    if (!term) setFound(null)
    searchLater(term ? async (signal) => {
      const isExact = (at: BoxLocation | null) => at?.slotCode.toLowerCase() === term
      try {
        // Đúng số trước, chứa số sau; hộp của Lô trước, hộp trống trên các kệ đang xem sau.
        const own = ownsBoxes ? await findBox(term, { batchCode: code }, signal) : null
        const free = isExact(own) ? null : await findBox(term, { phase: 'Empty' }, signal)
        const freeShown = free && !(ownsBoxes && free.isLoose) && racks.some((r) => rackKeyOf(r) === rackKeyOf(free)) ? free : null
        const byCrab = own ?? freeShown ? undefined : boxes.data?.find((x) => x.crabCode?.toLowerCase().includes(term))
        const box = isExact(freeShown) ? freeShown : own ?? freeShown ?? (byCrab ? await findBox(byCrab.slotCode, { batchCode: code }, signal) : null)
        if (signal.aborted) return
        setFound((prev) => box && { box, token: (prev?.token ?? 0) + 1 })
        if (!box) setBoxSearchNote('Không có hộp nào khớp từ khoá tìm kiếm.')
      } catch (err) {
        if (!signal.aborted) setBoxSearchNote(errorMessage(err))
      }
    } : null)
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
    for (const box of boxes.data ?? []) {
      if (!box.crabCode) continue
      const crab = crabByCode.get(box.crabCode)
      const openBox = crab?.boxes.find((x) => !x.leftAt)
      if (box.evidenceId !== undefined ? box.evidenceId === null : (openBox ? openBox.evidenceId == null : false)) {
        set.add(box.slotCode)
      }
    }
    return set
  }, [all, boxes.data])
  const rackScans = useMemo(() => {
    const cams = (devices.data ?? []).filter((d) => d.deviceType === 'RailCamera' && d.status !== 'Removed' && d.scopeType === 'Rack')
    const byRack = new Map<string, string[]>()
    for (const box of boxes.data ?? []) {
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
  }, [boxes.data, unverifiedSlots, devices.data])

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

  const openBox = (box: BoxLayoutItem) => {
    const crabCode = box.crabCode ?? box.deadCrabCode
    if (crabCode) setViewing(crabCode)
    else if (canBox && box.status !== 'Maintenance' && box.slotCode) setAssigning({ slot: { ...box, slotCode: box.slotCode } })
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
          {() => rackIndex.isError ? (
            <OpError error={rackIndex.error} onRetry={() => void rackIndex.refetch()} />
          ) : scope && !rackIndex.data ? (
            <OpLoading label="Đang tải sơ đồ hộp…" />
          ) : racks.length === 0 ? (
            <OpEmpty title="Lô chưa dùng hộp nào">
              {canBox && waiting > 0 ? <OpBtn variant="ghost" sm onClick={() => setAssigning({})}>Xếp con cua đầu tiên</OpBtn> : 'Cua vào tồn sau khi kiểm đầu vào đạt.'}
            </OpEmpty>
          ) : (
            <div className="op-stack">
              <div className="op-toolbar" role="group" aria-label="Chế độ xem hộp">
                <OpBtn type="button" sm variant={boxView === '3d' ? 'selected' : 'outline'} aria-pressed={boxView === '3d'} onClick={() => setBoxView('3d')}>
                  <Box size={16} aria-hidden="true" /> Sơ đồ 3D
                </OpBtn>
                <OpBtn type="button" sm variant={boxView === 'list' ? 'selected' : 'outline'} aria-pressed={boxView === 'list'} onClick={() => setBoxView('list')}>
                  <List size={16} aria-hidden="true" /> Danh sách hộp
                </OpBtn>
                {(pages.paging.pages.length > 1 || shownBoxes.length > 20 || boxSearch) && (
                  <Input
                    sm
                    className="op-toolbar__grow"
                    type="search"
                    value={boxSearch}
                    maxLength={30}
                    onChange={(e) => handleBoxSearchChange(e.target.value)}
                    placeholder="Tìm theo số hộp…"
                    aria-label="Tìm hộp trong Lô"
                  />
                )}
              </div>
              {boxSearchNote && <OpNote tone="warn">{boxSearchNote}</OpNote>}
              <RackPagerBar pages={pages} of={boxView === '3d' ? 'sơ đồ 3D' : 'danh sách hộp'} />
              {pages.query.isPlaceholderData && <span className="op-busy" aria-hidden="true" />}
              {pages.query.isError ? (
                <OpError error={pages.query.error} onRetry={() => void pages.query.refetch()} />
              ) : !pages.query.data ? (
                <OpLoading label="Đang tải các kệ…" />
              ) : boxView === '3d' ? (
                <Suspense fallback={<OpLoading label="Đang tải sơ đồ 3D…" />}>
                  <Rack3DView
                    items={shownBoxes}
                    rackSlots={pages.items}
                    frame={pages.frame}
                    focusRack={pages.rackFocus}
                    selectedSlotId={found?.box.slotId ?? null}
                    focusToken={found?.token ?? 0}
                    onSelectBox={(box) => { if (box) openBox(box) }}
                    pickHint="Chọn hộp để thao tác"
                    fallbackView="Danh sách hộp"
                    legendPhases={HOLDING_PHASES}
                  />
                </Suspense>
              ) : (
                <div className="op-boxes">
                  {shownBoxes.map((box) => {
                    const slotCode = box.slotCode!
                    const deadCrab = legacyRestock ? box.deadCrabCode : null
                    const needsRestock = !box.crabCode && !!deadCrab
                    const needsPhoto = !!box.crabCode && unverifiedSlots.has(slotCode)
                    const pendingVerify = !!box.crabCode && pendingVerifySlots.has(slotCode)
                    const phaseLabel = box.phase === 'Allocated' ? 'Chờ giao' : box.phase === 'Graded' ? 'Chờ bán' : null
                    const phaseStyle = box.phase === 'Allocated' ? { borderColor: '#2563eb', background: '#eff6ff', color: '#1d4ed8' }
                      : box.phase === 'Graded' ? { borderColor: '#b7791f', background: '#fdf3e1', color: '#9a5b00' } : undefined
                    const smallText = box.crabCode
                      ? (pendingVerify && needsPhoto ? 'Chờ quét & duyệt' : pendingVerify ? 'Chờ QC duyệt' : needsPhoto ? 'Chờ quét ảnh' : phaseLabel ?? label('crabCondition', box.crabCondition))
                      : needsRestock ? 'Chờ thả bù' : box.status === 'Maintenance' ? 'Bảo trì' : 'Trống'
                    return (
                      <button
                        key={box.slotId}
                        type="button"
                        className={`${boxClass(box, needsRestock, needsPhoto || pendingVerify)}${found?.box.slotId === box.slotId ? ' is-on' : ''}`}
                        style={phaseStyle}
                        title={[boxPlace(box), box.crabCode ?? (needsRestock ? `Cua ${deadCrab} đã chết` : 'Trống'), pendingVerify ? 'Chờ QC duyệt từ xa' : '', needsPhoto ? 'Chờ quét ảnh xác nhận' : ''].filter(Boolean).join(' · ')}
                        disabled={!box.crabCode && !needsRestock && (!canBox || box.status === 'Maintenance')}
                        onClick={() => openBox(box)}
                      >
                        {slotCode}
                        <small>{smallText}</small>
                      </button>
                    )
                  })}
                </div>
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
