/* Thành phần dùng chung cho trang hồ sơ của 6 vai trò:
   - ProfileHero: thẻ định danh đầu trang (avatar chữ viết tắt, tên, vai trò, mã đối tác, hành động).
   - AccountInfoPanel & SecuritySessionsPanel: hai khối tài khoản & bảo mật tách riêng cho Layout Mode A (4 trụ cột).
   - AccountSecuritySection: gộp hai khối trên cho tab Tài khoản & bảo mật của Nhà đầu tư (hỗ trợ fetchProfile lười).
   - AccountEditModal & ChangePasswordModal: hộp thoại gọn không gọi GET /api/auth/profile khi mở trang;
     ChangePasswordModal chỉ gọi lúc mở hộp để biết tài khoản đã có mật khẩu chưa.
   - PortalRoleSwitcher: danh sách cổng theo vai trò đang có và lối đăng ký làm người nuôi. */
import { useState, type FormEvent, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { ArrowLeftRight, KeyRound, Lock, ShieldCheck, Sprout, UserRound } from '../../shared/ui/icons'
import type {
  AccountProfileResponse, AuthResponse, ChangePasswordRequest, UpdateAccountProfileRequest,
} from '../../shared/api/api.gen'
import { useAuthStore, type Me, type Role } from '../../shared/auth/authStore'
import {
  AREAS, Field, Input, OpBadge, OpBtn, OpConfirm, OpKv, OpLoading, OpNote, OpPanel, StatusBadge,
  areasFor, errorMessage, formatDateTime, useGet, useSend, type Tone,
} from '../../shared/ui/console'
import PasswordInput from '../auth/PasswordInput'
import './profile.css'

export const ROLE_META: Record<Role, { label: string; tone: Tone; description: string }> = {
  Customer: { label: 'Khách hàng B2B', tone: 'info', description: 'Mua cua đã thu hoạch, nhận hàng và nghiệm thu.' },
  Investor: { label: 'Nhà đầu tư', tone: 'gold', description: 'Góp vốn lô P, ký hợp đồng điện tử và nhận chi trả quyết toán.' },
  OperatorMember: { label: 'Người nuôi', tone: 'ok', description: 'Vận hành trại RAS, quản lý lô nuôi, trạm đo và giao hàng.' },
  QcInspector: { label: 'Nhân viên kiểm phẩm', tone: 'info', description: 'Kiểm đầu vào, duyệt phân hạng độc lập và thăm trại giữa vụ.' },
  EvidenceReviewer: { label: 'Thẩm định bằng chứng', tone: 'warn', description: 'Đánh giá bằng chứng bị gắn cờ trên các Lô không xung đột lợi ích.' },
  PlatformAdmin: { label: 'Quản trị nền tảng', tone: 'gold', description: 'Phê duyệt hộ nuôi, Lô, tham số nền tảng và kiểm toán hệ thống.' },
}

export function initialsOf(name: string) {
  return name.split(/\s+/).filter(Boolean).slice(-2).map((w) => w[0]).join('').toUpperCase() || 'CS'
}

export function maskAccountNo(accountNo: string) {
  const digits = accountNo.trim()
  if (digits.length <= 4) return digits
  return `${'•'.repeat(Math.min(6, digits.length - 4))}${digits.slice(-4)}`
}

function applyAuthUpdate(res: AuthResponse) {
  useAuthStore.getState().setSession(res.accessToken, res.expiresAt, res.user as Me)
}

export function ProfileHero({
  name,
  subtitle,
  badges,
  meta,
  action,
}: {
  name: string
  subtitle?: ReactNode
  badges?: ReactNode
  meta?: { label: string; value: ReactNode }[]
  action?: ReactNode
}) {
  const visibleMeta = (meta ?? []).filter((m) => m.value !== null && m.value !== undefined && m.value !== '')
  return (
    <section className="pf-hero" aria-label="Thông tin định danh">
      <div className="pf-hero__id">
        <span className="pf-hero__avatar" aria-hidden="true">
          {initialsOf(name)}
          <i className="pf-hero__dot" />
        </span>
        <div className="pf-hero__body">
          <h2 className="pf-hero__name">{name}</h2>
          {subtitle && <p className="pf-hero__sub">{subtitle}</p>}
          {badges && <div className="pf-hero__badges">{badges}</div>}
          {visibleMeta.length > 0 && (
            <div className="pf-hero__meta">
              {visibleMeta.map((item) => (
                <span key={item.label}>{item.label}: <b>{item.value}</b></span>
              ))}
            </div>
          )}
        </div>
      </div>
      {action && <div className="pf-hero__actions">{action}</div>}
    </section>
  )
}

export function AccountEditModal({
  initialName,
  initialPhone,
  onClose,
}: {
  initialName: string
  initialPhone: string | null
  onClose: () => void
}) {
  const queryClient = useQueryClient()
  const [fullName, setFullName] = useState(initialName)
  const [phone, setPhone] = useState(initialPhone ?? '')
  const save = useSend<AuthResponse, UpdateAccountProfileRequest>('put', '/api/auth/profile', {
    success: 'Đã cập nhật thông tin tài khoản.',
    quietError: true,
    onSuccess: (res) => {
      applyAuthUpdate(res)
      void queryClient.invalidateQueries({ queryKey: ['/api/auth/profile'] })
      void queryClient.invalidateQueries({ queryKey: ['/api/me/party'] })
      onClose()
    },
  })

  const invalid = !fullName.trim() || (Boolean(initialPhone) && !phone.trim())

  return (
    <OpConfirm
      title="Cập nhật thông tin tài khoản"
      sub="Email đăng nhập là định danh cố định của tài khoản."
      confirmLabel="Lưu thay đổi"
      pending={save.isPending}
      error={save.error}
      disabled={invalid}
      onClose={onClose}
      onConfirm={() => save.mutate({ fullName: fullName.trim(), phone: phone.trim() || null })}
    >
      <Field label="Họ và tên" required>
        <Input value={fullName} maxLength={150} autoComplete="name" onChange={(e) => setFullName(e.target.value)} />
      </Field>
      <Field label="Số điện thoại liên hệ" required={Boolean(initialPhone)} hint="Dùng để liên hệ vận hành và đối soát tài khoản.">
        <Input type="tel" inputMode="tel" autoComplete="tel" value={phone} maxLength={15} onChange={(e) => setPhone(e.target.value)} />
      </Field>
    </OpConfirm>
  )
}

export function ChangePasswordModal({ onClose }: { onClose: () => void }) {
  const queryClient = useQueryClient()
  const profile = useGet<AccountProfileResponse>('/api/auth/profile')
  const hasPassword = profile.data?.hasPassword ?? true
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')
  const save = useSend<AuthResponse, ChangePasswordRequest>('post', '/api/auth/change-password', {
    success: hasPassword ? 'Đã đổi mật khẩu. Các phiên đăng nhập cũ trên thiết bị khác đã được thu hồi.' : 'Đã thiết lập mật khẩu đăng nhập.',
    quietError: true,
    onSuccess: (res) => {
      applyAuthUpdate(res)
      void queryClient.invalidateQueries({ queryKey: ['/api/auth/profile'] })
      onClose()
    },
  })

  const tooShort = newPassword.length > 0 && newPassword.length < 8
  const mismatch = confirmPassword.length > 0 && newPassword !== confirmPassword
  const invalid = (hasPassword && !currentPassword) || newPassword.length < 8 || newPassword !== confirmPassword

  return (
    <OpConfirm
      title={hasPassword ? 'Đổi mật khẩu đăng nhập' : 'Thiết lập mật khẩu đăng nhập'}
      sub="Cập nhật xong, các thiết bị khác sẽ bị đăng xuất."
      confirmLabel={hasPassword ? 'Cập nhật mật khẩu' : 'Lưu mật khẩu'}
      pending={save.isPending}
      error={save.error}
      disabled={profile.isPending || invalid}
      onClose={onClose}
      onConfirm={() => save.mutate({
        currentPassword: hasPassword ? currentPassword : null,
        newPassword,
      })}
    >
      {profile.isPending ? <OpLoading /> : (
        <>
          {hasPassword && (
            <Field label="Mật khẩu hiện tại" required>
              <PasswordInput
                id="modal-current-password"
                value={currentPassword}
                autoComplete="current-password"
                placeholder="Nhập mật khẩu hiện tại"
                onChange={(e) => setCurrentPassword(e.target.value)}
              />
            </Field>
          )}
          <Field label="Mật khẩu mới" required error={tooShort ? 'Mật khẩu mới cần ít nhất 8 ký tự.' : undefined} hint="Tối thiểu 8 ký tự.">
            <PasswordInput
              id="modal-new-password"
              value={newPassword}
              autoComplete="new-password"
              placeholder="Nhập mật khẩu mới"
              onChange={(e) => setNewPassword(e.target.value)}
            />
          </Field>
          <Field label="Nhập lại mật khẩu mới" required error={mismatch ? 'Mật khẩu xác nhận chưa khớp.' : undefined}>
            <PasswordInput
              id="modal-confirm-password"
              value={confirmPassword}
              autoComplete="new-password"
              placeholder="Nhập lại mật khẩu mới"
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
          </Field>
        </>
      )}
    </OpConfirm>
  )
}

export function AccountInfoPanel({
  profile,
  fallbackPhone,
  editLabel = 'Chỉnh sửa',
  note,
}: {
  profile?: AccountProfileResponse
  fallbackPhone?: string | null
  editLabel?: string
  note?: ReactNode
}) {
  const user = useAuthStore((s) => s.user)
  const [editing, setEditing] = useState(false)

  const fullName = profile?.fullName ?? user?.fullName ?? ''
  const email = profile?.email ?? user?.email ?? ''
  const phone = profile?.phone ?? user?.phone ?? fallbackPhone ?? null
  const status = profile?.status ?? user?.status ?? 'Active'

  return (
    <>
      <OpPanel
        title="Thông tin tài khoản đăng nhập"
        action={(
          <OpBtn sm variant="ghost" onClick={() => setEditing(true)}>
            <UserRound size={15} aria-hidden="true" /> {editLabel}
          </OpBtn>
        )}
      >
        <OpKv items={[
          { label: 'Họ và tên', value: fullName },
          { label: 'Email đăng nhập', value: email },
          { label: 'Số điện thoại', value: phone ?? 'Chưa cập nhật' },
          { label: 'Trạng thái', value: <StatusBadge kind="user" value={status} /> },
          ...(profile?.createdAt ? [{ label: 'Ngày tạo tài khoản', value: formatDateTime(profile.createdAt) }] : []),
          ...(profile?.lastLoginAt ? [{ label: 'Đăng nhập gần nhất', value: formatDateTime(profile.lastLoginAt) }] : []),
        ]} />
        {note}
      </OpPanel>

      {editing && (
        <AccountEditModal
          initialName={fullName}
          initialPhone={phone}
          onClose={() => setEditing(false)}
        />
      )}
    </>
  )
}

export function SecuritySessionsPanel({
  profile,
  extraNote,
  children,
}: {
  profile?: AccountProfileResponse
  extraNote?: ReactNode
  children?: ReactNode
}) {
  const queryClient = useQueryClient()
  const [currentPassword, setCurrentPassword] = useState('')
  const [newPassword, setNewPassword] = useState('')
  const [confirmPassword, setConfirmPassword] = useState('')

  const changePwd = useSend<AuthResponse, ChangePasswordRequest>('post', '/api/auth/change-password', {
    success: 'Đã cập nhật mật khẩu bảo mật.',
    quietError: true,
    onSuccess: (res) => {
      applyAuthUpdate(res)
      setCurrentPassword('')
      setNewPassword('')
      setConfirmPassword('')
      void queryClient.invalidateQueries({ queryKey: ['/api/auth/profile'] })
    },
  })

  const hasPassword = profile?.hasPassword ?? true
  const tooShort = newPassword.length > 0 && newPassword.length < 8
  const mismatch = confirmPassword.length > 0 && newPassword !== confirmPassword
  const pwdReady = (!hasPassword || currentPassword.length > 0) && newPassword.length >= 8 && newPassword === confirmPassword

  const submitPassword = (event: FormEvent) => {
    event.preventDefault()
    if (!pwdReady || changePwd.isPending) return
    changePwd.mutate({
      currentPassword: hasPassword ? currentPassword : null,
      newPassword,
    })
  }

  return (
    <OpPanel
      title={hasPassword ? 'Mật khẩu và bảo mật phiên' : 'Thiết lập mật khẩu đăng nhập'}
      lead={hasPassword
        ? 'Đổi mật khẩu sẽ tự động thu hồi mọi phiên đăng nhập cũ trên thiết bị khác và giữ nguyên phiên hiện tại của bạn.'
        : 'Tài khoản này chưa có mật khẩu. Hãy thiết lập mật khẩu để đăng nhập bằng email.'}
    >
      <form className="op-form" onSubmit={submitPassword}>
        {hasPassword && (
          <Field label="Mật khẩu hiện tại" required>
            <PasswordInput
              id="sec-current-password"
              value={currentPassword}
              autoComplete="current-password"
              placeholder="Nhập mật khẩu hiện tại"
              onChange={(e) => setCurrentPassword(e.target.value)}
            />
          </Field>
        )}
        <div className="op-form__row">
          <Field label="Mật khẩu mới" required error={tooShort ? 'Mật khẩu mới cần ít nhất 8 ký tự.' : undefined} hint="Tối thiểu 8 ký tự.">
            <PasswordInput
              id="sec-new-password"
              value={newPassword}
              autoComplete="new-password"
              placeholder="Nhập mật khẩu mới"
              onChange={(e) => setNewPassword(e.target.value)}
            />
          </Field>
          <Field label="Xác nhận mật khẩu mới" required error={mismatch ? 'Mật khẩu xác nhận chưa khớp.' : undefined}>
            <PasswordInput
              id="sec-confirm-password"
              value={confirmPassword}
              autoComplete="new-password"
              placeholder="Nhập lại mật khẩu mới"
              onChange={(e) => setConfirmPassword(e.target.value)}
            />
          </Field>
        </div>
        {changePwd.isError && <OpNote tone="danger">{errorMessage(changePwd.error)}</OpNote>}
        <div className="op-formfoot">
          <OpBtn type="submit" disabled={!pwdReady || changePwd.isPending}>
            {changePwd.isPending ? (
              <><span className="op-spin op-spin--btn" aria-hidden="true" />Đang cập nhật…</>
            ) : (
              <><KeyRound size={16} aria-hidden="true" /> {hasPassword ? 'Đổi mật khẩu' : 'Thiết lập mật khẩu'}</>
            )}
          </OpBtn>
        </div>
      </form>
      <OpNote tone="info">
        <span className="op-inline">
          <Lock size={15} aria-hidden="true" />
          Phiên làm việc trên trình duyệt tự đồng bộ giữa các tab đang mở và tự đăng xuất khi đóng trình duyệt.
        </span>
      </OpNote>
      {extraNote}
      {children}
    </OpPanel>
  )
}

export function AccountSecuritySection({
  profile,
  fetchProfile = false,
}: {
  profile?: AccountProfileResponse
  fetchProfile?: boolean
}) {
  const loaded = useGet<AccountProfileResponse>(fetchProfile && !profile ? '/api/auth/profile' : null)
  const data = profile ?? loaded.data

  if (fetchProfile && !profile && loaded.isPending) return <OpLoading />

  return (
    <div className="op-stack">
      <AccountInfoPanel profile={data} />
      <SecuritySessionsPanel profile={data} />
    </div>
  )
}

export function PortalRoleSwitcher({ currentArea }: { currentArea: keyof typeof AREAS }) {
  const user = useAuthStore((s) => s.user)
  if (!user) return null
  const portals = areasFor(user.roles).filter((a) => a !== currentArea)
  const canApplyOperator =
    !user.roles.includes('OperatorMember')
    && !user.roles.includes('Investor')
    && !user.roles.includes('QcInspector')
    && !user.roles.includes('PlatformAdmin')
    && !user.roles.includes('EvidenceReviewer')

  if (portals.length === 0 && !canApplyOperator) return null

  const reviewerOnly = !user.roles.includes('PlatformAdmin') && user.roles.includes('EvidenceReviewer')

  return (
    <div className="pf-aside-group">
      <p className="pf-aside-title">Cổng và vai trò liên kết</p>
      <div className="op-todo">
        {portals.map((area) => {
          const isReviewerAdmin = area === 'admin' && reviewerOnly
          const href = isReviewerAdmin ? '/admin/evidence' : AREAS[area].home
          const title = isReviewerAdmin ? 'Thẩm định bằng chứng' : AREAS[area].title
          return (
            <a key={area} href={href}>
              <ArrowLeftRight size={17} aria-hidden="true" />
              <span>
                <b>{title}</b>
                <small>Chuyển sang không gian làm việc</small>
              </span>
            </a>
          )
        })}
        {canApplyOperator && (
          <a href="/register-operator">
            <Sprout size={17} aria-hidden="true" />
            <span>
              <b>Đăng ký làm người nuôi</b>
              <small>Mở hồ sơ Hộ kinh doanh / Doanh nghiệp để vận hành Lô trên nền tảng</small>
            </span>
          </a>
        )}
      </div>
    </div>
  )
}

export function RoleBadges({ roles }: { roles: readonly string[] }) {
  return (
    <>
      {roles.map((r) => {
        const meta = ROLE_META[r as Role]
        return <OpBadge key={r} tone={meta?.tone ?? 'mute'}>{meta?.label ?? r}</OpBadge>
      })}
    </>
  )
}

export function IndependenceChecklist({ items }: { items: string[] }) {
  return (
    <ul className="pf-rules">
      {items.map((text) => (
        <li key={text}>
          <ShieldCheck size={16} aria-hidden="true" />
          <span>{text}</span>
        </li>
      ))}
    </ul>
  )
}
