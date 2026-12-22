# Auth Pages Redesign Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Đưa mẫu 1 vào `/register` và `/login`.

**Architecture:** `AuthLayout` giữ khung hai cột và tab. `RoleWelcomePicker` giữ dữ liệu vai trò và danh sách chọn. Hai trang chỉ truyền dữ liệu vào khung. `auth.css` viết lại một lớp, bỏ lớp kiểu cũ đang bị ghi đè.

**Tech Stack:** React 19, react-router, CSS thuần, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-22-auth-pages-redesign-design.md`

## Global Constraints

- Không thêm thư viện, không đổi API, không đổi quy tắc kiểm tra ô nhập.
- Không hiển thị lợi suất hay lãi kỳ vọng.
- Chữ giao diện lấy đúng bảng trong spec.
- Chỉ chạy các spec Playwright liên quan, để bộ đầy đủ cho CI.

## Review Focus

- Đổi tab khi có `?next=` phải giữ đường quay lại.
- Mở thẳng `/register?role=farmer` phải ra đúng các bước của Chủ trại.
- Điện thoại không có cột trái vẫn phải thấy điều kiện ở bước điền thông tin.
- Chọn vai trò bằng bàn phím phải được.
- Màn 320px và 960px không tràn ngang, hai cột không đè nhau.

### Task 1: Đăng ký, chọn vai trò và khung chung

**Files:** Modify `web/src/features/auth/{AuthLayout,RoleWelcomePicker,RegisterPage}.tsx`, `web/src/features/auth/auth.css`. Test `web/tests/auth.spec.ts`.

**Interfaces — Produces:**
- `AuthLayout({ mode, heading?, lead?: string, steps?: AuthSteps, children })`, `AuthSteps = { title: string; items: readonly string[] }`
- `RoleOptionMeta` thay `speech`, `tone` bằng `requirement`, `RequirementIcon`, `stepsTitle`, `steps`
- `RoleWelcomePicker({ onSelectRole })`

- [x] Sửa test: tiêu đề mới, `.auth-steps` thay `.auth-note`; viết lại test rê chuột thành "mỗi vai trò luôn hiện điều kiện"; thêm test giữ `next`. Chạy, phải đỏ.
- [x] Viết code. Chạy lại, phải xanh.

### Task 2: Đăng nhập

**Files:** Modify `web/src/features/auth/LoginPage.tsx`, `auth.css`. Test `web/tests/auth.spec.ts`.

- [x] Test: "Quên mật khẩu?" cao hơn ô mật khẩu, và Tab từ Email vào thẳng ô Mật khẩu. Chạy, phải đỏ.
- [x] Viết code. Chạy lại, phải xanh.

### Task 3: Kiểm tra

- [x] `npm run build` không lỗi.
- [x] `auth.spec.ts`, `session-security.spec.ts` và các test chạm trang đăng nhập trong `design-system-redesign.spec.ts` xanh.
- [x] Chụp 1440x900, 960x800, 390x844, 320x700 rồi so với mẫu 1.
