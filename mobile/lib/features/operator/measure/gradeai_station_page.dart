import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/api/api_client.dart';
import '../../../core/format/dates.dart';
import '../../../shared/status_labels.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../../shared/widgets/pill_tabs.dart';
import '../../../shared/widgets/sensor_chart.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';
import '../data/operator_models.dart';
import '../data/operator_repository.dart';
import '../measure/measure_models.dart';
import '../measure/measure_repository.dart';
import '../measure/work_common.dart';

/// Màn vận hành Trạm cân thông minh GradeAI (`/o/gradeai`):
/// chọn trạm & lô thử, theo dõi cảm biến thời gian thực (1.5s), mở lượt + bắt đầu cân, cấu hình Wi-Fi & cân lại.
class GradeAiStationPage extends ConsumerStatefulWidget {
  const GradeAiStationPage({super.key, this.initialBatchCode});
  final String? initialBatchCode;

  @override
  ConsumerState<GradeAiStationPage> createState() => _GradeAiStationPageState();
}

class _GradeAiStationPageState extends ConsumerState<GradeAiStationPage> {
  String _tab = 'station';
  String? _selectedStation;
  String? _selectedBatch;
  StationRuntimeReport? _runtime;
  StationWorkState? _workState;
  StationCommandStatus? _startCmd;
  final List<double> _weightSamples = [];
  DateTime? _lastWeightStamp;
  Timer? _poll;
  bool _busyAction = false;

  @override
  void initState() {
    super.initState();
    _selectedBatch = widget.initialBatchCode;
    _poll = Timer.periodic(const Duration(milliseconds: 1500), (_) => _pollRuntime());
  }

  @override
  void dispose() {
    _poll?.cancel();
    super.dispose();
  }

