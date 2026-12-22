/* /operator/deliveries/:shipmentNo — Một chuyến giao: việc cần làm tiếp (xuất hàng hoặc nhận hàng), dòng hàng, biên bản nghiệm thu,
   tiến trình, mã QR của đơn, in phiếu. GET /api/shipments/{shipmentNo}, POST /dispatch, POST /receipt (BR-162…168).
   QR gắn theo đơn, không có mã cho từng con. */
import { useParams } from 'react-router'
import { QRCodeSVG } from 'qrcode.react'
import { ArrowLeft, Printer } from '../../../shared/ui/icons'
import type { AllocationResponse, PagedResultOfPreorderResponse, PreorderResponse, ShipmentResponse, TrancheStatusResponse } from '../../../shared/api/api.gen'
import {
  Money, OpAside, OpBack, OpBadge, OpBtn, OpDl, OpFlow, OpHeading, OpNote, OpPanel, OpTable, QueryView, StatusBadge, formatDateTime, useGet,
  type FlowStep,
} from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { WeightReport } from '../../customer/WeightReport'
import { ShipmentReviewPanel } from '../../customer/ShipmentReviewPanel'
import { DispatchForm, ExcludedCrabsForm, ReceiptForm } from './ShipmentForms'
import { batchHref, dispatchDelay, dueText, enc, fmtKg, fmtNum } from './common'
import './sales.css'

export default function ShipmentPage() {
  const { shipmentNo = '' } = useParams()
  const shipment = useGet<ShipmentResponse>(`/api/shipments/${enc(shipmentNo)}`, undefined, { refetchInterval: q => q.state.data?.status === "Dispatched" || q.state.data?.status === "Scheduled" ? 5000 : false })
  return <QueryView query={shipment}>{(s) => <ShipmentView s={s} />}</QueryView>
}

