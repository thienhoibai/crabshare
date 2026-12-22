/* Bảng đợt giao của đơn đặt trước: số con đã phân bổ theo dòng, lập chuyến giao, huỷ đợt vì thiếu cua (BR-160, BR-164, BR-234).
   Dùng ở /operator/deliveries và ở mục "Đặt trước và giao hàng" của trang làm việc Lô. */
import { useState, useEffect } from 'react'
import { useNavigate } from 'react-router'
import { Ban, Truck } from '../../../shared/ui/icons'
import type { CreateShipmentRequest, OrderDeliveriesResponse, ShipmentResponse, TrancheStatusResponse } from '../../../shared/api/api.gen'
import { Checkbox, Field, Input, Money, OpBtn, OpConfirm, OpKv, OpModal, OpMore, OpTable, StatusBadge, TextArea, formatDate, formatDateTime, useSend } from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import { batchHref, dispatchDelay, enc, fmtNum, toLocalInput } from './common'
import './sales.css'

export type TrancheRow = TrancheStatusResponse & { batchCode: string; noStock?: boolean }

const isOpen = (t: TrancheStatusResponse) => t.status === 'Planned' || t.status === 'Allocated'

const noticeMs = 3 * 3600_000
const receiptTime = (t: TrancheStatusResponse) => Date.parse(t.promisedAt ?? t.dueDate + 'T10:00:00+07:00')

const vietnamDate = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' })

function timing(t: TrancheStatusResponse, now: number) {
  if (!isOpen(t) || (t.shipmentStatus && t.shipmentStatus !== 'Scheduled')) return 'other'
  if (dispatchDelay(t, now)) return 'late'
  if (t.proposedAt) return 'pending'
  const at = receiptTime(t)
  if (at > now && t.lines.length && t.lines.every(l => l.orderedCrabs > 0 && l.allocatedCrabs >= l.orderedCrabs)) return 'ready'
  if (Number.isFinite(at) && vietnamDate.format(at) === vietnamDate.format(now)) return 'today'
  return 'other'
}

