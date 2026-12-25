import 'dart:async';

import 'package:dio/dio.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:material_ui/material_ui.dart' show AppLifecycleListener;

import '../../../core/api/api_client.dart';
import '../../../core/api/json.dart';
import '../../../core/auth/session.dart';
import 'qc_models.dart';

/// Việc được phân và thông tin chung của Lô, dùng ở mọi màn của khu kiểm phẩm.
abstract interface class QcTaskRepository {
  Future<List<QcTask>> tasks();
  Future<BatchHead> batchHead(String batchCode);
  Future<void> respondSchedule(
    int assignmentId, {
    required String decision,
    required int scheduleVersion,
    String? reason,
  });
  Future<void> checkInSchedule(int assignmentId);
}

class ApiQcTaskRepository implements QcTaskRepository {
  ApiQcTaskRepository(this.dio);
  final Dio dio;

  @override
  Future<List<QcTask>> tasks() async => [for (final j in await dio.getList('/api/qc/tasks')) QcTask.fromJson(j)];

  @override
  Future<BatchHead> batchHead(String batchCode) async =>
      BatchHead.fromJson(await dio.getJson('/api/batches/${Uri.encodeComponent(batchCode)}'));

  @override
  Future<void> respondSchedule(
    int assignmentId, {
    required String decision,
    required int scheduleVersion,
    String? reason,
  }) async {
    await dio.postJson(
      '/api/qc/assignments/$assignmentId/respond',
      data: {
        'decision': decision,
        'scheduleVersion': scheduleVersion,
        if (reason != null && reason.trim().isNotEmpty) 'reason': reason.trim(),
      },
    );
  }

  @override
  Future<void> checkInSchedule(int assignmentId) async {
    await dio.postJson('/api/qc/assignments/$assignmentId/check-in');
  }
}

final qcTaskRepositoryProvider = Provider<QcTaskRepository>((ref) => ApiQcTaskRepository(ref.watch(dioProvider)));

/// Mã người dùng đang đăng nhập, để biết việc nào, phiếu nào là của tôi.
final myUserIdProvider = Provider<int?>((ref) => ref.watch(sessionProvider.select((s) => s.user?.userId)));

/// Còn bao lâu thì hỏi lại việc: mỗi phút, hoặc sớm hơn nếu sắp tới hạn trả lời hay đầu, cuối khung hẹn, để nút không đứng ở
/// tình trạng cũ.
Duration nextTaskReload(Iterable<QcTask> tasks, DateTime now) {
  var wait = const Duration(minutes: 1);
  for (final t in tasks) {
    for (final mark in [t.responseDueAt, t.slotStartsAt, t.slotEndsAt]) {
      if (mark == null || !mark.isAfter(now)) continue;
      final left = mark.difference(now) + const Duration(milliseconds: 500);
      if (left < wait) wait = left;
    }
  }
  return wait;
}

/// Việc đang chờ của tôi. Tự hỏi lại theo [nextTaskReload] vì việc được phân bất kỳ lúc nào, và hỏi ngay khi mở lại ứng dụng.
final qcTasksProvider = FutureProvider.autoDispose<List<QcTask>>((ref) async {
  if (ref.watch(myUserIdProvider) == null) return const [];
  var timer = Timer(const Duration(minutes: 1), ref.invalidateSelf);
  ref.onDispose(() => timer.cancel());
  final lifecycle = AppLifecycleListener(onResume: ref.invalidateSelf);
  ref.onDispose(lifecycle.dispose);
  final tasks = await ref.watch(qcTaskRepositoryProvider).tasks();
  if (ref.mounted) {
    timer.cancel();
    timer = Timer(nextTaskReload(tasks, DateTime.now()), ref.invalidateSelf);
  }
  return tasks;
}, retry: (_, _) => null);

final batchHeadProvider = FutureProvider.autoDispose.family<BatchHead, String>(
  (ref, code) => ref.watch(qcTaskRepositoryProvider).batchHead(code),
  retry: (_, _) => null,
);
