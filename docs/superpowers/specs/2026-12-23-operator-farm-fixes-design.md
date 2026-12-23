# Sửa phần Người nuôi: hồ sơ, hộp, chi phí, giải ngân, duyệt Lô, thông báo

Ngày: 2026-12-23. Chủ dự án chốt trong chat cùng ngày.

## Mục tiêu

Người nuôi khai hồ sơ đúng ngay từ đầu, hiểu tiền chạy thế nào và biết khi có nhà đầu tư ký. Admin có căn cứ để duyệt hồ sơ và chỉ rõ phần sai của Lô.

Không làm: đổi cách tính tiền, thu hồi Lô đã duyệt, đổi luật góp vốn, hiện lợi nhuận kỳ vọng.

## Quy tắc

| # | Quy tắc |
|---|---|
| D1 | Số giấy chứng nhận của hộ kinh doanh nhận ba dạng: 12 chữ số (phải trùng số định danh chủ hộ), 10 chữ số, hoặc 2 số + 1 chữ cái + `8` + 6 số (`61A8000214`). Không trùng với trại khác. Doanh nghiệp dùng chung mã số thuế 10 số. |
| D2 | Số điện thoại liên hệ của hồ sơ theo đúng quy tắc `PhoneNumbers.TryNormalizeVietnam`, báo lỗi khi rời ô, lưu dạng bắt đầu bằng 0. |
| D3 | Khi mở hồ sơ chờ duyệt, Admin thấy tên, địa chỉ, cơ quan thuế và tình trạng theo dữ liệu Thuế, kèm kết quả so tên. Kết quả chỉ để tham khảo, không tự duyệt hay từ chối. |
| D4 | `TaxRegistry:Mode` nhận `None` (mặc định, chỉ có đường dẫn sang trang tra cứu của Thuế), `Simulated` (bật sẵn ở máy dev, có nhãn "Dữ liệu mô phỏng") hoặc `Casso`. Chế độ Casso chỉ gửi mã số thuế, không gửi tên hay địa chỉ. Kết quả tìm thấy được nhớ 24 giờ trong bộ nhớ máy chủ để tiết kiệm lượt gọi. |
| D5 | Người nuôi khai tài khoản ngân hàng ngay trong hồ sơ. Trước khi duyệt, tài khoản ở trạng thái chờ và không nhận tiền được. Admin duyệt hồ sơ thì hệ thống so lại tên: khớp thì mở, không khớp thì khoá. |
| D6 | Tạo mới hoặc đổi kích thước kệ: tối đa 6 tầng, mỗi tầng 10 hộp. Kệ cũ lớn hơn giữ nguyên và vẫn đặt hộp vào ô trống được. |
| D7 | Trang tạo Lô có thẻ "Chi phí nuôi 1 con cua", tách tiền cua, thức ăn, điện nước. Ba phần cộng lại đúng bằng tổng. |
| D8 | Lịch giải ngân hiện đúng hai mốc. Mốc 1 = 100% tiền cua + phần đầu vụ của thức ăn, điện nước. Mốc 2 = phần còn lại. Trước Mốc 1 có dòng công nợ: người nuôi mua chịu của nhà cung cấp, hạn trả tính từ ngày nhận đủ cua. |
| D9 | Khi trả Lô về hoặc từ chối, Admin chọn một hay nhiều phần sai (kế hoạch, chi phí, giá bán, chia lời, vấn đề khác) và ghi góp ý riêng từng phần. Người nuôi thấy phần đó tô đỏ kèm góp ý, bấm vào thì tới đúng chỗ. Gửi duyệt lại thì góp ý cũ được xoá. |
| D10 | Người nuôi có chuông và trang thông báo khi nhà đầu tư ký hợp đồng. Bấm vào mở đúng hợp đồng. Số trên chuông đếm thông báo mới từ lần mở trang gần nhất trên thiết bị đó. |

## Cách làm đã cân nhắc

- **Tra dữ liệu Thuế.** Tự gọi trang tra cứu của Thuế thì vướng mã xác nhận. Gọi Casso thì ổn định nhưng cần tài khoản riêng để có dữ liệu thật. Chọn: Casso đặt sau một giao diện chung, kèm bản mô phỏng cho demo.
- **Lưu góp ý từng phần của Lô.** Để trong nhật ký kiểm toán thì không cần thêm cột nhưng phải đọc ngược. Chọn: thêm cột `batch.review_issues` (V108); `rejection_reason` vẫn giữ câu tóm tắt cho email và danh sách.
- **Thông báo.** Lập bảng thông báo riêng thì đánh dấu đã đọc được trên mọi thiết bị nhưng nhiều việc hơn. Chọn: đọc từ chữ ký hợp đồng như trang của nhà đầu tư, mốc đã xem lưu trên thiết bị. Nhánh `develop` sau đó có hộp thư chung cho mọi vai trò (`InboxBell`, V102 `user_notifications`) và đã báo chủ trại khi nhà đầu tư ký; khi gộp nhánh thì dùng hộp thư chung, bỏ chuông, trang `/operator/notifications` và `noticesSeen.ts` của bản này.

## Mã thử của chế độ mô phỏng

Tính theo ba số cuối của mã số thuế: `997` tên khác hồ sơ, `998` ngừng hoạt động, `999` không tìm thấy. Mọi mã khác trả đúng tên và địa chỉ trên hồ sơ.

## Chưa chắc chắn

- Cấu trúc số giấy chứng nhận từ 1/7/2025 mới dựa trên bài của luật sư, chưa đối chiếu nguyên văn Điều 91 Nghị định 168/2025/NĐ-CP. Vì vậy hệ thống nhận cả ba dạng.
- Chưa gọi Casso bằng tài khoản riêng. Dạng dữ liệu trả về lấy từ trang demo của họ ngày 2026-12-23.
