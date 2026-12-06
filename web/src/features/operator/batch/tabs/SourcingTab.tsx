/* Tab Nguồn cua của một Lô (WF-05, BR-098…101): đơn mua nguồn, nhận từng lô nguồn bằng phiếu nhận hàng,
   hệ thống phân ngẫu nhiên Nhân viên kiểm phẩm kiểm từng con (BR-017). Người nuôi không tự kiểm và không tự đóng phiếu.
   GET/POST /api/batches/{code}/procurement-orders, POST /api/procurement-orders/{poNo}/receipts,
   GET /api/batches/{code}/goods-receipts, GET /api/goods-receipts/{receiptNo}. */
import { useState } from 'react'
import { Link } from 'react-router'
import { PackagePlus, Plus } from '../../../../shared/ui/icons'
import type {
  CrabUnitResponse, GoodsReceiptRequest, GoodsReceiptResponse, HoldingResponse, InspectionResponse, PartySiteResponse, PartySummaryResponse, ProcurementOrderRequest, ProcurementOrderResponse,
} from '../../../../shared/api/api.gen'
import {
  DecimalInput, Field, Input, NumberInput, OpBtn, OpConfirm, OpEmpty, OpFacts, OpKv, OpMeter, OpModal, OpMore, OpNote, OpPanel, OpTable, QueryView,
  Select, StatusBadge, TextArea, formatDate, formatDateTime, formatVnd, useGet, useSend,
} from '../../../../shared/ui/console'
import { num, plannedMaxRestock, todayIso } from '../../opA'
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

function ReceiptDialog({ order, maxCount, onClose }: { order: ProcurementOrderResponse; maxCount: number; onClose: () => void }) {
  const sites = useGet<PartySiteResponse[]>('/api/me/sites')
  const [originRegion, setOriginRegion] = useState('')
  const [harvestedOn, setHarvestedOn] = useState(todayIso())
  const [declaredSpecies, setDeclaredSpecies] = useState('Scylla paramamosain')
  const [declaredCount, setDeclaredCount] = useState<number | null>(null)
  const [declaredWeightKg, setDeclaredWeightKg] = useState<number | null>(null)
  const [lotCode, setLotCode] = useState('')
  const [siteId, setSiteId] = useState('')
  const [note, setNote] = useState('')
  const create = useSend<GoodsReceiptResponse, GoodsReceiptRequest>('post', `/api/procurement-orders/${encodeURIComponent(order.poNo)}/receipts`, {
    success: 'Đã lập phiếu nhận. Chờ Nhân viên kiểm phẩm kiểm đầu vào.', onSuccess: onClose, quietError: true,
  })
  const receivingSites = (sites.data ?? []).filter((s) => s.status === 'Active' && s.siteType !== 'DeliveryAddress')
  const submitting = create.isPending || create.isSuccess
  const noneLeft = !submitting && maxCount <= 0
  const overLimit = !submitting && !noneLeft && declaredCount !== null && declaredCount > maxCount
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
        declaredWeightKg: declaredWeightKg ?? 0, siteId: siteId ? Number(siteId) : null, note: note.trim() || null,
      })}
    >
      {noneLeft && <OpNote tone="info">Đơn đang có phiếu chờ kiểm đủ số con còn lại; hãy hoàn tất kiểm trước khi lập phiếu mới.</OpNote>}
      <div className="op-form__row">
        <Field
          label="Số con"
          required
          hint={!submitting && !noneLeft ? `Tối đa ${maxCount} con còn lại` : undefined}
          error={overLimit ? `Không vượt quá ${maxCount} con còn lại của đơn` : undefined}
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

