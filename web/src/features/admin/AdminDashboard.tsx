/* /admin — Bảng điều khiển của Quản trị.
   Ưu tiên 4 thẻ duyệt & xử lý cố định (Duyệt hộ nuôi, Duyệt Lô, Giải ngân & Quyết toán, Cảnh báo & Khiếu nại),
   tiếp theo là 4 chỉ số tổng quan gọn gàng; biểu đồ và bảng CSV theo kỳ gấp lại ở dưới. */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { AlertTriangle, ArrowRight, BellRing, Download, HandCoins, LayoutGrid, Plus, Sprout } from '../../shared/ui/icons'
import { Bar, BarChart, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import type {
  AdminDashboardResponse,
  AdminSettlementPage,
  ClaimPage,
  PagedResultOfAdminKycResponse,
  PagedResultOfAdminOperatorResponse,
  PagedResultOfPartySummaryResponse,
  TranchePage,
} from '../../shared/api/api.gen'
import {
  Input,
  Money,
  OpBtn,
  OpHeading,
  OpMore,
  OpNote,
  OpPanel,
  OpTable,
  OpTabs,
  QueryView,
  StatusBadge,
  formatDate,
  formatDateTime,
  formatVnd,
  label,
  openFile,
  useGet,
} from '../../shared/ui/console'
import { vnDate } from './adminPartA'
import { LotName } from '../../shared/lots/lots'

const TABLES = [
  { key: 'batches', label: 'Lô' },
  { key: 'capital', label: 'Vốn theo ngày' },
  { key: 'orders', label: 'Đơn' },
  { key: 'payouts', label: 'Lệnh chi trả' },
] as const
type TableKey = (typeof TABLES)[number]['key']

const validRange = (from: string, to: string) => {
  const span = (Date.parse(to) - Date.parse(from)) / 86_400_000
  return !!from && !!to && span >= 0 && span <= 365
}

export default function AdminDashboard() {
  const [from, setFrom] = useState(() => vnDate(-29))
  const [to, setTo] = useState(() => vnDate())
  const valid = validRange(from, to)
  const dash = useGet<AdminDashboardResponse>(valid ? '/api/admin/dashboard' : null, { from, to })

  const parties = useGet<PagedResultOfPartySummaryResponse>('/api/admin/parties', { verificationStatus: 'Pending', pageSize: 1 })
  const farms = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { status: 'Submitted', pageSize: 1 })
  const kyc = useGet<PagedResultOfAdminKycResponse>('/api/admin/kyc-checks', { pageSize: 1 })
  const tranches = useGet<TranchePage>('/api/admin/tranches', { pageSize: 1 })
  const settlements = useGet<AdminSettlementPage>('/api/admin/settlements', { pageSize: 1 })
  const claims = useGet<ClaimPage>('/api/admin/claims', { status: 'Escalated', pageSize: 1 })
  const returns = useGet<unknown[]>('/api/admin/shipment-returns')

  const farmCount = farms.data?.total ?? 0
  const pendingBatches = dash.data?.batchesByStatus.find((s) => s.status === 'PendingApproval')?.count ?? 0
  const trancheCount = tranches.data?.total ?? 0
  const openSettlements = settlements.data?.settling ?? 0
  const financeCount = trancheCount + openSettlements
  const alertCount = dash.data?.escalatedAlerts ?? 0
  const claimCount = claims.data?.total ?? 0
  const returnCount = returns.data?.length ?? 0
  const issueCount = alertCount + claimCount + returnCount

  const extraPendingParties = Math.max(0, (parties.data?.total ?? 0) - farmCount)
  const failedKycCount = kyc.data?.total ?? 0

  const actionCards = [
    {
      title: 'Duyệt hộ nuôi',
      href: '/admin/operators',
      count: farmCount,
      sub: farmCount > 0 ? `${farmCount} hồ sơ đăng ký trại chờ thẩm định` : 'Không có hồ sơ chờ duyệt',
      icon: Sprout,
      danger: false,
    },
    {
      title: 'Duyệt Lô thương mại',
      href: '/admin/batches?status=PendingApproval',
      count: pendingBatches,
      sub: pendingBatches > 0 ? `${pendingBatches} Lô chờ duyệt điều khoản & chi phí` : 'Không có Lô chờ duyệt',
      icon: LayoutGrid,
      danger: false,
    },
    {
      title: 'Giải ngân & Quyết toán',
      href: trancheCount > 0 ? '/admin/tranches' : '/admin/settlements',
      count: financeCount,
      sub: financeCount > 0 ? `${trancheCount} mốc giải ngân · ${openSettlements} quyết toán` : 'Không có khoản chờ xử lý',
      icon: HandCoins,
      danger: false,
    },
    {
      title: 'Cảnh báo & Khiếu nại',
      href: alertCount > 0 && returnCount === 0 ? '/admin/alerts' : '/admin/claims',
      count: issueCount,
      sub: issueCount > 0 ? `${alertCount} cảnh báo chuyển cấp · ${claimCount} khiếu nại${returnCount > 0 ? ` · ${returnCount} yêu cầu trả hàng` : ''}` : 'Không có cảnh báo hay khiếu nại',
      icon: BellRing,
      danger: issueCount > 0,
    },
  ]

  return (
    <>
      <OpHeading
        title="Bảng điều khiển"
        description="Các hồ sơ và nghiệp vụ cần Quản trị viên xét duyệt hôm nay."
        action={
          <a className="rd-btn rd-btn--ghost" href="/admin/batches/new">
            <Plus size={16} aria-hidden="true" /> Tạo lô T/A
          </a>
        }
      />

      <section className="admin-action-grid" aria-label="Hàng việc cần duyệt">
        {actionCards.map(({ title, href, count, sub, icon: Icon, danger }) => (
          <a
            key={title}
            href={href}
            className={`admin-action-card ${count > 0 ? 'is-active' : ''} ${danger ? 'is-danger' : ''}`}
          >
            <div className="admin-action-card__top">
              <span className="admin-action-card__icon"><Icon size={18} aria-hidden="true" /></span>
              <span className="admin-action-card__count">{count}</span>
            </div>
            <b className="admin-action-card__title">{title}</b>
            <span className="admin-action-card__sub">{sub}</span>
            <span className="admin-action-card__link">
              Mở danh sách <ArrowRight size={14} aria-hidden="true" />
            </span>
          </a>
        ))}
      </section>

      {(extraPendingParties > 0 || failedKycCount > 0) && (
        <div className="admin-secondary-queues">
          <span>Xác minh bổ sung:</span>
          {extraPendingParties > 0 && (
            <a className="op-link" href="/admin/parties?verificationStatus=Pending">
              {extraPendingParties} đối tác khác chờ xác minh
            </a>
          )}
          {failedKycCount > 0 && (
            <a className="op-link" href="/admin/users?tab=kyc">
              {failedKycCount} hồ sơ eKYC cần xem lại
            </a>
          )}
        </div>
      )}

      {valid && (
        <QueryView query={dash}>
          {(d) => {
            const totalBatches = d.batchesByStatus.reduce((n, s) => n + s.count, 0)
            return (
              <>
                <section className="admin-kpis" aria-label="Chỉ số tổng quan 30 ngày">
                  <div className="admin-kpi">
                    <span className="admin-kpi__label">Lô trên nền tảng</span>
                    <b className="admin-kpi__value">{totalBatches}</b>
                    <span className="admin-kpi__sub">{pendingBatches} Lô đang chờ duyệt</span>
                  </div>
                  <div className="admin-kpi">
                    <span className="admin-kpi__label">Vốn góp xác nhận ({formatDate(d.from)} – {formatDate(d.to)})</span>
                    <b className="admin-kpi__value"><Money value={d.confirmedCapital} /></b>
                    <span className="admin-kpi__sub">{d.confirmedContributions} khoản góp</span>
                  </div>
                  <div className="admin-kpi">
                    <span className="admin-kpi__label">Doanh thu đơn hoàn tất</span>
                    <b className="admin-kpi__value"><Money value={d.completedOrderRevenue} /></b>
                    <span className="admin-kpi__sub">Trong kỳ đang chọn</span>
                  </div>
                  <div className="admin-kpi">
                    <span className="admin-kpi__label">Đã chi trả nhà đầu tư</span>
                    <b className="admin-kpi__value"><Money value={d.succeededPayoutAmount} /></b>
                    <span className="admin-kpi__sub">Lệnh chi thành công</span>
                  </div>
                </section>

                {d.latestEscalatedAlerts.length > 0 && <DashboardAlerts alerts={d.latestEscalatedAlerts} />}
              </>
            )
          }}
        </QueryView>
      )}

      <OpPanel title="Biểu đồ & Báo cáo theo kỳ">
        <OpMore label="Xem biểu đồ vốn góp, phân bố Lô và xuất CSV">
          <div className="op-toolbar">
            <Input type="date" aria-label="Từ ngày" value={from} max={to} onChange={(e) => setFrom(e.target.value)} />
            <Input type="date" aria-label="Đến ngày" value={to} min={from} onChange={(e) => setTo(e.target.value)} />
          </div>
          {!valid && <OpNote tone="danger">Kỳ báo cáo tối đa 366 ngày, ngày bắt đầu không sau ngày kết thúc.</OpNote>}
          {valid && dash.data && (
            <>
              <DashboardCharts dashboard={dash.data} />
              <PeriodTables d={dash.data} from={from} to={to} />
            </>
          )}
        </OpMore>
      </OpPanel>
    </>
  )
}

