import { ArrowRight, ClipboardList, ContactRound, HandCoins, Sprout, Store } from '../../shared/ui/icons'
import type { SignupRole } from './authApi'

export interface RoleOptionMeta {
  value: SignupRole
  slug: string
  label: string
  tagline: string
  formHeading: string
  /** Điều kiện của vai trò: luôn hiện sẵn trên thẻ, không phụ thuộc rê chuột. */
  requirement: string
  stepsTitle: string
  steps: readonly string[]
  Icon: typeof Store
  RequirementIcon: typeof Store
}

export const ROLE_OPTIONS: RoleOptionMeta[] = [
  {
    value: 'Customer',
    slug: 'customer',
    label: 'Khách hàng mua sỉ',
    tagline: 'Hộ kinh doanh hoặc doanh nghiệp đặt mua cua theo lô',
    formHeading: 'Đăng ký mua sỉ B2B',
    requirement: 'Cần mã số thuế và giấy đăng ký kinh doanh',
    stepsTitle: 'Các bước dành cho Khách hàng mua sỉ',
    steps: ['Tạo tài khoản', 'Gửi giấy đăng ký kinh doanh và điểm giao hàng', 'Đặt mua cua sau khi hồ sơ được duyệt'],
    Icon: Store,
    RequirementIcon: ClipboardList,
  },
  {
    value: 'Investor',
    slug: 'investor',
    label: 'Nhà đầu tư cá nhân',
    tagline: 'Cá nhân góp vốn nuôi cua theo lô, theo dõi quyết toán',
    formHeading: 'Đăng ký Nhà đầu tư',
    requirement: 'Xác minh bằng CCCD',
    stepsTitle: 'Các bước dành cho Nhà đầu tư',
    steps: ['Tạo tài khoản', 'Xác minh CCCD và thêm tài khoản nhận tiền', 'Chọn lô để góp vốn'],
    Icon: HandCoins,
    RequirementIcon: ContactRound,
  },
  {
    value: 'Operator',
    slug: 'operator',
    label: 'Chủ trại nuôi',
    tagline: 'Hộ kinh doanh hoặc doanh nghiệp mở lô, vận hành trại',
    formHeading: 'Đăng ký Chủ trại nuôi',
    requirement: 'Cần giấy đăng ký kinh doanh và ảnh trại',
    stepsTitle: 'Các bước dành cho Chủ trại nuôi',
    steps: ['Tạo tài khoản', 'Gửi giấy đăng ký kinh doanh và ảnh trại', 'Mở lô sau khi hồ sơ được duyệt'],
    Icon: Sprout,
    RequirementIcon: ClipboardList,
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

export default function RoleWelcomePicker({ onSelectRole }: { onSelectRole: (role: SignupRole) => void }) {
  return (
    <>
      <div className="auth-roles" role="group" aria-label="Chọn vai trò tham gia CrabShare">
        {ROLE_OPTIONS.map(({ value, label, tagline, requirement, Icon, RequirementIcon }) => (
          <button key={value} type="button" className="auth-role" onClick={() => onSelectRole(value)}>
            <span className="auth-role__icon" aria-hidden="true"><Icon size={30} weight="duotone" /></span>
            <span className="auth-role__body">
              <b>{label}</b>
              <span>{tagline}</span>
              <small><RequirementIcon size={16} aria-hidden="true" /> <span>{requirement}</span></small>
            </span>
            <ArrowRight className="auth-role__arrow" size={20} aria-hidden="true" />
          </button>
        ))}
      </div>
      <p className="auth-roles-note">Tài khoản Nhà đầu tư và Chủ trại dùng riêng, không dùng chung.</p>
    </>
  )
}
