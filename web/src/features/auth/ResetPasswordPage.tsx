import { useEffect, useState, type FormEvent } from 'react'
import { ArrowLeft, ArrowRight, LoaderCircle } from '../../shared/ui/icons'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { errorMessage } from '../../shared/api/http'
import { useAuthStore } from '../../shared/auth/authStore'
import { ErrorNote, FormErrors, Field, OpBtn, OpLoading, OpNote } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import PasswordInput from './PasswordInput'
import { useResetPassword, useVerifyResetToken } from './authApi'

const RESET_TOKEN_KEY = 'crabshare-reset-token'

/** Đặt lại mật khẩu mới từ liên kết khôi phục trong email (/reset-password?token=...). */
export default function ResetPasswordPage() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const urlToken = params.get('token')?.trim() ?? ''
  const [token, setToken] = useState(() => {
    if (urlToken) {
      try { sessionStorage.setItem(RESET_TOKEN_KEY, urlToken) } catch { /* ignore */ }
      return urlToken
    }
    try { return sessionStorage.getItem(RESET_TOKEN_KEY) ?? '' } catch { return '' }
  })

  // Xoá ?token= khỏi thanh địa chỉ và lịch sử trình duyệt để tránh lộ qua Referer/Ctrl+H; giữ bản tạm trong sessionStorage cho F5.
  useEffect(() => {
    if (!urlToken) return
    setToken(urlToken)
    try { sessionStorage.setItem(RESET_TOKEN_KEY, urlToken) } catch { /* ignore */ }
    window.history.replaceState(null, '', window.location.pathname)
  }, [urlToken])

  const verify = useVerifyResetToken(token)
  const reset = useResetPassword()
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [errors, setErrors] = useState<{ password?: string; confirm?: string }>({})
  const [message, setMessage] = useState('')

  useEffect(() => {
    if (verify.isError) {
      try { sessionStorage.removeItem(RESET_TOKEN_KEY) } catch { /* ignore */ }
    }
  }, [verify.isError])

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (reset.isPending) return
    const passwordError = password.length < 8 ? 'Mật khẩu cần ít nhất 8 ký tự.'
      : password.length > 100 ? 'Mật khẩu tối đa 100 ký tự.' : undefined
    const confirmError = !confirm ? 'Nhập lại mật khẩu mới để xác nhận.'
      : confirm !== password ? 'Mật khẩu xác nhận không khớp.' : undefined
    setErrors({ password: passwordError, confirm: confirmError })
    setMessage('')
    if (passwordError || confirmError) {
      const target = event.currentTarget.elements.namedItem(passwordError ? 'password' : 'confirm')
      if (target instanceof HTMLElement) target.focus()
      return
    }

    reset.mutate({ token, newPassword: password }, {
      onSuccess: () => {
        try { sessionStorage.removeItem(RESET_TOKEN_KEY) } catch { /* ignore */ }
        useAuthStore.getState().logout()
        navigate('/login?reset=1', { replace: true })
      },
      onError: (e) => setMessage(errorMessage(e)),
    })
  }

  return (
    <AuthLayout mode="recover" heading="Đặt lại mật khẩu">
      {!token ? (
        <div className="op-form">
          <div role="alert"><OpNote tone="danger">Thiếu mã khôi phục mật khẩu hoặc liên kết không đầy đủ.</OpNote></div>
          <Link className="auth-back-link" to="/forgot-password">Yêu cầu liên kết mới</Link>
        </div>
      ) : verify.isPending ? (
        <OpLoading label="Đang kiểm tra liên kết khôi phục…" />
      ) : verify.isError ? (
        <div className="op-form">
          <ErrorNote error={verify.error} />
          <Link className="auth-back-link" to="/forgot-password">Gửi lại liên kết khôi phục</Link>
        </div>
      ) : (
        <>
          <p className="auth-sublead">
            Đặt mật khẩu mới cho tài khoản <b>{verify.data.maskedEmail}</b>.
          </p>
          <form className="op-form" onSubmit={onSubmit} noValidate><FormErrors error={reset.error}>
            <Field name="newPassword" htmlFor="reset-password" label="Mật khẩu mới" hint="Từ 8 ký tự" descriptionId="reset-password-error"
              error={errors.password && <span role="alert">{errors.password}</span>}>
              <PasswordInput id="reset-password" name="password" autoComplete="new-password" minLength={8} maxLength={100} required value={password}
                placeholder="Nhập mật khẩu mới" aria-invalid={!!errors.password}
                aria-describedby={errors.password ? 'reset-password-error' : undefined}
                onChange={(e) => { setPassword(e.target.value); setErrors((c) => ({ ...c, password: undefined })); setMessage('') }} />
            </Field>
            <Field htmlFor="reset-confirm" label="Xác nhận mật khẩu mới" descriptionId="reset-confirm-error"
              error={errors.confirm && <span role="alert">{errors.confirm}</span>}>
              <PasswordInput id="reset-confirm" name="confirm" autoComplete="new-password" minLength={8} maxLength={100} required value={confirm}
                placeholder="Nhập lại mật khẩu mới" aria-invalid={!!errors.confirm}
                aria-describedby={errors.confirm ? 'reset-confirm-error' : undefined}
                onChange={(e) => { setConfirm(e.target.value); setErrors((c) => ({ ...c, confirm: undefined })); setMessage('') }} />
            </Field>
            {message && <ErrorNote error={reset.error} />}
            <OpBtn className="auth-submit" type="submit" full disabled={reset.isPending} aria-busy={reset.isPending}>
              {reset.isPending ? 'Đang cập nhật mật khẩu…' : 'Cập nhật mật khẩu'}
              {reset.isPending
                ? <LoaderCircle className="auth-spinner" size={18} aria-hidden="true" />
                : <ArrowRight size={18} aria-hidden="true" />}
            </OpBtn>
          </FormErrors></form>
        </>
      )}
      <Link className="auth-back-link" to="/login">
        <ArrowLeft size={15} aria-hidden="true" /> Quay lại đăng nhập
      </Link>
    </AuthLayout>
  )
}
