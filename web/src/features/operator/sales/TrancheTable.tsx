/* Bảng đợt giao của đơn đặt trước: số con đã phân bổ theo dòng, lập chuyến giao, huỷ đợt vì thiếu cua (BR-160, BR-164, BR-234).
   Dùng ở /operator/deliveries và ở mục "Đặt trước và giao hàng" của trang làm việc Lô. */
import { useState, useEffect } from 'react'
import { useNavigate } from 'react-router'
import { Ban, Truck } from '../../../shared/ui/icons'
import type { AllocationResponse, CreateShipmentRequest, OrderDeliveriesResponse, ShipmentResponse, TrancheStatusResponse } from '../../../shared/api/api.gen'
import { Checkbox, ErrorNote, Field, Input, Money, OpBadge, OpBtn, OpConfirm, OpKv, OpModal, OpMore, OpTable, StatusBadge, TextArea, formatDate, formatDateTime, useGet, useSend } from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { AllocatedCrabs, crabsOf } from './AllocatedCrabs'
import { batchHref, dispatchDelay, shipmentBadge, enc, fmtNum, toLocalInput } from './common'
import './sales.css'
import { LotName } from '../../../shared/lots/lots'
import { shortCode } from '../../../shared/lib/shortCode'

export type TrancheRow = TrancheStatusResponse & { batchCode: string; noStock?: boolean }

const isOpen = (t: TrancheStatusResponse) => t.status === 'Planned' || t.status === 'Allocated'

const noticeMs = 3 * 3600_000
const receiptTime = (t: TrancheStatusResponse) => Date.parse(t.promisedAt ?? t.dueDate + 'T10:00:00+07:00')

const vietnamDate = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' })

/** Giờ muộn hơn phải chờ người mua đồng ý. Đề nghị giao sớm thì không: họ im lặng là giữ giờ cũ. */
const waitsForBuyer = (t: TrancheStatusResponse) => !!t.proposedAt && Date.parse(t.proposedAt) > receiptTime(t)

function timing(t: TrancheStatusResponse, now: number) {
  if (!isOpen(t) || (t.shipmentStatus && t.shipmentStatus !== 'Scheduled')) return 'other'
  // Đơn bao tiêu hẹn giờ từ lúc góp vốn: phân hạng xong mà chưa chốt lại giờ thì chưa phải trễ hẹn.
  if (dispatchDelay(t, now) && !(t.needsScheduleConfirmation && !(t.lateFrom && Date.parse(t.lateFrom) <= now))) return 'late'
  if (t.needsScheduleConfirmation && !t.proposedAt) return 'confirm'
  if (waitsForBuyer(t)) return 'pending'
  const at = receiptTime(t)
  if (at > now && t.lines.length && t.lines.every(l => l.orderedCrabs > 0 && l.allocatedCrabs >= l.orderedCrabs)) return 'ready'
  if (Number.isFinite(at) && vietnamDate.format(at) === vietnamDate.format(now)) return 'today'
  return 'other'
}

const timingLabels = { late: 'Quá hẹn', confirm: 'Cần chốt giờ giao', today: 'Sắp giao hôm nay', ready: 'Đủ cua · Có thể đề nghị giao sớm', pending: 'Chờ người mua xác nhận lịch' }

/** Đợt còn chờ lập chuyến giao. */
export const needsShipment = (t: TrancheStatusResponse) => isOpen(t) && !t.shipmentNo

/** Chuyến đang chạy: đã lập, chưa nghiệm thu. */
export const inTransit = (t: TrancheStatusResponse) => t.shipmentStatus === 'Scheduled' || t.shipmentStatus === 'Dispatched'

