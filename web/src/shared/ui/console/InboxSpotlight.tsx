/* Tin mới khi vừa đăng nhập: tự mở ngay dưới chuông thông báo, mỗi lần một tin, việc gấp trước.
   "Tiếp theo" và "Mở" đánh dấu tin đang xem là đã đọc; "Để sau" (hoặc bấm ra ngoài) giữ nguyên chưa đọc trong chuông. */
import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import type { InboxItem } from '../../api/api.gen'
import { http } from '../../api/http'
import { formatDateTime } from '../../lib/format'
import { Bell, CheckCircle, Scale, Warning } from '../icons'

const RANK: Record<string, number> = { Danger: 0, Warning: 1, Brand: 2, Success: 3 }
const MAX = 8

/** Tin mời bỏ phiếu; tin báo kết quả biểu quyết dẫn sang trang của Lô hoặc không còn là việc gấp. */
const isVote = (i: InboxItem) => i.category === 'Biểu quyết' && i.link === '/investor/decisions' && /(mở|gia hạn)/.test(i.title)

/** Biểu quyết có hạn chót nên lên đầu, rồi tới tin gấp; cùng mức thì tin mới trước. */
export const spotlightOrder = (items: InboxItem[]) => {
  const rank = (i: InboxItem) => (isVote(i) ? -1 : RANK[i.tone] ?? 2)
  return items.filter((i) => !i.read).sort((a, b) => rank(a) - rank(b) || b.id - a.id).slice(0, MAX)
}

/** Tiêu đề khung tin, cũng là tên của khung cho trình đọc màn hình. */
export const spotlightTitle = (count: number) => count === MAX ? `${MAX} tin nên xem trước` : count > 1 ? `Bạn có ${count} tin mới` : 'Bạn có tin mới'

/** Nội dung khung tin nằm trong popover của chuông (InboxBell). */
export function InboxSpotlight({ items, onClose }: { items: InboxItem[]; onClose: () => void }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [at, setAt] = useState(0)
  const item = items[at]
  const last = at === items.length - 1
  const Icon = item.category === 'Biểu quyết' ? Scale : item.tone === 'Success' ? CheckCircle : item.tone === 'Brand' ? Bell : Warning

  // Không đánh dấu được thì tin vẫn nằm trong chuông, không chặn người dùng.
  const read = () => void http.post('/api/me/inbox/read', { id: item.id, upTo: null })
    .then(() => queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/me/inbox') }))
    .catch(() => undefined)

  return (
    <div className={`o2-spotbox is-${item.tone.toLowerCase()}`}>
      <div className="o2-inbox__head">
        <h2>{spotlightTitle(items.length)}</h2>
        {items.length > 1 && <span className="o2-spot__count">Tin {at + 1} / {items.length}</span>}
      </div>
      <div className="o2-spot" key={item.id} aria-live="polite">
        <span className="o2-spot__icon"><Icon size={22} weight="duotone" aria-hidden="true" /></span>
        <div>
          <p className="o2-spot__meta">{item.category ? `${item.category}, ` : ''}{formatDateTime(item.at)}</p>
          <h3>{item.title}</h3>
          <p>{item.body}</p>
        </div>
      </div>
      <div className="o2-spot__foot">
        <button type="button" className="rd-btn rd-btn--ghost" onClick={onClose}>Để sau</button>
        {!last && <button type="button" className="rd-btn rd-btn--ghost" onClick={() => { read(); setAt(at + 1) }}>Tiếp theo</button>}
        {item.link
          ? <button type="button" className="rd-btn rd-btn--primary" onClick={() => { read(); onClose(); void navigate(item.link!) }}>{isVote(item) ? 'Mở để biểu quyết' : 'Mở để xem'}</button>
          : last && <button type="button" className="rd-btn rd-btn--primary" onClick={() => { read(); onClose() }}>Đã hiểu</button>}
      </div>
    </div>
  )
}
