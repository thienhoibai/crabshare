# Thiết kế: Làm lại giao diện đăng ký, chọn vai trò và đăng nhập

Ngày: 2026-12-22. Người dùng đã xem ba mẫu và chọn mẫu 1.
Phạm vi: `/register`, `/login`; `/forgot-password` và `/reset-password` đổi theo vì dùng chung khung `AuthLayout`.

## Mục tiêu

- Người đăng ký thấy điều kiện của từng vai trò trước khi chọn, trên mọi thiết bị, không cần rê chuột.
- Đăng ký và đăng nhập dùng chung một khung, trên điện thoại biểu mẫu nằm đầu trang.

Không làm: đổi API, đổi quy tắc kiểm tra ô nhập, đổi cách đọc và đồng ý điều khoản, thêm font hay thư viện.

## Vấn đề hiện tại

- Ghi chú vai trò mặc định là của Khách mua sỉ ("không cần chụp CCCD") khi chưa rê chuột, nên Nhà đầu tư và Chủ trại dễ hiểu sai, nhất là trên điện thoại.
- Ba thẻ xếp ngang quá hẹp, chữ xuống 3–4 dòng.
- Đổi tab Đăng ký / Đăng nhập làm mất tham số `next`.

## Các hướng đã cân nhắc

1. **Đã chọn (mẫu 1): khung hai cột, ba vai trò là ba hàng dọc.** Đủ chỗ ghi điều kiện, bố cục không nhảy giữa hai bước.
2. Danh sách chữ ngăn bằng đường kẻ, ảnh trại bên phải (mẫu 2). Người dùng không chọn.
3. Vai trò vẽ thành hộp nuôi cua (mẫu 3). Người dùng loại.

## Thiết kế

- **Khung (từ 960px):** một khung trắng viền mảnh, bo 8px. Cột trái nền `#123a2d` gồm tiêu đề "Góp vốn. Nuôi cua. / Chia từng đồng.", ảnh cua tỉ lệ 16:10 và danh sách bên dưới. Chữ không đè lên ảnh, giữ quyết định ngày 2026-12-21.
- **Dưới 960px:** ẩn cả cột trái.
- **Chọn vai trò:** tiêu đề "Bạn tham gia với vai trò nào?". Mỗi hàng có icon, tên, mô tả, điều kiện. Bấm hàng là sang biểu mẫu.
- **Điền thông tin:** cột trái hiện ba bước của vai trò. Dưới 960px, điều kiện hiện dưới thanh vai trò đã chọn.
- **Đăng nhập:** biểu mẫu rộng 440px ở giữa cột phải. "Quên mật khẩu?" nằm ngang hàng nhãn Mật khẩu nhưng đứng sau ô nhập trong thứ tự Tab.
- **Tab Đăng ký / Đăng nhập:** giữ `next`.

| Vai trò | Điều kiện | Các bước |
|---|---|---|
| Khách hàng mua sỉ | Không cần CCCD hay giấy phép kinh doanh | Tạo tài khoản; Điền tên quán và điểm giao hàng; Đặt mua cua theo lô |
| Nhà đầu tư cá nhân | Xác minh bằng CCCD | Tạo tài khoản; Xác minh CCCD và thêm tài khoản nhận tiền; Chọn lô để góp vốn |
| Chủ trại nuôi | Cần giấy đăng ký kinh doanh và ảnh trại | Tạo tài khoản; Gửi giấy đăng ký kinh doanh và ảnh trại; Mở lô sau khi hồ sơ được duyệt |

Cuối danh sách vai trò: "Tài khoản Nhà đầu tư và Chủ trại dùng riêng, không dùng chung."

Nguồn quy tắc: BR-005, BR-009, BR-014 và các quyết định 2026-12-02, 2026-12-06 trong `docs/business-context.md`. Mẫu 1 ghi Chủ trại "điền thông tin trại"; bản này ghi rõ giấy tờ và ảnh trại cho đúng luồng `/register-operator`.
