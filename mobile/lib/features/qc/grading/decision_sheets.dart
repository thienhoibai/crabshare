import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/capture/captured_photo.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../operator/measure/work_common.dart' show isConflict, measurementConflict;
import '../data/grading_models.dart';
import '../data/grading_repository.dart';
import '../data/harvest_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../widgets/qc_parts.dart';

/// Hộp thao tác trên một quyết định phân hạng: duyệt, giữ lại, nhập thước kẹp, loại bỏ (kèm ảnh), đổi size hoặc hạng (kèm ảnh).
/// Mỗi hộp chỉ hiện ô bắt buộc; lỗi quy tắc của máy chủ hiện ngay trong hộp. Xong thì hộp đóng và trả quyết định mới.

/// Buổi kiểm đã giao cho người khác hoặc đã kết thúc: màn đang mở là bản cũ, gửi lại cũng bị từ chối.
bool _isRevoked(Object error) {
  final body = error is DioException ? error.response?.data : null;
  return body is Map && body['code'] == 'qc.not_assigned';
}

/// Phần gửi dùng chung: khoá nút khi đang gửi, ghép kết quả vào hàng chờ, báo ngắn rồi đóng hộp.
mixin _DecisionSend<T extends ConsumerStatefulWidget> on ConsumerState<T> {
  bool busy = false;
  String? error;

  /// Máy chủ đã từ chối vì bản đã đổi: không gửi lại từ hộp này.
  bool refused = false;

  /// Không còn giữ buổi kiểm: hộp chỉ còn nút tải lại.
  bool revoked = false;

  VoidCallback? reload(GradeDecision d) => !revoked
      ? null
      : () {
          ref.invalidate(qcTasksProvider);
          ref.invalidate(harvestVisitProvider(d.batchCode));
          ref.invalidate(gradingSummaryProvider(d.batchCode));
          ref.invalidate(gradeDecisionsProvider(d.batchCode));
          Navigator.of(context).pop();
        };

  Future<void> send(GradeDecision d, Future<GradeDecision?> Function(GradingRepository repo) action, String Function(GradeDecision? updated) done) async {
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final updated = await action(ref.read(gradingRepositoryProvider));
      if (!mounted) return;
      if (updated != null) {
        applyDecision(ref, d.batchCode, updated);
      } else {
        ref.invalidate(gradeDecisionsProvider(d.batchCode));
      }
      // Phiên bản đề xuất mới (sau khi nhập thước kẹp) có số đo mới.
      if (updated?.decisionNo != d.decisionNo) ref.invalidate(sessionMeasurementsProvider(d.sessionNo));
      showAppToast(context, done(updated));
      Navigator.of(context).pop(updated);
    } catch (e) {
      if (mounted) {
        // Máy chủ từ chối thì màn hình đang cũ: tải lại để thẻ phía sau hiện đúng việc cần làm.
        final status = e is DioException ? e.response?.statusCode : null;
        if (status == 409 || status == 422) ref.invalidate(gradeDecisionsProvider(d.batchCode));
        setState(() {
          refused = isConflict(e);
          revoked = _isRevoked(e);
          error = revoked ? 'Việc kiểm lô này không còn phân cho bạn. Tải lại để xem kết quả mới nhất.' : qcErrorMessage(e);
          busy = false;
        });
      }
    }
  }
}

String? _clean(TextEditingController c) => c.text.trim().isEmpty ? null : c.text.trim();

/// Cùng khoảng và số chữ số thập phân với API; để trống là không gửi.
bool _ok(String text, double? value, double min, double max, [int decimals = 2]) {
  final typed = text.trim().replaceAll(',', '.');
  if (typed.isEmpty) return true;
  final parts = typed.split('.');
  return value != null && value >= min && value <= max && (parts.length < 2 || parts[1].length <= decimals);
}

/// Ô chọn phán quyết gạch của QC kèm dòng gợi ý giai đoạn buồng trứng (Fishes/Animals 2026).
class _RoeSection extends StatelessWidget {
  const _RoeSection({required this.value, required this.required, required this.onChanged});
  final String? value;
  final bool required;
  final ValueChanged<String> onChanged;

