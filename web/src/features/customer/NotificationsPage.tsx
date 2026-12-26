/* /customer/notifications — Việc cần làm lấy từ đơn và chuyến giao. Thông báo góp vốn dùng API riêng khi có vai trò nhà đầu tư. */
import { useState } from 'react'
import { BellRing } from '../../shared/ui/icons'
import type { NotificationPage } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { Money, OpEmpty, OpHeading, OpIcon, OpPanel, OpRow, Pager, QueryView, formatDateTime, useGet } from '../../shared/ui/console'
import { CustomerTasks } from './CustomerTasks'
import { useOpenOrders } from './customerData'
import { LotName } from '../../shared/lots/lots'

const PAGE_SIZE = 20

export default function NotificationsPage() {
  const isInvestor = useAuthStore((s) => !!s.user?.roles.includes('Investor'))
  const [page, setPage] = useState(1)
  const orders = useOpenOrders()
  const notifications = useGet<NotificationPage>(isInvestor ? '/api/me/notifications' : null, { page, pageSize: PAGE_SIZE })

  return (
    <>
      <OpHeading title="Thông báo" />
      <QueryView query={orders}>{(data) => <CustomerTasks orders={data.items} showEmpty />}</QueryView>
      {isInvestor && (
        <QueryView query={notifications}>
          {(data) => {
            if (data.total === 0) return <OpPanel title="Thông báo góp vốn"><OpEmpty title="Chưa có thông báo góp vốn" icon={<BellRing size={30} />} /></OpPanel>
            return (
              <OpPanel title="Thông báo góp vốn">
                {data.items.map((n) => (
                  <OpRow
                    key={n.id}
                    href={`/batches/${encodeURIComponent(n.batchCode)}`}
                    media={<OpIcon tone="gold"><BellRing size={22} /></OpIcon>}
                    title={n.title}
                    sub={<LotName code={n.batchCode} />}
                    mid={<span>{n.body}</span>}
                    end={<>{n.amount !== null && <Money value={n.amount} />}<small>{formatDateTime(n.at)}</small></>}
                  />
                ))}
                <Pager page={data.page} pageSize={data.pageSize} total={data.total} unit="thông báo" onChange={setPage} />
              </OpPanel>
            )
          }}
        </QueryView>
      )}
    </>
  )
}
