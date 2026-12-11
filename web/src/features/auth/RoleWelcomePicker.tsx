import { ArrowRight, HandCoins, LoaderCircle, Sprout, Store } from '../../shared/ui/icons'
import type { SignupRole } from './authApi'

export interface RoleOptionMeta {
  value: SignupRole
  slug: string
  label: string
  tagline: string
  formHeading: string
  speech: string
  tone: 'buyer' | 'investor' | 'operator'
  Icon: typeof Store
}

export const ROLE_OPTIONS: RoleOptionMeta[] = [
  {
    value: 'Customer',
    slug: 'customer',
    label: 'Khách hàng mua sỉ',
    tagline: 'Quán ăn, nhà hàng, vựa hải sản đặt mua cua theo lô',
    formHeading: 'Đăng ký mua sỉ B2B',
    speech: 'Dành cho quán ăn, nhà hàng, vựa hải sản hoặc công ty — đăng ký xong đặt mua ngay, không cần chụp CCCD hay giấy phép kinh doanh.',
    tone: 'buyer',
    Icon: Store,
  },
  {
    value: 'Investor',
    slug: 'investor',
    label: 'Nhà đầu tư cá nhân',
    tagline: 'Cá nhân góp vốn nuôi cua theo lô, theo dõi quyết toán',
    formHeading: 'Đăng ký Nhà đầu tư',
    speech: 'Dành cho cá nhân góp vốn theo lô, xác minh nhanh bằng CCCD. Tài khoản này dùng riêng, không dùng chung với tài khoản Chủ trại.',
    tone: 'investor',
    Icon: HandCoins,
  },
  {
    value: 'Operator',
    slug: 'operator',
    label: 'Chủ trại nuôi',
    tagline: 'Hộ kinh doanh hoặc doanh nghiệp mở lô, vận hành trại',
    formHeading: 'Đăng ký Chủ trại nuôi',
    speech: 'Dành cho hộ kinh doanh hoặc doanh nghiệp nuôi cua — tạo xong điền thông tin trại ngay. Tài khoản này dùng riêng, không dùng để góp vốn.',
    tone: 'operator',
    Icon: Sprout,
  },
]

export function parseRoleParam(raw: string | null): SignupRole | null {
  if (!raw) return null
  const normalized = raw.trim().toLowerCase()
  if (normalized === 'customer' || normalized === 'buyer') return 'Customer'
  if (normalized === 'investor') return 'Investor'
  if (normalized === 'operator' || normalized === 'farmer') return 'Operator'
  return null
}

export function roleMetaFor(role: SignupRole): RoleOptionMeta {
  return ROLE_OPTIONS.find((o) => o.value === role) ?? ROLE_OPTIONS[0]
}

export default function RoleWelcomePicker({
  subtitle,
  pendingRole,
  disabled,
  hoveredRole,
  onHoverRole,
  onSelectRole,
}: {
  subtitle: string
  pendingRole?: SignupRole | null
  disabled?: boolean
  hoveredRole: SignupRole | null
  onHoverRole: (role: SignupRole | null) => void
  onSelectRole: (role: SignupRole) => void
}) {
  const activeHint = roleMetaFor(hoveredRole ?? 'Customer').speech

  return (
    <div className="auth-welcome">
      <p className="auth-sublead">{subtitle}</p>
      <div className="auth-welcome-grid" role="group" aria-label="Chọn vai trò tham gia CrabShare">
        {ROLE_OPTIONS.map((option) => {
          const { Icon } = option
          const loading = pendingRole === option.value
          return (
            <button
              key={option.value}
              type="button"
              className="auth-welcome-card"
              data-tone={option.tone}
              disabled={disabled}
              aria-busy={loading || undefined}
              onMouseEnter={() => onHoverRole(option.value)}
              onMouseLeave={() => onHoverRole(null)}
              onFocus={() => onHoverRole(option.value)}
              onBlur={() => onHoverRole(null)}
              onClick={() => onSelectRole(option.value)}
            >
              <span className="auth-welcome-card__tile" aria-hidden="true">
                <Icon size={28} weight="duotone" />
              </span>
              <span className="auth-welcome-card__body">
                <span className="auth-welcome-card__title">
                  <b>{option.label}</b>
                  {loading
                    ? <LoaderCircle className="auth-spinner" size={16} aria-hidden="true" />
                    : <ArrowRight size={16} aria-hidden="true" />}
                </span>
                <small>{option.tagline}</small>
              </span>
            </button>
          )
        })}
      </div>
      <p className="auth-role-hint" aria-live="polite">{activeHint}</p>
    </div>
  )
}
