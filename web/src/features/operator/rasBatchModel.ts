/* Mô hình nghiệp vụ thuần cho luồng soạn Lô P nuôi RAS 3 bước (Poka-Yoke theo tỷ lệ % và thứ tự nhân quả 9 mắt xích). */

export type WizardStep = 'ke-hoach' | 'gia-ban' | 'gui-duyet'

export interface RasCycleBounds {
  defaultDays: number
  minDays: number
  maxDays: number
}

export interface RasCostItem {
  category: string
  amount: number
  costBearer?: string
}

export interface RasMilestonePreview {
  kind: 'Receipt' | 'MidCycle' | 'Settlement'
  name: string
  pct: number
  amount: number
}

/** Khung ngày nuôi sinh học RAS theo loại cua (khớp BatchService.cs). */
export function rasCycleBounds(crabType: string): RasCycleBounds {
  if (crabType === 'FatteningMudCrab') {
    return { defaultDays: 30, minDays: 15, maxDays: 45 }
  }
  return { defaultDays: 22, minDays: 12, maxDays: 35 }
}

const STANDARD_WEIGHT_TABLE: Record<string, Record<string, number>> = {
  FatteningMudCrab: { M: 250, L: 325, XL: 400, OUT: 175 },
  RoeCrab: { M: 225, L: 300, XL: 400, OUT: 175 },
  YoungFemaleCrab: { M: 138, L: 175, XL: 250, OUT: 100 },
  OilRoeCrab: { M: 175, L: 250, XL: 350, OUT: 125 },
}

const FALLBACK_WEIGHT_BY_SIZE: Record<string, number> = {
  M: 250,
  L: 325,
  XL: 400,
  OUT: 175,
}

/** Khối lượng quy đổi chuẩn (gram/con) theo Bảng 3.2 và BatchService.DeriveConversionWeightG. */
export function standardSizeWeightG(crabType: string, sizeCode: string): number {
  const code = sizeCode.trim().toUpperCase()
  return STANDARD_WEIGHT_TABLE[crabType]?.[code] ?? FALLBACK_WEIGHT_BY_SIZE[code] ?? 300
}

/** Quỹ dự phòng hao hụt thả bù theo % đàn (BR-121: tối thiểu 1 con cua giống). */
export function computeReserveFromPct(
  plannedQuantity: number,
  seedUnitPrice: number,
  reservePct: number,
): { reserveCrabs: number; reserveAmount: number } {
  if (plannedQuantity <= 0 || seedUnitPrice <= 0 || reservePct <= 0) {
    return { reserveCrabs: 0, reserveAmount: 0 }
  }
  const reserveCrabs = Math.max(1, Math.ceil((plannedQuantity * reservePct) / 100))
  const reserveAmount = Math.round(reserveCrabs * seedUnitPrice)
  return { reserveCrabs, reserveAmount }
}

/** Vốn tối thiểu mở Lô theo % Vốn mục tiêu, làm tròn theo số con nguyên (BR-080). */
export function computeMinViableFromPct(
  plannedQuantity: number,
  costPerCrab: number,
  minCapitalPct: number,
): { minViableCrabs: number; minViableCapital: number; autoBasis: string } {
  if (plannedQuantity <= 0 || costPerCrab <= 0 || minCapitalPct <= 0) {
    return { minViableCrabs: 0, minViableCapital: 0, autoBasis: '' }
  }
  const clampedPct = Math.max(1, Math.min(100, minCapitalPct))
  const minViableCrabs = Math.max(1, Math.min(plannedQuantity, Math.ceil((clampedPct / 100) * plannedQuantity)))
  const minViableCapital = Math.round(minViableCrabs * costPerCrab)
  const autoBasis = `Đủ quy mô vận hành tối thiểu ${minViableCrabs}/${plannedQuantity} con (${clampedPct}% đàn) để bù chi phí hệ thống RAS.`
  return { minViableCrabs, minViableCapital, autoBasis }
}

/** Chia 3 mốc giải ngân mặc định cho Lô P có lưu nuôi (khớp BatchService.DefaultMilestones). */
export function computeDefaultMilestones(items: RasCostItem[], total: number): RasMilestonePreview[] {
  const batchItems = items.filter((i) => !i.costBearer || i.costBearer === 'Batch')
  const effectiveTotal = total > 0 ? total : batchItems.reduce((sum, i) => sum + Math.max(0, Math.round(i.amount)), 0)
  if (effectiveTotal <= 0) {
    return [{ kind: 'Settlement', name: 'Quyết toán', pct: 100, amount: 0 }]
  }

  const sumBy = (categories: string[]) =>
    batchItems
      .filter((i) => categories.includes(i.category))
      .reduce((sum, i) => sum + Math.max(0, Math.round(i.amount)), 0)

  const receipt = sumBy(['Seed', 'Other'])
  const mid = sumBy(['Feed', 'Utilities', 'Labour'])
  const pctOf = (part: number) => Math.floor(((part * 100) / effectiveTotal) * 100) / 100

  const result: RasMilestonePreview[] = []
  if (receipt > 0) {
    result.push({ kind: 'Receipt', name: 'Nhận cua xong', pct: pctOf(receipt), amount: receipt })
  }
  if (mid > 0) {
    result.push({ kind: 'MidCycle', name: 'Giữa vụ', pct: pctOf(mid), amount: mid })
  }
  const usedPct = result.reduce((sum, m) => sum + m.pct, 0)
  const restPct = Math.round((100 - usedPct) * 100) / 100
  const usedAmount = result.reduce((sum, m) => sum + m.amount, 0)
  const restAmount = Math.max(0, effectiveTotal - usedAmount)

  if (restPct > 0) {
    result.push({ kind: 'Settlement', name: 'Quyết toán', pct: restPct, amount: restAmount })
  } else if (result.length > 0) {
    result[result.length - 1].pct = Math.round((result[result.length - 1].pct + restPct) * 100) / 100
  }
  return result
}

/** Ánh xạ query ?buoc= cũ (lo, chi-phi, gia, gui-duyet) sang luồng 3 bước mới. */
export function normalizeLegacyBatchStep(buoc: string | null): WizardStep {
  if (buoc === 'gia' || buoc === 'gia-ban') return 'gia-ban'
  if (buoc === 'gui-duyet') return 'gui-duyet'
  return 'ke-hoach'
}
