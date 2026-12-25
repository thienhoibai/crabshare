# Giới hạn 10 người, trần 40%, chống trùng CCCD, ký trước trả sau — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Lô gọi vốn mới có tối đa 10 người góp, mỗi người tối đa 40%, một CCCD một tài khoản, nhà đầu tư ký hợp đồng rồi mới thấy mã chuyển khoản.

**Architecture:** Lúc Admin duyệt, lô nhận `funding_policy_version = 1` cùng mức góp thấp nhất, cao nhất đã tính sẵn. Mọi quy tắc mới chỉ chạy khi cột này có giá trị; lô cũ để trống và chạy y như trước (cách làm giống `survival_policy_version` của V102). Phép tính nằm trong lớp thuần `FundingPolicy`, máy chủ quyết định, web và mobile chỉ hiển thị.

**Tech Stack:** ASP.NET Core, EF Core, SQL Server, xUnit; React + TypeScript, Playwright; Flutter.

**Spec:** `docs/superpowers/specs/2026-12-23-investor-limit-and-capital-cap-design.md`

## Global Constraints

- Tiền là số nguyên đồng: `long`, `DECIMAL(18,0)`, `number`, `int`. Không dùng số thực cho tiền.
- Chữ trên giao diện là tiếng Việt. Lỗi nghiệp vụ ném `BusinessRuleException(code, message)` (422), trùng ném `ConflictException` (409).
- Đổi tiền, hợp đồng, trạng thái: trong `db.InTransactionAsync`, gọi `audit.LockAsync` trước, ghi `audit.WriteAsync`. Email gửi sau khi commit.
- Không sửa migration đã có. Kế hoạch này dùng V114, V115 và V118; V113, V116, V117 là của `develop`.
- Số CCCD không được vào log, audit, URL, thông báo lỗi. Chỉ lưu mã băm có khóa và 4 số cuối.
- Lô có `funding_policy_version` trống chạy đúng như trước. Test cũ dùng lô loại này không được sửa. Test duyệt lô qua API nhận lô mới, cách xử lý ở Task 1 Step 8.
- `api.gen.ts`, `endpoints.gen.md` không sửa tay: chạy API rồi `node scripts/gen-api-types.mjs` trong `web/`.
- Làm trong worktree riêng tách từ `develop` (`main` chưa có V102 và mẫu CT-2026-07 mà kế hoạch dựa vào); checkout `D:\CODE\crabshare` đang có phiên khác sửa.
- Máy này không cài Flutter: phần mobile kiểm tra bằng CI.
- Ở máy chỉ chạy test liên quan. Toàn bộ Playwright để CI chạy.

## Review Focus

1. Nhập 40% hoặc 10% mà quy đổi lệch 1 đồng do làm tròn: vẫn được nhận, số tiền chỉnh về đúng mức cho phép (Task 2).
2. Nhà đầu tư đã xác minh trước đây, xác minh lại bị trượt: vẫn giữ trạng thái đã xác minh, khoản cũ không ảnh hưởng (Task 3).
3. Người nuôi ký đúng lúc nhà đầu tư bấm rút lại: chỉ một việc thành công, không vừa xác nhận vừa hoàn tiền (Task 6).
4. Ký xong đúng lúc hết 30 phút: báo hết giữ chỗ, không hiện mã chuyển khoản cũ (Task 5, Task 7).
5. Job nhắc chạy lại sau khi máy chủ khởi động lại: mỗi mốc chỉ gửi một email (Task 6).

---

### Task 1: Tính và khóa giới hạn lúc duyệt lô

**Files:**
- Create: `database/migrations/V118__funding_policy_limits.sql`, `backend/src/CrabShare.Api/Features/Funding/FundingPolicy.cs`, `backend/src/CrabShare.Api/Infrastructure/Persistence/FundingEntities.Custom.cs`
- Modify: `Common/Parameters/PlatformParameters.cs`, `Features/Batches/BatchReviewService.cs`, `web/src/features/admin/parameterMeta.ts`
- Test: `FundingPolicyTests.cs`, `FundingPolicyDatabaseTests.cs` (mới, trong `backend/tests/CrabShare.Api.Tests/`), `Br15/Br15Scenario.cs`, `Br15/BatchLifecycleTests.cs`

