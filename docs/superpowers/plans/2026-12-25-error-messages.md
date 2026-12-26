# Lỗi từ BE tới FE: kế hoạch

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Mọi lỗi BE trả về có mã và câu tiếng Việt; web hiện lỗi đúng ô, đúng kiểu, trên mọi form.

**Architecture:** BE đặt câu validate ở metadata provider của MVC và bổ sung `code`/`detail` ở `CustomizeProblemDetails`. FE đọc lỗi trong một tệp thuần, `Field` lấy lỗi theo tên qua context `FormErrors`.

**Tech Stack:** ASP.NET Core 10, xUnit, React 19, TanStack Query 5, Playwright, `node --test`.

**Spec:** `docs/superpowers/specs/2026-12-25-error-messages-design.md`

## Global Constraints

- Khoá trong `errors` giữ nguyên dạng hiện tại (`Email`, `Terms.Name`), app mobile đang đọc.
- Không hiện tên bảng, ràng buộc, mã kỹ thuật cho người dùng.
- Câu `ErrorMessage` đã viết riêng giữ nguyên.
- Máy chủ dự án chỉ chạy spec Playwright liên quan, tối đa 2 worker; bộ đầy đủ để CI.

## Review Focus

- Body hỏng hoặc sai kiểu: không lộ `System.String`, `LineNumber`. (Task 1)
- Tệp vượt giới hạn: nói rõ tệp quá lớn. (Task 1)
- Hai người cùng sửa một dòng: 409, không phải 500. (Task 2)
- Lỗi của ô không có trên form: vẫn hiện ở khung báo, không mất. (Task 4)
- Tải tệp bị từ chối: hiện lý do thật dù phản hồi là Blob. (Task 3)

---

### Task 1: Câu validate tiếng Việt

**Files:** Create `backend/src/CrabShare.Api/Common/Errors/ValidationMessages.cs`, `FieldLabels.cs`; Modify `Program.cs`, `Features/Batches/BatchService.cs`; Test `backend/tests/CrabShare.Api.Tests/ValidationMessageTests.cs`

**Interfaces — Produces:** `ValidationMessages.AddVietnameseValidation(this IMvcBuilder)`, `ValidationMessages.For(ValidationAttribute, Type valueType) : string?`, `FieldLabels.Of(string propertyName) : string`

- [ ] Test `Every_request_rule_speaks_vietnamese`: quét mọi thuộc tính validate của mọi kiểu request, câu báo không chứa `The field`, `field is required`, `must be`, `{`.
- [ ] Test HTTP: đăng ký thiếu dữ liệu → `errors.Email == ["Email không được để trống."]`, `code == "validation.invalid"`; mật khẩu ngắn → `"Mật khẩu cần ít nhất 8 ký tự."`; `password: 123` → khoá `password`, không có khoá `req`, không có `System.`; body hỏng → một câu chung.
- [ ] Chạy test, thấy đỏ; viết code; chạy lại, thấy xanh; commit.

### Task 2: Mọi lỗi có mã và câu báo

**Files:** Create `Common/Errors/ProblemDefaults.cs`; Modify `GlobalExceptionHandler.cs`, `Program.cs`; Test `ProblemDefaultsTests.cs`, `FriendlyErrorTests.cs`

**Interfaces — Produces:** `ProblemDefaults.Fill(ProblemDetailsContext)`, `GlobalExceptionHandler.ConstraintMessage(string sqlMessage) : string`, `GlobalExceptionHandler.IsUnavailable(int number, byte severity) : bool`

- [ ] Test HTTP: 401, 404, 405, 415 đều có `code` và `detail`; CSDL không nối được → 503 `db.unavailable`.
- [ ] Test câu: CHECK, FOREIGN KEY, REFERENCE không chứa `ck_`, `fk_`, `dbo`.
- [ ] Đỏ → code → xanh → commit.

### Task 3: Hàm đọc lỗi ở FE

**Files:** Create `web/src/shared/api/errors.ts`, `errors.test.ts`; Modify `http.ts`, `hooks.ts`, `app/providers.tsx`, `features/operator/opA.ts`, `shared/auth/authStore.ts`, `features/auth/LoginPage.tsx`

**Interfaces — Produces:** `errorMessage(error: unknown): string`, `fieldErrors(error: unknown): Record<string, string>` (khoá chữ thường, bỏ `$.`), `class LocalError`, `shouldRetry(count: number, error: unknown): boolean`

- [ ] Test đơn vị: mất mạng, quá giờ, từng mã HTTP khi thiếu `detail`, bỏ `(BR-…)`, khoá lồng nhau, 4xx không gọi lại.
- [ ] Đỏ → code → xanh → commit.

### Task 4: `FormErrors`, `ErrorNote`, `Field name`

**Files:** Create `web/src/shared/ui/console/formErrors.tsx`; Modify `parts.tsx`, `index.ts`, `README.md`; Test `web/tests/form-errors.spec.ts`

**Interfaces — Produces:** `<FormErrors error={unknown}>`, `<ErrorNote error={unknown} />`, `Field` thêm `name?: string`

- [ ] Spec Playwright: lỗi hiện dưới ô, `aria-invalid`, con trỏ vào ô; sửa ô thì hết lỗi; ô không có trên form thì khung báo nói; lỗi nghiệp vụ hiện ở khung báo.
- [ ] Đỏ → code → xanh → commit.

### Task 5: Áp dụng cho mọi form

**Files:** các tệp trong `web/src` có `<Field` và thao tác ghi

- [ ] Codemod gợi ý `name` bằng cách nối biến của ô với khoá trong body gửi đi, chỉ nhận tên có trong kiểu `*Request` của `api.gen.ts`; phần còn lại khai tay.
- [ ] Thay `OpNote tone="danger"` + `errorMessage` bằng `ErrorNote`; bọc form ngoài `OpConfirm` bằng `FormErrors`.
- [ ] `npm run lint` sạch; chạy các spec bị ảnh hưởng; commit.

### Task 6: Các chỗ báo lỗi sai

- [ ] 4 chỗ `toast(errorMessage(e))` thiếu `'danger'`; `AdminQc` duyệt nhanh; 3 chỗ báo hai lần.
- [ ] Cập nhật `docs/conventions.md` và README của console.
- [ ] Chạy test, xem trên trình duyệt, soát lại toàn nhánh.