  @override
  Widget build(BuildContext context) {
    String? hint;
    for (final o in roeAssessmentOptions) {
      if (o.$1 == value) hint = o.$3;
    }
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        QcLabel(required ? 'Phán quyết gạch cua (bắt buộc)' : 'Phán quyết gạch cua (tuỳ chọn)'),
        QcChoice<String>(
          options: [for (final o in roeAssessmentOptions) (o.$1, o.$2)],
          value: value,
          onChanged: onChanged,
        ),
        if (hint != null) ...[
          const SizedBox(height: 6),
          Text(hint, style: Theme.of(context).textTheme.bodySmall),
        ],
      ],
    );
  }
}

/// Duyệt: hạng cuối chỉ bằng hoặc thấp hơn đề xuất; hạ hạng phải có lý do. Size theo cân, không đổi ở bước này.
class ApproveSheet extends ConsumerStatefulWidget {
  const ApproveSheet({super.key, required this.decision, this.crabType});
  final GradeDecision decision;
  final String? crabType;
  @override
  ConsumerState<ApproveSheet> createState() => _ApproveSheetState();
}

class _ApproveSheetState extends ConsumerState<ApproveSheet> with _DecisionSend {
  String? _roe;
  late String? _grade = widget.decision.proposedGrade;
  final _sensory = TextEditingController();
  final _reason = TextEditingController();

  @override
  void dispose() {
    _sensory.dispose();
    _reason.dispose();
    super.dispose();
  }

  void _onRoeChanged(String next) {
    final allowed = gradesAllowed(widget.decision.proposedGrade, widget.crabType, next);
    setState(() {
      _roe = next;
      if (_grade == null || !allowed.contains(_grade)) {
        _grade = allowed.isNotEmpty ? allowed.first : null;
      }
    });
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    final roeRequired = requiresRoeAssessment(widget.crabType);
    final roeProminent = showsRoeAssessment(widget.crabType);
    final allowed = gradesAllowed(d.proposedGrade, widget.crabType, _roe);
    final lowered = d.proposedGrade != null && _grade != null && _grade != d.proposedGrade;
    final ready = _grade != null && allowed.contains(_grade) && (!roeRequired || _roe != null) && (!lowered || _reason.text.trim().isNotEmpty);
    return QcSheet(
      title: 'Duyệt ${d.crabCode}',
      message: d.proposedSize == null ? null : statusLabel('sizeCode', d.proposedSize),
      confirmLabel: 'Duyệt hạng',
      busy: busy,
      error: error,
      onReload: reload(d),
      onConfirm: !ready
          ? null
          : () => send(
              d,
              (repo) => repo.approve(d.decisionNo, finalGrade: _grade, roeAssessment: _roe, sensoryNote: _clean(_sensory), reason: _clean(_reason)),
              (res) => 'Đã duyệt ${d.crabCode}: ${specName(null, res?.finalSize, res?.finalGrade)}.${res?.boxCode == null ? '' : ' Trả cua về hộp ${res!.boxCode}.'}',
            ),
      children: [
        if (roeProminent) _RoeSection(value: _roe, required: roeRequired, onChanged: _onRoeChanged),
        const QcLabel('Hạng cuối'),
        QcChoice<String>(
          options: [for (final g in allowed) (g, '${statusLabel('gradeCode', g)}${g == d.proposedGrade ? ' · đề xuất' : ''}')],
          value: _grade,
          onChanged: (g) => setState(() => _grade = g),
        ),
        if (lowered) ...[
          const SizedBox(height: 12),
          QcTextField(controller: _reason, label: 'Lý do hạ hạng', onChanged: (_) => setState(() {})),
        ],
        if (isSubstandardSpec(d.proposedSize, _grade)) ...[
          const SizedBox(height: 12),
          const QcNote('Cua dưới chuẩn, không vào quy cách đặt trước.', color: AppColors.accentText),
        ],
        if (!roeProminent)
          MoreSection(
            label: 'Cảm quan và gạch (tuỳ chọn)',
            children: [
              _RoeSection(value: _roe, required: false, onChanged: _onRoeChanged),
              const SizedBox(height: 12),
              QcTextField(controller: _sensory, label: 'Ghi chú cảm quan (nếu có)'),
            ],
          )
        else ...[
          const SizedBox(height: 12),
          QcTextField(controller: _sensory, label: 'Ghi chú cảm quan (nếu có)'),
        ],
      ],
    );
  }
}

