# Đặc tả Quy tắc Đặt trước Ngoài bán kính & Cam kết Chất lượng (WF-03, WF-05, WF-06)

Tài liệu này tổng hợp phần nội dung chuẩn hóa để cập nhật trực tiếp vào **Google Docs / Báo cáo Cam kết R2** cho mục **WF-03 (`F-07`)** và **WF-05 (`F-13`)**, đồng bộ 100% với mã nguồn `d:\crabshare`.

---

## 1. Cập nhật cho WF-03 · Đặt trước sỉ và đặt cọc (`F-07`)

### Luồng chính (Bổ sung bước ngoài bán kính)
- **Bước 2**: Bản đồ hiện mọi Lô đang nhận đặt trước và đánh dấu Lô có bán kính giao phủ địa chỉ. Địa chỉ giao bắt buộc phải có tọa độ. Giao trong bán kính đã gồm trong giá.
- **Khách ngoài bán kính**: Hệ thống hiển thị cảnh báo khoảng cách vượt bán kính tiêu chuẩn của Lô và không cho đặt thẳng. Khách có thể gửi **Yêu cầu điều kiện & phụ phí giao xa** (kèm quy cách, số lượng và lịch đợt giao dự kiến; chưa giữ tồn cua và chưa tạo mã cọc).
- **Người nuôi phản hồi**: Người nuôi xem yêu cầu ngoài bán kính, nhập **Điều kiện vận chuyển** và **Phụ phí giao xa cho từng đợt** (báo phí có hiệu lực tối đa 48 giờ và không vượt quá hạn đóng đặt trước của Lô), hoặc từ chối kèm lý do.
- **Xác nhận kép trước khi đặt cọc**: Khi người nuôi đã gửi báo phí (`Offered`), khách hàng bắt buộc phải tick đủ **2 cam kết** trên màn hình Đặt trước trước khi bấm gửi:
  1. Đồng ý điều kiện vận chuyển và bảng phụ phí giao xa theo từng đợt của người nuôi.
  2. **Cam kết chấp nhận rủi ro chất lượng**: Chấp nhận việc cua sống có thể yếu, chết, hao hụt hoặc giao trễ do quãng đường vận chuyển vượt bán kính tiêu chuẩn, và không khiếu nại các lý do này sau khi nhận hàng.
- **Tiền cọc & khóa chia đợt**: Tiền cọc vẫn tính theo `Tỷ lệ cọc × Giá trị cua ước tính` (không tính cọc trên phụ phí giao xa). Sau khi đặt đơn ngoài bán kính, khách **không thể tự chia lại đợt giao** để giữ nguyên cam kết chi phí vận chuyển theo từng đợt đã báo.

### Tiêu chí chấp nhận `F-07` (Bản cập nhật sạch)
> Dòng đơn theo số con hoặc kg với giá chào đã khoá; tổng số lượng các đợt của một dòng bằng đúng dòng; với dòng đặt theo kg, tổng số con quy đổi làm tròn lên của từng đợt không vượt hạn mức Lô và từng quy cách; cọc = tỷ lệ cọc × giá trị ước tính; số đang giữ + đã cọc không bao giờ vượt số đặt trước được, tính chung và theo quy cách, kể cả khi 50 lượt cọc đồng thời; giữ đơn chưa cọc hết hạn sau thời gian giữ đơn do Admin cấu hình và nhả số lượng; người nuôi và bên liên quan bị từ chối; ngoài bán kính giao, đơn chỉ được nhận khi có báo điều kiện/phụ phí của người nuôi và khách đã tick đủ cả đồng ý điều kiện/phụ phí lẫn cam kết chấp nhận rủi ro chất lượng, đồng thời khóa chia lại đợt sau khi đặt.

*(Lưu ý nhỏ: Ở Mục 6.3 trên Google Docs, nhớ xóa nốt cụm `(dài hơn cho đơn giá trị lớn)` cho khớp với Mục 3).*

---

## 2. Cập nhật cho WF-05 · Giao theo đợt, Nghiệm thu, Khiếu nại & Quyết toán (`F-13`)

### Quy tắc Nghiệm thu & Tách bạch Tài chính
- Khi khách xác nhận biên bản nghiệm thu của một đợt có cua được nhận (`AcceptedCrabs > 0`), tổng thanh toán của đợt = `Tiền hàng (Σ kg nghiệm thu × giá dòng) + Phụ phí giao xa của đợt`.
- Tiền cọc còn dư trên đơn được trừ dần vào tổng thanh toán; phần còn thiếu được thu qua VietQR (`PreOrderBalance`).
- Hóa đơn đợt ghi nhận rõ `Tiền hàng`, `Phụ phí giao xa` và `Tổng thanh toán`.
- **Tách bạch Quyết toán Lô (`WF-06`)**:
  - Doanh thu ghi nhận vào Pool chia Nhà đầu tư (`PreOrderDelivered`) và làm căn cứ tính Phí nền tảng **chỉ tính trên Tiền hàng ròng** (đã trừ hoàn tiền khiếu nại), **không gộp Phụ phí giao xa**.
  - Tổng Phụ phí giao xa đã thu của Lô được hoàn trả trực tiếp cho Đơn vị thực hiện (Người nuôi / Nhà cung cấp) khi Admin duyệt Quyết toán (`BR-199`, `BR-205`).

### Quy tắc Khiếu nại Sau giao (`BR-172` mở rộng)
- Đối với đơn hàng ngoài bán kính đã ký **Cam kết chấp nhận rủi ro chất lượng**:
  - Hệ thống **tự động chặn** khách gửi khiếu nại thuộc nhóm rủi ro vận chuyển xa: **Cua chết (`Dead`)**, **Cua yếu (`Weak`)**, và **Giao trễ (`Late`)**.
  - Khách **vẫn được quyền** gửi khiếu nại trong hạn 72 giờ kèm ảnh chụp trong app đối với các lỗi thuộc trách nhiệm đóng gói/phân hạng của trại: **Sai quy cách (`WrongSize`)**, **Sai cân nặng (`WrongWeight`)**, hoặc **An toàn thực phẩm (`FoodSafety`)**.
  - Nếu khiếu nại được chấp nhận, tiền hoàn chỉ tính theo `kg bị ảnh hưởng × đơn giá cua`, không hoàn phụ phí giao xa.