  Future<void> _pollRuntime() async {
    final code = _selectedStation;
    if (code == null || !mounted) return;
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (r, work) = await (
        repo.stationState(code),
        repo.stationWork(code).catchError((_) => const StationWorkState()),
      ).wait;
      if (!mounted) return;
      StationCommandStatus? cmd;
      final openNo = r.sessionNo;
      if (openNo != null && openNo.isNotEmpty) {
        cmd = await repo.startStatus(code, openNo).catchError((_) => null);
      }
      if (!mounted) return;
      setState(() {
        _runtime = r;
        _workState = work;
        _startCmd = cmd;
        if (r.weightG != null && r.receivedAt != null && r.receivedAt != _lastWeightStamp) {
          _lastWeightStamp = r.receivedAt;
          _weightSamples.add(r.weightG!);
          if (_weightSamples.length > 45) _weightSamples.removeAt(0);
        }
      });
    } catch (_) {
      // Bỏ qua lỗi mạng nhất thời khi polling nền 1.5s.
    }
  }

  Future<void> _bindStationGrading(String stationCode, String batchCode) async {
    setState(() => _busyAction = true);
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      if (_workState?.id != null &&
          (_workState?.mode != 'Grading' || _workState?.reference != batchCode)) {
        await repo.setStationWork(stationCode, expectedId: _workState!.id);
      }
      final latest = await repo.stationWork(stationCode);
      if (latest.id == null) {
        await repo.setStationWork(
          stationCode,
          expectedId: null,
          mode: 'Grading',
          reference: batchCode,
        );
      }
      await _pollRuntime();
      if (mounted) showAppToast(context, 'Đã chọn Lô $batchCode cho trạm $stationCode.');
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busyAction = false);
    }
  }

  Future<void> _createGradingTestBatch() async {
    setState(() => _busyAction = true);
    try {
      final created = await ref.read(operatorExtendedRepositoryProvider).createGradingTestBatch();
      ref.invalidate(operatorBatchesProvider);
      if (mounted) {
        setState(() => _selectedBatch = created.batchCode);
        showAppToast(context, 'Đã tạo Lô thử nghiệm ${created.batchCode}.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busyAction = false);
    }
  }

  Future<void> _openAndLabelNext(FarmBatch batch, String stationCode, List<WaitingCrab> crabs, Set<String> measured) async {
    final repo = ref.read(operatorExtendedRepositoryProvider);
    final mRepo = ref.read(measureRepositoryProvider);
    final sorted = [...crabs]..sort((a, b) => a.crabCode.compareTo(b.crabCode));
    final unmeasured = [for (final c in sorted) if (!measured.contains(c.crabCode)) c];
    if (unmeasured.isEmpty) {
      showAppToast(context, 'Đã cân hết cua trong lô này.');
      return;
    }
    // Cua của lô thử không đổi trạng thái khi cân, nên danh sách này đã là mọi cua của lô.
    final tags = stationTagsOf(sorted, sorted);
    final number = tags.numbers[unmeasured.first.crabCode]!;

    setState(() => _busyAction = true);
    try {
      final prefix = await repo.assignGradeAiLabels(
        batch.code,
        prefix: tags.prefix,
        labels: [for (final c in unmeasured) (crabCode: c.crabCode, crabNumber: tags.numbers[c.crabCode]!)],
      );
      await repo.openGradeAiSession(
        crabCode: unmeasured.first.crabCode,
        batchCode: batch.code,
        gradeAiPrefix: prefix,
        crabNumber: number,
        stationCode: stationCode,
      );
      ref.invalidate(measureBoardProvider(batch.code));
      await mRepo.batchSessions(batch.code, pageSize: 20);
      await _pollRuntime();
      if (mounted) {
        showAppToast(context, 'Đã mở lượt cho $prefix-${number.toString().padLeft(3, '0')}.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busyAction = false);
    }
  }

  Future<void> _startScale(String stationCode, String sessionNo) async {
    setState(() => _busyAction = true);
    try {
      final cmd = await ref.read(operatorExtendedRepositoryProvider).triggerStationStart(stationCode, sessionNo);
      if (mounted) {
        setState(() => _startCmd = cmd);
        showAppToast(context, 'Đã gửi lệnh bắt đầu cân tới trạm $stationCode.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _busyAction = false);
    }
  }

  Future<void> _remeasure(MeasureSession session, String stationCode, String batchCode) async {
    final ok = await showConfirmSheet(
      context,
      title: 'Cân lại · ${session.gradeAiTag ?? session.crabCode}',
      message: 'Mở lượt mới trên trạm $stationCode để cân và chụp lại cho con cua này.',
      confirmLabel: 'Mở lượt cân lại',
    );
    if (ok == null || !mounted) return;
    setState(() => _busyAction = true);
    try {
      await ref.read(measureRepositoryProvider).remeasure(session.sessionNo, stationCode: stationCode);
      ref.invalidate(measureBoardProvider(batchCode));
      await _pollRuntime();
      if (mounted) showAppToast(context, 'Đã mở lượt cân lại.');
    } catch (e) {
      if (mounted) showAppToast(context, workError(e), error: true);
    } finally {
      if (mounted) setState(() => _busyAction = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final devicesAsync = ref.watch(operatorDevicesProvider);
    final batchesAsync = ref.watch(operatorBatchesProvider);

    final stations = [
      for (final d in devicesAsync.value ?? const <OperatorDeviceItem>[])
        if (d.deviceType == 'Station' && d.status != 'Removed') d,
    ];
    final activeStation = _selectedStation ?? stations.firstOrNull?.deviceCode;
    if (_selectedStation == null && activeStation != null) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted && _selectedStation == null) {
          setState(() => _selectedStation = activeStation);
          _pollRuntime();
        }
      });
    }

    final batches = batchesAsync.value ?? const <FarmBatch>[];
    // Lô bán do Nhân viên kiểm phẩm cân; ở đây người nuôi chỉ chạy lô thử để kiểm tra trạm.
    final weighable = [
      for (final b in batches)
        if (b.status == 'GradingTest') b,
    ];
    final currentBatchCode = weighable.where((b) => b.code == _selectedBatch).firstOrNull?.code ?? weighable.firstOrNull?.code;
    final currentBatch = batches.where((b) => b.code == currentBatchCode).firstOrNull;
    final boardAsync = currentBatchCode == null ? null : ref.watch(measureBoardProvider(currentBatchCode));

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: () async {
            ref.invalidate(operatorDevicesProvider);
            ref.invalidate(operatorBatchesProvider);
            if (currentBatchCode != null) ref.invalidate(measureBoardProvider(currentBatchCode));
            await _pollRuntime();
          },
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              const SubPageHeader(title: 'Trạm cân GradeAI'),
              const SizedBox(height: 12),
              PillTabs(
                items: const [
                  PillTabItem(id: 'station', label: 'Vận hành trạm', icon: Icons.scale_rounded),
                  PillTabItem(id: 'wifi', label: 'Wi-Fi trạm', icon: Icons.wifi_rounded),
                ],
                selectedId: _tab,
                onChanged: (v) => setState(() => _tab = v),
              ),
              const SizedBox(height: 14),
              if (devicesAsync.isLoading && !devicesAsync.hasValue)
                const LoadingSkeleton(rows: 2)
              else if (stations.isEmpty)
                const EmptyState(icon: Icons.precision_manufacturing_outlined, title: 'Chưa có trạm cân nào được gắn cho trại')
              else if (_tab == 'wifi')
                _WifiSection(stationCode: activeStation!, runtime: _runtime)
              else ...[
                // Chọn trạm & Lô
                AppCard(
                  child: Column(
                    crossAxisAlignment: CrossAxisAlignment.stretch,
                    children: [
                      if (stations.length > 1) ...[
                        DropdownButtonFormField<String>(
                          initialValue: activeStation,
                          decoration: const InputDecoration(labelText: 'Trạm cân'),
                          items: [
                            for (final s in stations)
                              DropdownMenuItem(value: s.deviceCode, child: Text('${s.deviceCode} (${statusLabel('device', s.status)})')),
                          ],
                          onChanged: (v) {
                            if (v == null) return;
                            setState(() {
                              _selectedStation = v;
                              _weightSamples.clear();
                              _runtime = null;
                            });
                            _pollRuntime();
                          },
                        ),
                        const SizedBox(height: 12),
                      ],
                      Text(
                        'Cân phân hạng lô bán do nhân viên kiểm phẩm thực hiện tại trại. Ở đây bạn chỉ chạy lô thử để kiểm tra trạm.',
                        style: Theme.of(context).textTheme.bodySmall,
                      ),
                      const SizedBox(height: 12),
                      if (weighable.isNotEmpty) DropdownButtonFormField<String>(
                        isExpanded: true,
                        initialValue: currentBatchCode,
                        decoration: const InputDecoration(labelText: 'Lô thử nghiệm'),
                        items: [
                          for (final b in weighable)
                            DropdownMenuItem(
                              value: b.code,
                              child: Text('${b.code} · ${b.title} (${statusLabel('batch', b.status)})', overflow: TextOverflow.ellipsis),
                            ),
                        ],
                        onChanged: (v) => setState(() => _selectedBatch = v),
                      ),
                      const SizedBox(height: 10),
                      Wrap(
                        spacing: 8,
                        runSpacing: 8,
                        children: [
                          if (activeStation != null && currentBatchCode != null)
                            OutlinedButton.icon(
                              onPressed: _busyAction
                                  ? null
                                  : () => _bindStationGrading(activeStation, currentBatchCode),
                              icon: const Icon(Icons.link_rounded, size: 18),
                              label: Text(
                                _workState?.reference == currentBatchCode
                                    ? 'Trạm đang gắn $currentBatchCode'
                                    : 'Gắn trạm cân $currentBatchCode',
                              ),
                            ),
                          OutlinedButton.icon(
                            onPressed: _busyAction ? null : _createGradingTestBatch,
                            icon: const Icon(Icons.science_outlined, size: 18),
                            label: const Text('Tạo lô thử GradeAI'),
                          ),
                        ],
                      ),
                    ],
                  ),
                ),
                const SizedBox(height: 12),
                StationRuntimeCard(
                  stationCode: activeStation!,
                  runtime: _runtime,
                  weightSamples: _weightSamples,
                  startCmd: _startCmd,
                  busy: _busyAction,
                  onStartScale: currentBatch == null || _runtime?.sessionNo == null ? null : () => _startScale(activeStation, _runtime!.sessionNo!),
                ),
                const SizedBox(height: 12),
                if (currentBatch != null && boardAsync != null)
                  boardAsync.when(
                    loading: () => const LoadingSkeleton(rows: 2),
                    error: (err, _) => ErrorView(message: apiErrorMessage(err), onRetry: () => ref.invalidate(measureBoardProvider(currentBatch.code))),
                    data: (board) {
                      final measuredCodes = board.measuredCodes;
                      final openSess = [for (final s in board.sessions) if (s.isOpenOrReceived) s].firstOrNull;
                      return Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          AppCard(
                            color: palette.surface,
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.stretch,
                              children: [
                                Row(
                                  children: [
                                    Expanded(
                                      child: Text('Tiến độ cân · ${currentBatch.code}', style: Theme.of(context).textTheme.titleMedium),
                                    ),
                                    Text(
                                      '${measuredCodes.length}/${board.crabs.length} con',
                                      style: TextStyle(fontWeight: FontWeight.w700, color: palette.accentText),
                                    ),
                                  ],
                                ),
                                const SizedBox(height: 8),
                                SoftProgressBar(
                                  value: board.crabs.isEmpty ? 0 : measuredCodes.length / board.crabs.length,
                                  color: palette.success,
                                ),
                                const SizedBox(height: 12),
                                if (openSess != null)
                                  AppCard(
                                    color: palette.accentSoft,
                                    padding: const EdgeInsets.all(12),
                                    child: Text(
                                      'Đang mở lượt ${openSess.gradeAiTag ?? openSess.crabCode} (${openSess.sessionNo}). Đặt cua vào khay rồi bấm "Bắt đầu cân" ở thẻ Trạm.',
                                      style: const TextStyle(fontWeight: FontWeight.w600),
                                    ),
                                  )
                                else if (board.batch.canMeasure)
                                  FilledButton.icon(
                                    onPressed: _busyAction
                                        ? null
                                        : () => _openAndLabelNext(currentBatch, activeStation, board.crabs, measuredCodes),
                                    icon: const Icon(Icons.play_circle_outline_rounded),
                                    label: Text(_busyAction ? 'Đang mở lượt…' : 'Mở lượt cân tiếp theo'),
                                  )
                                else
                                  Text(
                                    'Lô đang ở trạng thái ${statusLabel('batch', currentBatch.status)}. Chuyển sang Thu hoạch để cân tại trạm.',
                                    style: Theme.of(context).textTheme.bodySmall,
                                  ),
                              ],
                            ),
                          ),
                          if (board.sessions.isNotEmpty) ...[
                            const SectionHeader(title: 'Lịch sử cân gần nhất'),
                            for (final s in board.sessions.take(15)) ...[
                              AppCard(
                                child: Row(
                                  children: [
                                    Expanded(
                                      child: Column(
                                        crossAxisAlignment: CrossAxisAlignment.start,
                                        children: [
                                          Text(s.gradeAiTag ?? s.crabCode, style: const TextStyle(fontWeight: FontWeight.w700)),
                                          Text(
                                            [
                                              s.sessionNo,
                                              if (s.weightG != null) '${s.weightG!.toStringAsFixed(1)} g',
                                              if (s.openedAt != null) formatTime(s.openedAt!),
                                            ].join(' · '),
                                            style: Theme.of(context).textTheme.bodySmall,
                                          ),
                                        ],
                                      ),
                                    ),
                                    StatusPill(kind: 'session', value: s.status),
                                    if (s.canRemeasure && openSess == null) ...[
                                      const SizedBox(width: 8),
                                      OutlinedButton(
                                        onPressed: _busyAction ? null : () => _remeasure(s, activeStation, currentBatch.code),
                                        child: const Text('Cân lại'),
                                      ),
                                    ],
                                  ],
                                ),
                              ),
                              const SizedBox(height: 8),
                            ],
                          ],
                        ],
                      );
                    },
                  ),
              ],
            ],
          ),
        ),
      ),
    );
  }
}

