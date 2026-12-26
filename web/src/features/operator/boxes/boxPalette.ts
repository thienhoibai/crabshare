/* Bảng màu & chú giải dùng chung giữa Sơ đồ 2D và Mô hình 3D (đồng bộ với CrabShare Twin lenses.ts). */
import { Box, Check, Minus, Package, Sprout, Warning, Wrench, type AppIcon } from '../../../shared/ui/icons'
import type { BoxPhase } from './boxTypes'

export interface PhaseStyle {
  phase: BoxPhase
  color: string
  bg: string
  border: string
  ink: string
  label: string
  short: string
  icon: AppIcon
}

export const PHASE_STYLES: Record<BoxPhase, PhaseStyle> = {
  Growing: {
    phase: 'Growing',
    color: '#1d8a5a',
    bg: 'var(--cs-ok-bg, #e3f3eb)',
    border: 'var(--cs-ok, #1d8a5a)',
    ink: 'var(--cs-ok-ink, #12603d)',
    label: 'Đang nuôi',
    short: 'Nuôi',
    icon: Sprout,
  },
  Graded: {
    phase: 'Graded',
    color: '#b7791f',
    bg: 'var(--cs-warn-bg, #fdf3e1)',
    border: 'var(--cs-warn, #b7791f)',
    ink: 'var(--cs-warn-ink, #9a5b00)',
    label: 'Đã phân hạng, chờ bán',
    short: 'Chờ bán',
    icon: Package,
  },
  Allocated: {
    phase: 'Allocated',
    color: '#2563eb',
    bg: 'var(--cs-info-bg, #eff6ff)',
    border: '#2563eb',
    ink: '#1d4ed8',
    label: 'Đã có đơn, chờ giao',
    short: 'Chờ giao',
    icon: Package,
  },
  Dead: {
    phase: 'Dead',
    color: '#e5484d',
    bg: 'var(--cs-danger-bg, #fdeaea)',
    border: 'var(--cs-danger, #e5484d)',
    ink: 'var(--cs-danger-ink, #c2262c)',
    label: 'Cua đã chết',
    short: 'Cua chết',
    icon: Warning,
  },
  Harvested: {
    phase: 'Harvested',
    color: '#3b8fd9',
    bg: 'var(--cs-info-bg, #e7f2fc)',
    border: 'var(--cs-info, #3b8fd9)',
    ink: 'var(--cs-info-ink, #1f6aae)',
    label: 'Đã thu hoạch',
    short: 'Đã thu',
    icon: Check,
  },
  Maintenance: {
    phase: 'Maintenance',
    color: '#6b655a',
    bg: 'var(--cs-paper-2, #ebe6db)',
    border: 'var(--cs-muted, #6b655a)',
    ink: 'var(--cs-ink, #15130f)',
    label: 'Bảo trì / hộp hỏng',
    short: 'Bảo trì',
    icon: Wrench,
  },
  Empty: {
    phase: 'Empty',
    color: '#ffffff',
    bg: 'var(--cs-surface, #ffffff)',
    border: 'var(--cs-line-strong, rgba(21, 19, 15, 0.18))',
    ink: 'var(--cs-muted, #6b655a)',
    label: 'Trống, dự phòng',
    short: 'Trống',
    icon: Box,
  },
  Unnumbered: {
    phase: 'Unnumbered',
    color: '#d9d2c5',
    bg: 'var(--cs-surface, #ffffff)',
    border: 'var(--cs-faint, #9a9385)',
    ink: 'var(--cs-muted, #6b655a)',
    label: 'Chưa gán số hộp',
    short: 'Chưa số',
    icon: Minus,
  },
}

export const PHASE_LEGEND: BoxPhase[] = [
  'Growing',
  'Graded',
  'Allocated',
  'Dead',
  'Harvested',
  'Maintenance',
  'Empty',
  'Unnumbered',
]
