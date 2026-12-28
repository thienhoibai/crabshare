/* /customer/orders/:orderNo và /investor/offtake/orders/:orderNo — Chi tiết một đơn. Đầu trang là việc khách cần làm ngay (chuyển cọc, xác nhận nghiệm thu,
   trả phần còn lại) và bốn con số chính; phần còn lại nằm trong các tab: quy cách và đợt giao, chuyến giao, hoá đơn,
   khiếu nại. Cột phải: tiến trình, địa chỉ giao, QR truy xuất, huỷ đơn.
   GET /api/preorders/{orderNo}, GET /api/preorders/{orderNo}/deliveries, PUT …/tranches, POST …/cancel (BR-096, BR-097, BR-234).
   Thẻ chuyến giao và bảng hoá đơn ở OrderShipments.tsx; khiếu nại ở OrderClaims.tsx. */
import { useEffect, useState } from 'react'
import { Link, Navigate, useLocation, useParams } from 'react-router'
import { QRCodeSVG } from 'qrcode.react'
import { ArrowLeft } from '../../shared/ui/icons'
import type { CancelPreorderRequest, ExploreBatchResponse, PreorderResponse, ShortageResponseDto, SplitTranchesRequest } from '../../shared/api/api.gen'
import {
  Field, Input, Money, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpError, OpFacts, OpFlow, OpHeading, OpKv, OpLoading, OpNote, OpPanel, OpSkeleton, OpTable, OpTabs, PageTransition, StatusBadge, TextArea,
  formatDate, formatDateTime, formatVnd, useGet, useSend, type Fact, type FlowStep, type TabItem,
} from '../../shared/ui/console'
import { useSpecName } from '../../shared/api/useSizeName'
import { useAuthStore } from '../../shared/auth/authStore'
import { useCountdown } from '../../shared/ui/kit/kit'
import { CANCELLABLE, customerOrderStatus, depositHoldExpired, resaleHoldExpired, resalePaymentLabel, fmtKg, fmtKm, inInvestorPortal, lineQty, ordersHref, needsBuyer, ordersTitle, useOrderDeliveries } from './customerData'
import { OrderClaims } from './OrderClaims'
import { InvoiceTable, ShipmentCard } from './OrderShipments'
import { PayBox } from './PayBox'
import { HarvestNoticeNote } from '../../shared/harvest/HarvestNotice'
import { TrancheEditor, earliestDeliveryDate, splitProblem, toTrancheRequests, type SplitLine, type TrancheDraft } from './TrancheEditor'
import { LotName } from '../../shared/lots/lots'
import { shortCode } from '../../shared/lib/shortCode'

type Tab = 'order' | 'ship' | 'invoice' | 'after'

/** Đơn trả trước 100% (đợt giảm giá, mua lại cua mất cọc): đổi ý chỉ mất một phần, phần còn lại được hoàn. */
const prepaid = (o: PreorderResponse) => o.isPrepaidResale || o.depositRatePct >= 100

/** Hậu quả của việc huỷ đơn theo trạng thái, hiện trong hộp xác nhận. */
function cancelConsequence(o: PreorderResponse): { text: string; tone: 'info' | 'danger'; confirm: string } {
  if (o.status === 'PendingDeposit') return { tone: 'info', confirm: 'Huỷ đơn', text: 'Đơn chưa cọc nên huỷ không mất gì.' }
  if (o.status === 'Deposited') {
    return { tone: 'info', confirm: 'Huỷ đơn và nhận lại cọc', text: `Lô chưa mở nên bạn được hoàn đủ tiền cọc ${formatVnd(o.depositAmount)}.` }
  }
  const loss = o.cancellationDepositLoss ?? o.depositAmount
  if (loss === 0) return { tone: 'info', confirm: 'Huỷ đơn', text: 'Đơn không còn tiền cọc để khấu trừ.' }
  if (prepaid(o)) {
    return { tone: 'danger', confirm: 'Huỷ đơn và nhận lại phần còn lại', text: `Trại đã giữ cua cho đơn này. Huỷ đơn thì bạn mất ${formatVnd(loss)}, phần tiền còn lại được hoàn.` }
  }
  if (loss !== o.depositAmount) return { tone: 'danger', confirm: 'Huỷ đơn và chịu mất cọc', text: `Huỷ đơn sẽ mất phần cọc còn lại ${formatVnd(loss)}.` }
  return { tone: 'danger', confirm: 'Huỷ đơn và chịu mất cọc', text: `${o.isWholesale ? 'Trại đã giữ cua cho đơn này' : 'Lô đã mở'}. Huỷ đơn là mất toàn bộ tiền cọc ${formatVnd(o.depositAmount)}.` }
}

