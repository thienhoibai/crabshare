/* Tab "Kiểm tra eKYC" của /admin/users: hàng các lần kiểm tra danh tính (GET /api/admin/kyc-checks) và nút tìm theo số CCCD.
   Backend mặc định lọc kết quả "Không đạt"; muốn xem mọi kết quả phải gửi result rỗng (result=). */
import type { PagedResultOfAdminKycResponse } from '../../shared/api/api.gen'
import { DateRange, OpBtn, OpPanel, Pager, QueryView, SearchBox, Select, options, useGet, useUrlFilters } from '../../shared/ui/console'
import { KYC_TYPE_OPTIONS, useAccountSearch } from './adminPartA'
import AdminIdNumberLookup from './AdminIdNumberLookup'
import AdminKycTable from './AdminKycTable'

export default function AdminKycQueue() {
  const filters = useUrlFilters()
  const result = filters.get('result') || 'Failed'
  const checkType = filters.get('checkType')
  const { q, typed, search, forget, note } = useAccountSearch(filters, 'Số điện thoại thì gõ đủ 10 số; số CCCD thì bấm Tìm theo số CCCD.', true)
  const from = filters.get('from')
  const to = filters.get('to')
  const all = result === 'all'
  const filtered = !!(q || checkType || from || to || result !== 'Failed')
  const list = useGet<PagedResultOfAdminKycResponse>(
    all ? '/api/admin/kyc-checks?result=' : '/api/admin/kyc-checks',
    { result: all ? undefined : result, checkType, q, from, to, page: filters.page, pageSize: 20 },
  )

  return (
    <>
      <div className="op-toolbar">
        <SearchBox label="Tìm lần kiểm tra" placeholder="Họ tên, email hoặc số điện thoại" value={typed} onSearch={search} />
        <Select aria-label="Kết quả" value={result} onChange={(e) => filters.set({ result: e.target.value === 'Failed' ? null : e.target.value })}>
          {options('kyc').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          <option value="all">Mọi kết quả</option>
        </Select>
        <Select aria-label="Loại kiểm tra" value={checkType} onChange={(e) => filters.set({ checkType: e.target.value })}>
          <option value="">Mọi loại kiểm tra</option>
          {KYC_TYPE_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <DateRange label="Ngày kiểm tra" from={from} to={to} onChange={filters.set} />
        {filtered && <OpBtn variant="ghost" sm onClick={() => { forget(); filters.set({ q: null, result: null, checkType: null, from: null, to: null }) }}>Bỏ lọc</OpBtn>}
        <AdminIdNumberLookup />
      </div>
      {note}

      <OpPanel>
        <QueryView query={list}>
          {(page) => (
            <>
              <AdminKycTable rows={page.items} empty="Không có lần kiểm tra nào khớp" />
              <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
            </>
          )}
        </QueryView>
      </OpPanel>
    </>
  )
}
