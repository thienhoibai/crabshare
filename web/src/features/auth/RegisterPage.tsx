import { useState, type FormEvent } from 'react'
import { isAxiosError } from 'axios'
import { ArrowRight } from '../../shared/ui/icons'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { errorMessage, type ApiProblem } from '../../shared/api/http'
import { OPERATOR_REGISTRATION_PATH, PROFILE_SETUP_PATH, resolveNextPathFor, type Me } from '../../shared/auth/authStore'
import { Checkbox, Field, Input, OpBtn, OpNote } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import GoogleSignInButton from './GoogleSignInButton'
import PasswordInput from './PasswordInput'
import RoleWelcomePicker, { parseRoleParam, roleMetaFor } from './RoleWelcomePicker'
import TermsDialog from './TermsDialog'
import { useGoogleLogin, useRegister, type SignupRole } from './authApi'

const PHONE_TAKEN = 'Số điện thoại này đã được dùng cho một tài khoản khác.'

function isPhoneConflict(error: unknown) {
  if (!isAxiosError<ApiProblem>(error) || error.response?.status !== 409) return false
  const problem = error.response.data
  return problem?.code === 'auth.phone_taken' || problem?.detail === PHONE_TAKEN || !!problem?.detail?.includes("'ux_app_user_phone'")
}

/**
 * UC01 — Đăng ký tài khoản 2 bước:
 * Bước 1 (Welcome): Chọn 1 trong 3 vai trò (Khách hàng mua sỉ / Nhà đầu tư cá nhân / Chủ trại nuôi).
 * Bước 2: Đăng ký nhanh bằng Google (pill xanh đầu form) hoặc Email/SĐT/Mật khẩu theo đúng vai trò đã chọn.
 */
