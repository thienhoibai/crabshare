import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  computeDefaultMilestones,
  computeMinViableFromPct,
  computeReserveFromPct,
  normalizeLegacyBatchStep,
  rasCycleBounds,
  standardSizeWeightG,
  type RasCostItem,
} from './rasBatchModel.ts'

describe('rasBatchModel', () => {
  it('returns biological RAS cycle bounds per crab type', () => {
    assert.deepEqual(rasCycleBounds('FatteningMudCrab'), { defaultDays: 30, minDays: 15, maxDays: 45 })
    assert.deepEqual(rasCycleBounds('RoeCrab'), { defaultDays: 22, minDays: 12, maxDays: 35 })
    assert.deepEqual(rasCycleBounds('YoungFemaleCrab'), { defaultDays: 22, minDays: 12, maxDays: 35 })
    assert.deepEqual(rasCycleBounds('OilRoeCrab'), { defaultDays: 22, minDays: 12, maxDays: 35 })
  })

  it('derives standard size weights matching Bảng 3.2', () => {
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'M'), 250)
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'L'), 325)
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'XL'), 400)
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'OUT'), 175)

    assert.equal(standardSizeWeightG('RoeCrab', 'M'), 225)
    assert.equal(standardSizeWeightG('RoeCrab', 'L'), 300)
    assert.equal(standardSizeWeightG('RoeCrab', 'XL'), 400)

    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'M'), 138)
    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'L'), 175)
    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'XL'), 250)

    assert.equal(standardSizeWeightG('OilRoeCrab', 'M'), 175)
    assert.equal(standardSizeWeightG('OilRoeCrab', 'L'), 250)
    assert.equal(standardSizeWeightG('OilRoeCrab', 'XL'), 350)
  })

  it('computes mortality reserve from percentage and enforces at least 1 crab', () => {
    assert.deepEqual(computeReserveFromPct(40, 300_000, 10), {
      reserveCrabs: 4,
      reserveAmount: 1_200_000,
    })

    // 5% of 5 crabs = 0.25 -> ceil = 1 crab, never < 1 crab
    assert.deepEqual(computeReserveFromPct(5, 300_000, 5), {
      reserveCrabs: 1,
      reserveAmount: 300_000,
    })

    assert.deepEqual(computeReserveFromPct(0, 300_000, 10), {
      reserveCrabs: 0,
      reserveAmount: 0,
    })
  })

  it('computes min viable capital from percentage and rescales dynamically when costPerCrab drops', () => {
    const first = computeMinViableFromPct(40, 500_000, 80)
    assert.equal(first.minViableCrabs, 32)
    assert.equal(first.minViableCapital, 16_000_000)
    assert.ok(first.autoBasis.includes('32/40'))

    // When costPerCrab drops from 500_000 to 250_000, targetCapital = 10_000_000
    const rescaled = computeMinViableFromPct(40, 250_000, 80)
    const targetCapital = 40 * 250_000
    assert.equal(rescaled.minViableCrabs, 32)
    assert.equal(rescaled.minViableCapital, 8_000_000)
    assert.ok(rescaled.minViableCapital <= targetCapital)

    // Avoid IEEE-754 float ceil drift: (55 / 100) * 100 === 55.00000000000001
    assert.equal(computeMinViableFromPct(100, 300_000, 55).minViableCrabs, 55)
    assert.equal(computeMinViableFromPct(100, 300_000, 56).minViableCrabs, 56)
  })

  it('computes default 3 milestones preserving Utilities and Labour in MidCycle on NeedsRevision batches', () => {
    const items: RasCostItem[] = [
      { category: 'Seed', amount: 12_000_000 },
      { category: 'Feed', amount: 3_000_000 },
      { category: 'Utilities', amount: 2_000_000 },
      { category: 'Labour', amount: 1_500_000 },
      { category: 'MortalityReserve', amount: 1_500_000 },
    ]
    const milestones = computeDefaultMilestones(items, 20_000_000)
    assert.deepEqual(milestones, [
      { kind: 'Receipt', name: 'Nhận cua xong', pct: 60, amount: 12_000_000 },
      { kind: 'MidCycle', name: 'Giữa vụ', pct: 32.5, amount: 6_500_000 },
      { kind: 'Settlement', name: 'Quyết toán', pct: 7.5, amount: 1_500_000 },
    ])
  })

  it('normalizes legacy ?buoc= query params into the 3-step topological wizard', () => {
    assert.equal(normalizeLegacyBatchStep('lo'), 'ke-hoach')
    assert.equal(normalizeLegacyBatchStep('chi-phi'), 'ke-hoach')
    assert.equal(normalizeLegacyBatchStep('ke-hoach'), 'ke-hoach')
    assert.equal(normalizeLegacyBatchStep('gia'), 'gia-ban')
    assert.equal(normalizeLegacyBatchStep('gia-ban'), 'gia-ban')
    assert.equal(normalizeLegacyBatchStep('gui-duyet'), 'gui-duyet')
    assert.equal(normalizeLegacyBatchStep(null), 'ke-hoach')
    assert.equal(normalizeLegacyBatchStep('unknown'), 'ke-hoach')
  })
})
