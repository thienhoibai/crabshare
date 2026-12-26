/* Chi tiết một con cua (GET /api/crab-units/{crabCode}, BR-102, BR-142): trạng thái, các nút thao tác, sự kiện tồn.
   Ảnh hộp hằng ngày do người nuôi tự nộp (POST /api/evidence, WF-03) để hộp không có camera vẫn đủ ảnh 7 ngày cho mốc giữa vụ.
   Ghi sự kiện (POST /api/crab-units/{crabCode}/events; chết phải kèm ảnh hộp, BR-127) và chuyển hộp (POST …/move, BR-128).
   Lô nguồn và các hộp đã ở nằm trong khối gấp. Mã cua là mã nội bộ trong sổ theo dõi, không in thành tem hay QR. */
import { useMemo, useState } from 'react'
import { ArrowRightLeft, AlertTriangle, Camera, NotebookPen, Undo2 } from '../../../../shared/ui/icons'
import type {
  BoxStateResponse, CrabEventRequest, CrabUnitResponse, CreateIntakeExceptionRequest, DeviceImageResponse, IntakeExceptionResponse, MoveRequest,
} from '../../../../shared/api/api.gen'
import {
  ErrorNote, FormErrors, AuthImage, Field, Input, OpBadge, OpBtn, OpKv, OpModal, OpMore, OpNote, OpPhoto, OpTable, QueryView, RadioCards, StatusBadge, TextArea, formatDate,
  formatDateTime, http, label, useGet, useSend,
} from '../../../../shared/ui/console'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import {
  RECORDABLE_EVENTS, boxReasonLabel, crabEventLabel, crabEventTone, eventSourceLabel, leaveReasonLabel, useAction,
  usePhotoUpload, type RecordableEvent,
} from '../../opA'
import BoxPhotoForm from '../../BoxPhotoForm'
import BoxGridPicker, { mergePickerSlots } from './BoxGridPicker'
import { shortCode } from '../../../../shared/lib/shortCode'

type DeviceImagePage = { items: DeviceImageResponse[]; page: number; pageSize: number; total: number }
const CLOSED = ['Dead', 'Destroyed', 'Shipped', 'Delivered', 'Sold', 'Lost']
/** Cua đã duyệt hạng mà chưa rời trại vẫn ở trong hộp (quyết định 4A). */
const AWAITING_DISPATCH = ['Graded', 'Allocated']
const evidenceImage = (id: number) => `/api/operators/me/evidence/${id}/image`

function EventForm({ crab, onBack }: { crab: CrabUnitResponse; onBack: () => void }) {
  const [eventType, setEventType] = useState<RecordableEvent>('Inspected')
  const [note, setNote] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const upload = usePhotoUpload()
  const needsPhoto = eventType === 'Died'
  const record = useAction(async () => {
    let evidenceId: number | null = null
    if (needsPhoto) {
      evidenceId = await upload({
        batchCode: crab.batchCode,
        slotCode: crab.currentSlotCode ?? null,
        image: photo,
        mortality: true,
        crabCode: crab.crabCode,
      })
    }
    const body: CrabEventRequest = { eventType, evidenceId, note: note.trim() || null }
    return (await http.post<CrabUnitResponse>(`/api/crab-units/${encodeURIComponent(crab.crabCode)}/events`, body)).data
  }, { success: 'Đã ghi sự kiện.', onSuccess: onBack })

  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); record.mutate() }}><FormErrors error={record.error}>
      <RadioCards<RecordableEvent> value={eventType} onChange={setEventType} options={RECORDABLE_EVENTS.map((o) => ({ ...o }))} />
      {needsPhoto && (
        <OpPhoto
          value={photo}
          onChange={setPhoto}
          label={crab.currentSlotCode ? `Chụp hộp ${crab.currentSlotCode}` : 'Chụp con cua chết (chưa xếp hộp)'}
        />
      )}
      <Field name="note" label="Ghi chú">
        <Input value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} />
      </Field>
      <ErrorNote error={record.error} />
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onBack}><Undo2 size={15} /> Quay lại</OpBtn>
        <OpBtn type="submit" variant={needsPhoto ? 'danger' : 'primary'} disabled={record.isPending || (needsPhoto && !photo)}>
          {record.isPending ? 'Đang gửi…' : needsPhoto ? 'Ghi cua chết' : 'Ghi sự kiện'}
        </OpBtn>
      </div>
    </FormErrors></form>
  )
}