export default function RegisterPage() {
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const register = useRegister()
  const googleLogin = useGoogleLogin()
  const busy = register.isPending || googleLogin.isPending

  const role = parseRoleParam(params.get('role'))
  const next = params.get('next')
  const [hoveredRole, setHoveredRole] = useState<SignupRole | null>(null)
  const [fullName, setFullName] = useState('')
  const [email, setEmail] = useState('')
  const [phone, setPhone] = useState('')
  const [rejectedPhone, setRejectedPhone] = useState<string | null>(null)
  const [password, setPassword] = useState('')
  const [terms, setTerms] = useState(false)
  const [termsRead, setTermsRead] = useState(false)
  const [termsOpen, setTermsOpen] = useState(false)
  const [message, setMessage] = useState('')
  const [attempted, setAttempted] = useState(false)

  const finishNewAccount = (chosenRole: SignupRole, user: Me) => {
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

  const pickRole = (picked: SignupRole) => {
    setMessage('')
    setAttempted(false)
    const nextParams = new URLSearchParams(params)
    nextParams.set('role', roleMetaFor(picked).slug)
    setParams(nextParams)
  }

  const clearRole = () => {
    setMessage('')
    setAttempted(false)
    const nextParams = new URLSearchParams(params)
    nextParams.delete('role')
    setParams(nextParams)
  }

  if (!role) {
    const activeSpeech = roleMetaFor(hoveredRole ?? 'Customer').speech
    const loginHref = next ? `/dang-nhap?next=${encodeURIComponent(next)}` : '/dang-nhap'
    return (
      <AuthLayout mode="register" narrow={false} heading="Đăng ký" mascotSpeech={activeSpeech}>
        <RoleWelcomePicker
          subtitle="Bạn muốn tham gia CrabShare với vai trò nào?"
          hoveredRole={hoveredRole}
          onHoverRole={setHoveredRole}
          onSelectRole={pickRole}
        />
        <p className="auth-switch-note">
          Đã có tài khoản? <Link to={loginHref}>Đăng nhập</Link>
        </p>
      </AuthLayout>
    )
  }

  const selectedOption = roleMetaFor(role)
  const trimmedPhone = phone.trim()
  const normalizedPhone = trimmedPhone.replace(/[ ().-]/g, '')
  const phoneValid = /^(?:0|\+84)[1-9][0-9]{8,9}$/.test(normalizedPhone)

  const errors = {
    fullName: fullName.trim() ? '' : 'Nhập họ và tên của bạn.',
    phone: !trimmedPhone ? 'Nhập số điện thoại liên hệ.' : phoneValid ? '' : 'Nhập số điện thoại Việt Nam hợp lệ (VD: 0901234567 hoặc +84901234567).',
    email: /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/.test(email.trim()) ? '' : 'Nhập địa chỉ email hợp lệ.',
    password: password.length >= 8 ? '' : 'Mật khẩu cần ít nhất 8 ký tự.',
    terms: terms ? '' : 'Bạn cần đồng ý điều khoản sử dụng.',
  }

  const fieldDetails = (name: keyof typeof errors, hint?: string) => {
    const id = `register-${name}`
    const error = attempted ? errors[name] : ''
    const descriptionId = error || hint ? `${id}-description` : undefined
    return {
      field: { htmlFor: id, descriptionId, error, hint },
      input: { id, name, 'aria-invalid': error ? true : undefined, 'aria-describedby': descriptionId },
    }
  }
  const nameInput = fieldDetails('fullName')
  const emailInput = fieldDetails('email')
  const passwordInput = fieldDetails('password', 'Từ 8 ký tự')
  const termsError = attempted ? errors.terms : ''
  const phoneError = trimmedPhone === rejectedPhone ? PHONE_TAKEN : (attempted ? errors.phone : '')

  const submit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    setMessage('')
    const firstError = Object.entries(errors).find(([, error]) => error)
    if (firstError) {
      setAttempted(true)
      const field = event.currentTarget.elements.namedItem(firstError[0])
      if (field instanceof HTMLElement) requestAnimationFrame(() => field.focus())
      return
    }

    const submittedPhone = phone.trim()
    const phoneField = event.currentTarget.elements.namedItem('phone')
    register.mutate(
      {
        email: email.trim(),
        password,
        fullName: fullName.trim(),
        phone: submittedPhone,
        role,
        partyType: 'Individual',
      },
      {
        onSuccess: (res) => finishNewAccount(role, res.user),
        onError: (e) => {
          if (!isPhoneConflict(e)) return setMessage(errorMessage(e))
          setRejectedPhone(submittedPhone)
          if (phoneField instanceof HTMLInputElement && phoneField.value.trim() === submittedPhone) {
            requestAnimationFrame(() => phoneField.focus())
          }
        },
      },
    )
  }

  return (
    <AuthLayout mode="register" narrow heading={selectedOption.formHeading} mascotSpeech={selectedOption.speech}>
      <div className="auth-role-chip">
        <span className="auth-role-chip__badge" data-tone={selectedOption.tone}>
          <selectedOption.Icon size={16} weight="duotone" aria-hidden="true" />
          <b>{selectedOption.label}</b>
        </span>
        <button type="button" className="auth-role-chip__change" disabled={busy} onClick={clearRole}>
          Đổi vai trò
        </button>
      </div>
      <p className="auth-role-hint" aria-live="polite">{selectedOption.speech}</p>

      <GoogleSignInButton
        mode="register"
        placement="top"
        disabled={busy}
        onCredential={(idToken) => {
          setMessage('')
          googleLogin.mutate(
            { idToken, role },
            {
              onSuccess: (res) => {
                if (res.user) finishNewAccount(role, res.user)
              },
              onError: (e) => setMessage(errorMessage(e)),
            },
          )
        }}
      />

      <form className="op-form" onSubmit={submit} onChange={() => setMessage('')} noValidate>
        <div className="op-form__row">
          <Field {...nameInput.field} label="Họ và tên" required>
            <Input {...nameInput.input} autoComplete="name" required value={fullName} onChange={(e) => setFullName(e.target.value)} />
          </Field>
          <Field label="Số điện thoại" required htmlFor="register-phone" error={phoneError} descriptionId="register-phone-error">
            <Input id="register-phone" name="phone" type="tel" autoComplete="tel" required maxLength={15} value={phone}
              aria-invalid={phoneError ? true : undefined} aria-describedby={phoneError ? 'register-phone-error' : undefined}
              onChange={(e) => { setPhone(e.target.value); setRejectedPhone(null) }} />
          </Field>
        </div>

        <div className="op-form__row">
          <Field {...emailInput.field} label="Email" required>
            <Input {...emailInput.input} type="email" autoComplete="email" required value={email} onChange={(e) => setEmail(e.target.value)} />
          </Field>
          <Field {...passwordInput.field} label="Mật khẩu" required>
            <PasswordInput {...passwordInput.input} autoComplete="new-password" required minLength={8} value={password}
              onChange={(e) => setPassword(e.target.value)} />
          </Field>
        </div>

        <div className="auth-consent">
          <Checkbox name="terms" checked={terms} onChange={setTerms} required disabled={!termsRead}
            aria-invalid={termsError ? true : undefined} aria-describedby={termsError ? 'register-terms-description' : undefined}>
            Tôi đồng ý <button type="button" className="auth-consent__link" onClick={(e) => { e.preventDefault(); setTermsOpen(true) }}>điều khoản sử dụng</button>
          </Checkbox>
          {!termsRead && <p className="auth-consent__hint">Bấm vào điều khoản sử dụng để mở xem trước khi đánh dấu đồng ý (đăng ký nhanh bằng Google cũng áp dụng điều khoản này).</p>}
          {termsError && <p id="register-terms-description" className="op-field__error">{termsError}</p>}
        </div>

        {message && <div role="alert"><OpNote tone="danger">{message}</OpNote></div>}
        <OpBtn className="auth-submit" type="submit" full disabled={busy}>
          {register.isPending ? 'Đang tạo tài khoản…' : 'Tạo tài khoản'}
          <ArrowRight size={18} aria-hidden="true" />
        </OpBtn>
      </form>
      <TermsDialog open={termsOpen} onClose={() => setTermsOpen(false)} onRead={() => { setTermsRead(true); setTerms(true); setTermsOpen(false) }} />
    </AuthLayout>
  )
}
