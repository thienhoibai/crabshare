/* /admin/funding — Các Lô đang gọi vốn hoặc đã huỷ, và Lô đã mở mà còn lệnh hoàn vốn góp chưa xong. Vốn vào theo Lô: đã xác nhận, đang giữ chỗ, tối thiểu khả thi, mục tiêu, giai đoạn gọi vốn, lệnh hoàn.
   GET /api/admin/funding/batches?q=&stage=&page=; ô số liệu tính trên mọi Lô, không theo bộ lọc. "Chạy chốt vốn ngay": POST /api/admin/funding/close-due (việc mà job nền tự chạy mỗi phút):
   hết hạn các khoản giữ chỗ quá hạn; Lô tới hạn gọi vốn được chốt vốn và mở nếu đủ vốn tối thiểu khả thi và đủ tỷ lệ đặt trước,
   không đủ thì Lô bị huỷ và lập lệnh hoàn. */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { Play } from '../../shared/ui/icons'
import type { AdminFundingBatch, AdminFundingPage, FundingCloseResult } from '../../shared/api/api.gen'
import {
  Money, OpBadge, OpBtn, OpConfirm, OpFacts, OpFundingMeter, OpHeading, OpNote, OpPanel, OpTable, Pager, QueryView, SearchBox, Select, formatDate, formatVnd, useGet, useSend,
  useUrlFilters,
} from '../../shared/ui/console'
import { FUNDING_STAGE_OPTIONS, FundingStageBadge } from './adminPartA'
import { LotName } from '../../shared/lots/lots'

const OUTCOME: Record<string, string> = { CapitalClosed: 'Đã chốt vốn, Lô mở', Cancelled: 'Huỷ, hoàn tiền' }

/** Dòng phụ dưới giai đoạn: hạn gọi vốn, ngày chốt, lệnh hoàn. */
function stageDetail(r: AdminFundingBatch): string {
  const parts = [
    r.capitalClosedAt
      ? `Chốt ${formatDate(r.capitalClosedAt)}${r.totalConfirmedCapital !== null ? `: ${formatVnd(r.totalConfirmedCapital)}` : ''}`
      : r.fundingDeadline ? `${formatDate(r.fundingOpenAt)} – ${formatDate(r.fundingDeadline)}` : '',
    r.refundCount > 0 ? `${r.refundCount} lệnh hoàn${r.refundOpenCount > 0 ? `, ${r.refundOpenCount} chưa xong` : ''}` : '',
  ]
  return parts.filter(Boolean).join(' · ')
}

