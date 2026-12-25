# WF3: tự động phân QC thăm trại giữa vụ và lịch QC của Admin

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Mọi Lô cần biên bản giữa vụ đều có một lịch thăm hoặc một việc đang chờ Admin; Admin theo dõi mọi việc QC ở một trang.

**Architecture:** Một dịch vụ điều phối (`Features/Quality/MidCycleVisitScheduler`) dùng chung cho job, thao tác Admin, QC phản hồi và thay đổi trạng thái Lô. Lịch thật nằm ở `qc_record` (QcAssignment); việc chưa có QC nằm ở bảng điều phối mới; thông báo ghi cùng giao dịch, phát sau commit.

**Tech Stack:** .NET 10, EF Core, SQL Server LocalDB, DbUp; React/TS + Playwright; Flutter + Riverpod.

**Spec:** `CrabShare-WF03-Tu-dong-phan-QC-tham-trai-va-lich-Admin.md` (tài liệu bàn giao của nhóm, ngoài repo). Nhánh `feat/wf03-midcycle-qc-schedule` từ `origin/develop@623846f3`.

## Global Constraints

- Lô áp dụng: `BatchMode=P`, `HasHolding`, `CreditA1`, `InProduction`, có mốc `MidCycle` chưa `Released`, còn cần biên bản. Lô khác giữ luồng cũ, vẫn hiện trên trang Admin.
- T0 = `GetAuthoritativeStockedAtAsync(officialOnly: true)`; M = `ComputeMidCycleEligibleAt`; E = max(M, `ReleasedAt` của mốc nhận cua bắt buộc). Chưa giải ngân mốc nhận cua thì không mời QC.
- Tự phân từ E − 48 giờ; khung có giờ bắt đầu ≥ E và kết thúc ≤ E + 48 giờ. Hai hằng số 48 giờ tách riêng.
- Hạn phản hồi: dùng `QcResponsePolicy`; tối đa `QcScheduleAutoAssignMaxAttempts` lần mời mỗi khung; không nhận khi `now >= ResponseDueAt` hoặc khung đã bắt đầu.
- Không GPS ngoài 2.000 m, không xung đột lợi ích, không trùng khung, không đặt lùi ngày, không tự duyệt biên bản hay chuyển tiền.
- Chủ hộ chỉ thấy lịch QC đã nhận. Admin đọc/chưa đọc theo từng tài khoản.
- Migration mới `V113`; không sửa migration cũ; không chạy seed trên dữ liệu thật; test không gửi email thật.
- Commit/push chỉ khi người dùng yêu cầu.

## Quyết định tự chọn (nêu lại trong PR)

1. Tự phân **tắt mặc định** qua tham số `MidCycleVisitAutoAssignEnabled` (0/1), vì backend tự triển khai khi merge còn app QC phát hành tay. Tắt = không tạo lời mời mới; lịch đã phát vẫn được xử lý và giám sát.
2. Khi tham số tắt, `POST /api/admin/batches/{code}/site-visits` giữ hành vi cũ; khi bật, Lô áp dụng đi qua dịch vụ điều phối.
3. Sự cố lịch QC nằm ở bảng riêng `qc_visit_alert`, chỉ Admin thấy. Không dùng `care_record` (bảng cảnh báo mà người nuôi và nhà đầu tư cũng đọc). Mục Cảnh báo của Admin có lối sang khối "Cần xử lý".
4. QC báo bận sau khi nhận dùng quyết định `Withdraw` (trước giờ bắt đầu khung).
5. Trại của Lô: `DispatchSiteId` nếu là trại đang hoạt động của hộ; nếu không, trại duy nhất; nếu nhiều thì trại mặc định duy nhất; còn lại chuyển Admin.

6. Cảnh báo thiếu QC (mục 4.4): mức `Normal` (đã chuyển Admin trước E − 24 giờ), `Early` (từ E − 24 giờ), `Urgent` (từ E). Báo khi mở, khi nâng khẩn và khi chuyển Admin; lên `Early` trong lúc đã chờ Admin thì không báo thêm. E đổi thì đóng và xét lại.
7. Vòng kiểm lại do Admin mở: E = lúc yêu cầu, chỉ nâng khẩn sau 24 giờ chưa có QC nhận, vì Admin vừa bấm yêu cầu.
8. Đã chuyển Admin vì hết phương án: mỗi lượt quét vẫn dò im lặng, chỉ mở lại khi thật sự có QC và khung phù hợp (mục 4.3 "có thay đổi làm điều kiện khả thi trở lại"). Riêng lịch Admin tự thu hồi thì chờ Admin.
9. Admin bấm Thử lại hoặc Bố trí thì xoá danh sách loại trừ của vòng (QC đã từ chối hoặc quá hạn được bốc lại); Khi việc đã chuyển cho Admin thì Admin được mời đích danh một QC, kể cả người ngoài địa bàn, kèm lý do (đổi theo yêu cầu ngày 25/12/2026); lịch hệ thống còn tự điều phối vẫn bốc ngẫu nhiên.
10. Tự phân đang tắt: vẫn lập danh sách và cảnh báo theo mục 4.4, không gửi lời mời.

