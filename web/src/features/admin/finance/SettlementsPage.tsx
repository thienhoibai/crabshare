/* /admin/settlements — Lô đang bán, chờ quyết toán, đang quyết toán hoặc đã đóng, kèm bảng quyết toán nếu đã tính (GET /api/admin/settlements?q=&group=&page=).
   Tính bảng nháp lần đầu ở đây (POST /api/admin/batches/{code}/settlements); các bước sau ở trang chi tiết.
   Bảng nháp lấy số từ dữ liệu đã ghi của Lô, không nhập tay (BR-232). Lô đủ mọi điều kiện thì tự chuyển sang chờ quyết toán (BR-183). */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { Calculator, TimerOff } from '../../../shared/ui/icons'
import type { AdminSettlementPage, AdminSettlementSummary, CalculateSettlementRequest, SettlementReadinessResponse, SettlementResponse } from '../../../shared/api/api.gen'
import {
  Money, OpBadge, OpBtn, OpConfirm, OpFlow, OpHeading, OpModal, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, StatusBadge,
  formatDateTime, useGet, useSend, useUrlFilters,
} from '../../../shared/ui/console'
import { UnpaidDebtNote } from '../../../shared/batch/UnpaidDebtNote'
import { demoTools } from '../../../shared/demoTools'
import { Cell } from '../quality/shared'
import { LotName } from '../../../shared/lots/lots'

type Tab = 'all' | 'settling' | 'selling' | 'closed'

/** Nhóm trạng thái Lô mà máy chủ lọc cho từng mục. */
const GROUPS: Record<Tab, string> = { all: '', settling: 'Settling', selling: 'Selling', closed: 'Closed' }

const EMPTY: Record<Tab, string> = {
  all: 'Chưa có Lô nào tới giai đoạn quyết toán',
  settling: 'Không có Lô nào chờ quyết toán',
  selling: 'Không có Lô nào đang bán',
  closed: 'Chưa có Lô nào đã đóng',
}

const canCalculate = (r: AdminSettlementSummary) => r.batchStatus === 'AwaitingSettlement' || r.batchStatus === 'Settling'

function CalculateDialog({ row, onClose }: { row: AdminSettlementSummary; onClose: () => void }) {
  const navigate = useNavigate()
  const calculate = useSend<SettlementResponse, CalculateSettlementRequest>('post', `/api/admin/batches/${encodeURIComponent(row.batchCode)}/settlements`, {
    quietError: true,
    success: 'Đã tính bảng quyết toán nháp.',
    onSuccess: (res) => navigate(`/admin/settlements/${res.settlementId}`),
  })
  return (
    <OpConfirm
      title="Tính bảng quyết toán nháp"
      sub={<><LotName code={row.batchCode} /> · {row.operatorName}</>}
      confirmLabel="Tính quyết toán"
      pending={calculate.isPending}
      error={calculate.error}
      onClose={onClose}
      onConfirm={() => calculate.mutate({ taxWithholdingPct: 0 })}
    >
      <p>Bảng nháp chỉ bạn thấy, tính lại được cho tới khi duyệt.</p>
    </OpConfirm>
  )
}

/** Các điều kiện để Lô chuyển sang chờ quyết toán. */
function ReadinessDialog({ batchCode, onClose }: { batchCode: string; onClose: () => void }) {
  const readiness = useGet<SettlementReadinessResponse>(`/api/batches/${encodeURIComponent(batchCode)}/settlement-readiness`)
  const endReturns = useSend<SettlementReadinessResponse, void>('post', `/api/dev/batches/${encodeURIComponent(batchCode)}/end-return-window`, { success: 'Đã kết thúc hạn đổi trả.' })
  return (
    <OpModal title="Điều kiện chờ quyết toán" sub={<LotName code={batchCode} />} onClose={onClose}>
      <QueryView query={readiness}>
        {(r) => (
          <>
            <OpFlow steps={r.conditions.map((c) => ({
              title: c.description,
              sub: c.met ? undefined : `Còn ${c.pending} mục`,
              state: c.met ? 'done' as const : 'bad' as const,
            }))} />
            <UnpaidDebtNote debt={r.unpaidDebts} />
            {demoTools && r.conditions.some((c) => c.code === 'returns_closed' && !c.met) && (
              <OpBtn full variant="ghost" disabled={endReturns.isPending} onClick={() => endReturns.mutate()}>
                <TimerOff size={17} /> Kết thúc hạn đổi trả (demo)
              </OpBtn>
            )}
          </>
        )}
      </QueryView>
    </OpModal>
  )
}