**Interfaces:**
- Produces: `FundingPolicy.Version = 1`, `OperatorSignHours = 24`, `OperatorRemindHours = 12`, `MaxAbandonedHolds = 2`, `AbandonedHoldWaitHours = 24`, `ShortHoldMinutes = 5`
- Produces: `static (long Min, long Max) FundingPolicy.Limits(long target, long minViable, long minParam, int maxInvestors, decimal maxPct)`
- Produces: `Batch.FundingPolicyVersion` (`int?`), `Batch.MaxInvestorContribution` (`decimal?`), `Contribution.PaidAt` (`DateTimeOffset?`), `Contribution.SignNoticeStage` (`byte`), `ParamKeys.MaxInvestorsPerBatch`, `ParamKeys.MaxInvestorPct`

- [ ] **Step 1: Viết test cho phép tính**

```csharp
[Theory]
[InlineData(20_000_000, 16_000_000, 2_000_000, 8_000_000)]   // ngưỡng 80%
[InlineData(20_000_000, 14_000_000, 2_000_000, 7_000_000)]   // ngưỡng 70%: nửa vốn tối thiểu
[InlineData(5_000_000, 4_000_000, 1_000_000, 2_000_000)]     // sàn 1 triệu
[InlineData(20_000_005, 16_000_004, 2_000_001, 8_000_002)]   // tối thiểu làm tròn lên, tối đa làm tròn thường
public void Limits(long target, long minViable, long min, long max)
    => Assert.Equal((min, max), FundingPolicy.Limits(target, minViable, 1_000_000, 10, 40m));
```

- [ ] **Step 2: Chạy, thấy lỗi biên dịch.** `dotnet test backend/tests/CrabShare.Api.Tests --filter FundingPolicyTests`
- [ ] **Step 3: Viết `FundingPolicy`.** `Min = max(minParam, ceil(target / maxInvestors))`; `Max = min(round(target × maxPct / 100, AwayFromZero), floor(minViable / 2))`. Chạy lại, đạt.
- [ ] **Step 4: Migration V118.** `batch`: `funding_policy_version INT NULL`, `max_investor_contribution DECIMAL(18,0) NULL`, CHECK hai cột cùng trống hoặc cùng có. `contribution`: `paid_at DATETIMEOFFSET(3) NULL`, `sign_notice_stage TINYINT NOT NULL DEFAULT 0`. `platform_parameter`: `MaxInvestorsPerBatch` = 10, `MaxInvestorPct` = 40, `effective_from` `2026-01-01T00:00:00+07:00`, chỉ thêm khi chưa có (mẫu ở V102 mục 2).
- [ ] **Step 5: Thêm hai tham số** vào `ParamKeys.Known`: khoảng 2–100 "Số người góp tối đa mỗi Lô", khoảng 10–50 "Mức góp tối đa mỗi người (% vốn mục tiêu)". `MaxInvestorsPerBatch` vào `IntegerOnlyKeys`. Thêm vào `PARAMETER_META`, nhóm "Góp vốn".
- [ ] **Step 6: Viết test duyệt lô** `Approving_a_batch_freezes_limits` (lô 20 triệu, ngưỡng 80% → `MinContribution` 2.000.000, `MaxInvestorContribution` 8.000.000, `FundingPolicyVersion` 1; đổi tham số sau đó, lô không đổi) và `Batch_that_cannot_be_split_is_not_approved` (422 `batch.investor_limits_unreachable`, lô vẫn chờ duyệt) với hai trường hợp: vốn mục tiêu 2 triệu; vốn tối thiểu mở lô chỉ 15% vốn mục tiêu.
- [ ] **Step 7: Sửa `BatchReviewService`.** Tính **sau** dòng `b.TargetCapital = b.MaxCapital = perCrab * b.SeedQuantity`, vì trước đó vốn mục tiêu chưa chốt; bỏ phép gán `MinContribution` cũ ở khối lô P. `Max < Min` thì ném lỗi trên, câu báo "Lô chưa chia được cho nhiều nhà đầu tư. Tăng số con hoặc nâng vốn tối thiểu mở Lô rồi gửi lại."
- [ ] **Step 8: Sửa phần dựng lô của test cũ.** `Br15Scenario.FundingBatchAsync` duyệt lô qua API rồi để test góp 60% và trả tiền khi chưa ký. Thêm tham số `bool legacyFunding = true`: đặt `FundingPolicyVersion`, `MaxInvestorContribution` về `null` và `MinContribution` về 1.000.000, cùng cách nó đang đặt `SourcingPolicy = "Legacy"`. Trong `BatchLifecycleTests`, dòng 219 và 550 đang mong đợi 1.000.000: đổi thành mức tính theo `FundingPolicy.Limits` của lô đó.
- [ ] **Step 9: Chạy `--filter "FundingPolicy|BatchLifecycle|MockBank|VnPay"`, đạt. Commit** `feat(funding): freeze per-investor limits when a batch is approved`

