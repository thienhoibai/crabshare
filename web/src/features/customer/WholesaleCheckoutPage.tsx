/* Chốt đơn mua sỉ của một Lô (/customer/direct-sales/wholesale/:batchCode?lines=…): xem lại số con, chọn nơi nhận, giờ nhận rồi đặt cọc.
   Số con do trang danh sách chọn và gửi qua đường dẫn. Đơn đủ lớn thì chia được 2 đợt giao, mỗi đợt một giờ nhận. GET /api/wholesale, POST /api/wholesale/orders. */
import { useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import type { PartySiteResponse, PreorderResponse, WholesaleLot, WholesaleOrderRequest } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpEmpty, OpHeading, OpNote, OpPanel, QueryView, formatDateTime, formatVnd, useGet, useSend } from '../../shared/ui/console'
import { BuyerApprovalNote, useBlockedBuyer } from './BuyerApproval'
import { orderHref } from './customerData'
import { useDeliveryAddress } from './DeliveryAddress'
import { useSizeName } from '../../shared/api/useSizeName'
import { halfSplit, parseWholesaleLines, quantityProblem, wholesaleItemName, type WholesaleChoice } from './wholesaleQuantity'
import { firstReceiveSlot, holdText, hourAllowed, pad, receiveAllowed, receiveHours, receiveMinutes, vietnamIso, vietnamMs, type ReceiveParts, type ReceiveWindow } from './wholesaleTime'
import './resale.css'

/** Ngày, giờ, phút nhận của một đợt giao, chỉ cho chọn mốc từ `earliest` trở đi. */
function ReceiveFields({ parts, earliest, latest, slotWindow, onChange }: {
  parts: ReceiveParts; earliest: number; latest: number | null; slotWindow: ReceiveWindow; onChange: (next: ReceiveParts) => void
}) {
  const changeHour = (hour: number) => onChange({ ...parts, hour, minute: receiveMinutes(slotWindow, hour).find(m => receiveAllowed({ ...parts, hour, minute: m }, earliest)) ?? 0 })
  return <div className="resale-receive__fields">
    <label>Ngày nhận <input className="op-input op-input--sm" type="date" value={parts.date} min={firstReceiveSlot(earliest, slotWindow).date}
      max={latest !== null ? new Date(latest + 7 * 3600000).toISOString().slice(0, 10) : undefined}
      onChange={e => e.target.value && onChange(firstReceiveSlot(Math.max(earliest, vietnamMs({ date: e.target.value, hour: slotWindow.openHour, minute: 0 })), slotWindow))} /></label>
    <label>Giờ <select className="op-input op-input--sm" aria-label="Giờ" value={parts.hour}
      onChange={e => changeHour(Number(e.target.value))}>
      {receiveHours(slotWindow).map(h => <option key={h} value={h} disabled={!hourAllowed(parts.date, h, slotWindow, earliest)}>{pad(h)}</option>)}
    </select></label>
    <label>Phút <select className="op-input op-input--sm" aria-label="Phút" value={parts.minute}
      onChange={e => onChange({ ...parts, minute: Number(e.target.value) })}>
      {receiveMinutes(slotWindow, parts.hour).map(m => <option key={m} value={m} disabled={!receiveAllowed({ ...parts, minute: m }, earliest)}>{pad(m)}</option>)}
    </select></label>
  </div>
}

