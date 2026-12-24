/* /admin/operators — Danh sách hồ sơ hộ nuôi (UC05): bấm dòng hoặc nút Xét duyệt để mở không gian thẩm định 2 cột (/admin/operators/:id);
   hỗ trợ thao tác nhanh Từ chối / Tạm dừng / Khôi phục. */
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { ArrowRight, Check, Eye, MapPin, Pause, X } from '../../shared/ui/icons'
import type {
  AdminOperatorResponse, OperatorDecisionRequest, PagedResultOfAdminOperatorResponse,
} from '../../shared/api/api.gen'
import {
  Checkbox, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpNote, OpPanel, OpTable, OpTabs, Pager, QueryView, SearchBox, StatusBadge, formatDate, label, useGet, useSend,
  useUrlFilters,
} from '../../shared/ui/console'
import { SectionPicker, type OperatorSection } from '../../shared/party/operatorSections'
import { ReasonField } from './adminPartA'

const TABS = [
  { key: 'Submitted', label: 'Chờ duyệt' },
  { key: 'Approved', label: 'Đã duyệt' },
  { key: 'Rejected', label: 'Bị từ chối' },
  { key: 'Suspended', label: 'Tạm dừng' },
  { key: 'Draft', label: 'Bản nháp' },
  { key: 'all', label: 'Tất cả' },
] as const
type TabKey = (typeof TABS)[number]['key']
type Action = 'reject' | 'suspend' | 'reinstate'

const ACTION_TEXT: Record<Action, { title: string; confirm: string; done: string }> = {
  reject: { title: 'Từ chối hồ sơ hộ nuôi', confirm: 'Từ chối', done: 'Đã từ chối hồ sơ hộ nuôi.' },
  suspend: { title: 'Tạm dừng hộ nuôi', confirm: 'Tạm dừng', done: 'Đã tạm dừng hộ nuôi.' },
  reinstate: { title: 'Khôi phục hộ nuôi', confirm: 'Khôi phục', done: 'Đã khôi phục hộ nuôi.' },
}

