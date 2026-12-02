/* /admin/operators — Hồ sơ hộ nuôi (UC05): Admin đối chiếu thông tin pháp lý và xác nhận duyệt, từ chối hoặc tạm dừng kèm lý do.
   GET /api/admin/operators?status=; POST /api/admin/operators/{id}/approve | reject | suspend. */
import { useState } from 'react'
import { Check, Pause, X } from 'lucide-react'
import type { AdminOperatorResponse, ApproveOperatorRequest, OperatorDecisionRequest, PagedResultOfAdminOperatorResponse } from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  AuthImage, Checkbox, OpBadge, OpBtn, OpConfirm, OpHeading, OpKv, OpNote, OpPanel, OpTable, OpTabs, QueryView, StatusBadge, formatDate, label, useGet, useSend,
} from '../../shared/ui/console'
import { Pager, ReasonField, useUrlFilters } from './adminPartA'

const TABS = [
  { key: 'Submitted', label: 'Chờ duyệt' },
  { key: 'Approved', label: 'Đã duyệt' },
  { key: 'Rejected', label: 'Bị từ chối' },
  { key: 'Suspended', label: 'Tạm dừng' },
  { key: 'Draft', label: 'Bản nháp' },
  { key: 'all', label: 'Tất cả' },
] as const
type TabKey = (typeof TABS)[number]['key']
type Action = 'approve' | 'reject' | 'suspend' | 'reinstate'

/** Giá trị giữ tương thích schema DB/API cũ; theo BR-022/BR-026 hộ nuôi tự đăng ký số hộp thực tế của trại. */
const UNBOUNDED_SLOT_CAPACITY = 1_000_000

const ACTION_TEXT: Record<Action, { title: string; confirm: string; done: string }> = {
  approve: { title: 'Duyệt hồ sơ hộ nuôi', confirm: 'Xác nhận duyệt', done: 'Đã duyệt hồ sơ hộ nuôi.' },
  reject: { title: 'Từ chối hồ sơ hộ nuôi', confirm: 'Từ chối', done: 'Đã từ chối hồ sơ hộ nuôi.' },
  suspend: { title: 'Tạm dừng hộ nuôi', confirm: 'Tạm dừng', done: 'Đã tạm dừng hộ nuôi.' },
  reinstate: { title: 'Khôi phục hộ nuôi', confirm: 'Khôi phục', done: 'Đã khôi phục hộ nuôi.' },
}

