/* Chuông thông báo của mọi cổng.
   useInboxPulse: hỏi máy chủ mỗi 10 giây (chỉ khi tab đang mở) xem có thông báo mới không; có thì hiện ở góc màn hình
   và tải lại dữ liệu trang đang xem, nên người dùng không phải bấm F5.
   Vừa đăng nhập mà có tin chưa đọc thì chuông tự mở khung tin ngay bên dưới (InboxSpotlight), không che giữa màn hình. */
import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import * as Popover from '@radix-ui/react-popover'
import { useInfiniteQuery, useQuery, useQueryClient } from '@tanstack/react-query'
import { useNavigate } from 'react-router'
import type { InboxItem, InboxPage, InboxPulse } from '../../api/api.gen'
import { errorMessage, http } from '../../api/http'
import { cn } from '../../lib/cn'
import { formatDateTime } from '../../lib/format'
import { Bell } from '../icons'
import { InboxSpotlight, spotlightOrder, spotlightTitle } from './InboxSpotlight'
import { toast } from './toast'

const PULSE_MS = 10_000
const PULSE_KEY = ['/api/me/inbox/pulse'] as const
const LIST_KEY = ['/api/me/inbox'] as const

/** Gọi đúng một lần ở khung cổng. Trả về số thông báo chưa đọc và các tin cần hiện to vì vừa đăng nhập. */
export function useInboxPulse(userId?: number) {
  const queryClient = useQueryClient()
  const [spotlight, setSpotlight] = useState<InboxItem[]>([])
  const pulse = useQuery({
    queryKey: PULSE_KEY,
    queryFn: async ({ signal }) => (await http.get<InboxPulse>('/api/me/inbox/pulse', { signal })).data,
    enabled: userId !== undefined,
    // Máy chủ lỗi thì giãn nhịp hỏi, để không dồn thêm tải.
    refetchInterval: (query) => PULSE_MS * (query.state.status === 'error' ? 6 : 1),
    refetchOnWindowFocus: true,
    staleTime: 0,
    retry: false,
  })
  const latest = pulse.data?.latestId
  const unread = pulse.data?.unread ?? 0

  useEffect(() => {
    if (latest === undefined || userId === undefined) return
    // Mốc đã thấy lưu theo tab: tải lại trang không báo lại. Chưa có mốc nghĩa là vừa đăng nhập: tin chưa đọc hiện to, lần lượt từng tin.
    const key = `crabshare-inbox-${userId}`
    const seen = sessionStorage.getItem(key)
    if (seen !== null && latest <= Number(seen)) return
    sessionStorage.setItem(key, String(latest))
    if (seen === null && unread === 0) return
    void (async () => {
      // Vừa đăng nhập thì đọc xa hơn, để tin mời biểu quyết không bị tin mới đẩy khuất.
      const { data } = await http.get<InboxPage>('/api/me/inbox', { params: { take: seen === null ? 50 : 15 } })
      if (seen === null) {
        setSpotlight(spotlightOrder(data.items))
        return
      }
      const fresh = data.items.filter((i) => i.id > Number(seen) && !i.read)
      if (fresh.length === 1) toast(fresh[0].title, fresh[0].tone === 'Danger' ? 'danger' : 'info')
      else if (fresh.length > 1) toast(`Bạn có ${fresh.length} thông báo mới.`, 'info')
      await queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] !== PULSE_KEY[0] })
    })().catch(() => undefined)
    // Chỉ chạy khi có tin mới hơn; số chưa đọc đi cùng lần hỏi đó.
  }, [latest, userId, queryClient])

  return { unread, spotlight, closeSpotlight: () => setSpotlight([]) }
}

