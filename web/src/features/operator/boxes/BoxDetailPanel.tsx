import { useEffect, useMemo, useRef, useState, type FormEvent } from 'react'
import { ArrowRightLeft, ExternalLink, MapPin, NotebookPen, Pencil, RotateCcw, Sprout, Trash2, Wrench, X } from '../../../shared/ui/icons'
import type {
  BatchResponse, BoxRequest, CrabEventRequest, CrabUnitResponse, MoveRequest,
} from '../../../shared/api/api.gen'
import {
  AuthImage, Field, Input, NumberInput, OpBadge, OpBtn, OpConfirm, OpKv, OpMore, OpNote, OpPanel, OpPhoto, RadioCards, Select, StatusBadge,
  formatDateTime, http, label, useGet, useSend,
} from '../../../shared/ui/console'
import {
  LocalError, RECORDABLE_EVENTS, actionError, pendingCheckLabel, recordedText, useAction, usePhotoUpload, type RecordableEvent,
} from '../opA'
import CrabDetailModal from '../batch/tabs/CrabDetailModal'
import { acceptsBoxPhoto } from '../BoxPhotoForm'
import { PHASE_STYLES } from './boxPalette'
import type { BoxLayoutItem, BulkBoxItemPatch } from './boxTypes'
import { findDuplicateSlotCode, isValidSlotCode } from './numberingEngine'
import { LotName } from '../../../shared/lots/lots'
import { matchCode, shortCode } from '../../../shared/lib/shortCode'

interface Props {
  box: BoxLayoutItem
  allFarmSlots: readonly BoxLayoutItem[]
  batches: readonly BatchResponse[]
  selectedBatchCode: string
  isMutatingBoxes: boolean
  onApplyBulk: (label: string, updates: BulkBoxItemPatch[], confirmOccupiedRename?: boolean) => Promise<boolean>
  onRemoveSlots?: (slotIds: number[]) => Promise<boolean>
  onAssignPosition?: (slotId: number, rowCode: string, rackNo: number, tierNo: number, columnNo: number) => Promise<boolean>
  onStockedAdvance: (currentSlotId: number) => void
  onClose: () => void
}