### Task 2: Áp giới hạn khi giữ chỗ

**Files:**
- Modify: `Features/Funding/FundingPolicy.cs`, `FundingService.cs`, `FundingDtos.cs`
- Test: `FundingPolicyTests.cs`, `FundingPolicyDatabaseTests.cs`

**Interfaces:**
- Consumes: Task 1.
- Produces: `static FundingRoom FundingPolicy.Room(long target, long min, long max, long confirmed, long reserved, long mine)`; `record FundingRoom(long Min, long Max, string? Block)`, `Block` là `null`, `"WaitingForHolds"`, `"InvestorLimit"` hoặc `"Full"`. `mine` gồm khoản đã xác nhận và đang giữ chỗ của chính người đó.
- Produces: `FundingBatchResponse` thêm `long? MaxPerInvestor, long MyMin, long MyMax, string? AmountBlock, DateTimeOffset? WaitUntil, bool SignFirst`. Lô cũ: `MyMin = MinContribution`, `MyMax = RemainingCapacity`, còn lại trống hoặc `false`.

- [ ] **Step 1: Viết test cho `Room`** (lô 20 triệu, min 2 triệu, max 8 triệu; đơn vị triệu)

| Đã xác nhận | Đang giữ | Của tôi | Kết quả |
|---|---|---|---|
| 0 | 0 | 0 | 2–8 |
| 0 | 0 | 5 | 2–3 |
| 0 | 0 | 7 | `InvestorLimit` |
| 18,5 | 0 | 0 | 1,5–1,5 (phần lẻ cuối) |
| 18,5 | 0 | 7 | `InvestorLimit` |
| 10 | 9 | 0 | `WaitingForHolds` |
| 18,5 | 1,5 | 0 | `WaitingForHolds` |
| 20 | 0 | 0 | `Full` |

- [ ] **Step 2: Viết `Room`.** Phần lẻ xét theo `target − confirmed`, không trừ tiền đang giữ chỗ (lý do ở spec mục 1). Chạy, đạt.
- [ ] **Step 3: Viết test CSDL**, mỗi dòng một test: góp 1.999.999 → `funding.below_min_contribution`; tổng hai khoản 8.000.001 → `funding.over_investor_limit`, câu báo có số còn được góp; còn 1,5 triệu mà nhập 1 triệu → `funding.must_take_remainder`; phần trống bị giữ chỗ → `funding.waiting_for_holds` kèm giờ; 12 người cùng giữ 2 triệu một lúc → đúng 10 người được; `pct = 40` và `pct = 10` với vốn mục tiêu 20.000.005 → 201, số tiền là 8.000.002 và 2.000.001; lô cũ góp 90% → 201.
- [ ] **Step 4: Sửa `ReserveAsync`.** Kiểm tra sau khi khóa dòng lô. Nhập theo % mà lệch đúng 1 đồng so với `Min` hoặc `Max` thì lấy mức đó.
- [ ] **Step 5: Test và sửa giữ chỗ rồi bỏ.** `Third_abandoned_hold_blocks_for_24_hours`: sau 3 lần bỏ ở một lô, lần thứ tư → 422 `funding.too_many_abandoned_holds`; qua 24 giờ từ lần bỏ cuối thì giữ được; lô khác không ảnh hưởng. "Bỏ" là khoản `Expired`, `PaidAt` trống và `ExpiresAt − ReservedAt` quá 5 phút (khi hủy, code đặt `ExpiresAt` bằng giờ hủy), để người sửa lại số tiền không bị tính.
- [ ] **Step 6: Chạy `--filter "FundingPolicy|FundingDatabaseTests"`, đạt cả test cũ. Commit** `feat(funding): enforce investor limits when reserving`