/// Giữ lại để kiểm thêm: ghi lý do; hệ thống phân một người kiểm thứ hai quyết định con này.
class HoldSheet extends ConsumerStatefulWidget {
  const HoldSheet({super.key, required this.decision});
  final GradeDecision decision;
  @override
  ConsumerState<HoldSheet> createState() => _HoldSheetState();
}

class _HoldSheetState extends ConsumerState<HoldSheet> with _DecisionSend {
  final _reason = TextEditingController();

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    return QcSheet(
      title: 'Giữ lại ${d.crabCode}',
      message: 'Người kiểm thứ hai sẽ quyết định con này.',
      confirmLabel: 'Giữ lại',
      busy: busy,
      error: error,
      onReload: reload(d),
      onConfirm: _reason.text.trim().length < 3
          ? null
          : () => send(d, (repo) => repo.hold(d.decisionNo, _reason.text.trim()), (_) => 'Đã giữ lại, chờ người kiểm thứ hai.'),
      children: [
        const SizedBox(height: 14),
        QcTextField(controller: _reason, label: 'Lý do', onChanged: (_) => setState(() {})),
      ],
    );
  }
}

/// Nhập số thước kẹp khi ảnh lỗi hoặc AI chưa chắc; máy chủ tính lại đề xuất và trả phiên bản mới. Đề xuất đã chuyển
/// người thứ hai mà còn thiếu chiều dài mai thì chỉ bổ sung đúng số đó. Bản đề xuất đổi trong lúc nhập thì khoá lưu.
class CaliperSheet extends ConsumerStatefulWidget {
  const CaliperSheet({super.key, required this.decision});

  /// Bản đề xuất đang xem lúc mở hộp.
  final GradeDecision decision;
  @override
  ConsumerState<CaliperSheet> createState() => _CaliperSheetState();
}

class _CaliperSheetState extends ConsumerState<CaliperSheet> with _DecisionSend {
  final _length = TextEditingController();
  final _width = TextEditingController();
  final _band = TextEditingController();

  @override
  void dispose() {
    _length.dispose();
    _width.dispose();
    _band.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    final supplement = d.qcHeld;
    final length = parseDecimal(_length.text);
    final width = parseDecimal(_width.text);
    final band = parseDecimal(_band.text);
    final ready =
        (supplement ? length != null : length != null || width != null || band != null) &&
        _ok(_length.text, length, 3, 20) &&
        _ok(_width.text, width, 4, 28) &&
        _ok(_band.text, band, 0, 20, 1) &&
        (width == null || length == null || width > length);
    final list = ref.watch(gradeDecisionsProvider(d.batchCode)).value;
    final latest = list?.where((x) => x.crabCode == d.crabCode).firstOrNull;
    final changed =
        list != null && (latest == null || latest.decisionNo != d.decisionNo || latest.isHandled || latest.qcHeld != supplement);
    // Đang gửi thì bản mới chính là số của mình.
    final conflicted = refused || (changed && !busy);
    return QcSheet(
      title: supplement ? 'Bổ sung chiều dài mai · ${d.crabCode}' : 'Thước kẹp ${d.crabCode}',
      message: supplement ? 'Khối lượng và lý do giữ lại được giữ nguyên.' : null,
      confirmLabel: 'Ghi số đo',
      busy: busy,
      error: conflicted ? null : error,
      onReload: reload(d),
      onConfirm: !ready || conflicted
          ? null
          : () => send(
              d,
              (repo) async => (await repo.caliper(
                d.sessionNo,
                lengthCm: length,
                widthCm: width,
                edgeBandMm: band,
                expectedDecisionNo: d.decisionNo,
                expectedVersionNo: d.versionNo,
              )).decision,
              (_) => 'Đã ghi số đo. Đề xuất được tính lại.',
            ),
      children: [
        const SizedBox(height: 14),
        QcNumberField(controller: _length, label: 'Dài mai, 3 đến 20', unit: 'cm', autofocus: true, large: true, onChanged: (_) => setState(() {})),
        if (!supplement)
          MoreSection(
            label: 'Số đo khác',
            children: [
              QcNumberField(controller: _width, label: 'Rộng mai, 4 đến 28', unit: 'cm', onChanged: (_) => setState(() {})),
              const SizedBox(height: 10),
              QcNumberField(controller: _band, label: 'Dải mép soi đỏ, 0 đến 20', unit: 'mm', onChanged: (_) => setState(() {})),
            ],
          ),
        if (conflicted) ...[
          const SizedBox(height: 12),
          Text(
            refused ? error ?? measurementConflict : measurementConflict,
            style: const TextStyle(color: AppColors.danger, fontWeight: FontWeight.w600),
          ),
          TextButton(
            onPressed: () {
              ref.invalidate(gradeDecisionsProvider(d.batchCode));
              Navigator.of(context).pop();
            },
            child: const Text('Xem bản mới'),
          ),
        ],
      ],
    );
  }
}

