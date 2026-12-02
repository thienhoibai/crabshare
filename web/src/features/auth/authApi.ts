import { useMutation } from '@tanstack/react-query'
import { http } from '../../shared/api/http'
import { useAuthStore, type Me } from '../../shared/auth/authStore'

/** Gọi API của Features/Auth bên backend. Mỗi feature có một file *Api.ts như thế này. */
export interface AuthResponse {
  accessToken: string
  expiresAt: string
  user: Me
}

export interface LoginInput { email: string; password: string }
export interface GoogleLoginInput { idToken: string; role?: 'Customer' | 'Investor' }
export interface RegisterInput {
  email: string
  password: string
  fullName: string
  phone?: string
  role: 'Customer' | 'Investor'
  /** Individual, Household, Company. */
  partyType?: string
  /** Tên pháp lý của tổ chức; cá nhân để trống thì lấy họ tên. */
  legalName?: string
  /** Mã số thuế hoặc số đăng ký kinh doanh. */
  registrationNo?: string
  /** Loại khách: Restaurant, Trader, Wholesaler, Agent, CentralKitchen, Other. */
  customerType?: string
}

export const authApi = {
  login: (body: LoginInput) => http.post<AuthResponse>('/api/auth/login', body).then((r) => r.data),
  googleLogin: (body: GoogleLoginInput) => http.post<AuthResponse>('/api/auth/google', body).then((r) => r.data),
  register: (body: RegisterInput) => http.post<AuthResponse>('/api/auth/register', body).then((r) => r.data),
  refresh: () => http.post<AuthResponse>('/api/auth/refresh').then((r) => r.data),
  me: () => http.get<Me>('/api/auth/me').then((r) => r.data),
}

/** Làm mới JWT từ quyền mới nhất trong CSDL (không cần đăng xuất rồi đăng nhập lại). */
export async function refreshSession(): Promise<AuthResponse> {
  const res = await authApi.refresh()
  useAuthStore.getState().setSession(res.accessToken, res.expiresAt, res.user)
  return res
}

/** Đăng nhập xong thì lưu phiên vào authStore. */
export function useLogin() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: ({ remember: _remember, ...body }: LoginInput & { remember?: boolean }) => authApi.login(body),
    onSuccess: (res, input) => setSession(res.accessToken, res.expiresAt, res.user, input.remember ?? true),
  })
}

export function useGoogleLogin() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: ({ remember: _remember, ...body }: GoogleLoginInput & { remember?: boolean }) => authApi.googleLogin(body),
    onSuccess: (res, input) => setSession(res.accessToken, res.expiresAt, res.user, input.remember ?? true),
  })
}

export function useRegister() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: authApi.register,
    onSuccess: (res) => setSession(res.accessToken, res.expiresAt, res.user, true),
  })
}