export default function AdminOperators() {
  const navigate = useNavigate()
  const filters = useUrlFilters()
  const tab = (TABS.find((t) => t.key === filters.get('status'))?.key ?? 'Submitted') as TabKey
  const q = filters.get('q')
  const list = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { status: tab === 'all' ? '' : tab, q, page: filters.page, pageSize: 20 })

  const [target, setTarget] = useState<{ farm: AdminOperatorResponse; action: Action } | null>(null)
  const [identifierMismatch, setIdentifierMismatch] = useState(false)
  const [reason, setReason] = useState('')
  const [sections, setSections] = useState<OperatorSection[]>([])
  const close = () => setTarget(null)

  const send = useSend<AdminOperatorResponse, OperatorDecisionRequest>(
    'post',
    () => `/api/admin/operators/${target?.farm.operatorId}/${target?.action}`,
    { success: () => (target ? ACTION_TEXT[target.action].done : 'Đã lưu.'), quietError: true, onSuccess: close },
  )

  const open = (farm: AdminOperatorResponse, action: Action) => {
    send.reset()
    setIdentifierMismatch(false)
    setReason('')
    setSections([])
    setTarget({ farm, action })
  }

  return (
    <>
      <OpHeading eyebrow="Đối tác và tài khoản" title="Hộ nuôi" />
      <OpTabs items={TABS} value={tab} onChange={(key) => filters.set({ status: key === 'Submitted' ? null : key })} label="Lọc theo trạng thái hồ sơ" />
      <div className="op-toolbar">
        <SearchBox label="Tìm hộ nuôi" placeholder="Tên trại, mã số thuế, chủ hộ, email hoặc điện thoại" value={q} onSearch={(term) => filters.set({ q: term })} />
      </div>

      <OpPanel>
        <QueryView query={list}>
          {(page) => (
            <>
              <OpTable
                rows={page.items}
                rowKey={(f) => f.operatorId}
                empty={q ? 'Không có hộ nuôi nào khớp' : tab === 'Submitted' ? 'Không có hồ sơ nào chờ duyệt' : 'Không có hộ nuôi nào ở trạng thái này'}
                onRowClick={(f) => navigate(`/admin/operators/${f.operatorId}`)}
                columns={[
                  {
                    key: 'name', header: 'Hộ nuôi',
                    cell: (f) => (
                      <>
                        <b>{f.legalName}</b>
                        <br />
                        <small className="rd-muted">{f.farmAddress} · {f.partyType ? label('partyType', f.partyType) : 'Chưa rõ loại hình'}</small>
                        {f.status === 'Rejected' && f.rejectionReason && (
                          <><br /><small className="op-danger">Lý do từ chối: {f.rejectionReason}</small></>
                        )}
                        {f.status === 'Suspended' && f.suspensionReason && (
                          <><br /><small className="op-danger">Lý do tạm dừng: {f.suspensionReason}</small></>
                        )}
                        {f.status === 'Suspended' && f.appealReason && (
                          <><br /><small><b>Kháng nghị:</b> {f.appealReason}</small></>
                        )}
                      </>
                    ),
                  },
                  {
                    key: 'legal', header: 'Định danh / ĐKKD',
                    cell: (f) => (
                      <>
                        <span className="op-mono">{f.taxCode}</span>
                        {f.businessRegNo && <><br /><small className="rd-muted op-mono">ĐKKD: {f.businessRegNo}</small></>}
                      </>
                    ),
                  },
                  {
                    key: 'evidence', header: 'Minh chứng',
                    cell: (f) => {
                      const photos = f.farmPhotos?.length ?? (f.hasFarmPhoto ? 1 : 0)
                      const pinned = f.farmLatitude != null && f.farmLongitude != null
                      return (
                        <span className="op-inline">
                          <OpBadge tone={photos > 0 ? 'ok' : 'mute'}>{photos} ảnh trại</OpBadge>
                          {pinned && <OpBadge tone="info"><MapPin size={11} /> Đã ghim</OpBadge>}
                        </span>
                      )
                    },
                  },
                  {
                    key: 'status', header: 'Trạng thái',
                    cell: (f) => (
                      <span className="op-inline">
                        <StatusBadge kind="operator" value={f.status} />
                        {f.status === 'Suspended' && f.appealReason && <OpBadge tone="warn">Có kháng nghị</OpBadge>}
                      </span>
                    ),
                  },
                  { key: 'time', header: 'Gửi ngày', cell: (f) => formatDate(f.submittedAt) || '—' },
                  {
                    key: 'act', header: '', cell: (f) => (
                      <span className="op-inline" onClick={(e) => e.stopPropagation()}>
                        {f.status === 'Submitted' ? (
                          <>
                            <a className="rd-btn rd-btn--primary rd-btn--sm" href={`/admin/operators/${f.operatorId}`}>
                              Xét duyệt <ArrowRight size={14} />
                            </a>
                            <OpBtn sm variant="danger" onClick={() => open(f, 'reject')}><X size={15} /> Từ chối</OpBtn>
                          </>
                        ) : (
                          <a className="rd-btn rd-btn--ghost rd-btn--sm" href={`/admin/operators/${f.operatorId}`}>
                            <Eye size={14} /> Chi tiết
                          </a>
                        )}
                        {f.status === 'Approved' && <OpBtn sm variant="danger" onClick={() => open(f, 'suspend')}><Pause size={15} /> Tạm dừng</OpBtn>}
                        {f.status === 'Suspended' && <OpBtn sm variant="primary" onClick={() => open(f, 'reinstate')}><Check size={15} /> Khôi phục</OpBtn>}
                      </span>
                    ),
                  },
                ]}
              />
              <Pager page={page.page} pageSize={page.pageSize} total={page.total} onChange={(n) => filters.set({ page: n })} />
            </>
          )}
        </QueryView>
      </OpPanel>

      {target && (
        <OpConfirm
          title={ACTION_TEXT[target.action].title}
          sub={target.farm.legalName}
          confirmLabel={ACTION_TEXT[target.action].confirm}
          variant={target.action === 'reinstate' ? 'primary' : 'danger'}
          pending={send.isPending}
          error={send.error}
          disabled={!reason.trim() || (target.action === 'reject' && sections.length === 0)}
          onConfirm={() => send.mutate({
            reason: reason.trim(),
            ...(target.action === 'reject' ? { sections } : {}),
            ...(target.action === 'reject' && identifierMismatch ? { taxIdentifierMismatch: true } : {}),
          })}
          onClose={close}
        >
          {target.action === 'reinstate' && (
            <OpKv items={[
              { label: 'Lý do tạm dừng', value: target.farm.suspensionReason ?? '—' },
              ...(target.farm.appealReason ? [{ label: 'Kháng nghị của hộ nuôi', value: target.farm.appealReason }] : []),
            ]} />
          )}
          {target.action === 'reject' && <SectionPicker value={sections} onChange={setSections} />}
          <ReasonField
            label={target.action === 'reinstate' ? 'Lý do khôi phục' : undefined}
            value={reason}
            onChange={setReason}
          />
          {target.action === 'reject' && (
            <Checkbox checked={identifierMismatch} onChange={setIdentifierMismatch}>
              Số định danh hoặc mã số thuế không khớp
            </Checkbox>
          )}
          {target.action === 'suspend' && (
            <OpNote tone="danger">Hộ nuôi tạm dừng không tạo được Lô mới; các Lô đang chạy vẫn tiếp tục tới quyết toán.</OpNote>
          )}
        </OpConfirm>
      )}
    </>
  )
}
