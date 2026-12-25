import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../core/capture/captured_photo.dart';
import '../../../core/capture/location_reader.dart';
import '../../../core/capture/photo_camera.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../operator/measure/measure_models.dart' show WaitingCrab;
import '../../operator/measure/measure_repository.dart';
import '../data/harvest_repository.dart';
import '../data/qc_models.dart';
import '../widgets/qc_parts.dart';

/// Hộp thao tác của buổi thu hoạch: lý do từ chối hay trả lịch, xin xác minh vị trí, tạm dừng, sự cố tại trại,
/// hộp trống, kết luận báo cáo cua chết. Lỗi của máy chủ hiện ngay trong hộp; chỉ đóng khi máy chủ đã nhận, nên không mất chữ và ảnh đang nhập.

mixin _Send<T extends ConsumerStatefulWidget> on ConsumerState<T> {
  bool busy = false;
  String? error;

  Future<void> send(Future<Object?> Function(HarvestRepository repo) action, String done) async {
    setState(() {
      busy = true;
      error = null;
    });
    try {
      await action(ref.read(harvestRepositoryProvider));
      if (!mounted) return;
      showAppToast(context, done);
      Navigator.of(context).pop(true);
    } catch (e) {
      if (mounted) {
        setState(() {
          error = qcErrorMessage(e);
          busy = false;
        });
      }
    }
  }
}

String? _clean(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();

/// Từ chối lời mời (Decline) hoặc xin trả lịch đã nhận (Return); đều phải có lý do.
class ReasonSheet extends ConsumerStatefulWidget {
  const ReasonSheet({super.key, required this.visit, required this.action});
  final HarvestVisit visit;
  final String action;
  @override
  ConsumerState<ReasonSheet> createState() => _ReasonSheetState();
}

class _ReasonSheetState extends ConsumerState<ReasonSheet> with _Send {
  final _reason = TextEditingController();

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final decline = widget.action == 'Decline';
    final reason = _clean(_reason);
    return QcSheet(
      title: decline ? 'Từ chối lịch kiểm' : 'Xin trả lịch đã nhận',
      message: decline ? null : 'Lịch vẫn là của bạn cho tới khi Quản trị viên đổi người.',
      confirmLabel: decline ? 'Từ chối lịch' : 'Gửi yêu cầu',
      busy: busy,
      error: error,
      onConfirm: reason == null ? null : () => send((repo) => repo.respond(widget.visit, action: widget.action, reason: reason), 'Đã gửi.'),
      children: [const SizedBox(height: 10), QcTextField(controller: _reason, label: 'Lý do', maxLength: 500, onChanged: (_) => setState(() {}))],
    );
  }
}

class VerifySheet extends ConsumerStatefulWidget {
  const VerifySheet({super.key, required this.visit});
  final HarvestVisit visit;
  @override
  ConsumerState<VerifySheet> createState() => _VerifySheetState();
}

class _VerifySheetState extends ConsumerState<VerifySheet> with _Send {
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => QcSheet(
    title: 'Yêu cầu Admin xác minh',
    message: 'Vị trí hiện tại (nếu lấy được) được gửi kèm. Chưa tính là có mặt cho tới khi Admin chấp nhận.',
    confirmLabel: 'Gửi yêu cầu',
    busy: busy,
    error: error,
    onConfirm: () => send((repo) async {
      final location = await ref.read(locationReaderProvider).read();
      return repo.checkIn(widget.visit, location: location, requestVerification: true, note: _clean(_note));
    }, 'Đã gửi Admin xác minh vị trí.'),
    children: [const SizedBox(height: 10), QcTextField(controller: _note, label: 'Ghi chú cho Admin', maxLength: 500)],
  );
}

class PauseSheet extends ConsumerStatefulWidget {
  const PauseSheet({super.key, required this.batchCode});
  final String batchCode;
  @override
  ConsumerState<PauseSheet> createState() => _PauseSheetState();
}

class _PauseSheetState extends ConsumerState<PauseSheet> with _Send {
  String _reason = 'Break';
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => QcSheet(
    title: 'Tạm dừng buổi kiểm',
    message: 'Số đo đang nhập mà chưa gửi sẽ không được lưu.',
    confirmLabel: 'Tạm dừng',
    busy: busy,
    error: error,
    onConfirm: _reason == 'Other' && _clean(_note) == null
        ? null
        : () => send((repo) => repo.pause(widget.batchCode, _reason, _clean(_note)), 'Đã tạm dừng buổi kiểm.'),
    children: [
      const QcLabel('Lý do'),
      QcChoice<String>(options: harvestPauseReasons, value: _reason, onChanged: (v) => setState(() => _reason = v)),
      if (_reason == 'Handover') const QcNote('Quản trị viên được báo để đổi người. Bạn không tự tiếp tục được.'),
      const SizedBox(height: 10),
      QcTextField(controller: _note, label: 'Mô tả', maxLength: 500, onChanged: (_) => setState(() {})),
    ],
  );
}

class SiteIssueSheet extends ConsumerStatefulWidget {
  const SiteIssueSheet({super.key, required this.batchCode});
  final String batchCode;
  @override
  ConsumerState<SiteIssueSheet> createState() => _SiteIssueSheetState();
}