function ShipmentView({ s }: { s: ShipmentResponse }) {
  // Người nuôi không đọc được đơn của khách qua /api/preorders/{orderNo} (chỉ khách đọc được), nên tìm đơn trong danh sách đơn của hộ nuôi.
  const mine = useGet<PagedResultOfPreorderResponse>('/api/operators/me/preorders', { pageSize: 100 })
  const order = { data: mine.data?.items.find((o) => o.orderNo === s.orderNo) as PreorderResponse | undefined, isError: mine.isError || (mine.isSuccess && !mine.data.items.some((o) => o.orderNo === s.orderNo)) }
  const code = order.data?.batchCode
  const tranches = useGet<TrancheStatusResponse[]>(code ? `/api/batches/${enc(code)}/delivery-tranches` : null, undefined, { refetchInterval: s.status === 'Scheduled' ? 5000 : false })
  const allocations = useGet<AllocationResponse[]>(code ? `/api/batches/${enc(code)}/allocations` : null)

  const tranche = tranches.data?.find((t) => t.orderNo === s.orderNo && t.seq === s.trancheSeq)
  const delay = tranche && dispatchDelay(tranche, Date.now())
  // Số con đã phân bổ theo dòng; null khi còn đang tải, rỗng khi đợt giao không còn mở.
  const allocated: Record<number, number> | null = tranche
    ? Object.fromEntries(tranche.lines.map((l) => [l.lineId, l.allocatedCrabs]))
    : tranches.isSuccess || tranches.isError || order.isError ? {} : null
  const shipped = (allocations.data ?? []).filter((a) => a.orderNo === s.orderNo && a.trancheSeq === s.trancheSeq && a.status === 'Shipped')
  const { specName } = useSpecName()
  const nameOf = (specCode: string) => specName(specCode, order.data?.lines.find((l) => l.specCode === specCode)?.specName)
  // Lượng khách đặt của đợt, làm nổi ở tiêu đề form: đúng đơn vị khách chọn (con hoặc kg), lấy từ đơn nên không đổi khi giao thiếu.
  const orderedLines = order.data?.tranches.find((t) => t.seq === s.trancheSeq)?.lines ?? []
  const orderedCrabs = orderedLines.reduce((n, l) => n + (l.qtyKg == null ? l.qtyCrabs ?? l.convertedCrabs : 0), 0)
  const orderedKg = orderedLines.reduce((n, l) => n + (l.qtyKg ?? 0), 0)
  const orderedParts = [orderedCrabs > 0 ? `${orderedCrabs} con` : '', orderedKg > 0 ? fmtKg(orderedKg) : ''].filter(Boolean)
  const orderedMark = orderedParts.length > 0 ? `Khách đặt ${orderedParts.join(' + ')}` : undefined
  const acc = s.acceptance
  const refused = acc?.status === 'Refused' || s.status === 'Refused'
  const balanceDue = acc?.balanceDueAt && !acc.balancePaidAt ? dueText(acc.balanceDueAt) : null
  // Quá hạn trả phần còn lại: đơn mất cọc nhưng cua đã ở nhà hàng, phần chưa trả là nợ (không quay về tồn).
  const debt = acc?.status === 'Confirmed' && !acc.balancePaidAt && (acc.balanceDue ?? 0) > 0 && order.data?.status === 'Forfeited' ? acc.balanceDue : null
  const specOf = (crabCode: string) => {
    const a = allocations.data?.find((x) => x.crabCode === crabCode)
    return a ? nameOf(a.crabSpecCode ?? a.lineSpecCode ?? '') : undefined
  }
  const address = tranche?.deliveryAddress || order.data?.deliveryAddress
  const info = [
    { label: 'Đặt lúc', value: formatDateTime(tranche?.placedAt ?? order.data?.placedAt) },
    ...(tranche?.recipientPhone ? [{ label: 'Điện thoại', value: tranche.recipientPhone }] : []),
    ...(address ? [{ label: 'Giao tới', value: address }] : []),
    { label: 'Khoảng cách khi đặt', value: fmtNum(tranche?.deliveryDistanceKm ?? order.data?.deliveryDistanceKm, 'km') },
    ...(tranche?.deliveryFee ? [{ label: 'Phụ phí giao xa đã chốt cho đợt (đơn cũ)', value: <Money value={tranche.deliveryFee} /> }] : []),
    ...(s.transportCondition ? [{ label: 'Vận chuyển', value: s.transportCondition }] : []),
    ...(s.returnWindowEndsAt ? [{ label: 'Hạn đổi trả', value: formatDateTime(s.returnWindowEndsAt) }] : []),
  ]

  const steps: FlowStep[] = [
    { title: 'Xuất hàng', sub: s.dispatchedAt ? formatDateTime(s.dispatchedAt) : `Dự kiến ${formatDateTime(s.scheduledAt)}`, state: s.dispatchedAt ? 'done' : s.status === 'Scheduled' ? 'now' : 'todo' },
    { title: 'Nhận hàng, cân lần hai', sub: acc ? formatDateTime(acc.operatorRecordedAt) : undefined, state: acc ? 'done' : s.status === 'Dispatched' ? 'now' : 'todo' },
    {
      title: refused ? 'Khách từ chối nhận' : acc?.autoConfirmed ? 'Tự xác nhận nghiệm thu' : 'Khách xác nhận nghiệm thu',
      sub: acc?.customerConfirmedAt ? formatDateTime(acc.customerConfirmedAt) : acc?.autoConfirmAt ? `Tự xác nhận lúc ${formatDateTime(acc.autoConfirmAt)}` : undefined,
      state: refused ? 'bad' : acc?.customerConfirmedAt ? 'done' : acc ? 'now' : 'todo',
    },
    {
      title: 'Thu phần còn lại',
      sub: acc?.balancePaidAt ? formatDateTime(acc.balancePaidAt) : debt ? 'Quá hạn, chuyển thành nợ' : balanceDue ? `Hạn ${formatDateTime(acc?.balanceDueAt)} (${balanceDue.text})` : undefined,
      state: acc?.balancePaidAt ? 'done' : balanceDue?.late ? 'bad' : acc?.customerConfirmedAt ? 'now' : 'todo',
    },
  ]

  return (
    <>
      <OpHeading
        crumb={<OpBack href="/operator/deliveries"><ArrowLeft size={16} /> Giao hàng</OpBack>}
        eyebrow={`Đơn ${s.orderNo} · đợt ${s.trancheSeq}`}
        title={tranche?.recipientName ? `Giao cho ${tranche.recipientName}` : `Chuyến giao ${s.shipmentNo}`}
        action={
          <>
            <StatusBadge kind="shipment" value={s.status} />
            <OpBtn variant="ghost" sm className="os-noprint" onClick={() => window.print()}><Printer size={15} /> In phiếu</OpBtn>
          </>
        }
      />

      <div className="op-split os-sheet">
        <div>
          {s.reviews?.map(r => <ShipmentReviewPanel key={r.stage} s={s} review={r} buyer={false} />)}
          {refused && !s.reviews?.some(r => r.status === 'Cancelled') && <OpNote tone="danger">Khách từ chối nhận. Đơn mất cọc, cua quay về tồn để bán lại.</OpNote>}
          {acc?.status === 'Pending' && acc.autoConfirmAt && <OpNote tone="info">
            Nhà hàng chưa xác nhận biên bản. Đến {formatDateTime(acc.autoConfirmAt)} mà nhà hàng không xác nhận hoặc gửi số cân khác, hệ thống tự xác nhận theo biên bản này.
          </OpNote>}
          {acc?.autoConfirmed && <OpNote tone="info">Nhà hàng không xác nhận đúng hạn nên hệ thống đã tự xác nhận theo biên bản của trại.</OpNote>}
          {debt && <OpNote tone="danger">
            Nhà hàng quá hạn trả phần còn lại, đơn đã mất cọc. Cua đã giao vẫn tính là hàng đã giao. Khoản <Money value={debt} /> là nợ của nhà hàng, chưa vào doanh thu Lô cho tới khi thu được.
          </OpNote>}
          {(s.unresolvedCrabCodes?.length ?? 0) > 0 && <ExcludedCrabsForm key={s.unresolvedCrabCodes!.join()} s={s} specOf={specOf} />}
          {s.status === 'Scheduled' && (delay || tranche?.proposedAt) && <OpNote tone="danger">
            {delay && <strong>{delay}. </strong>}Chờ nhà hàng đồng ý giờ nhận mới trước khi xuất chuyến. <a href="/operator/deliveries">Mở lịch giao hàng</a>
          </OpNote>}
          {s.status === 'Scheduled' && !delay && !tranche?.proposedAt && !s.reviews?.some(r => r.stage === 'Dispatch' && r.status !== 'Agreed') && <DispatchForm key={s.shipmentNo} s={s} mark={orderedMark} ordered={tranche?.lines} allocated={allocated} nameOf={nameOf} />}
          {s.status === 'Dispatched' && !s.reviews?.some(r => r.stage === 'Receipt') && (!acc || acc.status === 'Pending') && <ReceiptForm key={acc?.operatorRecordedAt ?? 'new'} s={s} mark={orderedMark} shipped={shipped} nameOf={nameOf} />}

          {s.dispatchedAt && <WeightReport shipmentNo={s.shipmentNo} canReweigh={s.status === "Dispatched"} lossLimitPct={s.transportLossAlertPct} />}
          <OpPanel title="Hàng trong chuyến" action={acc ? (acc.autoConfirmed ? <OpBadge tone="ok">Hệ thống tự xác nhận</OpBadge> : <StatusBadge kind="acceptance" value={acc.status} />) : undefined}>
            <OpTable
              rows={s.lines}
              rowKey={(l) => l.lineId}
              empty="Chuyến giao chưa có dòng hàng"
              columns={[
                { key: 'spec', header: 'Quy cách', cell: (l) => <><b>{nameOf(l.specCode)}</b><span className="os-sub"><Money value={l.pricePerKg} /> / kg</span></> },
                { key: 'out', header: 'Xuất', num: true, cell: (l) => l.dispatchedCrabs === null ? (allocated ? `${allocated[l.lineId] ?? 0} con` : '—') : <>{l.dispatchedCrabs} con<span className="os-sub">{fmtKg(l.dispatchedKg)}</span></> },
                { key: 'in', header: 'Nhận', num: true, cell: (l) => l.receivedCrabs === null ? '—' : <>{l.receivedCrabs} con<span className="os-sub">{fmtKg(l.receivedKg)}{l.transportLossKg ? ` · hao ${fmtKg(l.transportLossKg)}` : ''}</span></> },
                { key: 'ok', header: 'Chấp nhận', num: true, cell: (l) => l.acceptedCrabs === null ? '—' : <><b>{l.acceptedCrabs} con</b><span className="os-sub">{fmtKg(l.acceptedKg)}{l.rejectedCrabs ? ` · từ chối ${l.rejectedCrabs}` : ''}</span></> },
                { key: 'value', header: 'Tiền hàng', num: true, cell: (l) => <Money value={l.goodsValue} /> },
              ]}
            />
            {acc?.discrepancyReason && <p className="rd-muted">Chênh lệch: {acc.discrepancyReason}</p>}
            {acc && acc.goodsValue !== null && (
              <OpDl items={[
                { label: 'Tiền hàng', value: <Money value={acc.goodsValue} /> },
                ...(acc.deliveryFee ? [{ label: 'Phụ phí giao xa khi nghiệm thu', value: <Money value={acc.deliveryFee} /> }] : []),
                { label: 'Trừ cọc', value: <Money value={acc.depositApplied} /> },
                { label: debt ? 'Nhà hàng còn nợ' : 'Khách còn phải trả', value: <span className="op-inline"><Money value={acc.balanceDue} />{s.balance && !debt && <StatusBadge kind="payment" value={s.balance.status} />}</span>, total: true },
              ]} />
            )}
          </OpPanel>
        </div>

        <OpAside>
          <OpFlow steps={steps} />
          {info.length > 0 && <dl className="os-shipment-contact">{info.map(({ label, value }) => (
            <div key={label}><dt>{label}</dt><dd>{value}</dd></div>
          ))}</dl>}
          {s.traceCode && (
            <div className="os-qr">
              <QRCodeSVG value={`${window.location.origin}/trace/${enc(s.traceCode)}`} size={168} level="M" marginSize={2} title={`Mã QR của đơn ${s.orderNo}`} />
              <small>Mã QR của đơn</small>
              <a className="op-link os-noprint" href={`/trace/${enc(s.traceCode)}`} target="_blank" rel="noreferrer">Mở trang truy xuất</a>
            </div>
          )}
          {code && <a className="op-link os-noprint" href={batchHref(code, 'deliveries')}>Lô {code}</a>}
        </OpAside>
      </div>
    </>
  )
}
