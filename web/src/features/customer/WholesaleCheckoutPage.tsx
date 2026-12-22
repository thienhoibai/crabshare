/* Chốt đơn mua sỉ của một Lô (/customer/direct-sales/wholesale/:batchCode?lines=…): xem lại số con, chọn nơi nhận, giờ nhận rồi đặt cọc.
   Số con do trang danh sách chọn và gửi qua đường dẫn. GET /api/wholesale, POST /api/wholesale/orders. */
import { useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import type { PartySiteResponse, PreorderResponse, WholesaleLot, WholesaleOrderRequest } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpEmpty, OpHeading, OpNote, OpPanel, QueryView, formatDateTime, formatVnd, useGet, useSend } from '../../shared/ui/console'
import { orderHref } from './customerData'
import { useDeliveryAddress } from './DeliveryAddress'
import { useSizeName } from '../../shared/api/useSizeName'
import { parseWholesaleLines, quantityProblem, wholesaleItemName, type WholesaleChoice } from './wholesaleQuantity'
import { firstReceiveSlot, holdText, hourAllowed, pad, receiveAllowed, receiveHours, receiveMinutes, vietnamIso, vietnamMs, type ReceiveParts, type ReceiveWindow } from './wholesaleTime'
import './resale.css'

function Checkout({ lot, wanted, sites }: { lot: WholesaleLot; wanted: WholesaleChoice[]; sites: PartySiteResponse[] }) {
  const navigate = useNavigate()
  const sizeName = useSizeName(lot.crabType)
  const nameOf = (item: WholesaleLot['items'][number]) => wholesaleItemName(item.specName, item.size, sizeName)
  const [receive, setReceive] = useState<ReceiveParts | null>(null)
  const known = wanted.flatMap(w => { const item = lot.items.find(i => i.specCode === w.specCode); return item ? [{ item, crabs: w.crabs }] : [] })
  const crabs = known.reduce((n, l) => n + l.crabs, 0)
  const value = known.reduce((n, l) => n + l.crabs * l.item.averageWeightG / 1000 * l.item.pricePerKg, 0)
  const short = known.find(l => l.crabs > l.item.available)
  const problem = !wanted.length ? 'Bạn chưa chọn số con.'
    : known.length < wanted.length ? 'Lô đã thay đổi, hãy chọn lại số con.'
    : short ? `${nameOf(short.item)} chỉ còn ${short.item.available} con.`
    : quantityProblem(crabs, lot.available, lot.minOrderCrabs)
  const address = useDeliveryAddress({ id: 'wholesale-' + lot.batchCode, batchCode: lot.batchCode, sites, enabled: !problem })
  const earliest = Date.parse(lot.earliestReceiveAt)
  const latest = lot.maxReceiveAt ? Date.parse(lot.maxReceiveAt) : null
  const slotWindow: ReceiveWindow = { openHour: lot.receiveOpenHour, closeHour: lot.receiveCloseHour, step: lot.receiveMinuteStep }
  const parts = receive ?? firstReceiveSlot(earliest, slotWindow)
  const late = !receiveAllowed(parts, earliest)
  const tooLate = latest !== null && Date.parse(vietnamIso(parts)) > latest
  const salesClosed = lot.salesCloseAt ? Date.now() >= Date.parse(lot.salesCloseAt) : false
  const minDate = firstReceiveSlot(earliest, slotWindow).date
  const maxDate = latest !== null ? new Date(latest + 7 * 3600000).toISOString().slice(0, 10) : undefined
  const changeHour = (hour: number) => setReceive({ ...parts, hour, minute: receiveMinutes(slotWindow, hour).find(m => receiveAllowed({ ...parts, hour, minute: m }, earliest)) ?? 0 })
  const order = useSend<PreorderResponse, WholesaleOrderRequest>('post', '/api/wholesale/orders', {
    success: 'Đã giữ cua cho bạn. Chuyển cọc để xác nhận đơn.',
    onSuccess: o => navigate(orderHref(o.orderNo, 'deposit')),
  })
  const deposit = Math.round(value * lot.depositRatePct / 100)

  return <>
    <OpPanel title="Đơn của bạn">
      <h3>{lot.title}</h3><small>Lô {lot.batchCode}</small>
      {known.map(l => <div key={l.item.specCode} className="resale-row">
        <div><b>{nameOf(l.item)}</b> {l.item.isGrade2 && <OpBadge tone="warn">Loại 2</OpBadge>}
          <p><small>{formatVnd(l.item.pricePerKg)}/kg · khoảng {l.item.averageWeightG} g mỗi con</small></p></div>
        <div className="resale-price"><strong>{l.crabs} con</strong></div>
      </div>)}
      <p>Tổng {crabs} con · tạm tính <b><Money value={Math.round(value)} /></b>. Tiền hàng tính theo số kg cân lại lúc nhận.</p>
      {problem && <div role="alert"><OpNote tone="danger">{problem}</OpNote></div>}
      <p><Link to="/customer/direct-sales">Chọn lại số con</Link></p>
    </OpPanel>
    {!problem && <>
      <OpPanel title="Nơi nhận và giờ nhận"><div className="resale-address">
        {address.element}
        <div className="resale-receive" role="group" aria-label="Giờ nhận (giờ Việt Nam)">
          <h4>Giờ nhận hàng (giờ Việt Nam)</h4>
          <div className="resale-receive__fields">
            <label>Ngày nhận <input className="op-input op-input--sm" type="date" value={parts.date} min={minDate} max={maxDate}
              onChange={e => e.target.value && setReceive(firstReceiveSlot(Math.max(earliest, vietnamMs({ date: e.target.value, hour: slotWindow.openHour, minute: 0 })), slotWindow))} /></label>
            <label>Giờ <select className="op-input op-input--sm" aria-label="Giờ" value={parts.hour}
              onChange={e => changeHour(Number(e.target.value))}>
              {receiveHours(slotWindow).map(h => <option key={h} value={h} disabled={!hourAllowed(parts.date, h, slotWindow, earliest)}>{pad(h)}</option>)}
            </select></label>
            <label>Phút <select className="op-input op-input--sm" aria-label="Phút" value={parts.minute}
              onChange={e => setReceive({ ...parts, minute: Number(e.target.value) })}>
              {receiveMinutes(slotWindow, parts.hour).map(m => <option key={m} value={m} disabled={!receiveAllowed({ ...parts, minute: m }, earliest)}>{pad(m)}</option>)}
            </select></label>
          </div>
          <p className="resale-receive__hint">
            Sớm nhất: <b>{formatDateTime(lot.earliestReceiveAt)}</b>
            {lot.maxReceiveAt && <> · Muộn nhất (48 giờ): <b>{formatDateTime(lot.maxReceiveAt)}</b></>}
            {lot.salesCloseAt && <> · Hạn đóng bán lô: <b>{formatDateTime(lot.salesCloseAt)}</b></>}.
            Gồm {holdText(lot.holdMinutes)} giữ cọc và 3 giờ để trại chuẩn bị. Nhận hàng từ {pad(slotWindow.openHour)}:00 đến {pad(slotWindow.closeHour)}:00, mỗi {slotWindow.step} phút một mốc.
          </p>
          {late && <OpNote tone="danger">Giờ nhận sớm nhất là {formatDateTime(lot.earliestReceiveAt)}.</OpNote>}
          {tooLate && lot.maxReceiveAt && <OpNote tone="danger">Giờ nhận hàng sỉ muộn nhất là {formatDateTime(lot.maxReceiveAt)} (tối đa 48 giờ từ lúc đặt).</OpNote>}
          {salesClosed && <OpNote tone="danger">Lô đã hết thời hạn bán sỉ nên không thể đặt thêm.</OpNote>}
        </div>
      </div></OpPanel>
      <OpPanel title="Đặt cọc"><div className="resale-address">
        <p>Cọc {lot.depositRatePct}%: <b><Money value={deposit} /></b>. Cua được giữ {holdText(lot.holdMinutes)} để bạn chuyển cọc. Quá hạn, đơn tự huỷ và cua được bán lại.</p>
        <OpBtn disabled={late || tooLate || salesClosed || !address.allowed || order.isPending} onClick={() => address.siteId && order.mutate({
          batchCode: lot.batchCode, deliverySiteId: address.siteId, receiveAt: vietnamIso(parts), acceptFreshnessRisk: address.risk,
          lines: known.map(l => ({ specCode: l.item.specCode, crabs: l.crabs })),
        })}>Đặt mua · cọc <Money value={deposit} /></OpBtn>
      </div></OpPanel>
    </>}
  </>
}

export default function WholesaleCheckoutPage() {
  const { batchCode = '' } = useParams()
  const [search] = useSearchParams()
  const wanted = parseWholesaleLines(search.get('lines'))
  const lots = useGet<WholesaleLot[]>('/api/wholesale', undefined, { refetchInterval: 10000 })
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })
  return <><OpHeading title="Đặt mua cua sỉ" />
    <QueryView query={lots}>{rows => {
      const lot = rows.find(l => l.batchCode === batchCode)
      return !lot
        ? <OpEmpty title="Lô này không còn cua để mua sỉ"><Link to="/customer/direct-sales">Xem các Lô khác</Link></OpEmpty>
        : <QueryView query={sites}>{addresses => <Checkout key={lot.batchCode} lot={lot} wanted={wanted} sites={addresses.filter(s => s.status === 'Active')} />}</QueryView>
    }}</QueryView></>
}