### Task 3: Một CCCD một tài khoản nhà đầu tư

**Files:**
- Create: `database/migrations/V114__investor_id_digest.sql`, `Infrastructure/Persistence/InvestorIdentity.Custom.cs`
- Modify: `Infrastructure/Ekyc/EkycProvider.cs`, `QrCccdEkycProvider.cs`, `Features/Accounts/AccountService.cs`, `AccountDtos.cs`, `Features/Funding/FundingService.cs`, `Features/Parties/PartyDirectory.cs`, `Infrastructure/Persistence/DemoAccountsSeeder.cs`, `DevDataSeeder.cs`
- Test: `KycDatabaseTests.cs`, `EkycQrSimulatorTests.cs`, `FundingPolicyDatabaseTests.cs`

**Interfaces:**
- Produces: `EkycResult(bool Passed, string ProviderReference, string? FullNameOnCard, string? FailureReason, string? IdNumber = null)`; `Investor.IdNumberDigest` (`CHAR(64)`, unique khi khác NULL), `Investor.IdNumberLast4` (`CHAR(4)`); `KycStatusResponse` thêm `bool NeedsIdNumber`.
- Mã băm: dùng nguyên `PartyDirectory.RelatedIdDigest(db, idNumber)`.

- [ ] **Step 1: Viết test.** Hai tài khoản cùng CCCD: tài khoản sau nhận 409 `kyc.id_already_used`, trạng thái `Rejected` (người đang `Verified` thì giữ `Verified`, không ghi mã băm), có một `KycCheck` `Failed`; câu trả lời không chứa email, tên hay số của tài khoản kia. Hai tài khoản nộp cùng lúc: đúng một đạt. Xác minh trượt: không ghi mã băm. CCCD trùng `TaxCode` 12 số của người nuôi `Approved`: 422 `kyc.id_belongs_to_operator`. Số CCCD không có trong `audit_log` lẫn `kyc_check`.
- [ ] **Step 2: Viết test người đã xác minh từ trước** (`Verified`, chưa có mã băm): `NeedsIdNumber = true`, được gửi lại; đạt thì có mã băm; trượt thì vẫn `Verified`.
- [ ] **Step 3: Migration và entity.** Hai cột trên `investor`, unique index lọc `id_number_digest IS NOT NULL`.
- [ ] **Step 4: Sửa hai provider.** `QrCccd` trả `card.IdNumber`. `Fake` trả số 12 chữ số ngẫu nhiên bắt đầu bằng `079`, vì giao diện `VerifyAsync` không biết tài khoản và nhiều test dùng chung tên, chung ảnh.
- [ ] **Step 5: Sửa `VerifyIdentityAsync`.** Đạt mà không có số 12 chữ số thì coi là trượt. Trùng thì lưu lần kiểm `Failed` và commit trước, rồi mới ném 409. Lỗi unique index cũng đổi thành 409 này. Câu báo: "Giấy tờ này đã được dùng cho một tài khoản nhà đầu tư. Hãy đăng nhập tài khoản đó hoặc liên hệ hỗ trợ."
- [ ] **Step 6: Chặn góp vốn ở lô mới** khi chưa có mã băm: `FundingEligibility.KycVerified` là `false` và `ReserveAsync` ném `funding.kyc_required`. Lô cũ không xét.
- [ ] **Step 7: Nhận ra bên liên quan.** `RelatedAmongAsync` so thêm `Investor.IdNumberDigest` của ứng viên với số CCCD người nuôi đã khai và với `TaxCode` 12 số của chính người nuôi. Bỏ dòng trả về sớm khi `declared` trống. Test: nhà đầu tư có CCCD trùng mã số thuế hộ nuôi được trả về là bên liên quan. File này đang có phiên khác sửa, khi gộp nhánh phải giữ cả hai phần.
- [ ] **Step 8: `DemoAccountsSeeder` và `DevDataSeeder`** gán số giả cố định theo email cho nhà đầu tư demo, và bổ sung cho tài khoản demo đã có mà còn thiếu.
- [ ] **Step 9: Chạy `--filter "Kyc|EkycQr|FundingPolicy|DemoAccounts|Party"`, đạt. Commit** `feat(kyc): allow one investor account per citizen ID`

