import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/capture/captured_photo.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/incoming_repository.dart';
import '../data/qc_models.dart';
import '../data/qc_repository.dart';
import '../widgets/qc_parts.dart';

/// Năm điều kiện kiểm của một con cua, mặc định đạt. ok: chữ khi đạt, bad: chữ khi không đạt.
const _checkDefs = [
  (key: 'speciesOk', ok: 'Đúng loài', bad: 'Sai loài'),
  (key: 'alive', ok: 'Còn sống', bad: 'Đã chết'),
  (key: 'healthy', ok: 'Khoẻ', bad: 'Yếu'),
  (key: 'twoClaws', ok: 'Đủ hai càng', bad: 'Thiếu càng'),
  (key: 'foodSafe', ok: 'An toàn thực phẩm', bad: 'Mất an toàn thực phẩm'),
];

Map<String, bool> _allPass() => {for (final c in _checkDefs) c.key: true};

/// Ô kiểm nhanh từng con: nhập khối lượng rồi bấm Ghi. Giới tính và độ trưởng thành lấy mặc định theo loại cua của Lô
/// và giữ cho con sau; bấm vào điều kiện nào thì điều kiện đó thành không đạt. Con bị loại hỏi lại một lần.
class CrabForm extends ConsumerStatefulWidget {
  const CrabForm({
    super.key,
    required this.receiptNo,
    required this.index,
    required this.left,
    required this.crabType,
    this.batchCode,
    this.lotCode,
    this.minWeightG,
    this.maxWeightG,
    this.isV2 = false,
  });
  final String receiptNo;

  /// Số thứ tự của con sắp kiểm.
  final int index;

  /// Số con còn phải kiểm; bằng 0 thì chỉ còn dòng kết quả của con vừa ghi.
  final int left;

  /// Loại cua của Lô, quyết định giới tính và độ trưởng thành mặc định.
  final String crabType;
  final String? batchCode;
  final String? lotCode;
  final int? minWeightG;
  final int? maxWeightG;
  final bool isV2;

  @override
  ConsumerState<CrabForm> createState() => _CrabFormState();
}

class _CrabFormState extends ConsumerState<CrabForm> {
  final _weight = TextEditingController();
  final _tareWeight = TextEditingController();
  final _species = TextEditingController(text: 'Scylla paramamosain');
  final _scaleReason = TextEditingController();
  final _note = TextEditingController();
  final _focus = FocusNode();
  var _checks = _allPass();
  String? _sex;
  String? _maturity;
  String? _weightToken;
  CapturedPhoto? _scalePhoto;
  int? _replacesInspectionId;
  bool _capturingScale = false;
  bool _busy = false;
  String? _error;
  InspectionResult? _last;

  @override
  void dispose() {
    _weight.dispose();
    _tareWeight.dispose();
    _species.dispose();
    _scaleReason.dispose();
    _note.dispose();
    _focus.dispose();
    super.dispose();
  }

  Future<void> _captureFromScale() async {
    if (_capturingScale || _busy) return;
    setState(() {
      _capturingScale = true;
      _error = null;
    });
    try {
      final res = await ref
          .read(incomingRepositoryProvider)
          .captureWeight(widget.receiptNo);
      if (!mounted) return;
      _weight.text = res.weightG.toStringAsFixed(1);
      setState(() {
        _weightToken = res.weightReadingToken;
        _capturingScale = false;
      });
    } catch (error) {
      if (mounted) {
        setState(() {
          _error = qcErrorMessage(error);
          _capturingScale = false;
        });
      }
    }
  }

