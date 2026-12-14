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
import '../../investor/data/device_repository.dart';
import '../data/holding_repository.dart';
import '../data/operator_extended_models.dart';
import '../data/operator_extended_repository.dart';

/// Màn Thiết bị & Chỉ số nước của một Lô (`/o/batches/:code/devices`):
/// Biểu đồ pH/Nhiệt độ/Độ mặn (24h/7d/30d), Ngưỡng chỉ số nước, Ảnh hộp camera & Ra lệnh/Hiệu chuẩn thiết bị.
class BatchDevicesPage extends ConsumerStatefulWidget {
  const BatchDevicesPage({super.key, required this.batchCode});
  final String batchCode;

  @override
  ConsumerState<BatchDevicesPage> createState() => _BatchDevicesPageState();
}

class _BatchDevicesPageState extends ConsumerState<BatchDevicesPage> {
  String _range = '7';
  String _slotCode = '';
  List<WaterReadingPoint>? _readings;
  ProductionThresholdState? _thresholds;
  List<DeviceImage>? _images;
  bool _loading = true;
  Object? _error;

  @override
  void initState() {
    super.initState();
    _load();
  }

  DateTime _fromDate() {
    final days = int.tryParse(_range) ?? 7;
    final d = DateTime.now().subtract(Duration(days: days));
    return DateTime(d.year, d.month, d.day, d.hour);
  }

