/* /admin/qc — Pool Nhân viên kiểm phẩm (BR-017): danh sách kèm thống kê uy tín, thêm và gỡ khỏi pool.
   GET /api/admin/qc-inspectors; POST /api/admin/qc-inspectors { userId }; DELETE /api/admin/qc-inspectors/{userId}.
   Chọn tài khoản để thêm bằng GET /api/admin/users (tìm theo tên, email). Người thuộc hộ nuôi không thêm được. */
import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Check, MapPin, Plus, Trash2 } from '../../shared/ui/icons'
import type {
  AdminQcInspectorRegionsResponse, AdminQcRegionsListResponse, GrantQcRequest,
  PagedResultOfAdminUserResponse, QcInspectorResponse, ReviewQcRegionsRequest, SetQcRegionsRequest,
} from '../../shared/api/api.gen'
import {
  errorMessage, Field, Input, OpBtn, OpConfirm, OpFacts, OpHeading, OpNote, OpPanel, OpTable, QueryView, RadioCards, StatusBadge,
  formatDate, http, toast, useGet, useSend,
} from '../../shared/ui/console'
import { HarvestIncidentsPanel } from './HarvestIncidents'

export default function AdminQc() {
  const queryClient = useQueryClient()
  const pool = useGet<QcInspectorResponse[]>('/api/admin/qc-inspectors')
  const regions = useGet<AdminQcRegionsListResponse>('/api/admin/qc/regions')
  const [adding, setAdding] = useState(false)
  const [removing, setRemoving] = useState<QcInspectorResponse | null>(null)
  const [editingRegions, setEditingRegions] = useState<AdminQcInspectorRegionsResponse | null>(null)
  const remove = useSend<void, void>('delete', () => `/api/admin/qc-inspectors/${removing?.userId}`, {
    success: 'Đã gỡ khỏi pool kiểm phẩm.', quietError: true, onSuccess: () => setRemoving(null),
  })
  const quickReview = useMutation({
    mutationFn: async ({ qcUserId, approve }: { qcUserId: number; approve: boolean }) => {
      const body: ReviewQcRegionsRequest = { approve }
      return (await http.post<AdminQcInspectorRegionsResponse>(`/api/admin/qc/${qcUserId}/regions/review`, body)).data
    },
    onSuccess: (_, vars) => {
      toast(vars.approve ? 'Đã duyệt địa bàn phụ trách cho QC.' : 'Đã từ chối khai báo địa bàn chờ duyệt.')
      void queryClient.invalidateQueries({ queryKey: ['/api/admin/qc/regions'] })
    },
    onError: (error) => toast(errorMessage(error), 'danger'),
  })
  const regionMap = new Map((regions.data?.inspectors ?? []).map((i) => [i.qcUserId, i]))

  return (
    <>
      <OpHeading
        eyebrow="Đối tác và tài khoản"
        title="Nhân viên kiểm phẩm"
        description="Hệ thống phân việc ngẫu nhiên cho người trong pool."
        action={<OpBtn onClick={() => setAdding(true)}><Plus size={17} /> Thêm vào pool</OpBtn>}
      />

      <HarvestIncidentsPanel />

      <QueryView query={pool}>
        {(rows) => (
          <>
            {rows.length < 2 && <OpNote tone="danger">Pool cần ít nhất hai người để có người xác nhận lần hai.</OpNote>}
            <OpPanel>
              <OpFacts items={[
                { label: 'Người trong pool', value: rows.length, tone: rows.length < 2 ? 'warn' : 'ok' },
                { label: 'Cua đã duyệt hạng', value: rows.reduce((n, r) => n + r.approvedCount, 0) },
                { label: 'Khiếu nại được chấp nhận', value: rows.reduce((n, r) => n + r.acceptedClaimCount, 0), tone: rows.some((r) => r.acceptedClaimCount > 0) ? 'danger' : undefined },
              ]} />
              <OpTable
                rows={rows}
                rowKey={(r) => r.userId}
                empty="Pool chưa có ai"
                columns={[
                  { key: 'name', header: 'Nhân viên kiểm phẩm', cell: (r) => <><a className="op-link" href={`/admin/users/${r.userId}`}><b>{r.fullName}</b></a><br /><small className="rd-muted">{r.email} · từ {formatDate(r.grantedAt)}</small></> },
                  {
                    key: 'regions',
                    header: 'Địa bàn thực địa',
                    cell: (r) => {
                      const entry = regionMap.get(r.userId)
                      const items = entry?.items ?? []
                      const hasPending = items.some((x) => x.approvalStatus === 'Pending')
                      return (
                        <div className="op-stack" style={{ gap: 4 }}>
                          {items.length === 0 ? (
                            <small className="rd-muted">Chưa gán tỉnh/thành</small>
                          ) : (
                            <div className="op-inline" style={{ flexWrap: 'wrap', gap: 6 }}>
                              {items.map((x) => (
                                <span key={x.provinceCode} className="op-inline" style={{ gap: 4 }}>
                                  <small>{x.provinceName}</small>
                                  <StatusBadge kind="qcRegionStatus" value={x.approvalStatus} />
                                </span>
                              ))}
                            </div>
                          )}
                          <div className="op-inline" style={{ gap: 6 }}>
                            {hasPending && (
                              <OpBtn
                                sm
                                variant="outline"
                                disabled={quickReview.isPending}
                                onClick={() => quickReview.mutate({ qcUserId: r.userId, approve: true })}
                              >
                                <Check size={14} /> Duyệt
                              </OpBtn>
                            )}
                            {entry && (
                              <OpBtn sm variant="ghost" onClick={() => setEditingRegions(entry)}>
                                <MapPin size={14} /> Cấu hình
                              </OpBtn>
                            )}
                          </div>
                        </div>
                      )
                    },
                  },
                  { key: 'approved', header: 'Cua đã duyệt hạng', num: true, cell: (r) => r.approvedCount },
                  { key: 'claims', header: 'Khiếu nại được chấp nhận', num: true, cell: (r) => <span className={r.acceptedClaimCount > 0 ? 'op-danger' : ''}>{r.acceptedClaimCount}</span> },
                  { key: 'act', header: '', cell: (r) => <OpBtn sm variant="danger" onClick={() => { remove.reset(); setRemoving(r) }}><Trash2 size={15} /> Gỡ</OpBtn> },
                ]}
              />
            </OpPanel>
          </>
        )}
      </QueryView>

      {adding && <AddInspectorDialog current={pool.data ?? []} onClose={() => setAdding(false)} />}

      {editingRegions && regions.data && (
        <EditInspectorRegionsDialog
          inspector={editingRegions}
          catalog={regions.data.catalog}
          onClose={() => setEditingRegions(null)}
        />
      )}

      {removing && (
        <OpConfirm
          title="Gỡ khỏi pool kiểm phẩm"
          sub={`${removing.fullName} · không được phân việc mới nữa`}
          confirmLabel="Gỡ khỏi pool"
          variant="danger"
          pending={remove.isPending}
          error={remove.error}
          onConfirm={() => remove.mutate()}
          onClose={() => setRemoving(null)}
        />
      )}
    </>
  )
}

