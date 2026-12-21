import './customer-shopping.css'
/* Một chuyến giao của đơn và bảng hoá đơn (BR-164 – BR-171).
   Thẻ chuyến chỉ hiện việc khách cần làm: xác nhận nghiệm thu, trả phần còn lại; số liệu cân hai lần gấp trong "Số liệu cân".
   POST /api/shipments/{no}/acceptance/confirm → tiền hàng, trừ cọc, phần còn lại qua VietQR, hoá đơn đợt.
   POST /api/shipments/{no}/acceptance/refuse → mất cọc, cua quay về để bán lại (BR-169). */
import { useState } from 'react'
import { PackageCheck } from '../../shared/ui/icons'
import type { InvoiceResponse, RefuseDeliveryRequest, ShipmentResponse } from '../../shared/api/api.gen'
import {
  Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpFacts, OpKv, OpMore, OpNote, OpPanel, OpTable, StatusBadge, TextArea, formatDateTime, formatVnd, useSend,
  type Fact,
} from '../../shared/ui/console'
import { fmtKg, shipmentStage } from './customerData'
import { ReceiptForm } from '../operator/sales/ShipmentForms'
import { ShipmentReviewPanel } from './ShipmentReviewPanel'
import { WeightReport } from './WeightReport'
import { PayBox } from './PayBox'

const pair = (crabs: number | null, kg: number | null) => (crabs === null ? '—' : `${crabs} con · ${fmtKg(kg)}`)

/** Còn dưới 12 giờ để trả phần còn lại: lúc này mới cần cảnh báo mất cọc. */
const dueSoon = (iso: string | null) => !!iso && Date.parse(iso) - Date.now() < 12 * 3_600_000

