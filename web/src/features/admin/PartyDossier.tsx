/* Khối "Căn cứ xác minh" và "Hồ sơ cơ sở nuôi" dùng chung trong trang đối tác và trang xét duyệt hộ nuôi.
   GET /api/admin/parties/{partyId}/dossier; tệp giấy tờ qua …/documents/{id}/file; ảnh trại qua /api/admin/operators/{id}/farm-photos/{photoId}. */
import { lazy, Suspense } from 'react'
import type { UseQueryResult } from '@tanstack/react-query'
import { AlertCircle, Check, MapPin, ShieldCheck } from '../../shared/ui/icons'
import type { AdminOperatorResponse, PartyDocumentResponse, PartyDossierResponse, PartyResponse } from '../../shared/api/api.gen'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import { AuthImage, OpKv, OpNote, OpPanel, QueryView, StatusBadge, formatDate, label } from '../../shared/ui/console'

const LocationMap = lazy(() => import('../../shared/party/LeafletLocationMap'))

export function scrollToReviewSection(id: string) {
  document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'center' })
}

export function ReviewCheckBar({ checked, onChange, label: text, disabled, disabledHint }: {
  checked: boolean
  onChange: (next: boolean) => void
  label: string
  disabled?: boolean
  disabledHint?: string
}) {
  if (disabled) {
    return (
      <div className="admin-checkbar admin-checkbar--disabled" role="status">
        <AlertCircle size={17} aria-hidden="true" />
        <span>{disabledHint ?? 'Thiếu dữ liệu cần thiết để xác nhận mục này.'}</span>
      </div>
    )
  }
  return (
    <button
      type="button"
      role="checkbox"
      aria-checked={checked}
      className={`admin-checkbar ${checked ? 'is-checked' : ''}`}
      onClick={() => onChange(!checked)}
    >
      <span className="admin-checkbar__box" aria-hidden="true">
        {checked && <Check size={14} strokeWidth={2.75} />}
      </span>
      <span>{checked ? `Đã kiểm tra: ${text}` : `Tick xác nhận: ${text}`}</span>
    </button>
  )
}

export function PrivacyAssuranceNote({ text }: { text?: string }) {
  return (
    <div className="admin-privacy-note">
      <ShieldCheck size={16} aria-hidden="true" />
      <span>
        {text ?? 'Giấy tờ đăng ký kinh doanh và số định danh được mã hóa lưu trữ riêng tư (chỉ chủ hồ sơ và Quản trị viên xét duyệt được xem), tuyệt đối không hiển thị công khai.'}
      </span>
    </div>
  )
}

export function PartyDocumentGallery({ partyId, documents }: { partyId: number; documents: PartyDocumentResponse[] }) {
  const base = `/api/admin/parties/${partyId}`
  return (
    <div className="admin-review-gallery">
      {documents.map((doc) => (
        <figure key={doc.documentId} className="op-gallery__item">
          <PartyDocumentFile document={doc} path={`${base}/documents/${doc.documentId}/file`} />
          <figcaption>
            <b>{label('partyDocument', doc.docType)}</b>
            <small className="rd-muted">{[doc.note, `gửi ${formatDate(doc.uploadedAt)}`].filter(Boolean).join(' · ')}</small>
          </figcaption>
        </figure>
      ))}
    </div>
  )
}

export interface FarmReviewChecks {
  mapChecked: boolean
  onMapCheck: (next: boolean) => void
  photosChecked: boolean
  onPhotosCheck: (next: boolean) => void
}

