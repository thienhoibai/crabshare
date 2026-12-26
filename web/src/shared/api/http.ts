import axios, { AxiosError } from 'axios'
import { expireSession, useAuthStore } from '../auth/authStore'
import { demoTools } from '../demoTools'

/** Địa chỉ API lấy từ biến môi trường VITE_API_URL (xem web/.env.example). */
export const API_URL = import.meta.env.VITE_API_URL ?? 'http://localhost:5233'

/** Client HTTP dùng chung: tự gắn JWT, tự đăng xuất khi token hết hạn (401). */
export const http = axios.create({ baseURL: API_URL, timeout: 20_000 })

http.interceptors.request.use((config) => {
  const token = useAuthStore.getState().token
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})

http.interceptors.response.use(
  (res) => {
    // API chỉ trả JSON hoặc tệp. Nhận về một trang HTML nghĩa là địa chỉ API trỏ nhầm sang máy chủ web:
    // coi là lỗi để trang hiện báo lỗi và nút thử lại, thay vì đọc trang HTML như dữ liệu rồi vỡ.
    const type = String(res.headers['content-type'] ?? '')
    if (type.includes('text/html') && res.config.responseType !== 'blob')
      return Promise.reject(new AxiosError('Phản hồi không phải dữ liệu của API', AxiosError.ERR_BAD_RESPONSE, res.config, res.request, res))
    return res
  },
  async (error: AxiosError) => {
    // Tải tệp bị từ chối: lời giải thích của máy chủ cũng về dưới dạng Blob, đổi lại thành JSON để đọc được.
    if (error.response?.data instanceof Blob && error.response.data.type.includes('json')) {
      error.response.data = await error.response.data.text().then(JSON.parse).catch(() => undefined)
    }
    const token = useAuthStore.getState().token
    if (error.response?.status === 401 && token && error.config?.headers.Authorization === `Bearer ${token}`)
      expireSession()
    return Promise.reject(error)
  },
)

if (demoTools && typeof window !== 'undefined') {
  Object.assign(window, { __CRABSHARE_TEST__: { http, useAuthStore } })
}

export { errorMessage, fieldErrors, LocalError, type ApiProblem } from './errors'
