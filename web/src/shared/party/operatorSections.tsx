/* Bốn phần của hồ sơ hộ nuôi. Admin chọn phần sai khi từ chối, chủ trại chỉ sửa được đúng các phần đó rồi gửi lại. */
import { Checkbox } from '../ui/console'

export type OperatorSection = 'Legal' | 'Documents' | 'Location' | 'Photos'

export const OPERATOR_SECTIONS: { key: OperatorSection; label: string }[] = [
  { key: 'Legal', label: 'Thông tin pháp lý và liên hệ' },
  { key: 'Documents', label: 'Giấy chứng nhận đăng ký' },
  { key: 'Location', label: 'Địa chỉ và vị trí trại' },
  { key: 'Photos', label: 'Ảnh dàn nuôi' },
]

export const sectionLabels = (keys: string[]) =>
  OPERATOR_SECTIONS.filter((s) => keys.includes(s.key)).map((s) => s.label).join(', ')

export function SectionPicker({ value, onChange }: { value: OperatorSection[]; onChange: (next: OperatorSection[]) => void }) {
  return (
    <div className="op-field" role="group" aria-label="Phần cần sửa">
      <span className="op-label">Phần cần sửa<b className="op-danger" aria-hidden="true">*</b></span>
      <div className="op-stack" style={{ gap: 8 }}>
        {OPERATOR_SECTIONS.map((s) => (
          <Checkbox
            key={s.key}
            checked={value.includes(s.key)}
            onChange={(on) => onChange(on ? [...value, s.key] : value.filter((k) => k !== s.key))}
          >
            {s.label}
          </Checkbox>
        ))}
      </div>
      <span className="op-field__hint">Chủ trại chỉ sửa được các phần bạn chọn, phần khác giữ nguyên.</span>
    </div>
  )
}