/// Trạng thái trạm đang báo về và nút bắt đầu cân; dùng chung cho lô thử của người nuôi và màn cân của kiểm phẩm.
class StationRuntimeCard extends StatelessWidget {
  const StationRuntimeCard({
    super.key,
    required this.stationCode,
    required this.runtime,
    required this.weightSamples,
    required this.startCmd,
    required this.busy,
    this.onStartScale,
  });

  final String stationCode;
  final StationRuntimeReport? runtime;
  final List<double> weightSamples;
  final StationCommandStatus? startCmd;
  final bool busy;
  final VoidCallback? onStartScale;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final r = runtime;
    final online = r?.isReadyOnline ?? false;
    final canStart = online && (r?.webStartReady ?? false) && !(r?.busy ?? false) && onStartScale != null && !(startCmd?.waiting ?? false);

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Row(
            children: [
              Expanded(child: Text('Trạm $stationCode', style: Theme.of(context).textTheme.titleMedium)),
              InfoChip(
                label: r == null ? 'Đang kết nối…' : (online ? 'Online' : 'Offline'),
                background: online ? palette.success.withValues(alpha: 0.14) : palette.danger.withValues(alpha: 0.14),
                foreground: online ? palette.success : palette.danger,
              ),
            ],
          ),
          if (r != null) ...[
            const SizedBox(height: 10),
            KeyValueList(
              rows: [
                ('Thẻ cua trên trạm', r.crabTag ?? '—'),
                ('Cân hiện tại', r.weightG != null ? '${r.weightG!.toStringAsFixed(1)} g${r.scaleStable == true ? ' (Ổn định)' : ''}' : '—'),
                ('Khoảng cách ToF', r.tofMm != null ? '${r.tofMm!.toStringAsFixed(0)} mm' : '—'),
                ('Cửa buồng cân', r.doorClosed == null ? '—' : (r.doorClosed! ? 'Đã đóng' : 'Đang mở')),
                ('Camera', r.cameraStatus ?? '—'),
                if (r.roeSign != null) ('Dấu hiệu gạch/son', r.roeSign! ? 'Có dấu hiệu gạch' : 'Không rõ gạch'),
                if (r.step != null) ('Bước chạy', r.step!),
                if (r.networkSsid != null || r.networkIp != null)
                  ('Mạng trạm', [if (r.networkSsid != null) r.networkSsid!, if (r.networkIp != null) r.networkIp!].join(' · ')),
              ],
            ),
            if (weightSamples.length >= 2) ...[
              const SizedBox(height: 10),
              Text('Biểu đồ ổn định cân (g)', style: Theme.of(context).textTheme.bodySmall),
              const SizedBox(height: 4),
              SparklineChart(values: weightSamples, color: palette.accent, height: 48),
            ],
            if (r.sensorError != null && r.sensorError!.isNotEmpty) ...[
              const SizedBox(height: 8),
              Text('Cảnh báo cảm biến: ${r.sensorError}', style: TextStyle(color: palette.danger, fontSize: 13)),
            ],
            if (onStartScale != null) ...[
              const SizedBox(height: 12),
              FilledButton.icon(
                onPressed: (!canStart || busy) ? null : onStartScale,
                icon: const Icon(Icons.play_arrow_rounded),
                label: Text(
                  startCmd?.waiting == true
                      ? 'Đang chờ Pi thực hiện…'
                      : 'Bắt đầu cân ${r.crabTag ?? ''}',
                ),
              ),
              if (startCmd?.message != null && startCmd!.message!.isNotEmpty) ...[
                const SizedBox(height: 6),
                Text(startCmd!.message!, style: Theme.of(context).textTheme.bodySmall),
              ],
            ],
          ],
        ],
      ),
    );
  }
}

