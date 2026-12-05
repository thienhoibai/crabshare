/* /admin/operators/:id — Trang xét duyệt chi tiết hồ sơ hộ nuôi (UC05):
   Gom toàn bộ thông tin pháp lý, tài khoản đại diện, giấy chứng nhận ĐKKD, bản đồ vị trí trại và ảnh thực tế dàn hộp vào bố cục 2 cột .op-split + OpAside. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, Check, ExternalLink, Pause, X } from 'lucide-react'
import type {
  AdminOperatorResponse, ApproveOperatorRequest, OperatorDecisionRequest, PartyDossierResponse, PartyResponse,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  Checkbox, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpDl, OpEmpty, OpFlow, OpHeading, OpKv, OpNote, OpPanel, QueryView, StatusBadge,
  formatDate, label, useGet, useSend, type FlowStep,
} from '../../shared/ui/console'
import { ReasonField } from './adminPartA'
import { FarmEvidenceSection, PartyDocumentGallery, PrivacyAssuranceNote } from './PartyDossier'

const UNBOUNDED_SLOT_CAPACITY = 1_000_000
type Action = 'reject' | 'suspend' | 'reinstate'

const ACTION_TEXT: Record<Action, { title: string; confirm: string; done: string }> = {
  reject: { title: 'Từ chối hồ sơ hộ nuôi', confirm: 'Từ chối', done: 'Đã từ chối hồ sơ hộ nuôi.' },
  suspend: { title: 'Tạm dừng hộ nuôi', confirm: 'Tạm dừng', done: 'Đã tạm dừng hộ nuôi.' },
  reinstate: { title: 'Khôi phục hộ nuôi', confirm: 'Khôi phục', done: 'Đã khôi phục hộ nuôi.' },
}

export default function AdminOperatorDetail() {
  const admin = useAuthStore((s) => s.user)
  const { id = '' } = useParams()
  const valid = /^\d+$/.test(id) && Number(id) > 0
  const farmQuery = useGet<AdminOperatorResponse>(valid ? `/api/admin/operators/${id}` : null)
  const partyId = farmQuery.data?.partyId ?? null
  const partyQuery = useGet<PartyResponse>(partyId ? `/api/admin/parties/${partyId}` : null)
  const dossierQuery = useGet<PartyDossierResponse>(partyId ? `/api/admin/parties/${partyId}/dossier` : null)

  const [confirmed, setConfirmed] = useState(false)
  const [action, setAction] = useState<Action | null>(null)
  const [reason, setReason] = useState('')
  const [identifierMismatch, setIdentifierMismatch] = useState(false)
  const close = () => { setAction(null); setReason(''); setIdentifierMismatch(false) }

  const approve = useSend<AdminOperatorResponse, ApproveOperatorRequest>(
    'post',
    `/api/admin/operators/${id}/approve`,
    { success: 'Đã duyệt hồ sơ hộ nuôi.', quietError: true, onSuccess: () => setConfirmed(false) },
  )
  const decide = useSend<AdminOperatorResponse, OperatorDecisionRequest>(
    'post',
    () => `/api/admin/operators/${id}/${action}`,
    { success: () => (action ? ACTION_TEXT[action].done : 'Đã lưu.'), quietError: true, onSuccess: close },
  )

  if (!valid) {
    return (
      <>
        <OpHeading crumb={<OpBack href="/admin/operators"><ArrowLeft size={16} /> Hộ nuôi</OpBack>} eyebrow="Đối tác và tài khoản" title="Không tìm thấy hộ nuôi" />
        <OpEmpty title="Mã hồ sơ hộ nuôi không hợp lệ" />
      </>
    )
  }

  return (
    <QueryView query={farmQuery}>
      {(farm) => {
        const party = partyQuery.data ?? null
        const dossier = dossierQuery.data ?? null
        const partyType = farm.partyType ?? party?.partyType ?? null
        const individual = partyType === 'Individual'
        const company = partyType === 'Company'
        const taxLabel = company ? 'Mã số thuế doanh nghiệp' : individual ? 'Số CCCD' : 'Số định danh của chủ hộ'
        const primaryAccount = dossier?.accounts[0] ?? null
        const docs = dossier?.documents ?? []
        const hasCoords = farm.farmLatitude != null && farm.farmLongitude != null
        const photoCount = farm.farmPhotos?.length ?? (farm.hasFarmPhoto ? 1 : 0)

        const steps: FlowStep[] = [
          {
            title: 'Thông tin pháp lý & Liên hệ',
            sub: `${partyType ? label('partyType', partyType) : 'Chưa rõ loại hình'} · ${primaryAccount?.phone ?? party?.phone ?? 'chưa có SĐT'}`,
            state: farm.legalName && farm.taxCode ? 'done' : 'bad',
          },
          individual
            ? {
                title: 'Đối chiếu CCCD cá nhân',
                sub: primaryAccount?.ekycResult ? `eKYC: ${label('kyc', primaryAccount.ekycResult)}` : 'Đối chiếu CCCD trực tiếp khi xét duyệt',
                state: primaryAccount?.ekycResult === 'Passed' ? 'done' : 'now',
              }
            : {
                title: 'Giấy chứng nhận đăng ký kinh doanh',
                sub: docs.length > 0 ? `Đã nộp ${docs.length} tệp giấy tờ` : 'Chưa có giấy chứng nhận ĐKKD',
                state: docs.length > 0 ? 'done' : 'bad',
              },
          {
            title: 'Vị trí cơ sở nuôi trên bản đồ',
            sub: hasCoords ? 'Đã xác nhận ghim tọa độ' : 'Thiếu tọa độ bản đồ',
            state: hasCoords ? 'done' : 'bad',
          },
          {
            title: 'Ảnh thực tế dàn nuôi & hộp có số',
            sub: photoCount > 0 ? `Đã gửi ${photoCount} ảnh` : 'Chưa có ảnh cơ sở nuôi',
            state: photoCount > 0 ? 'done' : 'bad',
          },
        ]

        return (
          <>
            <OpHeading
              crumb={<OpBack href="/admin/operators"><ArrowLeft size={16} /> Hộ nuôi</OpBack>}
              eyebrow={[party?.partyCode, partyType ? label('partyType', partyType) : null].filter(Boolean).join(' · ') || 'Hồ sơ hộ nuôi'}
              title={farm.legalName}
              action={(
                <span className="op-inline">
                  <StatusBadge kind="operator" value={farm.status} />
                  {farm.status === 'Suspended' && farm.appealReason && <OpBadge tone="warn">Có kháng nghị</OpBadge>}
                </span>
              )}
            />

            {farm.status === 'Rejected' && farm.rejectionReason && (
              <OpNote tone="danger"><b>Lý do từ chối:</b> {farm.rejectionReason}</OpNote>
            )}
            {farm.status === 'Suspended' && farm.suspensionReason && (
              <OpNote tone="danger">
                <b>Lý do tạm dừng:</b> {farm.suspensionReason}
                {farm.appealReason ? <> — <b>Kháng nghị của hộ nuôi:</b> {farm.appealReason}</> : null}
              </OpNote>
            )}

            <div className="op-split">
              <div>
                <OpPanel
                  title="Thông tin pháp lý & Người đại diện"
                  action={partyId ? (
                    <a className="op-link op-inline" href={`/admin/parties/${partyId}`}>
                      Hồ sơ đối tác <ExternalLink size={14} />
                    </a>
                  ) : undefined}
                >
                  <OpKv
                    items={[
                      { label: 'Loại hình đối tác', value: partyType ? label('partyType', partyType) : '—' },
                      { label: 'Tên pháp lý', value: farm.legalName },
                      { label: taxLabel, value: <span className="op-mono">{farm.taxCode}</span> },
                      { label: 'Số đăng ký kinh doanh', value: individual ? 'Không có (cá nhân)' : <span className="op-mono">{farm.businessRegNo ?? party?.registrationNo ?? '—'}</span> },
                      { label: 'Người đại diện', value: party?.representative ?? primaryAccount?.fullName ?? '—' },
                      { label: 'Liên hệ (Email / SĐT)', value: [primaryAccount?.email, party?.phone ?? primaryAccount?.phone].filter(Boolean).join(' · ') || '—' },
                    ]}
                  />
                </OpPanel>

                <OpPanel title="Giấy chứng nhận đăng ký kinh doanh & Căn cứ pháp lý">
                  <PrivacyAssuranceNote />
                  {individual ? (
                    <OpNote>Đối tác cá nhân không nộp giấy ĐKKD. Đối chiếu số CCCD ({farm.taxCode}) với thông tin khai trước khi xác nhận.</OpNote>
                  ) : partyId && docs.length > 0 ? (
                    <PartyDocumentGallery partyId={partyId} documents={docs} />
                  ) : (
                    <OpNote tone="danger">Chưa thấy tệp giấy chứng nhận đăng ký kinh doanh trong hồ sơ đối tác.</OpNote>
                  )}
                </OpPanel>

                <OpPanel title="Cơ sở nuôi chính & Ảnh dàn hộp thực tế">
                  <FarmEvidenceSection farm={farm} />
                </OpPanel>
              </div>

              <OpAside>
                <div className="admin-review-aside__head">
                  <h2 className="rd-h3">Thẩm định hồ sơ</h2>
                  <StatusBadge kind="operator" value={farm.status} />
                </div>

                <OpFlow steps={steps} />

                <OpDl
                  items={[
                    { label: 'Mã đối tác', value: party?.partyCode ? <span className="op-mono">{party.partyCode}</span> : '—' },
                    { label: 'Ngày gửi', value: farm.submittedAt ? formatDate(farm.submittedAt) : '—' },
                    ...(farm.approvedAt ? [{ label: 'Ngày duyệt', value: formatDate(farm.approvedAt) }] : []),
                    { label: 'Người xét duyệt', value: admin ? admin.fullName : 'Quản trị viên' },
                  ]}
                />

                {farm.status === 'Submitted' && (
                  <div className="admin-review-aside__actions">
                    <Checkbox checked={confirmed} onChange={setConfirmed}>
                      {individual
                        ? 'Đã đối chiếu CCCD với thông tin khai và ảnh cơ sở nuôi'
                        : 'Đã đối chiếu mã số thuế, giấy chứng nhận ĐKKD và ảnh cơ sở nuôi'}
                    </Checkbox>
                    {approve.error ? <OpNote tone="danger">Không duyệt được hồ sơ. Kiểm tra lại thông tin.</OpNote> : null}
                    <OpBtn
                      full
                      variant="primary"
                      disabled={!confirmed || approve.isPending}
                      onClick={() => approve.mutate({ approvedSlotCapacity: UNBOUNDED_SLOT_CAPACITY })}
                    >
                      <Check size={16} /> {approve.isPending ? 'Đang duyệt…' : 'Duyệt hồ sơ hộ nuôi'}
                    </OpBtn>
                    <OpBtn full variant="danger" onClick={() => { decide.reset(); setAction('reject') }}>
                      <X size={16} /> Từ chối hồ sơ
                    </OpBtn>
                  </div>
                )}

                {farm.status === 'Approved' && (
                  <div className="admin-review-aside__actions">
                    <OpBtn full variant="danger" onClick={() => { decide.reset(); setAction('suspend') }}>
                      <Pause size={16} /> Tạm dừng hộ nuôi
                    </OpBtn>
                  </div>
                )}

                {farm.status === 'Suspended' && (
                  <div className="admin-review-aside__actions">
                    <OpBtn full variant="primary" onClick={() => { decide.reset(); setAction('reinstate') }}>
                      <Check size={16} /> Khôi phục hộ nuôi
                    </OpBtn>
                  </div>
                )}

                {partyId && (
                  <a className="rd-btn rd-btn--ghost rd-btn--block" href={`/admin/parties/${partyId}`}>
                    Mở hồ sơ đối tác
                  </a>
                )}
              </OpAside>
            </div>

            {action && (
              <OpConfirm
                title={ACTION_TEXT[action].title}
                sub={farm.legalName}
                confirmLabel={ACTION_TEXT[action].confirm}
                variant={action === 'reinstate' ? 'primary' : 'danger'}
                pending={decide.isPending}
                error={decide.error}
                disabled={!reason.trim()}
                onConfirm={() => decide.mutate({
                  reason: reason.trim(),
                  ...(action === 'reject' && identifierMismatch ? { taxIdentifierMismatch: true } : {}),
                })}
                onClose={close}
              >
                <ReasonField label={action === 'reinstate' ? 'Lý do khôi phục' : undefined} value={reason} onChange={setReason} />
                {action === 'reject' && (
                  <Checkbox checked={identifierMismatch} onChange={setIdentifierMismatch}>
                    Số định danh hoặc mã số thuế không khớp
                  </Checkbox>
                )}
                {action === 'suspend' && (
                  <OpNote tone="danger">Hộ nuôi tạm dừng không tạo được Lô mới; các Lô đang chạy vẫn tiếp tục tới quyết toán.</OpNote>
                )}
              </OpConfirm>
            )}
          </>
        )
      }}
    </QueryView>
  )
}
