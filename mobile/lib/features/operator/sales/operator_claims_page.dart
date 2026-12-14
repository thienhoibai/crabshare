import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../core/format/money.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../measure/work_common.dart';

/// Màn Khiếu nại & Trả hàng của Hộ nuôi (`/o/claims`): lọc theo trạng thái, xem ảnh & phản hồi trong hạn 48 giờ.
class OperatorClaimsPage extends ConsumerStatefulWidget {
  const OperatorClaimsPage({super.key});

  @override
  ConsumerState<OperatorClaimsPage> createState() => _OperatorClaimsPageState();
}

class _OperatorClaimsPageState extends ConsumerState<OperatorClaimsPage> {
  String _tab = 'open';

  bool _matches(OperatorClaimItem c, String tab) => switch (tab) {
    'open' => c.status == 'Open',
    'answered' => c.status == 'OperatorAccepted' || c.status == 'OperatorRejected',
    'escalated' => c.status == 'Escalated',
    'closed' => c.status == 'Accepted' || c.status == 'Rejected',
    _ => true,
  };

  Future<void> _openDetail(OperatorClaimItem claim) async {
    await showModalBottomSheet<void>(
      context: context,
      isScrollControlled: true,
      builder: (_) => _ClaimDetailSheet(claim: claim, onResponded: () => ref.invalidate(operatorClaimsProvider)),
    );
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final claimsAsync = ref.watch(operatorClaimsProvider);
    final all = claimsAsync.value ?? const <OperatorClaimItem>[];
    final openCount = all.where((c) => _matches(c, 'open')).length;
    final activeTab = (_tab == 'open' && all.isNotEmpty && openCount == 0) ? 'all' : _tab;
    final shown = [for (final c in all) if (_matches(c, activeTab)) c];

    return Scaffold(
      body: SafeArea(
        child: AsyncContent<List<OperatorClaimItem>>(
          value: claimsAsync,
          onRefresh: () => ref.refresh(operatorClaimsProvider.future),
          header: const Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 0),
            child: SubPageHeader(title: 'Khiếu nại & Trả hàng'),
          ),
          data: (_) => ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Khiếu nại & Trả hàng'),
              const SizedBox(height: 12),
              PillTabs(
                items: [
                  PillTabItem(id: 'open', label: 'Chờ phản hồi', count: openCount),
                  const PillTabItem(id: 'answered', label: 'Chờ khách'),
                  const PillTabItem(id: 'escalated', label: 'Chuyển Admin'),
                  const PillTabItem(id: 'closed', label: 'Đã chốt'),
                  PillTabItem(id: 'all', label: 'Tất cả (${all.length})'),
                ],
                selectedId: activeTab,
                onChanged: (v) => setState(() => _tab = v),
                expand: false,
              ),
              const SizedBox(height: 14),
              if (shown.isEmpty)
                const EmptyState(icon: Icons.mark_chat_read_outlined, title: 'Không có khiếu nại nào ở mục này')
              else
                for (final c in shown) ...[
                  AppCard(
                    onTap: () => _openDetail(c),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Row(
                          children: [
                            Expanded(
                              child: Text(
                                '${statusLabel('issueType', c.issueType)} · ${c.affectedCrabs ?? 0} con',
                                style: Theme.of(context).textTheme.titleMedium,
                              ),
                            ),
                            StatusPill(kind: 'claim', value: c.status),
                          ],
                        ),
                        const SizedBox(height: 4),
                        Text(
                          '${statusLabel('claimType', c.claimType)} · Đơn ${c.orderNo} · Chuyến ${c.shipmentNo}',
                          style: Theme.of(context).textTheme.bodySmall,
                        ),
                        if (c.isOpen && c.responseDueAt != null) ...[
                          const SizedBox(height: 6),
                          Text(
                            'Hạn phản hồi: ${formatDueIn(c.responseDueAt!)}',
                            style: TextStyle(
                              fontWeight: FontWeight.w700,
                              fontSize: 13,
                              color: c.responseDueAt!.isBefore(DateTime.now()) ? palette.danger : palette.warning,
                            ),
                          ),
                        ],
                      ],
                    ),
                  ),
                  const SizedBox(height: 10),
                ],
            ],
          ),
        ),
      ),
    );
  }
}

class _ClaimDetailSheet extends ConsumerStatefulWidget {
  const _ClaimDetailSheet({required this.claim, required this.onResponded});
  final OperatorClaimItem claim;
  final VoidCallback onResponded;

  @override
  ConsumerState<_ClaimDetailSheet> createState() => _ClaimDetailSheetState();
}

class _ClaimDetailSheetState extends ConsumerState<_ClaimDetailSheet> {
  bool? _accept;
  late final TextEditingController _kgCtrl = TextEditingController(
    text: widget.claim.affectedKg != null ? widget.claim.affectedKg!.toString() : '',
  );
  final TextEditingController _noteCtrl = TextEditingController();
  bool _busy = false;
  String? _error;

