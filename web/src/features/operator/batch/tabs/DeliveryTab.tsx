/* Mục "Đặt trước và giao hàng" của một Lô. Đầu trang là các đợt cần lập chuyến ngay, rồi chuyến đang chạy; đợt đã xong, đơn đặt trước
   và phân bổ cua gấp lại. GET /api/operators/me/preorders?batchCode=, /api/batches/{code}/delivery-tranches, /allocations (BR-160, BR-164, BR-234). */
import type { AllocationResponse, MoneySummaryResponse, OperatorOrderPage, TrancheStatusResponse } from '../../../../shared/api/api.gen'
import { OpBadge, OpEmpty, OpFacts, OpMore, OpNote, OpPanel, OpTable, QueryView, StatusBadge, formatVnd, useGet } from '../../../../shared/ui/console'
import { useSpecName } from '../../../../shared/api/useSizeName'
import { PreorderTable } from '../../sales/PreorderTable'
import { TrancheTable, inTransit, needsShipment } from '../../sales/TrancheTable'
import { enc, fmtNum } from '../../sales/common'
import '../../sales/sales.css'
import { BatchDistributions } from '../../../../shared/distribution/DistributionPanel'
import type { BatchTabProps } from '../types'
import { shortCode } from '../../../../shared/lib/shortCode'

const MAX_ROWS = 200

export default function DeliveryTab({ code, batch }: BatchTabProps) {
  const { specName } = useSpecName()
  const noStock = batch.status === 'ClosingNoStock'
  const base = `/api/batches/${enc(code)}`
  const preorders = useGet<OperatorOrderPage>('/api/operators/me/preorders', { batchCode: code, pageSize: 100 })
  const tranches = useGet<TrancheStatusResponse[]>(`${base}/delivery-tranches`)
  const allocations = useGet<AllocationResponse[]>(`${base}/allocations`)
  const money = useGet<MoneySummaryResponse>(`${base}/money-summary`)

  const orders = preorders.data?.items ?? []
  // Phân bổ còn hiệu lực trước, phân bổ đã nhả sau; mới nhất trước.
  const newest = [...(allocations.data ?? [])].reverse()
  const activeCount = newest.filter((a) => !a.releasedAt).length
  const allocated = [...newest.filter((a) => !a.releasedAt), ...newest.filter((a) => a.releasedAt)].slice(0, MAX_ROWS)

  return (
    <>
    <BatchDistributions code={code} />
    <QueryView query={tranches}>
      {(list) => {
        const rows = list.map((t) => ({ ...t, batchCode: code, noStock }))
        const todo = rows.filter((t) => noStock ? t.status === 'Planned' || t.status === 'Allocated' : needsShipment(t))
        const running = rows.filter((t) => inTransit(t) && !todo.includes(t))
        const rest = rows.filter((t) => !todo.includes(t) && !inTransit(t))
        // Đơn đã có đợt giao hiện ở bảng đợt (bấm vào đợt để xem giá trị và tiền cọc), nên chỉ liệt kê riêng đơn chưa có đợt nào.
        const looseOrders = orders.filter((o) => !rows.some((t) => t.orderNo === o.orderNo))
        if (rows.length === 0 && orders.length === 0 && !preorders.isPending) return <OpEmpty title="Lô chưa có đơn đặt trước nào" />
        return (
          <>
            <OpFacts items={[
              { label: noStock ? 'Đợt cần huỷ vì thiếu cua' : 'Cần lập chuyến', value: todo.length, tone: todo.length ? 'warn' : undefined },
              { label: 'Chuyến đang chạy', value: running.length, tone: running.length ? 'info' : undefined },
              { label: 'Đợt đã xong', value: rest.length },
              { label: 'Đơn đặt trước', value: preorders.data?.total ?? orders.length },
              { label: 'Đã thu từ khách', value: money.data ? formatVnd(money.data.salesReceived ?? 0) : '—', tone: money.data?.salesReceived ? 'ok' : undefined },
            ]} />
            {(money.data?.salesReceived ?? 0) > 0 && (
              <OpNote tone="info">"Đã thu từ khách" gồm tiền cọc và tiền khách trả khi nhận cua, đã vào tài khoản của Lô. Số dư tài khoản xem ở mục Giải ngân và quyết toán.</OpNote>
            )}

            {todo.length > 0 && (
              <OpPanel accent title={noStock ? 'Đợt cần huỷ vì thiếu cua' : 'Cần lập chuyến giao'} subtitle={noStock
                ? 'Huỷ từng đợt chưa xuất. Khi đợt cuối cùng của đơn được xử lý, hệ thống lập lệnh hoàn phần cọc chưa dùng.'
                : 'Lập chuyến thì dòng còn thiếu được bù từ cua đã duyệt hạng còn trong tồn.'}>
                <TrancheTable rows={todo} />
              </OpPanel>
            )}
            {running.length > 0 && (
              <OpPanel title="Chuyến đang chạy">
                <TrancheTable rows={running} />
              </OpPanel>
            )}

            {rest.length > 0 && <OpMore label="Đợt đã xong hoặc đã huỷ" count={rest.length}><TrancheTable rows={rest} /></OpMore>}
            {looseOrders.length > 0 && <OpMore label="Đơn chưa có đợt giao" count={looseOrders.length} defaultOpen={rows.length === 0}><PreorderTable rows={looseOrders} /></OpMore>}
            {allocated.length > 0 && (
              <OpMore label="Phân bổ cua" count={activeCount}>
                <OpTable
                  rows={allocated}
                  rowKey={(a, i) => `${a.crabCode}-${a.orderNo}-${i}`}
                  columns={[
                    { key: 'crab', header: 'Mã cua', cell: (a) => <><b className="op-mono">{shortCode(a.crabCode)}</b>{(a.slotCode || a.weightG != null) && <span className="os-sub">{[a.slotCode && `Hộp ${a.slotCode}`, a.weightG != null && fmtNum(a.weightG, 'g')].filter(Boolean).join(' · ')}</span>}</> },
                    { key: 'order', header: 'Đơn', cell: (a) => <><span className="op-mono">{shortCode(a.orderNo)}</span>{a.trancheSeq ? <span className="os-sub">Đợt {a.trancheSeq}</span> : null}</> },
                    { key: 'spec', header: 'Quy cách', cell: (a) => <>{specName(a.crabSpecCode ?? a.lineSpecCode) || '—'}{a.isSubstitution && <> <OpBadge tone="gold">Thay hạng</OpBadge></>}</> },
                    { key: 'status', header: 'Trạng thái', cell: (a) => <><StatusBadge kind="allocation" value={a.status} />{a.releaseReason && <span className="os-sub">{a.releaseReason.replace(/\s*\((BR|UC|TL)-[^)]*\)/g, '')}</span>}</> },
                  ]}
                />
              </OpMore>
            )}
          </>
        )
      }}
    </QueryView>
    </>
  )
}
