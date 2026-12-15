import 'package:flutter/services.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_ui.dart';
import '../data/customer_models.dart';

class SplitLineSpec {
  const SplitLineSpec({
    required this.specCode,
    required this.specName,
    required this.mode,
    required this.qty,
  });

  final String specCode;
  final String specName;
  final String mode; // ByCount | ByKg
  final double qty;
}

class TrancheDraft {
  const TrancheDraft({required this.dueDate, required this.qty});

  final DateTime? dueDate;
  final Map<String, double> qty;
}

String _dateIso(DateTime d) {
  final y = d.year.toString().padLeft(4, '0');
  final m = d.month.toString().padLeft(2, '0');
  final day = d.day.toString().padLeft(2, '0');
  return '$y-$m-$day';
}

int _grams(double n) => (n * 1000).round();

List<TrancheDraft> startTrancheSplit(
  List<SplitLineSpec> lines,
  DateTime? minDate,
) {
  final baseDate = (minDate != null && minDate.isAfter(DateTime.now()))
      ? minDate
      : DateTime.now().add(const Duration(days: 3));
  final q1 = <String, double>{};
  final q2 = <String, double>{};
  for (final l in lines) {
    final first = l.mode == 'ByKg'
        ? ((l.qty / 2) * 1000).round() / 1000
        : (l.qty / 2).floorToDouble();
    final second = (_grams(l.qty) - _grams(first)) / 1000;
    if (first > 0) q1[l.specCode] = first;
    if (second > 0) q2[l.specCode] = second;
  }
  return [
    TrancheDraft(dueDate: baseDate, qty: q1),
    TrancheDraft(dueDate: baseDate.add(const Duration(days: 7)), qty: q2),
  ];
}

String? trancheSplitProblem(
  List<SplitLineSpec> lines,
  List<TrancheDraft> tranches,
  DateTime? minDate,
) {
  if (tranches.isEmpty) return 'Cần ít nhất một đợt giao.';
  for (var i = 0; i < tranches.length; i++) {
    final t = tranches[i];
    if (t.dueDate == null) return 'Chọn ngày đến hạn cho đợt ${i + 1}.';
    if (minDate != null && _dateIso(t.dueDate!).compareTo(_dateIso(minDate)) < 0) {
      return 'Đợt ${i + 1} không được trước ngày dự kiến của Lô (${formatDate(minDate)}).';
    }
    if (!lines.any((l) => (t.qty[l.specCode] ?? 0) > 0)) {
      return 'Đợt ${i + 1} chưa có quy cách nào.';
    }
  }
  for (final l in lines) {
    final sumG = tranches.fold<int>(
      0,
      (sum, t) => sum + _grams(t.qty[l.specCode] ?? 0),
    );
    if (sumG != _grams(l.qty)) {
      final totalText = l.mode == 'ByKg'
          ? formatKg(l.qty)
          : '${l.qty.round()} con';
      return 'Tổng các đợt của ${l.specName} phải bằng đúng $totalText.';
    }
  }
  return null;
}

List<Map<String, dynamic>> toTrancheRequests(
  List<SplitLineSpec> lines,
  List<TrancheDraft> tranches,
) {
  final sorted = [...tranches]
    ..sort((a, b) => _dateIso(a.dueDate!).compareTo(_dateIso(b.dueDate!)));
  return [
    for (var i = 0; i < sorted.length; i++)
      {
        'seq': i + 1,
        'dueDate': _dateIso(sorted[i].dueDate!),
        'lines': [
          for (final l in lines)
            if ((sorted[i].qty[l.specCode] ?? 0) > 0)
              l.mode == 'ByKg'
                  ? {
                      'specCode': l.specCode,
                      'qtyKg': _grams(sorted[i].qty[l.specCode]!) / 1000,
                    }
                  : {
                      'specCode': l.specCode,
                      'qtyCrabs': sorted[i].qty[l.specCode]!.round(),
                    },
        ],
      },
  ];
}

/// Mở sheet chia hoặc chỉnh các đợt giao của đơn đặt trước.
Future<List<TrancheDraft>?> showTrancheEditorSheet(
  BuildContext context, {
  required List<SplitLineSpec> lines,
  required List<TrancheDraft> initial,
  DateTime? minDate,
  String title = 'Chia đợt giao hàng',
  String confirmLabel = 'Áp dụng các đợt giao',
}) {
  return showModalBottomSheet<List<TrancheDraft>>(
    context: context,
    isScrollControlled: true,
    useSafeArea: true,
    builder: (ctx) => FractionallySizedBox(
      heightFactor: 0.88,
      child: _TrancheEditorSheetBody(
        lines: lines,
        initial: initial,
        minDate: minDate,
        title: title,
        confirmLabel: confirmLabel,
      ),
    ),
  );
}

class _TrancheEditorSheetBody extends StatefulWidget {
  const _TrancheEditorSheetBody({
    required this.lines,
    required this.initial,
    this.minDate,
    required this.title,
    required this.confirmLabel,
  });

  final List<SplitLineSpec> lines;
  final List<TrancheDraft> initial;
  final DateTime? minDate;
  final String title;
  final String confirmLabel;

  @override
  State<_TrancheEditorSheetBody> createState() =>
      _TrancheEditorSheetBodyState();
}

class _TrancheEditorSheetBodyState extends State<_TrancheEditorSheetBody> {
  late List<TrancheDraft> _tranches = [
    for (final t in widget.initial)
      TrancheDraft(dueDate: t.dueDate, qty: Map<String, double>.from(t.qty)),
  ];

