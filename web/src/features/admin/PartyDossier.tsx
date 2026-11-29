/* Khối "Căn cứ xác minh" trong trang đối tác: giấy tờ pháp lý đã gửi (tổ chức) và tài khoản đứng tên kèm kết quả eKYC (cá nhân).
   GET /api/admin/parties/{partyId}/dossier; tệp giấy tờ qua …/documents/{id}/file. */
import type { UseQueryResult } from '@tanstack/react-query'
import type { PartyDossierResponse, PartyResponse } from '../../shared/api/api.gen'
import { PartyDocumentFile } from '../../shared/party/PartyDocuments'
import { OpNote, OpPanel, QueryView, StatusBadge, formatDate, label } from '../../shared/ui/console'

export function PartyDossier({ party, dossier }: { party: PartyResponse; dossier: UseQueryResult<PartyDossierResponse> }) {
  const base = `/api/admin/parties/${party.partyId}`
  const organization = party.partyType !== 'Individual'

  return (
    <OpPanel title="Căn cứ xác minh" subtitle="Tổ chức gửi giấy tờ pháp lý dạng PDF hoặc ảnh. Cá nhân xác minh bằng eKYC, hệ thống không lưu ảnh giấy tờ tuỳ thân.">
      <QueryView query={dossier}>
        {(d) => (
          <div className="op-stack">
            {organization && (d.documents.length > 0 ? (
              <div className="op-gallery">
                {d.documents.map((doc) => (
                  <figure key={doc.documentId} className="op-gallery__item">
                    <PartyDocumentFile document={doc} path={`${base}/documents/${doc.documentId}/file`} />
                    <figcaption>
                      <b>{label('partyDocument', doc.docType)}</b>
                      <small className="rd-muted">{[doc.note, `gửi ${formatDate(doc.uploadedAt)}`].filter(Boolean).join(' · ')}</small>
                    </figcaption>
                  </figure>
                ))}
              </div>
            ) : d.accounts.length > 0
              ? <OpNote>Đối tác chưa gửi giấy tờ pháp lý. Hãy yêu cầu đối tác gửi tệp trong mục Hồ sơ đối tác.</OpNote>
              : <OpNote>Hãy đối chiếu thông tin hồ sơ trước khi xác minh đối tác này.</OpNote>)}

            {d.accounts.length === 0 ? <small className="rd-muted">Đối tác này không có tài khoản đăng nhập.</small> : d.accounts.map((a) => (
              <div key={a.userId} className="op-party-acct">
                <div>
                  <b>{a.fullName}</b>
                  <br />
                  <small className="rd-muted">{[a.email, a.phone].filter(Boolean).join(' · ')}</small>
                </div>
                <div className="op-party-acct__end">
                  {a.investorVerification && <span><small className="rd-muted">{organization ? 'Danh tính người đại diện ' : 'Danh tính cá nhân '}</small><StatusBadge kind="verification" value={a.investorVerification} /></span>}
                  {a.ekycResult
                    ? <span><small className="rd-muted">eKYC {a.ekycCheckedAt ? formatDate(a.ekycCheckedAt) : ''} </small><StatusBadge kind="kyc" value={a.ekycResult} /></span>
                    : !organization && <small className="rd-muted">Chưa làm eKYC</small>}
                  {a.ekycFailureReason && <small className="op-danger">{a.ekycFailureReason}</small>}
                </div>
              </div>
            ))}
          </div>
        )}
      </QueryView>
    </OpPanel>
  )
}
