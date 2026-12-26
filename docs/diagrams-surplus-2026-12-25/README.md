# Cua còn lại sau hạn bán đi đâu

Tài liệu cho cả team, không cần biết lập trình. Luật lấy theo các quyết định đến ngày 25/12/2026. Mọi cua chỉ bán trên web.

Mở `cua-con-lai.drawio` bằng draw.io để sửa (4 trang). Muốn xem nhanh thì mở các ảnh PNG.

Các ví dụ dùng chung một bộ số: giá gốc 400.000 đ/kg, mỗi con 300 g. Giảm 20% còn 320.000 đ/kg, tức 96.000 đ một con.

## 1. Luồng tổng

![Luồng tổng](1-luong-tong.png)

- **Lô P (có nhà đầu tư góp vốn).** Bán 14 ngày. Còn cua thì nhà đầu tư biểu quyết trong 2 ngày cuối: giảm 20% bán thêm 7 ngày, hoặc dừng bán và chia cua.
  - Phiếu tính theo vốn. Ví dụ A góp 45% chọn giảm giá, B 35% và C 20% chọn chia cua: bên chia cua thắng, 55% so với 45%.
  - Vốn bằng nhau thì xét số người. Vẫn hoà, hoặc không ai bỏ phiếu, thì giảm giá.
  - Đợt giảm giá: khách trả trước 100%, mỗi đơn từ 20 con. Đơn 20 con (6 kg) giá gốc 2.400.000 đ, nay trả 1.920.000 đ. Nhà đầu tư của Lô không được mua.
  - Hết đợt giảm giá mà còn cua thì chia.
- **Lô T và Lô A.** Hết 14 ngày thì bán tiếp giá gốc tới khi hết. Đơn 20 con vẫn là 2.400.000 đ. Không biểu quyết, không giảm giá, không chia cua.
- **Lô P thanh lý sớm.** Bán ngay với giá giảm 20% trong 7 ngày, trả trước 100%, mỗi đơn từ 20 con (1.920.000 đ). Còn cua thì chia, không biểu quyết lần hai.

## 2. Chia cua từng bước

![Chia cua từng bước](2-chia-cua-tung-buoc.png)

1. Hệ thống chia cua theo tỷ lệ vốn, tính bằng giá trị đã giảm 20%. Không cắt cua nên có người dư, người thiếu một ít.
2. Nhà đầu tư chọn cách nhận: tới trại lấy, giao tận nơi, hoặc nhờ người khác lấy thay. Giao tận nơi cần địa chỉ đã ghim bản đồ, có số điện thoại và nằm trong bán kính giao của Lô. Không chọn thì hệ thống dùng địa chỉ mặc định nếu đủ điều kiện, không thì lấy tại trại.
3. Trại báo giờ giao trong 48 giờ. Báo trễ thì vẫn báo được, giờ giao khi đó phải nằm trong 48 giờ tính từ lúc báo. Nhà đầu tư được đổi giờ một lần, trong 24 giờ sau khi trại báo.
4. Trại giao cua và chụp ảnh. Nhà đầu tư bấm "Đã nhận". Quá 24 giờ không bấm thì tính là đã nhận.
5. Nhà đầu tư báo "Chưa nhận" thì đơn chờ Admin xem ảnh.
6. Trại tới mà không ai nhận thì chụp ảnh và hẹn lại một lần. Lần hai vẫn không ai nhận thì nhà đầu tư mất phần cua, không được bồi hoàn. Ví dụ C được chia 2 con trị giá 192.000 đ, bỏ cả hai lần hẹn: C mất 192.000 đ, cua ghi huỷ và trại không được bán.

## 3. Trạng thái đơn chia cua

![Trạng thái đơn](3-trang-thai-don.png)

| Trạng thái | Nghĩa | Ví dụ với phần của C (192.000 đ) |
|---|---|---|
| Chờ giao (Confirmed) | Đã chia, đang hẹn giờ | C chưa cầm cua |
| Đã giao (Delivered) | Trại đã giao, có ảnh, chờ C bấm | C có 24 giờ để bấm hoặc báo chưa nhận |
| Hoàn tất (Completed) | C đã nhận, hoặc quá 24 giờ | C có 2 con cua |
| Mất phần cua (Forfeited) | Hai lần hẹn không ai nhận | C không có cua, không được trả 192.000 đ |

Lô chỉ quyết toán được khi mọi đơn chia cua đã Hoàn tất hoặc Mất phần cua.

## 4. Tiền

![Tiền](4-tien.png)

- **Khách trả trước 100% rồi đổi ý:** mất 20%, hoàn 80%. Trả trước 1.920.000 đ thì mất 384.000 đ (vào doanh thu của Lô), được hoàn 1.536.000 đ.
- **Chia lệch thì bù tiền khi quyết toán:** còn 10 con trị giá 960.000 đ. A góp 45% nên phần đúng là 432.000 đ, nhưng nhận 5 con là 480.000 đ. A bị trừ 48.000 đ, B nhận thiếu được cộng 48.000 đ.
- **Trả thêm trước khi nhận:** nếu tiền A được chia ước tính chỉ có 18.000 đ, không đủ trừ 48.000 đ, thì A trả thêm 30.000 đ rồi mới được nhận cua. Mã trả tiền hết hạn thì A lấy mã mới. B vẫn được cộng đủ 48.000 đ.

## Chưa chốt / cần đối chiếu với code

**Chưa chốt, cần người quyết định:**

1. Người nhận dư không chịu trả thêm thì xử lý sao? Hiện trại không giao được, đơn đứng yên và Lô không quyết toán được.
2. Admin thấy đúng là nhà đầu tư chưa nhận thì xử lý sao? Hiện Admin chỉ xác nhận được "đã nhận".
3. Phí giao tận nơi là bao nhiêu, ai trả? Hiện chưa thu.
4. Cua chết trước khi giao: code không tính vào phần của ai, nên mọi người cùng chịu theo vốn. Chưa có quyết định ghi điều này.

**Code khác luật hoặc còn hở (xem lúc 25/12):**

1. Nhà đầu tư đổi giờ thì không có hạn xa nhất, có thể hẹn sang nhiều tuần sau (`RescheduleDistributionAsync`).
2. Đã đổi giờ ở lần hẹn đầu thì lần hẹn lại không đổi được nữa. Luật chỉ ghi "một lần", chưa nói tính cho mỗi lần hẹn hay cả đơn.
3. Luật cho chọn cách nhận trước khi chia. Code đang cho chọn sau khi chia, tới hết hạn đổi giờ.
4. Tổng bù trừ có thể không đủ: tiền chia thật thấp hơn ước tính thì người nhận thiếu được cộng ít hơn.
5. File luật `business-rule-nhap-mo-hinh-ban-moi.md` còn hai câu cũ: trại bán cua không ai nhận trong 2 ngày (BR-N26), và người nuôi tự đặt giá khi thanh lý sớm (BR-N50). Quyết định 25/12 đã thay cả hai.