/// Loại bỏ cua chết, yếu nặng hoặc không an toàn: cần tình trạng, lý do và ảnh chụp trong ứng dụng.
class RejectSheet extends ConsumerStatefulWidget {
  const RejectSheet({super.key, required this.decision});
  final GradeDecision decision;
  @override
  ConsumerState<RejectSheet> createState() => _RejectSheetState();
}

class _RejectSheetState extends ConsumerState<RejectSheet> with _DecisionSend {
  String? _live;
  String? _safety;
  final _reason = TextEditingController();
  CapturedPhoto? _photo;

  @override
  void dispose() {
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    final healthy = _live == 'Alive' && _safety == 'Pass';
    final photo = _photo;
    final ready = _live != null && _safety != null && !healthy && _reason.text.trim().length >= 3 && photo != null;
    return QcSheet(
      title: 'Loại bỏ ${d.crabCode}',
      message: 'Cua bị loại sẽ tiêu huỷ, không hoàn lại được.',
      confirmLabel: 'Loại bỏ',
      danger: true,
      busy: busy,
      error: error,
      onReload: reload(d),
      onConfirm: !ready
          ? null
          : () => send(
              d,
              (repo) => repo.reject(d.decisionNo, liveStatus: _live!, foodSafety: _safety!, reason: _reason.text.trim(), photo: photo),
              (_) => 'Đã loại bỏ ${d.crabCode}.',
            ),
      children: [
        const QcLabel('Tình trạng'),
        QcChoice<String>(
          options: [for (final v in const ['Dead', 'Weak', 'Alive']) (v, liveStatusLabels[v]!)],
          value: _live,
          onChanged: (v) => setState(() => _live = v),
        ),
        const QcLabel('An toàn thực phẩm'),
        QcChoice<String>(
          options: [for (final v in const ['Fail', 'Pass']) (v, foodSafetyLabels[v]!)],
          value: _safety,
          expand: true,
          onChanged: (v) => setState(() => _safety = v),
        ),
        if (healthy) ...[const SizedBox(height: 12), const QcNote('Cua khoẻ và an toàn thì không loại.', color: AppColors.accentText)],
        const SizedBox(height: 12),
        QcTextField(controller: _reason, label: 'Lý do', onChanged: (_) => setState(() {})),
        const SizedBox(height: 12),
        PhotoField(photo: _photo, label: 'Chụp ảnh con cua', onChanged: (p) => setState(() => _photo = p)),
      ],
    );
  }
}

/// Sửa con đã duyệt: tạo phiên bản mới kèm ảnh và lý do. Khoảng cân đi theo số gram (máy chủ tính theo bộ quy tắc của lô),
/// muốn đổi khoảng thì cân lại.
class ReviseSheet extends ConsumerStatefulWidget {
  const ReviseSheet({super.key, required this.decision, this.crabType});
  final GradeDecision decision;
  final String? crabType;
  @override
  ConsumerState<ReviseSheet> createState() => _ReviseSheetState();
}

class _ReviseSheetState extends ConsumerState<ReviseSheet> with _DecisionSend {
  late String? _roe = widget.decision.roeAssessment;
  late String? _grade = widget.decision.finalGrade;
  final _weight = TextEditingController();
  final _length = TextEditingController();
  final _reason = TextEditingController();
  CapturedPhoto? _photo;

