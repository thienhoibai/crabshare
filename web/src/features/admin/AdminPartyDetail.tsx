/* /admin/parties/:partyId — Không gian thẩm định hồ sơ đối tác & hộ nuôi (2 cột .op-split + OpAside).
   Mọi quyết định thẩm định tập trung tại cột phải; Quản trị viên tick xác nhận từng mục bên trái để bật tích xanh bên phải.
   Bảng Vai trò chỉ quản lý trạng thái vận hành sau khi duyệt (Tạm dừng / Khôi phục) và gán vai trò đối tác ngoài (BR-016). */
import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, BadgeCheck, Check, ExternalLink, Plus, XCircle } from '../../shared/ui/icons'
import type {
  AdminOperatorResponse, ApproveOperatorRequest, PartnerRoleResponse, PartyDecisionRequest, PartyDossierResponse, PartyResponse, RoleChangeRequest,
} from '../../shared/api/api.gen'
import {
  Field, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpDl, OpFlow, OpHeading, OpKv, OpNote, OpPanel, OpTable, QueryView, Select, StatusBadge,
  formatDate, label, useGet, useSend, type FlowStep,
} from '../../shared/ui/console'
import { SectionPicker, type OperatorSection } from '../../shared/party/operatorSections'
import { ReasonField } from './adminPartA'
import { SupplierAccountReview } from './SupplierAccountReview'
import { FarmEvidenceSection, PartyDossier, ReviewCheckBar, scrollToReviewSection } from './PartyDossier'

type Dialog =
  | { kind: 'reject' }
  | { kind: 'role'; roleType: string; status: string; fixedRole: boolean }

const UNBOUNDED_SLOT_CAPACITY = 1_000_000
const ROLE_ACTION: Record<string, string> = { Active: 'Khôi phục', Suspended: 'Tạm dừng', Revoked: 'Thu hồi', Pending: 'Đưa về chờ duyệt' }
const EXTERNAL_ROLES = ['Supplier', 'OfftakeBuyer'] as const
const INITIAL_CHECKS = { legal: false, docs: false, map: false, photos: false }

function pendingRoleHint(roleType: string) {
  if (roleType === 'Farmer') return 'Mở khi duyệt hồ sơ hộ nuôi'
  if (roleType === 'Investor') return 'Mở sau xác minh / eKYC'
  return 'Mở khi xác minh đối tác'
}

