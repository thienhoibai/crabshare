/* Gọi Lô bằng tên trên mọi trang. Không ai nhớ được mã Lô, nên mã chỉ nằm trong đường dẫn và lời gọi API.
   - Trong JSX: <LotName code={x.batchCode} /> → "Lô Cua gạch tháng 12"; thêm `bare` khi cột hay nhãn đã ghi sẵn chữ "Lô".
   - Cần chuỗi (aria-label, thông báo góc màn hình): const lots = useLotNames(); lots.lot(code).
   Dữ liệu đã có sẵn tên Lô thì truyền `title` để khỏi tra. */
import { useMemo } from 'react'
import { useGet } from '../api/hooks'
import type { LotNameResponse } from '../api/api.gen'
import { useAuthStore } from '../auth/authStore'

const NAMES_STALE_MS = 60_000

/** "Lô Cua gạch tháng 12"; tên đã mở đầu bằng "Lô" thì giữ nguyên. */
export const lotLabel = (title: string) => (/^lô\s/i.test(title) ? title : `Lô ${title}`)

export function useLotNames(enabled = true) {
  const signedIn = useAuthStore((s) => !!s.token)
  const { data, isLoading } = useGet<LotNameResponse[]>(signedIn && enabled && '/api/batches/names', undefined, { staleTime: NAMES_STALE_MS })
  return useMemo(() => {
    const titles = new Map((data ?? []).map((l) => [l.code, l.title]))
    // Chưa tra được tên (Lô vừa tạo, mất mạng) thì đành hiện mã, còn hơn để trống.
    const name = (code: string) => titles.get(code) ?? (isLoading ? '…' : code)
    return { list: data ?? [], name, lot: (code: string) => lotLabel(name(code)) }
  }, [data, isLoading])
}

export function LotName({ code, title, bare = false }: { code: string; title?: string | null; bare?: boolean }) {
  const lots = useLotNames(!title)
  const name = title || lots.name(code)
  return <>{bare ? name : lotLabel(name)}</>
}
