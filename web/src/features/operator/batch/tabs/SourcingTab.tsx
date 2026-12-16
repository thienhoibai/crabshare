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
  SourcingConfirmPreviewResponse,
} from '../../../../shared/api/api.gen'
import QuickAddPartnerDialog from '../../../../shared/party/QuickAddPartnerDialog'
import {
  AuthImage, DecimalInput, Field, Input, NumberInput, OpBadge, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpMeter, OpModal, OpMore, OpNote, OpPanel,
  OpPhoto, OpTable, QueryView, RadioCards, Select, StatusBadge, TextArea, errorMessage, formatDate, formatDateTime, formatVnd, http, toast, useGet, useSend,
} from '../../../../shared/ui/console'
import { daysAgoIso, daysFromTodayIso, num, plannedMaxRestock, todayIso, useAction, usePhotoUpload } from '../../opA'
import type { BoxLayoutResponse } from '../../boxes/boxTypes'
import type { BatchTabProps } from '../types'
import SupplierPayablesSection from './SupplierPayablesSection'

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
        <Field label="Nhà cung cấp" required>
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
          <Field
            label="Số con đặt mua"
            required
            hint={!submitting && maxOrder !== null && maxOrder > 0 ? `Còn được đặt: ${maxOrder} con` : undefined}
            error={overOrder ? `Vượt số con còn được đặt của lô (tối đa ${maxOrder} con)` : undefined}
          >
            <NumberInput unit="con" max={100000} value={quantity} onChange={setQuantity} />
          </Field>
          {needsPrice && (
            <Field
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
              <Field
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
              <Field label="Thời hạn trả vựa (Credit days)" required>
                <NumberInput unit="ngày" max={365} value={creditDays} onChange={setCreditDays} />
              </Field>
              <Field label="Số thoả thuận / hợp đồng (tuỳ chọn)">
                <Input value={agreementRef} maxLength={80} placeholder="VD: HD-CM-01" onChange={(e) => setAgreementRef(e.target.value)} />
              </Field>
            </div>
            <div className="op-form__row">
              <Field label="Cỡ cua đầu vào tối thiểu (tuỳ chọn)" error={weightRangeError}>
                <NumberInput unit="g" max={5000} value={minWeightG} onChange={setMinWeightG} />
              </Field>
              <Field label="Cỡ cua đầu vào tối đa (tuỳ chọn)">
                <NumberInput unit="g" max={5000} value={maxWeightG} onChange={setMaxWeightG} />
              </Field>
            </div>
          </>
        )}
        <Field label="Ngày giao dự kiến" required error={deliveryError}>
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
      sub={`${order.poNo} · ${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con`}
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
      <Field label="Lý do">
        <Input value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} placeholder={isPartial ? 'VD: Vựa hết hàng giao bù phần thiếu' : 'VD: Đổi sang nhà cung cấp khác'} />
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
  const defaultRemote = isSingleSupplierV2 && !!remoteQuota?.eligible && maxCount > 0 && maxCount <= remoteQuota.remoteRemaining
  const [inspectionMode, setInspectionMode] = useState<'OnSite' | 'Remote'>(defaultRemote ? 'Remote' : 'OnSite')
  const [originRegion, setOriginRegion] = useState('')
  const [handoverRef, setHandoverRef] = useState('')
  const [harvestedOn, setHarvestedOn] = useState(todayIso())
  const [declaredCount, setDeclaredCount] = useState<number | null>(maxCount > 0 ? maxCount : null)
  const [declaredWeightKg, setDeclaredWeightKg] = useState<number | null>(null)
  const create = useSend<GoodsReceiptResponse, GoodsReceiptRequest>('post', `/api/procurement-orders/${encodeURIComponent(order.poNo)}/receipts`, {
    success: (r) => r.inspectionMode === 'Remote'
      ? 'Đã lập phiếu kiểm đầu vào từ xa. Tự cân và chụp ảnh rồi gửi QC duyệt.'
      : 'Đã lập phiếu nhận. Chờ Nhân viên kiểm phẩm kiểm đầu vào.',
    onSuccess: (r) => onCreated(r),
    quietError: true,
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
  const avgDeclaredG = !submitting && declaredCount && declaredCount > 0 && declaredWeightKg && declaredWeightKg > 0
    ? Math.round((declaredWeightKg * 1000) / declaredCount)
    : null
  const weightError = avgDeclaredG !== null && (avgDeclaredG < 80 || avgDeclaredG > 1500)
    ? `Bình quân ${num(avgDeclaredG)} g/con nằm ngoài khoảng hợp lý 80 – 1.500 g/con (kiểm tra lại đơn vị kg)`
    : undefined
  const lackBoxes = !submitting && usableBoxes !== null && usableBoxes !== undefined && declaredCount !== null && declaredCount > usableBoxes
  const maxHarvest = todayIso()
  const minHarvest = daysAgoIso(7)
  const harvestedError = !harvestedOn
    ? 'Vui lòng chọn ngày thu'
    : harvestedOn > maxHarvest
      ? 'Ngày thu không được ở tương lai'
      : harvestedOn < minHarvest
        ? 'Ngày thu phải trong vòng 7 ngày gần nhất'
        : undefined
  const missingOrigin = isCreditA1 && !originRegion.trim()
  const isReplacement = isSingleSupplierV2 && (order.shortageCount ?? 0) > 0 && !!order.shortageStartedAt
  return (
    <OpConfirm
      title={isReplacement ? `Nhận giao bù · ${maxCount} con` : 'Nhận cua'}
      sub={submitting
        ? `${order.poNo} · ${order.supplierName} · đã nhận ${order.receivedCount}/${order.quantity} con`
        : `${order.poNo} · ${order.supplierName}${order.expectedDeliveryDate ? ` · giao dự kiến ${formatDate(order.expectedDeliveryDate)}` : ''} · đã nhận ${order.receivedCount}/${order.quantity} con · còn lại ${maxCount} con`}
      confirmLabel="Lập phiếu nhận"
      pending={create.isPending}
      error={create.error}
      disabled={missingOrigin || Boolean(harvestedError) || Boolean(weightError) || !declaredCount || !declaredWeightKg || noneLeft || overLimit}
      onClose={onClose}
      onConfirm={() => create.mutate({
        ...(originRegion.trim() ? { originRegion: originRegion.trim() } : {}),
        ...(handoverRef.trim() ? { handoverRef: handoverRef.trim() } : {}),
        harvestedOn,
        declaredSpecies: 'Scylla paramamosain',
        declaredCount: declaredCount ?? 0,
        declaredWeightKg: declaredWeightKg ?? 0,
        inspectionMode,
      })}
    >
      <Field label="Chế độ kiểm đầu vào" required>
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
          <Field label="Vùng xuất xứ cua" required hint="Ghi rõ vùng thu hoạch (khác với tên vựa bán)">
            <Input
              value={originRegion}
              maxLength={120}
              placeholder="VD: Năm Căn, Cà Mau"
              onChange={(e) => setOriginRegion(e.target.value)}
            />
          </Field>
          <Field label="Mã biên nhận giao hàng (tuỳ chọn)">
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
          Phiếu nhận bù cho tối đa {maxCount} con còn thiếu trên đơn {order.poNo}.
        </OpNote>
      )}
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
      {lackBoxes && (
        <OpNote tone="warn">
          Trại hiện chỉ còn {usableBoxes} hộp trống khả dụng cho lô này (không đủ {declaredCount} con).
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
        <Field
          label="Khối lượng"
          required
          hint={avgDeclaredG !== null && !weightError ? `Bình quân ~${num(avgDeclaredG)} g/con` : undefined}
          error={weightError}
        >
          <DecimalInput unit="kg" value={declaredWeightKg} onChange={setDeclaredWeightKg} />
        </Field>
      </div>
      <Field label="Ngày thu" required error={harvestedError}>
        <Input type="date" min={minHarvest} max={maxHarvest} value={harvestedOn} onChange={(e) => setHarvestedOn(e.target.value)} />
      </Field>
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
                          <div className="op-form__row">
                            <Field label="Khối lượng cân ngoài (gram)" required>
                              <DecimalInput unit="g" value={weightG} onChange={setWeightG} />
                            </Field>
                            <Field label="Trừ dây / bì (tuỳ chọn)">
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
                            <Field label="Trừ dây / bì (tuỳ chọn)">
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
                  { label: 'Nhà cung cấp', value: r.supplierName || '—' },
                  { label: 'Vùng xuất xứ', value: r.originNeedsReview ? 'Chưa khai riêng (cần rà soát)' : (r.originRegion || '—') },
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

function SingleSupplierConfirmCard({
  code,
  api,
  preview,
  onConfirmed,
  onReload,
}: {
  code: string
  api: string
  preview: SourcingConfirmPreviewResponse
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
  const [reconfirmDate, setReconfirmDate] = useState(todayIso())
  const [reconfirmNote, setReconfirmNote] = useState('')

  const confirmOrder = useMutation({
    mutationFn: async () => {
      const body: ConfirmProcurementOrderRequest = {
        termsVersion: preview.termsVersion,
        idempotencyKey: idemRef.current,
      }
      return (await http.post<ProcurementOrderResponse>(
        `${api}/procurement-orders/confirm`,
        body,
        { headers: { 'Idempotency-Key': idemRef.current } },
      )).data
    },
    onSuccess: () => {
      toast('Đã xác nhận lập đơn mua nguồn duy nhất.')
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

  return (
    <OpPanel
      accent
      title="Xác nhận mua nguồn"
      subtitle="Điều khoản đã được khoá khi duyệt Lô — kiểm tra tóm tắt và bấm Xác nhận mua (không cần nhập lại)."
    >
      <div className="op-stack">
        <OpFacts items={[
          { label: 'Nhà cung cấp duy nhất', value: preview.supplierName ?? 'Chưa khai' },
          { label: 'Số con đặt mua', value: `${preview.fundedQuantity} con`, tone: 'info' },
          {
            label: 'Cỡ cua đầu vào',
            value: preview.minWeightG && preview.maxWeightG
              ? `${preview.minWeightG}–${preview.maxWeightG} g (TB ${preview.representativeWeightG ?? '—'} g)`
              : preview.inputWeightBracketId ?? '—',
          },
          { label: 'Đơn giá đầu vào', value: `${formatVnd(preview.pricePerKgVnd)}/kg` },
          { label: 'Khối lượng ước tính', value: `${num(preview.estimatedWeightKg)} kg` },
          { label: 'Ngân sách cua đầu vào', value: formatVnd(preview.seedBudgetVnd), tone: 'ok' },
        ]} />
        <OpNote tone="info">
          Thời hạn vựa giao bù: <b>{preview.replacementWindowHours} giờ</b> · Hạn công nợ sau nghiệm thu:{' '}
          <b>{preview.creditDays} ngày</b>
          {preview.expectedDeliveryDate ? ` · Giao dự kiến ${formatDate(preview.expectedDeliveryDate)}` : ''}
          {preview.priceValidUntil ? ` · Báo giá hiệu lực tới ${formatDate(preview.priceValidUntil)}` : ''}.
        </OpNote>
        {!preview.canConfirm && preview.blockedReason && (
          <OpNote tone="danger">
            {preview.blockedReason}{' '}
            <OpBtn type="button" sm variant="ghost" onClick={() => setReconfirmOpen(true)}>
              Gia hạn hiệu lực báo giá
            </OpBtn>
          </OpNote>
        )}
        {confirmOrder.isError && <OpNote tone="danger">{errorMessage(confirmOrder.error)}</OpNote>}
        <div className="op-inline">
          <OpBtn
            type="button"
            disabled={!preview.canConfirm || confirmOrder.isPending}
            onClick={() => confirmOrder.mutate()}
          >
            <Check size={16} /> {confirmOrder.isPending ? 'Đang xác nhận…' : 'Xác nhận mua'}
          </OpBtn>
        </div>
      </div>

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
          <Field label="Ngày hiệu lực báo giá mới" required>
            <Input type="date" min={todayIso()} value={reconfirmDate} onChange={(e) => setReconfirmDate(e.target.value)} />
          </Field>
          <Field label="Chứng từ xác nhận gia hạn (PDF/Ảnh)" required>
            <input type="file" accept=".pdf,image/*" onChange={(e) => setReconfirmFile(e.target.files?.[0] ?? null)} />
          </Field>
          <Field label="Ghi chú">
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
  const needsConfirmPreview = isSingleSupplierV2 && canOrder && orders.isSuccess && (orders.data?.length ?? 0) === 0
  const preview = useGet<SourcingConfirmPreviewResponse>(needsConfirmPreview ? `${api}/sourcing-preview` : null, undefined, {
    staleTime: 0,
    retry: false,
  })
  const holding = useGet<HoldingResponse>(b.hasHolding ? `${api}/holding` : null, undefined, { retry: false })
  const remoteQuota = useGet<RemoteIntakeQuotaResponse>(canOrder ? `${api}/remote-intake-quota` : null, undefined, { retry: false })
  const [ordering, setOrdering] = useState(false)
  const [receiving, setReceiving] = useState<ProcurementOrderResponse | null>(null)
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
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/thu-hoach`}>Sang Thu hoạch và phân hạng</Link>
        </OpNote>
      )}
      {isSingleSupplierV2 && received >= funded && (
        <OpNote tone="ok">
          Đã nghiệm thu đủ <b>{received}/{funded} con</b> đạt chuẩn đầu vào.{' '}
          <a className="op-link" href="#supplier-payables-section">Xem công nợ nhà cung cấp</a>
          {b.hasHolding && (
            <>
              {' · '}
              <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/luu-nuoi`}>
                Sang Lưu nuôi xếp hộp & quét dàn
              </Link>
            </>
          )}
        </OpNote>
      )}
      {b.hasHolding && waitingToBox > 0 && (!isSingleSupplierV2 || received < funded) && (
        <OpNote tone="ok">
          Đang có <b>{waitingToBox} con</b> vừa kiểm đạt chờ xếp vào hộp.{' '}
          <Link className="op-link" to={`/operator/batches/${encodeURIComponent(code)}/luu-nuoi`}>Sang Lưu nuôi xếp hộp ngay</Link>
        </OpNote>
      )}

      {needsConfirmPreview && preview.data && (
        <SingleSupplierConfirmCard
          code={code}
          api={api}
          preview={preview.data}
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
                const dueMs = o.replacementDueAt ? Date.parse(o.replacementDueAt) : null
                const isOverdue = o.shortageIncidentStatus === 'Overdue' || (dueMs !== null && nowMs > dueMs && o.shortageIncidentStatus !== 'ApprovedLate' && o.shortageIncidentStatus !== 'Resolved')
                if (o.shortageIncidentStatus === 'EscalatedInfeasible') {
                  return (
                    <OpNote key={`shortage-${o.poNo}`} tone="danger">
                      Admin đã ghi nhận vựa không thể bù đủ {o.shortageCount} con còn thiếu trên đơn <b className="op-mono">{o.poNo}</b>
                      {o.shortageIncidentNote ? `: ${o.shortageIncidentNote}` : '.'}
                    </OpNote>
                  )
                }
                return (
                  <OpNote key={`shortage-${o.poNo}`} tone={isOverdue ? 'danger' : 'warn'}>
                    {isOverdue
                      ? <>Đã quá hạn giao bù cho <b>{o.shortageCount} con</b> còn thiếu (hạn {formatDateTime(o.replacementDueAt)}) — {o.shortageIncidentStatus === 'ApprovedLate' ? 'Admin đã chấp thuận giao bù trễ.' : 'chờ Admin xử lý sự cố hoặc vựa giao bù.'}</>
                      : <>Đang trong thời hạn giao bù cho <b>{o.shortageCount} con</b> còn thiếu · Hạn cuối: <b>{formatDateTime(o.replacementDueAt)}</b>.</>}
                  </OpNote>
                )
              })}
              {isSingleSupplierV2 && hasAnyOpenReceipt && (
                <OpNote tone="info">
                  Đang có phiếu nhận mở ({openReceipts[0].receiptNo}). Hoàn tất phiếu này trước khi lập phiếu nhận tiếp theo.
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
                        o.creditDays ? `Hạn trả +${o.creditDays} ngày` : null,
                        o.minWeightG && o.maxWeightG ? `Cỡ ${o.minWeightG}–${o.maxWeightG} g` : null,
                        o.agreedSpec || null,
                      ].filter(Boolean).join(' · ')
                      return (
                        <>
                          <b>{o.supplierName}</b>{' '}
                          {o.isShortClosed && <OpBadge tone="warn">Đã chốt thiếu</OpBadge>}
                          {isLate && <OpBadge tone="warn">Trễ giao dự kiến</OpBadge>}
                          <br />
                          <small className="rd-muted">{meta}</small>
                        </>
                      )
                    },
                  },
                  {
                    key: 'qty',
                    header: 'Đã nhận',
                    num: true,
                    cell: (o) => isSingleSupplierV2
                      ? `${o.receivedCount} / ${o.quantity} đạt${o.pendingCount ? ` · ${o.pendingCount} chờ` : ''}`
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
                      return (
                        <div className="op-actions">
                          <OpBtn variant="ghost" sm disabled={blockMoreV2} onClick={() => setReceiving(o)}>
                            <PackagePlus size={14} />{' '}
                            {isReplacementCta ? `Nhận giao bù · ${o.shortageCount} con` : 'Nhận cua'}
                          </OpBtn>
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
                      {r.payableNo && <OpBadge tone="info">{r.payableNo}</OpBadge>}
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
    </>
  )
}
