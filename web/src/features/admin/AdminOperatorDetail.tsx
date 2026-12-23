/* /admin/operators/:id — Trang xét duyệt chi tiết hồ sơ hộ nuôi (UC05):
   Bố cục 2 cột .op-split + OpAside. Khi hồ sơ đang Chờ duyệt, Quản trị viên tick xác nhận từng mục ở cột trái
   thì mục tương ứng ở cột phải mới chuyển tích xanh và mở khóa nút Duyệt hồ sơ. */
import { useEffect, useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, Check, ExternalLink, Pause, X } from '../../shared/ui/icons'
import type {
  AdminOperatorResponse, ApproveOperatorRequest, OperatorDecisionRequest, PartyDossierResponse, PartyResponse,
} from '../../shared/api/api.gen'
import { useAuthStore } from '../../shared/auth/authStore'
import {
  Checkbox, OpAside, OpBack, OpBadge, OpBtn, OpConfirm, OpDl, OpEmpty, OpFlow, OpHeading, OpKv, OpNote, OpPanel, QueryView, StatusBadge,
  formatDate, label, useGet, useSend, type FlowStep,
} from '../../shared/ui/console'
import { SectionPicker, type OperatorSection } from '../../shared/party/operatorSections'
import { ReasonField } from './adminPartA'
import TaxCheckCard from './TaxCheckCard'
import { FarmEvidenceSection, PartyDocumentGallery, PrivacyAssuranceNote, ReviewCheckBar, scrollToReviewSection } from './PartyDossier'

const UNBOUNDED_SLOT_CAPACITY = 1_000_000
type Action = 'reject' | 'suspend' | 'reinstate'

const ACTION_TEXT: Record<Action, { title: string; confirm: string; done: string }> = {
  reject: { title: 'Từ chối hồ sơ hộ nuôi', confirm: 'Từ chối', done: 'Đã từ chối hồ sơ hộ nuôi.' },
  suspend: { title: 'Tạm dừng hộ nuôi', confirm: 'Tạm dừng', done: 'Đã tạm dừng hộ nuôi.' },
  reinstate: { title: 'Khôi phục hộ nuôi', confirm: 'Khôi phục', done: 'Đã khôi phục hộ nuôi.' },
}

const INITIAL_CHECKS = { legal: false, docs: false, map: false, photos: false }

