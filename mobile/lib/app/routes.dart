/// Đường dẫn màn hình dùng chung của app (BR v1.5). Tìm một màn: tìm path ở đây, xem tệp `*_routes.dart` của khu đó, mở tệp page.
abstract final class Routes {
  // ---------- Công khai & Auth ----------
  static const onboarding = '/onboarding';
  static const login = '/login';
  static const register = '/register';
  static const forgotPassword = '/forgot-password';
  static const resetPassword = '/reset-password';
  static const terms = '/terms';
  static const standards = '/standards';
  static const profileSetup = '/profile-setup';

  /// Quét mã QR trên đơn hàng.
  static const scan = '/scan';

  /// Trang truy xuất của một đơn: Lô, trại, nguồn cua, quy cách đã duyệt.
  static String trace(String traceCode) =>
      '/trace/${Uri.encodeComponent(traceCode)}';

  // ---------- Dùng chung sau đăng nhập ----------
  static const unsupported = '/unsupported';
  static const payoutAccount = '/account/payout-account';
  static const partyProfile = '/account/party';
  static const sites = '/account/sites';
  static const operatorRegister = '/account/operator-register';

  /// Trang công khai của một Lô (khám phá, góp vốn).
  static String batch(String code) => '/batches/${Uri.encodeComponent(code)}';

  // ---------- Nhà đầu tư: /i ----------
  static const investorHome = '/i/home';
  static const investorBatches = '/i/batches';
  static const investorNotifications = '/i/notifications';
  static const investorAccount = '/i/account';
  static const kyc = '/i/kyc';
  static const investorContracts = '/i/contracts';
  static const investorVotes = '/i/votes';
  static const investorSettlements = '/i/settlements';
  static String investorContribute(String code) =>
      '/i/contribute/${Uri.encodeComponent(code)}';
  static String portfolioBatch(String code) =>
      '/i/portfolio/${Uri.encodeComponent(code)}';

  // ---------- Người nuôi: /o ----------
  static const operatorToday = '/o/today';
  static const operatorBatches = '/o/batches';
  static const operatorBatchNew = '/o/batches/new';
  static String operatorBatchEdit(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}/edit';
  static String operatorBatch(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}';
  static String operatorSourcing(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}/sourcing';
  static String operatorBatchDevices(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}/devices';
  static String operatorDirectSales(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}/sales';
  static String operatorBatchMoney(String code) =>
      '/o/batches/${Uri.encodeComponent(code)}/money';

  static const operatorDeliveries = '/o/deliveries';
  static String operatorShipment(String shipmentNo) =>
      '/o/shipments/${Uri.encodeComponent(shipmentNo)}';

  /// Đo cua của một Lô: mở lượt đo trước khi đặt cua lên trạm.
  static String operatorMeasure(String batchCode) =>
      '/o/measure/${Uri.encodeComponent(batchCode)}';
  static const operatorGradeAi = '/o/gradeai';
  static const operatorBoxes = '/o/boxes';
  static const operatorPreorders = '/o/preorders';
  static const operatorClaims = '/o/claims';
  static const operatorDisbursements = '/o/disbursements';
  static const operatorContracts = '/o/contracts';
  static const operatorSettlements = '/o/settlements';
  static const operatorProfile = '/o/profile';

  static const operatorAccount = '/o/account';
  static const operatorLogs = '/o/logs';
  static const operatorAlerts = '/o/alerts';
  static const dailyLogNew = '/o/log/new';
  static String dailyLogFor(String batchCode) =>
      '$dailyLogNew?batch=${Uri.encodeQueryComponent(batchCode)}';
  static const flaggedEvidence = '/o/evidence';
  static String evidenceExplanation(int id) => '$flaggedEvidence/$id';

  /// Chụp ảnh bằng chứng tại hộp.
  static const capture = '/o/capture';
  static String captureBox(String slotCode) =>
      '$capture?slot=${Uri.encodeQueryComponent(slotCode)}';
  static String captureRequest({
    required int id,
    required String slotCode,
    required String batchCode,
    required DateTime dueAt,
  }) => Uri(
    path: capture,
    queryParameters: {
      'slot': slotCode,
      'batch': batchCode,
      'requestId': '$id',
      'dueAt': dueAt.toUtc().toIso8601String(),
    },
  ).toString();

  // ---------- Nhân viên kiểm phẩm: /q ----------
  static const qcTasks = '/q/tasks';
  static const qcIncoming = '/q/incoming';
  static String qcReceipt(String receiptNo, {String? batchCode}) => Uri(
    path: '/q/incoming/${Uri.encodeComponent(receiptNo)}',
    queryParameters: batchCode == null ? null : {'batch': batchCode},
  ).toString();
  static const qcGrading = '/q/grading';
  static String qcGradingBatch(String batchCode) =>
      '/q/grading/${Uri.encodeComponent(batchCode)}';
  static const qcSiteVisits = '/q/visits';
  static String qcSiteVisit(int assignmentId, {String? batchCode}) => Uri(
    path: '/q/visits/$assignmentId',
    queryParameters: batchCode == null ? null : {'batch': batchCode},
  ).toString();
  static const qcStandards = '/q/standards';
  static const qcAccount = '/q/account';

  // ---------- Bao tiêu của nhà đầu tư: /i/offtake ----------
  static const investorOfftake = '/i/offtake';
  static String investorOfftakeOrder(String code) =>
      '$investorOfftake/${Uri.encodeComponent(code)}';

  // ---------- Khách hàng: /c ----------
  static const customerOrders = '/c/orders';
  static String customerOrder(String orderNo) =>
      '/c/orders/${Uri.encodeComponent(orderNo)}';
  static const customerResales = '/c/resales';
  static const customerDeliveries = '/c/deliveries';
  static const customerNotifications = '/c/notifications';
  static const customerSites = '/c/sites';
  static const customerAccount = '/c/account';
}
