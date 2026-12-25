import { useEffect, useState } from 'react'
import { Link, useLocation } from 'react-router'
import type { PartySiteResponse, WholesaleLot } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpEmpty, OpHeading, OpPanel, QueryView, formatDate, useGet, useSend } from '../../shared/ui/console'
import { BuyerApprovalNote, useBlockedBuyer } from './BuyerApproval'
import { PayBox, type PayStart } from './PayBox'
import { orderHref } from './customerData'
import { useDeliveryAddress } from './DeliveryAddress'
import { WholesaleOffer } from './WholesaleOffer'
import './resale.css'
import { shortCode } from '../../shared/lib/shortCode'

type Pack = { code: string; trancheId: number; seq: number; batchCode: string; title: string; count: number; kg: number; original: number; total: number; earliestDispatchDate: string | null }
type Receipt = { orderNo: string; sourceCode: string; status: string; total: number; address: string; pendingRefund: number; paidRefund: number; payment: PayStart; hasTranches: boolean }
type Selection = { trancheId: number; receiveAt: string | null }
const vietnamInput = (at: number) => new Date(at + 7 * 3600000).toISOString().slice(0, 16)
function minimumTime(pack: Pack) {
  const now = vietnamInput(Math.ceil((Date.now() + 195 * 60000) / 60000) * 60000)
  return pack.earliestDispatchDate && pack.earliestDispatchDate > now.slice(0, 10) ? pack.earliestDispatchDate + 'T10:00' : now
}

function Offer({ packages, sites, blocked }: { packages: Pack[]; sites: PartySiteResponse[]; blocked: boolean }) {
  const first = packages[0]
  const [chosen, setChosen] = useState<Record<number, string>>({})
  const selected = packages.filter(p => chosen[p.trancheId] !== undefined)
  const total = selected.reduce((n, p) => n + p.total, 0)
  const address = useDeliveryAddress({ id: first.code, batchCode: first.batchCode, sites, enabled: selected.length > 0 })
  const { siteId, risk, allowed } = address
  const checkout = useSend<unknown, { siteId: number; expectedTotal: number; acceptFreshnessRisk: boolean; packages: Selection[] }>('post', '/api/customer/resales/' + encodeURIComponent(first.code), { onSuccess: () => setChosen({}) })
  return <section className="resale-pack" id={'package-' + first.code}>
    <h3>{first.title}</h3>
    <p><strong>Dự kiến xuất lô:</strong> {first.earliestDispatchDate ? 'từ ngày ' + formatDate(first.earliestDispatchDate) + ' · Chưa chốt giờ xe rời trại' : 'Trại chưa có lịch dự kiến'}</p>
    {packages.map(p => <div key={p.trancheId} className="resale-row">
      <div><label><input type="checkbox" checked={chosen[p.trancheId] !== undefined} onChange={e => {
        const next = { ...chosen }
        if (e.target.checked) next[p.trancheId] = 'earliest'
        else delete next[p.trancheId]
        setChosen(next)
      }} /> Đợt {p.seq} · Trọn gói {p.count} con · {p.kg.toLocaleString('vi-VN')} kg</label>
        {chosen[p.trancheId] !== undefined && <div className="op-stack" style={{ gap: 8, marginTop: 8 }}>
          <label>Lịch nhận đợt {p.seq} <select className="op-select op-select--sm" value={chosen[p.trancheId] === 'earliest' ? 'earliest' : 'fixed'} onChange={e =>
            setChosen({ ...chosen, [p.trancheId]: e.target.value === 'earliest' ? 'earliest' : minimumTime(p) })}>
            <option value="earliest">Nhận sớm nhất</option><option value="fixed">Chọn ngày, giờ nhận</option>
          </select></label>
          {chosen[p.trancheId] === 'earliest' ? <p>Giờ nhận sớm nhất là 3 giờ sau khi thanh toán thành công, và theo ngày Lô có thể xuất.</p>
            : <label>Giờ nhận (giờ Việt Nam) <input className="op-input op-input--sm" type="datetime-local" value={chosen[p.trancheId]} min={minimumTime(p)}
                onChange={e => setChosen({ ...chosen, [p.trancheId]: e.target.value })} /></label>}
        </div>}</div>
      <div className="resale-price"><OpBadge tone="ok">Giảm 20%</OpBadge><del><Money value={p.original} /></del><strong><Money value={p.total} /></strong></div>
    </div>)}
    {selected.length > 0 && <div className="resale-address">
      {address.element}
      <p>Gói được giữ 15 phút để thanh toán. Không đổi trả do đổi ý. Hàng giao sai cam kết thì báo khi nhận.</p>
      <OpBtn disabled={blocked || !allowed || selected.some(p => chosen[p.trancheId] !== 'earliest' && (!chosen[p.trancheId] || chosen[p.trancheId] < minimumTime(p))) || checkout.isPending}
        onClick={() => siteId && checkout.mutate({ siteId, expectedTotal: total, acceptFreshnessRisk: risk, packages: selected.map(p => ({ trancheId: p.trancheId, receiveAt: chosen[p.trancheId] === 'earliest' ? null : chosen[p.trancheId] + ':00+07:00' })) })}>Giữ gói và thanh toán · <Money value={total} /></OpBtn>
    </div>}
  </section>
}

