---
description: Soạn thảo bản nháp, đẩy code lên remote, tạo GitHub PR và cập nhật Jira qua cổng phê duyệt người dùng
---

# Lệnh /ship-pr

Quy trình phát hành Pull Request và đồng bộ Jira ticket (có Human-in-the-Loop):

## 1. Inspect Local Status
- Kiểm tra trạng thái git hiện tại:
  ```bash
  git status
  git log -1 --stat
  ```
- Trích xuất thông tin Ticket ID (ví dụ: `CS-XX`) từ tên branch hoặc commit message gần nhất.

## 2. Draft Preview (Soạn thảo bản nháp — BẮT BUỘC IN RA MÀN HÌNH)
In ra màn hình bản nháp chi tiết trước khi gọi bất kỳ lệnh push hay create nào:

### [DRAFT PREVIEW]
* **Branch hiện tại:** `<current-branch>` $\rightarrow$ **Target Branch:** `develop`
* **Commit tóm tắt:** `<commit-hash> - <commit-message>`
* **Bản nháp GitHub Pull Request:**
  - **Title:** `<TICKET-ID>: <Tiêu đề PR>`
  - **Body:**
    ```markdown
    ## 🎯 Mục đích (Problem)
    - Giải quyết issue <TICKET-ID>: <mô tả>

    ## 🛠 Giải pháp (Solution)
    - <Các thay đổi kỹ thuật chính>

    ## ✅ Kết quả kiểm thử (Test Results)
    - Lint / Typecheck: PASS
    - Unit Tests: PASS
    ```
* **Bản nháp cập nhật Jira:**
  - **Trạng thái chuyển tiếp:** `In Review` (hoặc trạng thái tương ứng)
  - **Nội dung Comment:** `Đã tạo PR cho task này: <PR-URL-dự-kiến>`

---

## 3. Trigger Push & PR (Kích hoạt cổng phê duyệt)
Sau khi in bản nháp, thực hiện lần lượt các lệnh sau (hệ thống sẽ hiển thị hộp thoại `ask` theo `.antigravity/settings.json` để người dùng bấm Approve):

1. **Đẩy branch lên remote:**
   ```bash
   git push -u origin <current-branch>
   ```
2. **Tạo GitHub Pull Request:**
   - Sử dụng GitHub CLI:
     ```bash
     gh pr create --title "<TICKET-ID>: <Tiêu đề PR>" --body "<Nội dung Body>" --base develop
     ```
   - Hoặc gọi qua GitHub MCP tool.
3. **Cập nhật Jira:**
   - Dùng Jira MCP tool để thêm comment kèm link PR vừa tạo và chuyển trạng thái ticket sang `In Review`.