function DashboardCharts({ dashboard }: { dashboard: AdminDashboardResponse }) {
  const capital = dashboard.capitalByDay.filter((day) => day.amount > 0)
  const batches = dashboard.batchesByStatus.filter((batch) => batch.count > 0)
  if (capital.length === 0 && batches.length === 0) return null

  const totalBatchCount = Math.max(1, batches.reduce((sum, item) => sum + item.count, 0))
  const barTone = (index: number) => {
    if (index % 3 === 1) return 'admin-status-bars__item--aqua'
    if (index % 3 === 2) return 'admin-status-bars__item--accent'
    return ''
  }

  return (
    <div className="op-grid admin-dashboard__charts">
      {capital.length > 0 && (
        <OpPanel className="op-span-7" title="Vốn góp đã xác nhận theo ngày" subtitle="Đơn vị: đồng (VND)">
          <div className="admin-chart" role="img" aria-label="Biểu đồ vốn góp đã xác nhận theo ngày">
            <ResponsiveContainer width="100%" height="100%">
              <BarChart data={capital} margin={{ top: 8, right: 8, left: -12, bottom: 0 }}>
                <CartesianGrid vertical={false} stroke="var(--line-soft)" />
                <XAxis dataKey="date" tickFormatter={(date) => formatDate(date)} tickLine={false} axisLine={false} minTickGap={28} />
                <YAxis tickFormatter={(amount) => new Intl.NumberFormat('vi-VN', { notation: 'compact' }).format(amount)} tickLine={false} axisLine={false} width={48} />
                <Tooltip
                  labelFormatter={(date) => formatDate(String(date))}
                  formatter={(amount) => [formatVnd(Number(amount)), 'Vốn đã xác nhận']}
                  contentStyle={{ borderRadius: 8, border: '1px solid var(--line)', background: 'var(--surface)', fontSize: 13 }}
                />
                <Bar dataKey="amount" name="Vốn đã xác nhận" fill="var(--admin-teal)" radius={[6, 6, 0, 0]} isAnimationActive={false} />
              </BarChart>
            </ResponsiveContainer>
          </div>
        </OpPanel>
      )}
      {batches.length > 0 && (
        <OpPanel className={capital.length > 0 ? 'op-span-5' : 'op-span-12'} title="Lô theo trạng thái" subtitle="Tỷ lệ trên tổng số Lô">
          <div className="admin-status-bars" aria-label="Phân bố Lô theo trạng thái">
            {batches.map((batch, idx) => {
              const pct = Math.round((batch.count / totalBatchCount) * 100)
              return (
                <div key={batch.status} className={`admin-status-bars__item ${barTone(idx)}`}>
                  <div className="admin-status-bars__head">
                    <span>{label('batch', batch.status)}</span>
                    <b>{batch.count}</b>
                  </div>
                  <div className="admin-status-bars__track">
                    <i className="admin-status-bars__fill" style={{ width: `${pct}%` }} />
                  </div>
                </div>
              )
            })}
          </div>
        </OpPanel>
      )}
    </div>
  )
}