export default function AdminPartyDetail() {
  const { partyId = '' } = useParams()
  const base = `/api/admin/parties/${encodeURIComponent(partyId)}`
  const party = useGet<PartyResponse>(base)
  const dossier = useGet<PartyDossierResponse>(party.data && !party.data.isPlatform ? `${base}/dossier` : null)
  const [checks, setChecks] = useState(INITIAL_CHECKS)
  const [dialog, setDialog] = useState<Dialog | null>(null)
  const [reason, setReason] = useState('')
  const [sections, setSections] = useState<OperatorSection[]>([])
  const close = () => { setDialog(null); setReason('') }

  useEffect(() => { setChecks(INITIAL_CHECKS) }, [partyId])

  const verify = useSend<PartyResponse, void>('post', `${base}/verify`, {
    success: 'Đã xác minh đối tác.',
    quietError: true,
    onSuccess: () => { setChecks(INITIAL_CHECKS); close() },
  })
  const reject = useSend<PartyResponse, PartyDecisionRequest>('post', `${base}/reject`, {
    success: 'Đã từ chối hồ sơ.',
    quietError: true,
    onSuccess: () => { setChecks(INITIAL_CHECKS); close() },
  })
  const changeRole = useSend<PartyResponse, RoleChangeRequest>('post', `${base}/roles`, {
    success: 'Đã cập nhật vai trò.',
    quietError: true,
    onSuccess: close,
  })
  const approveOperator = useSend<AdminOperatorResponse, ApproveOperatorRequest>(
    'post',
    () => `/api/admin/operators/${dossier.data?.operator?.operatorId ?? 0}/approve`,
    {
      success: 'Đã duyệt hồ sơ hộ nuôi và xác minh đối tác.',
      quietError: true,
      onSuccess: () => { setChecks(INITIAL_CHECKS); close() },
    },
  )

  const open = (next: Dialog) => {
    verify.reset(); reject.reset(); changeRole.reset(); approveOperator.reset()
    setReason(''); setDialog(next)
  }

  return (
    <QueryView query={party}>
      {(p) => {
        const verified = p.verificationStatus === 'Verified'
        const organization = p.partyType !== 'Individual'
        const hasAccount = (dossier.data?.accounts.length ?? 0) > 0
        const op = dossier.data?.operator ?? null
        const needsLegalReview = organization && hasAccount && !p.legalDossierVerified
        const reviewingOperator = !p.isPlatform && op?.status === 'Submitted'
        const reviewingParty = !p.isPlatform && (reviewingOperator || !verified || needsLegalReview)
        const verifyDisabled = organization && (!dossier.isSuccess || (hasAccount && dossier.data?.documents.length === 0))
        const removing = dialog?.kind === 'role' && (dialog.status === 'Suspended' || dialog.status === 'Revoked')
        const primaryAccount = dossier.data?.accounts[0] ?? null
        const docsCount = dossier.data?.documents.length ?? 0
        const hasContact = Boolean(p.phone || dossier.data?.accounts.some((a) => a.phone || a.email))
        const hasLegal = Boolean(p.legalName && hasContact)
        const hasDocs = !organization || !hasAccount || docsCount > 0
        const hasCoords = op ? op.farmLatitude != null && op.farmLongitude != null : false
        const photoCount = op ? (op.farmPhotos?.length ?? (op.hasFarmPhoto ? 1 : 0)) : 0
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

        const rawSteps = [
          {
            key: 'legal' as const,
            targetId: 'review-legal',
            title: 'Thông tin pháp lý & Liên hệ',
            ready: hasLegal,
            checked: checks.legal,
            waitingSub: `${label('partyType', p.partyType)} · chờ kiểm tra thông tin`,
            missingSub: 'Thiếu số điện thoại / email liên hệ',
          },
          {
            key: 'docs' as const,
            targetId: 'review-docs',
            title: organization ? 'Giấy chứng nhận ĐKKD / Pháp lý' : 'Xác minh danh tính cá nhân',
            ready: hasDocs,
            checked: checks.docs,
            waitingSub: organization
              ? (docsCount > 0 ? `Đã nộp ${docsCount} tệp giấy tờ · chờ đối chiếu` : 'Đối tác ngoài (không có tài khoản)')
              : (dossier.data?.accounts.some((a) => a.ekycResult === 'Passed' || a.ekycResult === 'ExceptionApproved') ? 'eKYC đạt · chờ đối chiếu' : 'Đối chiếu CCCD / eKYC cá nhân'),
            missingSub: 'Chưa nộp giấy tờ pháp lý',
          },
          ...(reviewingOperator ? [
            {
              key: 'map' as const,
              targetId: 'review-map',
              title: 'Vị trí cơ sở nuôi trên bản đồ',
              ready: hasCoords,
              checked: checks.map,
              waitingSub: 'Đã ghim vị trí trại · chờ kiểm tra',
              missingSub: 'Chưa ghim vị trí trại trên bản đồ',
            },
            {
              key: 'photos' as const,
              targetId: 'review-photos',
              title: 'Ảnh thực tế dàn nuôi & hộp có số',
              ready: photoCount > 0,
              checked: checks.photos,
              waitingSub: `Đã gửi ${photoCount} ảnh · chờ kiểm tra`,
              missingSub: 'Chưa có ảnh cơ sở nuôi',
            },
          ] : []),
        ]

        const firstUncheckedIndex = rawSteps.findIndex((s) => s.ready && !s.checked)
        const checkedCount = rawSteps.filter((s) => s.ready && s.checked).length
        const allChecked = reviewingParty && checkedCount === rawSteps.length

        const farmDisplaySteps: FlowStep[] = op && !reviewingOperator ? [
          {
            title: 'Vị trí cơ sở nuôi trên bản đồ',
            sub: op.status === 'Approved'
              ? 'Đã duyệt cùng hồ sơ hộ nuôi'
              : hasCoords ? 'Đã ghim vị trí trại · chờ kiểm tra' : 'Chưa ghim vị trí trại trên bản đồ',
            state: op.status === 'Approved' ? 'done' : hasCoords ? 'todo' : 'bad',
            onClick: () => scrollToReviewSection('review-map'),
          },
          {
            title: 'Ảnh thực tế dàn nuôi & hộp có số',
            sub: op.status === 'Approved'
              ? 'Đã duyệt cùng hồ sơ hộ nuôi'
              : photoCount > 0 ? `Đã gửi ${photoCount} ảnh · chờ kiểm tra` : 'Chưa có ảnh cơ sở nuôi',
            state: op.status === 'Approved' ? 'done' : photoCount > 0 ? 'todo' : 'bad',
            onClick: () => scrollToReviewSection('review-photos'),
          },
        ] : []

        const steps: FlowStep[] = [
          ...rawSteps.map((s, idx): FlowStep => {
            if (!reviewingParty) {
              return {
                title: s.title,
                sub: verified ? 'Đã thẩm định' : s.ready ? s.waitingSub : s.missingSub,
                state: verified ? 'done' : s.ready ? 'todo' : 'bad',
                onClick: () => scrollToReviewSection(s.targetId),
              }
            }
            const state: FlowStep['state'] = !s.ready
              ? 'bad'
              : s.checked
                ? 'done'
                : idx === firstUncheckedIndex
                  ? 'now'
                  : 'todo'
            return {
              title: s.title,
              sub: !s.ready ? s.missingSub : s.checked ? 'Đã kiểm tra' : s.waitingSub,
              state,
              onClick: () => scrollToReviewSection(s.targetId),
            }
          }),
          ...farmDisplaySteps,
        ]

        const availableExternalRoles = EXTERNAL_ROLES.filter(
          (roleType) => !p.roles.some((r) => r.roleType === roleType && r.validTo === null && r.status !== 'Revoked'),
        )
        const hasFarmerOrOperator =
          Boolean(op)
          || p.roles.some((r) => r.roleType === 'Farmer' && r.validTo === null && r.status !== 'Revoked')
          || Boolean(dossier.data?.accounts.some((a) => a.roles.includes('OperatorMember')))
        const hasInvestorRole =
          p.roles.some((r) => r.roleType === 'Investor' && r.validTo === null && r.status !== 'Revoked')
          || Boolean(dossier.data?.accounts.some((a) => a.roles.includes('Investor')))
        const roleConflict =
          dialog?.kind === 'role'
          && (dialog.status === 'Active' || dialog.status === 'Pending')
          && (
            (dialog.roleType === 'Investor' && hasFarmerOrOperator)
            || (dialog.roleType === 'Farmer' && hasInvestorRole)
          )

        return (
          <>
            <OpHeading
              crumb={<OpBack href="/admin/parties"><ArrowLeft size={16} /> Đối tác</OpBack>}
              eyebrow={label('partyType', p.partyType)}
              title={p.legalName}
              action={(
                <span className="op-inline">
                  <StatusBadge kind="verification" value={p.verificationStatus} />
                  {op && <StatusBadge kind="operator" value={op.status} />}
                </span>
              )}
            />
            {p.verificationStatus === 'Rejected' && p.rejectReason && <OpNote tone="danger">Lý do từ chối: {p.rejectReason}</OpNote>}

            <div className="op-split">
              <div>
                <div id="review-legal">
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
                    {reviewingParty && (
                      <ReviewCheckBar
                        checked={checks.legal}
                        onChange={(next) => setChecks((prev) => ({ ...prev, legal: next }))}
                        label="Thông tin pháp lý, người đại diện và liên hệ"
                        disabled={!hasLegal}
                        disabledHint="Thiếu thông tin pháp lý hoặc số điện thoại/email liên hệ."
                      />
                    )}
                  </OpPanel>
                </div>

                {!p.isPlatform && (
                  <PartyDossier
                    party={p}
                    dossier={dossier}
                    review={reviewingParty ? {
                      checked: checks.docs,
                      onChange: (next) => setChecks((prev) => ({ ...prev, docs: next })),
                      label: organization
                        ? (hasAccount ? 'Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số' : 'Thông tin hồ sơ đối tác ngoài')
                        : 'Danh tính / kết quả eKYC cá nhân',
                      disabled: !hasDocs,
                      disabledHint: 'Chưa thể xác nhận vì đối tác chưa nộp giấy tờ pháp lý.',
                    } : undefined}
                  />
                )}

                {p.roles.some((r) => r.roleType === 'Supplier' && r.validTo === null && r.status !== 'Revoked') && <SupplierAccountReview partyId={p.partyId} />}

                {op && (
                  <OpPanel
                    title="Hồ sơ cơ sở nuôi (Người nuôi)"
                    accent={op.status === 'Submitted'}
                    action={(
                      <span className="op-inline">
                        <StatusBadge kind="operator" value={op.status} />
                        <a className="op-link op-inline" href={`/admin/operators/${op.operatorId}`}>
                          Trang hộ nuôi <ExternalLink size={14} />
                        </a>
                      </span>
                    )}
                  >
                    {op.status === 'Rejected' && op.rejectionReason && (
                      <OpNote tone="danger">Lý do từ chối hộ nuôi: {op.rejectionReason}</OpNote>
                    )}
                    {op.status === 'Suspended' && op.suspensionReason && (
                      <OpNote tone="danger">
                        Đang tạm dừng: {op.suspensionReason}
                        {op.appealReason ? ` · Kháng nghị: ${op.appealReason}` : ''}
                      </OpNote>
                    )}
                    <FarmEvidenceSection
                      farm={op}
                      review={reviewingOperator ? {
                        mapChecked: checks.map,
                        onMapCheck: (next) => setChecks((prev) => ({ ...prev, map: next })),
                        photosChecked: checks.photos,
                        onPhotosCheck: (next) => setChecks((prev) => ({ ...prev, photos: next })),
                      } : undefined}
                    />
                  </OpPanel>
                )}

                <OpPanel
                  title="Vai trò giao dịch"
                  subtitle="Một đối tác có thể giữ nhiều vai trò trên nền tảng. Vai trò đang chờ duyệt sẽ tự kích hoạt khi hoàn tất thẩm định hồ sơ, không bật thủ công."
                  action={!p.isPlatform && availableExternalRoles.length > 0 ? (
                    <OpBtn sm variant="ghost" onClick={() => open({ kind: 'role', roleType: availableExternalRoles[0], status: verified ? 'Active' : 'Pending', fixedRole: false })}>
                      <Plus size={15} /> Gán vai trò đối tác ngoài
                    </OpBtn>
                  ) : undefined}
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
                        key: 'act', header: '', cell: (r) => {
                          if (r.validTo !== null || p.isPlatform) return null
                          if (r.status === 'Pending') {
                            return <small className="rd-muted">{pendingRoleHint(r.roleType)}</small>
                          }
                          const external = r.roleType === 'Supplier' || r.roleType === 'OfftakeBuyer'
                          return (
                            <span className="op-inline">
                              {r.status === 'Active' && (
                                <OpBtn sm variant="ghost" onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Suspended', fixedRole: true })}>
                                  Tạm dừng
                                </OpBtn>
                              )}
                              {r.status === 'Suspended' && (() => {
                                const blockedByConflict =
                                  (r.roleType === 'Investor' && hasFarmerOrOperator)
                                  || (r.roleType === 'Farmer' && hasInvestorRole)
                                return (
                                  <OpBtn
                                    sm
                                    variant="ghost"
                                    disabled={blockedByConflict}
                                    title={blockedByConflict ? 'Chủ trại và Nhà đầu tư phải tách biệt tài khoản hoàn toàn.' : undefined}
                                    onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Active', fixedRole: true })}
                                  >
                                    Khôi phục
                                  </OpBtn>
                                )
                              })()}
                              {external && r.status !== 'Revoked' && (
                                <OpBtn sm variant="danger" onClick={() => open({ kind: 'role', roleType: r.roleType, status: 'Revoked', fixedRole: true })}>
                                  Thu hồi
                                </OpBtn>
                              )}
                            </span>
                          )
                        },
                      },
                    ]}
                  />
                  {(hasFarmerOrOperator || hasInvestorRole) && (
                    <OpNote tone="info">
                      Quy định tách biệt vai trò Chủ trại và Nhà đầu tư: đối tác Chủ trại và Nhà đầu tư là hai tài khoản riêng biệt, không thể cấp đồng thời hai vai trò này.
                    </OpNote>
                  )}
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
                        {
                          key: 'geo', header: 'Vị trí bản đồ',
                          cell: (s) => (s.latitude !== null && s.longitude !== null
                            ? <OpBadge tone="info">Đã ghim vị trí</OpBadge>
                            : <span className="op-warn">Chưa ghim</span>),
                        },
                      ]}
                    />
                  </OpPanel>
                )}
              </div>

              <OpAside>
                <div className="admin-review-aside__head">
                  <h2 className="rd-h3">Đối chiếu thẩm định</h2>
                  {reviewingParty
                    ? <OpBadge tone={allChecked ? 'ok' : 'warn'}>{checkedCount}/{rawSteps.length} đã kiểm</OpBadge>
                    : <StatusBadge kind="verification" value={p.verificationStatus} />}
                </div>

                {!p.isPlatform && <OpFlow steps={steps} />}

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

                {reviewingParty && (
                  <div className="admin-review-aside__actions">
                    {!allChecked && (
                      <small className="rd-muted">
                        Tick xác nhận đủ {rawSteps.length} mục ở cột trái ({checkedCount}/{rawSteps.length}) để mở nút duyệt.
                      </small>
                    )}
                    {Boolean(approveOperator.error || verify.error) && (
                      <OpNote tone="danger">Không thể hoàn tất xét duyệt. Vui lòng kiểm tra lại hồ sơ.</OpNote>
                    )}
                    {reviewingOperator ? (
                      <OpBtn
                        full
                        variant="primary"
                        disabled={!allChecked || approveOperator.isPending}
                        onClick={() => approveOperator.mutate({ approvedSlotCapacity: UNBOUNDED_SLOT_CAPACITY })}
                      >
                        <Check size={16} /> {approveOperator.isPending ? 'Đang duyệt…' : 'Duyệt hồ sơ hộ nuôi'}
                      </OpBtn>
                    ) : (
                      <OpBtn
                        full
                        variant="primary"
                        disabled={!allChecked || verifyDisabled || verify.isPending}
                        onClick={() => verify.mutate(undefined, { onError: () => void dossier.refetch() })}
                      >
                        <BadgeCheck size={16} /> {verify.isPending ? 'Đang xác minh…' : 'Xác minh đối tác'}
                      </OpBtn>
                    )}
                    {p.verificationStatus !== 'Rejected' && (
                      <OpBtn full variant="danger" onClick={() => open({ kind: 'reject' })}>
                        <XCircle size={16} /> Từ chối hồ sơ
                      </OpBtn>
                    )}
                  </div>
                )}

                {op && (
                  <a className="rd-btn rd-btn--ghost rd-btn--block" href={`/admin/operators/${op.operatorId}`}>
                    Mở trang xét duyệt hộ nuôi
                  </a>
                )}

                <small className="rd-muted">
                  Mọi quyết định xác minh, từ chối và đổi trạng thái vai trò đều ghi nhận người duyệt và thời điểm vào Nhật ký kiểm toán.
                </small>
              </OpAside>
            </div>

            {dialog?.kind === 'reject' && (
              <OpConfirm
                title={reviewingOperator ? 'Từ chối hồ sơ hộ nuôi & đối tác' : 'Từ chối hồ sơ đối tác'}
                sub={p.legalName}
                confirmLabel="Từ chối"
                variant="danger"
                pending={reject.isPending}
                error={reject.error}
                disabled={!reason.trim() || (!!reviewingOperator && sections.length === 0)}
                onConfirm={() => reject.mutate({ reason: reason.trim(), ...(reviewingOperator ? { sections } : {}) })}
                onClose={close}
              >
                {reviewingOperator && <SectionPicker value={sections} onChange={setSections} />}
                <ReasonField value={reason} onChange={setReason} label="Lý do từ chối" />
              </OpConfirm>
            )}

            {dialog?.kind === 'role' && (
              <OpConfirm
                title={dialog.fixedRole ? `${ROLE_ACTION[dialog.status] ?? 'Đổi trạng thái'}: ${label('roleType', dialog.roleType)}` : 'Gán vai trò đối tác ngoài'}
                sub={p.legalName}
                confirmLabel={dialog.fixedRole ? ROLE_ACTION[dialog.status] ?? 'Lưu' : 'Gán vai trò'}
                variant={removing ? 'danger' : 'primary'}
                pending={changeRole.isPending}
                error={changeRole.error}
                disabled={(removing && !reason.trim()) || roleConflict}
                onConfirm={() => changeRole.mutate({ roleType: dialog.roleType, status: dialog.status, note: reason.trim() || null })}
                onClose={close}
              >
                {roleConflict && (
                  <OpNote tone="danger">
                    Không thể cấp hoặc khôi phục vai trò {label('roleType', dialog.roleType)} vì đối tác đã gắn với vai trò {dialog.roleType === 'Investor' ? 'Chủ trại / Người nuôi' : 'Nhà đầu tư'} (tách biệt Chủ trại và Nhà đầu tư).
                  </OpNote>
                )}
                {!dialog.fixedRole && (
                  <div className="op-form__row">
                    <Field name="roleType" label="Vai trò đối tác ngoài">
                      <Select value={dialog.roleType} onChange={(e) => setDialog({ ...dialog, roleType: e.target.value })}>
                        {availableExternalRoles.map((roleType) => (
                          <option key={roleType} value={roleType}>{label('roleType', roleType)}</option>
                        ))}
                      </Select>
                    </Field>
                    <Field name="status" label="Trạng thái">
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