## Review Focus

1. Job và Admin cùng tạo lịch: chỉ một lịch đang mở, mỗi người một thông báo.
2. QC bấm nhận đúng lúc hết hạn trong khi job đang phân lại: đúng một kết quả cuối.
3. Mốc nhận cua giải ngân muộn sau M + 48 giờ: E tính lại theo ngày giải ngân, không báo quá hạn oan.
4. Lô có biên bản hợp lệ cũ hoặc lịch thủ công không khung: không mời trùng, vẫn nộp được.
5. Lỗi SMTP: lịch giữ nguyên, chỉ kênh email được gửi lại.

## Tasks

### Task 1: Chính sách thời gian và khung giờ (QC02, QC03, QC05, demo mục 3)

**Files:** Create `Features/Quality/MidCycleVisitPolicy.cs`; Test `tests/CrabShare.Api.Tests/MidCycleVisitPolicyTests.cs`.

**Produces:** `record VisitSlot(DateOnly Date, string Code, DateTimeOffset Start, DateTimeOffset End, DateTimeOffset ResponseDueAt, bool Urgent)`; `static class MidCycleVisitPolicy { TimeSpan LeadTime, Grace; DateTimeOffset EligibleAt(DateTimeOffset t0, short cycleDays, DateTimeOffset? previousReleasedAt); IReadOnlyList<VisitSlot> AutoSlots(DateTimeOffset eligibleAt, DateTimeOffset now, QcSlaSettings sla); VisitSlot? ManualSlot(DateOnly date, string code, DateTimeOffset eligibleAt, DateTimeOffset now, QcSlaSettings sla); }`

- [ ] Test đỏ → cài đặt → xanh.

### Task 2: Luật chọn biên bản dùng chung với giải ngân

**Files:** Create `Features/Quality/MidCycleReportRule.cs`; Modify `Features/Payments/DisbursementService.cs` (khối `case "MidCycle"`); Test `MidCycleReportRuleTests.cs` và chạy lại `Wf04DisbursementM1M2`.

**Produces:** `record MidCycleVisit(string ReportNo, DateTimeOffset VisitedAt, DateTimeOffset CreatedAt, string? Outcome, int CrabsSeen, int? Expected)`; `MidCycleReportRule.Evaluate(IReadOnlyList<MidCycleVisit>, DateTimeOffset visitedAfter) -> (DateTimeOffset? ValidVisitAt, MidCycleVisit? BlockingAnomaly)`; thêm `LoadAsync(AppDbContext, long batchId, ct)`.

- [ ] Test đỏ → trích hàm, giữ nguyên thông báo lỗi của cổng → xanh.

### Task 3: V104, thực thể và dịch vụ điều phối (QC01, QC04, QC06–QC11, QC26)

**Files:** Create `database/migrations/V113__midcycle_qc_schedule.sql`, `Features/Quality/MidCycleVisitScheduler.cs`, `Features/Quality/MidCycleVisitJob.cs`, `Features/Quality/QcNotices.cs`, `Infrastructure/Persistence/QcScheduleEntities.Custom.cs`; Modify `AppDbContext*`, `PlatformParameters.cs` (ParamKeys), `FeatureRegistry.cs`, `AlertDtos.cs`; Test `Br15/MidCycleVisitTests.cs`.