function Purchase({ receipt: r, available }: { receipt: Receipt; available: boolean }) {
  return <section className="resale-pack" id={'order-' + r.orderNo}><strong>Đơn {shortCode(r.orderNo)} · <Money value={r.total} /></strong><p>{r.address}</p>
    {r.pendingRefund > 0 && <p>Đang hoàn tiền · <Money value={r.pendingRefund} /></p>}
    {r.paidRefund > 0 && <p>Đã hoàn tiền · <Money value={r.paidRefund} /></p>}
    {r.status === 'PendingPayment' && r.payment.status === 'Pending' && <><PayBox start={r.payment} /><p>Nếu đã chuyển tiền, hãy chờ ngân hàng xác nhận trước khi thao tác tiếp.</p></>}
    {r.status === 'Cancelled' && !r.pendingRefund && !r.paidRefund && <p>Đã hết thời gian giữ gói. {available && <a href={'#package-' + r.sourceCode}>Xem gói còn để đặt lại</a>}</p>}
    {r.payment.status === 'Paid' && <p>Đã thanh toán · {r.status === 'Confirmed' ? 'Chờ trại giao' : r.status === 'Delivering' ? 'Đang giao' : r.status === 'Completed' ? 'Đã hoàn tất' : 'Đã ghi nhận'}</p>}
    {r.hasTranches && r.payment.status === 'Paid' && <Link to={orderHref(r.orderNo)}>Xem lịch giao và nghiệm thu</Link>}
  </section>
}

export default function ResalePage() {
  const { hash } = useLocation()
  const [activeLot, setActiveLot] = useState<string | null>(null)
  const packs = useGet<Pack[]>('/api/customer/resales', undefined, { refetchInterval: 10000 })
  const lots = useGet<WholesaleLot[]>('/api/wholesale', undefined, { refetchInterval: 10000 })
  const receipts = useGet<Receipt[]>('/api/customer/resales/mine', undefined, { refetchInterval: 5000 })
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })
  const blockedBuyer = useBlockedBuyer()
  const receiptsReady = receipts.isSuccess
  useEffect(() => {
    if (receiptsReady && (hash.startsWith('#order-') || hash.startsWith('#don-'))) {
      document.getElementById(hash.replace(/^#don-/, '#order-').slice(1))?.scrollIntoView({ block: 'start' })
    }
  }, [hash, receiptsReady])
  return <><OpHeading title="Mua trực tiếp" />{blockedBuyer && <BuyerApprovalNote party={blockedBuyer} />}<OpPanel title="Cua sỉ theo Lô">
    <QueryView query={lots}>{rows => !rows.length ? <OpEmpty title="Chưa có Lô nào còn cua để mua sỉ" /> : rows.map(lot => <WholesaleOffer key={lot.batchCode} lot={lot} active={activeLot} onActive={setActiveLot} />)}</QueryView>
  </OpPanel><OpPanel title="Gói cua bán lại">
    <QueryView query={packs}>{rows => !rows.length ? <OpEmpty title="Chưa có gói cua sẵn sàng để mua" /> : <QueryView query={sites}>{addresses =>
      [...new Set(rows.map(p => p.code))].map(code => <Offer key={code} packages={rows.filter(p => p.code === code)} sites={addresses.filter(s => s.status === 'Active')} blocked={!!blockedBuyer} />)}</QueryView>}</QueryView>
  </OpPanel>{Boolean(receipts.data?.length) && <OpPanel title="Đơn mua trực tiếp của bạn">{receipts.data?.map(r =>
    <Purchase key={r.orderNo} receipt={r} available={!!packs.data?.some(p => p.code === r.sourceCode)} />)}</OpPanel>}</>
}
