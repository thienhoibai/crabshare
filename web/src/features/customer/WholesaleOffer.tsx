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

const STEP = 15 * 60000
/** Mốc 15 phút gần nhất không sớm hơn giờ đã cho, viết theo giờ Việt Nam cho ô chọn giờ. */
const vietnamInput = (at: number) => new Date(Math.ceil(at / STEP) * STEP + 7 * 3600000).toISOString().slice(0, 16)
const holdText = (minutes: number) => minutes % 60 === 0 ? `${minutes / 60} giờ` : `${minutes} phút`

export function WholesaleOffer({ lot, sites }: { lot: WholesaleLot; sites: PartySiteResponse[] }) {
  const navigate = useNavigate()
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [receive, setReceive] = useState<string | null>(null)
  const lines = lot.items.map(item => ({ item, crabs: counts[item.specCode] ?? 0 })).filter(l => l.crabs > 0)
  const crabs = lines.reduce((n, l) => n + l.crabs, 0)
  const value = lines.reduce((n, l) => n + l.crabs * l.item.averageWeightG / 1000 * l.item.pricePerKg, 0)
  const short = lines.find(l => l.crabs > l.item.available)
  const problem = short ? `${short.item.specName} chỉ còn ${short.item.available} con.` : quantityProblem(crabs, lot.available, lot.minOrderCrabs)
  const address = useDeliveryAddress({ id: 'wholesale-' + lot.batchCode, batchCode: lot.batchCode, sites, enabled: crabs > 0 })
  const earliest = Date.parse(lot.earliestReceiveAt)
  const receiveAt = receive ?? vietnamInput(earliest + 2 * STEP)
  const late = !receiveAt || Date.parse(receiveAt + ':00+07:00') < earliest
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
      <label>Giờ nhận (giờ Việt Nam) <input className="op-input op-input--sm" type="datetime-local" value={receiveAt} min={vietnamInput(earliest)}
        onChange={e => setReceive(e.target.value)} /></label>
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