  @override
  void dispose() {
    _weight.dispose();
    _length.dispose();
    _reason.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final d = widget.decision;
    final weight = parseDecimal(_weight.text);
    final length = parseDecimal(_length.text);
    final weightOk = _ok(_weight.text, weight, 30, 1500, 1);
    final lengthOk = _ok(_length.text, length, 3, 20);
    final reweighed = (weight != null && weight != d.weightG) || (length != null && length != d.carapaceLengthCm);
    final roeRequired = requiresRoeAssessment(widget.crabType);
    final roeProminent = showsRoeAssessment(widget.crabType) || d.roeAssessment != null;
    var cap = d.proposedGrade;
    if (reweighed) {
      // Cân lại thì đề xuất cũ hết hiệu lực: giới hạn theo chỉ số C của số mới, máy chủ kiểm lại.
      final w = weight ?? d.weightG;
      final l = length ?? d.carapaceLengthCm;
      final below = d.cPassMark != null && w != null && l != null && l > 0 && w / (l * l * l) < d.cPassMark!;
      cap = below ? 'BELOW' : 'G1';
    }
    final allowed = gradesAllowed(cap, widget.crabType, _roe);
    // Giữ lựa chọn của người kiểm; chỉ khi số mới không cho phép thì tạm hiện hạng cao nhất còn chọn được.
    final grade = allowed.contains(_grade) ? _grade : allowed.firstOrNull;
    final same = !reweighed && grade == d.finalGrade && _roe == d.roeAssessment;
    final photo = _photo;
    final ready =
        grade != null && (!roeRequired || _roe != null) && !same && weightOk && lengthOk && _reason.text.trim().length >= 3 && photo != null;
    final currentRoe = d.roeAssessment == null ? '' : ' · ${statusLabel('roeAssessment', d.roeAssessment)}';
    void onRoeChanged(String next) => setState(() => _roe = next);
    return QcSheet(
      title: 'Đổi size, hạng ${d.crabCode}',
      message: 'Hiện tại: ${specName(null, d.finalSize, d.finalGrade)}$currentRoe',
      confirmLabel: 'Lưu',
      busy: busy,
      error: error,
      onReload: reload(d),
      onConfirm: !ready
          ? null
          : () => send(
              d,
              (repo) => repo.revise(
                d.decisionNo,
                finalGrade: grade,
                weightG: weight,
                carapaceLengthCm: length,
                roeAssessment: _roe,
                reason: _reason.text.trim(),
                photo: photo,
              ),
              (res) => 'Đã đổi ${d.crabCode} thành ${specName(null, res?.finalSize, res?.finalGrade)}.',
            ),
      children: [
        if (roeProminent) _RoeSection(value: _roe, required: roeRequired, onChanged: onRoeChanged),
        const QcLabel('Hạng'),
        QcChoice<String>(
          options: [for (final g in allowed) (g, statusLabel('gradeCode', g))],
          value: grade,
          onChanged: (v) => setState(() => _grade = v),
        ),
        const SizedBox(height: 12),
        QcNote('Khoảng cân tính từ số gram (${formatNum(weight ?? d.weightG)} g). Muốn đổi khoảng thì cân lại con cua.'),
        MoreSection(
          label: 'Cân lại',
          children: [
            QcNumberField(controller: _weight, label: 'Khối lượng cân lại', unit: 'g', onChanged: (_) => setState(() {})),
            if (!weightOk) const QcNote('Khối lượng phải từ 30 đến 1.500 g.', color: AppColors.danger),
            const SizedBox(height: 10),
            QcNumberField(
              controller: _length,
              label: 'Dài mai đo lại',
              unit: 'cm',
              helper: 'Bỏ trống: dùng số đã đo',
              onChanged: (_) => setState(() {}),
            ),
            if (!lengthOk) const QcNote('Chiều dài mai phải từ 3 đến 20 cm.', color: AppColors.danger),
          ],
        ),
        if (!same && isSubstandardSpec(reweighed ? null : d.finalSize, grade)) ...[
          const SizedBox(height: 12),
          const QcNote('Cua dưới chuẩn, rời quy cách đặt trước.', color: AppColors.accentText),
        ],
        if (!roeProminent)
          MoreSection(
            label: 'Phán quyết gạch (tuỳ chọn)',
            children: [_RoeSection(value: _roe, required: false, onChanged: onRoeChanged)],
          ),
        const SizedBox(height: 12),
        QcTextField(controller: _reason, label: 'Lý do', onChanged: (_) => setState(() {})),
        const SizedBox(height: 12),
        PhotoField(photo: _photo, label: 'Chụp ảnh căn cứ', onChanged: (p) => setState(() => _photo = p)),
      ],
    );
  }
}