function IntakeExceptionForm({ crab, onBack }: { crab: CrabUnitResponse; onBack: () => void }) {
  const deadWithEvidence = [...crab.events].reverse().find((e) => e.eventType === 'Died' && e.evidenceId)
  const [reason, setReason] = useState('')
  const [photo, setPhoto] = useState<File | null>(null)
  const upload = usePhotoUpload()

  const submit = useAction(async () => {
    const evidenceId = deadWithEvidence?.evidenceId ?? await upload({
      batchCode: crab.batchCode,
      slotCode: null,
      image: photo,
      mortality: true,
      crabCode: crab.crabCode,
    })
    const body: CreateIntakeExceptionRequest = { evidenceId, reason: reason.trim() }
    return (await http.post<IntakeExceptionResponse>(`/api/crab-units/${encodeURIComponent(crab.crabCode)}/intake-exceptions`, body)).data
  }, { success: 'Đã gửi hồ sơ ngoại lệ lên Admin xét duyệt.', onSuccess: onBack })

  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); submit.mutate() }}><FormErrors error={submit.error}>
      <OpNote tone="info">
        Hồ sơ dành cho cua chết sau kiểm đầu vào nhưng trước khi kịp thả vào hộp và chụp ảnh mở mốc 1. Sau khi Admin duyệt, con cua này được tính vào điều kiện hoàn thành kiểm đầu vào.
      </OpNote>
      {deadWithEvidence?.evidenceId ? (
        <OpNote tone="ok">Sẽ dùng ảnh minh chứng từ sự kiện Báo cua chết (#{deadWithEvidence.evidenceId}).</OpNote>
      ) : (
        <OpPhoto value={photo} onChange={setPhoto} label="Ảnh minh chứng con cua chết (bắt buộc)" />
      )}
      <Field name="reason" label="Lý do / mô tả sự cố" required hint="Từ 5 đến 500 ký tự">
        <TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} />
      </Field>
      <ErrorNote error={submit.error} />
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onBack}><Undo2 size={15} /> Quay lại</OpBtn>
        <OpBtn
          type="submit"
          variant="primary"
          disabled={submit.isPending || reason.trim().length < 5 || (!deadWithEvidence?.evidenceId && !photo)}
        >
          {submit.isPending ? 'Đang gửi…' : 'Gửi hồ sơ ngoại lệ'}
        </OpBtn>
      </div>
    </FormErrors></form>
  )
}

function MoveForm({ crab, boxes, onBack }: { crab: CrabUnitResponse; boxes: BoxStateResponse[]; onBack: () => void }) {
  const layout = useGet<BoxLayoutResponse>('/api/boxes/layout')
  const [slotCode, setSlotCode] = useState('')
  const [reason, setReason] = useState('')
  // Cua bị trả về không còn ở hộp nào: đây là lượt nhận lại, phải ghi lý do và không tự dùng lại hộp cũ.
  const rebox = !crab.currentSlotCode
  const move = useSend<CrabUnitResponse, MoveRequest>('post', `/api/crab-units/${encodeURIComponent(crab.crabCode)}/move`, { success: rebox ? 'Đã nhận lại cua vào hộp.' : 'Đã chuyển hộp.', onSuccess: onBack, quietError: true })
  const pickerSlots = useMemo(() => mergePickerSlots(boxes, layout.data?.items, crab.currentSlotCode), [boxes, layout.data?.items, crab.currentSlotCode])
  const ready = !!slotCode && (!rebox || !!reason.trim())
  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (ready) move.mutate({ slotCode, reason: reason.trim() || null }) }}><FormErrors error={move.error}>
      <Field name="slotCode" label={rebox ? 'Nhận lại vào hộp' : `Chuyển từ hộp ${crab.currentSlotCode} sang`} required>
        <BoxGridPicker value={slotCode} onChange={setSlotCode} slots={pickerSlots} loading={layout.isLoading} />
      </Field>
      <Field name="reason" label="Lý do" required={rebox}>
        <Input value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} placeholder={rebox ? 'Khách trả lại, đã kiểm còn sống' : 'Hộp rò nước, cần bảo trì'} />
      </Field>
      <ErrorNote error={move.error} />
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onBack}><Undo2 size={15} /> Quay lại</OpBtn>
        <OpBtn type="submit" disabled={!ready || move.isPending}>{move.isPending ? 'Đang gửi…' : rebox ? 'Nhận lại vào hộp' : 'Chuyển hộp'}</OpBtn>
      </div>
    </FormErrors></form>
  )
}

