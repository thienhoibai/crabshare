/* /admin/parties/:partyId — Không gian thẩm định hồ sơ đối tác & hộ nuôi (2 cột .op-split + OpAside).
   GET /api/admin/parties/{partyId}; GET …/dossier (gồm tài khoản, giấy tờ ĐKKD và hồ sơ cơ sở hộ nuôi nếu có);
   POST …/verify; POST …/reject; POST …/roles; POST /api/admin/operators/{operatorId}/approve. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, BadgeCheck, Check, ExternalLink, Plus, XCircle } from 'lucide-react'
import type {
  AdminOperatorResponse, ApproveOperatorRequest, PartnerRoleResponse, PartyDecisionRequest, PartyDossierResponse, PartyResponse, RoleChangeRequest,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  Checkbox, Field, OpAside, OpBack, OpBtn, OpConfirm, OpDl, OpFlow, OpHeading, OpKv, OpNote, OpPanel, OpTable, QueryView, Select, StatusBadge,
  formatDate, label, options, useGet, useSend, type FlowStep,
} from '../../shared/ui/console'
import { ReasonField } from './adminPartA'
import { FarmEvidenceSection, PartyDossier } from './PartyDossier'

type Dialog =
  | { kind: 'verify' }
  | { kind: 'reject' }
  | { kind: 'approveOperator'; farm: AdminOperatorResponse }
  | { kind: 'role'; roleType: string; status: string; fixedRole: boolean }

const UNBOUNDED_SLOT_CAPACITY = 1_000_000
const ROLE_ACTION: Record<string, string> = { Active: 'Cho hoạt động', Suspended: 'Tạm dừng', Revoked: 'Thu hồi', Pending: 'Đưa về chờ duyệt' }

function reviewSteps(p: PartyResponse, d: PartyDossierResponse | undefined): FlowStep[] {
  const op = d?.operator ?? null
  const org = p.partyType !== 'Individual'
  const hasAccounts = (d?.accounts.length ?? 0) > 0
  const hasDocs = (d?.documents.length ?? 0) > 0
  const ekycPassed = d?.accounts.some((a) => a.ekycResult === 'Passed' || a.ekycResult === 'ExceptionApproved') ?? false
  const hasContact = Boolean(p.phone || d?.accounts.some((a) => a.phone || a.email))

  const steps: FlowStep[] = [
    {
      title: 'Thông tin pháp lý & Liên hệ',
      sub: hasContact ? `${label('partyType', p.partyType)} · đã có thông tin liên hệ` : 'Thiếu số điện thoại / email liên hệ',
      state: p.legalName && hasContact ? 'done' : 'now',
    },
    org
      ? {
          title: 'Giấy chứng nhận ĐKKD / Pháp lý',
          sub: hasDocs ? `Đã nộp ${d!.documents.length} tệp giấy tờ` : hasAccounts ? 'Chưa nộp giấy tờ pháp lý' : 'Đối tác ngoài (không có tài khoản)',
          state: hasDocs ? 'done' : hasAccounts ? 'bad' : 'done',
        }
      : {
          title: 'Xác minh danh tính cá nhân',
          sub: ekycPassed ? 'eKYC đạt' : 'Chưa có kết quả eKYC đạt',
          state: ekycPassed ? 'done' : 'now',
        },
  ]

  if (op) {
    const hasCoords = op.farmLatitude != null && op.farmLongitude != null
    const photoCount = op.farmPhotos?.length ?? (op.hasFarmPhoto ? 1 : 0)
    steps.push(
      {
        title: 'Địa chỉ & Tọa độ cơ sở nuôi',
        sub: hasCoords ? 'Đã ghim vị trí trại trên bản đồ' : 'Chưa ghim tọa độ trại',
        state: hasCoords ? 'done' : 'bad',
      },
      {
        title: 'Ảnh thực tế dàn nuôi & hộp có số',
        sub: photoCount > 0 ? `Đã gửi ${photoCount} ảnh cơ sở nuôi` : 'Chưa có ảnh cơ sở nuôi',
        state: photoCount > 0 ? 'done' : 'bad',
      },
    )
  }

  return steps
}

export default function AdminPartyDetail() {
  const admin = useAuthStore((s) => s.user)
  const { partyId = '' } = useParams()
  const base = `/api/admin/parties/${encodeURIComponent(partyId)}`
  const party = useGet<PartyResponse>(base)
  const dossier = useGet<PartyDossierResponse>(party.data && !party.data.isPlatform ? `${base}/dossier` : null)
  const [dialog, setDialog] = useState<Dialog | null>(null)
  const [reason, setReason] = useState('')
  const [confirmed, setConfirmed] = useState(false)
  const close = () => { setDialog(null); setReason(''); setConfirmed(false) }

  const verify = useSend<PartyResponse, void>('post', `${base}/verify`, { success: 'Đã xác minh đối tác.', quietError: true, onSuccess: close })
  const reject = useSend<PartyResponse, PartyDecisionRequest>('post', `${base}/reject`, { success: 'Đã từ chối hồ sơ đối tác.', quietError: true, onSuccess: close })
  const changeRole = useSend<PartyResponse, RoleChangeRequest>('post', `${base}/roles`, { success: 'Đã cập nhật vai trò.', quietError: true, onSuccess: close })
  const approveOperator = useSend<AdminOperatorResponse, ApproveOperatorRequest>(
    'post',
    () => `/api/admin/operators/${dialog?.kind === 'approveOperator' ? dialog.farm.operatorId : 0}/approve`,
    { success: 'Đã duyệt hồ sơ hộ nuôi.', quietError: true, onSuccess: close },
  )

  const open = (next: Dialog) => {
    verify.reset(); reject.reset(); changeRole.reset(); approveOperator.reset()
    setReason(''); setConfirmed(false); setDialog(next)
  }

  return (
    <QueryView query={party}>
      {(p) => {
        const verified = p.verificationStatus === 'Verified'
        const organization = p.partyType !== 'Individual'
        const hasAccount = (dossier.data?.accounts.length ?? 0) > 0
        const op = dossier.data?.operator ?? null
        const needsLegalReview = organization && hasAccount && !p.legalDossierVerified
        const verifyDisabled = organization && (!dossier.isSuccess || (hasAccount && dossier.data?.documents.length === 0))
        const removing = dialog?.kind === 'role' && (dialog.status === 'Suspended' || dialog.status === 'Revoked')
        const primaryAccount = dossier.data?.accounts[0] ?? null
        const taxLabel = p.partyType === 'Company'
          ? 'Mã số thuế doanh nghiệp'
          : p.partyType === 'Individual'
            ? 'Số CCCD'
            : 'Số định danh của chủ hộ'

        const legalItems = [
          { label: 'Loại hình đối tác', value: label('partyType', p.partyType) },
          { label: 'Tên pháp lý', value: p.legalName },
          ...(op?.taxCode ? [{ label: taxLabel, value: <span className="op-mono">{op.taxCode}</span> }] : []),
          ...(organization ? [{ label: 'Số đăng ký kinh doanh', value: <span className="op-mono">{p.registrationNo ?? op?.businessRegNo ?? '—'}</span> }] : []),
          { label: 'Người đại diện', value: p.representative ?? primaryAccount?.fullName ?? '—' },
          { label: 'Số điện thoại liên hệ', value: p.phone ?? primaryAccount?.phone ?? '—' },
        ]

        return (
          <>
            <OpHeading
              crumb={<OpBack href="/admin/parties"><ArrowLeft size={16} /> Đối tác</OpBack>}
              eyebrow={`${p.partyCode} · ${label('partyType', p.partyType)}`}
              title={p.legalName}
              action={
                <>
                  <StatusBadge kind="verification" value={p.verificationStatus} />
                  {op && <StatusBadge kind="operator" value={op.status} />}
                  {!p.isPlatform && (!verified || needsLegalReview) && (
                    <OpBtn sm disabled={verifyDisabled} onClick={() => open({ kind: 'verify' })}>
                      <BadgeCheck size={16} /> Xác minh
                    </OpBtn>
                  )}
                  {!p.isPlatform && p.verificationStatus !== 'Rejected' && (
                    <OpBtn sm variant="danger" onClick={() => open({ kind: 'reject' })}>
                      <XCircle size={16} /> Từ chối
                    </OpBtn>
                  )}
                </>
              }
            />
            {p.verificationStatus === 'Rejected' && p.rejectReason && <OpNote tone="danger">Lý do từ chối: {p.rejectReason}</OpNote>}

            <div className="op-split">
              <div>
                <OpPanel title="Thông tin pháp lý & Tài khoản đại diện">
                  <OpKv items={legalItems} />
                  {dossier.isSuccess && (
                    dossier.data.accounts.length === 0 ? (
                      <small className="rd-muted">Đối tác này không có tài khoản đăng nhập.</small>
                    ) : (
                      <div>
                        {dossier.data.accounts.map((a) => (
                          <div key={a.userId} className="op-party-acct">
                            <div>
                              <b>{a.fullName}</b>{' '}
                              <a className="op-link" href={`/admin/users/${a.userId}`}>Xem tài khoản</a>
                              <br />
                              <small className="rd-muted">{[a.email, a.phone].filter(Boolean).join(' · ')}</small>
                            </div>
                            <div className="op-party-acct__end">
                              {a.investorVerification && (
                                <span>
                                  <small className="rd-muted">{organization ? 'Danh tính người đại diện ' : 'Danh tính cá nhân '}</small>
                                  <StatusBadge kind="verification" value={a.investorVerification} />
                                </span>
                              )}
                              {a.ekycResult ? (
                                <span>
                                  <small className="rd-muted">eKYC {a.ekycCheckedAt ? formatDate(a.ekycCheckedAt) : ''} </small>
                                  <StatusBadge kind="kyc" value={a.ekycResult} />
                                </span>
                              ) : !organization && (
                                <small className="rd-muted">Chưa làm eKYC</small>
                              )}
                              {a.ekycFailureReason && <small className="op-danger">{a.ekycFailureReason}</small>}
                            </div>
                          </div>
                        ))}
                      </div>
                    )
                  )}
                </OpPanel>

                {!p.isPlatform && <PartyDossier party={p} dossier={dossier} />}

                {op && (
                  <OpPanel
                    title="Hồ sơ cơ sở nuôi (Người nuôi)"
                    accent={op.status === 'Submitted'}
                    action={(
                      <span className="op-inline">
                        <StatusBadge kind="operator" value={op.status} />
                        <a className="op-link op-inline" href={`/admin/operators/${op.operatorId}`}>
                          Trang xét duyệt <ExternalLink size={14} />
                        </a>
                      </span>
                    )}
                  >
                    {op.status === 'Submitted' && (
                      <OpNote tone="info">
                        Hồ sơ hộ nuôi đang chờ duyệt. Khi bấm <b>Xác minh</b> ở đầu trang hoặc <b>Duyệt hồ sơ hộ nuôi</b> ở cột phải, cả đối tác và hồ sơ hộ nuôi sẽ được duyệt đồng bộ.
                      </OpNote>
                    )}
                    {op.status === 'Rejected' && op.rejectionReason && (
                      <OpNote tone="danger">Lý do từ chối hộ nuôi: {op.rejectionReason}</OpNote>
                    )}
                    {op.status === 'Suspended' && op.suspensionReason && (
                      <OpNote tone="danger">
                        Đang tạm dừng: {op.suspensionReason}
                        {op.appealReason ? ` · Kháng nghị: ${op.appealReason}` : ''}
                      </OpNote>
                    )}
                    <FarmEvidenceSection farm={op} />
                  </OpPanel>
                )}

                <OpPanel
                  title="Vai trò"
                  action={(
                    <OpBtn sm variant="ghost" onClick={() => open({ kind: 'role', roleType: 'Supplier', status: verified ? 'Active' : 'Pending', fixedRole: false })}>
                      <Plus size={15} /> Thêm vai trò
                    </OpBtn>
                  )}
                >
                  <OpTable<PartnerRoleResponse>
                    rows={p.roles}
                    rowKey={(r, i) => `${r.roleType}-${r.validFrom}-${i}`}
                    empty="Đối tác chưa có vai trò nào"
                    columns={[
                      { key: 'role', header: 'Vai trò', cell: (r) => <StatusBadge kind="roleType" value={r.roleType} /> },
                      { key: 'status', header: 'Trạng thái', cell: (r) => <><StatusBadge kind="partyRole" value={r.status} />{r.note ? <><br /><small className="rd-muted">{r.note}</small></> : null}</> },
                      { key: 'from', header: 'Hiệu lực', cell: (r) => `${formatDate(r.validFrom)}${r.validTo ? ` – ${formatDate(r.validTo)}` : ''}` },
                      {
                        key: 'act', header: '', cell: (r) => r.validTo === null && (
                          <span className="op-inline">
                            {r.status !== 'Active' && <OpBtn sm variant="ghost" onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Active', fixedRole: true })}>Cho hoạt động</OpBtn>}
                            {r.status === 'Active' && <OpBtn sm variant="ghost" onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Suspended', fixedRole: true })}>Tạm dừng</OpBtn>}
                            {r.status !== 'Revoked' && <OpBtn sm variant="danger" onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Revoked', fixedRole: true })}>Thu hồi</OpBtn>}
                          </span>
                        ),
                      },
                    ]}
                  />
                </OpPanel>

                {p.sites.length > 0 && (
                  <OpPanel title="Địa điểm">
                    <OpTable
                      rows={p.sites}
                      rowKey={(s) => s.siteId}
                      columns={[
                        { key: 'type', header: 'Loại', cell: (s) => <StatusBadge kind="siteType" value={s.siteType} /> },
                        {
                          key: 'name', header: 'Tên và địa chỉ',
                          cell: (s) => (
                            <>
                              <b>{s.name}</b>{s.isDefault ? ' · mặc định' : ''}
                              <br />
                              <small className="rd-muted">{[s.addressLine, s.province, s.contactName, s.contactPhone].filter(Boolean).join(' · ')}</small>
                            </>
                          ),
                        },
                        { key: 'geo', header: 'Vĩ độ, kinh độ', cell: (s) => (s.latitude !== null && s.longitude !== null ? <span className="op-mono">{s.latitude}, {s.longitude}</span> : <span className="op-warn">Chưa có</span>) },
                      ]}
                    />
                  </OpPanel>
                )}
              </div>

              <OpAside>
                <div className="admin-review-aside__head">
                  <h2 className="rd-h3">Đối chiếu thẩm định</h2>
                  <StatusBadge kind="verification" value={p.verificationStatus} />
                </div>

                {!p.isPlatform && <OpFlow steps={reviewSteps(p, dossier.data)} />}

                <OpDl
                  items={[
                    { label: 'Mã đối tác', value: <span className="op-mono">{p.partyCode}</span> },
                    { label: 'Loại hình', value: label('partyType', p.partyType) },
                    ...(op ? [
                      { label: 'Hồ sơ hộ nuôi', value: <StatusBadge kind="operator" value={op.status} /> },
                      { label: 'Gửi hồ sơ', value: op.submittedAt ? formatDate(op.submittedAt) : 'Chưa gửi' },
                    ] : []),
                  ]}
                />

                {op && (
                  <div className="admin-review-aside__actions">
                    {op.status === 'Submitted' && (
                      <OpBtn full variant="primary" onClick={() => open({ kind: 'approveOperator', farm: op })}>
                        <Check size={16} /> Duyệt hồ sơ hộ nuôi
                      </OpBtn>
                    )}
                    <a className="rd-btn rd-btn--ghost rd-btn--block" href={`/admin/operators/${op.operatorId}`}>
                      Mở trang xét duyệt hộ nuôi
                    </a>
                  </div>
                )}

                <small className="rd-muted">
                  Mọi quyết định xác minh, từ chối và đổi trạng thái vai trò đều ghi nhận người duyệt và thời điểm vào Nhật ký kiểm toán.
                </small>
              </OpAside>
            </div>

            {dialog?.kind === 'verify' && (
              <OpConfirm
                title="Xác minh đối tác"
                sub={!hasAccount && dossier.isSuccess
                  ? `${p.legalName} · đã đối chiếu thông tin hồ sơ đối tác`
                  : organization
                    ? `${p.legalName} · đã đối chiếu giấy tờ trong mục Căn cứ xác minh với tên pháp lý và mã số thuế${op?.status === 'Submitted' ? ' (đồng thời duyệt hồ sơ hộ nuôi đang chờ)' : ''}`
                    : `${p.legalName} · đã xem kết quả eKYC trong mục Căn cứ xác minh${op?.status === 'Submitted' ? ' (đồng thời duyệt hồ sơ hộ nuôi đang chờ)' : ''}`}
                confirmLabel="Xác minh"
                pending={verify.isPending}
                error={verify.error}
                disabled={verifyDisabled}
                onConfirm={() => verify.mutate(undefined, { onError: () => void dossier.refetch() })}
                onClose={close}
              />
            )}

            {dialog?.kind === 'approveOperator' && (
              <OpConfirm
                title="Duyệt hồ sơ hộ nuôi"
                sub={dialog.farm.legalName}
                confirmLabel="Xác nhận duyệt"
                variant="primary"
                pending={approveOperator.isPending}
                error={approveOperator.error}
                disabled={!confirmed}
                onConfirm={() => approveOperator.mutate({ approvedSlotCapacity: UNBOUNDED_SLOT_CAPACITY })}
                onClose={close}
              >
                <OpKv
                  items={[
                    { label: 'Tên pháp lý', value: dialog.farm.legalName },
                    { label: taxLabel, value: <span className="op-mono">{dialog.farm.taxCode}</span> },
                    { label: 'Số ĐKKD', value: organization ? dialog.farm.businessRegNo ?? '—' : 'Không có (cá nhân)' },
                    { label: 'Quản trị viên xét duyệt', value: admin ? `${admin.fullName} (${admin.email})` : 'Quản trị viên' },
                  ]}
                />
                <Checkbox checked={confirmed} onChange={setConfirmed}>
                  {organization ? 'Đã đối chiếu mã số thuế, giấy chứng nhận ĐKKD và ảnh cơ sở nuôi' : 'Đã đối chiếu CCCD và ảnh cơ sở nuôi'}
                </Checkbox>
              </OpConfirm>
            )}

            {dialog?.kind === 'reject' && (
              <OpConfirm
                title="Từ chối hồ sơ đối tác"
                sub={p.legalName}
                confirmLabel="Từ chối"
                variant="danger"
                pending={reject.isPending}
                error={reject.error}
                disabled={!reason.trim()}
                onConfirm={() => reject.mutate({ reason: reason.trim() })}
                onClose={close}
              >
                <ReasonField value={reason} onChange={setReason} label="Lý do từ chối" />
              </OpConfirm>
            )}

            {dialog?.kind === 'role' && (
              <OpConfirm
                title={dialog.fixedRole ? `${ROLE_ACTION[dialog.status] ?? 'Đổi trạng thái'}: ${label('roleType', dialog.roleType)}` : 'Thêm vai trò'}
                sub={p.legalName}
                confirmLabel={dialog.fixedRole ? ROLE_ACTION[dialog.status] ?? 'Lưu' : 'Thêm vai trò'}
                variant={removing ? 'danger' : 'primary'}
                pending={changeRole.isPending}
                error={changeRole.error}
                disabled={removing && !reason.trim()}
                onConfirm={() => changeRole.mutate({ roleType: dialog.roleType, status: dialog.status, note: reason.trim() || null })}
                onClose={close}
              >
                {!dialog.fixedRole && (
                  <div className="op-form__row">
                    <Field label="Vai trò">
                      <Select value={dialog.roleType} onChange={(e) => setDialog({ ...dialog, roleType: e.target.value })}>
                        {options('roleType').map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
                      </Select>
                    </Field>
                    <Field label="Trạng thái">
                      <Select value={dialog.status} onChange={(e) => setDialog({ ...dialog, status: e.target.value })}>
                        {verified && <option value="Active">{label('partyRole', 'Active')}</option>}
                        <option value="Pending">{label('partyRole', 'Pending')}</option>
                      </Select>
                    </Field>
                  </div>
                )}
                <ReasonField value={reason} onChange={setReason} label={removing ? 'Lý do' : 'Ghi chú'} required={removing} />
              </OpConfirm>
            )}
          </>
        )
      }}
    </QueryView>
  )
}