**Produces:** bảng `qc_visit_dispatch(dispatch_id, batch_id, round_no, round_key, state, reason, eligible_at, current_assignment_id, request_reason, requested_by, escalated_at, version, created_at, updated_at)` unique `(batch_id, round_no)`; bảng `qc_notice(notice_id, event_key, recipient_user_id, channel, kind, batch_id, assignment_id, title, body, link, severity, created_at, sent_at, attempts, last_error, read_at)` unique `(event_key, recipient_user_id, channel)`; cột `qc_record.decline_scope`, `qc_record.late_reason`. bảng `qc_visit_alert(alert_id, dispatch_id, batch_id, kind, level, reason, message, eligible_at, opened_at, urgent_at, closed_at, close_reason)`, mỗi `(dispatch_id, kind)` tối đa một dòng đang mở; `kind`: `NoConfirmedQc|ReceiptPending|DataError|Anomaly|ReportMissing`. State: `Waiting|Open|NeedsAdmin|Completed|Stopped`. Reason: `WaitingReceiptMilestone|DataError|SiteMissing|SiteAmbiguous|SiteProvinceMissing|NoEligibleQc|NoFeasibleSlot|WindowExpired|Anomaly|Revoked|ReportMissing`. `MidCycleVisitScheduler.RunAsync(ct)`, `ReconcileBatchAsync(long batchId, ct)`.

- [ ] Test đỏ → cài đặt → xanh.

### Task 3b: Cảnh báo sớm trước 24 giờ (QC31–QC37)

**Files:** Modify `MidCycleVisitScheduler.cs`; Test `Br15/MidCycleVisitAlertTests.cs`.

- [ ] Test đỏ → cài đặt → xanh.

### Task 4: Phản hồi QC, hết hạn, nhắc, quá giờ, thu hồi, nộp biên bản (QC13–QC18, QC21, QC24, QC25)

**Files:** Modify `MidCycleVisitScheduler.cs`, `SiteVisitService.cs`, `QcAssignmentService.cs` (địa điểm theo `ScheduleSiteId`, trường mới của `QcTaskResponse`), `DisbursementService.cs` (chạy bù sau khi giải ngân mốc nhận cua); Test `Br15/MidCycleVisitTests.cs`.

**Produces:** `POST /api/qc/site-visits/{assignmentId}/response {decision: Accept|Decline|Withdraw, reason?, declineScope?: Slot|Visit, scheduleVersion}`; `SiteVisitReportRequest.LateReason`; mã lỗi `qc.response_expired`, `qc.schedule_changed`, `sitevisit.not_accepted`, `sitevisit.before_slot`, `sitevisit.late_reason_required`; `QcTaskResponse` thêm `SlotStartsAt, SlotEndsAt, CanRespond, CanWithdraw, CanSubmit, BlockedReason`.

- [ ] Test đỏ → cài đặt → xanh.

### Task 5: API Admin, người nuôi, thông báo và email (QC12, QC17, QC19, QC20, QC22, QC23, QC27–QC29)

**Files:** Create `Features/Quality/QcScheduleService.cs`, `QcScheduleController.cs`; Modify `SiteVisitService.cs`, `AlertService*.cs`, `WorkflowEmailNotifier.cs`; Test `Br15/QcScheduleApiTests.cs`, `WorkflowEmailNotifierTests.cs`.

**Produces:** `GET /api/admin/qc-schedule`, `GET /api/admin/qc-schedule/{assignmentId}`, `POST /api/admin/batches/{code}/mid-cycle-visit/actions {action: Retry|Arrange|Reschedule|Revoke|Recheck, version, date?, slotCode?, reason?}`, `GET /api/admin/qc-notices`, `POST /api/admin/qc-notices/{id}/read`, `POST /api/admin/qc-notices/read-all`, `GET /api/batches/{code}/mid-cycle-visit`; `IWorkflowEmailNotifier.TrySendQcNoticeAsync(long userId, string subject, string body, string link, ct) -> bool`.

- [ ] Test đỏ → cài đặt → xanh.

### Task 6: Web (Admin, QC, người nuôi)

**Files:** sinh lại `web/src/shared/api/api.gen.ts`; Create trang `/admin/qc-schedule`; Modify `AdminHub.tsx`, `routesA.tsx`, `AdminBatchQc.tsx`, `features/qc/*`, `operator/batch/tabs/HoldingTab.tsx`, `parameterMeta.ts`, `status.ts`; Test `web/tests/qc-schedule.spec.ts`.

- [ ] Test đỏ → cài đặt → xanh; `tsc`, `lint`, `build`.

### Task 7: Mobile QC

**Files:** `mobile/lib/features/qc/*`, `shared/status_labels.dart`; Test `mobile/test/qc_midcycle_visit_test.dart`.

- [ ] Test đỏ → cài đặt → xanh; `flutter analyze`, `flutter test`.

### Task 8: Kiểm tra toàn bộ và review

- [ ] `dotnet test backend/CrabShare.sln`, web lint/build/Playwright, `flutter analyze`/`test`, một lượt review độc lập toàn nhánh.
