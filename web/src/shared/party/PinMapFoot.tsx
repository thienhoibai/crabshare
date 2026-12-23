import type { ReactNode } from 'react'
import { OpBtn } from '../ui/console'
import { Check, MapPin } from '../ui/icons'

/** Thanh dưới bản đồ chọn ghim, dùng chung cho Google Maps và Leaflet. `ready` là đã phóng đủ gần để ghim đúng chỗ. */
export function PinMapFoot({ pinned, ready, disabled, onPin, onNationwide, children }: {
  pinned: boolean
  ready: boolean
  disabled?: boolean
  onPin: () => void
  onNationwide: () => void
  children?: ReactNode
}) {
  return (
    <div className="pin-map__foot">
      <OpBtn type="button" sm className="pin-map__confirm" variant={pinned ? 'ghost' : 'primary'} disabled={disabled || !ready}
        title={ready ? undefined : 'Phóng to bản đồ để đặt ghim'} onClick={onPin}>
        <MapPin size={16} aria-hidden="true" /> Ghim tại tâm bản đồ
      </OpBtn>
      <span className={`pin-map__state ${pinned ? 'is-pinned' : ''}`}>
        {pinned && <Check size={16} aria-hidden="true" />}{pinned ? 'Đã ghim vị trí' : 'Chưa ghim vị trí'}
      </span>
      <span className="pin-map__views">
        <button type="button" onClick={onNationwide}>Xem toàn Việt Nam</button>
        {children}
      </span>
    </div>
  )
}
