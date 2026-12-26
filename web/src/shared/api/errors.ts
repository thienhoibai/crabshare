/* Đọc lỗi của API thành câu cho người dùng. Tệp thuần, không đụng React hay phiên đăng nhập, nên chạy được bằng `node --test`.
   Backend trả ProblemDetails: { status, code, detail, errors? } (Common/Errors). */
import axios from 'axios'

/** Lỗi theo chuẩn ProblemDetails mà backend trả về. */
export interface ApiProblem {
  status: number
  title?: string
  detail?: string
  code?: string
  /** Lỗi theo từng ô, khoá là tên thuộc tính của DTO: { "Email": ["Email không được để trống."] }. */
  errors?: Record<string, string[]>
}

/** Lỗi phát sinh ở trình duyệt (chưa bật định vị, chưa chọn ảnh), có sẵn câu báo cho người dùng. */
export class LocalError extends Error {}

/** Bỏ phần dẫn số quy tắc như "(BR-164)" mà backend ghi trong câu báo lỗi: người dùng không cần thấy. */
const plain = (text: string) => text.replace(/\s*\((?:BR|UC|TL|TH|NH)-[^)]*\)/g, '').trim()

const UNKNOWN = 'Có lỗi xảy ra. Thử lại sau.'
const BUSY = 'Hệ thống đang bận. Thử lại sau ít phút.'

/** Câu báo khi phản hồi không kèm lời giải thích (máy chủ trung gian trả lỗi thay cho API). */
const BY_STATUS: Record<number, string> = {
  401: 'Phiên đăng nhập đã hết hạn. Đăng nhập lại để tiếp tục.',
  403: 'Bạn không có quyền thực hiện việc này.',
  404: 'Không tìm thấy nội dung này. Có thể đã bị xoá hoặc đường dẫn đã đổi.',
  408: 'Gửi dữ liệu quá lâu. Kiểm tra mạng rồi thử lại.',
  409: 'Dữ liệu vừa thay đổi. Tải lại trang rồi thử lại.',
  413: 'Tệp gửi lên quá lớn. Chọn tệp nhỏ hơn rồi thử lại.',
  429: 'Bạn thao tác quá nhanh. Đợi một lát rồi thử lại.',
  500: 'Hệ thống gặp lỗi. Thử lại sau ít phút.',
  502: BUSY, 503: BUSY, 504: BUSY,
}

const problemOf = (error: unknown): ApiProblem | undefined => {
  const data = axios.isAxiosError<ApiProblem>(error) ? error.response?.data : undefined
  return data && typeof data === 'object' ? data : undefined
}

/** Tên ô dùng để đối chiếu: "$.Password" và "password" là một; phân biệt hoa thường không có nghĩa. */
export const fieldKey = (name: string) => name.replace(/^\$\.?/, '').toLowerCase()

/** Lỗi theo từng ô, mỗi ô một câu; khoá đã qua fieldKey, khoá rỗng là lỗi của cả form. */
export function fieldErrors(error: unknown): Record<string, string> {
  const result: Record<string, string> = {}
  for (const [name, messages] of Object.entries(problemOf(error)?.errors ?? {})) {
    const first = messages.find((m) => m.trim())
    if (first) result[fieldKey(name)] ??= plain(first)
  }
  return result
}

/** Lấy câu thông báo lỗi dễ đọc từ bất kỳ lỗi nào (dùng trong toast, khung báo lỗi). */
export function errorMessage(error: unknown): string {
  if (error instanceof LocalError) return error.message
  if (!axios.isAxiosError(error)) return UNKNOWN
  const fields = [...new Set(Object.values(fieldErrors(error)))]
  if (fields.length) return fields.join(' ')
  const detail = problemOf(error)?.detail
  if (detail) return plain(detail)
  if (error.response) return BY_STATUS[error.response.status] ?? UNKNOWN
  if (error.code === 'ECONNABORTED' || error.code === 'ETIMEDOUT') return 'Máy chủ phản hồi quá lâu. Kiểm tra mạng rồi thử lại.'
  if (typeof navigator !== 'undefined' && navigator.onLine === false) return 'Thiết bị đang mất kết nối mạng. Kết nối lại rồi thử lại.'
  return 'Không kết nối được máy chủ. Kiểm tra mạng rồi thử lại.'
}

/** Truy vấn lỗi thì gọi lại một lần, trừ khi máy chủ đã trả lời dứt khoát (không có quyền, không tìm thấy, dữ liệu sai). */
export function shouldRetry(failures: number, error: unknown): boolean {
  const status = axios.isAxiosError(error) ? error.response?.status ?? 0 : 0
  return failures < 1 && !(status >= 400 && status < 500 && status !== 408)
}
