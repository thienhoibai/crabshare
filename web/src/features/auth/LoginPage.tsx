import { useState, type FormEvent } from 'react'
import { isAxiosError } from 'axios'
import { ArrowRight, LoaderCircle } from '../../shared/ui/icons'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { errorMessage, type ApiProblem } from '../../shared/api/http'
import { OPERATOR_REGISTRATION_PATH, PROFILE_SETUP_PATH, resolveNextPathFor, type Me } from '../../shared/auth/authStore'
import { Field, Input, OpBtn, OpNote } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import GoogleSignInButton from './GoogleSignInButton'
import PasswordInput from './PasswordInput'
import RoleWelcomePicker, { roleMetaFor } from './RoleWelcomePicker'
import TermsDialog from './TermsDialog'
import { useCompleteGoogleSignup, useGoogleLogin, useLogin, type SignupRole } from './authApi'
import { DEMO_ACCOUNTS } from './demoAccounts'

interface PendingGoogleState {
  pendingToken: string
  email: string
  fullName: string
}

/** Đăng nhập qua POST /api/auth/login hoặc Google. Nếu tài khoản Google chưa tồn tại thì mở màn Welcome chọn vai trò trước khi tạo. */
export default function LoginPage() {
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const login = useLogin()
  const googleLogin = useGoogleLogin()
  const completeGoogle = useCompleteGoogleSignup()

  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [message, setMessage] = useState('')
  const [errors, setErrors] = useState<{ email?: string; password?: string }>({})
  const [termsOpen, setTermsOpen] = useState(false)
  const [pendingGoogle, setPendingGoogle] = useState<PendingGoogleState | null>(null)
  const [hoveredRole, setHoveredRole] = useState<SignupRole | null>(null)
  const [completingRole, setCompletingRole] = useState<SignupRole | null>(null)

  const busy = login.isPending || googleLogin.isPending || completeGoogle.isPending
  const resetSucceeded = params.get('reset') === '1'
  const next = params.get('next')

  const finishExistingSignIn = (user: Me) =>
    navigate(resolveNextPathFor(user, next), { replace: true })

  const finishNewGoogleAccount = (chosenRole: SignupRole, user: Me) => {
    if (chosenRole === 'Operator' || user.operatorOnboardingPending) {
      navigate(OPERATOR_REGISTRATION_PATH, { replace: true })
      return
    }
    if (chosenRole === 'Investor' || user.customerProfileRequired) {
      navigate(PROFILE_SETUP_PATH, { replace: true })
      return
    }
    navigate(resolveNextPathFor(user, next), { replace: true })
  }

  const submit = (creds: { email: string; password: string }) => {
    setMessage('')
    login.mutate(creds, {
      onSuccess: (res) => finishExistingSignIn(res.user),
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

  if (pendingGoogle) {
    const activeSpeech = roleMetaFor(hoveredRole ?? 'Customer').speech
    return (
      <AuthLayout
        mode="login"
        mascotMode="register"
        narrow={false}
        heading="Chào mừng đến CrabShare"
        mascotSpeech={activeSpeech}
      >
        <div className="auth-google-account">
          <div className="auth-google-account__info">
            <strong>{pendingGoogle.fullName || pendingGoogle.email}</strong>
            {pendingGoogle.email && <span>{pendingGoogle.email}</span>}
          </div>
          <button
            type="button"
            className="auth-role-chip__change"
            disabled={completeGoogle.isPending}
            onClick={() => {
              setPendingGoogle(null)
              setCompletingRole(null)
              setMessage('')
            }}
          >
            Đổi tài khoản
          </button>
        </div>

        <RoleWelcomePicker
          subtitle="Email Google này chưa có tài khoản. Bạn tham gia CrabShare với vai trò nào?"
          pendingRole={completingRole}
          disabled={completeGoogle.isPending}
          hoveredRole={hoveredRole}
          onHoverRole={setHoveredRole}
          onSelectRole={(chosenRole) => {
            setMessage('')
            setCompletingRole(chosenRole)
            completeGoogle.mutate(
              { pendingToken: pendingGoogle.pendingToken, role: chosenRole },
              {
                onSuccess: (res) => finishNewGoogleAccount(chosenRole, res.user),
                onError: (e) => {
                  setCompletingRole(null)
                  setMessage(errorMessage(e))
                  if (isAxiosError<ApiProblem>(e) && e.response?.data?.code === 'auth.invalid_pending_google_token') {
                    setPendingGoogle(null)
                  }
                },
              },
            )
          }}
        />

        {message && <div role="alert"><OpNote tone="danger">{message}</OpNote></div>}

        <p className="auth-legal">
          Bằng việc chọn vai trò để tạo tài khoản, bạn đồng ý với{' '}
          <button type="button" className="auth-consent__link" onClick={() => setTermsOpen(true)}>
            Điều khoản sử dụng
          </button>.
        </p>
        <TermsDialog open={termsOpen} onClose={() => setTermsOpen(false)} />
      </AuthLayout>
    )
  }

  return (
    <AuthLayout mode="login" narrow>
      {resetSucceeded && !message && (
        <div role="status" className="auth-status-banner">
          <OpNote tone="ok">Đã đặt lại mật khẩu thành công. Vui lòng đăng nhập bằng mật khẩu mới.</OpNote>
        </div>
      )}

      <GoogleSignInButton
        mode="login"
        placement="top"
        disabled={busy}
        onCredential={(idToken) => {
          setMessage('')
          setErrors({})
          googleLogin.mutate(
            { idToken },
            {
              onSuccess: (res) => {
                if (res.requiresRoleSelection && res.pendingToken) {
                  setPendingGoogle({
                    pendingToken: res.pendingToken,
                    email: res.email ?? '',
                    fullName: res.fullName ?? '',
                  })
                  return
                }
                if (res.user) finishExistingSignIn(res.user)
              },
              onError: (e) => setMessage(errorMessage(e)),
            },
          )
        }}
      />

      <form className="op-form" onSubmit={onSubmit} onChange={() => setMessage('')} noValidate>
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
          <Link className="auth-forgot-link" to={email.trim() ? `/forgot-password?email=${encodeURIComponent(email.trim())}` : '/forgot-password'}>
            Quên mật khẩu?
          </Link>
        </div>
        {message && <div role="alert"><OpNote tone="danger">{message}</OpNote></div>}
        <OpBtn className="auth-submit" type="submit" full disabled={busy} aria-busy={login.isPending}>
          {login.isPending ? 'Đang đăng nhập…' : 'Đăng nhập'}
          {login.isPending ? <LoaderCircle className="auth-spinner" size={18} aria-hidden="true" /> : <ArrowRight size={18} aria-hidden="true" />}
        </OpBtn>
      </form>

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
