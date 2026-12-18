import { lazy, Suspense, useEffect, useState } from 'react'
import { Link, useLocation } from 'react-router'
import { MapPin } from '../../shared/ui/icons'
import type { DeliveryAreaResponse, PartySiteResponse } from '../../shared/api/api.gen'
import { Money, OpBadge, OpBtn, OpEmpty, OpHeading, OpLoading, OpNote, OpPanel, QueryView, formatDate, useGet, useSend } from '../../shared/ui/console'
import { PayBox, type PayStart } from './PayBox'
import { fmtKm, orderHref } from './customerData'
import '../../shared/party/address-pin-picker.css'
import './resale.css'

const DeliveryMap = lazy(() => import('../../shared/party/LeafletLocationMap'))

type Pack = { code: string; trancheId: number; seq: number; batchCode: string; title: string; count: number; kg: number; original: number; total: number; earliestDispatchDate: string | null }
type Receipt = { orderNo: string; sourceCode: string; status: string; total: number; address: string; pendingRefund: number; paidRefund: number; payment: PayStart; hasTranches: boolean }
type Selection = { trancheId: number; receiveAt: string | null }
const vietnamInput = (at: number) => new Date(at + 7 * 3600000).toISOString().slice(0, 16)
function minimumTime(pack: Pack) {
  const now = vietnamInput(Math.ceil((Date.now() + 195 * 60000) / 60000) * 60000)
  return pack.earliestDispatchDate && pack.earliestDispatchDate > now.slice(0, 10) ? pack.earliestDispatchDate + 'T10:00' : now
}

function Offer({ packages, sites }: { packages: Pack[]; sites: PartySiteResponse[] }) {
  const first = packages[0]
  const [chosen, setChosen] = useState<Record<number, string>>({})
  const [siteId, setSiteId] = useState(sites.find(s => s.isDefault)?.siteId ?? sites[0]?.siteId)
  const [risk, setRisk] = useState(false)
  const selected = packages.filter(p => chosen[p.trancheId] !== undefined)
  const total = selected.reduce((n, p) => n + p.total, 0)
  const site = sites.find(s => s.siteId === siteId)
  const area = useGet<DeliveryAreaResponse>(site && selected.length ? '/api/batches/' + encodeURIComponent(first.batchCode) + '/delivery-area' : null, { siteId })
  const checkout = useSend<unknown, { siteId: number; expectedTotal: number; acceptFreshnessRisk: boolean; packages: Selection[] }>('post', '/api/customer/resales/' + encodeURIComponent(first.code), { onSuccess: () => setChosen({}) })
  const position = site?.deliveryPinConfirmed && site.latitude != null && site.longitude != null
    ? { latitude: site.latitude, longitude: site.longitude } : null
  const allowed = position && site?.contactPhone && area.data?.hasCoordinates && !area.data.exceedsDeliveryLimit && (!area.data.longDistance || risk)
  return <section className="resale-pack" id={'package-' + first.code}>
    <h3>{first.title}</h3><small>Lô {first.batchCode}</small>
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
          {chosen[p.trancheId] === 'earliest' ? <p>Giờ nhận sớm nhất tính từ khi thanh toán thành công, cộng 3 giờ và theo ngày lô có thể xuất.</p>
            : <label>Giờ nhận (giờ Việt Nam) <input className="op-input op-input--sm" type="datetime-local" value={chosen[p.trancheId]} min={minimumTime(p)}
                onChange={e => setChosen({ ...chosen, [p.trancheId]: e.target.value })} /></label>}
        </div>}</div>
      <div className="resale-price"><OpBadge tone="ok">Giảm 20%</OpBadge><del><Money value={p.original} /></del><strong><Money value={p.total} /></strong></div>
    </div>)}
    {selected.length > 0 && <div className="resale-address">
      <div className="resale-address__heading">
        <label htmlFor={'site-' + first.code}><MapPin size={16} aria-hidden="true" /> Địa chỉ nhận hàng</label>
        <Link className="op-link" to="/customer/sites">Quản lý địa chỉ nhận</Link>
      </div>
      <select className="op-select" id={'site-' + first.code} value={siteId ?? ''} aria-describedby={site ? 'address-' + first.code : undefined}
        onChange={e => { setSiteId(Number(e.target.value)); setRisk(false) }}>
        {!sites.length && <option value="">Chưa có địa chỉ nhận</option>}
        {sites.map(s => <option key={s.siteId} value={s.siteId}>{s.name}{s.isDefault ? ' (mặc định)' : ''}
          {sites.some(other => other.siteId !== s.siteId && other.name === s.name) ? ' — ' + s.fullAddress : ''}</option>)}
      </select>
      {site && <p id={'address-' + first.code}>{site.fullAddress}</p>}
      {position && <div className="resale-address__map">
        <Suspense fallback={<OpLoading label="Đang tải bản đồ điểm nhận…" />}>
          <DeliveryMap label="Bản đồ điểm nhận" readOnly returnLabel="Về điểm nhận" height={245}
            center={position} position={position} initialZoom={15} wardView={false} focusPoint={null} />
        </Suspense>
      </div>}
      {site && (!position || area.data?.hasCoordinates === false) ? <p>Cần xác nhận ghim địa chỉ.</p> :
        area.data && <p>{area.data.exceedsDeliveryLimit ? 'Địa chỉ ngoài bán kính giao.' :
          area.data.distanceKm != null && `Cách trại ${fmtKm(area.data.distanceKm)} · Miễn phí giao hàng`}</p>}
      {area.isError && <div role="alert"><OpNote tone="danger">Chưa kiểm tra được địa chỉ nhận.</OpNote></div>}
      {site && !site.contactPhone && <p>Hãy bổ sung số điện thoại cho địa chỉ nhận.</p>}
      {area.data?.longDistance && !area.data.exceedsDeliveryLimit && <label><input type="checkbox" checked={risk} onChange={e => setRisk(e.target.checked)} /> Tôi xác nhận cua có thể yếu hoặc hao hụt khi giao xa.</label>}
      <p>Giữ gói 15 phút để thanh toán đủ. Gói không nhận đổi trả do đổi ý. Nếu hàng giao sai cam kết, bạn có thể báo khi nhận.</p>
      <OpBtn disabled={!allowed || selected.some(p => chosen[p.trancheId] !== 'earliest' && (!chosen[p.trancheId] || chosen[p.trancheId] < minimumTime(p))) || checkout.isPending}
        onClick={() => siteId && checkout.mutate({ siteId, expectedTotal: total, acceptFreshnessRisk: risk, packages: selected.map(p => ({ trancheId: p.trancheId, receiveAt: chosen[p.trancheId] === 'earliest' ? null : chosen[p.trancheId] + ':00+07:00' })) })}>Giữ gói và thanh toán · <Money value={total} /></OpBtn>
    </div>}
  </section>
}

