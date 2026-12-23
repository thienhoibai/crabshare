/* /operator/notifications — Nhà đầu tư ký hợp đồng vào Lô của trại (GET /api/operators/me/notifications). Chuông ở thanh trên dẫn tới đây. */
import { useEffect, useState } from 'react'
import { BellRing, ChevronLeft, ChevronRight, FileSignature } from '../../shared/ui/icons'
import type { OperatorNotificationPage } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import { markNoticesSeen, readNoticesSeen } from '../../shared/lib/noticesSeen'
import { OpBadge, OpEmpty, OpHeading, OpIcon, OpPanel, OpRow, QueryView, formatDateTime, useGet } from '../../shared/ui/console'

const PAGE_SIZE = 20

export default function OperatorNotifications() {
  const userId = useAuthStore((s) => s.user?.userId)
  const [seen] = useState(() => readNoticesSeen(userId))
  const [page, setPage] = useState(1)
  const feed = useGet<OperatorNotificationPage>('/api/operators/me/notifications', { page, pageSize: PAGE_SIZE })
  const asOf = feed.data?.asOf
  useEffect(() => { if (asOf) markNoticesSeen(userId, asOf) }, [asOf, userId])

  return (
    <>
      <OpHeading title="Thông báo" description="Nhà đầu tư ký hợp đồng góp vốn vào lô của bạn." />
      <QueryView query={feed}>
        {(data) => {
          if (data.total === 0) return <OpPanel><OpEmpty title="Chưa có nhà đầu tư nào ký hợp đồng" icon={<BellRing size={30} />} /></OpPanel>
          const pages = Math.ceil(data.total / data.pageSize)
          return (
            <OpPanel>
              {data.items.map((n) => (
                <OpRow
                  key={n.id}
                  href={`/operator/contract?id=${n.contractId}`}
                  media={<OpIcon tone={n.awaitsFarm ? 'warn' : 'ok'}><FileSignature size={22} /></OpIcon>}
                  title={n.title}
                  sub={`Lô ${n.batchCode}`}
                  mid={<span>{n.body}</span>}
                  end={(
                    <>
                      {n.awaitsFarm ? <OpBadge tone="warn">Chờ chủ trại ký</OpBadge> : <OpBadge tone="ok">Đủ chữ ký</OpBadge>}
                      <small>{seen && new Date(n.at) > new Date(seen) ? 'Mới · ' : ''}{formatDateTime(n.at)}</small>
                    </>
                  )}
                />
              ))}
              {pages > 1 && (
                <div className="op-pager">
                  <span>Trang {data.page} / {pages} · {data.total} thông báo</span>
                  <div>
                    <button type="button" className="rd-iconbtn" aria-label="Trang trước" disabled={data.page <= 1} onClick={() => setPage(data.page - 1)}><ChevronLeft size={18} /></button>
                    <button type="button" className="rd-iconbtn" aria-label="Trang sau" disabled={data.page >= pages} onClick={() => setPage(data.page + 1)}><ChevronRight size={18} /></button>
                  </div>
                </div>
              )}
            </OpPanel>
          )
        }}
      </QueryView>
    </>
  )
}