export default function SettlementsPage() {
  const filters = useUrlFilters()
  const tab: Tab = filters.get('tab') in GROUPS ? filters.get('tab') as Tab : 'all'
  const q = filters.get('q')
  const settlements = useGet<AdminSettlementPage>('/api/admin/settlements', { q, group: GROUPS[tab], page: filters.page, pageSize: 20 })
  const [calculating, setCalculating] = useState<AdminSettlementSummary | null>(null)
  const [checking, setChecking] = useState<string | null>(null)

  return (
    <>
      <OpHeading eyebrow="Tiền" title="Quyết toán" />
      <OpTabs
        value={tab}
        onChange={(key) => filters.set({ tab: key === 'all' ? null : key })}
        items={[
          { key: 'all', label: 'Tất cả' },
          { key: 'settling', label: 'Chờ và đang quyết toán', count: settlements.data?.settling },
          { key: 'selling', label: 'Đang bán' },
          { key: 'closed', label: 'Đã đóng' },
        ]}
      />
      <div className="op-toolbar">
        <SearchBox label="Tìm Lô" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
      </div>
      <QueryView query={settlements}>
        {(page) => (
          <OpPanel>
            <OpTable
              rows={page.items}
              rowKey={(r) => r.batchCode}
              empty={q ? 'Không có Lô nào khớp' : EMPTY[tab]}
              columns={[
                { key: 'batch', header: 'Lô', cell: (r) => <Cell main={<b><LotName code={r.batchCode} bare /></b>} sub={r.operatorName} /> },
                { key: 'batchStatus', header: 'Trạng thái Lô', cell: (r) => <StatusBadge kind="batch" value={r.batchStatus} /> },
                {
                  key: 'settlement', header: 'Bảng quyết toán',
                  cell: (r) => (r.status
                    ? <Cell main={<StatusBadge kind="settlement" value={r.status} />} sub={r.feedbackDeadline ? `Hạn góp ý ${formatDateTime(r.feedbackDeadline)}` : `Lần tính ${r.revisionNo ?? 1}`} />
                    : <span className="op-muted">Chưa tính</span>),
                },
                { key: 'revenue', header: 'Doanh thu thực thu', num: true, cell: (r) => <Money value={r.actualRevenue} /> },
                { key: 'feedback', header: 'Góp ý', cell: (r) => (r.openFeedback > 0 ? <OpBadge tone="danger">{r.openFeedback} chờ trả lời</OpBadge> : '—') },
                {
                  key: 'action', header: '',
                  cell: (r) => (r.settlementId !== null
                    ? <a className={canCalculate(r) ? 'rd-btn rd-btn--primary rd-btn--sm' : 'op-link'} href={`/admin/settlements/${r.settlementId}`}>{canCalculate(r) ? 'Làm tiếp' : 'Xem bảng'}</a>
                    : canCalculate(r)
                      ? <OpBtn sm onClick={() => setCalculating(r)}><Calculator size={15} /> Tính quyết toán</OpBtn>
                      : r.batchStatus === 'Closed' ? null
                        : <OpBtn sm variant="ghost" onClick={() => setChecking(r.batchCode)}>Còn thiếu gì</OpBtn>),
                },
              ]}
            />
            <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>
      {calculating && <CalculateDialog row={calculating} onClose={() => setCalculating(null)} />}
      {checking && <ReadinessDialog batchCode={checking} onClose={() => setChecking(null)} />}
    </>
  )
}
