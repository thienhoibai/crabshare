import './customer-shopping.css'
/* Một chuyến giao của đơn và bảng hoá đơn (BR-164 – BR-171).
   Thẻ chuyến chỉ hiện việc khách cần làm: nhập số cân nhận hàng, trả phần còn lại; số liệu cân hai lần gấp trong "Số liệu cân".
   POST /api/shipments/{no}/acceptance/confirm → tiền hàng, trừ cọc, phần còn lại qua VietQR, hoá đơn đợt.
   POST /api/shipments/{no}/acceptance/refuse → mất cọc, cua quay về để bán lại (BR-169). */
import { useState } from 'react'
import { PackageCheck } from '../../shared/ui/icons'
import type { InvoiceResponse, RefuseDeliveryRequest, ShipmentResponse } from '../../shared/api/api.gen'
import {
  Field, Money, OpBadge, OpBtn, OpConfirm, OpDl, OpFacts, OpKv, OpMore, OpNote, OpPanel, OpTable, StatusBadge, TextArea, formatDateTime, formatVnd, useSend,
  type Fact,
} from '../../shared/ui/console'
import { awaitingHandover, balanceOverdue, expectedPayment, fmtKg, shipmentStage } from './customerData'
import { BuyerReceiptForm, FarmFaultDialog } from './BuyerReceiptForm'
import { shipmentBadge, unpaidReturn } from '../operator/sales/common'
import { ShipmentReviewPanel } from './ShipmentReviewPanel'
import { WeightReport } from './WeightReport'
import { PayBox } from './PayBox'
import { shortCode } from '../../shared/lib/shortCode'

const pair = (crabs: number | null, kg: number | null) => (crabs === null ? '—' : `${crabs} con · ${fmtKg(kg)}`)

/** Còn dưới 12 giờ để trả phần còn lại: lúc này mới cần cảnh báo mất cọc. */
const dueSoon = (iso: string | null) => !!iso && Date.parse(iso) - Date.now() < 12 * 3_600_000

/** Trả nợ của chuyến đã nhận: mã cũ đã huỷ khi quá hạn nên khách lấy mã mới, tới khi Lô công bố quyết toán. */
function DebtPayment({ s, batchCode }: { s: ShipmentResponse; batchCode: string }) {
  const newCode = useSend<ShipmentResponse, void>('post', `/api/shipments/${encodeURIComponent(s.shipmentNo)}/debt-payment`)
  const payable = s.acceptance?.debtPayable
  const offset = s.acceptance?.debtOffset ?? 0
  if (payable === false && offset > 0) {
    // Duyệt rồi thì số còn nợ đã bớt phần trừ; mới công bố thì chưa bớt.
    return <OpNote tone="danger">Lô đã công bố quyết toán nên không nhận trả nợ trên web nữa. {formatVnd(offset)} tiền cua bạn còn nợ được trừ vào tiền chia của bạn ở Lô này.</OpNote>
  }
  if (payable === false) return <OpNote tone="danger">Lô đã công bố quyết toán nên không nhận trả nợ trên web nữa. Liên hệ Admin để trả khoản này.</OpNote>
  if (payable == null) return <OpNote tone="danger">Mã chuyển khoản cũ đã hết hạn, đừng chuyển theo mã đó nữa. Khoảng một phút sau, trang này hiện nút lấy mã mới.</OpNote>
  if (s.balance?.status === 'Pending' && Date.parse(s.balance.expiresAt) > Date.now()) return <PayBox key={s.balance.paymentRequestId} start={{ ...s.balance, batchCode }} />
  return (
    <div className="op-stack" style={{ gap: 10 }}>
      <p className="rd-muted">Mã chuyển khoản cũ không dùng được nữa. Lấy mã mới rồi chuyển đúng số tiền còn nợ.</p>
      <div><OpBtn disabled={newCode.isPending} onClick={() => newCode.mutate()}>Lấy mã để trả nợ</OpBtn></div>
    </div>
  )
}

