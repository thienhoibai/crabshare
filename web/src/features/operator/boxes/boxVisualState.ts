import { boxStatusConfig } from './boxStatusConfig.ts'
import type { BoxLayoutItem } from './boxTypes'

export type VisualStatus = 'critical' | 'warning' | 'growing' | 'harvested' | 'maintenance' | 'empty'
export type BoxLens = 'status' | 'alerts' | 'molt' | 'evidence'
export interface BoxReason {
  status: 'critical' | 'warning'
  label: string
  href: string
  at?: string | null
}
export interface BoxContext {
  alerts?: BoxReason[]
  captureRequestedAt?: string
  missingLog?: boolean
  logDueAt?: string
  readings?: { value: number | null; min: number; max: number }[]
  now?: number
}

export function deriveBoxVisualState(box: BoxLayoutItem, context: BoxContext = {}, config = boxStatusConfig) {
  const growing = box.phase === 'Growing' || box.status === 'Occupied'
  const evidence = box.latestEvidence
  const stale = !!(evidence && context.now !== undefined && config.evidenceMaxAgeHours !== null &&
    context.now - Date.parse(evidence.receivedAt) > config.evidenceMaxAgeHours * 3_600_000)
  // TODO: phân biệt sắp/vừa lột khi nguồn dữ liệu có giai đoạn lột theo hộp.
  const molting = growing && box.crabCondition === 'Molting'
  const reasons: BoxReason[] = []
  // TODO: đưa thời điểm chết vào thứ tự hàng đợi khi danh sách hộp có dữ liệu này.
  if (box.phase === 'Dead') reasons.push({ status: 'critical', label: 'Cua chết, chờ thả bù', href: '' })
  if (context.captureRequestedAt) reasons.push({ status: 'warning', label: 'Có yêu cầu chụp ảnh', href: '/operator/evidence', at: context.captureRequestedAt })
  if (growing) {
    reasons.push(...(context.alerts ?? []))
    if (context.missingLog) reasons.push({ status: 'warning', label: 'Chưa ghi nhật ký hôm nay', href: '/operator/log', at: context.logDueAt })
    if (context.readings?.some(({ value, min, max }) => value !== null && (value < min || value > max))) {
      reasons.push({ status: 'warning', label: 'Chỉ số nước của lô lệch ngưỡng', href: '/operator/log' })
    }
    if (molting) reasons.push({ status: 'warning', label: 'Cua đang trong giai đoạn lột vỏ', href: '' })
    if (stale || (evidence && evidence.reviewStatus !== 'Accepted')) {
      const reason = stale ? 'Ảnh bằng chứng đã cũ' : evidence?.reviewStatus === 'Rejected' ? 'Ảnh bằng chứng không đạt' : 'Ảnh bằng chứng cần xem lại'
      reasons.push({ status: 'warning', label: reason, href: '/operator/evidence', at: evidence?.receivedAt })
    }
  }
  reasons.sort(compareBoxReasons)
  const status: VisualStatus = reasons[0]?.status ?? (growing ? 'growing' : box.phase === 'Harvested'
    ? 'harvested' : box.status === 'Maintenance' ? 'maintenance' : 'empty')
  return { status, reasons, flags: { unassigned: !box.slotCode, stale, molting } }
}

export function compareBoxReasons(a: BoxReason, b: BoxReason) {
  return Number(b.status === 'critical') - Number(a.status === 'critical') ||
    (a.at ? Date.parse(a.at) : Infinity) - (b.at ? Date.parse(b.at) : Infinity)
}

export type BoxVisualState = ReturnType<typeof deriveBoxVisualState>
