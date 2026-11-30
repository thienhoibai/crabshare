# WF-03 — một địa chỉ mỗi đơn, báo phí giao xa và email

## Quy tắc đã chọn

- Mỗi đơn dùng một địa chỉ nhận, người nhận và thông tin liên hệ. Các đợt trong đơn chia số lượng/ngày giao và dùng chung địa chỉ đó. Khách nhận ở hai nơi phải tạo hai đơn, mỗi đơn có cọc và thanh toán riêng; mức mua tối thiểu cũng kiểm riêng từng đơn.
- Địa chỉ phải có tọa độ. Bán kính được kiểm từ tọa độ điểm xuất hàng tới địa chỉ nhận; đây không phải độ dài tuyến đường xe chạy.
- Trong bán kính: đặt trực tiếp. Ngoài bán kính: khách xin báo phí, trại báo điều kiện/phí từng đợt hoặc từ chối. Yêu cầu và báo phí chưa giữ số lượng hoặc phát sinh cọc.
- Báo phí tối đa 48 giờ, không vượt thời điểm đóng đặt trước. Khách đồng ý điều kiện/phí trước khi tạo đơn. Hệ thống kiểm lại quyền sở hữu, địa chỉ/tọa độ, dòng hàng, lịch, hạn và số lượng trước khi tạo đơn, giữ số lượng và tạo yêu cầu cọc.
- Cọc tính trên tiền cua ước tính, không gồm phí giao. Phí được lưu theo từng đợt, cộng khi nghiệm thu: tiền cua thực nhận + phí đợt − cọc còn được sử dụng.
- Không tự chia lại đợt của đơn giao xa sau khi chốt vì sẽ làm sai báo phí. Thay đổi địa chỉ/lịch trước khi tạo đơn cần yêu cầu báo phí phù hợp; luồng xin điều chỉnh sau khi tạo đơn chưa triển khai.
- Chính sách phí hiện tại: đợt có ít nhất một con được nghiệm thu thì thu đủ phí đã chốt; không nhận con nào thì phí bằng 0. Phí không tự giảm theo số con thiếu và không tự hoàn theo khiếu nại tiền cua. Điều kiện xử lý phí khi sự cố cần được các bên thống nhất rõ trong điều kiện giao.

## Kết quả review

- Không đưa điều khoản miễn toàn bộ khiếu nại vận chuyển của bản nháp vào nhánh này. Giao xa vẫn sử dụng quy trình khiếu nại hiện có cho cua chết, yếu, giao trễ và các loại vấn đề khác.
- API từ chối thuộc tính không được hỗ trợ trong đối tượng đợt giao, tránh âm thầm bỏ qua địa chỉ riêng do client gửi.
- Đơn lưu bản chụp địa chỉ; sửa sổ địa chỉ sau đó không tự đổi nơi nhận trên đơn đã tạo.
- Web ràng buộc báo phí với mã địa chỉ, nội dung địa chỉ, tọa độ và bản nháp; đồng ý gắn với mã báo phí cụ thể. Không cho đặt khi chưa kiểm được phạm vi giao.
- Trại nhìn được số lượng và ngày từng đợt khi báo phí. Hóa đơn/biên bản tách phí giao khỏi tiền cua.
- Doanh thu chia vốn và căn cứ tính phí nền tảng loại trừ phí giao. Quyết toán P trả phí thu hộ cùng phần chi người nuôi; A cộng vào khoản nhà cung cấp; T giữ cách quyết toán nội bộ hiện có.

## Email

| Sự kiện | Người nhận | Nội dung chính |
|---|---|---|
| Requested | Chủ trại đang Active | Địa chỉ, lịch và số lượng cần báo phí |
| Offered / Declined | Khách đang Active | Phí từng đợt, điều kiện/hạn hoặc lý do từ chối |
| Accepted | Khách và chủ trại đang Active | Đơn mới đang chờ cọc, số tiền/hạn cọc và link web |

