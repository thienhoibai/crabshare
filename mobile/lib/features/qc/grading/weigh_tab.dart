import 'dart:async';

import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart';

import '../../../app/theme/app_theme.dart';
import '../../../core/format/dates.dart';
import '../../../shared/widgets/app_parts.dart';
import '../../../shared/widgets/app_ui.dart';
import '../../operator/data/operator_extended_models.dart';
import '../../operator/measure/crab_picker.dart';
import '../../operator/measure/gradeai_station_page.dart';
import '../../operator/measure/measure_models.dart';
import '../../operator/measure/measure_repository.dart';
import '../../operator/measure/session_card.dart';
import '../../operator/measure/work_common.dart';
import '../data/grading_repository.dart';
import '../data/harvest_repository.dart';
import '../data/qc_repository.dart';
import '../data/weigh_repository.dart';
import '../widgets/qc_parts.dart';

/// Tab "Cân" của một Lô: điểm danh tại trại, rồi chọn từng con, cân bằng trạm của trại hoặc cân tay.
/// Cân xong, đề xuất hạng nằm ở tab "Chờ duyệt".
class WeighTab extends ConsumerStatefulWidget {
  const WeighTab({
    super.key,
    required this.batchCode,
    required this.status,
    required this.crabType,
    required this.hasHolding,
    required this.arrivedAt,
    required this.onOpen,
    this.visit,
    this.checking = false,
    this.header,
  });

  final String batchCode;
  final String status;
  final String crabType;
  final bool hasHolding;
  final DateTime? arrivedAt;

  /// Buổi thu hoạch của Lô lưu nuôi; điểm danh và tạm dừng nằm ở thẻ [header].
  final HarvestVisit? visit;

  /// Chưa biết Lô có lịch thu hoạch hay không.
  final bool checking;
  final Widget? header;

  /// Đã vào tab này thì trang cha giữ nguyên, không nhảy sang Chờ duyệt khi con vừa cân có đề xuất.
  final VoidCallback onOpen;

  @override
  ConsumerState<WeighTab> createState() => _WeighTabState();
}

class _WeighTabState extends ConsumerState<WeighTab> {
  bool _busy = false;
  String? _stationNote;

  WeighKey get _key =>
      (batchCode: widget.batchCode, status: widget.status, crabType: widget.crabType, hasHolding: widget.hasHolding);

  @override
  void initState() {
    super.initState();
    widget.onOpen();
  }

  void _changed() {
    ref.invalidate(weighBoardProvider(_key));
    ref.invalidate(gradeDecisionsProvider(widget.batchCode));
    ref.invalidate(gradingSummaryProvider(widget.batchCode));
  }

