/* /admin/finance — Lệnh chi và đối soát: tab "Lệnh chi" và tab "Tiền vào chưa khớp". Bộ lọc nằm trên đường dẫn
   (?tab=unmatched, ?type=Refund&batch=CS-…, ?q=…&page=2) để các trang khác dẫn thẳng tới đúng danh sách. */
import { useSearchParams } from 'react-router'
import type { PagedResultOfUnmatchedTransactionResponse } from '../../../shared/api/api.gen'
import { OpHeading, OpTabs, useGet, useUrlFilters } from '../../../shared/ui/console'
import InstructionsTab from './InstructionsTab'
import UnmatchedTab from './UnmatchedTab'

type Tab = 'instructions' | 'unmatched'

export default function FinancePage() {
  const [params, setParams] = useSearchParams()
  const tab: Tab = params.get('tab') === 'unmatched' ? 'unmatched' : 'instructions'
  const filters = useUrlFilters()
  const filter = { q: filters.get('q'), matchStatus: filters.get('matchStatus'), from: filters.get('from'), to: filters.get('to') }
  const filtered = tab === 'unmatched' && Object.values(filter).some(Boolean)
  // Ở tab Lệnh chi chỉ cần số giao dịch chưa khớp để hiện trên tab.
  const unmatched = useGet<PagedResultOfUnmatchedTransactionResponse>('/api/admin/payments/unmatched', tab === 'unmatched' ? { ...filter, page: filters.page, pageSize: 20 } : { pageSize: 1 })

  return (
    <>
      <OpHeading eyebrow="Tiền" title="Lệnh chi và đối soát" />
      <OpTabs
        value={tab}
        onChange={(key) => setParams(key === 'unmatched' ? { tab: 'unmatched' } : {})}
        items={[
          { key: 'instructions', label: 'Lệnh chi' },
          { key: 'unmatched', label: 'Tiền vào chưa khớp', count: filtered ? undefined : unmatched.data?.total },
        ]}
      />
      {tab === 'instructions' ? <InstructionsTab /> : <UnmatchedTab query={unmatched} />}
    </>
  )
}
