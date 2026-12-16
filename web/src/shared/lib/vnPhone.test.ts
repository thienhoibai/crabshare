import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  formatVnPhone,
  normalizeSupplierName,
  normalizeVnPhone,
  validateSupplierName,
  validateVnPhone,
} from './vnPhone.ts'

describe('vnPhone & supplier validation', () => {
  it('normalizes and formats Vietnamese mobile and landline phone numbers', () => {
    assert.equal(normalizeVnPhone('0912345678'), '0912345678')
    assert.equal(normalizeVnPhone('0912 345 678'), '0912345678')
    assert.equal(normalizeVnPhone('+84 912.345-678'), '0912345678')
    assert.equal(normalizeVnPhone('84387654321'), '0387654321')
    assert.equal(normalizeVnPhone('02903812345'), '02903812345')
    assert.equal(formatVnPhone('0912345678'), '0912 345 678')
    assert.equal(formatVnPhone('+842903812345'), '0290 381 2345')
  })

  it('rejects malformed or non-Vietnam phone numbers', () => {
    for (const bad of ['', '1234567890', '0123456789', '091234567', '09123456789', '0000000000', '0912abc678']) {
      assert.equal(normalizeVnPhone(bad), null)
      assert.ok(validateVnPhone(bad))
    }
    assert.equal(validateVnPhone('0912 345 678'), undefined)
  })

  it('validates and normalizes crab supplier names', () => {
    assert.equal(normalizeSupplierName('  Vựa   cua Rạch Gốc  '), 'Vựa cua Rạch Gốc')
    assert.equal(validateSupplierName('Vựa cua Rạch Gốc'), undefined)
    assert.ok(validateSupplierName(''))
    assert.ok(validateSupplierName('A'))
    assert.ok(validateSupplierName('123456'))
    assert.ok(validateSupplierName('---'))
  })
})
