# Lỗi từ BE tới FE: thiết kế

Ngày 2026-12-25. Đã được chủ dự án duyệt ("Làm toàn bộ").

## Vì sao

BE đã gom ngoại lệ về `GlobalExceptionHandler` và FE đã đọc lỗi qua `errorMessage()`, nhưng:

- Validate tự động (`[Required]`, `[Range]`…) trả câu tiếng Anh, và FE hiện nguyên câu đó.
- Lỗi do hệ thống tự trả (401, 404, 405, 415) không có câu báo, nên web chỉ hiện "Có lỗi xảy ra".
- Vi phạm ràng buộc CSDL lộ tên `ck_…`; mất kết nối CSDL trả 500.
- FE nối lỗi của mọi ô thành một câu, có chỗ hiện lỗi như thông báo thành công, có chỗ không báo gì.

## Mục tiêu

1. Mọi lỗi BE trả về đều có `code` và `detail` tiếng Việt, không lộ tên bảng, tên ràng buộc, câu của framework.
2. Lỗi của ô nào hiện dưới ô đó, con trỏ nhảy tới ô sai đầu tiên; lỗi không thuộc ô nào hiện trong khung báo của form.
3. Người dùng phân biệt được: mất mạng, quá thời gian chờ, hết phiên, không có quyền, hệ thống bận.

Không làm: đổi định dạng lỗi (khoá `errors` giữ nguyên để app mobile không hỏng), sửa code mobile, hiện mã lỗi kỹ thuật cho người dùng, viết lại các quy tắc nghiệp vụ.

## Các cách đã cân nhắc

| Cách | Đánh đổi |
|---|---|
| **Sửa tập trung ở hai đầu (đã chọn)** | Sửa ít chỗ; form và DTO mới tự có câu tiếng Việt |
| Viết `ErrorMessage` cho từng dòng validate | Khoảng 670 chỗ, DTO mới dễ quên |
| FE tự dịch theo mã lỗi | Hơn 1.000 mã, web và mobile phải làm hai lần |

## BE

- **Câu validate** (`Common/Errors/ValidationMessages.cs`): đặt câu tiếng Việt theo loại quy tắc cho mọi thuộc tính chưa có `ErrorMessage`. Tên ô lấy từ một bảng nhãn; không có trong bảng thì gọi là "Thông tin này". Câu đã viết riêng giữ nguyên.
- **Phản hồi 400**: `code = validation.invalid`, mỗi ô một câu, bỏ dòng thừa kiểu `req`, không chép câu của bộ đọc JSON.
- **Mọi lỗi khác**: `CustomizeProblemDetails` bổ sung `code` và `detail` theo mã HTTP khi còn thiếu.
- **CSDL**: tên ràng buộc chỉ ghi log. Hết giờ, khoá chéo, mất kết nối → 503 `db.unavailable`. Hai người cùng sửa → 409 `db.concurrency`. Dữ liệu quá dài → 422.

## FE

- `shared/api/errors.ts`: `errorMessage`, `fieldErrors`, `LocalError`, `shouldRetry`. Không phụ thuộc React.
- `FormErrors` bọc quanh form và nhận `error` của mutation; `Field name="…"` tự lấy câu báo của ô mình. `OpConfirm` có sẵn `FormErrors`.
- `ErrorNote` là khung báo lỗi duy nhất của form, có `role="alert"`, chỉ nói những lỗi chưa hiện ở ô.
- Người dùng sửa ô thì câu báo của ô đó biến mất.
- Trang đăng nhập nói rõ khi phiên đã hết hạn.
- Truy vấn bị 4xx thì không tự gọi lại.
- Tải tệp bị lỗi thì đọc lý do thật trong phản hồi.
