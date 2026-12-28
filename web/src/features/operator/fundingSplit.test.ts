import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { crabsNeededToSplit, fundingLimits } from './fundingSplit.ts'

const params = { MinContributionVnd: 1_000_000, MaxInvestorsPerBatch: 10, MaxInvestorPct: 40 }

describe('fundingSplit', () => {
  // Cùng bộ số với FundingPolicyTests.Limits ở máy chủ.
  for (const [target, minViable, min, max] of [
    [20_000_000, 16_000_000, 2_000_000, 8_000_000],
    [20_000_000, 14_000_000, 2_000_000, 7_000_000],
    [5_000_000, 4_000_000, 1_000_000, 2_000_000],
    [20_000_005, 16_000_004, 2_000_001, 8_000_002],
    [20_000_004, 16_000_004, 2_000_001, 8_000_002],
    [20_000_000, 14_000_001, 2_000_000, 7_000_000],
  ]) it(`tính giống máy chủ với vốn ${target}/${minViable}`, () => {
    assert.deepEqual(fundingLimits(target, minViable, params), { min, max, splittable: true })
  })

  it('báo lô quá nhỏ và gợi ý đúng số con ít nhất khi điện nước là số cố định cả vụ', () => {
    // 70.900 đ mỗi con cho cua và thức ăn, 900.000 đ điện nước cả vụ.
    const capitalAt = (crabs: number) => {
      const perCrab = Math.ceil((70_900 * crabs + 900_000) / crabs)
      return { targetCapital: perCrab * crabs, minViableCapital: perCrab * Math.ceil(crabs * 0.8) }
    }
    const splittableAt = (crabs: number) => fundingLimits(capitalAt(crabs).targetCapital, capitalAt(crabs).minViableCapital, params)?.splittable
    assert.equal(crabsNeededToSplit(20, capitalAt, params), 23)
    assert.equal(splittableAt(22), false)
    assert.equal(splittableAt(23), true)
  })

  it('không kết luận khi thiếu số liệu hoặc tham số', () => {
    assert.equal(fundingLimits(0, 0, params), null)
    assert.equal(fundingLimits(2_000_000, 1_600_000, undefined), null)
    assert.equal(fundingLimits(2_000_000, 1_600_000, { MinContributionVnd: 1_000_000 }), null)
    assert.equal(crabsNeededToSplit(20, () => ({ targetCapital: 2_000_000, minViableCapital: 1_600_000 }), undefined), null)
  })
})
