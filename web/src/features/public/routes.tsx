import { lazy } from 'react'
import type { RouteObject } from 'react-router'

const BatchExplorePage = lazy(() => import('./BatchExplorePage'))
const BatchPublicPage = lazy(() => import('./BatchPublicPage'))
const GradingStandardPage = lazy(() => import('./GradingStandardPage'))
const OrderTracePage = lazy(() => import('./OrderTracePage'))
const TermsPage = lazy(() => import('./TermsPage'))
const VnPayReturnPage = lazy(() => import('./VnPayReturnPage'))

/** Trang ai cũng xem được, không cần đăng nhập. */
export const publicRoutes: RouteObject[] = [
  { path: '/batches', element: <BatchExplorePage /> },
  { path: '/batches/:code', element: <BatchPublicPage /> },
  { path: '/grading-standards', element: <GradingStandardPage /> },
  { path: '/trace/:traceCode', element: <OrderTracePage /> },
  { path: '/terms', element: <TermsPage /> },
  // VNPay chuyển khách về đây sau khi trả tiền (vnp_ReturnUrl)
  { path: '/payments/vnpay', element: <VnPayReturnPage /> },
]