function Checkout({ lot, wanted, sites, blocked }: { lot: WholesaleLot; wanted: WholesaleChoice[]; sites: PartySiteResponse[]; blocked: boolean }) {
  const navigate = useNavigate()
  const sizeName = useSizeName(lot.crabType)
  const nameOf = (item: WholesaleLot['items'][number]) => wholesaleItemName(item.specName, item.size, sizeName)
  const [receive, setReceive] = useState<ReceiveParts | null>(null)
  const [receive2, setReceive2] = useState<ReceiveParts | null>(null)
  /** Số con từng loại của đợt 1 khi chia 2 đợt; null là giao một đợt. */
  const [firstPart, setFirstPart] = useState<Record<string, number> | null>(null)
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
  const step = slotWindow.step * 60000
  const earliest2 = Math.max(earliest, vietnamMs(parts)) + step
  // Gợi ý đợt 2 cách đợt 1 đúng một ngày; quá hạn nhận thì lấy mốc gần nhất sau đợt 1.
  const nextDay = firstReceiveSlot(vietnamMs(parts) + 24 * 3600000, slotWindow)
  const parts2 = receive2 ?? (latest !== null && vietnamMs(nextDay) > latest ? firstReceiveSlot(earliest2, slotWindow) : nextDay)
  const tooLate = latest !== null && vietnamMs(firstPart ? parts2 : parts) > latest
  const canSplit = (lot.maxDeliveries ?? 1) >= 2 && crabs >= 2 * lot.minOrderCrabs
  const part1 = known.map(l => ({ item: l.item, crabs: Math.min(l.crabs, firstPart?.[l.item.specCode] ?? l.crabs), total: l.crabs }))
  const crabs1 = part1.reduce((n, l) => n + l.crabs, 0)
  const crabs2 = crabs - crabs1
  const smallPart = crabs1 < lot.minOrderCrabs ? 1 : crabs2 < lot.minOrderCrabs ? 2 : null
  const splitProblem = !firstPart ? null
    : smallPart ? `Đợt ${smallPart} có ${smallPart === 1 ? crabs1 : crabs2} con. Mỗi đợt cần ít nhất ${lot.minOrderCrabs} con.`
    : !receiveAllowed(parts2, earliest2) ? 'Đợt 2 phải nhận sau đợt 1.' : null
  const salesClosed = lot.salesCloseAt ? Date.now() >= Date.parse(lot.salesCloseAt) : false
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
        {(lot.maxDeliveries ?? 1) >= 2 && (canSplit
          ? <div className="wholesale-split" role="radiogroup" aria-label="Số đợt giao">
            <label><input type="radio" name="wholesale-deliveries" checked={!firstPart} onChange={() => setFirstPart(null)} /> Giao một đợt</label>
            <label><input type="radio" name="wholesale-deliveries" checked={!!firstPart}
              onChange={() => setFirstPart(halfSplit(known.map(l => ({ specCode: l.item.specCode, crabs: l.crabs }))))} /> Chia 2 đợt giao</label>
          </div>
          : <p><small>Đơn từ {2 * lot.minOrderCrabs} con mới chia được 2 đợt giao, mỗi đợt ít nhất {lot.minOrderCrabs} con.</small></p>)}
        {firstPart && <div className="wholesale-split__table" role="group" aria-label="Chia số con">
          <div className="is-head"><span>Loại cua</span><span>Đợt 1</span><span>Đợt 2</span></div>
          {part1.map(l => <div key={l.item.specCode}>
            <span>{nameOf(l.item)}</span>
            <input className="op-input op-input--sm" type="number" inputMode="numeric" min={0} max={l.total} step={1} aria-label={`Đợt 1 ${nameOf(l.item)}`}
              value={l.crabs || ''} placeholder="0"
              onChange={e => setFirstPart({ ...firstPart, [l.item.specCode]: Math.min(l.total, Math.max(0, Math.floor(Number(e.target.value) || 0))) })} />
            <span>{l.total - l.crabs} con</span>
          </div>)}
          <div className="is-total"><span>Tổng</span><span>{crabs1} con</span><span>{crabs2} con</span></div>
        </div>}
        <div className="resale-receive" role="group" aria-label={firstPart ? 'Giờ nhận đợt 1' : 'Giờ nhận (giờ Việt Nam)'}>
          <h4>{firstPart ? `Đợt 1 · ${crabs1} con` : 'Giờ nhận hàng (giờ Việt Nam)'}</h4>
          <ReceiveFields parts={parts} earliest={earliest} latest={latest} slotWindow={slotWindow} onChange={setReceive} />
        </div>
        {firstPart && <div className="resale-receive" role="group" aria-label="Giờ nhận đợt 2">
          <h4>Đợt 2 · {crabs2} con</h4>
          <ReceiveFields parts={parts2} earliest={earliest2} latest={latest} slotWindow={slotWindow} onChange={setReceive2} />
        </div>}
        <div className="wholesale-receive-note">
          <p className="resale-receive__hint">
            Sớm nhất: <b>{formatDateTime(lot.earliestReceiveAt)}</b>
            {lot.maxReceiveAt && <> · Muộn nhất (48 giờ): <b>{formatDateTime(lot.maxReceiveAt)}</b></>}
            {lot.salesCloseAt && <> · Hạn đóng bán lô: <b>{formatDateTime(lot.salesCloseAt)}</b></>}.
            Giờ sớm nhất gồm {holdText(lot.holdMinutes)} giữ cọc và 3 giờ để trại chuẩn bị. Nhận hàng từ {pad(slotWindow.openHour)}:00 đến {pad(slotWindow.closeHour)}:00, mỗi {slotWindow.step} phút một mốc.
          </p>
          {splitProblem && <div role="alert"><OpNote tone="danger">{splitProblem}</OpNote></div>}
          {late && <OpNote tone="danger">Giờ nhận sớm nhất là {formatDateTime(lot.earliestReceiveAt)}.</OpNote>}
          {tooLate && lot.maxReceiveAt && <OpNote tone="danger">Giờ nhận hàng sỉ muộn nhất là {formatDateTime(lot.maxReceiveAt)} (tối đa 48 giờ từ lúc đặt).</OpNote>}
          {salesClosed && <OpNote tone="danger">Lô đã hết thời hạn bán sỉ nên không thể đặt thêm.</OpNote>}
        </div>
      </div></OpPanel>
      <OpPanel title="Đặt cọc"><div className="resale-address">
        <p>Cọc {lot.depositRatePct}%: <b><Money value={deposit} /></b>. Cua được giữ {holdText(lot.holdMinutes)} để bạn chuyển cọc. Quá hạn, đơn tự huỷ và cua được bán lại.</p>
        {firstPart && <p>Cọc một lần cho cả đơn. Mỗi đợt có chuyến giao riêng, cân riêng và trả tiền riêng, đã trừ phần cọc của đợt đó.</p>}
        <OpBtn disabled={blocked || late || tooLate || !!splitProblem || salesClosed || !address.allowed || order.isPending} onClick={() => address.siteId && order.mutate({
          batchCode: lot.batchCode, deliverySiteId: address.siteId, receiveAt: vietnamIso(parts), acceptFreshnessRisk: address.risk,
          lines: known.map(l => ({ specCode: l.item.specCode, crabs: l.crabs })),
          ...(firstPart ? { deliveries: [
            { receiveAt: vietnamIso(parts), lines: part1.filter(l => l.crabs > 0).map(l => ({ specCode: l.item.specCode, crabs: l.crabs })) },
            { receiveAt: vietnamIso(parts2), lines: part1.filter(l => l.total > l.crabs).map(l => ({ specCode: l.item.specCode, crabs: l.total - l.crabs })) },
          ] } : {}),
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
  const blockedBuyer = useBlockedBuyer()
  return <><OpHeading title="Đặt mua cua sỉ" />
    {blockedBuyer && <BuyerApprovalNote party={blockedBuyer} />}
    <QueryView query={lots}>{rows => {
      const lot = rows.find(l => l.batchCode === batchCode)
      return !lot
        ? <OpEmpty title="Lô này không còn cua để mua sỉ"><Link to="/customer/direct-sales">Xem các Lô khác</Link></OpEmpty>
        : <QueryView query={sites}>{addresses => <Checkout key={lot.batchCode} lot={lot} wanted={wanted} sites={addresses.filter(s => s.status === 'Active')} blocked={!!blockedBuyer} />}</QueryView>
    }}</QueryView></>
}