Email được lưu cùng giao dịch nghiệp vụ, gửi nền mỗi 30 giây, tối đa 20 thư/lượt. Unique theo yêu cầu/sự kiện/người nhận ngăn tạo trùng. SMTP lỗi thử lại tối đa 5 lần với khoảng chờ 1/2/4/8 phút; lease 2 phút phục hồi tiến trình dừng. Có thể gửi lặp nếu SMTP đã nhận thư nhưng tiến trình dừng trước khi ghi trạng thái Sent; không bảo đảm exactly-once qua SMTP.

Yêu cầu đã xử lý, báo phí hết hạn/đã dùng, lời nhắc đơn không còn chờ cọc và tài khoản không Active được bỏ qua. Khi SMTP chưa bật hoặc thiếu cấu hình, thư giữ Pending; Failed cần người vận hành kiểm tra, chưa có UI gửi lại.

## Tích hợp

1. Nhánh dựa trên `develop` có sẵn SMTP/EmailTemplateRenderer.
2. Chạy `V055__outside_radius_delivery_quotes.sql`, rồi `V056__delivery_quote_email_outbox.sql` theo quy trình migration của dự án, trước API mới. Không áp bản vá giao xa cũ dùng bảng riêng `preorder_delivery_quote`.
3. Nếu đã chạy V055 bản nháp có quality waiver ở CSDL local, không chạy lại tệp khác cùng version lên đó; dùng CSDL dev mới hoặc chuẩn bị migration nâng cấp riêng. Không thay thế lược đồ của CSDL đang dùng bằng thao tác xóa dữ liệu.
4. Cấu hình bí mật SMTP qua môi trường: `Email__Enabled`, `Email__SmtpHost`, `Email__SmtpPort`, `Email__Username`, `Email__Password` và `Email__WebBaseUrl`; bật `Jobs__Enabled`. Không đưa mật khẩu vào Git.
5. `Email__OverrideRecipient` chỉ chuyển hướng tài khoản mẫu `.local/.test/.invalid`, không chuyển mọi địa chỉ người dùng thật.
6. Chưa triển khai hoặc kiểm tra gửi SMTP thật trong lượt này. Kiểm thử backend dùng LocalDB tạm và sender giả; kiểm thử web dùng API mô phỏng.

## Kiểm tra

```powershell
dotnet test backend/tests/CrabShare.Api.Tests/CrabShare.Api.Tests.csproj -c Release -m:1 -nodeReuse:false -p:UseSharedCompilation=false --filter "FullyQualifiedName~Br15.Preorder|FullyQualifiedName~Br15.Delivery|FullyQualifiedName~Br15.Settlement|FullyQualifiedName~WorkflowEmailNotifierTests|FullyQualifiedName~PaymentEmailNotifierTests"
```

```powershell
cd web
npm ci
npm run build
npx playwright test customer-preorder.spec.ts operator-lists.spec.ts operator-delivery-quotes.spec.ts customer-order.spec.ts customer-deliveries-sites.spec.ts operator-shipments.spec.ts
```

Các ca trọng tâm gồm hai địa điểm/hai đơn và cọc độc lập, cấm địa chỉ riêng ở đợt, địa chỉ bị sửa, báo phí hết hạn, số lượng đã hết trước khi chấp nhận, cọc không cộng ship, rollback, thử lại SMTP/khóa worker, giữ quy trình khiếu nại và tách phí giao khỏi phần chia vốn.

Kết quả local ngày 30/11/2026: build API Release và build web đạt; 48/48 kiểm thử API/DB đạt. Nhóm UI đặt trước/báo phí/danh sách đạt 23/23; nhóm đơn hàng/địa chỉ/giao nhận đạt 29/30 ở lượt chung, ca nhận một phần timeout đã đạt 1/1 khi chạy riêng. Tổng cộng 53 ca UI riêng biệt đã có lượt đạt; chưa có một lượt chạy chung cả 53 ca không timeout. Các cảnh báo compiler có sẵn ở nền không thuộc thay đổi này.
