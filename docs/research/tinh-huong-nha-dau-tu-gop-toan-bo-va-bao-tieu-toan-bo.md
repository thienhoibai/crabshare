# Tình huống: một nhà đầu tư góp 100% vốn và bao tiêu 100% sản lượng

> Ghi chú nghiệp vụ, 18/12/2026. Thuộc mô hình bán mới đang chốt: nhà đầu tư được tuỳ chọn bao tiêu khi góp vốn (cọc 20%), còn khách sỉ mua cua sau thu hoạch qua trang rao bán.
> Trạng thái: **nhóm đã cho phép tình huống này**, chờ người hướng dẫn duyệt mô hình mới. Mô hình này khác Phiếu FA26SE229 v1.7 và quyết định của TL-30, nên cần cập nhật các tài liệu đó trước khi sửa code.

## 1. Tình huống

Lô P của trại Long Bình nuôi 100 con cua thịt. Vốn cần cho cả Lô (Chi phí chuẩn) là **30.000.000 đ**.

Anh A là nhà đầu tư duy nhất:

- Góp **toàn bộ 30.000.000 đ** vốn nuôi.
- Khi góp vốn, anh A chọn thêm **bao tiêu toàn bộ 100 con**, loại Đạt, quy đổi 0,5 kg mỗi con, với giá đã công khai trên trang Lô là 800.000 đ/kg.
- Giá trị bao tiêu ước tính = 100 con × 0,5 kg × 800.000 đ = **40.000.000 đ**.
- Cọc bao tiêu 20% = **8.000.000 đ**, nằm trong tài khoản của Lô nhưng **tách riêng khỏi vốn nuôi**.

Như vậy anh A vừa là người bỏ vốn nuôi, vừa là người mua toàn bộ cua của Lô. Đây thực chất là **"đặt nuôi có rủi ro"**: anh A trả trước chi phí nuôi và cam kết mua đầu ra, nhưng vẫn chịu rủi ro sống chết của cua như mọi nhà đầu tư.

## 2. Có hợp lệ không

**Hợp lệ**, vì CrabShare không đặt trần tỷ lệ góp vốn cho một nhà đầu tư (TL-17). Hệ thống chỉ công khai cơ cấu vốn và cảnh báo khi một người vượt 50%.

Nhưng phải giữ **3 ràng buộc**:

| # | Ràng buộc | Vì sao | Căn cứ |
|---|---|---|---|
| 1 | Anh A trả tiền mua cua bằng **tiền mới** vào tài khoản của Lô. Không được trừ tiền hàng vào 30 triệu vốn đã góp | Vốn góp đã biến thành cua giống, thức ăn, điện nước. Nếu cho trừ, Lô không có doanh thu thật và không quyết toán được | BR-34, TL-30 |
| 2 | Giá bao tiêu bằng **giá công khai** trên trang Lô. Không chiết khấu riêng cho anh A | Giá thấp hơn làm doanh thu của Lô nhỏ đi. Trong tình huống có nhà đầu tư khác, họ sẽ bị thiệt | Quyết định câu 6 (18/12/2026) |
| 3 | Người nuôi và bên liên quan của người nuôi **không được** là anh A | Người nuôi tự đặt giá rồi tự mua hết cua của Lô mình là xung đột lợi ích | TL-30 |

## 3. Diễn biến khi Lô thuận lợi

Thu hoạch được **90 con Đạt**, tổng **45 kg**. 10 con chết trong lúc nuôi.

| Bước | Tính toán | Số tiền |
|---|---|---|
| Tiền hàng anh A phải trả | 45 kg × 800.000 đ | 36.000.000 đ |
| Anh A trả thêm bằng tiền mới | 36.000.000 − 8.000.000 (toàn bộ cọc trừ vào tiền hàng, kể cả cọc của 10 con thiếu) | 28.000.000 đ |
| Doanh thu thực thu của Lô | | 36.000.000 đ |
| Phần chia sau chi phí (Revenue Pool) | 36.000.000 − 30.000.000 | 6.000.000 đ |
| Thù lao người nuôi (ví dụ 10% Pool, tỷ lệ sống 90% đạt ngưỡng) | 10% × 6.000.000 | 600.000 đ |
| Anh A nhận lại khi quyết toán (bỏ qua phí nền tảng cho dễ theo dõi) | 30.000.000 + 6.000.000 − 600.000 | 35.400.000 đ |

Tổng kết cho anh A:

- Đã chi: 30.000.000 (vốn) + 8.000.000 (cọc) + 28.000.000 (trả thêm) = 66.000.000 đ.
- Nhận lại: 35.400.000 đ tiền quyết toán, cộng 45 kg cua.
- Chi phí thực của 45 kg cua = 66.000.000 − 35.400.000 = **30.600.000 đ**, tức 680.000 đ/kg, thấp hơn giá công khai 800.000 đ/kg. Phần chênh là phần chia sau chi phí quay về anh A, sau khi trừ thù lao người nuôi.

## 4. Diễn biến khi Lô gặp rủi ro

Cua chết nhiều, chỉ thu hoạch được **50 con Đạt**, tổng **25 kg**.

| Bước | Tính toán | Số tiền |
|---|---|---|
| Tiền hàng | 25 kg × 800.000 đ | 20.000.000 đ |
| Anh A trả thêm bằng tiền mới | 20.000.000 − 8.000.000 (toàn bộ cọc trừ vào tiền hàng) | 12.000.000 đ |
| Phần chia sau chi phí | 20.000.000 − 30.000.000 | **−10.000.000 đ** |
| Thù lao người nuôi | Phần chia âm nên bằng 0 (TL-15) | 0 đ |
| Anh A nhận lại khi quyết toán | Toàn bộ doanh thu còn lại | 20.000.000 đ |

Anh A lỗ 10.000.000 đ trên phần vốn. Mức lỗ này không vượt số vốn đã góp (BR-39). Người nuôi cũng chịu thiệt vì không có thù lao.

Tổng kết cho anh A: đã chi 30.000.000 (vốn) + 8.000.000 (cọc) + 12.000.000 (trả thêm) = 50.000.000 đ; nhận lại 20.000.000 đ quyết toán. Chi phí thực của 25 kg cua = **30.000.000 đ**, tức 1.200.000 đ/kg, cao hơn giá công khai. Đây chính là phần rủi ro anh A chấp nhận khi vừa góp vốn vừa bao tiêu.

## 5. Những điểm cần lưu ý

- **Quyết định tập thể** (thanh lý sớm, giảm giá hoặc chia cua khi bán chậm) đều do anh A quyết, vì anh A nắm 100% vốn. Hệ thống vẫn phải ghi đầy đủ biểu quyết để có hồ sơ.
- **Anh A bỏ cọc** (không nhận hàng): anh A mất cọc. Cọc vào doanh thu của Lô. Toàn bộ cua được rao lại với giá gốc, và chỉ giảm 20% khi cả Lô vào đợt giảm giá (tạm dùng). Vì anh A là nhà đầu tư duy nhất, cuối cùng phần cọc này cũng quay lại anh A qua quyết toán.
- **Trang Lô** phải hiển thị rõ: một nhà đầu tư nắm 100% vốn và bao tiêu toàn bộ sản lượng. Người xem sau biết Lô này không còn hàng để rao bán, trừ khi anh A bỏ cọc.
- **Góp một phần vốn nhưng bao tiêu toàn bộ** thì rủi ro hơn tình huống này: các nhà đầu tư khác phụ thuộc vào việc một người có nhận hàng hay không. Team đã chốt không giới hạn, chỉ công khai lượng bao tiêu trên trang Lô.