export function FarmEvidenceSection({ farm, review }: { farm: AdminOperatorResponse; review?: FarmReviewChecks }) {
  const hasCoords = farm.farmLatitude != null && farm.farmLongitude != null
  const photos = farm.farmPhotos ?? []
  const photoCount = photos.length > 0 ? photos.length : farm.hasFarmPhoto ? 1 : 0

  return (
    <div className="op-stack">
      <div id="review-map" className="op-stack">
        <OpKv
          items={[
            { label: 'Tên cơ sở khai báo', value: farm.legalName },
            { label: 'Địa chỉ cơ sở nuôi chính (Cơ sở 1)', value: farm.farmAddress },
            { label: 'Ngày gửi hồ sơ', value: farm.submittedAt ? formatDate(farm.submittedAt) : 'Chưa gửi' },
          ]}
        />

        {hasCoords ? (
          <div className="admin-review-map">
            <Suspense fallback={<div className="op-state">Đang tải bản đồ…</div>}>
              <LocationMap
                readOnly
                disabled
                height={240}
                label="Bản đồ vị trí cơ sở nuôi"
                center={{ latitude: farm.farmLatitude!, longitude: farm.farmLongitude! }}
                initialZoom={16}
                focusPoint={null}
                wardView={false}
                position={{ latitude: farm.farmLatitude!, longitude: farm.farmLongitude! }}
                onSelect={() => {}}
              />
            </Suspense>
          </div>
        ) : (
          <OpNote tone="danger">Cơ sở nuôi chưa có vị trí ghim trên bản đồ.</OpNote>
        )}

        {review && (
          <ReviewCheckBar
            checked={review.mapChecked}
            onChange={review.onMapCheck}
            label="Địa chỉ và vị trí ghim cơ sở nuôi trên bản đồ"
            disabled={!hasCoords}
            disabledHint="Chưa thể xác nhận vì cơ sở nuôi chưa ghim vị trí trên bản đồ."
          />
        )}
      </div>

      <div id="review-photos">
        <div className="op-between" style={{ marginBottom: 10 }}>
          <b>Ảnh thực tế dàn nuôi và hộp có số ({photoCount})</b>
          {hasCoords && (
            <small className="rd-muted op-inline">
              <MapPin size={13} aria-hidden="true" /> Đã ghim vị trí trại
            </small>
          )}
        </div>
        {photos.length > 0 ? (
          <div className="admin-review-gallery">
            {photos.map((photo, index) => (
              <figure key={photo.photoId} className="op-gallery__item">
                <AuthImage
                  path={`/api/admin/operators/${farm.operatorId}/farm-photos/${photo.photoId}`}
                  alt={`Ảnh dàn nuôi và hộp có số ${index + 1}`}
                />
                <figcaption>
                  <b>Ảnh cơ sở #{index + 1}</b>
                  <small className="rd-muted">gửi {formatDate(photo.createdAt)}</small>
                </figcaption>
              </figure>
            ))}
          </div>
        ) : farm.hasFarmPhoto ? (
          <div className="admin-review-gallery">
            <figure className="op-gallery__item">
              <AuthImage path={`/api/admin/operators/${farm.operatorId}/farm-photo`} alt="Ảnh dàn nuôi và hộp có số" />
              <figcaption>
                <b>Ảnh cơ sở nuôi</b>
              </figcaption>
            </figure>
          </div>
        ) : (
          <OpNote>Chưa có ảnh dàn nuôi và hộp có số.</OpNote>
        )}

        {review && (
          <ReviewCheckBar
            checked={review.photosChecked}
            onChange={review.onPhotosCheck}
            label="Ảnh thực tế dàn nuôi và hộp có đánh số"
            disabled={photoCount === 0}
            disabledHint="Chưa thể xác nhận vì chưa có ảnh thực tế dàn nuôi và hộp có số."
          />
        )}
      </div>
    </div>
  )
}

export interface DossierReviewCheck {
  checked: boolean
  onChange: (next: boolean) => void
  label: string
  disabled?: boolean
  disabledHint?: string
}

export function PartyDossier({ party, dossier, showAccounts = false, review }: {
  party: PartyResponse
  dossier: UseQueryResult<PartyDossierResponse>
  showAccounts?: boolean
  review?: DossierReviewCheck
}) {
  const organization = party.partyType !== 'Individual'

  return (
    <div id="review-docs">
      <OpPanel
        title="Căn cứ xác minh"
        subtitle="Tổ chức gửi giấy tờ pháp lý dạng PDF hoặc ảnh. Cá nhân xác minh bằng eKYC, hệ thống không lưu ảnh giấy tờ tuỳ thân."
      >
        <QueryView query={dossier}>
          {(d) => (
            <div className="op-stack">
              <PrivacyAssuranceNote />

              {organization ? (
                d.documents.length > 0 ? (
                  <PartyDocumentGallery partyId={party.partyId} documents={d.documents} />
                ) : d.accounts.length > 0 ? (
                  <OpNote>Đối tác chưa gửi giấy tờ pháp lý. Hãy yêu cầu đối tác gửi tệp trong mục Hồ sơ đối tác.</OpNote>
                ) : (
                  <OpNote>Hãy đối chiếu thông tin hồ sơ trước khi xác minh đối tác này.</OpNote>
                )
              ) : (
                <OpNote>Đối tác cá nhân xác minh danh tính qua eKYC; hệ thống không lưu ảnh CCCD gốc (BR-010).</OpNote>
              )}

              {showAccounts && (
                d.accounts.length === 0 ? (
                  <small className="rd-muted">Đối tác này không có tài khoản đăng nhập.</small>
                ) : (
                  <div>
                    {d.accounts.map((a) => (
                      <div key={a.userId} className="op-party-acct">
                        <div>
                          <b>{a.fullName}</b>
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

              {review && (
                <ReviewCheckBar
                  checked={review.checked}
                  onChange={review.onChange}
                  label={review.label}
                  disabled={review.disabled}
                  disabledHint={review.disabledHint}
                />
              )}
            </div>
          )}
        </QueryView>
      </OpPanel>
    </div>
  )
}