/** Vì sao đơn mất cọc. Đã nhận hàng mà chưa trả đủ thì nói số còn nợ, không nói "mất cọc 0 đ"; trả nợ xong thì nói đã trả đủ. */
function forfeitText(o: PreorderResponse, unpaid: number, debtPaid: boolean, offset: number) {
  const lost = o.cancellationDepositLoss ? ` ${formatVnd(o.cancellationDepositLoss)}` : ''
  if (unpaid > 0) return `Đã quá hạn trả. Bạn còn nợ ${formatVnd(unpaid)}.${lost ? ` Bạn cũng mất phần cọc còn lại${lost}.` : ''}`
  if (debtPaid && offset > 0) return `Bạn quá hạn trả tiền cua nên ${formatVnd(offset)} còn nợ đã được trừ vào tiền chia của bạn ở Lô này.${lost ? ` Phần cọc còn lại${lost} không được hoàn.` : ''}`
  if (debtPaid) return `Bạn đã trả đủ tiền của phần cua đã nhận. Đơn vẫn đóng vì trả quá hạn.${lost ? ` Phần cọc còn lại${lost} không được hoàn.` : ''}`
  if (prepaid(o)) return `Đơn đã huỷ. Bạn mất${lost || ' một phần tiền đã trả'}, phần còn lại được hoàn.${o.cancelReason ? ` ${o.cancelReason}` : ''}`
  return `Đơn đã mất cọc${lost}.${o.cancelReason ? ` ${o.cancelReason}` : ''}`
}

/** Tiến trình của đơn. */
function progress(o: PreorderResponse): FlowStep[] {
  const stopped = ['Cancelled', 'Forfeited', 'Refunded', 'CancelRequested'].includes(o.status)
  const delivered = o.status === 'Delivered' || o.status === 'Completed'
  return [
    { title: o.isWholesale ? 'Đặt mua sỉ' : 'Đặt bao tiêu', state: 'done' },
    { title: 'Đặt cọc', state: o.depositedAt ? 'done' : o.status === 'PendingDeposit' ? 'now' : stopped ? 'bad' : 'todo' },
    { title: o.isWholesale ? 'Xác nhận đơn' : 'Lô mở, xác nhận đơn', state: o.confirmedAt ? 'done' : o.status === 'Deposited' ? 'now' : 'todo' },
    { title: 'Giao và nghiệm thu', state: delivered ? 'done' : o.status === 'Confirmed' || o.status === 'Delivering' ? 'now' : 'todo' },
    { title: 'Hoàn tất', state: o.status === 'Completed' ? 'done' : o.status === 'Delivered' ? 'now' : 'todo' },
  ]
}

const HASH_TAB: Record<string, Tab> = {
  '#tranches': 'order',
  '#invoices': 'invoice',
  '#claims': 'after',
  '#dot-giao': 'order',
  '#hoa-don': 'invoice',
  '#khieu-nai': 'after',
  '#danh-gia': 'after',
}

function ReplacementOptions({ tranche: t, orderNo }: { tranche: PreorderResponse['tranches'][number]; orderNo: string }) {
  const [open,setOpen] = useState(false)
  const options = useGet<{ batchCode: string; title: string; distanceKm: number; siteId: number }[]>(open ? `/api/preorders/${encodeURIComponent(orderNo)}/tranches/${t.trancheId}/replacements` : null)
  return <div><OpBtn sm variant="ghost" onClick={() => setOpen(!open)}>Tìm lô giao kịp</OpBtn>
    {open && (options.isPending ? <OpLoading label="Đang tìm lô…" /> : options.isError ? <OpError error={options.error} onRetry={() => void options.refetch()} /> : options.data?.length ?
      options.data.map(b => <div key={b.batchCode}><Link to={`/investor/offtake/${encodeURIComponent(b.batchCode)}`} state={{ replacement: { siteId: b.siteId, tranche: t } }}>{b.title} · {b.distanceKm} km</Link></div>) :
      <p>Chưa có lô còn đủ đúng quy cách và kịp lịch giao.</p>)}
  </div>
}

