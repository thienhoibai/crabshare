// Tài khoản demo — trùng với backend/src/CrabShare.Api/Infrastructure/Persistence/DevDataSeeder.cs, Demo12Seeder.cs
// và web/src/features/auth/demoAccounts.ts.
import 'package:flutter/foundation.dart';

/// Nút đăng nhập nhanh hiện khi chạy debug, hoặc khi build bản demo với --dart-define=DEMO_ACCOUNTS=true.
/// Bản phát hành thật KHÔNG bật cờ này.
const showDemoAccounts = bool.fromEnvironment('DEMO_ACCOUNTS', defaultValue: kDebugMode);

const demoPassword = 'CrabShare@2026';

const demoAccounts = [
  (label: 'Khách hàng', email: 'customer@crabshare.local'),
  (label: 'Nhà đầu tư', email: 'investor1@crabshare.local'),
  (label: 'Người nuôi', email: 'operator@crabshare.local'),
  (label: 'Kiểm phẩm 1', email: 'qc1@crabshare.local'),
  (label: 'Kiểm phẩm 2', email: 'qc2@crabshare.local'),
  (label: 'Demo12 Hộ nuôi', email: 'operator12@crabshare.local'),
  (label: 'Demo12 ĐTư', email: 'investor12@crabshare.local'),
];