export function TrancheTable({ rows, showBatch = false, empty = 'Chưa có đợt giao nào' }: { rows: TrancheRow[]; showBatch?: boolean; empty?: string }) {
  const { specName } = useSpecName()
  const [now, setNow] = useState(Date.now)
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000)
    return () => window.clearInterval(timer)
  }, [])
  const [detailId, setDetailId] = useState<number | null>(null)
  const [filter, setFilter] = useState('all')
  const detail = rows.find(t => t.trancheId === detailId)
  const [ship, setShip] = useState<TrancheRow | null>(null)
  const [cancel, setCancel] = useState<TrancheRow | null>(null)

  return (
    <>
      <label className="os-timing-filter">Tình trạng lịch giao
        <select value={filter} onChange={e => setFilter(e.target.value)}>
          <option value="all">Mọi tình trạng</option>
          {Object.entries(timingLabels).map(([value, label]) => <option key={value} value={value}>{label}</option>)}
        </select>
      </label>
      <OpTable
        rows={rows.filter(t => filter === 'all' || (filter === 'pending' ? isOpen(t) && !!t.proposedAt : timing(t, now) === filter))}
        rowKey={(t) => t.trancheId}
        onRowClick={t => setDetailId(t.trancheId)}
        empty={filter === 'all' ? empty : 'Không có đợt giao phù hợp với bộ lọc.'}
        columns={[
          {
            key: 'order', header: 'Đợt giao', cell: (t) => (
              <>
                <b className="os-appointment">Hẹn giao đến người mua: <time>{t.promisedAt ? formatDateTime(t.promisedAt) : formatDate(t.dueDate)}</time></b>
                {timing(t, now) === 'late' && <><span className="os-timing os-timing--late">{dispatchDelay(t, now)}</span><small className="os-sub">{t.lateFrom && Date.parse(t.lateFrom) <= now ? 'Khách đã có quyền huỷ và nhận lại đủ cọc.' : t.lateFrom ? `Sau ${formatDateTime(t.lateFrom)} khách được huỷ và nhận lại đủ cọc.` : 'Cần chốt lại giờ giao.'}</small></>}
                {timing(t, now) === 'confirm' && <><button className="os-timing os-timing--today" onClick={() => setDetailId(t.trancheId)}>{timingLabels.confirm}</button>{t.lateFrom && <small className="os-sub">Chốt trước {formatDateTime(t.lateFrom)}.</small>}</>}
                {t.cancelRequestedAt && <small className="os-sub"><OpBadge tone="warn">Chờ Quản trị viên duyệt huỷ</OpBadge></small>}
                {timing(t, now) === 'ready' && <button className="os-timing os-timing--ready" onClick={() => setDetailId(t.trancheId)}>{timingLabels.ready}</button>}
                {timing(t, now) === 'today' && <span className="os-timing os-timing--today">{timingLabels.today}</span>}
                {t.proposedAt ? <small className="os-sub">{t.scheduleReplyDueAt ? `Chờ nhà đầu tư trả lời trước ${formatDateTime(t.scheduleReplyDueAt)}. Im lặng thì theo giờ bạn đề nghị.` : 'Chờ người mua xác nhận lịch'}</small> : isOpen(t) && t.promisedAt && Date.parse(t.promisedAt) >= now && Date.parse(t.promisedAt) - now <= 48 * 3600000 && <small className="os-sub">Kiểm tra khả năng giao đúng hẹn</small>}
                <span className="os-sub">Đặt lúc {formatDateTime(t.placedAt)}</span>
                <span className="os-sub os-order-ref"><button type="button" className="os-order-link" aria-label={`Xem đơn ${shortCode(t.orderNo)}, đợt ${t.seq}`}
                  onClick={e => { e.stopPropagation(); setDetailId(t.trancheId) }}>Đơn {shortCode(t.orderNo)}</button><br />Đợt {t.seq}{showBatch && <> · <a href={batchHref(t.batchCode, 'deliveries')} onClick={e => e.stopPropagation()}><LotName code={t.batchCode} /></a></>}</span>
              </>
            ),
          },
          { key: 'to', header: 'Người nhận', cell: (t) => <>{t.recipientName}<span className="os-sub os-phone">{t.recipientPhone}</span></> },
          {
            key: 'lines', header: 'Đã phân bổ / đặt', cell: (t) => (
              <div className="os-lines">
                {t.lines.map((l) => (
                  <span key={l.lineId}>
                    {specName(l.specCode)}: <b className={l.allocatedCrabs < l.orderedCrabs ? 'op-warn' : 'op-ok'}>{l.allocatedCrabs}</b> / {l.orderedCrabs} con
                    {l.substitutedCrabs > 0 && <span className="op-muted"> · {l.substitutedCrabs} thay hạng</span>}
                  </span>
                ))}
              </div>
            ),
          },
          { key: 'status', header: 'Trạng thái', cell: (t) => (t.shipmentStatus ? <StatusBadge kind="shipment" value={shipmentBadge(t.shipmentStatus, t.shipmentArrivedAt)} /> : <StatusBadge kind="deliveryTranche" value={t.status} />) },
          {
            key: 'act', header: '', cell: (t) => (
              <div className="os-cellbtns" onClick={e => e.stopPropagation()}>
                {t.shipmentNo && <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/operator/deliveries/${enc(t.shipmentNo)}`}><Truck size={15} /> {t.shipmentStatus === 'Scheduled' ? 'Cân xuất giao' : 'Mở chuyến'}</a>}
                {(['late', 'confirm'].includes(timing(t, now)) || (needsShipment(t) && receiptTime(t) < now + noticeMs)) && <OpBtn sm variant="ink" onClick={() => setDetailId(t.trancheId)}>{t.proposedAt ? 'Xem đề nghị đổi lịch' : timing(t, now) === 'confirm' ? 'Chốt giờ giao' : 'Đề nghị đổi lịch giao'}</OpBtn>}
                {receiptTime(t) >= now + noticeMs && !waitsForBuyer(t) && !t.noStock && needsShipment(t) && <OpBtn sm variant="ink" onClick={() => setShip(t)}><Truck size={15} /> Lập chuyến</OpBtn>}
                {isOpen(t) && !t.cancelRequestedAt && <OpBtn sm variant="ghost" onClick={() => setCancel(t)} aria-label="Huỷ đợt giao" title="Huỷ đợt giao"><Ban size={15} />{t.noStock && ' Huỷ vì thiếu cua'}</OpBtn>}
              </div>
            ),
          },
        ]}
      />
      {detail && <TrancheDetail tranche={detail} onClose={() => setDetailId(null)} />}
      {ship && <CreateShipmentDialog tranche={ship} onClose={() => setShip(null)} />}
      {cancel && <CancelTrancheDialog tranche={cancel} onClose={() => setCancel(null)} />}
    </>
  )
}

/** Các giờ nhận đơn sỉ được chọn, ví dụ 07:00, 07:30 … 20:00 (mốc cuối chỉ nhận đúng giờ tròn). */
function receiveSlots(open: number, close: number, step: number) {
  const slots: string[] = []
  for (let m = open * 60; m <= close * 60; m += 1) if ((m % 60) % step === 0) slots.push(`${String(Math.floor(m / 60)).padStart(2, '0')}:${String(m % 60).padStart(2, '0')}`)
  return slots
}

function TrancheDetail({ tranche: t, onClose }: { tranche: TrancheRow; onClose: () => void }) {
  const { specName } = useSpecName()
  const allocations = useGet<AllocationResponse[]>(`/api/batches/${enc(t.batchCode)}/allocations`)
  const [when,setWhen] = useState('')
  const [reason,setReason] = useState('')
  const [editing,setEditing] = useState(false)
  // Đơn sỉ chỉ nhận hàng trong khung giờ cấu hình nên chọn ngày và giờ riêng, không hiện giờ ngoài khung.
  const slots = t.receiveOpenHour != null && t.receiveCloseHour != null ? receiveSlots(t.receiveOpenHour, t.receiveCloseHour, t.receiveMinuteStep ?? 30) : null
  const [day, slot = ''] = when.split('T')
  const soonest = Date.now() + noticeMs
  const at = Date.parse(when + ':00+07:00')
  // Chốt lại giờ sau phân hạng: nhà đầu tư có 24 giờ trả lời nên giờ mới phải cách lúc này ít nhất 27 giờ.
  const replyMs = 24 * 3600_000
  const tooSoonToReply = !!t.needsScheduleConfirmation && !(t.lateFrom && Date.parse(t.lateFrom) <= Date.now()) && at > receiptTime(t) && at < soonest + replyMs
  const invalid = !day || !slot || at < soonest || tooSoonToReply
  const change = useSend<void,{ proposedAt: string; reason: string }>('post', `/api/delivery-tranches/${t.trancheId}/schedule`, { success: 'Đã gửi đề nghị tới người mua.', onSuccess: onClose })
  const keep = useSend<void, void>('post', `/api/delivery-tranches/${t.trancheId}/schedule/confirm`, { success: 'Đã chốt giờ giao và báo người mua.', quietError: true, onSuccess: onClose })
  return (
    <OpModal title={`Đơn ${shortCode(t.orderNo)}`} sub={<><LotName code={t.batchCode} /> · Đợt {t.seq} · Hạn giao {formatDate(t.dueDate)}</>} onClose={onClose} wide>
      {t.needsScheduleConfirmation && !t.proposedAt && <section className="os-proposal">
        <div className="os-proposal__head"><strong>Chốt giờ giao đơn bao tiêu</strong><OpBadge tone="warn">Chưa chốt</OpBadge></div>
        <p>Khách hẹn nhận lúc {formatDateTime(t.promisedAt ?? undefined)} từ khi góp vốn, lúc đó chưa biết ngày thu hoạch. Nay Lô đã phân hạng xong, bạn báo lại là có giao đúng giờ này không{t.lateFrom ? `, trước ${formatDateTime(t.lateFrom)}` : ''}. Quá hạn mà chưa báo thì tính là trại trễ hẹn.</p>
        <ErrorNote error={keep.error} />
        {receiptTime(t) >= soonest
          ? <OpBtn sm disabled={keep.isPending} onClick={() => keep.mutate()}>Giữ giờ đã hẹn</OpBtn>
          : <p className="rd-muted">Giờ này đã qua hoặc còn dưới 3 giờ. Đề nghị giờ mới ở bên dưới.</p>}
      </section>}
      {isOpen(t) && t.proposedAt && <section className="os-proposal">
        <div className="os-proposal__head"><strong>Đề nghị đổi lịch giao</strong><OpBadge tone="warn">Chờ người mua trả lời</OpBadge></div>
        <OpKv items={[
          { label: 'Giờ đang hẹn', value: formatDateTime(t.promisedAt ?? undefined) },
          { label: 'Giờ đề nghị', value: formatDateTime(t.proposedAt) },
          { label: 'Lý do đã gửi', value: t.scheduleReason ?? '—' },
        ]} />
        {t.scheduleReplyDueAt && <p>Nhà đầu tư trả lời trước {formatDateTime(t.scheduleReplyDueAt)}: đồng ý, hoặc chọn giờ khác trong 48 giờ sau giờ bạn đề nghị. Không trả lời thì tính theo giờ của bạn.</p>}
        {!editing && !t.scheduleReplyDueAt && <OpBtn sm variant="ghost" onClick={() => setEditing(true)}>Đổi đề nghị khác</OpBtn>}
      </section>}
      {isOpen(t) && (!t.proposedAt || editing) && <details className="os-proposal" open={editing || receiptTime(t) < soonest || timing(t, Date.now()) === 'ready'}>
        <summary>Đề nghị đổi lịch giao</summary>
        {slots ? <div className="op-form__row">
          <Field name="proposedAt" label="Ngày nhận mới"><Input type="date" min={vietnamDate.format(soonest)} value={day} onChange={e => setWhen(`${e.target.value}T${slot}`)} /></Field>
          <Field label="Giờ nhận mới" hint={`Từ ${slots[0]} đến ${slots[slots.length - 1]}, báo trước ít nhất 3 giờ`}>
            <select className="op-input" value={slot} onChange={e => setWhen(`${day}T${e.target.value}`)}>
              <option value="">Chọn giờ</option>
              {slots.map(x => <option key={x} value={x} disabled={!!day && Date.parse(`${day}T${x}:00+07:00`) < soonest}>{x}</option>)}
            </select>
          </Field>
        </div> : <Field name="proposedAt" label="Giờ nhận mới (giờ Việt Nam, báo trước ít nhất 3 giờ)"><Input type="datetime-local" value={when} onChange={e => setWhen(e.target.value)} /></Field>}
        {t.needsScheduleConfirmation && <p className="rd-muted">Nhà đầu tư có 24 giờ để trả lời, nên chọn giờ từ {formatDateTime(new Date(soonest + replyMs).toISOString())} trở đi. Họ đồng ý hoặc chọn giờ khác, không được huỷ để lấy lại cọc.</p>}
        <Field name="reason" label="Lý do"><TextArea value={reason} maxLength={300} onChange={e => setReason(e.target.value)} /></Field>
        <OpBtn sm disabled={invalid || reason.trim().length < 3 || change.isPending} onClick={() => change.mutate({ proposedAt: when + ':00+07:00', reason: reason.trim() })}>Gửi cho người mua</OpBtn>
      </details>}
      <div className="os-order-facts"><OpKv items={[
        { label: 'Đặt lúc', value: formatDateTime(t.placedAt) },
        { label: 'Trạng thái đơn', value: <StatusBadge kind="order" value={t.orderStatus} /> },
        { label: 'Người nhận', value: [t.recipientName, t.recipientPhone, t.backupRecipientPhone].filter(Boolean).join(' · ') },
        { label: 'Địa chỉ giao đã chốt', value: t.deliveryAddress },
        { label: 'Xuất từ khi đặt', value: t.deliveryBasis ? [t.deliveryBasis.originName, t.deliveryBasis.originAddress].join(' · ') : 'Đơn cũ chưa lưu điểm xuất' },
        { label: 'Bán kính từ trại tới nơi nhận', value: t.deliveryDistanceKm == null ? 'Chưa ghi nhận' : fmtNum(t.deliveryDistanceKm, 'km') },
        { label: 'Bán kính giao của Lô', value: t.currentDeliveryRadiusKm == null ? 'Chưa cấu hình' : fmtNum(t.currentDeliveryRadiusKm, 'km') },
        { label: 'Giá trị ước tính cả đơn', value: <Money value={t.orderEstimatedValue} /> },
        { label: 'Tiền cọc cả đơn', value: <Money value={t.orderDepositAmount} /> },
        ...(t.orderDeliveryFeeTotal ? [
          { label: 'Phụ phí giao xa đợt này', value: <Money value={t.deliveryFee ?? 0} /> },
          { label: 'Tổng phụ phí đã chốt cả đơn', value: <Money value={t.orderDeliveryFeeTotal} /> },
        ] : []),
        ...(t.deliveryTerms ? [{ label: t.orderDeliveryFeeTotal ? 'Điều kiện giao xa đã chốt' : 'Cam kết giao xa của khách', value: t.deliveryTerms }] : []),
      ]} /></div>
      <OpTable rows={t.lines} rowKey={l => l.lineId} columns={[
        { key: 'spec', header: 'Quy cách', cell: l => specName(l.specCode) },
        { key: 'quantity', header: 'Phân bổ / đặt', cell: l => `${l.allocatedCrabs} / ${l.orderedCrabs} con` },
        { key: 'price', header: 'Giá/kg', num: true, cell: l => <Money value={l.pricePerKg} /> },
      ]} />
      <AllocatedCrabs crabs={crabsOf(allocations.data, t.orderNo, t.seq)} />
    </OpModal>
  )
}

function CreateShipmentDialog({ tranche, onClose }: { tranche: TrancheRow; onClose: () => void }) {
  const navigate = useNavigate()
  const deadline = receiptTime(tranche)
  const earliest = tranche.earliestDispatchAt ? Date.parse(tranche.earliestDispatchAt) : 0
  // Điền sẵn 3 giờ trước giờ khách hẹn; hẹn đã gần thì một giờ nữa.
  const [scheduledAt, setScheduledAt] = useState(() => toLocalInput(new Date(Math.max(Date.now() + 3_600_000, deadline - noticeMs))))
  const [transport, setTransport] = useState('')
  const [substitute, setSubstitute] = useState(true)
  const create = useSend<ShipmentResponse, CreateShipmentRequest>('post', `/api/delivery-tranches/${tranche.trancheId}/shipments`, {
    success: (s) => `Đã lập chuyến giao ${shortCode(s.shipmentNo)}.`,
    quietError: true,
    onSuccess: (s) => navigate(`/operator/deliveries/${enc(s.shipmentNo)}`),
  })
  const when = scheduledAt ? new Date(scheduledAt) : null
  const tooEarly = !!when && when.getTime() < earliest
  const invalid = !when || tooEarly || !(when.getTime() > Date.now() && when.getTime() < deadline) || deadline < Date.now() + noticeMs

  return (
    <OpConfirm
      title="Lập chuyến giao"
      sub={`${tranche.recipientName} · Hẹn nhận ${formatDateTime(new Date(deadline).toISOString())}`}
      confirmLabel="Lập chuyến"
      pending={create.isPending}
      error={create.error}
      disabled={invalid}
      onConfirm={() => create.mutate({ scheduledAt: when!.toISOString(), transportCondition: transport.trim() || null, allowSubstitution: substitute })}
      onClose={onClose}
    >
      <Field name="scheduledAt" label="Dự kiến xuất hàng lúc" required error={tooEarly ? `Quá sớm so với giờ hẹn. Sớm nhất là ${formatDateTime(tranche.earliestDispatchAt)}.` : undefined}>
        <Input type="datetime-local" min={toLocalInput(new Date(Math.max(Date.now() + 60000, earliest)))} max={toLocalInput(new Date(deadline - 1))} value={scheduledAt} onChange={(e) => setScheduledAt(e.target.value)} required />
      </Field>
      <small>Giờ xuất phải trước giờ hẹn nhận. Lập chuyến trước giờ nhận ít nhất 3 giờ.{earliest > Date.now() && ` Xuất sớm nhất ${formatDateTime(tranche.earliestDispatchAt)}. Muốn giao sớm hơn, mở đơn và gửi đề nghị đổi lịch.`}</small>
      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form">
          <Field name="transportCondition" label="Điều kiện vận chuyển">
            <Input value={transport} onChange={(e) => setTransport(e.target.value)} maxLength={300} placeholder="Thùng xốp, đá khô, xe lạnh" />
          </Field>
          <Checkbox checked={substitute} onChange={setSubstitute}>Thiếu cua thì thay bằng cua cùng khoảng cân, hạng cao hơn</Checkbox>
        </div>
      </OpMore>
    </OpConfirm>
  )
}

function CancelTrancheDialog({ tranche, onClose }: { tranche: TrancheRow; onClose: () => void }) {
  const [reason, setReason] = useState('')
  const cancel = useSend<OrderDeliveriesResponse, { reason: string }>('post', `/api/delivery-tranches/${tranche.trancheId}/cancel`, {
    success: (r) => r.cancelRequested ? 'Đã gửi Quản trị viên duyệt. Đợt giao vẫn còn hiệu lực cho tới khi được duyệt.' : 'Đã huỷ đợt giao và lập lệnh hoàn cọc.',
    quietError: true,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title="Huỷ đợt giao"
      sub={`Đơn ${shortCode(tranche.orderNo)} · đợt ${tranche.seq}`}
      confirmLabel="Gửi yêu cầu huỷ"
      variant="danger"
      pending={cancel.isPending}
      error={cancel.error}
      disabled={reason.trim().length < 3}
      onConfirm={() => cancel.mutate({ reason: reason.trim() })}
      onClose={onClose}
    >
      <p>Chỉ huỷ khi trại không giao được. Khách đổi ý thì để khách tự huỷ trên trang đơn của họ.</p>
      <ul style={{ margin: 0, paddingLeft: 20, listStyle: 'disc' }}>
        <li><b>Thiếu từ 25% số cua của đợt:</b> đợt giao huỷ ngay.</li>
        <li><b>Thiếu ít hơn, còn đủ cua, hoặc Lô chưa phân hạng xong:</b> Quản trị viên xem lý do rồi mới quyết định. Trong lúc chờ, đợt giao vẫn còn hiệu lực. Thiếu ít thì bạn vẫn lập chuyến được, hệ thống sẽ hỏi khách có nhận phần đang có không.</li>
      </ul>
      <p>Đợt đã huỷ thì khách được hoàn lại cọc của đợt đó.</p>
      <Field name="reason" label="Lý do" required>
        <TextArea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} required />
      </Field>
    </OpConfirm>
  )
}
