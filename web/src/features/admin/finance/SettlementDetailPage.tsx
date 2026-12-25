/* /admin/settlements/:id — Bảng quyết toán của một Lô (GET /api/admin/settlements/{id}).
   Thân trang là bảng tính; dòng nhà đầu tư, góp ý và lệnh chi nằm sau các tab. Cột phải (SettlementActions) cho biết bảng đang ở bước nào
   và có đúng một nút cho việc kế tiếp. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft } from '../../../shared/ui/icons'
import type { PaymentInstructionPage, SettlementResponse } from '../../../shared/api/api.gen'
import {
  Money, OpBack, OpEmpty, OpFacts, OpHeading, OpPanel, OpTable, OpTabs, Pager, QueryView, StatusBadge,
  formatVnd, label, useGet, type Fact, type TabItem,
} from '../../../shared/ui/console'
import { Cell } from '../quality/shared'
import SettlementActions from './SettlementActions'
import SettlementFeedback from './SettlementFeedback'
import { InvestorLines, SettlementSheet } from './SettlementSheet'
import { BANK_POLL_MS, awaitingBank, isLocked } from './financeModel'
import { SettlementAmountDetail } from './SettlementAmountDetail'
import { settlementAmounts, type AmountKey } from './settlementAmounts'
import { LotName } from '../../../shared/lots/lots'

type Tab = 'sheet' | 'investors' | 'feedback' | 'instructions'

const crumb = <OpBack href="/admin/settlements"><ArrowLeft size={16} /> Quyết toán</OpBack>

function facts(s: SettlementResponse, onDetail: (key: AmountKey) => void): Fact[] {
  const keys: AmountKey[] = s.breakdown.mode === 'P' ? ['revenue', 'pool', 'investor', 'operator']
    : s.breakdown.mode === 'T' ? ['revenue', 'cost', 'pool'] : ['revenue', 'commission', 'supplier']
  const amounts = settlementAmounts(s)
  return keys.map(key => {
    const { title, amount } = amounts[key]
    return {
      label: title, tone: key === 'pool' ? (amount < 0 ? 'danger' : 'ok') : undefined,
      value: <button type="button" aria-haspopup="dialog" className="settlement-amount settlement-amount--card"
        aria-label={`Xem chi tiết · ${title}`} title={`Xem nguồn và cách tính · ${title}`}
        onClick={() => onDetail(key)}>{formatVnd(amount)}</button>,
    }
  })
}

/** Các lệnh chi mà việc duyệt bảng đã lập cho Lô này. */
function SettlementInstructions({ s }: { s: SettlementResponse }) {
  const [page, setPage] = useState(1)
  const instructions = useGet<PaymentInstructionPage>('/api/admin/payment-instructions', { settlementId: s.settlementId, page, pageSize: 20 }, {
    refetchInterval: (query) => (query.state.data?.statuses.some((x) => awaitingBank(x.status)) ? BANK_POLL_MS : false),
  })
  return (
    <OpPanel action={<a className="op-link" href={`/admin/finance?batch=${encodeURIComponent(s.batchCode)}`}>Gửi lại từng lệnh</a>}>
      <QueryView query={instructions}>
        {(list) => <>
          <OpTable
            rows={list.items}
            rowKey={(i) => i.instructionId}
            empty="Bảng này không lập lệnh chi nào"
            columns={[
              { key: 'type', header: 'Lệnh chi', cell: (i) => <Cell main={<StatusBadge kind="instructionType" value={i.type} />} sub={`Số ${i.instructionId}`} /> },
              { key: 'to', header: 'Người nhận', cell: (i) => <Cell main={i.beneficiary ?? (i.type === 'PlatformFee' || i.type === 'Commission' ? 'Nền tảng CrabShare' : 'Theo ghi chú')} sub={i.note} /> },
              { key: 'amount', header: 'Số tiền', num: true, cell: (i) => <Money value={i.amount} /> },
              { key: 'status', header: 'Trạng thái', cell: (i) => <StatusBadge kind="instruction" value={i.status} /> },
            ]}
          />
          <Pager page={list.page} pageSize={list.pageSize} total={list.total} unit="lệnh" onChange={setPage} />
        </>}
      </QueryView>
    </OpPanel>
  )
}

export default function SettlementDetailPage() {
  const { id = '' } = useParams()
  const valid = /^\d+$/.test(id)
  // Bảng đã duyệt và đang chi: tự tải lại để thấy Lô đóng ngay khi ngân hàng báo chi xong lệnh cuối.
  const settlement = useGet<SettlementResponse>(valid ? `/api/admin/settlements/${id}` : null, undefined, {
    refetchInterval: (query) => (query.state.data?.status === 'Approved' ? BANK_POLL_MS : false),
  })
  const [picked, setPicked] = useState<Tab>('sheet')
  const [detail, setDetail] = useState<AmountKey | null>(null)

  if (!valid) {
    return (
      <>
        <OpHeading crumb={crumb} eyebrow="Tiền" title="Không tìm thấy bảng quyết toán" />
        <OpEmpty title="Mã bảng quyết toán không hợp lệ" />
      </>
    )
  }

  return (
    <QueryView query={settlement}>
      {(s) => {
        const isP = s.breakdown.mode === 'P'
        const openFeedback = s.feedback.filter((f) => f.status === 'Open').length
        const tabs: TabItem<Tab>[] = [
          { key: 'sheet', label: 'Bảng tính' },
          ...(isP ? [{ key: 'investors' as const, label: 'Nhà đầu tư', count: s.investorCount }] : []),
          ...(isP && (s.status !== 'Draft' || s.feedback.length > 0) ? [{ key: 'feedback' as const, label: 'Góp ý', count: openFeedback }] : []),
          ...(isLocked(s.status) && s.breakdown.mode !== 'T' ? [{ key: 'instructions' as const, label: 'Lệnh chi' }] : []),
        ]
        const tab = tabs.some((t) => t.key === picked) ? picked : 'sheet'
        return (
          <>
            <OpHeading
              crumb={crumb}
              eyebrow={<><LotName code={s.batchCode} /> · {label('batchMode', s.breakdown.mode)}</>}
              title={`Quyết toán ${s.batchTitle}`}
              action={<StatusBadge kind="settlement" value={s.status} />}
            />
            <OpFacts items={facts(s, setDetail)} />
            {detail && <SettlementAmountDetail s={s} amountKey={detail} onClose={() => setDetail(null)} />}
            <div className="op-split">
              <div>
                {tabs.length > 1 && <OpTabs items={tabs} value={tab} onChange={setPicked} />}
                {tab === 'sheet' && <SettlementSheet s={s} onDetail={setDetail} />}
                {tab === 'investors' && <InvestorLines s={s} />}
                {tab === 'feedback' && <SettlementFeedback s={s} />}
                {tab === 'instructions' && <SettlementInstructions s={s} />}
              </div>
              <SettlementActions s={s} onShowFeedback={() => setPicked('feedback')} />
            </div>
          </>
        )
      }}
    </QueryView>
  )
}
