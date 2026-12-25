/* /operator/preorders — Đơn đặt trước của hộ nuôi. Lập chuyến giao ở mục giao hàng của từng Lô. */
import type { OperatorOrderPage } from '../../../shared/api/api.gen'
import { DateRange, OpBtn, OpFacts, OpHeading, OpPanel, Pager, QueryView, SearchBox, Select, formatVnd, label, useGet, useUrlFilters } from '../../../shared/ui/console'
import { PreorderTable } from './PreorderTable'
import { isOpened, useMyBatches } from './common'

const STATUSES = ['PendingDeposit', 'Deposited', 'Confirmed', 'Delivering', 'Delivered', 'Completed', 'CancelRequested', 'Cancelled', 'Forfeited', 'Refunded']

export default function PreordersPage() {
  const filters = useUrlFilters()
  const batchCode = filters.get('batchCode')
  const status = filters.get('status')
  const q = filters.get('q')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || batchCode || status || from || to)
  const batches = useMyBatches()
  const orders = useGet<OperatorOrderPage>('/api/operators/me/preorders', { q, batchCode, status, from, to, page: filters.page, pageSize: 20 })

  return (
    <>
      <OpHeading eyebrow="Bán và giao" title="Đơn đặt trước" description="Chọn đơn để xem địa chỉ nhận, khoảng cách và lịch giao." />

      <QueryView query={orders}>
        {({ items, summary, page, pageSize, total }) => (
          <>
            <OpFacts items={[
              { label: 'Số đơn', value: summary.orderCount },
              { label: 'Đang giữ hàng', value: `${summary.holdingCount} đơn`, tone: 'info' },
              { label: 'Số con đang giữ', value: `${summary.holdingCrabs} con` },
              { label: 'Giá trị ước tính', value: formatVnd(summary.holdingValue) },
            ]} />
            <div className="op-toolbar">
              <SearchBox label="Tìm đơn đặt trước" placeholder="Người nhận, số điện thoại, tên Lô hoặc mã đơn" value={q} onSearch={(term) => filters.set({ q: term })} />
              <Select value={batchCode} onChange={(e) => filters.set({ batchCode: e.target.value })} aria-label="Lọc theo Lô">
                <option value="">Tất cả Lô</option>
                {(batches.data?.items ?? []).filter((b) => isOpened(b.status)).map((b) => <option key={b.batchCode} value={b.batchCode}>{b.batchCode} · {b.title}</option>)}
              </Select>
              <Select value={status} onChange={(e) => filters.set({ status: e.target.value })} aria-label="Lọc theo trạng thái đơn">
                <option value="">Mọi trạng thái</option>
                {STATUSES.map((s) => <option key={s} value={s}>{label('order', s)}</option>)}
              </Select>
              <DateRange label="Ngày đặt" from={from} to={to} onChange={filters.set} />
              {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, batchCode: null, status: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
            </div>
            <OpPanel>
              <PreorderTable rows={items} showBatch empty={filtered ? 'Không có đơn nào khớp bộ lọc' : 'Chưa có khách đặt trước'} />
              <Pager page={page} pageSize={pageSize} total={total} onChange={(to) => filters.set({ page: to })} />
            </OpPanel>
          </>
        )}
      </QueryView>
    </>
  )
}
