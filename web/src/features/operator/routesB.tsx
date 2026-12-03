/* Route nhóm B của cổng người nuôi: đơn đặt trước, giao hàng, khiếu nại, giải ngân theo mốc, hợp đồng góp vốn, quyết toán.
   Các mục thu hoạch, giao hàng, bán có hoá đơn và tiền của từng Lô nằm ở batch/tabsB.tsx. */
import { lazy } from 'react'
import type { RouteObject } from 'react-router'
import { OperatorHub } from './OperatorHub'

const PreordersPage = lazy(() => import('./sales/PreordersPage'))
const DeliveriesPage = lazy(() => import('./sales/DeliveriesPage'))
const ShipmentPage = lazy(() => import('./sales/ShipmentPage'))
const ClaimsPage = lazy(() => import('./sales/ClaimsPage'))
const DisbursementsPage = lazy(() => import('./sales/DisbursementsPage'))
const ContractsPage = lazy(() => import('./sales/ContractsPage'))
const SettlementPage = lazy(() => import('./sales/SettlementPage'))

export const operatorRoutesB: RouteObject[] = [
  { path: '/operator/preorders', element: <OperatorHub hub="deliveries"><PreordersPage /></OperatorHub> },
  { path: '/operator/deliveries', element: <OperatorHub hub="deliveries"><DeliveriesPage /></OperatorHub> },
  { path: '/operator/deliveries/:shipmentNo', element: <ShipmentPage /> },
  { path: '/operator/claims', element: <OperatorHub hub="actions"><ClaimsPage /></OperatorHub> },
  { path: '/operator/disbursements', element: <OperatorHub hub="finance"><DisbursementsPage /></OperatorHub> },
  { path: '/operator/contract', element: <OperatorHub hub="finance"><ContractsPage /></OperatorHub> },
  { path: '/operator/settlement', element: <OperatorHub hub="finance"><SettlementPage /></OperatorHub> },
]
