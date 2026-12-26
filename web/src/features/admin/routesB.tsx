/* Route nhóm B của cổng quản trị: chất lượng (bộ quy tắc phân hạng, thiết bị, thẩm định bằng chứng, cảnh báo, khiếu nại)
   và tiền (duyệt giải ngân, lệnh chi và đối soát, quyết toán). Trang nằm ở features/admin/quality và features/admin/finance. */
import { lazy } from 'react'
import type { RouteObject } from 'react-router'
import { RequireRole } from '../../shared/auth/RequireRole'
import { AdminHub } from './AdminHub'
import { adminOnly } from './routesA'

const RuleSetsPage = lazy(() => import('./quality/RuleSetsPage'))
const RuleSetDetailPage = lazy(() => import('./quality/RuleSetDetailPage'))
const QcSchedulePage = lazy(() => import('./quality/QcSchedulePage'))
const DevicesPage = lazy(() => import('./quality/DevicesPage'))
const EvidenceQueuePage = lazy(() => import('./quality/EvidenceQueuePage'))
const EvidenceDetailPage = lazy(() => import('./quality/EvidenceDetailPage'))
const AlertsPage = lazy(() => import('./quality/AlertsPage'))
const ClaimsPage = lazy(() => import('./quality/ClaimsPage'))
const HoldingExtensionsPage = lazy(() => import('./quality/HoldingExtensionsPage'))
const ClaimDetailPage = lazy(() => import('./quality/ClaimDetailPage'))
const TranchesPage = lazy(() => import('./finance/TranchesPage'))
const FinancePage = lazy(() => import('./finance/FinancePage'))
const SettlementsPage = lazy(() => import('./finance/SettlementsPage'))
const SettlementDetailPage = lazy(() => import('./finance/SettlementDetailPage'))
const SupplierPaymentsQueuePage = lazy(() => import('./finance/SupplierPaymentsQueuePage'))
const IntakeExceptionsQueuePage = lazy(() => import('./finance/IntakeExceptionsQueuePage'))

export const adminRoutesB: RouteObject[] = [
  { path: '/admin/grading', element: adminOnly(<AdminHub hub="quality"><RuleSetsPage /></AdminHub>) },
  { path: '/admin/grading/:id', element: adminOnly(<RuleSetDetailPage />) },
  { path: '/admin/devices', element: adminOnly(<AdminHub hub="quality"><DevicesPage /></AdminHub>) },
  { path: '/admin/qc-schedule', element: adminOnly(<AdminHub hub="quality"><QcSchedulePage /></AdminHub>) },
  // Thẩm định bằng chứng chỉ dành cho vai trò Kiểm định bằng chứng (API cũng chặn theo vai trò này).
  { path: '/admin/evidence', element: <RequireRole roles={['EvidenceReviewer']}><EvidenceQueuePage /></RequireRole> },
  { path: '/admin/evidence/:id', element: <RequireRole roles={['EvidenceReviewer']}><EvidenceDetailPage /></RequireRole> },
  { path: '/admin/alerts', element: adminOnly(<AdminHub hub="queue"><AlertsPage /></AdminHub>) },
  { path: '/admin/claims', element: adminOnly(<AdminHub hub="queue"><ClaimsPage /></AdminHub>) },
  { path: '/admin/holding-extensions', element: adminOnly(<AdminHub hub="queue"><HoldingExtensionsPage /></AdminHub>) },
  { path: '/admin/claims/:claimNo', element: adminOnly(<ClaimDetailPage />) },
  { path: '/admin/tranches', element: adminOnly(<AdminHub hub="finance"><TranchesPage /></AdminHub>) },
  { path: '/admin/supplier-payments', element: adminOnly(<AdminHub hub="finance"><SupplierPaymentsQueuePage /></AdminHub>) },
  { path: '/admin/intake-exceptions', element: adminOnly(<AdminHub hub="finance"><IntakeExceptionsQueuePage /></AdminHub>) },
  { path: '/admin/finance', element: adminOnly(<AdminHub hub="finance"><FinancePage /></AdminHub>) },
  { path: '/admin/settlements', element: adminOnly(<AdminHub hub="finance"><SettlementsPage /></AdminHub>) },
  { path: '/admin/settlements/:id', element: adminOnly(<SettlementDetailPage />) },
]
