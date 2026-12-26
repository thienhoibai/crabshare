# CrabShare: Phiếu và TL nháp theo mô hình bán mới

> Bản nháp 18/12/2026, để team và người hướng dẫn xem. **Chưa có hiệu lực.** Các file Word gốc trong `D:\Crabshare_TaiLieu` chưa bị sửa.
> Mỗi dòng đặt nội dung đang có cạnh nội dung đề xuất. Cột "Hiện tại" là tóm tắt sát nghĩa, không phải trích nguyên văn.
> Các điểm chưa quyết nằm trong [danh sách cần chốt](mo-hinh-ban-moi-cac-diem-can-chot.md).

## 1. Đổi gì, nói ngắn gọn

| | Hiện tại | Mô hình mới |
|---|---|---|
| Ai đặt trước có cọc | Khách sỉ, và cả nhà đầu tư | Chỉ nhà đầu tư của chính Lô đó (bao tiêu) |
| Khách sỉ mua khi nào | Đặt trước khi Lô gọi vốn | Mua cua đã phân hạng, sau thu hoạch |
| Điều kiện mở Lô | Đủ vốn tối thiểu **và** đủ tỷ lệ đặt trước | Chỉ cần đủ vốn tối thiểu |
| Hết hạn bán còn cua | Đơn hàng cuối cho bên cam kết thu mua, giá không dưới giá sàn | Nhà đầu tư biểu quyết: giảm 20% bán thêm 7 ngày, hoặc dừng và chia cua |
| Bên cam kết thu mua | Có | Bỏ |

## 2. Phiếu FA26SE229 v1.7

| Chỗ sửa | Hiện tại | Bản nháp |
|---|---|---|
| Tóm tắt thay đổi phiên bản | Khách mua sỉ bằng đặt trước có cọc trước khi nuôi; bỏ bán lẻ và cửa sổ bao tiêu; giá sàn và đơn hàng cuối | Nhà đầu tư được bao tiêu có cọc khi góp vốn; khách sỉ mua cua đã phân hạng sau thu hoạch; vẫn không bán lẻ; bỏ đơn hàng cuối, thay bằng biểu quyết giảm giá hoặc chia cua |
| Mục "Gọi vốn theo Lô" | Lô P chỉ mở khi đạt vốn tối thiểu khả thi và tỷ lệ đặt trước tối thiểu | Lô P mở khi đạt vốn tối thiểu khả thi. Bao tiêu là tuỳ chọn, không phải điều kiện mở Lô |
| Mục "Bán trước số lượng lớn và giao theo đợt" | Khách sỉ đặt trước theo quy cách và đặt cọc khi Lô gọi vốn | Nhà đầu tư đăng ký bao tiêu cua Đạt và cọc khi Lô gọi vốn. Sau thu hoạch, phần còn lại được rao cho khách sỉ: khách đặt trên web, cọc, trả phần còn lại khi nghiệm thu |
| Phần dư | Bán cho bên cam kết thu mua qua một đơn hàng cuối, không dưới giá sàn | Nhà đầu tư biểu quyết theo tỷ lệ vốn: giảm 20% và bán thêm 7 ngày, hoặc dừng bán và chia cua theo tỷ lệ vốn |
| Vai trò Nhà đầu tư | Đặt trước trong cùng Lô như khách hàng | Đăng ký bao tiêu ở Lô mình góp vốn; biểu quyết xử lý cua còn lại; nhận cua được chia |
| Vai trò Khách hàng | Tìm Lô, đặt trước theo quy cách, chia đợt giao | Tìm Lô đang rao bán, đặt trên số cua thật đang có |
| Vai trò Người nuôi | Ghi nhận bên cam kết thu mua, đặt giá sàn | Khai tỷ lệ giảm giá loại 2, hạn nhận hàng bao tiêu |
| Tham số Admin | Có tỷ lệ đặt trước tối thiểu | Bỏ tham số này ở lô P; thêm khoảng giảm giá loại 2 (10% đến 20%, mặc định 15%), mức giảm khi bán chậm, số ngày bán thêm, thời gian biểu quyết |
| Job nền | Nhắc lập đơn hàng cuối khi hết hạn bán | Mở biểu quyết, gửi email, mở và đóng đợt giảm giá |
| Quy tắc phân bổ lỗ | Phần dư bán theo giá sàn đã công bố | Phần dư giảm giá hoặc chia bằng hiện vật; không còn mức giá tối thiểu được cam kết |
| **O1 (RQ1), danh sách bất biến kiểm thử** | Có bất biến "đơn hàng cuối không dưới giá sàn" | Bỏ bất biến này. Thay bằng: tổng số cua chia ra đúng bằng số cua còn lại; tổng tiền bù trừ khi chia cua bằng 0; không giảm giá hai lần trên một con cua |

Dòng cuối chạm tới **câu hỏi nghiên cứu RQ1**, nên cần người hướng dẫn đồng ý, không chỉ team tự quyết.

## 3. Business Rule

Đã tách thành bản riêng, viết đủ câu chữ từng quy tắc: [Business Rule nháp](business-rule-nhap-mo-hinh-ban-moi.md).

## 4. Các TL

| Tài liệu | Hiện tại | Bản nháp |
|---|---|---|
| TL-09 Xác nhận rủi ro | Phần dư có giá sàn do bên thu mua cam kết | Thêm: không còn giá tối thiểu được cam kết; nhà đầu tư có thể nhận cua thay cho tiền |
| TL-11 Ngân sách chuẩn | Phần tiết kiệm thuộc người nuôi | Chi phí chuẩn gồm 7 ngày bán; từ ngày bán thứ 8, kể cả 7 ngày giảm giá, người nuôi tự chịu |
| TL-12 Công thức quyết toán | Đã bỏ giao hiện vật | Đưa lại chia cua bằng hiện vật, ghi 0 đồng vào doanh thu thực thu (tạm dùng) |
| TL-23 Hạn bán và phần dư | Chọn Phương án 4: hạn bán ngắn và đơn hàng cuối. Đã loại tự động giảm giá và giao hiện vật | Phương án mới: hạn bán 14 ngày, rồi biểu quyết giảm giá hoặc chia cua. Phải trả lời hai lý do từng loại: (1) quyền tự định giá: nay giảm giá do nhà đầu tư biểu quyết và đã ghi trong hợp đồng, không phải phần mềm tự ép; (2) nhà đầu tư phải tự lo nhận cua: nay có quy tắc nhận cua ở mục G của Business Rule nháp |
| TL-27 Định giá | Giá khoá, không khuyến mãi; người nuôi tự ghi giá cua kém | Giữ giá khoá; thêm giá loại 2 và một đợt giảm giá có biểu quyết |
| TL-28 Giữ chỗ và chống bán vượt | Giữ chỗ theo số con sẽ có | Giữ chỗ trên từng con cua thật đang rao |
| TL-30 Cam kết bao tiêu | Chọn Phương án 4: bỏ bao tiêu gắn với khoản góp, dùng bên thu mua ngoài | Quay lại bao tiêu của nhà đầu tư. Phải trả lời lý do từng loại, tức xung đột lợi ích về giá: nay giá bao tiêu bằng chào giá đã khoá trước khi gọi vốn, người mua không thương lượng được |

## 5. Điều kiện để sửa file gốc

1. Người hướng dẫn đồng ý sửa Phiếu, gồm cả danh sách kiểm thử của RQ1.
2. Nhóm trả lời các điểm còn lại trong [danh sách cần chốt](mo-hinh-ban-moi-cac-diem-can-chot.md).
3. Nhóm quyết định lô T có theo mô hình này không.
