import { lazy, Suspense, useEffect } from 'react'
import { createBrowserRouter, Navigate, Outlet, useLocation, useNavigate, useParams, type RouteObject } from 'react-router'
import { RequireRole } from '../shared/auth/RequireRole'
import { profilePathFor, resolveNextPathFor, useAuthStore } from '../shared/auth/authStore'
import SiteShell from '../shared/layout/SiteShell'
import ConsoleLayout from '../shared/ui/console/ConsoleLayout'
import { AREAS, type Area } from '../shared/ui/console/nav'
import { RouteWait } from '../shared/ui/console/parts'
import { ToastHost } from '../shared/ui/console/toast'
import { RouteError } from './RouteError'
import { adminRoutesA } from '../features/admin/routesA'
import { adminRoutesB } from '../features/admin/routesB'
import { customerRoutes } from '../features/customer/routes'
import { investorRoutes } from '../features/investor/routes'
import { operatorRoutesA } from '../features/operator/routesA'
import { operatorRoutesB } from '../features/operator/routesB'
import { publicRoutes } from '../features/public/routes'
import { qcRoutes } from '../features/qc/routes'

/*
 * BẢN ĐỒ TRANG CỦA WEB (BR v1.5).
 *   Công khai      /, /batches, /batches/:code, /grading-standards, /trace/:traceCode  features/public/routes.tsx
 *   Khách hàng     /customer/…                                                         features/customer/routes.tsx
 *   Nhà đầu tư     /investor/…                                                         features/investor/routes.tsx
 *   Người nuôi     /operator/…                                                         features/operator/routesA.tsx, routesB.tsx
 *   Kiểm phẩm      /qc/…                                                               features/qc/routes.tsx
 *   Quản trị       /admin/…                                                            features/admin/routesA.tsx, routesB.tsx
 * Thêm trang mới: tạo component trong feature, thêm một dòng vào tệp routes của cổng đó, và một mục menu trong
 * shared/ui/console/nav.ts nếu trang cần có trên menu. Trang trong một cổng chỉ trả về nội dung; khung (menu trái,
 * thanh trên) do ConsoleLayout lo.
 */

const Landing = lazy(() => import('../features/landing/Landing'))
const LoginPage = lazy(() => import('../features/auth/LoginPage'))
const RegisterPage = lazy(() => import('../features/auth/RegisterPage'))
const ForgotPasswordPage = lazy(() => import('../features/auth/ForgotPasswordPage'))
const ResetPasswordPage = lazy(() => import('../features/auth/ResetPasswordPage'))
const ProfileSetup = lazy(() => import('../features/auth/ProfileSetup'))
const NotFoundPage = lazy(() => import('../features/public/NotFoundPage'))
const BatchWorkspace = lazy(() => import('../features/operator/batch/BatchWorkspace'))
const OperatorRegistration = lazy(() => import('../features/operator/OperatorRegistration'))

/** Một cổng: kiểm tra vai trò rồi dựng khung điều hành quanh các trang con. */
const area = (name: Area, children: RouteObject[]): RouteObject => ({
  element: (
    <RequireRole roles={AREAS[name].roles} requireCustomerProfile={name === 'customer'}>
      <ConsoleLayout area={name} />
    </RequireRole>
  ),
  children,
})

/**
 * Bộ kit dùng thẻ <a href> thường. Chặn cú bấm vào liên kết nội bộ để chuyển trang không tải lại cả ứng dụng;
 * liên kết ra ngoài, tải tệp, mở tab mới và đường dẫn /api/ vẫn đi theo trình duyệt.
 */
