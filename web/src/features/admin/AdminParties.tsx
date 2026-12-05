/* /admin/parties — Danh sách đối tác (BR-001): lọc theo vai trò, trạng thái xác minh, tìm theo tên, mã đối tác hoặc số đăng ký.
   GET /api/admin/parties. Nút "Ghi nhận đối tác" mở form ghi nhà cung cấp hoặc bên cam kết thu mua (POST /api/admin/parties). */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { AlertCircle, ArrowRight, Plus, Search } from '../../shared/ui/icons'
import type { PagedResultOfAdminOperatorResponse, PagedResultOfPartySummaryResponse } from '../../shared/api/api.gen'
import { Input, OpBadge, OpBtn, OpHeading, OpPanel, OpTable, QueryView, Select, StatusBadge, label, options, useGet } from '../../shared/ui/console'
import { Pager, useUrlFilters } from './adminPartA'
import AdminPartyRecordDialog from './AdminPartyRecordDialog'

/** GET /api/admin/parties chỉ nhận bốn trạng thái xác minh này ở bộ lọc. */
const VERIFICATION_FILTERS = ['Unverified', 'Pending', 'Verified', 'Rejected']

export default function AdminParties() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const search = filters.get('search')
  const roleType = filters.get('roleType')
  const verificationStatus = filters.get('verificationStatus')
  const [draft, setDraft] = useState(search)
  const [recording, setRecording] = useState(false)
  const list = useGet<PagedResultOfPartySummaryResponse>('/api/admin/parties', { search, roleType, verificationStatus, page: filters.page, pageSize: 20 })
  const pendingFarms = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { status: 'Submitted', pageSize: 1 })
  const pendingParties = useGet<PagedResultOfPartySummaryResponse>('/api/admin/parties', { verificationStatus: 'Pending', pageSize: 1 })

  const farmCount = pendingFarms.data?.total ?? 0
  const partyPendingCount = pendingParties.data?.total ?? 0
  const showHint = farmCount > 0 || (partyPendingCount > 0 && verificationStatus !== 'Pending')

  return (
    <>
      <OpHeading
        eyebrow="Đối tác và tài khoản"
        title="Đối tác"
        action={<OpBtn onClick={() => setRecording(true)}><Plus size={17} /> Ghi nhận đối tác</OpBtn>}
      />

      {showHint && (
        <div className="admin-pending-banner" role="status">
          <div className="admin-pending-banner__text">
            <AlertCircle size={18} aria-hidden="true" />
            <div>
              <b>
                {farmCount > 0
                  ? `Đang có ${farmCount} hồ sơ hộ nuôi chờ xét duyệt`
                  : `Đang có ${partyPendingCount} đối tác chờ xác minh`}
              </b>
              <span>
                {farmCount > 0 && partyPendingCount > 0
                  ? `Tổng cộng ${partyPendingCount} đối tác đang chờ xác minh hồ sơ.`
                  : 'Nhấn vào hồ sơ bên dưới hoặc mở danh sách xét duyệt để kiểm tra giấy tờ và cơ sở nuôi.'}
              </span>
            </div>
          </div>
          <div className="admin-pending-banner__actions">
            {farmCount > 0 && (
              <a className="rd-btn rd-btn--primary rd-btn--sm" href="/admin/operators">
                Duyệt hộ nuôi ({farmCount}) <ArrowRight size={15} />
              </a>
            )}
            {partyPendingCount > 0 && verificationStatus !== 'Pending' && (
              <OpBtn sm variant="ghost" onClick={() => filters.set({ verificationStatus: 'Pending' })}>
                Lọc Chờ xác minh ({partyPendingCount})
              </OpBtn>
            )}
          </div>
        </div>
      )}

      <div className="op-toolbar">
        <Input
          className="op-toolbar__grow"
          type="search"
          aria-label="Tìm đối tác"
          placeholder="Tên pháp lý, mã đối tác hoặc số đăng ký"
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') filters.set({ search: draft.trim() }) }}
        />
        <Select aria-label="Vai trò" value={roleType} onChange={(e) => filters.set({ roleType: e.target.value })}>
          <option value="">Mọi vai trò</option>
          {options('roleType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </Select>
        <Select aria-label="Trạng thái xác minh" value={verificationStatus} onChange={(e) => filters.set({ verificationStatus: e.target.value })}>
          <option value="">Mọi trạng thái xác minh</option>
          {VERIFICATION_FILTERS.map((v) => <option key={v} value={v}>{label('verification', v)}</option>)}
        </Select>
        <OpBtn variant="ghost" sm onClick={() => filters.set({ search: draft.trim() })}><Search size={15} /> Tìm</OpBtn>
      </div>

      <OpPanel>
        <QueryView query={list}>
          {(page) => (
            <>
              <OpTable
                rows={page.items}
                rowKey={(p) => p.partyId}
                empty="Không có đối tác nào khớp bộ lọc"
                onRowClick={(p) => navigate(`/admin/parties/${p.partyId}`)}
                columns={[
                  { key: 'code', header: 'Mã đối tác', cell: (p) => <span className="op-mono">{p.partyCode}</span> },
                  { key: 'name', header: 'Tên pháp lý', cell: (p) => <><b>{p.legalName}</b><br /><small className="rd-muted">{label('partyType', p.partyType)}</small></> },
                  { key: 'verify', header: 'Xác minh', cell: (p) => <StatusBadge kind="verification" value={p.verificationStatus} /> },
                  {
                    key: 'roles', header: 'Vai trò',
                    cell: (p) => {
                      const pending = p.pendingRoles ?? []
                      if (p.activeRoles.length === 0 && pending.length === 0) {
                        return <span className="rd-muted">Chưa có</span>
                      }
                      return (
                        <span className="op-inline">
                          {p.activeRoles.map((r) => <StatusBadge key={r} kind="roleType" value={r} />)}
                          {pending.map((r) => <OpBadge key={`pending-${r}`} tone="warn">{label('roleType', r)} · Chờ duyệt</OpBadge>)}
                        </span>
                      )
                    },
                  },
                ]}
              />
              <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={(n) => filters.set({ page: n })} />
            </>
          )}
        </QueryView>
      </OpPanel>

      {recording && <AdminPartyRecordDialog onClose={() => setRecording(false)} />}
    </>
  )
}
