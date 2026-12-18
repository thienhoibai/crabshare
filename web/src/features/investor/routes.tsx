/* Các trang của cổng nhà đầu tư (/investor/…). Khung trang và menu do ConsoleLayout lo (nav.ts, khu investor). */
import { lazy } from 'react'
import type { RouteObject } from 'react-router'
import './investorPages.css'

const OverviewPage = lazy(() => import('./OverviewPage'))
const FundingListPage = lazy(() => import('./FundingListPage'))
const FundingDetailPage = lazy(() => import('./FundingDetailPage'))
const ContributePage = lazy(() => import('./contribute/ContributePage'))
const PortfolioPage = lazy(() => import('./PortfolioPage'))
const PortfolioDetailPage = lazy(() => import('./PortfolioDetailPage'))
const DecisionsPage = lazy(() => import('./DecisionsPage'))
const ContractsPage = lazy(() => import('./ContractsPage'))
const SettlementsPage = lazy(() => import('./SettlementsPage'))
const SettlementDetailPage = lazy(() => import('./SettlementDetailPage'))
const NotificationsPage = lazy(() => import('./NotificationsPage'))
const ProfilePage = lazy(() => import('./ProfilePage'))

export const investorRoutes: RouteObject[] = [
  { path: '/investor', element: <OverviewPage /> },
  { path: '/investor/batches', element: <FundingListPage /> },
  { path: '/investor/batches/:code', element: <FundingDetailPage /> },
  { path: '/investor/contribute/:code', element: <ContributePage /> },
  { path: '/investor/portfolio', element: <PortfolioPage /> },
  { path: '/investor/portfolio/:code', element: <PortfolioDetailPage /> },
  { path: '/investor/decisions', element: <DecisionsPage /> },
  { path: '/investor/contracts', element: <ContractsPage /> },
  { path: '/investor/settlements', element: <SettlementsPage /> },
  { path: '/investor/settlements/:id', element: <SettlementDetailPage /> },
  { path: '/investor/notifications', element: <NotificationsPage /> },
  { path: '/investor/profile', element: <ProfilePage /> },
]
