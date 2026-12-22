import { OpBtn, OpModal } from '../../shared/ui/console'
import { TermsBody, TERMS_UPDATED } from '../public/TermsPage'

/** Cửa sổ nổi đọc điều khoản dùng chung OpModal (Radix Dialog). */
export default function TermsDialog({ open, onClose, onRead }: { open: boolean; onClose: () => void; onRead?: () => void }) {
  if (!open) return null

  return (
    <OpModal title="Điều khoản sử dụng" sub={`Cập nhật ${TERMS_UPDATED}.`} onClose={onClose} wide>
      <div className="terms-dialog__body" tabIndex={0}>
        <TermsBody />
      </div>
      <div className="op-modal__foot">
        <OpBtn type="button" variant="ghost" onClick={onClose}>Đóng</OpBtn>
        {onRead && (
          <OpBtn type="button" variant="primary" className="terms-dialog__confirm" onClick={onRead}>Tôi đã đọc xong</OpBtn>
        )}
      </div>
    </OpModal>
  )
}
