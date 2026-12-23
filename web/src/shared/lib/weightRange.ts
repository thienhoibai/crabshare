/* Khoảng cân nặng dạng chữ; không phụ thuộc React hay API để kiểm thử độc lập. */
import type { GradeRuleSetResponse } from '../api/api.gen'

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
 * Khoảng cân của một cỡ theo đúng bộ quy tắc mà quyết định đã dùng (khớp ruleSetVersion), không lấy bộ đang áp dụng cho lô cũ.
 * Không xác định được thì trả null để màn hình báo chưa tải được khoảng cân, không thay bằng chữ cỡ.
 */
export function ruleSizeRange(ruleSet: GradeRuleSetResponse | undefined, size: string | null, weightG: number | null): string | null {
  const rules = (ruleSet?.rules ?? []).filter((r) => r.ruleKind === 'Size' && r.metric === 'WeightG')
  if (!size || rules.length === 0) return null
  const own = rules.find((r) => r.resultLabel === size)
  if (own) return weightRangeText(own.lowerBound, own.upperBound, own.boundary)
  if (size !== 'OUT') return null
  // Ngoài quy cách: nhẹ hơn cỡ nhỏ nhất, hoặc nặng hơn cỡ lớn nhất khi cỡ đó có cận trên.
  const smallest = rules.filter((r) => r.lowerBound !== null).sort((a, b) => a.lowerBound! - b.lowerBound!)[0]
  const largest = rules.every((r) => r.upperBound !== null) ? [...rules].sort((a, b) => b.upperBound! - a.upperBound!)[0] : undefined
  if (largest && weightG !== null && weightG >= largest.upperBound!)
    return weightRangeText(largest.upperBound, null, largest.boundary === 'UpperInclusive' || largest.boundary === 'BothInclusive' ? 'UpperInclusive' : 'LowerInclusive')
  return smallest
    ? weightRangeText(null, smallest.lowerBound, smallest.boundary === 'UpperInclusive' || smallest.boundary === 'BothExclusive' ? 'UpperInclusive' : 'LowerInclusive')
    : null
}
