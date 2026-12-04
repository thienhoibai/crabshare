import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { ArrowRightLeft, ExternalLink, MapPin, NotebookPen, Pencil, RotateCcw, Sprout, Trash2, Wrench, X } from 'lucide-react'
import type {
  BatchResponse, BoxRequest, CaptureRequestResponse, CrabEventRequest, CrabUnitResponse, MoveRequest, PagedResultOfOperatorEvidenceItem,
} from '../../../shared/api/api.gen'
import {
  AuthImage, Field, Input, NumberInput, OpBtn, OpKv, OpMore, OpNote, OpPanel, OpPhoto, QueryView, RadioCards, Select, StatusBadge,
  formatDateTime, http, label, useGet, useSend,
} from '../../../shared/ui/console'
import {
  LocalError, RECORDABLE_EVENTS, actionError, crabEventLabel, useAction, usePhotoUpload, type RecordableEvent,
} from '../opA'
import { CaptureDialog } from '../OperatorEvidence'
import CrabDetailModal from '../batch/tabs/CrabDetailModal'
import { BOX_STYLES, PHASE_STYLES } from './boxPalette'
import type { BoxVisualState } from './boxVisualState'
import type { BoxLayoutItem, BulkBoxItemPatch } from './boxTypes'
import { findDuplicateSlotCode, isValidSlotCode } from './numberingEngine'

interface Props {
  box: BoxLayoutItem
  arranging: boolean
  visual?: BoxVisualState
  feedKg?: number | null
  continueStockBatch?: string
  captureRequest?: CaptureRequestResponse
  allFarmSlots: readonly BoxLayoutItem[]
  batches: readonly BatchResponse[]
  selectedBatchCode: string
  isMutatingBoxes: boolean
  onApplyBulk: (label: string, updates: BulkBoxItemPatch[], confirmOccupiedRename?: boolean) => Promise<boolean>
  onRemoveSlots?: (slotIds: number[]) => Promise<boolean>
  onAssignPosition?: (slotId: number, rowCode: string, rackNo: number, tierNo: number, columnNo: number) => Promise<boolean>
  onStockedAdvance: (currentSlotId: number, batchCode: string) => void
  onClose: () => void
}

