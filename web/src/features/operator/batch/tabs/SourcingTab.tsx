/* Tab Nguồn cua của một Lô (WF-05, BR-098…101): đơn mua nguồn, nhận từng lô nguồn bằng phiếu nhận hàng,
   hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm kiểm từng con (BR-017). Người nuôi không tự kiểm và không tự đóng phiếu.
   GET/POST /api/batches/{code}/procurement-orders, POST /api/procurement-orders/{poNo}/receipts,
   GET /api/batches/{code}/goods-receipts, GET /api/goods-receipts/{receiptNo}. */
import { useState } from 'react'
import { Link } from 'react-router'
import { Check, PackagePlus, Plus, Send, X } from '../../../../shared/ui/icons'
import type {
  CrabUnitResponse, GoodsReceiptRequest, GoodsReceiptResponse, HoldingResponse, IncomingWeightResponse, InspectionResponse, PartySiteResponse,
  PartySummaryResponse, ProcurementOrderRequest, ProcurementOrderResponse, ReceiptCancelRequest, RemoteIntakeCrabRequest, RemoteIntakeQuotaResponse,
} from '../../../../shared/api/api.gen'
import {
  AuthImage, DecimalInput, Field, Input, NumberInput, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpMeter, OpModal, OpMore, OpNote, OpPanel,
  OpPhoto, OpTable, QueryView, RadioCards, Select, StatusBadge, TextArea, errorMessage, formatDate, formatDateTime, formatVnd, http, useGet, useSend,
} from '../../../../shared/ui/console'
import { num, plannedMaxRestock, todayIso, useAction, usePhotoUpload } from '../../opA'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import type { BatchTabProps } from '../types'

const CAN_ORDER = ['Sourcing', 'InProduction', 'Harvesting', 'Selling']

function OrderDialog({ code, maxOrder, onClose }: { code: string; maxOrder: number | null; onClose: () => void }) {
  const suppliers = useGet<PartySummaryResponse[]>('/api/parties/directory', { roleType: 'Supplier' })
  const [supplierPartyId, setSupplierPartyId] = useState('')
  const [orderedOn, setOrderedOn] = useState(todayIso())
  const [agreedSpec, setAgreedSpec] = useState('')
  const [quantity, setQuantity] = useState<number | null>(null)
  const [unitPrice, setUnitPrice] = useState<number | null>(null)
  const create = useSend<ProcurementOrderResponse, ProcurementOrderRequest>('post', `/api/batches/${encodeURIComponent(code)}/procurement-orders`, {
    success: 'Đã lập đơn mua nguồn.', onSuccess: onClose, quietError: true,
  })
  const submitting = create.isPending || create.isSuccess
  const fullOrdered = !submitting && maxOrder !== null && maxOrder <= 0
  const overOrder = !submitting && !fullOrdered && maxOrder !== null && quantity !== null && quantity > maxOrder
  return (
    <OpConfirm
      title="Lập đơn mua nguồn"
      confirmLabel={unitPrice !== null && unitPrice > 0 ? `Lập đơn · ${formatVnd(unitPrice)}/kg` : 'Lập đơn'}
      pending={create.isPending}
      error={create.error}
      disabled={!supplierPartyId || !orderedOn || !agreedSpec.trim() || !quantity || unitPrice === null || fullOrdered || overOrder}
      onClose={onClose}
      onConfirm={() => create.mutate({ supplierPartyId: Number(supplierPartyId), orderedOn, agreedSpec: agreedSpec.trim(), quantity: quantity ?? 0, unitPrice: unitPrice ?? 0 })}
    >
      {fullOrdered && <OpNote tone="info">Lô đã đặt mua đủ số con tối đa.</OpNote>}
      <Field label="Nhà cung cấp" required>
        <Select value={supplierPartyId} onChange={(e) => setSupplierPartyId(e.target.value)}>
          <option value="">Chọn nhà cung cấp</option>
          {(suppliers.data ?? []).map((p) => <option key={p.partyId} value={p.partyId}>{p.legalName}</option>)}
        </Select>
      </Field>
      {suppliers.data?.length === 0 && <OpNote tone="danger">Chưa có nhà cung cấp đã xác minh. <a className="op-link" href="/operator/partners">Thêm đối tác</a></OpNote>}
      <div className="op-form__row">
        <Field
          label="Số con"
          required
          hint={!submitting && maxOrder !== null && maxOrder > 0 ? `Còn được đặt tối đa ${maxOrder} con` : undefined}
          error={overOrder ? `Vượt số con còn được đặt của lô (tối đa ${maxOrder} con)` : undefined}
        >
          <NumberInput unit="con" max={100000} value={quantity} onChange={setQuantity} />
        </Field>
        <Field label="Giá mỗi kg" required>
          <NumberInput unit="đ/kg" max={999_999_999_999} value={unitPrice} onChange={setUnitPrice} />
        </Field>
      </div>
      <Field label="Quy cách thoả thuận" required>
        <Input value={agreedSpec} maxLength={300} onChange={(e) => setAgreedSpec(e.target.value)} placeholder="Cua thịt 280–320 g, còn sống, đủ càng" />
      </Field>
      <OpMore label="Tuỳ chọn thêm">
        <Field label="Ngày đặt">
          <Input type="date" value={orderedOn} onChange={(e) => setOrderedOn(e.target.value)} />
        </Field>
      </OpMore>
    </OpConfirm>
  )
}