export default function AdminOperators() {
  const admin = useAuthStore((s) => s.user)
  const filters = useUrlFilters()
  const tab = (TABS.find((t) => t.key === filters.get('status'))?.key ?? 'Submitted') as TabKey
  const list = useGet<PagedResultOfAdminOperatorResponse>('/api/admin/operators', { status: tab === 'all' ? '' : tab, page: filters.page, pageSize: 20 })

  const [target, setTarget] = useState<{ farm: AdminOperatorResponse; action: Action } | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [identifierMismatch, setIdentifierMismatch] = useState(false)
  const [reason, setReason] = useState('')
  const close = () => setTarget(null)

  // Đường dẫn lấy từ dòng đang mở hộp xác nhận; body đúng theo DTO của từng thao tác.
  const send = useSend<AdminOperatorResponse, ApproveOperatorRequest | OperatorDecisionRequest>(
    'post',
    () => `/api/admin/operators/${target?.farm.operatorId}/${target?.action}`,
    { success: () => (target ? ACTION_TEXT[target.action].done : 'Đã lưu.'), quietError: true, onSuccess: close },
  )

  const open = (farm: AdminOperatorResponse, action: Action) => {
    send.reset()
    setConfirmed(false)
    setIdentifierMismatch(false)
    setReason('')
    setTarget({ farm, action })
  }

  return (
    <>
      <OpHeading eyebrow="Đối tác và tài khoản" title="Hộ nuôi" />
      <OpTabs items={TABS} value={tab} onChange={(key) => filters.set({ status: key === 'Submitted' ? null : key })} label="Lọc theo trạng thái hồ sơ" />

      <OpPanel>
        <QueryView query={list}>
          {(page) => (
            <>
              <OpTable
                rows={page.items}
                rowKey={(f) => f.operatorId}
                empty={tab === 'Submitted' ? 'Không có hồ sơ nào chờ duyệt' : 'Không có hộ nuôi nào ở trạng thái này'}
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
                      <span className="op-inline">
                        {f.status === 'Submitted' && <OpBtn sm variant="ink" onClick={() => open(f, 'approve')}><Check size={15} /> Duyệt</OpBtn>}
                        {f.status === 'Submitted' && <OpBtn sm variant="danger" onClick={() => open(f, 'reject')}><X size={15} /> Từ chối</OpBtn>}
                        {f.status === 'Approved' && <OpBtn sm variant="danger" onClick={() => open(f, 'suspend')}><Pause size={15} /> Tạm dừng</OpBtn>}
                        {f.status === 'Suspended' && <OpBtn sm variant="primary" onClick={() => open(f, 'reinstate')}><Check size={15} /> Khôi phục</OpBtn>}
                      </span>
                    ),
                  },
                ]}
              />
              <Pager page={page.page} pageSize={page.pageSize} total={page.total} onPage={(n) => filters.set({ page: n })} />
            </>
          )}
        </QueryView>
      </OpPanel>

      {target && (
        <OpConfirm
          title={ACTION_TEXT[target.action].title}
          sub={target.farm.legalName}
          confirmLabel={ACTION_TEXT[target.action].confirm}
          variant={target.action === 'approve' || target.action === 'reinstate' ? 'primary' : 'danger'}
          pending={send.isPending}
          error={send.error}
          disabled={target.action === 'approve' ? !confirmed : !reason.trim()}
          onConfirm={() => send.mutate(target.action === 'approve' ? { approvedSlotCapacity: UNBOUNDED_SLOT_CAPACITY } :
            { reason: reason.trim(), ...(target.action === 'reject' && identifierMismatch ? { taxIdentifierMismatch: true } : {}) })}
          onClose={close}
        >
          {target.action === 'approve' ? (
            <>
              <OpKv items={[
                { label: 'Loại hình', value: target.farm.partyType ? label('partyType', target.farm.partyType) : '—' },
                { label: 'Tên pháp lý', value: target.farm.legalName },
                { label: target.farm.partyType === 'Individual' ? 'Số CCCD' : 'Mã số thuế', value: target.farm.taxCode },
                { label: 'Số ĐKKD', value: target.farm.partyType === 'Individual' ? 'Không có (cá nhân)' : target.farm.businessRegNo ?? '—' },
                { label: 'Địa chỉ trại', value: target.farm.farmAddress },
                ...(target.farm.farmLatitude != null && target.farm.farmLongitude != null
                  ? [{ label: 'Tọa độ trại', value: `${target.farm.farmLatitude.toFixed(6)}, ${target.farm.farmLongitude.toFixed(6)}` }]
                  : []),
                { label: 'Quản trị viên xét duyệt', value: admin ? `${admin.fullName} (${admin.email})` : 'Quản trị viên' },
              ]} />
              {target.farm.farmPhotos && target.farm.farmPhotos.length > 0 ? (
                <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fill, minmax(140px, 1fr))', gap: 10 }}>
                  {target.farm.farmPhotos.map((photo, index) => (
                    <AuthImage
                      key={photo.photoId}
                      path={`/api/admin/operators/${target.farm.operatorId}/farm-photos/${photo.photoId}`}
                      alt={`Ảnh dàn nuôi và hộp có số ${index + 1}`}
                    />
                  ))}
                </div>
              ) : target.farm.hasFarmPhoto ? (
                <AuthImage path={`/api/admin/operators/${target.farm.operatorId}/farm-photo`} alt="Ảnh dàn nuôi và hộp có số" />
              ) : null}
              {target.farm.partyType === 'Individual' && <OpNote>Đối chiếu CCCD trực tiếp trước khi xác nhận.</OpNote>}
              {target.farm.partyType !== 'Individual' && target.farm.partyId &&
                <a href={`/admin/parties/${target.farm.partyId}`} target="_blank" rel="noreferrer">Xem giấy chứng nhận trong hồ sơ đối tác</a>}
              <Checkbox checked={confirmed} onChange={setConfirmed}>
                {target.farm.partyType === 'Individual' ? 'Đã đối chiếu CCCD với thông tin khai' : 'Đã đối chiếu mã số thuế và giấy chứng nhận'}
              </Checkbox>
            </>
          ) : (
            <>
              {target.action === 'reinstate' && (
                <OpKv items={[
                  { label: 'Lý do tạm dừng', value: target.farm.suspensionReason ?? '—' },
                  ...(target.farm.appealReason ? [{ label: 'Kháng nghị của hộ nuôi', value: target.farm.appealReason }] : []),
                ]} />
              )}
              <ReasonField
                label={target.action === 'reinstate' ? 'Lý do khôi phục' : undefined}
                value={reason}
                onChange={setReason}
              />
              {target.action === 'reject' && <Checkbox checked={identifierMismatch} onChange={setIdentifierMismatch}>
                Số định danh hoặc mã số thuế không khớp
              </Checkbox>}
            </>
          )}
          {target.action === 'suspend' && (
            <OpNote tone="danger">Hộ nuôi tạm dừng không tạo được Lô mới; các Lô đang chạy vẫn tiếp tục tới quyết toán.</OpNote>
          )}
        </OpConfirm>
      )}
    </>
  )
}