function StockingPhotoForm({ crab, onBack }: { crab: CrabUnitResponse; onBack: () => void }) {
  const [photo, setPhoto] = useState<File | null>(null)
  const upload = usePhotoUpload()
  const submit = useAction(async () => {
    const evidenceId = await upload({
      batchCode: crab.batchCode,
      slotCode: crab.currentSlotCode ?? null,
      image: photo,
      boxing: true,
      crabCode: crab.crabCode,
    })
    return (await http.post<CrabUnitResponse>(`/api/crab-units/${encodeURIComponent(crab.crabCode)}/stocking-photo`, { evidenceId })).data
  }, { success: 'Đã bổ sung ảnh thả cua.', onSuccess: onBack })

  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); submit.mutate() }}>
      <OpNote tone="info">Bổ sung ảnh thả cua trực tiếp cho con {shortCode(crab.crabCode)} tại hộp {crab.currentSlotCode ?? '—'}.</OpNote>
      <OpPhoto value={photo} onChange={setPhoto} label={`Ảnh hộp ${crab.currentSlotCode ?? ''}`} />
      <ErrorNote error={submit.error} />
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onBack}><Undo2 size={15} /> Quay lại</OpBtn>
        <OpBtn type="submit" disabled={submit.isPending || !photo}>
          {submit.isPending ? 'Đang lưu…' : 'Lưu ảnh thả cua'}
        </OpBtn>
      </div>
    </form>
  )
}

function DailyPhotoForm({ crab, slotCode, onBack }: { crab: CrabUnitResponse; slotCode: string; onBack: () => void }) {
  const current = crab.boxes.find((b) => !b.leftAt)
  const postGrading = AWAITING_DISPATCH.includes(crab.inventoryStatus)
  return (
    <div className="op-stack">
      <OpNote tone="info">
        {postGrading
          ? `Chụp con ${shortCode(crab.crabCode)} tại hộp ${slotCode} để tiếp tục giám sát trong thời gian chờ bán / chờ giao.`
          : `Chụp con ${shortCode(crab.crabCode)} tại hộp ${slotCode}. Mốc giải ngân giữa vụ cần mỗi hộp đang nuôi có ảnh hợp lệ trong 7 ngày gần nhất.`}
      </OpNote>
      <BoxPhotoForm batchCode={crab.batchCode} slotCode={slotCode} notBefore={current && { at: current.assignedAt, why: 'cua vào hộp' }} onClose={onBack} />
    </div>
  )
}