### Task 4: Admin xử lý CCCD bị tranh chấp

Hiện Admin duyệt ngoại lệ eKYC mà không cần số CCCD, nên phải bịt lối này.

**Files:**
- Modify: `Features/Accounts/AdminAccountService.cs`, `AdminAccountsController.cs` và DTO, `web/src/features/admin/AdminKycTable.tsx`, `AdminKycQueue.tsx`
- Test: `AdminAccountDatabaseTests.cs`; sửa lời gọi cũ trong `AdminAccountTests.cs`, `MixedAuditDatabaseTests.cs`, `web/tests/admin-accounts.spec.ts`

**Interfaces:**
- Consumes: `Investor.IdNumberDigest` (Task 3).
- Produces: `POST /api/admin/kyc-checks/{id}/approve-exception` nhận thêm `idNumber` bắt buộc, 12 chữ số; `POST /api/admin/investors/find-by-id-number` `{ idNumber }` → `AdminUserResponse`; `POST /api/admin/investors/{id}/release-id-number` `{ reason }`.

- [ ] **Step 1: Viết test.** Duyệt ngoại lệ thiếu số → 400; số đã có người dùng → 409 `kyc.id_already_used`; hợp lệ → có mã băm. Tìm theo số trả đúng người, không có thì 404. Gỡ CCCD: xóa mã băm, trạng thái về `Unverified`, khoản góp cũ giữ nguyên, có dòng audit kèm lý do và không chứa số. Người không phải Admin → 403.
- [ ] **Step 2: Viết ba endpoint.** Dùng `POST` cho tìm kiếm để số CCCD không nằm trên URL. Tài khoản bị khóa vẫn giữ mã băm.
- [ ] **Step 3: Giao diện Admin.** Ô "Số CCCD" trong hộp duyệt ngoại lệ; nút "Tìm theo số CCCD" ở trang hàng chờ KYC, kết quả có nút "Gỡ CCCD" bắt buộc nhập lý do.
- [ ] **Step 4: Sinh lại kiểu API, chạy `npm run build`, `--filter "AdminAccount|MixedAudit"` và `npx playwright test tests/admin-accounts.spec.ts`, đạt. Commit** `feat(admin): resolve citizen ID conflicts`

### Task 5: Ký trước, trả tiền sau, người nuôi ký cuối

**Files:**
- Modify: `Features/Funding/FundingService.cs`, `FundingDtos.cs`, `ContributionPaymentHandler.cs`, `ContributionConfirmation.cs`, `FundingCloseService.cs`, `Features/Contracts/ContractService.cs`, `ContractVoiding.cs` và DTO hợp đồng
- Test: `backend/tests/CrabShare.Api.Tests/SignFirstDatabaseTests.cs`

**Interfaces:**
- Produces: `static Task<bool> ContributionConfirmation.IsInvestorSignedAsync(AppDbContext db, long contributionId, CancellationToken ct)`: có chữ ký số vai `Investor`, hoặc hợp đồng `FullySigned`. Bản quét chờ duyệt không tính.
- Produces: `ContributionResponse` thêm `bool InvestorSigned, DateTimeOffset? PaidAt, DateTimeOffset? OperatorSignDueAt, bool CanWithdraw`; `ContractSummary` và `ContractResponse` thêm `bool AwaitingPayment`.

