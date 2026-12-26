/* /customer — Đơn của khách và việc cần xử lý. */
import { useState, type ReactNode } from 'react'
import { ShoppingBag } from '../../shared/ui/icons'
import type { PreorderLineResponse, PreorderResponse } from '../../shared/api/api.gen'
import {
  DateRange, Money, OpBadge, OpBtn, OpEmpty, OpHeading, OpPanel, OpTabs, Pager, QueryView, SearchBox, StatusBadge, formatDate, label, useUrlFilters,
} from '../../shared/ui/console'
import { useSpecName } from '../../shared/api/useSizeName'
import { CustomerTasks } from './CustomerTasks'
import { customerOrderStatus, depositHoldExpired, depositState, resalePaymentLabel, nextTranche, orderHref, useMyOrders, useOpenOrders } from './customerData'
import { shortCode } from '../../shared/lib/shortCode'

type Filter = 'open' | 'closed' | 'all'
const STATES = { open: 'Open', closed: 'Closed', all: '' } as const

/** Tên dòng tiền cọc theo trạng thái cọc, để khách đọc là hiểu, không cần thêm nhãn màu. */
const DEPOSIT_TITLE: Record<string, string> = {
  Pending: 'Cần chuyển cọc',
  Held: 'Đã cọc',
  Applied: 'Cọc đã trừ vào tiền hàng',
  Forfeited: 'Mất cọc',
  Refunded: 'Đã hoàn cọc',
}

/** Khách đặt theo con hay theo kg thì hiện đúng như vậy. */
const lineQty = (line: PreorderLineResponse) =>
  line.mode === 'ByKg' && line.qtyKg != null ? `${new Intl.NumberFormat('vi-VN').format(line.qtyKg)} kg` : `${line.qtyCrabs ?? line.convertedCrabs} con`

function OrderRow({ order }: { order: PreorderResponse }) {
  const { specName } = useSpecName()
  const next = nextTranche(order)
  const expired = depositHoldExpired(order)
  const deposit = expired ? null : depositState(order)
  // Đơn đóng sau khi đã nhận cua: cọc đã trừ vào tiền hàng, chỉ phần chưa dùng (nếu có) mới mất.
  const lost = order.status === 'Forfeited' ? order.cancellationDepositLoss ?? order.depositAmount : null
  const money = order.unpaidDebt ? { title: 'Còn nợ', value: order.unpaidDebt }
    : lost ? { title: order.isPrepaidResale || order.depositRatePct >= 100 ? 'Tiền bị trừ' : DEPOSIT_TITLE.Forfeited, value: lost }
      : { title: lost === null && deposit ? DEPOSIT_TITLE[deposit] : 'Tiền cọc', value: order.depositAmount }
  const direct = order.isPrepaidResale
  const customStatus = expired ? 'Hết hạn đặt cọc' : customerOrderStatus(order)
  const status = customStatus ?? label('order', order.status)
  return (
    <li>
      <a className="customer-order-row" href={orderHref(order.orderNo)} aria-label={`Xem đơn ${shortCode(order.orderNo)}, ${status}`}>
        {/* Dòng đầu là hàng khách mua và số lượng; dưới là tên Lô và nơi giao (không hiện mã Lô); một nhãn trạng thái, mã đơn để nhỏ cạnh nhãn. */}
        <div className="customer-order-row__head">
          {order.lines.length > 0 ? (
            <ul className="customer-order-row__goods">
              {order.lines.map((line) => <li key={line.lineId}><b>{specName(line.specCode, line.specName)}</b><span>{lineQty(line)}</span></li>)}
            </ul>
          ) : <b>{order.convertedCrabs} con</b>}
          {order.batchTitle && <small><span>Lô</span> {order.batchTitle}</small>}
          {order.deliveryAddress && <small><span>Giao tới</span> {order.deliveryAddress}</small>}
          <div className="customer-order-row__state">
            {customStatus ? <OpBadge tone={order.unpaidDebt ? 'danger' : direct && order.status === 'Confirmed' ? 'info' : 'mute'}>{status}</OpBadge> : <StatusBadge kind="order" value={order.status} />}
            <small>{direct ? 'Mua trực tiếp' : order.isWholesale ? 'Mua sỉ' : 'Bao tiêu'} · Mã đơn {shortCode(order.orderNo)}</small>
          </div>
        </div>
        <dl className="customer-order-row__facts">
          <div><dt>{direct ? 'Tổng tiền' : 'Tạm tính'}</dt><dd><Money value={order.estimatedValue} /></dd></div>
          {direct ? (
            <div><dt>Thanh toán</dt><dd>{resalePaymentLabel(order)}</dd></div>
          ) : (
            <div><dt>{money.title}</dt><dd><Money value={money.value} /></dd></div>
          )}
          <div>
            <dt>{next ? `Giao đợt ${next.seq}` : 'Lịch giao'}</dt>
            <dd>
              {next ? formatDate(next.dueDate) : order.tranches.some((t) => t.status === 'Completed') ? 'Đã giao' : 'Chưa có'}
              {next && next.status !== 'Planned' && <small>{label('deliveryTranche', next.status)}</small>}
            </dd>
          </div>
        </dl>
      </a>
    </li>
  )
}