function ShortageAlertCard({ orderNo, shortage: s, onDone }: { orderNo: string; shortage: ShortageResponseDto; onDone: () => void }) {
  const { specName } = useSpecName()
  const respond = useSend<ShortageResponseDto, { action: 'AcceptPartial' | 'Cancel'; version: number; note?: string; idempotencyKey?: string }>(
    'post',
    `/api/preorders/${encodeURIComponent(orderNo)}/shortages/${s.shortageId}/respond`,
    {
      success: (res) => res.status === 'AcceptedPartial'
        ? `Đã xác nhận nhận ${res.allocatedCrabs} con đúng khoảng cân. Hoàn cọc phần thiếu: ${formatVnd(res.refundAmount)}.`
        : `Đã huỷ dòng bị thiếu. Hoàn cọc: ${formatVnd(res.refundAmount)}.`,
      onSuccess: onDone,
    },
  )
  const pending = s.status === 'Pending'
  return (
    <OpPanel accent={pending} title={pending ? `Thiếu cua đúng khoảng cân sau QC — Đợt ${s.trancheSeq} (${specName(s.specCode, s.specName)})` : `Kết quả xử lý thiếu cua đúng khoảng cân — Đợt ${s.trancheSeq}`}>
      <p>
        {pending
          ? <>Đặt <b>{s.orderedCrabs} con</b>, hiện chỉ có <b>{s.allocatedCrabs} con</b> đúng khoảng cân (thiếu <b>{s.missingCrabs} con</b>). Hạn phản hồi 24 giờ: <b>{formatDateTime(s.expiresAt)}</b>.</>
          : s.status === 'AutoCancelledZero'
            ? <>Không còn con đúng khoảng cân sau QC (0/{s.orderedCrabs} con). Hệ thống đã tự huỷ dòng và lập hoàn cọc <b>{formatVnd(s.refundAmount)}</b>.</>
            : s.status === 'AcceptedPartial'
              ? <>Bạn đã nhận <b>{s.allocatedCrabs}/{s.orderedCrabs} con</b> đúng khoảng cân. Tiền cọc hoàn: <b>{formatVnd(s.refundAmount)}</b>.</>
              : <>Dòng bị thiếu đã đóng ({s.status}). Tiền cọc hoàn: <b>{formatVnd(s.refundAmount)}</b>.</>}
      </p>
      {pending && (
        <div className="op-inline" style={{ marginTop: 8 }}>
          <OpBtn sm disabled={respond.isPending} onClick={() => respond.mutate({ action: 'AcceptPartial', version: s.version, idempotencyKey: `web-${s.shortageId}-v${s.version}-accept` })}>
            Nhận {s.allocatedCrabs} con (hoàn ~{formatVnd(s.estimatedRefundAccept)})
          </OpBtn>
          <OpBtn sm variant="ghost" disabled={respond.isPending} onClick={() => respond.mutate({ action: 'Cancel', version: s.version, idempotencyKey: `web-${s.shortageId}-v${s.version}-cancel` })}>
            Huỷ dòng (hoàn ~{formatVnd(s.estimatedRefundCancel)})
          </OpBtn>
        </div>
      )}
    </OpPanel>
  )
}

/** Trại trễ hẹn: khách huỷ đợt này và nhận lại đủ cọc, không phải đường "đổi ý mất cọc". */
function LateDelivery({ tranche: t }: { tranche: PreorderResponse['tranches'][number] }) {
  const [open, setOpen] = useState(false)
  const cancel = useSend<unknown, void>('post', `/api/delivery-tranches/${t.trancheId}/late-cancel`, { success: 'Đã huỷ đợt giao. Tiền cọc của đợt đang chờ hoàn.', quietError: true, onSuccess: () => setOpen(false) })
  if (!t.canCancelLate) return null
  return <OpNote tone="danger">
    <strong>Trại trễ hẹn đợt {t.seq}. </strong>Trại hẹn giao lúc {formatDateTime(t.promisedAt)} nhưng chưa tới. Bạn có thể chờ thêm, hoặc huỷ đợt này và nhận lại đủ cọc của đợt.
    <div className="op-inline" style={{ marginTop: 8 }}><OpBtn sm variant="danger" onClick={() => { cancel.reset(); setOpen(true) }}>Huỷ vì trại trễ, nhận lại cọc</OpBtn></div>
    {open && <OpConfirm title={`Huỷ đợt ${t.seq} vì trại trễ hẹn`} confirmLabel="Huỷ đợt, nhận lại cọc" variant="danger" pending={cancel.isPending} error={cancel.error} onConfirm={() => cancel.mutate()} onClose={() => setOpen(false)}>
      <OpNote tone="info">Đây là lỗi của trại nên bạn không mất cọc. Chỉ đợt {t.seq} bị huỷ, các đợt khác (nếu có) vẫn giao như đã hẹn. Sau khi huỷ thì không khôi phục lại được.</OpNote>
    </OpConfirm>}
  </OpNote>
}

/** Trại xin huỷ đợt và đang chờ Quản trị viên: khách chỉ cần đợi, không phải huỷ và mất cọc. */
function FarmCancelPending({ tranche: t }: { tranche: PreorderResponse['tranches'][number] }) {
  if (!t.farmCancelRequestedAt) return null
  return <OpNote tone="warn">
    <strong>Trại xin huỷ đợt {t.seq}. </strong>Quản trị viên đang xem lý do của trại. Nếu được duyệt, bạn nhận lại đủ cọc của đợt này; nếu không, trại giao như đã hẹn. Bạn chưa cần làm gì.
  </OpNote>
}

/** Các mốc giờ nhận hàng trong ngày, máy chủ kiểm lại khung giờ. */
const RECEIVE_TIMES = Array.from({ length: 27 }, (_, i) => `${String(7 + Math.floor(i / 2)).padStart(2, '0')}:${i % 2 ? '30' : '00'}`)