- [ ] **Step 1: Viết test.** Lô mới, xin mã khi chưa ký → 422 `contribution.sign_first`, không có `payment_request`. Ký rồi → 201. Người nuôi ký khi chưa có tiền → 422 `contract.payment_pending`, `CanSign = false`, `AwaitingPayment = true`. Tiền về → `PaidAt` có giá trị, vẫn `Reserved`; người nuôi ký → `Confirmed`. Hết 30 phút sau khi ký mà chưa trả → `Expired`, hợp đồng `Void`, xin mã → 422 `contribution.not_payable`. Lô cũ: xin mã khi chưa ký vẫn 201, người nuôi ký trước vẫn được.
- [ ] **Step 2: Sửa `RequestPaymentAsync`.** Đặt kiểm tra sau nhánh "đã trả thì trả lại yêu cầu cũ". VNPay dùng chung yêu cầu này nên không cần chặn riêng. Câu báo: "Bạn cần ký hợp đồng trước khi chuyển khoản."
- [ ] **Step 3: Sửa `SignInTransactionAsync` và `DescribeAsync`** theo test. Email "chờ bạn ký" khi nhà đầu tư vừa ký không gửi cho lô mới; Task 6 gửi khi tiền về.
- [ ] **Step 4: Ghi `PaidAt`** trong `ContributionPaymentHandler`, cả khi xác nhận ngay lẫn khi chờ ký.
- [ ] **Step 5: Hợp đồng Admin tải bản ký giấy** đã `FullySigned` mà khoản góp hết hạn không có tiền: lô mới chuyển `Void`. Thêm tham số `bool includeFullySigned = false` cho `VoidUnsignedAsync`, chỉ `ExpireAsync` của lô mới, khoản chưa trả, truyền `true`.
- [ ] **Step 6: Chạy `--filter "SignFirst|ContractDatabase|PaymentWebhook|VnPay|MockBank|FundingClose"`, đạt. Commit** `feat(funding): require the investor signature before payment`

### Task 6: Nhắc người nuôi ký, cho nhà đầu tư rút lại

**Files:**
- Create: `Features/Funding/OperatorSignReminderService.cs`
- Modify: `FundingCloseService.cs`, `FundingCloseJob.cs`, `FundingController.cs`, `Common/FeatureRegistry.cs`, `Infrastructure/Email/WorkflowEmailNotifier.cs`
- Test: `SignFirstDatabaseTests.cs`

**Interfaces:**
- Consumes: `Contribution.PaidAt`, `SignNoticeStage` (Task 1), `FundingPolicy.OperatorSignHours` (Task 1).
- Produces: `OperatorSignReminderService.RunAsync(ct) → Task<int>`; `FundingCloseService.WithdrawPaidAsync(long contributionId, CancellationToken ct)`; `POST /api/contributions/{id}/withdraw` → 204; `IWorkflowEmailNotifier.NotifyOperatorSignatureDueAsync(long contractId, DateTimeOffset dueAt, bool reminder, ct)` và `NotifyOperatorSignatureOverdueAsync(long contractId, ct)`.

- [ ] **Step 1: Viết test mốc nhắc.** Tiền về → email người nuôi, mốc 1; sau 12 giờ → email nhắc, mốc 2; sau 24 giờ → cảnh báo `AlertType.MilestoneDelay` cho Admin và email nhà đầu tư, mốc 3. Chạy job hai lần ở cùng mốc chỉ gửi một lần. Người nuôi đã ký thì không gửi nữa. Job nghỉ 30 giờ rồi chạy lại → chỉ gửi mốc 3.
- [ ] **Step 2: Viết service.** Lưu mốc trong transaction rồi mới gửi. `OperatorSignDueAt = min(PaidAt + 24 giờ, FundingDeadline)`. Gọi trong `FundingCloseJob.RunAsync` sau `FundingCloseService`.
- [ ] **Step 3: Viết test rút lại.** Trước 24 giờ → 422 `contribution.not_withdrawable`. Sau 24 giờ → khoản `Expired`, hợp đồng `Void`, có lệnh hoàn đủ số đã trả, chỗ được nhả. Người khác gọi → 403. Người nuôi ký và nhà đầu tư rút cùng lúc (`Task.WhenAll`) → hoặc `Confirmed` không có lệnh hoàn, hoặc `Expired` có đúng một lệnh hoàn.
- [ ] **Step 4: Viết `WithdrawPaidAsync`**, dùng lại `ExpireAsync` với lý do "Nhà đầu tư rút lại vì người nuôi chưa ký sau 24 giờ". Lệnh hoàn vẫn do Admin gửi như hiện nay.
- [ ] **Step 5: Chạy `--filter "SignFirst|FundingClose|WorkflowEmail"`, đạt. Commit** `feat(funding): remind operators to sign and let investors withdraw`

### Task 7: Web

