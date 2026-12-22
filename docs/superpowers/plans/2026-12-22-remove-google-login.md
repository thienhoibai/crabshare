# Remove Google Login Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Email + mật khẩu là cách đăng nhập duy nhất trên web, mobile và API.

**Architecture:** Chủ yếu là xoá code. Backend bỏ hai endpoint, verifier, pending token và cột `google_subject` (migration mới). Web và mobile bỏ nút, màn chọn vai trò sau Google và câu chữ liên quan. Tài khoản cũ có `password_hash = ''` vào lại bằng "Quên mật khẩu".

**Tech Stack:** ASP.NET Core 10 + EF Core + SQL Server, React + TypeScript + Playwright, Flutter.

**Spec:** docs/superpowers/specs/2026-12-22-remove-google-login-design.md

## Global Constraints

- Không sửa `database/migrations/V034__google_auth.sql`; migration mới là `V101__drop_google_auth.sql`.
- Giữ `HasPassword` / `hasPassword`, nhánh băm giả trong `LoginAsync`, `auth.invalid_credentials` cho tài khoản chưa có mật khẩu.
- Không đụng Google Maps (`VITE_GOOGLE_MAPS_API_KEY`, `googleMaps.ts`, `GoogleLocationMap.tsx`, link chỉ đường) và phông chữ.
- `api.gen.ts` và `endpoints.gen.md` không sửa tay: sinh bằng `node scripts/gen-api-types.mjs`.
- Không chạy toàn bộ Playwright ở máy; chỉ chạy spec bị ảnh hưởng.
- Commit trên `refactor/remove-google-login`, không push.

## Review Focus

- Tài khoản từng tạo bằng Google (`password_hash = ''`) quên mật khẩu → nhận email, đặt được mật khẩu, đăng nhập được (Task 1).
- Cùng tài khoản đó thử đăng nhập khi chưa đặt mật khẩu → 401 `auth.invalid_credentials`, không 500 (Task 1).
- Cùng tài khoản đó đang còn phiên, mở hồ sơ → thấy "Thiết lập mật khẩu đăng nhập", không bị hỏi mật khẩu hiện tại, không thấy chữ Google (Task 2).
- App cũ đã cài gọi `POST /api/auth/google` → 404, không 500 (Task 1).
- Người dùng mở `/login`, `/register` → không có nút hay dải "hoặc" bị bỏ sót (Task 2).

---

### Task 1: Backend và CSDL

**Files:**
- Create: `database/migrations/V101__drop_google_auth.sql`
- Delete: `backend/src/CrabShare.Api/Features/Auth/GoogleTokenVerifier.cs`, `backend/tests/CrabShare.Api.Tests/GoogleTokenVerifierTests.cs`, `backend/tests/CrabShare.Api.Tests/GoogleAuthDatabaseTests.cs`
- Modify (`backend/src/CrabShare.Api/`): `Features/Auth/{AuthController,AuthDtos,AuthService}.cs`, `Common/Auth/TokenService.cs`, `Common/FeatureRegistry.cs`, `Common/Errors/GlobalExceptionHandler.cs`, `Infrastructure/Persistence/PartyEntities.Custom.cs`, `appsettings.json`
- Modify: `deploy/compose.yml`
- Test: `backend/tests/CrabShare.Api.Tests/{AuthControllerTests,PasswordResetDatabaseTests}.cs`

**Interfaces:**
- Produces: `AccountProfileResponse` không còn `GoogleLinked`; OpenAPI không còn `/api/auth/google*`.

- [ ] **Step 1: Test trước.** Thay hai test Google trong `AuthControllerTests` bằng `Api_dang_nhap_Google_da_go_bo_tra_ve_404`: POST `/api/auth/google` và `/api/auth/google/complete` đều `404`. Thêm vào `PasswordResetDatabaseTests` test `Tai_khoan_chua_co_mat_khau_dat_mat_khau_qua_email_roi_dang_nhap_duoc`: đăng ký, đặt `PasswordHash = ""` trong DB; login → 401 `auth.invalid_credentials`; forgot-password → 1 email; reset → 204; login mật khẩu mới → 200; `profile.HasPassword` là `true`.
- [ ] **Step 2: Chạy** `dotnet test backend/tests/CrabShare.Api.Tests --filter "FullyQualifiedName~AuthControllerTests|FullyQualifiedName~PasswordResetDatabaseTests"`. Expected: test 404 FAIL; test đặt mật khẩu PASS sẵn (test bảo vệ hành vi hiện có).
- [ ] **Step 3: Xoá code Google** theo danh sách Files. Trong `TokenService` bỏ `PendingGoogleSignup`, khoá ký, payload và hai hàm `*GoogleSignupToken`; giữ nguyên token đặt lại mật khẩu.
- [ ] **Step 4: Migration** `V101`: `DROP INDEX ux_app_user_google_subject ON dbo.app_user;` rồi `ALTER TABLE dbo.app_user DROP COLUMN google_subject;`, mỗi lệnh một batch `GO`.
- [ ] **Step 5: Chạy lại** lệnh ở Step 2 cùng `SecurityTests`, `AdminAccountDatabaseTests`. Expected: PASS hết. Fixture chạy V001→V101 nên cũng kiểm chứng migration.
- [ ] **Step 6: Commit** `refactor(auth): remove Google sign-in from API and database`.

