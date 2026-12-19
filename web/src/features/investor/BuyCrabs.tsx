/* Lối mua cua của Lô ngay trong cổng nhà đầu tư. Đơn đặt theo luồng đặt trước của cổng khách hàng (/customer/preorders/{code}),
   nên chỉ hiện với tài khoản có vai trò Khách hàng. Số con còn lại và mức cọc: GET /api/batches/{code}/availability. */
import { ShoppingBag } from '../../shared/ui/icons'
import type { AvailabilityResponse, ExploreBatchResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { OpDl, OpNote, OpPanel, useGet } from '../../shared/ui/console'
import { preorderRemaining, preorderUnavailable } from '../public/batchView'
import { batchApi, enc } from './investorShared'

/** @param hideWhenClosed không hiện gì khi Lô không nhận đặt mua, dùng ở trang Lô đã góp. */
export function BuyCrabs({ code, batch, hideWhenClosed = false }: { code: string; batch?: ExploreBatchResponse | null; hideWhenClosed?: boolean }) {
  const canBuy = useAuthStore((s) => !!s.user?.roles.includes('Customer'))
  const stock = useGet<AvailabilityResponse>(canBuy ? batchApi(code, 'availability') : null, undefined, { retry: false })
  if (!canBuy || !stock.data) return null
  const closed = preorderUnavailable(stock.data, batch ?? undefined)
  if (closed && hideWhenClosed) return null
  return (
    <OpPanel title="Mua cua của Lô">
      {closed ? <OpNote tone="info">{closed}</OpNote> : (
        <>
          <OpDl items={[
            { label: 'Còn đặt được', value: `${preorderRemaining(stock.data)} con` },
            { label: 'Đặt tối thiểu', value: `${stock.data.minOrderCrabs} con` },
            { label: 'Tiền cọc', value: `${stock.data.depositRatePct}%` },
          ]} />
          <a className="rd-btn rd-btn--dark rd-btn--block" href={`/customer/preorders/${enc(code)}`}><ShoppingBag size={17} /> Đặt mua cua</a>
        </>
      )}
    </OpPanel>
  )
}