function ReceiptDialog({ order, maxCount, remoteQuota, onCreated, onClose }: {
  order: ProcurementOrderResponse
  maxCount: number
  remoteQuota: RemoteIntakeQuotaResponse | null
  onCreated: (receipt: GoodsReceiptResponse) => void
  onClose: () => void
}) {
  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const [inspectionMode, setInspectionMode] = useState<'OnSite' | 'Remote'>('OnSite')
  const [originRegion, setOriginRegion] = useState('')
  const [harvestedOn, setHarvestedOn] = useState(todayIso())
  const [declaredSpecies, setDeclaredSpecies] = useState('Scylla paramamosain')
  const [declaredCount, setDeclaredCount] = useState<number | null>(null)
  const [declaredWeightKg, setDeclaredWeightKg] = useState<number | null>(null)
  const [lotCode, setLotCode] = useState('')
  const [siteId, setSiteId] = useState('')
  const [note, setNote] = useState('')
  const create = useSend<GoodsReceiptResponse, GoodsReceiptRequest>('post', `/api/procurement-orders/${encodeURIComponent(order.poNo)}/receipts`, {
    success: (r) => r.inspectionMode === 'Remote'
      ? 'Đã lập phiếu kiểm đầu vào từ xa. Tự cân và chụp ảnh rồi gửi QC duyệt.'
      : 'Đã lập phiếu nhận. Chờ Nhân viên kiểm phẩm kiểm đầu vào.',
    onSuccess: (r) => onCreated(r),
    quietError: true,
  })
  const receivingSites = (sites.data ?? []).filter((s) => s.status === 'Active' && s.siteType !== 'DeliveryAddress')
  const remoteMax = remoteQuota ? Math.min(maxCount, remoteQuota.maxPerReceipt, remoteQuota.remoteRemaining) : maxCount
  const effectiveMax = inspectionMode === 'Remote' ? remoteMax : maxCount
  const submitting = create.isPending || create.isSuccess
  const noneLeft = !submitting && effectiveMax <= 0
  const overLimit = !submitting && !noneLeft && declaredCount !== null && declaredCount > effectiveMax
  const remoteHint = !remoteQuota
    ? 'Đang kiểm tra hạn mức kiểm từ xa của Lô…'
    : remoteQuota.eligible
      ? `Phiếu bổ sung / thả bù (tối đa ${remoteQuota.maxPerReceipt} con/phiếu · còn ${remoteQuota.remoteRemaining}/${remoteQuota.batchRemoteCap} con · QC duyệt trong ${remoteQuota.slaHours}h)`
      : (remoteQuota.blockedReason ?? 'Chưa đủ điều kiện kiểm từ xa')
  return (
    <OpConfirm
      title="Nhận lô nguồn"
      sub={submitting
        ? `${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con`
        : `${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con · còn lại ${maxCount} con`}
      confirmLabel="Lập phiếu nhận"
      pending={create.isPending}
      error={create.error}
      disabled={!originRegion.trim() || !harvestedOn || !declaredSpecies.trim() || !declaredCount || !declaredWeightKg || noneLeft || overLimit}
      onClose={onClose}
      onConfirm={() => create.mutate({
        lotCode: lotCode.trim() || null, originRegion: originRegion.trim(), harvestedOn, declaredSpecies: declaredSpecies.trim(), declaredCount: declaredCount ?? 0,
        declaredWeightKg: declaredWeightKg ?? 0, siteId: siteId ? Number(siteId) : null, inspectionMode, note: note.trim() || null,
      })}
    >
      <Field label="Chế độ kiểm đầu vào" required>
        <RadioCards<'OnSite' | 'Remote'>
          value={inspectionMode}
          onChange={setInspectionMode}
          options={[
            { value: 'OnSite', label: 'Kiểm trực tiếp (OnSite)', hint: 'Nhân viên kiểm phẩm xuống trại hoặc trạm kiểm từng con' },
            { value: 'Remote', label: 'Kiểm từ xa (Remote)', hint: remoteHint, disabled: !remoteQuota?.eligible },
          ]}
        />
      </Field>
      {inspectionMode === 'Remote' && (
        <OpNote tone="info">
          Dành cho phiếu nhỏ lẻ / thả bù sau khi đã kiểm OnSite đạt chuẩn: tự cân trên GradeAI (hoặc cân ngoài kèm ảnh chụp trực tiếp trong app thấy rõ cua, đủ 2 càng, số cân và GPS tại trại), thả tạm hộp rồi gửi QC duyệt trong {remoteQuota?.slaHours ?? 24} giờ.
        </OpNote>
      )}
      {noneLeft && (
        <OpNote tone="info">
          {inspectionMode === 'Remote' && remoteQuota && !remoteQuota.eligible
            ? (remoteQuota.blockedReason ?? 'Không còn hạn mức kiểm từ xa.')
            : 'Đơn đang có phiếu chờ kiểm đủ số con còn lại; hãy hoàn tất kiểm trước khi lập phiếu mới.'}
        </OpNote>
      )}
      <div className="op-form__row">
        <Field
          label="Số con"
          required
          hint={!submitting && !noneLeft ? `Tối đa ${effectiveMax} con` : undefined}
          error={overLimit
            ? (inspectionMode === 'Remote' ? `Không vượt quá ${effectiveMax} con cho phép kiểm từ xa` : `Không vượt quá ${effectiveMax} con còn lại của đơn`)
            : undefined}
        >
          <NumberInput unit="con" max={100000} value={declaredCount} onChange={setDeclaredCount} />
        </Field>
        <Field label="Khối lượng" required>
          <DecimalInput unit="kg" value={declaredWeightKg} onChange={setDeclaredWeightKg} />
        </Field>
      </div>
      <div className="op-form__row">
        <Field label="Vùng xuất xứ" required>
          <Input value={originRegion} maxLength={150} onChange={(e) => setOriginRegion(e.target.value)} placeholder="Rạch Gốc, Ngọc Hiển" />
        </Field>
        <Field label="Ngày thu" required>
          <Input type="date" max={todayIso()} value={harvestedOn} onChange={(e) => setHarvestedOn(e.target.value)} />
        </Field>
      </div>
      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form__row">
          <Field label="Loài">
            <Input value={declaredSpecies} maxLength={60} onChange={(e) => setDeclaredSpecies(e.target.value)} />
          </Field>
          <Field label="Mã lô nguồn" hint="Để trống: hệ thống tự cấp">
            <Input value={lotCode} maxLength={30} onChange={(e) => setLotCode(e.target.value)} />
          </Field>
          <Field label="Nơi nhận">
            <Select value={siteId} onChange={(e) => setSiteId(e.target.value)}>
              <option value="">Không ghi</option>
              {receivingSites.map((s) => <option key={s.siteId} value={s.siteId}>{s.name}</option>)}
            </Select>
          </Field>
        </div>
        <Field label="Ghi chú">
          <TextArea rows={2} value={note} maxLength={300} onChange={(e) => setNote(e.target.value)} />
        </Field>
      </OpMore>
    </OpConfirm>
  )
}

