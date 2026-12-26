import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/care_log_repository.dart';
import 'log_numbers.dart';

/// Ghi nhật ký chăm sóc hôm nay cho một Lô dựa trên GET /api/batches/{code}/production-logs/preview:
/// - Chỉ số nước hợp lệ từ cảm biến chỉ đọc, không cho sửa tay.
/// - Thức ăn mặc định xác nhận theo định mức ngày ("Plan"); bật "Thực tế khác định mức" mới mở ô nhập kg (cho phép 0 kg).
/// - Khi thiếu cảm biến hoặc thiếu định mức thì chỉ mở đúng ô cần nhập tay.
class DailyLogFormPage extends ConsumerStatefulWidget {
  const DailyLogFormPage({super.key, this.initialBatchCode});
  final String? initialBatchCode;

  @override
  ConsumerState<DailyLogFormPage> createState() => _DailyLogFormPageState();
}

class _DailyLogFormPageState extends ConsumerState<DailyLogFormPage> {
  final _form = GlobalKey<FormState>();

  /// Lô người dùng tự chọn; null thì lấy Lô mở sẵn, rồi tới Lô đầu tiên chưa ghi hôm nay.
  String? _picked;

  /// Giá trị người dùng gõ cho các ô thủ công.
  final _typed = <String, String>{};
  bool _useActualFeed = false;
  String _note = '';
  bool _saving = false;
  String? _error;

  String _text(String field) => _typed[field] ?? '';

  Future<void> _save(String batchCode, CareLogPreview preview) async {
    if (_saving || !(_form.currentState?.validate() ?? false)) return;
    final usePlan = preview.hasPlan && !_useActualFeed;
    setState(() {
      _saving = true;
      _error = null;
    });
    try {
      await ref
          .read(careLogActionsProvider)
          .submit(
            DailyLogInput(
              batchCode: batchCode,
              feedMode: usePlan ? 'Plan' : 'Actual',
              feedKg: usePlan ? null : parseDecimal(_text('feedKg')),
              ph: preview.ph.locked ? null : parseDecimal(_text('ph')),
              waterTempC: preview.waterTempC.locked ? null : parseDecimal(_text('waterTempC')),
              salinityPpt: preview.salinityPpt.locked ? null : parseDecimal(_text('salinityPpt')),
              phReadingId: preview.ph.locked ? preview.ph.readingId : null,
              waterTempReadingId: preview.waterTempC.locked ? preview.waterTempC.readingId : null,
              salinityReadingId: preview.salinityPpt.locked ? preview.salinityPpt.readingId : null,
              note: _note.trim().isEmpty ? null : _note.trim(),
            ),
          );
      if (!mounted) return;
      showAppToast(context, 'Đã xác nhận chăm sóc Lô $batchCode.');
      final navigator = Navigator.of(context);
      if (navigator.canPop()) {
        navigator.pop();
      } else {
        context.go(Routes.operatorToday);
      }
    } catch (error) {
      if (mounted) {
        setState(() {
          _saving = false;
          _error = apiErrorMessage(error);
        });
        // Số đo cảm biến hoặc định mức có thể đã đổi (409): tải lại preview và danh sách Lô.
        ref.invalidate(careLogPreviewProvider(batchCode));
        ref.invalidate(careBatchesProvider);
      }
    }
  }

