import { useEffect, useState, type FormEvent } from 'react'
import { ArrowLeft, ArrowRight, LoaderCircle } from '../../shared/ui/icons'
import { Link, useSearchParams } from 'react-router'
import { errorMessage } from '../../shared/api/http'
import { ErrorNote, FormErrors, Field, Input, OpBtn, OpNote } from '../../shared/ui/console'
import AuthLayout from './AuthLayout'
import { useForgotPassword } from './authApi'

/** Quên mật khẩu: gửi liên kết đặt lại mật khẩu dùng 1 lần (hiệu lực 30 phút) qua email. */
export default function ForgotPasswordPage() {
  const [params] = useSearchParams()
  const forgot = useForgotPassword()
  const [email, setEmail] = useState(() => params.get('email') ?? '')
  const [emailError, setEmailError] = useState<string | undefined>()
  const [error, setError] = useState('')
  const [sentMessage, setSentMessage] = useState('')
  const [cooldown, setCooldown] = useState(0)

  useEffect(() => {
    if (cooldown <= 0) return
    const timer = window.setInterval(() => setCooldown((c) => (c > 1 ? c - 1 : 0)), 1000)
    return () => window.clearInterval(timer)
  }, [cooldown])

  const onSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (forgot.isPending || cooldown > 0) return
    const input = event.currentTarget.elements.namedItem('email') as HTMLInputElement
    const nextError = !email.trim()
      ? 'Nhập địa chỉ email của bạn.'
      : input.validity.typeMismatch ? 'Email không đúng định dạng.' : undefined
    setEmailError(nextError)
    setError('')
    if (nextError) {
      input.focus()
      return
    }

    forgot.mutate({ email: email.trim() }, {
      onSuccess: (res) => {
        setSentMessage(res.message)
        setCooldown(60)
      },
      onError: (e) => setError(errorMessage(e)),
    })
  }

  return (
    <AuthLayout mode="recover" heading="Quên mật khẩu">
      <p className="auth-sublead">
        Nhập email đã đăng ký. Chúng tôi sẽ gửi liên kết đặt lại mật khẩu có hiệu lực 30 phút.
      </p>
      <form className="op-form" onSubmit={onSubmit} noValidate><FormErrors error={forgot.error}>
        <Field name="email" htmlFor="forgot-email" label="Email" descriptionId="forgot-email-error"
          error={emailError && <span role="alert">{emailError}</span>}>
          <Input id="forgot-email" name="email" type="email" autoComplete="email" value={email} placeholder="Nhập địa chỉ email" required
            aria-invalid={!!emailError} aria-describedby={emailError ? 'forgot-email-error' : undefined}
            onChange={(e) => { setEmail(e.target.value); setEmailError(undefined); setError('') }} />
        </Field>
        {sentMessage && <div role="status"><OpNote tone="ok">{sentMessage}</OpNote></div>}
        {error && <ErrorNote error={forgot.error} />}
        <OpBtn className="auth-submit" type="submit" full disabled={forgot.isPending || cooldown > 0} aria-busy={forgot.isPending}>
          {forgot.isPending
            ? 'Đang gửi liên kết…'
            : cooldown > 0
              ? `Gửi lại sau ${cooldown}s`
              : sentMessage ? 'Gửi lại liên kết' : 'Gửi liên kết khôi phục'}
          {forgot.isPending
            ? <LoaderCircle className="auth-spinner" size={18} aria-hidden="true" />
            : <ArrowRight size={18} aria-hidden="true" />}
        </OpBtn>
      </FormErrors></form>
      <Link className="auth-back-link" to="/login">
        <ArrowLeft size={15} aria-hidden="true" /> Quay lại đăng nhập
      </Link>
    </AuthLayout>
  )
}