**Files:**
- Modify: `web/src/features/investor/contribute/` (`ContributePage`, `AmountStep`, `PaymentStep`, `ContractStep`), `web/src/shared/contracts/contractsApi.ts`, `web/src/features/operator/sales/ContractsPage.tsx`, `OperatorDashboard.tsx`, `web/src/features/accounts/KycVerification.tsx`
- Test: `web/tests/investor-contribute.spec.ts`, `web/tests/dashboard.spec.ts`

**Interfaces:**
- Consumes: các trường mới ở Task 2, 3, 5, 6.

- [ ] **Step 1: Sinh lại kiểu API.** Dữ liệu mẫu của test cũ đặt `signFirst: false`.
- [ ] **Step 2: Viết test Playwright** với `signFirst: true`: sau khi giữ chỗ vào thẳng bước Hợp đồng, chưa gọi `POST .../payment-requests`; ký xong mới sang Chuyển khoản và chỉ gọi một lần; trả xong thấy "Chờ người nuôi ký trước {giờ}"; `canWithdraw` thì có nút "Rút lại, hoàn đủ 100%" và hộp xác nhận; hết giờ giữ chỗ khi đang ký → về bước số tiền; `amountBlock` mỗi loại một câu; `myMin = myMax` thì ô tiền điền sẵn và khóa.
- [ ] **Step 3: Sửa trang góp vốn.** Thứ tự bước theo `f.signFirst`: Hợp đồng là bước 4, Chuyển khoản là bước 5. Bỏ câu "có thể thực hiện song song" và nút chuyển qua lại ở lô mới. Lô còn dưới 24 giờ thì màn chuyển khoản ghi: "Lô đóng lúc {giờ}. Người nuôi chưa ký trước giờ đó thì bạn được hoàn đủ."
- [ ] **Step 4: Phía người nuôi.** `awaitsSignature(c, 'Operator')` trả `false` khi `awaitingPayment`; danh sách ghi "Chờ nhà đầu tư chuyển tiền".
- [ ] **Step 5: Màn xác minh.** `needsIdNumber` thì hiện lại biểu mẫu kèm "Cần xác minh lại một lần để góp vốn vào Lô mới." Lỗi `kyc.id_already_used` có nút "Đăng nhập tài khoản khác". Câu đồng ý: "Tôi đồng ý gửi ảnh cho nhà cung cấp eKYC để xác minh. Hệ thống không lưu ảnh, chỉ lưu kết quả, 4 số cuối và mã hóa một chiều của số CCCD để phát hiện tài khoản trùng."
- [ ] **Step 6: `npm run build`, rồi `npx playwright test tests/investor-contribute.spec.ts tests/dashboard.spec.ts`, đạt. Commit** `feat(web): sign before paying and show personal limits`

### Task 8: Mobile

**Files:**
- Modify: `mobile/lib/features/investor/contribute/contribute_page.dart`, `mobile/lib/features/investor/kyc/kyc_page.dart`, `kyc_repository.dart`, `mobile/lib/features/operator/finance/operator_contracts_page.dart`, `mobile/lib/features/investor/data/contract_repository.dart`
- Test: `mobile/test/contribute_sign_first_test.dart`, `mobile/test/kyc_test.dart`

- [ ] **Step 1: Viết widget test:** lô mới đang giữ chỗ, chưa ký → bước Hợp đồng, không gọi `payment-requests`; đã ký → hiện VietQR; `myMin = myMax` → số tiền điền sẵn; `canWithdraw` → có nút rút lại; `needsIdNumber` → hiện lại màn chụp.
- [ ] **Step 2: Sửa các trang.** `_load()` hiện luôn xin mã chuyển khoản và nuốt lỗi; ở lô mới chỉ xin khi đã ký. Câu đồng ý giống web. Tab "Chờ tôi ký" của người nuôi bỏ hợp đồng `awaitingPayment`.
- [ ] **Step 3: `flutter analyze` và `flutter test test/contribute_sign_first_test.dart test/kyc_test.dart test/investor_small_screen_test.dart`, đạt. Commit** `feat(mobile): sign before paying and show personal limits`

### Task 9: Hợp đồng mẫu CT-2026-08 và tài liệu