  @override
  Widget build(BuildContext context) {
    final batchesState = ref.watch(careBatchesProvider);
    final batches = [...?batchesState.value].where((b) => b.recordable).toList();
    CareBatch? byCode(String? code) => batches.where((b) => b.code == code).firstOrNull;
    final selected = byCode(_picked) ?? byCode(widget.initialBatchCode) ?? batches.where((b) => !b.loggedToday).firstOrNull ?? batches.firstOrNull;
    final previewState = selected == null ? null : ref.watch(careLogPreviewProvider(selected.code));
    final preview = previewState?.value;

    Widget manualNumber(String field, String label, String unit, {double min = 0, required double max, int digits = 1, String? helper, bool autofocus = false}) =>
        KeyedSubtree(
          key: ValueKey('$field-${selected?.code}'),
          child: TextFormField(
            key: ValueKey('log-$field'),
            initialValue: _text(field),
            enabled: !_saving,
            autofocus: autofocus,
            keyboardType: const TextInputType.numberWithOptions(decimal: true),
            onChanged: (value) => setState(() => _typed[field] = value),
            validator: (text) => validateLogNumber(text, min: min, max: max, digits: digits),
            decoration: InputDecoration(
              labelText: label,
              suffixText: unit.isEmpty ? null : unit,
              helperText: helper,
              helperMaxLines: 2,
              errorMaxLines: 3,
            ),
          ),
        );

    Widget waterMetric(String field, String label, String unit, WaterMetricPreview metric, {required double max}) {
      if (metric.locked) {
        final sourceLabel = metric.deviceSource == 'Simulated' ? 'Cảm biến giả lập' : 'Cảm biến';
        final valueText = metric.value == null ? '—' : '${formatLogNumber(metric.value)}${unit.isEmpty ? '' : ' $unit'}';
        final meta = [
          if ((metric.deviceCode ?? '').isNotEmpty) metric.deviceCode!,
          if (metric.measuredAt != null) '${formatTime(metric.measuredAt!)} ${formatDayMonth(metric.measuredAt!)}',
        ].join(' · ');
        return Padding(
          key: ValueKey('locked-$field'),
          padding: const EdgeInsets.only(bottom: 10),
          child: AppCard(
            child: Row(
              children: [
                Expanded(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(label, style: Theme.of(context).textTheme.bodySmall),
                      const SizedBox(height: 2),
                      Text(valueText, style: Theme.of(context).textTheme.titleMedium),
                      if (meta.isNotEmpty) Text(meta, style: Theme.of(context).textTheme.bodySmall),
                    ],
                  ),
                ),
                const SizedBox(width: 8),
                InfoChip(label: sourceLabel, background: AppColors.accentSoft, foreground: AppColors.accentText),
              ],
            ),
          ),
        );
      }
      return Padding(
        padding: const EdgeInsets.only(bottom: 14),
        child: manualNumber(
          field,
          '$label (đo thủ công)',
          unit,
          max: max,
          helper: metric.missingReason ?? 'Chưa có số đo cảm biến hợp lệ trong ngày.',
        ),
      );
    }

    return Scaffold(
      body: SafeArea(
        child: Form(
          key: _form,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: 'Nhật ký hôm nay',
                trailing: Semantics(
                  label: 'Các bản đã ghi',
                  child: CircleIconButton(icon: Icons.history_rounded, onTap: () => context.push(Routes.operatorLogs)),
                ),
              ),
              const SizedBox(height: 16),
              if (batchesState.isLoading && !batchesState.hasValue) const LoadingSkeleton(rows: 1),
              if (batchesState.hasError && !batchesState.isLoading)
                ErrorView(message: apiErrorMessage(batchesState.error!), onRetry: () => ref.invalidate(careBatchesProvider)),
              if (batchesState.hasValue && batches.isEmpty) const EmptyState(icon: Icons.edit_note_rounded, title: 'Chưa có Lô nào đang lưu nuôi'),
              if (batches.length > 1) ...[
                Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    for (final b in batches)
                      ChoiceChip(
                        label: Text(b.code),
                        avatar: b.loggedToday ? const Icon(Icons.check_rounded, size: 16, color: AppColors.success) : null,
                        selected: b.code == selected?.code,
                        showCheckmark: false,
                        onSelected: _saving
                            ? null
                            : (_) => setState(() {
                                _picked = b.code;
                                _typed.clear();
                                _useActualFeed = false;
                                _error = null;
                              }),
                      ),
                  ],
                ),
                const SizedBox(height: 12),
              ],
              if (selected != null) ...[
                Text(
                  [selected.title, if (selected.dayOfCycle != null) 'ngày nuôi ${selected.dayOfCycle}/${selected.cycleDays}'].join(' · '),
                  style: Theme.of(context).textTheme.bodySmall,
                ),
                const SizedBox(height: 18),
                if (selected.loggedToday || preview?.alreadyLogged == true)
                  _LoggedToday(log: preview?.existingLog ?? selected.latestLog)
                else if (previewState != null && previewState.isLoading && !previewState.hasValue)
                  const LoadingSkeleton(rows: 2)
                else if (previewState != null && previewState.hasError && !previewState.hasValue)
                  ErrorView(message: apiErrorMessage(previewState.error!), onRetry: () => ref.invalidate(careLogPreviewProvider(selected.code)))
                else if (preview != null) ...[
                  waterMetric('ph', 'pH', '', preview.ph, max: 14),
                  waterMetric('waterTempC', 'Nhiệt độ', '°C', preview.waterTempC, max: 999.9),
                  waterMetric('salinityPpt', 'Độ mặn', '‰', preview.salinityPpt, max: 999.9),
                  const SizedBox(height: 6),
                  if (preview.hasPlan) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            'Đã cho ăn theo định mức: ${formatLogNumber(preview.plannedFeedKg, digits: 3)} kg',
                            style: Theme.of(context).textTheme.titleMedium,
                          ),
                          if ((preview.feedPlanNote ?? '').isNotEmpty) ...[
                            const SizedBox(height: 4),
                            Text(preview.feedPlanNote!, style: Theme.of(context).textTheme.bodySmall),
                          ],
                          const SizedBox(height: 4),
                          CheckboxListTile(
                            key: const ValueKey('toggle-actual-feed'),
                            value: _useActualFeed,
                            contentPadding: EdgeInsets.zero,
                            controlAffinity: ListTileControlAffinity.leading,
                            title: const Text('Thực tế khác định mức'),
                            onChanged: _saving
                                ? null
                                : (checked) => setState(() {
                                    _useActualFeed = checked ?? false;
                                    if (!_useActualFeed) _typed.remove('feedKg');
                                  }),
                          ),
                          if (_useActualFeed) ...[
                            const SizedBox(height: 8),
                            manualNumber(
                              'feedKg',
                              'Lượng thức ăn thực tế',
                              'kg',
                              max: 999999999.999,
                              digits: 3,
                              helper: 'Nhập 0 nếu hôm nay không cho ăn.',
                              autofocus: true,
                            ),
                          ],
                        ],
                      ),
                    ),
                  ] else ...[
                    manualNumber(
                      'feedKg',
                      'Lượng thức ăn thực tế',
                      'kg',
                      max: 999999999.999,
                      digits: 3,
                      helper: preview.feedPlanNote ?? 'Chưa có định mức — nhập lượng thức ăn thực tế.',
                      autofocus: true,
                    ),
                  ],
                  MoreSection(
                    label: 'Ghi chú',
                    children: [
                      TextFormField(
                        key: const ValueKey('log-note'),
                        initialValue: _note,
                        enabled: !_saving,
                        maxLines: 3,
                        maxLength: 500,
                        onChanged: (value) => _note = value,
                        decoration: const InputDecoration(hintText: 'Thay nước, vệ sinh hộp, cua bỏ ăn…'),
                      ),
                    ],
                  ),
                  if (_error != null)
                    Padding(
                      padding: const EdgeInsets.only(bottom: 12),
                      child: Text(_error!, style: const TextStyle(color: AppColors.danger)),
                    ),
                  const SizedBox(height: 8),
                  FilledButton(
                    key: const ValueKey('save-log'),
                    onPressed: _saving || !preview.canRecord ? null : () => _save(selected.code, preview),
                    child: Text(_saving ? 'Đang lưu…' : 'Xác nhận chăm sóc'),
                  ),
                ],
              ],
            ],
          ),
        ),
      ),
    );
  }
}

/// Lô đã có nhật ký hôm nay: hiện lại bốn số vừa ghi thay cho form.
class _LoggedToday extends StatelessWidget {
  const _LoggedToday({required this.log});
  final DailyLog? log;

  @override
  Widget build(BuildContext context) => AppCard(
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            const Icon(Icons.check_circle_outline_rounded, color: AppColors.success),
            const SizedBox(width: 8),
            Expanded(child: Text('Hôm nay đã ghi nhật ký', style: Theme.of(context).textTheme.titleMedium)),
          ],
        ),
        if (log != null) ...[
          const SizedBox(height: 10),
          MetricRow(
            metrics: [
              Metric('kg thức ăn', formatLogNumber(log!.feedKg, digits: 3), color: AppColors.success),
              Metric('pH', formatLogNumber(log!.ph)),
              Metric('°C', formatLogNumber(log!.waterTempC), color: AppColors.danger),
              Metric('‰', formatLogNumber(log!.salinityPpt), color: AppColors.info),
            ],
          ),
        ],
      ],
    ),
  );
}