function AddInspectorDialog({ current, onClose }: { current: QcInspectorResponse[]; onClose: () => void }) {
  const [q, setQ] = useState('')
  const [userId, setUserId] = useState<string | null>(null)
  const term = q.trim()
  const found = useGet<PagedResultOfAdminUserResponse>(term.length >= 2 ? '/api/admin/users' : null, { q: term, status: 'Active', pageSize: 20 })
  const grant = useSend<void, GrantQcRequest>('post', '/api/admin/qc-inspectors', { success: 'Đã thêm vào pool kiểm phẩm.', quietError: true, onSuccess: onClose })
  const inPool = new Set(current.map((c) => c.userId))

  return (
    <OpConfirm
      title="Thêm Nhân viên kiểm phẩm"
      confirmLabel="Thêm vào pool"
      pending={grant.isPending}
      error={grant.error}
      disabled={userId === null}
      onConfirm={() => grant.mutate({ userId: Number(userId) })}
      onClose={onClose}
    >
      <Field label="Tìm tài khoản" hint="Họ tên hoặc email">
        <Input type="search" value={q} onChange={(e) => { setQ(e.target.value); setUserId(null) }} autoFocus />
      </Field>
      {term.length >= 2 && (
        <QueryView query={found}>
          {(page) => (page.items.length === 0
            ? <OpNote tone="info">Không tìm thấy tài khoản đang hoạt động nào khớp.</OpNote>
            : (
              <RadioCards<string>
                value={userId}
                onChange={setUserId}
                options={page.items.map((u) => {
                  const blocked = inPool.has(u.userId) ? 'Đã ở trong pool' : u.roles.includes('OperatorMember') ? 'Thuộc hộ nuôi, không thêm được' : null
                  return { value: String(u.userId), label: u.fullName, hint: blocked ?? u.email, disabled: blocked !== null }
                })}
              />
            ))}
        </QueryView>
      )}
    </OpConfirm>
  )
}

function EditInspectorRegionsDialog({
  inspector,
  catalog,
  onClose,
}: {
  inspector: AdminQcInspectorRegionsResponse
  catalog: AdminQcRegionsListResponse['catalog']
  onClose: () => void
}) {
  const queryClient = useQueryClient()
  const [selected, setSelected] = useState<string[]>(() => inspector.items.map((i) => i.provinceCode))
  const save = useMutation({
    mutationFn: async () => {
      const body: SetQcRegionsRequest = { provinces: selected }
      return (await http.put<AdminQcInspectorRegionsResponse>(`/api/admin/qc/${inspector.qcUserId}/regions`, body)).data
    },
    onSuccess: () => {
      toast(`Đã cập nhật địa bàn cho ${inspector.fullName}.`)
      void queryClient.invalidateQueries({ queryKey: ['/api/admin/qc/regions'] })
      onClose()
    },
  })

  return (
    <OpConfirm
      title="Địa bàn phụ trách kiểm thực địa"
      sub={`${inspector.fullName} · Các tỉnh chọn sẽ được duyệt ngay`}
      confirmLabel="Lưu địa bàn"
      pending={save.isPending}
      error={save.error}
      onConfirm={() => save.mutate()}
      onClose={onClose}
    >
      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(190px, 1fr))', gap: 8, maxHeight: 320, overflowY: 'auto' }}>
        {catalog.map((prov) => {
          const checked = selected.includes(prov.code)
          return (
            <label key={prov.code} className="op-inline" style={{ gap: 8, cursor: 'pointer' }}>
              <input
                type="checkbox"
                checked={checked}
                onChange={() => setSelected((prev) => prev.includes(prov.code) ? prev.filter((c) => c !== prov.code) : [...prev, prov.code])}
              />
              <span>{prov.name}</span>
            </label>
          )
        })}
      </div>
    </OpConfirm>
  )
}
