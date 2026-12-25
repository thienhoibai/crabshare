import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:go_router/go_router.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/routes.dart';
import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/format/dates.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Quản lý Hộp nuôi của trại (`/o/boxes`): lọc trạng thái, tìm theo số hộp, thêm 1 hộp, đánh số hàng loạt, đổi bảo trì.
class FarmBoxesPage extends ConsumerStatefulWidget {
  const FarmBoxesPage({super.key});

  @override
  ConsumerState<FarmBoxesPage> createState() => _FarmBoxesPageState();
}

class _FarmBoxesPageState extends ConsumerState<FarmBoxesPage> {
  String _status = '';
  String _search = '';
  int _page = 1;
  Paged<FarmBoxItem>? _data;
  BoxLayoutModel? _layout;
  bool _loading = true;
  Object? _error;
  Timer? _debounce;

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _debounce?.cancel();
    super.dispose();
  }

  Future<void> _load({int? page}) async {
    final targetPage = page ?? _page;
    setState(() {
      _loading = true;
      _error = null;
      _page = targetPage;
    });
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (res, layout) = await (
        repo.farmBoxes(
          page: targetPage,
          pageSize: 60,
          status: _status,
          search: _search,
        ),
        repo.boxLayout().catchError(
          (_) => const BoxLayoutModel(
            approvedSlotCapacity: 0,
            layoutVersion: '',
            stats: BoxLayoutStatsModel(
              total: 0,
              occupied: 0,
              available: 0,
              maintenance: 0,
              deadWaitingRestock: 0,
              harvested: 0,
            ),
            items: [],
          ),
        ),
      ).wait;
      if (!mounted) return;
      setState(() {
        _data = res;
        _layout = layout;
        _loading = false;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _error = e;
        _loading = false;
      });
    }
  }

  Future<void> _addSingle() async {
    final slotCtrl = TextEditingController();
    final rowCtrl = TextEditingController();
    final rackCtrl = TextEditingController();
    final tierCtrl = TextEditingController();
    final colCtrl = TextEditingController();
    var busy = false;
    String? err;

    final created = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final code = slotCtrl.text.trim();
          final ok = RegExp(r'^[A-Za-z0-9 _-]+$').hasMatch(code);
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Thêm một hộp nuôi', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 12),
                    TextField(
                      controller: slotCtrl,
                      maxLength: 30,
                      decoration: const InputDecoration(labelText: 'Số hộp (VD: 1741)', hintText: 'Chỉ dùng chữ, số, gạch ngang'),
                      onChanged: (_) => setModal(() {}),
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        Expanded(child: TextField(controller: rackCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Dàn'))),
                        const SizedBox(width: 8),
                        Expanded(child: TextField(controller: tierCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Tầng'))),
                        const SizedBox(width: 8),
                        Expanded(child: TextField(controller: colCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Cột'))),
                      ],
                    ),
                    const SizedBox(height: 8),
                    TextField(controller: rowCtrl, maxLength: 10, decoration: const InputDecoration(labelText: 'Dãy (tuỳ chọn)')),
                    if (err != null) ...[
                      const SizedBox(height: 6),
                      Text(err!, style: const TextStyle(color: AppColors.danger)),
                    ],
                    const SizedBox(height: 12),
                    FilledButton(
                      onPressed: (!ok || busy)
                          ? null
                          : () async {
                              setModal(() {
                                busy = true;
                                err = null;
                              });
                              try {
                                await ref.read(operatorExtendedRepositoryProvider).createBox(
                                  slotCode: code,
                                  rowCode: rowCtrl.text.trim().isEmpty ? null : rowCtrl.text.trim(),
                                  rackNo: int.tryParse(rackCtrl.text.trim()),
                                  tierNo: int.tryParse(tierCtrl.text.trim()),
                                  columnNo: int.tryParse(colCtrl.text.trim()),
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang thêm…' : 'Thêm hộp'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    slotCtrl.dispose();
    rowCtrl.dispose();
    rackCtrl.dispose();
    tierCtrl.dispose();
    colCtrl.dispose();
    if (created == true) {
      await _load(page: 1);
      if (mounted) showAppToast(context, 'Đã thêm hộp mới.');
    }
  }

  Future<void> _addRange() async {
    final fromCtrl = TextEditingController();
    final toCtrl = TextEditingController();
    final widthCtrl = TextEditingController(text: '4');
    var busy = false;
    String? err;

    final res = await showModalBottomSheet<({int created, String from, String to})>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final from = int.tryParse(fromCtrl.text.trim()) ?? 0;
          final to = int.tryParse(toCtrl.text.trim()) ?? 0;
          final width = int.tryParse(widthCtrl.text.trim()) ?? 4;
          final valid = from > 0 && to >= from && width > 0 && width <= 30;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Đánh số nhiều hộp', style: Theme.of(ctx).textTheme.titleLarge),
                  const SizedBox(height: 12),
                  Row(
                    children: [
                      Expanded(
                        child: TextField(
                          controller: fromCtrl,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(labelText: 'Từ số'),
                          onChanged: (_) => setModal(() {}),
                        ),
                      ),
                      const SizedBox(width: 10),
                      Expanded(
                        child: TextField(
                          controller: toCtrl,
                          keyboardType: TextInputType.number,
                          decoration: const InputDecoration(labelText: 'Đến số'),
                          onChanged: (_) => setModal(() {}),
                        ),
                      ),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(
                    controller: widthCtrl,
                    keyboardType: TextInputType.number,
                    decoration: const InputDecoration(labelText: 'Độ dài số (thêm 0 ở đầu, mặc định 4)'),
                    onChanged: (_) => setModal(() {}),
                  ),
                  if (err != null) ...[
                    const SizedBox(height: 8),
                    Text(err!, style: const TextStyle(color: AppColors.danger)),
                  ],
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: (!valid || busy)
                        ? null
                        : () async {
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              final r = await ref.read(operatorExtendedRepositoryProvider).createBoxRange(from: from, to: to, width: width);
                              if (ctx.mounted) Navigator.of(ctx).pop(r);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang tạo…' : (valid ? 'Tạo ${to - from + 1} hộp' : 'Tạo hộp')),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
    fromCtrl.dispose();
    toCtrl.dispose();
    widthCtrl.dispose();
    if (res != null) {
      await _load(page: 1);
      if (mounted) showAppToast(context, 'Đã tạo ${res.created} hộp (${res.from} → ${res.to}).');
    }
  }

  Future<void> _openWizardBoxes() async {
    final rowCtrl = TextEditingController(text: 'A');
    final rackCountCtrl = TextEditingController(text: '1');
    final tiersCtrl = TextEditingController(text: '5');
    final colsCtrl = TextEditingController(text: '10');
    final rackNameCtrl = TextEditingController();
    var busy = false;
    String? err;
    final done = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Dựng sơ đồ kệ hàng loạt', style: Theme.of(ctx).textTheme.titleLarge),
                  const SizedBox(height: 10),
                  Row(
                    children: [
                      Expanded(child: TextField(controller: rowCtrl, decoration: const InputDecoration(labelText: 'Dãy (A, B...)'))),
                      const SizedBox(width: 8),
                      Expanded(child: TextField(controller: rackCountCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Số kệ'))),
                    ],
                  ),
                  const SizedBox(height: 8),
                  Row(
                    children: [
                      Expanded(child: TextField(controller: tiersCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Tầng / kệ (tối đa 6)'))),
                      const SizedBox(width: 8),
                      Expanded(child: TextField(controller: colsCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Hộp / tầng (tối đa 10)'))),
                    ],
                  ),
                  const SizedBox(height: 8),
                  TextField(controller: rackNameCtrl, decoration: const InputDecoration(labelText: 'Tên kệ (tuỳ chọn)')),
                  if (err != null) ...[
                    const SizedBox(height: 8),
                    Text(err!, style: const TextStyle(color: AppColors.danger)),
                  ],
                  const SizedBox(height: 12),
                  FilledButton(
                    onPressed: busy
                        ? null
                        : () async {
                            setModal(() {
                              busy = true;
                              err = null;
                            });
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).wizardBoxes({
                                'mode': 'Append',
                                'rows': [
                                  {
                                    'rowCode': rowCtrl.text.trim().isEmpty ? 'A' : rowCtrl.text.trim().toUpperCase(),
                                    'rackCount': int.tryParse(rackCountCtrl.text.trim()) ?? 1,
                                    'startRackNo': 1,
                                    'tiersPerRack': int.tryParse(tiersCtrl.text.trim()) ?? 5,
                                    'columnsPerTier': int.tryParse(colsCtrl.text.trim()) ?? 10,
                                    if (rackNameCtrl.text.trim().isNotEmpty) 'rackName': rackNameCtrl.text.trim(),
                                  },
                                ],
                                'expectedLayoutVersion': _layout?.layoutVersion,
                              });
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang dựng…' : 'Tạo kệ & hộp'),
                  ),
                ],
              ),
            ),
          ),
        ),
      ),
    );
    rowCtrl.dispose();
    rackCountCtrl.dispose();
    tiersCtrl.dispose();
    colsCtrl.dispose();
    rackNameCtrl.dispose();
    if (done == true) {
      await _load(page: 1);
      if (mounted) showAppToast(context, 'Đã dựng thêm sơ đồ kệ & hộp.');
    }
  }

  Future<void> _renameRackDialog(String rowCode, int rackNo, String? currentName) async {
    final nameCtrl = TextEditingController(text: currentName ?? '');
    var busy = false;
    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text('Đổi tên kệ $rowCode-$rackNo', style: Theme.of(ctx).textTheme.titleLarge),
                const SizedBox(height: 10),
                TextField(controller: nameCtrl, decoration: const InputDecoration(labelText: 'Tên hiển thị của kệ')),
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: busy
                      ? null
                      : () async {
                          setModal(() => busy = true);
                          try {
                            await ref.read(operatorExtendedRepositoryProvider).renameRack(
                              rowCode: rowCode,
                              rackNo: rackNo,
                              rackName: nameCtrl.text.trim().isEmpty ? null : nameCtrl.text.trim(),
                              expectedLayoutVersion: _layout?.layoutVersion,
                            );
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() => busy = false);
                            if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
                          }
                        },
                  child: Text(busy ? 'Đang lưu…' : 'Lưu tên kệ'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    nameCtrl.dispose();
    if (saved == true) await _load();
  }

  Future<void> _openBoxDetail(FarmBoxItem box) async {
    final palette = AppPalette.of(context);
    final canToggle = box.status == 'Available' || box.status == 'Maintenance';
    final nextStatus = box.status == 'Available' ? 'Maintenance' : 'Available';
    var busy = false;

    final updated = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) => SafeArea(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 24),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Row(
                  children: [
                    Expanded(child: Text('Hộp ${box.slotCode}', style: Theme.of(ctx).textTheme.titleLarge)),
                    StatusPill(kind: 'box', value: box.status),
                  ],
                ),
                const SizedBox(height: 10),
                KeyValueList(
                  rows: [
                    ('Vị trí', box.placeLabel.isEmpty ? 'Chưa gắn vị trí' : box.placeLabel),
                    if (box.batchCode != null) ('Lô đang dùng', box.batchCode!),
                    if (box.latestEvidenceAt != null)
                      ('Ảnh gần nhất', '${formatTime(box.latestEvidenceAt!)} ${formatDate(box.latestEvidenceAt!)} (${box.latestEvidenceStatus ?? ''})'),
                  ],
                ),
                if (box.latestEvidenceId != null) ...[
                  const SizedBox(height: 10),
                  ClipRRect(
                    borderRadius: BorderRadius.circular(14),
                    child: SizedBox(
                      height: 180,
                      child: Consumer(
                        builder: (context, ref, _) {
                          final img = ref.watch(authImageProvider('/api/operators/me/evidence/${box.latestEvidenceId}/image'));
                          return img.when(
                            loading: () => const Center(child: CircularProgressIndicator()),
                            error: (_, _) => const Center(child: Text('Không tải được ảnh')),
                            data: (bytes) => Image.memory(bytes, fit: BoxFit.cover),
                          );
                        },
                      ),
                    ),
                  ),
                ],
                if (box.batchCode != null) ...[
                  const SizedBox(height: 10),
                  OutlinedButton.icon(
                    onPressed: () {
                      Navigator.of(ctx).pop();
                      context.push(Routes.operatorBatch(box.batchCode!));
                    },
                    icon: const Icon(Icons.open_in_new_rounded, size: 18),
                    label: Text('Mở Lô ${box.batchCode}'),
                  ),
                ],
                if (canToggle) ...[
                  const SizedBox(height: 10),
                  FilledButton(
                    style: nextStatus == 'Maintenance'
                        ? FilledButton.styleFrom(backgroundColor: palette.warning)
                        : null,
                    onPressed: busy
                        ? null
                        : () async {
                            setModal(() => busy = true);
                            try {
                              await ref.read(operatorExtendedRepositoryProvider).updateBoxStatus(box.slotCode, nextStatus);
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() => busy = false);
                              if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
                            }
                          },
                    child: Text(
                      busy
                          ? 'Đang cập nhật…'
                          : (nextStatus == 'Maintenance' ? 'Chuyển sang Bảo trì' : 'Mở lại hộp dùng bình thường'),
                    ),
                  ),
                ],
              ],
            ),
          ),
        ),
      ),
    );
    if (updated == true) await _load();
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final items = _data?.items ?? const <FarmBoxItem>[];
    final total = _data?.total ?? 0;

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: () => _load(page: 1),
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(
                title: 'Hộp nuôi trại',
                trailing: Row(
                  mainAxisSize: MainAxisSize.min,
                  children: [
                    IconButton(tooltip: 'Dựng kệ hàng loạt', onPressed: _openWizardBoxes, icon: const Icon(Icons.view_module_outlined)),
                    IconButton(tooltip: 'Thêm 1 hộp', onPressed: _addSingle, icon: const Icon(Icons.add_box_outlined)),
                    IconButton(tooltip: 'Đánh số hàng loạt', onPressed: _addRange, icon: const Icon(Icons.playlist_add_rounded)),
                  ],
                ),
              ),
              if (_layout != null && _layout!.stats.total > 0) ...[
                const SizedBox(height: 10),
                AppCard(
                  color: palette.surfaceMuted,
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.start,
                    children: [
                      Text(
                        'Sơ đồ trại: ${_layout!.stats.total} ô · Trống ${_layout!.stats.available} · Đang dùng ${_layout!.stats.occupied}',
                        style: const TextStyle(fontWeight: FontWeight.w700),
                      ),
                      const SizedBox(height: 6),
                      Wrap(
                        spacing: 8,
                        runSpacing: 6,
                        children: [
                          for (final rackKey in {
                            for (final i in _layout!.items)
                              if (i.rowCode != null && i.rackNo != null)
                                '${i.rowCode}|${i.rackNo}|${i.rackName ?? ''}',
                          })
                            () {
                              final parts = rackKey.split('|');
                              final rCode = parts[0];
                              final rNo = int.tryParse(parts[1]) ?? 1;
                              final rName = parts.length > 2 && parts[2].isNotEmpty ? parts[2] : 'Dãy $rCode · Kệ $rNo';
                              return ActionChip(
                                label: Text(rName),
                                avatar: const Icon(Icons.edit_outlined, size: 15),
                                onPressed: () => _renameRackDialog(rCode, rNo, parts.length > 2 ? parts[2] : null),
                              );
                            }(),
                        ],
                      ),
                    ],
                  ),
                ),
              ],
              const SizedBox(height: 10),
              PillTabs(
                items: const [
                  PillTabItem(id: '', label: 'Tất cả'),
                  PillTabItem(id: 'Available', label: 'Trống'),
                  PillTabItem(id: 'Occupied', label: 'Đang dùng'),
                  PillTabItem(id: 'Maintenance', label: 'Bảo trì'),
                ],
                selectedId: _status,
                onChanged: (v) {
                  setState(() => _status = v);
                  _load(page: 1);
                },
                expand: false,
              ),
              const SizedBox(height: 10),
              TextField(
                decoration: const InputDecoration(prefixIcon: Icon(Icons.search_rounded), hintText: 'Tìm số hộp hoặc tên Lô'),
                onChanged: (v) {
                  _debounce?.cancel();
                  _debounce = Timer(const Duration(milliseconds: 350), () {
                    if (!mounted) return;
                    _search = v.trim();
                    _load(page: 1);
                  });
                },
              ),
              const SizedBox(height: 12),
              if (_loading && _data == null)
                const LoadingSkeleton(rows: 3)
              else if (_error != null && _data == null)
                ErrorView(message: apiErrorMessage(_error!), onRetry: () => _load(page: 1))
              else if (items.isEmpty)
                const EmptyState(icon: Icons.inventory_2_outlined, title: 'Không tìm thấy hộp nuôi nào')
              else ...[
                Text('Hiển thị ${items.length} / $total hộp', style: Theme.of(context).textTheme.bodySmall),
                const SizedBox(height: 10),
                GridView.builder(
                  shrinkWrap: true,
                  physics: const NeverScrollableScrollPhysics(),
                  gridDelegate: const SliverGridDelegateWithFixedCrossAxisCount(
                    crossAxisCount: 3,
                    mainAxisSpacing: 8,
                    crossAxisSpacing: 8,
                    childAspectRatio: 1.15,
                  ),
                  itemCount: items.length,
                  itemBuilder: (context, index) {
                    final b = items[index];
                    final color = b.status == 'Occupied'
                        ? palette.success
                        : b.status == 'Maintenance'
                        ? palette.warning
                        : palette.inkMuted;
                    return AppCard(
                      padding: const EdgeInsets.all(10),
                      color: b.status == 'Occupied'
                          ? palette.success.withValues(alpha: 0.08)
                          : b.status == 'Maintenance'
                          ? palette.warning.withValues(alpha: 0.1)
                          : palette.surface,
                      onTap: () => _openBoxDetail(b),
                      child: Column(
                        mainAxisAlignment: MainAxisAlignment.center,
                        children: [
                          Text(
                            b.slotCode,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: TextStyle(fontWeight: FontWeight.w800, fontSize: 16, color: color == palette.inkMuted ? palette.ink : color),
                          ),
                          const SizedBox(height: 2),
                          Text(
                            b.batchCode ?? statusLabel('box', b.status),
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                            style: Theme.of(context).textTheme.bodySmall,
                          ),
                        ],
                      ),
                    );
                  },
                ),
                if (total > 60) ...[
                  const SizedBox(height: 14),
                  Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      OutlinedButton(
                        onPressed: _page <= 1 ? null : () => _load(page: _page - 1),
                        child: const Text('Trang trước'),
                      ),
                      Padding(
                        padding: const EdgeInsets.symmetric(horizontal: 14),
                        child: Text('Trang $_page'),
                      ),
                      OutlinedButton(
                        onPressed: _page * 60 >= total ? null : () => _load(page: _page + 1),
                        child: const Text('Trang sau'),
                      ),
                    ],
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