  void _updateQty(int idx, String specCode, String raw) {
    final parsed = double.tryParse(raw.trim().replaceAll(',', '.')) ?? 0;
    final nextMap = Map<String, double>.from(_tranches[idx].qty);
    if (parsed <= 0) {
      nextMap.remove(specCode);
    } else {
      nextMap[specCode] = parsed;
    }
    setState(() {
      _tranches[idx] = TrancheDraft(
        dueDate: _tranches[idx].dueDate,
        qty: nextMap,
      );
    });
  }

  Future<void> _pickDate(int idx) async {
    final first = widget.minDate ?? DateTime.now();
    final current = _tranches[idx].dueDate ?? first;
    final picked = await showDatePicker(
      context: context,
      initialDate: current.isBefore(first) ? first : current,
      firstDate: first,
      lastDate: DateTime.now().add(const Duration(days: 365)),
    );
    if (picked == null || !mounted) return;
    setState(() {
      _tranches[idx] = TrancheDraft(dueDate: picked, qty: _tranches[idx].qty);
    });
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final problem = trancheSplitProblem(widget.lines, _tranches, widget.minDate);

    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(20, 14, 12, 10),
          child: Row(
            children: [
              Expanded(
                child: Text(
                  widget.title,
                  style: Theme.of(context).textTheme.titleLarge,
                ),
              ),
              IconButton(
                onPressed: () => Navigator.of(context).pop(),
                icon: const Icon(Icons.close_rounded),
              ),
            ],
          ),
        ),
        const Divider(height: 1),
        Expanded(
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 20),
            children: [
              for (var i = 0; i < _tranches.length; i++) ...[
                AppCard(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      Row(
                        children: [
                          Expanded(
                            child: Text(
                              'Đợt ${i + 1}',
                              style: Theme.of(context).textTheme.titleMedium,
                            ),
                          ),
                          if (_tranches.length > 1)
                            TextButton.icon(
                              style: TextButton.styleFrom(
                                foregroundColor: palette.danger,
                              ),
                              onPressed: () => setState(() {
                                _tranches = [
                                  for (var j = 0; j < _tranches.length; j++)
                                    if (j != i) _tranches[j],
                                ];
                              }),
                              icon: const Icon(Icons.delete_outline, size: 17),
                              label: const Text('Xoá'),
                            ),
                        ],
                      ),
                      const SizedBox(height: 8),
                      OutlinedButton.icon(
                        onPressed: () => _pickDate(i),
                        icon: const Icon(Icons.calendar_today_outlined, size: 17),
                        label: Text(
                          _tranches[i].dueDate == null
                              ? 'Chọn ngày đến hạn giao'
                              : 'Ngày giao: ${formatDate(_tranches[i].dueDate!)}',
                        ),
                      ),
                      const SizedBox(height: 10),
                      for (final l in widget.lines) ...[
                        TextFormField(
                          key: ValueKey('tranche_${i}_${l.specCode}'),
                          initialValue: (_tranches[i].qty[l.specCode] ?? 0) > 0
                              ? (l.mode == 'ByKg'
                                    ? '${_tranches[i].qty[l.specCode]}'
                                    : '${_tranches[i].qty[l.specCode]!.round()}')
                              : '',
                          keyboardType: l.mode == 'ByKg'
                              ? const TextInputType.numberWithOptions(
                                  decimal: true,
                                )
                              : TextInputType.number,
                          inputFormatters: [
                            l.mode == 'ByKg'
                                ? FilteringTextInputFormatter.allow(
                                    RegExp(r'[0-9.,]'),
                                  )
                                : FilteringTextInputFormatter.digitsOnly,
                          ],
                          decoration: InputDecoration(
                            labelText: l.specName,
                            suffixText: l.mode == 'ByKg' ? 'kg' : 'con',
                          ),
                          onChanged: (v) => _updateQty(i, l.specCode, v),
                        ),
                        const SizedBox(height: 8),
                      ],
                    ],
                  ),
                ),
                const SizedBox(height: 12),
              ],
              OutlinedButton.icon(
                onPressed: () => setState(() {
                  _tranches = [
                    ..._tranches,
                    const TrancheDraft(dueDate: null, qty: {}),
                  ];
                }),
                icon: const Icon(Icons.add_rounded),
                label: const Text('Thêm đợt giao'),
              ),
              const SizedBox(height: 12),
              Wrap(
                spacing: 8,
                runSpacing: 8,
                children: [
                  for (final l in widget.lines)
                    Builder(
                      builder: (_) {
                        final sumG = _tranches.fold<int>(
                          0,
                          (s, t) => s + _grams(t.qty[l.specCode] ?? 0),
                        );
                        final ok = sumG == _grams(l.qty);
                        final doneStr = l.mode == 'ByKg'
                            ? formatKg(sumG / 1000)
                            : '${(sumG / 1000).round()} con';
                        final totalStr = l.mode == 'ByKg'
                            ? formatKg(l.qty)
                            : '${l.qty.round()} con';
                        return InfoChip(
                          label: '${l.specCode}: $doneStr / $totalStr',
                          background: ok
                              ? palette.success.withValues(alpha: 0.12)
                              : palette.warning.withValues(alpha: 0.12),
                          foreground: ok ? palette.success : palette.warning,
                        );
                      },
                    ),
                ],
              ),
            ],
          ),
        ),
        SafeArea(
          top: false,
          child: Padding(
            padding: const EdgeInsets.fromLTRB(20, 8, 20, 14),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                if (problem != null) ...[
                  Text(
                    problem,
                    style: TextStyle(color: palette.danger, fontSize: 13),
                  ),
                  const SizedBox(height: 8),
                ],
                FilledButton(
                  style: FilledButton.styleFrom(backgroundColor: palette.accent),
                  onPressed: problem != null
                      ? null
                      : () => Navigator.of(context).pop(_tranches),
                  child: Text(widget.confirmLabel),
                ),
              ],
            ),
          ),
        ),
      ],
    );
  }
}
