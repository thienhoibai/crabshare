import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { matchCode, shortCode } from './shortCode.ts'

describe('shortCode', () => {
  it('shortens only the random codes issued by the server', () => {
    assert.equal(shortCode('CU7K2M9QXZ'), '#9QXZ')
    assert.equal(shortCode('OD7K2M9QXZ2PA'), '#Z2PA')
    for (const kept of ['P-2612-01', 'HD20261206-000041', 'PO-2611-01', 'FAT-L-G1', 'A-03']) assert.equal(shortCode(kept), kept)
    assert.equal(shortCode('P-2612-01-004'), '#004')
    assert.equal(shortCode(null), null)
  })

  it('finds a row by the full code or by the ending shown on screen, never by an ambiguous one', () => {
    const rows = ['CU7K2M9QXZ', 'CU11119QXZ', 'CU7K2M0001']
    const find = (typed: string) => matchCode(rows, typed, (r) => r)
    assert.equal(find('cu7k2m9qxz'), 'CU7K2M9QXZ')
    assert.equal(find('#0001'), 'CU7K2M0001')
    assert.equal(find('9QXZ'), null)
    assert.equal(find('01'), null)
  })
})