**Files:**
- Create: `database/reference/contract-template-CT-2026-08.md`, `database/migrations/V115__contract_template_ct_2026_08.sql`
- Modify: `Features/Contracts/ContractService.cs`, `docs/business-context.md`, `docs/business-open-questions.md`, README của `Funding`, `Contracts`, `Accounts`
- Test: `ContractDatabaseTests.cs`, `Br15/MortalityVotePolicyTests.cs`

Mẫu được chọn theo ngày lập hợp đồng, nên lô cũ còn đang gọi vốn cũng nhận mẫu này. Điều khoản mới vì vậy phải là chỗ điền, in câu cũ cho lô cũ.

**Interfaces:**
- Produces: placeholder `batch.signing_order`, `batch.signing_sequence`, `batch.max_contribution`, `batch.remainder_rule`.

- [ ] **Step 1: Viết test.** Hợp đồng lô mới có mức tối đa 8.000.000 và câu ký trước; lô cũ có câu "song song", mức tối đa "không áp dụng"; bản nháp trước khi duyệt in đúng mức tính từ `FundingPolicy.Limits`; không còn `{{` trong nội dung. Hai lớp test cũ đổi mã mẫu mong đợi sang CT-2026-08.
- [ ] **Step 2: Chép mẫu 07 thành 08 rồi sửa đúng bốn chỗ.**
  - Điều 4.1, câu cuối thành `{{batch.signing_order}}`. Lô mới: "Bên B ký trước, sau đó mới nhận được mã thanh toán. Khi tiền đã về, Bên A ký trong 24 giờ. Quá thời hạn này mà Bên A chưa ký, Bên B có quyền rút lại khoản góp và được hoàn đủ 100%." Lô cũ: nguyên câu của mẫu 07.
  - Điều 4.3, đoạn đầu: "Khi Vốn đã xác nhận đạt 100% Vốn mục tiêu, Bên A hoặc quản trị viên có thể mở Lô sớm. Nếu không, Lô mở khi hết hạn gọi vốn và đạt cả hai điều kiện:" rồi giữ (a), (b).
  - Điều 24.1, vế "Bên nào ký trước cũng hợp lệ" thành `{{batch.signing_sequence}}`. Lô mới: "Bên B ký trước, Bên A ký sau khi đã nhận đủ tiền". Lô cũ: nguyên văn.
  - Bảng Phụ lục, dưới dòng mức góp tối thiểu: thêm "Mức góp tối đa của một nhà đầu tư" và "Phần lẻ cuối". Lô mới, phần lẻ: "Khi phần vốn còn thiếu nhỏ hơn mức tối thiểu, người góp nhận đúng phần còn thiếu".
- [ ] **Step 3: Migration** theo mẫu V102 mục 7: thêm CT-2026-08 với SHA-256 của file, `effective_from` không muộn hơn giờ triển khai (nếu muộn hơn thì không còn mẫu nào hiệu lực), chuyển CT-2026-07 sang `Retired`.
- [ ] **Step 4: Tài liệu.** Ghi quyết định 2026-12-23 vào `business-context.md`: sửa BR-010, BR-059, BR-071 cho lô mới. `business-open-questions.md`: còn mở là nhà cung cấp eKYC đọc chip, người nuôi ủy quyền ký tự động, luật sư xem mẫu mới. README của `Accounts` ghi: khóa băm nằm ngoài CSDL, phải sao lưu, mất khóa thì mọi người phải xác minh lại.
- [ ] **Step 5: Chạy `--filter "ContractDatabase|MortalityVotePolicy"`, đạt. Commit** `feat(contracts): add template CT-2026-08 with sign-first terms`

### Task 10: Chạy thử trọn luồng

- [ ] **Step 1:** Chạy song song: `dotnet test backend/CrabShare.sln`; `npm run build`; `flutter analyze` và `flutter test`.
- [ ] **Step 2:** Mở web, lô 20 triệu: A 8 triệu, B 5 triệu, C 3 triệu, D 2,5 triệu, E bị buộc góp đúng 1,5 triệu. Mỗi người ký, trả, người nuôi ký. Lô đủ 100% với 5 người, tỷ lệ 40 / 25 / 15 / 12,5 / 7,5%.
- [ ] **Step 3:** Mở tài khoản thứ hai bằng CCCD của A: bị chặn. Chụp màn hình các bước cho chủ dự án.
