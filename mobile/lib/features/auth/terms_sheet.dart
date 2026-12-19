import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../shared/widgets/app_ui.dart';

const _termsUpdated = '28/11/2026';

const _termsSections = <({String title, List<String> paragraphs})>[
  (
    title: '1. Giới thiệu và chấp thuận',
    paragraphs: [
      'CrabShare là nền tảng giao dịch cua B2B và chia sẻ doanh thu theo từng lô thương mại, vận hành theo mô hình nuôi cua trong hộp bằng hệ thống lọc nước tuần hoàn (RAS). Khi tạo tài khoản và chọn đồng ý, bạn xác nhận đã đọc, hiểu và đồng ý bị ràng buộc bởi Điều khoản này.',
      'Một số giao dịch (góp vốn, đặt hàng) có hợp đồng hoặc điều khoản riêng của từng lô; khi có mâu thuẫn, hợp đồng của lô được ưu tiên cho phần giao dịch đó.',
    ],
  ),
  (
    title: '2. Tài khoản và vai trò',
    paragraphs: [
      'Bạn đăng ký là Khách hàng (mua cua đã thu hoạch), Nhà đầu tư (góp vốn vào lô) hoặc tạo hồ sơ Hộ nuôi để được xét duyệt. Kiểm phẩm viên và Quản trị viên do CrabShare cấp quyền.',
      '• Cung cấp thông tin trung thực, chính xác và cập nhật khi có thay đổi.\n• Mỗi tài khoản do một người dùng; tự bảo mật mật khẩu và không mạo danh.\n• CrabShare có quyền tạm khóa tài khoản nếu phát hiện gian lận hoặc chưa hoàn tất xác minh.',
    ],
  ),
  (
    title: '3. Xác minh danh tính',
    paragraphs: [
      '• Nhà đầu tư cá nhân phải xác minh eKYC thành công trước khi đặt giữ vốn; tổ chức được Quản trị viên xét hồ sơ pháp lý.\n• Hộ kinh doanh và doanh nghiệp tải hồ sơ pháp lý theo hướng dẫn.\n• CrabShare chỉ lưu kết quả eKYC đã mã hóa, không lưu công khai giấy tờ định danh.',
    ],
  ),
  (
    title: '4. Mô hình giao dịch theo lô',
    paragraphs: [
      'Mỗi Lô thương mại (CommercialBatch) là một thương vụ độc lập, có tiền, nguồn hàng, đơn hàng và quyết toán riêng; tiền và rủi ro không chuyển giữa các lô.',
      'Thông tin truy xuất nguồn gốc và chuẩn phân hạng là tham chiếu nội bộ phục vụ minh bạch.',
    ],
  ),
  (
    title: '5. Điều khoản dành cho Nhà đầu tư',
    paragraphs: [
      '• Góp vốn có rủi ro, kể cả mất một phần hoặc toàn bộ vốn góp; CrabShare không cam kết lợi nhuận cố định.\n• Khoản góp chỉ được xác nhận khi thanh toán đủ và ký thỏa thuận đúng thứ tự.\n• Vốn được giải ngân theo mốc có kiểm chứng; lợi nhuận chia từ doanh thu thực thu trừ phí nền tảng và chi phí khấu trừ đã chọn.\n• Bạn có 7–14 ngày góp ý bản quyết toán công bố; quyết toán sau khi duyệt là bất biến.',
    ],
  ),
  (
    title: '6. Điều khoản dành cho Khách hàng',
    paragraphs: [
      '• Bạn mua cua theo quy cách (loại, kích cỡ, hạng, tình trạng). Đặt mua trước khi thu hoạch chỉ dành cho nhà đầu tư của Lô.\n• Đơn chỉ giữ chỗ khi đặt cọc đúng hạn. Giá trị thực thanh toán tính theo khối lượng cân 2 lần khi xuất và khi nhận.\n• Khiếu nại cần gửi trong hạn đổi trả kèm ảnh chụp trực tiếp trong ứng dụng; hộ nuôi phản hồi trong 48 giờ.',
    ],
  ),
  (
    title: '7. Thanh toán, dữ liệu và hành vi bị cấm',
    paragraphs: [
      '• Thanh toán thực hiện qua VietQR vào tài khoản quản lý từng lô; mọi số tiền tính bằng đồng Việt Nam, số nguyên.\n• Cấm tải ảnh giả mạo, ảnh từ thư viện khi hệ thống yêu cầu chụp trực tiếp, hoặc can thiệp thiết bị đo/cảm biến.\n• Trong phạm vi đồ án SEP490, tích hợp thanh toán và eKYC là môi trường mô phỏng.',
    ],
  ),
];

