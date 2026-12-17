import type { SpecResponse } from './api.gen'
import { useGet } from './hooks'
import { label } from '../ui/console/status'

const g = (n: number) => n.toLocaleString('vi-VN')

/** Khoảng cân của một quy cách, ví dụ "200–<300 g", "Từ 400 g". Không có ngưỡng thì trả về null. */
export function weightRangeText(from?: number | null, to?: number | null, boundary?: string | null): string | null {
  if (from == null && to == null) return null
  const lowerIncl = boundary !== 'UpperInclusive' && boundary !== 'BothExclusive'
  const upperIncl = boundary === 'UpperInclusive' || boundary === 'BothInclusive'
  if (to == null) return `${lowerIncl ? 'Từ' : 'Trên'} ${g(from!)} g`
  if (from == null) return `${upperIncl ? 'Đến' : 'Dưới'} ${g(to)} g`
  return `${g(from)}–${upperIncl ? '' : '<'}${g(to)} g`
}

/**
 * Tên size theo khoảng cân nặng của loại cua (phương án A: bán theo cân nặng, không theo chữ M/L/XL).
 * Lấy ngưỡng từ bộ quy tắc đang áp dụng qua /api/specs; chưa có thì dùng nhãn chữ cũ.
 */
export function useSizeName(crabType?: string | null) {
  const specs = useGet<SpecResponse[]>(crabType ? '/api/specs' : null, { crabType: crabType ?? undefined }, { staleTime: 5 * 60_000 })
  const ranges = new Map<string, string>()
  let smallest: number | null = null
  for (const s of specs.data ?? []) {
    const text = weightRangeText(s.weightFromG, s.weightToG, s.weightBoundary)
    if (text && !ranges.has(s.sizeCode)) ranges.set(s.sizeCode, text)
    if (s.weightFromG != null && (smallest === null || s.weightFromG < smallest)) smallest = s.weightFromG
  }
  if (smallest !== null && !ranges.has('OUT')) ranges.set('OUT', `Dưới ${g(smallest)} g`)
  return (size: string | null | undefined) => (size ? ranges.get(size) ?? label('sizeCode', size) : '')
}
