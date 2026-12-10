import { useState, type FormEvent } from 'react'
import { isAxiosError } from 'axios'
import { ArrowRight } from '../../shared/ui/icons'
import { useNavigate } from 'react-router'
import { errorMessage, type ApiProblem } from '../../shared/api/http'
import { homePathFor, PROFILE_SETUP_PATH } from '../../shared/auth/authStore'
import { Checkbox, Field, Input, OpBtn, OpNote, RadioCards } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import GoogleSignInButton from './GoogleSignInButton'
import PasswordInput from './PasswordInput'
import TermsDialog from './TermsDialog'
import { useGoogleLogin, useRegister } from './authApi'

type RoleChoice = 'Customer' | 'Investor' | 'Operator'
const PHONE_TAKEN = 'Số điện thoại này đã được dùng cho một tài khoản khác.'

const ROLE_OPTIONS: { value: RoleChoice; label: string; speech: string }[] = [
  {
    value: 'Customer',
    label: 'Khách hàng mua sỉ',
    speech: 'Dành cho quán ăn, nhà hàng, vựa hải sản hoặc công ty — đăng ký xong đặt mua ngay, không cần chụp CCCD hay giấy phép kinh doanh.',
  },
  {
    value: 'Investor',
    label: 'Nhà đầu tư cá nhân',
    speech: 'Dành cho cá nhân góp vốn theo lô, xác minh nhanh bằng CCCD. Tài khoản này dùng riêng, không dùng chung với tài khoản Chủ trại.',
  },
  {
    value: 'Operator',
    label: 'Chủ trại nuôi',
    speech: 'Dành cho hộ kinh doanh hoặc doanh nghiệp nuôi cua — tạo xong điền thông tin trại ngay. Tài khoản này dùng riêng, không dùng để góp vốn.',
  },
]

function isPhoneConflict(error: unknown) {
  if (!isAxiosError<ApiProblem>(error) || error.response?.status !== 409) return false
  const problem = error.response.data
  return problem?.code === 'auth.phone_taken' || problem?.detail === PHONE_TAKEN || !!problem?.detail?.includes("'ux_app_user_phone'")
}

/**
 * UC01 — Đăng ký tài khoản khách hàng hoặc nhà đầu tư (POST /api/auth/register). Đăng ký xong tự đăng nhập.
 * Người nuôi đăng ký tài khoản trước rồi nộp hồ sơ hộ nuôi ở cổng người nuôi.
 * Thông tin pháp lý được khai ở bước xác minh sau khi tạo tài khoản.
 */
export default function RegisterPage() {
  const navigate = useNavigate()
  const register = useRegister()
  const googleLogin = useGoogleLogin()
  const busy = register.isPending || googleLogin.isPending
  const [role, setRole] = useState<RoleChoice>('Customer')
  const [hoveredRole, setHoveredRole] = useState<RoleChoice | null>(null)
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
    const apiRole = role === 'Investor' ? 'Investor' : 'Customer'
    register.mutate(
      {
        email: email.trim(),
        password,
        fullName: fullName.trim(),
        phone: submittedPhone,
        role: apiRole,
        partyType: 'Individual',
      },
      {
        onSuccess: () => navigate(role === 'Operator' ? '/dang-ky-ho-nuoi' : '/hoan-thien-ho-so', { replace: true }),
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

  const selectedOption = ROLE_OPTIONS.find((o) => o.value === role) ?? ROLE_OPTIONS[0]
  const activeOption = ROLE_OPTIONS.find((o) => o.value === (hoveredRole ?? role)) ?? selectedOption

  return (
    <AuthLayout mode="register" mascotSpeech={activeOption.speech}>
      <form className="op-form" onSubmit={submit} onChange={() => setMessage('')} noValidate>
        <fieldset className="auth-roles">
          <legend className="op-label">Loại tài khoản</legend>
          <RadioCards<RoleChoice>
            value={role}
            onChange={setRole}
            onOptionHover={setHoveredRole}
            options={ROLE_OPTIONS.map(({ value, label }) => ({ value, label }))}
          />
          <p className="auth-role-hint" aria-live="polite">{selectedOption.speech}</p>
        </fieldset>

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
          {!termsRead && <p className="auth-consent__hint">Bấm vào điều khoản sử dụng để mở xem trước khi đánh dấu đồng ý.</p>}
          {termsError && <p id="register-terms-description" className="op-field__error">{termsError}</p>}
        </div>

        {message && <div role="alert"><OpNote tone="danger">{message}</OpNote></div>}
        <OpBtn className="auth-submit" type="submit" full disabled={busy}>
          {register.isPending ? 'Đang tạo tài khoản…' : 'Tạo tài khoản'}
          <ArrowRight size={18} aria-hidden="true" />
        </OpBtn>
      </form>
      <TermsDialog open={termsOpen} onClose={() => setTermsOpen(false)} onRead={() => { setTermsRead(true); setTerms(true); setTermsOpen(false) }} />

      <GoogleSignInButton
        mode="register"
        disabled={busy}
        onCredential={(idToken) => {
          setMessage('')
          const apiRole = role === 'Investor' ? 'Investor' : 'Customer'
          googleLogin.mutate(
            { idToken, role: apiRole },
            {
              onSuccess: (res) => navigate(
                role === 'Operator'
                  ? '/dang-ky-ho-nuoi'
                  : res.user.customerProfileRequired || role === 'Investor' ? PROFILE_SETUP_PATH : homePathFor(res.user),
                { replace: true },
              ),
              onError: (e) => setMessage(errorMessage(e)),
            },
          )
        }}
      />
    </AuthLayout>
  )
}

