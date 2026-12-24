# WF-03 (khoảng cân, M2, giữ hộp) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: superpowers:executing-plans. Test hỏng trước, rồi mới vá.

**Goal:** Đóng lỗi 04, 02 + 07 và quyết định 4A trên `develop` (mốc `de708c90`).

**Spec:** `CrabShare-WF03-Huong-dan-sua-7-loi-P0-P1-1A-2A-3A-4A.md`

**Để lại, vì cần code chưa vào `develop`:** 01, 03, 05 (nhánh `feat/wf03-harvest-qc-exceptions`), 06 (lịch giữa vụ chưa commit ở checkout chính).

**Tech Stack:** .NET 10 + EF Core SQL Server, React/TS, Flutter.

## Global Constraints

- Database kiểm thử riêng (LocalDB). Không đụng dữ liệu thật, `CrabShareDev`, thiết bị thật.
- Không sửa migration đã chạy. V110 và V111 thuộc hai nhánh chưa vào develop: migration mới đánh số từ V112.
- Giữ hành vi PR #448 (cân lô thanh lý, Hold, chặn số đo cũ).
- Lô không lưu nuôi, lô đo thử không áp M2 và 4A.
- Tiền là số nguyên đồng. Không tự đặt định mức, tỷ lệ tiền hay quyền miễn chứng từ.

## Review Focus

- Client cũ gửi `FinalSize` khi sửa hạng: nhận khi trùng khoảng tính lại, từ chối khi khác.
- Cân lại một con đã phân bổ sang khoảng khác: nhả và bù, không đổi cam kết của người mua.
- Bộ quy tắc của Lô đã ngừng áp dụng: vẫn dùng đúng bộ đó.

## Task 1: Lỗi 04, khoảng cân tính từ số đo

**Files:** `Features/Grading/{GradeEngine,GradingDtos,GradingService.Decisions}.cs`, `web/src/features/qc/DecisionDialogs.tsx`, `web/src/features/qc/qc.ts`, `mobile/lib/features/qc/{grading/decision_sheets.dart,data/grading_repository.dart,data/grading_models.dart}`
**Test:** `Br15/GradingTests.SizeFromWeight.cs`, `Br15/GradeEngineTests.cs`, web `qc-manual-grading`/spec mới, mobile test mới.

**Interfaces:** `POST /api/grade-decisions/{no}/revise` multipart: `FinalGrade`, `Reason`, `Photo`, tuỳ chọn `WeightG` (30..1500), `CarapaceLengthCm` (3..20), `RoeAssessment`, `FinalSize` (tương thích). Mã lỗi mới `grading.size_from_weight`, `grading.rules_overlap`.

- [ ] Test đỏ: đổi khoảng không cân → 422; sửa chất lượng giữ khoảng; cân lại tạo phiên bản mới, giữ bản cũ; dùng bộ quy tắc của quyết định; dưới ngưỡng C không giữ được G1; quy tắc chồng lấn báo lỗi.
- [ ] Vá backend, chạy test, commit.
- [ ] Web và mobile: bỏ ô chọn size, hiện khoảng tính từ gram, thêm "Cân lại". Sinh lại `api.gen.ts`. Commit.

## Task 2: Lỗi 02 + 07, M2 theo 1A, 2A

Chi tiết bổ sung sau khi đọc `DisbursementService` và `Settlement/*`.

## Task 3: 4A, giữ cua trong hộp tới khi rời trại

Chi tiết bổ sung sau khi rà mọi đường ghi `BoxAssignment.LeftAt`.
