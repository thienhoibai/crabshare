/* Tab "Kiểm tra eKYC" của /admin/users: hàng các lần kiểm tra danh tính (GET /api/admin/kyc-checks) và nút tìm theo số CCCD.
   Backend mặc định lọc kết quả "Không đạt"; muốn xem mọi kết quả phải gửi result rỗng (result=). */
import type { PagedResultOfAdminKycResponse } from '../../shared/api/api.gen'
import { OpPanel, Pager, QueryView, SearchBox, Select, options, useGet, useUrlFilters } from '../../shared/ui/console'
import { KYC_TYPE_OPTIONS, useAccountSearch } from './adminPartA'
import AdminIdNumberLookup from './AdminIdNumberLookup'
import AdminKycTable from './AdminKycTable'

export default function AdminKycQueue() {
  const filters = useUrlFilters()
  const result = filters.get('result') || 'Failed'
  const checkType = filters.get('checkType')
  const { q, typed, search, note } = useAccountSearch(filters, 'Bấm Tìm theo số CCCD để tra.', true)
  const all = result === 'all'
  const list = useGet<PagedResultOfAdminKycResponse>(
    all ? '/api/admin/kyc-checks?result=' : '/api/admin/kyc-checks',
    { result: all ? undefined : result, checkType, q, page: filters.page, pageSize: 20 },
  )

  return (
    <>
      <div className="op-toolbar">
        <SearchBox label="Tìm lần kiểm tra" placeholder="Họ tên, email hoặc mã tài khoản" value={typed} onSearch={search} />
        <Select aria-label="Kết quả" value={result} onChange={(e) => filters.set({ result: e.target.value === 'Failed' ? null : e.target.value })}>
          {options('kyc').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
          <option value="all">Mọi kết quả</option>
        </Select>
        <Select aria-label="Loại kiểm tra" value={checkType} onChange={(e) => filters.set({ checkType: e.target.value })}>
          <option value="">Mọi loại kiểm tra</option>
          {KYC_TYPE_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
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
