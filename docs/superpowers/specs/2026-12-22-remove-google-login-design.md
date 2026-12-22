# Thiết kế gỡ đăng nhập Google, chỉ giữ email + mật khẩu

Ngày: 2026-12-22
Quy mô: Thay đổi nhỏ (chủ yếu xoá code; một migration xoá cột).
Trạng thái: Chủ sản phẩm đã duyệt ngày 2026-12-22, gồm cả việc xoá hẳn cột `google_subject`.

## 1. Mục tiêu và lý do

Chủ sản phẩm yêu cầu bỏ toàn bộ phần đăng nhập Google, chỉ còn đăng nhập thường, hệ thống vẫn hoạt động bình thường.

### Ngoài phạm vi
- Google Maps (`VITE_GOOGLE_MAPS_API_KEY`, liên kết chỉ đường) và phông chữ Google.
- Luồng chọn vai trò khi đăng ký thường, quên/đặt lại/đổi mật khẩu.
- Sửa migration cũ `V034__google_auth.sql`.

### Điều cần tránh
- Khoá vĩnh viễn tài khoản từng tạo bằng Google: các tài khoản này có `password_hash = ''`.
- Để lộ qua API đăng nhập rằng một email có tồn tại nhưng chưa có mật khẩu.

## 2. Các phương án đã cân nhắc

1. **Gỡ toàn bộ code, API, cấu hình và cột CSDL (đã chọn).** Sạch nhất. Đánh đổi: mất liên kết Google đã lưu, không hoàn tác được.
2. **Gỡ code, giữ cột CSDL.** Dễ bật lại sau này, nhưng để lại cột không ai dùng.
3. **Chỉ ẩn nút bằng cách bỏ trống Client ID (loại).** API và code vẫn còn, không đúng yêu cầu.

## 3. Thiết kế

### Backend
- Xoá `POST /api/auth/google`, `POST /api/auth/google/complete`, các DTO Google, `GoogleTokenVerifier`, mã chờ chọn vai trò trong `TokenService`, đăng ký DI và cấu hình `GoogleAuth`.
- Bỏ `GoogleLinked` khỏi hồ sơ tài khoản. **Giữ `HasPassword`** vì tài khoản cũ chưa có mật khẩu vẫn cần màn "Thiết lập mật khẩu".
- Giữ nhánh băm giả khi `PasswordHash` rỗng trong `LoginAsync`.

### CSDL
- `V101__drop_google_auth.sql` xoá index `ux_app_user_google_subject` rồi xoá cột `google_subject`. Workflow deploy dừng API cũ trước khi chạy migration nên không có khoảng API cũ đọc cột đã mất.

### Web và mobile
- Xoá nút Google ở đăng nhập, đăng ký; xoá màn chọn vai trò sau khi vào bằng Google; xoá CSS, biến môi trường, badge và câu chữ liên quan.
- Màn "Thiết lập mật khẩu" đổi câu giải thích sang "Tài khoản này chưa có mật khẩu".

### Tài khoản từng tạo bằng Google
- Vào lại bằng "Quên mật khẩu": liên kết đặt lại gửi tới email của tài khoản. Có test CSDL chứng minh tài khoản `password_hash = ''` đặt lại được mật khẩu và đăng nhập được.
- Phụ thuộc: môi trường thật phải cấu hình gửi email.

## 4. Kiểm chứng
- Build backend, test auth/bảo mật/đặt lại mật khẩu, chạy migration trên CSDL thử nghiệm.
- `npm run build` và các spec Playwright bị ảnh hưởng (bộ đầy đủ để CI chạy).
- `flutter analyze` và `flutter test`.
- Quét lại mã nguồn, chỉ còn các nhắc tới Google không thuộc đăng nhập và migration lịch sử.

## 5. Việc làm tay

### Trước khi đưa vào `develop` (push tự chạy migration lên Azure, không hoàn tác được)
- Xác nhận App Service đã bật gửi email (`Email__Enabled`, `Email__Username`, `Email__Password`) và thử "Quên mật khẩu" một lần tới hộp thư thật. Khi email tắt, API vẫn báo đã gửi liên kết nhưng không có thư nào đi.
- Đếm tài khoản bị ảnh hưởng: `SELECT COUNT(*) FROM dbo.app_user WHERE password_hash = ''`.
- Tài khoản đã đổi địa chỉ email Google sau khi đăng ký không tự lấy lại được, vì liên kết gửi tới email cũ trong hệ thống; Quản trị xử lý tay.

### Sau deploy
- Xoá `VITE_GOOGLE_CLIENT_ID` trên Vercel và `GoogleAuth__ClientId`/`GoogleAuth__ClientIds__*` trên Azure App Service, nếu có đặt.
