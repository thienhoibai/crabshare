import { useMutation, useQuery } from '@tanstack/react-query'
import { http } from '../../shared/api/http'
import { useAuthStore, type Me } from '../../shared/auth/authStore'

/** Gọi API của Features/Auth bên backend. Mỗi feature có một file *Api.ts như thế này. */
export type SignupRole = 'Customer' | 'Investor' | 'Operator'

export interface AuthResponse {
  accessToken: string
  expiresAt: string
  user: Me
}

export interface GoogleAuthResponse {
  accessToken: string | null
  expiresAt: string | null
  user: Me | null
  requiresRoleSelection?: boolean
  pendingToken?: string | null
  email?: string | null
  fullName?: string | null
}

export interface LoginInput { email: string; password: string }
export interface GoogleLoginInput { idToken: string; role?: SignupRole }
export interface CompleteGoogleSignupInput { pendingToken: string; role: SignupRole }
export interface ForgotPasswordInput { email: string }
export interface ForgotPasswordResponse { message: string }
export interface VerifyResetTokenResponse { maskedEmail: string }
export interface ResetPasswordInput { token: string; newPassword: string }
export interface RegisterInput {
  email: string
  password: string
  fullName: string
  phone?: string
  role: SignupRole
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
  googleLogin: (body: GoogleLoginInput) => http.post<GoogleAuthResponse>('/api/auth/google', body).then((r) => r.data),
  completeGoogleSignup: (body: CompleteGoogleSignupInput) => http.post<AuthResponse>('/api/auth/google/complete', body).then((r) => r.data),
  register: (body: RegisterInput) => http.post<AuthResponse>('/api/auth/register', body).then((r) => r.data),
  forgotPassword: (body: ForgotPasswordInput) => http.post<ForgotPasswordResponse>('/api/auth/forgot-password', body).then((r) => r.data),
  verifyResetToken: (token: string) => http.get<VerifyResetTokenResponse>('/api/auth/reset-password/verify', { params: { token } }).then((r) => r.data),
  resetPassword: (body: ResetPasswordInput) => http.post<void>('/api/auth/reset-password', body).then((r) => r.data),
  refresh: () => http.post<AuthResponse>('/api/auth/refresh').then((r) => r.data),
  me: () => http.get<Me>('/api/auth/me').then((r) => r.data),
}

let refreshInFlight: Promise<AuthResponse> | null = null

/** Làm mới JWT từ quyền mới nhất trong CSDL (không cần đăng xuất rồi đăng nhập lại). */
export async function refreshSession(): Promise<AuthResponse> {
  if (!refreshInFlight) {
    refreshInFlight = authApi.refresh()
      .then((res) => {
        useAuthStore.getState().setSession(res.accessToken, res.expiresAt, res.user)
        return res
      })
      .finally(() => {
        refreshInFlight = null
      })
  }
  return refreshInFlight
}

/** Đăng nhập xong thì lưu phiên vào authStore (sessionStorage + đồng bộ đa tab). */
export function useLogin() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: authApi.login,
    onSuccess: (res) => setSession(res.accessToken, res.expiresAt, res.user),
  })
}

export function useGoogleLogin() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: authApi.googleLogin,
    onSuccess: (res) => {
      if (!res.requiresRoleSelection && res.accessToken && res.expiresAt && res.user) {
        setSession(res.accessToken, res.expiresAt, res.user)
      }
    },
  })
}

export function useCompleteGoogleSignup() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: authApi.completeGoogleSignup,
    onSuccess: (res) => setSession(res.accessToken, res.expiresAt, res.user),
  })
}

export function useRegister() {
  const setSession = useAuthStore((s) => s.setSession)
  return useMutation({
    mutationFn: authApi.register,
    onSuccess: (res) => setSession(res.accessToken, res.expiresAt, res.user),
  })
}

export function useForgotPassword() {
  return useMutation({ mutationFn: authApi.forgotPassword })
}

export function useVerifyResetToken(token: string) {
  return useQuery({
    queryKey: ['auth', 'verify-reset-token', token],
    queryFn: () => authApi.verifyResetToken(token),
    enabled: token.length > 0,
    retry: false,
    staleTime: 0,
  })
}

export function useResetPassword() {
  return useMutation({ mutationFn: authApi.resetPassword })
}
