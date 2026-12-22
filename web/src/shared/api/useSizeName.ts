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

/** Thay chữ cỡ (M, L, XL…) trong tên quy cách bằng khoảng cân: "Cua thịt size L chắc thịt" → "Cua thịt 300–<350 g chắc thịt". */
export const replaceSize = (name: string, range: string) =>
  name.replace(/(?<![\p{L}\d])(?:[Ss]ize\s+)?(?:XXL|XL|L|M)(?![\p{L}\d])/u, range)

/**
 * Tên quy cách theo khoảng cân từ mã quy cách (FAT-L-G1, FAT-L-BELOW…), dùng ở màn chỉ có mã hoặc tên cũ còn chữ cỡ.
 * Chưa tải được bảng quy cách thì giữ tên, mã gốc. Mã trong DB và trong lời gọi API không đổi.
 */
export function useSpecName() {
  const specs = useGet<SpecResponse[]>('/api/specs', undefined, { staleTime: 5 * 60_000 })
  const parse = (code: string | null | undefined) => /^(.+)-(M|L|XL|XXL|OUT)-([A-Z0-9]+)$/.exec(code ?? '')
  const find = (prefix: string, size: string) => specs.data?.find((s) => s.specCode.startsWith(`${prefix}-${size}-`))
  const rangeOf = (s: SpecResponse | undefined) => (s ? weightRangeText(s.weightFromG, s.weightToG, s.weightBoundary) : null)

  const specName = (code: string | null | undefined, name?: string | null): string => {
    const m = parse(code)
    const spec = m ? find(m[1], m[2]) : undefined
    const own = spec && m![3] === 'BELOW' ? spec.name.replace(/ (chắc thịt|có gạch)$/, '') + ' · Loại 2' : spec?.name
    const text = name ?? own ?? code ?? ''
    const range = rangeOf(spec)
    return range ? replaceSize(text, range) : text
  }
  /** Khoảng cân của một cỡ, lấy loại cua theo mã quy cách đi cùng. */
  const sizeText = (code: string | null | undefined, size: string | null | undefined): string => {
    if (!size) return ''
    const m = parse(code)
    return (m && rangeOf(find(m[1], size))) ?? label('sizeCode', size)
  }
  return { specName, sizeText }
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