const REMOTE_CHECKS = [
  { key: 'speciesOk', ok: 'Đúng loài', bad: 'Sai loài' },
  { key: 'alive', ok: 'Còn sống', bad: 'Đã chết' },
  { key: 'healthy', ok: 'Khoẻ', bad: 'Yếu' },
  { key: 'twoClaws', ok: 'Đủ hai càng', bad: 'Thiếu càng' },
  { key: 'foodSafe', ok: 'An toàn', bad: 'Mất an toàn' },
] as const
type RemoteCheckKey = (typeof REMOTE_CHECKS)[number]['key']
const ALL_REMOTE_PASS: Record<RemoteCheckKey, boolean> = { speciesOk: true, alive: true, healthy: true, twoClaws: true, foodSafe: true }

function ReceiptDetail({ receiptNo, batchCode, hasHolding, onClose }: { receiptNo: string; batchCode: string; hasHolding: boolean; onClose: () => void }) {
  const path = `/api/goods-receipts/${encodeURIComponent(receiptNo)}`
  const receipt = useGet<GoodsReceiptResponse>(path, undefined, { refetchInterval: 10_000 })
  const inspections = useGet<InspectionResponse[]>(`${path}/inspections`, undefined, { refetchInterval: 10_000 })
  const rData = receipt.data
  const isRemote = rData?.inspectionMode === 'Remote'
  const canRemoteEdit = isRemote && (rData?.status === 'Inspecting' || rData?.status === 'Flagged')
  const checkedNow = (rData?.acceptedCount ?? 0) + (rData?.rejectedCount ?? 0)
  const leftNow = Math.max(0, (rData?.declaredCount ?? 0) - checkedNow)

  const [weightMode, setWeightMode] = useState<'external' | 'gradeai'>('external')
  const [weightG, setWeightG] = useState<number | null>(null)
  const [intakePhoto, setIntakePhoto] = useState<File | null>(null)
  const [slotCode, setSlotCode] = useState('')
  const [species, setSpecies] = useState('Scylla paramamosain')
  const [checks, setChecks] = useState(ALL_REMOTE_PASS)
  const [crabNote, setCrabNote] = useState('')
  const uploadPhoto = usePhotoUpload()

  const layout = useGet<BoxLayoutResponse>(hasHolding && canRemoteEdit && leftNow > 0 ? '/api/boxes/layout' : null, undefined, { retry: false })
  const freeSlots = (layout.data?.items ?? [])
    .filter((s): s is typeof s & { slotCode: string } => !!s.slotCode && !s.slotCode.startsWith('~') && s.status === 'Available' && (!s.batchCode || s.batchCode === batchCode))
    .sort((a, b) => a.slotCode.localeCompare(b.slotCode, 'vi', { numeric: true }))
  const stationPoll = canRemoteEdit && leftNow > 0 && weightMode === 'gradeai'
  const stationReading = useGet<{ reading: IncomingWeightResponse | null }>(stationPoll ? `${path}/operator-final-weight` : null, undefined, {
    retry: false,
    refetchInterval: 1_500,
  })
  const reading = stationReading.isSuccess && stationReading.data.reading?.crabNumber === checkedNow + 1 ? stationReading.data.reading : null

  const recordCrab = useAction(async () => {
    let intakeEvidenceId: number | null = null
    if (intakePhoto) {
      intakeEvidenceId = await uploadPhoto({ batchCode, remoteIntake: true, image: intakePhoto })
    }
    const body: RemoteIntakeCrabRequest = {
      species: species.trim(),
      ...checks,
      weightG: weightMode === 'external' ? weightG : null,
      weightReadingToken: weightMode === 'gradeai' ? reading?.weightReadingToken ?? null : null,
      intakeEvidenceId,
      slotCode: slotCode || null,
      note: crabNote.trim() || null,
    }
    return (await http.post<InspectionResponse>(`${path}/remote-intake`, body)).data
  }, {
    success: 'Đã ghi nhận con cua kiểm đầu vào từ xa.',
    onSuccess: () => {
      setWeightG(null)
      setIntakePhoto(null)
      setSlotCode('')
      setChecks(ALL_REMOTE_PASS)
      setCrabNote('')
      void receipt.refetch()
      void inspections.refetch()
    },
  })

  const submitRemote = useSend<GoodsReceiptResponse, void>('post', `${path}/submit-remote`, {
    success: 'Đã gửi phiếu kiểm từ xa lên QC / Kiểm định viên duyệt.',
    onSuccess: () => { void receipt.refetch() },
    quietError: true,
  })
  const [cancelling, setCancelling] = useState(false)
  const [cancelReason, setCancelReason] = useState('')
  const cancelReceipt = useSend<GoodsReceiptResponse, ReceiptCancelRequest>('post', `${path}/cancel`, {
    success: 'Đã huỷ phiếu nhận hàng.',
    onSuccess: () => {
      setCancelling(false)
      setCancelReason('')
      onClose()
    },
    quietError: true,
  })

  const readyToRecord = !!species.trim() && (weightMode === 'external' ? weightG !== null && weightG >= 1 && weightG <= 5000 && !!intakePhoto : !!reading)

  return (
    <OpModal title="Phiếu nhận hàng" sub={receiptNo} wide={isRemote} onClose={onClose}>
      <QueryView query={receipt}>
        {(r) => {
          const checked = r.acceptedCount + r.rejectedCount
          const left = Math.max(0, r.declaredCount - checked)
          return (
            <div className="op-stack">
              <div className="op-inline">
                <StatusBadge kind="receipt" value={r.status} />
                {r.inspectionMode === 'Remote' && <OpBadge tone="info">Kiểm từ xa</OpBadge>}
                {r.remoteReviewDueAt && (r.status === 'PendingVerification' || r.status === 'Flagged') && (
                  <OpBadge tone="warn">Hạn duyệt QC: {formatDateTime(r.remoteReviewDueAt)}</OpBadge>
                )}
              </div>
              {r.remoteReviewNote && (
                <OpNote tone={r.status === 'Cancelled' || r.status === 'Flagged' ? 'danger' : 'info'}>
                  Phản hồi QC: {r.remoteReviewNote}
                </OpNote>
              )}
              <OpMeter label="Đã kiểm" value={checked} max={r.declaredCount} display={`${checked} / ${r.declaredCount} con`} tone="var(--ok)" />
              <OpFacts items={[
                { label: 'Đạt', value: `${r.acceptedCount} con`, tone: 'ok' },
                { label: 'Loại', value: `${r.rejectedCount} con`, tone: r.rejectedCount ? 'danger' : undefined },
                { label: 'Khối lượng đạt', value: `${num(r.acceptedWeightG / 1000)} kg` },
              ]} />
              {r.status === 'Inspecting' && !r.qcUserId && <OpNote tone="danger">Phiếu chưa được phân Nhân viên kiểm phẩm. Báo Admin.</OpNote>}
              {checked === 0 && (r.status === 'Inspecting' || r.status === 'Flagged') && (
                <div className="op-toolbar" style={{ justifyContent: 'space-between' }}>
                  <span className="rd-muted">Phiếu chưa kiểm con nào — có thể huỷ để lập lại phiếu khác.</span>
                  <OpBtn type="button" sm variant="danger" onClick={() => { cancelReceipt.reset(); setCancelling(true) }}>
                    <X size={14} /> Huỷ phiếu này
                  </OpBtn>
                </div>
              )}
              {cancelling && (
                <OpConfirm
                  title="Huỷ phiếu nhận hàng"
                  sub={r.receiptNo}
                  confirmLabel="Huỷ phiếu"
                  variant="danger"
                  pending={cancelReceipt.isPending}
                  error={cancelReceipt.error}
                  onConfirm={() => cancelReceipt.mutate({ reason: cancelReason.trim() || null })}
                  onClose={() => { cancelReceipt.reset(); setCancelling(false) }}
                >
                  <OpNote tone="info">Chỉ huỷ được khi chưa kiểm con nào. Số con của phiếu sẽ được trả về hạn mức đơn mua và Lô.</OpNote>
                  <Field label="Lý do huỷ (tuỳ chọn)">
                    <TextArea rows={2} maxLength={300} value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} placeholder="Ví dụ: nhập nhầm số con / nhà cung cấp dời lịch giao" />
                  </Field>
                </OpConfirm>
              )}

              {r.inspectionMode === 'Remote' && (r.status === 'Inspecting' || r.status === 'Flagged') && (
                <div className="op-panel" style={{ padding: 14 }}>
                  <div className="op-stack">
                    {left > 0 ? (
                      <>
                        <div className="op-toolbar" style={{ justifyContent: 'space-between' }}>
                          <b>Tự kiểm đầu vào · Con thứ {checked + 1}/{r.declaredCount}</b>
                          <OpBtn
                            type="button"
                            sm
                            variant="ghost"
                            onClick={() => {
                              setWeightMode(weightMode === 'external' ? 'gradeai' : 'external')
                              setWeightG(null)
                            }}
                          >
                            {weightMode === 'external' ? 'Dùng cân trạm GradeAI' : 'Dùng cân ngoài + ảnh'}
                          </OpBtn>
                        </div>
                        {weightMode === 'external' ? (
                          <Field label="Khối lượng cân ngoài (gram)" required>
                            <DecimalInput unit="g" value={weightG} onChange={setWeightG} />
                          </Field>
                        ) : (
                          <OpNote tone={reading ? 'ok' : 'info'}>
                            {reading
                              ? `Cân GradeAI đã chốt: ${num(reading.weightG)} g`
                              : stationReading.isError
                                ? 'Chưa lấy được số cân từ trạm GradeAI (chọn Chế độ cân nhập cua cho phiếu này tại Trạm đo).'
                                : 'Đang chờ số cân ổn định từ trạm GradeAI…'}
                          </OpNote>
                        )}
                        <OpPhoto
                          value={intakePhoto}
                          onChange={setIntakePhoto}
                          label={weightMode === 'external'
                            ? 'Ảnh chụp trực tiếp cua đủ 2 càng + số cân tại trại (bắt buộc)'
                            : 'Ảnh chụp cua bổ sung (tuỳ chọn khi dùng GradeAI)'}
                        />
                        <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
                          {REMOTE_CHECKS.map((c) => (
                            <OpBtn
                              key={c.key}
                              type="button"
                              sm
                              variant={checks[c.key] ? 'outline' : 'danger'}
                              onClick={() => setChecks((old) => ({ ...old, [c.key]: !old[c.key] }))}
                            >
                              {checks[c.key] ? <Check size={14} /> : <X size={14} />}
                              {checks[c.key] ? c.ok : c.bad}
                            </OpBtn>
                          ))}
                        </div>
                        {hasHolding && (
                          <Field label="Xếp tạm vào hộp (tuỳ chọn — tránh cua chết khi chờ QC duyệt)">
                            <Select value={slotCode} onChange={(e) => setSlotCode(e.target.value)}>
                              <option value="">Chưa xếp ngay (xếp ở tab Lưu nuôi)</option>
                              {freeSlots.map((s) => (
                                <option key={s.slotCode} value={s.slotCode}>
                                  Hộp {s.slotCode}{s.rackNo ? ` · Dàn ${s.rackNo}` : ''}
                                </option>
                              ))}
                            </Select>
                          </Field>
                        )}
                        <OpMore label="Tuỳ chọn thêm">
                          <div className="op-form__row">
                            <Field label="Loài">
                              <Input value={species} maxLength={60} onChange={(e) => setSpecies(e.target.value)} />
                            </Field>
                            <Field label="Ghi chú">
                              <Input value={crabNote} maxLength={300} onChange={(e) => setCrabNote(e.target.value)} />
                            </Field>
                          </div>
                        </OpMore>
                        {recordCrab.isError && <OpNote tone="danger">{errorMessage(recordCrab.error)}</OpNote>}
                        <OpBtn
                          type="button"
                          variant="primary"
                          disabled={!readyToRecord || recordCrab.isPending}
                          onClick={() => recordCrab.mutate()}
                        >
                          {recordCrab.isPending ? 'Đang ghi…' : `Ghi con thứ ${checked + 1} (chờ duyệt)`}
                        </OpBtn>
                      </>
                    ) : (
                      <OpNote tone="ok">Đã ghi đủ {r.declaredCount}/{r.declaredCount} con cho phiếu này.</OpNote>
                    )}

                    {checked > 0 && (
                      <div className="op-toolbar" style={{ justifyContent: 'space-between' }}>
                        {submitRemote.isError && <OpNote tone="danger">{errorMessage(submitRemote.error)}</OpNote>}
                        <OpBtn
                          type="button"
                          variant={left === 0 ? 'primary' : 'outline'}
                          disabled={submitRemote.isPending}
                          onClick={() => submitRemote.mutate()}
                        >
                          <Send size={15} /> {submitRemote.isPending ? 'Đang gửi…' : 'Gửi QC duyệt từ xa'}
                        </OpBtn>
                        {hasHolding && (
                          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(batchCode)}/luu-nuoi`}>
                            Sang Lưu nuôi xếp hộp & Quét dàn
                          </Link>
                        )}
                      </div>
                    )}
                  </div>
                </div>
              )}

              <QueryView query={inspections}>
                {(rows) => rows.length === 0 ? <OpNote>Chưa có con nào được kiểm.</OpNote> : (
                  <div style={{ maxHeight: 320, overflowY: 'auto' }}>
                    <OpTable
                      rows={rows.map((item, idx) => ({ ...item, idx: idx + 1 }))}
                      rowKey={(i) => i.inspectionNo}
                      columns={[
                        { key: 'stt', header: '#', num: true, cell: (i) => i.idx },
                        {
                          key: 'conclusion',
                          header: 'Kết quả',
                          cell: (i) => <StatusBadge kind="inspection" value={i.conclusion} />,
                        },
                        {
                          key: 'detail',
                          header: 'Mã cua / Hộp / Lý do',
                          cell: (i) => i.crabCode
                            ? <><b className="op-mono">{i.crabCode}</b>{i.slotCode && <> · Hộp {i.slotCode}</>}</>
                            : <span className="rd-muted">{i.rejectReason || 'Không đạt'}</span>,
                        },
                        {
                          key: 'weight',
                          header: 'Khối lượng',
                          num: true,
                          cell: (i) => <>{num(i.weightG)} g<br /><small className="rd-muted">{i.hasGradeAiWeight ? 'GradeAI' : 'Cân ngoài'}</small></>,
                        },
                        {
                          key: 'photo',
                          header: 'Ảnh',
                          width: 84,
                          cell: (i) => i.intakeEvidenceId
                            ? <AuthImage path={`/api/goods-receipts/${encodeURIComponent(receiptNo)}/evidence/${i.intakeEvidenceId}/image`} alt={`Ảnh kiểm con ${i.idx}`} square />
                            : '—',
                        },
                      ]}
                    />
                  </div>
                )}
              </QueryView>
              <OpMore label="Chi tiết lô nguồn">
                <OpKv items={[
                  { label: 'Mã lô nguồn', value: <span className="op-mono">{r.lotCode}</span> },
                  { label: 'Đơn mua', value: <span className="op-mono">{r.poNo}</span> },
                  { label: 'Vùng xuất xứ', value: r.originRegion },
                  { label: 'Ngày thu', value: formatDate(r.harvestedOn) },
                  { label: 'Khai báo', value: `${r.declaredCount} con · ${num(r.declaredWeightKg)} kg` },
                  { label: 'Nhận lúc', value: formatDateTime(r.receivedAt) },
                  { label: 'Gửi duyệt lúc', value: formatDateTime(r.remoteSubmittedAt) },
                  { label: 'Kiểm xong lúc', value: formatDateTime(r.completedAt) },
                ]} />
              </OpMore>
            </div>
          )
        }}
      </QueryView>
    </OpModal>
  )
}

export default function SourcingTab({ code, batch: b }: BatchTabProps) {
  const api = `/api/batches/${encodeURIComponent(code)}`
  const canOrder = CAN_ORDER.includes(b.status)
  const funded = b.fundedQuantity ?? b.plannedQuantity
  const receipts = useGet<GoodsReceiptResponse[]>(`${api}/goods-receipts`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (!canOrder) return false
      const list = q.state.data ?? []
      const openReceipt = list.some((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
      const accepted = list.reduce((sum, r) => sum + r.acceptedCount, 0)
      return b.status === 'Sourcing' || openReceipt || accepted < funded ? 3_000 : false
    },
  })
  const liveSourcing = canOrder && (
    b.status === 'Sourcing'
    || (receipts.data ?? []).some((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
    || (receipts.data ?? []).reduce((sum, r) => sum + r.acceptedCount, 0) < funded
  )
  const orders = useGet<ProcurementOrderResponse[]>(`${api}/procurement-orders`, undefined, {
    staleTime: 0,
    refetchInterval: liveSourcing ? 3_000 : false,
  })
  const holding = useGet<HoldingResponse>(b.hasHolding ? `${api}/holding` : null, undefined, { retry: false })
  const remoteQuota = useGet<RemoteIntakeQuotaResponse>(canOrder ? `${api}/remote-intake-quota` : null, undefined, { retry: false })
  const [ordering, setOrdering] = useState(false)
  const [receiving, setReceiving] = useState<ProcurementOrderResponse | null>(null)
  const [viewing, setViewing] = useState<string | null>(null)
  const crabs = useGet<CrabUnitResponse[]>(b.hasHolding && canOrder ? `${api}/crab-units` : null, undefined, {
    retry: false,
    staleTime: 0,
    refetchInterval: liveSourcing ? 3_000 : false,
  })
  const ordered = (orders.data ?? []).filter((o) => o.status !== 'Cancelled').reduce((sum, o) => sum + o.quantity, 0)
  const received = (orders.data ?? []).reduce((sum, o) => sum + o.receivedCount, 0)
  const waitingToBox = (crabs.data ?? []).filter((c) => c.inventoryStatus === 'Received' || (c.inventoryStatus === 'PendingVerification' && !c.currentSlotCode)).length
  const maxRestock = holding.data?.maxRestock ?? plannedMaxRestock(b)
  const batchCap = b.hasHolding ? (maxRestock !== null ? funded + maxRestock : null) : funded
  const remainingToOrder = batchCap !== null ? Math.max(0, batchCap - ordered) : null
  const openReceipts = (receipts.data ?? []).filter((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
  const pendingCount = (rows: GoodsReceiptResponse[]) =>
    rows.reduce((sum, r) => sum + Math.max(0, r.declaredCount - r.acceptedCount - r.rejectedCount), 0)
  const pendingBatch = pendingCount(openReceipts)
  const remainingForOrder = (order: ProcurementOrderResponse) => {
    const pendingPo = pendingCount(openReceipts.filter((r) => r.poNo === order.poNo))
    const remainingPo = Math.max(0, order.quantity - order.receivedCount - pendingPo)
    if (batchCap === null) return remainingPo
    const remainingBatch = Math.max(0, batchCap - received - pendingBatch)
    return Math.min(remainingPo, remainingBatch)
  }

  return (
    <>
      <OpFacts items={[
        { label: 'Được cấp vốn', value: `${funded} con` },
        { label: 'Thả bù tối đa', value: maxRestock !== null ? `${maxRestock} con` : '—' },
        { label: 'Đã đặt mua', value: `${ordered} con`, tone: 'info' },
        { label: 'Đã nhận vào tồn', value: `${received} con`, tone: 'ok' },
      ]} />

      {!b.hasHolding && received > 0 && (
        <OpNote tone="info">
          Lô thương mại không lưu nuôi — cua đạt kiểm đầu vào đi thẳng sang bước cân phân hạng.{' '}
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/thu-hoach`}>Sang Thu hoạch và phân hạng</Link>
        </OpNote>
      )}
      {b.hasHolding && waitingToBox > 0 && (
        <OpNote tone="ok">
          Đang có <b>{waitingToBox} con</b> vừa kiểm đạt chờ xếp vào hộp.{' '}
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/luu-nuoi`}>Sang Lưu nuôi xếp hộp ngay</Link>
        </OpNote>
      )}

      <OpPanel
        title="Đơn mua nguồn"
        subtitle="Tổng số con mua không vượt số con được cấp vốn cộng số con thả bù tối đa."
        action={canOrder && <OpBtn sm onClick={() => setOrdering(true)}><Plus size={15} /> Lập đơn</OpBtn>}
      >
        <QueryView query={orders}>
          {(rows) => rows.length === 0 ? <OpEmpty title="Chưa có đơn mua nguồn" /> : (
            <OpTable
              rows={rows}
              rowKey={(o) => o.poNo}
              columns={[
                { key: 'supplier', header: 'Nhà cung cấp', cell: (o) => <><b>{o.supplierName}</b><br /><small className="rd-muted">{formatDate(o.orderedOn)} · {formatVnd(o.unitPrice)}/kg · {o.agreedSpec}</small></> },
                { key: 'qty', header: 'Đã nhận', num: true, cell: (o) => `${o.receivedCount} / ${o.quantity}` },
                { key: 'status', header: 'Trạng thái', cell: (o) => <StatusBadge kind="procurement" value={o.status} /> },
                {
                  key: 'act', header: '', cell: (o) => (o.status === 'Ordered' || o.status === 'PartiallyReceived') && canOrder
                    ? <OpBtn variant="ghost" sm onClick={() => setReceiving(o)}><PackagePlus size={14} /> Nhận lô nguồn</OpBtn> : null,
                },
              ]}
            />
          )}
        </QueryView>
      </OpPanel>

      {(receipts.data?.length ?? 0) > 0 && (
        <OpPanel title="Phiếu nhận hàng" subtitle="Bấm một phiếu để xem kết quả kiểm đầu vào.">
            <OpTable
              rows={receipts.data ?? []}
              rowKey={(r) => r.receiptNo}
              onRowClick={(r) => setViewing(r.receiptNo)}
              columns={[
                {
                  key: 'lot',
                  header: 'Lô nguồn',
                  cell: (r) => (
                    <>
                      <b>{r.originRegion}</b>{' '}
                      {r.inspectionMode === 'Remote' && <OpBadge tone="info">Từ xa</OpBadge>}
                      <br />
                      <small className="rd-muted">{formatDateTime(r.receivedAt)} · {r.declaredCount} con</small>
                    </>
                  ),
                },
                { key: 'ok', header: 'Đạt', num: true, cell: (r) => <b className="op-ok">{r.acceptedCount}</b> },
                { key: 'bad', header: 'Loại', num: true, cell: (r) => (r.rejectedCount ? <b className="op-danger">{r.rejectedCount}</b> : 0) },
                { key: 'status', header: 'Trạng thái', cell: (r) => <StatusBadge kind="receipt" value={r.status} /> },
              ]}
            />
          </OpPanel>
        )}

        {ordering && <OrderDialog code={code} maxOrder={remainingToOrder} onClose={() => setOrdering(false)} />}
        {receiving && (
          <ReceiptDialog
            order={receiving}
            maxCount={remainingForOrder(receiving)}
            remoteQuota={remoteQuota.data ?? null}
            onCreated={(created) => {
              setReceiving(null)
              if (created.inspectionMode === 'Remote') setViewing(created.receiptNo)
            }}
            onClose={() => setReceiving(null)}
          />
        )}
        {viewing && <ReceiptDetail receiptNo={viewing} batchCode={code} hasHolding={b.hasHolding} onClose={() => setViewing(null)} />}
    </>
  )
}