const timingLabels = { late: 'Quá hẹn', today: 'Sắp giao hôm nay', ready: 'Đủ cua · Có thể đề nghị giao sớm', pending: 'Chờ nhà hàng xác nhận lịch' }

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
                <b className="os-appointment">Hẹn giao đến nhà hàng: <time>{t.promisedAt ? formatDateTime(t.promisedAt) : formatDate(t.dueDate)}</time></b>
                {timing(t, now) === 'late' && <><span className="os-timing os-timing--late">{dispatchDelay(t, now)}</span><small className="os-sub">Cần chốt lại giờ giao.</small></>}
                {timing(t, now) === 'ready' && <button className="os-timing os-timing--ready" onClick={() => setDetailId(t.trancheId)}>{timingLabels.ready}</button>}
                {timing(t, now) === 'today' && <span className="os-timing os-timing--today">{timingLabels.today}</span>}
                {t.proposedAt ? <small className="os-sub">Chờ nhà hàng xác nhận lịch</small> : isOpen(t) && t.promisedAt && Date.parse(t.promisedAt) >= now && Date.parse(t.promisedAt) - now <= 48 * 3600000 && <small className="os-sub">Kiểm tra khả năng giao đúng hẹn</small>}
                <span className="os-sub">Đặt lúc {formatDateTime(t.placedAt)}</span>
                <span className="os-sub os-order-ref"><button type="button" className="os-order-link" aria-label={`Xem đơn ${t.orderNo}, đợt ${t.seq}`}
                  onClick={e => { e.stopPropagation(); setDetailId(t.trancheId) }}>{t.orderNo}</button><br />Đợt {t.seq}{showBatch && <> · <a href={batchHref(t.batchCode, 'deliveries')} onClick={e => e.stopPropagation()}>Lô {t.batchCode}</a></>}</span>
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
          { key: 'status', header: 'Trạng thái', cell: (t) => (t.shipmentStatus ? <StatusBadge kind="shipment" value={t.shipmentStatus} /> : <StatusBadge kind="deliveryTranche" value={t.status} />) },
          {
            key: 'act', header: '', cell: (t) => (
              <div className="os-cellbtns" onClick={e => e.stopPropagation()}>
                {t.shipmentNo && <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/operator/deliveries/${enc(t.shipmentNo)}`}><Truck size={15} /> {t.shipmentStatus === 'Scheduled' ? 'Cân xuất giao' : 'Mở chuyến'}</a>}
                {(timing(t, now) === 'late' || (needsShipment(t) && receiptTime(t) < now + noticeMs)) && <OpBtn sm variant="ink" onClick={() => setDetailId(t.trancheId)}>{t.proposedAt ? 'Xem đề nghị đổi lịch' : 'Đề nghị đổi lịch giao'}</OpBtn>}
                {receiptTime(t) >= now + noticeMs && !t.proposedAt && !t.noStock && needsShipment(t) && <OpBtn sm variant="ink" onClick={() => setShip(t)}><Truck size={15} /> Lập chuyến</OpBtn>}
                {isOpen(t) && <OpBtn sm variant="ghost" onClick={() => setCancel(t)} aria-label="Huỷ đợt giao" title="Huỷ đợt giao"><Ban size={15} />{t.noStock && ' Huỷ vì thiếu cua'}</OpBtn>}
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

function TrancheDetail({ tranche: t, onClose }: { tranche: TrancheRow; onClose: () => void }) {
  const { specName } = useSpecName()
  const [when,setWhen] = useState('')
  const [reason,setReason] = useState('')
  const change = useSend<void,{ proposedAt: string; reason: string }>('post', `/api/delivery-tranches/${t.trancheId}/schedule`, { success: 'Đã gửi đề nghị tới nhà hàng.', onSuccess: onClose })
  return (
    <OpModal title={`Đơn ${t.orderNo}`} sub={`Lô ${t.batchCode} · Đợt ${t.seq} · Hạn giao ${formatDate(t.dueDate)}`} onClose={onClose} wide>
      {isOpen(t) && <details className="os-schedule-card" open={(receiptTime(t) < Date.now() + noticeMs || timing(t, Date.now()) === 'ready') || !!t.proposedAt}><summary>{t.proposedAt ? 'Đã đề nghị ' + formatDateTime(t.proposedAt) : 'Đề nghị đổi lịch giao'}</summary>
        <Field label="Giờ nhận mới (giờ Việt Nam, báo trước ít nhất 3 giờ)"><Input type="datetime-local" value={when} onChange={e => setWhen(e.target.value)} /></Field>
        <Field label="Lý do"><TextArea value={reason} maxLength={300} onChange={e => setReason(e.target.value)} /></Field>
        <OpBtn sm disabled={!when || Date.parse(when + ':00+07:00') < Date.now() + noticeMs || reason.trim().length < 3 || change.isPending} onClick={() => change.mutate({ proposedAt: when + ':00+07:00', reason: reason.trim() })}>Gửi cho nhà hàng</OpBtn>
      </details>}
      <div className="os-order-facts"><OpKv items={[
        { label: 'Đặt lúc', value: formatDateTime(t.placedAt) },
        { label: 'Trạng thái đơn', value: <StatusBadge kind="order" value={t.orderStatus} /> },
        { label: 'Người nhận', value: [t.recipientName, t.recipientPhone, t.backupRecipientPhone].filter(Boolean).join(' · ') },
        { label: 'Địa chỉ giao đã chốt', value: t.deliveryAddress },
        { label: 'Xuất từ khi đặt', value: t.deliveryBasis ? [t.deliveryBasis.originName, t.deliveryBasis.originAddress].join(' · ') : 'Đơn cũ chưa lưu điểm xuất' },
        { label: 'Khoảng cách khi đặt (đường chim bay)', value: t.deliveryDistanceKm == null ? 'Chưa ghi nhận' : fmtNum(t.deliveryDistanceKm, 'km') },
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
    </OpModal>
  )
}

function CreateShipmentDialog({ tranche, onClose }: { tranche: TrancheRow; onClose: () => void }) {
  const navigate = useNavigate()
  const [scheduledAt, setScheduledAt] = useState(() => toLocalInput(new Date(Date.now() + 3_600_000)))
  const [transport, setTransport] = useState('')
  const [substitute, setSubstitute] = useState(true)
  const create = useSend<ShipmentResponse, CreateShipmentRequest>('post', `/api/delivery-tranches/${tranche.trancheId}/shipments`, {
    success: (s) => `Đã lập chuyến giao ${s.shipmentNo}.`,
    quietError: true,
    onSuccess: (s) => navigate(`/operator/deliveries/${enc(s.shipmentNo)}`),
  })
  const when = scheduledAt ? new Date(scheduledAt) : null

  const deadline = receiptTime(tranche)
  const invalid = !when || !(when.getTime() > Date.now() && when.getTime() < deadline) || deadline < Date.now() + noticeMs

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
      <Field label="Dự kiến xuất hàng lúc" required>
        <Input type="datetime-local" min={toLocalInput(new Date(Date.now() + 60000))} max={toLocalInput(new Date(deadline - 1))} value={scheduledAt} onChange={(e) => setScheduledAt(e.target.value)} required />
      </Field>
      <small>Giờ xuất phải trước giờ hẹn nhận. Lập chuyến trước giờ nhận ít nhất 3 giờ.</small>
      <OpMore label="Tuỳ chọn thêm">
        <div className="op-form">
          <Field label="Điều kiện vận chuyển">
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
    success: 'Đã huỷ đợt giao.',
    quietError: true,
    onSuccess: onClose,
  })
  return (
    <OpConfirm
      title="Huỷ đợt giao vì thiếu cua"
      sub={`Đơn ${tranche.orderNo} · đợt ${tranche.seq}`}
      confirmLabel="Huỷ đợt giao"
      variant="danger"
      pending={cancel.isPending}
      error={cancel.error}
      disabled={reason.trim().length < 3}
      onConfirm={() => cancel.mutate({ reason: reason.trim() })}
      onClose={onClose}
    >
      <p>Cua đã phân bổ quay về tồn. Đợt cuối thì hoàn cọc chưa dùng.</p>
      <Field label="Lý do" required>
        <TextArea value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} required />
      </Field>
    </OpConfirm>
  )
}