export default function CrabDetailModal({ crabCode, boxes, replaced, canRestock, canAddPhoto = false, onRestock, onClose }: {
  crabCode: string
  boxes: BoxStateResponse[]
  /** Con này đã chết và đã có con khác thả bù thay. */
  replaced: boolean
  canRestock: boolean
  /** Lô đang nuôi hoặc đang thu hoạch: nhận ảnh hộp hằng ngày. */
  canAddPhoto?: boolean
  onRestock: (deadCrabCode: string) => void
  onClose: () => void
}) {
  const crab = useGet<CrabUnitResponse>(`/api/crab-units/${encodeURIComponent(crabCode)}`)
  const batchCode = crab.data?.batchCode
  const slotCode = crab.data?.currentSlotCode
  const images = useGet<DeviceImagePage>(
    batchCode && slotCode ? `/api/batches/${encodeURIComponent(batchCode)}/device-images/paged` : null,
    slotCode ? { slotCode, page: 1, pageSize: 6 } : undefined,
    { retry: false, refetchInterval: 5_000, staleTime: 0 },
  )
  const shots = images.data?.items ?? []
  const totalShots = images.data?.total ?? shots.length
  const [mode, setMode] = useState<'view' | 'event' | 'move' | 'exception' | 'stocking-photo' | 'daily-photo'>('view')
  const title = mode === 'event' ? 'Ghi sự kiện'
    : mode === 'move' ? (slotCode ? 'Chuyển hộp' : 'Nhận lại vào hộp')
      : mode === 'exception' ? 'Hồ sơ chết trước khi có ảnh thả'
        : mode === 'stocking-photo' ? 'Bổ sung ảnh thả cua'
          : mode === 'daily-photo' ? 'Thêm ảnh hộp hôm nay'
          : `Con cua ${shortCode(crabCode)}`

  return (
    <OpModal title={title} sub={mode === 'view' ? undefined : crabCode} onClose={onClose} wide>
      <QueryView query={crab}>
        {(c) => mode === 'event' ? <EventForm crab={c} onBack={() => setMode('view')} />
          : mode === 'move' ? <MoveForm crab={c} boxes={boxes} onBack={() => setMode('view')} />
            : mode === 'exception' ? <IntakeExceptionForm crab={c} onBack={() => setMode('view')} />
              : mode === 'stocking-photo' ? <StockingPhotoForm crab={c} onBack={() => setMode('view')} />
              : mode === 'daily-photo' && c.currentSlotCode ? <DailyPhotoForm crab={c} slotCode={c.currentSlotCode} onBack={() => setMode('view')} /> : (
          <div className="op-stack">
            <span className="op-inline">
              <StatusBadge kind="crabInventory" value={c.inventoryStatus} />
              <StatusBadge kind="crabCondition" value={c.condition} />
              {c.currentSlotCode && <OpBadge tone="info">Hộp {c.currentSlotCode}</OpBadge>}
              <OpBadge>{label('sex', c.sex)} · {c.receivedWeightG} g lúc nhận</OpBadge>
              {c.replacesCrabCode && <OpBadge tone="gold">Thả bù thay {shortCode(c.replacesCrabCode)}</OpBadge>}
            </span>
            <div className="op-actions">
              {!CLOSED.includes(c.inventoryStatus) && <OpBtn sm onClick={() => setMode('event')}><NotebookPen size={14} /> Ghi sự kiện</OpBtn>}
              {canAddPhoto && (c.inventoryStatus === 'Holding' || AWAITING_DISPATCH.includes(c.inventoryStatus)) && c.currentSlotCode && (
                <OpBtn variant="outline" sm onClick={() => setMode('daily-photo')}><Camera size={14} /> Thêm ảnh hộp hôm nay</OpBtn>
              )}
              {(c.inventoryStatus === 'Holding' || AWAITING_DISPATCH.includes(c.inventoryStatus)) && (c.currentSlotCode || c.boxes.length > 0) && (
                <OpBtn variant="ghost" sm onClick={() => setMode('move')}><ArrowRightLeft size={14} /> {c.currentSlotCode ? 'Chuyển hộp' : 'Nhận lại vào hộp'}</OpBtn>
              )}
              {c.inventoryStatus === 'Holding' && c.currentSlotCode && c.boxes.some((b) => !b.leftAt && !b.evidenceId) && (
                <OpBtn variant="outline" sm onClick={() => setMode('stocking-photo')}>Bổ sung ảnh thả cua</OpBtn>
              )}
              {c.inventoryStatus === 'Dead' && !replaced && canRestock && c.boxes.length > 0 && <OpBtn sm onClick={() => onRestock(c.crabCode)}>Thả bù vào hộp này</OpBtn>}
              {c.inventoryStatus === 'Dead' && c.boxes.length === 0 && (
                <OpBtn variant="ghost" sm onClick={() => setMode('exception')}>
                  <AlertTriangle size={14} /> Gửi hồ sơ chết trước khi có ảnh thả
                </OpBtn>
              )}
            </div>

            <OpTable
              rows={[...c.events].reverse()}
              rowKey={(e, i) => `${e.eventType}-${e.occurredAt}-${i}`}
              empty="Chưa có sự kiện nào"
              columns={[
                { key: 'type', header: 'Sự kiện', cell: (e) => <OpBadge tone={crabEventTone(e.eventType)}>{crabEventLabel(e.eventType)}</OpBadge> },
                { key: 'at', header: 'Lúc', cell: (e) => <>{formatDateTime(e.occurredAt)}<br /><small className="rd-muted">{eventSourceLabel(e.source)}</small></> },
                { key: 'note', header: 'Ghi chú', cell: (e) => [e.slotCode ? `Hộp ${e.slotCode}` : '', (e.reason ?? '').replace(/\s*\((BR|UC|TL)-[^)]*\)/g, ''), e.weightG !== null ? `${e.weightG} g` : ''].filter(Boolean).join(' · ') || '—' },
                { key: 'photo', header: 'Ảnh', width: 96, cell: (e) => (e.evidenceId ? <AuthImage path={evidenceImage(e.evidenceId)} alt={`Ảnh kèm sự kiện ${crabEventLabel(e.eventType)}`} square /> : '—') },
              ]}
            />

            {shots.length > 0 && (
              <OpMore label="Ảnh giám sát hộp từ thiết bị" count={totalShots} defaultOpen>
                <div className="op-thumbs">
                  {shots.map((img) => (
                    <figure key={img.deviceImageId} style={{ margin: 0 }}>
                      <AuthImage path={`/api/device-images/${img.deviceImageId}/file`} alt={`Ảnh thiết bị hộp ${img.slotCode} · ${formatDateTime(img.capturedAt)}`} />
                      <figcaption>
                        <b>{img.deviceCode}</b> · {formatDateTime(img.capturedAt)}
                        {img.crabDetected !== null && <><br />{img.crabDetected ? <span className="op-ok">Thấy cua</span> : <span className="op-danger">Không thấy cua</span>}</>}
                      </figcaption>
                    </figure>
                  ))}
                </div>
              </OpMore>
            )}

            {c.boxes.length > 0 && (
              <OpMore label="Các hộp đã ở" count={c.boxes.length}>
                <OpTable
                  rows={c.boxes}
                  rowKey={(b, i) => `${b.slotCode}-${i}`}
                  columns={[
                    { key: 'slot', header: 'Hộp', cell: (b) => <b className="op-mono">{b.slotCode}</b> },
                    { key: 'reason', header: 'Vào hộp', cell: (b) => <>{boxReasonLabel(b.reason)}<br /><small className="rd-muted">{formatDateTime(b.assignedAt)}</small></> },
                    { key: 'left', header: 'Rời hộp', cell: (b) => (b.leftAt ? <>{leaveReasonLabel(b.leaveReason)}<br /><small className="rd-muted">{formatDateTime(b.leftAt)}</small></> : <span className="op-ok">Đang ở</span>) },
                    { key: 'photo', header: 'Ảnh hộp', width: 96, cell: (b) => (b.evidenceId ? <AuthImage path={evidenceImage(b.evidenceId)} alt={`Ảnh hộp ${b.slotCode} lúc thả cua`} square /> : '—') },
                  ]}
                />
              </OpMore>
            )}
            <OpMore label="Lô nguồn">
              <OpKv items={[
                { label: 'Mã lô nguồn', value: <span className="op-mono">{shortCode(c.lotCode)}</span> },
                ...(c.supplierName ? [{ label: 'Nhà cung cấp', value: c.supplierName }] : []),
                { label: 'Vùng xuất xứ', value: c.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : (c.originRegion || '—') },
                { label: 'Ngày thu', value: formatDate(c.harvestedOn) },
                { label: 'Loài', value: <i>{c.species}</i> },
                { label: 'Độ trưởng thành', value: label('maturity', c.maturity) },
                { label: 'Nhận vào tồn', value: formatDateTime(c.receivedAt) },
              ]} />
            </OpMore>
          </div>
        )}
      </QueryView>
    </OpModal>
  )
}
