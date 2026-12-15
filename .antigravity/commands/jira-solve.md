---
description: Tự động tiếp nhận Jira ticket, tạo branch, lập trình và kiểm thử với cơ chế Circuit Breaker
---

# Lệnh /jira-solve <TICKET-ID>

Quy trình tự động hóa xử lý task từ Jira sang mã nguồn local:

## 1. Intake (Tiếp nhận & Phân tích)
- Sử dụng tool MCP Jira (`jira/get_issue` hoặc `jira_get_issue`) để lấy chi tiết ticket `<TICKET-ID>`.
- Đọc kỹ phần Description, Acceptance Criteria và các nhãn (Labels).
- Tóm tắt lại yêu cầu và mục tiêu kỹ thuật ra màn hình (3-5 gạch đầu dòng).
- Tạo nhánh làm việc mới từ `develop` (hoặc nhánh mặc định của dự án):
  ```bash
  git checkout -b feat/<TICKET-ID>-<mo-ta-ngan>
  ```

## 2. Locate & Plan
- Xác định phạm vi: chỉ chọn tối đa 3–5 file cốt lõi cần chỉnh sửa trong dự án (`backend/`, `web/`, hoặc `mobile/`).
- Lên kế hoạch thực hiện ngắn gọn.

## 3. Develop & Circuit Breakers
- Tiến hành chỉnh sửa code, tuân thủ nghiêm ngặt quy tắc trong `agent.md`:
  - **Read Limit:** Không đọc một file quá 2 lần trong phiên làm việc.
  - **Search Cap:** Không tìm kiếm quá 3 lệnh liên tiếp mà không có hành động.
  - **2-Strike Rule:** Sửa lỗi cùng một vị trí đến lần thứ 2 thất bại phải DỪNG LẠI và báo cáo giả thuyết cho người dùng.
  - **Scope Discipline:** Tuyệt đối không tự ý refactor các file ngoài phạm vi ticket.

## 4. Verification (Kiểm thử)
- Chạy các lệnh kiểm thử tương ứng với phần vừa sửa:
  - Web: `npm run lint --prefix web`
  - Backend: `dotnet build backend/CrabShare.sln --no-restore` và `dotnet test backend/CrabShare.sln`
  - Mobile: `flutter analyze mobile/` và `flutter test mobile/`
- Đảm bảo tất cả lệnh kiểm tra đều PASS hoàn toàn.

## 5. Local Commit & Approval Gate
- Khi verify thành công, tiến hành commit ở local:
  ```bash
  git add <cac-file-thay-doi>
  git commit -m "<TICKET-ID>: <mô tả ngắn bằng tiếng Anh>"
  ```
- **DỪNG LẠI Ở ĐÂY:** Báo cáo tóm tắt các file đã sửa và kết quả test. Hỏi người dùng:
  *"Bạn có muốn chuyển sang bước tạo Pull Request bằng lệnh `/ship-pr` không?"*
