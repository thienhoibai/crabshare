/* Các trang của cổng khách hàng (/customer/…). Menu ở shared/ui/console/nav.ts, khu "customer". */
import { lazy } from 'react'
import type { RouteObject } from 'react-router'
import './customer-shopping.css'

const MyOrdersPage = lazy(() => import('./MyOrdersPage'))
const OrderDetailPage = lazy(() => import('./OrderDetailPage'))
const DeliveriesPage = lazy(() => import('./DeliveriesPage'))
const SitesPage = lazy(() => import('./SitesPage'))
const ResalePage = lazy(() => import('./ResalePage'))
const WholesaleCheckoutPage = lazy(() => import('./WholesaleCheckoutPage'))
const ProfilePage = lazy(() => import('./ProfilePage'))
const NotificationsPage = lazy(() => import('./NotificationsPage'))

export const customerRoutes: RouteObject[] = [
  { path: '/customer', element: <MyOrdersPage /> },
  { path: '/customer/direct-sales', element: <ResalePage /> },
  { path: '/customer/direct-sales/wholesale/:batchCode', element: <WholesaleCheckoutPage /> },
  { path: '/customer/orders/:orderNo', element: <OrderDetailPage /> },
  { path: '/customer/deliveries', element: <DeliveriesPage /> },
  { path: '/customer/sites', element: <SitesPage /> },
  { path: '/customer/profile', element: <ProfilePage /> },
  { path: '/customer/notifications', element: <NotificationsPage /> },
]
