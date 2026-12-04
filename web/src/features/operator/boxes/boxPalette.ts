/* Bảng màu dùng chung cho sơ đồ, chú giải và trạng thái hộp. */
import type { BoxLayoutItem, BoxPhase } from './boxTypes'
import type { BoxLens, BoxVisualState, VisualStatus } from './boxVisualState'

export interface PhaseStyle {
  phase: BoxPhase
  color: string
  bg: string
  border: string
  ink: string
  label: string
  short: string
  symbol: string
}

export const PHASE_STYLES: Record<BoxPhase, PhaseStyle> = {
  Growing: {
    phase: 'Growing',
    color: '#16a34a',
    bg: '#e7f6ef',
    border: '#16a34a',
    ink: '#0f5c3c',
    label: 'Đang nuôi',
    short: 'Nuôi',
    symbol: '●',
  },
  Dead: {
    phase: 'Dead',
    color: '#dc2626',
    bg: '#fdecec',
    border: '#dc2626',
    ink: '#991b1b',
    label: 'Cua chết, chờ thả bù',
    short: 'Thả bù',
    symbol: '▲',
  },
  Harvested: {
    phase: 'Harvested',
    color: '#0d9488',
    bg: '#e6f7f4',
    border: '#0d9488',
    ink: '#115e59',
    label: 'Đã thu hoạch',
    short: 'Đã thu',
    symbol: '✓',
  },
  Maintenance: {
    phase: 'Maintenance',
    color: '#475569',
    bg: '#eceff3',
    border: '#475569',
    ink: '#374151',
    label: 'Bảo trì / hộp hỏng',
    short: 'Bảo trì',
    symbol: '⚙',
  },
  Empty: {
    phase: 'Empty',
    color: '#cbd5e1',
    bg: '#f1f5f9',
    border: '#cbd5e1',
    ink: '#334155',
    label: 'Trống, dự phòng',
    short: 'Trống',
    symbol: '○',
  },
  Unnumbered: {
    phase: 'Unnumbered',
    color: '#cbd5e1',
    bg: '#ffffff',
    border: '#64748b',
    ink: '#475569',
    label: 'Chưa gán số hộp',
    short: 'Chưa số',
    symbol: '□',
  },
}

export const PHASE_LEGEND: BoxPhase[] = [
  'Growing',
  'Dead',
  'Harvested',
  'Maintenance',
  'Empty',
  'Unnumbered',
]

const makeStyle = (color: string, bg: string, ink: string, label: string, symbol: string) =>
  ({ color, bg, border: color, ink, label, symbol })

export const BOX_STYLES = {
  critical: { ...PHASE_STYLES.Dead, label: 'Khẩn' },
  warning: makeStyle('#f59e0b', '#fffbeb', '#78350f', 'Cần theo dõi', '!'),
  growing: PHASE_STYLES.Growing,
  harvested: PHASE_STYLES.Harvested,
  maintenance: PHASE_STYLES.Maintenance,
  empty: PHASE_STYLES.Empty,
}

export type BoxStyle = (typeof BOX_STYLES)[VisualStatus]

export const LENS_STYLES: Record<BoxLens, Record<string, BoxStyle>> = {
  status: BOX_STYLES,
  alerts: {
    critical: BOX_STYLES.critical,
    warning: BOX_STYLES.warning,
    none: { ...BOX_STYLES.empty, label: 'Không có cảnh báo' },
  },
  molt: {
    molting: makeStyle('#8b5cf6', '#ede9fe', '#4c1d95', 'Đang trong giai đoạn lột vỏ', '◈'),
    unknown: { ...BOX_STYLES.empty, label: 'Chưa có tín hiệu lột vỏ' },
  },
  evidence: {
    approved: { ...BOX_STYLES.harvested, label: 'Đã duyệt' },
    review: { ...BOX_STYLES.warning, label: 'Cần xem lại' },
    missing: { ...BOX_STYLES.empty, label: 'Thiếu ảnh hoặc ảnh đã cũ' },
  },
}

export function lensKey(lens: BoxLens, box: BoxLayoutItem, visual: BoxVisualState): string {
  if (lens === 'status') return visual.status
  if (lens === 'alerts') {
    return visual.reasons.find((reason) => reason.href === '/operator/alerts' || box.phase === 'Dead')?.status ?? 'none'
  }
  if (lens === 'molt') return visual.flags.molting ? 'molting' : 'unknown'
  if (!box.latestEvidence || visual.flags.stale) return 'missing'
  return box.latestEvidence.reviewStatus === 'Accepted' ? 'approved' : 'review'
}