export function ShipmentCard({ s, prepaid = false, promisedAt, credit, batchCode, specName }: { s: ShipmentResponse; prepaid?: boolean; promisedAt?: string | null; credit: number; batchCode: string; specName: (code: string) => string }) {
  const [dialog, setDialog] = useState<'confirm' | 'refuse' | null>(null)
  const [reason, setReason] = useState('')
  const base = `/api/shipments/${encodeURIComponent(s.shipmentNo)}/acceptance`
  const confirm = useSend<ShipmentResponse, void>('post', `${base}/confirm`, { success: 'Đã xác nhận nghiệm thu.', quietError: true, onSuccess: () => setDialog(null) })
  const refuse = useSend<ShipmentResponse, RefuseDeliveryRequest>('post', `${base}/refuse`, { success: 'Đã ghi nhận từ chối nhận hàng.', quietError: true, onSuccess: () => setDialog(null) })

  const review = s.reviews?.find(r => r.stage === 'Receipt')
  const dispatch = s.reviews?.find(r => r.stage === 'Dispatch')
  const [record, setRecord] = useState<'normal' | 'issue' | null>(null)
  const stage = shipmentStage(s)
  const a = s.acceptance
  const rawGoods = s.lines.reduce((sum, l) => sum + (l.goodsValue ?? 0), 0)
  const goods = Math.max(0, rawGoods - (dispatch?.status === "Agreed" ? dispatch.supportAmount : 0))
  const deliveryFee = a?.deliveryFee ?? 0
  const applied = Math.min(credit, goods + deliveryFee)
  const sent = pair(s.lines.reduce((sum, l) => sum + (l.dispatchedCrabs ?? 0), 0), s.lines.reduce((sum, l) => sum + (l.dispatchedKg ?? 0), 0))
  const open = (kind: 'confirm' | 'refuse') => { confirm.reset(); refuse.reset(); setReason(''); setDialog(kind) }
  const weighed = s.lines.some((l) => l.dispatchedCrabs !== null)

  const facts: Fact[] = stage === 'accept' && a ? [
    { label: 'Nghiệm thu', value: pair(a.acceptedCrabs, a.acceptedKg), tone: 'ok' },
    { label: 'Từ chối', value: `${a.rejectedCrabs} con`, tone: a.rejectedCrabs > 0 ? 'danger' : undefined },
    { label: 'Tiền hàng', value: formatVnd(goods) },
  ] : stage === 'done' && a ? [
    { label: 'Nghiệm thu', value: pair(a.acceptedCrabs, a.acceptedKg), tone: 'ok' },
    { label: 'Tiền hàng', value: formatVnd(a.goodsValue ?? 0) },
    ...((a.deliveryFee ?? 0) > 0 ? [{ label: 'Phụ phí giao xa', value: formatVnd(a.deliveryFee ?? 0) }] : []),
    { label: prepaid ? 'Đã trả trước' : 'Cọc đã trừ', value: formatVnd(a.depositApplied ?? 0) },
    { label: 'Đã trả thêm', value: formatVnd(a.balanceDue ?? 0) },
  ] : s.status === 'Dispatched' ? [
    { label: 'Đã xuất', value: sent },
    { label: 'Xuất lúc', value: formatDateTime(s.dispatchedAt) },
  ] : stage === 'scheduled' ? [...(promisedAt ? [{ label: 'Nhà hàng hẹn nhận', value: formatDateTime(promisedAt) }] : []), { label: 'Trại dự kiến xuất', value: formatDateTime(s.scheduledAt) }] : []

  return (
    <div id={`shipment-${s.shipmentNo}`} style={{ scrollMarginTop: 90 }}>
      <OpPanel accent={stage === 'accept' || stage === 'pay'}
        title={stage === 'accept' ? `Nghiệm thu chuyến ${s.shipmentNo}` : stage === 'pay' ? `Trả phần còn lại · ${s.shipmentNo}` : `Chuyến ${s.shipmentNo}`}
        action={<span className="op-inline"><OpBadge>Đợt {s.trancheSeq}</OpBadge><StatusBadge kind="shipment" value={s.status} /></span>}>
        {facts.length > 0 && <OpFacts items={facts} />}

        {stage === 'accept' && a?.discrepancyReason && <OpNote tone="warn">Chênh lệch: {a.discrepancyReason}</OpNote>}
        {stage === 'accept' && a?.autoConfirmAt && <OpNote tone="info">
          Kiểm lại số cân rồi xác nhận trước {formatDateTime(a.autoConfirmAt)}. Nếu số liệu không đúng, ghi số cân của nhà hàng để trại đối chiếu. Quá hạn mà không có phản hồi, hệ thống tự xác nhận theo biên bản này.
        </OpNote>}
        {a?.autoConfirmed && stage !== 'accept' && <OpNote tone="info">Biên bản được hệ thống tự xác nhận vì quá hạn mà nhà hàng không phản hồi.</OpNote>}

        {stage === 'pay' && a && (
          <>
            <OpDl items={[
              { label: `Tiền hàng (${fmtKg(a.acceptedKg)})`, value: formatVnd(a.goodsValue ?? 0) },
              ...((a.deliveryFee ?? 0) > 0 ? [{ label: 'Phụ phí giao xa', value: formatVnd(a.deliveryFee ?? 0) }] : []),
              { label: 'Tiền cọc đã trừ', value: formatVnd(a.depositApplied ?? 0) },
              { label: 'Hạn trả', value: formatDateTime(a.balanceDueAt) },
              { label: 'Còn phải trả', value: formatVnd(a.balanceDue ?? 0), total: true },
            ]} />
            {dueSoon(a.balanceDueAt) && <OpNote tone="danger">Sắp hết hạn trả. Quá hạn thì đơn mất cọc, các đợt chưa giao bị huỷ và khoản chưa trả vẫn là nợ phải thanh toán.</OpNote>}
            {s.balance && <PayBox start={{ ...s.balance, batchCode }} />}
          </>
        )}

        {s.reviews?.map(r => <ShipmentReviewPanel key={r.stage} s={s} review={r} buyer />)}
        <div className="shipment-receipt-actions">
          {s.status === 'Dispatched' && (!review || review.status === 'Disputed') && <div>
            <OpBtn sm variant="ink" onClick={() => setRecord(record === 'normal' ? null : 'normal')}>{record === 'normal' ? 'Thu gọn' : stage === 'reweigh' ? 'Ghi lại số cân' : 'Ghi số cân và tình trạng cua'}</OpBtn>
            {prepaid && <OpBtn sm variant="ghost" onClick={() => setRecord(record === 'issue' ? null : 'issue')}>{record === 'issue' ? 'Đóng phần báo vấn đề' : 'Báo vấn đề khi nhận'}</OpBtn>}
            {record && <ReceiptForm issue={record === 'issue'} key={record + (review?.submittedAt ?? 'new')} s={s} buyer nameOf={specName} shipped={[]} />}
          </div>}
          {(stage === 'accept' || stage === 'transit') && (!review || review.status === 'Agreed') && (
            <div className="shipment-receipt-buttons">
              {!prepaid && !review && <OpBtn variant="ghost" sm={stage === 'transit'} onClick={() => open('refuse')}>Từ chối nhận vì đổi kế hoạch</OpBtn>}
              {stage === 'accept' && <OpBtn onClick={() => open('confirm')}><PackageCheck size={17} /> Xác nhận nghiệm thu</OpBtn>}
            </div>
          )}

          {weighed && <WeightReport shipmentNo={s.shipmentNo} canReweigh={s.status === "Dispatched"} lossLimitPct={s.transportLossAlertPct} />}
        </div>
        {weighed && (
          <OpMore label="Số liệu cân">
            <OpTable
              rows={s.lines}
              rowKey={(l) => l.lineId}
              columns={[
                { key: 'spec', header: 'Quy cách', cell: (l) => <><b>{specName(l.specCode)}</b><br /><small className="rd-muted">{formatVnd(l.pricePerKg)} / kg</small></> },
                { key: 'out', header: 'Xuất', num: true, cell: (l) => pair(l.dispatchedCrabs, l.dispatchedKg) },
                {
                  key: 'in', header: 'Nhận', num: true,
                  cell: (l) => <>{pair(l.receivedCrabs, l.receivedKg)}{l.transportLossKg ? <><br /><small className="rd-muted">hao hụt {fmtKg(l.transportLossKg)}</small></> : null}</>,
                },
                {
                  key: 'ok', header: 'Nghiệm thu', num: true,
                  cell: (l) => <><b>{pair(l.acceptedCrabs, l.acceptedKg)}</b>{l.rejectedCrabs ? <><br /><small className="op-danger">từ chối {l.rejectedCrabs} con</small></> : null}</>,
                },
                { key: 'value', header: 'Tiền hàng', num: true, cell: (l) => <Money value={l.goodsValue} /> },
              ]}
            />
            <OpKv items={[
              { label: 'Trại dự kiến xuất', value: formatDateTime(s.scheduledAt) },
              { label: 'Xuất hàng', value: formatDateTime(s.dispatchedAt) },
              { label: 'Nghiệm thu', value: formatDateTime(s.deliveredAt) },
              { label: 'Hạn đổi trả', value: formatDateTime(s.returnWindowEndsAt) },
              { label: 'Vận chuyển', value: s.transportCondition },
            ]} />
          </OpMore>
        )}
      </OpPanel>

      {dialog === 'confirm' && a && (
        <OpConfirm title={`Xác nhận nghiệm thu chuyến ${s.shipmentNo}`} confirmLabel="Xác nhận nghiệm thu" pending={confirm.isPending} error={confirm.error}
          onConfirm={() => confirm.mutate()} onClose={() => setDialog(null)}>
          <OpDl items={[
            { label: 'Nghiệm thu', value: pair(a.acceptedCrabs, a.acceptedKg) },
            { label: 'Tiền hàng', value: formatVnd(goods) },
            ...(deliveryFee > 0 ? [{ label: 'Phụ phí giao xa', value: formatVnd(deliveryFee) }] : []),
            { label: prepaid ? 'Trừ vào tiền đã trả' : 'Trừ vào tiền cọc', value: formatVnd(applied) },
            { label: 'Còn phải trả', value: formatVnd(prepaid ? 0 : goods + deliveryFee - applied), total: true },
          ]} />
        </OpConfirm>
      )}

      {dialog === 'refuse' && (
        <OpConfirm title={`Từ chối nhận chuyến ${s.shipmentNo}`} confirmLabel="Từ chối và chịu mất cọc" variant="danger" pending={refuse.isPending} error={refuse.error}
          disabled={reason.trim().length < 3} onConfirm={() => refuse.mutate({ reason: reason.trim() })} onClose={() => setDialog(null)}>
          <OpNote tone="danger">Bạn mất tiền cọc chưa dùng ({formatVnd(credit)}). Các đợt chưa giao bị huỷ. Không rút lại được.</OpNote>
          <Field label="Lý do từ chối" required>
            <TextArea value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}
    </div>
  )
}

/** Hoá đơn của đơn: mỗi đợt nghiệm thu một hoá đơn. */
export function InvoiceTable({ invoices }: { invoices: InvoiceResponse[] }) {
  return (
    <OpTable
      rows={invoices}
      rowKey={(i) => i.invoiceNo}
      columns={[
        { key: 'no', header: 'Số hoá đơn', cell: (i) => <><b className="op-mono">{i.invoiceNo}</b><br /><small className="rd-muted">{formatDateTime(i.issuedAt)}</small></> },
        { key: 'seq', header: 'Đợt', cell: (i) => (i.trancheSeq ? `Đợt ${i.trancheSeq}` : '—') },
        { key: 'seller', header: 'Bên bán', cell: (i) => i.sellerName },
        { key: 'amount', header: 'Số tiền', num: true, cell: (i) => <Money value={i.amount} /> },
        { key: 'status', header: 'Trạng thái', cell: (i) => <StatusBadge kind="invoice" value={i.status} /> },
      ]}
    />
  )
}
