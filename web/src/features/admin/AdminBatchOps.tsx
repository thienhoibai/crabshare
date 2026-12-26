/* Tab "Tiến độ" của trang chi tiết Lô (Lô đã được duyệt):
   GET /api/batches/{code}/progress (BR-143), GET /api/batches/{code}/money-summary (BR-232),
   GET /api/batches/{code}/settlement-readiness (BR-183). Chỉ đọc; việc quyết toán làm ở /admin/settlements. */
import { useState } from 'react'
import AdminProcurementCases from './AdminProcurementCases'
import type { BatchProgressResponse, BatchResponse, DirectSaleResponse, MoneySummaryResponse, SettlementReadinessResponse, SurplusAdminCaseResponse } from '../../shared/api/api.gen'
import { BatchLifecycleFlow, isSettlementStage } from '../../shared/batch/BatchLifecycleFlow'
import { UnpaidDebtNote } from '../../shared/batch/UnpaidDebtNote'
import { AdminDistributions } from '../../shared/distribution/DistributionPanel'
import { OpBadge, OpBtn, OpFacts, OpFlow, OpKv, OpMore, OpNote, OpPanel, OpTable, QueryView, formatDateTime, formatVnd, useGet, useSend, type FlowStep } from '../../shared/ui/console'
import { shortCode } from '../../shared/lib/shortCode'

const SURPLUS_CASE: Record<string, string> = { PendingReview: 'Chờ Admin xử lý', Escalated: 'Quá hạn xử lý', Resolved: 'Đã xử lý' }

