/* Mục Toàn cảnh của một Lô tôi đã góp: từng chặng từ gọi vốn tới bán xong, ai mua cua, thu và chi
   (GET /api/investor/portfolio/{code}/overview). Chỉ có số đã ghi nhận; người góp vốn và người mua khác không hiện tên. */
import type { ReactNode } from 'react'
import type { OverviewCost, OverviewSale, PortfolioOverview } from '../../../shared/api/api.gen'
import {
  OpBadge, OpDl, OpError, OpPanel, OpSkeleton, OpTable, StatusBadge, formatDate, formatVnd, label, useGet, type Column,
} from '../../../shared/ui/console'
import { enc, portfolioHref, ratioText } from '../investorShared'
import { MyDistributions } from '../../../shared/distribution/DistributionPanel'
import { shortCode } from '../../../shared/lib/shortCode'

const kg = (n: number) => `${n.toLocaleString('vi-VN', { maximumFractionDigits: 2 })} kg`
const crabs = (n: number) => `${n.toLocaleString('vi-VN')} con`
const sum = <T,>(rows: T[], of: (row: T) => number) => rows.reduce((total, row) => total + of(row), 0)

const REVENUE: Record<string, string> = {
  PreOrderDelivered: 'Bao tiêu và mua sỉ đã giao', InvoicedSale: 'Bán có hoá đơn (Lô cũ)', FinalOrder: 'Đơn thu mua cuối (Lô cũ)', ForfeitedDeposit: 'Tiền cọc khách bỏ',
}

const buyer = (s: OverviewSale) =>
  s.kind === 'Offtake' ? (s.mine ? 'Bạn bao tiêu' : 'Nhà đầu tư khác bao tiêu') : s.kind === 'Wholesale' ? (s.mine ? 'Bạn mua sỉ' : 'Khách mua sỉ') : 'Khách mua có hoá đơn'

type Stage = { title: string; when: string; state: 'done' | 'now' | 'todo'; body: ReactNode }

function Facts({ items }: { items: [string, ReactNode][] }) {
  return <dl className="inv-story__facts">{items.map(([dt, dd]) => <div key={dt}><dt>{dt}</dt><dd>{dd}</dd></div>)}</dl>
}

function stages(o: PortfolioOverview, code: string): Stage[] {
  const { funding: f, sourcing: s, raising: r } = o
  const mine = f.shares.find((x) => x.mine)?.ratio ?? 0
  const graded = sum(o.grades, (g) => g.crabs)
  const sold = o.sales.filter((x) => x.delivered)
  const waiting = o.sales.filter((x) => !x.delivered)
  const span = (from: string | null, to: string | null) => (from ? `${formatDate(from)}${to ? ` đến ${formatDate(to)}` : ''}` : '')
  return [
    {
      title: 'Gọi vốn', when: span(f.openedAt, f.closedAt), state: f.closedAt ? 'done' : 'now',
      body: (
        <>
          <Facts items={[['Đã góp', `${formatVnd(f.raised)} / ${formatVnd(f.target)}`], ['Người góp', `${f.shares.length} nhà đầu tư`]]} />
          {f.shares.length > 0 && (
            <div className="inv-story__shares" role="img" aria-label={`Bạn góp ${ratioText(mine)}, ${f.shares.length - 1} người khác góp ${ratioText(1 - mine)}`}>
              {f.shares.map((x, i) => <span key={i} className={x.mine ? 'is-mine' : ''} style={{ flexGrow: Math.max(x.ratio, 0.04) }}>{x.mine ? `Bạn ${ratioText(x.ratio)}` : ratioText(x.ratio)}</span>)}
            </div>
          )}
        </>
      ),
    },
    {
      title: 'Mua cua nguồn', when: s ? span(s.orderedOn, s.receivedAt) : '', state: s?.receivedAt ? 'done' : f.closedAt ? 'now' : 'todo',
      body: s
        ? <Facts items={[['Đặt mua', crabs(s.orderedCrabs)], ['Đạt khi nhận', `${crabs(s.acceptedCrabs)}, ${kg(s.acceptedKg)}`], ...(s.rejectedCrabs > 0 ? [['Bị loại', crabs(s.rejectedCrabs)] as [string, ReactNode]] : []), ['Vùng nuôi gốc', s.origin || '—']]} />
        : <p>Chưa có đơn mua cua nguồn.</p>,
    },
    {
      title: 'Nuôi', when: span(r.stockedAt, r.harvestedAt), state: r.harvestedAt ? 'done' : r.stockedAt ? 'now' : 'todo',
      body: r.stockedAt ? (
        <>
          <Facts items={[
            ['Thả nuôi', crabs(r.crabs)], ['Đã chết', crabs(r.dead)],
            ...(r.lost ? [['Thất thoát', crabs(r.lost)] as [string, string]] : []),
            ['Cân bình quân', r.avgInG ? `${r.avgInG} g${r.avgOutG ? ` lên ${r.avgOutG} g` : ' lúc thả'}` : '—'],
            ['Thức ăn', r.logDays > 0 ? `${kg(r.feedKg)} trong ${r.logDays} ngày có ghi nhật ký` : 'Chưa có nhật ký'],
          ]} />
          {r.logDays > 0 && <a className="op-link" href={portfolioHref(code, 'timeline')}>Xem nhật ký từng ngày</a>}
        </>
      ) : <p>Chưa thả cua.</p>,
    },
    {
      title: 'Phân hạng', when: '', state: graded === 0 ? (r.harvestedAt ? 'now' : 'todo') : o.ungraded > 0 ? 'now' : 'done',
      body: graded === 0 ? <p>Chưa con nào được phân hạng.</p> : (
        <Facts items={[
          ...o.grades.map((g): [string, ReactNode] => [`${g.name}${g.below ? ', loại 2' : ', loại 1'}`, `${crabs(g.crabs)}, ${kg(g.kg)}`]),
          ...(o.ungraded > 0 ? [['Còn chờ phân hạng', crabs(o.ungraded)] as [string, ReactNode]] : []),
        ]} />
      ),
    },
    {
      title: 'Bán', when: '', state: r.alive === 0 && graded > 0 ? 'done' : o.sales.length > 0 && graded > 0 ? 'now' : 'todo',
      body: (
        <Facts items={[
          ['Đã giao', `${crabs(sum(sold, (x) => x.crabs))}, ${kg(sum(sold, (x) => x.kg))}`],
          ['Đã đặt, chưa giao', crabs(sum(waiting, (x) => x.crabs))],
          ['Còn ở trại', crabs(r.alive)],
        ]} />
      ),
    },
  ]
}

