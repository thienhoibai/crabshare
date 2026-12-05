import { useState, type FormEvent } from 'react'
import { ArrowRight, LoaderCircle } from '../../shared/ui/icons'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { errorMessage } from '../../shared/api/http'
import { homePathFor, PROFILE_SETUP_PATH } from '../../shared/auth/authStore'
import { Field, Input, OpBtn, OpNote } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import GoogleSignInButton from './GoogleSignInButton'
import PasswordInput from './PasswordInput'
import TermsDialog from './TermsDialog'
import { useGoogleLogin, useLogin, type AuthResponse } from './authApi'
import { DEMO_ACCOUNTS } from './demoAccounts'

/** Đăng nhập qua POST /api/auth/login. Đăng nhập xong về trang của vai trò, hoặc trang đang mở dở (?next=). */
export default function LoginPage() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const login = useLogin()
  const googleLogin = useGoogleLogin()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [message, setMessage] = useState('')
  const [errors, setErrors] = useState<{ email?: string; password?: string }>({})
  const [termsOpen, setTermsOpen] = useState(false)
  const busy = login.isPending || googleLogin.isPending
  const resetSucceeded = params.get('reset') === '1'

  const finishSignIn = (res: AuthResponse) =>
    navigate(res.user.customerProfileRequired ? PROFILE_SETUP_PATH : params.get('next') ?? homePathFor(res.user), { replace: true })

  const submit = (creds: { email: string; password: string }) => {
    setMessage('')
    login.mutate(creds, {
      onSuccess: finishSignIn,
      onError: (e) => setMessage(errorMessage(e)),
    })
  }

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (busy) return
    const emailInput = event.currentTarget.elements.namedItem('email') as HTMLInputElement
    const passwordInput = event.currentTarget.elements.namedItem('password') as HTMLInputElement
    const emailError = !email.trim() ? 'Nhập địa chỉ email của bạn.'
      : emailInput.validity.typeMismatch ? 'Email không đúng định dạng.' : undefined
    const passwordError = !password.trim() ? 'Nhập mật khẩu của bạn.' : undefined
    setErrors({ email: emailError, password: passwordError })
    setMessage('')
    if (emailError || passwordError) {
      const invalidInput = emailError ? emailInput : passwordInput
      invalidInput.focus()
      return
    }
    submit({ email: email.trim(), password })
  }

  return (
    <AuthLayout mode="login">
      <form className="op-form" onSubmit={onSubmit} onChange={() => setMessage('')} noValidate>
        {resetSucceeded && !message && (
          <div role="status">
            <OpNote tone="ok">Đã đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.</OpNote>
          </div>
        )}
        <Field htmlFor="login-email" label="Email" descriptionId="login-email-error"
          error={errors.email && <span role="alert">{errors.email}</span>}>
          <Input id="login-email" name="email" type="email" autoComplete="email" value={email} placeholder="Nhập địa chỉ email" required
            aria-invalid={!!errors.email} aria-describedby={errors.email ? 'login-email-error' : undefined}
            onChange={(e) => { setEmail(e.target.value); setErrors((current) => ({ ...current, email: undefined })) }} />
        </Field>
        <Field htmlFor="login-password" label="Mật khẩu" descriptionId="login-password-error"
          error={errors.password && <span role="alert">{errors.password}</span>}>
          <PasswordInput id="login-password" name="password" autoComplete="current-password" value={password} placeholder="Nhập mật khẩu" required
            aria-invalid={!!errors.password} aria-describedby={errors.password ? 'login-password-error' : undefined}
            onChange={(e) => { setPassword(e.target.value); setErrors((current) => ({ ...current, password: undefined })) }} />
        </Field>
        <div className="auth-forgot-row">
          <Link className="auth-forgot-link" to={email.trim() ? `/quen-mat-khau?email=${encodeURIComponent(email.trim())}` : '/quen-mat-khau'}>
            Quên mật khẩu?
          </Link>
        </div>
        {message && <div role="alert"><OpNote tone="danger">{message}</OpNote></div>}
        <OpBtn className="auth-submit" type="submit" full disabled={busy} aria-busy={login.isPending}>
          {login.isPending ? 'Đang đăng nhập…' : 'Đăng nhập'}
          {login.isPending ? <LoaderCircle className="auth-spinner" size={18} aria-hidden="true" /> : <ArrowRight size={18} aria-hidden="true" />}
        </OpBtn>
      </form>

      <GoogleSignInButton
        mode="login"
        disabled={busy}
        onCredential={(idToken) => {
          setMessage('')
          setErrors({})
          googleLogin.mutate({ idToken }, { onSuccess: finishSignIn, onError: (e) => setMessage(errorMessage(e)) })
        }}
      />
      <p className="auth-legal">
        Bằng việc tiếp tục, bạn đồng ý với{' '}
        <button type="button" className="auth-consent__link" onClick={() => setTermsOpen(true)}>
          Điều khoản sử dụng
        </button>.
      </p>
      <TermsDialog open={termsOpen} onClose={() => setTermsOpen(false)} />

      {import.meta.env.DEV && (
        <div className="op-form auth-demo">
          <p className="auth-demo-label">Tài khoản mẫu, chỉ có khi chạy thử</p>
          <div className="op-demo">
            {DEMO_ACCOUNTS.map((a) => (
              <button key={a.email} type="button" disabled={busy}
                onClick={() => { setErrors({}); setEmail(a.email); setPassword(a.password); submit(a) }}>
                <b>{a.label}</b>
                <small>{a.hint}</small>
              </button>
            ))}
          </div>
        </div>
      )}
    </AuthLayout>
  )
}