export default function AdminBatchOps({
  code,
  batch,
}: {
  code: string
  batch: Pick<BatchResponse, 'status' | 'batchMode' | 'hasHolding'>
}) {
  const path = `/api/batches/${encodeURIComponent(code)}`
  const progress = useGet<BatchProgressResponse>(`${path}/progress`, undefined, { retry: false })
  const money = useGet<MoneySummaryResponse>(`${path}/money-summary`)
  const inSettlement = isSettlementStage(batch.status)
  const readiness = useGet<SettlementReadinessResponse>(inSettlement ? `${path}/settlement-readiness` : null)
  const surplusCases = useGet<SurplusAdminCaseResponse[]>('/api/admin/surplus-cases', { batchCode: code }, { retry: false })
  const directSales = useGet<DirectSaleResponse[]>(`${path}/direct-sales`, undefined, { retry: false })
  const [note, setNote] = useState('')
  const resolveSurplus = useSend<SurplusAdminCaseResponse, { note: string }>('post', `/api/admin/surplus-cases/${encodeURIComponent(code)}/resolve`, {
    success: 'Đã ghi nhận hướng xử lý hồ sơ phần dư.',
    onSuccess: () => { setNote(''); void surplusCases.refetch(); void readiness.refetch() },
  })
  const mySurplusCase = (surplusCases.data ?? []).find((c) => c.batchCode === code)
  const pendingReconcile = (directSales.data ?? []).filter((o) => o.reconciliationStatus === 'PendingAdminReview')

  return (
    <>
      <AdminDistributions code={code} />
      {mySurplusCase && (
        <OpPanel accent={mySurplusCase.caseStatus !== 'Resolved'} title="Hồ sơ Admin xử lý phần dư (sau biểu quyết không thông qua)"
          action={<OpBadge tone={mySurplusCase.caseStatus === 'Escalated' ? 'danger' : mySurplusCase.caseStatus === 'Resolved' ? 'ok' : 'warn'}>{SURPLUS_CASE[mySurplusCase.caseStatus ?? ''] ?? mySurplusCase.caseStatus}</OpBadge>}>
          <p>Còn <b>{mySurplusCase.unsoldApprovedCrabs} con</b> đạt chuẩn chưa bán. {mySurplusCase.dueAt ? <>Hạn xử lý 24 giờ: <b>{formatDateTime(mySurplusCase.dueAt)}</b>.</> : null}</p>
          {mySurplusCase.note && <OpNote tone="info">Ghi chú: {mySurplusCase.note}</OpNote>}
          {mySurplusCase.caseStatus !== 'Resolved' && (
            <div className="op-inline" style={{ marginTop: 8 }}>
              <input className="op-input op-input--sm" placeholder="Nhập ghi chú xử lý (tối thiểu 5 ký tự)…" value={note} onChange={(e) => setNote(e.target.value)} />
              <OpBtn sm disabled={note.trim().length < 5 || resolveSurplus.isPending} onClick={() => resolveSurplus.mutate({ note: note.trim() })}>Đánh dấu đã xử lý</OpBtn>
            </div>
          )}
        </OpPanel>
      )}
      {pendingReconcile.length > 0 && (
        <OpPanel accent title="Hoá đơn bán ngoài lệch tiền — chờ Admin đối soát">
          <OpTable rows={pendingReconcile} rowKey={(o) => o.orderNo} columns={[
            { key: 'no', header: 'Đơn', cell: (o) => <b className="op-mono">{shortCode(o.orderNo)}</b> },
            { key: 'buyer', header: 'Bên mua', cell: (o) => o.buyerName },
            { key: 'total', header: 'Số tiền', num: true, cell: (o) => formatVnd(o.totalAmount) },
            { key: 'act', header: '', cell: (o) => <AdminReconcileButton orderNo={o.orderNo} onDone={() => { void directSales.refetch(); void readiness.refetch() }} /> },
          ]} />
        </OpPanel>
      )}
      {batch.batchMode === 'P' && <AdminProcurementCases code={code} />}
      {!progress.isError && (
        <OpPanel title="Tiến độ">
          <QueryView query={progress}>
            {(p) => (
              <>
                <OpFacts items={[
                  { label: 'Cua đang nuôi', value: `${p.crabsAlive} con`, tone: 'ok' },
                  { label: 'Số ngày nuôi', value: p.daysRaised ?? '—' },
                  { label: 'Đã chết', value: p.deadCrabs ?? 0, tone: p.deadCrabs ? 'danger' : undefined },
                  ...(p.lostCrabs ? [{ label: 'Thất thoát', value: p.lostCrabs, tone: 'danger' as const }] : []),
                  { label: 'Đã giao hoặc bán', value: p.deliveredOrSoldCrabs ?? 0 },
                ]} />
                {(p.restockedCrabs || p.gradedCrabs) ? (
                  <OpMore label="Chi tiết">
                    <OpKv items={[
                      { label: 'Đã thả bù', value: `${p.restockedCrabs ?? 0} con` },
                      { label: 'Đã phân hạng', value: `${p.gradedCrabs ?? 0} con` },
                    ]} />
                  </OpMore>
                ) : null}
              </>
            )}
          </QueryView>
        </OpPanel>
      )}

      <OpPanel title="Tiền của Lô" subtitle="Số dư tài khoản của Lô gồm cả tiền cọc và tiền hàng của khách.">
        <QueryView query={money}>
          {(m) => (
            <OpFacts items={[
              { label: 'Vốn đã góp', value: formatVnd(m.batch.contributed) },
              { label: 'Đã giải ngân theo mốc', value: formatVnd(m.batch.disbursed), tone: 'info' },
              { label: 'Còn giữ trong tài khoản', value: formatVnd(m.batch.heldInAccount), tone: 'ok' },
            ]} />
          )}
        </QueryView>
      </OpPanel>

      <OpPanel
        title="Điều kiện quyết toán"
        action={!inSettlement
          ? <OpBadge>Chưa tới kỳ quyết toán</OpBadge>
          : readiness.data
            ? <OpBadge tone={readiness.data.ready ? 'ok' : 'warn'}>{readiness.data.ready ? 'Đủ điều kiện' : 'Còn thiếu'}</OpBadge>
            : undefined}
      >
        {!inSettlement ? (
          <BatchLifecycleFlow status={batch.status} batchMode={batch.batchMode} hasHolding={batch.hasHolding} />
        ) : (
          <QueryView query={readiness}>
            {(r) => {
              const step = (c: SettlementReadinessResponse['conditions'][number]): FlowStep => ({
                title: c.description,
                sub: c.met ? undefined : `Còn ${c.pending} mục`,
                state: c.met ? 'done' : 'bad',
              })
              const unmet = r.conditions.filter((c) => !c.met)
              const met = r.conditions.filter((c) => c.met)
              return (
                <>
                  {unmet.length > 0 && <OpFlow steps={unmet.map(step)} />}
                  {met.length > 0 && <OpMore label="Điều kiện đã đạt" count={met.length}><OpFlow steps={met.map(step)} /></OpMore>}
                  <UnpaidDebtNote debt={r.unpaidDebts} />
                </>
              )
            }}
          </QueryView>
        )}
      </OpPanel>
    </>
  )
}

function AdminReconcileButton({ orderNo, onDone }: { orderNo: string; onDone: () => void }) {
  const send = useSend<DirectSaleResponse, { action: 'ApproveReconciled' | 'ReturnToPending'; note: string }>(
    'post', `/api/admin/direct-sales/${encodeURIComponent(orderNo)}/reconcile`, { success: 'Đã đối soát hoá đơn.', onSuccess: onDone },
  )
  return (
    <div className="op-inline">
      <OpBtn sm disabled={send.isPending} onClick={() => send.mutate({ action: 'ApproveReconciled', note: 'Admin xác nhận đối soát hoàn tất.' })}>Duyệt khớp</OpBtn>
      <OpBtn sm variant="ghost" disabled={send.isPending} onClick={() => send.mutate({ action: 'ReturnToPending', note: 'Admin trả lại chờ bổ sung chứng từ/tiền.' })}>Trả chờ</OpBtn>
    </div>
  )
}