const SALES: Column<OverviewSale>[] = [
  { key: 'buyer', header: 'Người mua', cell: (s) => <span className="inv-story__buyer"><b>{buyer(s)}</b>{s.orderNo && <a className="op-link op-mono" href={`/investor/offtake/orders/${enc(s.orderNo)}`}>Đơn {shortCode(s.orderNo)}</a>}</span> },
  { key: 'qty', header: 'Số lượng', cell: (s) => `${crabs(s.crabs)}, ${s.delivered ? '' : 'khoảng '}${kg(s.kg)}` },
  { key: 'date', header: 'Ngày', cell: (s) => (s.deliveredAt ? `Giao ${formatDate(s.deliveredAt)}` : `Đặt ${formatDate(s.placedAt)}`) },
  { key: 'status', header: 'Trạng thái', cell: (s) => <StatusBadge kind="order" value={s.status} /> },
  { key: 'amount', header: 'Tiền hàng', num: true, cell: (s) => <b>{formatVnd(s.amount)}</b> },
]

/** cancelled: Lô đã huỷ thì không còn chặng nào đang diễn ra. */
export function OverviewTab({ code, cancelled = false }: { code: string; cancelled?: boolean }) {
  const overview = useGet<PortfolioOverview>(`/api/investor/portfolio/${enc(code)}/overview`, undefined, { retry: false })
  if (overview.isPending) return <OpSkeleton variant="panel" rows={6} />
  if (overview.isError) return <OpError error={overview.error} onRetry={() => void overview.refetch()} />
  const o = overview.data
  const spent = o.costs.some((c) => c.actual > 0)
  const revenue = sum(o.revenue, (r) => r.amount)
  const costs: Column<OverviewCost>[] = [
    { key: 'category', header: 'Khoản chi', cell: (c) => label('costCategory', c.category) },
    { key: 'planned', header: 'Dự toán đã chốt', num: true, cell: (c) => formatVnd(c.planned) },
    ...(spent ? [{ key: 'actual', header: 'Đã có chứng từ', num: true, cell: (c: OverviewCost) => formatVnd(c.actual) }] : []),
  ]

  return (
    <div className="inv-story">
      <MyDistributions batchCode={code} />
      <OpPanel title="Lô này đã đi tới đâu">
        <ol className="inv-story__stages">
          {stages(o, code).map((s) => (
            <li key={s.title} className={`is-${s.state}`}>
              <div className="inv-story__when"><h3>{s.title}</h3>{s.when && <small>{s.when}</small>}{s.state === 'now' && !cancelled && <OpBadge tone="gold">Đang diễn ra</OpBadge>}</div>
              <div className="inv-story__body">{s.body}</div>
            </li>
          ))}
        </ol>
      </OpPanel>

      <OpPanel title="Ai mua cua của Lô" subtitle="Đơn giao xong ghi số cân và tiền thật; đơn chưa giao ghi số lúc đặt.">
        <OpTable columns={SALES} rows={o.sales} rowKey={(_, i) => i} empty="Chưa có ai đặt mua" />
      </OpPanel>

      <div className="op-grid">
        <OpPanel className="op-span-7" title="Chi phí nuôi">
          <OpTable columns={costs} rows={o.costs} rowKey={(c) => c.category} empty="Chưa chốt dự toán"
            foot={<tr><td><b>Tổng</b></td><td className="is-num"><b>{formatVnd(sum(o.costs, (c) => c.planned))}</b></td>{spent && <td className="is-num"><b>{formatVnd(sum(o.costs, (c) => c.actual))}</b></td>}</tr>} />
        </OpPanel>
        <OpPanel className="op-span-5" title="Tiền bán đã ghi nhận">
          {o.revenue.length === 0
            ? <p className="rd-muted">Chưa có tiền bán. Tiền được ghi nhận khi khách trả đủ cho chuyến đã nhận.</p>
            : <OpDl items={[...o.revenue.map((r) => ({ label: REVENUE[r.source] ?? 'Khoản khác', value: formatVnd(r.amount) })), { label: 'Tổng', value: formatVnd(revenue), total: true }]} />}
          <a className="op-link" href={portfolioHref(code, 'settlement')}>Xem quyết toán</a>
        </OpPanel>
      </div>
    </div>
  )
}