export default function AdminFunding() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const q = filters.get('q')
  const stage = filters.get('stage')
  const list = useGet<AdminFundingPage>('/api/admin/funding/batches', { q, stage, page: filters.page, pageSize: 20 })
  const [confirming, setConfirming] = useState(false)
  const [result, setResult] = useState<FundingCloseResult | null>(null)
  const closeDue = useSend<FundingCloseResult, void>('post', '/api/admin/funding/close-due', {
    success: 'Đã chạy xong một lượt chốt vốn.', quietError: true,
    onSuccess: (r) => { setResult(r); setConfirming(false) },
  })

  return (
    <>
      <OpHeading
        eyebrow="Lô"
        title="Gọi vốn"
        description="Vốn đã xác nhận và giai đoạn gọi vốn của từng Lô."
        action={<OpBtn onClick={() => { closeDue.reset(); setConfirming(true) }}><Play size={17} /> Chạy chốt vốn ngay</OpBtn>}
      />

      {result && (
        <OpPanel accent title={`Vừa chốt: ${result.batches.length} Lô, ${result.expiredReservations} giữ chỗ hết hạn`} action={<OpBtn sm variant="ghost" onClick={() => setResult(null)}>Ẩn</OpBtn>}>
          {result.batches.length > 0 && (
            <OpTable
              rows={result.batches}
              rowKey={(r) => r.batchCode}
              columns={[
                { key: 'code', header: 'Lô', cell: (r) => <a className="op-link" href={`/admin/batches/${encodeURIComponent(r.batchCode)}`}><LotName code={r.batchCode} bare /></a> },
                { key: 'outcome', header: 'Kết quả', cell: (r) => <OpBadge tone={r.outcome === 'CapitalClosed' ? 'ok' : 'danger'}>{OUTCOME[r.outcome] ?? r.outcome}</OpBadge> },
                { key: 'capital', header: 'Vốn đã xác nhận', num: true, cell: (r) => <Money value={r.confirmedCapital} /> },
                { key: 'refunds', header: 'Lệnh hoàn', num: true, cell: (r) => r.refundCount },
              ]}
            />
          )}
        </OpPanel>
      )}

      <div className="op-toolbar">
        <SearchBox label="Tìm Lô" placeholder="Tên Lô, tên trại" value={q} onSearch={(term) => filters.set({ q: term })} />
        <Select aria-label="Giai đoạn" value={stage} onChange={(e) => filters.set({ stage: e.target.value })}>
          <option value="">Mọi giai đoạn</option>
          {FUNDING_STAGE_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
      </div>
      <QueryView query={list}>
        {({ items, page, pageSize, total, summary }) => (
          <OpPanel>
            <OpFacts items={[
              { label: 'Lô đang nhận góp', value: summary.openCount },
              { label: 'Quá hạn, chờ chốt', value: summary.awaitingCloseCount, tone: summary.awaitingCloseCount > 0 ? 'warn' : undefined },
              { label: 'Vốn đã xác nhận', value: formatVnd(summary.confirmedCapital), tone: 'ok' },
              { label: 'Lệnh hoàn chưa xong', value: summary.refundOpenCount, tone: summary.refundOpenCount > 0 ? 'danger' : undefined },
            ]} />
            <OpTable
              rows={items}
              rowKey={(r) => r.batchCode}
              empty={q || stage ? 'Không có Lô nào khớp' : 'Chưa có Lô nào gọi vốn'}
              onRowClick={(r) => navigate(`/admin/batches/${encodeURIComponent(r.batchCode)}`)}
              columns={[
                { key: 'batch', header: 'Lô', cell: (r) => <><b>{r.title}</b><br /><small className="rd-muted">{r.operatorName}</small></> },
                { key: 'stage', header: 'Giai đoạn', cell: (r) => <><FundingStageBadge stage={r.stage} /><br /><small className="rd-muted">{stageDetail(r)}</small></> },
                {
                  key: 'meter', header: 'Đã xác nhận trên mục tiêu', width: 280,
                  cell: (r) => (
                    <OpFundingMeter label={`${r.investorCount} nhà đầu tư`} confirmed={r.confirmedCapital} reserved={r.reservedCapital} target={r.targetCapital} />
                  ),
                },
                {
                  key: 'min', header: 'Tối thiểu khả thi', num: true,
                  cell: (r) => (
                    <>
                      <span className={r.confirmedCapital >= r.minViableCapital ? 'op-ok' : 'op-warn'}><Money value={r.minViableCapital} /></span>
                    </>
                  ),
                },
              ]}
            />
            <Pager page={page} pageSize={pageSize} total={total} onChange={(n) => filters.set({ page: n })} />
          </OpPanel>
        )}
      </QueryView>

      {confirming && (
        <OpConfirm
          title="Chạy chốt vốn ngay"
          confirmLabel="Chạy ngay"
          pending={closeDue.isPending}
          error={closeDue.error}
          onConfirm={() => closeDue.mutate()}
          onClose={() => setConfirming(false)}
        >
          <OpNote tone="danger">Lô đến hạn sẽ được chốt vốn, hoặc bị huỷ và hoàn tiền nếu chưa đủ điều kiện mở. Không hoàn tác được.</OpNote>
        </OpConfirm>
      )}
    </>
  )
}
