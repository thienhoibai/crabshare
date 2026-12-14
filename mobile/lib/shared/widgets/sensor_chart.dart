import 'dart:math' as math;

import 'package:material_ui/material_ui.dart';

import '../../app/theme/app_theme.dart';
import '../../core/format/dates.dart';
import 'app_ui.dart';

/// Một điểm dữ liệu theo thời gian cho biểu đồ cảm biến (nhiệt độ, độ mặn, pH).
class SensorPoint {
  const SensorPoint(this.time, this.value);

  final DateTime time;
  final double value;
}

/// Biểu đồ đường thuần `CustomPainter` đồng bộ biểu đồ Recharts của Web.
/// Hỗ trợ đường ngưỡng [minThreshold] / [maxThreshold], chạm chọn điểm xem chi tiết.
class SensorLineChart extends StatefulWidget {
  const SensorLineChart({
    super.key,
    required this.title,
    required this.unit,
    required this.points,
    this.color,
    this.minThreshold,
    this.maxThreshold,
    this.decimals = 1,
    this.height = 176,
  });

  final String title;
  final String unit;
  final List<SensorPoint> points;
  final Color? color;
  final double? minThreshold;
  final double? maxThreshold;
  final int decimals;
  final double height;

  @override
  State<SensorLineChart> createState() => _SensorLineChartState();
}

class _SensorLineChartState extends State<SensorLineChart> {
  int? _selectedIndex;

  String _fmt(double v) => v.toStringAsFixed(widget.decimals);

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final lineColor = widget.color ?? palette.accent;
    final pts = [...widget.points]..sort((a, b) => a.time.compareTo(b.time));

    if (pts.isEmpty) {
      return AppCard(
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(widget.title, style: Theme.of(context).textTheme.titleMedium),
            const SizedBox(height: 8),
            Text(
              'Chưa có dữ liệu đo trong khoảng thời gian này.',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        ),
      );
    }

    final latest = pts.last;
    final selected = _selectedIndex != null && _selectedIndex! < pts.length
        ? pts[_selectedIndex!]
        : latest;
    final minVal = pts.map((e) => e.value).reduce(math.min);
    final maxVal = pts.map((e) => e.value).reduce(math.max);

    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      widget.title,
                      style: Theme.of(context).textTheme.titleMedium,
                    ),
                    Text(
                      '${formatDayMonth(selected.time)} ${formatTime(selected.time)}',
                      style: Theme.of(context).textTheme.bodySmall,
                    ),
                  ],
                ),
              ),
              Text(
                '${_fmt(selected.value)}${widget.unit.isEmpty ? '' : ' ${widget.unit}'}',
                style: AppFonts.figure(22, color: lineColor),
              ),
            ],
          ),
          const SizedBox(height: 10),
          LayoutBuilder(
            builder: (context, constraints) {
              void selectAt(double dx) {
                if (pts.length == 1) {
                  setState(() => _selectedIndex = 0);
                  return;
                }
                final ratio = (dx / constraints.maxWidth).clamp(0.0, 1.0);
                final idx = (ratio * (pts.length - 1)).round();
                if (_selectedIndex != idx) setState(() => _selectedIndex = idx);
              }

              return GestureDetector(
                onTapDown: (d) => selectAt(d.localPosition.dx),
                onHorizontalDragUpdate: (d) => selectAt(d.localPosition.dx),
                onHorizontalDragEnd: (_) => setState(() => _selectedIndex = null),
                child: SizedBox(
                  height: widget.height,
                  width: double.infinity,
                  child: CustomPaint(
                    painter: _SensorChartPainter(
                      points: pts,
                      color: lineColor,
                      gridColor: palette.border,
                      labelColor: palette.inkMuted,
                      minThreshold: widget.minThreshold,
                      maxThreshold: widget.maxThreshold,
                      selectedIndex: _selectedIndex,
                    ),
                  ),
                ),
              );
            },
          ),
          const SizedBox(height: 8),
          Wrap(
            spacing: 12,
            runSpacing: 4,
            children: [
              Text(
                'Thấp nhất: ${_fmt(minVal)} · Cao nhất: ${_fmt(maxVal)}${widget.unit.isEmpty ? '' : ' ${widget.unit}'}',
                style: Theme.of(context).textTheme.bodySmall,
              ),
              if (widget.minThreshold != null || widget.maxThreshold != null)
                Text(
                  'Ngưỡng: ${widget.minThreshold != null ? _fmt(widget.minThreshold!) : '—'}–${widget.maxThreshold != null ? _fmt(widget.maxThreshold!) : '—'}',
                  style: Theme.of(context).textTheme.bodySmall,
                ),
            ],
          ),
        ],
      ),
    );
  }
}

class _SensorChartPainter extends CustomPainter {
  _SensorChartPainter({
    required this.points,
    required this.color,
    required this.gridColor,
    required this.labelColor,
    this.minThreshold,
    this.maxThreshold,
    this.selectedIndex,
  });

  final List<SensorPoint> points;
  final Color color;
  final Color gridColor;
  final Color labelColor;
  final double? minThreshold;
  final double? maxThreshold;
  final int? selectedIndex;

