/* /admin/claims — Khiếu nại và trả hàng của mọi Lô (GET /api/admin/claims?q=&group=&page=). Admin quyết định cuối khi người nuôi quá hạn phản hồi
   hoặc khách không đồng ý với phản hồi (BR-174). Mới nhất trước. */
import type { ClaimPage } from '../../../shared/api/api.gen'
import {
  OpBadge, OpHeading, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, StatusBadge, formatDateTime, formatVnd, label, useGet, useUrlFilters,
} from '../../../shared/ui/console'
import { useSpecName } from '../../../shared/api/useSizeName'
import EscalatedReturns from './EscalatedReturns'
import { Cell, formatKg, isPast, needsAdmin } from './shared'
import { shortCode } from '../../../shared/lib/shortCode'

type Tab = 'waiting' | 'running' | 'closed' | 'all'

/** Nhóm khiếu nại mà máy chủ lọc cho từng mục. */
const GROUPS: Record<Tab, string> = { waiting: 'Waiting', running: 'Running', closed: 'Closed', all: '' }

const EMPTY: Record<Tab, string> = {
  waiting: 'Không có khiếu nại nào chờ bạn quyết định',
  running: 'Không có khiếu nại nào đang xử lý',
  closed: 'Chưa có khiếu nại nào đã chốt',
  all: 'Chưa có khiếu nại nào',
}

export default function ClaimsPage() {
  const filters = useUrlFilters()
  const tab: Tab = filters.get('tab') in GROUPS ? filters.get('tab') as Tab : 'waiting'
  const q = filters.get('q')
  const claims = useGet<ClaimPage>('/api/admin/claims', { q, group: GROUPS[tab], page: filters.page, pageSize: 20 })
  const { specName } = useSpecName()

  return (
    <>
      <OpHeading eyebrow="Chất lượng" title="Khiếu nại chờ quyết định" />
      <EscalatedReturns />
      <OpTabs
        value={tab}
        onChange={(key) => filters.set({ tab: key === 'waiting' ? null : key })}
        items={[
          { key: 'waiting', label: 'Chờ quyết định', count: claims.data?.waiting },
          { key: 'running', label: 'Đang xử lý', count: claims.data?.running },
          { key: 'closed', label: 'Đã chốt' },
          { key: 'all', label: 'Tất cả' },
        ]}
      />
      <div className="op-toolbar">
        <SearchBox label="Tìm khiếu nại" placeholder="Tên Lô hoặc hộ nuôi" value={q} onSearch={(term) => filters.set({ q: term })} />
      </div>
      <QueryView query={claims}>
        {(page) => (
          <OpPanel>
            <OpTable
              rows={page.items}
              rowKey={(c) => c.claimNo}
              empty={q ? 'Không có khiếu nại nào khớp' : EMPTY[tab]}
              columns={[
                { key: 'no', header: 'Khiếu nại', cell: (c) => <Cell main={<b>{label('issueType', c.issueType)}</b>} sub={`${label('claimType', c.claimType)} · ${shortCode(c.claimNo)}`} /> },
                { key: 'order', header: 'Đơn', cell: (c) => <Cell main={shortCode(c.orderNo)} sub={specName(c.specCode)} /> },
                {
                  key: 'affected', header: 'Bị ảnh hưởng', num: true,
                  cell: (c) => [c.affectedCrabs !== null ? `${c.affectedCrabs} con` : null, c.affectedKg !== null ? formatKg(c.affectedKg) : null].filter(Boolean).join(' · '),
                },
                { key: 'created', header: 'Gửi lúc', cell: (c) => formatDateTime(c.createdAt) },
                {
                  key: 'status', header: 'Trạng thái',
                  cell: (c) => (
                    <Cell
                      main={
                        <span className="op-inline">
                          <StatusBadge kind="claim" value={c.status} />
                          {c.status === 'Open' && isPast(c.responseDueAt) && <OpBadge tone="danger">Quá hạn phản hồi</OpBadge>}
                        </span>
                      }
                      sub={c.refundAmount ? `Hoàn ${formatVnd(c.refundAmount)}` : undefined}
                    />
                  ),
                },
                {
                  key: 'go', header: '',
                  cell: (c) => (needsAdmin(c)
                    ? <a className="rd-btn rd-btn--primary rd-btn--sm" href={`/admin/claims/${encodeURIComponent(c.claimNo)}`}>Quyết định</a>
                    : <a className="op-link" href={`/admin/claims/${encodeURIComponent(c.claimNo)}`}>Xem</a>),
                },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>
    </>
  )
}
