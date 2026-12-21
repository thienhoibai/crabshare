/* Menu của từng cổng. Thêm trang mới: thêm một dòng ở đây và một route trong features/<cổng>/routes.tsx.
   Mục đang chọn được tính từ đường dẫn (href dài nhất khớp với đầu đường dẫn hiện tại). */
import {
  BellRing, Boxes, Camera, ClipboardCheck, ClipboardList, FileSignature, HandCoins, Handshake, Home,
  LayoutGrid, MapPin, Package, Receipt, Ruler, Scale, ScanEye, ScrollText, Settings, ShoppingBag, Sprout, Truck,
  Vote, type LucideIcon,
} from '../icons'
import { homePathFor, profilePathFor, type Role } from '../../auth/authStore'

export type Area = 'operator' | 'qc' | 'admin' | 'investor' | 'customer'

export interface NavItem {
  href: string
  icon: LucideIcon
  label: string
  /** Hiện ở thanh dưới trên di động (tối đa 4 mục mỗi cổng). */
  tab?: boolean
  /** Nhãn ngắn cho thanh dưới trên di động. */
  short?: string
  /** Chỉ hiện với một trong các vai trò này. */
  roles?: Role[]
  /** Các tiền tố đường dẫn khác cùng thuộc mục này (dùng cho trang hub có nhiều tab). */
  matches?: string[]
}

export interface AreaConfig {
  /** Trang gốc của cổng. */
  home: string
  /** Tên cổng hiện trong thẻ đầu menu. */
  title: string
  /** Nhãn vùng điều hướng cho trình đọc màn hình. */
  menuLabel: string
  /** Vai trò được vào cổng. */
  roles: Role[]
  /** Chuông ở thanh trên trỏ tới đâu. */
  bell?: string
  groups: { label: string; items: NavItem[] }[]
}

export const PROFILE_PATHS: Record<Area, string> = {
  customer: '/customer/profile',
  investor: '/investor/profile',
  operator: '/operator/profile',
  qc: '/qc/profile',
  admin: '/admin/profile',
}

export const ROLE_META: Record<Role, { label: string }> = {
  PlatformAdmin: { label: 'Quản trị nền tảng' },
  EvidenceReviewer: { label: 'Thẩm định bằng chứng' },
  QcInspector: { label: 'Nhân viên kiểm phẩm' },
  OperatorMember: { label: 'Người nuôi' },
  Investor: { label: 'Nhà đầu tư' },
  Customer: { label: 'Khách hàng' },
}

export { homePathFor, profilePathFor }

