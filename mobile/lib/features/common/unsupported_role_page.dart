import 'package:material_ui/material_ui.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/api/api_client.dart';
import '../../core/auth/session.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';

/// Mở trình duyệt; test thay bằng bản giả.
final webLauncherProvider = Provider<Future<bool> Function(Uri)>(
  (ref) =>
      (uri) => launchUrl(uri, mode: LaunchMode.externalApplication),
);

/// Quản trị viên và người thẩm định bằng chứng làm việc trên web;
/// app phục vụ người nuôi, kiểm phẩm, nhà đầu tư và khách hàng.
class UnsupportedRolePage extends ConsumerWidget {
  const UnsupportedRolePage({super.key});

  Future<void> _openWeb(BuildContext context, WidgetRef ref) async {
    var opened = false;
    try {
      opened = await ref.read(webLauncherProvider)(Uri.parse(webUrl));
    } catch (_) {
      opened = false;
    }
    if (!opened && context.mounted) showAppToast(context, 'Không mở được trang web.', error: true);
  }

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    return Scaffold(
      body: SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(24),
          child: Column(
            mainAxisAlignment: MainAxisAlignment.center,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              const EmptyState(
                icon: Icons.desktop_windows_outlined,
                title: 'Tài khoản này dùng trên web',
                message: 'Quản trị và thẩm định bằng chứng làm việc trên web CrabShare.',
              ),
              FilledButton.icon(
                onPressed: () => _openWeb(context, ref),
                icon: const Icon(Icons.open_in_new_rounded),
                label: const Text('Mở web CrabShare'),
              ),
              const SizedBox(height: 8),
              OutlinedButton(
                onPressed: () => ref.read(sessionProvider.notifier).signOut(),
                child: const Text('Đăng xuất'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