  Future<void> _save() async {
    final usual = expectedFor(widget.crabType);
    final sex = _sex ?? usual.sex;
    final maturity = _maturity ?? usual.maturity;
    final weight = parseDecimal(_weight.text);
    final tare = parseDecimal(_tareWeight.text);
    final tareInvalid = tare != null && tare > 0 && (weight == null || tare >= weight);
    final netWeight = (weight != null && tare != null && tare > 0)
        ? ((weight - tare) * 10).roundToDouble() / 10
        : weight;
    if (_busy || tareInvalid || netWeight == null || netWeight < 1 || netWeight > 5000 || _species.text.trim().isEmpty) return;
    final fails = [
      for (final c in _checkDefs)
        if (!_checks[c.key]!) c.bad.toLowerCase(),
      if (usual.strict && (sex != usual.sex || maturity != usual.maturity)) 'không đúng loại cua của Lô',
      if (widget.minWeightG != null && netWeight < widget.minWeightG!) 'khối lượng dưới ngưỡng ${widget.minWeightG} g',
      if (widget.maxWeightG != null && netWeight > widget.maxWeightG!) 'khối lượng vượt ngưỡng ${widget.maxWeightG} g',
    ];
    // Con đạt ghi ngay để kiểm nhanh; con bị loại hỏi lại một lần vì ghi rồi không sửa được.
    if (fails.isNotEmpty) {
      final ok = await showConfirmSheet(
        context,
        title: 'Loại con cua này?',
        message: 'Không đạt: ${fails.join(', ')}. Ghi rồi không sửa được.',
        confirmLabel: 'Ghi: loại',
        danger: true,
      );
      if (ok == null || !mounted) return;
    }
    final needsExternalScaleProof = widget.isV2 && _weightToken == null;
    if (needsExternalScaleProof && (_scalePhoto == null || _scaleReason.text.trim().length < 3)) {
      setState(() => _error = 'Khi nhập cân ngoài, cần chụp ảnh mặt cân và ghi lý do (tối thiểu 3 ký tự).');
      return;
    }
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final incomingRepo = ref.read(incomingRepositoryProvider);
      int? scaleEvidenceId;
      if (needsExternalScaleProof && _scalePhoto != null) {
        scaleEvidenceId = await incomingRepo.uploadScaleEvidence(widget.receiptNo, _scalePhoto!);
      }
      final result = await ref
          .read(receiptProvider(widget.receiptNo).notifier)
          .inspect(
            InspectionInput(
              species: _species.text.trim(),
              sex: sex,
              maturity: maturity,
              speciesOk: _checks['speciesOk']!,
              alive: _checks['alive']!,
              healthy: _checks['healthy']!,
              twoClaws: _checks['twoClaws']!,
              foodSafe: _checks['foodSafe']!,
              weightG: weight!,
              tareWeightG: (tare != null && tare > 0) ? tare : null,
              replacesInspectionId: _replacesInspectionId,
              weightReadingToken: _weightToken,
              intakeEvidenceId: scaleEvidenceId,
              externalScaleReason: needsExternalScaleProof ? _scaleReason.text.trim() : null,
              note: _note.text.trim().isEmpty ? null : _note.text.trim(),
            ),
          );
      if (!mounted) return;
      if (result.accepted && widget.batchCode != null && widget.lotCode != null) {
        ref.invalidate(acceptedCrabsProvider((widget.batchCode!, widget.lotCode!)));
      }
      if (result.receiptCompleted) {
        ref.invalidate(batchReceiptsProvider);
        ref.invalidate(qcTasksProvider);
        showAppToast(context, 'Đã kiểm đủ số lượng và hoàn tất phiếu ${widget.receiptNo}.');
      }
      // Giữ loài, giới tính, độ trưởng thành cho con kế tiếp; xoá khối lượng, ảnh cân ngoài và ghi chú, trả các ô về "đạt".
      setState(() {
        _last = result;
        _weight.clear();
        _tareWeight.clear();
        _weightToken = null;
        _scalePhoto = null;
        _scaleReason.clear();
        _replacesInspectionId = null;
        _note.clear();
        _checks = _allPass();
        _busy = false;
      });
      _focus.requestFocus();
    } catch (error) {
      if (mounted) {
        setState(() {
          _error = qcErrorMessage(error);
          _busy = false;
        });
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final usual = expectedFor(widget.crabType);
    final sex = _sex ?? usual.sex;
    final maturity = _maturity ?? usual.maturity;
    final weight = parseDecimal(_weight.text);
    final tare = parseDecimal(_tareWeight.text);
    final tareInvalid = tare != null && tare > 0 && (weight == null || tare >= weight);
    final netWeight = (weight != null && tare != null && tare > 0)
        ? ((weight - tare) * 10).roundToDouble() / 10
        : weight;
    final needsExternalScaleProof = widget.isV2 && _weightToken == null;
    final hasScaleProof = !needsExternalScaleProof || (_scalePhoto != null && _scaleReason.text.trim().length >= 3);
    final ready = !tareInvalid && netWeight != null && netWeight >= 1 && netWeight <= 5000 && _species.text.trim().isNotEmpty && hasScaleProof;
    final rejects = _checks.containsValue(false) ||
        (usual.strict && (sex != usual.sex || maturity != usual.maturity)) ||
        (netWeight != null && ((widget.minWeightG != null && netWeight < widget.minWeightG!) || (widget.maxWeightG != null && netWeight > widget.maxWeightG!)));
    final last = _last;

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (last != null) ...[
          QcNote(
            last.accepted
                ? 'Đạt · ${formatNum(last.weightG, 1)} g · ${last.crabCode ?? ''}'
                : 'Loại · ${formatNum(last.weightG, 1)} g · ${last.rejectReason ?? ''}',
            color: last.accepted ? AppColors.success : AppColors.danger,
          ),
          if (!last.accepted && last.inspectionId != null && widget.left > 0) ...[
            const SizedBox(height: 6),
            OutlinedButton.icon(
              onPressed: () => setState(() {
                _replacesInspectionId = _replacesInspectionId == last.inspectionId ? null : last.inspectionId;
              }),
              icon: Icon(_replacesInspectionId == last.inspectionId ? Icons.close_rounded : Icons.swap_horiz_rounded, size: 18),
              label: Text(
                _replacesInspectionId == last.inspectionId
                    ? 'Huỷ đổi bù (#${last.inspectionId})'
                    : 'Kiểm con đổi ngay thay con vừa loại',
              ),
            ),
          ],
          const SizedBox(height: 10),
        ],
        if (widget.left > 0)
          AppCard(
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Con thứ ${widget.index}', style: Theme.of(context).textTheme.titleMedium),
                const SizedBox(height: 10),
                // Nút Ghi nằm ngay cạnh ô khối lượng để luôn ở phía trên bàn phím số.
                IntrinsicHeight(
                  child: Row(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Expanded(
                        child: QcNumberField(
                          controller: _weight,
                          focusNode: _focus,
                          label: 'Khối lượng',
                          unit: 'g',
                          large: true,
                          autofocus: true,
                          onChanged: (_) => setState(() {
                            _error = null;
                            _weightToken = null;
                          }),
                          onSubmitted: _save,
                        ),
                      ),
                      const SizedBox(width: 10),
                      FilledButton(
                        style: FilledButton.styleFrom(
                          minimumSize: const Size(124, 56),
                          backgroundColor: rejects ? AppColors.danger : null,
                          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(AppRadius.chip)),
                        ),
                        onPressed: ready && !_busy ? _save : null,
                        child: Text(_busy ? 'Đang ghi…' : (rejects ? 'Ghi · loại' : 'Ghi · đạt')),
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 8),
                OutlinedButton.icon(
                  onPressed: _capturingScale || _busy ? null : _captureFromScale,
                  icon: const Icon(Icons.scale_rounded, size: 18),
                  label: Text(
                    _capturingScale
                        ? 'Đang đọc cân GradeAI…'
                        : (_weightToken != null ? 'Đã gắn số cân GradeAI ✓' : 'Lấy số cân ổn định từ trạm GradeAI'),
                  ),
                ),
                const SizedBox(height: 8),
                QcNumberField(
                  controller: _tareWeight,
                  label: widget.minWeightG != null && widget.maxWeightG != null
                      ? 'Trừ dây / bì (tuỳ chọn · ngưỡng ${widget.minWeightG}–${widget.maxWeightG} g)'
                      : 'Trừ dây / bì (tuỳ chọn)',
                  unit: 'g',
                  onChanged: (_) => setState(() => _error = null),
                ),
                if (tareInvalid)
                  const Padding(
                    padding: EdgeInsets.only(top: 6),
                    child: Text('Trừ bì phải nhỏ hơn khối lượng cân.', style: TextStyle(color: AppColors.danger, fontWeight: FontWeight.w600)),
                  ),
                if (needsExternalScaleProof) ...[
                  const SizedBox(height: 10),
                  PhotoField(
                    photo: _scalePhoto,
                    label: 'Chụp ảnh cân ngoài (bắt buộc khi nhập tay)',
                    onChanged: (p) => setState(() {
                      _scalePhoto = p;
                      _error = null;
                    }),
                  ),
                  const SizedBox(height: 8),
                  QcTextField(
                    controller: _scaleReason,
                    label: 'Lý do dùng cân ngoài *',
                    maxLength: 200,
                    lines: 1,
                    onChanged: (_) => setState(() => _error = null),
                  ),
                ],
                if (_error != null)
                  Padding(
                    padding: const EdgeInsets.only(top: 10),
                    child: Text(_error!, style: const TextStyle(color: AppColors.danger, fontWeight: FontWeight.w600)),
                  ),
                const SizedBox(height: 12),
                LayoutBuilder(
                  builder: (context, box) {
                    final half = (box.maxWidth - 8) / 2;
                    return Wrap(
                      spacing: 8,
                      runSpacing: 8,
                      children: [
                        for (final (i, c) in _checkDefs.indexed)
                          SizedBox(
                            // Ô lẻ cuối cùng chiếm cả hàng.
                            width: i == _checkDefs.length - 1 && _checkDefs.length.isOdd ? box.maxWidth : half,
                            child: CheckToggle(
                              ok: _checks[c.key]!,
                              okLabel: c.ok,
                              badLabel: c.bad,
                              onTap: () => setState(() => _checks = {..._checks, c.key: !_checks[c.key]!}),
                            ),
                          ),
                      ],
                    );
                  },
                ),
                const QcLabel('Giới tính'),
                QcChoice<String>(options: statusOptions('sex'), value: sex, expand: true, onChanged: (v) => setState(() => _sex = v)),
                MoreSection(
                  label: 'Tuỳ chọn thêm',
                  children: [
                    Text('Độ trưởng thành', style: Theme.of(context).textTheme.bodySmall),
                    const SizedBox(height: 6),
                    QcChoice<String>(options: statusOptions('maturity'), value: maturity, onChanged: (v) => setState(() => _maturity = v)),
                    const SizedBox(height: 12),
                    QcTextField(controller: _species, label: 'Loài', maxLength: 60, lines: 1, onChanged: (_) => setState(() {})),
                    const SizedBox(height: 10),
                    QcTextField(controller: _note, label: 'Ghi chú', lines: 1),
                  ],
                ),
              ],
            ),
          ),
      ],
    );
  }
}
