import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  CA_MAU_CRAB_ARCHETYPES,
  caMauSizeMeta,
  computeDefaultMilestones,
  computeMinViableFromPct,
  computeRemunerationTiersPreview,
  crabArchetypeMeta,
  normalizeLegacyBatchStep,
  rasCycleBounds,
  standardSizeWeightG,
  type RasCostItem,
} from './rasBatchModel.ts'

describe('rasBatchModel', () => {
  it('exposes 3 Cà Mau crab archetypes and handles legacy OilRoeCrab safely', () => {
    assert.deepEqual(
      CA_MAU_CRAB_ARCHETYPES.map((a) => [a.value, a.label, a.defaultDays, a.defaultInputWeightG]),
      [
        ['FatteningMudCrab', 'Cua thịt', 25, 250],
        ['RoeCrab', 'Cua gạch', 22, 250],
        ['YoungFemaleCrab', 'Cua cốm', 18, 160],
      ],
    )
    assert.deepEqual(rasCycleBounds('FatteningMudCrab'), { defaultDays: 25, minDays: 15, maxDays: 45 })
    assert.deepEqual(rasCycleBounds('RoeCrab'), { defaultDays: 22, minDays: 12, maxDays: 35 })
    assert.deepEqual(rasCycleBounds('YoungFemaleCrab'), { defaultDays: 18, minDays: 12, maxDays: 35 })
    assert.equal(crabArchetypeMeta('OilRoeCrab').label, 'Cua gạch dầu')
    assert.deepEqual(rasCycleBounds('OilRoeCrab'), { defaultDays: 22, minDays: 12, maxDays: 35 })
  })

  it('returns Cà Mau wholesale size metadata and standard weights per crab archetype', () => {
    assert.deepEqual(caMauSizeMeta('FatteningMudCrab', 'M'), {
      title: 'Cỡ ~250g (4 con/kg)',
      weightLabel: '220 – 290g/con',
      refText: 'Từ 360.000 đ/kg',
      stdWeightG: 250,
    })
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'L'), 350)
    assert.equal(standardSizeWeightG('FatteningMudCrab', 'XL'), 500)

    assert.equal(caMauSizeMeta('RoeCrab', 'L').title, 'Cỡ ~330g (3 con/kg)')
    assert.equal(standardSizeWeightG('RoeCrab', 'M'), 225)
    assert.equal(standardSizeWeightG('RoeCrab', 'L'), 330)
    assert.equal(standardSizeWeightG('RoeCrab', 'XL'), 450)

    assert.equal(caMauSizeMeta('YoungFemaleCrab', 'M').title, 'Cỡ 130 – 160g (6–8 con/kg)')
    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'M'), 145)
    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'L'), 200)
    assert.equal(standardSizeWeightG('YoungFemaleCrab', 'XL'), 280)
  })

  it('computes min viable capital from percentage and rescales dynamically when costPerCrab drops', () => {
    const first = computeMinViableFromPct(40, 500_000, 80)
    assert.equal(first.minViableCrabs, 32)
    assert.equal(first.minViableCapital, 16_000_000)
    assert.ok(first.autoBasis.includes('32/40'))

    const rescaled = computeMinViableFromPct(40, 250_000, 80)
    const targetCapital = 40 * 250_000
    assert.equal(rescaled.minViableCrabs, 32)
    assert.equal(rescaled.minViableCapital, 8_000_000)
    assert.ok(rescaled.minViableCapital <= targetCapital)

    assert.equal(computeMinViableFromPct(100, 300_000, 55).minViableCrabs, 55)
    assert.equal(computeMinViableFromPct(100, 300_000, 56).minViableCrabs, 56)
  })

  it('computes fair 2-stage disbursement (100% Seed + 50% Ops at Receipt, 50% Ops at MidCycle)', () => {
    const items: RasCostItem[] = [
      { category: 'Seed', amount: 8_000_000 },
      { category: 'Feed', amount: 1_200_000 },
      { category: 'Utilities', amount: 800_000 },
    ]
    // ops = 2_000_000 -> m1 = 8_000_000 + 1_000_000 = 9_000_000 (90%), m2 = 1_000_000 (10%)
    const milestones = computeDefaultMilestones(items, 10_000_000)
    assert.deepEqual(milestones, [
      { kind: 'Receipt', name: 'Đợt 1 · Nhận cua & đầu vụ', pct: 90, amount: 9_000_000 },
      { kind: 'MidCycle', name: 'Đợt 2 · Giữa vụ', pct: 10, amount: 1_000_000 },
    ])
  })

  it('preserves legacy 3-milestone preview when an older NeedsRevision draft still has MortalityReserve', () => {
    const legacyItems: RasCostItem[] = [
      { category: 'Seed', amount: 12_000_000 },
      { category: 'Feed', amount: 3_000_000 },
      { category: 'Utilities', amount: 2_000_000 },
      { category: 'Labour', amount: 1_500_000 },
      { category: 'MortalityReserve', amount: 1_500_000 },
    ]
    const milestones = computeDefaultMilestones(legacyItems, 20_000_000)
    assert.deepEqual(milestones, [
      { kind: 'Receipt', name: 'Nhận cua xong', pct: 60, amount: 12_000_000 },
      { kind: 'MidCycle', name: 'Giữa vụ', pct: 32.5, amount: 6_500_000 },
      { kind: 'Settlement', name: 'Quyết toán', pct: 7.5, amount: 1_500_000 },
    ])
  })

  it('computes 3-tier remuneration summary with 0% hard floor below 70% survival', () => {
    const preview = computeRemunerationTiersPreview(85, 20)
    assert.equal(preview.thresholdPct, 85)
    assert.equal(preview.hardFloorPct, 70)
    assert.equal(preview.fullOperatorPct, 20)
    assert.equal(preview.fullInvestorPct, 80)
    assert.equal(preview.halfOperatorPct, 10)
    assert.equal(preview.halfInvestorPct, 90)
    assert.deepEqual(
      preview.tiers.map((t) => [t.fromPct, t.toPct, t.operatorPct, t.investorPct]),
      [
        [0, 70, 0, 100],
        [70, 85, 10, 90],
        [85, 100, 20, 80],
      ],
    )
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
