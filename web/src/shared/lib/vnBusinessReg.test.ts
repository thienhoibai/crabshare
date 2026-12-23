import { it } from 'node:test'
import assert from 'node:assert/strict'
import { householdRegNoError, normalizeHouseholdRegNo } from './vnBusinessReg.ts'

const CCCD = '096182000103'

it('nhận ba dạng số giấy chứng nhận còn lưu hành', () => {
  assert.equal(normalizeHouseholdRegNo(' 61a8 000214 '), '61A8000214')
  for (const ok of ['61A8000214', '61a8 000214', '2001234567', CCCD]) assert.equal(householdRegNoError(ok, CCCD), undefined, ok)
})

it('chặn số trống, sai dạng, hoặc 12 số khác CCCD chủ hộ', () => {
  assert.match(householdRegNoError('  ', CCCD)!, /Vui lòng nhập/)
  for (const bad of ['HKD-CDV-0214', '61A7000214', '61A800021', '123456789', '61Đ8000214']) assert.match(householdRegNoError(bad, CCCD)!, /chưa đúng dạng/, bad)
  assert.match(householdRegNoError('096182000104', CCCD)!, /phải trùng với số CCCD/)
})
