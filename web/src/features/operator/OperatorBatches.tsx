/* /operator/batches — Lô của hộ nuôi (GET /api/operators/me/batches?q=&phase=&batchMode=&page=&pageSize=).
   Mỗi dòng mở trang làm việc của Lô. Người nuôi tạo Lô P; Lô T và Lô A do Admin tạo rồi giao cho trại vận hành.
   Mã Lô chỉ dùng cho đường dẫn, không hiện trên trang: người nuôi nhận ra Lô bằng tên, loại cua, số con và ngày. */
import { LayoutGrid, Plus } from '../../shared/ui/icons'
import type { BatchResponse, OperatorResponse, PagedResultOfBatchResponse } from '../../shared/api/api.gen'
import {
  OpEmpty, OpHeading, OpPanel, OpRow, OpTabs, Pager, QueryView, SearchBox, Select, StatusBadge, crabImg, formatDate, label, tone, useGet,
  useUrlFilters,
} from '../../shared/ui/console'
import { num } from './opA'
import SuspendedOperatorBanner from './SuspendedOperatorBanner'
import './operatorBatches.css'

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

/** Bốn chặng một Lô đi qua, cùng tên với tab lọc; trạng thái của từng chặng khớp BatchListQuery.PhaseStatuses ở backend. */
const STAGES = [
  { label: 'Chuẩn bị', statuses: ['Draft', 'PendingApproval', 'NeedsRevision'] },
  { label: 'Gọi vốn & mua nguồn', statuses: ['Funding', 'Sourcing', 'Stocked'] },
  { label: 'Nuôi & thu hoạch', statuses: ['InProduction', 'Harvesting'] },
  { label: 'Bán & quyết toán', statuses: ['Selling', 'ClosingNoStock', 'Liquidating', 'AwaitingSettlement', 'Settling', 'Settlement'] },
]

/** Thanh bốn chặng: Lô đang ở đâu trên đường từ chuẩn bị tới quyết toán. Lô huỷ, bị từ chối hoặc Lô thử nghiệm không đi đường này. */
function StageTrack({ status }: { status: string }) {
  const closed = status === 'Closed'
  const at = closed ? STAGES.length : STAGES.findIndex((s) => s.statuses.includes(status))
  if (at < 0) return null
  const t = tone('batch', status)
  return (
    <span
      className={`ob-track${t === 'warn' || t === 'danger' ? ` ob-track--${t}` : ''}`}
      role="img"
      aria-label={closed ? 'Đã qua cả 4 giai đoạn' : `Giai đoạn ${at + 1}/${STAGES.length}: ${STAGES[at].label}`}
    >
      {STAGES.map((s, i) => <i key={s.label} className={i < at ? 'is-done' : i === at ? 'is-now' : undefined} />)}
    </span>
  )
}

/** "Cua gạch, 600 con, nuôi 30 ngày"; số và đơn vị không bị ngắt xuống dòng trên điện thoại. */
const summary = (b: BatchResponse) => [
  label('crabType', b.crabType),
  num(b.fundedQuantity ?? b.plannedQuantity, '\u00a0con'),
  b.hasHolding && b.holdingDays ? `nuôi\u00a0${b.holdingDays}\u00a0ngày` : '',
].filter(Boolean).join(', ')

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

      <div className="ob-filters">
        <OpTabs items={PHASES} value={phase} onChange={(k) => filters.set({ phase: k })} label="Lọc theo giai đoạn" />
        <div className="op-toolbar">
          <SearchBox label="Tìm Lô" placeholder="Tìm theo tên Lô" value={q} onSearch={(term) => filters.set({ q: term })} />
          <Select value={batchMode} onChange={(e) => filters.set({ batchMode: e.target.value })} aria-label="Lọc theo phương thức">
            <option value="">Mọi phương thức</option>
            {['P', 'T', 'A'].map((m) => <option key={m} value={m}>{label('batchMode', m)}</option>)}
          </Select>
        </div>
      </div>

      <QueryView query={batches}>
        {(data) => data.items.length === 0 ? (
          <OpEmpty title={filtered ? 'Không có Lô nào khớp bộ lọc' : 'Chưa có Lô nào'} icon={<LayoutGrid size={30} />}>
            {!filtered && !suspended && <a className="op-link" href="/operator/batches/new">Tạo Lô P đầu tiên</a>}
          </OpEmpty>
        ) : (
          <OpPanel className="op-list ob-list">
            {data.items.map((b) => {
              const dropped = b.status === 'Cancelled' || b.status === 'Rejected'
              return (
                <OpRow
                  key={b.batchCode}
                  href={`/operator/batches/${encodeURIComponent(b.batchCode)}`}
                  media={crabImg(b.crabType)}
                  title={b.title}
                  sub={<><span>{summary(b)}</span><span>{label('batchMode', b.batchMode)}</span></>}
                  mid={
                    <>
                      <StageTrack status={b.status} />
                      <StatusBadge kind="batch" value={b.status} />
                    </>
                  }
                  end={
                    <>
                      {b.status === 'NeedsRevision' && <small className="op-warn">Admin yêu cầu sửa</small>}
                      {b.status === 'Funding' && b.fundingDeadline && <small>Hạn góp vốn <b>{formatDate(b.fundingDeadline)}</b></small>}
                      {!dropped && b.expectedReceiptDate && <small>Nhận cua <b>{formatDate(b.expectedReceiptDate)}</b></small>}
                    </>
                  }
                />
              )
            })}
            <Pager page={data.page} pageSize={PAGE_SIZE} total={data.total} unit="Lô" onChange={(to) => filters.set({ page: to })} />
          </OpPanel>
        )}
      </QueryView>
    </>
  )
}
