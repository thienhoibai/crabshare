import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  CA_MAU_CRAB_ARCHETYPES,
  DEFAULT_COST_NORM_CONFIG,
  DEFAULT_FEED_UNIT_PRICE_VND,
  DEFAULT_INPUT_WEIGHT_BRACKET_ID,
  DEFAULT_UTILITIES_RATE_PER_BOX_DAY,
  INPUT_WEIGHT_BRACKETS,
  caMauSizeMeta,
  computeAutoFeed,
  computeAutoUtilities,
  computeDefaultMilestones,
  computeMinViableFromPct,
  computeRemunerationTiersPreview,
  crabArchetypeMeta,
  inputWeightBracketById,
  nearestInputWeightBracket,
  normalizeLegacyBatchStep,
  rasCycleBounds,
  standardSizeWeightG,
  type RasCostItem,
} from './rasBatchModel.ts'

describe('rasBatchModel', () => {
  it('exposes 4 input weight brackets and resolves nearest bracket safely for legacy weights', () => {
    assert.deepEqual(
      INPUT_WEIGHT_BRACKETS.map((b) => [b.id, b.label, b.midpointG]),
      [
        ['150-200', '150 – 200g', 175],
        ['200-250', '200 – 250g', 225],
        ['250-350', '250 – 350g', 300],
        ['350-450', '350 – 450g', 400],
      ],
    )
    assert.equal(DEFAULT_INPUT_WEIGHT_BRACKET_ID, '200-250')
    assert.equal(inputWeightBracketById('250-350').midpointG, 300)
    assert.equal(inputWeightBracketById('unknown').id, '200-250')
    assert.equal(nearestInputWeightBracket(160).id, '150-200')
    assert.equal(nearestInputWeightBracket(250).id, '200-250')
    assert.equal(nearestInputWeightBracket(330).id, '250-350')
    assert.equal(nearestInputWeightBracket(420).id, '350-450')
    assert.equal(nearestInputWeightBracket(null).id, '200-250')
    assert.equal(nearestInputWeightBracket(0).id, '200-250')
  })

  it('auto-computes fresh feed (5% BW/day x 35,000 VND/kg, min 1 kg) and RAS utilities (1,000 VND/box/day)', () => {
    assert.equal(DEFAULT_FEED_UNIT_PRICE_VND, 35_000)
    assert.equal(DEFAULT_UTILITIES_RATE_PER_BOX_DAY, 1_000)

    // 40 con × 225g × 5% × 25 ngày = 11.25 kg -> round1 = 11.3 kg × 35.000 = 395.500 đ
    assert.deepEqual(computeAutoFeed(40, 225, 25), {
      quantityKg: 11.3,
      unitPrice: 35_000,
      amount: 395_500,
    })

    // Small batch floor: 1 con × 175g × 5% × 15 ngày = 0.131 kg -> clamped to 1 kg
    assert.deepEqual(computeAutoFeed(1, 175, 15), {
      quantityKg: 1,
      unitPrice: 35_000,
      amount: 35_000,
    })

    // Missing or zero inputs yield 0
    assert.deepEqual(computeAutoFeed(null, 225, 25), { quantityKg: 0, unitPrice: 35_000, amount: 0 })
    assert.deepEqual(computeAutoFeed(40, 225, 0), { quantityKg: 0, unitPrice: 35_000, amount: 0 })

    // Utilities: 40 hộp × 25 ngày × 1.000 đ = 1.000.000 đ
    assert.deepEqual(computeAutoUtilities(40, 25), { ratePerBoxDay: 1_000, amount: 1_000_000 })
    assert.deepEqual(computeAutoUtilities(0, 25), { ratePerBoxDay: 1_000, amount: 0 })
    assert.deepEqual(computeAutoUtilities(40, null), { ratePerBoxDay: 1_000, amount: 0 })

    // Custom DB norms
    const custom = {
      ...DEFAULT_COST_NORM_CONFIG,
      feedPctDefaultPerDay: 6,
      feedUnitPriceRefVnd: 40_000,
      utilitiesRateDefaultVnd: 1_200,
    }
    assert.deepEqual(computeAutoFeed(40, 225, 25, custom), {
      quantityKg: 13.5,
      unitPrice: 40_000,
      amount: 540_000,
    })
    assert.deepEqual(computeAutoUtilities(40, 25, custom), { ratePerBoxDay: 1_200, amount: 1_200_000 })
  })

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

  it('normalizes legacy ?buoc= query params into the 2-step simplified wizard', () => {
    assert.equal(normalizeLegacyBatchStep('lo'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('chi-phi'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('ke-hoach'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('gia'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('gia-ban'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('thiet-lap'), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('gui-duyet'), 'gui-duyet')
    assert.equal(normalizeLegacyBatchStep(null), 'thiet-lap')
    assert.equal(normalizeLegacyBatchStep('unknown'), 'thiet-lap')
  })
})
