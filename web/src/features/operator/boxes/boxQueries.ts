/* Các lời gọi dùng chung cho sơ đồ hộp chia trang theo kệ: mục lục kệ, một kệ, danh sách số hộp, tìm hộp. */
import { useCallback, useEffect, useRef } from 'react'
import type { QueryClient } from '@tanstack/react-query'
import { http } from '../../../shared/api/http'
import { useGet } from '../../../shared/api/hooks'
import type { BoxLocation, BoxRackIndex, BoxRackPage, BoxSpot, RackRef } from './boxTypes'

export interface RackScope {
  /** Chỉ các kệ có hộp của Lô này. */
  batchCode?: string
  /** Tính (và lọc) hộp còn nhận được cua của Lô này. */
  usableFor?: string
}

/** Mục lục kệ. scope = null: chưa cần tải. */
export const useRackIndex = (scope: RackScope | null = {}, options?: { retry?: boolean }) =>
  useGet<BoxRackIndex>(scope && '/api/boxes/racks', { ...scope }, options)

const oneRack = (rack: RackRef | null, batchCode?: string) => ({
  batchCode: batchCode || undefined, rowCode: rack?.isLoose ? undefined : rack?.rowCode, rackNo: rack?.rackNo, loose: rack?.isLoose || undefined, page: 1, pageSize: 1,
})

/** Mọi hộp của đúng một kệ (hoặc một nhóm hộp lẻ; đang lọc theo Lô thì nhóm được đánh số trong Lô). */
export function useRack(rack: RackRef | null, batchCode?: string) {
  const query = useGet<BoxRackPage>(rack && '/api/boxes/racks/paged', oneRack(rack, batchCode))
  // Đang chuyển kệ thì useGet còn giữ dữ liệu của kệ trước: không trả ra để màn hình khỏi nhầm hộp.
  return { ...query, cells: query.isPlaceholderData ? undefined : query.data?.items[0]?.items ?? (query.data && []) }
}

/** Mọi số hộp đã dùng trong trại, để báo trùng ngay lúc gõ. Máy chủ vẫn kiểm tra lại khi lưu. */
export const useBoxCodes = (enabled: boolean) => useGet<string[]>(enabled && '/api/boxes/codes')

/** Tìm hộp theo số: đúng số trước, chứa số sau; ưu tiên hộp ở trạng thái đang lọc. */
export async function findBox(code: string, filter: { batchCode?: string; phase?: string } = {}, signal?: AbortSignal) {
  const params = { code, batchCode: filter.batchCode || undefined, phase: filter.phase || undefined }
  return (await http.get<{ box: BoxLocation | null }>('/api/boxes/find', { params, signal })).data.box
}

/** Hẹn việc tìm hộp tới khi ngừng gõ. Gõ tiếp, xoá ô tìm (truyền null) hoặc rời trang thì bỏ lần tìm đang chờ. */
export function useBoxSearch() {
  const pending = useRef<{ timer: number; abort: AbortController } | null>(null)
  const cancel = useCallback(() => {
    if (!pending.current) return
    window.clearTimeout(pending.current.timer)
    pending.current.abort.abort()
    pending.current = null
  }, [])
  useEffect(() => cancel, [cancel])
  return useCallback((run: ((signal: AbortSignal) => Promise<void>) | null) => {
    cancel()
    if (!run) return
    const abort = new AbortController()
    pending.current = { abort, timer: window.setTimeout(() => void run(abort.signal), 250) }
  }, [cancel])
}

/** Hộp trống kế tiếp để thả cua liên tục. */
export const nextFreeBox = async (slotId: number) =>
  (await http.get<{ box: BoxLocation | null }>(`/api/boxes/${slotId}/next-free`)).data.box

/** Hộp vừa tìm được kèm đủ dữ liệu, để mở bảng chi tiết ngay. */
export async function loadSpot(at: BoxLocation, batchCode?: string, signal?: AbortSignal): Promise<BoxSpot> {
  const rack: RackRef = { rowCode: at.rowCode, rackNo: at.rackNo, isLoose: at.isLoose }
  const { data } = await http.get<BoxRackPage>('/api/boxes/racks/paged', { params: oneRack(rack, batchCode), signal })
  return { slotId: at.slotId, rack, box: data.items[0]?.items.find((b) => b.slotId === at.slotId) }
}

/** Tải lại mọi dữ liệu hộp đang hiển thị. */
export const refreshBoxes = (queryClient: QueryClient) =>
  queryClient.invalidateQueries({ predicate: (q) => typeof q.queryKey[0] === 'string' && q.queryKey[0].startsWith('/api/boxes') })
