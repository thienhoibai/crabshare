/* Tab Nguồn cua của một Lô (WF-05, BR-098…101): đơn mua nguồn, nhận từng lô nguồn bằng phiếu nhận hàng,
   hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm kiểm từng con (BR-017). Người nuôi không tự kiểm và không tự đóng phiếu.
   GET/POST /api/batches/{code}/procurement-orders, POST /api/procurement-orders/{poNo}/receipts,
   GET /api/batches/{code}/goods-receipts, GET /api/goods-receipts/{receiptNo}. */
import { useEffect, useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router'
import { Check, PackagePlus, Plus, Send, X } from '../../../../shared/ui/icons'
import type {
  ConfirmProcurementOrderRequest, CrabUnitResponse, GoodsReceiptRequest, GoodsReceiptResponse, HoldingResponse, IncomingWeightResponse, InspectionResponse,
  PartyResponse, PartySummaryResponse, ProcurementOrderRequest, ProcurementOrderResponse, ReceiptCancelRequest, RemoteIntakeCrabRequest, RemoteIntakeQuotaResponse,
  ReportScheduleIncidentRequest, ScheduleProcurementOrderRequest, ScheduleSlotsResponse, SourcingConfirmPreviewResponse, SubmitRemoteReceiptRequest,
} from '../../../../shared/api/api.gen'
import QuickAddPartnerDialog from '../../../../shared/party/QuickAddPartnerDialog'
import {
  ErrorNote, FormErrors, AuthImage, DecimalInput, Field, Input, NumberInput, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpMeter, OpModal, OpMore, OpNote, OpPanel,
  OpPhoto, OpTable, QueryView, RadioCards, Select, StatusBadge, TextArea, formatDate, formatDateTime, formatVnd, http, label, toast, useGet, useSend,
} from '../../../../shared/ui/console'
import { daysAgoIso, daysFromTodayIso, num, plannedMaxRestock, todayIso, useAction, usePhotoUpload } from '../../opA'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import type { BatchTabProps } from '../types'
import ProcurementCaseForm from './ProcurementCaseForm'
import { paysSupplierDirectly } from '../../../../shared/batch/supplierPayout'
import { SupplierPayoutCard } from '../SupplierPayoutCard'
import SupplierPayablesSection from './SupplierPayablesSection'
import { shortCode } from '../../../../shared/lib/shortCode'

const CAN_ORDER = ['Sourcing', 'InProduction', 'Harvesting', 'Selling']

function plannedSeedPricePerKg(
  costPlan: BatchTabProps['batch']['costPlan'],
  expectedAvgWeightG: number | null,
): { unitPrice: number | null; convertedFromPerCrab: boolean } {
  const seedItems = (costPlan?.items ?? []).filter((i) => i.category === 'Seed')
  if (seedItems.length === 0) return { unitPrice: null, convertedFromPerCrab: false }
  const first = seedItems[0]
  if (first.unitPrice <= 0) return { unitPrice: null, convertedFromPerCrab: false }
  if (first.unit.trim().toLowerCase() === 'kg') return { unitPrice: Math.round(first.unitPrice), convertedFromPerCrab: false }
  if (expectedAvgWeightG && expectedAvgWeightG > 0) {
    return { unitPrice: Math.round((first.unitPrice * 1000) / expectedAvgWeightG), convertedFromPerCrab: true }
  }
  return { unitPrice: null, convertedFromPerCrab: false }
}

function OrderDialog({ code, batch, maxOrder, onClose }: {
  code: string
  batch: BatchTabProps['batch']
  maxOrder: number | null
  onClose: () => void
}) {
  const suppliers = useGet<PartySummaryResponse[]>('/api/parties/directory', { roleType: 'Supplier' })
  const isCreditA1 = batch.sourcingPolicy === 'CreditA1'
  const isLegacyModeP = batch.batchMode === 'P' && !isCreditA1
  const { unitPrice: plannedUnitPrice, convertedFromPerCrab } = plannedSeedPricePerKg(batch.costPlan, batch.expectedAvgWeightG)
  const [supplierPartyId, setSupplierPartyId] = useState('')
  const [quantity, setQuantity] = useState<number | null>(maxOrder !== null && maxOrder > 0 ? maxOrder : null)
  const [unitPrice, setUnitPrice] = useState<number | null>(isCreditA1 && plannedUnitPrice ? plannedUnitPrice : null)
  const [creditDays, setCreditDays] = useState<number | null>(isCreditA1 ? 3 : null)
  const [agreementRef, setAgreementRef] = useState('')
  const [priceVarianceReason, setPriceVarianceReason] = useState('')
  const [minWeightG, setMinWeightG] = useState<number | null>(null)
  const [maxWeightG, setMaxWeightG] = useState<number | null>(null)
  const [expectedDeliveryDate, setExpectedDeliveryDate] = useState(todayIso())
  const [addingSupplier, setAddingSupplier] = useState(false)
  const [extraSuppliers, setExtraSuppliers] = useState<PartyResponse[]>([])
  const [pendingSupplierNote, setPendingSupplierNote] = useState<string | null>(null)
  const create = useSend<ProcurementOrderResponse, ProcurementOrderRequest>('post', `/api/batches/${encodeURIComponent(code)}/procurement-orders`, {
    success: 'Đã lập đơn mua nguồn.', onSuccess: onClose, quietError: true,
  })
  const supplierOptions = [
    ...(suppliers.data ?? []),
    ...extraSuppliers
      .filter((p) => !(suppliers.data ?? []).some((s) => s.partyId === p.partyId))
      .map((p) => ({
        partyId: p.partyId,
        partyCode: p.partyCode,
        legalName: p.legalName,
        partyType: p.partyType,
        verificationStatus: p.verificationStatus,
        activeRoles: p.roles.filter((r) => r.status === 'Active').map((r) => r.roleType),
      })),
  ]
  const submitting = create.isPending || create.isSuccess
  const fullOrdered = !submitting && maxOrder !== null && maxOrder <= 0
  const overOrder = !submitting && !fullOrdered && maxOrder !== null && quantity !== null && quantity > maxOrder
  const minDelivery = todayIso()
  const maxDelivery = daysFromTodayIso(60)
  const deliveryError = !expectedDeliveryDate
    ? 'Vui lòng chọn ngày giao dự kiến'
    : expectedDeliveryDate < minDelivery
      ? 'Ngày giao dự kiến không được ở quá khứ'
      : expectedDeliveryDate > maxDelivery
        ? 'Ngày giao dự kiến không được quá 60 ngày kể từ hôm nay'
        : undefined
  const priceExceeded = isCreditA1 && plannedUnitPrice !== null && unitPrice !== null && unitPrice > plannedUnitPrice
  const needsPrice = isCreditA1 || !isLegacyModeP
  const weightRangeError = minWeightG !== null && maxWeightG !== null && minWeightG > maxWeightG
    ? 'Khối lượng tối thiểu phải nhỏ hơn hoặc bằng tối đa'
    : undefined
  const creditInvalid = isCreditA1 && (!creditDays || creditDays <= 0)
  const varianceMissing = priceExceeded && !priceVarianceReason.trim()
  return (
    <>
      <OpConfirm
        title="Lập đơn mua nguồn"
        confirmLabel={needsPrice && unitPrice !== null && unitPrice > 0 ? `Lập đơn · ${formatVnd(unitPrice)}/kg` : 'Lập đơn'}
        pending={create.isPending}
        error={create.error}
        disabled={
          !supplierPartyId || !quantity || quantity <= 0
          || (needsPrice && (unitPrice === null || unitPrice <= 0))
          || creditInvalid || varianceMissing || Boolean(weightRangeError)
          || Boolean(deliveryError) || fullOrdered || overOrder
        }
        onClose={() => { if (!addingSupplier) onClose() }}
        onConfirm={() => create.mutate({
          supplierPartyId: Number(supplierPartyId),
          orderedOn: todayIso(),
          expectedDeliveryDate,
          quantity: quantity ?? 0,
          ...(needsPrice ? { unitPrice: unitPrice ?? 0 } : {}),
          ...(isCreditA1 ? {
            creditDays: creditDays ?? 3,
            agreementRef: agreementRef.trim() || null,
            priceVarianceReason: priceVarianceReason.trim() || null,
            minWeightG,
            maxWeightG,
          } : {}),
        })}
      >
        {fullOrdered && <OpNote tone="info">Lô đã đặt mua đủ số con tối đa.</OpNote>}
        <Field name="supplierPartyId" label="Nhà cung cấp" required>
          <Select value={supplierPartyId} onChange={(e) => setSupplierPartyId(e.target.value)}>
            <option value="">Chọn nhà cung cấp</option>
            {supplierOptions.map((p) => <option key={p.partyId} value={p.partyId}>{p.legalName}</option>)}
          </Select>
          <div style={{ marginTop: 6 }}>
            <OpBtn type="button" variant="ghost" sm onClick={() => setAddingSupplier(true)}>
              <Plus size={14} /> Đề nghị thêm nhà cung cấp
            </OpBtn>
          </div>
        </Field>
        {pendingSupplierNote && <OpNote tone="info">{pendingSupplierNote}</OpNote>}
        {suppliers.data?.length === 0 && extraSuppliers.length === 0 && (
          <OpNote tone="danger">Chưa có nhà cung cấp đã xác minh. Bấm Đề nghị thêm nhà cung cấp hoặc vào <a className="op-link" href="/operator/partners">Đối tác</a>.</OpNote>
        )}
        <div className={isLegacyModeP ? undefined : 'op-form__row'}>
          <Field name="quantity"
            label="Số con đặt mua"
            required
            hint={!submitting && maxOrder !== null && maxOrder > 0 ? `Còn được đặt: ${maxOrder} con` : undefined}
            error={overOrder ? `Vượt số con còn được đặt của lô (tối đa ${maxOrder} con)` : undefined}
          >
            <NumberInput unit="con" max={100000} value={quantity} onChange={setQuantity} />
          </Field>
          {needsPrice && (
            <Field name="unitPrice"
              label={isCreditA1 ? 'Giá mua thực tế mỗi kg' : 'Giá mỗi kg'}
              required
              hint={plannedUnitPrice ? `Đơn giá kế hoạch: ${formatVnd(plannedUnitPrice)}/kg${convertedFromPerCrab ? ' (quy đổi từ đ/con)' : ''}` : undefined}
            >
              <NumberInput unit="đ/kg" max={999_999_999_999} value={unitPrice} onChange={setUnitPrice} />
            </Field>
          )}
        </div>
        {isCreditA1 && (
          <>
            {priceExceeded && (
              <Field name="priceVarianceReason"
                label="Lý do giá mua vượt đơn giá kế hoạch"
                required
                hint={`Vượt mức kế hoạch ${formatVnd(plannedUnitPrice!)}/kg`}
              >
                <Input
                  value={priceVarianceReason}
                  maxLength={300}
                  placeholder="VD: Cua khoẻ chọn lọc đầu mùa giá thị trường tăng"
                  onChange={(e) => setPriceVarianceReason(e.target.value)}
                />
              </Field>
            )}
            <div className="op-form__row">
              <Field name="creditDays" label="Thời hạn trả vựa (Credit days)" required>
                <NumberInput unit="ngày" max={365} value={creditDays} onChange={setCreditDays} />
              </Field>
              <Field name="agreementRef" label="Số thoả thuận / hợp đồng (tuỳ chọn)">
                <Input value={agreementRef} maxLength={80} placeholder="VD: HD-CM-01" onChange={(e) => setAgreementRef(e.target.value)} />
              </Field>
            </div>
            <div className="op-form__row">
              <Field name="minWeightG" label="Cỡ cua đầu vào tối thiểu (tuỳ chọn)" error={weightRangeError}>
                <NumberInput unit="g" max={5000} value={minWeightG} onChange={setMinWeightG} />
              </Field>
              <Field name="maxWeightG" label="Cỡ cua đầu vào tối đa (tuỳ chọn)">
                <NumberInput unit="g" max={5000} value={maxWeightG} onChange={setMaxWeightG} />
              </Field>
            </div>
          </>
        )}
        <Field name="expectedDeliveryDate" label="Ngày giao dự kiến" required error={deliveryError}>
          <Input type="date" min={minDelivery} max={maxDelivery} value={expectedDeliveryDate} onChange={(e) => setExpectedDeliveryDate(e.target.value)} />
        </Field>
      </OpConfirm>
      {addingSupplier && (
        <QuickAddPartnerDialog
          endpoint="/api/parties/external"
          roleType="Supplier"
          title="Đề nghị thêm nhà cung cấp"
          confirmLabel="Gửi đề nghị"
          note="Nhà cung cấp mới sẽ chờ Admin xác minh trước khi dùng để lập đơn, và không cần tạo tài khoản CrabShare (BR-016)."
          onClose={() => setAddingSupplier(false)}
          onCreated={(party) => {
            if (party.verificationStatus === 'Verified') {
              setExtraSuppliers((old) => (old.some((p) => p.partyId === party.partyId) ? old : [...old, party]))
              setSupplierPartyId(String(party.partyId))
              setPendingSupplierNote(null)
            } else {
              setPendingSupplierNote(`Đã gửi đề nghị xác minh nhà cung cấp ${party.legalName} tới Admin (BR-016). Sau khi Admin duyệt, nhà cung cấp sẽ hiện trong danh sách chọn.`)
            }
          }}
        />
      )}
    </>
  )
}

function CloseOrderDialog({ order, onClose }: { order: ProcurementOrderResponse; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const isPartial = order.receivedCount > 0
  const closeOrder = useSend<ProcurementOrderResponse, ReceiptCancelRequest>('post', `/api/procurement-orders/${encodeURIComponent(order.poNo)}/close`, {
    success: isPartial ? 'Đã chốt thiếu đơn mua nguồn và trả lại hạn mức.' : 'Đã huỷ đơn mua nguồn.',
    onSuccess: onClose,
    quietError: true,
  })
  return (
    <OpConfirm
      title={isPartial ? 'Chốt thiếu đơn mua nguồn' : 'Huỷ đơn mua nguồn'}
      sub={`${shortCode(order.poNo)} · ${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con`}
      confirmLabel={isPartial ? 'Xác nhận chốt thiếu' : 'Xác nhận huỷ đơn'}
      pending={closeOrder.isPending}
      error={closeOrder.error}
      onClose={onClose}
      onConfirm={() => closeOrder.mutate({ reason: reason.trim() || null })}
    >
      <OpNote tone="info">
        {isPartial
          ? `Đóng đơn theo ${order.receivedCount} con đã nhận đạt và mở lại hạn mức ${order.quantity - order.receivedCount} con còn thiếu để đặt mua ở nhà cung cấp khác.`
          : `Huỷ đơn chưa nhận con nào và trả lại ${order.quantity} con vào hạn mức đặt mua của lô.`}
      </OpNote>
      <Field name="reason" label="Lý do">
        <Input value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} placeholder={isPartial ? 'VD: Vựa hết hàng giao bù phần thiếu' : 'VD: Đổi sang nhà cung cấp khác'} />
      </Field>
    </OpConfirm>
  )
}

const ORIGIN_REGIONS = [
  'Năm Căn, Cà Mau',
  'Đầm Dơi, Cà Mau',
  'Ngọc Hiển, Cà Mau',
  'Cái Nước, Cà Mau',
  'Thới Bình, Cà Mau',
  'Bạc Liêu',
  'Cần Giờ, TP.HCM',
  'Kiên Giang',
]

const RESCHEDULE_REASONS: Array<{ code: 'SupplierRescheduled' | 'TransportDelayed' | 'FarmNotReady' | 'Other'; label: string }> = [
  { code: 'SupplierRescheduled', label: 'Vựa đổi giờ' },
  { code: 'TransportDelayed', label: 'Xe giao trễ' },
  { code: 'FarmNotReady', label: 'Trại chưa sẵn sàng' },
  { code: 'Other', label: 'Khác' },
]

function slotStartMs(dateStr: string, slotCode: string): number | null {
  const hourMap: Record<string, number> = { S06_08: 6, S08_10: 8, S10_12: 10, S14_16: 14, S16_18: 16 }
  const h = hourMap[slotCode]
  if (h === undefined || !dateStr) return null
  return Date.parse(`${dateStr}T${String(h).padStart(2, '0')}:00:00+07:00`)
}

function ScheduleDialog({ order, isReplacement, onDone, onClose }: {
  order: ProcurementOrderResponse
  isReplacement: boolean
  onDone: () => void
  onClose: () => void
}) {
  const queryClient = useQueryClient()
  const defaultDate = isReplacement && order.schedulePurpose !== 'Replacement'
    ? todayIso()
    : (order.scheduledDate ?? order.expectedDeliveryDate ?? todayIso())
  const [date, setDate] = useState(defaultDate)
  const [slotCode, setSlotCode] = useState(order.scheduledSlotCode ?? '')
  const [reasonCode, setReasonCode] = useState<'SupplierRescheduled' | 'TransportDelayed' | 'FarmNotReady' | 'Other' | ''>('')
  const [customReason, setCustomReason] = useState('')
  const [localNowMs] = useState(() => Date.now())
  const idemRef = useRef<string>(
    typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? `sched-${order.poNo}-${crypto.randomUUID()}`
      : `sched-${order.poNo}-${Date.now()}`,
  )

  const slotsQuery = useGet<ScheduleSlotsResponse>(
    `/api/procurement-orders/${encodeURIComponent(order.poNo)}/schedule-slots?date=${encodeURIComponent(date)}`,
    undefined,
    { retry: false },
  )
  const slots = slotsQuery.data?.slots ?? []
  const selectedSlot = slots.some((s) => s.slotCode === slotCode && s.available) ? slotCode : ''
  const oldSlotUnavailable = Boolean(slotCode && slots.length > 0 && !selectedSlot)
  const samePurpose = (order.schedulePurpose ?? 'Initial') === (isReplacement ? 'Replacement' : 'Initial')
  const isConfirmedReschedule = samePurpose && order.scheduleStatus === 'Confirmed'
  const unchanged = samePurpose && Boolean(order.scheduleStatus) && date === order.scheduledDate && selectedSlot === order.scheduledSlotCode
  const hasPendingProposal = order.pendingScheduleStatus === 'PendingQcResponse'
  const usedReschedule = isConfirmedReschedule && (order.operatorRescheduleCount ?? 0) >= 1
  const oldStart = order.scheduledDate && order.scheduledSlotCode ? slotStartMs(order.scheduledDate, order.scheduledSlotCode) : null
  const newStart = selectedSlot ? slotStartMs(date, selectedSlot) : null
  const tooCloseLead = isConfirmedReschedule && (
    (oldStart !== null && oldStart - localNowMs < 2 * 3600_000)
    || (newStart !== null && newStart - localNowMs < 2 * 3600_000)
  )
  const reasonOk = !isConfirmedReschedule
    || (reasonCode !== '' && (reasonCode !== 'Other' || customReason.trim().length >= 3))

  const save = useMutation({
    mutationFn: async () => {
      const body: ScheduleProcurementOrderRequest = {
        scheduledDate: date,
        scheduledSlotCode: selectedSlot,
        expectedScheduleVersion: order.scheduleVersion ?? 0,
        ...(isConfirmedReschedule && reasonCode ? { reasonCode } : {}),
        ...(reasonCode === 'Other' && customReason.trim() ? { reason: customReason.trim() } : {}),
        idempotencyKey: idemRef.current,
      }
      return (await http.post<ProcurementOrderResponse>(
        `/api/procurement-orders/${encodeURIComponent(order.poNo)}/schedule`,
        body,
        { headers: { 'Idempotency-Key': idemRef.current } },
      )).data
    },
    onSuccess: (updated) => {
      if (updated.pendingScheduleStatus === 'PendingQcResponse') {
        toast(`Đã gửi đề nghị đổi sang ${formatDate(updated.pendingScheduleDate)} · ${updated.pendingScheduleSlotLabel ?? ''}. Lịch cũ vẫn giữ nguyên chờ QC duyệt.`)
      } else {
        toast(updated.scheduleStatus === 'PendingQcResponse'
          ? `Đã đặt lịch ${formatDate(updated.scheduledDate)} · ${updated.scheduledSlotLabel ?? ''} — chờ QC xác nhận.`
          : 'Đã cập nhật lịch, đang chờ Admin bố trí QC trống lịch.')
      }
      onDone()
    },
  })

  const retryAssign = useMutation({
    mutationFn: async () => (await http.post<ProcurementOrderResponse>(
      `/api/procurement-orders/${encodeURIComponent(order.poNo)}/schedule/retry-assign`,
    )).data,
    onSuccess: (updated) => {
      toast(updated.scheduleStatus === 'PendingQcResponse'
        ? 'Đã tìm thấy QC trống lịch và gửi yêu cầu nhận lịch.'
        : 'Hiện vẫn chưa có QC trống lịch cho khung giờ này.')
      void queryClient.invalidateQueries()
      onDone()
    },
  })

  const cancelPending = useMutation({
    mutationFn: async () => (await http.post<ProcurementOrderResponse>(
      `/api/procurement-orders/${encodeURIComponent(order.poNo)}/schedule/cancel-pending`,
    )).data,
    onSuccess: () => {
      toast('Đã huỷ đề nghị đổi lịch; lịch đã chốt cũ vẫn được giữ nguyên.')
      void queryClient.invalidateQueries()
      onDone()
    },
  })

  const deadlineDisplay = slotsQuery.data?.replacementDueAt ?? (order.shortageIncidentStatus === 'AdminLateApproved' ? order.lateDeliveryDueAt : order.replacementDueAt)
  const submitDisabled = !date || !selectedSlot || unchanged || hasPendingProposal || usedReschedule
    || Boolean(order.scheduleArrivedAt) || tooCloseLead || !reasonOk || save.isPending

  return (
    <OpConfirm
      title={isReplacement ? 'Đặt / Đổi lịch kiểm giao bù' : (order.scheduleStatus ? 'Đề nghị đổi lịch kiểm đầu vào' : 'Đặt lịch hẹn kiểm đầu vào')}
      sub={`${shortCode(order.poNo)} · ${order.supplierName}${order.scheduleSiteName ? ` · ${order.scheduleSiteName}` : ''}`}
      confirmLabel={isConfirmedReschedule ? 'Gửi đề nghị đổi lịch' : 'Lưu lịch hẹn QC'}
      pending={save.isPending}
      error={save.error ?? retryAssign.error ?? cancelPending.error}
      disabled={submitDisabled}
      onClose={onClose}
      onConfirm={() => save.mutate()}
    >
      {order.scheduledDate && order.scheduleStatus && (
        <OpNote tone={order.scheduleStatus === 'Confirmed' ? 'ok' : 'info'}>
          <b>Lịch hiện tại:</b> {formatDate(order.scheduledDate)} · {order.scheduledSlotLabel ?? order.scheduledSlotCode}{' '}
          ({label('scheduleStatus', order.scheduleStatus)})
          {order.scheduleArrivedAt && ` · QC đã có mặt lúc ${formatDateTime(order.scheduleArrivedAt)}`}
        </OpNote>
      )}
      {isReplacement && deadlineDisplay && (
        <OpNote tone="warn">
          Hạn chót giao bù: <b>{formatDateTime(deadlineDisplay)}</b>. Chỉ chọn được các khung giờ kết thúc trước hoặc đúng hạn này.
        </OpNote>
      )}
      {hasPendingProposal && (
        <OpNote tone="info">
          Đang chờ QC duyệt đổi sang <b>{formatDate(order.pendingScheduleDate)} · {order.pendingScheduleSlotLabel ?? order.pendingScheduleSlotCode}</b>
          {order.pendingScheduleExpiresAt ? ` (hết hạn ${formatDateTime(order.pendingScheduleExpiresAt)})` : ''}.
          <div style={{ marginTop: 8 }}>
            <OpBtn type="button" sm variant="outline" disabled={cancelPending.isPending} onClick={() => cancelPending.mutate()}>
              Huỷ đề nghị đổi lịch
            </OpBtn>
          </div>
        </OpNote>
      )}
      {samePurpose && order.scheduleStatus === 'WaitingForQc' && (
        <OpNote tone={order.scheduleWaitingReason === 'MaxAttemptsReached' || order.scheduleWaitingReason === 'UrgentWindow' ? 'danger' : 'warn'}>
          {order.scheduleWaitingDetail || 'Khung giờ hiện tại chưa có QC trống. Bạn có thể chọn khung giờ khác bên dưới hoặc chờ Admin bố trí.'}
          {order.scheduleWaitingReason !== 'MaxAttemptsReached'
            && order.scheduleWaitingReason !== 'UrgentWindow'
            && order.scheduleWaitingReason !== 'InsufficientBusinessTime' && (
            <div style={{ marginTop: 8 }}>
              <OpBtn type="button" sm variant="outline" disabled={retryAssign.isPending} onClick={() => retryAssign.mutate()}>
                Thử phân QC lại
              </OpBtn>
            </div>
          )}
        </OpNote>
      )}
      {usedReschedule && !hasPendingProposal && (
        <OpNote tone="danger">
          Lượt giao này đã sử dụng 1 lần tự đề nghị đổi lịch sau khi QC xác nhận. Nếu có phát sinh ngoài dự kiến, hãy dùng nút <b>Báo sự cố</b>.
        </OpNote>
      )}
      {tooCloseLead && !usedReschedule && (
        <OpNote tone="danger">
          Cần đề nghị đổi lịch trước tối thiểu 2 giờ so với cả lịch cũ và lịch mới. Trường hợp cận giờ hãy dùng nút <b>Báo sự cố</b>.
        </OpNote>
      )}
      <Field name="scheduledDate" label="Ngày nhận cua" required>
        <Input
          type="date"
          min={todayIso()}
          max={!isReplacement && slotsQuery.data?.priceValidUntil ? slotsQuery.data.priceValidUntil : undefined}
          value={date}
          onChange={(e) => { setDate(e.target.value); setSlotCode('') }}
        />
      </Field>
      <Field name="scheduledSlotCode" label="Khung giờ kiểm đầu vào (giờ VN)" required hint="Hệ thống tự phân QC đủ điều kiện và trống lịch; không chọn trực tiếp người kiểm">
        {slots.length > 0 ? (
          <>
            <RadioCards<string>
              value={selectedSlot}
              onChange={setSlotCode}
              options={slots.map((s) => ({
                value: s.slotCode,
                label: s.available ? s.label : `${s.label} (${s.unavailableReason ?? 'Hết QC'})`,
                disabled: !s.available,
              }))}
            />
            {oldSlotUnavailable && (
              <small className="op-danger">Khung giờ trước đó không còn khả dụng trong ngày này; vui lòng chọn khung giờ trống.</small>
            )}
          </>
        ) : (
          <OpNote tone="info">Đang kiểm tra khung giờ khả dụng...</OpNote>
        )}
      </Field>
      {isConfirmedReschedule && (
        <>
          <Field name="reasonCode" label="Lý do đổi lịch" required>
            <RadioCards<'SupplierRescheduled' | 'TransportDelayed' | 'FarmNotReady' | 'Other' | ''>
              value={reasonCode}
              onChange={setReasonCode}
              options={RESCHEDULE_REASONS.map((r) => ({ value: r.code, label: r.label }))}
            />
          </Field>
          {reasonCode === 'Other' && (
            <Field name="reason" label="Mô tả lý do khác" required hint="Ít nhất 3 ký tự">
              <Input value={customReason} maxLength={300} placeholder="Ghi rõ lý do đổi giờ..." onChange={(e) => setCustomReason(e.target.value)} />
            </Field>
          )}
        </>
      )}
    </OpConfirm>
  )
}

function ScheduleIncidentDialog({ order, onDone, onClose }: {
  order: ProcurementOrderResponse
  onDone: () => void
  onClose: () => void
}) {
  const [incidentKind, setIncidentKind] = useState<'QcNoShow' | 'GoodsArrivedQcAbsent' | 'SupplierNoShow'>('GoodsArrivedQcAbsent')
  const [reason, setReason] = useState('')
  const submit = useMutation({
    mutationFn: async () => {
      const body: ReportScheduleIncidentRequest = { incidentKind, reason: reason.trim() }
      return (await http.post<ProcurementOrderResponse>(
        `/api/procurement-orders/${encodeURIComponent(order.poNo)}/schedule-incident`,
        body,
      )).data
    },
    onSuccess: () => {
      toast('Đã ghi nhận sự cố theo giờ máy chủ và báo Admin xử lý.')
      onDone()
    },
  })

  return (
    <OpConfirm
      title="Báo sự cố lịch kiểm đầu vào"
      sub={`${shortCode(order.poNo)}${order.scheduledDate ? ` · ${formatDate(order.scheduledDate)} ${order.scheduledSlotLabel ?? ''}` : ''}`}
      confirmLabel="Gửi báo cáo sự cố"
      variant="danger"
      pending={submit.isPending}
      error={submit.error}
      disabled={reason.trim().length < 5}
      onClose={onClose}
      onConfirm={() => submit.mutate()}
    >
      <OpNote tone="warn">
        Khi QC vắng hoặc không tới kịp, lần kiểm đầu vào đầu tiên không tự chuyển sang kiểm từ xa và không tính hết hạn giao bù; Admin sẽ bố trí QC thay thế.
      </OpNote>
      <Field name="incidentKind" label="Tình huống sự cố" required>
        <Select value={incidentKind} onChange={(e) => setIncidentKind(e.target.value as typeof incidentKind)}>
          <option value="GoodsArrivedQcAbsent">Cua đã tới trại nhưng QC chưa có mặt</option>
          <option value="QcNoShow">Quá giờ hẹn nhưng QC không tới</option>
          <option value="SupplierNoShow">Nhà cung cấp không giao hàng theo lịch</option>
        </Select>
      </Field>
      <Field name="reason" label="Mô tả cụ thể" required hint="Ít nhất 5 ký tự">
        <TextArea rows={3} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Ghi rõ tình trạng hàng đang chờ hoặc trao đổi với vựa..." />
      </Field>
    </OpConfirm>
  )
}

function ReceiptDialog({ order, isCreditA1, isSingleSupplierV2, maxCount, usableBoxes, remoteQuota, onCreated, onClose }: {
  order: ProcurementOrderResponse
  isCreditA1: boolean
  isSingleSupplierV2: boolean
  maxCount: number
  usableBoxes?: number | null
  remoteQuota: RemoteIntakeQuotaResponse | null
  onCreated: (receipt: GoodsReceiptResponse) => void
  onClose: () => void
}) {
  const isReplacement = isSingleSupplierV2 && (order.shortageCount ?? 0) > 0 && !!order.shortageStartedAt
  const hasConfirmedReplacementSchedule = isReplacement && order.scheduleStatus === 'Confirmed' && order.schedulePurpose === 'Replacement'
  const defaultRemote = isSingleSupplierV2
    ? (isReplacement && !!remoteQuota?.eligible && maxCount > 0 && maxCount <= remoteQuota.remoteRemaining)
    : false
  const [inspectionMode, setInspectionMode] = useState<'OnSite' | 'Remote'>(defaultRemote ? 'Remote' : 'OnSite')
  const [originRegion, setOriginRegion] = useState(() => (isReplacement && order.lastOriginRegion ? order.lastOriginRegion : ''))
  const [handoverRef, setHandoverRef] = useState('')
  const [harvestedOn, setHarvestedOn] = useState(isSingleSupplierV2 ? '' : todayIso())
  const [declaredCount, setDeclaredCount] = useState<number | null>(
    defaultRemote ? Math.min(maxCount, remoteQuota?.maxPerReceipt ?? maxCount, remoteQuota?.remoteRemaining ?? maxCount) : (maxCount > 0 ? maxCount : null),
  )
  const [declaredWeightKg, setDeclaredWeightKg] = useState<number | null>(null)
  const hasReplacementSchedule = isReplacement && order.schedulePurpose === 'Replacement'
    && (order.scheduleStatus === 'Confirmed' || order.scheduleStatus === 'PendingQcResponse' || order.scheduleStatus === 'WaitingForQc')
  const [cancelOnSiteSchedule, setCancelOnSiteSchedule] = useState(true)
  const idemRef = useRef<string>(
    typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? `gr-create-${order.poNo}-${crypto.randomUUID()}`
      : `gr-create-${order.poNo}-${Date.now()}`,
  )
  const create = useMutation({
    mutationFn: async (body: GoodsReceiptRequest) =>
      (await http.post<GoodsReceiptResponse>(
        `/api/procurement-orders/${encodeURIComponent(order.poNo)}/receipts`,
        body,
        { headers: { 'Idempotency-Key': idemRef.current } },
      )).data,
    onSuccess: (r) => {
      toast(r.inspectionMode === 'Remote'
        ? 'Đã lập phiếu kiểm đầu vào từ xa. Tự cân và chụp ảnh rồi gửi QC duyệt.'
        : 'Đã lập phiếu nhận hàng. QC giữ lịch đang mở kiểm đầu vào.')
      onCreated(r)
    },
  })

  const remoteMax = remoteQuota ? Math.min(maxCount, remoteQuota.maxPerReceipt, remoteQuota.remoteRemaining) : maxCount
  const effectiveMax = inspectionMode === 'Remote' ? remoteMax : maxCount
  const changeMode = (nextMode: 'OnSite' | 'Remote') => {
    setInspectionMode(nextMode)
    if (nextMode === 'Remote') {
      if (declaredCount === maxCount || (declaredCount !== null && declaredCount > remoteMax)) {
        setDeclaredCount(remoteMax > 0 ? remoteMax : null)
      }
    } else if (declaredCount === remoteMax) {
      setDeclaredCount(maxCount > 0 ? maxCount : null)
    }
  }
  const submitting = create.isPending || create.isSuccess
  const noneLeft = !submitting && effectiveMax <= 0
  const overLimit = !submitting && !noneLeft && declaredCount !== null && declaredCount > effectiveMax
  const avgDeclaredG = !isSingleSupplierV2 && !submitting && declaredCount && declaredCount > 0 && declaredWeightKg && declaredWeightKg > 0
    ? Math.round((declaredWeightKg * 1000) / declaredCount)
    : null
  const weightError = !isSingleSupplierV2 && avgDeclaredG !== null && (avgDeclaredG < 80 || avgDeclaredG > 1500)
    ? `Bình quân ${num(avgDeclaredG)} g/con nằm ngoài khoảng hợp lý 80 – 1.500 g/con (kiểm tra lại đơn vị kg)`
    : undefined
  const lackBoxes = !submitting && usableBoxes !== null && usableBoxes !== undefined && declaredCount !== null && declaredCount > usableBoxes
  const maxHarvest = todayIso()
  const minHarvest = daysAgoIso(7)
  const harvestedError = !harvestedOn
    ? 'Vui lòng chọn ngày thu hoạch theo khai báo của vựa'
    : harvestedOn > maxHarvest
      ? 'Ngày thu hoạch không được ở tương lai'
      : harvestedOn < minHarvest
        ? 'Ngày thu hoạch phải trong vòng 7 ngày gần nhất'
        : undefined
  const missingOrigin = (isCreditA1 || isSingleSupplierV2) && !originRegion.trim()
  const missingScheduleForOnSite = isSingleSupplierV2 && inspectionMode === 'OnSite' && (
    isReplacement ? !hasConfirmedReplacementSchedule : (order.scheduleStatus !== 'Confirmed' || (order.schedulePurpose ?? 'Initial') !== 'Initial')
  )
  const v1NeedsWeight = !isSingleSupplierV2 && !declaredWeightKg
  const missingDate = !harvestedOn

  return (
    <OpConfirm
      title={isReplacement ? `Nhận giao bù · ${maxCount} con` : 'Nhận cua'}
      sub={submitting
        ? `${shortCode(order.poNo)} · ${order.supplierName} · Đặt ${order.quantity} · Đạt ${order.receivedCount}`
        : `${shortCode(order.poNo)} · ${order.supplierName}${order.scheduledDate ? ` · ${formatDate(order.scheduledDate)}${order.scheduledSlotLabel ? ` (${order.scheduledSlotLabel})` : ''}` : ''} · Đặt ${order.quantity} · Đã đạt ${order.receivedCount} · Còn thiếu ${maxCount}`}
      confirmLabel="Lập phiếu nhận"
      pending={create.isPending}
      error={create.error}
      disabled={missingOrigin || missingDate || Boolean(harvestedError) || Boolean(weightError) || !declaredCount || v1NeedsWeight || noneLeft || overLimit || missingScheduleForOnSite}
      onClose={onClose}
      onConfirm={() => create.mutate({
        ...(originRegion.trim() ? { originRegion: originRegion.trim() } : {}),
        ...(!isSingleSupplierV2 && handoverRef.trim() ? { handoverRef: handoverRef.trim() } : {}),
        harvestedOn,
        declaredSpecies: 'Scylla paramamosain',
        declaredCount: declaredCount ?? 0,
        ...(!isSingleSupplierV2 ? { declaredWeightKg: declaredWeightKg ?? 0 } : {}),
        inspectionMode,
        idempotencyKey: idemRef.current,
        ...(isSingleSupplierV2 && inspectionMode === 'Remote' && hasReplacementSchedule && (declaredCount ?? 0) >= maxCount
          ? { cancelExistingOnSiteSchedule: cancelOnSiteSchedule }
          : {}),
      })}
    >
      {isSingleSupplierV2 ? (
        <>
          {!isReplacement ? (
            <OpNote tone="ok">
              <b>Kiểm trực tiếp tại trại</b>
              {order.scheduledDate ? ` · ${formatDate(order.scheduledDate)}${order.scheduledSlotLabel ? ` · ${order.scheduledSlotLabel}` : ''}` : ''}
              {' · QC đã nhận lịch'}
            </OpNote>
          ) : (
            <>
              {remoteQuota?.eligible && hasConfirmedReplacementSchedule ? (
                <Field name="inspectionMode" label="Hình thức kiểm giao bù" required>
                  <RadioCards<'OnSite' | 'Remote'>
                    value={inspectionMode}
                    onChange={changeMode}
                    options={[
                      { value: 'Remote', label: 'Nhận giao bù · Kiểm từ xa' },
                      { value: 'OnSite', label: 'Kiểm trực tiếp tại trại' },
                    ]}
                  />
                </Field>
              ) : (
                <OpNote tone={missingScheduleForOnSite ? 'warn' : 'info'}>
                  {remoteQuota?.eligible
                    ? <><b>Nhận giao bù · Kiểm từ xa</b> (hạn mức còn {remoteQuota.remoteRemaining}/{remoteQuota.batchRemoteCap} con)</>
                    : hasConfirmedReplacementSchedule
                      ? <><b>Kiểm trực tiếp tại trại</b> · Lịch giao bù {formatDate(order.scheduledDate)}{order.scheduledSlotLabel ? ` · ${order.scheduledSlotLabel}` : ''} · QC đã nhận lịch</>
                      : (remoteQuota?.blockedReason
                        ? `${remoteQuota.blockedReason} Hãy đặt lịch hẹn QC kiểm trực tiếp giao bù trước khi lập phiếu.`
                        : 'Cần đặt lịch hẹn QC kiểm trực tiếp cho phần giao bù trước khi lập phiếu.')}
                </OpNote>
              )}
            </>
          )}

          <datalist id="crabshare-vn-regions">
            {ORIGIN_REGIONS.map((reg) => <option key={reg} value={reg} />)}
          </datalist>
          <Field name="originRegion" label="Vùng thu hoạch" required hint="Ghi đúng vùng khai thác theo khai báo của vựa (không nhập tên trại hay tên vựa)">
            <Input
              list="crabshare-vn-regions"
              value={originRegion}
              maxLength={150}
              placeholder="VD: Năm Căn, Cà Mau"
              onChange={(e) => setOriginRegion(e.target.value)}
            />
          </Field>
          <div className="op-form__row">
            <Field name="declaredCount"
              label="Số con thực giao"
              required
              hint={!submitting && !noneLeft ? `Còn được nhận tối đa ${effectiveMax} con` : undefined}
              error={overLimit
                ? (inspectionMode === 'Remote' ? `Không vượt quá ${effectiveMax} con cho phép kiểm từ xa` : `Không vượt quá ${effectiveMax} con còn thiếu của đơn`)
                : undefined}
            >
              <NumberInput unit="con" max={100000} value={declaredCount} onChange={setDeclaredCount} />
            </Field>
            <Field name="harvestedOn" label="Ngày thu hoạch" required hint="Trong vòng 7 ngày gần nhất (không tự điền hôm nay)" error={harvestedOn ? harvestedError : undefined}>
              <Input type="date" min={minHarvest} max={maxHarvest} value={harvestedOn} onChange={(e) => setHarvestedOn(e.target.value)} />
            </Field>
          </div>
          {lackBoxes && (
            <OpNote tone="warn">
              Trại hiện chỉ còn {usableBoxes} hộp trống khả dụng cho lô này (không đủ {declaredCount} con).
            </OpNote>
          )}
          {inspectionMode === 'Remote' && (
            <OpNote tone="info">
              Giao bù kiểm từ xa: tự cân trên GradeAI (hoặc cân ngoài kèm ảnh chụp trực tiếp trong app thấy rõ cua, đủ 2 càng, số cân và GPS tại trại), thả tạm hộp rồi gửi QC duyệt trong {remoteQuota?.slaHours ?? 24} giờ.
            </OpNote>
          )}
          {inspectionMode === 'Remote' && hasReplacementSchedule && (
            <OpNote tone={declaredCount !== null && declaredCount >= maxCount ? 'warn' : 'info'}>
              {declaredCount !== null && declaredCount >= maxCount ? (
                <label style={{ display: 'flex', gap: 8, alignItems: 'flex-start', cursor: 'pointer' }}>
                  <input
                    type="checkbox"
                    checked={cancelOnSiteSchedule}
                    onChange={(e) => setCancelOnSiteSchedule(e.target.checked)}
                    style={{ marginTop: 3 }}
                  />
                  <span>
                    Huỷ lịch kiểm trực tiếp đã đặt ({formatDate(order.scheduledDate)}{order.scheduledSlotLabel ? ` · ${order.scheduledSlotLabel}` : ''}) vì đã chuyển sang kiểm từ xa toàn bộ {maxCount} con còn thiếu.
                  </span>
                </label>
              ) : (
                <>Đang giữ lịch kiểm trực tiếp ({formatDate(order.scheduledDate)}{order.scheduledSlotLabel ? ` · ${order.scheduledSlotLabel}` : ''}) cho phần cua còn thiếu sau phiếu từ xa này.</>
              )}
            </OpNote>
          )}
        </>
      ) : (
        <>
          <Field name="inspectionMode" label="Chế độ kiểm đầu vào" required>
            <RadioCards<'OnSite' | 'Remote'>
              value={inspectionMode}
              onChange={changeMode}
              options={[
                { value: 'OnSite', label: 'Kiểm trực tiếp' },
                { value: 'Remote', label: 'Kiểm từ xa', disabled: !remoteQuota?.eligible },
              ]}
            />
          </Field>
          {isCreditA1 && (
            <div className="op-form__row">
              <Field name="originRegion" label="Vùng xuất xứ cua" required hint="Ghi rõ vùng thu hoạch (khác với tên vựa bán)">
                <Input
                  value={originRegion}
                  maxLength={120}
                  placeholder="VD: Năm Căn, Cà Mau"
                  onChange={(e) => setOriginRegion(e.target.value)}
                />
              </Field>
              <Field name="handoverRef" label="Mã biên nhận giao hàng (tuỳ chọn)">
                <Input
                  value={handoverRef}
                  maxLength={80}
                  placeholder="VD: BG-2026-01"
                  onChange={(e) => setHandoverRef(e.target.value)}
                />
              </Field>
            </div>
          )}
          {order.receivedCount > 0 && maxCount > 0 && (
            <OpNote tone="info">
              Phiếu nhận bù cho tối đa {maxCount} con còn thiếu trên đơn {shortCode(order.poNo)}.
            </OpNote>
          )}
          {inspectionMode === 'Remote' && (
            <OpNote tone="info">
              Dành cho phiếu nhỏ lẻ / bổ sung sau khi đã kiểm OnSite đạt chuẩn: tự cân trên GradeAI (hoặc cân ngoài kèm ảnh chụp trực tiếp trong app thấy rõ cua, đủ 2 càng, số cân và GPS tại trại), thả tạm hộp rồi gửi QC duyệt trong {remoteQuota?.slaHours ?? 24} giờ.
            </OpNote>
          )}
          {noneLeft && (
            <OpNote tone="info">
              {inspectionMode === 'Remote' && remoteQuota && !remoteQuota.eligible
                ? (remoteQuota.blockedReason ?? 'Không còn hạn mức kiểm từ xa.')
                : 'Đơn đang có phiếu chờ kiểm đủ số con còn lại; hãy hoàn tất kiểm trước khi lập phiếu mới.'}
            </OpNote>
          )}
          {lackBoxes && (
            <OpNote tone="warn">
              Trại hiện chỉ còn {usableBoxes} hộp trống khả dụng cho lô này (không đủ {declaredCount} con).
            </OpNote>
          )}
          <div className="op-form__row">
            <Field name="declaredCount"
              label="Số con"
              required
              hint={!submitting && !noneLeft ? `Tối đa ${effectiveMax} con` : undefined}
              error={overLimit
                ? (inspectionMode === 'Remote' ? `Không vượt quá ${effectiveMax} con cho phép kiểm từ xa` : `Không vượt quá ${effectiveMax} con còn lại của đơn`)
                : undefined}
            >
              <NumberInput unit="con" max={100000} value={declaredCount} onChange={setDeclaredCount} />
            </Field>
            <Field name="declaredWeightKg"
              label="Khối lượng"
              required
              hint={avgDeclaredG !== null && !weightError ? `Bình quân ~${num(avgDeclaredG)} g/con` : undefined}
              error={weightError}
            >
              <DecimalInput unit="kg" value={declaredWeightKg} onChange={setDeclaredWeightKg} />
            </Field>
          </div>
          <Field name="harvestedOn" label="Ngày thu" required error={harvestedError}>
            <Input type="date" min={minHarvest} max={maxHarvest} value={harvestedOn} onChange={(e) => setHarvestedOn(e.target.value)} />
          </Field>
        </>
      )}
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
  const leftNow = Math.max(0, (rData?.declaredCount ?? 0) - (rData?.acceptedCount ?? 0))

  const [weightMode, setWeightMode] = useState<'external' | 'gradeai'>('external')
  const [weightG, setWeightG] = useState<number | null>(null)
  const [tareWeightG, setTareWeightG] = useState<number | null>(null)
  const [intakePhoto, setIntakePhoto] = useState<File | null>(null)
  const [slotCode, setSlotCode] = useState('')
  const [species, setSpecies] = useState('Scylla paramamosain')
  const [checks, setChecks] = useState(ALL_REMOTE_PASS)
  const [crabNote, setCrabNote] = useState('')
  const [shortReason, setShortReason] = useState('')
  const [retakePhoto, setRetakePhoto] = useState<File | null>(null)
  const [retakeUploaded, setRetakeUploaded] = useState(false)
  const uploadPhoto = usePhotoUpload()
  const uploadRetake = useAction(async () => {
    await uploadPhoto({ batchCode, goodsReceiptNo: receiptNo, retake: true, image: retakePhoto })
    setRetakePhoto(null)
    setRetakeUploaded(true)
  }, { success: 'Đã tải ảnh chụp lại mới. Hãy bấm Gửi QC duyệt lại.' })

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
      tareWeightG: tareWeightG && tareWeightG > 0 ? tareWeightG : null,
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
      setTareWeightG(null)
      setIntakePhoto(null)
      setSlotCode('')
      setChecks(ALL_REMOTE_PASS)
      setCrabNote('')
      void receipt.refetch()
      void inspections.refetch()
    },
  })

  const submitRemote = useSend<GoodsReceiptResponse, SubmitRemoteReceiptRequest | undefined>('post', `${path}/submit-remote`, {
    success: 'Đã gửi phiếu kiểm từ xa lên QC / Kiểm định viên duyệt.',
    onSuccess: () => {
      setShortReason('')
      setRetakeUploaded(false)
      void receipt.refetch()
    },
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
    <OpModal title="Phiếu nhận hàng" sub={shortCode(receiptNo)} wide={isRemote} onClose={onClose}>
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
                  sub={shortCode(r.receiptNo)}
                  confirmLabel="Huỷ phiếu"
                  variant="danger"
                  pending={cancelReceipt.isPending}
                  error={cancelReceipt.error}
                  onConfirm={() => cancelReceipt.mutate({ reason: cancelReason.trim() || null })}
                  onClose={() => { cancelReceipt.reset(); setCancelling(false) }}
                >
                  <OpNote tone="info">Chỉ huỷ được khi chưa kiểm con nào. Số con của phiếu được trả về hạn mức đơn mua và Lô.</OpNote>
                  <Field name="reason" label="Lý do huỷ (tuỳ chọn)">
                    <TextArea rows={2} maxLength={300} value={cancelReason} onChange={(e) => setCancelReason(e.target.value)} placeholder="Ví dụ: nhập nhầm số con / nhà cung cấp dời lịch giao" />
                  </Field>
                </OpConfirm>
              )}

              {r.inspectionMode === 'Remote' && (r.status === 'Inspecting' || r.status === 'Flagged') && (
                <div className="op-panel" style={{ padding: 14 }}>
                  <div className="op-stack">
                    {r.remoteListLockedAt && (
                      <OpNote tone="info">
                        Danh sách cua của phiếu đã được chốt khi gửi duyệt ({formatDateTime(r.remoteListLockedAt)}). Nếu bị gắn cờ, chỉ bổ sung ảnh chụp lại theo yêu cầu của QC.
                      </OpNote>
                    )}
                    {r.status === 'Flagged' && r.remoteFlagReason && (
                      <div className="op-inline" style={{ gap: 8 }}>
                        <StatusBadge kind="remoteFlagReason" value={r.remoteFlagReason} />
                        {r.remoteReviewDueAt && <small className="rd-muted">SLA: {formatDateTime(r.remoteReviewDueAt)}</small>}
                      </div>
                    )}
                    {r.status === 'Flagged' && r.remoteFlagReason === 'OnSiteRequired' && (
                      <OpNote tone="warn">
                        Phiếu đã chuyển sang kiểm tra thực địa tại trại; vui lòng chờ QC tới trại lập biên bản kiểm tra trước khi hoàn tất duyệt phiếu.
                      </OpNote>
                    )}
                    {r.status === 'Flagged' && r.remoteFlagReason === 'RetakeRequired' && (
                      <div className="op-stack" style={{ paddingTop: 10, borderTop: '1px solid var(--line)' }}>
                        <b>Chụp lại ảnh mới theo yêu cầu của QC</b>
                        <OpPhoto value={retakePhoto} onChange={setRetakePhoto} label="Ảnh chụp lại mới (khác ảnh cũ)" />
                        <ErrorNote error={uploadRetake.error} />
                        {retakeUploaded && <OpNote tone="ok">Đã tải ảnh chụp lại mới — bấm Gửi QC duyệt lại bên dưới.</OpNote>}
                        <div>
                          <OpBtn
                            type="button"
                            sm
                            variant="outline"
                            disabled={!retakePhoto || uploadRetake.isPending}
                            onClick={() => uploadRetake.mutate()}
                          >
                            {uploadRetake.isPending ? 'Đang tải…' : 'Tải ảnh chụp lại'}
                          </OpBtn>
                        </div>
                      </div>
                    )}
                    {!r.remoteListLockedAt && left > 0 ? (
                      <FormErrors error={recordCrab.error}>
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
                          <div className="op-form__row">
                            <Field name="weightG" label="Khối lượng cân ngoài (gram)" required>
                              <DecimalInput unit="g" value={weightG} onChange={setWeightG} />
                            </Field>
                            <Field name="tareWeightG" label="Trừ dây / bì (tuỳ chọn)">
                              <DecimalInput unit="g" value={tareWeightG} onChange={setTareWeightG} />
                            </Field>
                          </div>
                        ) : (
                          <>
                            <OpNote tone={reading ? 'ok' : 'info'}>
                              {reading
                                ? `Cân GradeAI đã chốt: ${num(reading.weightG)} g`
                                : stationReading.isError
                                  ? 'Chưa lấy được số cân từ trạm GradeAI (chọn Chế độ cân nhập cua cho phiếu này tại Trạm đo).'
                                  : 'Đang chờ số cân ổn định từ trạm GradeAI…'}
                            </OpNote>
                            <Field name="tareWeightG" label="Trừ dây / bì (tuỳ chọn)">
                              <DecimalInput unit="g" value={tareWeightG} onChange={setTareWeightG} />
                            </Field>
                          </>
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
                          <Field name="slotCode" label="Xếp tạm vào hộp (tuỳ chọn — tránh cua chết khi chờ QC duyệt)">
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
                            <Field name="species" label="Loài">
                              <Input value={species} maxLength={60} onChange={(e) => setSpecies(e.target.value)} />
                            </Field>
                            <Field name="note" label="Ghi chú">
                              <Input value={crabNote} maxLength={300} onChange={(e) => setCrabNote(e.target.value)} />
                            </Field>
                          </div>
                        </OpMore>
                        <ErrorNote error={recordCrab.error} />
                        <OpBtn
                          type="button"
                          variant="primary"
                          disabled={!readyToRecord || recordCrab.isPending}
                          onClick={() => recordCrab.mutate()}
                        >
                          {recordCrab.isPending ? 'Đang ghi…' : `Ghi con thứ ${checked + 1} (chờ duyệt)`}
                        </OpBtn>
                      </FormErrors>
                    ) : (
                      <OpNote tone="ok">Đã ghi đủ {r.declaredCount}/{r.declaredCount} con cho phiếu này.</OpNote>
                    )}

                    {checked > 0 && r.remoteFlagReason !== 'OnSiteRequired' && (
                      <div className="op-stack"><FormErrors error={submitRemote.error}>
                        {!r.remoteSubmittedAt && left > 0 && (
                          <Field name="shortDeliveryReason" label={`Xác nhận giao thiếu (mới ghi ${checked}/${r.declaredCount} con) — nhập lý do`} required>
                            <Input
                              value={shortReason}
                              maxLength={300}
                              placeholder="Ví dụ: Vựa giao thực tế ít hơn khai báo..."
                              onChange={(e) => setShortReason(e.target.value)}
                            />
                          </Field>
                        )}
                        <div className="op-toolbar" style={{ justifyContent: 'space-between' }}>
                          <ErrorNote error={submitRemote.error} />
                          <OpBtn
                            type="button"
                            variant={left === 0 ? 'primary' : 'outline'}
                            disabled={submitRemote.isPending || (!r.remoteSubmittedAt && left > 0 && shortReason.trim().length < 3)}
                            onClick={() => submitRemote.mutate({
                              confirmedDeliveredCount: !r.remoteSubmittedAt && left > 0 ? checked : null,
                              shortDeliveryReason: !r.remoteSubmittedAt && left > 0 ? shortReason.trim() : null,
                              expectedSubmissionVersion: r.remoteSubmissionVersion ?? null,
                            })}
                          >
                            <Send size={15} /> {submitRemote.isPending ? 'Đang gửi…' : (r.status === 'Flagged' ? 'Gửi QC duyệt lại' : 'Gửi QC duyệt từ xa')}
                          </OpBtn>
                          {hasHolding && (
                            <Link className="op-link" to={`/operator/batches/${encodeURIComponent(batchCode)}/holding`}>
                              Sang Lưu nuôi xếp hộp & Quét dàn
                            </Link>
                          )}
                        </div>
                      </FormErrors></div>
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
                            ? <>Con <b className="op-mono">{shortCode(i.crabCode)}</b>{i.slotCode && <> · Hộp {i.slotCode}</>}</>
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
                  { label: 'Mã lô nguồn', value: <span className="op-mono">{shortCode(r.lotCode)}</span> },
                  { label: 'Đơn mua', value: <span className="op-mono">{shortCode(r.poNo)}</span> },
                  { label: 'Nhà cung cấp', value: r.supplierName || '—' },
                  { label: 'Vùng xuất xứ', value: r.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : (r.originRegion || '—') },
                  { label: 'Ngày thu', value: formatDate(r.harvestedOn) },
                  { label: 'Thực giao', value: r.declaredWeightKg != null ? `${r.declaredCount} con · ${num(r.declaredWeightKg)} kg` : `${r.declaredCount} con` },
                  { label: 'Đạt · Loại · Tịnh', value: `${r.acceptedCount} đạt · ${r.rejectedCount} loại · ${num(Number((((r.acceptedWeightExactG && r.acceptedWeightExactG > 0 ? r.acceptedWeightExactG : r.acceptedWeightG) ?? 0) / 1000).toFixed(3)), ' kg')}` },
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

function SingleSupplierConfirmCard({
  code,
  api,
  preview,
  paysDirect,
  onConfirmed,
  onReload,
}: {
  code: string
  api: string
  preview: SourcingConfirmPreviewResponse
  paysDirect: boolean
  onConfirmed: () => void
  onReload: () => void
}) {
  const queryClient = useQueryClient()
  const idemRef = useRef<string>(
    typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? `po-confirm-${code}-${crypto.randomUUID()}`
      : `po-confirm-${code}-${Date.now()}`,
  )
  const [reconfirmOpen, setReconfirmOpen] = useState(false)
  const [reconfirmFile, setReconfirmFile] = useState<File | null>(null)
  const [reconfirmDate, setReconfirmDate] = useState(preview.expectedDeliveryDate ?? todayIso())
  const [reconfirmNote, setReconfirmNote] = useState('')
  const [scheduleDate, setScheduleDate] = useState<string>(
    preview.canRecoverExpiredSchedule && (preview.expectedDeliveryDate ?? '') < todayIso()
      ? todayIso()
      : (preview.expectedDeliveryDate ?? todayIso()),
  )
  const [selectedSlot, setSelectedSlot] = useState<string>('')
  const [delayReason, setDelayReason] = useState('')
  const poNo = preview.existingPoNo ?? null

  const dynamicSlots = useGet<ScheduleSlotsResponse>(
    poNo && scheduleDate ? `/api/procurement-orders/${encodeURIComponent(poNo)}/schedule-slots` : null,
    { date: scheduleDate },
    { staleTime: 0, retry: false },
  )

  const slots = (poNo && dynamicSlots.data?.date === scheduleDate ? dynamicSlots.data.slots : undefined)
    ?? (scheduleDate === preview.expectedDeliveryDate ? (preview.availableSlots ?? []) : [])
  const recommendedFromApi = (poNo && dynamicSlots.data?.date === scheduleDate ? dynamicSlots.data.recommendedSlotCode : undefined)
    ?? preview.recommendedSlotCode
  const chosenSlot = slots.some((s) => s.slotCode === selectedSlot && s.available)
    ? selectedSlot
    : (recommendedFromApi && slots.some((s) => s.slotCode === recommendedFromApi && s.available)
      ? recommendedFromApi
      : (slots.find((s) => s.available)?.slotCode ?? ''))

  const confirmOrder = useMutation({
    mutationFn: async () => {
      if (poNo && preview.existingPoStatus === 'AwaitingSchedule') {
        const body: ScheduleProcurementOrderRequest = {
          scheduledDate: scheduleDate,
          scheduledSlotCode: chosenSlot,
          siteId: preview.receivingSiteId ?? null,
          expectedScheduleVersion: preview.scheduleVersion ?? 0,
          delayReason: (preview.canRecoverExpiredSchedule || preview.scheduleOverdue) ? delayReason.trim() : null,
          idempotencyKey: idemRef.current,
        }
        return (await http.post<ProcurementOrderResponse>(
          `/api/procurement-orders/${encodeURIComponent(poNo)}/schedule`,
          body,
          { headers: { 'Idempotency-Key': idemRef.current } },
        )).data
      }
      const legacyBody: ConfirmProcurementOrderRequest = {
        termsVersion: preview.termsVersion,
        idempotencyKey: idemRef.current,
        scheduledSlotCode: chosenSlot || null,
        siteId: preview.receivingSiteId ?? null,
      }
      return (await http.post<ProcurementOrderResponse>(
        `${api}/procurement-orders/confirm`,
        legacyBody,
        { headers: { 'Idempotency-Key': idemRef.current } },
      )).data
    },
    onSuccess: (updated) => {
      toast(updated.scheduleStatus === 'PendingQcResponse'
        ? `Đã xác nhận lịch giao cua (${shortCode(updated.poNo)}) và gửi thông báo QC.`
        : `Đã lưu lịch giao cua (${shortCode(updated.poNo)}); hệ thống đang báo Admin bố trí QC phù hợp.`)
      onConfirmed()
    },
    onError: (err) => {
      const status = (err as { response?: { status?: number } })?.response?.status
      if (status === 409) {
        onReload()
      }
    },
  })

  const reconfirmTerms = useMutation({
    mutationFn: async () => {
      if (!reconfirmFile) throw new Error('Chưa chọn tệp')
      const form = new FormData()
      form.append('file', reconfirmFile)
      form.append('priceValidUntil', reconfirmDate)
      if (reconfirmNote.trim()) form.append('note', reconfirmNote.trim())
      return (await http.post(`${api}/reconfirm-supplier-terms`, form)).data
    },
    onSuccess: () => {
      setReconfirmOpen(false)
      setReconfirmFile(null)
      setReconfirmNote('')
      toast('Đã gia hạn hiệu lực báo giá với nhà cung cấp.')
      void queryClient.invalidateQueries()
      onReload()
    },
  })

  const isAwaitingSchedule = preview.existingPoStatus === 'AwaitingSchedule' && Boolean(poNo)
  const delayOk = !(preview.canRecoverExpiredSchedule || preview.scheduleOverdue) || delayReason.trim().length >= 3
  const canSubmitSchedule = isAwaitingSchedule
    ? (Boolean(preview.canConfirmDeliverySchedule) || Boolean(preview.canRecoverExpiredSchedule)) && Boolean(scheduleDate) && Boolean(chosenSlot) && delayOk && !confirmOrder.isPending
    : Boolean(preview.canConfirm) && !confirmOrder.isPending

  return (
    <OpPanel
      accent
      title={isAwaitingSchedule ? `Lịch giao cua nguồn · ${shortCode(poNo)}` : 'Lịch giao cua nguồn'}
      subtitle={isAwaitingSchedule
        ? `Đơn mua nội bộ ${shortCode(poNo)} đã được tự tạo sau khi chốt vốn — chọn ngày/giờ giao và xác nhận để CrabShare phân QC.`
        : 'Điều khoản đã được khoá khi duyệt Lô — chọn khung giờ giao cua và xác nhận.'}
    >
      <div className="op-stack"><FormErrors error={confirmOrder.error}>
        <OpFacts items={[
          { label: 'Nhà cung cấp duy nhất', value: preview.supplierName ?? 'Chưa khai' },
          { label: 'Số con được cấp vốn', value: `${preview.fundedQuantity} con`, tone: 'info' },
          {
            label: 'Cỡ cua đầu vào',
            value: preview.minWeightG && preview.maxWeightG
              ? `${preview.minWeightG}–${preview.maxWeightG} g (TB ${preview.representativeWeightG ?? '—'} g)`
              : preview.inputWeightBracketId ?? '—',
          },
          { label: 'Đơn giá đầu vào', value: `${formatVnd(preview.pricePerKgVnd)}/kg` },
          { label: 'Khối lượng ước tính', value: `${num(preview.estimatedWeightKg)} kg${
            preview.seedWeightTolerancePct != null ? ` (±${num(preview.seedWeightTolerancePct)}%)` : ''
          }` },
          { label: 'Ngân sách mua nguồn', value: formatVnd(preview.seedBudgetVnd), tone: 'ok' },
        ]} />
        <OpNote tone="info">
          Giao bù trong <b>{preview.replacementWindowHours} giờ</b> · {paysDirect
            ? <>CrabShare trả thẳng vựa trong <b>24 giờ</b> sau khi QC nhận xong cua</>
            : <>Trả vựa <b>{preview.creditDays} ngày</b> sau khi hoàn tất nghiệm thu đầu vào cả lô</>}
          {preview.expectedDeliveryDate ? ` · Giao dự kiến ${formatDate(preview.expectedDeliveryDate)}` : ''}
          {preview.receivingSiteName ? ` · Nhận tại ${preview.receivingSiteName}${preview.receivingSiteAddress ? ` (${preview.receivingSiteAddress})` : ''}` : ''}
          {preview.priceValidUntil ? ` · Báo giá hiệu lực tới ${formatDate(preview.priceValidUntil)}` : ''}.
          {preview.regionFilterEnabled && preview.siteProvinceName ? ` · Địa bàn kiểm: ${preview.siteProvinceName}` : ''}
        </OpNote>
        {isAwaitingSchedule && (
          <>
            {preview.initialDeliveryDueAt && <OpNote tone="info">
              {preview.scheduleDueAt && <>Hạn chọn lịch {formatDateTime(preview.scheduleDueAt)} · </>}
              Hạn giao lần đầu {formatDateTime(preview.initialDeliveryDueAt)}
            </OpNote>}
            {preview.isInitialDeliveryDateExpired && (
              <OpNote tone={preview.canRecoverExpiredSchedule ? 'warn' : 'danger'}>
                {preview.canRecoverExpiredSchedule
                  ? `Ngày giao dự kiến ban đầu (${formatDate(preview.originalExpectedDeliveryDate ?? preview.expectedDeliveryDate)}) đã qua — chọn ngày giao mới còn hiệu lực báo giá và nhập lý do giao trễ.`
                  : (preview.blockedReason ?? 'Ngày giao dự kiến ban đầu đã qua; vui lòng liên hệ Admin đặt lại ngày giao.')}
              </OpNote>
            )}
            <Field name="scheduledDate" label="Ngày giao cua dự kiến" required>
              <Input
                type="date"
                min={todayIso()}
                max={preview.priceValidUntil ?? undefined}
                value={scheduleDate}
                onChange={(e) => { setScheduleDate(e.target.value); setSelectedSlot('') }}
              />
            </Field>
            {(preview.canRecoverExpiredSchedule || preview.scheduleOverdue) && (
              <Field name="delayReason" label="Lý do giao trễ / đặt lại lịch đầu tiên" required hint="Ít nhất 3 ký tự">
                <Input
                  value={delayReason}
                  maxLength={300}
                  placeholder="Ví dụ: Vựa điều chỉnh ngày giao theo thuỷ triều..."
                  onChange={(e) => setDelayReason(e.target.value)}
                />
              </Field>
            )}
          </>
        )}
        {slots.length > 0 ? (
          <Field name="scheduledSlotCode" label="Khung giờ giao & kiểm đầu vào (giờ VN)" required hint="Hệ thống tự phân một QC còn trống lịch và không xung đột lợi ích; không chọn tên QC">
            <RadioCards<string>
              value={chosenSlot}
              onChange={setSelectedSlot}
              options={slots.map((s) => ({
                value: s.slotCode,
                label: s.available ? s.label : `${s.label} (${s.unavailableReason ?? 'Hết QC'})`,
                disabled: !s.available,
              }))}
            />
            {!chosenSlot && (
              <small className="op-danger">Ngày này chưa có khung giờ trống. Hãy chọn ngày khác hoặc báo Admin hỗ trợ.</small>
            )}
          </Field>
        ) : (
          preview.expectedDeliveryDate && (
            <OpNote tone="info">Đang tải khung giờ khả dụng cho ngày {formatDate(scheduleDate)}...</OpNote>
          )
        )}
        {preview.blockedReason && (
          <OpNote tone="danger">
            {preview.blockedReason}
            {preview.canReconfirmPrice && (
              <>
                {' '}
                <OpBtn type="button" sm variant="ghost" onClick={() => setReconfirmOpen(true)}>
                  Gia hạn hiệu lực báo giá
                </OpBtn>
              </>
            )}
          </OpNote>
        )}
        <ErrorNote error={confirmOrder.error} />
        <div className="op-inline">
          <OpBtn
            type="button"
            disabled={!canSubmitSchedule}
            onClick={() => confirmOrder.mutate()}
          >
            <Check size={16} /> {confirmOrder.isPending ? 'Đang xác nhận…' : 'Xác nhận lịch giao cua'}
          </OpBtn>
        </div>
      </FormErrors></div>

      {reconfirmOpen && (
        <OpConfirm
          title="Gia hạn hiệu lực báo giá"
          sub={preview.supplierName ?? code}
          confirmLabel="Lưu gia hạn"
          pending={reconfirmTerms.isPending}
          error={reconfirmTerms.error}
          disabled={!reconfirmFile || !reconfirmDate}
          onConfirm={() => reconfirmTerms.mutate()}
          onClose={() => setReconfirmOpen(false)}
        >
          <OpNote tone="info">
            Giữ nguyên nhà cung cấp, cỡ cua và đơn giá đã duyệt — chỉ cập nhật ngày hiệu lực báo giá và chứng từ xác nhận mới.
          </OpNote>
          <Field name="priceValidUntil" label="Ngày hiệu lực báo giá mới" required>
            <Input type="date" min={todayIso()} value={reconfirmDate} onChange={(e) => setReconfirmDate(e.target.value)} />
          </Field>
          <Field name="file" label="Chứng từ xác nhận gia hạn (PDF/Ảnh)" required>
            <input type="file" accept=".pdf,image/*" onChange={(e) => setReconfirmFile(e.target.files?.[0] ?? null)} />
          </Field>
          <Field name="note" label="Ghi chú">
            <Input value={reconfirmNote} maxLength={300} onChange={(e) => setReconfirmNote(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </OpPanel>
  )
}

export default function SourcingTab({ code, batch: b }: BatchTabProps) {
  const queryClient = useQueryClient()
  const api = `/api/batches/${encodeURIComponent(code)}`
  const isSingleSupplierV2 = (b.sourcingTermsVersion ?? 1) === 2
  const canOrder = b.hasHolding ? (b.status === 'Sourcing' || b.status === 'InProduction') : CAN_ORDER.includes(b.status)
  const funded = b.fundedQuantity ?? b.plannedQuantity
  const receipts = useGet<GoodsReceiptResponse[]>(`${api}/goods-receipts`, undefined, {
    staleTime: 0,
    refetchInterval: (q) => {
      if (!canOrder) return false
      const list = q.state.data ?? []
      const openReceipt = list.some((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
      const accepted = list.filter((r) => r.status === 'Completed').reduce((sum, r) => sum + r.acceptedCount, 0)
      return b.status === 'Sourcing' || openReceipt || accepted < funded ? 3_000 : false
    },
  })
  const liveSourcing = canOrder && (
    b.status === 'Sourcing'
    || (receipts.data ?? []).some((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
    || (receipts.data ?? []).filter((r) => r.status === 'Completed').reduce((sum, r) => sum + r.acceptedCount, 0) < funded
  )
  const orders = useGet<ProcurementOrderResponse[]>(`${api}/procurement-orders`, undefined, {
    staleTime: 0,
    refetchInterval: liveSourcing ? 3_000 : false,
  })
  const hasAwaitingSchedulePo = isSingleSupplierV2 && (orders.data ?? []).some((o) => o.status === 'AwaitingSchedule')
  const needsConfirmPreview = isSingleSupplierV2 && canOrder && orders.isSuccess && ((orders.data?.length ?? 0) === 0 || hasAwaitingSchedulePo)
  const preview = useGet<SourcingConfirmPreviewResponse>(needsConfirmPreview ? `${api}/sourcing-preview` : null, undefined, {
    staleTime: 0,
    retry: false,
  })
  const queryClientForRefresh = useQueryClient()
  useEffect(() => {
    const refreshSourcing = () => {
      void queryClientForRefresh.invalidateQueries({ queryKey: [`${api}/procurement-orders`] })
      void queryClientForRefresh.invalidateQueries({ queryKey: [`${api}/sourcing-preview`] })
    }
    const onVis = () => {
      if (document.visibilityState === 'visible') refreshSourcing()
    }
    window.addEventListener('focus', refreshSourcing)
    document.addEventListener('visibilitychange', onVis)
    return () => {
      window.removeEventListener('focus', refreshSourcing)
      document.removeEventListener('visibilitychange', onVis)
    }
  }, [api, queryClientForRefresh])
  const holding = useGet<HoldingResponse>(b.hasHolding ? `${api}/holding` : null, undefined, { retry: false })
  const remoteQuota = useGet<RemoteIntakeQuotaResponse>(canOrder ? `${api}/remote-intake-quota` : null, undefined, { retry: false })
  const [ordering, setOrdering] = useState(false)
  const [receiving, setReceiving] = useState<ProcurementOrderResponse | null>(null)
  const [schedulingOrder, setSchedulingOrder] = useState<{ order: ProcurementOrderResponse; isReplacement: boolean } | null>(null)
  const [incidentOrder, setIncidentOrder] = useState<ProcurementOrderResponse | null>(null)
  const [closingOrder, setClosingOrder] = useState<ProcurementOrderResponse | null>(null)
  const [viewing, setViewing] = useState<string | null>(null)
  const [nowMs, setNowMs] = useState(() => Date.now())
  useEffect(() => {
    if (!isSingleSupplierV2 || !liveSourcing) return
    const timer = window.setInterval(() => setNowMs(Date.now()), 30_000)
    return () => window.clearInterval(timer)
  }, [isSingleSupplierV2, liveSourcing])
  const crabs = useGet<CrabUnitResponse[]>(b.hasHolding && canOrder ? `${api}/crab-units` : null, undefined, {
    retry: false,
    staleTime: 0,
    refetchInterval: liveSourcing ? 3_000 : false,
  })
  const layout = useGet<BoxLayoutResponse>(b.hasHolding && canOrder ? '/api/boxes/layout' : null, undefined, { retry: false })
  const committedForOrder = (o: ProcurementOrderResponse) =>
    o.status === 'Cancelled' ? 0 : o.status === 'Received' ? o.receivedCount : o.quantity
  const ordered = (orders.data ?? []).reduce((sum, o) => sum + committedForOrder(o), 0)
  const received = (orders.data ?? []).reduce((sum, o) => sum + o.receivedCount, 0)
  const waitingToBox = (crabs.data ?? []).filter((c) => c.inventoryStatus === 'Received' || (c.inventoryStatus === 'PendingVerification' && !c.currentSlotCode)).length
  const allowRestock = b.allowRestock ?? holding.data?.allowRestock ?? (b.sourcingPolicy !== 'CreditA1')
  const maxRestock = allowRestock ? (holding.data?.maxRestock ?? plannedMaxRestock(b)) : 0
  const batchCap = b.hasHolding ? (allowRestock && maxRestock !== null ? funded + maxRestock : funded) : funded
  const remainingToOrder = batchCap !== null ? Math.max(0, batchCap - ordered) : null
  const openReceipts = (receipts.data ?? []).filter((r) => r.status === 'Inspecting' || r.status === 'PendingVerification' || r.status === 'Flagged')
  const pendingCount = (rows: GoodsReceiptResponse[]) =>
    isSingleSupplierV2
      ? rows.reduce((sum, r) => sum + r.declaredCount, 0)
      : rows.reduce((sum, r) => sum + Math.max(0, r.declaredCount - r.acceptedCount), 0)
  const pendingBatch = pendingCount(openReceipts)
  const hasAnyOpenReceipt = openReceipts.length > 0
  const usableBoxes = b.hasHolding && layout.data
    ? Math.max(
        0,
        (layout.data.items ?? []).filter(
          (s) => !!s.slotCode && !s.slotCode.startsWith('~') && s.status !== 'Maintenance' && (!s.batchCode || s.batchCode === code) && !s.crabCode,
        ).length - waitingToBox - pendingBatch,
      )
    : null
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
        ...(allowRestock && maxRestock !== null && maxRestock > 0 ? [{ label: 'Thả bù tối đa', value: `${maxRestock} con` }] : []),
        { label: b.sourcingPolicy === 'CreditA1' ? 'Đã đặt cam kết' : 'Đã đặt mua', value: `${ordered} con`, tone: 'info' as const },
        {
          label: isSingleSupplierV2 ? 'Đạt · Chờ duyệt' : (b.sourcingPolicy === 'CreditA1' ? 'Đạt đầu vào' : 'Đã nhận vào tồn'),
          value: isSingleSupplierV2 ? `${received} đạt · ${pendingBatch} chờ` : `${received} con`,
          tone: 'ok' as const,
        },
        ...(b.sourcingPolicy === 'CreditA1' && b.hasHolding ? [{ label: 'Chờ xếp hộp', value: `${waitingToBox} con`, tone: waitingToBox > 0 ? 'warn' as const : undefined }] : []),
      ]} />

      {!b.hasHolding && received > 0 && (
        <OpNote tone="info">
          Lô thương mại không lưu nuôi — cua đạt kiểm đầu vào đi thẳng sang bước cân phân hạng.{' '}
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/harvest`}>Sang Thu hoạch và phân hạng</Link>
        </OpNote>
      )}
      {isSingleSupplierV2 && received >= funded && (
        <OpNote tone="ok">
          Đã nghiệm thu đủ <b>{received}/{funded} con</b> đạt chuẩn đầu vào.{' '}
          <a className="op-link" href="#supplier-payables-section">Xem công nợ nhà cung cấp</a>
          {b.hasHolding && (
            <>
              {' · '}
              <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/holding`}>
                Sang Lưu nuôi xếp hộp & quét dàn
              </Link>
            </>
          )}
        </OpNote>
      )}
      {b.hasHolding && b.status !== 'Liquidating' && waitingToBox > 0 && (!isSingleSupplierV2 || received < funded) && (
        <OpNote tone="ok">
          Đang có <b>{waitingToBox} con</b> vừa kiểm đạt chờ xếp vào hộp.{' '}
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/holding`}>Sang Lưu nuôi xếp hộp ngay</Link>
        </OpNote>
      )}

      {needsConfirmPreview && preview.data && (
        <SingleSupplierConfirmCard
          code={code}
          api={api}
          preview={preview.data}
          paysDirect={paysSupplierDirectly(b)}
          onConfirmed={() => {
            void queryClient.invalidateQueries()
            void orders.refetch()
            void receipts.refetch()
          }}
          onReload={() => {
            void preview.refetch()
            void queryClient.invalidateQueries()
          }}
        />
      )}

      <OpPanel
        title="Đơn mua nguồn"
        subtitle={isSingleSupplierV2
          ? 'Mỗi Lô áp dụng 1 đơn mua duy nhất từ nhà cung cấp đã duyệt; thiếu cua đạt được phép lập phiếu giao bù trong thời hạn cam kết.'
          : (maxRestock && maxRestock > 0
              ? 'Tổng số con mua không vượt số con được cấp vốn cộng số con thả bù tối đa.'
              : 'Tổng số con đặt mua không vượt số con được cấp vốn.')}
        action={!isSingleSupplierV2 && canOrder && (remainingToOrder === null || remainingToOrder > 0)
          && <OpBtn sm onClick={() => setOrdering(true)}><Plus size={15} /> Lập đơn</OpBtn>}
      >
        <QueryView query={orders}>
          {(rows) => rows.length === 0 ? (
            <OpEmpty title={isSingleSupplierV2 && canOrder ? 'Xác nhận đơn mua nguồn ở khung phía trên' : 'Chưa có đơn mua nguồn'} />
          ) : (
            <div className="op-stack">
              {isSingleSupplierV2 && rows.some((o) => (o.shortageCount ?? 0) > 0 && o.shortageStartedAt) && rows.map((o) => {
                if (!(o.shortageCount && o.shortageCount > 0 && o.shortageStartedAt)) return null
                const effDue = o.effectiveReplacementDueAt ?? o.replacementDueAt
                const dueMs = effDue ? Date.parse(effDue) : null
                const isOverdue = Boolean(o.isReplacementOverdue) || o.shortageIncidentStatus === 'Overdue' || (dueMs !== null && nowMs > dueMs && o.shortageIncidentStatus !== 'AdminLateApproved' && o.shortageIncidentStatus !== 'Resolved')
                if (o.shortageIncidentStatus === 'InfeasibleEscalated') {
                  return (
                    <OpNote key={`shortage-${o.poNo}`} tone="danger">
                      Admin đã ghi nhận vựa không thể bù đủ {o.shortageCount} con còn thiếu trên đơn <b className="op-mono">{shortCode(o.poNo)}</b>
                      {o.shortageIncidentNote ? `: ${o.shortageIncidentNote}` : '.'}
                    </OpNote>
                  )
                }
                return (
                  <OpNote key={`shortage-${o.poNo}`} tone={isOverdue ? 'danger' : 'warn'}>
                    {isOverdue
                      ? <>Đã quá hạn giao bù cho <b>{o.shortageCount} con</b> còn thiếu (hạn {formatDateTime(effDue)}) — {o.shortageIncidentStatus === 'AdminLateApproved' ? 'Admin đã chấp thuận giao bù trễ.' : 'chờ Admin xử lý sự cố hoặc vựa giao bù.'}</>
                      : <>Đang trong thời hạn giao bù cho <b>{o.shortageCount} con</b> còn thiếu · Hạn cuối: <b>{formatDateTime(effDue)}</b>.</>}
                  </OpNote>
                )
              })}
              {isSingleSupplierV2 && rows.map((o) => {
                if (!o.scheduleStatus && !o.scheduledDate && !o.scheduleIncidentNote) return null
                const tone = o.scheduleStatus === 'Confirmed' || o.scheduleStatus === 'Completed'
                  ? 'ok'
                  : (o.scheduleStatus === 'WaitingForQc' || o.scheduleStatus === 'IncidentReported' ? 'danger' : 'info')
                return (
                  <OpNote key={`sched-${o.poNo}`} tone={tone}>
                    <b>Lịch kiểm đầu vào:</b>{' '}
                    {o.scheduledDate ? `${formatDate(o.scheduledDate)}${o.scheduledSlotLabel ? ` (${o.scheduledSlotLabel})` : ''}` : 'Chưa đặt lịch'}
                    {o.scheduleSiteName ? ` · ${o.scheduleSiteName}` : ''}
                    {' · '}
                    {o.scheduleStatus === 'Confirmed' && (o.scheduleArrivedAt
                      ? `QC đã có mặt tại trại lúc ${formatDateTime(o.scheduleArrivedAt)}`
                      : 'QC đã nhận lịch kiểm tại trại')}
                    {o.scheduleStatus === 'PendingQcResponse' && (
                      <>
                        Chờ QC trả lời
                        {o.scheduleResponseDueAt ? ` trước ${formatDateTime(o.scheduleResponseDueAt)}` : ''}
                        {o.scheduleAttemptNo ? ` · lượt ${o.scheduleAttemptNo}/${o.scheduleMaxAutoAttempts ?? 3}` : ''}
                      </>
                    )}
                    {o.scheduleStatus === 'WaitingForQc' && (o.scheduleWaitingDetail || 'Chưa có QC phù hợp. Admin đang bố trí QC')}
                    {o.scheduleStatus === 'IncidentReported' && `Đã báo sự cố: ${o.scheduleIncidentNote ?? 'chờ Admin xử lý'}`}
                    {o.scheduleStatus === 'Completed' && 'Đã hoàn thành lịch kiểm thực địa'}
                    {o.scheduleStatus === 'NotRequired' && 'Đã giải phóng lịch thực địa'}
                    {o.pendingScheduleStatus === 'PendingQcResponse' && o.pendingScheduleDate && (
                      <>
                        <br />
                        <small>
                          Đề nghị đổi sang <b>{formatDate(o.pendingScheduleDate)} ({o.pendingScheduleSlotLabel ?? o.pendingScheduleSlotCode})</b>
                          {o.pendingScheduleReason ? ` · ${o.pendingScheduleReason}` : ''} — đang chờ QC duyệt
                          {o.pendingScheduleExpiresAt ? ` trước ${formatDateTime(o.pendingScheduleExpiresAt)}` : ''}.
                        </small>
                      </>
                    )}
                  </OpNote>
                )
              })}
              {isSingleSupplierV2 && hasAnyOpenReceipt && (
                <OpNote tone="info">
                  Đang có phiếu nhận mở ({shortCode(openReceipts[0].receiptNo)}). Hoàn tất phiếu này trước khi lập phiếu nhận tiếp theo.
                </OpNote>
              )}
              <OpTable
                rows={rows}
                rowKey={(o) => o.poNo}
                columns={[
                  {
                    key: 'supplier',
                    header: 'Nhà cung cấp',
                    cell: (o) => {
                      const isLate = (o.status === 'Ordered' || o.status === 'PartiallyReceived') && !!o.expectedDeliveryDate && o.expectedDeliveryDate < todayIso()
                      const meta = [
                        `Đặt ${formatDate(o.orderedOn)}`,
                        o.expectedDeliveryDate ? `Giao dự kiến ${formatDate(o.expectedDeliveryDate)}` : null,
                        o.unitPrice > 0 ? `${formatVnd(o.unitPrice)}/kg` : null,
                        o.creditDays && !paysSupplierDirectly(b) ? `Hạn trả +${o.creditDays} ngày` : null,
                        o.minWeightG && o.maxWeightG ? `Cỡ ${o.minWeightG}–${o.maxWeightG} g` : null,
                        o.agreedSpec || null,
                      ].filter(Boolean).join(' · ')
                      return (
                        <>
                          <b>{o.supplierName}</b>{' '}
                          {o.isShortClosed && <OpBadge tone="warn">Đã chốt thiếu</OpBadge>}
                          {isLate && <OpBadge tone="warn">Trễ giao dự kiến</OpBadge>}
                          {isSingleSupplierV2 && o.scheduleStatus && <StatusBadge kind="scheduleStatus" value={o.scheduleStatus} />}
                          <br />
                          <small className="rd-muted">{meta}</small>
                          {b.status === 'Sourcing' && o.initialDeliveryDueAt && <ProcurementCaseForm order={o} reload={() => { void orders.refetch() }} />}
                        </>
                      )
                    },
                  },
                  {
                    key: 'qty',
                    header: isSingleSupplierV2 ? 'Số lượng' : 'Đã nhận',
                    num: true,
                    cell: (o) => isSingleSupplierV2
                      ? <span style={{ whiteSpace: 'nowrap' }}>Đặt {o.quantity}</span>
                      : `${o.receivedCount} / ${o.quantity}`,
                  },
                  { key: 'status', header: 'Trạng thái', cell: (o) => <StatusBadge kind="procurement" value={o.status} /> },
                  {
                    key: 'act',
                    header: '',
                    cell: (o) => {
                      if ((o.status !== 'Ordered' && o.status !== 'PartiallyReceived') || !canOrder) return null
                      const hasOpen = openReceipts.some((r) => r.poNo === o.poNo)
                      const blockMoreV2 = isSingleSupplierV2 && hasAnyOpenReceipt
                      const isReplacementCta = isSingleSupplierV2 && (o.shortageCount ?? 0) > 0 && !!o.shortageStartedAt
                      const canReceiveReplacementV2 = !isReplacementCta
                        || !!remoteQuota.data?.eligible
                        || (o.scheduleStatus === 'Confirmed' && o.schedulePurpose === 'Replacement')
                      const initialScheduleReady = isReplacementCta || (o.scheduleStatus === 'Confirmed' && (o.schedulePurpose ?? 'Initial') === 'Initial')
                      const receiveDisabled = blockMoreV2 || (isSingleSupplierV2 && (!canReceiveReplacementV2 || !initialScheduleReady)) || o.shortageIncidentStatus === 'InfeasibleEscalated'
                      return (
                        <div className="op-actions" style={{ flexWrap: 'nowrap', justifyContent: 'flex-end', gap: 6, whiteSpace: 'nowrap' }}>
                          <OpBtn variant="ghost" sm disabled={receiveDisabled} onClick={() => setReceiving(o)}>
                            <PackagePlus size={14} />{' '}
                            {isReplacementCta ? `Nhận giao bù · ${o.shortageCount} con` : 'Nhận cua'}
                          </OpBtn>
                          {isSingleSupplierV2 && !blockMoreV2 && o.shortageIncidentStatus !== 'InfeasibleEscalated' && (
                            <OpBtn variant="ghost" sm onClick={() => setSchedulingOrder({ order: o, isReplacement: isReplacementCta })}>
                              {isReplacementCta ? 'Đặt lịch kiểm giao bù' : (o.scheduleStatus ? 'Đổi lịch QC' : 'Đặt lịch QC')}
                            </OpBtn>
                          )}
                          {isSingleSupplierV2 && !blockMoreV2 && o.scheduledDate && (
                            <OpBtn variant="ghost" sm onClick={() => setIncidentOrder(o)}>
                              Báo sự cố
                            </OpBtn>
                          )}
                          {!isSingleSupplierV2 && !hasOpen && (
                            <OpBtn variant="ghost" sm onClick={() => setClosingOrder(o)}>
                              {o.receivedCount > 0 ? 'Chốt thiếu' : 'Huỷ đơn'}
                            </OpBtn>
                          )}
                        </div>
                      )
                    },
                  },
                ]}
              />
            </div>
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
                      <b>{r.originNeedsReview ? `${r.supplierName || 'Vựa'} · Chưa khai vùng` : r.originRegion}</b>{' '}
                      {r.originNeedsReview && <OpBadge tone="warn">Cần rà soát vùng thu</OpBadge>}
                      {r.inspectionMode === 'Remote' && <OpBadge tone="info">Từ xa</OpBadge>}
                      {r.payableNo && <OpBadge tone="info">Công nợ {shortCode(r.payableNo)}</OpBadge>}
                      <br />
                      <small className="rd-muted">{formatDateTime(r.receivedAt)} · {r.declaredCount} con{r.supplierName ? ` · ${r.supplierName}` : ''}</small>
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

        {paysSupplierDirectly(b) && received > 0 && <SupplierPayoutCard code={code} />}
        <SupplierPayablesSection code={code} settlementBasis={b.settlementBasis} sourcingPolicy={b.sourcingPolicy} />

        {!isSingleSupplierV2 && ordering && <OrderDialog code={code} batch={b} maxOrder={remainingToOrder} onClose={() => setOrdering(false)} />}
        {!isSingleSupplierV2 && closingOrder && <CloseOrderDialog order={closingOrder} onClose={() => setClosingOrder(null)} />}
        {receiving && (
          <ReceiptDialog
            order={receiving}
            isCreditA1={b.sourcingPolicy === 'CreditA1'}
            isSingleSupplierV2={isSingleSupplierV2}
            maxCount={remainingForOrder(receiving)}
            usableBoxes={usableBoxes}
            remoteQuota={remoteQuota.data ?? null}
            onCreated={(created) => {
              setReceiving(null)
              if (created.inspectionMode === 'Remote') setViewing(created.receiptNo)
            }}
            onClose={() => setReceiving(null)}
          />
        )}
        {viewing && <ReceiptDetail receiptNo={viewing} batchCode={code} hasHolding={b.hasHolding} onClose={() => setViewing(null)} />}
        {schedulingOrder && (
          <ScheduleDialog
            order={schedulingOrder.order}
            isReplacement={schedulingOrder.isReplacement}
            onDone={() => {
              setSchedulingOrder(null)
              void queryClient.invalidateQueries()
              void orders.refetch()
            }}
            onClose={() => setSchedulingOrder(null)}
          />
        )}
        {incidentOrder && (
          <ScheduleIncidentDialog
            order={incidentOrder}
            onDone={() => {
              setIncidentOrder(null)
              void queryClient.invalidateQueries()
              void orders.refetch()
            }}
            onClose={() => setIncidentOrder(null)}
          />
        )}
    </>
  )
}