function ReceiptDetail({ receiptNo, onClose }: { receiptNo: string; onClose: () => void }) {
  const path = `/api/goods-receipts/${encodeURIComponent(receiptNo)}`
  const receipt = useGet<GoodsReceiptResponse>(path, undefined, { refetchInterval: 15_000 })
  const inspections = useGet<InspectionResponse[]>(`${path}/inspections`, undefined, { refetchInterval: 15_000 })
  return (
    <OpModal title="Phiếu nhận hàng" sub={receiptNo} onClose={onClose}>
      <QueryView query={receipt}>
        {(r) => {
          const checked = r.acceptedCount + r.rejectedCount
          return (
            <div className="op-stack">
              <div className="op-inline"><StatusBadge kind="receipt" value={r.status} /></div>
              <OpMeter label="Đã kiểm" value={checked} max={r.declaredCount} display={`${checked} / ${r.declaredCount} con`} tone="var(--ok)" />
              <OpFacts items={[
                { label: 'Đạt', value: `${r.acceptedCount} con`, tone: 'ok' },
                { label: 'Loại', value: `${r.rejectedCount} con`, tone: r.rejectedCount ? 'danger' : undefined },
                { label: 'Khối lượng đạt', value: `${num(r.acceptedWeightG / 1000)} kg` },
              ]} />
              {r.status === 'Inspecting' && !r.qcUserId && <OpNote tone="danger">Phiếu chưa được phân Nhân viên kiểm phẩm. Báo Admin.</OpNote>}
              <QueryView query={inspections}>
                {(rows) => rows.length === 0 ? <OpNote>Chưa có con nào được kiểm.</OpNote> : (
                  <div style={{ maxHeight: 280, overflowY: 'auto' }}>
                    <OpTable
                      rows={rows.map((item, idx) => ({ ...item, idx: idx + 1 }))}
                      rowKey={(i) => i.inspectionNo}
                      columns={[
                        { key: 'stt', header: '#', num: true, cell: (i) => i.idx },
                        {
                          key: 'conclusion',
                          header: 'Kết quả',
                          cell: (i) => i.conclusion === 'Accepted'
                            ? <b className="op-ok">Đạt</b>
                            : <b className="op-danger">Loại</b>,
                        },
                        {
                          key: 'detail',
                          header: 'Mã cua / Lý do loại',
                          cell: (i) => i.conclusion === 'Accepted'
                            ? <span className="op-mono">{i.crabCode ?? '—'}</span>
                            : <span className="rd-muted">{i.rejectReason || 'Không đạt'}</span>,
                        },
                        { key: 'weight', header: 'Khối lượng', num: true, cell: (i) => `${num(i.weightG)} g` },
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
      const openReceipt = list.some((r) => r.status === 'Inspecting')
      const accepted = list.reduce((sum, r) => sum + r.acceptedCount, 0)
      return b.status === 'Sourcing' || openReceipt || accepted < funded ? 3_000 : false
    },
  })
  const liveSourcing = canOrder && (
    b.status === 'Sourcing'
    || (receipts.data ?? []).some((r) => r.status === 'Inspecting')
    || (receipts.data ?? []).reduce((sum, r) => sum + r.acceptedCount, 0) < funded
  )
  const orders = useGet<ProcurementOrderResponse[]>(`${api}/procurement-orders`, undefined, {
    staleTime: 0,
    refetchInterval: liveSourcing ? 3_000 : false,
  })
  const holding = useGet<HoldingResponse>(b.hasHolding ? `${api}/holding` : null, undefined, { retry: false })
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
  const waitingToBox = (crabs.data ?? []).filter((c) => c.inventoryStatus === 'Received').length
  const maxRestock = holding.data?.maxRestock ?? plannedMaxRestock(b)
  const batchCap = b.hasHolding ? (maxRestock !== null ? funded + maxRestock : null) : funded
  const remainingToOrder = batchCap !== null ? Math.max(0, batchCap - ordered) : null
  const openReceipts = (receipts.data ?? []).filter((r) => r.status === 'Inspecting')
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
              { key: 'lot', header: 'Lô nguồn', cell: (r) => <><b>{r.originRegion}</b><br /><small className="rd-muted">{formatDateTime(r.receivedAt)} · {r.declaredCount} con</small></> },
              { key: 'ok', header: 'Đạt', num: true, cell: (r) => <b className="op-ok">{r.acceptedCount}</b> },
              { key: 'bad', header: 'Loại', num: true, cell: (r) => (r.rejectedCount ? <b className="op-danger">{r.rejectedCount}</b> : 0) },
              { key: 'status', header: 'Trạng thái', cell: (r) => <StatusBadge kind="receipt" value={r.status} /> },
            ]}
          />
        </OpPanel>
      )}

      {ordering && <OrderDialog code={code} maxOrder={remainingToOrder} onClose={() => setOrdering(false)} />}
      {receiving && <ReceiptDialog order={receiving} maxCount={remainingForOrder(receiving)} onClose={() => setReceiving(null)} />}
      {viewing && <ReceiptDetail receiptNo={viewing} onClose={() => setViewing(null)} />}
    </>
  )
}
