/* /customer/deliveries và /investor/deliveries — Giao hàng và nghiệm thu: các chuyến giao của mọi đơn đang chạy, gom theo việc khách cần làm.
   Lấy các đơn đang xử lý từ GET /api/preorders rồi GET /api/preorders/{orderNo}/deliveries của từng đơn đã xác nhận, đang giao hoặc vừa giao xong. */
import { useState } from 'react'
import { PackageCheck, Truck, Wallet } from '../../shared/ui/icons'
import type { PreorderResponse, ShipmentResponse } from '../../shared/api/api.gen'
import {
  OpEmpty, OpError, OpHeading, OpIcon, OpLoading, OpPanel, OpRow, OpTabs, PageTransition, QueryView, StatusBadge, formatDateTime, formatVnd, type Tone,
} from '../../shared/ui/console'
import { shipmentBadge, unpaidReturn } from '../operator/sales/common'
import { DELIVERY_ORDER, awaitingHandover, fmtKg, inReturnWindow, needsBuyer, orderHref, ordersHref, shipmentStage, useDeliveriesOf, useOpenOrders, type ShipmentStage } from './customerData'
import { shortCode } from '../../shared/lib/shortCode'

type Tab = 'todo' | 'moving' | 'done'

const STAGE: Record<ShipmentStage, { text: string; tone: Tone }> = {
  weigh: { text: 'Xe đã tới, chờ bạn nhập số cân', tone: 'danger' },
  reweigh: { text: 'Trại yêu cầu cân lại', tone: 'warn' },
  awaitFarm: { text: 'Đã gửi số cân, chờ trại đồng ý', tone: 'info' },
  accept: { text: 'Chờ bạn xác nhận nghiệm thu', tone: 'gold' },
  pay: { text: 'Chờ trả phần còn lại', tone: 'danger' },
  transit: { text: 'Hàng đang trên đường', tone: 'info' },
  scheduled: { text: 'Đã lên lịch, chưa xuất', tone: 'mute' },
  done: { text: 'Đã nghiệm thu', tone: 'ok' },
  closed: { text: 'Đã đóng', tone: 'mute' },
}

function ShipmentRow({ s }: { s: ShipmentResponse }) {
  const stage = shipmentStage(s)
  const a = s.acceptance
  const receiptReply = stage === 'reweigh' ? s.reviews?.find(r => r.stage === 'Receipt') : undefined
  const crabs = s.lines.reduce((sum, l) => sum + (l.acceptedCrabs ?? l.dispatchedCrabs ?? 0), 0)
  const kg = s.lines.reduce((sum, l) => sum + (l.acceptedKg ?? l.dispatchedKg ?? 0), 0)
  const Icon = stage === 'pay' ? Wallet : stage === 'accept' || stage === 'done' ? PackageCheck : Truck
  return (
    <OpRow
      href={orderHref(s.orderNo, `shipment-${s.shipmentNo}`)}
      media={<OpIcon tone={STAGE[stage].tone}><Icon size={22} /></OpIcon>}
      title={`Đơn ${shortCode(s.orderNo)}`}
      sub={`Chuyến ${shortCode(s.shipmentNo)} · đợt ${s.trancheSeq}`}
      mid={
        <>
          <span>{awaitingHandover(s) ? 'Trả tiền để nhận cua' : STAGE[stage].text}</span>
          <small>
            {stage === 'reweigh' ? (receiptReply?.replyNote || 'Mở chuyến để ghi số cân mới') : stage === 'pay' ? `Hạn trả ${formatDateTime(a?.balanceDueAt)}`
              : stage === 'done' && inReturnWindow(s) ? `Còn gửi được khiếu nại tới ${formatDateTime(s.returnWindowEndsAt)}`
                : s.dispatchedAt ? `Xuất hàng ${formatDateTime(s.dispatchedAt)}` : `Trại dự kiến xuất ${formatDateTime(s.scheduledAt)}`}
          </small>
        </>
      }
      end={
        <>
          <StatusBadge kind="shipment" value={shipmentBadge(unpaidReturn(s) ? 'UnpaidReturn' : s.status, s.arrivedAt, awaitingHandover(s))} />
          <small>{stage === 'pay' ? `Còn phải trả ${formatVnd(a?.balanceDue ?? 0)}` : crabs > 0 ? `${crabs} con · ${fmtKg(kg)}` : 'Chưa cân'}</small>
        </>
      }
    />
  )
}

