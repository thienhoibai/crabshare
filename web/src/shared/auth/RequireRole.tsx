import type { ReactNode } from 'react'
import { Navigate, useLocation } from 'react-router'
import { RouteWait } from '../ui/console/parts'
import { useAuthStore, usePeerSyncReady, type Role, PROFILE_SETUP_PATH } from './authStore'

/**
 * Bọc các trang cần đăng nhập. Chưa đăng nhập → về /login (kèm ?next= để quay lại);
 * sai vai trò → về "/", nơi tự chuyển tới trang làm việc của vai trò. Backend vẫn kiểm tra quyền lần nữa, đây chỉ để giao diện gọn.
 */
export function RequireRole({ roles, children, requireCustomerProfile = false }: { roles?: Role[]; children: ReactNode; requireCustomerProfile?: boolean }) {
  const user = useAuthStore((s) => s.user)
  const peerSyncReady = usePeerSyncReady()
  const location = useLocation()
  if (!user && !peerSyncReady) return <RouteWait />
  if (!user) return <Navigate to={`/login?next=${encodeURIComponent(location.pathname)}`} replace />
  // Thông báo về đơn dùng chung một đường dẫn; nhà đầu tư bao tiêu xem đơn đó trong cổng của mình.
  const order = /^\/customer\/orders\/([^/]+)$/.exec(location.pathname)
  if (order && !user.roles.includes('Customer') && user.roles.includes('Investor')) return <Navigate to={`/investor/offtake/orders/${order[1]}`} replace />
  if (roles && !user.roles.some((r) => roles.includes(r))) return <Navigate to="/" replace />
  if (requireCustomerProfile && user.customerProfileRequired) return <Navigate to={PROFILE_SETUP_PATH} replace />
  return <>{children}</>
}
