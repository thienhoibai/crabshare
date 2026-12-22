import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  CA_MAU_CRAB_ARCHETYPES,
  DEFAULT_FUNDING_WINDOW_DAYS,
  DEFAULT_INPUT_WEIGHT_BRACKET_ID,
  INPUT_WEIGHT_BRACKETS,
  MAX_FUNDING_WINDOW_DAYS,
  MIN_MODE_P_QUANTITY,
  YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS,
  addDaysIso,
  assessOutputSizeForInput,
  computeRemunerationTiersPreview,
  crabArchetypeMeta,
  defaultInputWeightBracketId,
  fundingDeadlineDateToIso,
  inputWeightBracketById,
  inputWeightBracketsForCrabType,
  isoToVnDate,
  minViableCrabsFor,
  nearestInputWeightBracket,
  normalizeLegacyBatchStep,
  rasCycleBounds,
  validateFundingDeadlineDate,
} from './rasBatchModel.ts'

describe('rasBatchModel', () => {
  it('exposes 4 input weight brackets and resolves nearest/legacy brackets safely', () => {
    assert.deepEqual(
      INPUT_WEIGHT_BRACKETS.map((b) => [b.id, b.label, b.midpointG]),
      [
        ['150-200', '150 – 200g', 175],
        ['200-250', '200 – 250g', 225],
        ['250-300', '250 – 300g', 275],
        ['300-350', '300 – 350g', 325],
      ],
    )
    assert.equal(DEFAULT_INPUT_WEIGHT_BRACKET_ID, '200-250')
    assert.equal(inputWeightBracketById('250-300').midpointG, 275)
    assert.equal(inputWeightBracketById('250-350').id, '250-300')
    assert.equal(inputWeightBracketById('350-450').id, '300-350')
    assert.equal(inputWeightBracketById('unknown').id, '200-250')
    assert.equal(nearestInputWeightBracket(160).id, '150-200')
    assert.equal(nearestInputWeightBracket(250).id, '200-250')
    assert.equal(nearestInputWeightBracket(290).id, '250-300')
    assert.equal(nearestInputWeightBracket(340).id, '300-350')
    assert.equal(nearestInputWeightBracket(null).id, '200-250')
    assert.equal(nearestInputWeightBracket(0).id, '200-250')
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

  it('matches decimal.Round for a half share exactly between two hundredths', () => {
    assert.equal(computeRemunerationTiersPreview(85, 20.01).halfOperatorPct, 10)
    assert.equal(computeRemunerationTiersPreview(85, 20.03).halfOperatorPct, 10.02)
  })

  it('normalizes ?step= and legacy ?buoc= query params into the 2-step wizard', () => {
    assert.equal(normalizeLegacyBatchStep('lo'), 'setup')
    assert.equal(normalizeLegacyBatchStep('chi-phi'), 'setup')
    assert.equal(normalizeLegacyBatchStep('ke-hoach'), 'setup')
    assert.equal(normalizeLegacyBatchStep('gia'), 'setup')
    assert.equal(normalizeLegacyBatchStep('gia-ban'), 'setup')
    assert.equal(normalizeLegacyBatchStep('thiet-lap'), 'setup')
    assert.equal(normalizeLegacyBatchStep('setup'), 'setup')
    assert.equal(normalizeLegacyBatchStep('disbursement'), 'review')
    assert.equal(normalizeLegacyBatchStep('giai-ngan'), 'review')
    assert.equal(normalizeLegacyBatchStep('von'), 'review')
    assert.equal(normalizeLegacyBatchStep('ke-hoach-von'), 'review')
    assert.equal(normalizeLegacyBatchStep('gui-duyet'), 'review')
    assert.equal(normalizeLegacyBatchStep('review'), 'review')
    assert.equal(normalizeLegacyBatchStep(null), 'setup')
    assert.equal(normalizeLegacyBatchStep('unknown'), 'setup')
  })

  it('provides crab-type-specific input brackets, min viable crab count, and output size checks', () => {
    assert.deepEqual(
      inputWeightBracketsForCrabType('YoungFemaleCrab').map((b) => b.id),
      YOUNG_FEMALE_INPUT_WEIGHT_BRACKETS.map((b) => b.id),
    )
    assert.equal(defaultInputWeightBracketId('YoungFemaleCrab'), '125-150')
    assert.equal(defaultInputWeightBracketId('FatteningMudCrab'), '200-250')

    assert.equal(MIN_MODE_P_QUANTITY, 10)
    assert.equal(minViableCrabsFor(40), 32)
    assert.equal(minViableCrabsFor(41), 33)
    assert.equal(minViableCrabsFor(1), 1)
    assert.equal(minViableCrabsFor(0), 0)

    const b300 = inputWeightBracketById('300-350', 'FatteningMudCrab')
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'M', weightFromG: 250, weightToG: 300, weightBoundary: 'LowerInclusive' }, b300).status,
      'blocked_smaller',
    )
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'L', weightFromG: 300, weightToG: 350, weightBoundary: 'LowerInclusive' }, b300).status,
      'plausible',
    )
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'XL', weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive' }, b300).status,
      'plausible',
    )
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'XXL', weightFromG: 400, weightToG: null, weightBoundary: 'LowerInclusive' }, b300).status,
      'plausible',
    )

    const b150 = inputWeightBracketById('150-200', 'FatteningMudCrab')
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'XL', weightFromG: 350, weightToG: 400, weightBoundary: 'LowerInclusive' }, b150).status,
      'warn_high_jump',
    )
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'XXL', weightFromG: 400, weightToG: null, weightBoundary: 'LowerInclusive' }, b150).status,
      'warn_high_jump',
    )

    const b250 = inputWeightBracketById('250-300', 'FatteningMudCrab')
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'M', weightFromG: 250, weightToG: 300, weightBoundary: 'LowerInclusive' }, b250).status,
      'plausible',
    )
    assert.equal(
      assessOutputSizeForInput({ sizeCode: 'M', weightFromG: 200, weightToG: 250, weightBoundary: 'LowerInclusive' }, b250).status,
      'blocked_smaller',
    )

    assert.equal(DEFAULT_FUNDING_WINDOW_DAYS, 7)
    assert.equal(addDaysIso('2026-12-16', 7), '2026-12-23')
    assert.equal(fundingDeadlineDateToIso('2026-12-23'), '2026-12-23T23:59:00+07:00')
    assert.equal(isoToVnDate('2026-12-23T16:59:00Z'), '2026-12-23')
    assert.ok(validateFundingDeadlineDate('', '2026-12-16'))
    assert.ok(validateFundingDeadlineDate('2026-12-16', '2026-12-16'))
    assert.ok(validateFundingDeadlineDate('2026-12-15', '2026-12-16'))
    assert.equal(validateFundingDeadlineDate(addDaysIso('2026-12-16', 7), '2026-12-16'), undefined)
    assert.equal(validateFundingDeadlineDate(addDaysIso('2026-12-16', MAX_FUNDING_WINDOW_DAYS), '2026-12-16'), undefined)
    assert.ok(validateFundingDeadlineDate(addDaysIso('2026-12-16', MAX_FUNDING_WINDOW_DAYS + 1), '2026-12-16'))
  })
})
