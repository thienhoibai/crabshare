/* /batches — Lô đang mở, lọc được Lô đang gọi vốn (GET /api/batches, WF-03).
   Tài khoản có địa điểm nhận hàng đã ghim thì tự lọc theo bán kính giao (BR-084).
   Mua trước cua là quyền của nhà đầu tư trong Lô, làm ở /investor/offtake. */
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { CalendarClock, MapPin } from '../../shared/ui/icons'
import type { ExploreBatchResponse, PagedResultOfExploreBatchResponse, PartySiteResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import SiteShell from '../../shared/layout/SiteShell'
import {
  OpBadge, OpBtn, OpCard, OpEmpty, OpFundingMeter, OpLoading, OpNote, OpTabs, QueryView, Select, StatusBadge,
  crabImg, formatDate, label, options, useGet,
} from '../../shared/ui/console'
import './public-catalogue.css'
import '../../shared/layout/public-scroll.css'
import { isFunding, priceRange } from './batchView'

type Filter = 'all' | 'funding'

function BatchCard({ b }: { b: ExploreBatchResponse }) {
  const funding = isFunding(b)
  const range = priceRange(b.offers)

  return (
    <OpCard
      href={`/batches/${encodeURIComponent(b.batchCode)}`}
      image={crabImg(label('crabType', b.crabType), 640)}
      badge={<StatusBadge kind="batch" value={b.status} />}
      title={b.title}
      sub={`${b.batchCode} · ${label('crabType', b.crabType)}${b.executorName ? ` · ${b.executorName}` : ''}`}
      foot={
        <>
          <span className="op-inline"><OpBadge tone={b.batchMode === 'P' ? 'gold' : 'info'}>Lô {b.batchMode}</OpBadge></span>
          <span className="op-inline rd-muted"><CalendarClock size={14} />
            {funding && b.fundingDeadline ? `Hết hạn góp ${formatDate(b.fundingDeadline)}` : `${b.plannedQuantity} con`}
          </span>
        </>
      }
    >
      {funding && (
        <OpFundingMeter label={`${b.investorCount} nhà đầu tư đã góp`} confirmed={b.confirmedCapital} reserved={b.reservedCapital} target={b.targetCapital} />
      )}
      {range && <p><b className="rd-num">{range}</b> <span className="rd-muted">theo quy cách</span></p>}
      {b.distanceKm != null && <div className="op-inline"><OpBadge tone="info"><MapPin size={13} /> Cách trại {b.distanceKm} km</OpBadge></div>}
    </OpCard>
  )
}

export default function BatchExplorePage() {
  const user = useAuthStore((s) => s.user)
  const useCustomerPin = !!user?.roles.includes('Customer')

  const [searchParams, setSearchParams] = useSearchParams()
  const requested = searchParams.get('filter')
  const filter: Filter = requested === 'funding' ? requested : 'all'
  function setFilter(next: Filter) {
    const params = new URLSearchParams(searchParams)
    if (next === 'all') params.delete('filter')
    else params.set('filter', next)
    setSearchParams(params, { preventScrollReset: true })
  }
  const [crabType, setCrabType] = useState('')
  const [showAllBatches, setShowAllBatches] = useState(false)

  const sites = useGet<PartySiteResponse[]>(useCustomerPin ? '/api/me/sites' : null, { siteType: 'DeliveryAddress' })
  const confirmedSites = (sites.data ?? []).filter(
    (s) => s.status === 'Active' && s.deliveryPinConfirmed && s.latitude != null && s.longitude != null,
  )
  const defaultPinSite = confirmedSites.find((s) => s.isDefault) ?? confirmedSites[0] ?? null
  const filterByPin = useCustomerPin && !!defaultPinSite && !showAllBatches

  const batches = useGet<PagedResultOfExploreBatchResponse>(
    useCustomerPin && sites.isPending ? null : '/api/batches',
    {
      scope: 'open',
      crabType,
      pageSize: 60,
      ...(filterByPin ? { latitude: defaultPinSite.latitude!, longitude: defaultPinSite.longitude! } : {}),
    },
  )

  const crabFilter = (
    <Select value={crabType} onChange={(e) => setCrabType(e.target.value)} aria-label="Loại cua">
      <option value="">Mọi loại cua</option>
      {options('crabType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
    </Select>
  )

  const pinToolbar = useCustomerPin && (
    defaultPinSite ? (
      <div className="op-inline" style={{ flexWrap: 'wrap', gap: 8, marginBottom: 12 }}>
        {filterByPin ? (
          <>
            <OpBadge tone="ok"><MapPin size={13} /> Đang lọc theo điểm giao: {defaultPinSite.name}</OpBadge>
            <OpBtn type="button" variant="ghost" sm onClick={() => setShowAllBatches(true)}>Xem tất cả lô</OpBtn>
          </>
        ) : (
          <>
            <OpBadge tone="mute"><MapPin size={13} /> Đang xem tất cả lô (không lọc bán kính)</OpBadge>
            <OpBtn type="button" variant="ghost" sm onClick={() => setShowAllBatches(false)}>Lọc theo {defaultPinSite.name}</OpBtn>
          </>
        )}
      </div>
    ) : !sites.isPending && (
      <OpNote tone="info">
        Chưa có địa điểm nhận hàng đã ghim toạ độ. <a className="op-link" href="/customer/sites">Thêm &amp; ghim bản đồ</a> để lọc các lô trong bán kính giao hàng.
      </OpNote>
    )
  )

  const content = (
    <>
      <div className="lot-toolbar">
        <OpTabs<Filter>
          value={filter}
          onChange={setFilter}
          items={[{ key: 'all', label: 'Tất cả' }, { key: 'funding', label: 'Đang gọi vốn' }]}
        />
        <label className="lot-toolbar__type">Loại cua {crabFilter}</label>
      </div>
      {pinToolbar}
      {useCustomerPin && sites.isPending ? (
        <OpLoading label="Đang tải điểm giao hàng và danh sách lô…" />
      ) : (
        <QueryView query={batches}>
          {(page) => {
            const rows = page.items.filter((b) => filter !== 'funding' || isFunding(b))
            if (rows.length === 0) {
              return (
                <OpEmpty title="Chưa có Lô nào khớp bộ lọc">
                  {filterByPin && (
                    <OpBtn type="button" variant="ghost" sm onClick={() => setShowAllBatches(true)}>Xem tất cả lô ngoài bán kính</OpBtn>
                  )}
                </OpEmpty>
              )
            }
            const cards = rows.map((b) => <BatchCard key={b.batchCode} b={b} />)
            return <>
              <h2 className="lot-results" aria-live="polite">{rows.length} lô{filter === 'funding' ? ' đang gọi vốn' : ' đang mở'}</h2>
              <div className="op-cards lot-grid">{cards}</div>
            </>
          }}
        </QueryView>
      )}
    </>
  )
  return (
    <SiteShell bare className="lot-page">
      <main className="lot-catalogue">
        <header className="lot-cover">
          <div className="lot-cover__inner">
            <div className="lot-cover__copy">
              <a href="/" className="lot-cover__home">Trang chủ</a><span className="lot-cover__crumb"> / Lô đang mở</span>
              <h1>Chọn một lô để <em>góp vốn</em></h1>
            </div>
            <figure className="lot-cover__photo">
              <img src="/minhbach/crab-ras.webp" alt="Người nuôi kiểm tra dãy hộp nuôi cua trong trại" width="820" height="520" />
            </figure>
          </div>
        </header>
        <div className="lot-index">{content}</div>
      </main>
    </SiteShell>
  )
}
