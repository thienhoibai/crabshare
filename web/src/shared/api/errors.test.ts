// Chạy: node --test src/shared/api/errors.test.ts
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { AxiosError, type AxiosResponse } from 'axios'
import { LocalError, errorMessage, fieldErrors, shouldRetry } from './errors.ts'

const refused = (status: number, data: unknown = '') =>
  new AxiosError('x', 'ERR', undefined, undefined, { status, data } as AxiosResponse)

describe('errorMessage', () => {
  it('uses the sentence from the server and drops rule numbers', () => {
    assert.equal(errorMessage(refused(422, { detail: 'Lô đã khoá chi phí (BR-052, BR-054).' })), 'Lô đã khoá chi phí.')
  })
  it('joins field errors once each', () => {
    const error = refused(400, { detail: 'chung', errors: { Email: ['Email không được để trống.', 'Email không đúng định dạng.'], Phone: ['Số điện thoại không được để trống.'] } })
    assert.equal(errorMessage(error), 'Email không được để trống. Số điện thoại không được để trống.')
  })
  it('explains a status that came without a sentence', () => {
    assert.equal(errorMessage(refused(403)), 'Bạn không có quyền thực hiện việc này.')
    assert.equal(errorMessage(refused(502, '<html>Bad gateway</html>')), 'Hệ thống đang bận. Thử lại sau ít phút.')
    assert.equal(errorMessage(refused(418)), 'Có lỗi xảy ra. Thử lại sau.')
  })
  it('tells a slow server from a lost connection', () => {
    assert.equal(errorMessage(new AxiosError('x', AxiosError.ECONNABORTED)), 'Máy chủ phản hồi quá lâu. Kiểm tra mạng rồi thử lại.')
    assert.equal(errorMessage(new AxiosError('x', AxiosError.ERR_NETWORK)), 'Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.')
  })
  it('keeps the sentence of an error raised in the browser, hides any other', () => {
    assert.equal(errorMessage(new LocalError('Cần cho phép định vị.')), 'Cần cho phép định vị.')
    assert.equal(errorMessage(new TypeError("Cannot read properties of undefined (reading 'x')")), 'Có lỗi xảy ra. Thử lại sau.')
  })
})

describe('fieldErrors', () => {
  it('matches names whatever their case or JSON prefix', () => {
    assert.deepEqual(fieldErrors(refused(400, { errors: { 'Terms.Name': ['a'], '$.password': ['b'], 'Lines[0].Quantity': ['c'], '': ['d'] } })),
      { 'terms.name': 'a', password: 'b', 'lines[0].quantity': 'c', '': 'd' })
  })
  it('is empty when there is nothing per field', () => {
    assert.deepEqual(fieldErrors(refused(409, { detail: 'x' })), {})
    assert.deepEqual(fieldErrors(null), {})
  })
})

describe('shouldRetry', () => {
  it('retries once, only when another try could help', () => {
    for (const status of [400, 401, 403, 404, 409, 422, 429]) assert.equal(shouldRetry(0, refused(status)), false, String(status))
    for (const status of [408, 500, 503]) assert.equal(shouldRetry(0, refused(status)), true, String(status))
    assert.equal(shouldRetry(0, new AxiosError('x', AxiosError.ERR_NETWORK)), true)
    assert.equal(shouldRetry(1, refused(500)), false)
  })
})
