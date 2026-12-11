/* Hộp thoại hiện khoá thiết bị và/hoặc mã ghép nối (BR-116, BR-230). Máy chủ chỉ lưu mã băm nên chỉ hiện một lần. */
import { useState } from 'react'
import { Check, Copy } from '../../../shared/ui/icons'
import { Checkbox, Field, Input, OpBtn, OpModal, OpNote, formatDateTime, toast } from '../../../shared/ui/console'

export default function DeviceKeyDialog({
  deviceCode,
  deviceKey,
  pairingCode,
  pairingCodeExpiresAt,
  rotated = false,
  title,
  onClose,
}: {
  deviceCode: string
  deviceKey?: string | null
  pairingCode?: string | null
  pairingCodeExpiresAt?: string | null
  /** true: khoá mới sau khi đổi khoá; false: khoá của thiết bị vừa đăng ký. */
  rotated?: boolean
  title?: string
  onClose: () => void
}) {
  const [copiedKey, setCopiedKey] = useState(false)
  const [copiedPairing, setCopiedPairing] = useState(false)
  const [stored, setStored] = useState(false)

  const guardedClose = () => {
    if (stored) onClose()
    else toast('Chép mã và đánh dấu đã lưu trước khi đóng. Thông tin bảo mật không hiện lại được.', 'info')
  }

  const copyText = async (value: string, label: string, onDone: () => void) => {
    try {
      await navigator.clipboard.writeText(value)
      onDone()
      toast(`Đã chép ${label}.`)
    } catch {
      toast('Trình duyệt không cho chép tự động. Bấm vào ô mã rồi chép tay.', 'danger')
    }
  }

  const resolvedTitle = title ?? (rotated ? `Khoá mới của ${deviceCode}` : `Đã đăng ký ${deviceCode}`)

  return (
    <OpModal title={resolvedTitle} onClose={guardedClose}>
      <OpNote tone="danger">
        <b>Mã chỉ hiện một lần.</b> Chưa lưu mà đóng thì phải cấp lại mã mới.
      </OpNote>

      {pairingCode && (
        <div style={{ display: 'grid', gap: 8, marginBottom: deviceKey ? 14 : 8 }}>
          <Field
            label="Mã ghép nối gửi người nuôi"
            hint={pairingCodeExpiresAt ? `Có hiệu lực 1 lần đến ${formatDateTime(pairingCodeExpiresAt)}. Người nuôi nhập tại trang Hộp nuôi để gắn camera vào dàn khớp số tầng × cột.` : 'Người nuôi nhập mã này tại trang Hộp nuôi.'}
          >
            <Input className="op-mono" readOnly value={pairingCode} onFocus={(e) => e.currentTarget.select()} />
          </Field>
          <OpBtn full variant={deviceKey ? 'ghost' : 'primary'} onClick={() => void copyText(pairingCode, 'mã ghép nối', () => setCopiedPairing(true))}>
            {copiedPairing ? <Check size={17} /> : <Copy size={17} />} {copiedPairing ? 'Đã chép mã ghép nối' : 'Chép mã ghép nối'}
          </OpBtn>
        </div>
      )}

      {deviceKey && (
        <div style={{ display: 'grid', gap: 8, marginBottom: 8 }}>
          <Field label="Khoá thiết bị (nạp trên Pi / phần cứng)" hint="Gửi kèm ở header X-Device-Key.">
            <Input className="op-mono" readOnly value={deviceKey} onFocus={(e) => e.currentTarget.select()} />
          </Field>
          <OpBtn full onClick={() => void copyText(deviceKey, 'khoá thiết bị', () => setCopiedKey(true))}>
            {copiedKey ? <Check size={17} /> : <Copy size={17} />} {copiedKey ? 'Đã chép khoá' : 'Chép khoá'}
          </OpBtn>
        </div>
      )}

      <Checkbox checked={stored} onChange={setStored}>Tôi đã lưu lại mã.</Checkbox>
      <div className="op-modal__foot">
        <OpBtn variant="ghost" disabled={!stored} onClick={onClose}>Đóng</OpBtn>
      </div>
    </OpModal>
  )
}