export default function AdminOperatorDetail() {
  const admin = useAuthStore((s) => s.user)
  const { id = '' } = useParams()
  const valid = /^\d+$/.test(id) && Number(id) > 0
  const farmQuery = useGet<AdminOperatorResponse>(valid ? `/api/admin/operators/${id}` : null)
  const partyId = farmQuery.data?.partyId ?? null
  const partyQuery = useGet<PartyResponse>(partyId ? `/api/admin/parties/${partyId}` : null)
  const dossierQuery = useGet<PartyDossierResponse>(partyId ? `/api/admin/parties/${partyId}/dossier` : null)

  const [checks, setChecks] = useState(INITIAL_CHECKS)
  const [action, setAction] = useState<Action | null>(null)
  const [reason, setReason] = useState('')
  const [identifierMismatch, setIdentifierMismatch] = useState(false)
  const [sections, setSections] = useState<OperatorSection[]>([])
  const close = () => { setAction(null); setReason(''); setIdentifierMismatch(false); setSections([]) }

  useEffect(() => { setChecks(INITIAL_CHECKS) }, [id])

  const approve = useSend<AdminOperatorResponse, ApproveOperatorRequest>(
    'post',
    `/api/admin/operators/${id}/approve`,
    { success: 'Đã duyệt hồ sơ hộ nuôi.', quietError: true, onSuccess: () => setChecks(INITIAL_CHECKS) },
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
        const hasLegal = Boolean(farm.legalName && farm.taxCode)
        const hasDocs = individual || docs.length > 0
        const hasCoords = farm.farmLatitude != null && farm.farmLongitude != null
        const photoCount = farm.farmPhotos?.length ?? (farm.hasFarmPhoto ? 1 : 0)
        const reviewing = farm.status === 'Submitted'
        const approved = farm.status === 'Approved'

        const rawSteps = [
          {
            key: 'legal' as const,
            targetId: 'review-legal',
            title: 'Thông tin pháp lý & Liên hệ',
            ready: hasLegal,
            checked: checks.legal,
            waitingSub: `${partyType ? label('partyType', partyType) : 'Chưa rõ loại hình'} · ${primaryAccount?.phone ?? party?.phone ?? 'chưa có SĐT'}`,
            missingSub: 'Thiếu tên pháp lý hoặc mã định danh',
          },
          {
            key: 'docs' as const,
            targetId: 'review-docs',
            title: individual ? 'Đối chiếu CCCD cá nhân' : 'Giấy chứng nhận đăng ký kinh doanh',
            ready: hasDocs,
            checked: checks.docs,
            waitingSub: individual
              ? (primaryAccount?.ekycResult ? `eKYC: ${label('kyc', primaryAccount.ekycResult)}` : 'Đối chiếu CCCD trực tiếp')
              : `Đã nộp ${docs.length} tệp giấy tờ · chờ đối chiếu`,
            missingSub: 'Chưa có tệp giấy chứng nhận ĐKKD',
          },
          {
            key: 'map' as const,
            targetId: 'review-map',
            title: 'Vị trí cơ sở nuôi trên bản đồ',
            ready: hasCoords,
            checked: checks.map,
            waitingSub: 'Đã ghim vị trí trại · chờ kiểm tra',
            missingSub: 'Chưa ghim vị trí trên bản đồ',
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
        ]

        const firstUncheckedIndex = rawSteps.findIndex((s) => s.ready && !s.checked)
        const checkedCount = rawSteps.filter((s) => s.ready && s.checked).length
        const allChecked = reviewing && checkedCount === rawSteps.length

        const steps: FlowStep[] = rawSteps.map((s, idx) => {
          if (!reviewing) {
            return {
              title: s.title,
              sub: approved ? 'Đã thẩm định' : s.ready ? s.waitingSub : s.missingSub,
              state: approved ? 'done' : s.ready ? 'todo' : 'bad',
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
        })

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
                <div id="review-legal">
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
                    {reviewing && farm.taxCode && <TaxCheckCard operatorId={farm.operatorId} taxCode={farm.taxCode} legalName={farm.legalName} />}
                    {reviewing && (
                      <ReviewCheckBar
                        checked={checks.legal}
                        onChange={(next) => setChecks((prev) => ({ ...prev, legal: next }))}
                        label="Thông tin pháp lý, mã định danh và người đại diện"
                        disabled={!hasLegal}
                        disabledHint="Hồ sơ thiếu tên pháp lý hoặc mã định danh."
                      />
                    )}
                  </OpPanel>
                </div>

                <div id="review-docs">
                  <OpPanel title="Giấy chứng nhận đăng ký kinh doanh & Căn cứ pháp lý">
                    <PrivacyAssuranceNote />
                    {individual ? (
                      <OpNote>Đối tác cá nhân không nộp giấy ĐKKD. Đối chiếu số CCCD ({farm.taxCode}) với thông tin khai trước khi xác nhận.</OpNote>
                    ) : partyId && docs.length > 0 ? (
                      <PartyDocumentGallery partyId={partyId} documents={docs} />
                    ) : (
                      <OpNote tone="danger">Chưa thấy tệp giấy chứng nhận đăng ký kinh doanh trong hồ sơ đối tác.</OpNote>
                    )}
                    {reviewing && (
                      <ReviewCheckBar
                        checked={checks.docs}
                        onChange={(next) => setChecks((prev) => ({ ...prev, docs: next }))}
                        label={individual ? 'Đã đối chiếu số CCCD cá nhân với thông tin khai' : 'Giấy chứng nhận ĐKKD khớp tên pháp lý và mã số'}
                        disabled={!hasDocs}
                        disabledHint="Chưa thể xác nhận vì hồ sơ chưa có tệp giấy chứng nhận ĐKKD."
                      />
                    )}
                  </OpPanel>
                </div>

                <OpPanel title="Cơ sở nuôi chính & Ảnh dàn hộp thực tế">
                  <FarmEvidenceSection
                    farm={farm}
                    review={reviewing ? {
                      mapChecked: checks.map,
                      onMapCheck: (next) => setChecks((prev) => ({ ...prev, map: next })),
                      photosChecked: checks.photos,
                      onPhotosCheck: (next) => setChecks((prev) => ({ ...prev, photos: next })),
                    } : undefined}
                  />
                </OpPanel>
              </div>

              <OpAside>
                <div className="admin-review-aside__head">
                  <h2 className="rd-h3">Thẩm định hồ sơ</h2>
                  {reviewing
                    ? <OpBadge tone={allChecked ? 'ok' : 'warn'}>{checkedCount}/{rawSteps.length} đã kiểm</OpBadge>
                    : <StatusBadge kind="operator" value={farm.status} />}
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

                {reviewing && (
                  <div className="admin-review-aside__actions">
                    {!allChecked && (
                      <small className="rd-muted">
                        Tick xác nhận đủ {rawSteps.length} mục ở cột trái ({checkedCount}/{rawSteps.length}) để mở nút duyệt hồ sơ.
                      </small>
                    )}
                    {approve.error ? <OpNote tone="danger">Không duyệt được hồ sơ. Kiểm tra lại thông tin.</OpNote> : null}
                    <OpBtn
                      full
                      variant="primary"
                      disabled={!allChecked || approve.isPending}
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
                disabled={!reason.trim() || (action === 'reject' && sections.length === 0)}
                onConfirm={() => decide.mutate({
                  reason: reason.trim(),
                  ...(action === 'reject' ? { sections } : {}),
                  ...(action === 'reject' && identifierMismatch ? { taxIdentifierMismatch: true } : {}),
                })}
                onClose={close}
              >
                {action === 'reject' && <SectionPicker value={sections} onChange={setSections} />}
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
