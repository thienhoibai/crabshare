/* /admin/batches — Mọi Lô của nền tảng: lọc theo trạng thái, phương thức, loại cua và ngày nhận cua, mở trang xét duyệt của từng Lô.
   GET /api/admin/batches?q=&status=&batchMode=&crabType=&from=&to=&page=. Lô T và Lô A do Quản trị tạo ở /admin/batches/new. */
import { useNavigate } from 'react-router'
import { Plus } from '../../shared/ui/icons'
import {
  DateRange, Money, OpBtn, OpHeading, OpPanel, OpTable, Pager, QueryView, SearchBox, Select, StatusBadge, formatDate, label, options, useGet, useUrlFilters,
} from '../../shared/ui/console'
import type { AdminBatchPage } from './adminPartA'

/** Các trạng thái để lọc; Settling gồm cả mã cũ Settlement vì cùng là "Đang quyết toán". */
const BATCH_STATUS_FILTERS = [
  'PendingApproval', 'Draft', 'NeedsRevision', 'Rejected', 'Funding', 'Sourcing', 'Stocked', 'InProduction', 'Harvesting', 'Selling', 'Liquidating',
  'ClosingNoStock', 'AwaitingSettlement', 'Settling', 'Closed', 'Cancelled',
]
/** Loại cua nuôi được trong Lô; cua lột không thuộc danh mục này. */
const CRAB_TYPES = ['FatteningMudCrab', 'RoeCrab', 'YoungFemaleCrab', 'OilRoeCrab']

export default function AdminBatches() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const picked = filters.get('status') === 'Settlement' ? 'Settling' : filters.get('status')
  const status = BATCH_STATUS_FILTERS.includes(picked) ? picked : ''
  const batchMode = ['P', 'T', 'A'].includes(filters.get('batchMode')) ? filters.get('batchMode') : ''
  const crabType = CRAB_TYPES.includes(filters.get('crabType')) ? filters.get('crabType') : ''
  const q = filters.get('q')
  const from = filters.get('from')
  const to = filters.get('to')
  const filtered = !!(q || status || batchMode || crabType || from || to)
  const list = useGet<AdminBatchPage>('/api/admin/batches', { q, status, batchMode, crabType, from, to, page: filters.page, pageSize: 20 })

  return (
    <>
      <OpHeading
        eyebrow="Lô"
        title="Duyệt và tạo Lô"
        action={<a className="rd-btn rd-btn--primary" href="/admin/batches/new"><Plus size={17} /> Tạo Lô T hoặc A</a>}
      />
      <div className="op-toolbar">
        <SearchBox label="Tìm Lô" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select aria-label="Trạng thái" value={status} onChange={(e) => filters.set({ status: e.target.value })}>
          <option value="">Mọi trạng thái</option>
          {BATCH_STATUS_FILTERS.map((s) => <option key={s} value={s}>{label('batch', s)}</option>)}
        </Select>
        <Select aria-label="Phương thức" value={batchMode} onChange={(e) => filters.set({ batchMode: e.target.value })}>
          <option value="">Mọi phương thức</option>
          {options('batchMode').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Loại cua" value={crabType} onChange={(e) => filters.set({ crabType: e.target.value })}>
          <option value="">Mọi loại cua</option>
          {CRAB_TYPES.map((t) => <option key={t} value={t}>{label('crabType', t)}</option>)}
        </Select>
        <DateRange label="Ngày nhận cua" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => filters.set({ q: null, status: null, batchMode: null, crabType: null, from: null, to: null })}>Bỏ lọc</OpBtn>}
      </div>

      <OpPanel>
        <QueryView query={list}>
          {(page) => (
            <>
              <OpTable
                rows={page.items}
                rowKey={(r) => r.batch.batchCode}
                empty={status === 'PendingApproval' && !(q || batchMode || crabType || from || to) ? 'Không có Lô nào chờ duyệt' : 'Không có Lô nào khớp'}
                onRowClick={(r) => navigate(`/admin/batches/${encodeURIComponent(r.batch.batchCode)}`)}
                columns={[
                  { key: 'code', header: 'Lô', cell: (r) => <><b>{r.batch.title}</b><br /><small className="rd-muted"><span className="op-mono">{r.batch.batchCode}</span> · {label('crabType', r.batch.crabType)} · {r.operatorName}</small></> },
                  { key: 'mode', header: 'Phương thức', cell: ({ batch: b }) => <StatusBadge kind="batchMode" value={b.batchMode} /> },
                  { key: 'status', header: 'Trạng thái', cell: ({ batch: b }) => <StatusBadge kind="batch" value={b.status} /> },
                  {
                    key: 'size', header: 'Quy mô', num: true,
                    cell: ({ batch: b }) => <>{b.plannedQuantity} con{b.batchMode === 'P' ? <><br /><small className="rd-muted"><Money value={b.targetCapital} /></small></> : null}</>,
                  },
                  { key: 'deadline', header: 'Hạn', cell: ({ batch: b }) => formatDate(b.batchMode === 'P' ? b.fundingDeadline : b.preorderDeadline) || '—' },
                ]}
              />
              <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
            </>
          )}
        </QueryView>
      </OpPanel>
    </>
  )
}
