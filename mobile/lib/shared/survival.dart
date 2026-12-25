/// WF3: tỷ lệ sống và biểu quyết thanh lý sớm, dùng chung cho nhà đầu tư và người nuôi. Câu chữ giống bản web.
library;

import 'dart:math';

import 'package:material_ui/material_ui.dart';

import '../app/theme/app_theme.dart';
import '../core/api/json.dart';
import '../core/format/money.dart';
import 'widgets/app_parts.dart';
import 'widgets/app_ui.dart';

const noData = 'Chưa đủ dữ liệu';

const noNewRisk = 'Chưa có cua chết thêm hay sự cố mới sau lần biểu quyết trước nên chưa đề nghị lại được.';

/// Cách chốt phiếu thanh lý sớm, giống điều khoản trong hợp đồng.
const liquidationRules =
    'Một bên quá 50% vốn có quyền biểu quyết thì chốt ngay. Hết hạn mà vốn đã bỏ phiếu còn thấp thì gia hạn một lần. '
    'Sau đó bên nhiều vốn hơn thắng; hoà vốn thì xét số người, vẫn hoà thì tiếp tục nuôi. '
    'Không bỏ phiếu là chấp nhận kết quả của người đã bỏ phiếu.';

/// Câu giải thích cho phiếu đã kết thúc mà kết quả dễ bị hiểu sai.
const closeNotes = {
  'NoVotes': 'Không có phiếu hợp lệ nên đề nghị thanh lý không được thông qua. Đây không phải là nhà đầu tư đã đồng ý nuôi tiếp.',
  'NoLiveStock': 'Phiếu bị huỷ vì Lô không còn cua sống.',
};

/// Phiếu thanh lý sớm hỏi "bán ngay hay nuôi tiếp", nên hai lựa chọn phải nói rõ điều đó chứ không chỉ Đồng ý / Không đồng ý.
Map<String, String> choiceLabels(String kind) => kind == 'EarlyLiquidation'
    ? const {'Yes': 'Đồng ý thanh lý sớm', 'No': 'Tiếp tục nuôi'}
    : kind == 'SurplusSale'
    ? const {'Yes': 'Giảm giá, bán thêm trên web', 'No': 'Dừng bán, chia cua'}
    : const {'Yes': 'Đồng ý', 'No': 'Không đồng ý'};

/// Phiếu cua còn lại: không ai bỏ phiếu hay hoà thì giảm giá, nên câu giải thích khác phiếu thanh lý sớm.
const _surplusCloseNotes = {
  'NoVotes': 'Không ai bỏ phiếu nên áp dụng mặc định: giảm giá và bán thêm trên web.',
  'NoResult': 'Lô qua hạn bán mà còn cua và chưa có kết quả biểu quyết nên áp dụng mặc định: giảm giá và bán thêm trên web.',
  'SoldOut': 'Phiếu được huỷ vì cua đã bán hết trước khi chốt.',
  'Superseded': 'Phiếu cũ hỏi có cho bán ngoài web không. Hệ thống không còn bán ngoài web nên phiếu này được huỷ.',
};

String? closeNote(String kind, String? reason) => kind == 'SurplusSale' ? _surplusCloseNotes[reason] : closeNotes[reason];

/// Làm tròn xuống hai chữ số như máy chủ, để 28/40 đúng là 70% và 27/40 là 67,5%.
double survivalRate(int alive, int baseCount) => (alive * 10000 ~/ baseCount) / 100;

String aliveText(int? baseCount, int? dead) => baseCount == null || dead == null || baseCount <= 0
    ? noData
    : '${baseCount - dead}/$baseCount con còn sống (${formatCount(survivalRate(baseCount - dead, baseCount))}%)';

/// Khoá chống gửi lặp: một khoá cho mỗi lần mở hộp đề xuất.
String newRequestKey() {
  final random = Random.secure();
  return List.generate(32, (_) => random.nextInt(16).toRadixString(16)).join();
}

/// Số liệu của một phiếu thanh lý sớm: lúc mở, bây giờ (hoặc lúc chốt) và tiền của Lô.
class SurvivalVote {
  const SurvivalVote({
    required this.baseCount,
    required this.deadAtOpen,
    required this.deadLatest,
    required this.remainingDays,
    required this.disbursedCapital,
    required this.undisbursedCapital,
    required this.myCapital,
    required this.myWeightPct,
  });
  final int? baseCount, deadAtOpen, deadLatest, remainingDays, myCapital;
  final int disbursedCapital, undisbursedCapital;
  final double? myWeightPct;

  static SurvivalVote? fromJson(Object? value) => value is Json
      ? SurvivalVote(
          baseCount: intOrNull(value, 'baseCount'),
          deadAtOpen: intOrNull(value, 'deadAtOpen'),
          deadLatest: intOrNull(value, 'deadLatest'),
          remainingDays: intOrNull(value, 'remainingDays'),
          disbursedCapital: intOf(value, 'disbursedCapital'),
          undisbursedCapital: intOf(value, 'undisbursedCapital'),
          myCapital: intOrNull(value, 'myCapital'),
          myWeightPct: doubleOrNull(value, 'myWeightPct'),
        )
      : null;
}