  Future<void> _run(Future<void> Function() action, String done) async {
    setState(() => _busy = true);
    try {
      await action();
      if (mounted) showAppToast(context, done);
    } catch (error) {
      if (mounted) showAppToast(context, workError(error), error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Future<void> _checkIn() => _run(() async {
    await ref.read(weighRepositoryProvider).checkIn(widget.batchCode);
    ref.invalidate(qcTasksProvider);
  }, 'Đã điểm danh tại trại.');

  /// Mở lượt cho một con. Trạm phải được giữ cho đúng Lô này trước; trạm đang bận việc khác thì máy chủ từ chối.
  Future<MeasureSession> _open(MeasureBoard board, WaitingCrab crab, String? station) async {
    if (_stationNote != null) setState(() => _stationNote = null);
    if (station == null) {
      final measure = ref.read(measureRepositoryProvider);
      // Con đã có đề xuất thì đo lại trên đúng lượt đo tay cũ; lượt mới sẽ bị máy chủ từ chối ghi số.
      final pending = board.decisions.where((d) => d.crabCode == crab.crabCode && (d.status == 'Draft' || d.status == 'Hold')).firstOrNull;
      if (pending == null) return measure.openSession(crabCode: crab.crabCode);
      final old = (await measure.session(pending.sessionNo)).session;
      if (!old.isManual) throw const WorkRefusal('Con này đã có đề xuất từ trạm. Sửa số đo ở tab Chờ duyệt.');
      return old;
    }
    final repo = ref.read(weighRepositoryProvider);
    final code = widget.batchCode;
    final work = await repo.work(code, station);
    if (work.busy || (work.id != null && (work.mode != 'Grading' || work.reference != code))) {
      if (mounted) {
        setState(() => _stationNote = 'Trạm $station đang làm việc khác. Nhờ người nuôi kết thúc lượt đó, hoặc bật đo tay trong "Tuỳ chọn".');
      }
    } else if (work.id == null) {
      await repo.setWork(code, station, expectedId: null, hold: true);
    }
    // Đọc lại lúc mở lượt: web có thể vừa gắn mã, và số của con đã phân hạng vẫn còn hiệu lực.
    final tags = stationTagsOf(board.crabs, await ref.read(measureRepositoryProvider).crabsOf(code));
    return repo.openAtStation(code, station, crabCode: crab.crabCode, prefix: tags.prefix, number: tags.numbers[crab.crabCode]!);
  }

  Future<void> _release(String station) => _run(() async {
    final repo = ref.read(weighRepositoryProvider);
    final work = await repo.work(widget.batchCode, station);
    if (work.id != null && work.reference == widget.batchCode) {
      await repo.setWork(widget.batchCode, station, expectedId: work.id, hold: false);
    }
  }, 'Trạm $station không còn giữ cho lô này.');

  @override
  Widget build(BuildContext context) {
    if (widget.checking) return const Center(child: CircularProgressIndicator());
    final visit = widget.visit;
    if (visit != null && !visit.canMeasure) {
      return _page([
        QcNote(
          !visit.arrivedToday
              ? 'Điểm danh ở thẻ Buổi thu hoạch phía trên rồi mới cân được.'
              : visit.paused
              ? 'Buổi kiểm đang tạm dừng.'
              : 'Chờ người nuôi bắt đầu thu hoạch.',
        ),
      ]);
    }
    final arrived = visit != null ? visit.arrivedAt ?? DateTime.now() : widget.arrivedAt;
    if (arrived == null) return _page([_checkInCard(context)]);
    final provider = weighBoardProvider(_key);
    return AsyncContent<MeasureBoard>(
      value: keepData(ref.watch(provider)),
      onRefresh: () => ref.refresh(provider.future),
      data: (board) => _page(_content(board, arrived)),
    );
  }

  Widget _page(List<Widget> children) => ListView(
    physics: const AlwaysScrollableScrollPhysics(),
    padding: const EdgeInsets.fromLTRB(20, 8, 20, 28),
    children: [?widget.header, ...children],
  );

  Widget _checkInCard(BuildContext context) => AppCard(
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        Text('Điểm danh tại trại', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 6),
        const Text('Tới nơi rồi mới bấm. Sau khi điểm danh bạn mới cân được cua của lô này.'),
        const SizedBox(height: 14),
        FilledButton.icon(
          onPressed: _busy ? null : _checkIn,
          icon: const Icon(Icons.location_on_outlined),
          label: Text(_busy ? 'Đang ghi…' : 'Tôi đã có mặt tại trại'),
        ),
      ],
    ),
  );

  /// Con đang chờ kết luận hộp trống hoặc cua chết không được mở lượt.
  MeasureBoard _workable(MeasureBoard board) {
    final held = widget.visit?.underCheck ?? const <String>{};
    if (held.isEmpty) return board;
    return MeasureBoard(
      batch: board.batch,
      summary: board.summary,
      decisions: board.decisions,
      crabs: [for (final c in board.crabs) if (!held.contains(c.crabCode)) c],
      stations: board.stations,
      sessions: board.sessions,
    );
  }

  List<Widget> _content(MeasureBoard full, DateTime arrived) {
    final board = _workable(full);
    final verifying = widget.visit?.verifying ?? 0;
    final sessions = ref.read(activeSessionsProvider.notifier);
    final picked = ref.watch(activeSessionsProvider.select((all) => all[widget.batchCode]));
    // Mở lại ứng dụng vẫn thấy lượt đang chờ, vì trạm chỉ nhận một lượt mỗi lần.
    final waiting = board.sessions.where((s) => s.isOpenOrReceived).firstOrNull;
    final ActiveSession? active = picked ?? (waiting == null ? null : (sessionNo: waiting.sessionNo, slotCode: null));
    final station = board.sessions.where((s) => s.sessionNo == active?.sessionNo).firstOrNull?.stationCode;
    return [
      Text(
        'Đã điểm danh lúc ${formatTime(arrived)} ${formatDate(arrived)}. Người nuôi bắt cua đưa tới, bạn cân rồi duyệt hạng.',
        style: Theme.of(context).textTheme.bodySmall,
      ),
      const SizedBox(height: 12),
      if (active != null)
        SessionCard(
          key: ValueKey(active.sessionNo),
          sessionNo: active.sessionNo,
          slotCode: active.slotCode,
          roe: board.batch.isRoe,
          closeLabel: 'Cân con tiếp theo',
          footer: station == null
              ? null
              : _StationStart(batchCode: widget.batchCode, stationCode: station, sessionNo: active.sessionNo),
          onClose: () {
            sessions.close(widget.batchCode);
            _changed();
          },
          onChanged: _changed,
        )
      else if (board.summary.notMeasured == 0 && verifying > 0)
        QcNote('Còn $verifying con chờ kết luận hộp trống hoặc cua chết, chưa xong buổi kiểm.')
      else if (board.summary.notMeasured == 0)
        const EmptyState(
          icon: Icons.check_circle_outline_rounded,
          title: 'Đã cân hết cua của lô',
          message: 'Sang tab Chờ duyệt để duyệt hạng các con còn lại.',
        )
      else ...[
        if (_stationNote != null) ...[
          Text(_stationNote!, style: const TextStyle(color: AppColors.warning)),
          const SizedBox(height: 10),
        ],
        CrabPicker(
          board: board,
          open: (crab, code) => _open(board, crab, code),
          onOpened: (session, crab) {
            sessions.show(widget.batchCode, session.sessionNo, slotCode: crab.slotCode);
            _changed();
          },
        ),
      ],
      if (active == null)
        for (final s in board.stations)
          Padding(
            padding: const EdgeInsets.only(top: 8),
            child: TextButton(onPressed: _busy ? null : () => _release(s.code), child: Text('Cân xong, trả trạm ${s.code}')),
          ),
    ];
  }
}

/// Số liệu trạm báo về và nút bắt đầu cân, chỉ bấm được khi trạm đã nhận đúng lượt này.
class _StationStart extends ConsumerStatefulWidget {
  const _StationStart({required this.batchCode, required this.stationCode, required this.sessionNo});
  final String batchCode;
  final String stationCode;
  final String sessionNo;

