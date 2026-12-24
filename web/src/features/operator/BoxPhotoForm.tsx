/* Ảnh hộp do người nuôi tự nộp (POST /api/evidence, không kèm sự kiện): ảnh hằng ngày ở chi tiết con cua, hoặc ảnh thay một ảnh bị gắn cờ
   ở trang bằng chứng (parentEvidenceId). Máy chủ chấm ảnh ngay; ở đây nói thật kết quả, không mặc định ảnh nào gửi lên cũng hợp lệ. */
import { useState } from 'react'
import { Send, Undo2 } from '../../shared/ui/icons'
import type { EvidenceResponse } from '../../shared/api/api.gen'
import { OpBtn, OpNote, OpPhoto, StatusBadge, formatDateTime } from '../../shared/ui/console'
import { actionError, uploadBoxPhoto, useAction } from './opA'

/** Cùng điều kiện với máy chủ. Lô đang giao bán hay thanh lý chỉ nhận ảnh của hộp còn cua (quyết định 4A). */
export const acceptsBoxPhoto = (batchStatus: string | null | undefined) => ['Stocked', 'InProduction', 'Harvesting', 'Selling', 'Liquidating'].includes(batchStatus ?? '')

const WEEK_MS = 7 * 24 * 3_600_000

/** Ảnh chọn từ máy có thể là ảnh cũ: chụp trước mốc hoặc quá 7 ngày thì không chứng minh được hộp đang có cua. */
function staleReason(photo: File, notBefore: { at: string; why: string } | undefined): string | null {
  if (notBefore && photo.lastModified < Date.parse(notBefore.at)) return `Ảnh này chụp lúc ${formatDateTime(new Date(photo.lastModified).toISOString())}, trước khi ${notBefore.why} (${formatDateTime(notBefore.at)}). Hãy chụp ảnh mới tại hộp.`
  if (Date.now() - photo.lastModified > WEEK_MS) return `Ảnh này chụp lúc ${formatDateTime(new Date(photo.lastModified).toISOString())}, đã quá 7 ngày. Hãy chụp ảnh mới tại hộp.`
  return null
}

function PhotoResult({ result, replaces }: { result: EvidenceResponse; replaces?: number }) {
  return (
    <>
      <span className="op-inline"><b>Đã gửi ảnh hộp {result.slotCode}</b><StatusBadge kind="evidence" value={result.reviewStatus} /></span>
      {result.reviewStatus === 'Flagged' ? (
        <OpNote tone="danger">
          Ảnh vừa gửi bị gắn cờ{result.duplicateMatch !== 'None' ? ' vì trùng hoặc gần giống ảnh đã có' : ''}, chưa được tính là ảnh hộp hợp lệ. <a className="op-link" href={`/operator/evidence/${result.id}`}>Mở ảnh này để xử lý</a>
        </OpNote>
      ) : result.detection.crabDetected === false ? (
        <OpNote tone="warn">AI không thấy cua trong ảnh nên ảnh chưa được tính cho mốc giải ngân. Kiểm tra hộp rồi chụp lại.</OpNote>
      ) : replaces === undefined ? (
        <OpNote tone="ok">Ảnh đã vào hồ sơ của hộp.</OpNote>
      ) : null}
      {replaces !== undefined && <OpNote tone="info">Bằng chứng #{replaces} vẫn giữ trạng thái cũ tới khi Người thẩm định xem ảnh thay thế và kết luận.</OpNote>}
    </>
  )
}

export default function BoxPhotoForm({ batchCode, slotCode, replaces, notBefore, onClose }: {
  batchCode: string
  slotCode: string
  /** Mã ảnh bị gắn cờ hoặc bị bác mà ảnh này thay. */
  replaces?: number
  notBefore?: { at: string; why: string }
  onClose: () => void
}) {
  const [photo, setPhoto] = useState<File | null>(null)
  const [result, setResult] = useState<EvidenceResponse | null>(null)
  const send = useAction(() => uploadBoxPhoto({ batchCode, slotCode, image: photo, parentEvidenceId: replaces }), { onSuccess: setResult })
  const stale = photo && staleReason(photo, notBefore)

  if (result) {
    return (
      <div className="op-stack">
        <PhotoResult result={result} replaces={replaces} />
        <div className="op-modal__foot">
          <OpBtn type="button" variant="ghost" onClick={() => { setPhoto(null); setResult(null) }}>Chụp ảnh khác</OpBtn>
          <OpBtn type="button" onClick={onClose}>Xong</OpBtn>
        </div>
      </div>
    )
  }
  return (
    <form className="op-form" onSubmit={(e) => { e.preventDefault(); if (photo && !stale) send.mutate() }}>
      <OpPhoto value={photo} onChange={(file) => { send.reset(); setPhoto(file) }} label={`Chụp hộp ${slotCode}`} hint="Thấy rõ con cua và số hộp" />
      {stale && <OpNote tone="danger">{stale}</OpNote>}
      {send.isError && <OpNote tone="danger">{actionError(send.error)}</OpNote>}
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onClose}><Undo2 size={15} /> Quay lại</OpBtn>
        <OpBtn type="submit" disabled={!photo || !!stale || send.isPending}><Send size={15} /> {send.isPending ? 'Đang gửi…' : 'Gửi ảnh'}</OpBtn>
      </div>
    </form>
  )
}
