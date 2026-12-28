/** Mức góp thấp nhất và cao nhất của một nhà đầu tư, cùng phép tính với FundingPolicy.Limits ở máy chủ.
    null khi chưa đủ số liệu hoặc chưa đọc được tham số; khi đó máy chủ vẫn chặn lúc gửi duyệt. */
export function fundingLimits(targetCapital: number, minViableCapital: number, params: Record<string, number> | null | undefined) {
  const { MinContributionVnd: floor, MaxInvestorsPerBatch: investors, MaxInvestorPct: pct } = params ?? {}
  if (!(targetCapital > 0) || !(minViableCapital > 0) || floor == null || !investors || pct == null) return null
  const min = Math.max(floor, Math.ceil(targetCapital / investors))
  const max = Math.min(Math.round((targetCapital * pct) / 100), Math.floor(minViableCapital / 2))
  return { min, max, splittable: max >= min }
}

const MAX_EXTRA_CRABS = 1_000

/** Số con ít nhất để lô chia được cho nhiều nhà đầu tư. `capitalAt` tính lại vốn theo số con, vì điện nước là số tiền cả vụ
    nên chi phí mỗi con giảm khi thêm cua. null khi thêm cua cũng không đủ hoặc chưa tính được. */
export function crabsNeededToSplit(
  plannedQuantity: number,
  capitalAt: (crabs: number) => { targetCapital: number; minViableCapital: number },
  params: Record<string, number> | null | undefined,
): number | null {
  for (let crabs = plannedQuantity + 1; crabs <= plannedQuantity + MAX_EXTRA_CRABS; crabs++) {
    const { targetCapital, minViableCapital } = capitalAt(crabs)
    const limits = fundingLimits(targetCapital, minViableCapital, params)
    if (!limits) return null
    if (limits.splittable) return crabs
  }
  return null
}
