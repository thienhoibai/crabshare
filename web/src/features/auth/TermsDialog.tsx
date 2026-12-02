import { useEffect, useRef } from 'react'
import { TermsBody, TERMS_UPDATED } from '../public/TermsPage'

/** Cửa sổ nổi đọc điều khoản. */
export default function TermsDialog({ open, onClose, onRead }: { open: boolean; onClose: () => void; onRead?: () => void }) {
  const ref = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const d = ref.current
    if (!d) return
    if (open && !d.open) d.showModal()
    if (!open && d.open) d.close()
  }, [open])

  return (
    <dialog ref={ref} className="terms-dialog" aria-labelledby="terms-dialog-title" onClose={onClose}>
      <header className="terms-dialog__head">
        <h2 id="terms-dialog-title">Điều khoản sử dụng</h2>
        <p>Cập nhật {TERMS_UPDATED}.</p>
      </header>
      <div className="terms-dialog__body" tabIndex={0}>
        {open && <TermsBody />}
      </div>
      <footer className="terms-dialog__foot">
        <button type="button" className="terms-dialog__btn" onClick={onClose}>Đóng</button>
        {onRead && (
          <button type="button" className="terms-dialog__btn terms-dialog__btn--primary" onClick={onRead}>Tôi đã đọc xong</button>
        )}
      </footer>
    </dialog>
  )
}