function DashboardAlerts({ alerts }: { alerts: AdminDashboardResponse['latestEscalatedAlerts'] }) {
  return (
    <OpPanel className="admin-dashboard__alerts" title="Cảnh báo mới nhất" action={<a className="op-link" href="/admin/alerts">Xem tất cả</a>}>
      {alerts.map((alert) => (
        <a key={alert.id} href="/admin/alerts" className="admin-alert-row">
          <AlertTriangle size={18} aria-hidden="true" />
          <span><b>{alert.message}</b><small><LotName code={alert.batchCode} />, {alert.farmName}</small></span>
          <time dateTime={alert.raisedAt}>{formatDateTime(alert.raisedAt)}</time>
        </a>
      ))}
    </OpPanel>
  )
}

function PeriodTables({ d, from, to }: { d: AdminDashboardResponse; from: string; to: string }) {
  const navigate = useNavigate()
  const [table, setTable] = useState<TableKey>('batches')
  return (
    <>
      <div className="op-between">
        <OpTabs items={TABLES} value={table} onChange={setTable} label="Chọn bảng" />
        <OpBtn variant="ghost" sm onClick={() => void openFile(`/api/admin/reports/${table}.csv?from=${from}&to=${to}`, `crabshare-${table}-${from}-${to}.csv`)}>
          <Download size={15} aria-hidden="true" /> Tải CSV
        </OpBtn>
      </div>
      {table === 'batches' && (
        <OpTable
          rows={d.batchesByStatus}
          rowKey={(r) => r.status}
          empty="Chưa có Lô nào"
          onRowClick={(r) => navigate(`/admin/batches?status=${encodeURIComponent(r.status)}`)}
          columns={[
            { key: 'status', header: 'Trạng thái hiện tại', cell: (r) => <StatusBadge kind="batch" value={r.status} /> },
            { key: 'count', header: 'Số Lô', num: true, cell: (r) => r.count },
          ]}
        />
      )}
      {table === 'capital' && (
        <OpTable
          rows={d.capitalByDay.filter((day) => day.count > 0)}
          rowKey={(r) => r.date}
          empty="Chưa có khoản góp nào được xác nhận trong kỳ"
          columns={[
            { key: 'date', header: 'Ngày', cell: (r) => formatDate(r.date) },
            { key: 'count', header: 'Khoản góp', num: true, cell: (r) => r.count },
            { key: 'amount', header: 'Số tiền', num: true, cell: (r) => <Money value={r.amount} /> },
          ]}
        />
      )}
      {table === 'orders' && (
        <OpTable
          rows={d.ordersByStatus}
          rowKey={(r) => r.status}
          empty="Chưa có đơn nào đặt trong kỳ"
          columns={[
            { key: 'status', header: 'Trạng thái', cell: (r) => <StatusBadge kind="order" value={r.status} /> },
            { key: 'count', header: 'Số đơn', num: true, cell: (r) => r.count },
          ]}
        />
      )}
      {table === 'payouts' && (
        <OpTable
          rows={d.payoutsByStatus}
          rowKey={(r) => r.status}
          empty="Chưa có lệnh chi trả nào trong kỳ"
          columns={[
            { key: 'status', header: 'Trạng thái', cell: (r) => <StatusBadge kind="instruction" value={r.status} /> },
            { key: 'count', header: 'Số lệnh', num: true, cell: (r) => r.count },
            { key: 'amount', header: 'Số tiền', num: true, cell: (r) => <Money value={r.amount} /> },
          ]}
        />
      )}
    </>
  )
}
