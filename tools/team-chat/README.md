# Bong bóng hỏi nghiệp vụ (chỉ trên máy của nhóm)

Chạy web bằng `npm run dev` thì mọi trang, mọi vai trò đều có bong bóng ở góc phải dưới. Bản web chính thức không có: `web/vite.config.ts` chỉ nạp thư mục này khi chạy dev.

## Cần có
- Claude Code cài trên máy. Lần đầu bấm nút "Đăng nhập" trong bong bóng rồi bấm đồng ý trên trình duyệt; máy lưu lại cho những lần sau, khi nào phiên hết hạn thì đăng nhập lại. Ai hỏi thì trừ hạn mức gói Claude của người đó.
- Claude chỉ được đọc và tìm trong dự án, không sửa tệp, không chạy lệnh. Tệp cấu hình, khoá, dữ liệu mẫu có tài khoản bị chặn trong `quyen-doc.json`.

## Cập nhật
- **Code:** không phải làm gì. Mỗi câu hỏi đọc thẳng code đang có trên máy, kéo develop về là theo code mới. Dòng trên đầu khung chat báo khi máy còn thiếu thay đổi của develop (tính theo lần fetch gần nhất).
- **Phiếu, Business Rule, TL:** khi tệp Word gốc đổi thì chạy `python -X utf8 tools/team-chat/cap-nhat-tai-lieu.py [thư mục tài liệu]`.
- **Ghi chú nhóm:** bấm "Sai hoặc thiếu? Bổ sung" dưới câu trả lời, hoặc mở "Ghi chú nhóm". Mỗi ghi chú là một tệp trong `bo-sung/`, commit thư mục này thì cả nhóm cùng thấy.

## Chỉnh
- Cách trả lời và chỗ tra: `huong-dan.md`.
- Biến môi trường: `TEAM_CHAT_MODEL` chọn mô hình khác, `TEAM_CHAT_CLAUDE` chỉ đường dẫn tới lệnh claude.
- Sửa `plugin.mjs` xong thì lưu lại `web/vite.config.ts` hoặc chạy lại `npm run dev` để web nạp bản mới.
