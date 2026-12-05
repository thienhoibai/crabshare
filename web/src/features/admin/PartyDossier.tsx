/* Khối "Căn cứ xác minh" và "Hồ sơ cơ sở nuôi" dùng chung trong trang đối tác và trang xét duyệt hộ nuôi.
   GET /api/admin/parties/{partyId}/dossier; tệp giấy tờ qua …/documents/{id}/file; ảnh trại qua /api/admin/operators/{id}/farm-photos/{photoId}. */
import { lazy, Suspense } from 'react'
import type { UseQueryResult } from '@tanstack/react-query'
import { MapPin, ShieldCheck } from 'lucide-react'
import type { AdminOperatorResponse, PartyDocumentResponse, PartyDossierResponse, PartyResponse } from '../../shared/api/api.gen'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import { AuthImage, OpKv, OpNote, OpPanel, QueryView, StatusBadge, formatDate, label } from '../../shared/ui/console'

const LocationMap = lazy(() => import('../../shared/party/LeafletLocationMap'))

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

export function FarmEvidenceSection({ farm }: { farm: AdminOperatorResponse }) {
  const hasCoords = farm.farmLatitude != null && farm.farmLongitude != null
  const photos = farm.farmPhotos ?? []
  const photoCount = photos.length > 0 ? photos.length : farm.hasFarmPhoto ? 1 : 0

  return (
    <div className="op-stack">
      <OpKv
        items={[
          { label: 'Tên cơ sở khai báo', value: farm.legalName },
          { label: 'Địa chỉ cơ sở nuôi chính (Cơ sở 1)', value: farm.farmAddress },
          {
            label: 'Tọa độ ghim bản đồ',
            value: hasCoords ? (
              <span className="op-mono">
                {farm.farmLatitude!.toFixed(6)}, {farm.farmLongitude!.toFixed(6)}
              </span>
            ) : (
              <span className="op-warn">Chưa có tọa độ ghim</span>
            ),
          },
          { label: 'Ngày gửi hồ sơ', value: farm.submittedAt ? formatDate(farm.submittedAt) : 'Chưa gửi' },
        ]}
      />

      {hasCoords && (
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
      )}

      <div>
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
      </div>
    </div>
  )
}

export function PartyDossier({ party, dossier, showAccounts = false }: {
  party: PartyResponse
  dossier: UseQueryResult<PartyDossierResponse>
  showAccounts?: boolean
}) {
  const organization = party.partyType !== 'Individual'

  return (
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
          </div>
        )}
      </QueryView>
    </OpPanel>
  )
}