  @override
  void dispose() {
    _kgCtrl.dispose();
    _noteCtrl.dispose();
    super.dispose();
  }

  Future<void> _submit() async {
    if (_accept == null || _noteCtrl.text.trim().length < 3) return;
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      await ref.read(operatorExtendedRepositoryProvider).respondClaim(
        widget.claim.claimNo,
        accept: _accept!,
        response: _noteCtrl.text.trim(),
        refundKg: _accept! ? double.tryParse(_kgCtrl.text.trim().replaceAll(',', '.')) : null,
      );
      widget.onResponded();
      if (mounted) {
        Navigator.of(context).pop();
        showAppToast(context, 'Đã gửi phản hồi khiếu nại.');
      }
    } catch (e) {
      setState(() {
        _busy = false;
        _error = apiErrorMessage(e);
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    final c = widget.claim;
    final palette = AppPalette.of(context);
    final canRespond = c.isOpen && (c.responseDueAt == null || c.responseDueAt!.isAfter(DateTime.now()));

    return SafeArea(
      child: Padding(
        padding: EdgeInsets.fromLTRB(20, 14, 20, 20 + MediaQuery.of(context).viewInsets.bottom),
        child: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            crossAxisAlignment: CrossAxisAlignment.stretch,
            children: [
              Row(
                children: [
                  Expanded(child: Text('Khiếu nại ${c.claimNo}', style: Theme.of(context).textTheme.titleLarge)),
                  StatusPill(kind: 'claim', value: c.status),
                ],
              ),
              const SizedBox(height: 8),
              ClipRRect(
                borderRadius: BorderRadius.circular(14),
                child: SizedBox(
                  height: 180,
                  child: ref.watch(authImageProvider('/api/claims/${Uri.encodeComponent(c.claimNo)}/photo')).when(
                    loading: () => const Center(child: CircularProgressIndicator()),
                    error: (_, _) => const Center(child: Text('Không có ảnh hoặc không tải được ảnh')),
                    data: (bytes) => Image.memory(bytes, fit: BoxFit.cover),
                  ),
                ),
              ),
              const SizedBox(height: 10),
              Text(c.description),
              const SizedBox(height: 8),
              KeyValueList(
                rows: [
                  ('Loại sự cố', statusLabel('issueType', c.issueType)),
                  ('Quy cách', specLabel(c.specCode)),
                  ('Bị ảnh hưởng', [if (c.affectedCrabs != null) '${c.affectedCrabs} con', if (c.affectedKg != null) formatNumber(c.affectedKg, 'kg')].join(' · ')),
                  if (c.refundAmount != null) ('Tiền hoàn', formatVnd(c.refundAmount!)),
                  if (c.operatorResponse != null) ('Phản hồi của bạn', c.operatorResponse!),
                  if (c.adminDecision != null) ('Admin quyết định', c.adminDecision!),
                ],
              ),
              if (canRespond) ...[
                const Divider(),
                Text('Phản hồi khiếu nại', style: Theme.of(context).textTheme.titleMedium),
                const SizedBox(height: 8),
                Row(
                  children: [
                    Expanded(
                      child: ChoiceChip(
                        label: const Text('Chấp nhận hoàn'),
                        selected: _accept == true,
                        onSelected: (_) => setState(() => _accept = true),
                      ),
                    ),
                    const SizedBox(width: 8),
                    Expanded(
                      child: ChoiceChip(
                        label: const Text('Từ chối'),
                        selected: _accept == false,
                        onSelected: (_) => setState(() => _accept = false),
                      ),
                    ),
                  ],
                ),
                if (_accept == true) ...[
                  const SizedBox(height: 8),
                  TextField(
                    controller: _kgCtrl,
                    keyboardType: const TextInputType.numberWithOptions(decimal: true),
                    decoration: const InputDecoration(labelText: 'Số kg hoàn (để trống = theo khách khai)', suffixText: 'kg'),
                  ),
                ],
                const SizedBox(height: 8),
                TextField(
                  controller: _noteCtrl,
                  maxLines: 3,
                  maxLength: 500,
                  decoration: const InputDecoration(labelText: 'Nội dung phản hồi (bắt buộc)'),
                  onChanged: (_) => setState(() {}),
                ),
                if (_error != null) ...[
                  const SizedBox(height: 6),
                  Text(_error!, style: TextStyle(color: palette.danger)),
                ],
                const SizedBox(height: 10),
                FilledButton(
                  style: _accept == false ? FilledButton.styleFrom(backgroundColor: palette.danger) : null,
                  onPressed: (_accept == null || _noteCtrl.text.trim().length < 3 || _busy) ? null : _submit,
                  child: Text(_busy ? 'Đang gửi…' : (_accept == false ? 'Gửi từ chối' : 'Chấp nhận khiếu nại')),
                ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}
