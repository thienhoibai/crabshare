/* /operator/batches — Lô của hộ nuôi (GET /api/operators/me/batches?q=&phase=&batchMode=&page=&pageSize=).
   Mỗi dòng mở trang làm việc của Lô. Người nuôi tạo Lô P; Lô T và Lô A do Admin tạo rồi giao cho trại vận hành. */
import { LayoutGrid, Plus } from '../../shared/ui/icons'
import type { OperatorResponse, PagedResultOfBatchResponse } from '../../shared/api/api.gen'
import {
  OpBadge, OpEmpty, OpHeading, OpPanel, OpRow, OpTabs, Pager, QueryView, SearchBox, Select, StatusBadge, crabImg, formatDate, label, tone, useGet,
  useUrlFilters,
} from '../../shared/ui/console'
import { num } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'

/** Giai đoạn của Lô — mỗi giai đoạn gộp nhiều trạng thái (BatchListQuery.Phase). */
const PHASES = [
  { key: '', label: 'Tất cả' },
  { key: 'Prep', label: 'Chuẩn bị' },
  { key: 'Funding', label: 'Gọi vốn & mua nguồn' },
  { key: 'Farming', label: 'Nuôi & thu hoạch' },
  { key: 'Selling', label: 'Bán & quyết toán' },
  { key: 'Done', label: 'Đã kết thúc' },
] as const
const PAGE_SIZE = 20

export default function OperatorBatches() {
  const filters = useUrlFilters()
  const q = filters.get('q')
  const phase = PHASES.find((p) => p.key === filters.get('phase'))?.key ?? ''
  const batchMode = filters.get('batchMode')
  const operator = useGet<OperatorResponse>('/api/operators/me', undefined, { retry: false })
  const batches = useGet<PagedResultOfBatchResponse>('/api/operators/me/batches', { q, phase, batchMode, page: filters.page, pageSize: PAGE_SIZE })
  const filtered = !!q || !!phase || !!batchMode
  const suspended = operator.data?.status === 'Suspended'

  return (
    <>
      <OpHeading
        eyebrow="Vận hành"
        title="Lô của tôi"
        action={!suspended ? <a className="rd-btn rd-btn--primary" href="/operator/batches/new"><Plus size={16} /> Tạo Lô P</a> : undefined}
      />

      {suspended && operator.data && <SuspendedOperatorBanner operator={operator.data} />}

      <div className="op-toolbar">
        <OpTabs items={PHASES} value={phase} onChange={(k) => filters.set({ phase: k })} label="Lọc theo giai đoạn" />
        <SearchBox label="Tìm Lô" placeholder="Mã hoặc tên Lô" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select value={batchMode} onChange={(e) => filters.set({ batchMode: e.target.value })} aria-label="Lọc theo phương thức">
          <option value="">Mọi phương thức</option>
          {['P', 'T', 'A'].map((m) => <option key={m} value={m}>{label('batchMode', m)}</option>)}
        </Select>
      </div>

      <QueryView query={batches}>
        {(data) => data.items.length === 0 ? (
          <OpEmpty title={filtered ? 'Không có Lô nào khớp bộ lọc' : 'Chưa có Lô nào'} icon={<LayoutGrid size={30} />}>
            {!filtered && !suspended && <a className="op-link" href="/operator/batches/new">Tạo Lô P đầu tiên</a>}
          </OpEmpty>
        ) : (
          <OpPanel className="op-list">
            {data.items.map((b) => (
              <OpRow
                key={b.batchCode}
                href={`/operator/batches/${encodeURIComponent(b.batchCode)}`}
                media={crabImg(b.crabType)}
                title={b.title}
                sub={`${b.batchCode} · ${label('crabType', b.crabType)}`}
                mid={
                  <>
                    <span className="op-inline"><OpBadge tone={tone('batchMode', b.batchMode)}>Lô {b.batchMode}</OpBadge></span>
                    <small>
                      {num(b.fundedQuantity ?? b.plannedQuantity, ' con')}
                      {b.hasHolding ? ` · nuôi ${b.holdingDays ?? '?'} ngày` : ''}
                      {b.expectedReceiptDate ? ` · nhận cua ${formatDate(b.expectedReceiptDate)}` : ''}
                    </small>
                  </>
                }
                end={
                  <>
                    <StatusBadge kind="batch" value={b.status} />
                    {b.status === 'NeedsRevision' && <small className="op-warn">Admin yêu cầu sửa</small>}
                    {b.status === 'Funding' && b.fundingDeadline && <small>Hạn góp vốn {formatDate(b.fundingDeadline)}</small>}
                  </>
                }
              />
            ))}
            <Pager page={data.page} pageSize={PAGE_SIZE} total={data.total} unit="Lô" onChange={(to) => filters.set({ page: to })} />
          </OpPanel>
        )}
      </QueryView>
    </>
  )
}