/// Sự cố mới có thể làm căn cứ để người nuôi đề nghị lại.
class SurvivalIncident {
  const SurvivalIncident({required this.kind, required this.id, required this.label, required this.at});
  final String kind, label;
  final int id;
  final DateTime? at;

  factory SurvivalIncident.fromJson(Json j) => SurvivalIncident(
    kind: str(j, 'kind'),
    id: intOf(j, 'id'),
    label: str(j, 'label'),
    at: dateOrNull(j, 'at'),
  );
}

/// GET /api/batches/{code}/survival-status: số hiện tại của Lô, có cả khi chưa có phiếu nào.
class SurvivalStatus {
  const SurvivalStatus({
    required this.applies,
    required this.baseCount,
    required this.dead,
    required this.alive,
    required this.survivalPct,
    required this.passedThresholds,
    required this.nextThreshold,
    required this.openDecisionNo,
    required this.depleted,
    required this.canPropose,
    required this.proposeBlockedReason,
    required this.needsNewIncident,
    required this.incidents,
    required this.disbursementHold,
  });
  final bool applies, depleted, canPropose, needsNewIncident;
  final int? baseCount, dead, alive, nextThreshold;
  final double? survivalPct;
  final List<int> passedThresholds;
  final String? openDecisionNo, proposeBlockedReason, disbursementHold;
  final List<SurvivalIncident> incidents;

  factory SurvivalStatus.fromJson(Json j) => SurvivalStatus(
    applies: boolOf(j, 'applies'),
    baseCount: intOrNull(j, 'baseCount'),
    dead: intOrNull(j, 'dead'),
    alive: intOrNull(j, 'alive'),
    survivalPct: doubleOrNull(j, 'survivalPct'),
    passedThresholds: [for (final t in (j['passedThresholds'] as List?) ?? const []) (t as num).round()],
    nextThreshold: intOrNull(j, 'nextThreshold'),
    openDecisionNo: strOrNull(j, 'openDecisionNo'),
    depleted: boolOf(j, 'depleted'),
    canPropose: boolOf(j, 'canPropose'),
    proposeBlockedReason: strOrNull(j, 'proposeBlockedReason'),
    needsNewIncident: boolOf(j, 'needsNewIncident'),
    incidents: [for (final i in asJsonList(j['incidents'])) SurvivalIncident.fromJson(i)],
    disbursementHold: strOrNull(j, 'disbursementHold'),
  );

  /// Vì sao người nuôi chưa đề nghị thanh lý sớm được; null là được.
  String? get proposeBlocker => canPropose && needsNewIncident && incidents.isEmpty ? noNewRisk : proposeBlockedReason;
}

/// Khối "Tỷ lệ sống và biểu quyết". Lô không thuộc chính sách này thì không hiện gì.
class SurvivalSummaryCard extends StatelessWidget {
  const SurvivalSummaryCard({super.key, required this.status, this.forOperator = false});
  final SurvivalStatus status;
  final bool forOperator;

  @override
  Widget build(BuildContext context) {
    final s = status;
    if (!s.applies) return const SizedBox.shrink();
    final text = Theme.of(context).textTheme;
    final blocker = s.proposeBlocker;
    final base = s.baseCount, alive = s.alive, pct = s.survivalPct;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Tỷ lệ sống và biểu quyết', style: text.titleMedium),
          const SizedBox(height: 6),
          if (base == null || alive == null || pct == null)
            const Text('Đang nhận cua. Tỷ lệ sống được tính sau khi chốt số cua đã nhận.')
          else
            KeyValueList(
              rows: [
                ('Cua còn sống', '$alive/$base con'),
                ('Tỷ lệ sống', '${formatCount(pct)}%'),
                ('Đã chết', '${s.dead ?? 0} con'),
                ('Đã qua mốc', s.passedThresholds.isEmpty ? 'Chưa mốc nào' : s.passedThresholds.map((t) => '$t%').join(', ')),
                ('Mốc tự mở phiếu kế tiếp', s.nextThreshold == null ? 'Đã dùng hết mốc tự động' : '${s.nextThreshold}%'),
                if (forOperator) ('Đề nghị thanh lý sớm', blocker == null ? 'Được đề nghị' : 'Chưa được đề nghị'),
              ],
            ),
          if (s.depleted) ...[
            const SizedBox(height: 8),
            const Text(
              'Lô không còn cua sống. Trại đã dừng nuôi, không mở phiếu bán cua; Lô chờ đối soát tổn thất.',
              style: TextStyle(color: AppColors.danger),
            ),
          ],
          if (s.openDecisionNo != null) ...[
            const SizedBox(height: 8),
            Text('Đang có phiếu biểu quyết mở (${s.openDecisionNo}).', style: text.bodySmall),
          ],
          if (s.disbursementHold != null) ...[
            const SizedBox(height: 8),
            Text('Tạm giữ giải ngân: ${s.disbursementHold}', style: TextStyle(color: AppPalette.of(context).warning)),
          ],
          if (forOperator && blocker != null && s.openDecisionNo == null && !s.depleted) ...[
            const SizedBox(height: 8),
            Text(blocker, style: text.bodySmall),
          ],
        ],
      ),
    );
  }
}
