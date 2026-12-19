/* /batches/:code — Trang công khai của một Lô: thông tin, điều khoản hợp tác, bảng chào giá theo quy cách, tiến độ, chi phí chuẩn.
   GET /api/batches/{code} (người nuôi và Admin nhận bản soạn thảo nên trang lấy thêm từ danh sách công khai),
   GET /api/batches/{code}/progress, GET /api/batches/{code}/availability. */
import type { ReactNode } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, HandCoins, Package, QrCode, ShoppingBag } from '../../shared/ui/icons'
import type {
  AvailabilityResponse,
  BatchProgressResponse,
  ExploreBatchResponse,
  PagedResultOfExploreBatchResponse,
} from '../../shared/api/api.gen'
import { LONG_DISTANCE_FROM_KM } from '../../shared/lib/delivery'
import { useAuthStore } from '../../shared/auth/authStore'
import SiteShell from '../../shared/layout/SiteShell'
import {
  Money,
  OpAside,
  OpBack,
  OpBadge,
  OpDl,
  OpError,
  OpFacts,
  OpFundingMeter,
  OpKv,
  OpLoading,
  OpMeter,
  OpMore,
  OpNote,
  OpPanel,
  OpSkeleton,
  OpTable,
  StatusBadge,
  crabImg,
  formatDate,
  formatVnd,
  label,
  useGet,
} from '../../shared/ui/console'
import { MODE_NOTE, isAwaitingFundingForPreorder, isFunding, preorderRemaining, preorderUnavailable } from './batchView'

/** Người nuôi và Admin nhận BatchResponse (không có executorName) từ cùng đường dẫn. */
const isExplore = (data: unknown): data is ExploreBatchResponse =>
  !!data && typeof data === 'object' && 'executorName' in data