function useInternalLinks() {
  const navigate = useNavigate()
  useEffect(() => {
    const onClick = (event: MouseEvent) => {
      if (event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return
      const link = (event.target as Element | null)?.closest?.('a[href]') as HTMLAnchorElement | null
      if (!link || link.target || link.hasAttribute('download') || link.origin !== window.location.origin) return
      const href = link.getAttribute('href') ?? ''
      if (!href.startsWith('/') || href.startsWith('/api/')) return
      event.preventDefault()
      navigate(link.pathname + link.search + link.hash)
    }
    document.addEventListener('click', onClick)
    return () => document.removeEventListener('click', onClick)
  }, [navigate])
}

function ProfileRedirect() {
  const user = useAuthStore((s) => s.user)
  if (!user) return <Navigate to="/login" replace />
  return <Navigate to={profilePathFor(user)} replace />
}

/** Giữ lại query và hash khi chuyển hướng từ đường dẫn tiếng Việt bản cũ (email đã gửi, mã QR đã in, VNPay ReturnUrl). */
function RedirectTo({ to }: { to: string }) {
  const { search, hash } = useLocation()
  const params = useParams()
  const resolved = to.replace(/:([a-zA-Z0-9_]+)/g, (_, k: string) => encodeURIComponent(params[k] ?? ''))
  return <Navigate to={`${resolved}${search}${hash}`} replace />
}

const LEGACY_REDIRECTS: [string, string][] = [
  ['/dang-nhap', '/login'],
  ['/dang-ky', '/register'],
  ['/quen-mat-khau', '/forgot-password'],
  ['/dat-lai-mat-khau', '/reset-password'],
  ['/hoan-thien-ho-so', '/profile-setup'],
  ['/dang-ky-ho-nuoi', '/register-operator'],
  ['/ho-so', '/profile'],
  ['/lo', '/batches'],
  ['/lo/:code', '/batches/:code'],
  ['/chuan-phan-hang', '/grading-standards'],
  ['/truy-xuat/:traceCode', '/trace/:traceCode'],
  ['/dieu-khoan', '/terms'],
  ['/thanh-toan/vnpay', '/payments/vnpay'],
  ['/khach', '/customer'],
  ['/khach/lo', '/customer/direct-sales'],
  ['/khach/lo/:code', '/batches/:code'],
  ['/khach/mua-truc-tiep', '/customer/direct-sales'],
  ['/khach/dat-truoc/:code', '/investor/offtake/:code'],
  // Đặt trước đã chuyển sang mục Bao tiêu của nhà đầu tư
  ['/customer/batches', '/customer/direct-sales'],
  ['/customer/batches/:code', '/batches/:code'],
  ['/customer/preorders/:code', '/investor/offtake/:code'],
  ['/khach/don/:orderNo', '/customer/orders/:orderNo'],
  ['/khach/giao-hang', '/customer/deliveries'],
  ['/khach/dia-diem', '/customer/sites'],
  ['/khach/ho-so', '/customer/profile'],
  ['/khach/thong-bao', '/customer/notifications'],
  ['/nha-dau-tu', '/investor'],
  ['/nha-dau-tu/lo', '/investor/batches'],
  ['/nha-dau-tu/lo/:code', '/investor/batches/:code'],
  ['/nha-dau-tu/gop-von/:code', '/investor/contribute/:code'],
  ['/nha-dau-tu/danh-muc', '/investor/portfolio'],
  ['/nha-dau-tu/danh-muc/:code', '/investor/portfolio/:code'],
  ['/nha-dau-tu/bieu-quyet', '/investor/decisions'],
  ['/nha-dau-tu/hop-dong', '/investor/contracts'],
  ['/nha-dau-tu/quyet-toan', '/investor/settlements'],
  ['/nha-dau-tu/quyet-toan/:id', '/investor/settlements/:id'],
  ['/nha-dau-tu/thong-bao', '/investor/notifications'],
  ['/nha-dau-tu/ho-so', '/investor/profile'],
  ['/qc/kiem-dau-vao', '/qc/incoming'],
  ['/qc/kiem-dau-vao/:receiptNo', '/qc/incoming/:receiptNo'],
  ['/qc/phan-hang', '/qc/grading'],
  ['/qc/phan-hang/:batchCode', '/qc/grading/:batchCode'],
  ['/qc/tham-trai', '/qc/site-visits'],
  ['/qc/tham-trai/:assignmentId', '/qc/site-visits/:assignmentId'],
  ['/qc/chuan', '/qc/standards'],
  ['/qc/ho-so', '/qc/profile'],
  ['/cua-hang/*', '/batches'],
  ['/san-pham', '/batches'],
  ['/orders', '/customer'],
  ['/lich-su-don-hang', '/customer'],
  ['/theo-doi-don-hang/*', '/customer'],
  ['/tai-khoan/dia-chi', '/customer/sites'],
  // Trang Nhân viên đã bỏ: mỗi hộ nuôi dùng một tài khoản do chủ hộ đứng tên (BR-007)
  ['/operator/members', '/operator'],
]

/** Trang chủ giới thiệu chỉ dành cho khách chưa đăng nhập; đã đăng nhập thì về thẳng trang làm việc của vai trò. */
function Home() {
  const user = useAuthStore((s) => s.user)
  return user ? <Navigate to={resolveNextPathFor(user)} replace /> : <Landing />
}

function Root() {
  useInternalLinks()
  const { pathname, hash } = useLocation()
  useEffect(() => {
    if (hash) document.getElementById(hash.slice(1))?.scrollIntoView()
    else window.scrollTo({ top: 0, behavior: 'auto' })
  }, [pathname, hash])
  return (
    <>
      <Suspense fallback={<RouteWait />}>
        <Outlet />
      </Suspense>
      <ToastHost />
    </>
  )
}

export const router = createBrowserRouter([
  {
    element: <Root />,
    // Lỗi của mọi trang con dừng ở đây; web vừa cập nhật thì tự tải lại một lần (chunkReload.ts)
    errorElement: <RouteError />,
    children: [
      // ----- Công khai -----
      { path: '/', element: <Home /> },
      { path: '/login', element: <LoginPage /> },
      { path: '/register', element: <RegisterPage /> },
      { path: '/forgot-password', element: <ForgotPasswordPage /> },
      { path: '/reset-password', element: <ResetPasswordPage /> },
      { path: '/profile-setup', element: <RequireRole roles={['Customer', 'Investor']}><ProfileSetup /></RequireRole> },
      ...publicRoutes,
      // Tài khoản đã đăng nhập nhưng chưa thuộc hộ nuôi nào: nộp hồ sơ hộ nuôi ở đây, được duyệt rồi mới vào cổng người nuôi.
      { path: '/register-operator', element: <RequireRole><SiteShell><OperatorRegistration /></SiteShell></RequireRole> },
      { path: '/profile', element: <RequireRole><ProfileRedirect /></RequireRole> },

      // ----- Các cổng theo vai trò -----
      area('customer', customerRoutes),
      area('investor', investorRoutes),
      area('operator', [{ path: '/operator/batches/:code/:tab?', element: <BatchWorkspace /> }, ...operatorRoutesA, ...operatorRoutesB]),
      area('qc', qcRoutes),
      area('admin', [...adminRoutesA, ...adminRoutesB]),

      // ----- Đường dẫn của bản cũ -----
      ...LEGACY_REDIRECTS.map(([path, to]) => ({ path, element: <RedirectTo to={to} /> })),

      { path: '*', element: <NotFoundPage /> },
    ],
  },
])
