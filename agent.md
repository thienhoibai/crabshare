# PROJECT CONTEXT & TECH STACK
- **Tech Stack:**
  - **Backend:** .NET 10 Web API (C#), EF Core 10, DbUp, SQL Server / LocalDB, xUnit
  - **Web:** React 19, Vite, TypeScript 5.8, Tailwind 4, TanStack Query, Zustand, Axios, Playwright
  - **Mobile:** Flutter 3, Dart, Riverpod 3, go_router, Dio
  - **Database:** SQL Server Migrations (`database/migrations/`)
- **Main Directories:**
  - `backend/` (API C#, EF Core, DbUp, Tests)
  - `web/` (React 19 SPA, TypeScript, Tailwind 4)
  - `mobile/` (Flutter Mobile App)
  - `database/` (SQL Migrations & Seed Data)
  - `docs/` (Architecture, Conventions, Tech Stack)
- **Verification Commands:**
  - **Typecheck:**
    - Web: `npm run lint --prefix web` (`tsc -b --noEmit`)
    - Backend: `dotnet build backend/CrabShare.sln --no-restore`
    - Mobile: `flutter analyze mobile/`
  - **Lint:**
    - Web: `npm run lint --prefix web`
    - Mobile: `flutter analyze mobile/`
    - Backend: `dotnet format backend/CrabShare.sln --verify-no-changes`
  - **Unit Test (Single File):**
    - Web: `npx --prefix web playwright test <test-file>`
    - Backend: `dotnet test backend/CrabShare.sln --filter "FullyQualifiedName~<ClassName>"`
    - Mobile: `flutter test mobile/<test_file_path>`

# ANTI-LOOP CIRCUIT BREAKERS (QUY TẮC BẮT BUỘC CHO GEMINI 3.8 FLASH)
<loop_prevention_rules>
1. **Read Limit (Giới hạn đọc file):** TUYỆT ĐỐI KHÔNG đọc cùng một file quá 2 lần trong một phiên xử lý. Nếu đọc 2 lần vẫn chưa rõ nguyên nhân, phải dừng lại và báo cáo giả thuyết cho người dùng.
2. **Search Cap (Giới hạn tìm kiếm):** Không chạy quá 3 lệnh tìm kiếm (`grep`, `find`, `rg`) liên tiếp mà không chuyển sang bước lập kế hoạch hoặc sửa code.
3. **2-Strike Rule (Ngắt vòng lặp sửa lỗi):** Nếu chạy lệnh Typecheck/Lint/Test và sửa cùng một lỗi đến lần thứ 2 vẫn thất bại -> DỪNG LẠI NGAY LẬP TỨC. Tóm tắt ngắn gọn 2 cách đã thử và hỏi ý kiến người dùng, cấm tự ý thử lần thứ 3.
4. **Scope Discipline (Kỷ luật phạm vi):** Chỉ sửa đổi các file nằm trong yêu cầu của task. Không tự ý refactor hoặc format các file lân cận.
</loop_prevention_rules>

# EXECUTION WORKFLOW (4 BƯỚC CHUẨN)
1. **Locate:** Xác định tối đa 3–5 file liên quan trực tiếp nhất đến yêu cầu.
2. **Plan:** Viết 3–5 gạch đầu dòng ngắn gọn mô tả thay đổi sắp thực hiện.
3. **Patch:** Thực hiện sửa code gọn gàng, tuân thủ convention sẵn có của repo.
4. **Verify:** Chạy lệnh Typecheck và Lint trên các file vừa sửa để đảm bảo không phát sinh lỗi cú pháp.

# JIRA & GITHUB WORKFLOW (HUMAN-IN-THE-LOOP)
<external_tools_protocol>
1. **Intake (Nhận việc từ Jira):**
   - Dùng `mcp(jira/get_issue)` để lấy thông tin mô tả và Acceptance Criteria của ticket.
   - Tạo nhánh mới ở local theo chuẩn: `git checkout -b feat/<JIRA-KEY>-mo-ta-ngan` (hoặc `fix/<JIRA-KEY>-...`).
2. **Develop & Verify (Lập trình & Kiểm thử):**
   - Thực hiện code theo 4 bước chuẩn và tuân thủ `<loop_prevention_rules>`.
   - Chỉ được phép `git add` và `git commit -m "<JIRA-KEY>: <mô tả>"` sau khi Typecheck và Lint đã PASS hoàn toàn.
3. **Approval Gate (Cổng chờ duyệt — BẮT BUỘC DỪNG):**
   - Trước khi đẩy code lên remote (`git push`), tạo Pull Request trên GitHub hoặc cập nhật trạng thái/comment trên Jira, BẮT BUỘC in ra màn hình bản nháp (Draft Preview) gồm:
     + **Branch & Commit Summary:** Các file đã thay đổi.
     + **Draft GitHub PR:** Tiêu đề PR và nội dung mô tả (Problem, Solution, Test Result).
     + **Draft Jira Update:** Nội dung comment và trạng thái mới dự kiến chuyển trên Jira.
   - Sau khi in bản nháp, mới gọi tool/command tương ứng để hệ thống Antigravity bật hộp thoại chờ người dùng bấm **Approve**.
</external_tools_protocol>

# CROSS-AGENT MEMORY (Claude <-> Antigravity) — BẮT BUỘC
1. **Đầu mỗi phiên**, trước khi sửa bất cứ gì: đọc `.ai-memory/MEMORY.md`, `.ai-memory/handoff.md`, `.ai-memory/decisions.md` và dòng WRITE mới nhất của Claude trong `.ai-memory/sync-log.md`.
2. Ghi ngay 1 dòng **READ** vào cuối `.ai-memory/sync-log.md` theo định dạng trong file đó (`ack W<n>` + tóm tắt bằng lời của bạn việc Claude vừa làm). Không chép nguyên văn.
3. **Cuối phiên / sau mốc lớn**: cập nhật `MEMORY.md`, `handoff.md`, rồi ghi 1 dòng **WRITE** (số W kế tiếp).
4. Người dùng kiểm tra bằng `powershell -File .ai-memory/check.ps1`.
