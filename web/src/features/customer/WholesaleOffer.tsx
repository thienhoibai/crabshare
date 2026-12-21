/* Cua sỉ của một Lô: chọn số con từng loại theo giá đã chốt, chọn nơi và giờ nhận, rồi sang trang đơn để chuyển cọc.
   GET /api/wholesale, POST /api/wholesale/orders. */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import type { PartySiteResponse, PreorderResponse, WholesaleLot, WholesaleOrderRequest } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpNote, formatDateTime, formatVnd, useSend } from '../../shared/ui/console'
import { orderHref } from './customerData'
import { useDeliveryAddress } from './DeliveryAddress'
import { quantityProblem } from './wholesaleQuantity'
import './resale.css'

const VN_OFFSET = 7 * 3600000
const MINUTE_STEP = 10 * 60000
const MINUTES = [0, 10, 20, 30, 40, 50]
const HOURS = Array.from({ length: 24 }, (_, h) => h)
const pad = (n: number) => String(n).padStart(2, '0')

/** Ngày, giờ, phút theo giờ Việt Nam của mốc 10 phút gần nhất không sớm hơn `at`. */
interface ReceiveParts { date: string; hour: number; minute: number }
const vietnamParts = (at: number): ReceiveParts => {
  const d = new Date(Math.ceil(at / MINUTE_STEP) * MINUTE_STEP + VN_OFFSET)
  return { date: d.toISOString().slice(0, 10), hour: d.getUTCHours(), minute: d.getUTCMinutes() }
}
const vietnamMs = ({ date, hour, minute }: ReceiveParts) => Date.parse(`${date}T${pad(hour)}:${pad(minute)}:00+07:00`)
const holdText = (minutes: number) => minutes % 60 === 0 ? `${minutes / 60} giờ` : `${minutes} phút`

export function WholesaleOffer({ lot, sites }: { lot: WholesaleLot; sites: PartySiteResponse[] }) {
  const navigate = useNavigate()
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [receive, setReceive] = useState<ReceiveParts | null>(null)
  const lines = lot.items.map(item => ({ item, crabs: counts[item.specCode] ?? 0 })).filter(l => l.crabs > 0)
  const crabs = lines.reduce((n, l) => n + l.crabs, 0)
  const value = lines.reduce((n, l) => n + l.crabs * l.item.averageWeightG / 1000 * l.item.pricePerKg, 0)
  const short = lines.find(l => l.crabs > l.item.available)
  const problem = short ? `${short.item.specName} chỉ còn ${short.item.available} con.` : quantityProblem(crabs, lot.available, lot.minOrderCrabs)
  const address = useDeliveryAddress({ id: 'wholesale-' + lot.batchCode, batchCode: lot.batchCode, sites, enabled: crabs > 0 })
  const earliest = Date.parse(lot.earliestReceiveAt)
  const parts = receive ?? vietnamParts(earliest + 30 * 60000)
  const late = vietnamMs(parts) < earliest
  const minDate = vietnamParts(earliest).date
  const receiveAt = `${parts.date}T${pad(parts.hour)}:${pad(parts.minute)}:00+07:00`
  const order = useSend<PreorderResponse, WholesaleOrderRequest>('post', '/api/wholesale/orders', {
    success: 'Đã giữ cua cho bạn. Chuyển cọc để xác nhận đơn.',
    onSuccess: o => navigate(orderHref(o.orderNo, 'deposit')),
  })
  const takeAll = () => setCounts(Object.fromEntries(lot.items.map(i => [i.specCode, i.available])))

  return <section className="resale-pack" id={'wholesale-' + lot.batchCode}>
    <h3>{lot.title}</h3><small>Lô {lot.batchCode}</small>
    <p>Còn {lot.available} con · {lot.available >= 2 * lot.minOrderCrabs ? `Mỗi đơn từ ${lot.minOrderCrabs} con` : 'Cần mua hết trong một đơn'}</p>
    {lot.items.map(item => <div key={item.specCode} className="resale-row">
      <div><b>{item.specName}</b> {item.isGrade2 && <OpBadge tone="warn">Loại 2</OpBadge>}
        <p><small>Còn {item.available} con · khoảng {item.averageWeightG} g mỗi con</small></p></div>
      <div className="resale-price"><strong>{formatVnd(item.pricePerKg)}/kg</strong>
        <label className="resale-count">Số con <input className="op-input op-input--sm" type="number" inputMode="numeric" min={0} max={item.available} step={1}
          aria-label={`Số con ${item.specName}`} value={counts[item.specCode] || ''} placeholder="0"
          onChange={e => setCounts({ ...counts, [item.specCode]: Math.max(0, Math.floor(Number(e.target.value) || 0)) })} /></label></div>
    </div>)}
    <OpBtn sm variant="ghost" onClick={takeAll}>Mua hết {lot.available} con</OpBtn>
    {crabs > 0 && <div className="resale-address">
      {problem && <div role="alert"><OpNote tone="danger">{problem}</OpNote></div>}
      {address.element}
      <div className="resale-receive" role="group" aria-label="Giờ nhận (giờ Việt Nam)">
        <label>Ngày nhận <input className="op-input op-input--sm" type="date" value={parts.date} min={minDate}
          onChange={e => setReceive({ ...parts, date: e.target.value })} /></label>
        <label>Giờ <select className="op-input op-input--sm" aria-label="Giờ" value={parts.hour}
          onChange={e => setReceive({ ...parts, hour: Number(e.target.value) })}>
          {HOURS.map(h => <option key={h} value={h} disabled={vietnamMs({ ...parts, hour: h, minute: 50 }) < earliest}>{pad(h)}</option>)}
        </select></label>
        <label>Phút <select className="op-input op-input--sm" aria-label="Phút" value={parts.minute}
          onChange={e => setReceive({ ...parts, minute: Number(e.target.value) })}>
          {MINUTES.map(m => <option key={m} value={m} disabled={vietnamMs({ ...parts, minute: m }) < earliest}>{pad(m)}</option>)}
        </select></label>
      </div>
      {late && <p>Giờ nhận sớm nhất là {formatDateTime(lot.earliestReceiveAt)}.</p>}
      <p>Tạm tính {crabs} con · <b><Money value={Math.round(value)} /></b>. Tiền hàng tính theo số kg cân lại lúc nhận.</p>
      <p>Cua được giữ {holdText(lot.holdMinutes)} để bạn chuyển cọc {lot.depositRatePct}%. Quá hạn, đơn tự huỷ và cua được bán lại.</p>
      <OpBtn disabled={!!problem || late || !address.allowed || order.isPending} onClick={() => address.siteId && order.mutate({
        batchCode: lot.batchCode, deliverySiteId: address.siteId, receiveAt: receiveAt + ':00+07:00', acceptFreshnessRisk: address.risk,
        lines: lines.map(l => ({ specCode: l.item.specCode, crabs: l.crabs })),
      })}>Đặt mua · cọc <Money value={Math.round(value * lot.depositRatePct / 100)} /></OpBtn>
    </div>}
  </section>
}