export default function BatchPublicPage({ customer = false }: { customer?: boolean }) {
  const { code = '' } = useParams()
  const user = useAuthStore((s) => s.user)
  const path = `/api/batches/${encodeURIComponent(code)}`
  const direct = useGet<unknown>(path)
  const needList = direct.isSuccess && !isExplore(direct.data)
  const list = useGet<PagedResultOfExploreBatchResponse>(needList ? '/api/batches' : null, {
    scope: 'all',
    pageSize: 100,
  })
  const progress = useGet<BatchProgressResponse>(`${path}/progress`, undefined, { retry: false })
  const availability = useGet<AvailabilityResponse>(`${path}/availability`, undefined, { retry: false })

  const batch = isExplore(direct.data) ? direct.data : list.data?.items.find((b) => b.batchCode === code)
  const wrap = (content: ReactNode, narrow = false) =>
    customer ? content : <SiteShell narrow={narrow}>{content}</SiteShell>

  if (direct.isPending || (needList && list.isPending)) {
    return wrap(
      <div className="op-stack">
        <OpLoading label="Đang tải thông tin Lô…" />
        <OpSkeleton variant="panel" rows={4} />
      </div>,
    )
  }
  if (direct.isError)
    return wrap(<OpError error={direct.error} onRetry={() => void direct.refetch()} />, true)
  if (!batch)
    return wrap(
      <OpNote tone="info">
        Lô {code} chưa được công bố. Người nuôi xem bản soạn thảo ở cổng người nuôi.
      </OpNote>,
      true,
    )

  const funding = !customer && isFunding(batch)
  const stock = availability.isSuccess ? availability.data : undefined
  const preorderProblem = stock ? preorderUnavailable(stock, batch) : null
  const awaitingCapital = !!stock && isAwaitingFundingForPreorder(batch, stock.sellableCrabs)
  const specs = stock?.specs
  const isInvestor = !!user?.roles.includes('Investor')
  const isOperator = !!user?.roles.includes('OperatorMember')
  const isCustomer = !!user?.roles.includes('Customer')
  const canOrder = !user || isCustomer
  const listHref = customer ? '/customer/batches' : '/batches'
  const loginNext = (to: string) => (user ? to : `/login?next=${encodeURIComponent(to)}`)
  const batchMeta = `${batch.batchCode} · ${label('crabType', batch.crabType)}${batch.executorName ? ` · ${batch.executorName}` : ''}`
  const deadline =
    batch.batchMode === 'P' && (batch.status === 'Sourcing' || batch.status === 'InProduction')
      ? 'Đến trước khi thu hoạch'
      : formatDate(customer && batch.batchMode === 'P' ? batch.fundingDeadline : batch.preorderDeadline)

  const priceRows = specs ?? batch.offers.map((o) => ({ ...o, committed: 0, remaining: o.offeredQuantity }))
  const totalOfferedRemaining = priceRows.reduce((s, r) => s + r.remaining, 0)
  const batchCap = stock ? preorderRemaining(stock) : 0
  const customerPriceLead =
    stock && !awaitingCapital && totalOfferedRemaining > batchCap
      ? `Giá tính theo kg khi nhận cua. Tổng các quy cách tối đa ${batchCap} con.`
      : 'Giá tính theo kg khi nhận cua.'

  const prices = priceRows.length > 0 && (
    <OpPanel
      title="Bảng giá theo quy cách"
      subtitle={customer ? undefined : 'Giá tính theo kg nghiệm thu khi giao.'}
      lead={customer ? customerPriceLead : undefined}
    >
      {customer ? (
        <dl className="customer-price-list">
          {priceRows.map((row) => (
            <div key={row.specCode}>
              <dt>
                <b>{row.specName}</b>
                <small>Khoảng {row.conversionWeightG} g/con</small>
              </dt>
              <dd>
                <b>
                  <Money value={row.pricePerKg} /> / kg
                </b>
                <small>
                  {awaitingCapital ? 'Mở theo vốn góp' : row.remaining > 0 ? `Còn ${row.remaining} con` : 'Đã hết'}
                </small>
              </dd>
            </div>
          ))}
        </dl>
      ) : (
        <OpTable
          rows={priceRows}
          rowKey={(r) => r.specCode}
          columns={[
            {
              key: 'spec',
              header: 'Quy cách',
              cell: (r) => (
                <>
                  <b>{r.specName}</b>
                  <br />
                  <small className="op-mono rd-muted">{r.specCode}</small>
                </>
              ),
            },
            { key: 'price', header: 'Giá mỗi kg', num: true, cell: (r) => <Money value={r.pricePerKg} /> },
            { key: 'weight', header: 'Mỗi con khoảng', num: true, cell: (r) => `${r.conversionWeightG} g` },
            {
              key: 'remaining',
              header: 'Còn đặt được',
              num: true,
              cell: (r) =>
                awaitingCapital ? <span className="rd-muted">Mở theo vốn góp</span> : <b>{r.remaining} con</b>,
            },
          ]}
        />
      )}
    </OpPanel>
  )

  const perCrabCost =
    batch.standardCostPerCrab ??
    (batch.plannedQuantity > 0 && batch.targetCapital > 0
      ? Math.ceil(batch.targetCapital / batch.plannedQuantity)
      : null)

  const survivalTarget = batch.survivalThresholdPct ?? null
  const baseRemun = batch.baseRemunerationPct ?? null
  const remunSummary =
    survivalTarget !== null && baseRemun !== null
      ? `Đạt ${survivalTarget}–100% sống: công nuôi ${baseRemun}% (Nhà đầu tư ${Math.round((100 - baseRemun) * 100) / 100}%) · Từ 70% đến dưới ${survivalTarget}%: công nuôi ${Math.round((baseRemun / 2) * 100) / 100}% · Sống dưới 70%: công nuôi 0% (ưu tiên bảo vệ vốn góp)`
      : 'Chia theo 3 bậc tỷ lệ cua sống thực tế; sống dưới 70% công nuôi 0% để ưu tiên bảo vệ vốn góp'

  const summary = (
    <OpAside className={customer ? 'customer-lot-summary' : ''}>
      {!customer && (
        <div className="op-inline">
          <OpBadge tone={batch.batchMode === 'P' ? 'gold' : 'info'}>{label('batchMode', batch.batchMode)}</OpBadge>
          {stock && !preorderProblem && <OpBadge tone="ok">Nhận đặt trước</OpBadge>}
        </div>
      )}

      {funding && (
        <>
          <OpFundingMeter
            label="Vốn đã xác nhận"
            confirmed={batch.confirmedCapital}
            reserved={batch.reservedCapital}
            target={batch.targetCapital}
          />
          {batch.offers.length > 0 &&
            (() => {
              const committed = stock ? stock.committedCrabs : batch.depositedPreorderCrabs
              const fundedCap = stock ? stock.sellableCrabs : batch.sellableCrabs
              const max = fundedCap > 0 ? fundedCap : batch.plannedQuantity
              const display =
                fundedCap > 0
                  ? `${committed} / ${fundedCap} con đã có vốn`
                  : `${committed} / ${batch.plannedQuantity} con dự kiến`
              return <OpMeter label="Khách đã đặt cọc" value={committed} max={max} display={display} />
            })()}
          <OpDl
            items={[
              { label: 'Còn nhận', value: formatVnd(batch.remainingCapital) },
              { label: 'Góp tối thiểu', value: formatVnd(batch.minContribution) },
              { label: 'Hạn góp vốn', value: formatDate(batch.fundingDeadline) || '—' },
            ]}
          />
          {isOperator ? (
            <OpNote tone="info">
              Tài khoản Chủ trại không tham gia góp vốn. Để đầu tư, vui lòng đăng ký tài khoản Nhà đầu tư cá nhân.
            </OpNote>
          ) : (
            (!user || isInvestor) && (
              <a
                className="rd-btn rd-btn--primary rd-btn--block"
                href={loginNext(`/investor/contribute/${encodeURIComponent(batch.batchCode)}`)}
              >
                <HandCoins size={17} /> Góp vốn
              </a>
            )
          )}
          <p className="rd-muted" style={{ fontSize: 13 }}>
            Góp vốn có rủi ro, nền tảng không cam kết kết quả tài chính.
          </p>
        </>
      )}

      {stock && !preorderProblem && (
        <>
          <OpDl
            items={[
              { label: 'Còn đặt được', value: `${preorderRemaining(stock)} con` },
              { label: 'Đặt tối thiểu', value: `${stock.minOrderCrabs} con` },
              { label: 'Đặt cọc qua VietQR', value: `${stock.depositRatePct}%` },
              {
                label: 'Phạm vi giao hàng',
                value: batch.deliveryRadiusKm
                  ? `Trong ${batch.deliveryRadiusKm} km (gồm phí giao)`
                  : 'Trong bán kính Lô (gồm phí giao)',
              },
              { label: 'Hạn đặt trước', value: deadline || '—' },
            ]}
          />
          <OpNote tone="info">
            <div className="op-stack" style={{ gap: 4 }}>
              <span className="op-inline">
                <Package size={15} /> Đơn tối thiểu <b>{stock.minOrderCrabs} con</b>
              </span>
              <span className="op-inline">
                <QrCode size={15} /> Đặt cọc <b>{stock.depositRatePct}%</b> qua VietQR để giữ suất
              </span>
              <span>
                Xa hơn <b>{LONG_DISTANCE_FROM_KM} km</b> cần xác nhận cua có thể yếu khi giao
              </span>
            </div>
          </OpNote>
          {canOrder && (
            <a
              className={`rd-btn ${funding ? 'rd-btn--dark' : 'rd-btn--primary'} rd-btn--block`}
              href={loginNext(`/customer/preorders/${encodeURIComponent(batch.batchCode)}`)}
            >
              <ShoppingBag size={17} /> Đặt trước
            </a>
          )}
        </>
      )}

      {canOrder && availability.isPending && <OpLoading label="Đang kiểm tra số lượng có thể đặt trước…" />}
      {canOrder && availability.isError && (
        <OpError error={availability.error} onRetry={() => void availability.refetch()} />
      )}
      {stock && preorderProblem && (
        <OpNote tone="info">
          {!customer && !funding && !stock.acceptingPreorders
            ? 'Lô này hiện không nhận góp vốn và đặt trước.'
            : preorderProblem}
        </OpNote>
      )}
      <a className="op-link" href="/grading-standards">
        Chuẩn phân hạng
      </a>
    </OpAside>
  )

  return wrap(
    <>
      <OpBack href={listHref}>
        <ArrowLeft size={16} /> {customer ? 'Lô nhận đặt trước' : 'Các Lô đang mở'}
      </OpBack>

      {customer ? (
        <header className="customer-lot-heading">
          <img src={crabImg(batch.crabType, 640)} width={240} height={180} alt="" />
          <div>
            <h1 className="rd-h2">{batch.title}</h1>
            <p>{batchMeta}</p>
          </div>
        </header>
      ) : (
        <div className="op-cover">
          <img src={crabImg(batch.crabType, 1400)} alt="" />
          <StatusBadge kind="batch" value={batch.status} />
          <div className="op-cover__text">
            <small>{batchMeta}</small>
            <b>{batch.title}</b>
          </div>
        </div>
      )}

      <div className={customer ? 'op-split customer-lot-layout' : 'op-split'}>
        {customer && summary}
        <div className={customer ? 'customer-lot-details' : undefined}>
          {customer && prices}
          <OpPanel title="Thông tin Lô" subtitle={customer ? undefined : MODE_NOTE[batch.batchMode]}>
            <OpKv
              items={[
                { label: 'Số cua dự kiến', value: `${batch.plannedQuantity} con` },
                { label: 'Lưu nuôi', value: batch.hasHolding ? `${batch.holdingDays ?? '?'} ngày` : 'Không lưu nuôi' },
                {
                  label: 'Khối lượng trung bình',
                  value: batch.expectedAvgWeightG ? `${batch.expectedAvgWeightG} g` : null,
                },
                { label: 'Hạng dự kiến', value: batch.expectedGrade },
                { label: 'Nhận cua dự kiến', value: formatDate(batch.expectedReceiptDate) },
                {
                  label: 'Bán kính giao tối đa',
                  value: batch.deliveryRadiusKm ? `${batch.deliveryRadiusKm} km` : null,
                },
                {
                  label: 'Đặt tối thiểu (MOQ)',
                  value: batch.minOrderCrabs && batch.minOrderCrabs > 0 ? `${batch.minOrderCrabs} con` : null,
                },
                {
                  label: 'Đặt cọc VietQR',
                  value: batch.depositPct && batch.depositPct > 0 ? `${batch.depositPct}%` : null,
                },
              ].filter((i) => i.value)}
            />
            {(batch.offtakeBuyerName || batch.saleDays || batch.floorPricePerKg) && (
              <OpMore label="Điều khoản bán hàng">
                <OpKv
                  items={[
                    { label: 'Số ngày bán', value: batch.saleDays ? `${batch.saleDays} ngày` : null },
                    { label: 'Bên cam kết thu mua', value: batch.offtakeBuyerName },
                    {
                      label: 'Giá sàn đơn hàng cuối',
                      value: batch.floorPricePerKg ? `${formatVnd(batch.floorPricePerKg)} / kg` : null,
                    },
                  ].filter((i) => i.value)}
                />
              </OpMore>
            )}
          </OpPanel>

          {!customer && batch.batchMode === 'P' && (
            <OpPanel
              title="Điều khoản hợp tác &amp; Chia kết quả"
              subtitle="Số liệu chi phí và quy tắc phân chia thực tế ghi trong Hợp đồng hợp tác; nền tảng không cam kết kết quả tài chính."
            >
              <OpKv
                items={[
                  {
                    label: 'Chi phí chuẩn mỗi con',
                    value: perCrabCost ? formatVnd(perCrabCost) : null,
                  },
                  {
                    label: 'Vốn tối thiểu mở vụ',
                    value:
                      batch.minViableCapital && batch.minViableCapital > 1
                        ? formatVnd(batch.minViableCapital)
                        : null,
                  },
                  {
                    label: 'Giá sàn bảo vệ cuối vụ',
                    value: batch.floorPricePerKg ? `${formatVnd(batch.floorPricePerKg)} / kg` : null,
                  },
                  {
                    label: 'Phí nền tảng khi quyết toán',
                    value:
                      batch.platformFeeRatePct !== null
                        ? `${batch.platformFeeRatePct}% doanh thu thực thu`
                        : null,
                  },
                  {
                    label: 'Giải ngân có kiểm định QC',
                    value: (() => {
                      const summary = (batch as typeof batch & {
                        capitalPlanSummary?: {
                          disbursementRules: { title: string }[]
                          contingencyAmountVnd: number
                        } | null
                      }).capitalPlanSummary
                      if (summary && summary.disbursementRules.length > 0) {
                        return summary.disbursementRules.map((r) => r.title).join(' · ')
                      }
                      return 'Đợt 1 khi QC kiểm nhận thả hộp (100% cua đầu vào + 50% thức ăn, điện nước) · Đợt 2 giữa vụ sau nhật ký và QC thăm trại (50% còn lại)'
                    })(),
                  },
                  {
                    label: 'Cam kết tỷ lệ sống & Chia công nuôi',
                    value: remunSummary,
                  },
                ].filter((i) => i.value)}
              />
            </OpPanel>
          )}

          {!customer && prices}

          {progress.data && (progress.data.crabsAlive > 0 || progress.data.daysRaised !== null) && (
            <OpPanel
              title="Tiến độ"
              subtitle="Người đã góp vốn hoặc đặt trước ở Lô này thấy thêm chi tiết hao hụt và phân hạng."
            >
              <OpFacts
                items={[
                  { label: 'Cua đang nuôi', value: `${progress.data.crabsAlive} con`, tone: 'ok' },
                  { label: 'Số ngày nuôi', value: progress.data.daysRaised ?? '—' },
                  ...(progress.data.isParticipant
                    ? [
                        { label: 'Đã chết', value: progress.data.deadCrabs ?? 0, tone: 'danger' as const },
                        { label: 'Đã phân hạng', value: progress.data.gradedCrabs ?? 0, tone: 'info' as const },
                      ]
                    : []),
                ]}
              />
            </OpPanel>
          )}

          {!customer && batch.costByCategory && batch.costByCategory.length > 0 && (
            <OpPanel title={`Chi phí chuẩn ${formatVnd(batch.standardCostTotal)}`}>
              <OpMore label="Xem theo nhóm chi phí">
                {batch.costByCategory.map((c) => (
                  <OpMeter
                    key={c.category}
                    label={label('costCategory', c.category)}
                    value={c.amount}
                    max={batch.standardCostTotal}
                    display={formatVnd(c.amount)}
                  />
                ))}
              </OpMore>
            </OpPanel>
          )}
        </div>

        {!customer && summary}
      </div>
    </>,
  )
}
