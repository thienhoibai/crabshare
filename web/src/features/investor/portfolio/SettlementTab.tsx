/* Mục Quyết toán của một Lô tôi đã góp: sáu điều kiện chờ quyết toán với trạng thái đạt hay chưa
   (GET /api/batches/{code}/settlement-readiness, BR-183; nhà đầu tư có vốn ở Lô được xem) và bảng quyết toán đã công bố của Lô
   (GET /api/me/settlements), kèm số đã duyệt của tôi nếu có. */
import axios from 'axios'
import { Receipt } from '../../../shared/ui/icons'
import type { PagedResultOfSettlementSummary, PortfolioDetail, SettlementReadinessResponse } from '../../../shared/api/api.gen'
import { BatchLifecycleFlow, isSettlementStage } from '../../../shared/batch/BatchLifecycleFlow'
import { OpBadge, OpDl, OpError, OpFlow, OpPanel, OpSkeleton, StatusBadge, formatDateTime, formatVnd, useGet } from '../../../shared/ui/console'
import { batchApi } from '../investorShared'

/** Nội dung sáu điều kiện, chỉ dùng khi API từ chối (403) nên không có trạng thái từng điều kiện. */
const CONDITIONS = [
  'Mọi con cua đã được giao, bán, ghi chết hoặc huỷ',
  'Mọi đơn đặt trước ở trạng thái cuối',
  'Đơn có hoá đơn và đơn hàng cuối đã thu đủ tiền',
  'Mọi lệnh hoàn tiền cho khách đã thành công',
  'Hết hạn đổi trả, không còn khiếu nại mở',
  'Không còn giao dịch tiền chưa khớp',
]

export function SettlementTab({ detail }: { detail: PortfolioDetail }) {
  const { batch, settlement: approved } = detail.position
  // Số không giải thích được bằng vốn, phần chia và thuế là tiền cua còn nợ đã trừ.
  const approvedDebt = approved ? approved.capitalReturn + approved.profitShare - approved.taxWithheld - approved.netPayout : 0
  const readiness = useGet<SettlementReadinessResponse>(batchApi(batch.code, 'settlement-readiness'), undefined, { retry: false })
  const statements = useGet<PagedResultOfSettlementSummary>('/api/me/settlements/paged', { batchCode: batch.code, pageSize: 1 })
  const statement = statements.data?.items[0]
  const missing = readiness.data?.conditions.filter((c) => !c.met).length ?? 0
  const refused = axios.isAxiosError(readiness.error) && readiness.error.response?.status === 403
  const inSettlement = isSettlementStage(batch.status)

  return (
    <div className="op-grid">
      <OpPanel
        className={statement || approved ? 'op-span-7' : ''}
        title="Điều kiện quyết toán"
        action={refused
          ? <OpBadge>Chưa xem được trạng thái</OpBadge>
          : !inSettlement
            ? <OpBadge>Chưa tới kỳ quyết toán</OpBadge>
            : readiness.data
              ? <OpBadge tone={readiness.data.ready ? 'ok' : 'warn'}>{readiness.data.ready ? `Đủ ${readiness.data.conditions.length} điều kiện` : `Còn ${missing} điều kiện`}</OpBadge>
              : undefined}
      >
        {refused ? <OpFlow steps={CONDITIONS.map((title) => ({ title }))} />
          : !inSettlement ? <BatchLifecycleFlow status={batch.status} batchMode="P" />
            : readiness.isPending ? <OpSkeleton variant="panel" rows={4} />
              : readiness.data ? (
                <OpFlow steps={readiness.data.conditions.map((c) => ({
                  title: c.description,
                  sub: c.met ? undefined : `Còn ${c.pending} mục`,
                  state: c.met ? 'done' : 'now',
                }))} />
              ) : <OpError error={readiness.error} onRetry={() => void readiness.refetch()} />}
        {!statement && !approved && !statements.isPending && <p className="rd-muted">Bảng quyết toán chưa được công bố.</p>}
      </OpPanel>

      {(statement || approved) && (
        <OpPanel className="op-span-5" title="Bảng quyết toán" action={statement ? <StatusBadge kind="settlement" value={statement.status} /> : undefined}>
          {approved ? (
            <OpDl items={[
              { label: 'Vốn hoàn', value: formatVnd(approved.capitalReturn) },
              { label: 'Phần chia', value: formatVnd(approved.profitShare) },
              ...(approved.taxWithheld > 0 ? [{ label: 'Khấu trừ thuế', value: formatVnd(-approved.taxWithheld) }] : []),
              ...(approvedDebt > 0 ? [{ label: 'Trừ tiền cua bạn còn nợ', value: formatVnd(-approvedDebt) }] : []),
              ...(approved.inKindQtyKg > 0 ? [{ label: 'Nhận bằng hiện vật', value: `${approved.inKindQtyKg.toLocaleString('vi-VN')} kg` }] : []),
              { label: approved.status === 'PaidOut' ? 'Tôi thực nhận' : 'Số được nhận đã duyệt', value: formatVnd(approved.netPayout), total: true },
            ]} />
          ) : statement && (
            <OpDl items={[
              { label: statement.status === 'PaidOut' ? 'Tôi thực nhận' : statement.status === 'Approved' ? 'Số được nhận đã duyệt' : 'Phần của tôi theo bảng', value: statement.myNetPayout !== null ? formatVnd(statement.myNetPayout) : '—' },
              ...(statement.feedbackOpen ? [{ label: 'Góp ý tới', value: formatDateTime(statement.feedbackDeadline) }] : []),
            ]} />
          )}
          {statement && (
            <a className="rd-btn rd-btn--primary rd-btn--block" href={`/investor/settlements/${statement.settlementId}`}><Receipt size={17} /> Mở bảng quyết toán</a>
          )}
        </OpPanel>
      )}
    </div>
  )
}
