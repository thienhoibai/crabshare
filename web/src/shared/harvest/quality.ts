import type { GradeDecisionResponse } from '../api/api.gen'
import { label } from '../ui/console'

type QualityFacts = Pick<GradeDecisionResponse, 'proposedCLevel' | 'proposedSensory' | 'cIndex' | 'cPassMark'>

const c2 = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
export const fmtC = (value: number) => c2.format(value)

/**
 * Khoảng cân chỉ chọn nhóm giá; Đạt / Chưa đạt là trục chất lượng riêng. Cua thịt xét chắc thịt bằng chỉ số C,
 * cua gạch xét thêm soi đỏ nên gọi chung là chất lượng.
 */
export const qualityAxis = (d: QualityFacts) => (d.proposedSensory == null && d.proposedCLevel != null ? 'Chắc thịt' : 'Chất lượng')

export const qualityText = (d: QualityFacts, grade: string) => `${qualityAxis(d)}: ${label('gradeCode', grade)}`

/** Vì sao hệ thống đề xuất Chưa đạt: chỉ số C dưới mốc Đạt, hoặc soi đỏ chưa đủ. */
export function belowReason(d: QualityFacts): string | null {
  if (d.proposedCLevel === 'BELOW' && d.cIndex != null)
    return `chỉ số C ${fmtC(d.cIndex)}` + (d.cPassMark != null ? ` < ${fmtC(d.cPassMark)}` : ' thấp')
  if (d.proposedSensory === 'BELOW') return 'soi đỏ chưa đủ'
  return null
}

/** "Chắc thịt: Chưa đạt (chỉ số C 0,14 < 0,62)" cho bảng và thẻ. */
export function qualityWithReason(d: QualityFacts, grade: string) {
  const why = grade === 'BELOW' ? belowReason(d) : null
  return qualityText(d, grade) + (why ? ` (${why})` : '')
}
