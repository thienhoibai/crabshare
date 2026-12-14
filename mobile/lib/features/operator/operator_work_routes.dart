import 'package:go_router/go_router.dart';

import '../../app/routes.dart';
import 'boxes/farm_boxes_page.dart';
import 'delivery/shipment_page.dart';
import 'finance/disbursements_page.dart';
import 'finance/operator_contracts_page.dart';
import 'finance/operator_money_page.dart';
import 'measure/gradeai_station_page.dart';
import 'measure/measure_page.dart';
import 'profile/operator_profile_page.dart';
import 'sales/operator_claims_page.dart';
import 'sales/operator_preorders_page.dart';

/// Màn con của khu người nuôi, nhóm trạm đo, hộp nuôi, giao hàng, bán hàng và tài chính.
List<RouteBase> operatorWorkRoutes() => [
  GoRoute(
    path: '/o/measure/:batch',
    builder: (context, state) => MeasurePage(batchCode: state.pathParameters['batch']!),
  ),
  GoRoute(
    path: Routes.operatorGradeAi,
    builder: (context, state) => GradeAiStationPage(initialBatchCode: state.uri.queryParameters['batch']),
  ),
  GoRoute(
    path: Routes.operatorBoxes,
    builder: (context, state) => const FarmBoxesPage(),
  ),
  GoRoute(
    path: '/o/shipments/:no',
    builder: (context, state) =>
        ShipmentPage(shipmentNo: state.pathParameters['no']!, batchCode: state.uri.queryParameters['batch']),
  ),
  GoRoute(
    path: Routes.operatorPreorders,
    builder: (context, state) => const OperatorPreordersPage(),
  ),
  GoRoute(
    path: Routes.operatorClaims,
    builder: (context, state) => const OperatorClaimsPage(),
  ),
  GoRoute(
    path: Routes.operatorDisbursements,
    builder: (context, state) => const DisbursementsPage(),
  ),
  GoRoute(
    path: Routes.operatorContracts,
    builder: (context, state) => const OperatorContractsPage(),
  ),
  GoRoute(
    path: Routes.operatorSettlements,
    builder: (context, state) => const OperatorSettlementsPage(),
  ),
  GoRoute(
    path: Routes.operatorProfile,
    builder: (context, state) => const OperatorProfilePage(),
  ),
];
