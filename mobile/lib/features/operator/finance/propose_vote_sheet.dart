import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/survival.dart';
import '../../../shared/widgets/app_parts.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Hộp người nuôi đề nghị một cuộc biểu quyết. Đóng với `true` khi đã mở được phiếu.
///
/// Hộp tự giữ ô nhập của mình: ô chỉ được huỷ khi hộp đã đóng hẳn, không phải ngay lúc bấm gửi.
class ProposeVoteSheet extends ConsumerStatefulWidget {
  const ProposeVoteSheet({super.key, required this.batchCode, required this.batchStatus, this.survival, this.lastRejected});
  final String batchCode, batchStatus;

  /// Tình trạng tỷ lệ sống; null khi chưa tải được, lúc đó theo giai đoạn Lô.
  final SurvivalStatus? survival;

  /// Phiếu thanh lý bị bác gần nhất: mốc so sánh khi đề nghị lại.
  final OperatorDecisionItem? lastRejected;

  @override
  ConsumerState<ProposeVoteSheet> createState() => _ProposeVoteSheetState();
}

class _ProposeVoteSheetState extends ConsumerState<ProposeVoteSheet> {
  static const _liquidationStages = {'Sourcing', 'InProduction', 'Harvesting', 'Selling'};

  final _proposal = TextEditingController();
  final _hours = TextEditingController(text: '72');
  // Một khoá cho mỗi lần mở hộp: bấm gửi hai lần chỉ tạo một phiếu.
  final _requestKey = newRequestKey();
  final _openedAt = DateTime.now();
  late String _kind = _canLiquidate ? 'EarlyLiquidation' : 'SurplusSale';
  SurvivalIncident? _incident;
  bool _busy = false;
  String? _error;

  /// Máy chủ là nơi quyết định quyền đề nghị.
  bool get _canLiquidate => widget.survival?.canPropose ?? _liquidationStages.contains(widget.batchStatus);
  bool get _liquidation => _kind == 'EarlyLiquidation';
  bool get _needsIncident => _liquidation && (widget.survival?.needsNewIncident ?? false);
  int get _votingHours => int.tryParse(_hours.text.trim()) ?? 72;
  bool get _valid =>
      _proposal.text.trim().length >= 10 && _votingHours >= 1 && _votingHours <= 336 && (!_needsIncident || _incident != null);

  @override
  void dispose() {
    _proposal.dispose();
    _hours.dispose();
    super.dispose();
  }

  static String _when(DateTime? at) => at == null ? '' : '${formatDate(at)} ${formatTime(at)}';

  Future<void> _send() async {
    setState(() {
      _busy = true;
      _error = null;
    });
    final incident = _needsIncident ? _incident : null;
    try {
      await ref.read(operatorExtendedRepositoryProvider).proposeDecision(
        widget.batchCode,
        kind: _kind,
        proposal: _proposal.text.trim(),
        votingHours: _votingHours,
        incidentAlertId: incident?.kind == 'Alert' ? incident!.id : null,
        incidentEvidenceId: incident?.kind == 'Evidence' ? incident!.id : null,
        idempotencyKey: _liquidation ? _requestKey : null,
      );
      if (mounted) Navigator.of(context).pop(true);
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _busy = false;
        _error = apiErrorMessage(e);
      });
    }
  }

  /// Số liệu điền sẵn, người nuôi không phải nhập lại.
  Widget _facts(SurvivalStatus s) {
    final last = widget.lastRejected;
    final deadAtClose = last?.survival?.deadLatest;
    return KeyValueList(
      rows: [
        ('Còn sống', '${s.alive}/${s.baseCount} con (${formatCount(s.survivalPct!)}%)'),
        if (deadAtClose != null && s.dead != null)
          ('Chết thêm từ lần chốt trước', '${s.dead! > deadAtClose ? s.dead! - deadAtClose : 0} con'),
        if (last != null)
          ('Lần biểu quyết trước', '${last.decisionNo}, ${statusLabel('decision', last.status)}, ${_when(last.decidedAt ?? last.closesAt)}'),
        ('Thời điểm đề nghị', _when(_openedAt)),
      ],
    );
  }

  @override
  Widget build(BuildContext context) {
    final text = Theme.of(context).textTheme;
    final s = widget.survival;
    return SafeArea(
      child: Padding(
        padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(context).viewInsets.bottom),
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Text('Mở biểu quyết nhà đầu tư', style: text.titleLarge),
              const SizedBox(height: 10),
              Wrap(
                spacing: 8,
                children: [
                  ChoiceChip(
                    label: const Text('Thanh lý sớm'),
                    selected: _liquidation,
                    onSelected: !_canLiquidate ? null : (_) => setState(() => _kind = 'EarlyLiquidation'),
                  ),
                  ChoiceChip(
                    label: const Text('Bán phần dư'),
                    selected: _kind == 'SurplusSale',
                    onSelected: (_) => setState(() => _kind = 'SurplusSale'),
                  ),
                ],
              ),
              const SizedBox(height: 8),
              if (!_canLiquidate && s?.proposeBlockedReason != null) Text(s!.proposeBlockedReason!, style: text.bodySmall),
              if (_liquidation && s != null && s.baseCount != null && s.alive != null && s.survivalPct != null) _facts(s),
              if (_needsIncident)
                if (s!.incidents.isEmpty)
                  const Text(noNewRisk, style: TextStyle(color: AppColors.danger))
                else ...[
                  Text('Sự cố mới làm căn cứ', style: text.titleSmall),
                  for (final i in s.incidents)
                    ListTile(
                      contentPadding: EdgeInsets.zero,
                      leading: Icon(identical(_incident, i) ? Icons.radio_button_checked_rounded : Icons.radio_button_off_rounded),
                      title: Text(i.label),
                      subtitle: Text(_when(i.at)),
                      selected: identical(_incident, i),
                      onTap: () => setState(() => _incident = i),
                    ),
                ],
              const SizedBox(height: 8),
              TextField(
                controller: _proposal,
                maxLines: 3,
                maxLength: 1000,
                decoration: const InputDecoration(labelText: 'Nội dung đề xuất (tối thiểu 10 ký tự)'),
                onChanged: (_) => setState(() {}),
              ),
              const SizedBox(height: 8),
              TextField(
                controller: _hours,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(labelText: 'Thời gian biểu quyết (giờ, 1–336)'),
                onChanged: (_) => setState(() {}),
              ),
              if (_error != null) Text(_error!, style: const TextStyle(color: AppColors.danger)),
              const SizedBox(height: 12),
              FilledButton(
                onPressed: (!_valid || _busy) ? null : _send,
                child: Text(_busy ? 'Đang mở…' : 'Mở biểu quyết'),
              ),
            ],
          ),
        ),
      ),
    );
  }
}
