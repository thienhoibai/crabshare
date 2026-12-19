import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/api/api_client.dart';
import '../../core/api/json.dart';
import '../../core/format/dates.dart';
import '../../shared/status_labels.dart';
import '../../shared/widgets/app_parts.dart';
import '../../shared/widgets/app_ui.dart';

class _RuleItem {
  const _RuleItem({
    required this.ruleKind,
    required this.metric,
    required this.resultLabel,
    this.lowerBound,
    this.upperBound,
    this.boundary,
    this.unit,
  });

  final String ruleKind;
  final String metric;
  final String resultLabel;
  final double? lowerBound;
  final double? upperBound;
  final String? boundary;
  final String? unit;

  factory _RuleItem.fromJson(Json j) => _RuleItem(
    ruleKind: str(j, 'ruleKind'),
    metric: str(j, 'metric'),
    resultLabel: str(j, 'resultLabel'),
    lowerBound: doubleOrNull(j, 'lowerBound'),
    upperBound: doubleOrNull(j, 'upperBound'),
    boundary: strOrNull(j, 'boundary'),
    unit: strOrNull(j, 'unit'),
  );

  String rangeText() {
    final lowerIn =
        boundary == 'LowerInclusive' || boundary == 'BothInclusive';
    final upperIn =
        boundary == 'UpperInclusive' || boundary == 'BothInclusive';
    final u = (unit ?? '').isNotEmpty ? ' $unit' : '';
    String numFmt(double v) =>
        v == v.roundToDouble() ? '${v.round()}' : '$v';
    if (lowerBound != null && upperBound != null) {
      return '${lowerIn ? 'từ' : 'trên'} ${numFmt(lowerBound!)} ${upperIn ? 'đến' : 'tới dưới'} ${numFmt(upperBound!)}$u';
    }
    if (lowerBound != null) return '${lowerIn ? '≥' : '>'} ${numFmt(lowerBound!)}$u';
    if (upperBound != null) return '${upperIn ? '≤' : '<'} ${numFmt(upperBound!)}$u';
    return 'Theo ghi chú';
  }
}

class _RuleSet {
  const _RuleSet({
    required this.crabType,
    required this.versionNo,
    required this.status,
    required this.nearThresholdPct,
    required this.effectiveFrom,
    required this.rules,
  });

  final String crabType;
  final int versionNo;
  final String status;
  final double nearThresholdPct;
  final DateTime effectiveFrom;
  final List<_RuleItem> rules;

  factory _RuleSet.fromJson(Json j) => _RuleSet(
    crabType: str(j, 'crabType'),
    versionNo: intOf(j, 'versionNo'),
    status: str(j, 'status'),
    nearThresholdPct: doubleOf(j, 'nearThresholdPct'),
    effectiveFrom: dateOf(j, 'effectiveFrom'),
    rules: [for (final r in asJsonList(j['rules'])) _RuleItem.fromJson(r)],
  );
}

class _Standard {
  const _Standard({
    required this.standardCode,
    required this.issuer,
    required this.effectiveFrom,
    required this.ruleSets,
  });

  final String standardCode;
  final String issuer;
  final DateTime effectiveFrom;
  final List<_RuleSet> ruleSets;

  factory _Standard.fromJson(Json j) => _Standard(
    standardCode: str(j, 'standardCode'),
    issuer: str(j, 'issuer'),
    effectiveFrom: dateOf(j, 'effectiveFrom'),
    ruleSets: [
      for (final s in asJsonList(j['ruleSets'])) _RuleSet.fromJson(s),
    ],
  );
}

final gradingStandardsListProvider = FutureProvider.autoDispose<List<_Standard>>((
  ref,
) async {
  final list = await ref.watch(dioProvider).getList('/api/grading/standards');
  return [for (final item in list) _Standard.fromJson(item)];
}, retry: (_, _) => null);

/// Màn tra cứu Chuẩn phân hạng cua (`GET /api/grading/standards`) dùng chung cho Công khai & Kiểm phẩm.
class GradingStandardsPage extends ConsumerWidget {
  const GradingStandardsPage({super.key});