export default function BoxDetailPanel({
  box, arranging, visual, feedKg, continueStockBatch, captureRequest,
  allFarmSlots,
  batches,
  selectedBatchCode,
  isMutatingBoxes,
  onApplyBulk,
  onRemoveSlots,
  onAssignPosition,
  onStockedAdvance,
  onClose,
}: Props) {
  const phaseStyle = visual ? BOX_STYLES[visual.status] : PHASE_STYLES[box.phase]
  const historyCode = box.crabCode ?? box.deadCrabCode
  const history = useGet<CrabUnitResponse>(historyCode ? '/api/crab-units/' + encodeURIComponent(historyCode) : null)
  const [capturing, setCapturing] = useState<CaptureRequestResponse | null>(null)
  const [showHistory, setShowHistory] = useState(false)
  const events = [...(history.data?.events ?? [])].sort((a, b) => b.occurredAt.localeCompare(a.occurredAt))
  const molt = events.find((event) => event.eventType === 'Molted')
  const boxEvents = events.filter((event) => event.slotCode === box.slotCode)
  const [stockOpen, setStockOpen] = useState(arranging || !!continueStockBatch || !!box.deadCrabCode)
  const eligibleBatches = useMemo(
    () => batches.filter((b) => b.hasHolding && (b.status === 'Sourcing' || b.status === 'InProduction')),
    [batches],
  )
  const defaultBatch = useMemo(() => {
    if (continueStockBatch && eligibleBatches.some((b) => b.batchCode === continueStockBatch)) return continueStockBatch
    if (selectedBatchCode && eligibleBatches.some((b) => b.batchCode === selectedBatchCode)) return selectedBatchCode
    if (box.batchCode && eligibleBatches.some((b) => b.batchCode === box.batchCode)) return box.batchCode
    return eligibleBatches[0]?.batchCode ?? ''
  }, [continueStockBatch, selectedBatchCode, box.batchCode, eligibleBatches])

  const [stockBatchCode, setStockBatchCode] = useState(defaultBatch)
  useEffect(() => {
    if (!stockBatchCode || !eligibleBatches.some((b) => b.batchCode === stockBatchCode)) {
      setStockBatchCode(defaultBatch)
    }
  }, [defaultBatch, eligibleBatches, stockBatchCode])

  // Sửa số hộp trực tiếp trong panel
  const [renaming, setRenaming] = useState(box.slotCode === null)
  const [newCode, setNewCode] = useState(box.slotCode ?? '')
  const [renameError, setRenameError] = useState<string | null>(null)
  useEffect(() => {
    setRenaming(box.slotCode === null)
    setNewCode(box.slotCode ?? '')
    setRenameError(null)
  }, [box.slotId, box.slotCode])

  // Form thả cua & thả liên tục
  const [continuousMode, setContinuousMode] = useState(true)
  const [crabInput, setCrabInput] = useState('')
  const [restockMode, setRestockMode] = useState<'stock' | 'restock'>(box.deadCrabCode ? 'restock' : 'stock')
  const [stockPhoto, setStockPhoto] = useState<File | null>(null)
  const crabInputRef = useRef<HTMLInputElement>(null)
  const upload = usePhotoUpload()

  useEffect(() => {
    setRestockMode(box.deadCrabCode ? 'restock' : 'stock')
    setCrabInput('')
    setStockPhoto(null)
    if (stockOpen && box.status === 'Available' && box.slotCode && continuousMode) {
      setTimeout(() => crabInputRef.current?.focus(), 0)
    }
  }, [box.slotId, box.deadCrabCode, box.status, box.slotCode, continuousMode, stockOpen])

  const canQueryCrabs = stockOpen && box.status === 'Available' && box.slotCode !== null && !!stockBatchCode
  const batchCrabs = useGet<CrabUnitResponse[]>(
    canQueryCrabs ? `/api/batches/${encodeURIComponent(stockBatchCode)}/crab-units` : null,
    undefined,
    { retry: false },
  )
  const waitingCrabs = useMemo(
    () => (batchCrabs.data ?? []).filter((c) => c.inventoryStatus === 'Received'),
    [batchCrabs.data],
  )
  const matchedCrab = useMemo(() => {
    const code = crabInput.trim().toUpperCase()
    if (!code) return null
    return waitingCrabs.find((c) => c.crabCode.toUpperCase() === code) ?? null
  }, [crabInput, waitingCrabs])

  const assign = useAction(async (payload: { slotCode: string; crabCode: string; batchCode: string; replaces: string | null }) => {
    let evidenceId: number | null = null
    if (stockPhoto) {
      evidenceId = await upload({ batchCode: payload.batchCode, slotCode: payload.slotCode, image: stockPhoto, boxing: true })
    }
    const body: BoxRequest = {
      crabCode: payload.crabCode,
      slotCode: payload.slotCode,
      evidenceId,
      replacesCrabCode: payload.replaces,
    }
    return (await http.post<CrabUnitResponse>(`/api/batches/${encodeURIComponent(payload.batchCode)}/box-assignments`, body)).data
  }, {
    success: `Đã thả cua vào hộp ${box.slotCode ?? ''}.`,
    onSuccess: (crab) => {
      setCrabInput('')
      setStockPhoto(null)
      if (continuousMode) {
        onStockedAdvance(box.slotId, crab.batchCode)
      }
    },
  })

  // Thao tác cho hộp đang có cua
  const [crabAction, setCrabAction] = useState<'none' | 'event' | 'move'>('none')
  const [showCrabModal, setShowCrabModal] = useState(false)
  const [eventType, setEventType] = useState<RecordableEvent>('Inspected')
  const [eventNote, setEventNote] = useState('')
  const [eventPhoto, setEventPhoto] = useState<File | null>(null)
  const [moveTarget, setMoveTarget] = useState('')
  const [moveReason, setMoveReason] = useState('')

  useEffect(() => {
    setCrabAction('none')
    setEventNote('')
    setEventPhoto(null)
    setMoveTarget('')
    setMoveReason('')
  }, [box.slotId])

  const recordEvent = useAction(async () => {
    if (!box.crabCode || !box.batchCode || !box.slotCode) throw new LocalError('Thiếu thông tin cua hoặc hộp.')
    let evidenceId: number | null = null
    if (eventType === 'Died') {
      evidenceId = await upload({ batchCode: box.batchCode, slotCode: box.slotCode, image: eventPhoto })
    }
    const body: CrabEventRequest = { eventType, evidenceId, note: eventNote.trim() || null }
    return (await http.post<CrabUnitResponse>(`/api/crab-units/${encodeURIComponent(box.crabCode)}/events`, body)).data
  }, {
    success: 'Đã ghi sự kiện cho cua.',
    onSuccess: () => {
      setCrabAction('none')
      setEventNote('')
      setEventPhoto(null)
    },
  })

  const moveCrab = useSend<CrabUnitResponse, MoveRequest>(
    'post',
    box.crabCode ? `/api/crab-units/${encodeURIComponent(box.crabCode)}/move` : '',
    {
      success: 'Đã chuyển cua sang hộp mới.',
      onSuccess: () => {
        setCrabAction('none')
        setMoveTarget('')
        setMoveReason('')
      },
      quietError: true,
    },
  )

  const emptyBoxesForMove = useMemo(
    () => allFarmSlots.filter((s) => s.slotId !== box.slotId && s.status === 'Available' && s.slotCode !== null && (!s.batchCode || s.batchCode === box.batchCode)),
    [allFarmSlots, box.slotId, box.batchCode],
  )

  const saveCode = async (e: FormEvent) => {
    e.preventDefault()
    const trimmed = newCode.trim()
    if (!trimmed) {
      setRenameError('Nhập số hộp muốn gán.')
      return
    }
    if (!isValidSlotCode(trimmed)) {
      setRenameError('Chỉ dùng chữ, số, khoảng trắng hoặc dấu gạch (- _).')
      return
    }
    const dup = findDuplicateSlotCode(box.slotId, trimmed, allFarmSlots)
    if (dup) {
      setRenameError(`Trùng số hộp ${trimmed} trong trại.`)
      return
    }
    if (box.status === 'Occupied' && trimmed !== box.slotCode && !window.confirm(`Hộp ${box.slotCode} đang có cua. Xác nhận đổi số?`)) {
      return
    }
    const ok = await onApplyBulk(
      `Gán số hộp ${trimmed}`,
      [{ slotId: box.slotId, updateSlotCode: true, slotCode: trimmed }],
      box.status === 'Occupied',
    )
    if (ok) {
      setRenaming(false)
      setRenameError(null)
    }
  }

  const submitStock = (e?: FormEvent) => {
    e?.preventDefault()
    if (!box.slotCode || !stockBatchCode) return
    const code = (crabInput.trim() || waitingCrabs[0]?.crabCode || '').toUpperCase()
    if (!code) return
    assign.reset()
    assign.mutate({
      slotCode: box.slotCode,
      crabCode: code,
      batchCode: stockBatchCode,
      replaces: restockMode === 'restock' && box.deadCrabCode ? box.deadCrabCode : null,
    })
  }

  const isUnpositioned = !box.rowCode || !box.rackNo || !box.tierNo || !box.columnNo
  const existingRacks = useMemo(() => {
    const map = new Map<string, { rowCode: string; rackNo: number; label: string; maxTier: number; maxCol: number }>()
    for (const s of allFarmSlots) {
      if (!s.rowCode || !s.rackNo) continue
      const key = `${s.rowCode}|${s.rackNo}`
      const cur = map.get(key) ?? {
        rowCode: s.rowCode,
        rackNo: s.rackNo,
        label: s.rackName?.trim() || `Kệ ${s.rackNo}`,
        maxTier: 1,
        maxCol: 1,
      }
      if (s.tierNo) cur.maxTier = Math.max(cur.maxTier, s.tierNo)
      if (s.columnNo) cur.maxCol = Math.max(cur.maxCol, s.columnNo)
      map.set(key, cur)
    }
    return [...map.values()].sort((a, b) => a.rowCode.localeCompare(b.rowCode) || a.rackNo - b.rackNo)
  }, [allFarmSlots])

  const [assignOpen, setAssignOpen] = useState(false)
  const [targetRackKey, setTargetRackKey] = useState(() => (existingRacks[0] ? `${existingRacks[0].rowCode}|${existingRacks[0].rackNo}` : 'A|1'))
  const [targetTier, setTargetTier] = useState<number | null>(1)
  const [targetCol, setTargetCol] = useState<number | null>(1)

  useEffect(() => {
    setAssignOpen(false)
    const first = existingRacks[0]
    const rk = first ? `${first.rowCode}|${first.rackNo}` : 'A|1'
    setTargetRackKey(rk)
    setTargetTier(1)
    setTargetCol(first ? first.maxCol + 1 : 1)
  }, [box.slotId, existingRacks])

  const submitAssignPosition = async (e: FormEvent) => {
    e.preventDefault()
    if (!onAssignPosition || !targetTier || !targetCol) return
    const [rowCode, rackStr] = targetRackKey.split('|')
    const rackNo = Number(rackStr) || 1
    const ok = await onAssignPosition(box.slotId, rowCode || 'A', rackNo, targetTier, targetCol)
    if (ok) setAssignOpen(false)
  }

  const distinctRowCount = useMemo(
    () => new Set(allFarmSlots.map((s) => s.rowCode).filter((r): r is string => Boolean(r))).size,
    [allFarmSlots],
  )
  const placeText = !isUnpositioned
    ? `${distinctRowCount > 1 ? `Dãy ${box.rowCode} · ` : ''}${box.rackName?.trim() || `Kệ ${box.rackNo}`} · Tầng ${box.tierNo} · Cột ${box.columnNo}`
    : 'Chưa gán vị trí trên kệ'

  return (
    <aside role="region" aria-label={box.slotCode ? `Chi tiết hộp ${box.slotCode}` : 'Chi tiết ô kệ'}>
    <OpPanel className="op-stack">
      <div className="op-inline" style={{ justifyContent: 'space-between', alignItems: 'flex-start' }}>
        <div>
          <h2 className="rd-h3" style={{ margin: 0 }}>
            {box.slotCode ? `Hộp ${box.slotCode}` : 'Chưa gán số hộp'}
          </h2>
          <small className="op-box-sub">{placeText}</small>
        </div>
        <div className="op-inline" style={{ gap: 6 }}>
          <span
            className="op-badge"
            style={{ backgroundColor: phaseStyle.bg, borderColor: phaseStyle.border, color: phaseStyle.ink }}
          >
            <span aria-hidden="true">{phaseStyle.symbol}</span> {phaseStyle.label}
          </span>
          <button type="button" className="rd-iconbtn" onClick={onClose} aria-label="Đóng bảng chi tiết">
            <X size={16} />
          </button>
        </div>
      </div>

      {!!visual?.reasons.length && <ul className="box-detail-reasons">
        {visual.reasons.map((reason, index) => <li key={reason.label + index}>
          <OpNote tone={reason.status === 'critical' ? 'danger' : 'warn'}>
            {reason.label}{reason.href && <> · <a className="op-link" href={reason.href}>Xử lý</a></>}
          </OpNote>
        </li>)}
      </ul>}
      <BoxPhotos key={box.latestEvidence?.id ?? 0} box={box} stale={visual?.flags.stale}
        onCapture={captureRequest ? () => setCapturing(captureRequest) : undefined} />
      {capturing && <CaptureDialog request={capturing} onClose={() => setCapturing(null)} />}

      {/* Hộp lẻ chưa gán kệ: nút hành động nổi bật để xếp vào kệ */}
      {isUnpositioned && onAssignPosition && (
        <div className="op-unpos-callout">
          <div className="op-inline" style={{ justifyContent: 'space-between', gap: 8 }}>
            <span>Hộp này chưa xếp vào kệ nào.</span>
            {!assignOpen && (
              <OpBtn type="button" sm onClick={() => setAssignOpen(true)}>
                <MapPin size={14} /> Gán vào kệ
              </OpBtn>
            )}
          </div>
          {assignOpen && (
            <form className="op-stack" onSubmit={(e) => void submitAssignPosition(e)}>
              <Field label="Chọn kệ">
                <Select value={targetRackKey} onChange={(e) => setTargetRackKey(e.target.value)}>
                  {existingRacks.length > 0 ? existingRacks.map((r) => (
                    <option key={`${r.rowCode}|${r.rackNo}`} value={`${r.rowCode}|${r.rackNo}`}>
                      {r.label} ({r.maxCol} ngang × {r.maxTier} tầng)
                    </option>
                  )) : <option value="A|1">Kệ 1</option>}
                </Select>
              </Field>
              <div className="op-form__row">
                <Field label="Tầng" required>
                  <NumberInput value={targetTier} max={100} onChange={setTargetTier} />
                </Field>
                <Field label="Cột" required>
                  <NumberInput value={targetCol} max={100} onChange={setTargetCol} />
                </Field>
              </div>
              <div className="op-inline" style={{ gap: 6 }}>
                <OpBtn type="submit" sm disabled={isMutatingBoxes || !targetTier || !targetCol}>Lưu vị trí</OpBtn>
                <OpBtn type="button" sm variant="ghost" onClick={() => setAssignOpen(false)}>Huỷ</OpBtn>
              </div>
            </form>
          )}
        </div>
      )}

      {/* Đổi số / gán số hộp */}
      {(arranging || !box.slotCode) && (renaming ? (
        <form className="op-stack" onSubmit={saveCode}>
          <Field label={box.slotCode ? 'Đổi số hộp' : 'Đặt số hộp'} required error={renameError ?? undefined}>
            <div className="op-inline" style={{ gap: 6 }}>
              <Input
                value={newCode}
                maxLength={30}
                onChange={(e) => { setNewCode(e.target.value); setRenameError(null) }}
                placeholder="VD: 15 hoặc 0015"
                autoFocus={box.slotCode === null}
              />
              <OpBtn type="submit" sm disabled={isMutatingBoxes}>Lưu</OpBtn>
              {box.slotCode && (
                <OpBtn type="button" sm variant="ghost" onClick={() => { setRenaming(false); setNewCode(box.slotCode ?? '') }}>
                  Huỷ
                </OpBtn>
              )}
            </div>
          </Field>
        </form>
      ) : (
        <div className="op-inline" style={{ gap: 6, flexWrap: 'wrap' }}>
          <OpBtn type="button" sm variant="ghost" onClick={() => setRenaming(true)}>
            <Pencil size={14} /> Sửa số hộp
          </OpBtn>
          {box.status !== 'Occupied' && (
            <OpBtn
              type="button"
              sm
              variant="ghost"
              disabled={isMutatingBoxes}
              onClick={() => void onApplyBulk(
                box.status === 'Maintenance' ? `Dùng lại hộp ${box.slotCode}` : `Bảo trì hộp ${box.slotCode}`,
                [{ slotId: box.slotId, updateSlotCode: false, status: box.status === 'Maintenance' ? 'Available' : 'Maintenance' }],
              )}
            >
              {box.status === 'Maintenance' ? <><RotateCcw size={14} /> Dùng lại hộp</> : <><Wrench size={14} /> Đặt bảo trì</>}
            </OpBtn>
          )}
          {box.status !== 'Occupied' && onRemoveSlots && (
            <OpBtn
              type="button"
              sm
              variant="ghost"
              disabled={isMutatingBoxes}
              onClick={() => void onRemoveSlots([box.slotId])}
            >
              <Trash2 size={14} /> Xoá hộp
            </OpBtn>
          )}
        </div>
      ))}

      <OpKv items={[
        {
          label: 'Lô',
          value: box.batchCode
            ? <a className="op-link" href={`/operator/batches/${encodeURIComponent(box.batchCode)}/luu-nuoi`}>{box.batchCode}</a>
            : null,
        },
        { label: 'Mã cua', value: box.crabCode ? <span className="op-mono">{box.crabCode}</span> : null },
        { label: 'Cân lúc nhận', value: box.crabWeightG !== null ? `${box.crabWeightG} g` : null },
        { label: 'Thả vào hộp', value: box.assignedAt ? formatDateTime(box.assignedAt) : null },
        { label: 'Tình trạng cua', value: box.crabCondition ? <StatusBadge kind="crabCondition" value={box.crabCondition} /> : null },
        { label: 'Số ngày nuôi', value: box.assignedAt ? Math.max(0, Math.floor((Date.now() - Date.parse(box.assignedAt)) / 86_400_000)) + ' ngày' : null },
        { label: 'Lột vỏ gần nhất', value: molt ? formatDateTime(molt.occurredAt) : null },
        { label: 'Thức ăn hôm nay (cả lô)', value: feedKg != null ? feedKg + ' kg' : null },
      ]} />

      {historyCode && <section className="box-history">
        <h3>Lịch sử hộp</h3>
        <QueryView query={history}>{() => <>
          {boxEvents.length ? <ol>{boxEvents.slice(0, showHistory ? undefined : 4).map((event, index) =>
            <li key={event.occurredAt + index}>
              <b>{crabEventLabel(event.eventType)}</b><small>{formatDateTime(event.occurredAt)}</small>
              {event.reason && <span>{event.reason}</span>}
            </li>)}</ol> : <p>Chưa có sự kiện.</p>}
          {boxEvents.length > 4 && <button type="button" className="op-link" onClick={() => setShowHistory(!showHistory)}>{showHistory ? 'Thu gọn' : 'Xem thêm'}</button>}
        </>}</QueryView>
      </section>}

      {box.status === 'Available' && box.slotCode !== null && !stockOpen &&
        <OpBtn type="button" full onClick={() => setStockOpen(true)}><Sprout size={16} /> Thả cua vào hộp</OpBtn>}

      {/* Hộp trống đã có số: Form Thả cua + Chế độ thả liên tục */}
      {box.status === 'Available' && box.slotCode !== null && stockOpen && (
        <div className="op-form__group">
          <div className="op-inline" style={{ justifyContent: 'space-between' }}>
            <strong style={{ fontSize: 14, display: 'inline-flex', alignItems: 'center', gap: 6 }}>
              <Sprout size={16} /> {box.deadCrabCode ? 'Thả bù / Thả cua' : 'Thả cua vào hộp'}
            </strong>
            <label
              className="op-check"
              style={{ fontSize: 12 }}
              title="Tự chuyển sang ô trống kế tiếp sau mỗi lần thả cua thành công"
            >
              <input type="checkbox" checked={continuousMode} onChange={(e) => setContinuousMode(e.target.checked)} />
              <span>Thả liên tục</span>
            </label>
          </div>
          {continuousMode && (
            <small className="op-box-sub">
              Gõ mã cua rồi nhấn <b>Enter</b>, hệ thống tự nhảy sang ô trống kế tiếp.
            </small>
          )}

          {eligibleBatches.length === 0 ? (
            <p className="rd-muted" style={{ fontSize: 13 }}>
              Chưa có Lô có lưu nuôi đang nhận cua hoặc đang nuôi.
            </p>
          ) : (
            <form className="op-form" onSubmit={submitStock}>
              {eligibleBatches.length > 1 && (
                <Field label="Lô thả cua">
                  <Select value={stockBatchCode} onChange={(e) => setStockBatchCode(e.target.value)}>
                    {eligibleBatches.map((b) => (
                      <option key={b.batchCode} value={b.batchCode}>{b.batchCode} · {b.title}</option>
                    ))}
                  </Select>
                </Field>
              )}

              {box.deadCrabCode && (
                <RadioCards<'stock' | 'restock'>
                  value={restockMode}
                  onChange={setRestockMode}
                  options={[
                    { value: 'restock', label: 'Thả bù', hint: `Thay cua chết ${box.deadCrabCode}` },
                    { value: 'stock', label: 'Thả mới' },
                  ]}
                />
              )}

              {batchCrabs.isSuccess && waitingCrabs.length === 0 ? (
                <OpNote>Không còn con cua nào ở trạng thái chờ xếp hộp trong Lô {stockBatchCode}.</OpNote>
              ) : (
                <>
                  <Field
                    label="Mã cua"
                    required
                    hint={
                      matchedCrab
                        ? `${matchedCrab.receivedWeightG} g · ${label('sex', matchedCrab.sex)} · ${matchedCrab.species}`
                        : waitingCrabs.length > 0
                          ? `Còn ${waitingCrabs.length} con chờ xếp hộp (Enter để thả nhanh)`
                          : undefined
                    }
                  >
                    <input
                      ref={crabInputRef}
                      className="op-input"
                      list={`crab-wait-${box.slotId}`}
                      value={crabInput}
                      onChange={(e) => setCrabInput(e.target.value)}
                      placeholder={waitingCrabs[0] ? `VD: ${waitingCrabs[0].crabCode}` : 'Nhập mã cua'}
                    />
                    <datalist id={`crab-wait-${box.slotId}`}>
                      {waitingCrabs.map((c) => (
                        <option key={c.crabCode} value={c.crabCode}>
                          {c.crabCode} · {c.receivedWeightG} g · {label('sex', c.sex)}
                        </option>
                      ))}
                    </datalist>
                  </Field>

                  {waitingCrabs.length > 0 && (
                    <Field label="Chọn nhanh từ danh sách chờ">
                      <Select
                        value={matchedCrab?.crabCode ?? ''}
                        onChange={(e) => setCrabInput(e.target.value)}
                      >
                        <option value="">-- Chọn cua ({waitingCrabs.length} con) --</option>
                        {waitingCrabs.map((c) => (
                          <option key={c.crabCode} value={c.crabCode}>
                            {c.crabCode} · {c.receivedWeightG} g · {label('sex', c.sex)}
                          </option>
                        ))}
                      </Select>
                    </Field>
                  )}

                  <OpMore label="Đính kèm ảnh hộp (tuỳ chọn)">
                    <OpPhoto value={stockPhoto} onChange={setStockPhoto} label={`Ảnh hộp ${box.slotCode}`} />
                  </OpMore>

                  {assign.isError && (
                    <OpNote tone="danger">
                      {actionError(assign.error)}{' '}
                      <button type="button" className="op-link" onClick={() => submitStock()}>Thử lại</button>
                    </OpNote>
                  )}

                  <OpBtn
                    type="submit"
                    full
                    disabled={assign.isPending || (!crabInput.trim() && waitingCrabs.length === 0)}
                  >
                    {assign.isPending ? 'Đang thả cua…' : 'Thả cua vào hộp'}
                  </OpBtn>
                </>
              )}
            </form>
          )}
        </div>
      )}

      {/* Hộp đang nuôi cua */}
      {box.crabCode && box.batchCode && (
        <div className="op-form__group">
          <div className="op-inline" style={{ gap: 6, flexWrap: 'wrap' }}>
            <OpBtn type="button" sm variant={crabAction === 'event' ? 'primary' : 'ghost'} onClick={() => setCrabAction(crabAction === 'event' ? 'none' : 'event')}>
              <NotebookPen size={14} /> Ghi sự kiện
            </OpBtn>
            <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/operator/batches/${encodeURIComponent(box.batchCode)}/thu-hoach`}>
              <ExternalLink size={14} /> Thu hoạch / đo
            </a>
            <OpBtn type="button" sm variant="ghost" onClick={() => setShowCrabModal(true)}>
              Lịch sử cua
            </OpBtn>
          </div>

          {crabAction === 'event' && (
            <form className="op-form" onSubmit={(e) => { e.preventDefault(); recordEvent.mutate() }}>
              <RadioCards<RecordableEvent> value={eventType} onChange={setEventType} options={[...RECORDABLE_EVENTS]} />
              {eventType === 'Died' && <OpPhoto value={eventPhoto} onChange={setEventPhoto} label={`Chụp hộp ${box.slotCode ?? ''}`} />}
              <Field label="Ghi chú">
                <Input value={eventNote} maxLength={300} onChange={(e) => setEventNote(e.target.value)} />
              </Field>
              {recordEvent.isError && <OpNote tone="danger">{actionError(recordEvent.error)}</OpNote>}
              <OpBtn type="submit" sm variant={eventType === 'Died' ? 'danger' : 'primary'} disabled={recordEvent.isPending || (eventType === 'Died' && !eventPhoto)}>
                {recordEvent.isPending ? 'Đang lưu…' : eventType === 'Died' ? 'Báo cua chết' : 'Lưu sự kiện'}
              </OpBtn>
            </form>
          )}

          {crabAction === 'move' && (
            <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (moveTarget) moveCrab.mutate({ slotCode: moveTarget, reason: moveReason.trim() || null }) }}>
              <Field label="Chuyển sang hộp trống" required>
                <Select autoFocus value={moveTarget} onChange={(e) => setMoveTarget(e.target.value)}>
                  <option value="">-- Chọn hộp trống --</option>
                  {emptyBoxesForMove.map((s) => (
                    <option key={s.slotId} value={s.slotCode!}>
                      {s.slotCode}{s.rowCode ? ` · Dãy ${s.rowCode} Kệ ${s.rackNo} T${s.tierNo} C${s.columnNo}` : ''}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="Lý do">
                <Input value={moveReason} maxLength={300} onChange={(e) => setMoveReason(e.target.value)} placeholder="Hộp rò nước, cần bảo trì" />
              </Field>
              {moveCrab.isError && <OpNote tone="danger">{actionError(moveCrab.error)}</OpNote>}
              <OpBtn type="submit" sm disabled={!moveTarget || moveCrab.isPending}>
                {moveCrab.isPending ? 'Đang chuyển…' : 'Xác nhận chuyển hộp'}
              </OpBtn>
            </form>
          )}
        </div>
      )}

      <div className="box-panel-actions">
        <a className="rd-btn rd-btn--ghost" href="/operator/log"><NotebookPen size={16} /> Ghi nhật ký</a>
        {box.crabCode && <OpBtn type="button" variant="ghost" aria-expanded={crabAction === 'move'}
          onClick={() => setCrabAction(crabAction === 'move' ? 'none' : 'move')}><ArrowRightLeft size={16} /> Chuyển cua</OpBtn>}
        {box.status === 'Available' && box.slotCode && <OpBtn type="button" variant="ghost" disabled={isMutatingBoxes}
          onClick={() => {
            if (window.confirm('Đặt hộp này vào trạng thái bảo trì?')) void onApplyBulk('Đã báo hỏng hộp', [
              { slotId: box.slotId, updateSlotCode: false, status: 'Maintenance' },
            ])
          }}><Wrench size={16} /> Báo hỏng hộp</OpBtn>}
      </div>
      {showCrabModal && box.crabCode && (
        <CrabDetailModal
          crabCode={box.crabCode}
          boxes={[]}
          replaced={false}
          canRestock={false}
          onRestock={() => setShowCrabModal(false)}
          onClose={() => setShowCrabModal(false)}
        />
      )}
    </OpPanel>
    </aside>
  )
}

function BoxPhotos({ box, stale, onCapture }: { box: BoxLayoutItem; stale?: boolean; onCapture?: () => void }) {
  const latest = box.latestEvidence
  const previous = useGet<PagedResultOfOperatorEvidenceItem>(
    latest && box.slotCode ? '/api/operators/me/evidence?status=' : null,
    { q: box.slotCode, pageSize: 20 }, { retry: false },
  )
  const images = latest ? [latest, ...(previous.data?.items ?? []).filter((item) =>
    item.id !== latest.id && item.slotCode === box.slotCode && item.batchCode === box.batchCode &&
    (item.mediaType.toLowerCase() === 'photo' || item.mediaType.toLowerCase().startsWith('image'))).slice(0, 3)] : []
  const [index, setIndex] = useState(0)
  const dialog = useRef<HTMLDialogElement>(null)
  const src = (id: number) => '/api/operators/me/evidence/' + id + '/image'
  const photoTime = (timestamp: string) => {
    const days = Math.floor((Date.now() - Date.parse(timestamp)) / 86_400_000)
    return formatDateTime(timestamp) + (days > 0 ? ' · ' + days + ' ngày trước' : '')
  }
  const status = (value: string) => value === 'Accepted' ? 'Đã duyệt' :
    value === 'Rejected' ? 'Không đạt' : label('evidence', value)
  return <section className="box-photos">
    <h3>Ảnh cua gần nhất</h3>
    {latest ? <>
      <button className="box-photo-main" type="button" onClick={() => { setIndex(0); dialog.current?.showModal() }} aria-label="Mở ảnh cua gần nhất">
        <AuthImage zoom={false} path={src(latest.id)} alt={'Ảnh hộp ' + (box.slotCode ?? '')} />
        {stale && <span>Ảnh bằng chứng đã cũ</span>}
      </button>
      <p>{photoTime(latest.receivedAt)} <span className="op-badge" style={{
        background: (latest.reviewStatus === 'Accepted' ? BOX_STYLES.harvested : BOX_STYLES.warning).bg,
        color: (latest.reviewStatus === 'Accepted' ? BOX_STYLES.harvested : BOX_STYLES.warning).ink,
      }}>{status(latest.reviewStatus)}</span></p>
      {images.length > 1 && <div className="box-thumbnails">
        {images.slice(1).map((image, i) => <button key={image.id} type="button" aria-label={'Mở ảnh ngày ' + formatDateTime(image.receivedAt)}
          onClick={() => { setIndex(i + 1); dialog.current?.showModal() }}>
          <AuthImage zoom={false} path={src(image.id)} alt="" />
        </button>)}
      </div>}
      <dialog ref={dialog} className="box-photo-dialog" aria-label="Ảnh bằng chứng" onKeyDown={(event) => {
        if (event.key === 'ArrowLeft') setIndex((current) => (current - 1 + images.length) % images.length)
        if (event.key === 'ArrowRight') setIndex((current) => (current + 1) % images.length)
      }}>
        <button type="button" className="rd-iconbtn" aria-label="Đóng ảnh" onClick={() => dialog.current?.close()}><X size={20} /></button>
        {images[index] && <><AuthImage zoom={false} path={src(images[index].id)} alt={'Ảnh hộp ' + (box.slotCode ?? '')} />
          <p>{formatDateTime(images[index].receivedAt)} · {status(images[index].reviewStatus)}</p></>}
        {images.length > 1 && <div className="box-controls">
          <button type="button" onClick={() => setIndex((index - 1 + images.length) % images.length)}>Ảnh trước</button>
          <button type="button" onClick={() => setIndex((index + 1) % images.length)}>Ảnh tiếp</button>
        </div>}
      </dialog>
    </> : <div className="box-photo-empty"><p>Hộp chưa có ảnh bằng chứng.</p>{!onCapture && <a className="rd-btn rd-btn--ghost" href="/operator/evidence">Xem yêu cầu chụp ảnh</a>}</div>}
    {onCapture && <OpBtn type="button" variant="ghost" onClick={onCapture}>Chụp ảnh</OpBtn>}
  </section>
}
