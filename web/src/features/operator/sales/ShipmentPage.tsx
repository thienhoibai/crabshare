/* /operator/deliveries/:shipmentNo — Một chuyến giao: việc cần làm tiếp (xuất hàng, báo đã tới, đồng ý số cân của khách), dòng hàng, biên bản nghiệm thu,
   tiến trình, mã QR của đơn, in phiếu. GET /api/shipments/{shipmentNo}, POST /dispatch, POST /arrive, POST /buyer-receipt/reply, POST /handover/wait và /handover/take-back (BR-162…168).
   QR gắn theo đơn, không có mã cho từng con. */
import { useParams } from 'react-router'
import { QRCodeSVG } from 'qrcode.react'
import { ArrowLeft, Printer } from '../../../shared/ui/icons'
import type { AllocationResponse, OperatorOrderPage, PreorderResponse, ShipmentResponse, TrancheStatusResponse } from '../../../shared/api/api.gen'
import {
  Money, OpAside, OpBack, OpBadge, OpBtn, OpDl, OpFlow, OpHeading, OpNote, OpPanel, OpTable, QueryView, StatusBadge, formatDateTime, useGet,
  type FlowStep,
} from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { WeightReport } from '../../customer/WeightReport'
import { ShipmentReviewPanel } from '../../customer/ShipmentReviewPanel'
import { awaitingHandover } from '../../customer/customerData'
import { ArrivePanel, DispatchForm, ExcludedCrabsForm, HandoverPanel } from './ShipmentForms'
import { AllocatedCrabs, crabsOf } from './AllocatedCrabs'
import { batchHref, dispatchDelay, shipmentBadge, unpaidReturn, dueText, enc, fmtKg, fmtNum } from './common'
import './sales.css'
import { shortCode } from '../../../shared/lib/shortCode'
import { LotName } from '../../../shared/lots/lots'

export default function ShipmentPage() {
  const { shipmentNo = '' } = useParams()
  const shipment = useGet<ShipmentResponse>(`/api/shipments/${enc(shipmentNo)}`, undefined, { refetchInterval: q => q.state.data?.status === "Dispatched" || q.state.data?.status === "Scheduled" ? 5000 : false })
  return <QueryView query={shipment}>{(s) => <ShipmentView s={s} />}</QueryView>
}