export default function BoxDetailPanel({
  box,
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
  const phaseStyle = PHASE_STYLES[box.phase]
  const PhaseIcon = phaseStyle.icon
  const eligibleBatches = useMemo(
    () => batches.filter((b) => b.hasHolding && (b.status === 'Sourcing' || b.status === 'InProduction')),
    [batches],
  )
  const defaultBatch = useMemo(() => {
    if (selectedBatchCode && eligibleBatches.some((b) => b.batchCode === selectedBatchCode)) return selectedBatchCode
    if (box.batchCode && eligibleBatches.some((b) => b.batchCode === box.batchCode)) return box.batchCode
    return eligibleBatches[0]?.batchCode ?? ''
  }, [selectedBatchCode, box.batchCode, eligibleBatches])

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
  const [pendingOccupiedRename, setPendingOccupiedRename] = useState<string | null>(null)
  useEffect(() => {
    setRenaming(box.slotCode === null)
    setNewCode(box.slotCode ?? '')
    setRenameError(null)
    setPendingOccupiedRename(null)
  }, [box.slotId, box.slotCode])

  // Form thả cua & thả liên tục
  const [continuousMode, setContinuousMode] = useState(true)
  const [crabInput, setCrabInput] = useState('')
  const [restockMode, setRestockMode] = useState<'stock' | 'restock'>('stock')
  const [stockPhoto, setStockPhoto] = useState<File | null>(null)
  const crabInputRef = useRef<HTMLInputElement>(null)
  const upload = usePhotoUpload()

  useEffect(() => {
    setRestockMode('stock')
    setCrabInput('')
    setStockPhoto(null)
    if (box.status === 'Available' && box.slotCode && continuousMode) {
      setTimeout(() => crabInputRef.current?.focus(), 0)
    }
  }, [box.slotId, box.deadCrabCode, box.status, box.slotCode, continuousMode])

  const canQueryCrabs = box.status === 'Available' && box.slotCode !== null && !!stockBatchCode
  const batchCrabs = useGet<CrabUnitResponse[]>(
    canQueryCrabs ? `/api/batches/${encodeURIComponent(stockBatchCode)}/crab-units` : null,
    undefined,
    { retry: false },
  )
  const waitingCrabs = useMemo(
    () => (batchCrabs.data ?? []).filter((c) => c.inventoryStatus === 'Received'),
    [batchCrabs.data],
  )
  const matchedCrab = useMemo(() => matchCode(waitingCrabs, crabInput, (c) => c.crabCode), [crabInput, waitingCrabs])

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
    onSuccess: () => {
      setCrabInput('')
      setStockPhoto(null)
      if (continuousMode) {
        onStockedAdvance(box.slotId)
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
    success: (res) => recordedText(res, 'Đã ghi sự kiện cho cua.'),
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

  const performRename = async (trimmed: string) => {
    const ok = await onApplyBulk(
      `Gán số hộp ${trimmed}`,
      [{ slotId: box.slotId, updateSlotCode: true, slotCode: trimmed }],
      box.status === 'Occupied',
    )
    if (ok) {
      setRenaming(false)
      setRenameError(null)
      setPendingOccupiedRename(null)
    }
  }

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
    if (box.status === 'Occupied' && trimmed !== box.slotCode) {
      setPendingOccupiedRename(trimmed)
      return
    }
    await performRename(trimmed)
  }

  const submitStock = (e?: FormEvent) => {
    e?.preventDefault()
    if (!box.slotCode || !stockBatchCode) return
    const code = (matchedCrab?.crabCode ?? (crabInput.trim() || waitingCrabs[0]?.crabCode || '')).toUpperCase()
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
            {box.slotCode ? `Hộp ${box.slotCode}` : 'Ô chưa gán số'}
          </h2>
          <small className="op-box-sub">{placeText}</small>
        </div>
        <div className="op-inline" style={{ gap: 6 }}>
          <span
            className="op-badge"
            style={{ backgroundColor: phaseStyle.bg, borderColor: phaseStyle.border, color: phaseStyle.ink }}
          >
            <PhaseIcon size={13} aria-hidden="true" /> {phaseStyle.label}
          </span>
          <button type="button" className="rd-iconbtn" onClick={onClose} aria-label="Đóng bảng chi tiết">
            <X size={16} />
          </button>
        </div>
      </div>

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
      {renaming ? (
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
      )}

      <OpKv items={[
        { label: 'Trạng thái DB', value: <StatusBadge kind="box" value={box.status} /> },
        {
          label: 'Lô',
          value: box.batchCode
            ? <a className="op-link" href={`/operator/batches/${encodeURIComponent(box.batchCode)}/holding`}><LotName code={box.batchCode} /></a>
            : null,
        },
        { label: 'Mã cua', value: box.crabCode ? <span className="op-mono">{shortCode(box.crabCode)}</span> : null },
        { label: 'Cân lúc nhận', value: box.crabWeightG !== null ? `${box.crabWeightG} g` : null },
        { label: 'Thả vào hộp', value: box.assignedAt ? formatDateTime(box.assignedAt) : null },
        { label: 'Tình trạng cua', value: box.crabCondition ? <StatusBadge kind="crabCondition" value={box.crabCondition} /> : null },
        {
          label: 'Ảnh gần nhất',
          value: box.latestEvidence
            ? <>{formatDateTime(box.latestEvidence.receivedAt)} · {label('evidence', box.latestEvidence.reviewStatus)}</>
            : null,
        },
      ]} />

      {box.latestEvidence && (
        <div className="op-thumbs">
          <figure style={{ margin: 0 }}>
            <AuthImage path={`/api/operators/me/evidence/${box.latestEvidence.id}/image`} alt={`Ảnh hộp ${box.slotCode ?? ''}`} />
          </figure>
        </div>
      )}

      {/* Hộp trống đã có số: Form Thả cua + Chế độ thả liên tục */}
      {box.status === 'Available' && box.slotCode !== null && (
        <div className="op-form__group">
          <div className="op-inline" style={{ justifyContent: 'space-between' }}>
            <strong style={{ fontSize: 14, display: 'inline-flex', alignItems: 'center', gap: 6 }}>
              <Sprout size={16} /> Thả cua vào hộp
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
                      <option key={b.batchCode} value={b.batchCode}>{b.title}</option>
                    ))}
                  </Select>
                </Field>
              )}


              {batchCrabs.isSuccess && waitingCrabs.length === 0 ? (
                <OpNote>Không còn con cua nào ở trạng thái chờ xếp hộp trong <LotName code={stockBatchCode} />.</OpNote>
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
                      placeholder={waitingCrabs[0] ? `VD: ${shortCode(waitingCrabs[0].crabCode)}` : 'Nhập mã cua'}
                    />
                    <datalist id={`crab-wait-${box.slotId}`}>
                      {waitingCrabs.map((c) => (
                        <option key={c.crabCode} value={c.crabCode}>
                          {shortCode(c.crabCode)} · {c.receivedWeightG} g · {label('sex', c.sex)}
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
                            {shortCode(c.crabCode)} · {c.receivedWeightG} g · {label('sex', c.sex)}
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
          {box.pendingCheck && <OpBadge tone="warn">{pendingCheckLabel(box.pendingCheck)}</OpBadge>}
          <div className="op-inline" style={{ gap: 6, flexWrap: 'wrap' }}>
            {!box.pendingCheck && (
              <>
                <OpBtn type="button" sm variant={crabAction === 'event' ? 'primary' : 'ghost'} onClick={() => setCrabAction(crabAction === 'event' ? 'none' : 'event')}>
                  <NotebookPen size={14} /> Ghi sự kiện
                </OpBtn>
                <OpBtn type="button" sm variant={crabAction === 'move' ? 'primary' : 'ghost'} onClick={() => setCrabAction(crabAction === 'move' ? 'none' : 'move')}>
                  <ArrowRightLeft size={14} /> Chuyển hộp
                </OpBtn>
              </>
            )}
            <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/operator/batches/${encodeURIComponent(box.batchCode)}/harvest`}>
              <ExternalLink size={14} /> Thu hoạch / đo
            </a>
            <OpBtn type="button" sm variant="ghost" onClick={() => setShowCrabModal(true)}>
              Lịch sử cua
            </OpBtn>
          </div>

          {crabAction === 'event' && !box.pendingCheck && (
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

          {crabAction === 'move' && !box.pendingCheck && (
            <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (moveTarget) moveCrab.mutate({ slotCode: moveTarget, reason: moveReason.trim() || null }) }}>
              <Field label="Chuyển sang hộp trống" required>
                <Select value={moveTarget} onChange={(e) => setMoveTarget(e.target.value)}>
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

      {showCrabModal && box.crabCode && (
        <CrabDetailModal
          crabCode={box.crabCode}
          boxes={[]}
          replaced={false}
          canRestock={false}
          canAddPhoto={acceptsBoxPhoto(batches.find((b) => b.batchCode === box.batchCode)?.status)}
          onRestock={() => setShowCrabModal(false)}
          onClose={() => setShowCrabModal(false)}
        />
      )}
      {pendingOccupiedRename !== null && (
        <OpConfirm
          title="Xác nhận đổi số hộp"
          confirmLabel="Đổi số"
          pending={isMutatingBoxes}
          onClose={() => setPendingOccupiedRename(null)}
          onConfirm={() => void performRename(pendingOccupiedRename)}
        >
          <p>Hộp <b>{box.slotCode}</b> đang có cua. Xác nhận đổi số thành <b>{pendingOccupiedRename}</b>?</p>
        </OpConfirm>
      )}
    </OpPanel>
    </aside>
  )
}