/// Mở hộp thoại Điều khoản sử dụng bắt buộc cuộn xuống cuối mới bấm Đồng ý được (trả về `true` nếu đồng ý).
Future<bool?> showTermsAgreementSheet(BuildContext context) {
  return showModalBottomSheet<bool>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (ctx) => const FractionallySizedBox(
      heightFactor: 0.88,
      child: _TermsSheetContent(),
    ),
  );
}

class _TermsSheetContent extends StatefulWidget {
  const _TermsSheetContent();

  @override
  State<_TermsSheetContent> createState() => _TermsSheetContentState();
}

class _TermsSheetContentState extends State<_TermsSheetContent> {
  final _scroll = ScrollController();
  bool _readToEnd = false;

  @override
  void initState() {
    super.initState();
    _scroll.addListener(_checkEnd);
    WidgetsBinding.instance.addPostFrameCallback((_) => _checkEnd());
  }

  @override
  void dispose() {
    _scroll.dispose();
    super.dispose();
  }

  void _checkEnd() {
    if (_readToEnd || !_scroll.hasClients) return;
    final pos = _scroll.position;
    if (pos.maxScrollExtent <= 24 || pos.pixels >= pos.maxScrollExtent - 32) {
      setState(() => _readToEnd = true);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(20, 14, 12, 10),
          child: Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      'Điều khoản sử dụng',
                      style: Theme.of(context).textTheme.titleLarge,
                    ),
                    Text(
                      'Cập nhật $_termsUpdated · Cuộn hết để xác nhận',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ],
                ),
              ),
              IconButton(
                onPressed: () => Navigator.of(context).pop(false),
                icon: const Icon(Icons.close_rounded),
              ),
            ],
          ),
        ),
        const Divider(height: 1),
        Expanded(
          child: ListView.separated(
            controller: _scroll,
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 24),
            itemCount: _termsSections.length,
            separatorBuilder: (_, _) => const SizedBox(height: 14),
            itemBuilder: (_, i) {
              final s = _termsSections[i];
              return AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      s.title,
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 6),
                    for (final p in s.paragraphs) ...[
                      Text(p, style: Theme.of(context).textTheme.bodyMedium),
                      const SizedBox(height: 6),
                    ],
                  ],
                ),
              );
            },
          ),
        ),
        SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(20, 10, 20, 16),
            child: FilledButton(
              style: FilledButton.styleFrom(
                backgroundColor: _readToEnd ? palette.accent : palette.inkMuted,
              ),
              onPressed: _readToEnd
                  ? () => Navigator.of(context).pop(true)
                  : null,
              child: Text(
                _readToEnd
                    ? 'Tôi đã đọc và đồng ý điều khoản'
                    : 'Cuộn xuống cuối để mở nút đồng ý',
              ),
            ),
          ),
        ),
      ],
    );
  }
}

/// Trang Điều khoản sử dụng dạng toàn màn hình (`/terms`).
class TermsPage extends StatelessWidget {
  const TermsPage({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: SafeArea(
        child: ListView(
          padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
          children: [
            const SubPageHeader(title: 'Điều khoản sử dụng'),
            const SizedBox(height: 8),
            Text(
              'Phiên bản áp dụng từ $_termsUpdated · Tham chiếu Business Rule v1.5.',
              style: Theme.of(context).textTheme.bodySmall,
            ),
            const SizedBox(height: 14),
            for (final s in _termsSections) ...[
              AppCard(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      s.title,
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    const SizedBox(height: 6),
                    for (final p in s.paragraphs) ...[
                      Text(p, style: Theme.of(context).textTheme.bodyMedium),
                      const SizedBox(height: 6),
                    ],
                  ],
                ),
              ),
              const SizedBox(height: 10),
            ],
          ],
        ),
      ),
    );
  }
}
