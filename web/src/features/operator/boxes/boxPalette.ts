/* Bảng màu & chú giải dùng chung giữa Sơ đồ 2D và Mô hình 3D (đồng bộ với CrabShare Twin lenses.ts). */
import type { BoxPhase } from './boxTypes'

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
    color: '#22a06b',
    bg: '#e7f6ef',
    border: '#22a06b',
    ink: '#0f5c3c',
    label: 'Đang nuôi',
    short: 'Nuôi',
    symbol: '●',
  },
  Dead: {
    phase: 'Dead',
    color: '#e5484d',
    bg: '#fdecec',
    border: '#e5484d',
    ink: '#991b1b',
    label: 'Cua chết, chờ thả bù',
    short: 'Thả bù',
    symbol: '▲',
  },
  Harvested: {
    phase: 'Harvested',
    color: '#3b82f6',
    bg: '#ebf3fe',
    border: '#3b82f6',
    ink: '#1d4ed8',
    label: 'Đã thu hoạch',
    short: 'Đã thu',
    symbol: '✓',
  },
  Maintenance: {
    phase: 'Maintenance',
    color: '#6b7280',
    bg: '#eceff3',
    border: '#6b7280',
    ink: '#374151',
    label: 'Bảo trì / hộp hỏng',
    short: 'Bảo trì',
    symbol: '⚙',
  },
  Empty: {
    phase: 'Empty',
    color: '#ffffff',
    bg: '#ffffff',
    border: '#94a3b8',
    ink: '#475569',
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