function Purchase({ receipt: r, available }: { receipt: Receipt; available: boolean }) {
  return <section className="resale-pack" id={'order-' + r.orderNo}><strong>Đơn {r.orderNo} · <Money value={r.total} /></strong><p>{r.address}</p>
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
  const packs = useGet<Pack[]>('/api/customer/resales', undefined, { refetchInterval: 10000 })
  const receipts = useGet<Receipt[]>('/api/customer/resales/mine', undefined, { refetchInterval: 5000 })
  const sites = useGet<PartySiteResponse[]>('/api/me/sites', { siteType: 'DeliveryAddress' })
  const receiptsReady = receipts.isSuccess
  useEffect(() => {
    if (receiptsReady && (hash.startsWith('#order-') || hash.startsWith('#don-'))) {
      document.getElementById(hash.replace(/^#don-/, '#order-').slice(1))?.scrollIntoView({ block: 'start' })
    }
  }, [hash, receiptsReady])
  return <><OpHeading title="Mua trực tiếp" /><OpPanel title="Gói cua bán lại">
    <QueryView query={packs}>{rows => !rows.length ? <OpEmpty title="Chưa có gói cua sẵn sàng để mua" /> : <QueryView query={sites}>{addresses =>
      [...new Set(rows.map(p => p.code))].map(code => <Offer key={code} packages={rows.filter(p => p.code === code)} sites={addresses.filter(s => s.status === 'Active')} />)}</QueryView>}</QueryView>
  </OpPanel>{Boolean(receipts.data?.length) && <OpPanel title="Đơn mua trực tiếp của bạn">{receipts.data?.map(r =>
    <Purchase key={r.orderNo} receipt={r} available={!!packs.data?.some(p => p.code === r.sourceCode)} />)}</OpPanel>}</>
}