class _SiteIssueSheetState extends ConsumerState<SiteIssueSheet> with _Send {
  String _kind = 'SiteNotReady';
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final note = _clean(_note);
    return QcSheet(
      title: 'Báo sự cố tại trại',
      confirmLabel: 'Gửi báo cáo',
      busy: busy,
      error: error,
      onConfirm: note == null ? null : () => send((repo) => repo.report(widget.batchCode, _kind, note: note), 'Đã báo Quản trị viên.'),
      children: [
        QcChoice<String>(
          options: const [('SiteNotReady', 'Trại chưa sẵn sàng'), ('FarmerAbsent', 'Người nuôi vắng mặt')],
          value: _kind,
          onChanged: (v) => setState(() => _kind = v),
        ),
        const SizedBox(height: 10),
        QcTextField(controller: _note, label: 'Mô tả', maxLength: 500, onChanged: (_) => setState(() {})),
      ],
    );
  }
}

/// Kết luận báo cáo cua chết của người nuôi: xác nhận, hoặc không xác nhận kèm điều đã thấy ở hộp.
class DeathVerdictSheet extends ConsumerStatefulWidget {
  const DeathVerdictSheet({super.key, required this.incident, required this.confirmed});
  final HarvestIncident incident;
  final bool confirmed;
  @override
  ConsumerState<DeathVerdictSheet> createState() => _DeathVerdictSheetState();
}

class _DeathVerdictSheetState extends ConsumerState<DeathVerdictSheet> with _Send {
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final i = widget.incident;
    final confirmed = widget.confirmed;
    final note = _clean(_note);
    return QcSheet(
      title: confirmed ? 'Xác nhận cua chết' : 'Không xác nhận cua chết',
      message: [?i.crabCode, if (i.slotCode != null) 'Hộp ${i.slotCode}'].join(' · '),
      confirmLabel: confirmed ? 'Xác nhận cua chết' : 'Không xác nhận',
      danger: confirmed,
      busy: busy,
      error: error,
      onConfirm: confirmed || note != null
          ? () => send(
              (repo) => repo.judgeDeath(i.id, confirmed: confirmed, note: note),
              confirmed ? 'Đã ghi nhận cua chết.' : 'Đã báo người nuôi giữ cua để kiểm tiếp.',
            )
          : null,
      children: [
        const SizedBox(height: 10),
        if (confirmed)
          const Text('Con này ra khỏi tồn và hộp được trống. Không hoàn tác được.')
        else ...[
          const QcNote('Con cua trở lại bước kiểm trước đó. Hộp trống thì ghi rõ ở đây rồi dùng Báo không tìm thấy cua.'),
          const SizedBox(height: 10),
          QcTextField(controller: _note, label: 'Điều bạn thấy ở hộp', maxLength: 500, onChanged: (_) => setState(() {})),
        ],
      ],
    );
  }
}

/// Báo không tìm thấy cua: chọn con theo mã hộp và chụp hộp trống. Chỉ khi máy chủ trả về thì sự cố mới được tính.
class MissingCrabSheet extends ConsumerStatefulWidget {
  const MissingCrabSheet({super.key, required this.batchCode});
  final String batchCode;
  @override
  ConsumerState<MissingCrabSheet> createState() => _MissingCrabSheetState();
}

class _MissingCrabSheetState extends ConsumerState<MissingCrabSheet> with _Send {
  late final Future<List<WaitingCrab>> _crabs = ref.read(measureRepositoryProvider).waitingCrabs(widget.batchCode, 'Holding');
  String? _crab;

  /// Hộp đang hiện cạnh con đã chọn; gửi kèm để máy chủ từ chối khi cua đã đổi hộp.
  String? _slot;
  CapturedPhoto? _photo;
  final _note = TextEditingController();

  @override
  void dispose() {
    _note.dispose();
    super.dispose();
  }

  Future<void> _capture() async {
    try {
      final photo = await ref.read(photoCameraProvider).capture();
      if (photo != null && mounted) setState(() => _photo = photo);
    } on PhotoCaptureException catch (e) {
      if (mounted) setState(() => error = e.message);
    } on FormatException catch (e) {
      if (mounted) setState(() => error = e.message);
    }
  }

  @override
  Widget build(BuildContext context) => QcSheet(
    title: 'Báo không tìm thấy cua',
    message: 'Con này tạm khoá riêng để Admin xác minh. Bạn vẫn cân tiếp các con khác.',
    confirmLabel: 'Gửi báo cáo',
    busy: busy,
    error: error,
    onConfirm: _crab == null || _photo == null
        ? null
        : () => send(
            (repo) => repo.reportMissingCrab(widget.batchCode, crabCode: _crab!, slotCode: _slot!, note: _clean(_note), photo: _photo!),
            'Đã ghi nhận. Người nuôi và Quản trị viên được báo.',
          ),
    children: [
      FutureBuilder<List<WaitingCrab>>(
        future: _crabs,
        builder: (context, snapshot) {
          if (snapshot.hasError) return QcNote(qcErrorMessage(snapshot.error!));
          final crabs = [for (final c in snapshot.data ?? const <WaitingCrab>[]) if (c.slotCode != null) c];
          return QcChoice<String>(
            options: [for (final c in crabs) (c.crabCode, 'Hộp ${c.slotCode} · ${c.crabCode}')],
            value: _crab,
            onChanged: (v) => setState(() {
              _crab = v;
              _slot = crabs.where((c) => c.crabCode == v).firstOrNull?.slotCode;
            }),
          );
        },
      ),
      const SizedBox(height: 10),
      OutlinedButton.icon(
        onPressed: busy ? null : _capture,
        icon: Icon(_photo == null ? Icons.photo_camera_outlined : Icons.check_circle_outline_rounded),
        label: Text(_photo == null ? 'Chụp hộp trống' : 'Đã chụp, chụp lại'),
      ),
      const SizedBox(height: 10),
      QcTextField(controller: _note, label: 'Ghi chú (không bắt buộc)', maxLength: 500),
    ],
  );
}
