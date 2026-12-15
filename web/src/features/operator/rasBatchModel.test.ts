import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  CA_MAU_CRAB_ARCHETYPES,
  DEFAULT_INPUT_WEIGHT_BRACKET_ID,
  INPUT_WEIGHT_BRACKETS,
  computeRemunerationTiersPreview,
  crabArchetypeMeta,
  inputWeightBracketById,
  nearestInputWeightBracket,
  normalizeLegacyBatchStep,
  rasCycleBounds,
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
