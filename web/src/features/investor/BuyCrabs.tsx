/* Ô bao tiêu ở trang của một Lô: đã góp vốn thì đặt mua trước ngay, chưa góp thì cho biết góp xong mới được đặt.
   Số con còn lại và mức cọc: GET /api/batches/{code}/availability. */
import { ShoppingBag } from '../../shared/ui/icons'
import type { AvailabilityResponse, ExploreBatchResponse } from '../../shared/api/api.gen'
import { OpDl, OpNote, OpPanel, useGet } from '../../shared/ui/console'
import { preorderRemaining, preorderUnavailable } from '../public/batchView'
import { batchApi, enc } from './investorShared'

/** @param invested tôi đã có khoản góp được xác nhận ở Lô này.
    @param hideWhenClosed không hiện gì khi Lô không nhận bao tiêu. */
export function BuyCrabs({ code, batch, invested = false, hideWhenClosed = false, laterHref }: {
  code: string; batch?: ExploreBatchResponse | null; invested?: boolean; hideWhenClosed?: boolean; laterHref?: string
}) {
  const stock = useGet<AvailabilityResponse>(batchApi(code, 'availability'), undefined, { retry: false })
  if (!stock.data) return null
  const closed = preorderUnavailable(stock.data, batch ?? undefined)
  if (closed && hideWhenClosed) return null
  return (
    <OpPanel title="Bao tiêu cua của Lô">
      {closed ? <OpNote tone="info">{closed}</OpNote> : (
        <>
          <OpDl items={[
            { label: 'Còn đặt được', value: `${preorderRemaining(stock.data)} con` },
            ...(stock.data.maxOfftakePct != null && stock.data.maxOfftakePct < 100 ? [{ label: 'Cả Lô nhận tối đa', value: `${stock.data.maxOfftakePct}% số con` }] : []),
            { label: 'Đặt tối thiểu', value: `${stock.data.minOrderCrabs} con` },
            { label: 'Tiền cọc', value: `${stock.data.depositRatePct}%` },
          ]} />
          {invested
            ? (
              <div className="inv-buy-actions">
                <a className="rd-btn rd-btn--primary" href={`/investor/offtake/${enc(code)}`}><ShoppingBag size={17} /> Đặt bao tiêu</a>
                {laterHref && <a className="rd-btn rd-btn--ghost" href={laterHref}>Xong, để sau</a>}
              </div>
            )
            : <p className="rd-muted">Góp vốn vào Lô xong, bạn được đặt mua trước cua của Lô này.</p>}
        </>
      )}
    </OpPanel>
  )
}