  Future<void> _load() async {
    setState(() {
      _loading = _readings == null;
      _error = null;
    });
    try {
      final repo = ref.read(operatorExtendedRepositoryProvider);
      final (readings, thresh, images) = await (
        repo.waterReadings(widget.batchCode, from: _fromDate()),
        repo.thresholds(widget.batchCode).catchError((_) => const ProductionThresholdState(canConfigure: false, versionNo: 0)),
        repo.deviceImages(widget.batchCode, slotCode: _slotCode),
      ).wait;
      ref.invalidate(operatorDevicesProvider);
      if (!mounted) return;
      setState(() {
        _readings = readings;
        _thresholds = thresh;
        _images = images;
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

  Future<void> _editThresholds(ProductionThresholdState t) async {
    final phMin = TextEditingController(text: t.phMin?.toString() ?? '7.5');
    final phMax = TextEditingController(text: t.phMax?.toString() ?? '8.5');
    final tempMin = TextEditingController(text: t.waterTempMinC?.toString() ?? '26');
    final tempMax = TextEditingController(text: t.waterTempMaxC?.toString() ?? '31');
    final salMin = TextEditingController(text: t.salinityMinPpt?.toString() ?? '15');
    final salMax = TextEditingController(text: t.salinityMaxPpt?.toString() ?? '28');
    var busy = false;
    String? err;

    double? parse(TextEditingController c) => double.tryParse(c.text.trim().replaceAll(',', '.'));

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final vPhMin = parse(phMin);
          final vPhMax = parse(phMax);
          final vTMin = parse(tempMin);
          final vTMax = parse(tempMax);
          final vSMin = parse(salMin);
          final vSMax = parse(salMax);
          final ok = vPhMin != null && vPhMax != null && vTMin != null && vTMax != null && vSMin != null && vSMax != null &&
              vPhMin <= vPhMax && vTMin <= vTMax && vSMin <= vSMax;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: SingleChildScrollView(
                child: Column(
                  mainAxisSize: MainAxisSize.min,
                  crossAxisAlignment: CrossAxisAlignment.stretch,
                  children: [
                    Text('Ngưỡng chỉ số nước đối chiếu', style: Theme.of(ctx).textTheme.titleLarge),
                    const SizedBox(height: 12),
                    Row(children: [
                      Expanded(child: TextField(controller: phMin, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'pH từ'), onChanged: (_) => setModal(() {}))),
                      const SizedBox(width: 10),
                      Expanded(child: TextField(controller: phMax, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'pH đến'), onChanged: (_) => setModal(() {}))),
                    ]),
                    const SizedBox(height: 8),
                    Row(children: [
                      Expanded(child: TextField(controller: tempMin, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Nhiệt độ từ (°C)'), onChanged: (_) => setModal(() {}))),
                      const SizedBox(width: 10),
                      Expanded(child: TextField(controller: tempMax, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Nhiệt độ đến (°C)'), onChanged: (_) => setModal(() {}))),
                    ]),
                    const SizedBox(height: 8),
                    Row(children: [
                      Expanded(child: TextField(controller: salMin, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Độ mặn từ (‰)'), onChanged: (_) => setModal(() {}))),
                      const SizedBox(width: 10),
                      Expanded(child: TextField(controller: salMax, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Độ mặn đến (‰)'), onChanged: (_) => setModal(() {}))),
                    ]),
                    if (err != null) ...[
                      const SizedBox(height: 8),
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
                                await ref.read(operatorExtendedRepositoryProvider).saveThresholds(
                                  widget.batchCode,
                                  expectedVersionNo: t.versionNo,
                                  phMin: vPhMin,
                                  phMax: vPhMax,
                                  waterTempMinC: vTMin,
                                  waterTempMaxC: vTMax,
                                  salinityMinPpt: vSMin,
                                  salinityMaxPpt: vSMax,
                                );
                                if (ctx.mounted) Navigator.of(ctx).pop(true);
                              } catch (e) {
                                setModal(() {
                                  busy = false;
                                  err = apiErrorMessage(e);
                                });
                              }
                            },
                      child: Text(busy ? 'Đang lưu…' : 'Lưu khoảng ngưỡng'),
                    ),
                  ],
                ),
              ),
            ),
          );
        },
      ),
    );
    phMin.dispose();
    phMax.dispose();
    tempMin.dispose();
    tempMax.dispose();
    salMin.dispose();
    salMax.dispose();
    if (saved == true) {
      await _load();
      if (mounted) showAppToast(context, 'Đã lưu ngưỡng chỉ số nước.');
    }
  }

  Future<void> _editAutoScanSchedule(OperatorDeviceItem d) async {
    var enabled = d.autoScanEnabled;
    final timesCtrl = TextEditingController(
      text: d.autoScanTimes.isEmpty ? '07:00, 19:00' : d.autoScanTimes.join(', '),
    );
    var busy = false;
    String? err;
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
                Text('Lịch quét tự động · ${d.deviceCode}', style: Theme.of(ctx).textTheme.titleLarge),
                const SizedBox(height: 8),
                SwitchListTile(
                  contentPadding: EdgeInsets.zero,
                  value: enabled,
                  onChanged: (v) => setModal(() => enabled = v),
                  title: const Text('Bật quét cả dàn hằng ngày'),
                ),
                TextField(
                  controller: timesCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Các khung giờ (HH:mm, tối đa 6 khung)',
                    hintText: '07:00, 13:00, 19:00',
                  ),
                ),
                if (err != null) ...[
                  const SizedBox(height: 8),
                  Text(err!, style: const TextStyle(color: AppColors.danger)),
                ],
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: busy
                      ? null
                      : () async {
                          final list = [
                            for (final raw in timesCtrl.text.split(RegExp(r'[,\s;]+')))
                              if (raw.trim().isNotEmpty) raw.trim(),
                          ];
                          if (list.length > 6 ||
                              list.any((t) => !RegExp(r'^\d{2}:\d{2}$').hasMatch(t))) {
                            setModal(() => err = 'Nhập tối đa 6 khung giờ dạng HH:mm (vd: 07:00, 19:00).');
                            return;
                          }
                          setModal(() {
                            busy = true;
                            err = null;
                          });
                          try {
                            await ref.read(operatorExtendedRepositoryProvider).updateDeviceSchedule(
                              d.deviceCode,
                              enabled: enabled,
                              times: list,
                            );
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() {
                              busy = false;
                              err = apiErrorMessage(e);
                            });
                          }
                        },
                  child: Text(busy ? 'Đang lưu…' : 'Lưu lịch quét'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    timesCtrl.dispose();
    if (saved == true) {
      ref.invalidate(operatorDevicesProvider);
      if (mounted) showAppToast(context, 'Đã cập nhật lịch quét tự động.');
    }
  }

  Future<void> _sendCommand(OperatorDeviceItem d, List<String> boxCodes) async {
    var cmd = 'ScanRack';
    var boxCode = boxCodes.firstOrNull ?? '';
    final reasonCtrl = TextEditingController();
    var busy = false;
    String? err;

    final sent = await showModalBottomSheet<bool>(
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
                Text('Ra lệnh camera · ${d.deviceCode}', style: Theme.of(ctx).textTheme.titleLarge),
                const SizedBox(height: 10),
                DropdownButtonFormField<String>(
                  initialValue: cmd,
                  decoration: const InputDecoration(labelText: 'Lệnh'),
                  items: const [
                    DropdownMenuItem(value: 'ScanRack', child: Text('Quét cả dàn')),
                    DropdownMenuItem(value: 'ScanBox', child: Text('Quét một hộp')),
                    DropdownMenuItem(value: 'Park', child: Text('Về chỗ đỗ')),
                    DropdownMenuItem(value: 'Calibrate', child: Text('Hiệu chuẩn vị trí')),
                  ],
                  onChanged: (v) => setModal(() => cmd = v ?? 'ScanRack'),
                ),
                if (cmd == 'ScanBox') ...[
                  const SizedBox(height: 8),
                  if (boxCodes.isNotEmpty)
                    DropdownButtonFormField<String>(
                      initialValue: boxCode.isEmpty ? null : boxCode,
                      decoration: const InputDecoration(labelText: 'Hộp cần quét'),
                      items: [for (final b in boxCodes) DropdownMenuItem(value: b, child: Text('Hộp $b'))],
                      onChanged: (v) => setModal(() => boxCode = v ?? ''),
                    )
                  else
                    TextFormField(
                      initialValue: boxCode,
                      decoration: const InputDecoration(labelText: 'Số hộp cần quét'),
                      onChanged: (v) => setModal(() => boxCode = v.trim()),
                    ),
                ],
                const SizedBox(height: 8),
                TextField(controller: reasonCtrl, decoration: const InputDecoration(labelText: 'Lý do (tuỳ chọn)')),
                if (err != null) ...[
                  const SizedBox(height: 6),
                  Text(err!, style: const TextStyle(color: AppColors.danger)),
                ],
                const SizedBox(height: 12),
                FilledButton(
                  onPressed: busy || (cmd == 'ScanBox' && boxCode.trim().isEmpty)
                      ? null
                      : () async {
                          setModal(() {
                            busy = true;
                            err = null;
                          });
                          try {
                            await ref.read(operatorExtendedRepositoryProvider).sendDeviceCommand(
                              d.deviceCode,
                              commandType: cmd,
                              boxCode: cmd == 'ScanBox' ? boxCode.trim() : null,
                              reason: reasonCtrl.text.trim().isEmpty ? null : reasonCtrl.text.trim(),
                            );
                            if (ctx.mounted) Navigator.of(ctx).pop(true);
                          } catch (e) {
                            setModal(() {
                              busy = false;
                              err = apiErrorMessage(e);
                            });
                          }
                        },
                  child: Text(busy ? 'Đang gửi…' : 'Gửi lệnh'),
                ),
              ],
            ),
          ),
        ),
      ),
    );
    reasonCtrl.dispose();
    if (sent == true && mounted) showAppToast(context, 'Đã gửi lệnh tới thiết bị ${d.deviceCode}.');
  }

  Future<void> _recordCalibration(OperatorDeviceItem d) async {
    var kind = switch (d.deviceType) {
      'Station' => 'scale',
      'RailCamera' => 'position',
      'WaterSensor' => 'ph',
      _ => 'camera',
    };
    final errCtrl = TextEditingController();
    final noteCtrl = TextEditingController();
    var busy = false;
    String? err;

    final saved = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setModal) {
          final errorG = double.tryParse(errCtrl.text.trim().replaceAll(',', '.'));
          final valid = kind == 'scale' ? errorG != null : noteCtrl.text.trim().isNotEmpty;
          return SafeArea(
            child: Padding(
              padding: EdgeInsets.fromLTRB(20, 12, 20, 20 + MediaQuery.of(ctx).viewInsets.bottom),
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Text('Ghi hiệu chuẩn · ${d.deviceCode}', style: Theme.of(ctx).textTheme.titleLarge),
                  const SizedBox(height: 10),
                  DropdownButtonFormField<String>(
                    initialValue: kind,
                    decoration: const InputDecoration(labelText: 'Hạng mục'),
                    items: const [
                      DropdownMenuItem(value: 'scale', child: Text('Cân (quả cân chuẩn)')),
                      DropdownMenuItem(value: 'camera', child: Text('Camera')),
                      DropdownMenuItem(value: 'tof', child: Text('Cảm biến khoảng cách')),
                      DropdownMenuItem(value: 'ph', child: Text('Đầu dò pH')),
                      DropdownMenuItem(value: 'ec', child: Text('Đầu dò độ mặn')),
                      DropdownMenuItem(value: 'position', child: Text('Vị trí camera chạy dàn')),
                    ],
                    onChanged: (v) => setModal(() => kind = v ?? kind),
                  ),
                  if (kind == 'scale') ...[
                    const SizedBox(height: 8),
                    TextField(
                      controller: errCtrl,
                      keyboardType: const TextInputType.numberWithOptions(decimal: true),
                      decoration: const InputDecoration(labelText: 'Sai số với quả cân chuẩn (g)', hintText: 'Đạt khi <= 0.5 g'),
                      onChanged: (_) => setModal(() {}),
                    ),
                    if (errorG != null && errorG > 0.5)
                      const Padding(
                        padding: EdgeInsets.only(top: 4),
                        child: Text('Sai số > 0,5 g: lần hiệu chuẩn này sẽ ghi là Không đạt.', style: TextStyle(color: AppColors.danger, fontSize: 12.5)),
                      ),
                  ],
                  const SizedBox(height: 8),
                  TextField(
                    controller: noteCtrl,
                    maxLength: 500,
                    maxLines: 2,
                    decoration: InputDecoration(labelText: kind == 'scale' ? 'Ghi chú (tuỳ chọn)' : 'Cách làm và kết quả (bắt buộc)'),
                    onChanged: (_) => setModal(() {}),
                  ),
                  if (err != null) ...[
                    const SizedBox(height: 6),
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
                              await ref.read(operatorExtendedRepositoryProvider).recordCalibration(
                                d.deviceCode,
                                kind: kind,
                                errorG: kind == 'scale' ? errorG : null,
                                note: noteCtrl.text.trim().isEmpty ? null : noteCtrl.text.trim(),
                              );
                              if (ctx.mounted) Navigator.of(ctx).pop(true);
                            } catch (e) {
                              setModal(() {
                                busy = false;
                                err = apiErrorMessage(e);
                              });
                            }
                          },
                    child: Text(busy ? 'Đang ghi…' : 'Ghi hiệu chuẩn'),
                  ),
                ],
              ),
            ),
          );
        },
      ),
    );
    errCtrl.dispose();
    noteCtrl.dispose();
    if (saved == true) {
      ref.invalidate(operatorDevicesProvider);
      if (mounted) showAppToast(context, 'Đã ghi nhận hiệu chuẩn thiết bị.');
    }
  }

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final boxes = ref.watch(batchBoxesProvider(widget.batchCode)).value ?? const [];
    final holding = ref.watch(batchHoldingProvider(widget.batchCode)).value;
    final devices = ref.watch(operatorDevicesProvider).value ?? const <OperatorDeviceItem>[];

    final slotCodes = [for (final b in boxes) b.slotCode];
    final racks = {for (final b in boxes) if (b.rackNo != null) 'R${b.rackNo.toString().padLeft(2, '0')}'};
    final batchDevices = [
      for (final d in devices)
        if (d.status != 'Removed' &&
            (d.scopeType == 'QcStation' ||
                (d.scopeType == 'Holding' && d.scope == holding?.holdingCode) ||
                (d.scopeType == 'Rack' && racks.contains(d.scope)) ||
                (d.scopeType == 'Slot' && slotCodes.contains(d.scope))))
          d,
    ];

    final rows = _readings ?? const <WaterReadingPoint>[];
    final last = rows.lastOrNull;
    final shots = _images ?? const <DeviceImage>[];

    return Scaffold(
      body: SafeArea(
        child: RefreshIndicator(
          onRefresh: _load,
          child: ListView(
            physics: const AlwaysScrollableScrollPhysics(),
            padding: const EdgeInsets.fromLTRB(20, 12, 20, 32),
            children: [
              SubPageHeader(title: 'Thiết bị & Nước · ${widget.batchCode}'),
              const SizedBox(height: 12),
              PillTabs(
                items: const [
                  PillTabItem(id: '1', label: '24 giờ'),
                  PillTabItem(id: '7', label: '7 ngày'),
                  PillTabItem(id: '30', label: '30 ngày'),
                ],
                selectedId: _range,
                onChanged: (v) {
                  setState(() => _range = v);
                  _load();
                },
              ),
              const SizedBox(height: 14),
              if (_loading)
                const LoadingSkeleton(rows: 3)
              else if (_error != null)
                ErrorView(message: apiErrorMessage(_error!), onRetry: _load)
              else ...[
                if (last == null)
                  const AppCard(child: Text('Chưa có số đo cảm biến nước trong khoảng thời gian này.'))
                else ...[
                  FactGrid(
                    facts: [
                      Fact('pH mới nhất', last.ph?.toStringAsFixed(2) ?? '—', color: palette.success),
                      Fact('Nhiệt độ', last.temperatureC != null ? '${last.temperatureC!.toStringAsFixed(1)} °C' : '—', color: palette.danger),
                      Fact('Độ mặn', last.salinityPpt != null ? '${last.salinityPpt!.toStringAsFixed(1)} ‰' : '—', color: palette.info),
                      Fact('Đo lúc', formatTime(last.measuredAt)),
                    ],
                  ),
                  const SizedBox(height: 12),
                  SensorLineChart(
                    title: 'Nhiệt độ nước',
                    unit: '°C',
                    points: [for (final r in rows) if (r.temperatureC != null) SensorPoint(r.measuredAt, r.temperatureC!)],
                    color: palette.danger,
                    minThreshold: _thresholds?.waterTempMinC,
                    maxThreshold: _thresholds?.waterTempMaxC,
                  ),
                  const SizedBox(height: 10),
                  SensorLineChart(
                    title: 'Độ mặn',
                    unit: '‰',
                    points: [for (final r in rows) if (r.salinityPpt != null) SensorPoint(r.measuredAt, r.salinityPpt!)],
                    color: palette.info,
                    minThreshold: _thresholds?.salinityMinPpt,
                    maxThreshold: _thresholds?.salinityMaxPpt,
                  ),
                  const SizedBox(height: 10),
                  SensorLineChart(
                    title: 'Độ pH',
                    unit: '',
                    points: [for (final r in rows) if (r.ph != null) SensorPoint(r.measuredAt, r.ph!)],
                    color: palette.success,
                    decimals: 2,
                    minThreshold: _thresholds?.phMin,
                    maxThreshold: _thresholds?.phMax,
                  ),
                ],
                if (_thresholds != null) ...[
                  const SizedBox(height: 12),
                  AppCard(
                    child: Row(
                      children: [
                        Expanded(
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text('Khoảng chỉ số nước đối chiếu', style: Theme.of(context).textTheme.titleMedium),
                              const SizedBox(height: 2),
                              Text(
                                _thresholds!.versionNo > 0
                                    ? 'Phiên bản #${_thresholds!.versionNo} · pH ${_thresholds!.phMin}–${_thresholds!.phMax} · ${_thresholds!.waterTempMinC}–${_thresholds!.waterTempMaxC}°C'
                                    : 'Chưa cấu hình khoảng chỉ số nước.',
                                style: Theme.of(context).textTheme.bodySmall,
                              ),
                            ],
                          ),
                        ),
                        if (_thresholds!.canConfigure)
                          OutlinedButton(onPressed: () => _editThresholds(_thresholds!), child: const Text('Cài đặt')),
                      ],
                    ),
                  ),
                ],
                if (shots.isNotEmpty || _slotCode.isNotEmpty) ...[
                  const SectionHeader(title: 'Ảnh hộp từ camera'),
                  if (slotCodes.isNotEmpty) ...[
                    DropdownButtonFormField<String>(
                      initialValue: _slotCode,
                      decoration: const InputDecoration(labelText: 'Lọc theo hộp'),
                      items: [
                        const DropdownMenuItem(value: '', child: Text('Mọi hộp')),
                        for (final c in slotCodes) DropdownMenuItem(value: c, child: Text('Hộp $c')),
                      ],
                      onChanged: (v) {
                        setState(() => _slotCode = v ?? '');
                        _load();
                      },
                    ),
                    const SizedBox(height: 10),
                  ],
                  for (final img in shots.take(10)) ...[
                    AppCard(
                      child: Row(
                        children: [
                          ClipRRect(
                            borderRadius: BorderRadius.circular(10),
                            child: SizedBox(
                              width: 72,
                              height: 54,
                              child: Consumer(
                                builder: (context, ref, _) => ref.watch(authImageProvider('/api/device-images/${img.id}/file')).when(
                                  loading: () => const Center(child: CircularProgressIndicator(strokeWidth: 2)),
                                  error: (_, _) => const Icon(Icons.broken_image_outlined),
                                  data: (bytes) => Image.memory(bytes, fit: BoxFit.cover),
                                ),
                              ),
                            ),
                          ),
                          const SizedBox(width: 12),
                          Expanded(
                            child: Column(
                              crossAxisAlignment: CrossAxisAlignment.start,
                              children: [
                                Text('Hộp ${img.slotCode}', style: const TextStyle(fontWeight: FontWeight.w700)),
                                Text('${formatTime(img.capturedAt)} · ${formatDate(img.capturedAt)}', style: Theme.of(context).textTheme.bodySmall),
                              ],
                            ),
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 8),
                  ],
                ],
                const SectionHeader(title: 'Thiết bị của Lô'),
                if (batchDevices.isEmpty)
                  const EmptyState(icon: Icons.sensors_off_rounded, title: 'Chưa có thiết bị gắn với Lô này')
                else
                  for (final d in batchDevices) ...[
                    AppCard(
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.stretch,
                        children: [
                          Row(
                            children: [
                              Expanded(child: Text('${d.deviceCode} · ${statusLabel('deviceType', d.deviceType)}', style: Theme.of(context).textTheme.titleMedium)),
                              StatusPill(kind: 'device', value: d.status),
                            ],
                          ),
                          const SizedBox(height: 4),
                          Text('${d.scopeType} ${d.scope}${d.calibrationDue ? ' · Quá hạn hiệu chuẩn' : ''}', style: Theme.of(context).textTheme.bodySmall),
                          const SizedBox(height: 8),
                          Wrap(
                            spacing: 8,
                            runSpacing: 8,
                            children: [
                              if (d.isRailCamera)
                                OutlinedButton.icon(
                                  onPressed: () => _sendCommand(d, slotCodes),
                                  icon: const Icon(Icons.settings_remote_rounded, size: 16),
                                  label: const Text('Ra lệnh'),
                                ),
                              if (d.isRailCamera)
                                OutlinedButton.icon(
                                  onPressed: () => _editAutoScanSchedule(d),
                                  icon: const Icon(Icons.schedule_rounded, size: 16),
                                  label: Text(
                                    d.autoScanEnabled && d.autoScanTimes.isNotEmpty
                                        ? 'Lịch: ${d.autoScanTimes.join(', ')}'
                                        : 'Lịch quét',
                                  ),
                                ),
                              OutlinedButton.icon(
                                onPressed: () => _recordCalibration(d),
                                icon: const Icon(Icons.build_outlined, size: 16),
                                label: const Text('Hiệu chuẩn'),
                              ),
                            ],
                          ),
                        ],
                      ),
                    ),
                    const SizedBox(height: 10),
                  ],
              ],
            ],
          ),
        ),
      ),
    );
  }
}
