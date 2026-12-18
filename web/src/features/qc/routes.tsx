/* Các trang của cổng Nhân viên kiểm phẩm. Menu ở shared/ui/console/nav.ts (khu vực qc). */
import { lazy } from 'react'
import type { RouteObject } from 'react-router'

const QcTasksPage = lazy(() => import('./QcTasksPage'))
const IncomingListPage = lazy(() => import('./IncomingListPage'))
const IncomingReceiptPage = lazy(() => import('./IncomingReceiptPage'))
const GradingListPage = lazy(() => import('./GradingListPage'))
const GradingBatchPage = lazy(() => import('./GradingBatchPage'))
const SiteVisitListPage = lazy(() => import('./SiteVisitListPage'))
const SiteVisitReportPage = lazy(() => import('./SiteVisitReportPage'))
const StandardsPage = lazy(() => import('./StandardsPage'))
const QcProfilePage = lazy(() => import('./QcProfilePage'))

export const qcRoutes: RouteObject[] = [
  { path: '/qc', element: <QcTasksPage /> },
  { path: '/qc/incoming', element: <IncomingListPage /> },
  { path: '/qc/incoming/:receiptNo', element: <IncomingReceiptPage /> },
  { path: '/qc/grading', element: <GradingListPage /> },
  { path: '/qc/grading/:batchCode', element: <GradingBatchPage /> },
  { path: '/qc/site-visits', element: <SiteVisitListPage /> },
  { path: '/qc/site-visits/:assignmentId', element: <SiteVisitReportPage /> },
  { path: '/qc/standards', element: <StandardsPage /> },
  { path: '/qc/profile', element: <QcProfilePage /> },
]