/** Giờ chốt lại sau thu hoạch: nhà đầu tư đồng ý hoặc chọn giờ khác. Không phải trại trễ hẹn nên không có nút huỷ nhận lại cọc. */
function HarvestTime({ tranche: t }: { tranche: PreorderResponse['tranches'][number] }) {
  const [open, setOpen] = useState(false)
  const [day, setDay] = useState('')
  const [time, setTime] = useState('')
  const reply = useSend<void, { accept: boolean; version: string; chosenAt?: string }>('post', `/api/delivery-tranches/${t.trancheId}/schedule/reply`,
    { success: 'Đã chốt giờ nhận và báo cho trại.', quietError: true, onSuccess: () => setOpen(false) })
  if (!t.proposedAt || !t.scheduleVersion || !t.scheduleReplyDueAt) return null
  const version = t.scheduleVersion
  const localDay = (at: number) => new Date(at + 7 * 3600_000).toISOString().slice(0, 10)
  const from = Date.parse(t.proposedAt)
  return <OpNote tone="warn">
    <strong>Trại đề nghị giao đợt {t.seq} lúc {formatDateTime(t.proposedAt)}. </strong>
    Giờ cũ được hẹn từ lúc góp vốn, khi chưa biết ngày thu hoạch. Nay cua đã thu hoạch xong nên cần chốt lại giờ. Bạn trả lời trước {formatDateTime(t.scheduleReplyDueAt)}; không trả lời thì trại giao theo giờ này.
    <div className="op-inline" style={{ marginTop: 8 }}>
      <OpBtn sm disabled={reply.isPending} onClick={() => reply.mutate({ accept: true, version })}>Đồng ý giờ này</OpBtn>
      <OpBtn sm variant="ghost" disabled={reply.isPending} onClick={() => { reply.reset(); setOpen(true) }}>Chọn giờ khác</OpBtn>
    </div>
    {open && <OpConfirm title={`Chọn giờ nhận đợt ${t.seq}`} confirmLabel="Chốt giờ này" pending={reply.isPending} error={reply.error} disabled={!day || !time}
      onConfirm={() => reply.mutate({ accept: false, version, chosenAt: `${day}T${time}:00+07:00` })} onClose={() => setOpen(false)}>
      <p>Bạn chọn được một lần, trong vòng 48 giờ kể từ {formatDateTime(t.proposedAt)}. Trại sẽ giao theo giờ bạn chọn.</p>
      <div className="op-form__row">
        <Field name="chosenAt" label="Ngày nhận" required><Input type="date" min={localDay(from)} max={localDay(from + 48 * 3600_000)} value={day} onChange={(e) => setDay(e.target.value)} /></Field>
        <Field label="Giờ nhận" required><select className="op-input" aria-label="Giờ nhận" value={time} onChange={(e) => setTime(e.target.value)}>
          <option value="">Chọn giờ</option>{RECEIVE_TIMES.map((x) => <option key={x} value={x}>{x}</option>)}
        </select></Field>
      </div>
      <p className="rd-muted">Nếu không muốn nhận cua nữa, bạn dùng nút Huỷ đơn. Khi đó bạn mất cọc.</p>
    </OpConfirm>}
  </OpNote>
}

function ScheduleDecision({ tranche: t, orderNo }: { tranche: PreorderResponse['tranches'][number]; orderNo: string }) {
  const reply = useSend<void, { accept: boolean; version: string }>('post', `/api/delivery-tranches/${t.trancheId}/schedule/reply`, { success: 'Đã ghi nhận lựa chọn lịch giao.' })
  if (!t.proposedAt || !t.scheduleVersion) return t.scheduleRefund != null ? <div>
    Cọc đã lập lệnh hoàn · {formatVnd(t.scheduleRefund)} {inInvestorPortal() && <ReplacementOptions tranche={t} orderNo={orderNo} />}
  </div> : null
  if (t.scheduleReplyDueAt) return <div>Trại đề nghị {formatDateTime(t.proposedAt)}, chờ bạn trả lời ở đầu trang</div>
  const late = Date.parse(t.proposedAt) > Date.parse(t.promisedAt!)
  return <div><p>Trại đề nghị {formatDateTime(t.proposedAt)} · {t.scheduleReason}</p>
    <OpBtn sm disabled={reply.isPending} onClick={() => reply.mutate({ accept: true, version: t.scheduleVersion! })}>Đồng ý lịch mới</OpBtn>
    <OpBtn sm variant="ghost" disabled={reply.isPending} onClick={() => reply.mutate({ accept: false, version: t.scheduleVersion! })}>{late ? 'Huỷ đợt này, nhận lại cọc' : 'Giữ lịch đã hẹn'}</OpBtn>
    {late && inInvestorPortal() && <ReplacementOptions tranche={t} orderNo={orderNo} />}
  </div>
}