  static const _kindOrder = ['Size', 'PhysicalFactor', 'Sensory', 'Exclusion'];

  String _resultText(String code) =>
      ['M', 'L', 'XL', 'XXL', 'OUT'].contains(code)
      ? statusLabel('sizeCode', code)
      : statusLabel('gradeCode', code);

  @override
  Widget build(BuildContext context, WidgetRef ref) {
    final palette = AppPalette.of(context);
    final standardsAsync = ref.watch(gradingStandardsListProvider);

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<_Standard>>(
          value: standardsAsync,
          onRefresh: () => ref.refresh(gradingStandardsListProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Chuẩn phân hạng cua'),
          ),
          data: (list) => list.isEmpty
              ? ListView(
                  padding: const EdgeInsets.all(20),
                  children: const [
                    EmptyState(
                      icon: Icons.rule_rounded,
                      title: 'Chưa có chuẩn phân hạng công bố',
                    ),
                  ],
                )
              : ListView(
                  padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
                  children: [
                    for (final std in list) ...[
                      Text(
                        'Tham chiếu ${std.standardCode} · ${std.issuer} · từ ${formatDate(std.effectiveFrom)}',
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                      const SizedBox(height: 10),
                      for (final set in std.ruleSets) ...[
                        AppCard(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Row(
                                children: [
                                  Expanded(
                                    child: Text(
                                      statusLabel('crabType', set.crabType),
                                      style: Theme.of(
                                        context,
                                      ).textTheme.titleMedium,
                                    ),
                                  ),
                                  StatusPill(kind: 'ruleSet', value: set.status),
                                ],
                              ),
                              const SizedBox(height: 4),
                              Text(
                                'Phiên bản ${set.versionNo} · cảnh báo sát ngưỡng ${set.nearThresholdPct.toStringAsFixed(0)}%',
                                style: Theme.of(context).textTheme.bodySmall,
                              ),
                              const SizedBox(height: 12),
                              for (final kind in _kindOrder)
                                if (set.rules.any((r) => r.ruleKind == kind)) ...[
                                  Text(
                                    statusLabel('ruleKind', kind),
                                    style: TextStyle(
                                      fontSize: 12.5,
                                      fontWeight: FontWeight.w700,
                                      color: palette.accentText,
                                    ),
                                  ),
                                  const SizedBox(height: 6),
                                  for (final r
                                      in set.rules.where((x) => x.ruleKind == kind))
                                    Padding(
                                      padding: const EdgeInsets.only(bottom: 6),
                                      child: Row(
                                        children: [
                                          Expanded(
                                            flex: 5,
                                            child: Text(
                                              statusLabel('metric', r.metric),
                                              style: const TextStyle(
                                                fontSize: 13.5,
                                              ),
                                            ),
                                          ),
                                          Expanded(
                                            flex: 4,
                                            child: Text(
                                              r.rangeText(),
                                              style: TextStyle(
                                                fontSize: 13,
                                                color: palette.inkMuted,
                                              ),
                                            ),
                                          ),
                                          Container(
                                            padding: const EdgeInsets.symmetric(
                                              horizontal: 8,
                                              vertical: 3,
                                            ),
                                            decoration: BoxDecoration(
                                              color: r.resultLabel == 'REJECT' ||
                                                      r.resultLabel == 'OUT'
                                                  ? palette.danger.withValues(
                                                      alpha: 0.12,
                                                    )
                                                  : palette.surfaceMuted,
                                              borderRadius:
                                                  BorderRadius.circular(99),
                                            ),
                                            child: Text(
                                              _resultText(r.resultLabel),
                                              style: TextStyle(
                                                fontSize: 11.5,
                                                fontWeight: FontWeight.w700,
                                                color: r.resultLabel == 'REJECT' ||
                                                        r.resultLabel == 'OUT'
                                                    ? palette.danger
                                                    : palette.ink,
                                              ),
                                            ),
                                          ),
                                        ],
                                      ),
                                    ),
                                  const SizedBox(height: 8),
                                ],
                            ],
                          ),
                        ),
                        const SizedBox(height: 12),
                      ],
                    ],
                  ],
                ),
        ),
      ),
    );
  }
}
