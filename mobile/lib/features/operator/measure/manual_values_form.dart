import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import 'measure_models.dart';
import 'measure_repository.dart';
import 'work_common.dart';

/// Nhập số đo tay: lượt đo tay cần khối lượng cân tay trước; lượt đo bằng trạm chỉ bổ sung số thước kẹp.
/// Số đo gửi kèm phiên bản đề xuất đang xem; bản đó đổi ở nơi khác thì khoá lưu cho tới khi người nhập xem bản mới.
class ManualValuesForm extends ConsumerStatefulWidget {
  const ManualValuesForm({
    super.key,
    required this.session,
    required this.roe,
    required this.primary,
    required this.onSaved,
    required this.onViewLatest,
    this.decision,
    this.lengthOnly = false,
  });

  final MeasureSession session;

  /// Đề xuất của lượt đo theo lần tải mới nhất.
  final GradeDecision? decision;

  /// Đã chuyển người kiểm thứ hai mà còn thiếu chiều dài mai: chỉ ghi được đúng số đó.
  final bool lengthOnly;
  final VoidCallback onViewLatest;

  /// Cua gạch cần thêm dải mép khi soi đỏ.
  final bool roe;

  /// Nút chính của màn (lượt đo tay đang chờ số đo) hay nút phụ trong phần gấp lại.
  final bool primary;
  final ValueChanged<SessionDetail> onSaved;

  @override
  ConsumerState<ManualValuesForm> createState() => _ManualValuesFormState();
}

class _ManualValuesFormState extends ConsumerState<ManualValuesForm> {
  final _weight = TextEditingController();
  final _length = TextEditingController();
  final _band = TextEditingController();
  bool _busy = false;
  String? _error;

  /// Đề xuất đang xem lúc bắt đầu gõ.
  GradeDecision? _seen;
  bool _typing = false;

  /// Máy chủ đã từ chối vì bản đã đổi.
  bool _refused = false;

  @override
  void dispose() {
    _weight.dispose();
    _length.dispose();
    _band.dispose();
    super.dispose();
  }

  bool get _manual => widget.session.isManual;
  bool get _needWeight => _manual && widget.session.status == 'Open';

  // Đang gửi thì bản mới chính là số của mình.
  bool get _conflicted => _refused || (_typing && !_busy && _seen?.decisionNo != widget.decision?.decisionNo);

  ManualValues get _values {
    final seen = _typing ? _seen : widget.decision;
    return ManualValues(
      weightG: _manual && !widget.lengthOnly ? parseDecimal(_weight.text) : null,
      carapaceLengthCm: parseDecimal(_length.text),
      edgeBandMm: widget.roe && !widget.lengthOnly ? parseDecimal(_band.text) : null,
      expectedDecisionNo: seen?.decisionNo,
      expectedVersionNo: seen?.versionNo,
    );
  }

  bool get _valid => !_values.isEmpty && (!_needWeight || _values.weightG != null);

  Future<void> _save() async {
    if (_busy || _conflicted || !_valid) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final detail = await ref.read(measureRepositoryProvider).recordValues(widget.session.sessionNo, _values);
      if (!mounted) return;
      _weight.clear();
      _length.clear();
      _band.clear();
      setState(() {
        _busy = false;
        _typing = false;
      });
      widget.onSaved(detail);
    } catch (error) {
      if (mounted) {
        setState(() {
          _busy = false;
          _refused = isConflict(error);
          _error = workError(error);
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    void changed(String _) => setState(() {
      if (!_typing) {
        _typing = true;
        _seen = widget.decision;
      }
    });
    final label = Text(_busy ? 'Đang ghi…' : 'Ghi số đo');
    final conflicted = _conflicted;
    final onPressed = _busy || conflicted || !_valid ? null : _save;
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (widget.lengthOnly) ...[
          const Text('Thiếu chiều dài mai. Chỉ bổ sung đúng số này; khối lượng và lý do giữ lại được giữ nguyên.'),
          const SizedBox(height: 10),
        ],
        if (_manual && !widget.lengthOnly) ...[
          WorkNumberField(controller: _weight, label: 'Khối lượng cân tay', unit: 'g', enabled: !_busy, onChanged: changed),
          const SizedBox(height: 10),
        ],
        WorkNumberField(controller: _length, label: 'Chiều dài mai', unit: 'cm', enabled: !_busy, onChanged: changed),
        if (widget.roe && !widget.lengthOnly) ...[
          const SizedBox(height: 10),
          WorkNumberField(controller: _band, label: 'Dải mép khi soi đỏ', unit: 'mm', enabled: !_busy, onChanged: changed),
        ],
        if (conflicted) ...[
          const SizedBox(height: 8),
          Text(_refused ? _error ?? measurementConflict : measurementConflict, style: const TextStyle(color: AppColors.danger)),
          TextButton(onPressed: widget.onViewLatest, child: const Text('Xem bản mới')),
        ] else if (_error != null) ...[
          const SizedBox(height: 8),
          Text(_error!, style: const TextStyle(color: AppColors.danger)),
        ],
        const SizedBox(height: 12),
        widget.primary
            ? FilledButton(onPressed: onPressed, child: label)
            : OutlinedButton(
                style: OutlinedButton.styleFrom(minimumSize: const Size.fromHeight(50)),
                onPressed: onPressed,
                child: label,
              ),
      ],
    );
  }
}