export const AREAS: Record<Area, AreaConfig> = {
  operator: {
    home: '/operator',
    title: 'Người nuôi',
    menuLabel: 'Menu Người nuôi',
    roles: ['OperatorMember'],
    bell: '/operator/alerts',
    groups: [
      {
        label: 'Vận hành hằng ngày',
        items: [
          { href: '/operator', icon: Home, label: 'Tổng quan', tab: true },
          { href: '/operator/batches', icon: LayoutGrid, label: 'Lô của tôi', short: 'Lô', tab: true, matches: ['/operator/batches', '/operator/log'] },
          { href: '/operator/devices', icon: Scale, label: 'Trạm đo GradeAI', short: 'Trạm đo', tab: true },
          { href: '/operator/alerts', icon: BellRing, label: 'Cần xử lý', short: 'Xử lý', tab: true, matches: ['/operator/alerts', '/operator/evidence', '/operator/claims'] },
        ],
      },
      {
        label: 'Giao nhận & Tài chính',
        items: [
          { href: '/operator/deliveries', icon: Truck, label: 'Giao hàng', matches: ['/operator/deliveries', '/operator/preorders'] },
          { href: '/operator/disbursements', icon: HandCoins, label: 'Tài chính', matches: ['/operator/disbursements', '/operator/contract', '/operator/settlement'] },
        ],
      },
      {
        label: 'Cơ sở & Thiết lập',
        items: [
          { href: '/operator/boxes', icon: Boxes, label: 'Hộp nuôi' },
          { href: '/operator/register', icon: Settings, label: 'Hồ sơ & cài đặt', matches: ['/operator/register', '/operator/profile', '/operator/payout-account', '/operator/partners', '/operator/members'] },
        ],
      },
    ],
  },

  qc: {
    home: '/qc',
    title: 'Nhân viên kiểm phẩm',
    menuLabel: 'Menu Nhân viên kiểm phẩm',
    roles: ['QcInspector'],
    groups: [
      {
        label: 'Việc được giao',
        items: [
          { href: '/qc', icon: ClipboardList, label: 'Tất cả việc', short: 'Việc', tab: true },
          { href: '/qc/incoming', icon: ClipboardCheck, label: 'Kiểm đầu vào', short: 'Đầu vào', tab: true },
          { href: '/qc/grading', icon: Ruler, label: 'Cân và phân hạng', short: 'Phân hạng', tab: true },
          { href: '/qc/site-visits', icon: MapPin, label: 'Thăm trại giữa vụ', short: 'Thăm trại', tab: true },
        ],
      },
      {
        label: 'Tra cứu',
        items: [{ href: '/qc/standards', icon: ScrollText, label: 'Chuẩn phân hạng' }],
      },
    ],
  },

  admin: {
    home: '/admin',
    title: 'Quản trị nền tảng',
    menuLabel: 'Menu Quản trị nền tảng',
    roles: ['PlatformAdmin', 'EvidenceReviewer'],
    bell: '/admin/alerts',
    groups: [
      {
        label: 'Điều hành & Xử lý',
        items: [
          { href: '/admin', icon: Home, label: 'Bảng điều khiển', short: 'Tổng quan', tab: true, roles: ['PlatformAdmin'] },
          { href: '/admin/operators', icon: Sprout, label: 'Duyệt hộ nuôi', short: 'Hộ nuôi', roles: ['PlatformAdmin'] },
          { href: '/admin/batches', icon: LayoutGrid, label: 'Duyệt và tạo Lô', short: 'Lô', tab: true, roles: ['PlatformAdmin'], matches: ['/admin/batches', '/admin/funding'] },
          { href: '/admin/alerts', icon: BellRing, label: 'Cảnh báo & Khiếu nại', short: 'Xử lý', tab: true, roles: ['PlatformAdmin'], matches: ['/admin/alerts', '/admin/claims', '/admin/holding-extensions'] },
          { href: '/admin/evidence', icon: ScanEye, label: 'Thẩm định bằng chứng', roles: ['EvidenceReviewer'] },
        ],
      },
      {
        label: 'Đối tác & Chất lượng',
        items: [
          { href: '/admin/parties', icon: Handshake, label: 'Đối tác & Tài khoản', roles: ['PlatformAdmin'], matches: ['/admin/parties', '/admin/users', '/admin/qc'] },
          { href: '/admin/grading', icon: Ruler, label: 'Chất lượng & Thiết bị', roles: ['PlatformAdmin'], matches: ['/admin/grading', '/admin/devices'] },
        ],
      },
      {
        label: 'Tiền & Hệ thống',
        items: [
          { href: '/admin/tranches', icon: HandCoins, label: 'Tiền & Quyết toán', short: 'Tiền', tab: true, roles: ['PlatformAdmin'], matches: ['/admin/tranches', '/admin/finance', '/admin/settlements', '/admin/supplier-payments', '/admin/intake-exceptions'] },
          { href: '/admin/parameters', icon: Settings, label: 'Hệ thống', roles: ['PlatformAdmin'], matches: ['/admin/parameters', '/admin/capital-policies', '/admin/audit-log'] },
        ],
      },
    ],
  },

  investor: {
    home: '/investor',
    title: 'Nhà đầu tư',
    menuLabel: 'Menu Nhà đầu tư',
    roles: ['Investor'],
    bell: '/investor/notifications',
    groups: [
      {
        label: 'Góp vốn',
        items: [
          { href: '/investor', icon: Home, label: 'Tổng quan', tab: true },
          { href: '/investor/batches', icon: Sprout, label: 'Lô đang gọi vốn', short: 'Gọi vốn', tab: true },
          { href: '/investor/portfolio', icon: Package, label: 'Lô tôi đã góp', short: 'Lô đã góp', tab: true },
          { href: '/investor/decisions', icon: Vote, label: 'Biểu quyết' },
        ],
      },
      {
        label: 'Mua cua của Lô',
        items: [
          { href: '/investor/offtake', icon: ShoppingBag, label: 'Bao tiêu' },
          { href: '/investor/deliveries', icon: Truck, label: 'Nhận hàng' },
          { href: '/investor/sites', icon: MapPin, label: 'Địa điểm nhận hàng' },
        ],
      },
      {
        label: 'Giấy tờ và tiền',
        items: [
          { href: '/investor/contracts', icon: FileSignature, label: 'Hợp đồng' },
          { href: '/investor/settlements', icon: Receipt, label: 'Quyết toán', tab: true },
          { href: '/investor/notifications', icon: BellRing, label: 'Thông báo' },
        ],
      },
    ],
  },

  customer: {
    home: '/customer',
    title: 'Khách hàng',
    menuLabel: 'Menu Khách hàng',
    roles: ['Customer'],
    bell: '/customer/notifications',
    groups: [
      {
        label: 'Mua cua',
        items: [
          { href: '/customer', icon: ShoppingBag, label: 'Đơn của tôi', short: 'Đơn', tab: true },
          { href: '/customer/direct-sales', icon: ShoppingBag, label: 'Mua trực tiếp', short: 'Mua cua', tab: true },
          { href: '/customer/deliveries', icon: Truck, label: 'Giao hàng', tab: true },
        ],
      },
      {
        label: 'Tài khoản',
        items: [
          { href: '/customer/sites', icon: MapPin, label: 'Địa điểm nhận hàng' },
        ],
      },
    ],
  },
}

/** Icon dùng lại ở các trang (để khỏi nhập lẻ tẻ). */
export const NavIcons = { Camera, Truck, Package, Receipt, Ruler }

/** Các cổng mà một người dùng được vào, theo vai trò (tách biệt hoàn toàn Người nuôi và Nhà đầu tư). */
export const areasFor = (roles: readonly string[]): Area[] => {
  const isOperator = roles.includes('OperatorMember')
  const isInvestor = roles.includes('Investor')
  return (Object.keys(AREAS) as Area[]).filter((a) => {
    if (a === 'investor' && isOperator) return false
    if (a === 'operator' && isInvestor && !isOperator) return false
    return AREAS[a].roles.some((r) => roles.includes(r))
  })
}