function Shipments({ orders }: { orders: PreorderResponse[] }) {
  const [selected, setSelected] = useState<Tab | null>(null)
  const queries = useDeliveriesOf(orders.map((o) => o.orderNo))
  if (queries.some((q) => q.isPending)) return <OpLoading label="Đang tải chuyến giao…" />
  const failed = queries.find((q) => q.isError)
  if (failed) return <OpError error={failed.error} onRetry={() => queries.forEach((q) => void q.refetch())} />

  const shipments = queries.flatMap((q) => q.data?.shipments ?? [])
  const groups: Record<Tab, ShipmentResponse[]> = {
    todo: shipments.filter(needsBuyer),
    moving: shipments.filter((s) => ['transit', 'scheduled', 'awaitFarm'].includes(shipmentStage(s))),
    done: shipments.filter((s) => shipmentStage(s) === 'done'),
  }
  const tab = selected ?? (groups.todo.length ? 'todo' : groups.moving.length ? 'moving' : groups.done.length ? 'done' : 'todo')
  const empty: Record<Tab, string> = {
    todo: 'Không có chuyến nào chờ bạn xử lý',
    moving: 'Không có chuyến nào đang giao',
    done: 'Chưa có chuyến nào đã nghiệm thu',
  }
  return (
    <>
      <OpTabs<Tab>
        value={tab}
        onChange={setSelected}
        label="Lọc chuyến giao"
        items={[
          { key: 'todo', label: 'Cần xử lý', count: groups.todo.length },
          { key: 'moving', label: 'Đang giao', count: groups.moving.length },
          { key: 'done', label: 'Đã nghiệm thu' },
        ]}
      />
      <PageTransition key={tab}>
        {groups[tab].length === 0 ? (
          <OpPanel><OpEmpty title={empty[tab]} /></OpPanel>
        ) : (
          <OpPanel className="op-list">{groups[tab].map((s) => <ShipmentRow key={s.shipmentNo} s={s} />)}</OpPanel>
        )}
      </PageTransition>
    </>
  )
}

/** Các chuyến giao của riêng một Lô, dùng trong mục Bao tiêu của trang Lô (nhà đầu tư). */
export function BatchDeliveries({ batchCode }: { batchCode: string }) {
  const orders = useOpenOrders(batchCode)
  return (
    <QueryView query={orders}>
      {(page) => {
        const active = page.items.filter((o) => DELIVERY_ORDER.includes(o.status))
        return active.length === 0 ? null : <><h3 className="rd-h3">Giao hàng và nghiệm thu</h3><Shipments orders={active} /></>
      }}
    </QueryView>
  )
}

export default function DeliveriesPage() {
  const orders = useOpenOrders()
  return (
    <>
      <OpHeading
        title="Giao hàng và nghiệm thu"
      />
      <QueryView query={orders}>
        {(page) => {
          const active = page.items.filter((o) => DELIVERY_ORDER.includes(o.status))
          if (active.length === 0) {
            return (
              <OpPanel>
                <OpEmpty title="Chưa có đơn nào tới bước giao hàng">
                  <a className="rd-btn rd-btn--ghost" href={ordersHref()}>Xem đơn của tôi</a>
                </OpEmpty>
              </OpPanel>
            )
          }
          return <Shipments orders={active} />
        }}
      </QueryView>
    </>
  )
}