function ShipmentView({ s }: { s: ShipmentResponse }) {
  // Người nuôi không đọc được đơn của khách qua /api/preorders/{orderNo} (chỉ khách đọc được), nên tìm theo mã đơn trong danh sách đơn của hộ nuôi.
  const mine = useGet<OperatorOrderPage>('/api/operators/me/preorders', { q: s.orderNo })
  const order = { data: mine.data?.items.find((o) => o.orderNo === s.orderNo) as PreorderResponse | undefined, isError: mine.isError || (mine.isSuccess && !mine.data.items.some((o) => o.orderNo === s.orderNo)) }
  const code = order.data?.batchCode
  const tranches = useGet<TrancheStatusResponse[]>(code ? `/api/batches/${enc(code)}/delivery-tranches` : null, undefined, { refetchInterval: s.status === 'Scheduled' ? 5000 : false })
  const allocations = useGet<AllocationResponse[]>(code ? `/api/batches/${enc(code)}/allocations` : null)

  const tranche = tranches.data?.find((t) => t.orderNo === s.orderNo && t.seq === s.trancheSeq)
  const delay = tranche && dispatchDelay(tranche, Date.now())
  // Trang tự tải lại mỗi 5 giây khi chờ xuất nên tới giờ là nút Xuất hàng mở.
  const tooEarly = s.status === 'Scheduled' && !!tranche?.earliestDispatchAt && Date.parse(tranche.earliestDispatchAt) > Date.now()
  // Số con đã phân bổ theo dòng; null khi còn đang tải, rỗng khi đợt giao không còn mở.
  const allocated: Record<number, number> | null = tranche
    ? Object.fromEntries(tranche.lines.map((l) => [l.lineId, l.allocatedCrabs]))
    : tranches.isSuccess || tranches.isError || order.isError ? {} : null
  const { specName } = useSpecName()
  const nameOf = (specCode: string) => specName(specCode, order.data?.lines.find((l) => l.specCode === specCode)?.specName)
  // Lượng khách đặt của đợt, làm nổi ở tiêu đề form: đúng đơn vị khách chọn (con hoặc kg), lấy từ đơn nên không đổi khi giao thiếu.
  const orderedLines = order.data?.tranches.find((t) => t.seq === s.trancheSeq)?.lines ?? []
  const orderedCrabs = orderedLines.reduce((n, l) => n + (l.qtyKg == null ? l.qtyCrabs ?? l.convertedCrabs : 0), 0)
  const orderedKg = orderedLines.reduce((n, l) => n + (l.qtyKg ?? 0), 0)
  const orderedParts = [orderedCrabs > 0 ? `${orderedCrabs} con` : '', orderedKg > 0 ? fmtKg(orderedKg) : ''].filter(Boolean)
  const orderedMark = orderedParts.length > 0 ? `Khách đặt ${orderedParts.join(' + ')}` : undefined
  const acc = s.acceptance
  // Trước khi có biên bản nghiệm thu, cho người nuôi thấy tiền của chuyến: số kg đã xuất, chưa xuất thì số cân lúc phân hạng.
  const estimate = acc || s.status === 'Cancelled' ? 0
    : Math.round(s.lines.reduce((n, l) => n + l.pricePerKg * (l.dispatchedKg ?? l.dispatchWeight?.gradedKg ?? 0), 0))
  const deposit = tranche?.orderDepositAmount ?? order.data?.depositAmount
  // Cọc tính cho cả đơn nên chỉ trừ được vào chuyến khi đơn có đúng một đợt.
  const singleTranche = order.data?.tranches.length === 1
  const refused = acc?.status === 'Refused' || s.status === 'Refused'
  // Trại còn giữ cua chờ tiền; chốt số cân rồi mà khách không trả thì trại đã mang cua về.
  const held = awaitingHandover(s)
  const takenBack = unpaidReturn(s)
  const handedOver = s.status === 'Accepted'
  const balanceDue = acc?.balanceDueAt && !acc.balancePaidAt && !refused ? dueText(acc.balanceDueAt) : null
  // Quá hạn trả phần còn lại: đơn mất cọc nhưng cua đã ở người mua, phần chưa trả là nợ (không quay về tồn).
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
    { label: 'Bán kính từ trại tới nơi nhận', value: fmtNum(tranche?.deliveryDistanceKm ?? order.data?.deliveryDistanceKm, 'km') },
    ...(tranche?.deliveryFee ? [{ label: 'Phụ phí giao xa đã chốt cho đợt (đơn cũ)', value: <Money value={tranche.deliveryFee} /> }] : []),
    ...(s.transportCondition ? [{ label: 'Vận chuyển', value: s.transportCondition }] : []),
    ...(s.returnWindowEndsAt ? [{ label: 'Hạn đổi trả', value: formatDateTime(s.returnWindowEndsAt) }] : []),
  ]

  const receiptReview = s.reviews?.find((r) => r.stage === 'Receipt')
  const steps: FlowStep[] = [
    { title: 'Xuất hàng', sub: s.dispatchedAt ? formatDateTime(s.dispatchedAt) : `Dự kiến ${formatDateTime(s.scheduledAt)}`, state: s.dispatchedAt ? 'done' : s.status === 'Scheduled' ? 'now' : 'todo' },
    { title: 'Tới điểm hẹn', sub: s.arrivedAt ? formatDateTime(s.arrivedAt) : undefined, state: s.arrivedAt || acc ? 'done' : s.status === 'Dispatched' ? 'now' : 'todo' },
    {
      title: 'Khách nhập số cân',
      sub: receiptReview ? formatDateTime(receiptReview.submittedAt) : acc ? formatDateTime(acc.operatorRecordedAt) : undefined,
      state: receiptReview?.status === 'Disputed' || receiptReview?.status === 'ReturnDenied' ? 'now' : receiptReview || acc ? 'done' : s.status === 'Dispatched' && s.arrivedAt ? 'now' : 'todo',
    },
    {
      title: refused && !takenBack ? (!s.buyerForfeited && !receiptReview ? 'Khách huỷ vì trại trễ hẹn' : receiptReview?.status === 'Cancelled' ? 'Đã huỷ, hoàn cọc cho khách' : 'Khách từ chối nhận') : acc?.autoConfirmed || receiptReview?.autoReplied ? 'Hệ thống tự chốt số cân' : receiptReview?.status === 'Escalated' ? 'Chờ quản trị viên quyết định' : 'Trại đồng ý số cân',
      sub: acc?.customerConfirmedAt ? formatDateTime(acc.customerConfirmedAt) : acc?.autoConfirmAt ? `Tự chốt lúc ${formatDateTime(acc.autoConfirmAt)}` : receiptReview?.replyDueAt ? `${receiptReview.receipt?.refuseTranche ? 'Hạn trả lời' : 'Tự chốt lúc'} ${formatDateTime(receiptReview.replyDueAt)}` : undefined,
      state: refused && !takenBack ? 'bad' : acc?.customerConfirmedAt ? 'done' : acc || receiptReview?.status === 'Pending' || receiptReview?.status === 'Escalated' ? 'now' : 'todo',
    },
    {
      title: takenBack ? 'Khách không trả tiền' : 'Khách trả phần còn lại',
      sub: acc?.balancePaidAt ? formatDateTime(acc.balancePaidAt) : debt ? 'Quá hạn, chuyển thành nợ' : balanceDue ? `Hạn ${formatDateTime(acc?.balanceDueAt)} (${balanceDue.text})` : undefined,
      state: acc?.balancePaidAt ? 'done' : balanceDue?.late || takenBack ? 'bad' : held || (handedOver && acc?.customerConfirmedAt) ? 'now' : 'todo',
    },
    {
      title: takenBack ? 'Trại mang cua về' : 'Giao cua cho khách',
      sub: s.deliveredAt ? formatDateTime(s.deliveredAt) : undefined,
      state: handedOver || takenBack ? 'done' : 'todo',
    },
  ]

  // Cua của chuyến không giao được: còn con chưa xác nhận thì nhắc việc, xong hết thì báo đã xong.
  const returning = (s.unresolvedCrabCodes?.length ?? 0) > 0
  const returnText = returning ? 'Khi cua về tới trại, bạn xác nhận từng con. Con còn sống mới được bán lại.' : 'Bạn đã xác nhận xong từng con. Con còn sống đã được đưa về tồn để bán lại.'

  return (
    <>
      <OpHeading
        crumb={<OpBack href="/operator/deliveries"><ArrowLeft size={16} /> Giao hàng</OpBack>}
        eyebrow={`Đơn ${shortCode(s.orderNo)} · đợt ${s.trancheSeq}`}
        title={tranche?.recipientName ? `Giao cho ${tranche.recipientName}` : `Chuyến giao ${shortCode(s.shipmentNo)}`}
        action={
          <>
            <StatusBadge kind="shipment" value={shipmentBadge(takenBack ? 'UnpaidReturn' : s.status, s.arrivedAt, held)} />
            <OpBtn variant="ghost" sm className="os-noprint" onClick={() => window.print()}><Printer size={15} /> In phiếu</OpBtn>
          </>
        }
      />

      <div className="op-split os-sheet">
        <div>
          {s.reviews?.map(r => <ShipmentReviewPanel key={r.stage} s={s} review={r} buyer={false} />)}
          {held && <HandoverPanel s={s} />}
          {handedOver && (acc?.balanceDue ?? 0) > 0 && acc?.balancePaidAt === s.deliveredAt && <OpNote tone="ok"><strong>Đã nhận đủ tiền, giao cua cho khách. </strong>Khách trả lúc {formatDateTime(acc?.balancePaidAt)}.</OpNote>}
          {takenBack && <OpNote tone={returning ? 'danger' : 'ok'}>Khách không trả tiền khi nhận hàng nên mất cọc. {returnText}</OpNote>}
          {refused && !takenBack && !s.reviews?.some(r => r.status === 'Cancelled') && <OpNote tone={returning ? 'danger' : 'ok'}>{s.buyerForfeited ? 'Khách từ chối nhận nên mất cọc.' : 'Trại trễ hẹn nên khách đã huỷ đợt này và được hoàn đủ cọc.'} {returnText}</OpNote>}
          {acc?.status === 'Pending' && acc.autoConfirmAt && <OpNote tone="info">
            Người mua chưa xác nhận biên bản. Đến {formatDateTime(acc.autoConfirmAt)} mà người mua không xác nhận hoặc gửi số cân khác, hệ thống tự xác nhận theo biên bản này.
          </OpNote>}
          {acc?.autoConfirmed && <OpNote tone="info">Người mua không xác nhận đúng hạn nên hệ thống đã tự xác nhận theo biên bản của trại.</OpNote>}
          {debt && <OpNote tone="danger">
            Người mua quá hạn trả phần còn lại, đơn đã mất cọc. Cua đã giao vẫn tính là hàng đã giao. Khoản <Money value={debt} /> là nợ của người mua, chưa vào doanh thu Lô cho tới khi thu được.{' '}
            {acc?.debtOffset ? 'Lô đã công bố quyết toán, khoản nợ được trừ vào tiền chia của người mua.' : acc?.debtPayable === false ? 'Lô đã công bố quyết toán nên web không thu khoản này nữa.' : 'Họ trả được trên trang đơn của mình tới khi Lô công bố quyết toán.'}
          </OpNote>}
          {(s.unresolvedCrabCodes?.length ?? 0) > 0 && <ExcludedCrabsForm key={s.unresolvedCrabCodes!.join()} s={s} specOf={specOf} />}
          {s.status === 'Scheduled' && (delay || tranche?.proposedAt) && <OpNote tone="danger">
            {delay && <strong>{delay}. </strong>}Chờ người mua đồng ý giờ nhận mới trước khi xuất chuyến. <a href="/operator/deliveries">Mở lịch giao hàng</a>
          </OpNote>}
          {tooEarly && !tranche?.proposedAt && <OpNote tone="warn">
            <strong>Chưa tới giờ xuất hàng. </strong>Khách hẹn nhận lúc {formatDateTime(tranche?.promisedAt ?? `${tranche?.dueDate}T10:00:00+07:00`)}, xuất sớm nhất lúc {formatDateTime(tranche?.earliestDispatchAt)}. Muốn giao sớm hơn, mở đơn trong <a href="/operator/deliveries">lịch giao hàng</a> và gửi đề nghị đổi lịch cho khách.
          </OpNote>}
          {s.status === 'Scheduled' && !delay && !tranche?.proposedAt && !s.reviews?.some(r => r.stage === 'Dispatch' && r.status !== 'Agreed') && <DispatchForm key={s.shipmentNo} tooEarly={tooEarly} s={s} mark={orderedMark} ordered={tranche?.lines} allocated={allocated} nameOf={nameOf} />}
          {s.status === 'Dispatched' && !s.arrivedAt && !acc && !s.reviews?.some(r => r.stage === 'Receipt') && <ArrivePanel s={s} />}
          {s.status === 'Dispatched' && s.arrivedAt && !acc && !receiptReview && (
            <OpPanel accent className="os-noprint" title="Chờ khách nhập số cân">
              <p className="rd-muted">Cùng khách đếm và cân lại cua. Khách nhập số kg trên máy của họ, số đó hiện ngay tại đây để bạn bấm đồng ý.</p>
            </OpPanel>
          )}

          {s.dispatchedAt && <WeightReport shipmentNo={s.shipmentNo} canReweigh={s.status === "Dispatched" && !held} lossLimitPct={s.transportLossAlertPct} />}
          {/* Sau khi xuất, danh sách từng con nằm ở mục số cân của chuyến. */}
          {s.status === 'Scheduled' && <AllocatedCrabs crabs={crabsOf(allocations.data, s.orderNo, s.trancheSeq)} />}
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
            {acc && acc.goodsValue !== null && !refused && (
              <OpDl items={[
                { label: 'Tiền hàng', value: <Money value={acc.goodsValue} /> },
                ...(acc.deliveryFee ? [{ label: 'Phụ phí giao xa khi nghiệm thu', value: <Money value={acc.deliveryFee} /> }] : []),
                { label: 'Trừ cọc', value: <Money value={acc.depositApplied} /> },
                ...(acc.debtOffset ? [{ label: 'Trừ vào tiền chia của người mua', value: <Money value={acc.debtOffset} /> }] : []),
                { label: debt ? 'Người mua còn nợ' : acc.balancePaidAt && acc.balanceDue ? 'Khách đã trả thêm' : 'Khách còn phải trả', value: <span className="op-inline"><Money value={acc.balanceDue} />{s.balance && !debt && <StatusBadge kind="payment" value={s.balance.status} />}</span>, total: true },
              ]} />
            )}
          </OpPanel>
        </div>

        <OpAside>
          <OpFlow steps={steps} />
          {estimate > 0 && <OpDl items={[
            { label: 'Tiền hàng (ước tính)', value: <Money value={estimate} /> },
            ...(deposit ? [{ label: singleTranche ? 'Đã cọc' : 'Cọc cả đơn', value: <Money value={deposit} /> }] : []),
            ...(deposit && singleTranche ? [{ label: 'Còn lại dự kiến', value: <Money value={Math.max(0, estimate - deposit)} />, total: true }] : []),
          ]} />}
          {info.length > 0 && <dl className="os-shipment-contact">{info.map(({ label, value }) => (
            <div key={label}><dt>{label}</dt><dd>{value}</dd></div>
          ))}</dl>}
          {s.traceCode && (
            <div className="os-qr">
              <QRCodeSVG value={`${window.location.origin}/trace/${enc(s.traceCode)}`} size={168} level="M" marginSize={2} title={`Mã QR của đơn ${shortCode(s.orderNo)}`} />
              <small>Mã QR của đơn</small>
              <a className="op-link os-noprint" href={`/trace/${enc(s.traceCode)}`} target="_blank" rel="noreferrer">Mở trang truy xuất</a>
            </div>
          )}
          {code && <a className="op-link os-noprint" href={batchHref(code, 'deliveries')}><LotName code={code} /></a>}
        </OpAside>
      </div>
    </>
  )
}
