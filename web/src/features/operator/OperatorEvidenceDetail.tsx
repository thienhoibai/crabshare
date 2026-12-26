/* /operator/evidence/:id — Một ảnh bằng chứng, giải trình của người nuôi (UC48) và ảnh chụp lại để thay.
   GET /api/operators/me/evidence/{id}, ảnh ở /api/operators/me/evidence/{id}/image, POST /api/evidence/{id}/explanation { text }.
   Giải trình hay gửi ảnh thay thế đều không tự gỡ cờ: ảnh vẫn bị gắn cờ cho tới khi Người thẩm định kết luận. */
import { useState } from 'react'
import { useParams } from 'react-router'
import { ArrowLeft, Camera, ImageIcon, Send } from '../../shared/ui/icons'
import type { EvidenceExplanationRequest, OperatorEvidenceItem } from '../../shared/api/api.gen'
import {
  AuthImage, OpAside, OpBack, OpBtn, OpHeading, OpKv, OpMore, OpNote, OpPanel, OpRow, QueryView, StatusBadge, TextArea, errorMessage, formatDateTime, useGet, useSend,
} from '../../shared/ui/console'
import BoxPhotoForm from './BoxPhotoForm'
import { verdictLabel } from './opA'
import { LotName } from '../../shared/lots/lots'

function ExplanationForm({ item }: { item: OperatorEvidenceItem }) {
  const [text, setText] = useState(item.explanation ?? '')
  const explain = useSend<OperatorEvidenceItem, EvidenceExplanationRequest>('post', `/api/evidence/${item.id}/explanation`, { success: 'Đã gửi giải trình.', quietError: true })
  const unchanged = text.trim() === (item.explanation ?? '').trim()
  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (text.trim() && !unchanged) explain.mutate({ text: text.trim() }) }}>
      <TextArea rows={5} value={text} maxLength={1000} onChange={(e) => setText(e.target.value)} placeholder="Vì sao ảnh bị gắn cờ và bạn đã làm gì" aria-label="Giải trình của người nuôi" />
      {explain.isError && <OpNote tone="danger">{errorMessage(explain.error)}</OpNote>}
      <OpBtn type="submit" full disabled={!text.trim() || unchanged || explain.isPending}><Send size={16} /> {explain.isPending ? 'Đang gửi…' : item.explanation ? 'Gửi lại' : 'Gửi giải trình'}</OpBtn>
    </form>
  )
}

/** Ảnh chụp lại cùng hộp để thay ảnh này: danh sách đã gửi và ô gửi ảnh mới khi hộp còn nuôi. */
function Replacements({ item }: { item: OperatorEvidenceItem }) {
  const [adding, setAdding] = useState(false)
  if (!item.canReplace && !adding && item.replacements.length === 0) {
    return item.reviewStatus === 'Flagged' ? <span className="rd-muted">Không chụp thay được ảnh này: hộp không còn nuôi cua của Lô, hoặc ảnh thuộc hồ sơ cân, thả cua hay cua chết. Hãy gửi giải trình.</span> : null
  }
  return (
    <>
      {item.replacements.map((r) => (
        <OpRow
          key={r.id}
          href={`/operator/evidence/${r.id}`}
          media={<ImageIcon size={18} />}
          title={`Ảnh #${r.id}`}
          sub={`Chụp ${formatDateTime(r.capturedAt)}${r.crabDetected === false ? ' · AI không thấy cua' : ''}`}
          end={<StatusBadge kind="evidence" value={r.reviewStatus} />}
        />
      ))}
      {adding && item.slotCode ? (
        <BoxPhotoForm batchCode={item.batchCode} slotCode={item.slotCode} replaces={item.id} notBefore={{ at: item.receivedAt, why: `bằng chứng #${item.id} được gửi` }} onClose={() => setAdding(false)} />
      ) : item.canReplace && (
        <OpBtn type="button" variant="outline" full onClick={() => setAdding(true)}><Camera size={16} /> Gửi ảnh chụp lại</OpBtn>
      )}
    </>
  )
}

export default function OperatorEvidenceDetail() {
  const { id = '' } = useParams()
  const valid = /^\d+$/.test(id)
  const evidence = useGet<OperatorEvidenceItem>(valid ? `/api/operators/me/evidence/${id}` : null)

  return (
    <>
      <OpHeading
        crumb={<OpBack href="/operator/evidence"><ArrowLeft size={16} /> Bằng chứng</OpBack>}
        title={evidence.data ? <>Hộp {evidence.data.slotCode ?? '—'} · <LotName code={evidence.data.batchCode} /></> : 'Ảnh bằng chứng'}
        action={evidence.data ? <StatusBadge kind="evidence" value={evidence.data.reviewStatus} /> : undefined}
      />
      {!valid ? <OpNote tone="danger">Đường dẫn không đúng.</OpNote> : (
        <QueryView query={evidence}>
          {(e) => (
            <div className="op-split">
              <div>
                <OpPanel>
                  <AuthImage path={`/api/operators/me/evidence/${e.id}/image`} alt={`Ảnh hộp ${e.slotCode ?? ''}`} />
                  <OpMore label="Thông tin ảnh">
                    <OpKv items={[
                      { label: 'Giờ chụp', value: formatDateTime(e.capturedAt) },
                      { label: 'Giờ máy chủ nhận', value: formatDateTime(e.receivedAt) },
                      { label: 'Vị trí lúc chụp', value: e.latitude !== null && e.longitude !== null ? `${e.latitude}, ${e.longitude}` : null },
                      { label: 'Điểm rủi ro', value: e.riskScore },
                    ]} />
                  </OpMore>
                </OpPanel>
              </div>

              <OpAside>
                {e.latestReview && (
                  <OpNote tone={e.latestReview.verdict === 'Pass' ? 'ok' : e.latestReview.verdict === 'Fail' ? 'danger' : 'info'}>
                    <b>Người thẩm định: {verdictLabel(e.latestReview.verdict)}</b><br />{e.latestReview.note}
                  </OpNote>
                )}
                {e.replacesEvidenceId !== null && <OpNote tone="info">Ảnh này gửi để thay <a className="op-link" href={`/operator/evidence/${e.replacesEvidenceId}`}>bằng chứng #{e.replacesEvidenceId}</a>.</OpNote>}
                {(e.reviewStatus === 'Flagged' || e.canReplace || e.replacements.length > 0) && <b>Ảnh thay thế</b>}
                <Replacements item={e} />
                {e.reviewStatus === 'Flagged' && <small className="rd-muted">Cờ chỉ được gỡ khi Người thẩm định kết luận, kể cả sau khi bạn đã gửi ảnh mới hoặc giải trình.</small>}
                <b>Giải trình</b>
                {e.canExplain ? <ExplanationForm key={e.explainedAt ?? 'new'} item={e} /> : <span className="rd-muted">{e.explanation ?? 'Ảnh này không cần giải trình.'}</span>}
                {e.explainedAt && <small className="rd-muted">Đã gửi lúc {formatDateTime(e.explainedAt)}</small>}
              </OpAside>
            </div>
          )}
        </QueryView>
      )}
    </>
  )
}