export function ShipmentCard({ s, prepaid = false, farmLate = false, promisedAt, credit, batchCode, specName }: { s: ShipmentResponse; prepaid?: boolean; farmLate?: boolean; promisedAt?: string | null; credit: number; batchCode: string; specName: (code: string) => string }) {
  const [dialog, setDialog] = useState<'confirm' | 'refuse' | 'fault' | null>(null)
  const [reason, setReason] = useState('')
  const base = `/api/shipments/${encodeURIComponent(s.shipmentNo)}/acceptance`
  const confirm = useSend<ShipmentResponse, void>('post', `${base}/confirm`, { success: 'Đã xác nhận nghiệm thu.', quietError: true, onSuccess: () => setDialog(null) })
  const refuse = useSend<ShipmentResponse, RefuseDeliveryRequest>('post', `${base}/refuse`, { success: 'Đã ghi nhận từ chối nhận hàng.', quietError: true, onSuccess: () => setDialog(null) })

  const review = s.reviews?.find(r => r.stage === 'Receipt')
  const dispatch = s.reviews?.find(r => r.stage === 'Dispatch')
  // Quản trị viên đã kết luận trại không có lỗi: khách nhập số cân để nhận, hoặc bỏ hàng và mất cọc.
  const returnDenied = review?.status === 'ReturnDenied'
  const canSend = !review || review.status === 'Disputed' || returnDenied
  const [record, setRecord] = useState(false)
  const stage = shipmentStage(s)
  const a = s.acceptance
  const rawGoods = s.lines.reduce((sum, l) => sum + (l.goodsValue ?? 0), 0)
  const goods = Math.max(0, rawGoods - (dispatch?.status === "Agreed" ? dispatch.supportAmount : 0))
  const deliveryFee = a?.deliveryFee ?? 0
  // Đơn chia đợt: mỗi chuyến chỉ trừ phần cọc của mình, phần còn lại giữ cho đợt sau.
  const share = s.depositShare ?? credit
  const applied = Math.min(share, goods + deliveryFee)
  const sent = pair(s.lines.reduce((sum, l) => sum + (l.dispatchedCrabs ?? 0), 0), s.lines.reduce((sum, l) => sum + (l.dispatchedKg ?? 0), 0))
  const open = (kind: 'confirm' | 'refuse' | 'fault') => { confirm.reset(); refuse.reset(); setReason(''); setDialog(kind) }
  const weighed = s.lines.some((l) => l.dispatchedCrabs !== null)
  const late = balanceOverdue(s)
  // Trại còn giữ cua, chờ khách trả đủ. Đơn cũ đã nhận cua rồi mới trả thì vẫn theo hạn tính bằng giờ.
  const held = awaitingHandover(s)
  const overdue = held && !!a?.balanceDueAt && Date.parse(a.balanceDueAt) <= Date.now()
  const justPaid = stage === 'done' && (a?.balanceDue ?? 0) > 0 && !!s.deliveredAt && a?.balancePaidAt === s.deliveredAt && Date.now() - Date.parse(s.deliveredAt) < 3_600_000

  const facts: Fact[] = stage === 'accept' && a ? [
    { label: 'Nghiệm thu', value: pair(a.acceptedCrabs, a.acceptedKg), tone: 'ok' },
    { label: 'Từ chối', value: `${a.rejectedCrabs} con`, tone: a.rejectedCrabs > 0 ? 'danger' : undefined },
    { label: 'Tiền hàng', value: formatVnd(goods) },
  ] : stage === 'done' && a ? [
    { label: 'Nghiệm thu', value: pair(a.acceptedCrabs, a.acceptedKg), tone: 'ok' },
    { label: 'Tiền hàng', value: formatVnd(a.goodsValue ?? 0) },
    ...((a.deliveryFee ?? 0) > 0 ? [{ label: 'Phụ phí giao xa', value: formatVnd(a.deliveryFee ?? 0) }] : []),
    { label: prepaid ? 'Đã trả trước' : 'Cọc đã trừ', value: formatVnd(a.depositApplied ?? 0) },
    a.debtOffset ? { label: 'Đã trừ vào tiền chia', value: formatVnd(a.debtOffset) } : { label: 'Đã trả thêm', value: formatVnd(a.balanceDue ?? 0) },
  ] : s.status === 'Dispatched' ? [
    { label: 'Đã xuất', value: sent },
    { label: 'Xuất lúc', value: formatDateTime(s.dispatchedAt) },
    ...(s.arrivedAt ? [{ label: 'Tới điểm hẹn', value: formatDateTime(s.arrivedAt) }] : []),
    ...(!prepaid && (stage === 'transit' || stage === 'weigh') ? [{ label: 'Dự kiến trả khi nhận', value: formatVnd(expectedPayment(s, share)) }] : []),
  ] : stage === 'scheduled' ? [...(promisedAt ? [{ label: 'Bạn hẹn nhận', value: formatDateTime(promisedAt) }] : []), { label: 'Trại dự kiến xuất', value: formatDateTime(s.scheduledAt) }] : []

  return (
    <div id={`shipment-${s.shipmentNo}`} style={{ scrollMarginTop: 90 }}>
      <OpPanel accent={stage === 'weigh' || stage === 'reweigh' || stage === 'accept' || stage === 'pay'}
        title={stage === 'weigh' || stage === 'reweigh' ? `Nhận hàng chuyến ${shortCode(s.shipmentNo)}` : stage === 'accept' ? `Nghiệm thu chuyến ${shortCode(s.shipmentNo)}` : stage === 'pay' ? `${held ? 'Trả tiền để nhận cua' : late ? 'Trả nợ' : 'Trả phần còn lại'} · ${shortCode(s.shipmentNo)}` : `Chuyến ${shortCode(s.shipmentNo)}`}
        action={<span className="op-inline"><OpBadge>Đợt {s.trancheSeq}</OpBadge><StatusBadge kind="shipment" value={shipmentBadge(unpaidReturn(s) ? 'UnpaidReturn' : s.status, s.arrivedAt, held)} /></span>}>
        {facts.length > 0 && <OpFacts items={facts} />}

        {stage === 'weigh' && <OpNote tone="info">Xe của trại đã tới. Cùng trại đếm và cân lại cua, rồi nhập số kg hai bên đã thống nhất. {prepaid ? 'Trại bấm đồng ý là bạn nhận cua.' : 'Trại bấm đồng ý thì bạn quét mã trả phần còn lại, trả đủ trại mới giao cua.'}</OpNote>}
        {stage === 'transit' && !prepaid && <OpNote tone="info">Chuẩn bị sẵn tiền: hai bên cân xong, bạn trả đủ phần còn lại thì trại mới giao cua.</OpNote>}
        {justPaid && <OpNote tone="ok">Đã nhận đủ tiền. Trại giao cua cho bạn ngay bây giờ.</OpNote>}
        {stage === 'accept' && a?.discrepancyReason && <OpNote tone="warn">Chênh lệch: {a.discrepancyReason}</OpNote>}
        {stage === 'accept' && a?.autoConfirmAt && <OpNote tone="info">
          Kiểm lại số cân rồi xác nhận trước {formatDateTime(a.autoConfirmAt)}. Nếu số liệu không đúng, ghi số cân của bạn để trại đối chiếu. Quá hạn mà không có phản hồi, hệ thống tự xác nhận theo biên bản này.
        </OpNote>}
        {a?.autoConfirmed && stage !== 'accept' && <OpNote tone="info">Biên bản được hệ thống tự xác nhận vì quá hạn mà bạn không phản hồi.</OpNote>}

        {stage === 'pay' && a && (
          <>
            <OpDl items={[
              { label: `Tiền hàng (${fmtKg(a.acceptedKg)})`, value: formatVnd(a.goodsValue ?? 0) },
              ...((a.deliveryFee ?? 0) > 0 ? [{ label: 'Phụ phí giao xa', value: formatVnd(a.deliveryFee ?? 0) }] : []),
              { label: 'Tiền cọc đã trừ', value: formatVnd(a.depositApplied ?? 0) },
              { label: late ? 'Đã quá hạn từ' : 'Hạn trả', value: formatDateTime(a.balanceDueAt) },
              { label: late ? 'Còn nợ' : 'Còn phải trả', value: formatVnd(a.balanceDue ?? 0), total: true },
            ]} />
            {held ? <>
              {overdue
                ? <OpNote tone="danger">Đã quá hạn trả. Trại còn chờ thì bạn vẫn trả được ngay bây giờ. Trại mang cua về thì bạn mất cọc.</OpNote>
                : <OpNote tone="info">Trại giữ cua cho tới khi nhận đủ tiền. Quá hạn mà chưa trả, trại có thể mang cua về và bạn mất cọc.</OpNote>}
              {s.balance && <PayBox start={{ ...s.balance, batchCode }} dueAt={a.balanceDueAt} />}
            </> : late ? <DebtPayment s={s} batchCode={batchCode} /> : <>
              {dueSoon(a.balanceDueAt) && <OpNote tone="danger">Sắp hết hạn trả. Quá hạn thì mất cọc, các đợt chưa giao bị huỷ và khoản chưa trả vẫn phải thanh toán.</OpNote>}
              {s.balance && <PayBox start={{ ...s.balance, batchCode }} />}
            </>}
          </>
        )}

        {s.reviews?.map(r => <ShipmentReviewPanel key={r.stage} s={s} review={r} buyer />)}
        <div className="shipment-receipt-actions">
          {(stage === 'weigh' || stage === 'reweigh' || record) && canSend && (
            <BuyerReceiptForm key={review?.submittedAt ?? 'new'} s={s} credit={share} prepaid={prepaid} specName={specName} />
          )}
          {s.status === 'Dispatched' && canSend && !held && (
            <div className="shipment-receipt-buttons">
              {(stage === 'transit' || stage === 'accept') && !record && <OpBtn variant="ghost" sm onClick={() => setRecord(true)}>{stage === 'accept' ? 'Số cân không đúng, tôi nhập lại' : 'Xe đã tới, nhập số cân'}</OpBtn>}
              {!returnDenied && (s.arrivedAt || record || review) && <OpBtn variant="ghost" sm onClick={() => open('fault')}>Trả cả chuyến vì lỗi của trại</OpBtn>}
              {!prepaid && !farmLate && (!review || returnDenied) && <OpBtn variant="ghost" sm onClick={() => open('refuse')}>{returnDenied ? 'Không nhận hàng, chịu mất cọc' : 'Từ chối nhận vì đổi kế hoạch'}</OpBtn>}
              {stage === 'accept' && <OpBtn onClick={() => open('confirm')}><PackageCheck size={17} /> Xác nhận nghiệm thu</OpBtn>}
            </div>
          )}

          {weighed && <WeightReport shipmentNo={s.shipmentNo} canReweigh={s.status === "Dispatched" && !held} lossLimitPct={s.transportLossAlertPct} />}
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
        <OpConfirm title={`Xác nhận nghiệm thu chuyến ${shortCode(s.shipmentNo)}`} confirmLabel="Xác nhận nghiệm thu" pending={confirm.isPending} error={confirm.error}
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

      {dialog === 'fault' && <FarmFaultDialog s={s} onClose={() => setDialog(null)} />}

      {dialog === 'refuse' && (
        <OpConfirm title={`Từ chối nhận chuyến ${shortCode(s.shipmentNo)}`} confirmLabel="Từ chối và chịu mất cọc" variant="danger" pending={refuse.isPending} error={refuse.error}
          disabled={reason.trim().length < 3} onConfirm={() => refuse.mutate({ reason: reason.trim() })} onClose={() => setDialog(null)}>
          <OpNote tone="danger">Bạn mất tiền cọc chưa dùng ({formatVnd(credit)}). Các đợt chưa giao bị huỷ. Không rút lại được.</OpNote>
          {!returnDenied && <p className="rd-muted">Cua chết, thiếu hoặc sai loại thì đóng hộp này và chọn “Trả cả chuyến vì lỗi của trại” để được hoàn cọc.</p>}
          <Field name="reason" label="Lý do từ chối" required>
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