class _WifiSection extends ConsumerStatefulWidget {
  const _WifiSection({required this.stationCode, this.runtime});
  final String stationCode;
  final StationRuntimeReport? runtime;

  @override
  ConsumerState<_WifiSection> createState() => _WifiSectionState();
}

class _WifiSectionState extends ConsumerState<_WifiSection> {
  final _ssid = TextEditingController();
  final _pass = TextEditingController();
  StationCommandStatus? _latest;
  bool _sending = false;
  bool _obscure = true;

  @override
  void initState() {
    super.initState();
    _loadStatus();
  }

  @override
  void dispose() {
    _ssid.dispose();
    _pass.dispose();
    super.dispose();
  }

  Future<void> _loadStatus() async {
    try {
      final s = await ref.read(operatorExtendedRepositoryProvider).wifiStatus(widget.stationCode);
      if (mounted) setState(() => _latest = s);
    } catch (_) {}
  }

  Future<void> _submit() async {
    if (_ssid.text.trim().isEmpty || _pass.text.length < 8) return;
    setState(() => _sending = true);
    try {
      final cmd = await ref.read(operatorExtendedRepositoryProvider).saveStationWifi(
        widget.stationCode,
        ssid: _ssid.text.trim(),
        password: _pass.text,
      );
      _pass.clear();
      if (mounted) {
        setState(() => _latest = cmd);
        showAppToast(context, 'Đã gửi cấu hình Wi-Fi tới trạm ${widget.stationCode}.');
      }
    } catch (e) {
      if (mounted) showAppToast(context, apiErrorMessage(e), error: true);
    } finally {
      if (mounted) setState(() => _sending = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final ready = widget.runtime?.isReadyOnline == true && widget.runtime?.wifiConfigReady == true;
    final waiting = _latest?.waiting ?? false;
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.stretch,
        children: [
          Text('Đổi mạng Wi-Fi cho trạm ${widget.stationCode}', style: Theme.of(context).textTheme.titleMedium),
          const SizedBox(height: 6),
          Text(
            ready
                ? 'Nhập mạng đang phủ sóng tại Pi (hỗ trợ WPA2).'
                : 'Trạm cần Online và không đang đo dở để đổi Wi-Fi.',
            style: Theme.of(context).textTheme.bodySmall,
          ),
          const SizedBox(height: 12),
          TextField(
            controller: _ssid,
            maxLength: 32,
            decoration: const InputDecoration(labelText: 'Tên Wi-Fi (SSID)'),
            onChanged: (_) => setState(() {}),
          ),
          const SizedBox(height: 8),
          TextField(
            controller: _pass,
            obscureText: _obscure,
            maxLength: 63,
            decoration: InputDecoration(
              labelText: 'Mật khẩu Wi-Fi (>= 8 ký tự)',
              suffixIcon: IconButton(
                onPressed: () => setState(() => _obscure = !_obscure),
                icon: Icon(_obscure ? Icons.visibility_outlined : Icons.visibility_off_outlined),
              ),
            ),
            onChanged: (_) => setState(() {}),
          ),
          if (_latest != null) ...[
            const SizedBox(height: 6),
            Text(
              'Trạng thái gần nhất: ${_latest!.status}${_latest!.message != null ? ' · ${_latest!.message}' : ''}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
          const SizedBox(height: 14),
          FilledButton(
            onPressed: (!ready || waiting || _sending || _ssid.text.trim().isEmpty || _pass.text.length < 8) ? null : _submit,
            child: Text(_sending ? 'Đang gửi…' : 'Lưu và kết nối Wi-Fi'),
          ),
        ],
      ),
    );
  }
}
