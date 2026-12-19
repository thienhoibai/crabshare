import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/routes.dart';
import '../../shared/widgets/nav_shell.dart';
import '../account/account_page.dart';
import 'alerts/alerts_page.dart';
import 'batches/operator_batches_page.dart';
import 'data/alert_repository.dart';
import 'delivery/deliveries_page.dart';
import 'operator_core_routes.dart';
import 'operator_work_routes.dart';
import 'today/operator_today_page.dart';

/// Khu người nuôi (/o). Bốn tab: Trang chủ, Lô, Thông báo (cảnh báo đang mở), Tài khoản; nút giữa "Chụp ảnh" mở camera tại hộp.
/// Giao hàng và các mục khác nằm trong lưới mục của Trang chủ.
/// Màn con khai ở operator_core_routes.dart (lưu nuôi, nhật ký, cảnh báo, bằng chứng)
/// và operator_work_routes.dart (đo cua, giao hàng).
List<RouteBase> operatorRoutes() => [
  StatefulShellRoute.indexedStack(
    builder: (context, state, shell) => Consumer(
      builder: (context, ref, child) => NavShell(
        shell: shell,
        items: [
          const NavItem(Icons.home_rounded, 'Trang chủ'),
          const NavItem(Icons.grid_view_rounded, 'Lô'),
          NavItem(
            Icons.notifications_rounded,
            'Thông báo',
            badgeCount: [...?ref.watch(alertsProvider).value].where((a) => a.isOpen).length,
          ),
          const NavItem(Icons.person_rounded, 'Tài khoản'),
        ],
        centerIcon: Icons.photo_camera_rounded,
        centerLabel: 'Chụp ảnh tại hộp',
        centerCaption: 'Chụp ảnh',
        onCenter: () => context.push(Routes.capture),
      ),
    ),
    branches: [
      StatefulShellBranch(routes: [GoRoute(path: Routes.operatorToday, builder: (context, state) => const OperatorTodayPage())]),
      StatefulShellBranch(routes: [GoRoute(path: Routes.operatorBatches, builder: (context, state) => const OperatorBatchesPage())]),
      StatefulShellBranch(routes: [GoRoute(path: Routes.operatorAlerts, builder: (context, state) => const AlertsPage(inTab: true))]),
      StatefulShellBranch(routes: [GoRoute(path: Routes.operatorAccount, builder: (context, state) => const AccountPage())]),
    ],
  ),
  GoRoute(path: Routes.operatorDeliveries, builder: (context, state) => const DeliveriesPage()),
  ...operatorCoreRoutes(),
  ...operatorWorkRoutes(),
];