/** Danh sách đơn, dùng chung với mục Bao tiêu của cổng nhà đầu tư (đơn của một Lô: ít dòng nên không cần ô tìm). */
export function OrdersBoard({ empty, batchCode }: { empty: ReactNode; batchCode?: string }) {
  const filters = useUrlFilters()
  const q = batchCode ? '' : filters.get('q')
  const from = batchCode ? '' : filters.get('from')
  const to = batchCode ? '' : filters.get('to')
  const filtered = !!(q || from || to)
  // Mở sẵn mục đang xử lý; máy chủ báo mục đó hết đơn thì mở mục Tất cả.
  const [idle, setIdle] = useState(false)
  const filter: Filter = filters.get('state') in STATES ? filters.get('state') as Filter : idle ? 'all' : 'open'
  const orders = useMyOrders({ state: STATES[filter], batchCode, q, from, to, page: filters.page })
  if (!idle && orders.data?.open === 0) setIdle(true)
  // Việc cần làm tính trên mọi đơn đang xử lý, không riêng trang đang xem.
  const running = useOpenOrders(batchCode)

  return (
      <QueryView query={orders}>
        {({ items, page, pageSize, total, open, closed }) => {
          if (open + closed === 0) {
            return empty ? <OpPanel>{empty}</OpPanel> : null
          }
          return (
            <>
              <CustomerTasks orders={running.data?.items ?? []} />
              <OpTabs<Filter>
                value={filter}
                onChange={(key) => filters.set({ state: key })}
                label="Lọc đơn hàng"
                items={[
                  { key: 'open', label: 'Đang xử lý', count: open },
                  { key: 'closed', label: 'Đã xong', count: closed },
                  { key: 'all', label: 'Tất cả' },
                ]}
              />
              {!batchCode && (
                <div className="op-toolbar">
                  <SearchBox label="Tìm đơn" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
                  <DateRange label="Ngày đặt" from={from} to={to} onChange={filters.set} />
                  {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
                </div>
              )}
              <OpPanel title="Danh sách đơn">
                {items.length > 0 ? <ul className="customer-order-list">{items.map((order) => <OrderRow key={order.orderNo} order={order} />)}</ul>
                  : <OpEmpty title={filtered ? 'Không có đơn nào khớp' : 'Không có đơn nào ở mục này'} />}
                <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
              </OpPanel>
            </>
          )
        }}
      </QueryView>
  )
}

export default function MyOrdersPage() {
  const buy = <a className="rd-btn rd-btn--primary" href="/customer/direct-sales"><ShoppingBag size={17} /> Xem cua đang bán</a>
  return (
    <>
      <OpHeading title="Đơn của tôi" action={buy} />
      <OrdersBoard empty={<OpEmpty title="Bạn chưa có đơn hàng nào" />} />
    </>
  )
}