  @override
  void paint(Canvas canvas, Size size) {
    const padV = 12.0;
    const padH = 6.0;
    final chartW = size.width - padH * 2;
    final chartH = size.height - padV * 2;
    if (chartW <= 0 || chartH <= 0) return;

    final values = <double>[
      for (final p in points) p.value,
      ?minThreshold,
      ?maxThreshold,
    ];
    var minY = values.reduce(math.min);
    var maxY = values.reduce(math.max);
    if ((maxY - minY).abs() < 0.001) {
      minY -= 1;
      maxY += 1;
    } else {
      final margin = (maxY - minY) * 0.12;
      minY -= margin;
      maxY += margin;
    }

    double yFor(double v) =>
        padV + chartH - ((v - minY) / (maxY - minY)) * chartH;

    final gridPaint = Paint()
      ..color = gridColor
      ..strokeWidth = 1;
    for (var i = 0; i <= 3; i++) {
      final y = padV + chartH * (i / 3);
      canvas.drawLine(Offset(padH, y), Offset(size.width - padH, y), gridPaint);
    }

    void drawThreshold(double? v) {
      if (v == null) return;
      final y = yFor(v);
      final p = Paint()
        ..color = color.withValues(alpha: 0.45)
        ..strokeWidth = 1.2;
      const dash = 5.0;
      var x = padH;
      while (x < size.width - padH) {
        canvas.drawLine(
          Offset(x, y),
          Offset(math.min(x + dash, size.width - padH), y),
          p,
        );
        x += dash * 2;
      }
    }

    drawThreshold(minThreshold);
    drawThreshold(maxThreshold);

    final path = Path();
    final area = Path();
    final offsets = <Offset>[];
    for (var i = 0; i < points.length; i++) {
      final x = points.length == 1
          ? padH + chartW / 2
          : padH + chartW * (i / (points.length - 1));
      final y = yFor(points[i].value);
      offsets.add(Offset(x, y));
      if (i == 0) {
        path.moveTo(x, y);
        area.moveTo(x, padV + chartH);
        area.lineTo(x, y);
      } else {
        path.lineTo(x, y);
        area.lineTo(x, y);
      }
    }
    area.lineTo(offsets.last.dx, padV + chartH);
    area.close();

    canvas.drawPath(
      area,
      Paint()
        ..shader = LinearGradient(
          begin: Alignment.topCenter,
          end: Alignment.bottomCenter,
          colors: [color.withValues(alpha: 0.22), color.withValues(alpha: 0.0)],
        ).createShader(Rect.fromLTWH(padH, padV, chartW, chartH)),
    );

    canvas.drawPath(
      path,
      Paint()
        ..color = color
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2.4
        ..strokeCap = StrokeCap.round
        ..strokeJoin = StrokeJoin.round,
    );

    final highlight = selectedIndex ?? (offsets.length - 1);
    final pt = offsets[highlight.clamp(0, offsets.length - 1)];
    if (selectedIndex != null) {
      canvas.drawLine(
        Offset(pt.dx, padV),
        Offset(pt.dx, padV + chartH),
        Paint()
          ..color = labelColor.withValues(alpha: 0.35)
          ..strokeWidth = 1,
      );
    }
    canvas.drawCircle(pt, 5, Paint()..color = Colors.white);
    canvas.drawCircle(pt, 3.6, Paint()..color = color);
  }

  @override
  bool shouldRepaint(covariant _SensorChartPainter old) =>
      old.points != points ||
      old.selectedIndex != selectedIndex ||
      old.color != color ||
      old.minThreshold != minThreshold ||
      old.maxThreshold != maxThreshold;
}

/// Đồ thị sparkline nhỏ gọn cho dao động Load Cell HX711 của trạm GradeAI.
class SparklineChart extends StatelessWidget {
  const SparklineChart({
    super.key,
    required this.values,
    this.color,
    this.height = 54,
  });

  final List<double> values;
  final Color? color;
  final double height;

  @override
  Widget build(BuildContext context) {
    final palette = AppPalette.of(context);
    final c = color ?? palette.accent;
    if (values.length < 2) {
      return SizedBox(
        height: height,
        child: Center(
          child: Text(
            'Đang thu thập mẫu dao động…',
            style: Theme.of(context).textTheme.bodySmall,
          ),
        ),
      );
    }
    return SizedBox(
      height: height,
      width: double.infinity,
      child: CustomPaint(painter: _SparkPainter(values, c, palette.border)),
    );
  }
}

class _SparkPainter extends CustomPainter {
  _SparkPainter(this.values, this.color, this.gridColor);
  final List<double> values;
  final Color color;
  final Color gridColor;

  @override
  void paint(Canvas canvas, Size size) {
    var minV = values.reduce(math.min);
    var maxV = values.reduce(math.max);
    if ((maxV - minV).abs() < 0.01) {
      minV -= 1;
      maxV += 1;
    }
    final path = Path();
    for (var i = 0; i < values.length; i++) {
      final x = size.width * (i / (values.length - 1));
      final y =
          4 +
          (size.height - 8) * (1 - (values[i] - minV) / (maxV - minV));
      if (i == 0) {
        path.moveTo(x, y);
      } else {
        path.lineTo(x, y);
      }
    }
    canvas.drawLine(
      Offset(0, size.height / 2),
      Offset(size.width, size.height / 2),
      Paint()
        ..color = gridColor
        ..strokeWidth = 1,
    );
    canvas.drawPath(
      path,
      Paint()
        ..color = color
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2
        ..strokeCap = StrokeCap.round
        ..strokeJoin = StrokeJoin.round,
    );
  }

  @override
  bool shouldRepaint(covariant _SparkPainter old) =>
      old.values != values || old.color != color;
}
