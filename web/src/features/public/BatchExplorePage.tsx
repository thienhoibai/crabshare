/* /lo & /khach/lo — Lô đang gọi vốn hoặc nhận đặt trước (GET /api/batches, WF-03/04).
   Khi khách hàng đã đăng nhập hoặc ở /khach/lo, tự lọc theo ghim DeliveryAddress mặc định (BR-084) và hiện MOQ + đặt cọc VietQR động. */
import { useState } from 'react'
import { useSearchParams } from 'react-router'
import { ArrowRight, CalendarClock, MapPin, Package, QrCode, Users } from '../../shared/ui/icons'
import type { ExploreBatchResponse, PagedResultOfExploreBatchResponse, PartySiteResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import SiteShell from '../../shared/layout/SiteShell'
import {
  OpBadge, OpBtn, OpCard, OpEmpty, OpHeading, OpLoading, OpMeter, OpNote, OpTabs, QueryView, Select, StatusBadge,
  crabImg, formatDate, formatVnd, label, options, useGet,
} from '../../shared/ui/console'
import './public-catalogue.css'
import '../../shared/layout/public-scroll.css'
import { isAwaitingFundingForPreorder, isFunding, isTemporarilyFullPreorder, priceRange, takesPreorders } from './batchView'

type Filter = 'all' | 'preorder' | 'funding'

function BatchCard({ b, customer }: { b: ExploreBatchResponse; customer: boolean }) {
  const funding = !customer && isFunding(b)
  const preorder = takesPreorders(b)
  const deadline = customer && b.batchMode === 'P' ? b.fundingDeadline : b.preorderDeadline
  const range = priceRange(b.offers)
  const remaining = Math.max(0, b.sellableCrabs - b.depositedPreorderCrabs)
  const awaitingCapital = preorder && isAwaitingFundingForPreorder(b, b.sellableCrabs)
  const tempFull = preorder && isTemporarilyFullPreorder(b, b.sellableCrabs, remaining)
  const hasGuardrails = preorder && ((b.minOrderCrabs != null && b.minOrderCrabs > 0) || (b.depositPct != null && b.depositPct > 0))

  return (
    <OpCard
      href={`${customer ? '/khach/lo' : '/lo'}/${encodeURIComponent(b.batchCode)}`}
      image={crabImg(customer ? b.crabType : label('crabType', b.crabType), 640)}
      badge={customer ? undefined : <StatusBadge kind="batch" value={b.status} />}
      title={b.title}
      sub={`${b.batchCode} · ${label('crabType', b.crabType)}${b.executorName ? ` · ${b.executorName}` : ''}`}
      foot={
        <>
          {!customer && <span className="op-inline">
            <OpBadge tone={b.batchMode === 'P' ? 'gold' : 'info'}>Lô {b.batchMode}</OpBadge>
            {preorder && (
              awaitingCapital ? <OpBadge>Sắp mở đặt cọc</OpBadge>
                : tempFull ? <OpBadge tone="warn">Tạm kín suất</OpBadge>
                  : remaining > 0 ? <OpBadge tone="ok">Nhận đặt trước</OpBadge>
                    : <OpBadge>Hết cua đặt trước</OpBadge>
            )}
          </span>}
          <span className="op-inline rd-muted"><CalendarClock size={14} />
            {funding && b.fundingDeadline ? `Hết hạn góp ${formatDate(b.fundingDeadline)}` : deadline ? `Đặt trước tới ${formatDate(deadline)}` : `${b.plannedQuantity} con`}
          </span>
          {customer && <span className="customer-catalogue__link">Xem chi tiết <ArrowRight size={16} aria-hidden="true" /></span>}
        </>
      }
    >
      {funding && (
        <OpMeter label={`${b.investorCount} nhà đầu tư đã góp`} value={b.confirmedCapital} max={b.targetCapital}
          display={`${formatVnd(b.confirmedCapital)} / ${formatVnd(b.targetCapital)}`} />
      )}
      {range && <p><b className={customer ? 'rd-num customer-catalogue__price' : 'rd-num'}>{range}</b> {!customer && <span className="rd-muted">theo quy cách</span>}</p>}
      {preorder && (
        <p className="op-inline rd-muted">
          <Users size={14} />{' '}
          {awaitingCapital
            ? 'Đang gom vốn — sắp mở đặt cọc'
            : tempFull
              ? 'Tạm kín suất — mở thêm khi có vốn mới'
              : remaining > 0
                ? `Còn đặt được khoảng ${remaining} con`
                : 'Hết cua đặt trước'}
        </p>
      )}
      {(hasGuardrails || b.distanceKm != null) && (
        <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
          {b.minOrderCrabs != null && b.minOrderCrabs > 0 && (
            <OpBadge tone="mute"><Package size={13} /> Tối thiểu {b.minOrderCrabs} con</OpBadge>
          )}
          {b.depositPct != null && b.depositPct > 0 && (
            <OpBadge tone="gold"><QrCode size={13} /> Đặt cọc {b.depositPct}% VietQR</OpBadge>
          )}
          {b.distanceKm != null && (
            <OpBadge tone="info"><MapPin size={13} /> Cách trại {b.distanceKm} km</OpBadge>
          )}
        </div>
      )}
    </OpCard>
  )
}

export default function BatchExplorePage({ customer = false }: { customer?: boolean }) {
  const user = useAuthStore((s) => s.user)
  const useCustomerPin = customer || !!user?.roles.includes('Customer')

  const [searchParams, setSearchParams] = useSearchParams()
  const requested = searchParams.get('filter')
  const filter: Filter = requested === 'funding' || requested === 'preorder' ? requested : 'all'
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
        Chưa có địa điểm nhận hàng đã ghim toạ độ. <a className="op-link" href="/khach/dia-diem">Thêm &amp; ghim bản đồ</a> để lọc các lô trong bán kính giao hàng.
      </OpNote>
    )
  )

  const content = (
    <>
      {customer && <OpHeading title="Lô nhận đặt trước" action={crabFilter} />}
      {!customer && <div className="lot-toolbar">
        <OpTabs<Filter>
          value={filter}
          onChange={setFilter}
          items={[{ key: 'all', label: 'Tất cả' }, { key: 'preorder', label: 'Nhận đặt trước' }, { key: 'funding', label: 'Đang gọi vốn' }]}
        />
        <label className="lot-toolbar__type">Loại cua {crabFilter}</label>
      </div>}
      {pinToolbar}
      {useCustomerPin && sites.isPending ? (
        <OpLoading label="Đang tải điểm giao hàng và danh sách lô…" />
      ) : (
        <QueryView query={batches}>
          {(page) => {
            const rows = page.items.filter((b) => {
              if (customer) return takesPreorders(b) && b.sellableCrabs > b.depositedPreorderCrabs && b.offers.some((offer) => offer.offeredQuantity > 0)
              return filter === 'funding' ? isFunding(b) : filter === 'preorder' ? takesPreorders(b) : true
            })
            if (rows.length === 0) {
              return (
                <OpEmpty title={customer ? 'Chưa có lô nhận đặt trước' : 'Chưa có Lô nào khớp bộ lọc'}>
                  {filterByPin && (
                    <OpBtn type="button" variant="ghost" sm onClick={() => setShowAllBatches(true)}>Xem tất cả lô ngoài bán kính</OpBtn>
                  )}
                </OpEmpty>
              )
            }
            const cards = rows.map((b) => <BatchCard key={b.batchCode} b={b} customer={customer} />)
            if (customer) return <div className="op-cards customer-catalogue">{cards}</div>
            return <>
              <h2 className="lot-results" aria-live="polite">{rows.length} lô{filter === 'funding' ? ' đang gọi vốn' : filter === 'preorder' ? ' nhận đặt trước' : ' đang mở'}</h2>
              <div className="op-cards lot-grid">{cards}</div>
            </>
          }}
        </QueryView>
      )}
    </>
  )
  return customer ? content : (
    <SiteShell bare className="lot-page">
      <main className="lot-catalogue">
        <header className="lot-cover">
          <div className="lot-cover__inner">
            <div className="lot-cover__copy">
              <a href="/" className="lot-cover__home">Trang chủ</a><span className="lot-cover__crumb"> / Lô đang mở</span>
              <h1>Chọn một lô để <em>đặt trước</em> hoặc góp vốn</h1>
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