### Task 2: Web

**Files:**
- Delete: `web/src/features/auth/GoogleSignInButton.tsx`
- Modify: `web/src/features/auth/{LoginPage,RegisterPage}.tsx`, `web/src/features/auth/{authApi.ts,auth.css}`, `web/src/features/accounts/ProfileShared.tsx`, `web/src/features/admin/AdminProfilePage.tsx`, `web/.env.example`
- Regenerate: `web/src/shared/api/api.gen.ts`, `web/src/shared/api/endpoints.gen.md`
- Test: `web/tests/{auth,role-profiles,design-system-redesign}.spec.ts`

**Interfaces:**
- Consumes: OpenAPI từ Task 1.

- [ ] **Step 1: Test trước.** Trong `auth.spec.ts` xoá `mockGoogleButton` và ba test nút Google; thêm test `đăng nhập và đăng ký chỉ dùng email, không còn nút Google`: ở `/login` và `/register?role=investor`, `getByText(/Google/)` và `getByText('hoặc', { exact: true })` có count 0, nút submit hiện. Đổi tên test hồ sơ thiếu SĐT để bỏ chữ Google. Trong `role-profiles.spec.ts` thêm test tài khoản `hasPassword: false`: thấy heading "Thiết lập mật khẩu đăng nhập", không có ô "Mật khẩu hiện tại", không có chữ Google.
- [ ] **Step 2: Chạy** hai spec đó. Expected: test mới FAIL.
- [ ] **Step 3: Xoá code** theo danh sách Files. Bỏ CSS `.auth-social*`, `.auth-divider*`, `.auth-google*`; giữ `.auth-role-chip*`. Copy mới:
  - Lead khi chưa có mật khẩu: `Tài khoản này chưa có mật khẩu. Hãy thiết lập mật khẩu để đăng nhập bằng email.`
  - Ghi chú quản trị: `Tài khoản quản trị và thẩm định luôn yêu cầu xác thực mật khẩu trực tiếp.`
  - Chính sách bảo mật quản trị: `Xác thực bằng mật khẩu cho tài khoản đặc quyền`
- [ ] **Step 4: Sinh lại API types** từ API đã build ở Task 1. Expected: diff chỉ gồm phần Google; nếu có thay đổi khác thì chỉ giữ phần Google.
- [ ] **Step 5: Chạy** `npm run build` và ba spec bị ảnh hưởng. Expected: PASS.
- [ ] **Step 6: Commit** `refactor(web): remove Google sign-in`.

### Task 3: Mobile

**Files:**
- Modify: `mobile/lib/core/auth/auth_repository.dart`, `mobile/lib/features/auth/{login_page,register_page,profile_setup_page}.dart`

- [ ] **Step 1:** Xoá `GoogleAuthResult`, `googleLogin`, `googleComplete`; trạng thái, sheet, màn chọn vai trò, nút và dải "hoặc" ở hai trang; import không còn dùng; câu "(đăng ký nhanh bằng Google cũng áp dụng điều khoản này)".
- [ ] **Step 2:** `flutter analyze` và `flutter test` trong `mobile/`. Expected: không lỗi. Nếu máy không có Flutter thì đối chiếu tay từng import/định danh và ghi rõ là chưa chạy.
- [ ] **Step 3: Commit** `refactor(mobile): remove Google sign-in`.

### Task 4: Tài liệu và quét lại

**Files:**
- Delete: `docs/google-sign-in-button-research.md`
- Modify: `docs/business-context.md`

- [ ] **Step 1:** Ghi quyết định 2026-12-22 (nguồn: chủ sản phẩm, chat) ngay sau dòng cập nhật 2026-12-02 về đăng ký; giữ nguyên các quyết định cũ làm lịch sử.
- [ ] **Step 2:** `git grep -niE "google|gsi/client"` ngoài `docs/`. Expected: chỉ còn Maps, phông chữ, Gradle `google()`, Colab, `V034`, `V101` và các test khẳng định đã gỡ.
- [ ] **Step 3: Commit** `docs(auth): record email-only sign-in decision`.