  @override
  ConsumerState<_StationStart> createState() => _StationStartState();
}

class _StationStartState extends ConsumerState<_StationStart> {
  static const _every = Duration(seconds: 2);
  Timer? _timer;
  StationRuntimeReport? _runtime;
  StationCommandStatus? _command;
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    _poll();
  }

  @override
  void dispose() {
    _timer?.cancel();
    super.dispose();
  }

  Future<void> _poll() async {
    StationRuntimeReport? next;
    try {
      next = await ref.read(weighRepositoryProvider).runtime(widget.batchCode, widget.stationCode);
    } catch (_) {
      // Mất mạng nhất thời: giữ số cũ, lần sau hỏi lại.
    }
    if (!mounted) return;
    // Máy chủ chỉ giữ lệnh bắt đầu 12 giây, nên lệnh cũ không được khoá nút mãi.
    setState(() {
      _runtime = next ?? _runtime;
      if (next != null && !next.busy && next.webStartReady) _command = null;
    });
    _timer = Timer(_every, _poll);
  }

  Future<void> _start() async {
    setState(() => _busy = true);
    try {
      final command = await ref.read(weighRepositoryProvider).start(widget.batchCode, widget.stationCode, widget.sessionNo);
      if (mounted) setState(() => _command = command);
    } catch (error) {
      if (mounted) showAppToast(context, workError(error), error: true);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) => StationRuntimeCard(
    stationCode: widget.stationCode,
    runtime: _runtime,
    weightSamples: const [],
    startCmd: _command,
    busy: _busy,
    onStartScale: _runtime?.sessionNo == widget.sessionNo ? _start : null,
  );
}