export default function OrderDetailPage() {
  const { orderNo = '' } = useParams()
  const { hash } = useLocation()
  const path = `/api/preorders/${encodeURIComponent(orderNo)}`
  const spec = useSpecName()
  const order = useGet<PreorderResponse>(path, undefined, { refetchInterval: q => q.state.data?.status === 'PendingPayment' ? 5000 : q.state.data?.status === 'Confirmed' || q.state.data?.status === 'Delivering' ? 10000 : false })
  const cutoff = order.data?.cancellationClosesAt ? Date.parse(order.data.cancellationClosesAt) : null
  const { left } = useCountdown(cutoff)
  const cancellationClosed = cutoff !== null && left === 0
  const cutoffText = order.data?.cancellationClosesAt
    ? `${cancellationClosed ? 'Đã hết hạn huỷ' : 'Có thể huỷ trước'} ${formatDateTime(order.data.cancellationClosesAt)} · ${order.data.status === 'Deposited' ? '12 giờ trước khi Lô đóng gọi vốn, vì Lô cần đơn này để đủ tỷ lệ bao tiêu' : '12 giờ trước chuyến xuất sớm nhất'}.` : ''
  const investor = useAuthStore((s) => !!s.user?.roles.includes('Investor'))
  const deliveries = useOrderDeliveries(orderNo)
  const shortages = useGet<ShortageResponseDto[]>(`${path}/shortages`, undefined, { retry: false })
  const batch = useGet<ExploreBatchResponse>(order.data ? `/api/batches/${encodeURIComponent(order.data.batchCode)}` : null, undefined, { retry: false })

  const [picked, setPicked] = useState<Tab | null>(null)
  const [cancelling, setCancelling] = useState(false)
  const [reason, setReason] = useState('')
  const [split, setSplit] = useState<TrancheDraft[] | null>(null)

  const cancel = useSend<PreorderResponse, CancelPreorderRequest>('post', `${path}/cancel`, {
    success: (result) => result.status === 'Forfeited'
      ? prepaid(result) ? `Đã huỷ đơn. Bạn mất ${formatVnd(result.cancellationDepositLoss ?? 0)}, phần còn lại đang chờ hoàn.` : `Đã huỷ đơn. Tiền cọc đã mất: ${formatVnd(result.cancellationDepositLoss ?? result.depositAmount)}.`
      : result.status === 'Refunded' ? `Đã huỷ đơn. Tiền cọc ${formatVnd(result.depositAmount)} đang chờ hoàn lại cho bạn.`
        : 'Đã ghi nhận huỷ đơn.', quietError: true, onSuccess: () => setCancelling(false),
  })
  const saveSplit = useSend<PreorderResponse, SplitTranchesRequest>('put', `${path}/tranches`, {
    success: 'Đã lưu các đợt giao.', quietError: true, onSuccess: () => setSplit(null),
  })

  // Trang được mở kèm neo (#deposit, #shipment-…): cuộn tới mục đó sau khi dữ liệu đã hiện.
  const ready = order.isSuccess && !deliveries.isPending
  useEffect(() => {
    if (ready && hash) document.getElementById(decodeURIComponent(hash.slice(1)))?.scrollIntoView({ block: 'start' })
  }, [ready, hash])

  if (order.isPending) return <OpLoading />
  if (order.isError) return <OpError error={order.error} onRetry={() => void order.refetch()} />

  const o = order.data
  // Liên kết trong email trỏ về cổng khách hàng: đơn bao tiêu của nhà đầu tư thì mở ở cổng nhà đầu tư.
  if (investor && !o.isPrepaidResale && !o.isWholesale && !inInvestorPortal()) return <Navigate to={`/investor/offtake/orders/${encodeURIComponent(o.orderNo)}${hash}`} replace />
  const d = deliveries.data
  const shipments = d?.shipments ?? []
  const todo = shipments.filter(needsBuyer)
  const others = shipments.filter((s) => !todo.includes(s))
  const credit = d ? Math.max(0, (o.isPrepaidResale ? o.estimatedValue : d.depositAmount) - d.depositApplied - (d.refundPending ?? 0) - (d.refundPaid ?? 0) + (d.wrongDepositReceived ?? 0)) : 0
  const refundPending = d?.refundPending ?? 0
  const refundPaid = d?.refundPaid ?? 0
  const unpaid = shipments.reduce((sum, s) => sum + (s.acceptance?.status === 'Confirmed' && !s.acceptance.balancePaidAt ? s.acceptance.balanceDue ?? 0 : 0), 0)
  const debtOffset = shipments.reduce((sum, s) => sum + (s.acceptance?.debtOffset ?? 0), 0)
  const debtPaid = shipments.some(({ acceptance: a, deliveredAt }) => !!a?.balancePaidAt && a.balancePaidAt !== deliveredAt && !!a.balanceDueAt && Date.parse(a.balancePaidAt) > Date.parse(a.balanceDueAt))
  const specName = (code: string) => spec.specName(code, o.lines.find((l) => l.specCode === code)?.specName)
  const minDate = earliestDeliveryDate(order.data?.earliestDeliveryDate ?? batch.data?.expectedReceiptDate)
  const splitLines: SplitLine[] = o.lines.map((l) => ({ specCode: l.specCode, specName: specName(l.specCode), pricePerKg: l.pricePerKg, conversionWeightG: l.conversionWeightG, mode: l.mode, qty: (l.mode === 'ByKg' ? l.qtyKg : l.qtyCrabs) ?? 0 }))
  const canSplit = !o.isPrepaidResale && !o.isWholesale && !d?.batchHasNoStock && CANCELLABLE.includes(o.status) && !(o.deliveryFeeTotal != null && o.deliveryFeeTotal > 0) && o.tranches.every((t) => t.status === 'Planned' && !t.scheduleVersion)
  const consequence = cancelConsequence(o)
  const splitError = split ? splitProblem(splitLines, split, minDate) : null
  const traceUrl = d?.traceCode ? `${window.location.origin}/trace/${encodeURIComponent(d.traceCode)}` : null

  const tabs: TabItem<Tab>[] = [
    { key: 'order', label: 'Quy cách và đợt giao' },
    ...(others.length > 0 ? [{ key: 'ship' as const, label: 'Chuyến giao', count: others.length }] : []),
    ...(d && d.invoices.length > 0 ? [{ key: 'invoice' as const, label: 'Hoá đơn', count: d.invoices.length }] : []),
    ...(shipments.some((s) => s.status === 'Accepted') ? [{ key: 'after' as const, label: 'Khiếu nại' }] : []),
  ]
  const wanted = picked ?? HASH_TAB[hash] ?? (others.length > 0 ? 'ship' : 'order')
  const tab = tabs.some((t) => t.key === wanted) ? wanted : 'order'

  const facts: Fact[] = [
    { label: 'Số lượng', value: `${o.convertedCrabs} con` },
    { label: o.isPrepaidResale ? 'Tổng tiền' : 'Giá trị ước tính', value: formatVnd(o.estimatedValue) },
    ...(o.isPrepaidResale ? [{ label: 'Thanh toán', value: resalePaymentLabel(o) }] : [{ label: `Tiền cọc ${o.depositRatePct}%`, value: formatVnd(o.depositAmount) }]),
    ...(refundPending > 0 ? [{ label: 'Tiền chờ hoàn', value: formatVnd(refundPending) }] : []),
    ...(refundPaid > 0 ? [{ label: 'Tiền đã hoàn', value: formatVnd(refundPaid) }] : []),
    ...(o.status === 'PendingDeposit' ? [{ label: 'Giữ đơn tới', value: formatDateTime(o.holdExpiresAt), tone: 'warn' as const }]
      : !o.isPrepaidResale && d && ['Deposited', 'Confirmed', 'Delivering', 'Delivered', 'Completed'].includes(o.status) ? [{ label: 'Cọc còn để trừ tiền hàng', value: formatVnd(credit) }] : []),
  ]

  const openSplit = () => {
    saveSplit.reset()
    setSplit(o.tranches.map((t) => ({ dueDate: t.dueDate, receiveTime: t.promisedAt ? new Date(Date.parse(t.promisedAt) + 7 * 3600000).toISOString().slice(11,16) : undefined, qty: Object.fromEntries(t.lines.map((l) => [l.specCode, l.qtyKg ?? l.qtyCrabs])) })))
  }

  return (
    <>
      <OpHeading
        crumb={<OpBack href={inInvestorPortal() ? `/investor/portfolio/${encodeURIComponent(o.batchCode)}?tab=offtake` : ordersHref()}><ArrowLeft size={16} /> {inInvestorPortal() ? <LotName code={o.batchCode} title={batch.data?.title} /> : ordersTitle()}</OpBack>}
        eyebrow={<>{o.isPrepaidResale ? 'Mua trực tiếp' : o.isWholesale ? 'Mua sỉ' : 'Bao tiêu'} · <LotName code={o.batchCode} title={batch.data?.title} /></>}
        title={`Đơn ${shortCode(o.orderNo)}`}
        action={o.status === 'Refunded' && d?.refundPending ? <OpBadge tone="warn">Chờ hoàn tiền</OpBadge> :
          depositHoldExpired(o) ? <OpBadge>Hết hạn đặt cọc</OpBadge> : customerOrderStatus(o) ? <OpBadge tone={o.unpaidDebt ? 'danger' : undefined}>{customerOrderStatus(o)}</OpBadge> : <StatusBadge kind="order" value={o.status} />}
      />

      {o.status === 'Forfeited' ? <OpNote tone={unpaid === 0 && debtPaid ? 'info' : 'danger'}>{forfeitText(o, unpaid, debtPaid, debtOffset)}</OpNote>
        : o.status === 'CancelRequested' ? <OpNote tone="info">Đã xin huỷ. Tiền cọc được giữ tới khi Lô đóng gọi vốn.</OpNote>
          : o.cancelReason ? <OpNote>Lý do đóng đơn: {o.cancelReason}</OpNote> : null}
      {!!o.wrongDepositReceived && !(o.status === 'PendingDeposit' && o.deposit) && (
        <OpNote tone="info">
          Bạn đã chuyển {formatVnd(o.wrongDepositReceived)}, chưa đúng số tiền cọc {formatVnd(o.depositAmount)}. Khoản này không tính vào cọc
          và {d && refundPending === 0 && refundPaid > 0 ? 'đã được hoàn lại cho bạn' : 'đang chờ hoàn lại cho bạn'}.
        </OpNote>
      )}

      {!o.isPrepaidResale && !o.isWholesale && (o.status === 'Deposited' || o.status === 'Confirmed' || o.status === 'Delivering') && (
        <HarvestNoticeNote batchCode={o.batchCode} audience="customer" />
      )}
      {d?.batchHasNoStock && (o.status === 'Confirmed' || o.status === 'Delivering') && (
        <OpNote tone="info">Trại hết cua để giao. Trại xử lý xong các đợt thì phần cọc chưa dùng được hoàn lại.</OpNote>
      )}
      {o.tranches.map((t) => <LateDelivery key={t.trancheId} tranche={t} />)}
      {o.tranches.map((t) => <FarmCancelPending key={t.trancheId} tranche={t} />)}
      {o.tranches.map((t) => <HarvestTime key={t.trancheId} tranche={t} />)}
      {(shortages.data ?? []).map((s) => (
        <ShortageAlertCard key={s.shortageId} orderNo={o.orderNo} shortage={s} onDone={() => { void shortages.refetch(); void order.refetch(); void deliveries.refetch() }} />
      ))}
      {o.outsideRadius && (
        <OpNote tone="danger">
          <b>Đơn giao xa ({o.deliveryDistanceKm !== null ? fmtKm(o.deliveryDistanceKm) : ''}):</b>{' '}
          {o.deliveryTerms ? `${o.deliveryTerms} ` : ''}
          {o.deliveryFeeTotal ? `Tổng phụ phí giao xa đã chốt: ${formatVnd(o.deliveryFeeTotal)}.` : ''}
        </OpNote>
      )}

      <div className="op-split">
        <div>
          {o.isPrepaidResale && o.status === 'PendingPayment' && !resaleHoldExpired(o) &&
            <Link className="op-link" to={'/customer/direct-sales#order-' + encodeURIComponent(o.orderNo)}>Xem thanh toán đơn mua trực tiếp</Link>}
          {o.status === 'PendingDeposit' && o.deposit && !d?.batchHasNoStock && (
            <div id="deposit" style={{ scrollMarginTop: 90 }}>
              <OpPanel accent title="Chuyển cọc để giữ đơn">
                <PayBox start={{ ...o.deposit, accountNo: o.deposit.batchAccountNo, batchCode: o.batchCode }} />
              </OpPanel>
            </div>
          )}
          {deliveries.isPending ? <OpSkeleton variant="panel" rows={3} />
            : deliveries.isError ? <OpError error={deliveries.error} onRetry={() => void deliveries.refetch()} />
              : todo.map((s) => <ShipmentCard prepaid={o.isPrepaidResale} key={s.shipmentNo} s={s} promisedAt={o.tranches.find(t => t.seq === s.trancheSeq)?.promisedAt} farmLate={o.tranches.some(t => t.seq === s.trancheSeq && t.canCancelLate)} credit={credit} batchCode={o.batchCode} specName={specName} />)}

          <OpFacts items={facts} />

          {tabs.length > 1 && <OpTabs<Tab> items={tabs} value={tab} onChange={setPicked} label="Các mục của đơn" />}

          <PageTransition key={tab}>
            {tab === 'order' && (
              <>
                <OpPanel className="customer-order-detail-table" title="Quy cách đã đặt" subtitle={o.isPrepaidResale ? "Giá trọn gói, đã trả trước 100%." : "Giá trị là ước tính. Tiền hàng thật tính theo kg nghiệm thu của từng đợt."}>
                  <OpTable
                    rows={o.lines}
                    rowKey={(l) => l.lineId}
                    columns={[
                      { key: 'spec', header: 'Quy cách', cell: (l) => <><b>{specName(l.specCode)}</b><br /><small className="rd-muted">{formatVnd(l.pricePerKg)} / kg</small></> },
                      { key: 'qty', header: 'Đã đặt', num: true, cell: (l) => <><b>{lineQty(l)}</b>{l.mode === 'ByKg' && <><br /><small className="rd-muted">khoảng {l.convertedCrabs} con</small></>}</> },
                      { key: 'value', header: o.isPrepaidResale ? 'Thành tiền' : 'Ước tính', num: true, cell: (l) => <><Money value={l.estimatedValue} /><br /><small className="rd-muted">{fmtKg(l.estimatedKg)}</small></> },
                    ]}
                  />
                </OpPanel>
                <div id="tranches" style={{ scrollMarginTop: 90 }}>
                  <OpPanel className="customer-order-detail-table" title="Đợt giao" action={canSplit ? <OpBtn variant="ghost" sm onClick={openSplit}>Chia lại</OpBtn> : undefined}>
                    <OpTable
                      rows={o.tranches}
                      rowKey={(t) => t.trancheId}
                      empty="Đơn chưa có đợt giao"
                      columns={[
                        { key: 'seq', header: 'Đợt', cell: (t) => <><b>Đợt {t.seq}</b><br /><small className="rd-muted">{t.promisedAt ? formatDateTime(t.promisedAt) : formatDate(t.dueDate)}</small><ScheduleDecision tranche={t} orderNo={o.orderNo} /></> },
                        {
                          key: 'lines', header: 'Số lượng',
                          cell: (t) => t.lines.map((l) => <div key={l.specCode}>{specName(l.specCode)}: <b>{l.qtyKg !== null ? fmtKg(l.qtyKg) : `${l.qtyCrabs ?? 0} con`}</b></div>),
                        },
                        ...(o.deliveryFeeTotal ? [{ key: 'fee', header: 'Phụ phí giao xa', num: true, cell: (t: typeof o.tranches[number]) => <Money value={t.deliveryFee ?? 0} /> }] : []),
                        { key: 'status', header: 'Trạng thái', cell: (t) => <StatusBadge kind="deliveryTranche" value={t.status} /> },
                      ]}
                    />
                  </OpPanel>
                </div>
              </>
            )}

            {tab === 'ship' && others.map((s) => <ShipmentCard prepaid={o.isPrepaidResale} key={s.shipmentNo} s={s} promisedAt={o.tranches.find(t => t.seq === s.trancheSeq)?.promisedAt} farmLate={o.tranches.some(t => t.seq === s.trancheSeq && t.canCancelLate)} credit={credit} batchCode={o.batchCode} specName={specName} />)}

            {tab === 'invoice' && d && (
              <div id="invoices" style={{ scrollMarginTop: 90 }}>
                <OpPanel title="Hoá đơn"><InvoiceTable invoices={d.invoices} /></OpPanel>
              </div>
            )}

            {tab === 'after' && d && <OrderClaims order={o} deliveries={d} />}
          </PageTransition>
        </div>

        <OpAside>
          {!o.isPrepaidResale && <OpFlow steps={progress(o)} />}
          <OpKv items={[
            { label: 'Giao tới', value: o.deliveryAddress },
            { label: 'Người nhận', value: [o.recipientName, o.recipientPhone, o.backupRecipientPhone].filter(Boolean).join(' · ') || 'Chưa ghi nhận' },
            { label: 'Lộ trình khi đặt', value: o.deliveryBasis ? <details>
              <summary>{o.deliveryBasis.distanceKm.toLocaleString('vi-VN', { maximumFractionDigits: 1 })} km · Xem lộ trình</summary>
              <p>{o.deliveryBasis.originName} · {o.deliveryBasis.originAddress} → {o.deliveryBasis.destinationAddress}</p>
              {o.deliveryBasis.fees && Object.entries(o.deliveryBasis.fees).filter(([, fee]) => fee > 0).map(([seq, fee]) => <p key={seq}>Đợt {seq} · {formatVnd(fee)}</p>)}
            </details> : 'Đơn cũ chưa lưu lộ trình' },
            { label: 'Bán kính từ trại tới nơi nhận', value: o.deliveryDistanceKm !== null ? fmtKm(o.deliveryDistanceKm) : null },
            { label: 'Đặt lúc', value: formatDateTime(o.placedAt) },
            ...(o.deliveryFeeTotal ? [{ label: 'Tổng phụ phí giao xa', value: <Money value={o.deliveryFeeTotal} /> }] : []),
          ]} />
          {traceUrl && (
            <a className="op-tile" href={`/trace/${encodeURIComponent(d?.traceCode ?? '')}`}>
              <QRCodeSVG value={traceUrl} size={72} level="M" marginSize={1} title={`Mã QR truy xuất của đơn ${shortCode(o.orderNo)}`} />
              <span><b>QR truy xuất của đơn</b><small>Mở trang truy xuất</small></span>
            </a>
          )}
          <a className="op-link" href={`${inInvestorPortal() ? '/investor/portfolio' : '/batches'}/${encodeURIComponent(o.batchCode)}`}>Xem <LotName code={o.batchCode} /></a>
          {!o.isPrepaidResale && CANCELLABLE.includes(o.status) && (!d?.batchHasNoStock || o.status === 'PendingDeposit') && <>
            {cutoffText && <OpNote tone={cancellationClosed ? 'danger' : 'info'}>{cutoffText}</OpNote>}
            {!o.tranches.some((t) => t.canCancelLate || t.farmCancelRequestedAt) && <OpBtn variant="ghost" sm disabled={cancellationClosed} onClick={() => { setReason(''); cancel.reset(); setCancelling(true) }}>{consequence.tone === 'danger' ? 'Huỷ đơn, mất cọc' : 'Huỷ đơn'}</OpBtn>}
          </>}
        </OpAside>
      </div>

      {cancelling && (
        <OpConfirm title={`Huỷ đơn ${shortCode(o.orderNo)}`} confirmLabel={consequence.confirm} variant="danger" pending={cancel.isPending} error={cancel.error}
          disabled={cancellationClosed} onConfirm={() => { if (cutoff === null || Date.now() < cutoff) cancel.mutate({ reason: reason.trim() || null }) }} onClose={() => setCancelling(false)}>
          <OpNote tone={cancellationClosed ? 'danger' : consequence.tone}>{cancellationClosed ? cutoffText : consequence.text}</OpNote>
          <Field name="reason" label="Lý do huỷ (không bắt buộc)">
            <TextArea value={reason} maxLength={300} onChange={(e) => setReason(e.target.value)} />
          </Field>
        </OpConfirm>
      )}

      {split && (
        <OpConfirm wide title="Chia lại đợt giao" confirmLabel="Lưu các đợt giao" pending={saveSplit.isPending} error={saveSplit.error} disabled={!!splitError}
          onConfirm={() => saveSplit.mutate({ tranches: toTrancheRequests(splitLines, split) })} onClose={() => setSplit(null)}>
          <TrancheEditor lines={splitLines} value={split} onChange={setSplit} minDate={minDate} />
          {splitError && <p className="op-danger" style={{ fontSize: 14 }}>{splitError}</p>}
        </OpConfirm>
      )}
    </>
  )
}
