/* /customer — Đơn của khách và việc cần xử lý. */
import { useState, type ReactNode } from 'react'
import { ChevronLeft, ChevronRight, ShoppingBag } from '../../shared/ui/icons'
import type { PreorderLineResponse, PreorderResponse } from '../../shared/api/api.gen'
import {
  Money, OpBadge, OpEmpty, OpHeading, OpPanel, OpTabs, QueryView, StatusBadge, formatDate, label,
} from '../../shared/ui/console'
import { useSpecName } from '../../shared/api/useSizeName'
import { CustomerTasks } from './CustomerTasks'
import { OPEN_ORDER, customerOrderStatus, depositHoldExpired, depositState, resaleHoldExpired, resalePaymentLabel, nextTranche, orderHref, useMyOrders } from './customerData'

type Filter = 'open' | 'closed' | 'all'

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
    : lost ? { title: DEPOSIT_TITLE.Forfeited, value: lost }
      : { title: lost === null && deposit ? DEPOSIT_TITLE[deposit] : 'Tiền cọc', value: order.depositAmount }
  const direct = order.isPrepaidResale
  const customStatus = expired ? 'Hết hạn đặt cọc' : customerOrderStatus(order)
  const status = customStatus ?? label('order', order.status)
  return (
    <li>
      <a className="customer-order-row" href={orderHref(order.orderNo)} aria-label={`Xem đơn ${order.orderNo}, ${status}`}>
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
            <small>{direct ? 'Mua trực tiếp' : order.isWholesale ? 'Mua sỉ' : 'Bao tiêu'} · Mã đơn {order.orderNo}</small>
          </div>
        </div>
        <dl className="customer-order-row__facts">
          <div><dt>{direct ? 'Giá sau giảm 20%' : 'Tạm tính'}</dt><dd><Money value={order.estimatedValue} /></dd></div>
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

/** Danh sách đơn, dùng chung với mục Bao tiêu của cổng nhà đầu tư. */
export function OrdersBoard({ empty, batchCode }: { empty: ReactNode; batchCode?: string }) {
  const [page, setPage] = useState(1)
  const [picked, setPicked] = useState<Filter | null>(null)
  const orders = useMyOrders(page)

  return (
      <QueryView query={orders}>
        {(data) => {
          const items = batchCode ? data.items.filter(o => o.batchCode === batchCode) : data.items
          if (items.length === 0) {
            return empty ? <OpPanel>{empty}</OpPanel> : null
          }
          const isOpen = (o: PreorderResponse) => !!o.unpaidDebt || (OPEN_ORDER.includes(o.status) && !resaleHoldExpired(o))
          const open = items.filter(isOpen)
          const closed = items.filter(o => !isOpen(o))
          const filter = picked ?? (open.length > 0 ? 'open' : 'all')
          const rows = filter === 'open' ? open : filter === 'closed' ? closed : items
          const pages = batchCode ? 1 : Math.ceil(data.total / data.pageSize)
          return (
            <>
              <CustomerTasks orders={items} />
              <OpTabs<Filter>
                value={filter}
                onChange={setPicked}
                label="Lọc đơn hàng"
                items={[
                  { key: 'open', label: 'Đang xử lý', count: open.length },
                  { key: 'closed', label: 'Đã xong', count: closed.length },
                  { key: 'all', label: 'Tất cả' },
                ]}
              />
              <OpPanel title="Danh sách đơn">
                {rows.length > 0 ? <ul className="customer-order-list">{rows.map((order) => <OrderRow key={order.orderNo} order={order} />)}</ul>
                  : <OpEmpty title="Không có đơn nào ở mục này" />}
                {pages > 1 && (
                  <div className="op-pager">
                    <span>Trang {data.page} / {pages} · {data.total} đơn</span>
                    <div>
                      <button type="button" className="rd-iconbtn" aria-label="Trang trước" disabled={data.page <= 1} onClick={() => setPage(data.page - 1)}><ChevronLeft size={18} /></button>
                      <button type="button" className="rd-iconbtn" aria-label="Trang sau" disabled={data.page >= pages} onClick={() => setPage(data.page + 1)}><ChevronRight size={18} /></button>
                    </div>
                  </div>
                )}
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