function InboxList({ onOpen }: { onOpen: () => void }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const list = useInfiniteQuery({
    queryKey: LIST_KEY,
    queryFn: async ({ pageParam, signal }) =>
      (await http.get<InboxPage>('/api/me/inbox', { params: { before: pageParam, take: 15 }, signal })).data,
    initialPageParam: undefined as number | undefined,
    getNextPageParam: (last) => (last.hasMore ? last.items.at(-1)?.id : undefined),
    staleTime: 0,
  })
  const items = list.data?.pages.flatMap((p) => p.items) ?? []

  const markRead = async (body: { id: number | null; upTo: number | null }) => {
    try {
      await http.post('/api/me/inbox/read', body)
      await Promise.all([queryClient.invalidateQueries({ queryKey: LIST_KEY }), queryClient.invalidateQueries({ queryKey: PULSE_KEY })])
    } catch (error) {
      toast(errorMessage(error), 'danger')
    }
  }

  return (
    <>
      <div className="o2-inbox__head">
        <h2>Thông báo</h2>
        {items.some((i) => !i.read) && (
          <button type="button" onClick={() => void markRead({ id: null, upTo: items[0].id })}>Đánh dấu đã đọc hết</button>
        )}
      </div>
      <div className="o2-inbox__list">
        {list.isPending && <p className="o2-inbox__note">Đang tải…</p>}
        {list.isError && <p className="o2-inbox__note">Chưa tải được thông báo. {errorMessage(list.error)}</p>}
        {list.isSuccess && items.length === 0 && <p className="o2-inbox__note">Chưa có thông báo. Việc cần bạn xử lý sẽ hiện ở đây.</p>}
        {items.map((item) => (
          <button key={item.id} type="button" className={cn('o2-inbox__item', !item.read && 'is-new')}
            onClick={() => {
              if (!item.read) void markRead({ id: item.id, upTo: null })
              onOpen()
              if (item.link) void navigate(item.link)
            }}>
            <b>{item.title}{!item.read && <span className="sr-only"> (chưa đọc)</span>}</b>
            <span>{item.body}</span>
            <time dateTime={item.at}>{formatDateTime(item.at)}</time>
          </button>
        ))}
        {list.hasNextPage && (
          <button type="button" className="o2-inbox__more" disabled={list.isFetchingNextPage} onClick={() => void list.fetchNextPage()}>
            {list.isFetchingNextPage ? 'Đang tải…' : 'Xem cũ hơn'}
          </button>
        )}
      </div>
    </>
  )
}

export function InboxBell({ unread, allHref, onAllPage, spotlight = [], onSpotlightClose }: {
  unread: number; allHref?: string; onAllPage?: boolean
  /** Tin cần xem khi vừa đăng nhập; có thì chuông tự mở khung tin. */
  spotlight?: InboxItem[]; onSpotlightClose?: () => void
}) {
  const [open, setOpen] = useState(false)
  // Khung cổng có hai chuông (đầu trang máy tính và đầu trang điện thoại), chỉ một cái hiện; khung tin chỉ mở ở chuông đang hiện.
  const trigger = useRef<HTMLButtonElement>(null)
  const [visible, setVisible] = useState(false)
  useLayoutEffect(() => setVisible(trigger.current?.offsetParent != null), [spotlight.length])
  const spot = visible && spotlight.length > 0
  return (
    <Popover.Root
      open={open || spot}
      onOpenChange={(next) => {
        if (!next && spot) onSpotlightClose?.()
        setOpen(next && !spot)
      }}>
      <Popover.Trigger asChild>
        <button ref={trigger} type="button" className="rd-iconbtn o2-bell" aria-label={unread > 0 ? `Thông báo, ${unread} chưa đọc` : 'Thông báo'}>
          <Bell size={18} weight={open || spot ? 'fill' : 'regular'} aria-hidden="true" />
          {unread > 0 && <span className="o2-bell__count" aria-hidden="true">{unread > 99 ? '99+' : unread}</span>}
        </button>
      </Popover.Trigger>
      {spot ? (
        <Popover.Content className="o2-inbox o2-inbox--spot" align="end" sideOffset={8} collisionPadding={10} aria-label={spotlightTitle(spotlight.length)}>
          <InboxSpotlight items={spotlight} onClose={() => onSpotlightClose?.()} />
        </Popover.Content>
      ) : (
        <Popover.Content className="o2-inbox" align="end" sideOffset={8} collisionPadding={10} aria-label="Thông báo">
          <InboxList onOpen={() => setOpen(false)} />
          {allHref && (
            <a className="o2-inbox__all" href={allHref} aria-current={onAllPage ? 'page' : undefined} onClick={() => setOpen(false)}>Cảnh báo và thông báo</a>
          )}
        </Popover.Content>
      )}
    </Popover.Root>
  )
}
