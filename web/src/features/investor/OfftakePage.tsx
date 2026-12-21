/* /investor/offtake — Bao tiêu: nhà đầu tư đặt mua trước cua của chính Lô mình đã góp vốn, rồi theo dõi đơn ngay tại đây.
   Lô đặt được: GET /api/investor/portfolio, số con còn lại: GET /api/batches/{code}/availability. Đơn: GET /api/preorders?kind=Offtake. */
import { ShoppingBag } from '../../shared/ui/icons'
import type { AvailabilityResponse, PortfolioItem } from '../../shared/api/api.gen'
import { OpBadge, OpEmpty, OpHeading, OpPanel, QueryView, formatVnd, label, useGet } from '../../shared/ui/console'
import { preorderRemaining, preorderUnavailable, priceRange } from '../public/batchView'
import { OrdersBoard } from '../customer/MyOrdersPage'
import { batchApi, enc, offtakeLots, usePortfolio } from './investorShared'

function LotRow({ item }: { item: PortfolioItem }) {
  const { batch } = item
  const stock = useGet<AvailabilityResponse>(batchApi(batch.code, 'availability'), undefined, { retry: false })
  const closed = stock.data ? preorderUnavailable(stock.data) : null
  return (
    <li className="inv-offtake-lot">
      <div>
        <b>{batch.title}</b>
        <small>{batch.code}, {label('crabType', batch.crabType)}. Bạn đã góp {formatVnd(item.confirmedAmount)}</small>
      </div>
      <div className="inv-offtake-lot__stock">
        {stock.isPending ? <small>Đang kiểm tra số con còn lại…</small>
          : stock.isError ? <small>Chưa kiểm tra được số con còn lại</small>
            : closed ? <OpBadge>{closed}</OpBadge>
              : <><b className="rd-num">Còn {preorderRemaining(stock.data)} con</b><small>{priceRange(stock.data.specs)}, cọc {stock.data.depositRatePct}%</small></>}
      </div>
      {stock.data && !closed && (
        <a className="rd-btn rd-btn--primary" href={`/investor/offtake/${enc(batch.code)}`} aria-label={`Đặt bao tiêu ${batch.title}`}><ShoppingBag size={17} /> Đặt bao tiêu</a>
      )}
    </li>
  )
}

export default function OfftakePage() {
  const portfolio = usePortfolio()
  return (
    <>
      <OpHeading title="Bao tiêu cua" description="Đặt mua cua trước ở Lô bạn đã góp vốn, khi Lô còn gọi vốn. Tiền cọc không tính vào vốn góp." />
      <OpPanel title="Lô bạn có thể bao tiêu">
        <QueryView query={portfolio}>
          {(data) => {
            const lots = offtakeLots(data.items)
            return lots.length > 0 ? <ul className="inv-offtake-lots">{lots.map((i) => <LotRow key={i.batch.code} item={i} />)}</ul> : (
              <OpEmpty title="Chưa có Lô nào để bao tiêu">
                <p>Góp vốn vào Lô đang gọi vốn để đặt mua cua của Lô đó trước khi Lô mở.</p>
                <a className="rd-btn rd-btn--primary" href="/investor/batches">Xem Lô đang gọi vốn</a>
              </OpEmpty>
            )
          }}
        </QueryView>
      </OpPanel>
      <OrdersBoard empty={<OpEmpty title="Bạn chưa có đơn bao tiêu nào" />} />
    </>
  )
}
