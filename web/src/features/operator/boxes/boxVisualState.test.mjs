import { test } from 'node:test'
import assert from 'node:assert/strict'
import { deriveBoxVisualState } from './boxVisualState.ts'

const box = { slotCode: '0248', phase: 'Growing', status: 'Occupied' }

test('death takes priority over follow-up signals', () => {
  const result = deriveBoxVisualState({ ...box, phase: 'Dead' }, { missingLog: true })
  assert.equal(result.status, 'critical')
  assert.equal(result.reasons[0].label, 'Cua chết, chờ thả bù')
})

test('unnumbered is independent of occupancy and phase', () => {
  const result = deriveBoxVisualState({ slotCode: null, phase: 'Unnumbered', status: 'Available' })
  assert.equal(result.status, 'empty')
  assert.equal(result.flags.unassigned, true)
})

test('water limits are inclusive and require an explicit range', () => {
  const context = { readings: [{ value: 8, min: 7, max: 8 }] }
  assert.equal(deriveBoxVisualState(box, context).status, 'growing')
  context.readings[0].value = 8.01
  assert.equal(deriveBoxVisualState(box, context).status, 'warning')
  assert.equal(deriveBoxVisualState(box).status, 'growing')
})

test('missing age policy does not invent an expiry', () => {
  const withPhoto = { ...box, latestEvidence: { receivedAt: '2026-11-01T00:00:00Z', reviewStatus: 'Accepted' } }
  const context = { now: Date.parse('2026-12-04T00:00:00Z') }
  assert.equal(deriveBoxVisualState(withPhoto, context).status, 'growing')
  assert.equal(deriveBoxVisualState(withPhoto, context, { evidenceMaxAgeHours: 48 }).status, 'warning')
})
